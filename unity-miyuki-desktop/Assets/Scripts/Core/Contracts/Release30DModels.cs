using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Storage
{
    /// <summary>
    /// Portable Creator Mod Pack metadata summary (exact 9 public fields matching DTO v2 schema).
    /// </summary>
    [Serializable]
    public sealed class ModPackSummaryDto
    {
        public string packId = "";
        public string name = "";
        public string author = "";
        public string version = "";
        public string kind = "Bundle";
        public string voicePresetId = "";
        public int entryCount;
        public string contentHash = "";
        public long installedAtMs;

        public ModPackSummaryDto Clone()
        {
            return new ModPackSummaryDto
            {
                packId = packId ?? string.Empty,
                name = name ?? string.Empty,
                author = author ?? string.Empty,
                version = version ?? string.Empty,
                kind = kind ?? "Bundle",
                voicePresetId = voicePresetId ?? string.Empty,
                entryCount = entryCount,
                contentHash = contentHash ?? string.Empty,
                installedAtMs = installedAtMs
            };
        }
    }

    /// <summary>
    /// Encrypted local metadata index container for installed Creator Mod Packs.
    /// </summary>
    [Serializable]
    public sealed class ModPackStoreDto
    {
        public int version = 1;
        public List<ModPackSummaryDto> packs = new List<ModPackSummaryDto>();

        public ModPackStoreDto Clone()
        {
            var copy = new ModPackStoreDto
            {
                version = version,
                packs = new List<ModPackSummaryDto>(packs != null ? packs.Count : 0)
            };
            if (packs != null)
            {
                for (int i = 0; i < packs.Count; i++)
                {
                    if (packs[i] != null) copy.packs.Add(packs[i].Clone());
                }
            }
            return copy;
        }
    }

    /// <summary>
    /// Manifest payload read from pack.json inside a .miyukipack/.zip archive or standalone manifest import.
    /// </summary>
    [Serializable]
    public sealed class ModPackManifestDto
    {
        public string packId = "";
        public string name = "";
        public string author = "";
        public string version = "1.0.0";
        public string kind = "Bundle";
        public string description = "";
        public string voicePresetId = "";
        public string voicePresetDisplayName = "";
        public string voiceLanguage = "en";
        public string voiceReferenceAudio = "";
        public string splatRoomFile = "";
        public string avatarVrmFile = "";
        public List<string> danceFiles = new List<string>();
        public List<string> lyricFiles = new List<string>();
    }

    /// <summary>
    /// Canonical ModPack kind enum helper enforcing strict DTO v2 kind values.
    /// </summary>
    public static class ModPackKindHelper
    {
        public static readonly HashSet<string> ValidKinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "VoicePack",
            "SplatRoom",
            "DancePack",
            "AvatarPack",
            "Bundle"
        };

        public static string Normalize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Bundle";
            switch (raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", ""))
            {
                case "voicepack":
                case "voice":
                    return "VoicePack";
                case "splatroom":
                case "splat":
                case "gaussiansplat":
                case "room":
                    return "SplatRoom";
                case "dancepack":
                case "dance":
                    return "DancePack";
                case "avatarpack":
                case "avatar":
                case "vrm":
                    return "AvatarPack";
                default:
                    return "Bundle";
            }
        }
    }

    public readonly struct CreatorModPacksChangedEvent
    {
        public readonly int PackCount;
        public readonly string LatestPackId;
        public readonly string StatusMessage;

        public CreatorModPacksChangedEvent(int packCount, string latestPackId = null, string statusMessage = null)
        {
            PackCount = packCount;
            LatestPackId = latestPackId ?? string.Empty;
            StatusMessage = statusMessage ?? string.Empty;
        }
    }
}

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Dynamic custom voice preset descriptor registered from Creator Mod Packs without mutating static preset tables.
    /// </summary>
    public sealed class VoicePresetDescriptor
    {
        public string PresetId { get; }
        public string DisplayName { get; }
        public VoiceLanguage Language { get; }
        public string Description { get; }
        public string ReferenceAudioPath { get; }
        public string SourcePackId { get; }
        public float PitchShiftSemitones { get; }
        public float SpeedMultiplier { get; }

        public VoicePresetDescriptor(
            string presetId,
            string displayName,
            VoiceLanguage language = VoiceLanguage.English,
            string description = "",
            string referenceAudioPath = "",
            string sourcePackId = "",
            float pitchShiftSemitones = 0f,
            float speedMultiplier = 1f)
        {
            PresetId = presetId != null ? presetId.Trim() : string.Empty;
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? PresetId : displayName.Trim();
            Language = language;
            Description = description ?? string.Empty;
            ReferenceAudioPath = referenceAudioPath ?? string.Empty;
            SourcePackId = sourcePackId ?? string.Empty;
            PitchShiftSemitones = float.IsFinite(pitchShiftSemitones) ? Math.Clamp(pitchShiftSemitones, -12f, 12f) : 0f;
            SpeedMultiplier = float.IsFinite(speedMultiplier) ? Math.Clamp(speedMultiplier, 0.5f, 2.0f) : 1f;
        }
    }

    /// <summary>
    /// Live runtime telemetry and tuning state for Full-Duplex Voice Activity Detection and Barge-In.
    /// </summary>
    public sealed class FullDuplexState
    {
        public bool IsEnabled { get; set; }
        public bool IsListening { get; set; }
        public bool IsUserSpeaking { get; set; }
        public bool IsTranscribing { get; set; }
        public bool IsSuppressedByAsmr { get; set; }
        public bool BackChannelEnabled { get; set; } = true;
        public string SelectedDeviceName { get; set; } = string.Empty;
        public float InputRms { get; set; }
        public float ZeroCrossingRate { get; set; }
        public float VadThreshold { get; set; } = 0.025f;
        public float BargeInMultiplier { get; set; } = 3.0f;
        public int HangoverMs { get; set; } = 650;
        public int BargeInCount { get; set; }
        public int UtteranceCount { get; set; }
        public int BackChannelCount { get; set; }
        public string LastBackChannelCue { get; set; } = string.Empty;
        public string LastTranscript { get; set; } = string.Empty;
        public string StatusMessage { get; set; } = "Full-Duplex Off";
    }

    /// <summary>
    /// Continuous 16 kHz audio capture abstraction for Full-Duplex Voice (Unity Microphone or deterministic test fake).
    /// </summary>
    public interface IFullDuplexAudioCapture : IDisposable
    {
        bool IsCapturing { get; }
        int SampleRate { get; }
        int Channels { get; }
        string ActiveDeviceName { get; }
        IReadOnlyList<string> GetAvailableDevices();
        bool Start(string deviceName, int sampleRate = 16000, int ringBufferSeconds = 10);
        void Stop();
        int ReadNewSamples(float[] destination, int maxSamples);
    }

    public readonly struct FullDuplexStateChangedEvent
    {
        public readonly bool IsEnabled;
        public readonly bool IsUserSpeaking;
        public readonly float InputRms;
        public readonly string StatusMessage;

        public FullDuplexStateChangedEvent(bool isEnabled, bool isUserSpeaking, float inputRms, string statusMessage = null)
        {
            IsEnabled = isEnabled;
            IsUserSpeaking = isUserSpeaking;
            InputRms = inputRms;
            StatusMessage = statusMessage ?? string.Empty;
        }
    }

    /// <summary>
    /// Single timed vocal note / lyric phrase used by MiyukiSingingService.
    /// </summary>
    public readonly struct SingingNoteEvent
    {
        public readonly float StartSeconds;
        public readonly float DurationSeconds;
        public readonly int MidiNote;
        public readonly string Vowel;
        public readonly string Syllable;

        public SingingNoteEvent(float startSeconds, float durationSeconds, int midiNote, string vowel, string syllable = "")
        {
            StartSeconds = Math.Max(0f, startSeconds);
            DurationSeconds = Math.Max(0.05f, durationSeconds);
            MidiNote = Math.Clamp(midiNote, 48, 88);
            Vowel = string.IsNullOrWhiteSpace(vowel) ? "aa" : vowel.Trim().ToLowerInvariant();
            Syllable = syllable ?? string.Empty;
        }
    }

    /// <summary>
    /// Timed karaoke lyric line entry parsed from bundled presets or .lrc files.
    /// </summary>
    public sealed class SingingLyricLine
    {
        public float StartSeconds { get; set; }
        public float EndSeconds { get; set; }
        public string Text { get; set; } = string.Empty;
    }

    /// <summary>
    /// Bundled or custom singing melody + lyric preset definition.
    /// </summary>
    public sealed class SingingSongPreset
    {
        public string SongId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string SyncedTrackId { get; set; } = string.Empty;
        public float Bpm { get; set; } = 120f;
        public string MicroExpressionName { get; set; } = "softCatSmile";
        public List<SingingLyricLine> Lyrics { get; set; } = new List<SingingLyricLine>();
        public List<SingingNoteEvent> Notes { get; set; } = new List<SingingNoteEvent>();
    }

    /// <summary>
    /// Result produced by an offline or loopback singing synthesis backend.
    /// </summary>
    public sealed class SingingSynthesisResult
    {
        public bool Success { get; set; }
        public float[] Samples { get; set; } = Array.Empty<float>();
        public int SampleRate { get; set; } = 24000;
        public int Channels { get; set; } = 1;
        public PhonemeVisemeTimeline Timeline { get; set; } = PhonemeVisemeTimeline.Empty;
        public bool UsedExternalBackend { get; set; }
        public string Detail { get; set; } = string.Empty;
    }

    /// <summary>
    /// Pluggable singing vocal synthesis backend (pure-C# formant synthesizer or loopback DiffSinger/F5-TTS HTTP).
    /// </summary>
    public interface ISingingSynthesisBackend
    {
        Task<SingingSynthesisResult> SynthesizeAsync(
            SingingSongPreset song,
            string loopbackEndpointUrl,
            CancellationToken ct);
    }

    /// <summary>
    /// Live runtime playback state for Singing / Karaoke Mode.
    /// </summary>
    public sealed class SingingState
    {
        public bool IsSinging { get; set; }
        public bool IsPausedForSpeech { get; set; }
        public string ActiveSongId { get; set; } = "crystal_idol_chorus";
        public string ActiveSongTitle { get; set; } = "Crystal Idol Chorus";
        public string CurrentLyricLine { get; set; } = string.Empty;
        public string NextLyricLine { get; set; } = string.Empty;
        public string ActiveViseme { get; set; } = string.Empty;
        public float ActiveVisemeWeight { get; set; }
        public float ElapsedSeconds { get; set; }
        public float DurationSeconds { get; set; }
        public bool UsedExternalBackend { get; set; }
        public string StatusMessage { get; set; } = "Karaoke Ready";
    }

    public readonly struct SingingStateChangedEvent
    {
        public readonly bool IsSinging;
        public readonly string SongId;
        public readonly string CurrentLyricLine;
        public readonly string StatusMessage;

        public SingingStateChangedEvent(bool isSinging, string songId, string currentLyricLine = null, string statusMessage = null)
        {
            IsSinging = isSinging;
            SongId = songId ?? string.Empty;
            CurrentLyricLine = currentLyricLine ?? string.Empty;
            StatusMessage = statusMessage ?? string.Empty;
        }
    }
}

