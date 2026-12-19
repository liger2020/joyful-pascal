using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public readonly struct CameraSplineSample
    {
        public readonly Vector3 Position;
        public readonly Vector3 Tangent;

        public CameraSplineSample(Vector3 position, Vector3 tangent)
        {
            Position = position;
            Tangent = tangent;
        }
    }

    /// <summary>
    /// Arc-length-parameterized Centripetal Catmull-Rom spline evaluator (alpha = 0.5)
    /// for cusp-free, C1-continuous, constant-speed MV Director and Story Cinema camera sweeps.
    /// Zero heap allocations in the 4-point segment path.
    /// </summary>
    public static class MiyukiCameraSplineEvaluator
    {
        public const float DefaultCentripetalAlpha = 0.5f;

        /// <summary>
        /// Evaluates a single Centripetal Catmull-Rom span between p1 (t=0) and p2 (t=1)
        /// using Barry-Goldman pyramidal interpolation with safe knot spacing.
        /// </summary>
        public static Vector3 EvaluateCentripetalCatmullRom(
            Vector3 p0,
            Vector3 p1,
            Vector3 p2,
            Vector3 p3,
            float t01,
            float alpha = DefaultCentripetalAlpha)
        {
            float clampedT = Mathf.Clamp01(t01);
            float a = Mathf.Clamp(alpha, 0f, 1f);

            float t0 = 0f;
            float t1 = t0 + ComputeKnotStep(p0, p1, a);
            float t2 = t1 + ComputeKnotStep(p1, p2, a);
            float t3 = t2 + ComputeKnotStep(p2, p3, a);

            float t = Mathf.Lerp(t1, t2, clampedT);

            Vector3 a1 = SafeLerp(p0, p1, t0, t1, t);
            Vector3 a2 = SafeLerp(p1, p2, t1, t2, t);
            Vector3 a3 = SafeLerp(p2, p3, t2, t3, t);

            Vector3 b1 = SafeLerp(a1, a2, t0, t2, t);
            Vector3 b2 = SafeLerp(a2, a3, t1, t3, t);

            return SafeLerp(b1, b2, t1, t2, t);
        }

        /// <summary>
        /// Evaluates a multi-waypoint Centripetal Catmull-Rom spline in uniform segment parameter u in [0, 1],
        /// reflecting phantom end control points so the curve starts cleanly at waypoints[0] and ends at waypoints[^1].
        /// </summary>
        public static Vector3 EvaluatePolyline(
            IReadOnlyList<Vector3> waypoints,
            float u01,
            float alpha = DefaultCentripetalAlpha)
        {
            if (waypoints == null || waypoints.Count == 0) return Vector3.zero;
            if (waypoints.Count == 1) return waypoints[0];
            if (waypoints.Count == 2) return Vector3.Lerp(waypoints[0], waypoints[1], Mathf.Clamp01(u01));

            int segCount = waypoints.Count - 1;
            float scaled = Mathf.Clamp01(u01) * segCount;
            int segIdx = Mathf.Min(Mathf.FloorToInt(scaled), segCount - 1);
            float localT = scaled - segIdx;

            GetSpanControlPoints(waypoints, segIdx, out Vector3 p0, out Vector3 p1, out Vector3 p2, out Vector3 p3);
            return EvaluateCentripetalCatmullRom(p0, p1, p2, p3, localT, alpha);
        }

        /// <summary>
        /// Evaluates a multi-waypoint Centripetal Catmull-Rom spline parameterized by normalized arc length s in [0, 1]
        /// for constant linear camera speed along curved trajectories.
        /// </summary>
        public static Vector3 EvaluateArcLength(
            IReadOnlyList<Vector3> waypoints,
            float s01,
            int samplesPerSegment = 16,
            float alpha = DefaultCentripetalAlpha)
        {
            return EvaluateArcLengthWithTangent(waypoints, s01, samplesPerSegment, alpha).Position;
        }

        /// <summary>
        /// Evaluates both position and unit tangent along an arc-length-parameterized Centripetal Catmull-Rom spline.
        /// </summary>
        public static CameraSplineSample EvaluateArcLengthWithTangent(
            IReadOnlyList<Vector3> waypoints,
            float s01,
            int samplesPerSegment = 16,
            float alpha = DefaultCentripetalAlpha)
        {
            if (waypoints == null || waypoints.Count == 0)
            {
                return new CameraSplineSample(Vector3.zero, Vector3.forward);
            }
            if (waypoints.Count == 1)
            {
                return new CameraSplineSample(waypoints[0], Vector3.forward);
            }
            if (waypoints.Count == 2)
            {
                Vector3 pos2 = Vector3.Lerp(waypoints[0], waypoints[1], Mathf.Clamp01(s01));
                Vector3 d2 = waypoints[1] - waypoints[0];
                return new CameraSplineSample(pos2, d2.sqrMagnitude > 1e-10f ? d2.normalized : Vector3.forward);
            }

            int segCount = waypoints.Count - 1;
            int sub = Mathf.Clamp(samplesPerSegment, 4, 64);
            int totalSamples = segCount * sub;

            float[] cumLen = new float[totalSamples + 1];
            cumLen[0] = 0f;
            Vector3 prev = waypoints[0];
            float totalLength = 0f;
            for (int i = 1; i <= totalSamples; i++)
            {
                float u = (float)i / totalSamples;
                Vector3 cur = EvaluatePolyline(waypoints, u, alpha);
                totalLength += Vector3.Distance(prev, cur);
                cumLen[i] = totalLength;
                prev = cur;
            }

            float clampedS = Mathf.Clamp01(s01);
            float mappedU = MapArcLengthToU(cumLen, totalLength, clampedS);
            Vector3 pos = EvaluatePolyline(waypoints, mappedU, alpha);

            const float eps = 1e-3f;
            float uMinus = Mathf.Clamp01(mappedU - eps);
            float uPlus = Mathf.Clamp01(mappedU + eps);
            Vector3 delta = EvaluatePolyline(waypoints, uPlus, alpha) - EvaluatePolyline(waypoints, uMinus, alpha);
            Vector3 tangent = delta.sqrMagnitude > 1e-10f ? delta.normalized : Vector3.forward;

            return new CameraSplineSample(pos, tangent);
        }

        /// <summary>
        /// Zero-allocation 4-point Centripetal arc-length evaluator for hot per-frame camera paths
        /// (e.g., MV Director 4-waypoint orbits &amp; Story Cinema micro-dollies).
        /// </summary>
        public static Vector3 EvaluateArcLength4(
            Vector3 w0,
            Vector3 w1,
            Vector3 w2,
            Vector3 w3,
            float s01,
            float alpha = DefaultCentripetalAlpha)
        {
            const int totalSamples = 24;
            float targetS = Mathf.Clamp01(s01);
            if (targetS <= 0f) return w0;
            if (targetS >= 1f) return w3;

            // Two-pass zero-GC arc-length inversion over 24 uniform samples across 3 spans
            float totalLen = 0f;
            Vector3 prev = w0;
            for (int i = 1; i <= totalSamples; i++)
            {
                float u = (float)i / totalSamples;
                Vector3 cur = EvaluatePolyline4(w0, w1, w2, w3, u, alpha);
                totalLen += Vector3.Distance(prev, cur);
                prev = cur;
            }
            if (totalLen < 1e-6f)
            {
                return w0;
            }

            float targetLen = targetS * totalLen;
            float accum = 0f;
            prev = w0;
            for (int i = 1; i <= totalSamples; i++)
            {
                float u = (float)i / totalSamples;
                Vector3 cur = EvaluatePolyline4(w0, w1, w2, w3, u, alpha);
                float segLen = Vector3.Distance(prev, cur);
                if (accum + segLen >= targetLen && segLen > 1e-7f)
                {
                    float frac = (targetLen - accum) / segLen;
                    float uPrev = (float)(i - 1) / totalSamples;
                    float mappedU = Mathf.Lerp(uPrev, u, frac);
                    return EvaluatePolyline4(w0, w1, w2, w3, mappedU, alpha);
                }
                accum += segLen;
                prev = cur;
            }

            return w3;
        }

        public static Vector3 EvaluatePolyline4(
            Vector3 w0,
            Vector3 w1,
            Vector3 w2,
            Vector3 w3,
            float u01,
            float alpha = DefaultCentripetalAlpha)
        {
            float scaled = Mathf.Clamp01(u01) * 3f;
            if (scaled <= 1f)
            {
                Vector3 phantomStart = w0 + (w0 - w1);
                return EvaluateCentripetalCatmullRom(phantomStart, w0, w1, w2, scaled, alpha);
            }
            if (scaled <= 2f)
            {
                return EvaluateCentripetalCatmullRom(w0, w1, w2, w3, scaled - 1f, alpha);
            }
            Vector3 phantomEnd = w3 + (w3 - w2);
            return EvaluateCentripetalCatmullRom(w1, w2, w3, phantomEnd, scaled - 2f, alpha);
        }

        private static void GetSpanControlPoints(
            IReadOnlyList<Vector3> w,
            int segIdx,
            out Vector3 p0,
            out Vector3 p1,
            out Vector3 p2,
            out Vector3 p3)
        {
            p1 = w[segIdx];
            p2 = w[segIdx + 1];
            p0 = segIdx > 0 ? w[segIdx - 1] : (p1 + (p1 - p2));
            p3 = segIdx + 2 < w.Count ? w[segIdx + 2] : (p2 + (p2 - p1));
        }

        private static float MapArcLengthToU(float[] cumLen, float totalLength, float s01)
        {
            int n = cumLen.Length - 1;
            if (totalLength < 1e-6f || n <= 0) return s01;
            float target = s01 * totalLength;

            int lo = 0;
            int hi = n;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (cumLen[mid] < target) lo = mid + 1;
                else hi = mid;
            }

            int idx = Mathf.Clamp(lo, 1, n);
            float l0 = cumLen[idx - 1];
            float l1 = cumLen[idx];
            float frac = (l1 - l0) > 1e-7f ? Mathf.Clamp01((target - l0) / (l1 - l0)) : 0f;
            return ((idx - 1) + frac) / n;
        }

        private static float ComputeKnotStep(Vector3 a, Vector3 b, float alpha)
        {
            float distSq = (b - a).sqrMagnitude;
            if (distSq < 1e-10f) return 1e-3f;
            return Mathf.Max(1e-4f, Mathf.Pow(distSq, alpha * 0.5f));
        }

        private static Vector3 SafeLerp(Vector3 a, Vector3 b, float tA, float tB, float t)
        {
            float denom = tB - tA;
            if (Mathf.Abs(denom) < 1e-6f) return a;
            float w = (t - tA) / denom;
            return a * (1f - w) + b * w;
        }
    }
}
