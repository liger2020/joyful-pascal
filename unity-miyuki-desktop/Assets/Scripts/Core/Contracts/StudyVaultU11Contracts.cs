using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Storage;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Canonical Round 3 (#10 / U11) limits shared across Desktop storage, PDF diagram OCR,
    /// dense vector quantization, and concept knowledge-graph construction.
    /// </summary>
    public static class StudyVaultCaps
    {
        public const int MaxDocuments = 1000;
        public const int MaxTotalChunks = 25000;
        public const int MaxSyncedFsrsCards = 2000;
        public const int MaxChunksPerDocument = 256;
        public const long MaxVaultDiskBytes = 256L * 1024L * 1024L; // 256 MB total encrypted vault quota
        public const int OfflineVectorDim = 256;
        public const int MaxEmbeddingVectorDim = 1536;
        public const int MaxConceptNodes = 512;
        public const int MaxConceptEdges = 2048;

        // Bounded PDF embedded diagram / math OCR limits
        public const int MaxExtractedImagesPerPdf = 8;
        public const int MaxImageStreamBytes = 4 * 1024 * 1024;
        public const int MaxImageDimensionPx = 4096;
        public const long MaxImagePixels = 4096L * 4096L;
        public const long MaxTotalImageBytesPerPdf = 16L * 1024L * 1024L;
        public const int MaxDirectImageBytes = 16 * 1024 * 1024;
    }

    /// <summary>
    /// Deterministic cross-platform dense vector projection (256-dim FNV-1a signed feature hashing),
    /// symmetric int8 quantization, quantized cosine similarity, hybrid retrieval fusion, and
    /// concept mastery math matching tests/golden/u11_study_vault_kg_ocr_vectors.json 1:1.
    /// </summary>
    public static class StudyDenseVectorMath
    {
        private const uint FnvOffsetBasis = 2166136261u;
        private const uint FnvPrime = 16777619u;
        private const uint VectorShardMagic = 0x56553131u; // "VU11"
        private const int VectorShardVersion = 1;

        public static uint ComputeFnv1a32(string text)
        {
            if (string.IsNullOrEmpty(text)) return FnvOffsetBasis;
            byte[] utf8 = Encoding.UTF8.GetBytes(text);
            uint h = FnvOffsetBasis;
            for (int i = 0; i < utf8.Length; i++)
            {
                h ^= utf8[i];
                h *= FnvPrime;
            }
            return h;
        }

        public static int RoundHalfAwayFromZero(float x)
        {
            if (!float.IsFinite(x)) return 0;
            return x >= 0f ? (int)Math.Floor(x + 0.5) : (int)Math.Ceiling(x - 0.5);
        }

        public static float[] ProjectOfflineDense256(string text)
        {
            var vec = new float[StudyVaultCaps.OfflineVectorDim];
            if (string.IsNullOrWhiteSpace(text)) return vec;

            string lower = text.ToLowerInvariant();

            // 1. Word tokens ([a-z0-9_], len >= 2, max 128) weighted 2.0
            int wordCount = 0;
            var wordBuf = new StringBuilder(32);
            for (int i = 0; i <= lower.Length && wordCount < 128; i++)
            {
                char ch = i < lower.Length ? lower[i] : ' ';
                bool isWord = (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_';
                if (isWord)
                {
                    wordBuf.Append(ch);
                }
                else if (wordBuf.Length > 0)
                {
                    if (wordBuf.Length >= 2)
                    {
                        uint h = ComputeFnv1a32("w:" + wordBuf.ToString());
                        int idx = (int)(h & 255u);
                        float sign = ((h >> 8) & 1u) == 0u ? 1f : -1f;
                        vec[idx] += sign * 2f;
                        wordCount++;
                    }
                    wordBuf.Clear();
                }
            }

            // 2. Character 3-grams over normalized [a-z0-9] + single spaces (max 256) weighted 1.0
            var compactBuf = new StringBuilder(Math.Min(lower.Length, 1024));
            bool prevSpace = true;
            for (int i = 0; i < lower.Length && compactBuf.Length < 1024; i++)
            {
                char ch = lower[i];
                bool isAlnum = (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9');
                if (isAlnum)
                {
                    compactBuf.Append(ch);
                    prevSpace = false;
                }
                else if (!prevSpace)
                {
                    compactBuf.Append(' ');
                    prevSpace = true;
                }
            }
            string compact = compactBuf.ToString().Trim();
            if (compact.Length >= 3)
            {
                int triLimit = Math.Min(compact.Length - 2, 256);
                for (int i = 0; i < triLimit; i++)
                {
                    string tri = compact.Substring(i, 3);
                    if (tri[0] == ' ' && tri[1] == ' ' && tri[2] == ' ') continue;
                    uint h = ComputeFnv1a32("t:" + tri);
                    int idx = (int)(h & 255u);
                    float sign = ((h >> 8) & 1u) == 0u ? 1f : -1f;
                    vec[idx] += sign * 1f;
                }
            }

            double normSq = 0.0;
            for (int i = 0; i < vec.Length; i++) normSq += vec[i] * (double)vec[i];
            if (normSq > 1e-12)
            {
                float invNorm = (float)(1.0 / Math.Sqrt(normSq));
                for (int i = 0; i < vec.Length; i++) vec[i] *= invNorm;
            }
            return vec;
        }

        public static sbyte[] QuantizeInt8(float[] vector, out float scale)
        {
            if (vector == null || vector.Length == 0)
            {
                scale = 0f;
                return Array.Empty<sbyte>();
            }

            float maxAbs = 0f;
            for (int i = 0; i < vector.Length; i++)
            {
                float v = float.IsFinite(vector[i]) ? vector[i] : 0f;
                float av = Math.Abs(v);
                if (av > maxAbs) maxAbs = av;
            }

            var q = new sbyte[vector.Length];
            if (maxAbs <= 1e-8f)
            {
                scale = 0f;
                return q;
            }

            scale = maxAbs / 127f;
            float invScale = 1f / scale;
            for (int i = 0; i < vector.Length; i++)
            {
                float v = float.IsFinite(vector[i]) ? vector[i] : 0f;
                int rounded = RoundHalfAwayFromZero(v * invScale);
                if (rounded < -127) rounded = -127;
                else if (rounded > 127) rounded = 127;
                q[i] = (sbyte)rounded;
            }
            return q;
        }

        public static float ComputeCosineInt8(sbyte[] a, float scaleA, sbyte[] b, float scaleB)
        {
            if (a == null || b == null || a.Length == 0 || a.Length != b.Length) return 0f;
            if (!float.IsFinite(scaleA) || !float.IsFinite(scaleB) || scaleA <= 0f || scaleB <= 0f) return 0f;

            long dot = 0L;
            long normA = 0L;
            long normB = 0L;
            for (int i = 0; i < a.Length; i++)
            {
                int va = a[i];
                int vb = b[i];
                dot += (long)va * vb;
                normA += (long)va * va;
                normB += (long)vb * vb;
            }
            if (normA <= 0L || normB <= 0L) return 0f;

            double denom = Math.Sqrt(normA) * Math.Sqrt(normB);
            if (denom <= 1e-12) return 0f;
            double cos = dot / denom;
            if (cos > 1.0) cos = 1.0;
            else if (cos < -1.0) cos = -1.0;
            return (float)cos;
        }

        public static float ComputeHybridScore(float denseCosine, float bm25Score, float trigramSim, float graphBoost)
        {
            float d = float.IsFinite(denseCosine) ? Math.Clamp(denseCosine, 0f, 1f) : 0f;
            float safeBm25 = float.IsFinite(bm25Score) ? Math.Max(0f, bm25Score) : 0f;
            float b = safeBm25 / (safeBm25 + 1.5f);
            float t = float.IsFinite(trigramSim) ? Math.Clamp(trigramSim, 0f, 1f) : 0f;
            float g = float.IsFinite(graphBoost) ? Math.Clamp(graphBoost, 0f, 0.25f) : 0f;
            return 0.45f * d + 0.35f * b + 0.20f * t + g;
        }

        public static float ComputeConceptMastery01(int reps, float stabilityDays, int lapses)
        {
            if (reps <= 0) return 0.15f;
            float s = float.IsFinite(stabilityDays) ? Math.Max(0f, stabilityDays) : 0f;
            float baseVal = 0.25f + 0.75f * (s / (s + 14f));
            float penalty = Math.Max(0, lapses) * 0.08f;
            return Math.Clamp(baseVal - penalty, 0.05f, 1f);
        }

        /// <summary>
        /// Compact binary shard serializer (zero unsafe code): header + per-chunk (chunkId, float32 scale, int8[dim]).
        /// 384-dim vector = 388 bytes + chunkId; 25,000 chunks fit cleanly under 10 MB.
        /// </summary>
        public static byte[] SerializeVectorShard(
            int dim,
            string backendLabel,
            IReadOnlyDictionary<string, (float Scale, sbyte[] Quantized)> vectors)
        {
            int safeDim = Math.Clamp(dim, 1, StudyVaultCaps.MaxEmbeddingVectorDim);
            string safeBackend = string.IsNullOrWhiteSpace(backendLabel) ? "offline-hash-256" : backendLabel.Trim();
            if (safeBackend.Length > 64) safeBackend = safeBackend.Substring(0, 64);

            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
            bw.Write(VectorShardMagic);
            bw.Write(VectorShardVersion);
            bw.Write(safeDim);
            bw.Write(safeBackend);

            int count = 0;
            if (vectors != null)
            {
                foreach (var kvp in vectors)
                {
                    if (!string.IsNullOrEmpty(kvp.Key) && kvp.Value.Quantized != null && kvp.Value.Quantized.Length == safeDim)
                    {
                        count++;
                    }
                }
            }
            bw.Write(count);

            if (vectors != null && count > 0)
            {
                var rawBuf = new byte[safeDim];
                foreach (var kvp in vectors)
                {
                    if (string.IsNullOrEmpty(kvp.Key) || kvp.Value.Quantized == null || kvp.Value.Quantized.Length != safeDim)
                    {
                        continue;
                    }
                    bw.Write(kvp.Key);
                    bw.Write(float.IsFinite(kvp.Value.Scale) ? kvp.Value.Scale : 0f);
                    sbyte[] q = kvp.Value.Quantized;
                    for (int i = 0; i < safeDim; i++) rawBuf[i] = unchecked((byte)q[i]);
                    bw.Write(rawBuf, 0, safeDim);
                }
            }
            bw.Flush();
            return ms.ToArray();
        }

        public static bool TryDeserializeVectorShard(
            byte[] payload,
            out Dictionary<string, (float Scale, sbyte[] Quantized)> vectors,
            out int dim,
            out string backendLabel)
        {
            vectors = new Dictionary<string, (float Scale, sbyte[] Quantized)>(StringComparer.OrdinalIgnoreCase);
            dim = 0;
            backendLabel = string.Empty;
            if (payload == null || payload.Length < 16 || payload.Length > 16 * 1024 * 1024) return false;

            try
            {
                using var ms = new MemoryStream(payload, writable: false);
                using var br = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);
                uint magic = br.ReadUInt32();
                int ver = br.ReadInt32();
                if (magic != VectorShardMagic || ver != VectorShardVersion) return false;

                int parsedDim = br.ReadInt32();
                if (parsedDim < 1 || parsedDim > StudyVaultCaps.MaxEmbeddingVectorDim) return false;

                if (!TryReadBoundedString(br, 64, out string parsedBackend)) return false;
                int count = br.ReadInt32();
                if (count < 0 || count > StudyVaultCaps.MaxChunksPerDocument * 2) return false;

                for (int i = 0; i < count; i++)
                {
                    if (ms.Position >= ms.Length) return false;
                    if (!TryReadBoundedString(br, 64, out string chunkId)) return false;
                    float scale = br.ReadSingle();
                    byte[] raw = br.ReadBytes(parsedDim);
                    if (raw == null || raw.Length != parsedDim) return false;
                    var q = new sbyte[parsedDim];
                    for (int k = 0; k < parsedDim; k++) q[k] = unchecked((sbyte)raw[k]);
                    if (!string.IsNullOrWhiteSpace(chunkId))
                    {
                        vectors[chunkId] = (float.IsFinite(scale) ? scale : 0f, q);
                    }
                }

                dim = parsedDim;
                backendLabel = parsedBackend;
                return true;
            }
            catch (EndOfStreamException) { return false; }
            catch (IOException) { return false; }
            catch (FormatException) { return false; }
        }

        private static bool TryReadBoundedString(BinaryReader br, int maxBytes, out string value)
        {
            value = string.Empty;
            int len = 0;
            int shift = 0;
            for (int i = 0; i < 5; i++)
            {
                int b = br.BaseStream.ReadByte();
                if (b < 0) return false;
                len |= (b & 0x7F) << shift;
                if ((b & 0x80) == 0) break;
                shift += 7;
                if (i == 4) return false;
            }
            if (len < 0 || len > maxBytes) return false;
            if (len == 0) return true;
            byte[] bytes = br.ReadBytes(len);
            if (bytes == null || bytes.Length != len) return false;
            value = Encoding.UTF8.GetString(bytes);
            return true;
        }
    }

    [Serializable]
    public sealed class StudyConceptNodeDto
    {
        public string conceptId = string.Empty;
        public string label = string.Empty;
        public List<string> docIds = new List<string>();
        public List<string> chunkIds = new List<string>();
        public int mentionCount;
        public float mastery01 = 0.15f;
    }

    [Serializable]
    public sealed class StudyConceptEdgeDto
    {
        public string fromId = string.Empty;
        public string toId = string.Empty;
        public float weight = 1f;
        public string relation = "related"; // "related" | "prerequisite"
    }

    [Serializable]
    public sealed class StudyConceptGraphDto
    {
        public int version = 1;
        public long updatedAtUtcMs;
        public List<StudyConceptNodeDto> nodes = new List<StudyConceptNodeDto>();
        public List<StudyConceptEdgeDto> edges = new List<StudyConceptEdgeDto>();

        public static StudyConceptGraphDto CreateEmpty() => new StudyConceptGraphDto();
    }

    public readonly struct StudyVaultStatsDto
    {
        public readonly int DocumentCount;
        public readonly int MaxDocuments;
        public readonly int TotalChunkCount;
        public readonly int MaxTotalChunks;
        public readonly int VectorChunkCount;
        public readonly int ConceptNodeCount;
        public readonly int ConceptEdgeCount;
        public readonly int OcrDiagramChunkCount;
        public readonly string VectorBackendLabel;
        public readonly long DiskUsageBytes;
        public readonly bool IsShardedVault;

        public StudyVaultStatsDto(
            int documentCount,
            int maxDocuments,
            int totalChunkCount,
            int maxTotalChunks,
            int vectorChunkCount,
            int conceptNodeCount,
            int conceptEdgeCount,
            int ocrDiagramChunkCount,
            string vectorBackendLabel,
            long diskUsageBytes,
            bool isShardedVault)
        {
            DocumentCount = documentCount;
            MaxDocuments = maxDocuments;
            TotalChunkCount = totalChunkCount;
            MaxTotalChunks = maxTotalChunks;
            VectorChunkCount = vectorChunkCount;
            ConceptNodeCount = conceptNodeCount;
            ConceptEdgeCount = conceptEdgeCount;
            OcrDiagramChunkCount = ocrDiagramChunkCount;
            VectorBackendLabel = vectorBackendLabel ?? "Offline Hash-256";
            DiskUsageBytes = Math.Max(0L, diskUsageBytes);
            IsShardedVault = isShardedVault;
        }
    }

    /// <summary>
    /// Extracted bounded diagram / chart / math image candidate from an offline PDF or direct image file.
    /// </summary>
    public sealed class ExtractedPdfDiagramImage
    {
        public int ImageIndex;
        public int Width;
        public int Height;
        public string MimeType = "image/jpeg";
        public string FilterKind = "DCTDecode";
        public byte[] ImageBytes = Array.Empty<byte>();
    }

    /// <summary>
    /// Secondary optional embedding interface implemented by <c>LocalLlmClient</c> so existing
    /// <see cref="ILlmProvider"/> test mocks remain 100% source-compatible.
    /// </summary>
    public interface IEmbeddingProvider
    {
        Task<IReadOnlyList<float[]>> EmbedTextsAsync(
            string baseUrl,
            LlmBackendKind backend,
            string model,
            IReadOnlyList<string> texts,
            CancellationToken ct = default);
    }

    /// <summary>
    /// Secondary optional sharded DPAPI study-vault persistence interface implemented by
    /// <c>DesktopStateRepository</c> so existing <see cref="ICompanionStorage"/> test mocks
    /// remain 100% source-compatible.
    /// </summary>
    public interface IStudyVaultStorage
    {
        bool IsShardedStudyVaultActive { get; }
        StudyConceptGraphDto LoadStudyConceptGraph();
        void SaveStudyConceptGraph(StudyConceptGraphDto graph);
        bool TryLoadDocumentVectorShard(
            string docId,
            out Dictionary<string, (float Scale, sbyte[] Quantized)> vectors,
            out int dim,
            out string backendLabel);
        void SaveDocumentVectorShard(
            string docId,
            int dim,
            string backendLabel,
            IReadOnlyDictionary<string, (float Scale, sbyte[] Quantized)> vectors);
        void DeleteDocumentVaultArtifacts(string docId);
        long GetStudyVaultDiskUsageBytes();
    }
}
