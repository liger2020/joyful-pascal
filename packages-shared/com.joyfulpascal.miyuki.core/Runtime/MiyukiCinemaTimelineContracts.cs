using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum CinemaCueKind
    {
        Wardrobe = 0,
        Lighting = 1,
        Stage = 2,
        Weather = 3,
        Expression = 4,
        Bokeh = 5,
        SparkleBurst = 6
    }

    public enum PhotoAspectPreset
    {
        Ratio16x9 = 0,
        Ratio9x16 = 1,
        Ratio1x1 = 2,
        Ratio239x1 = 3
    }

    public enum MvCodecChoice
    {
        Auto = 0,
        Av1 = 1,
        Hevc = 2,
        H264 = 3
    }

    [Serializable]
    public sealed class CinemaCameraKeyframe
    {
        public string keyframeId = string.Empty;
        public float beat;
        public Vector3 position = new Vector3(0f, 1.25f, 2.4f);
        public Vector3 target = new Vector3(0f, 1.0f, 0f);
        public float fov = 30f;
        public float rollDeg;
        public bool bokehEnabled;
        public bool autoFocusEye = true;
        public float focusDistance = 2.0f;
        public float aperture = 2.8f;
        public float focalLength = 50f;
        public bool hardCut;

        public CinemaCameraKeyframe Clone()
        {
            return new CinemaCameraKeyframe
            {
                keyframeId = keyframeId ?? string.Empty,
                beat = beat,
                position = position,
                target = target,
                fov = fov,
                rollDeg = rollDeg,
                bokehEnabled = bokehEnabled,
                autoFocusEye = autoFocusEye,
                focusDistance = focusDistance,
                aperture = aperture,
                focalLength = focalLength,
                hardCut = hardCut
            };
        }
    }

    [Serializable]
    public sealed class CinemaCueEvent
    {
        public string cueId = string.Empty;
        public float beat;
        public float durationBeats;
        public CinemaCueKind kind = CinemaCueKind.Expression;
        public string payload = string.Empty;
        public float floatValue = 1.0f;

        public CinemaCueEvent Clone()
        {
            return new CinemaCueEvent
            {
                cueId = cueId ?? string.Empty,
                beat = beat,
                durationBeats = durationBeats,
                kind = kind,
                payload = payload ?? string.Empty,
                floatValue = floatValue
            };
        }
    }

    [Serializable]
    public sealed class CinemaTimelineDocument
    {
        public int schemaVersion = 1;
        public string timelineId = "custom_mv_1";
        public string title = "Custom Cinema MV";
        public float bpm = 120f;
        public float durationBeats = 32f;
        public int beatSnapDivision = 4;
        public List<CinemaCameraKeyframe> keyframes = new List<CinemaCameraKeyframe>();
        public List<CinemaCueEvent> cues = new List<CinemaCueEvent>();
        public long updatedAtUtcMs;

        public CinemaTimelineDocument Clone()
        {
            var copy = new CinemaTimelineDocument
            {
                schemaVersion = schemaVersion,
                timelineId = timelineId ?? "custom_mv_1",
                title = title ?? "Custom Cinema MV",
                bpm = bpm,
                durationBeats = durationBeats,
                beatSnapDivision = beatSnapDivision,
                keyframes = new List<CinemaCameraKeyframe>(keyframes != null ? keyframes.Count : 0),
                cues = new List<CinemaCueEvent>(cues != null ? cues.Count : 0),
                updatedAtUtcMs = updatedAtUtcMs
            };
            if (keyframes != null)
            {
                for (int i = 0; i < keyframes.Count; i++)
                {
                    if (keyframes[i] != null) copy.keyframes.Add(keyframes[i].Clone());
                }
            }
            if (cues != null)
            {
                for (int i = 0; i < cues.Count; i++)
                {
                    if (cues[i] != null) copy.cues.Add(cues[i].Clone());
                }
            }
            return copy;
        }
    }

    public readonly struct CinemaCameraSample
    {
        public readonly Vector3 Position;
        public readonly Vector3 Target;
        public readonly float Fov;
        public readonly float RollDeg;
        public readonly bool BokehEnabled;
        public readonly bool AutoFocusEye;
        public readonly float FocusDistance;
        public readonly float Aperture;
        public readonly float FocalLength;
        public readonly int ShotChainIndex;
        public readonly bool IsHardCutEntry;

        public CinemaCameraSample(
            Vector3 position,
            Vector3 target,
            float fov,
            float rollDeg,
            bool bokehEnabled,
            bool autoFocusEye,
            float focusDistance,
            float aperture,
            float focalLength,
            int shotChainIndex,
            bool isHardCutEntry)
        {
            Position = position;
            Target = target;
            Fov = fov;
            RollDeg = rollDeg;
            BokehEnabled = bokehEnabled;
            AutoFocusEye = autoFocusEye;
            FocusDistance = focusDistance;
            Aperture = aperture;
            FocalLength = focalLength;
            ShotChainIndex = shotChainIndex;
            IsHardCutEntry = isHardCutEntry;
        }
    }

    [Serializable]
    public sealed class MvExportOptions
    {
        public int width = 1920;
        public int height = 1080;
        public float fps = 60f;
        public MvCodecChoice codec = MvCodecChoice.Auto;
        public bool hdr10Pq;
        public float diffuseWhiteNits = 203.0f;
        public float durationOverrideSec;
        public bool useCustomTimeline;
        public CinemaTimelineDocument timelineOverride;

        public MvExportOptions Sanitize()
        {
            int safeW = Mathf.Clamp(width <= 0 ? 1920 : width, 160, 3840);
            int safeH = Mathf.Clamp(height <= 0 ? 1080 : height, 90, 2160);
            if ((safeW & 1) != 0) safeW--;
            if ((safeH & 1) != 0) safeH--;
            float safeFps = (!float.IsNaN(fps) && !float.IsInfinity(fps)) ? Mathf.Clamp(fps, 15f, 60f) : 60f;
            float safeWhite = (!float.IsNaN(diffuseWhiteNits) && !float.IsInfinity(diffuseWhiteNits))
                ? Mathf.Clamp(diffuseWhiteNits, 80f, 1000f)
                : 203.0f;
            return new MvExportOptions
            {
                width = safeW,
                height = safeH,
                fps = safeFps,
                codec = codec,
                hdr10Pq = hdr10Pq,
                diffuseWhiteNits = safeWhite,
                durationOverrideSec = Mathf.Max(0f, durationOverrideSec),
                useCustomTimeline = useCustomTimeline,
                timelineOverride = timelineOverride?.Clone()
            };
        }

        public static string CodecToCliArg(MvCodecChoice choice, bool hdr10)
        {
            return choice switch
            {
                MvCodecChoice.Av1 => "av1",
                MvCodecChoice.Hevc => "hevc",
                MvCodecChoice.H264 => hdr10 ? "hevc" : "h264",
                _ => "auto"
            };
        }
    }

    [Serializable]
    public sealed class PhotoBurstOptions
    {
        public int width = 1920;
        public int height = 1080;
        public int bracketCount = 3;
        public float evStep = 1.5f;
        public bool exportExr16Bit;
        public PhotoAspectPreset aspectPreset = PhotoAspectPreset.Ratio16x9;
        public string title = string.Empty;
        public string caption = string.Empty;

        public float[] BuildEvOffsets()
        {
            int count = bracketCount >= 5 ? 5 : 3;
            float step = (!float.IsNaN(evStep) && !float.IsInfinity(evStep)) ? Mathf.Clamp(evStep, 0.5f, 2.5f) : 1.5f;
            if (count == 5)
            {
                return new[] { -2f * step, -step, 0f, step, 2f * step };
            }
            return new[] { -step, 0f, step };
        }
    }

    public readonly struct HdrBurstCaptureResult
    {
        public readonly byte[] PngBytes;
        public readonly byte[] ExrBytes;
        public readonly int OutputWidth;
        public readonly int OutputHeight;
        public readonly int BracketsCaptured;

        public HdrBurstCaptureResult(byte[] pngBytes, byte[] exrBytes, int outputWidth, int outputHeight, int bracketsCaptured)
        {
            PngBytes = pngBytes ?? Array.Empty<byte>();
            ExrBytes = exrBytes ?? Array.Empty<byte>();
            OutputWidth = outputWidth;
            OutputHeight = outputHeight;
            BracketsCaptured = bracketsCaptured;
        }
    }
}
