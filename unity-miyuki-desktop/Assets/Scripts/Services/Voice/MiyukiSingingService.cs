using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Default singing synthesis backend combining optional loopback DiffSinger/F5-TTS HTTP synthesis
    /// with a zero-dependency pure-C# harmonic formant vocal PCM synthesizer (aa/ih/ou/ee/oh + vibrato).
    /// </summary>
    public sealed class FormantSingingSynthesisBackend : ISingingSynthesisBackend, IDisposable
    {
        public const int DefaultSampleRate = 24000;

        private readonly HttpClient _httpClient = new HttpClient(
            new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
                UseCookies = false
            },
            disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(4),
            MaxResponseContentBufferSize = WavPcmParser.MaxWavBytes
        };
        private bool _disposed;

        private readonly struct VowelFormants
        {
            public readonly float F1, B1, F2, B2, F3, B3;

            public VowelFormants(float f1, float b1, float f2, float b2, float f3, float b3)
            {
                F1 = f1; B1 = b1; F2 = f2; B2 = b2; F3 = f3; B3 = b3;
            }
        }

        private static readonly Dictionary<string, VowelFormants> FormantTable =
            new Dictionary<string, VowelFormants>(StringComparer.OrdinalIgnoreCase)
            {
                { "aa", new VowelFormants(730f, 90f, 1180f, 130f, 2550f, 220f) },
                { "ih", new VowelFormants(370f, 75f, 2150f, 160f, 2850f, 240f) },
                { "ou", new VowelFormants(320f, 80f, 890f, 120f, 2320f, 210f) },
                { "ee", new VowelFormants(520f, 85f, 1920f, 145f, 2650f, 230f) },
                { "oh", new VowelFormants(550f, 90f, 920f, 125f, 2450f, 220f) }
            };

        public async Task<SingingSynthesisResult> SynthesizeAsync(
            SingingSongPreset song,
            string loopbackEndpointUrl,
            CancellationToken ct)
        {
            if (song == null)
            {
                return new SingingSynthesisResult { Success = false, Detail = "No song preset supplied." };
            }

            if (!string.IsNullOrWhiteSpace(loopbackEndpointUrl) &&
                LoopbackUrlValidator.IsValidLoopbackUrl(loopbackEndpointUrl))
            {
                SingingSynthesisResult ext = await TryLoopbackSynthesizeAsync(song, loopbackEndpointUrl.Trim(), ct).ConfigureAwait(false);
                if (ext != null && ext.Success)
                {
                    return ext;
                }
            }

            return SynthesizeOfflineFormantVocal(song, DefaultSampleRate);
        }

        /// <summary>
        /// Pure-C# harmonic formant vocal PCM synthesizer rendering soprano notes with vowel formants and vibrato.
        /// </summary>
        public static SingingSynthesisResult SynthesizeOfflineFormantVocal(SingingSongPreset song, int sampleRate = DefaultSampleRate)
        {
            int sr = Math.Clamp(sampleRate, 16000, 48000);
            List<SingingNoteEvent> notes = song?.Notes;
            if (notes == null || notes.Count == 0)
            {
                return new SingingSynthesisResult { Success = false, Detail = "Song preset contains no notes." };
            }

            float totalDuration = 0f;
            var slices = new List<PhonemeVisemeSlice>(notes.Count);
            for (int i = 0; i < notes.Count; i++)
            {
                SingingNoteEvent n = notes[i];
                float end = n.StartSeconds + n.DurationSeconds;
                if (end > totalDuration) totalDuration = end;
                string vowel = NormalizeVowel(n.Vowel);
                slices.Add(new PhonemeVisemeSlice(n.StartSeconds, end, vowel, 0.82f));
            }
            totalDuration = Math.Max(totalDuration + 0.15f, 0.5f);

            int totalSamples = (int)Math.Ceiling(totalDuration * sr);
            var pcm = new float[totalSamples];

            float prevNoteF0 = 0f;
            float prevNoteEnd = -1f;
            uint rngState = 0x5A17C3E9u;
            float lpState = 0f;
            const float portamentoSec = 0.035f;

            for (int i = 0; i < notes.Count; i++)
            {
                SingingNoteEvent n = notes[i];
                float targetF0 = 440f * MathF.Pow(2f, (n.MidiNote - 69) / 12f);
                bool usePortamento = prevNoteF0 > 40f && (n.StartSeconds - prevNoteEnd) <= 0.14f;
                float startF0 = usePortamento ? prevNoteF0 : targetF0;
                string vowel = NormalizeVowel(n.Vowel);
                VowelFormants fmt = FormantTable.TryGetValue(vowel, out VowelFormants found) ? found : FormantTable["aa"];

                int startSample = Math.Clamp((int)(n.StartSeconds * sr), 0, totalSamples - 1);
                int noteSamples = Math.Max(1, (int)(n.DurationSeconds * sr));
                int endSample = Math.Min(totalSamples, startSample + noteSamples);

                // Precompute warmer harmonic gains (steeper natural glottal tilt, no metallic harmonic floor)
                const int maxHarmonics = 12;
                float nyquist = sr * 0.45f;
                int harmCount = 0;
                float[] harmGains = new float[maxHarmonics];
                float gainSum = 0f;
                for (int k = 1; k <= maxHarmonics; k++)
                {
                    float freq = targetF0 * k;
                    if (freq >= nyquist) break;
                    float g1 = GaussianFormant(freq, fmt.F1, fmt.B1) * 1.05f;
                    float g2 = GaussianFormant(freq, fmt.F2, fmt.B2) * 0.68f;
                    float g3 = GaussianFormant(freq, fmt.F3, fmt.B3) * 0.30f;
                    float glottalTilt = 1f / MathF.Pow(k, 1.02f);
                    float g = (g1 + g2 + g3 + 0.015f) * glottalTilt;
                    harmGains[harmCount++] = g;
                    gainSum += g;
                }
                if (harmCount == 0 || gainSum <= 1e-6f) continue;
                float norm = 0.56f / gainSum;

                double phase = 0.0;
                float invSr = 1f / sr;
                float attackSec = Math.Min(0.060f, n.DurationSeconds * 0.28f);
                float releaseSec = Math.Min(0.095f, n.DurationSeconds * 0.32f);
                float breathPrev = 0f;

                for (int s = startSample; s < endSample; s++)
                {
                    float localT = (s - startSample) * invSr;
                    float remT = n.DurationSeconds - localT;

                    // Raised-cosine onset & release envelopes eliminate synthetic note-edge clicks
                    float env = 1f;
                    if (localT < attackSec)
                    {
                        float u = Math.Clamp(localT / Math.Max(0.001f, attackSec), 0f, 1f);
                        env = 0.5f * (1f - MathF.Cos(MathF.PI * u));
                    }
                    else if (remT < releaseSec)
                    {
                        float u = Math.Clamp(remT / Math.Max(0.001f, releaseSec), 0f, 1f);
                        env = 0.5f * (1f - MathF.Cos(MathF.PI * u));
                    }

                    // 35 ms pitch portamento glide between adjacent legato notes + gentle soprano vibrato
                    float glideT = Math.Clamp(localT / portamentoSec, 0f, 1f);
                    float smoothGlide = glideT * glideT * (3f - 2f * glideT);
                    float f0Now = startF0 + (targetF0 - startF0) * smoothGlide;

                    float vibRamp = Math.Clamp((localT - 0.11f) / 0.22f, 0f, 1f);
                    float vibFactor = 1f + 0.0042f * vibRamp * MathF.Sin(2f * MathF.PI * 5.3f * localT);
                    phase += 2.0 * Math.PI * (f0Now * vibFactor) * invSr;

                    float sample = 0f;
                    for (int h = 0; h < harmCount; h++)
                    {
                        sample += harmGains[h] * (float)Math.Sin(phase * (h + 1));
                    }

                    // Subtle soft breath aspiration concentrated gently near note onset
                    rngState = rngState * 1664525u + 1013904223u;
                    float white = ((rngState >> 9) / 4194304f) - 1f;
                    float breathHp = white - breathPrev * 0.85f;
                    breathPrev = white;
                    float breathEnv = 0.011f * (0.45f + 0.55f * MathF.Exp(-localT * 10f));

                    pcm[s] += (sample * norm + breathHp * breathEnv) * env;
                }

                prevNoteF0 = targetF0;
                prevNoteEnd = n.StartSeconds + n.DurationSeconds;
            }

            // Gentle 1-pole warmth smoothing + soft-clip safely to [-0.85, 0.85]
            for (int i = 0; i < pcm.Length; i++)
            {
                float v = pcm[i];
                if (!float.IsFinite(v)) v = 0f;
                lpState += 0.48f * (v - lpState);
                pcm[i] = 0.85f * MathF.Tanh(lpState * 1.15f);
            }

            return new SingingSynthesisResult
            {
                Success = true,
                Samples = pcm,
                SampleRate = sr,
                Channels = 1,
                Timeline = new PhonemeVisemeTimeline(slices, totalDuration),
                UsedExternalBackend = false,
                Detail = "Offline harmonic formant vocal synth"
            };
        }

        private async Task<SingingSynthesisResult> TryLoopbackSynthesizeAsync(
            SingingSongPreset song,
            string endpointUrl,
            CancellationToken ct)
        {
            if (_disposed) return null;
            try
            {
                var lyricLines = new List<object>(song.Lyrics.Count);
                for (int i = 0; i < song.Lyrics.Count; i++) lyricLines.Add(song.Lyrics[i].Text);

                string json = MiniJson.Serialize(new Dictionary<string, object>
                {
                    { "songId", song.SongId },
                    { "title", song.Title },
                    { "bpm", song.Bpm },
                    { "lyrics", lyricLines }
                }, prettyPrint: false);

                using var request = new HttpRequestMessage(HttpMethod.Post, endpointUrl)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
                using HttpResponseMessage resp = await _httpClient
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return null;

                long? declaredLen = resp.Content.Headers.ContentLength;
                if (declaredLen.HasValue && declaredLen.Value > WavPcmParser.MaxWavBytes)
                {
                    return null;
                }

                byte[] wavBytes = await ReadBoundedBytesAsync(resp.Content, WavPcmParser.MaxWavBytes, ct).ConfigureAwait(false);
                if (wavBytes == null || wavBytes.Length == 0) return null;
                if (!WavPcmParser.TryParseWavPcm16(wavBytes, out float[] samples, out int channels, out int rate, out _))
                {
                    return null;
                }

                return new SingingSynthesisResult
                {
                    Success = true,
                    Samples = samples,
                    SampleRate = rate,
                    Channels = channels,
                    Timeline = BuildVisemeTimeline(song),
                    UsedExternalBackend = true,
                    Detail = "Loopback DiffSinger/F5-TTS synthesis"
                };
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is InvalidOperationException)
            {
                return null;
            }
        }

        private static async Task<byte[]> ReadBoundedBytesAsync(HttpContent content, int maxBytes, CancellationToken ct)
        {
            using Stream stream = await content.ReadAsStreamAsync().ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buffer = new byte[16384];
            int total = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                int read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
                if (read <= 0) break;
                total += read;
                if (total > maxBytes)
                {
                    return null;
                }
                ms.Write(buffer, 0, read);
            }
            return ms.ToArray();
        }

        public static PhonemeVisemeTimeline BuildVisemeTimeline(SingingSongPreset song)
        {
            List<SingingNoteEvent> notes = song?.Notes;
            if (notes == null || notes.Count == 0) return PhonemeVisemeTimeline.Empty;
            float totalDuration = 0f;
            var slices = new List<PhonemeVisemeSlice>(notes.Count);
            for (int i = 0; i < notes.Count; i++)
            {
                SingingNoteEvent n = notes[i];
                float end = n.StartSeconds + n.DurationSeconds;
                if (end > totalDuration) totalDuration = end;
                slices.Add(new PhonemeVisemeSlice(n.StartSeconds, end, NormalizeVowel(n.Vowel), 0.82f));
            }
            return new PhonemeVisemeTimeline(slices, Math.Max(totalDuration + 0.15f, 0.5f));
        }

        private static float GaussianFormant(float freq, float center, float bandwidth)
        {
            float d = (freq - center) / Math.Max(20f, bandwidth);
            return MathF.Exp(-0.5f * d * d);
        }

        public static string NormalizeVowel(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "aa";
            switch (raw.Trim().ToLowerInvariant())
            {
                case "ih": case "i": return "ih";
                case "ou": case "u": return "ou";
                case "ee": case "e": return "ee";
                case "oh": case "o": return "oh";
                default: return "aa";
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _httpClient?.Dispose();
        }
    }

    /// <summary>
    /// Singing &amp; Karaoke Mode service driving dedicated harmonic formant (or loopback DiffSinger/F5-TTS)
    /// vocal playback, real-time lip-sync visemes, and subtle micro-expressions WITHOUT ducking MiyukiSoundscapeMixer.
    /// Cleanly yields to TTS speech, BargeInRequestedEvent, and guards Option 1 ASMR Head-Rest.
    /// </summary>
    public sealed class MiyukiSingingService : IDisposable
    {
        public const string CrystalIdolChorusId = "crystal_idol_chorus";
        public const string MoonlitLullabyId = "moonlit_lullaby";

        private static readonly Regex LrcTimestampRegex =
            new Regex(@"^\[(\d{1,3}):(\d{2})(?:\.(\d{1,3}))?\]", RegexOptions.Compiled);
        private const long MaxCustomLyricFileBytes = 2L * 1024L * 1024L;

        private readonly MiyukiUnityBridge _bridge;
        private readonly MiyukiSoundscapeMixer _soundscapeMixer;
        private readonly DesktopVoiceManager _voiceManager;
        private readonly CompanionEventBus _eventBus;
        private readonly ISingingSynthesisBackend _backend;
        private readonly bool _ownsBackend;
        private readonly Func<bool> _isTtsSpeakingProbe;
        private readonly List<SingingSongPreset> _songs = new List<SingingSongPreset>(4);
        private readonly SingingState _state = new SingingState();

        private GameObject _vocalHostGo;
        private AudioSource _vocalAudioSource;
        private AudioClip _activeVocalClip;
        private float[] _activeVocalSamples;
        private int _activeVocalChannels = 1;
        private int _activeVocalSampleRate = 24000;
        private float _prevVocalRms;
        private SingingSongPreset _activeSong;
        private PhonemeVisemeTimeline _activeTimeline = PhonemeVisemeTimeline.Empty;
        private string _loopbackEndpointUrl = string.Empty;
        private float _vocalVolume = 0.80f;
        private CancellationTokenSource _synthCts;
        private bool _disposed;

        public MiyukiSingingService(
            MiyukiUnityBridge bridge,
            MiyukiSoundscapeMixer soundscapeMixer = null,
            DesktopVoiceManager voiceManager = null,
            CompanionEventBus eventBus = null,
            ISingingSynthesisBackend synthesisBackend = null,
            Func<bool> isTtsSpeakingProbe = null)
        {
            _bridge = bridge;
            _soundscapeMixer = soundscapeMixer;
            _voiceManager = voiceManager;
            _eventBus = eventBus;
            _backend = synthesisBackend ?? new FormantSingingSynthesisBackend();
            _ownsBackend = synthesisBackend == null;
            _isTtsSpeakingProbe = isTtsSpeakingProbe ?? (() => _voiceManager != null && _voiceManager.IsSpeaking);

            SeedBundledSongs();
            _activeSong = _songs[0];
            _state.ActiveSongId = _activeSong.SongId;
            _state.ActiveSongTitle = _activeSong.Title;
            _state.CurrentLyricLine = _activeSong.Lyrics.Count > 0 ? _activeSong.Lyrics[0].Text : string.Empty;

            _eventBus?.Subscribe<BargeInRequestedEvent>(HandleBargeInRequested);
        }

        public SingingState State => _state;
        public IReadOnlyList<SingingSongPreset> Songs => _songs;
        public bool IsSinging => _state.IsSinging;
        public float ActiveSongBpm => _activeSong != null && _activeSong.Bpm > 10f ? _activeSong.Bpm : 120f;
        public float CurrentBeatFloat => _state.IsSinging ? Mathf.Max(0f, _state.ElapsedSeconds * (ActiveSongBpm / 60f)) : 0f;
        public AudioSource VocalAudioSource => _vocalAudioSource;
        public AudioClip ActiveVocalClip => _activeVocalClip;
        public PhonemeVisemeTimeline ActiveTimeline => _activeTimeline;
        public string LoopbackEndpointUrl => _loopbackEndpointUrl;

        public bool SetLoopbackEndpointUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                _loopbackEndpointUrl = string.Empty;
                return true;
            }
            if (!LoopbackUrlValidator.IsValidLoopbackUrl(url))
            {
                return false;
            }
            _loopbackEndpointUrl = url.Trim();
            return true;
        }

        public void SetVocalVolume(float volume01)
        {
            _vocalVolume = float.IsFinite(volume01) ? Mathf.Clamp01(volume01) : 0.80f;
            if (_vocalAudioSource != null) _vocalAudioSource.volume = _vocalVolume;
        }

        public bool SelectSong(string songId)
        {
            SingingSongPreset found = FindSong(songId);
            if (found == null) return false;
            bool wasSinging = _state.IsSinging;
            bool songChanged = !string.Equals(_activeSong?.SongId, found.SongId, StringComparison.OrdinalIgnoreCase);

            _activeSong = found;
            _state.ActiveSongId = found.SongId;
            _state.ActiveSongTitle = found.Title;
            _state.CurrentLyricLine = found.Lyrics.Count > 0 ? found.Lyrics[0].Text : string.Empty;
            _state.NextLyricLine = found.Lyrics.Count > 1 ? found.Lyrics[1].Text : string.Empty;

            if (wasSinging && songChanged)
            {
                return StartSinging(found.SongId, syncBackingTrack: true);
            }

            PublishStateChanged();
            return true;
        }

        public bool StartSinging(string songId = null, bool syncBackingTrack = true)
        {
            if (_disposed) return false;
            if (IsAsmrHeadRestActive())
            {
                _state.StatusMessage = "Singing paused during ASMR Head-Rest";
                PublishStateChanged();
                return false;
            }
            if (_isTtsSpeakingProbe())
            {
                _state.IsPausedForSpeech = true;
                _state.StatusMessage = "Yielded to active voice reply";
                PublishStateChanged();
                return false;
            }

            if (!string.IsNullOrWhiteSpace(songId))
            {
                SelectSong(songId);
            }
            _activeSong ??= _songs[0];

            StopSingingInternal(clearBridgeSpeech: false, notify: false);

            // Synthesize synchronously on offline formant path when no loopback server is set (instantaneous),
            // or run backend synthesis cleanly.
            SingingSynthesisResult synthResult = null;
            if (string.IsNullOrEmpty(_loopbackEndpointUrl) && _backend is FormantSingingSynthesisBackend)
            {
                synthResult = FormantSingingSynthesisBackend.SynthesizeOfflineFormantVocal(_activeSong);
            }
            else
            {
                _synthCts?.Cancel();
                _synthCts?.Dispose();
                _synthCts = new CancellationTokenSource();
                StartSingingAsync(_activeSong, syncBackingTrack, _synthCts.Token)
                    .SafeFireAndForget("MiyukiSingingService.StartSingingAsync");
                _state.StatusMessage = $"Synthesizing {_activeSong.Title}...";
                PublishStateChanged();
                return true;
            }

            return ActivateSynthesizedVocal(_activeSong, synthResult, syncBackingTrack);
        }

        private async Task StartSingingAsync(SingingSongPreset song, bool syncBackingTrack, CancellationToken ct)
        {
            SingingSynthesisResult result = await _backend.SynthesizeAsync(song, _loopbackEndpointUrl, ct);
            if (_disposed || ct.IsCancellationRequested) return;
            if (IsAsmrHeadRestActive() || _isTtsSpeakingProbe()) return;
            ActivateSynthesizedVocal(song, result, syncBackingTrack);
        }

        private bool ActivateSynthesizedVocal(SingingSongPreset song, SingingSynthesisResult synth, bool syncBackingTrack)
        {
            if (synth == null || !synth.Success || synth.Samples == null || synth.Samples.Length == 0)
            {
                _state.StatusMessage = synth?.Detail ?? "Vocal synthesis failed";
                PublishStateChanged();
                return false;
            }

            EnsureVocalAudioSource();
            ReleaseActiveClip();

            int channels = Math.Max(1, synth.Channels);
            int frameCount = synth.Samples.Length / channels;
            _activeVocalClip = AudioClip.Create($"MiyukiVocal_{song.SongId}", frameCount, channels, synth.SampleRate, false);
            _activeVocalClip.SetData(synth.Samples, 0);
            _activeVocalSamples = synth.Samples;
            _activeVocalChannels = channels;
            _activeVocalSampleRate = Math.Max(8000, synth.SampleRate);
            _prevVocalRms = 0f;

            _activeTimeline = synth.Timeline ?? PhonemeVisemeTimeline.Empty;
            _state.IsSinging = true;
            _state.IsPausedForSpeech = false;
            _state.ActiveSongId = song.SongId;
            _state.ActiveSongTitle = song.Title;
            _state.ElapsedSeconds = 0f;
            _state.DurationSeconds = Math.Max(_activeTimeline.TotalDurationSeconds, _activeVocalClip.length);
            _state.UsedExternalBackend = synth.UsedExternalBackend;
            _state.StatusMessage = $"Singing: {song.Title}";

            if (_vocalAudioSource != null)
            {
                _vocalAudioSource.clip = _activeVocalClip;
                _vocalAudioSource.volume = _vocalVolume;
                _vocalAudioSource.loop = false;
                _vocalAudioSource.Play();
            }

            if (syncBackingTrack && _soundscapeMixer != null && !string.IsNullOrWhiteSpace(song.SyncedTrackId))
            {
                TrySyncSoundscapeTrack(song.SyncedTrackId);
            }

            EvaluatePerformanceAtTime(0.05f);
            PublishStateChanged();
            return true;
        }

        public void StopSinging(string reason = null)
        {
            StopSingingInternal(clearBridgeSpeech: true, notify: true, reason: reason);
        }

        public void Tick(float deltaTime)
        {
            if (_disposed || !_state.IsSinging) return;

            if (IsAsmrHeadRestActive())
            {
                StopSingingInternal(clearBridgeSpeech: true, notify: true, reason: "Paused during ASMR Head-Rest");
                return;
            }

            if (_isTtsSpeakingProbe())
            {
                _state.IsPausedForSpeech = true;
                StopSingingInternal(clearBridgeSpeech: false, notify: true, reason: "Yielded to voice reply");
                return;
            }

            float dt = Mathf.Clamp(deltaTime, 0f, 0.25f);
            bool audioClockLocked = _vocalAudioSource != null &&
                _activeVocalClip != null &&
                _activeVocalClip.frequency > 0 &&
                _vocalAudioSource.isPlaying &&
                _vocalAudioSource.timeSamples > 0;
            if (audioClockLocked)
            {
                _state.ElapsedSeconds = _vocalAudioSource.timeSamples / (float)_activeVocalClip.frequency;
            }
            else
            {
                _state.ElapsedSeconds += dt;
            }
            if (_state.ElapsedSeconds >= _state.DurationSeconds && _state.DurationSeconds > 0f)
            {
                // Seamless karaoke loop for continuous studio showcase playback
                _state.ElapsedSeconds %= _state.DurationSeconds;
                if (_vocalAudioSource != null && _activeVocalClip != null)
                {
                    _vocalAudioSource.time = 0f;
                    _vocalAudioSource.Play();
                }
            }

            EvaluatePerformanceAtTime(_state.ElapsedSeconds);
        }

        /// <summary>
        /// Parses LRC formatted karaoke lyrics ([mm:ss.xx] line) into timed lyric lines and a PhonemeVisemeTimeline.
        /// </summary>
        public static List<SingingLyricLine> ParseLrcLyrics(string lrcContent, out PhonemeVisemeTimeline visemeTimeline)
        {
            var lines = new List<SingingLyricLine>();
            if (string.IsNullOrWhiteSpace(lrcContent))
            {
                visemeTimeline = PhonemeVisemeTimeline.Empty;
                return lines;
            }

            string[] rawLines = lrcContent.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < rawLines.Length; i++)
            {
                string remaining = rawLines[i].Trim();
                var timestamps = new List<float>(2);
                while (remaining.Length > 0)
                {
                    Match m = LrcTimestampRegex.Match(remaining);
                    if (!m.Success) break;
                    int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    int sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    float frac = 0f;
                    if (m.Groups[3].Success && m.Groups[3].Value.Length > 0)
                    {
                        string fStr = m.Groups[3].Value;
                        frac = int.Parse(fStr, CultureInfo.InvariantCulture) / (fStr.Length == 3 ? 1000f : (fStr.Length == 2 ? 100f : 10f));
                    }
                    timestamps.Add(min * 60f + sec + frac);
                    remaining = remaining.Substring(m.Length).TrimStart();
                }

                if (timestamps.Count == 0 || remaining.Length == 0) continue;
                for (int t = 0; t < timestamps.Count; t++)
                {
                    lines.Add(new SingingLyricLine { StartSeconds = timestamps[t], Text = remaining });
                }
            }

            lines.Sort((a, b) => a.StartSeconds.CompareTo(b.StartSeconds));
            var slices = new List<PhonemeVisemeSlice>(lines.Count * 4);
            float totalDur = 0f;
            for (int i = 0; i < lines.Count; i++)
            {
                float start = lines[i].StartSeconds;
                float end = (i + 1 < lines.Count) ? Math.Max(start + 0.4f, lines[i + 1].StartSeconds) : start + 3.2f;
                lines[i].EndSeconds = end;
                if (end > totalDur) totalDur = end;

                List<string> vowels = ExtractVowelsFromText(lines[i].Text);
                if (vowels.Count == 0) vowels.Add("aa");
                float step = (end - start) / vowels.Count;
                for (int v = 0; v < vowels.Count; v++)
                {
                    slices.Add(new PhonemeVisemeSlice(start + v * step, start + (v + 1) * step, vowels[v], 0.78f));
                }
            }

            visemeTimeline = new PhonemeVisemeTimeline(slices, totalDur);
            return lines;
        }

        /// <summary>
        /// Loads a JSON phoneme viseme timeline via CuratedVoiceCatalog.ParseTimelineJson.
        /// </summary>
        public static PhonemeVisemeTimeline LoadTimelineJson(string json)
        {
            return CuratedVoiceCatalog.ParseTimelineJson(json);
        }

        public string LastImportedSongId { get; private set; } = string.Empty;

        /// <summary>
        /// Loads a custom .lrc or .json singing lyric/timeline preset from disk and registers it.
        /// </summary>
        public bool LoadCustomLyricOrTimelineFile(string filePath, string songId = null, string title = null)
        {
            if (string.IsNullOrWhiteSpace(filePath) ||
                filePath.Contains("..", StringComparison.Ordinal) ||
                !File.Exists(filePath) ||
                ManagedPdfTextExtractor.HasReparsePointInPath(filePath))
            {
                return false;
            }
            var fi = new FileInfo(filePath);
            if (fi.Length <= 0 || fi.Length > MaxCustomLyricFileBytes)
            {
                return false;
            }
            string ext = Path.GetExtension(filePath);
            string text = File.ReadAllText(filePath, Encoding.UTF8);
            string id = string.IsNullOrWhiteSpace(songId)
                ? "custom_" + Path.GetFileNameWithoutExtension(filePath).ToLowerInvariant().Replace(" ", "_")
                : songId.Trim();
            string label = string.IsNullOrWhiteSpace(title)
                ? Path.GetFileNameWithoutExtension(filePath)
                : title.Trim();

            if (string.Equals(ext, ".lrc", StringComparison.OrdinalIgnoreCase))
            {
                List<SingingLyricLine> lines = ParseLrcLyrics(text, out PhonemeVisemeTimeline tl);
                if (lines.Count == 0) return false;
                var notes = new List<SingingNoteEvent>(tl.Count);
                int[] scale = { 64, 67, 69, 71, 72, 74, 71, 69 };
                for (int i = 0; i < tl.Count; i++)
                {
                    PhonemeVisemeSlice s = tl.Slices[i];
                    notes.Add(new SingingNoteEvent(s.StartTimeSeconds, Math.Max(0.15f, s.EndTimeSeconds - s.StartTimeSeconds), scale[i % scale.Length], s.Viseme));
                }
                UpsertSong(new SingingSongPreset
                {
                    SongId = id,
                    Title = label,
                    SyncedTrackId = "proc_lofi_rhodes",
                    Bpm = 100f,
                    MicroExpressionName = "softCatSmile",
                    Lyrics = lines,
                    Notes = notes
                });
                LastImportedSongId = id;
                SelectSong(id);
                _state.StatusMessage = $"Loaded .lrc: {label}";
                PublishStateChanged();
                return true;
            }

            if (string.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase))
            {
                PhonemeVisemeTimeline tl = LoadTimelineJson(text);
                if (tl.Count == 0) return false;
                var notes = new List<SingingNoteEvent>(tl.Count);
                for (int i = 0; i < tl.Count; i++)
                {
                    PhonemeVisemeSlice s = tl.Slices[i];
                    notes.Add(new SingingNoteEvent(s.StartTimeSeconds, Math.Max(0.12f, s.EndTimeSeconds - s.StartTimeSeconds), 67 + (i % 5), s.Viseme));
                }
                UpsertSong(new SingingSongPreset
                {
                    SongId = id,
                    Title = label,
                    SyncedTrackId = "proc_lofi_rhodes",
                    Bpm = 110f,
                    MicroExpressionName = "softCatSmile",
                    Lyrics = new List<SingingLyricLine> { new SingingLyricLine { StartSeconds = 0f, EndSeconds = tl.TotalDurationSeconds, Text = label } },
                    Notes = notes
                });
                LastImportedSongId = id;
                SelectSong(id);
                _state.StatusMessage = $"Loaded timeline: {label}";
                PublishStateChanged();
                return true;
            }

            return false;
        }

        private void EvaluatePerformanceAtTime(float timeSec)
        {
            string prevLyric = _state.CurrentLyricLine;
            if (_activeSong?.Lyrics != null && _activeSong.Lyrics.Count > 0)
            {
                string cur = _activeSong.Lyrics[0].Text;
                string next = _activeSong.Lyrics.Count > 1 ? _activeSong.Lyrics[1].Text : string.Empty;
                for (int i = 0; i < _activeSong.Lyrics.Count; i++)
                {
                    SingingLyricLine ln = _activeSong.Lyrics[i];
                    if (timeSec >= ln.StartSeconds && timeSec <= ln.EndSeconds)
                    {
                        cur = ln.Text;
                        next = (i + 1 < _activeSong.Lyrics.Count) ? _activeSong.Lyrics[i + 1].Text : string.Empty;
                        break;
                    }
                }
                _state.CurrentLyricLine = cur;
                _state.NextLyricLine = next;
            }

            AcousticSpeechFeatures vocalFeat = _activeVocalSamples != null && _activeVocalSamples.Length > 0
                ? AcousticFeatureExtractor.ExtractFromPcm(
                    _activeVocalSamples,
                    (int)(Math.Max(0f, timeSec) * _activeVocalSampleRate),
                    _activeVocalChannels,
                    _activeVocalSampleRate)
                : default;
            SpeechArticulationFrame acousticFrame = AcousticFeatureExtractor.EvaluateFrameFromAcoustics(in vocalFeat, _prevVocalRms, "happy");
            _prevVocalRms = vocalFeat.Rms;

            if (_activeTimeline != null && _activeTimeline.SampleAtWithConsonant(timeSec, out string vowel, out string consonant, out float weight, out string nextVowel))
            {
                float pulse = 0.85f + 0.15f * Mathf.Sin(timeSec * 11f);
                float finalWeight = Mathf.Clamp01(weight * pulse);
                _state.ActiveViseme = vowel ?? string.Empty;
                _state.ActiveVisemeWeight = finalWeight;
                _bridge?.SetSpeaking(true);

                ArticulationPhonemeClass cls = !string.IsNullOrEmpty(vowel) && weight > 0f
                    ? SpeechPhonemeCoarticulator.MapVisemeToken(vowel)
                    : SpeechPhonemeCoarticulator.MapVoiceVoxConsonant(consonant);
                ArticulationPhonemeClass nextCls = SpeechPhonemeCoarticulator.MapVisemeToken(nextVowel);
                SpeechArticulationFrame noteFrame = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(
                    cls,
                    Math.Max(finalWeight, 0.72f),
                    SpeechPhonemeCoarticulator.GetClassRoundness(nextCls),
                    SpeechPhonemeCoarticulator.GetClassOpenness(nextCls),
                    prosodyBoost01: 0.22f);
                SpeechArticulationFrame fused = _activeVocalSamples != null
                    ? SpeechPhonemeCoarticulator.FusePhonemeWithAcoustics(in noteFrame, in acousticFrame, acousticWeight01: 0.35f)
                    : noteFrame;
                _bridge?.SetSpeechArticulationTarget(in fused);
            }
            else
            {
                _state.ActiveViseme = string.Empty;
                _state.ActiveVisemeWeight = 0f;
                SpeechArticulationFrame restBreath = SpeechArticulationFrame.CreateBreathInhale(0.24f);
                _bridge?.SetSpeechArticulationTarget(in restBreath);
            }

            // Singing micro-expressions: upbeat softCatSmile or lullaby sleepyHalfLid
            if (_bridge != null && !IsAsmrHeadRestActive())
            {
                string micro = _activeSong != null && !string.IsNullOrEmpty(_activeSong.MicroExpressionName)
                    ? _activeSong.MicroExpressionName
                    : "softCatSmile";
                float exprWeight = 0.55f + 0.18f * Mathf.Sin(timeSec * 2.4f);
                _bridge.SetMicroExpression(micro, Mathf.Clamp01(exprWeight));
                if (string.Equals(micro, "sleepyHalfLid", StringComparison.OrdinalIgnoreCase))
                {
                    _bridge.SetMicroExpression("softCatSmile", 0.35f);
                }
            }

            if (!string.Equals(prevLyric, _state.CurrentLyricLine, StringComparison.Ordinal))
            {
                PublishStateChanged();
            }
        }

        private void HandleBargeInRequested(BargeInRequestedEvent _)
        {
            if (_state.IsSinging || _synthCts != null)
            {
                StopSingingInternal(clearBridgeSpeech: false, notify: true, reason: "Yielded to barge-in");
            }
        }

        private void StopSingingInternal(bool clearBridgeSpeech, bool notify, string reason = null)
        {
            if (_synthCts != null)
            {
                SafeExecution.TryBestEffort(() => _synthCts.Cancel());
                SafeExecution.TryBestEffort(() => _synthCts.Dispose());
                _synthCts = null;
            }

            if (_vocalAudioSource != null)
            {
                _vocalAudioSource.Stop();
                _vocalAudioSource.clip = null;
            }
            ReleaseActiveClip();

            bool wasSinging = _state.IsSinging;
            _state.IsSinging = false;
            _state.ActiveViseme = string.Empty;
            _state.ActiveVisemeWeight = 0f;
            _state.StatusMessage = string.IsNullOrWhiteSpace(reason) ? "Karaoke Ready" : reason;

            if (_bridge != null && wasSinging)
            {
                _bridge.SetMicroExpression("softCatSmile", 0f);
                _bridge.SetMicroExpression("sleepyHalfLid", 0f);
                if (clearBridgeSpeech && !_isTtsSpeakingProbe())
                {
                    _bridge.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
                    _bridge.SetSpeaking(false);
                }
            }

            if (notify)
            {
                PublishStateChanged();
            }
        }

        private void TrySyncSoundscapeTrack(string trackId)
        {
            if (_soundscapeMixer == null) return;
            if (string.Equals(trackId, MiyukiSoundscapeMixer.DanceIdolTrackId, StringComparison.OrdinalIgnoreCase))
            {
                _soundscapeMixer.EnsureDanceIdolTrackInPlaylist();
                _soundscapeMixer.SelectDanceIdolTrack(autoPlay: true, startSeconds: 0f);
                return;
            }

            _soundscapeMixer.SelectTrackById(trackId, autoPlay: true);
        }

        private bool IsAsmrHeadRestActive()
        {
            if (_bridge == null) return false;
            if (_bridge.ActivityController != null &&
                _bridge.ActivityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest)
            {
                return true;
            }
            return string.Equals(_bridge.CurrentGesture, "Desk_HeadRest_ASMR_Loop", StringComparison.OrdinalIgnoreCase);
        }

        private void EnsureVocalAudioSource()
        {
            if (_vocalAudioSource != null) return;
            _vocalHostGo = new GameObject("MiyukiSingingVocalAudio") { hideFlags = HideFlags.HideAndDontSave };
            if (_bridge != null) _vocalHostGo.transform.SetParent(_bridge.transform, false);
            _vocalAudioSource = _vocalHostGo.AddComponent<AudioSource>();
            _vocalAudioSource.playOnAwake = false;
            _vocalAudioSource.spatialBlend = 0f;
            _vocalAudioSource.volume = _vocalVolume;
        }

        private void ReleaseActiveClip()
        {
            _activeVocalSamples = null;
            _prevVocalRms = 0f;
            if (_activeVocalClip == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(_activeVocalClip);
            else UnityEngine.Object.DestroyImmediate(_activeVocalClip);
            _activeVocalClip = null;
        }

        private SingingSongPreset FindSong(string songId)
        {
            if (string.IsNullOrWhiteSpace(songId)) return null;
            for (int i = 0; i < _songs.Count; i++)
            {
                if (string.Equals(_songs[i].SongId, songId.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return _songs[i];
                }
            }
            return null;
        }

        private void UpsertSong(SingingSongPreset preset)
        {
            for (int i = 0; i < _songs.Count; i++)
            {
                if (string.Equals(_songs[i].SongId, preset.SongId, StringComparison.OrdinalIgnoreCase))
                {
                    _songs[i] = preset;
                    return;
                }
            }
            _songs.Add(preset);
        }

        private void SeedBundledSongs()
        {
            _songs.Clear();

            // 1. Crystal Idol Chorus (synced to Crystal Idol Groove)
            _songs.Add(new SingingSongPreset
            {
                SongId = CrystalIdolChorusId,
                Title = "Crystal Idol Chorus",
                SyncedTrackId = MiyukiSoundscapeMixer.DanceIdolTrackId,
                Bpm = 124f,
                MicroExpressionName = "softCatSmile",
                Lyrics = new List<SingingLyricLine>
                {
                    new SingingLyricLine { StartSeconds = 0.0f, EndSeconds = 2.6f, Text = "♪ Starlight shines across the frosted glass ♪" },
                    new SingingLyricLine { StartSeconds = 2.6f, EndSeconds = 5.2f, Text = "♪ Snowflakes dance to crystal melodies ♪" },
                    new SingingLyricLine { StartSeconds = 5.2f, EndSeconds = 8.0f, Text = "♪ Singing with you in the midnight glow ♪" }
                },
                Notes = new List<SingingNoteEvent>
                {
                    new SingingNoteEvent(0.00f, 0.45f, 72, "aa", "Star"),
                    new SingingNoteEvent(0.48f, 0.42f, 74, "ih", "light"),
                    new SingingNoteEvent(0.94f, 0.48f, 76, "aa", "shines"),
                    new SingingNoteEvent(1.45f, 0.50f, 79, "oh", "cross"),
                    new SingingNoteEvent(1.98f, 0.55f, 76, "aa", "glass"),
                    new SingingNoteEvent(2.60f, 0.46f, 74, "oh", "Snow"),
                    new SingingNoteEvent(3.10f, 0.44f, 72, "ee", "flakes"),
                    new SingingNoteEvent(3.58f, 0.50f, 74, "aa", "dance"),
                    new SingingNoteEvent(4.12f, 0.45f, 76, "ih", "crys"),
                    new SingingNoteEvent(4.60f, 0.55f, 79, "ee", "tal"),
                    new SingingNoteEvent(5.25f, 0.48f, 81, "ih", "Sing"),
                    new SingingNoteEvent(5.78f, 0.45f, 79, "ou", "you"),
                    new SingingNoteEvent(6.28f, 0.52f, 76, "ih", "mid"),
                    new SingingNoteEvent(6.85f, 0.95f, 72, "oh", "glow")
                }
            });

            // 2. Moonlit Lullaby (synced to Moonlit Study Rhodes)
            _songs.Add(new SingingSongPreset
            {
                SongId = MoonlitLullabyId,
                Title = "Moonlit Lullaby",
                SyncedTrackId = "proc_lofi_rhodes",
                Bpm = 82f,
                MicroExpressionName = "sleepyHalfLid",
                Lyrics = new List<SingingLyricLine>
                {
                    new SingingLyricLine { StartSeconds = 0.0f, EndSeconds = 3.2f, Text = "♪ Softly falls the quiet silver moon ♪" },
                    new SingingLyricLine { StartSeconds = 3.2f, EndSeconds = 6.4f, Text = "♪ Warm tea steams beside your study desk ♪" },
                    new SingingLyricLine { StartSeconds = 6.4f, EndSeconds = 9.4f, Text = "♪ Rest your eyes beneath the gentle snow ♪" }
                },
                Notes = new List<SingingNoteEvent>
                {
                    new SingingNoteEvent(0.00f, 0.72f, 67, "oh", "Soft"),
                    new SingingNoteEvent(0.76f, 0.68f, 69, "aa", "falls"),
                    new SingingNoteEvent(1.48f, 0.72f, 71, "ih", "sil"),
                    new SingingNoteEvent(2.24f, 0.90f, 72, "ou", "moon"),
                    new SingingNoteEvent(3.25f, 0.70f, 69, "oh", "Warm"),
                    new SingingNoteEvent(4.00f, 0.68f, 67, "ee", "tea"),
                    new SingingNoteEvent(4.72f, 0.72f, 64, "ih", "side"),
                    new SingingNoteEvent(5.48f, 0.85f, 67, "ee", "desk"),
                    new SingingNoteEvent(6.45f, 0.75f, 69, "ee", "Rest"),
                    new SingingNoteEvent(7.25f, 0.72f, 67, "aa", "eyes"),
                    new SingingNoteEvent(8.02f, 1.25f, 64, "oh", "snow")
                }
            });
        }

        private static List<string> ExtractVowelsFromText(string text)
        {
            var vowels = new List<string>();
            if (string.IsNullOrEmpty(text)) return vowels;
            string lower = text.ToLowerInvariant();
            for (int i = 0; i < lower.Length; i++)
            {
                char ch = lower[i];
                if (ch == 'a') vowels.Add("aa");
                else if (ch == 'i' || ch == 'y') vowels.Add("ih");
                else if (ch == 'u') vowels.Add("ou");
                else if (ch == 'e') vowels.Add("ee");
                else if (ch == 'o') vowels.Add("oh");
            }
            return vowels;
        }

        private void PublishStateChanged()
        {
            _eventBus?.Publish(new SingingStateChangedEvent(
                _state.IsSinging,
                _state.ActiveSongId,
                _state.CurrentLyricLine,
                _state.StatusMessage));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _eventBus?.Unsubscribe<BargeInRequestedEvent>(HandleBargeInRequested);
            StopSingingInternal(clearBridgeSpeech: true, notify: false);
            if (_vocalHostGo != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_vocalHostGo);
                else UnityEngine.Object.DestroyImmediate(_vocalHostGo);
                _vocalHostGo = null;
                _vocalAudioSource = null;
            }
            if (_ownsBackend && _backend is IDisposable disp)
            {
                disp.Dispose();
            }
        }
    }
}
