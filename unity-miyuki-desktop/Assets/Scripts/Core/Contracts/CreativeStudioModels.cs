using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Storage
{
    /// <summary>
    /// Portable Photo Diary entry metadata summary (exact 10 fields matching DTO v2 schema).
    /// </summary>
    [Serializable]
    public sealed class PhotoDiaryEntrySummaryDto
    {
        public string entryId = string.Empty;
        public string title = string.Empty;
        public string caption = string.Empty;
        public string mood = "neutral";
        public string stagePreset = "Cozy Study Desk";
        public string weather = "Clear";
        public string characterNames = "Shiba Miyuki";
        public string contentHash = string.Empty;
        public long capturedAtMs;
        public string sourceDevice = "Desktop";

        public PhotoDiaryEntrySummaryDto Clone()
        {
            return new PhotoDiaryEntrySummaryDto
            {
                entryId = entryId ?? string.Empty,
                title = title ?? string.Empty,
                caption = caption ?? string.Empty,
                mood = mood ?? "neutral",
                stagePreset = stagePreset ?? "Cozy Study Desk",
                weather = weather ?? "Clear",
                characterNames = characterNames ?? "Shiba Miyuki",
                contentHash = contentHash ?? string.Empty,
                capturedAtMs = capturedAtMs,
                sourceDevice = sourceDevice ?? "Desktop"
            };
        }
    }

    /// <summary>
    /// Encrypted local metadata index container for Photo Diary entries.
    /// </summary>
    [Serializable]
    public sealed class PhotoDiaryStoreDto
    {
        public int version = 1;
        public List<PhotoDiaryEntrySummaryDto> entries = new List<PhotoDiaryEntrySummaryDto>();

        public PhotoDiaryStoreDto Clone()
        {
            var copy = new PhotoDiaryStoreDto
            {
                version = version,
                entries = new List<PhotoDiaryEntrySummaryDto>(entries != null ? entries.Count : 0)
            };
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    if (entries[i] != null) copy.entries.Add(entries[i].Clone());
                }
            }
            return copy;
        }
    }
}

namespace JoyfulPascal.Desktop.Creative
{
    public enum MvShotStyle
    {
        WideFormation = 0,
        CraneOrbit = 1,
        SoloistCloseUp = 2,
        LowHeroPushIn = 3,
        DollyPan = 4,
        FootworkGlide = 5,
        FormationDiagonal = 6,
        OneTakeSteadicam = 7
    }

    [Serializable]
    public sealed class MvDirectorPreset
    {
        public string PresetId = "IdolShowcase";
        public string DisplayName = "Idol Showcase";
        public int BeatCutInterval = 4;
        public bool DofBokehEnabled = true;
        public bool SparkleWeatherBurst = true;
        public float RollAngleDeg = 3.0f;
        public bool ContinuousGlide;
        public float BeatPunchFovDeg;
        public List<MvShotStyle> Shots = new List<MvShotStyle>();

        public MvDirectorPreset Clone()
        {
            return new MvDirectorPreset
            {
                PresetId = PresetId,
                DisplayName = DisplayName,
                BeatCutInterval = BeatCutInterval,
                DofBokehEnabled = DofBokehEnabled,
                SparkleWeatherBurst = SparkleWeatherBurst,
                RollAngleDeg = RollAngleDeg,
                ContinuousGlide = ContinuousGlide,
                BeatPunchFovDeg = BeatPunchFovDeg,
                Shots = Shots != null ? new List<MvShotStyle>(Shots) : new List<MvShotStyle>()
            };
        }
    }

    public sealed class MvExportProgress
    {
        public bool IsExporting { get; set; }
        public int CurrentFrame { get; set; }
        public int TotalFrames { get; set; }
        public float Progress01 => TotalFrames > 0 ? Mathf.Clamp01(CurrentFrame / (float)TotalFrames) : 0f;
        public string StageLabel { get; set; } = string.Empty;
        public string OutputPath { get; set; } = string.Empty;
        public string ErrorMessage { get; set; } = string.Empty;
        public bool Succeeded { get; set; }
    }

    public sealed class WebcamMirrorState
    {
        public bool IsStreaming { get; set; }
        public bool IsRecording { get; set; }
        public bool MirrorFlip { get; set; } = true;
        public int Fps { get; set; } = 30;
        public int FramesReceived { get; set; }
        public long LastFrameTimestampMs { get; set; }
        public string LastError { get; set; } = string.Empty;
        public string LastRecordedVrmaPath { get; set; } = string.Empty;
    }

    public sealed class DancePracticeState
    {
        public bool IsActive { get; set; }
        public bool IsCountIn { get; set; }
        public int CountInBeatRemaining { get; set; }
        public string CountInLabel { get; set; } = string.Empty;
        public float TempoScale { get; set; } = 1.0f;
        public float LoopStartSec { get; set; }
        public float LoopEndSec { get; set; }
        public bool HasAbLoop { get; set; }
        public float CurrentTimeSec { get; set; }
        public string RoutineId { get; set; } = string.Empty;
    }

    public sealed class PhotoModeLightingPreset
    {
        public string PresetId { get; set; } = "StudioSoft";
        public string DisplayName { get; set; } = "Studio Soft";
        public float KeyIntensity { get; set; } = 1.05f;
        public float KeyYawDeg { get; set; } = 22f;
        public float KeyPitchDeg { get; set; } = 36f;
        public float RimIntensity { get; set; } = 0.65f;
        public Color RimColor { get; set; } = new Color(0.78f, 0.90f, 1.0f, 1f);
        public float AmbientIntensity { get; set; } = 0.62f;
    }

    public interface IWebcamPoseProvider : IDisposable
    {
        bool IsRunning { get; }
        bool MirrorFlip { get; set; }
        string LastError { get; }
        event Action<LivePoseFrame> OnPoseFrameReceived;
        bool Start(string source = "0", int fps = 30, string recordNpzPath = null);
        void Stop();
        bool TryDequeueLatestFrame(out LivePoseFrame frame);
    }

    public interface IMvVideoEncoder : IDisposable
    {
        Task<bool> EncodeRgb24StreamAsync(
            string outputMp4Path,
            int width,
            int height,
            float fps,
            string audioWavPath,
            Func<int, CancellationToken, byte[]> frameProvider,
            int totalFrames,
            Action<int, int> onFrameEncoded,
            CancellationToken ct);

        void CancelActiveProcess();
    }

    public readonly struct PhotoDiaryUpdatedEvent
    {
        public readonly int EntryCount;
        public readonly string LatestEntryId;

        public PhotoDiaryUpdatedEvent(int entryCount, string latestEntryId = null)
        {
            EntryCount = entryCount;
            LatestEntryId = latestEntryId ?? string.Empty;
        }
    }

    public readonly struct CreativeStudioStateChangedEvent
    {
        public readonly string StatusNote;

        public CreativeStudioStateChangedEvent(string statusNote = null)
        {
            StatusNote = statusNote ?? string.Empty;
        }
    }
}
