using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Deterministic Non-Linear Cinema MV Timeline 2.0 evaluator (U16):
    /// - Partitions keyframes into continuous Centripetal Catmull-Rom (alpha=0.5) shot chains split at hardCut boundaries.
    /// - Smoothstep-interpolates scalar camera/lens channels (FOV, roll, aperture, focus distance, focal length).
    /// - Evaluates deterministic active mid-song CinemaCueEvents and aspect-ratio center crops.
    /// Matches tests/golden/u16_cinema_mv_photo2_vectors.json across C#, Python, JS, and Kotlin.
    /// </summary>
    public static class MiyukiCinemaTimelineEvaluator
    {
        public const float DefaultCentripetalAlpha = MiyukiCameraSplineEvaluator.DefaultCentripetalAlpha;
        public const float HardCutEpsilonBeats = 1e-4f;

        public static float SnapBeat(float beat, int beatSnapDivision)
        {
            float safeBeat = (!float.IsNaN(beat) && !float.IsInfinity(beat)) ? Mathf.Max(0f, beat) : 0f;
            if (beatSnapDivision <= 0) return safeBeat;
            int div = NormalizeSnapDivision(beatSnapDivision);
            return Mathf.Round(safeBeat * div) / div;
        }

        public static int NormalizeSnapDivision(int division)
        {
            if (division <= 0) return 0;
            if (division == 1) return 1;
            if (division == 2) return 2;
            if (division <= 4) return 4;
            return 8;
        }

        public static CinemaCameraKeyframe SanitizeKeyframe(CinemaCameraKeyframe kf)
        {
            if (kf == null) return new CinemaCameraKeyframe();
            return new CinemaCameraKeyframe
            {
                keyframeId = string.IsNullOrWhiteSpace(kf.keyframeId) ? Guid.NewGuid().ToString("N").Substring(0, 8) : kf.keyframeId.Trim(),
                beat = (!float.IsNaN(kf.beat) && !float.IsInfinity(kf.beat)) ? Mathf.Max(0f, kf.beat) : 0f,
                position = SanitizeVec(kf.position, new Vector3(0f, 1.25f, 2.4f)),
                target = SanitizeVec(kf.target, new Vector3(0f, 1.0f, 0f)),
                fov = (!float.IsNaN(kf.fov) && !float.IsInfinity(kf.fov)) ? Mathf.Clamp(kf.fov, 12f, 95f) : 30f,
                rollDeg = (!float.IsNaN(kf.rollDeg) && !float.IsInfinity(kf.rollDeg)) ? Mathf.Clamp(kf.rollDeg, -45f, 45f) : 0f,
                bokehEnabled = kf.bokehEnabled,
                autoFocusEye = kf.autoFocusEye,
                focusDistance = (!float.IsNaN(kf.focusDistance) && !float.IsInfinity(kf.focusDistance)) ? Mathf.Clamp(kf.focusDistance, 0.35f, 12f) : 2.0f,
                aperture = (!float.IsNaN(kf.aperture) && !float.IsInfinity(kf.aperture)) ? Mathf.Clamp(kf.aperture, 1.8f, 8.0f) : 2.8f,
                focalLength = (!float.IsNaN(kf.focalLength) && !float.IsInfinity(kf.focalLength)) ? Mathf.Clamp(kf.focalLength, 35f, 85f) : 50f,
                hardCut = kf.hardCut
            };
        }

        public static CinemaTimelineDocument SanitizeDocument(CinemaTimelineDocument doc)
        {
            if (doc == null) return CreateDefaultTimeline();
            var clean = new CinemaTimelineDocument
            {
                schemaVersion = doc.schemaVersion <= 0 ? 1 : doc.schemaVersion,
                timelineId = string.IsNullOrWhiteSpace(doc.timelineId) ? "custom_mv_1" : doc.timelineId.Trim(),
                title = string.IsNullOrWhiteSpace(doc.title) ? "Custom Cinema MV" : doc.title.Trim(),
                bpm = (!float.IsNaN(doc.bpm) && !float.IsInfinity(doc.bpm)) ? Mathf.Clamp(doc.bpm, 40f, 240f) : 120f,
                durationBeats = (!float.IsNaN(doc.durationBeats) && !float.IsInfinity(doc.durationBeats)) ? Mathf.Clamp(doc.durationBeats, 4f, 1024f) : 32f,
                beatSnapDivision = NormalizeSnapDivision(doc.beatSnapDivision),
                updatedAtUtcMs = doc.updatedAtUtcMs
            };

            if (doc.keyframes != null)
            {
                for (int i = 0; i < doc.keyframes.Count; i++)
                {
                    if (doc.keyframes[i] != null) clean.keyframes.Add(SanitizeKeyframe(doc.keyframes[i]));
                }
            }
            SortKeyframesStable(clean.keyframes);

            if (doc.cues != null)
            {
                for (int i = 0; i < doc.cues.Count; i++)
                {
                    var c = doc.cues[i];
                    if (c == null) continue;
                    clean.cues.Add(new CinemaCueEvent
                    {
                        cueId = string.IsNullOrWhiteSpace(c.cueId) ? Guid.NewGuid().ToString("N").Substring(0, 8) : c.cueId.Trim(),
                        beat = (!float.IsNaN(c.beat) && !float.IsInfinity(c.beat)) ? Mathf.Max(0f, c.beat) : 0f,
                        durationBeats = (!float.IsNaN(c.durationBeats) && !float.IsInfinity(c.durationBeats)) ? Mathf.Max(0f, c.durationBeats) : 0f,
                        kind = c.kind,
                        payload = c.payload?.Trim() ?? string.Empty,
                        floatValue = (!float.IsNaN(c.floatValue) && !float.IsInfinity(c.floatValue)) ? Mathf.Clamp(c.floatValue, 0f, 10f) : 1f
                    });
                }
            }
            SortCuesStable(clean.cues);
            return clean;
        }

        public static CinemaTimelineDocument CreateDefaultTimeline(float bpm = 124f, float durationBeats = 32f)
        {
            var doc = new CinemaTimelineDocument
            {
                schemaVersion = 1,
                timelineId = "idol_showcase_timeline",
                title = "Idol Showcase Timeline",
                bpm = Mathf.Clamp(bpm, 40f, 240f),
                durationBeats = Mathf.Clamp(durationBeats, 8f, 512f),
                beatSnapDivision = 4
            };
            doc.keyframes.Add(new CinemaCameraKeyframe
            {
                keyframeId = "kf_open_wide",
                beat = 0f,
                position = new Vector3(0f, 1.35f, 3.30f),
                target = new Vector3(0f, 0.96f, 0f),
                fov = 34f,
                rollDeg = 0f,
                bokehEnabled = false,
                autoFocusEye = true,
                focusDistance = 3.2f,
                aperture = 4.0f,
                focalLength = 50f,
                hardCut = false
            });
            doc.keyframes.Add(new CinemaCameraKeyframe
            {
                keyframeId = "kf_orbit_right",
                beat = 8f,
                position = new Vector3(1.85f, 1.52f, 2.45f),
                target = new Vector3(0f, 1.04f, 0f),
                fov = 30f,
                rollDeg = 3.2f,
                bokehEnabled = true,
                autoFocusEye = true,
                focusDistance = 2.6f,
                aperture = 2.8f,
                focalLength = 55f,
                hardCut = false
            });
            doc.keyframes.Add(new CinemaCameraKeyframe
            {
                keyframeId = "kf_closeup_cut",
                beat = 16f,
                position = new Vector3(0.18f, 1.32f, 1.25f),
                target = new Vector3(0f, 1.24f, 0f),
                fov = 23f,
                rollDeg = 1.6f,
                bokehEnabled = true,
                autoFocusEye = true,
                focusDistance = 1.25f,
                aperture = 2.0f,
                focalLength = 80f,
                hardCut = true
            });
            doc.keyframes.Add(new CinemaCameraKeyframe
            {
                keyframeId = "kf_finale_hero",
                beat = 24f,
                position = new Vector3(-1.35f, 1.05f, 2.55f),
                target = new Vector3(0f, 1.08f, 0f),
                fov = 31f,
                rollDeg = -2.2f,
                bokehEnabled = true,
                autoFocusEye = true,
                focusDistance = 2.7f,
                aperture = 2.6f,
                focalLength = 58f,
                hardCut = false
            });
            return doc;
        }

        public static CinemaCameraSample EvaluateCamera(IReadOnlyList<CinemaCameraKeyframe> keyframes, float beat)
        {
            if (keyframes == null || keyframes.Count == 0)
            {
                return new CinemaCameraSample(
                    new Vector3(0f, 1.25f, 2.4f),
                    new Vector3(0f, 1.0f, 0f),
                    30f, 0f, false, true, 2.0f, 2.8f, 50f, 0, false);
            }

            float safeBeat = (!float.IsNaN(beat) && !float.IsInfinity(beat)) ? Mathf.Max(0f, beat) : 0f;

            // Build sorted copy preserving original order on equal beats
            var sorted = new List<CinemaCameraKeyframe>(keyframes.Count);
            for (int i = 0; i < keyframes.Count; i++)
            {
                if (keyframes[i] != null) sorted.Add(keyframes[i]);
            }
            if (sorted.Count == 0)
            {
                return new CinemaCameraSample(
                    new Vector3(0f, 1.25f, 2.4f),
                    new Vector3(0f, 1.0f, 0f),
                    30f, 0f, false, true, 2.0f, 2.8f, 50f, 0, false);
            }
            SortKeyframesStable(sorted);

            // Partition into shot chains split whenever kf.hardCut is true (for i > 0)
            var chainStarts = new List<int>(4) { 0 };
            for (int i = 1; i < sorted.Count; i++)
            {
                if (sorted[i].hardCut)
                {
                    chainStarts.Add(i);
                }
            }

            int activeChainIdx = 0;
            for (int ci = 0; ci < chainStarts.Count; ci++)
            {
                if (safeBeat >= sorted[chainStarts[ci]].beat - 1e-6f)
                {
                    activeChainIdx = ci;
                }
                else
                {
                    break;
                }
            }

            int chainStart = chainStarts[activeChainIdx];
            int chainEnd = (activeChainIdx + 1 < chainStarts.Count ? chainStarts[activeChainIdx + 1] : sorted.Count) - 1;
            int chainLen = chainEnd - chainStart + 1;
            bool isHardCutEntry = activeChainIdx > 0 && Mathf.Abs(safeBeat - sorted[chainStart].beat) <= HardCutEpsilonBeats;

            CinemaCameraKeyframe first = sorted[chainStart];
            if (chainLen == 1 || safeBeat <= first.beat)
            {
                return FromKeyframe(first, activeChainIdx, isHardCutEntry);
            }

            CinemaCameraKeyframe last = sorted[chainEnd];
            if (safeBeat >= last.beat)
            {
                return FromKeyframe(last, activeChainIdx, isHardCutEntry);
            }

            // Locate span [segIdx, segIdx + 1] inside chain
            int segIdx = chainStart;
            for (int i = chainStart; i < chainEnd; i++)
            {
                if (sorted[i].beat <= safeBeat && safeBeat <= sorted[i + 1].beat)
                {
                    segIdx = i;
                    break;
                }
            }

            CinemaCameraKeyframe k1 = sorted[segIdx];
            CinemaCameraKeyframe k2 = sorted[segIdx + 1];
            float span = k2.beat - k1.beat;
            float localT = span <= 1e-6f ? 0f : Mathf.Clamp01((safeBeat - k1.beat) / span);

            Vector3 pos;
            Vector3 tgt;
            if (chainLen == 2)
            {
                pos = Vector3.Lerp(k1.position, k2.position, localT);
                tgt = Vector3.Lerp(k1.target, k2.target, localT);
            }
            else
            {
                Vector3 p1 = k1.position;
                Vector3 p2 = k2.position;
                Vector3 p0 = segIdx > chainStart ? sorted[segIdx - 1].position : (p1 + (p1 - p2));
                Vector3 p3 = segIdx + 2 <= chainEnd ? sorted[segIdx + 2].position : (p2 + (p2 - p1));
                pos = MiyukiCameraSplineEvaluator.EvaluateCentripetalCatmullRom(p0, p1, p2, p3, localT, DefaultCentripetalAlpha);

                Vector3 t1 = k1.target;
                Vector3 t2 = k2.target;
                Vector3 t0 = segIdx > chainStart ? sorted[segIdx - 1].target : (t1 + (t1 - t2));
                Vector3 t3 = segIdx + 2 <= chainEnd ? sorted[segIdx + 2].target : (t2 + (t2 - t1));
                tgt = MiyukiCameraSplineEvaluator.EvaluateCentripetalCatmullRom(t0, t1, t2, t3, localT, DefaultCentripetalAlpha);
            }

            float s = localT * localT * (3f - 2f * localT);
            return new CinemaCameraSample(
                pos,
                tgt,
                Mathf.Lerp(k1.fov, k2.fov, s),
                Mathf.Lerp(k1.rollDeg, k2.rollDeg, s),
                k1.bokehEnabled,
                k1.autoFocusEye,
                Mathf.Lerp(k1.focusDistance, k2.focusDistance, s),
                Mathf.Lerp(k1.aperture, k2.aperture, s),
                Mathf.Lerp(k1.focalLength, k2.focalLength, s),
                activeChainIdx,
                isHardCutEntry);
        }

        public static Dictionary<CinemaCueKind, CinemaCueEvent> EvaluateActiveCues(
            IReadOnlyList<CinemaCueEvent> cues,
            float beat,
            Dictionary<CinemaCueKind, CinemaCueEvent> reusableOut = null)
        {
            var active = reusableOut ?? new Dictionary<CinemaCueKind, CinemaCueEvent>(8);
            active.Clear();
            if (cues == null || cues.Count == 0) return active;

            float safeBeat = (!float.IsNaN(beat) && !float.IsInfinity(beat)) ? Mathf.Max(0f, beat) : 0f;
            var ordered = new List<CinemaCueEvent>(cues.Count);
            for (int i = 0; i < cues.Count; i++)
            {
                if (cues[i] != null) ordered.Add(cues[i]);
            }
            SortCuesStable(ordered);

            for (int i = 0; i < ordered.Count; i++)
            {
                CinemaCueEvent c = ordered[i];
                if (c.beat > safeBeat + 1e-6f) break;
                if (c.durationBeats <= 0f || safeBeat < c.beat + c.durationBeats - 1e-6f)
                {
                    active[c.kind] = c;
                }
            }
            return active;
        }

        public static float GetAspectRatio(PhotoAspectPreset preset)
        {
            return preset switch
            {
                PhotoAspectPreset.Ratio9x16 => 9f / 16f,
                PhotoAspectPreset.Ratio1x1 => 1f,
                PhotoAspectPreset.Ratio239x1 => 2.39f,
                _ => 16f / 9f
            };
        }

        public static RectInt ComputeAspectCropRect(int srcWidth, int srcHeight, PhotoAspectPreset preset)
        {
            int w = Mathf.Max(2, srcWidth);
            int h = Mathf.Max(2, srcHeight);
            float targetRatio = GetAspectRatio(preset);
            float srcRatio = w / (float)h;
            if (Mathf.Abs(srcRatio - targetRatio) < 1e-4f)
            {
                return new RectInt(0, 0, w, h);
            }

            if (srcRatio > targetRatio)
            {
                int cropW = Mathf.RoundToInt(h * targetRatio);
                if (cropW >= 2 && (cropW & 1) != 0) cropW--;
                cropW = Mathf.Clamp(cropW, 2, w);
                int cropX = (w - cropW) / 2;
                return new RectInt(cropX, 0, cropW, h);
            }
            else
            {
                int cropH = Mathf.RoundToInt(w / targetRatio);
                if (cropH >= 2 && (cropH & 1) != 0) cropH--;
                cropH = Mathf.Clamp(cropH, 2, h);
                int cropY = (h - cropH) / 2;
                return new RectInt(0, cropY, w, cropH);
            }
        }

        private static CinemaCameraSample FromKeyframe(CinemaCameraKeyframe k, int chainIdx, bool hardCutEntry)
        {
            return new CinemaCameraSample(
                k.position,
                k.target,
                k.fov,
                k.rollDeg,
                k.bokehEnabled,
                k.autoFocusEye,
                k.focusDistance,
                k.aperture,
                k.focalLength,
                chainIdx,
                hardCutEntry);
        }

        private static Vector3 SanitizeVec(Vector3 v, Vector3 fallback)
        {
            if (float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
                float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z))
            {
                return fallback;
            }
            return v;
        }

        private static void SortKeyframesStable(List<CinemaCameraKeyframe> list)
        {
            // Insertion sort preserves relative order for same-beat hard-cut pairs
            for (int i = 1; i < list.Count; i++)
            {
                CinemaCameraKeyframe key = list[i];
                int j = i - 1;
                while (j >= 0 && list[j].beat > key.beat)
                {
                    list[j + 1] = list[j];
                    j--;
                }
                list[j + 1] = key;
            }
        }

        private static void SortCuesStable(List<CinemaCueEvent> list)
        {
            for (int i = 1; i < list.Count; i++)
            {
                CinemaCueEvent key = list[i];
                int j = i - 1;
                while (j >= 0 && list[j].beat > key.beat)
                {
                    list[j + 1] = list[j];
                    j--;
                }
                list[j + 1] = key;
            }
        }
    }
}
