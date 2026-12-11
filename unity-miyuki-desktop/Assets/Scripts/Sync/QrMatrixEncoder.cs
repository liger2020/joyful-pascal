using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace JoyfulPascal.Desktop.Sync
{
    /// <summary>
    /// Pure C# ISO/IEC 18004 Byte-Mode QR Code encoder (Versions 1-12, Error Correction Level M)
    /// with GF(256) Reed-Solomon parity, 8-mask penalty scoring, and crisp Texture2D rendering.
    /// </summary>
    public static class QrMatrixEncoder
    {
        private readonly struct VersionSpec
        {
            public readonly int Version;
            public readonly int TotalCodewords;
            public readonly int DataCodewords;
            public readonly int EcCodewordsPerBlock;
            public readonly int Group1Blocks;
            public readonly int Group1DataPerBlock;
            public readonly int Group2Blocks;
            public readonly int Group2DataPerBlock;

            public VersionSpec(
                int version,
                int totalCodewords,
                int dataCodewords,
                int ecCodewordsPerBlock,
                int group1Blocks,
                int group1DataPerBlock,
                int group2Blocks,
                int group2DataPerBlock)
            {
                Version = version;
                TotalCodewords = totalCodewords;
                DataCodewords = dataCodewords;
                EcCodewordsPerBlock = ecCodewordsPerBlock;
                Group1Blocks = group1Blocks;
                Group1DataPerBlock = group1DataPerBlock;
                Group2Blocks = group2Blocks;
                Group2DataPerBlock = group2DataPerBlock;
            }
        }

        // ISO/IEC 18004 Error Correction Level M parameters for Versions 1..12
        private static readonly VersionSpec[] LevelMSpecs =
        {
            new VersionSpec(1,  26,  16,  10, 1, 16, 0, 0),
            new VersionSpec(2,  44,  28,  16, 1, 28, 0, 0),
            new VersionSpec(3,  70,  44,  26, 1, 44, 0, 0),
            new VersionSpec(4,  100, 64,  18, 2, 32, 0, 0),
            new VersionSpec(5,  134, 86,  24, 2, 43, 0, 0),
            new VersionSpec(6,  172, 108, 16, 4, 27, 0, 0),
            new VersionSpec(7,  196, 124, 18, 4, 31, 0, 0),
            new VersionSpec(8,  242, 154, 22, 2, 38, 2, 39),
            new VersionSpec(9,  292, 182, 22, 3, 36, 2, 37),
            new VersionSpec(10, 346, 216, 26, 4, 43, 1, 44),
            new VersionSpec(11, 404, 254, 30, 1, 50, 4, 51),
            new VersionSpec(12, 466, 290, 22, 6, 36, 2, 37)
        };

        public const int MinVersion = 1;
        public const int MaxVersion = 12;

        public static bool[,] EncodeUtf8(string text, out int version)
        {
            if (text == null) text = string.Empty;
            byte[] payload = Encoding.UTF8.GetBytes(text);
            return EncodeBytes(payload, out version);
        }

        public static bool[,] EncodeBytes(byte[] payload, out int version)
        {
            if (payload == null) payload = Array.Empty<byte>();

            VersionSpec spec = SelectVersion(payload.Length);
            version = spec.Version;
            int size = version * 4 + 17;

            byte[] dataCodewords = BuildByteModeDataCodewords(payload, spec);
            byte[] finalStream = BuildInterleavedCodewords(dataCodewords, spec);

            bool[,] modules = new bool[size, size];
            bool[,] isFunction = new bool[size, size];

            DrawFunctionPatterns(modules, isFunction, version, size);
            PlaceDataBits(modules, isFunction, finalStream, size);

            int bestMask = 0;
            int lowestPenalty = int.MaxValue;
            for (int mask = 0; mask < 8; mask++)
            {
                ApplyMask(modules, isFunction, size, mask);
                DrawFormatBits(modules, isFunction, size, mask);
                int penalty = ComputePenaltyScore(modules, size);
                if (penalty < lowestPenalty)
                {
                    lowestPenalty = penalty;
                    bestMask = mask;
                }
                ApplyMask(modules, isFunction, size, mask);
            }

            ApplyMask(modules, isFunction, size, bestMask);
            DrawFormatBits(modules, isFunction, size, bestMask);
            return modules;
        }

        public static Texture2D RenderToTexture2D(bool[,] modules, int pixelsPerModule = 6, int quietZone = 4)
        {
            if (modules == null) throw new ArgumentNullException(nameof(modules));
            int n = modules.GetLength(0);
            if (n <= 0 || modules.GetLength(1) != n)
            {
                throw new ArgumentException("QR matrix must be non-empty square.", nameof(modules));
            }

            int scale = Math.Max(1, pixelsPerModule);
            int qz = Math.Max(0, quietZone);
            int totalModules = n + qz * 2;
            int texSize = totalModules * scale;

            var tex = new Texture2D(texSize, texSize, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                name = "LanSyncQrCode",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };

            var dark = new Color32(11, 17, 32, 255);
            var light = new Color32(255, 255, 255, 255);
            var pixels = new Color32[texSize * texSize];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = light;
            }

            // Texture2D pixel row 0 is bottom-left; QR row 0 is top-left
            for (int qrRow = 0; qrRow < n; qrRow++)
            {
                for (int qrCol = 0; qrCol < n; qrCol++)
                {
                    if (!modules[qrRow, qrCol]) continue;

                    int pxStartX = (qz + qrCol) * scale;
                    int pxStartY = (totalModules - 1 - (qz + qrRow)) * scale;
                    for (int dy = 0; dy < scale; dy++)
                    {
                        int rowOffset = (pxStartY + dy) * texSize + pxStartX;
                        for (int dx = 0; dx < scale; dx++)
                        {
                            pixels[rowOffset + dx] = dark;
                        }
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return tex;
        }

        private static VersionSpec SelectVersion(int byteCount)
        {
            for (int i = 0; i < LevelMSpecs.Length; i++)
            {
                VersionSpec s = LevelMSpecs[i];
                int charCountBits = s.Version <= 9 ? 8 : 16;
                int requiredBits = 4 + charCountBits + byteCount * 8;
                if (requiredBits <= s.DataCodewords * 8)
                {
                    return s;
                }
            }

            throw new ArgumentException($"Payload length {byteCount} bytes exceeds QR Version {MaxVersion} Level M capacity.");
        }

        private static byte[] BuildByteModeDataCodewords(byte[] payload, VersionSpec spec)
        {
            int capacityBits = spec.DataCodewords * 8;
            var bits = new List<int>(capacityBits);

            void AppendBits(int val, int bitCount)
            {
                for (int i = bitCount - 1; i >= 0; i--)
                {
                    bits.Add((val >> i) & 1);
                }
            }

            // Byte mode = 0100
            AppendBits(0b0100, 4);
            AppendBits(payload.Length, spec.Version <= 9 ? 8 : 16);
            for (int i = 0; i < payload.Length; i++)
            {
                AppendBits(payload[i], 8);
            }

            int terminatorLen = Math.Min(4, capacityBits - bits.Count);
            for (int i = 0; i < terminatorLen; i++) bits.Add(0);

            while (bits.Count % 8 != 0) bits.Add(0);

            var codewords = new byte[spec.DataCodewords];
            int byteIdx = 0;
            for (int i = 0; i < bits.Count; i += 8)
            {
                int b = 0;
                for (int k = 0; k < 8; k++)
                {
                    b = (b << 1) | bits[i + k];
                }
                codewords[byteIdx++] = (byte)b;
            }

            bool toggle = true;
            while (byteIdx < codewords.Length)
            {
                codewords[byteIdx++] = toggle ? (byte)0xEC : (byte)0x11;
                toggle = !toggle;
            }

            return codewords;
        }

        private static byte[] BuildInterleavedCodewords(byte[] dataCodewords, VersionSpec spec)
        {
            int totalBlocks = spec.Group1Blocks + spec.Group2Blocks;
            var dataBlocks = new byte[totalBlocks][];
            var ecBlocks = new byte[totalBlocks][];
            byte[] rsGen = ComputeReedSolomonGenerator(spec.EcCodewordsPerBlock);

            int offset = 0;
            int maxDataLen = 0;
            for (int b = 0; b < totalBlocks; b++)
            {
                int len = b < spec.Group1Blocks ? spec.Group1DataPerBlock : spec.Group2DataPerBlock;
                var block = new byte[len];
                Buffer.BlockCopy(dataCodewords, offset, block, 0, len);
                offset += len;

                dataBlocks[b] = block;
                ecBlocks[b] = ComputeReedSolomonRemainder(block, rsGen, spec.EcCodewordsPerBlock);
                if (len > maxDataLen) maxDataLen = len;
            }

            var interleaved = new List<byte>(spec.TotalCodewords);
            for (int i = 0; i < maxDataLen; i++)
            {
                for (int b = 0; b < totalBlocks; b++)
                {
                    if (i < dataBlocks[b].Length) interleaved.Add(dataBlocks[b][i]);
                }
            }
            for (int i = 0; i < spec.EcCodewordsPerBlock; i++)
            {
                for (int b = 0; b < totalBlocks; b++)
                {
                    interleaved.Add(ecBlocks[b][i]);
                }
            }

            return interleaved.ToArray();
        }

        private static byte[] ComputeReedSolomonGenerator(int degree)
        {
            var poly = new byte[degree];
            poly[degree - 1] = 1;
            byte root = 1;

            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    poly[j] = GfMul(poly[j], root);
                    if (j + 1 < degree)
                    {
                        poly[j] ^= poly[j + 1];
                    }
                }
                root = GfMul(root, 0x02);
            }

            return poly;
        }

        private static byte[] ComputeReedSolomonRemainder(byte[] data, byte[] gen, int ecLen)
        {
            var result = new byte[ecLen];
            for (int i = 0; i < data.Length; i++)
            {
                byte factor = (byte)(data[i] ^ result[0]);
                Buffer.BlockCopy(result, 1, result, 0, ecLen - 1);
                result[ecLen - 1] = 0;
                for (int j = 0; j < ecLen; j++)
                {
                    result[j] ^= GfMul(gen[j], factor);
                }
            }
            return result;
        }

        private static byte GfMul(byte x, byte y)
        {
            int z = 0;
            for (int bit = 7; bit >= 0; bit--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> bit) & 1) * x;
            }
            return (byte)z;
        }

        private static void DrawFunctionPatterns(bool[,] modules, bool[,] isFunction, int version, int size)
        {
            // Timing patterns
            for (int i = 0; i < size; i++)
            {
                bool dark = i % 2 == 0;
                SetFunctionModule(modules, isFunction, 6, i, dark);
                SetFunctionModule(modules, isFunction, i, 6, dark);
            }

            // Three finder patterns + separators
            DrawFinderPattern(modules, isFunction, size, 3, 3);
            DrawFinderPattern(modules, isFunction, size, 3, size - 4);
            DrawFinderPattern(modules, isFunction, size, size - 4, 3);

            // Alignment patterns
            int[] alignPos = GetAlignmentPatternPositions(version, size);
            for (int i = 0; i < alignPos.Length; i++)
            {
                for (int j = 0; j < alignPos.Length; j++)
                {
                    bool overlapsFinder =
                        (i == 0 && j == 0) ||
                        (i == 0 && j == alignPos.Length - 1) ||
                        (i == alignPos.Length - 1 && j == 0);
                    if (!overlapsFinder)
                    {
                        DrawAlignmentPattern(modules, isFunction, alignPos[i], alignPos[j]);
                    }
                }
            }

            // Dark module
            SetFunctionModule(modules, isFunction, size - 8, 8, true);

            // Reserve format info cells
            DrawFormatBits(modules, isFunction, size, 0);

            // Version info (Versions >= 7)
            if (version >= 7)
            {
                DrawVersionBits(modules, isFunction, version, size);
            }
        }

        private static int[] GetAlignmentPatternPositions(int version, int size)
        {
            if (version <= 1) return Array.Empty<int>();
            if (version <= 6) return new[] { 6, size - 7 };
            int mid = (6 + (size - 7)) / 2;
            return new[] { 6, mid, size - 7 };
        }

        private static void DrawFinderPattern(bool[,] modules, bool[,] isFunction, int size, int centerRow, int centerCol)
        {
            for (int dr = -4; dr <= 4; dr++)
            {
                for (int dc = -4; dc <= 4; dc++)
                {
                    int r = centerRow + dr;
                    int c = centerCol + dc;
                    if (r < 0 || r >= size || c < 0 || c >= size) continue;
                    int dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                    bool dark = dist != 2 && dist != 4;
                    SetFunctionModule(modules, isFunction, r, c, dark);
                }
            }
        }

        private static void DrawAlignmentPattern(bool[,] modules, bool[,] isFunction, int centerRow, int centerCol)
        {
            for (int dr = -2; dr <= 2; dr++)
            {
                for (int dc = -2; dc <= 2; dc++)
                {
                    int dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                    SetFunctionModule(modules, isFunction, centerRow + dr, centerCol + dc, dist != 1);
                }
            }
        }

        private static void DrawFormatBits(bool[,] modules, bool[,] isFunction, int size, int mask)
        {
            // Error correction level M = 00
            int data = (0b00 << 3) | (mask & 0x7);
            int rem = data;
            for (int i = 0; i < 10; i++)
            {
                rem = (rem << 1) ^ (((rem >> 9) & 1) * 0x537);
            }
            int bits = ((data << 10) | rem) ^ 0x5412;

            for (int i = 0; i <= 5; i++) SetFunctionModule(modules, isFunction, i, 8, ((bits >> i) & 1) != 0);
            SetFunctionModule(modules, isFunction, 7, 8, ((bits >> 6) & 1) != 0);
            SetFunctionModule(modules, isFunction, 8, 8, ((bits >> 7) & 1) != 0);
            SetFunctionModule(modules, isFunction, 8, 7, ((bits >> 8) & 1) != 0);
            for (int i = 9; i < 15; i++) SetFunctionModule(modules, isFunction, 8, 14 - i, ((bits >> i) & 1) != 0);

            for (int i = 0; i < 8; i++) SetFunctionModule(modules, isFunction, 8, size - 1 - i, ((bits >> i) & 1) != 0);
            for (int i = 8; i < 15; i++) SetFunctionModule(modules, isFunction, size - 15 + i, 8, ((bits >> i) & 1) != 0);
        }

        private static void DrawVersionBits(bool[,] modules, bool[,] isFunction, int version, int size)
        {
            int rem = version;
            for (int i = 0; i < 12; i++)
            {
                rem = (rem << 1) ^ (((rem >> 11) & 1) * 0x1F25);
            }
            int bits = (version << 12) | rem;

            for (int i = 0; i < 18; i++)
            {
                bool bit = ((bits >> i) & 1) != 0;
                int a = size - 11 + (i % 3);
                int b = i / 3;
                SetFunctionModule(modules, isFunction, b, a, bit);
                SetFunctionModule(modules, isFunction, a, b, bit);
            }
        }

        private static void SetFunctionModule(bool[,] modules, bool[,] isFunction, int row, int col, bool dark)
        {
            modules[row, col] = dark;
            isFunction[row, col] = true;
        }

        private static void PlaceDataBits(bool[,] modules, bool[,] isFunction, byte[] codewords, int size)
        {
            int bitIndex = 0;
            int totalBits = codewords.Length * 8;
            bool upward = true;

            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < size; vert++)
                {
                    int row = upward ? (size - 1 - vert) : vert;
                    for (int lr = 0; lr < 2; lr++)
                    {
                        int col = right - lr;
                        if (isFunction[row, col]) continue;

                        bool bit = false;
                        if (bitIndex < totalBits)
                        {
                            bit = ((codewords[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1) != 0;
                            bitIndex++;
                        }
                        modules[row, col] = bit;
                    }
                }
                upward = !upward;
            }
        }

        private static void ApplyMask(bool[,] modules, bool[,] isFunction, int size, int mask)
        {
            for (int r = 0; r < size; r++)
            {
                for (int c = 0; c < size; c++)
                {
                    if (isFunction[r, c]) continue;
                    bool invert = mask switch
                    {
                        0 => (r + c) % 2 == 0,
                        1 => r % 2 == 0,
                        2 => c % 3 == 0,
                        3 => (r + c) % 3 == 0,
                        4 => ((r / 2) + (c / 3)) % 2 == 0,
                        5 => ((r * c) % 2) + ((r * c) % 3) == 0,
                        6 => (((r * c) % 2) + ((r * c) % 3)) % 2 == 0,
                        7 => (((r + c) % 2) + ((r * c) % 3)) % 2 == 0,
                        _ => false
                    };
                    if (invert) modules[r, c] = !modules[r, c];
                }
            }
        }

        private static int ComputePenaltyScore(bool[,] modules, int size)
        {
            int penalty = 0;

            // N1: 5+ consecutive same-color modules in rows/cols
            for (int r = 0; r < size; r++)
            {
                bool runColor = modules[r, 0];
                int runLen = 1;
                for (int c = 1; c < size; c++)
                {
                    if (modules[r, c] == runColor)
                    {
                        runLen++;
                    }
                    else
                    {
                        if (runLen >= 5) penalty += 3 + (runLen - 5);
                        runColor = modules[r, c];
                        runLen = 1;
                    }
                }
                if (runLen >= 5) penalty += 3 + (runLen - 5);
            }

            for (int c = 0; c < size; c++)
            {
                bool runColor = modules[0, c];
                int runLen = 1;
                for (int r = 1; r < size; r++)
                {
                    if (modules[r, c] == runColor)
                    {
                        runLen++;
                    }
                    else
                    {
                        if (runLen >= 5) penalty += 3 + (runLen - 5);
                        runColor = modules[r, c];
                        runLen = 1;
                    }
                }
                if (runLen >= 5) penalty += 3 + (runLen - 5);
            }

            // N2: 2x2 blocks of same color
            for (int r = 0; r < size - 1; r++)
            {
                for (int c = 0; c < size - 1; c++)
                {
                    bool color = modules[r, c];
                    if (modules[r, c + 1] == color &&
                        modules[r + 1, c] == color &&
                        modules[r + 1, c + 1] == color)
                    {
                        penalty += 3;
                    }
                }
            }

            // N3: finder-like 1:1:3:1:1 patterns
            for (int r = 0; r < size; r++)
            {
                for (int c = 0; c <= size - 11; c++)
                {
                    if (MatchesFinderLike11(modules, r, c, horizontal: true)) penalty += 40;
                }
            }
            for (int c = 0; c < size; c++)
            {
                for (int r = 0; r <= size - 11; r++)
                {
                    if (MatchesFinderLike11(modules, r, c, horizontal: false)) penalty += 40;
                }
            }

            // N4: dark module ratio deviation from 50%
            int darkCount = 0;
            for (int r = 0; r < size; r++)
            {
                for (int c = 0; c < size; c++)
                {
                    if (modules[r, c]) darkCount++;
                }
            }
            int total = size * size;
            int k = Math.Abs(darkCount * 20 - total * 10) / total;
            penalty += k * 10;

            return penalty;
        }

        private static bool MatchesFinderLike11(bool[,] modules, int r, int c, bool horizontal)
        {
            // Either 10111010000 or 00001011101
            bool a = true;
            bool b = true;
            for (int i = 0; i < 11; i++)
            {
                bool val = horizontal ? modules[r, c + i] : modules[r + i, c];
                bool patA = (i == 0 || i == 2 || i == 3 || i == 4 || i == 6);
                bool patB = (i == 4 || i == 6 || i == 7 || i == 8 || i == 10);
                if (val != patA) a = false;
                if (val != patB) b = false;
                if (!a && !b) return false;
            }
            return a || b;
        }
    }
}
