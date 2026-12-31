using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    public enum LumenMirrorQualityTier
    {
        Auto = 0,
        Ultra12Gb = 1,
        Balanced8Gb = 2,
        Compact6Gb = 3,
        EcoOff = 4
    }

    /// <summary>
    /// 144-byte GPU StructuredBuffer element holding 9 L2 real spherical-harmonic
    /// irradiance RGB coefficients (9 x float4) per spatial probe.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Sh3ProbeGpuData
    {
        public Vector4 C0;
        public Vector4 C1;
        public Vector4 C2;
        public Vector4 C3;
        public Vector4 C4;
        public Vector4 C5;
        public Vector4 C6;
        public Vector4 C7;
        public Vector4 C8;
    }

    public readonly struct LumenMirrorTierSpec
    {
        public readonly LumenMirrorQualityTier EffectiveTier;
        public readonly int GridX;
        public readonly int GridY;
        public readonly int GridZ;
        public readonly bool SsgiEnabled;
        public readonly int SsgiRayCount;
        public readonly int ProbeUpdatesPerFrame;
        public readonly float EstimatedVramMb;

        public int ProbeCount => GridX * GridY * GridZ;

        public LumenMirrorTierSpec(
            LumenMirrorQualityTier effectiveTier,
            int gridX,
            int gridY,
            int gridZ,
            bool ssgiEnabled,
            int ssgiRayCount,
            int probeUpdatesPerFrame,
            float estimatedVramMb)
        {
            EffectiveTier = effectiveTier;
            GridX = gridX;
            GridY = gridY;
            GridZ = gridZ;
            SsgiEnabled = ssgiEnabled;
            SsgiRayCount = ssgiRayCount;
            ProbeUpdatesPerFrame = probeUpdatesPerFrame;
            EstimatedVramMb = estimatedVramMb;
        }
    }

    /// <summary>
    /// Pure-managed mathematical reference for Round 3 (#35 / F6) Lumen Mirror Light matching
    /// tests/golden/f6_lumen_mirror_light_vectors.json across Python, C#, HLSL, Kotlin, and JS.
    /// </summary>
    public static class LumenMirrorLightMath
    {
        public const float Y0 = 0.28209479177387814f;
        public const float Y1 = 0.4886025119029199f;
        public const float Y2XY = 1.0925484305920792f;
        public const float Y2Z2 = 0.31539156525252005f;
        public const float Y2X2Y2 = 0.5462742152960396f;

        public const float A0 = Mathf.PI;
        public const float A1 = 2.0f * Mathf.PI / 3.0f;
        public const float A2 = Mathf.PI / 4.0f;

        public const float MaxExternalTintDeviation = 0.18f;
        public const float DefaultCelBandSoftness = 0.04f;

        public static void EvaluateSh3Basis(Vector3 dir, float[] outBasis9)
        {
            if (outBasis9 == null || outBasis9.Length < 9) return;
            float lenSq = dir.sqrMagnitude;
            Vector3 n = lenSq > 1e-10f ? dir / Mathf.Sqrt(lenSq) : Vector3.up;
            float x = n.x;
            float y = n.y;
            float z = n.z;

            outBasis9[0] = Y0;
            outBasis9[1] = Y1 * y;
            outBasis9[2] = Y1 * z;
            outBasis9[3] = Y1 * x;
            outBasis9[4] = Y2XY * x * y;
            outBasis9[5] = Y2XY * y * z;
            outBasis9[6] = Y2Z2 * (3f * z * z - 1f);
            outBasis9[7] = Y2XY * x * z;
            outBasis9[8] = Y2X2Y2 * (x * x - y * y);
        }

        public static void AddDirectionalLightToProbe(
            ref Sh3ProbeGpuData probe,
            Vector3 directionToLight,
            Color linearColor,
            float[] basisScratch9)
        {
            EvaluateSh3Basis(directionToLight, basisScratch9);
            float r = SafeNonNegative(linearColor.r);
            float g = SafeNonNegative(linearColor.g);
            float b = SafeNonNegative(linearColor.b);

            float w0 = basisScratch9[0] * A0;
            float w1 = basisScratch9[1] * A1;
            float w2 = basisScratch9[2] * A1;
            float w3 = basisScratch9[3] * A1;
            float w4 = basisScratch9[4] * A2;
            float w5 = basisScratch9[5] * A2;
            float w6 = basisScratch9[6] * A2;
            float w7 = basisScratch9[7] * A2;
            float w8 = basisScratch9[8] * A2;

            probe.C0.x += r * w0; probe.C0.y += g * w0; probe.C0.z += b * w0;
            probe.C1.x += r * w1; probe.C1.y += g * w1; probe.C1.z += b * w1;
            probe.C2.x += r * w2; probe.C2.y += g * w2; probe.C2.z += b * w2;
            probe.C3.x += r * w3; probe.C3.y += g * w3; probe.C3.z += b * w3;
            probe.C4.x += r * w4; probe.C4.y += g * w4; probe.C4.z += b * w4;
            probe.C5.x += r * w5; probe.C5.y += g * w5; probe.C5.z += b * w5;
            probe.C6.x += r * w6; probe.C6.y += g * w6; probe.C6.z += b * w6;
            probe.C7.x += r * w7; probe.C7.y += g * w7; probe.C7.z += b * w7;
            probe.C8.x += r * w8; probe.C8.y += g * w8; probe.C8.z += b * w8;
        }

        public static Color EvaluateProbeIrradiance(in Sh3ProbeGpuData probe, Vector3 normal, float[] basisScratch9)
        {
            EvaluateSh3Basis(normal, basisScratch9);
            float r =
                probe.C0.x * basisScratch9[0] +
                probe.C1.x * basisScratch9[1] +
                probe.C2.x * basisScratch9[2] +
                probe.C3.x * basisScratch9[3] +
                probe.C4.x * basisScratch9[4] +
                probe.C5.x * basisScratch9[5] +
                probe.C6.x * basisScratch9[6] +
                probe.C7.x * basisScratch9[7] +
                probe.C8.x * basisScratch9[8];
            float g =
                probe.C0.y * basisScratch9[0] +
                probe.C1.y * basisScratch9[1] +
                probe.C2.y * basisScratch9[2] +
                probe.C3.y * basisScratch9[3] +
                probe.C4.y * basisScratch9[4] +
                probe.C5.y * basisScratch9[5] +
                probe.C6.y * basisScratch9[6] +
                probe.C7.y * basisScratch9[7] +
                probe.C8.y * basisScratch9[8];
            float b =
                probe.C0.z * basisScratch9[0] +
                probe.C1.z * basisScratch9[1] +
                probe.C2.z * basisScratch9[2] +
                probe.C3.z * basisScratch9[3] +
                probe.C4.z * basisScratch9[4] +
                probe.C5.z * basisScratch9[5] +
                probe.C6.z * basisScratch9[6] +
                probe.C7.z * basisScratch9[7] +
                probe.C8.z * basisScratch9[8];
            return new Color(Mathf.Max(0f, r), Mathf.Max(0f, g), Mathf.Max(0f, b), 1f);
        }

        /// <summary>
        /// Analytical 3-band Anime cel radiance quantizer preserving chromaticity while snapping
        /// luminance into deep-shadow, mid-bounce, and highlight-bounce cel tiers.
        /// </summary>
        public static Color QuantizeAnimeCelRadiance3Band(Color linearRadiance, float bandSoftness = DefaultCelBandSoftness)
        {
            float r = SafeNonNegative(linearRadiance.r);
            float g = SafeNonNegative(linearRadiance.g);
            float b = SafeNonNegative(linearRadiance.b);
            float luma = 0.2126f * r + 0.7152f * g + 0.0722f * b;
            if (luma <= 1e-5f) return new Color(0f, 0f, 0f, 1f);

            float s = Mathf.Clamp(float.IsNaN(bandSoftness) || float.IsInfinity(bandSoftness) ? DefaultCelBandSoftness : bandSoftness, 0.01f, 0.25f);
            float t1 = SmoothStep(0.18f - s, 0.18f + s, luma);
            float t2 = SmoothStep(0.54f - s, 0.54f + s, luma);
            float qLuma = (0.10f + (0.36f - 0.10f) * t1) + (0.72f - 0.36f) * t2;
            float scale = qLuma / luma;
            return new Color(
                Mathf.Min(1.15f, r * scale),
                Mathf.Min(1.15f, g * scale),
                Mathf.Min(1.15f, b * scale),
                1f);
        }

        /// <summary>
        /// Clamps external ambient bounce tint strictly to [1 - maxDeviation, 1 + maxDeviation] (default +/-18%)
        /// so MToon Anime cel gamut is never blown out by external screen/AR color estimates.
        /// </summary>
        public static Color ClampExternalBounceTint(Color tint, float maxDeviation = MaxExternalTintDeviation)
        {
            float dev = Mathf.Clamp(maxDeviation, 0.01f, 0.35f);
            float lo = Mathf.Abs(dev - MaxExternalTintDeviation) < 1e-6f ? 0.82f : (1f - dev);
            float hi = Mathf.Abs(dev - MaxExternalTintDeviation) < 1e-6f ? 1.18f : (1f + dev);
            return new Color(
                ClampChannel(tint.r, lo, hi),
                ClampChannel(tint.g, lo, hi),
                ClampChannel(tint.b, lo, hi),
                1f);
        }

        public static LumenMirrorQualityTier ParseTier(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return LumenMirrorQualityTier.Auto;
            string t = raw.Trim();
            if (string.Equals(t, "Ultra12Gb", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "Ultra", StringComparison.OrdinalIgnoreCase))
                return LumenMirrorQualityTier.Ultra12Gb;
            if (string.Equals(t, "Balanced8Gb", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "Balanced", StringComparison.OrdinalIgnoreCase))
                return LumenMirrorQualityTier.Balanced8Gb;
            if (string.Equals(t, "Compact6Gb", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "Compact", StringComparison.OrdinalIgnoreCase))
                return LumenMirrorQualityTier.Compact6Gb;
            if (string.Equals(t, "EcoOff", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "Off", StringComparison.OrdinalIgnoreCase))
                return LumenMirrorQualityTier.EcoOff;
            return LumenMirrorQualityTier.Auto;
        }

        public static string ToConfigString(LumenMirrorQualityTier tier)
        {
            switch (tier)
            {
                case LumenMirrorQualityTier.Ultra12Gb: return "Ultra12Gb";
                case LumenMirrorQualityTier.Balanced8Gb: return "Balanced8Gb";
                case LumenMirrorQualityTier.Compact6Gb: return "Compact6Gb";
                case LumenMirrorQualityTier.EcoOff: return "EcoOff";
                default: return "Auto";
            }
        }

        public static string ToDisplayLabel(LumenMirrorQualityTier tier)
        {
            switch (tier)
            {
                case LumenMirrorQualityTier.Ultra12Gb: return "Ultra";
                case LumenMirrorQualityTier.Balanced8Gb: return "Balanced";
                case LumenMirrorQualityTier.Compact6Gb: return "Compact";
                case LumenMirrorQualityTier.EcoOff: return "Off";
                default: return "Auto";
            }
        }

        public static LumenMirrorTierSpec ResolveTierSpec(
            LumenMirrorQualityTier configuredTier,
            string vramProfileName,
            string longevityTierName,
            string thermalTierName,
            bool supportsCompute,
            bool highAccuracyRtBoost = false)
        {
            bool coldHibernated = string.Equals(longevityTierName, "ColdHibernated", StringComparison.OrdinalIgnoreCase);
            if (coldHibernated || configuredTier == LumenMirrorQualityTier.EcoOff)
            {
                return new LumenMirrorTierSpec(LumenMirrorQualityTier.EcoOff, 0, 0, 0, false, 0, 0, 0f);
            }

            LumenMirrorQualityTier effective;
            if (configuredTier == LumenMirrorQualityTier.Ultra12Gb ||
                configuredTier == LumenMirrorQualityTier.Balanced8Gb ||
                configuredTier == LumenMirrorQualityTier.Compact6Gb)
            {
                effective = configuredTier;
            }
            else
            {
                bool isCompact =
                    string.Equals(longevityTierName, "Survival6Gb", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(longevityTierName, "EcoBattery", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(vramProfileName, "Longevity6Gb", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(thermalTierName, "severe", StringComparison.OrdinalIgnoreCase);

                bool isBalanced =
                    string.Equals(longevityTierName, "Balanced", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(vramProfileName, "Laptop8Gb", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(thermalTierName, "moderate", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(thermalTierName, "moderate_30", StringComparison.OrdinalIgnoreCase);

                effective = isCompact
                    ? LumenMirrorQualityTier.Compact6Gb
                    : (isBalanced ? LumenMirrorQualityTier.Balanced8Gb : LumenMirrorQualityTier.Ultra12Gb);
            }

            switch (effective)
            {
                case LumenMirrorQualityTier.Ultra12Gb:
                    return new LumenMirrorTierSpec(
                        effective, 8, 4, 8,
                        ssgiEnabled: supportsCompute,
                        ssgiRayCount: supportsCompute ? (highAccuracyRtBoost ? 12 : 8) : 0,
                        probeUpdatesPerFrame: 32,
                        estimatedVramMb: supportsCompute ? 6.4f : 0.1f);
                case LumenMirrorQualityTier.Balanced8Gb:
                    return new LumenMirrorTierSpec(
                        effective, 6, 3, 6,
                        ssgiEnabled: supportsCompute,
                        ssgiRayCount: supportsCompute ? 4 : 0,
                        probeUpdatesPerFrame: 24,
                        estimatedVramMb: supportsCompute ? 4.2f : 0.05f);
                case LumenMirrorQualityTier.Compact6Gb:
                    return new LumenMirrorTierSpec(
                        effective, 4, 3, 4,
                        ssgiEnabled: false,
                        ssgiRayCount: 0,
                        probeUpdatesPerFrame: 16,
                        estimatedVramMb: 0.02f);
                default:
                    return new LumenMirrorTierSpec(LumenMirrorQualityTier.EcoOff, 0, 0, 0, false, 0, 0, 0f);
            }
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(1e-6f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static float SafeNonNegative(float v) =>
            (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) ? 0f : v;

        private static float ClampChannel(float v, float lo, float hi) =>
            (float.IsNaN(v) || float.IsInfinity(v)) ? 1f : Mathf.Clamp(v, lo, hi);
    }
}
