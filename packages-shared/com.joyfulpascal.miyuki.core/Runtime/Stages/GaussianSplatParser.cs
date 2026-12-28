using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// 64-byte 16-byte-aligned GPU record matching StructuredBuffer&lt;SplatGpuData&gt; in MiyukiGaussianSplat.shader.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SplatGpuData
    {
        public Vector3 Position;
        public float Opacity;
        public Vector3 Scale;
        public float Pad0;
        public Vector4 Rotation;
        public Vector4 Color;

        public const int StrideBytes = 64;
    }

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
    /// Parsed 3D Gaussian Splat scene data with floor-aligned bounds and derived room lighting tints.
    /// </summary>
    public sealed class GaussianSplatAsset
    {
        public string SourceName = "ProceduralCozyAlcove";
        public string SourcePath = string.Empty;
        public bool IsProceduralFallback;
        public SplatGpuData[] Splats = Array.Empty<SplatGpuData>();
        public SplatShL1Packed[] ShL1 = Array.Empty<SplatShL1Packed>();
        public int OriginalSplatCount;
        public int DecimationStride = 1;
        public Bounds Bounds;
        public float FloorMinX;
        public float FloorMaxX;
        public float FloorMinZ;
        public float FloorMaxZ;
        public float FloorShiftY;
        public Color AmbientTint = new Color(0.58f, 0.54f, 0.64f, 1f);
        public Color KeyTint = new Color(1.0f, 0.84f, 0.60f, 1f);

        public int Count => Splats != null ? Splats.Length : 0;
        public bool HasShL1 => ShL1 != null && ShL1.Length == Count && Count > 0;
    }

    /// <summary>
    /// Pure managed C# parser (zero unsafe code) for Antimatter15 binary .splat files,
    /// binary little-endian 3DGS .ply files, and a deterministic procedural Cozy Pastel Lantern Alcove fallback.
    /// </summary>
    public static class GaussianSplatParser
    {
        public const int MaxFileBytes = 64 * 1024 * 1024;
        public const int MaxSplatCount = 250_000;
        public const int SplatBinaryRecordBytes = 32;
        public const float ShC0 = 0.28209479177387814f;

        private const int MaxPlyHeaderBytes = 65536;
        private const float MinSplatScale = 0.001f;
        private const float MaxSplatScale = 5.0f;
        private const float MaxCoordAbsMeters = 1000.0f;

        private enum PlyScalarType
        {
            Float32,
            Float64,
            UInt8,
            Int8,
            UInt16,
            Int16,
            UInt32,
            Int32
        }

        private readonly struct PlyProperty
        {
            public readonly string Name;
            public readonly PlyScalarType Type;
            public readonly int Offset;
            public readonly int Size;

            public PlyProperty(string name, PlyScalarType type, int offset, int size)
            {
                Name = name;
                Type = type;
                Offset = offset;
                Size = size;
            }
        }

        public static bool TryLoadFromFile(string path, out GaussianSplatAsset asset, out string error)
        {
            asset = null;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(path))
            {
                error = "Gaussian splat file path is empty.";
                return false;
            }

            if (PathSecurityHelper.IsUncOrDevicePath(path))
            {
                error = "Refused UNC or device path for Gaussian splat file.";
                return false;
            }

            if (!File.Exists(path))
            {
                error = $"Gaussian splat file not found: {path}";
                return false;
            }

            if (PathSecurityHelper.HasReparsePointInPath(path))
            {
                error = "Refused symbolic link or junction for Gaussian splat file.";
                return false;
            }

            try
            {
                var info = new FileInfo(path);
                if (info.Length <= 0)
                {
                    error = "Gaussian splat file is empty.";
                    return false;
                }
                if (info.Length > MaxFileBytes)
                {
                    error = $"Gaussian splat file exceeds {MaxFileBytes / (1024 * 1024)} MiB safety limit ({info.Length} bytes).";
                    return false;
                }

                byte[] bytes = File.ReadAllBytes(path);
                string ext = Path.GetExtension(path);
                string stem = Path.GetFileNameWithoutExtension(path);

                bool ok;
                if (string.Equals(ext, ".splat", StringComparison.OrdinalIgnoreCase))
                {
                    ok = TryParseSplatBytes(bytes, out asset, out error, stem);
                }
                else if (string.Equals(ext, ".ply", StringComparison.OrdinalIgnoreCase))
                {
                    ok = TryParsePlyBytes(bytes, out asset, out error, stem);
                }
                else if (string.Equals(ext, ".spz", StringComparison.OrdinalIgnoreCase))
                {
                    ok = TryParseSpzBytes(bytes, out asset, out error, stem);
                }
                else
                {
                    error = $"Unsupported Gaussian splat extension '{ext}'. Expected .splat, .ply, or .spz.";
                    return false;
                }

                if (ok && asset != null)
                {
                    asset.SourcePath = path;
                }
                return ok;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                error = $"Failed reading Gaussian splat file: {ex.Message}";
                return false;
            }
        }

        /// <summary>
        /// Parses standard Antimatter15 binary .splat records (32 bytes/splat:
        /// float3 pos, float3 scale, byte4 rgba, byte4 rot[w,x,y,z] encoded as (b-128)/128).
        /// </summary>
        public static bool TryParseSplatBytes(
            byte[] bytes,
            out GaussianSplatAsset asset,
            out string error,
            string sourceName = "splat")
        {
            asset = null;
            error = string.Empty;

            if (bytes == null || bytes.Length == 0)
            {
                error = ".splat data is empty.";
                return false;
            }
            if (bytes.Length > MaxFileBytes)
            {
                error = $".splat payload exceeds {MaxFileBytes} byte safety limit.";
                return false;
            }
            if (bytes.Length < SplatBinaryRecordBytes || (bytes.Length % SplatBinaryRecordBytes) != 0)
            {
                error = $".splat payload byte length ({bytes.Length}) must be a positive multiple of {SplatBinaryRecordBytes}.";
                return false;
            }

            int rawCount = bytes.Length / SplatBinaryRecordBytes;
            int stride = ComputeDecimationStride(rawCount);
            int estimatedCap = (rawCount + stride - 1) / stride;
            var kept = new List<SplatGpuData>(estimatedCap);

            for (int i = 0; i < rawCount; i += stride)
            {
                int off = i * SplatBinaryRecordBytes;
                float px = ReadSingleLE(bytes, off);
                float py = ReadSingleLE(bytes, off + 4);
                float pz = ReadSingleLE(bytes, off + 8);
                if (!IsFiniteCoord(px) || !IsFiniteCoord(py) || !IsFiniteCoord(pz))
                {
                    continue;
                }

                float sx = SanitizeScale(ReadSingleLE(bytes, off + 12));
                float sy = SanitizeScale(ReadSingleLE(bytes, off + 16));
                float sz = SanitizeScale(ReadSingleLE(bytes, off + 20));

                float r = bytes[off + 24] / 255f;
                float g = bytes[off + 25] / 255f;
                float b = bytes[off + 26] / 255f;
                float a = bytes[off + 27] / 255f;
                if (a <= 0.002f)
                {
                    continue;
                }

                float rw = (bytes[off + 28] - 128f) / 128f;
                float rx = (bytes[off + 29] - 128f) / 128f;
                float ry = (bytes[off + 30] - 128f) / 128f;
                float rz = (bytes[off + 31] - 128f) / 128f;
                Vector4 rot = NormalizeQuaternionXYZW(rx, ry, rz, rw);

                kept.Add(new SplatGpuData
                {
                    Position = new Vector3(px, py, pz),
                    Opacity = Mathf.Clamp01(a),
                    Scale = new Vector3(sx, sy, sz),
                    Pad0 = 0f,
                    Rotation = rot,
                    Color = new Vector4(r, g, b, Mathf.Clamp01(a))
                });
            }

            if (kept.Count == 0)
            {
                error = ".splat payload contained zero valid finite splats.";
                return false;
            }

            asset = FinalizeAsset(
                kept.ToArray(),
                rawCount,
                stride,
                string.IsNullOrWhiteSpace(sourceName) ? "splat" : sourceName.Trim(),
                isProceduralFallback: false);
            return true;
        }

        public const uint SpzMagicNgsp = 0x5053474Eu;

        /// <summary>
        /// Validates a gzipped Niantic Labs .spz file on disk (reparse-point guard, gzip magic 0x1F 0x8B,
        /// bounded <= 64 MiB decompression bomb defense, NGSP header, version 2..3, point cap <= 250,000).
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
            if (info.Length < 18 || info.Length > MaxFileBytes)
            {
                error = $".spz file length ({info.Length}) out of allowed bounds.";
                return false;
            }
            byte[] gzBytes = File.ReadAllBytes(path);
            return TryValidateSpzBytes(gzBytes, out _, out _, out _, out error);
        }

        /// <summary>
        /// Validates a gzipped .spz buffer with strict bounded decompression (<= 64 MiB) and NGSP header checks.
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

            if (!TryGunzipBounded(gzBytes, MaxFileBytes, out byte[] raw, out error))
            {
                return false;
            }
            uncompressedLength = raw.Length;
            return TryValidateSpzRawHeader(raw, out numPoints, out version, out _, out _, out error);
        }

        /// <summary>
        /// Parses a gzipped Niantic Labs SPZ v2/v3 Gaussian Splat payload strictly inside 64 MiB / 250k splat caps.
        /// </summary>
        public static bool TryParseSpzBytes(
            byte[] gzBytes,
            out GaussianSplatAsset asset,
            out string error,
            string sourceName = "spz")
        {
            asset = null;
            error = string.Empty;

            if (!TryGunzipBounded(gzBytes, MaxFileBytes, out byte[] raw, out error))
            {
                return false;
            }
            if (!TryValidateSpzRawHeader(raw, out int numPoints, out int version, out int shDegree, out int fracBits, out error))
            {
                return false;
            }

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

            float invPosScale = 1f / (1 << Math.Clamp(fracBits, 0, 24));
            int stride = ComputeDecimationStride(numPoints);
            int estimatedCap = (numPoints + stride - 1) / stride;
            var kept = new List<SplatGpuData>(estimatedCap);

            for (int i = 0; i < numPoints; i += stride)
            {
                int pIdx = posOff + i * 9;
                float px = ReadSigned24LE(raw, pIdx) * invPosScale;
                float py = ReadSigned24LE(raw, pIdx + 3) * invPosScale;
                float pz = ReadSigned24LE(raw, pIdx + 6) * invPosScale;
                if (!IsFiniteCoord(px) || !IsFiniteCoord(py) || !IsFiniteCoord(pz))
                {
                    continue;
                }

                float alpha = Mathf.Clamp01(raw[alphaOff + i] / 255f);

                int cIdx = colorOff + i * 3;
                float r = Mathf.Clamp01(0.5f + ShC0 * ((raw[cIdx] - 128f) / (0.15f * 255f)));
                float g = Mathf.Clamp01(0.5f + ShC0 * ((raw[cIdx + 1] - 128f) / (0.15f * 255f)));
                float b = Mathf.Clamp01(0.5f + ShC0 * ((raw[cIdx + 2] - 128f) / (0.15f * 255f)));

                int sIdx = scaleOff + i * 3;
                float sx = Mathf.Clamp(Mathf.Exp((raw[sIdx] / 16f) - 10f), MinSplatScale, MaxSplatScale);
                float sy = Mathf.Clamp(Mathf.Exp((raw[sIdx + 1] / 16f) - 10f), MinSplatScale, MaxSplatScale);
                float sz = Mathf.Clamp(Mathf.Exp((raw[sIdx + 2] / 16f) - 10f), MinSplatScale, MaxSplatScale);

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
                    rot = NormalizeQuaternionXYZW(rx, ry, rz, rw);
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
            }

            if (kept.Count == 0)
            {
                error = ".spz payload contained zero valid finite splats.";
                return false;
            }

            asset = FinalizeAsset(
                kept.ToArray(),
                numPoints,
                stride,
                string.IsNullOrWhiteSpace(sourceName) ? "spz" : sourceName.Trim(),
                isProceduralFallback: false);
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
            if (gzBytes.Length > maxOutBytes)
            {
                error = $".spz compressed payload exceeds {maxOutBytes} byte safety limit.";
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
            out string error)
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
            uint rawPoints = (uint)(raw[8] | (raw[9] << 8) | (raw[10] << 16) | (raw[11] << 24));
            if (rawPoints == 0u || rawPoints > (uint)MaxSplatCount)
            {
                error = $".spz point count {rawPoints} out of allowed bounds [1..{MaxSplatCount}].";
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
            // H5: Official nianticlabs/spz v3 smallest-three packs non-largest axes in DESCENDING index order (3 -> 0).
            int largestIdx = (int)(packed >> 30) & 3;
            const float invSqrt2 = 0.70710678f;
            float[] comps = new float[4];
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
                comps[c] = v;
                sumSq += v * v;
            }
            comps[largestIdx] = Mathf.Sqrt(Mathf.Max(0f, 1f - sumSq));
            return NormalizeQuaternionXYZW(comps[0], comps[1], comps[2], comps[3]);
        }

        /// <summary>
        /// Parses binary little-endian 3DGS .ply files supporting x,y,z, scale_0..2 (via exp),
        /// rot_0..3 (normalized), f_dc_0..2 (via 0.5 + ShC0 * dc), and opacity (via sigmoid).
        /// </summary>
        public static bool TryParsePlyBytes(
            byte[] bytes,
            out GaussianSplatAsset asset,
            out string error,
            string sourceName = "ply")
        {
            asset = null;
            error = string.Empty;

            if (bytes == null || bytes.Length == 0)
            {
                error = ".ply data is empty.";
                return false;
            }
            if (bytes.Length > MaxFileBytes)
            {
                error = $".ply payload exceeds {MaxFileBytes} byte safety limit.";
                return false;
            }

            if (!TryLocatePlyHeaderEnd(bytes, out int headerEndOffset, out string headerText))
            {
                error = "Invalid .ply header: missing end_header marker.";
                return false;
            }

            string[] lines = headerText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            if (lines.Length == 0 || !string.Equals(lines[0].Trim(), "ply", StringComparison.Ordinal))
            {
                error = "Invalid .ply header: file must start with 'ply'.";
                return false;
            }

            bool isBinaryLE = false;
            int vertexCount = -1;
            bool inVertexElement = false;
            bool seenVertexElement = false;
            bool inPrecedingElement = false;
            int currentPrecedingCount = 0;
            int currentPrecedingStride = 0;
            long precedingElementsBytes = 0;
            var properties = new List<PlyProperty>(32);
            int vertexStride = 0;

            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith("comment", StringComparison.Ordinal))
                {
                    continue;
                }
                if (string.Equals(line, "end_header", StringComparison.Ordinal))
                {
                    break;
                }

                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;

                if (string.Equals(parts[0], "format", StringComparison.Ordinal))
                {
                    if (parts.Length >= 2 && string.Equals(parts[1], "binary_little_endian", StringComparison.Ordinal))
                    {
                        isBinaryLE = true;
                    }
                    else
                    {
                        error = $"Unsupported .ply format '{line}'. Only 'binary_little_endian 1.0' is supported.";
                        return false;
                    }
                }
                else if (string.Equals(parts[0], "element", StringComparison.Ordinal))
                {
                    if (inPrecedingElement)
                    {
                        precedingElementsBytes += (long)currentPrecedingCount * currentPrecedingStride;
                        inPrecedingElement = false;
                        currentPrecedingCount = 0;
                        currentPrecedingStride = 0;
                    }

                    if (parts.Length >= 3 && string.Equals(parts[1], "vertex", StringComparison.Ordinal))
                    {
                        if (seenVertexElement)
                        {
                            error = "Duplicate 'element vertex' declaration in .ply header.";
                            return false;
                        }
                        if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out vertexCount) || vertexCount <= 0)
                        {
                            error = $"Invalid .ply vertex count in '{line}'.";
                            return false;
                        }
                        inVertexElement = true;
                        seenVertexElement = true;
                    }
                    else
                    {
                        inVertexElement = false;
                        if (!seenVertexElement)
                        {
                            if (parts.Length < 3 ||
                                !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out currentPrecedingCount) ||
                                currentPrecedingCount < 0)
                            {
                                error = $"Invalid .ply element declaration '{line}'.";
                                return false;
                            }
                            inPrecedingElement = true;
                            currentPrecedingStride = 0;
                        }
                    }
                }
                else if (string.Equals(parts[0], "property", StringComparison.Ordinal))
                {
                    if (inVertexElement)
                    {
                        if (parts.Length >= 2 && string.Equals(parts[1], "list", StringComparison.Ordinal))
                        {
                            error = "Variable-length list properties inside .ply vertex elements are not supported.";
                            return false;
                        }
                        if (parts.Length < 3 || !TryParsePlyScalarType(parts[1], out PlyScalarType scalarType, out int scalarSize))
                        {
                            error = $"Unsupported .ply property declaration: '{line}'.";
                            return false;
                        }

                        properties.Add(new PlyProperty(parts[2], scalarType, vertexStride, scalarSize));
                        vertexStride += scalarSize;
                    }
                    else if (inPrecedingElement)
                    {
                        if (parts.Length >= 2 && string.Equals(parts[1], "list", StringComparison.Ordinal))
                        {
                            error = "Variable-length list elements preceding .ply vertex element are not supported.";
                            return false;
                        }
                        if (parts.Length < 3 || !TryParsePlyScalarType(parts[1], out _, out int scalarSize))
                        {
                            error = $"Unsupported .ply preceding element property declaration: '{line}'.";
                            return false;
                        }
                        currentPrecedingStride += scalarSize;
                    }
                }
            }

            if (!isBinaryLE)
            {
                error = "Invalid .ply header: missing 'format binary_little_endian 1.0'.";
                return false;
            }
            if (vertexCount <= 0 || vertexStride <= 0)
            {
                error = "Invalid .ply header: missing vertex element or properties.";
                return false;
            }

            long vertexDataOffsetLong = headerEndOffset + precedingElementsBytes;
            long requiredBytes = vertexDataOffsetLong + (long)vertexCount * vertexStride;
            if (vertexDataOffsetLong < headerEndOffset || requiredBytes > bytes.Length)
            {
                error = $"Truncated .ply binary payload: expected at least {requiredBytes} bytes, found {bytes.Length}.";
                return false;
            }
            int vertexDataOffset = (int)vertexDataOffsetLong;

            int idxX = FindPropertyIndex(properties, "x");
            int idxY = FindPropertyIndex(properties, "y");
            int idxZ = FindPropertyIndex(properties, "z");
            if (idxX < 0 || idxY < 0 || idxZ < 0)
            {
                error = "Invalid .ply header: vertex element must define x, y, and z properties.";
                return false;
            }

            int idxScale0 = FindPropertyIndex(properties, "scale_0");
            int idxScale1 = FindPropertyIndex(properties, "scale_1");
            int idxScale2 = FindPropertyIndex(properties, "scale_2");
            int idxRot0 = FindPropertyIndex(properties, "rot_0");
            int idxRot1 = FindPropertyIndex(properties, "rot_1");
            int idxRot2 = FindPropertyIndex(properties, "rot_2");
            int idxRot3 = FindPropertyIndex(properties, "rot_3");
            int idxDc0 = FindPropertyIndex(properties, "f_dc_0");
            int idxDc1 = FindPropertyIndex(properties, "f_dc_1");
            int idxDc2 = FindPropertyIndex(properties, "f_dc_2");
            int idxRed = FindPropertyIndex(properties, "red");
            int idxGreen = FindPropertyIndex(properties, "green");
            int idxBlue = FindPropertyIndex(properties, "blue");
            int idxOpacity = FindPropertyIndex(properties, "opacity");

            bool hasScales = idxScale0 >= 0 && idxScale1 >= 0 && idxScale2 >= 0;
            bool hasRot = idxRot0 >= 0 && idxRot1 >= 0 && idxRot2 >= 0 && idxRot3 >= 0;
            bool hasShDc = idxDc0 >= 0 && idxDc1 >= 0 && idxDc2 >= 0;
            bool hasRgb = idxRed >= 0 && idxGreen >= 0 && idxBlue >= 0;

            // Optional Band-1 Spherical Harmonics (f_rest_0..8 for L1-only, or channel-major L2=24 / L3=45).
            // L2/L3 higher bands are intentionally trimmed to keep VRAM lean while preserving view-dependent sheen.
            int[] idxShL1 = ResolvePlyShL1Indices(properties);
            bool hasShL1 = idxShL1 != null;

            int stride = ComputeDecimationStride(vertexCount);
            int estimatedCap = (vertexCount + stride - 1) / stride;
            var kept = new List<SplatGpuData>(estimatedCap);
            List<SplatShL1Packed> keptShL1 = hasShL1 ? new List<SplatShL1Packed>(estimatedCap) : null;

            for (int i = 0; i < vertexCount; i += stride)
            {
                int recOff = vertexDataOffset + i * vertexStride;
                float px = ReadPlyScalar(bytes, recOff, properties[idxX]);
                float py = ReadPlyScalar(bytes, recOff, properties[idxY]);
                float pz = ReadPlyScalar(bytes, recOff, properties[idxZ]);
                if (!IsFiniteCoord(px) || !IsFiniteCoord(py) || !IsFiniteCoord(pz))
                {
                    continue;
                }

                float sx = 0.04f;
                float sy = 0.04f;
                float sz = 0.04f;
                if (hasScales)
                {
                    sx = SanitizeExpScale(ReadPlyScalar(bytes, recOff, properties[idxScale0]));
                    sy = SanitizeExpScale(ReadPlyScalar(bytes, recOff, properties[idxScale1]));
                    sz = SanitizeExpScale(ReadPlyScalar(bytes, recOff, properties[idxScale2]));
                }

                Vector4 rot = new Vector4(0f, 0f, 0f, 1f);
                if (hasRot)
                {
                    float rw = ReadPlyScalar(bytes, recOff, properties[idxRot0]);
                    float rx = ReadPlyScalar(bytes, recOff, properties[idxRot1]);
                    float ry = ReadPlyScalar(bytes, recOff, properties[idxRot2]);
                    float rz = ReadPlyScalar(bytes, recOff, properties[idxRot3]);
                    rot = NormalizeQuaternionXYZW(rx, ry, rz, rw);
                }

                float r = 0.72f;
                float g = 0.72f;
                float b = 0.72f;
                if (hasShDc)
                {
                    r = ShDcToColor(ReadPlyScalar(bytes, recOff, properties[idxDc0]));
                    g = ShDcToColor(ReadPlyScalar(bytes, recOff, properties[idxDc1]));
                    b = ShDcToColor(ReadPlyScalar(bytes, recOff, properties[idxDc2]));
                }
                else if (hasRgb)
                {
                    r = ReadPlyColorChannel(bytes, recOff, properties[idxRed]);
                    g = ReadPlyColorChannel(bytes, recOff, properties[idxGreen]);
                    b = ReadPlyColorChannel(bytes, recOff, properties[idxBlue]);
                }

                float opacity = 0.90f;
                if (idxOpacity >= 0)
                {
                    opacity = SigmoidOpacity(ReadPlyScalar(bytes, recOff, properties[idxOpacity]));
                }
                if (opacity <= 0.002f)
                {
                    continue;
                }

                kept.Add(new SplatGpuData
                {
                    Position = new Vector3(px, py, pz),
                    Opacity = opacity,
                    Scale = new Vector3(sx, sy, sz),
                    Pad0 = 0f,
                    Rotation = rot,
                    Color = new Vector4(r, g, b, opacity)
                });

                if (hasShL1)
                {
                    keptShL1.Add(SplatShL1Packed.Pack(
                        ReadPlyScalar(bytes, recOff, properties[idxShL1[0]]),
                        ReadPlyScalar(bytes, recOff, properties[idxShL1[1]]),
                        ReadPlyScalar(bytes, recOff, properties[idxShL1[2]]),
                        ReadPlyScalar(bytes, recOff, properties[idxShL1[3]]),
                        ReadPlyScalar(bytes, recOff, properties[idxShL1[4]]),
                        ReadPlyScalar(bytes, recOff, properties[idxShL1[5]]),
                        ReadPlyScalar(bytes, recOff, properties[idxShL1[6]]),
                        ReadPlyScalar(bytes, recOff, properties[idxShL1[7]]),
                        ReadPlyScalar(bytes, recOff, properties[idxShL1[8]])));
                }
            }

            if (kept.Count == 0)
            {
                error = ".ply payload contained zero valid finite splats.";
                return false;
            }

            asset = FinalizeAsset(
                kept.ToArray(),
                vertexCount,
                stride,
                string.IsNullOrWhiteSpace(sourceName) ? "ply" : sourceName.Trim(),
                isProceduralFallback: false,
                shL1: hasShL1 ? keptShL1.ToArray() : null);
            return true;
        }

        /// <summary>
        /// Generates a deterministic, cozy pastel lantern alcove 3DGS fallback scene:
        /// stone floor plane at y=0, twilight arched backdrop (z &lt;= -1.2), arched twilight columns,
        /// and warm glowing paper lanterns so "Gaussian Splat Room" renders vividly out-of-the-box.
        /// </summary>
        public static GaussianSplatAsset GenerateCozyAlcoveFallbackSplats(int count = 1600)
        {
            int targetCount = Mathf.Clamp(count, 64, MaxSplatCount);
            var rng = new System.Random(3042026);
            var splats = new SplatGpuData[targetCount];

            int floorCount = Mathf.Max(16, Mathf.RoundToInt(targetCount * 0.28f));
            int wallCount = Mathf.Max(16, Mathf.RoundToInt(targetCount * 0.34f));
            int columnArchCount = Mathf.Max(16, Mathf.RoundToInt(targetCount * 0.20f));
            int lanternCount = targetCount - floorCount - wallCount - columnArchCount;

            int writeIdx = 0;

            float NextRange(float min, float max) => min + (float)rng.NextDouble() * (max - min);

            // 1. Stratified stone floor plane (y = 0.0..0.008, smooth overlapping coverage without zebra gaps;
            //    keep splats near/in front of avatar thin & flat at y=0 so boots stay crisp)
            int floorCols = Mathf.Max(8, Mathf.RoundToInt(Mathf.Sqrt(floorCount * 1.45f)));
            int floorRows = Mathf.Max(4, (floorCount + floorCols - 1) / floorCols);
            for (int i = 0; i < floorCount && writeIdx < targetCount; i++)
            {
                int colIdx = i % floorCols;
                int rowIdx = (i / floorCols) % floorRows;
                float u = (colIdx + (float)rng.NextDouble()) / floorCols;
                float v = (rowIdx + (float)rng.NextDouble()) / floorRows;
                float x = Mathf.Lerp(-3.3f, 3.3f, u);
                float z = Mathf.Lerp(-3.2f, 0.85f, v);
                float radial = Mathf.Clamp01(Mathf.Sqrt(x * x + (z + 0.6f) * (z + 0.6f)) / 3.6f);
                Color floorBase = Color.Lerp(
                    new Color(0.26f, 0.23f, 0.34f, 1f),
                    new Color(0.13f, 0.13f, 0.22f, 1f),
                    radial);
                // Warm lantern pool reflection under the alcove
                float warmPool = Mathf.Exp(-((x * x) * 0.22f + (z + 1.35f) * (z + 1.35f) * 0.45f));
                floorBase = Color.Lerp(floorBase, new Color(0.46f, 0.34f, 0.38f, 1f), warmPool * 0.42f);
                float tileVar = NextRange(-0.025f, 0.030f);
                Color col = ClampColor(new Color(floorBase.r + tileVar, floorBase.g + tileVar, floorBase.b + tileVar * 1.1f, 1f));
                float opacity = NextRange(0.84f, 0.96f);
                bool nearAvatar = z > -0.20f;
                float yPos = nearAvatar ? 0.0f : NextRange(0.0f, 0.006f);
                float yScale = nearAvatar ? 0.008f : NextRange(0.014f, 0.024f);
                splats[writeIdx++] = new SplatGpuData
                {
                    Position = new Vector3(x, yPos, z),
                    Opacity = opacity,
                    Scale = new Vector3(NextRange(0.36f, 0.52f), yScale, NextRange(0.46f, 0.64f)),
                    Pad0 = 0f,
                    Rotation = new Vector4(0f, 0f, 0f, 1f),
                    Color = new Vector4(col.r, col.g, col.b, opacity)
                };
            }

            // 2. Stratified curved twilight pastel alcove backdrop (strictly z <= -1.45, cohesive dusk gradient)
            int wallCols = Mathf.Max(8, Mathf.RoundToInt(Mathf.Sqrt(wallCount * 1.8f)));
            int wallRows = Mathf.Max(4, (wallCount + wallCols - 1) / wallCols);
            for (int i = 0; i < wallCount && writeIdx < targetCount; i++)
            {
                int colIdx = i % wallCols;
                int rowIdx = (i / wallCols) % wallRows;
                float u01 = (colIdx + 0.12f + (float)rng.NextDouble() * 0.76f) / wallCols;
                float hNorm = (rowIdx + 0.12f + (float)rng.NextDouble() * 0.76f) / wallRows;
                float u = u01 * 2f - 1f;
                float x = u * 3.8f;
                float curveBack = (1f - u * u) * 0.70f;
                float z = -2.35f - curveBack + NextRange(-0.16f, 0.08f);
                float y = 0.08f + hNorm * 3.15f;

                Color horizonWarm = new Color(0.74f, 0.44f, 0.56f, 1f);
                Color midTwilight = new Color(0.28f, 0.24f, 0.54f, 1f);
                Color zenithIndigo = new Color(0.11f, 0.14f, 0.34f, 1f);
                Color col = hNorm < 0.42f
                    ? Color.Lerp(horizonWarm, midTwilight, hNorm / 0.42f)
                    : Color.Lerp(midTwilight, zenithIndigo, (hNorm - 0.42f) / 0.58f);

                float jitter = NextRange(-0.03f, 0.035f);
                col = ClampColor(new Color(col.r + jitter, col.g + jitter * 0.8f, col.b + jitter, 1f));
                float opacity = NextRange(0.78f, 0.94f);
                splats[writeIdx++] = new SplatGpuData
                {
                    Position = new Vector3(x, y, z),
                    Opacity = opacity,
                    Scale = new Vector3(NextRange(0.30f, 0.46f), NextRange(0.26f, 0.40f), NextRange(0.10f, 0.16f)),
                    Pad0 = 0f,
                    Rotation = new Vector4(0f, 0f, 0f, 1f),
                    Color = new Vector4(col.r, col.g, col.b, opacity)
                };
            }

            // 3. Arched twilight columns & carved architrave framing the alcove (strictly z <= -1.45)
            int pillarCount = columnArchCount * 2 / 3;
            for (int i = 0; i < pillarCount && writeIdx < targetCount; i++)
            {
                bool leftSide = (i % 2) == 0;
                bool innerPair = (i % 4) < 2;
                float baseX = (leftSide ? -1f : 1f) * (innerPair ? 1.55f : 2.55f);
                float baseZ = innerPair ? -1.68f : -2.02f;
                float angle = NextRange(0f, Mathf.PI * 2f);
                float radius = NextRange(0.03f, 0.13f);
                float y = 0.06f + ((float)(i / 4) / Mathf.Max(1, pillarCount / 4)) * 2.45f + NextRange(-0.06f, 0.06f);
                y = Mathf.Clamp(y, 0.06f, 2.55f);

                Color plaster = Color.Lerp(
                    new Color(0.38f, 0.32f, 0.50f, 1f),
                    new Color(0.66f, 0.54f, 0.64f, 1f),
                    Mathf.Clamp01(y / 2.55f));
                float opacity = NextRange(0.84f, 0.96f);
                splats[writeIdx++] = new SplatGpuData
                {
                    Position = new Vector3(baseX + Mathf.Cos(angle) * radius, y, Mathf.Min(-1.42f, baseZ + Mathf.Sin(angle) * radius)),
                    Opacity = opacity,
                    Scale = new Vector3(NextRange(0.08f, 0.13f), NextRange(0.15f, 0.22f), NextRange(0.08f, 0.13f)),
                    Pad0 = 0f,
                    Rotation = new Vector4(0f, 0f, 0f, 1f),
                    Color = new Vector4(plaster.r, plaster.g, plaster.b, opacity)
                };
            }

            int archCount = columnArchCount - pillarCount;
            for (int i = 0; i < archCount && writeIdx < targetCount; i++)
            {
                float t = ((i + 0.5f) / Mathf.Max(1, archCount)) * Mathf.PI + NextRange(-0.04f, 0.04f);
                t = Mathf.Clamp(t, 0f, Mathf.PI);
                float x = Mathf.Cos(t) * 1.62f;
                float y = 1.92f + Mathf.Sin(t) * 0.72f;
                float z = -1.68f + NextRange(-0.10f, 0.08f);
                Color archCol = Color.Lerp(
                    new Color(0.68f, 0.54f, 0.66f, 1f),
                    new Color(0.88f, 0.70f, 0.58f, 1f),
                    Mathf.Sin(t));
                float opacity = NextRange(0.82f, 0.95f);
                splats[writeIdx++] = new SplatGpuData
                {
                    Position = new Vector3(x, y, z),
                    Opacity = opacity,
                    Scale = new Vector3(NextRange(0.11f, 0.16f), NextRange(0.10f, 0.14f), NextRange(0.08f, 0.12f)),
                    Pad0 = 0f,
                    Rotation = new Vector4(0f, 0f, 0f, 1f),
                    Color = new Vector4(archCol.r, archCol.g, archCol.b, opacity)
                };
            }

            // 4. Glowing warm paper lanterns & soft floating pastel bokeh well-framed behind avatar (strictly z <= -1.35)
            Vector3[] lanternCenters =
            {
                new Vector3(-1.25f, 1.56f, -1.56f),
                new Vector3(-0.68f, 1.96f, -1.66f),
                new Vector3(0.00f, 2.18f, -1.72f),
                new Vector3(0.68f, 1.96f, -1.66f),
                new Vector3(1.25f, 1.56f, -1.56f),
                new Vector3(-1.98f, 1.12f, -1.82f),
                new Vector3(1.98f, 1.12f, -1.82f)
            };

            for (int i = 0; i < lanternCount && writeIdx < targetCount; i++)
            {
                bool isBokeh = (i % 5) == 0;
                if (isBokeh)
                {
                    float bx = NextRange(-2.9f, 2.9f);
                    float by = NextRange(0.45f, 2.65f);
                    float bz = NextRange(-2.75f, -1.45f);
                    Color bokehCol = (i % 2 == 0)
                        ? new Color(1.00f, 0.78f, 0.48f, 1f)
                        : new Color(0.98f, 0.64f, 0.78f, 1f);
                    float opacity = NextRange(0.36f, 0.62f);
                    float rad = NextRange(0.045f, 0.095f);
                    splats[writeIdx++] = new SplatGpuData
                    {
                        Position = new Vector3(bx, by, bz),
                        Opacity = opacity,
                        Scale = new Vector3(rad, rad, rad),
                        Pad0 = 0f,
                        Rotation = new Vector4(0f, 0f, 0f, 1f),
                        Color = new Vector4(bokehCol.r, bokehCol.g, bokehCol.b, opacity)
                    };
                    continue;
                }

                Vector3 center = lanternCenters[i % lanternCenters.Length];
                bool isHalo = (i % 3) == 0;
                float spread = isHalo ? 0.13f : 0.055f;
                Vector3 pos = center + new Vector3(
                    NextRange(-spread, spread),
                    NextRange(-spread * 1.15f, spread * 1.15f),
                    NextRange(-spread * 0.5f, spread * 0.4f));
                pos.z = Mathf.Min(pos.z, -1.35f);

                bool peachLantern = (i % lanternCenters.Length) % 2 == 1;
                Color lanternCol = isHalo
                    ? (peachLantern ? new Color(1.00f, 0.58f, 0.52f, 1f) : new Color(1.00f, 0.74f, 0.34f, 1f))
                    : (peachLantern ? new Color(1.00f, 0.78f, 0.66f, 1f) : new Color(1.00f, 0.90f, 0.58f, 1f));
                float opacityL = isHalo ? NextRange(0.24f, 0.42f) : NextRange(0.86f, 0.98f);
                float radL = isHalo ? NextRange(0.11f, 0.18f) : NextRange(0.055f, 0.085f);
                splats[writeIdx++] = new SplatGpuData
                {
                    Position = pos,
                    Opacity = opacityL,
                    Scale = new Vector3(radL, radL * (isHalo ? 1.0f : 1.28f), radL),
                    Pad0 = 0f,
                    Rotation = new Vector4(0f, 0f, 0f, 1f),
                    Color = new Vector4(lanternCol.r, lanternCol.g, lanternCol.b, opacityL)
                };
            }

            return FinalizeAsset(
                splats,
                targetCount,
                decimationStride: 1,
                sourceName: "ProceduralCozyAlcove",
                isProceduralFallback: true);
        }

        public static float ShDcToColor(float dc)
        {
            if (float.IsNaN(dc) || float.IsInfinity(dc)) return 0.5f;
            return Mathf.Clamp01(0.5f + ShC0 * dc);
        }

        public static float SigmoidOpacity(float rawOpacity)
        {
            if (float.IsNaN(rawOpacity) || float.IsInfinity(rawOpacity)) return 0.5f;
            float clamped = Mathf.Clamp(rawOpacity, -20f, 20f);
            return 1f / (1f + Mathf.Exp(-clamped));
        }

        private static int[] ResolvePlyShL1Indices(List<PlyProperty> properties)
        {
            int maxRestIdx = -1;
            int restCount = 0;
            for (int i = 0; i < properties.Count; i++)
            {
                string name = properties[i].Name;
                if (name != null && name.StartsWith("f_rest_", StringComparison.Ordinal))
                {
                    if (int.TryParse(name.Substring(7), NumberStyles.Integer, CultureInfo.InvariantCulture, out int k) && k >= 0)
                    {
                        restCount++;
                        if (k > maxRestIdx) maxRestIdx = k;
                    }
                }
            }

            // Standard 3DGS channel-major layouts: L1=9 (stride 3), L2=24 (stride 8), L3=45 (stride 15).
            int totalSlots = maxRestIdx + 1;
            if (restCount < 9 || totalSlots < 9 || (totalSlots % 3) != 0)
            {
                return null;
            }

            int chStride = totalSlots / 3;
            if (chStride < 3) return null;

            var indices = new int[9];
            for (int c = 0; c < 3; c++)
            {
                for (int b = 0; b < 3; b++)
                {
                    int propIdx = FindPropertyIndex(properties, $"f_rest_{c * chStride + b}");
                    if (propIdx < 0) return null;
                    indices[c * 3 + b] = propIdx;
                }
            }
            return indices;
        }

        private static GaussianSplatAsset FinalizeAsset(
            SplatGpuData[] splats,
            int originalCount,
            int decimationStride,
            string sourceName,
            bool isProceduralFallback,
            SplatShL1Packed[] shL1 = null)
        {
            float minY = float.MaxValue;
            for (int i = 0; i < splats.Length; i++)
            {
                if (splats[i].Position.y < minY) minY = splats[i].Position.y;
            }
            if (float.IsInfinity(minY) || float.IsNaN(minY) || minY == float.MaxValue)
            {
                minY = 0f;
            }

            float shiftY = -minY;
            Vector3 minB = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 maxB = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            double ambR = 0.0, ambG = 0.0, ambB = 0.0, ambW = 0.0;
            double keyR = 0.0, keyG = 0.0, keyB = 0.0, keyW = 0.0;

            for (int i = 0; i < splats.Length; i++)
            {
                SplatGpuData s = splats[i];
                s.Position.y += shiftY;
                splats[i] = s;

                Vector3 p = s.Position;
                if (p.x < minB.x) minB.x = p.x;
                if (p.y < minB.y) minB.y = p.y;
                if (p.z < minB.z) minB.z = p.z;
                if (p.x > maxB.x) maxB.x = p.x;
                if (p.y > maxB.y) maxB.y = p.y;
                if (p.z > maxB.z) maxB.z = p.z;

                double w = Math.Max(0.001, (double)s.Opacity);
                double cr = Mathf.Clamp01(s.Color.x);
                double cg = Mathf.Clamp01(s.Color.y);
                double cb = Mathf.Clamp01(s.Color.z);
                ambR += cr * w;
                ambG += cg * w;
                ambB += cb * w;
                ambW += w;

                double lum = 0.2126 * cr + 0.7152 * cg + 0.0722 * cb;
                double kw = w * (0.20 + lum * lum * 2.5);
                keyR += cr * kw;
                keyG += cg * kw;
                keyB += cb * kw;
                keyW += kw;
            }

            // Compute XZ floor bounds from splats near the aligned floor plane (y <= 0.35m), falling back to full XZ bounds
            float floorMinX = float.MaxValue;
            float floorMaxX = float.MinValue;
            float floorMinZ = float.MaxValue;
            float floorMaxZ = float.MinValue;
            int floorSamples = 0;
            for (int i = 0; i < splats.Length; i++)
            {
                Vector3 p = splats[i].Position;
                if (p.y <= 0.35f)
                {
                    if (p.x < floorMinX) floorMinX = p.x;
                    if (p.x > floorMaxX) floorMaxX = p.x;
                    if (p.z < floorMinZ) floorMinZ = p.z;
                    if (p.z > floorMaxZ) floorMaxZ = p.z;
                    floorSamples++;
                }
            }
            if (floorSamples == 0)
            {
                floorMinX = minB.x;
                floorMaxX = maxB.x;
                floorMinZ = minB.z;
                floorMaxZ = maxB.z;
            }

            Color ambientTint = ambW > 1e-6
                ? new Color(
                    Mathf.Clamp01((float)(ambR / ambW)),
                    Mathf.Clamp01((float)(ambG / ambW)),
                    Mathf.Clamp01((float)(ambB / ambW)),
                    1f)
                : new Color(0.55f, 0.55f, 0.62f, 1f);

            Color keyTint = keyW > 1e-6
                ? new Color(
                    Mathf.Clamp01((float)(keyR / keyW)),
                    Mathf.Clamp01((float)(keyG / keyW)),
                    Mathf.Clamp01((float)(keyB / keyW)),
                    1f)
                : Color.Lerp(ambientTint, Color.white, 0.35f);

            var bounds = new Bounds();
            bounds.SetMinMax(minB, maxB);

            return new GaussianSplatAsset
            {
                SourceName = sourceName,
                IsProceduralFallback = isProceduralFallback,
                Splats = splats,
                ShL1 = shL1 ?? Array.Empty<SplatShL1Packed>(),
                OriginalSplatCount = originalCount,
                DecimationStride = decimationStride,
                Bounds = bounds,
                FloorMinX = floorMinX,
                FloorMaxX = floorMaxX,
                FloorMinZ = floorMinZ,
                FloorMaxZ = floorMaxZ,
                FloorShiftY = shiftY,
                AmbientTint = ambientTint,
                KeyTint = keyTint
            };
        }

        private static int ComputeDecimationStride(int rawCount)
        {
            if (rawCount <= MaxSplatCount) return 1;
            return (rawCount + MaxSplatCount - 1) / MaxSplatCount;
        }

        private static bool IsFiniteCoord(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v) && Mathf.Abs(v) <= MaxCoordAbsMeters;
        }

        private static float SanitizeScale(float s)
        {
            if (float.IsNaN(s) || float.IsInfinity(s) || s <= 0f) return 0.04f;
            return Mathf.Clamp(s, MinSplatScale, MaxSplatScale);
        }

        private static float SanitizeExpScale(float logScale)
        {
            if (float.IsNaN(logScale) || float.IsInfinity(logScale)) return 0.04f;
            float clamped = Mathf.Clamp(logScale, -10f, 3f);
            return Mathf.Clamp(Mathf.Exp(clamped), MinSplatScale, MaxSplatScale);
        }

        private static Vector4 NormalizeQuaternionXYZW(float x, float y, float z, float w)
        {
            if (float.IsNaN(x) || float.IsInfinity(x) ||
                float.IsNaN(y) || float.IsInfinity(y) ||
                float.IsNaN(z) || float.IsInfinity(z) ||
                float.IsNaN(w) || float.IsInfinity(w))
            {
                return new Vector4(0f, 0f, 0f, 1f);
            }
            float lenSq = x * x + y * y + z * z + w * w;
            if (lenSq <= 1e-8f)
            {
                return new Vector4(0f, 0f, 0f, 1f);
            }
            float invLen = 1f / Mathf.Sqrt(lenSq);
            return new Vector4(x * invLen, y * invLen, z * invLen, w * invLen);
        }

        private static Color ClampColor(Color c)
        {
            return new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), 1f);
        }

        private static bool TryLocatePlyHeaderEnd(byte[] bytes, out int headerEndOffset, out string headerText)
        {
            headerEndOffset = 0;
            headerText = string.Empty;

            int scanLimit = Math.Min(bytes.Length, MaxPlyHeaderBytes);
            int lineStart = 0;
            while (lineStart < scanLimit)
            {
                int newlineIdx = Array.IndexOf(bytes, (byte)'\n', lineStart, scanLimit - lineStart);
                if (newlineIdx < 0)
                {
                    return false;
                }

                int lineEnd = newlineIdx;
                if (lineEnd > lineStart && bytes[lineEnd - 1] == (byte)'\r')
                {
                    lineEnd--;
                }

                // Match standalone "end_header" line (ignoring leading/trailing ASCII whitespace on that line)
                int trimmedStart = lineStart;
                while (trimmedStart < lineEnd && (bytes[trimmedStart] == (byte)' ' || bytes[trimmedStart] == (byte)'\t'))
                {
                    trimmedStart++;
                }
                int trimmedEnd = lineEnd;
                while (trimmedEnd > trimmedStart && (bytes[trimmedEnd - 1] == (byte)' ' || bytes[trimmedEnd - 1] == (byte)'\t'))
                {
                    trimmedEnd--;
                }

                if (trimmedEnd - trimmedStart == 10 &&
                    bytes[trimmedStart] == (byte)'e' &&
                    bytes[trimmedStart + 1] == (byte)'n' &&
                    bytes[trimmedStart + 2] == (byte)'d' &&
                    bytes[trimmedStart + 3] == (byte)'_' &&
                    bytes[trimmedStart + 4] == (byte)'h' &&
                    bytes[trimmedStart + 5] == (byte)'e' &&
                    bytes[trimmedStart + 6] == (byte)'a' &&
                    bytes[trimmedStart + 7] == (byte)'d' &&
                    bytes[trimmedStart + 8] == (byte)'e' &&
                    bytes[trimmedStart + 9] == (byte)'r')
                {
                    headerEndOffset = newlineIdx + 1;
                    headerText = Encoding.ASCII.GetString(bytes, 0, newlineIdx);
                    return true;
                }

                lineStart = newlineIdx + 1;
            }

            return false;
        }

        private static bool TryParsePlyScalarType(string token, out PlyScalarType type, out int size)
        {
            switch (token)
            {
                case "float":
                case "float32":
                    type = PlyScalarType.Float32;
                    size = 4;
                    return true;
                case "double":
                case "float64":
                    type = PlyScalarType.Float64;
                    size = 8;
                    return true;
                case "uchar":
                case "uint8":
                    type = PlyScalarType.UInt8;
                    size = 1;
                    return true;
                case "char":
                case "int8":
                    type = PlyScalarType.Int8;
                    size = 1;
                    return true;
                case "ushort":
                case "uint16":
                    type = PlyScalarType.UInt16;
                    size = 2;
                    return true;
                case "short":
                case "int16":
                    type = PlyScalarType.Int16;
                    size = 2;
                    return true;
                case "uint":
                case "uint32":
                    type = PlyScalarType.UInt32;
                    size = 4;
                    return true;
                case "int":
                case "int32":
                    type = PlyScalarType.Int32;
                    size = 4;
                    return true;
                default:
                    type = PlyScalarType.Float32;
                    size = 0;
                    return false;
            }
        }

        private static int FindPropertyIndex(List<PlyProperty> properties, string name)
        {
            for (int i = 0; i < properties.Count; i++)
            {
                if (string.Equals(properties[i].Name, name, StringComparison.Ordinal))
                {
                    return i;
                }
            }
            return -1;
        }

        private static float ReadPlyColorChannel(byte[] bytes, int recOff, PlyProperty prop)
        {
            float raw = ReadPlyScalar(bytes, recOff, prop);
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return 0.5f;
            if (prop.Type == PlyScalarType.UInt16)
            {
                return Mathf.Clamp01(raw / 65535f);
            }
            if (prop.Type == PlyScalarType.UInt8 || raw > 1.0f)
            {
                return Mathf.Clamp01(raw / 255f);
            }
            return Mathf.Clamp01(raw);
        }

        private static float ReadPlyScalar(byte[] bytes, int recOff, PlyProperty prop)
        {
            int off = recOff + prop.Offset;
            switch (prop.Type)
            {
                case PlyScalarType.Float32:
                    return ReadSingleLE(bytes, off);
                case PlyScalarType.Float64:
                    return (float)ReadDoubleLE(bytes, off);
                case PlyScalarType.UInt8:
                    return bytes[off];
                case PlyScalarType.Int8:
                    return (sbyte)bytes[off];
                case PlyScalarType.UInt16:
                    return (ushort)(bytes[off] | (bytes[off + 1] << 8));
                case PlyScalarType.Int16:
                    return (short)(bytes[off] | (bytes[off + 1] << 8));
                case PlyScalarType.UInt32:
                    return (uint)(bytes[off] | (bytes[off + 1] << 8) | (bytes[off + 2] << 16) | (bytes[off + 3] << 24));
                case PlyScalarType.Int32:
                    return bytes[off] | (bytes[off + 1] << 8) | (bytes[off + 2] << 16) | (bytes[off + 3] << 24);
                default:
                    return 0f;
            }
        }

        private static float ReadSingleLE(byte[] buf, int offset)
        {
            if (BitConverter.IsLittleEndian)
            {
                return BitConverter.ToSingle(buf, offset);
            }
            byte[] tmp = { buf[offset + 3], buf[offset + 2], buf[offset + 1], buf[offset] };
            return BitConverter.ToSingle(tmp, 0);
        }

        private static double ReadDoubleLE(byte[] buf, int offset)
        {
            if (BitConverter.IsLittleEndian)
            {
                return BitConverter.ToDouble(buf, offset);
            }
            byte[] tmp =
            {
                buf[offset + 7], buf[offset + 6], buf[offset + 5], buf[offset + 4],
                buf[offset + 3], buf[offset + 2], buf[offset + 1], buf[offset]
            };
            return BitConverter.ToDouble(tmp, 0);
        }
    }
}
