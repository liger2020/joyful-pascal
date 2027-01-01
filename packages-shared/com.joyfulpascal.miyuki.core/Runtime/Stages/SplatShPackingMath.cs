using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// 20-byte packed FP16 Band-1 Spherical Harmonics (9 half-floats = R/G/B x 3 L1 bases + 1 pad half)
    /// stored in 5 uint32 words via Mathf.FloatToHalf. Keeps SplatGpuData strictly at 64 bytes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SplatShL1Packed
    {
        public uint W0; // (R0, R1)
        public uint W1; // (R2, G0)
        public uint W2; // (G1, G2)
        public uint W3; // (B0, B1)
        public uint W4; // (B2, 0)

        public const int StrideBytes = 20;

        public static SplatShL1Packed Pack(
            float r0, float r1, float r2,
            float g0, float g1, float g2,
            float b0, float b1, float b2)
        {
            return new SplatShL1Packed
            {
                W0 = PackTwoHalves(r0, r1),
                W1 = PackTwoHalves(r2, g0),
                W2 = PackTwoHalves(g1, g2),
                W3 = PackTwoHalves(b0, b1),
                W4 = PackTwoHalves(b2, 0f)
            };
        }

        public void Unpack(
            out float r0, out float r1, out float r2,
            out float g0, out float g1, out float g2,
            out float b0, out float b1, out float b2)
        {
            r0 = Mathf.HalfToFloat((ushort)(W0 & 0xFFFFu));
            r1 = Mathf.HalfToFloat((ushort)(W0 >> 16));
            r2 = Mathf.HalfToFloat((ushort)(W1 & 0xFFFFu));
            g0 = Mathf.HalfToFloat((ushort)(W1 >> 16));
            g1 = Mathf.HalfToFloat((ushort)(W2 & 0xFFFFu));
            g2 = Mathf.HalfToFloat((ushort)(W2 >> 16));
            b0 = Mathf.HalfToFloat((ushort)(W3 & 0xFFFFu));
            b1 = Mathf.HalfToFloat((ushort)(W3 >> 16));
            b2 = Mathf.HalfToFloat((ushort)(W4 & 0xFFFFu));
        }

        private static uint PackTwoHalves(float lo, float hi)
        {
            float clo = (float.IsNaN(lo) || float.IsInfinity(lo)) ? 0f : Mathf.Clamp(lo, -65000f, 65000f);
            float chi = (float.IsNaN(hi) || float.IsInfinity(hi)) ? 0f : Mathf.Clamp(hi, -65000f, 65000f);
            return (uint)Mathf.FloatToHalf(clo) | ((uint)Mathf.FloatToHalf(chi) << 16);
        }
    }

    /// <summary>
    /// 48-byte packed Band-1..3 Spherical Harmonics (15 RGB coeffs = 45 biased-uint8 quantized scalars +
    /// 3 per-band peak scale bytes [L1, L2, L3] packed into 12 little-endian uint32 words).
    /// Matches HLSL StructuredBuffer&lt;SplatShL3Packed&gt; and WebGL2 12-texel RGBA8 DataTexture byte-for-byte.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SplatShL3Packed
    {
        public uint W0;
        public uint W1;
        public uint W2;
        public uint W3;
        public uint W4;
        public uint W5;
        public uint W6;
        public uint W7;
        public uint W8;
        public uint W9;
        public uint W10;
        public uint W11;

        public const int StrideBytes = 48;
        public const float MaxBandCoeff = 2.5f;

        private const float ShC1 = 0.4886025119029199f;
        private const float ShC2_0 = 1.0925484305920792f;
        private const float ShC2_1 = -1.0925484305920792f;
        private const float ShC2_2 = 0.31539156525252005f;
        private const float ShC2_3 = -1.0925484305920792f;
        private const float ShC2_4 = 0.5462742152960396f;
        private const float ShC3_0 = -0.5900435899266435f;
        private const float ShC3_1 = 2.890611442640554f;
        private const float ShC3_2 = -0.4570457994644658f;
        private const float ShC3_3 = 0.3731763325901154f;
        private const float ShC3_4 = -0.4570457994644658f;
        private const float ShC3_5 = 1.445305721320277f;
        private const float ShC3_6 = -0.5900435899266435f;

        /// <summary>
        /// Packs 45 interleaved floats [basis0_R, basis0_G, basis0_B, ..., basis14_B] into 48 bytes.
        /// </summary>
        public static SplatShL3Packed Pack(float[] interleavedRgb45)
        {
            if (interleavedRgb45 == null || interleavedRgb45.Length < 45)
            {
                return default;
            }

            float m1 = FindBandMaxAbs(interleavedRgb45, 0, 3);
            float m2 = FindBandMaxAbs(interleavedRgb45, 3, 8);
            float m3 = FindBandMaxAbs(interleavedRgb45, 8, 15);

            byte s1U8 = EncodeBandScaleByte(m1);
            byte s2U8 = EncodeBandScaleByte(m2);
            byte s3U8 = EncodeBandScaleByte(m3);

            float s1 = (s1U8 / 255f) * MaxBandCoeff;
            float s2 = (s2U8 / 255f) * MaxBandCoeff;
            float s3 = (s3U8 / 255f) * MaxBandCoeff;

            byte[] buf = new byte[48];
            for (int k = 0; k < 15; k++)
            {
                float sc = k < 3 ? s1 : (k < 8 ? s2 : s3);
                for (int c = 0; c < 3; c++)
                {
                    float raw = interleavedRgb45[k * 3 + c];
                    if (float.IsNaN(raw) || float.IsInfinity(raw)) raw = 0f;
                    int q = sc > 1e-6f
                        ? (int)Math.Round(Mathf.Clamp(raw / sc, -1f, 1f) * 127.0, MidpointRounding.ToEven)
                        : 0;
                    buf[k * 3 + c] = (byte)Mathf.Clamp(q + 128, 1, 255);
                }
            }
            buf[45] = s1U8;
            buf[46] = s2U8;
            buf[47] = s3U8;

            return new SplatShL3Packed
            {
                W0 = PackWord(buf, 0),
                W1 = PackWord(buf, 4),
                W2 = PackWord(buf, 8),
                W3 = PackWord(buf, 12),
                W4 = PackWord(buf, 16),
                W5 = PackWord(buf, 20),
                W6 = PackWord(buf, 24),
                W7 = PackWord(buf, 28),
                W8 = PackWord(buf, 32),
                W9 = PackWord(buf, 36),
                W10 = PackWord(buf, 40),
                W11 = PackWord(buf, 44)
            };
        }

        public void Unpack(float[] dstInterleavedRgb45)
        {
            if (dstInterleavedRgb45 == null || dstInterleavedRgb45.Length < 45) return;

            float s1 = (GetByte(45) / 255f) * MaxBandCoeff;
            float s2 = (GetByte(46) / 255f) * MaxBandCoeff;
            float s3 = (GetByte(47) / 255f) * MaxBandCoeff;

            for (int k = 0; k < 15; k++)
            {
                float sc = k < 3 ? s1 : (k < 8 ? s2 : s3);
                for (int c = 0; c < 3; c++)
                {
                    int idx = k * 3 + c;
                    dstInterleavedRgb45[idx] = ((GetByte(idx) - 128f) / 127f) * sc;
                }
            }
        }

        public static Vector3 EvaluateShRgb(Vector3 dcRgb, in SplatShL3Packed sh, Vector3 viewDirLocal, int shDegree)
        {
            if (shDegree <= 0)
            {
                return new Vector3(Mathf.Clamp01(dcRgb.x), Mathf.Clamp01(dcRgb.y), Mathf.Clamp01(dcRgb.z));
            }
            float len = viewDirLocal.magnitude;
            Vector3 d = len > 1e-6f ? (viewDirLocal / len) : Vector3.forward;
            float x = d.x, y = d.y, z = d.z;
            float xx = x * x, yy = y * y, zz = z * z;
            float xy = x * y, yz = y * z, xz = x * z;

            float[] coeffs = new float[45];
            sh.Unpack(coeffs);

            float[] basis =
            {
                -ShC1 * y,
                ShC1 * z,
                -ShC1 * x,
                ShC2_0 * xy,
                ShC2_1 * yz,
                ShC2_2 * (2f * zz - xx - yy),
                ShC2_3 * xz,
                ShC2_4 * (xx - yy),
                ShC3_0 * y * (3f * xx - yy),
                ShC3_1 * (xy * z),
                ShC3_2 * y * (4f * zz - xx - yy),
                ShC3_3 * z * (2f * zz - 3f * xx - 3f * yy),
                ShC3_4 * x * (4f * zz - xx - yy),
                ShC3_5 * z * (xx - yy),
                ShC3_6 * x * (xx - 3f * yy)
            };

            int count = SplatShPackingMath.GetBasisCountForDegree(shDegree);
            float r = dcRgb.x, g = dcRgb.y, b = dcRgb.z;
            for (int k = 0; k < count; k++)
            {
                float bk = basis[k];
                r += bk * coeffs[k * 3];
                g += bk * coeffs[k * 3 + 1];
                b += bk * coeffs[k * 3 + 2];
            }
            return new Vector3(Mathf.Clamp01(r), Mathf.Clamp01(g), Mathf.Clamp01(b));
        }

        public byte GetByte(int byteIndex)
        {
            uint word = (byteIndex >> 2) switch
            {
                0 => W0, 1 => W1, 2 => W2, 3 => W3,
                4 => W4, 5 => W5, 6 => W6, 7 => W7,
                8 => W8, 9 => W9, 10 => W10, 11 => W11,
                _ => 0u
            };
            return (byte)((word >> ((byteIndex & 3) * 8)) & 0xFFu);
        }

        private static float FindBandMaxAbs(float[] arr, int startBasis, int endBasis)
        {
            float m = 0f;
            for (int k = startBasis; k < endBasis; k++)
            {
                for (int c = 0; c < 3; c++)
                {
                    float v = arr[k * 3 + c];
                    if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                    float a = Mathf.Abs(v);
                    if (a > m) m = a;
                }
            }
            return Mathf.Min(MaxBandCoeff, m);
        }

        private static byte EncodeBandScaleByte(float bandMax)
        {
            if (bandMax <= 1e-6f) return 0;
            return (byte)Mathf.Clamp(Mathf.CeilToInt((bandMax / MaxBandCoeff) * 255f), 1, 255);
        }

        private static uint PackWord(byte[] buf, int off)
        {
            return (uint)buf[off] |
                   ((uint)buf[off + 1] << 8) |
                   ((uint)buf[off + 2] << 16) |
                   ((uint)buf[off + 3] << 24);
        }
    }

    /// <summary>
    /// Shared Spherical Harmonics DC-to-color and band-count math kept in exact parity with
    /// splatShMath.js and MiyukiGaussianSplat.shader.
    /// </summary>
    public static class SplatShPackingMath
    {
        public const float ShC0 = 0.28209479177387814f;

        public static float ShDcToColor(float dc)
        {
            if (float.IsNaN(dc) || float.IsInfinity(dc)) return 0.5f;
            return Mathf.Clamp01(0.5f + ShC0 * dc);
        }

        public static int GetBasisCountForDegree(int shDegree)
        {
            return shDegree == 1 ? 3 : (shDegree == 2 ? 8 : (shDegree >= 3 ? 15 : 0));
        }
    }
}
