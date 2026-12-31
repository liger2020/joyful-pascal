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
using JoyfulPascal.Desktop.Desktop;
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
            return await SynthesizeV2Async(song, loopbackEndpointUrl, null, 1.0f, ct).ConfigureAwait(false);
        }

        public async Task<SingingSynthesisResult> TryLoopbackOnlyAsync(
            SingingSongPreset song,
            string loopbackEndpointUrl,
            SingingV2Preferences prefs,
            float tempoScale,
            CancellationToken ct)
        {
            if (song == null || string.IsNullOrWhiteSpace(loopbackEndpointUrl)) return null;
            SingingV2Preferences safePrefs = prefs != null ? prefs.Clone() : new SingingV2Preferences();
            safePrefs.Sanitize();
            if (!SingingVoiceProfileGuard.ValidateSynthesisRequest(safePrefs.voiceProfileId, null, null, out _)) return null;
            if (!LoopbackUrlValidator.IsValidLoopbackUrl(loopbackEndpointUrl) ||
                !SingingVoiceProfileGuard.ValidateLoopbackEndpointUrl(loopbackEndpointUrl, out _))
            {
                return null;
            }
            return await TryLoopbackSynthesizeAsync(song, loopbackEndpointUrl.Trim(), safePrefs, tempoScale, ct).ConfigureAwait(false);
        }

        public async Task<SingingSynthesisResult> SynthesizeV2Async(
            SingingSongPreset song,
            string loopbackEndpointUrl,
            SingingV2Preferences prefs,
            float tempoScale,
            CancellationToken ct)
        {
            if (song == null)
            {
                return new SingingSynthesisResult { Success = false, Detail = "No song preset supplied." };
            }

            SingingV2Preferences safePrefs = prefs != null ? prefs.Clone() : new SingingV2Preferences();
            safePrefs.Sanitize();

            if (!SingingVoiceProfileGuard.ValidateSynthesisRequest(safePrefs.voiceProfileId, null, null, out string reject))
            {
                return new SingingSynthesisResult { Success = false, Detail = reject };
            }

            if (!string.IsNullOrWhiteSpace(loopbackEndpointUrl) &&
                LoopbackUrlValidator.IsValidLoopbackUrl(loopbackEndpointUrl) &&
                SingingVoiceProfileGuard.ValidateLoopbackEndpointUrl(loopbackEndpointUrl, out _))
            {
                SingingSynthesisResult ext = await TryLoopbackSynthesizeAsync(
                    song, loopbackEndpointUrl.Trim(), safePrefs, tempoScale, ct).ConfigureAwait(false);
                if (ext != null && ext.Success)
                {
                    return ext;
                }
            }

            return SynthesizeOfflineV2(song, safePrefs, DefaultSampleRate, tempoScale, out _);
        }

        /// <summary>
        /// Renders Feature #9 (U9) SVS 2.0 4-formant + consonant + breath + sequential 1..3-voice Squad Harmony PCM.
        /// </summary>
        public static SingingSynthesisResult SynthesizeOfflineV2(
            SingingSongPreset song,
            SingingV2Preferences prefs,
            int sampleRate,
            float tempoScale,
            out List<SingingCompiledSlice> compiledSlices)
        {
            compiledSlices = new List<SingingCompiledSlice>();
            if (song == null || song.Notes == null || song.Notes.Count == 0)
            {
                return new SingingSynthesisResult { Success = false, Detail = "Song preset contains no notes." };
            }

            List<SingingScoreNoteInput> inputs = BuildScoreInputs(song);
            SingingV2SynthesisOutput output = SingingV2Synthesizer.SynthesizeSequentialHarmony(
                inputs,
                prefs,
                sampleRate,
                tempoScale);
            if (!output.Success)
            {
                return new SingingSynthesisResult { Success = false, Detail = output.Detail };
            }

            compiledSlices = output.CompiledSlices;
            PhonemeVisemeTimeline timeline = BuildTimelineFromCompiledSlices(compiledSlices, output.TotalDurationSeconds);
            return new SingingSynthesisResult
            {
                Success = true,
                Samples = output.Samples,
                SampleRate = output.SampleRate,
                Channels = output.Channels,
                Timeline = timeline,
                UsedExternalBackend = false,
                Detail = output.Detail
            };
        }

        internal static List<SingingScoreNoteInput> BuildScoreInputs(SingingSongPreset song)
        {
            var inputs = new List<SingingScoreNoteInput>(song?.Notes?.Count ?? 0);
            if (song?.Notes == null) return inputs;
            for (int i = 0; i < song.Notes.Count; i++)
            {
                SingingNoteEvent n = song.Notes[i];
                inputs.Add(new SingingScoreNoteInput(n.StartSeconds, n.DurationSeconds, n.MidiNote, n.Vowel, n.Syllable, 0.86f));
            }
            return inputs;
        }

        internal static PhonemeVisemeTimeline BuildTimelineFromCompiledSlices(
            List<SingingCompiledSlice> compiled,
            float totalDurationSeconds)
        {
            if (compiled == null || compiled.Count == 0) return PhonemeVisemeTimeline.Empty;
            var slices = new List<PhonemeVisemeSlice>(compiled.Count);
            for (int i = 0; i < compiled.Count; i++)
            {
                SingingCompiledSlice sl = compiled[i];
                slices.Add(new PhonemeVisemeSlice(
                    sl.StartSeconds,
                    sl.EndSeconds,
                    sl.VowelToken,
                    sl.Weight01,
                    sl.ConsonantToken));
            }
            return new PhonemeVisemeTimeline(slices, Math.Max(totalDurationSeconds, 0.5f));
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
            SingingV2Preferences prefs,
            float tempoScale,
            CancellationToken ct)
        {
            if (_disposed) return null;
            SingingV2Preferences safePrefs = prefs != null ? prefs.Clone() : new SingingV2Preferences();
            safePrefs.Sanitize();
            if (!SingingVoiceProfileGuard.ValidateSynthesisRequest(safePrefs.voiceProfileId, null, null, out _) ||
                !LoopbackUrlValidator.IsValidLoopbackUrl(endpointUrl) ||
                !SingingVoiceProfileGuard.ValidateLoopbackEndpointUrl(endpointUrl, out _))
            {
                return null;
            }
            try
            {
                var lyricLines = new List<object>(song.Lyrics.Count);
                for (int i = 0; i < song.Lyrics.Count; i++) lyricLines.Add(song.Lyrics[i].Text);

                string json = MiniJson.Serialize(new Dictionary<string, object>
                {
                    { "songId", song.SongId },
                    { "title", song.Title },
                    { "bpm", song.Bpm },
                    { "lyrics", lyricLines },
                    { "voiceProfileId", safePrefs.voiceProfileId },
                    { "harmonyVoices", safePrefs.harmonyVoices },
                    { "harmonyInterval", safePrefs.harmonyInterval },
                    { "timbrePreset", safePrefs.timbrePreset },
                    { "tempoScale", Math.Clamp(tempoScale, 0.50f, 1.50f) }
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

                List<SingingCompiledSlice> compiled = SingingScoreCompiler.CompileScore(BuildScoreInputs(song), tempoScale);
                float dur = samples.Length / (float)Math.Max(1, Math.Max(1, channels) * Math.Max(8000, rate));
                return new SingingSynthesisResult
                {
                    Success = true,
                    Samples = samples,
                    SampleRate = rate,
                    Channels = channels,
                    Timeline = BuildTimelineFromCompiledSlices(compiled, dur),
                    UsedExternalBackend = true,
                    Detail = $"Loopback Neural SVS 2.0 ({safePrefs.harmonyVoices}v)"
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
        public const float LoopbackNeuralVramEstimateGb = 0.55f;
        private const int DuetRingCapacity = 640; // 40 ms @ 16 kHz, strictly RAM-only

        private sealed class PendingVocalActivation
        {
            public readonly long Generation;
            public readonly SingingSongPreset Song;
            public readonly SingingSynthesisResult Result;
            public readonly List<SingingCompiledSlice> CompiledSlices;
            public readonly bool SyncBackingTrack;
            public readonly int SequentialVoicesRendered;

            public PendingVocalActivation(
                long generation,
                SingingSongPreset song,
                SingingSynthesisResult result,
                List<SingingCompiledSlice> compiledSlices,
                bool syncBackingTrack,
                int sequentialVoicesRendered)
            {
                Generation = generation;
                Song = song;
                Result = result;
                CompiledSlices = compiledSlices;
                SyncBackingTrack = syncBackingTrack;
                SequentialVoicesRendered = sequentialVoicesRendered;
            }
        }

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
        private readonly IGpuVramBudgetScheduler _vramScheduler;
        private readonly CharacterRosterService _rosterService;
        private readonly ISingingV2Storage _storage;
        private readonly ISystemClock _clock;
        private readonly List<SingingSongPreset> _songs = new List<SingingSongPreset>(4);
        private readonly SingingState _state = new SingingState();
        private readonly object _duetRamGate = new object();
        private readonly float[] _duetPcmRing = new float[DuetRingCapacity];
        private readonly float[] _duetLinearScratch = new float[DuetRingCapacity];

        private SingingV2Preferences _v2Prefs = new SingingV2Preferences();
        private VocalDuetCoachFeedback _lastDuetFeedback = new VocalDuetCoachFeedback();
        private int _duetRingWritePos;
        private int _duetRingFilled;
        private int _duetSamplesSinceEval;
        private double _lastDuetPublishSec = -1.0;
        private int _sequentialVoicesRendered = 1;
        private int _drivenBackupDancerSlots;
        private float _activeTempoScale = 1.0f;

        private GameObject _vocalHostGo;
        private AudioSource _vocalAudioSource;
        private AudioClip _activeVocalClip;
        private float[] _activeVocalSamples;
        private int _activeVocalChannels = 1;
        private int _activeVocalSampleRate = 24000;
        private float _prevVocalRms;
        private SingingSongPreset _activeSong;
        private PhonemeVisemeTimeline _activeTimeline = PhonemeVisemeTimeline.Empty;
        private List<SingingCompiledSlice> _activeCompiledSlices = new List<SingingCompiledSlice>();
        private SpeechArticulationFrame _lastCoupledArticulationFrame;
        private string _loopbackEndpointUrl = string.Empty;
        private float _vocalVolume = 0.80f;
        private CancellationTokenSource _synthCts;
        private long _synthesisGeneration;
        private PendingVocalActivation _pendingActivation;
        private volatile bool _isSynthesizing;
        private bool _disposed;

        public MiyukiSingingService(
            MiyukiUnityBridge bridge,
            MiyukiSoundscapeMixer soundscapeMixer = null,
            DesktopVoiceManager voiceManager = null,
            CompanionEventBus eventBus = null,
            ISingingSynthesisBackend synthesisBackend = null,
            Func<bool> isTtsSpeakingProbe = null,
            IGpuVramBudgetScheduler vramScheduler = null,
            CharacterRosterService rosterService = null,
            ISingingV2Storage storage = null,
            ISystemClock clock = null)
        {
            _bridge = bridge;
            _soundscapeMixer = soundscapeMixer;
            _voiceManager = voiceManager;
            _eventBus = eventBus;
            _backend = synthesisBackend ?? new FormantSingingSynthesisBackend();
            _ownsBackend = synthesisBackend == null;
            _isTtsSpeakingProbe = isTtsSpeakingProbe ?? (() => _voiceManager != null && _voiceManager.IsSpeaking);
            _vramScheduler = vramScheduler;
            _rosterService = rosterService;
            _storage = storage;
            _clock = clock ?? new SystemClock();

            if (_storage != null)
            {
                SingingV2Preferences loaded = _storage.LoadSingingV2Preferences();
                if (loaded != null)
                {
                    _v2Prefs = loaded.Clone();
                    _v2Prefs.Sanitize();
                    if (!string.IsNullOrEmpty(_v2Prefs.loopbackSvsUrl) &&
                        LoopbackUrlValidator.IsValidLoopbackUrl(_v2Prefs.loopbackSvsUrl) &&
                        SingingVoiceProfileGuard.ValidateLoopbackEndpointUrl(_v2Prefs.loopbackSvsUrl, out _))
                    {
                        _loopbackEndpointUrl = _v2Prefs.loopbackSvsUrl;
                    }
                    else
                    {
                        _v2Prefs.loopbackSvsUrl = string.Empty;
                    }
                }
            }
            else
            {
                _v2Prefs.Sanitize();
            }

            SeedBundledSongs();
            _activeSong = _songs[0];
            _state.ActiveSongId = _activeSong.SongId;
            _state.ActiveSongTitle = _activeSong.Title;
            _state.CurrentLyricLine = _activeSong.Lyrics.Count > 0 ? _activeSong.Lyrics[0].Text : string.Empty;

            _eventBus?.Subscribe<BargeInRequestedEvent>(HandleBargeInRequested);
        }

        public SingingState State => _state;
        public SingingV2Preferences V2Preferences => _v2Prefs.Clone();
        public VocalDuetCoachFeedback LastDuetFeedback => _lastDuetFeedback;
        public SpeechArticulationFrame LastCoupledArticulationFrame => _lastCoupledArticulationFrame;
        public IReadOnlyList<SingingCompiledSlice> ActiveCompiledSlices => _activeCompiledSlices;
        public int SequentialVoicesRendered => _sequentialVoicesRendered;
        public bool IsSynthesizing => _isSynthesizing;
        public string EngineBadge => !string.IsNullOrEmpty(_loopbackEndpointUrl)
            ? (_state.UsedExternalBackend ? "Loopback Slot-3 (0.55 GB)" : "Loopback -> Offline SVS 2.0")
            : $"Offline SVS 2.0 ({_v2Prefs.harmonyVoices}v · 0 MB VRAM)";
        public IReadOnlyList<SingingSongPreset> Songs => _songs;
        public bool IsSinging => _state.IsSinging;
        public float ActiveSongBpm => _activeSong != null && _activeSong.Bpm > 10f ? _activeSong.Bpm * _activeTempoScale : 120f;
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
                _v2Prefs.loopbackSvsUrl = string.Empty;
                PersistV2Preferences();
                PublishV2StateChanged();
                return true;
            }
            if (!LoopbackUrlValidator.IsValidLoopbackUrl(url) ||
                !SingingVoiceProfileGuard.ValidateLoopbackEndpointUrl(url, out _))
            {
                return false;
            }
            string clean = url.Trim();
            _loopbackEndpointUrl = clean;
            _v2Prefs.loopbackSvsUrl = clean;
            PersistV2Preferences();
            PublishV2StateChanged();
            return true;
        }

        public void SetHarmonyVoices(int voices)
        {
            int clamped = Math.Clamp(voices, 1, 3);
            if (_v2Prefs.harmonyVoices == clamped) return;
            _v2Prefs.harmonyVoices = clamped;
            if (clamped < 2) ClearBackupDancerSlotLipSync();
            PersistV2Preferences();
            PublishV2StateChanged();
            if (_state.IsSinging && _activeSong != null)
            {
                StartSinging(_activeSong.SongId, syncBackingTrack: false, tempoScale: _activeTempoScale);
            }
        }

        public void SetHarmonyInterval(SingingHarmonyInterval interval)
        {
            string str = SingingV2Solver.ToIntervalString(interval);
            if (string.Equals(_v2Prefs.harmonyInterval, str, StringComparison.Ordinal)) return;
            _v2Prefs.harmonyInterval = str;
            PersistV2Preferences();
            PublishV2StateChanged();
            if (_state.IsSinging && _v2Prefs.harmonyVoices >= 2 && _activeSong != null)
            {
                StartSinging(_activeSong.SongId, syncBackingTrack: false, tempoScale: _activeTempoScale);
            }
        }

        public void SetTimbrePreset(SingingTimbrePreset timbre)
        {
            string str = SingingV2Solver.ToTimbreString(timbre);
            if (string.Equals(_v2Prefs.timbrePreset, str, StringComparison.Ordinal)) return;
            _v2Prefs.timbrePreset = str;
            PersistV2Preferences();
            PublishV2StateChanged();
            if (_state.IsSinging && _activeSong != null)
            {
                StartSinging(_activeSong.SongId, syncBackingTrack: false, tempoScale: _activeTempoScale);
            }
        }

        public void SetVibratoDepthCents(float depthCents)
        {
            float clamped = float.IsFinite(depthCents) ? Math.Clamp(depthCents, 0f, 45f) : 24f;
            _v2Prefs.vibratoDepthCents = clamped;
            PersistV2Preferences();
            PublishV2StateChanged();
        }

        public void SetBreathiness(float breathiness01)
        {
            float clamped = float.IsFinite(breathiness01) ? Math.Clamp(breathiness01, 0f, 0.75f) : 0.25f;
            _v2Prefs.breathiness01 = clamped;
            PersistV2Preferences();
            PublishV2StateChanged();
        }

        public void SetDuetCoachOptIn(bool enabled)
        {
            _v2Prefs.duetCoachOptIn = enabled;
            if (!enabled)
            {
                PurgeDuetCoachRam();
            }
            PersistV2Preferences();
            PublishV2StateChanged();
        }

        public void SetDuetHarmonyTarget(SingingHarmonyInterval interval)
        {
            SingingHarmonyInterval safe = interval == SingingHarmonyInterval.Fifth
                ? SingingHarmonyInterval.Fifth
                : SingingHarmonyInterval.Third;
            _v2Prefs.duetHarmonyTarget = SingingV2Solver.ToIntervalString(safe);
            PersistV2Preferences();
            PublishV2StateChanged();
        }

        public bool SetVoiceProfileId(string profileId)
        {
            if (!SingingVoiceProfileGuard.IsAuthorizedProfile(profileId))
            {
                return false;
            }
            _v2Prefs.voiceProfileId = SingingVoiceProfileGuard.NormalizeAuthorizedProfile(profileId);
            PersistV2Preferences();
            PublishV2StateChanged();
            return true;
        }

        /// <summary>
        /// Immediately zeroes transient Live Vocal Duet Coach PCM RAM buffers and clears feedback.
        /// </summary>
        public void PurgeDuetCoachRam()
        {
            lock (_duetRamGate)
            {
                Array.Clear(_duetPcmRing, 0, _duetPcmRing.Length);
                Array.Clear(_duetLinearScratch, 0, _duetLinearScratch.Length);
                _duetRingWritePos = 0;
                _duetRingFilled = 0;
                _duetSamplesSinceEval = 0;
                _lastDuetPublishSec = -1.0;
            }
            _lastDuetFeedback = new VocalDuetCoachFeedback();
        }

        /// <summary>
        /// Ingests a live RAM-only 16 kHz microphone window from FullDuplexVoiceService when Duet Coach is opted in.
        /// Zero audio is persisted; suppressed immediately during ASMR Head-Rest or when not singing.
        /// </summary>
        public void IngestLiveDuetMicPcm(float[] monoSamples, int length, int sampleRate)
        {
            if (_disposed || !_v2Prefs.duetCoachOptIn || !_state.IsSinging) return;
            if (IsAsmrHeadRestActive())
            {
                PurgeDuetCoachRam();
                _lastDuetFeedback = new VocalDuetCoachFeedback
                {
                    IsActive = false,
                    SuppressedByAsmr = true,
                    CoachingCue = "Duet Coach paused during ASMR Rest"
                };
                PublishV2StateChanged();
                return;
            }
            if (monoSamples == null || length <= 0 || sampleRate < 8000) return;

            int count = Math.Min(length, monoSamples.Length);
            int evalLength = 0;
            float[] evalSnapshot = null;
            bool shouldPublish = false;
            double now = _clock.RealtimeSinceStartup;

            lock (_duetRamGate)
            {
                for (int i = 0; i < count; i++)
                {
                    float s = monoSamples[i];
                    _duetPcmRing[_duetRingWritePos] = float.IsFinite(s) ? s : 0f;
                    _duetRingWritePos = (_duetRingWritePos + 1) % DuetRingCapacity;
                    if (_duetRingFilled < DuetRingCapacity) _duetRingFilled++;
                }
                _duetSamplesSinceEval += count;
                if (_duetRingFilled >= 512 && _duetSamplesSinceEval >= 320)
                {
                    _duetSamplesSinceEval = 0;
                    evalLength = _duetRingFilled;
                    int oldest = (_duetRingWritePos - evalLength + DuetRingCapacity) % DuetRingCapacity;
                    for (int i = 0; i < evalLength; i++)
                    {
                        _duetLinearScratch[i] = _duetPcmRing[(oldest + i) % DuetRingCapacity];
                    }
                    evalSnapshot = new float[evalLength];
                    Array.Copy(_duetLinearScratch, 0, evalSnapshot, 0, evalLength);
                    if (_lastDuetPublishSec < 0.0 || (now - _lastDuetPublishSec) >= 0.08)
                    {
                        _lastDuetPublishSec = now;
                        shouldPublish = true;
                    }
                }
            }

            if (evalSnapshot == null || evalLength < 512) return;

            int activeMidi = ResolveActiveMelodyMidiAtTime(_state.ElapsedSeconds);
            SingingHarmonyInterval duetInt = SingingV2Solver.ParseInterval(_v2Prefs.duetHarmonyTarget);
            VocalDuetCoachFeedback fb = VocalDuetCoachEvaluator.EvaluateDuetFrame(
                evalSnapshot,
                0,
                evalLength,
                sampleRate,
                activeMidi,
                duetInt,
                isAsmrActive: false);
            Array.Clear(evalSnapshot, 0, evalSnapshot.Length);

            if (_disposed || !_v2Prefs.duetCoachOptIn || !_state.IsSinging || IsAsmrHeadRestActive())
            {
                return;
            }
            _lastDuetFeedback = fb;
            if (shouldPublish)
            {
                PublishV2StateChanged();
            }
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
            return StartSinging(songId, syncBackingTrack, tempoScale: 1.0f);
        }

        public bool StartSinging(string songId, bool syncBackingTrack, float tempoScale)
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

            if (!SingingVoiceProfileGuard.ValidateSynthesisRequest(_v2Prefs.voiceProfileId, null, null, out string rejectReason))
            {
                _state.StatusMessage = rejectReason;
                PublishStateChanged();
                return false;
            }

            if (!string.IsNullOrWhiteSpace(songId))
            {
                SingingSongPreset found = FindSong(songId);
                if (found != null)
                {
                    _activeSong = found;
                    _state.ActiveSongId = found.SongId;
                    _state.ActiveSongTitle = found.Title;
                    _state.CurrentLyricLine = found.Lyrics.Count > 0 ? found.Lyrics[0].Text : string.Empty;
                    _state.NextLyricLine = found.Lyrics.Count > 1 ? found.Lyrics[1].Text : string.Empty;
                }
            }
            _activeSong ??= _songs[0];

            StopSingingInternal(clearBridgeSpeech: false, notify: false);

            _activeTempoScale = float.IsFinite(tempoScale) ? Math.Clamp(tempoScale, 0.50f, 1.50f) : 1.0f;
            long gen = Interlocked.Increment(ref _synthesisGeneration);
            SingingV2Preferences prefsSnapshot = _v2Prefs.Clone();
            prefsSnapshot.Sanitize();
            string loopbackUrlSnapshot = _loopbackEndpointUrl;

            // Offline Solo1 at 1.0x runs synchronously (<5 ms, 0 MB VRAM) preserving immediate ActiveVocalClip availability.
            // Multi-voice Squad Harmony (2-3v) or loopback neural SVS runs off-main-thread and marshals AudioClip.Create in Tick().
            bool isOfflineSoloFastPath = string.IsNullOrEmpty(loopbackUrlSnapshot) &&
                                         _backend is FormantSingingSynthesisBackend &&
                                         prefsSnapshot.harmonyVoices <= 1 &&
                                         Math.Abs(_activeTempoScale - 1.0f) < 0.001f;
            if (isOfflineSoloFastPath)
            {
                SingingSynthesisResult synthResult = FormantSingingSynthesisBackend.SynthesizeOfflineV2(
                    _activeSong,
                    prefsSnapshot,
                    FormantSingingSynthesisBackend.DefaultSampleRate,
                    _activeTempoScale,
                    out List<SingingCompiledSlice> compiledSlices);
                return ActivateSynthesizedVocal(_activeSong, synthResult, compiledSlices, syncBackingTrack, prefsSnapshot.harmonyVoices);
            }

            _synthCts?.Cancel();
            _synthCts?.Dispose();
            _synthCts = new CancellationTokenSource();
            _isSynthesizing = true;
            _state.StatusMessage = !string.IsNullOrEmpty(loopbackUrlSnapshot)
                ? $"Synthesizing {_activeSong.Title} (Loopback Slot-3)..."
                : $"Synthesizing {_activeSong.Title} ({prefsSnapshot.harmonyVoices}v Harmony)...";
            PublishStateChanged();
            PublishV2StateChanged();

            StartSingingAsync(_activeSong, prefsSnapshot, loopbackUrlSnapshot, _activeTempoScale, syncBackingTrack, gen, _synthCts.Token)
                .SafeFireAndForget("MiyukiSingingService.StartSingingAsync");
            return true;
        }

        private async Task StartSingingAsync(
            SingingSongPreset song,
            SingingV2Preferences prefsSnapshot,
            string loopbackUrlSnapshot,
            float tempoScale,
            bool syncBackingTrack,
            long gen,
            CancellationToken ct)
        {
            SingingSynthesisResult result = null;
            List<SingingCompiledSlice> compiledSlices = null;
            try
            {
                bool useLoopback = !string.IsNullOrEmpty(loopbackUrlSnapshot) &&
                                   LoopbackUrlValidator.IsValidLoopbackUrl(loopbackUrlSnapshot) &&
                                   SingingVoiceProfileGuard.ValidateLoopbackEndpointUrl(loopbackUrlSnapshot, out _);

                if (useLoopback)
                {
                    // Acquire Slot-3 VRAM lease strictly around loopback HTTP call; release immediately BEFORE any CPU fallback!
                    if (_vramScheduler != null)
                    {
                        using IVramLease slot3Lease = await _vramScheduler.AcquireSlot3BurstAsync(
                            "SingingSvs2",
                            LoopbackNeuralVramEstimateGb,
                            VramLeasePriority.High,
                            ct).ConfigureAwait(false);

                        if (_backend is FormantSingingSynthesisBackend fmtBackend)
                        {
                            result = await fmtBackend.TryLoopbackOnlyAsync(song, loopbackUrlSnapshot, prefsSnapshot, tempoScale, ct)
                                .ConfigureAwait(false);
                        }
                        else
                        {
                            result = await _backend.SynthesizeAsync(song, loopbackUrlSnapshot, ct).ConfigureAwait(false);
                        }
                    }
                    else if (_backend is FormantSingingSynthesisBackend fmtBackendNoSched)
                    {
                        result = await fmtBackendNoSched.TryLoopbackOnlyAsync(song, loopbackUrlSnapshot, prefsSnapshot, tempoScale, ct)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        result = await _backend.SynthesizeAsync(song, loopbackUrlSnapshot, ct).ConfigureAwait(false);
                    }

                    // If loopback server was offline/failed and using default backend, run pure-CPU fallback OUTSIDE Slot-3 lease
                    if ((result == null || !result.Success) && _backend is FormantSingingSynthesisBackend)
                    {
                        ct.ThrowIfCancellationRequested();
                        result = FormantSingingSynthesisBackend.SynthesizeOfflineV2(
                            song,
                            prefsSnapshot,
                            FormantSingingSynthesisBackend.DefaultSampleRate,
                            tempoScale,
                            out compiledSlices);
                    }
                    else
                    {
                        compiledSlices = SingingScoreCompiler.CompileScore(
                            FormantSingingSynthesisBackend.BuildScoreInputs(song),
                            tempoScale);
                    }
                }
                else if (_backend is FormantSingingSynthesisBackend)
                {
                    // Pure-CPU offline SVS 2.0 multi-voice harmony: 0 MB GPU VRAM (never parks Slot 2!)
                    (SingingSynthesisResult res, List<SingingCompiledSlice> sl) = await Task.Run(() =>
                    {
                        ct.ThrowIfCancellationRequested();
                        SingingSynthesisResult r = FormantSingingSynthesisBackend.SynthesizeOfflineV2(
                            song,
                            prefsSnapshot,
                            FormantSingingSynthesisBackend.DefaultSampleRate,
                            tempoScale,
                            out List<SingingCompiledSlice> slices);
                        return (r, slices);
                    }, ct).ConfigureAwait(false);
                    result = res;
                    compiledSlices = sl;
                }
                else
                {
                    // Injected test/custom backend (no loopback URL) enters synchronously up to its first await
                    result = await _backend.SynthesizeAsync(song, loopbackUrlSnapshot, ct).ConfigureAwait(false);
                    compiledSlices = SingingScoreCompiler.CompileScore(
                        FormantSingingSynthesisBackend.BuildScoreInputs(song),
                        tempoScale);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                result = new SingingSynthesisResult { Success = false, Detail = $"Synthesis failed: {ex.Message}" };
            }
            finally
            {
                if (Interlocked.Read(ref _synthesisGeneration) == gen)
                {
                    _isSynthesizing = false;
                }
            }

            if (_disposed || ct.IsCancellationRequested || Interlocked.Read(ref _synthesisGeneration) != gen)
            {
                return;
            }

            // Marshal AudioClip.Create / SetData / Play (or failure state notification) strictly back to Unity's main thread inside Tick(dt).
            Interlocked.Exchange(
                ref _pendingActivation,
                new PendingVocalActivation(gen, song, result, compiledSlices, syncBackingTrack, prefsSnapshot.harmonyVoices));
        }

        /// <summary>
        /// Drains any completed background synthesis result onto Unity's main thread (called automatically by Tick).
        /// </summary>
        public bool TryDrainPendingActivation()
        {
            PendingVocalActivation pending = Interlocked.Exchange(ref _pendingActivation, null);
            if (pending == null) return false;
            if (_disposed || pending.Generation != Interlocked.Read(ref _synthesisGeneration)) return false;
            if (IsAsmrHeadRestActive())
            {
                _state.StatusMessage = "Singing paused during ASMR Head-Rest";
                PublishStateChanged();
                PublishV2StateChanged();
                return false;
            }
            if (_isTtsSpeakingProbe())
            {
                _state.IsPausedForSpeech = true;
                _state.StatusMessage = "Yielded to active voice reply";
                PublishStateChanged();
                PublishV2StateChanged();
                return false;
            }
            return ActivateSynthesizedVocal(
                pending.Song,
                pending.Result,
                pending.CompiledSlices,
                pending.SyncBackingTrack,
                pending.SequentialVoicesRendered);
        }

        private bool ActivateSynthesizedVocal(
            SingingSongPreset song,
            SingingSynthesisResult synth,
            List<SingingCompiledSlice> compiledSlices,
            bool syncBackingTrack,
            int sequentialVoices)
        {
            if (synth == null || !synth.Success || synth.Samples == null || synth.Samples.Length == 0)
            {
                _state.StatusMessage = synth?.Detail ?? "Vocal synthesis failed";
                PublishStateChanged();
                PublishV2StateChanged();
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

            _activeCompiledSlices = compiledSlices ?? SingingScoreCompiler.CompileScore(
                FormantSingingSynthesisBackend.BuildScoreInputs(song),
                _activeTempoScale);
            _activeTimeline = synth.Timeline ?? PhonemeVisemeTimeline.Empty;
            _sequentialVoicesRendered = Math.Clamp(sequentialVoices, 1, 3);
            _state.IsSinging = true;
            _state.IsPausedForSpeech = false;
            _state.ActiveSongId = song.SongId;
            _state.ActiveSongTitle = song.Title;
            _state.ElapsedSeconds = 0f;
            _state.DurationSeconds = Math.Max(_activeTimeline.TotalDurationSeconds, _activeVocalClip.length);
            _state.UsedExternalBackend = synth.UsedExternalBackend;
            _state.StatusMessage = _sequentialVoicesRendered > 1
                ? $"Singing: {song.Title} ({_sequentialVoicesRendered}v Harmony)"
                : $"Singing: {song.Title}";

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
            PublishV2StateChanged();
            return true;
        }

        public void StopSinging(string reason = null)
        {
            StopSingingInternal(clearBridgeSpeech: true, notify: true, reason: reason);
        }

        public void Tick(float deltaTime)
        {
            if (_disposed) return;

            TryDrainPendingActivation();
            if (!_state.IsSinging) return;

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
            float scoreTimeSec = timeSec * _activeTempoScale;
            if (_activeSong?.Lyrics != null && _activeSong.Lyrics.Count > 0)
            {
                string cur = _activeSong.Lyrics[0].Text;
                string next = _activeSong.Lyrics.Count > 1 ? _activeSong.Lyrics[1].Text : string.Empty;
                for (int i = 0; i < _activeSong.Lyrics.Count; i++)
                {
                    SingingLyricLine ln = _activeSong.Lyrics[i];
                    if (scoreTimeSec >= ln.StartSeconds && scoreTimeSec <= ln.EndSeconds)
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

            bool asmrActive = IsAsmrHeadRestActive();
            bool hasCompiledSlice = TryFindCompiledSliceAtTime(timeSec, out SingingCompiledSlice activeSlice);
            float vibSig = 0f;
            float vibEnv = 0f;
            float leadVibRateHz = SingingV2Solver.ResolveLeadVibratoRateHz(SingingV2Solver.ParseTimbre(_v2Prefs.timbrePreset));
            if (hasCompiledSlice && !activeSlice.IsBreathInhale && !activeSlice.IsConsonantOnset)
            {
                SingingV2Solver.EvaluateInstantaneousPitchHz(
                    activeSlice.MidiNote,
                    activeSlice.PrevMidiNote,
                    activeSlice.IsLegatoFromPrev,
                    Math.Max(0f, timeSec - activeSlice.StartSeconds),
                    _v2Prefs.vibratoDepthCents,
                    leadVibRateHz,
                    0f,
                    out vibSig,
                    out vibEnv);
            }

            string slotViseme = string.Empty;
            float slotWeight = 0f;

            if (_activeTimeline != null && _activeTimeline.SampleAtWithConsonant(timeSec, out string vowel, out string consonant, out float weight, out string nextVowel))
            {
                bool isBreathSlice = hasCompiledSlice && activeSlice.IsBreathInhale ||
                                     string.Equals(consonant, "breath", StringComparison.OrdinalIgnoreCase);
                float pulse = 0.85f + 0.15f * Mathf.Sin(timeSec * 11f);
                float finalWeight = Mathf.Clamp01(weight * pulse);
                string displayViseme = !string.IsNullOrEmpty(vowel) ? vowel : (nextVowel ?? string.Empty);
                _state.ActiveViseme = isBreathSlice ? string.Empty : displayViseme;
                _state.ActiveVisemeWeight = isBreathSlice ? 0f : finalWeight;
                _bridge?.SetSpeaking(true);

                SpeechArticulationFrame coupled;
                if (isBreathSlice)
                {
                    SpeechArticulationFrame breathBase = SpeechArticulationFrame.CreateBreathInhale(Math.Clamp(weight, 0.30f, 0.55f));
                    coupled = SingingArticulationCoupler.ApplySingingExpression(
                        in breathBase,
                        hasCompiledSlice ? activeSlice.MidiNote : 69,
                        0f,
                        0f,
                        isBreathInhale: true,
                        breathIntensity01: weight,
                        isAsmrActive: asmrActive);
                }
                else
                {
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
                    coupled = SingingArticulationCoupler.ApplySingingExpression(
                        in fused,
                        hasCompiledSlice ? activeSlice.MidiNote : 69,
                        vibSig,
                        vibEnv,
                        isBreathInhale: false,
                        breathIntensity01: 0f,
                        isAsmrActive: asmrActive);
                    slotViseme = vowel ?? string.Empty;
                    slotWeight = string.IsNullOrEmpty(vowel) ? 0f : finalWeight;
                }

                _lastCoupledArticulationFrame = coupled;
                _bridge?.SetSpeechArticulationTarget(in coupled);
            }
            else
            {
                _state.ActiveViseme = string.Empty;
                _state.ActiveVisemeWeight = 0f;
                _lastCoupledArticulationFrame = SpeechArticulationFrame.Zero;
                _bridge?.SetSpeechArticulationTarget(SpeechArticulationFrame.Zero);
            }

            UpdateBackupDancerSlotLipSync(slotViseme, slotWeight, asmrActive);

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
            Interlocked.Increment(ref _synthesisGeneration);
            Interlocked.Exchange(ref _pendingActivation, null);
            _isSynthesizing = false;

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
            PurgeDuetCoachRam();
            ClearBackupDancerSlotLipSync();

            bool wasSinging = _state.IsSinging;
            _state.IsSinging = false;
            _state.ActiveViseme = string.Empty;
            _state.ActiveVisemeWeight = 0f;
            _lastCoupledArticulationFrame = SpeechArticulationFrame.Zero;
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
                PublishV2StateChanged();
            }
        }

        private bool TryFindCompiledSliceAtTime(float timeSec, out SingingCompiledSlice found)
        {
            found = default;
            if (_activeCompiledSlices == null || _activeCompiledSlices.Count == 0) return false;
            int lo = 0;
            int hi = _activeCompiledSlices.Count - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                SingingCompiledSlice sl = _activeCompiledSlices[mid];
                if (timeSec < sl.StartSeconds) hi = mid - 1;
                else if (timeSec >= sl.EndSeconds) lo = mid + 1;
                else
                {
                    found = sl;
                    return true;
                }
            }
            return false;
        }

        private int ResolveActiveMelodyMidiAtTime(float timeSec)
        {
            if (TryFindCompiledSliceAtTime(timeSec, out SingingCompiledSlice sl))
            {
                return sl.MidiNote;
            }
            float scoreTimeSec = timeSec * _activeTempoScale;
            if (_activeSong?.Notes != null && _activeSong.Notes.Count > 0)
            {
                for (int i = 0; i < _activeSong.Notes.Count; i++)
                {
                    SingingNoteEvent n = _activeSong.Notes[i];
                    if (scoreTimeSec >= n.StartSeconds && scoreTimeSec <= n.StartSeconds + n.DurationSeconds)
                    {
                        return n.MidiNote;
                    }
                }
                return _activeSong.Notes[0].MidiNote;
            }
            return 72;
        }

        private void UpdateBackupDancerSlotLipSync(string viseme, float weight01, bool asmrActive)
        {
            if (asmrActive || _v2Prefs.harmonyVoices < 2 || _rosterService == null)
            {
                ClearBackupDancerSlotLipSync();
                return;
            }
            GroupDanceDirector director = _rosterService.Director;
            if (director == null || (!_rosterService.IsGroupDanceActive && !_rosterService.IsSharedRoomActive))
            {
                ClearBackupDancerSlotLipSync();
                return;
            }
            int maxSlot = Math.Min(_v2Prefs.harmonyVoices - 1, director.ActiveDancerCount - 1);
            if (maxSlot < 1)
            {
                ClearBackupDancerSlotLipSync();
                return;
            }
            for (int slot = 1; slot <= maxSlot; slot++)
            {
                director.SetSlotChatState(slot, "happy", viseme ?? string.Empty, Mathf.Clamp01(weight01 * 0.90f), Vector2.zero);
            }
            if (_drivenBackupDancerSlots > maxSlot)
            {
                for (int slot = maxSlot + 1; slot <= _drivenBackupDancerSlots && slot < director.ActiveDancerCount; slot++)
                {
                    director.SetSlotChatState(slot, "neutral", string.Empty, 0f, Vector2.zero);
                }
            }
            _drivenBackupDancerSlots = maxSlot;
        }

        private void ClearBackupDancerSlotLipSync()
        {
            if (_drivenBackupDancerSlots <= 0) return;
            GroupDanceDirector director = _rosterService?.Director;
            if (director != null)
            {
                int limit = Math.Min(_drivenBackupDancerSlots, director.ActiveDancerCount - 1);
                for (int slot = 1; slot <= limit; slot++)
                {
                    director.SetSlotChatState(slot, "neutral", string.Empty, 0f, Vector2.zero);
                }
            }
            _drivenBackupDancerSlots = 0;
        }

        private void PersistV2Preferences()
        {
            _v2Prefs.updatedAtUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _v2Prefs.Sanitize();
            _storage?.SaveSingingV2Preferences(_v2Prefs);
        }

        private void PublishV2StateChanged()
        {
            _eventBus?.Publish(new SingingV2StateChangedEvent(
                _v2Prefs.Clone(),
                _lastDuetFeedback,
                _sequentialVoicesRendered,
                _state.UsedExternalBackend,
                _isSynthesizing,
                EngineBadge));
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