namespace JoyfulPascal.Desktop.Creative
{
    /// <summary>
    /// Configuration for OBS Virtual Camera / Loopback Browser Source output.
    /// </summary>
    public sealed class VirtualCameraConfig
    {
        public int Width { get; set; } = 1280;
        public int Height { get; set; } = 720;
        public int TargetFps { get; set; } = 24;
        public int JpegQuality { get; set; } = 82;
        public CleanCaptureBackgroundMode BackgroundMode { get; set; } = CleanCaptureBackgroundMode.Studio;
        public bool EnableDeviceBridge { get; set; }
        public string DeviceBridgeBackend { get; set; } = "auto";
        public int Port { get; set; }
    }

    /// <summary>
    /// Live runtime status of OBS Virtual Camera Output and optional pyvirtualcam device bridge.
    /// </summary>
    public sealed class VirtualCameraStatus
    {
        public bool IsRunning { get; set; }
        public string Host { get; set; } = "127.0.0.1";
        public int Port { get; set; }
        public string AuthToken { get; set; } = string.Empty;
        public string ObsBrowserSourceUrl { get; set; } = string.Empty;
        public string MjpegStreamUrl { get; set; } = string.Empty;
        public string HealthUrl { get; set; } = string.Empty;
        public CleanCaptureBackgroundMode BackgroundMode { get; set; } = CleanCaptureBackgroundMode.Studio;
        public bool DeviceBridgeAvailable { get; set; }
        public bool DeviceBridgeActive { get; set; }
        public string DeviceBridgeDetail { get; set; } = "Not probed";
        public int FramesPublished { get; set; }
        public string StatusMessage { get; set; } = "Virtual Camera Off";
    }

    /// <summary>
    /// Pluggable output sink for clean virtual camera frames (zero-driver loopback HTTP/MJPEG or device bridge).
    /// </summary>
    public interface IVirtualCameraSink : IDisposable
    {
        string SinkId { get; }
        bool IsActive { get; }
        string StatusDetail { get; }
        bool Start(VirtualCameraConfig config);
        void PushFrame(byte[] rawPixels, byte[] jpegBytes, byte[] pngBytes, int width, int height, CleanCaptureBackgroundMode bgMode);
        void Stop();
    }

    public readonly struct VirtualCameraStateChangedEvent
    {
        public readonly bool IsRunning;
        public readonly string ObsBrowserSourceUrl;
        public readonly string StatusMessage;

        public VirtualCameraStateChangedEvent(bool isRunning, string obsBrowserSourceUrl = null, string statusMessage = null)
        {
            IsRunning = isRunning;
            ObsBrowserSourceUrl = obsBrowserSourceUrl ?? string.Empty;
            StatusMessage = statusMessage ?? string.Empty;
        }
    }
}
