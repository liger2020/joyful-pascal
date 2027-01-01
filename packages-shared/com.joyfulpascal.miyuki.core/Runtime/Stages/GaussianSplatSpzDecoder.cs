using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Bounded gzip decompression, NGSP header validation, and v2/v3 quaternion + SH decoding
    /// for Niantic Labs .spz Gaussian Splat payloads.
    /// </summary>
    public static class GaussianSplatSpzDecoder
    {
        public const uint SpzMagicNgsp = 0x5053474Eu;

        /// <summary>
        /// Validates a gzipped Niantic Labs .spz file on disk (reparse-point guard, gzip magic 0x1F 0x8B,
        /// bounded &lt;= 64 MiB decompression bomb defense, NGSP header, version 2..3, point cap &lt;= 250,000).
        /// </summary>
        public static bool TryValidateSpzFile(string path, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(path) || PathSecurityHelper.IsUncOrDevicePath(path))
            {
                error = "Invalid or UNC .spz path.";
                return false;
            }
            if (!File.Exists(path) || PathSecurityHelper.HasReparsePointInPath(path))
            {
                error = "Missing or reparse-point .spz path.";
                return false;
            }
            var info = new FileInfo(path);
            if (info.Length < 18 || info.Length > GaussianSplatParser.MaxFileBytes)
            {
                error = $".spz file length ({info.Length}) out of allowed bounds.";
                return false;
            }
            byte[] gzBytes = File.ReadAllBytes(path);
            return TryValidateSpzBytes(gzBytes, out _, out _, out _, out error);
        }

        /// <summary>
        /// Validates a gzipped .spz buffer with strict bounded decompression (&lt;= 64 MiB) and NGSP header checks.
        /// </summary>
        public static bool TryValidateSpzBytes(
            byte[] gzBytes,
            out int numPoints,
            out int version,
            out int uncompressedLength,
            out string error)
        {
            numPoints = 0;
            version = 0;
            uncompressedLength = 0;
            error = string.Empty;

            if (!TryGunzipBounded(gzBytes, GaussianSplatParser.MaxFileBytes, out byte[] raw, out error))
            {
                return false;
            }
            uncompressedLength = raw.Length;
            return TryValidateSpzRawHeader(raw, out numPoints, out version, out _, out _, out error);
        }

        /// <summary>
        /// Parses a gzipped Niantic Labs SPZ v2/v3 Gaussian Splat payload (including SH degree 0..3 &amp; flags byte 14)
        /// strictly inside 64 MiB decompression cap and configured splat count cap.
        /// </summary>
        public static bool TryParseSpzBytes(
            byte[] gzBytes,
            out GaussianSplatAsset asset,
            out string error,
            string sourceName = "spz",
            int maxSplatCount = GaussianSplatParser.MaxSplatCount)
        {
            asset = null;
            error = string.Empty;

            int safeCap = maxSplatCount > 0
                ? Math.Min(maxSplatCount, GaussianSplatParser.MaxDesktopSplatCount)
                : GaussianSplatParser.MaxSplatCount;
            int maxUncompressedBytes = safeCap > GaussianSplatParser.MaxSplatCount
                ? GaussianSplatParser.MaxDesktopUncompressedSpzBytes
                : GaussianSplatParser.MaxFileBytes;
            int maxHeaderPoints = GaussianSplatParser.MaxDesktopSplatCount;
            if (!TryGunzipBounded(gzBytes, maxUncompressedBytes, out byte[] raw, out error))
            {
                return false;
            }
            if (!TryValidateSpzRawHeader(raw, out int numPoints, out int version, out int shDegree, out int fracBits, out error, maxHeaderPoints))
            {
                return false;
            }

            bool antialiased = (raw[14] & 0x01) != 0;
            int posBytes = numPoints * 9;
            int alphaBytes = numPoints;
            int colorBytes = numPoints * 3;
            int scaleBytes = numPoints * 3;
            int rotBytesPerPoint = version == 3 ? 4 : 3;
            int rotBytes = numPoints * rotBytesPerPoint;
            int shCoeffsPerChannel = shDegree == 1 ? 3 : (shDegree == 2 ? 8 : (shDegree == 3 ? 15 : 0));
            long minExpected = 16L + posBytes + alphaBytes + colorBytes + scaleBytes + rotBytes +
                               (long)numPoints * shCoeffsPerChannel * 3L;
            if (raw.Length < minExpected)
            {
                error = $".spz payload truncated: expected at least {minExpected} bytes for {numPoints} points, got {raw.Length}.";
                return false;
            }

            int posOff = 16;
            int alphaOff = posOff + posBytes;
            int colorOff = alphaOff + alphaBytes;
            int scaleOff = colorOff + colorBytes;
            int rotOff = scaleOff + scaleBytes;
            int shOff = rotOff + rotBytes;

            float invPosScale = 1f / (1 << Math.Clamp(fracBits, 0, 24));
            int stride = GaussianSplatParser.ComputeDecimationStrideInternal(numPoints, safeCap);
            int estimatedCap = (numPoints + stride - 1) / stride;
            var kept = new List<SplatGpuData>(estimatedCap);
            List<SplatShL1Packed> keptShL1 = shDegree >= 1 ? new List<SplatShL1Packed>(estimatedCap) : null;
            List<SplatShL3Packed> keptShL3 = shDegree >= 1 ? new List<SplatShL3Packed>(estimatedCap) : null;
            float[] shScratch = shDegree >= 1 ? new float[45] : null;

            for (int i = 0; i < numPoints; i += stride)
            {
                int pIdx = posOff + i * 9;
                float px = ReadSigned24LE(raw, pIdx) * invPosScale;
                float py = ReadSigned24LE(raw, pIdx + 3) * invPosScale;
                float pz = ReadSigned24LE(raw, pIdx + 6) * invPosScale;
                if (!GaussianSplatParser.IsFiniteCoordPublic(px) ||
                    !GaussianSplatParser.IsFiniteCoordPublic(py) ||
                    !GaussianSplatParser.IsFiniteCoordPublic(pz))
                {
                    continue;
                }

                float alpha = Mathf.Clamp01(raw[alphaOff + i] / 255f);

                int cIdx = colorOff + i * 3;
                float r = Mathf.Clamp01(0.5f + SplatShPackingMath.ShC0 * ((raw[cIdx] - 128f) / (0.15f * 255f)));
                float g = Mathf.Clamp01(0.5f + SplatShPackingMath.ShC0 * ((raw[cIdx + 1] - 128f) / (0.15f * 255f)));
                float b = Mathf.Clamp01(0.5f + SplatShPackingMath.ShC0 * ((raw[cIdx + 2] - 128f) / (0.15f * 255f)));

                int sIdx = scaleOff + i * 3;
                float sx = Mathf.Clamp(Mathf.Exp((raw[sIdx] / 16f) - 10f), GaussianSplatParser.MinSplatScaleInternal, GaussianSplatParser.MaxSplatScaleInternal);
                float sy = Mathf.Clamp(Mathf.Exp((raw[sIdx + 1] / 16f) - 10f), GaussianSplatParser.MinSplatScaleInternal, GaussianSplatParser.MaxSplatScaleInternal);
                float sz = Mathf.Clamp(Mathf.Exp((raw[sIdx + 2] / 16f) - 10f), GaussianSplatParser.MinSplatScaleInternal, GaussianSplatParser.MaxSplatScaleInternal);

                Vector4 rot;
                if (version == 3)
                {
                    int rIdx = rotOff + i * 4;
                    uint packed = (uint)(raw[rIdx] | (raw[rIdx + 1] << 8) | (raw[rIdx + 2] << 16) | (raw[rIdx + 3] << 24));
                    rot = UnpackSpzV3Quaternion(packed);
                }
                else
                {
                    int rIdx = rotOff + i * 3;
                    float rx = (raw[rIdx] / 127.5f) - 1f;
                    float ry = (raw[rIdx + 1] / 127.5f) - 1f;
                    float rz = (raw[rIdx + 2] / 127.5f) - 1f;
                    float rw = Mathf.Sqrt(Mathf.Max(0f, 1f - (rx * rx + ry * ry + rz * rz)));
                    rot = GaussianSplatParser.NormalizeQuaternionXYZWPublic(rx, ry, rz, rw);
                }

                kept.Add(new SplatGpuData
                {
                    Position = new Vector3(px, py, pz),
                    Opacity = alpha,
                    Scale = new Vector3(sx, sy, sz),
                    Pad0 = 0f,
                    Rotation = rot,
                    Color = new Vector4(r, g, b, alpha)
                });

                if (shDegree >= 1)
                {
                    Array.Clear(shScratch, 0, 45);
                    long ptShBase = shOff + (long)i * shCoeffsPerChannel * 3L;
                    for (int k = 0; k < shCoeffsPerChannel; k++)
                    {
                        int kOff = (int)(ptShBase + k * 3);
                        shScratch[k * 3] = (raw[kOff] - 128f) / 128f;
                        shScratch[k * 3 + 1] = (raw[kOff + 1] - 128f) / 128f;
                        shScratch[k * 3 + 2] = (raw[kOff + 2] - 128f) / 128f;
                    }
                    keptShL3.Add(SplatShL3Packed.Pack(shScratch));
                    keptShL1.Add(SplatShL1Packed.Pack(
                        shScratch[0], shScratch[3], shScratch[6],
                        shScratch[1], shScratch[4], shScratch[7],
                        shScratch[2], shScratch[5], shScratch[8]));
                }
            }

            if (kept.Count == 0)
            {
                error = ".spz payload contained zero valid finite splats.";
                return false;
            }

            asset = GaussianSplatParser.FinalizeAssetInternal(
                kept.ToArray(),
                numPoints,
                stride,
                string.IsNullOrWhiteSpace(sourceName) ? "spz" : sourceName.Trim(),
                isProceduralFallback: false,
                shL1: keptShL1 != null ? keptShL1.ToArray() : null,
                shL3: keptShL3 != null ? keptShL3.ToArray() : null,
                shDegree: shDegree,
                antialiased: antialiased);
            return true;
        }

        private static bool TryGunzipBounded(byte[] gzBytes, int maxOutBytes, out byte[] raw, out string error)
        {
            raw = null;
            error = string.Empty;
            if (gzBytes == null || gzBytes.Length < 18)
            {
                error = ".spz data is empty or too short for gzip header.";
                return false;
            }
            if (gzBytes.Length > GaussianSplatParser.MaxFileBytes)
            {
                error = $".spz compressed payload exceeds {GaussianSplatParser.MaxFileBytes} byte safety limit.";
                return false;
            }
            if (gzBytes[0] != 0x1F || gzBytes[1] != 0x8B)
            {
                error = ".spz payload is missing gzip magic header (0x1F 0x8B).";
                return false;
            }

            try
            {
                using var inMs = new MemoryStream(gzBytes, writable: false);
                using var gz = new GZipStream(inMs, CompressionMode.Decompress);
                using var outMs = new MemoryStream();
                byte[] buf = new byte[16384];
                int total = 0;
                int read;
                while ((read = gz.Read(buf, 0, buf.Length)) > 0)
                {
                    total += read;
                    if (total > maxOutBytes)
                    {
                        error = $".spz decompressed stream exceeded {maxOutBytes} byte decompression-bomb safety cap.";
                        return false;
                    }
                    outMs.Write(buf, 0, read);
                }
                raw = outMs.ToArray();
                return true;
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is IOException)
            {
                error = $"Invalid .spz gzip stream: {ex.Message}";
                return false;
            }
        }

        private static bool TryValidateSpzRawHeader(
            byte[] raw,
            out int numPoints,
            out int version,
            out int shDegree,
            out int fracBits,
            out string error,
            int maxPointCap = GaussianSplatParser.MaxSplatCount)
        {
            numPoints = 0;
            version = 0;
            shDegree = 0;
            fracBits = 12;
            error = string.Empty;

            if (raw == null || raw.Length < 16)
            {
                error = ".spz header truncated (< 16 bytes).";
                return false;
            }
            uint magic = (uint)(raw[0] | (raw[1] << 8) | (raw[2] << 16) | (raw[3] << 24));
            if (magic != SpzMagicNgsp)
            {
                error = $"Invalid .spz magic 0x{magic:X8} (expected NGSP 0x5053474E).";
                return false;
            }
            uint rawVersion = (uint)(raw[4] | (raw[5] << 8) | (raw[6] << 16) | (raw[7] << 24));
            if (rawVersion != 2u && rawVersion != 3u)
            {
                error = $"Unsupported .spz version {rawVersion} (expected 2 or 3).";
                return false;
            }
            uint pointLimit = (uint)Math.Max(1, Math.Min(maxPointCap, GaussianSplatParser.MaxDesktopSplatCount));
            uint rawPoints = (uint)(raw[8] | (raw[9] << 8) | (raw[10] << 16) | (raw[11] << 24));
            if (rawPoints == 0u || rawPoints > pointLimit)
            {
                error = $".spz point count {rawPoints} out of allowed bounds [1..{pointLimit}].";
                return false;
            }
            int sh = raw[12];
            if (sh > 3)
            {
                error = $"Invalid .spz spherical harmonics degree {sh} (expected 0..3).";
                return false;
            }
            int fb = raw[13];
            if (fb > 24)
            {
                error = $"Invalid .spz fractionalBits {fb} (expected 0..24).";
                return false;
            }

            // M1: Always verify payload contains at least the minimum bytes for declared numPoints/version/shDegree
            int rotBytesPerPoint = rawVersion == 3u ? 4 : 3;
            int shCoeffsPerChannel = sh == 1 ? 3 : (sh == 2 ? 8 : (sh == 3 ? 15 : 0));
            long minExpected = 16L + (long)rawPoints * (9L + 1L + 3L + 3L + rotBytesPerPoint + shCoeffsPerChannel * 3L);
            if (raw.Length < minExpected)
            {
                error = $".spz payload truncated: expected at least {minExpected} bytes for {rawPoints} points, got {raw.Length}.";
                return false;
            }

            version = (int)rawVersion;
            numPoints = (int)rawPoints;
            shDegree = sh;
            fracBits = fb;
            return true;
        }

        private static int ReadSigned24LE(byte[] buf, int offset)
        {
            int val = buf[offset] | (buf[offset + 1] << 8) | (buf[offset + 2] << 16);
            if ((val & 0x800000) != 0)
            {
                val |= unchecked((int)0xFF000000);
            }
            return val;
        }

        private static Vector4 UnpackSpzV3Quaternion(uint packed)
        {
            // H5 / BP-22: Official nianticlabs/spz v3 smallest-three packs non-largest axes in DESCENDING
            // index order (3 -> 0); use 4 stack locals instead of per-splat managed array allocation.
            int largestIdx = (int)(packed >> 30) & 3;
            const float invSqrt2 = 0.70710678f;
            float c0 = 0f, c1 = 0f, c2 = 0f, c3 = 0f;
            float sumSq = 0f;
            uint comp = packed;
            for (int c = 3; c >= 0; c--)
            {
                if (c == largestIdx) continue;
                uint mag = comp & 0x1FFu;
                bool neg = (comp & 0x200u) != 0u;
                comp >>= 10;
                float v = (mag / 511f) * invSqrt2;
                if (neg) v = -v;
                if (c == 0) c0 = v;
                else if (c == 1) c1 = v;
                else if (c == 2) c2 = v;
                else c3 = v;
                sumSq += v * v;
            }
            float reconstructed = Mathf.Sqrt(Mathf.Max(0f, 1f - sumSq));
            if (largestIdx == 0) c0 = reconstructed;
            else if (largestIdx == 1) c1 = reconstructed;
            else if (largestIdx == 2) c2 = reconstructed;
            else c3 = reconstructed;
            return GaussianSplatParser.NormalizeQuaternionXYZWPublic(c0, c1, c2, c3);
        }
    }
}
