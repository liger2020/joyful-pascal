using System;
using System.Collections.Generic;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Supported spoken voice output languages for Shiba Miyuki.
    /// </summary>
    public enum VoiceLanguage
    {
        English = 0,
        Japanese = 1
    }

    /// <summary>
    /// Runtime readiness state of the active local loopback voice engine sidecar.
    /// </summary>
    public enum VoiceEngineStatus
    {
        Stopped = 0,
        Starting = 1,
        Ready = 2,
        Unavailable = 3,
        FallbackSapi = 4
    }

    /// <summary>
    /// Metadata describing a selectable local voice preset.
    /// </summary>
    public sealed class VoicePresetOption
    {
        public string Id { get; }
        public string DisplayName { get; }
        public VoiceLanguage Language { get; }
        public string Description { get; }

        public VoicePresetOption(string id, string displayName, VoiceLanguage language, string description = "")
        {
            Id = id ?? string.Empty;
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? Id : displayName;
            Language = language;
            Description = description ?? string.Empty;
        }
    }

    /// <summary>
    /// Single VOICEVOX speaker style entry parsed from /speakers.
    /// </summary>
    public sealed class VoiceVoxStyleEntry
    {
        public int Id { get; }
        public string Name { get; }

        public VoiceVoxStyleEntry(int id, string name)
        {
            Id = id;
            Name = name ?? string.Empty;
        }
    }

    /// <summary>
    /// Single VOICEVOX speaker metadata entry parsed from /speakers.
    /// </summary>
    public sealed class VoiceVoxSpeakerEntry
    {
        public string Name { get; }
        public string SpeakerUuid { get; }
        public IReadOnlyList<VoiceVoxStyleEntry> Styles { get; }

        public VoiceVoxSpeakerEntry(string name, string speakerUuid, IReadOnlyList<VoiceVoxStyleEntry> styles)
        {
            Name = name ?? string.Empty;
            SpeakerUuid = speakerUuid ?? string.Empty;
            Styles = styles ?? Array.Empty<VoiceVoxStyleEntry>();
        }
    }

    /// <summary>
    /// Emotion-driven prosody deltas applied across VOICEVOX, Kokoro, and SAPI backends.
    /// </summary>
    public readonly struct VoiceProsodyTuning
    {
        public static readonly VoiceProsodyTuning Neutral = new VoiceProsodyTuning(
            speedScale: 1.0f,
            pitchScale: 0.0f,
            intonationScale: 1.0f,
            kokoroSpeedDelta: 0.0f,
            sapiPitch: 1.0f);

        public static readonly VoiceProsodyTuning AsmrWhisper = new VoiceProsodyTuning(
            speedScale: 0.86f,
            pitchScale: -0.025f,
            intonationScale: 0.78f,
            kokoroSpeedDelta: -0.10f,
            sapiPitch: 0.92f);

        public readonly float SpeedScale;
        public readonly float PitchScale;
        public readonly float IntonationScale;
        public readonly float KokoroSpeedDelta;
        public readonly float SapiPitch;

        public VoiceProsodyTuning(
            float speedScale,
            float pitchScale,
            float intonationScale,
            float kokoroSpeedDelta,
            float sapiPitch)
        {
            SpeedScale = speedScale;
            PitchScale = pitchScale;
            IntonationScale = intonationScale;
            KokoroSpeedDelta = kokoroSpeedDelta;
            SapiPitch = sapiPitch;
        }
    }

    /// <summary>
    /// Time-bounded phoneme viseme slice derived from VOICEVOX mora timings (including optional consonant token).
    /// </summary>
    public readonly struct PhonemeVisemeSlice
    {
        public readonly float StartTimeSeconds;
        public readonly float EndTimeSeconds;
        public readonly string Viseme;
        public readonly float Weight;
        public readonly string Consonant;

        public PhonemeVisemeSlice(float startTimeSeconds, float endTimeSeconds, string viseme, float weight, string consonant = "")
        {
            StartTimeSeconds = startTimeSeconds;
            EndTimeSeconds = endTimeSeconds;
            Viseme = viseme ?? string.Empty;
            Weight = weight;
            Consonant = consonant ?? string.Empty;
        }
    }

    /// <summary>
    /// Immutable sorted timeline of phoneme viseme slices for frame-accurate Japanese lip-sync.
    /// </summary>
    public sealed class PhonemeVisemeTimeline
    {
        public static readonly PhonemeVisemeTimeline Empty =
            new PhonemeVisemeTimeline(Array.Empty<PhonemeVisemeSlice>(), 0f);

        private readonly PhonemeVisemeSlice[] _slices;

        public float TotalDurationSeconds { get; }
        public int Count => _slices.Length;
        public IReadOnlyList<PhonemeVisemeSlice> Slices => _slices;

        public PhonemeVisemeTimeline(IReadOnlyList<PhonemeVisemeSlice> slices, float totalDurationSeconds)
        {
            if (slices == null || slices.Count == 0)
            {
                _slices = Array.Empty<PhonemeVisemeSlice>();
                TotalDurationSeconds = Math.Max(0f, totalDurationSeconds);
                return;
            }

            _slices = new PhonemeVisemeSlice[slices.Count];
            float maxEnd = 0f;
            for (int i = 0; i < slices.Count; i++)
            {
                _slices[i] = slices[i];
                if (slices[i].EndTimeSeconds > maxEnd)
                {
                    maxEnd = slices[i].EndTimeSeconds;
                }
            }

            TotalDurationSeconds = Math.Max(totalDurationSeconds, maxEnd);
        }

        /// <summary>
        /// Samples the active VRM mouth viseme and weight at playback timestamp <paramref name="timeSec"/>.
        /// Returns true when a non-silent viseme is active; false during pauses, consonants, or out-of-range times.
        /// </summary>
        public bool SampleAt(float timeSec, out string viseme, out float weight)
        {
            if (float.IsNaN(timeSec) || float.IsInfinity(timeSec) ||
                timeSec < 0f || timeSec >= TotalDurationSeconds || _slices.Length == 0)
            {
                viseme = null;
                weight = 0f;
                return false;
            }

            int lo = 0;
            int hi = _slices.Length - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                PhonemeVisemeSlice slice = _slices[mid];
                if (timeSec < slice.StartTimeSeconds)
                {
                    hi = mid - 1;
                }
                else if (timeSec >= slice.EndTimeSeconds)
                {
                    lo = mid + 1;
                }
                else
                {
                    if (!string.IsNullOrEmpty(slice.Viseme) && slice.Weight > 0f)
                    {
                        viseme = slice.Viseme;
                        weight = slice.Weight;
                        return true;
                    }

                    viseme = null;
                    weight = 0f;
                    return false;
                }
            }

            viseme = null;
            weight = 0f;
            return false;
        }

        /// <summary>
        /// Samples both vowel viseme AND consonant phoneme token plus lookahead next vowel at <paramref name="timeSec"/>.
        /// Returns true whenever either a vowel or a consonant slice is active.
        /// </summary>
        public bool SampleAtWithConsonant(
            float timeSec,
            out string viseme,
            out string consonant,
            out float weight,
            out string nextViseme)
        {
            viseme = null;
            consonant = null;
            weight = 0f;
            nextViseme = null;

            if (float.IsNaN(timeSec) || float.IsInfinity(timeSec) ||
                timeSec < 0f || timeSec >= TotalDurationSeconds || _slices.Length == 0)
            {
                return false;
            }

            int lo = 0;
            int hi = _slices.Length - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                PhonemeVisemeSlice slice = _slices[mid];
                if (timeSec < slice.StartTimeSeconds)
                {
                    hi = mid - 1;
                }
                else if (timeSec >= slice.EndTimeSeconds)
                {
                    lo = mid + 1;
                }
                else
                {
                    viseme = slice.Viseme;
                    consonant = slice.Consonant;
                    weight = slice.Weight;
                    if (mid + 1 < _slices.Length)
                    {
                        nextViseme = _slices[mid + 1].Viseme;
                    }
                    return (!string.IsNullOrEmpty(viseme) && weight > 0f) || !string.IsNullOrEmpty(consonant);
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when the active voice sidecar engine status changes.
    /// </summary>
    public readonly struct VoiceEngineStatusChangedEvent
    {
        public readonly VoiceLanguage Language;
        public readonly VoiceEngineStatus Status;
        public readonly string Detail;

        public VoiceEngineStatusChangedEvent(VoiceLanguage language, VoiceEngineStatus status, string detail = null)
        {
            Language = language;
            Status = status;
            Detail = detail ?? string.Empty;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when spatial close-mic ASMR voice mode toggles.
    /// </summary>
    public readonly struct AsmrSpatialModeChangedEvent
    {
        public readonly bool Enabled;

        public AsmrSpatialModeChangedEvent(bool enabled)
        {
            Enabled = enabled;
        }
    }

    /// <summary>
    /// Runtime readiness state of the local loopback Whisper speech-to-text server.
    /// </summary>
    public enum WhisperSttStatus
    {
        Stopped = 0,
        Probing = 1,
        Ready = 2,
        Unavailable = 3
    }

    /// <summary>
    /// Published on CompanionEventBus when the local Whisper STT server status changes.
    /// </summary>
    public readonly struct WhisperSttStatusChangedEvent
    {
        public readonly WhisperSttStatus Status;
        public readonly string Detail;

        public WhisperSttStatusChangedEvent(WhisperSttStatus status, string detail = null)
        {
            Status = status;
            Detail = detail ?? string.Empty;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when global Push-to-Talk microphone capture starts or stops.
    /// </summary>
    public readonly struct PushToTalkStateChangedEvent
    {
        public readonly bool IsRecording;
        public readonly float InputLevel01;
        public readonly string StatusText;

        public PushToTalkStateChangedEvent(bool isRecording, float inputLevel01 = 0f, string statusText = null)
        {
            IsRecording = isRecording;
            InputLevel01 = inputLevel01;
            StatusText = statusText ?? string.Empty;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when Whisper STT produces a non-empty user transcript.
    /// </summary>
    public readonly struct SttTranscriptReadyEvent
    {
        public readonly string Transcript;
        public readonly string Language;
        public readonly bool AutoSubmit;

        public SttTranscriptReadyEvent(string transcript, string language = null, bool autoSubmit = true)
        {
            Transcript = transcript ?? string.Empty;
            Language = language ?? string.Empty;
            AutoSubmit = autoSubmit;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when Push-to-Talk or user barge-in interrupts active speech/chat.
    /// </summary>
    public readonly struct BargeInRequestedEvent
    {
        public readonly string Source;

        public BargeInRequestedEvent(string source = null)
        {
            Source = source ?? string.Empty;
        }
    }
}
