using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using JoyfulPascal.Desktop.AI;
using UnityEngine;

namespace JoyfulPascal.Desktop.Storage
{
    /// <summary>
    /// Sharded, DPAPI-encrypted local Study Vault for Round 3 (#10 / U11) under
    /// <c>&lt;StorageDirectory&gt;\rag_vault\</c> with zero native SQLite DLLs and <c>allowUnsafeCode: false</c>.
    /// Layout:
    /// - <c>manifest.dat</c>: encrypted doc metadata catalog + FSRS cards + synced summaries (fast writes on FSRS taps!)
    /// - <c>graph.dat</c>: encrypted Concept Knowledge-Graph nodes &amp; edges
    /// - <c>docs/&lt;docId&gt;.dat</c>: encrypted per-document chunk shard (only written when a doc is added/changed!)
    /// - <c>vectors/&lt;docId&gt;.vec</c>: encrypted int8 quantized dense vector shard (384-dim = ~388B/chunk)
    /// Enforces strict regex docId validation, canonical path confinement, reparse-point rejection,
    /// 256 MB total disk quota, bounded LRU chunk cache, and transparent migration from legacy <c>rag_knowledge.dat</c>.
    /// </summary>
    public sealed class StudyVaultStorageService
    {
        public const string VaultDirectoryName = "rag_vault";
        public const string ManifestFileName = "manifest.dat";
        public const string GraphFileName = "graph.dat";
        public const string DocsSubdirectoryName = "docs";
        public const string VectorsSubdirectoryName = "vectors";
        private const int MaxCachedDocShards = 64;
        private const int MaxShardReadBytes = 16 * 1024 * 1024;
        private const int AtomicReplaceMaxAttempts = 5;

        private static readonly Regex ValidDocIdRegex = new Regex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.Compiled);
        private static readonly HashSet<string> ReservedWindowsDeviceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        [Serializable]
        internal sealed class StudyVaultDocCatalogEntry
        {
            public string docId = string.Empty;
            public string fileName = string.Empty;
            public string contentHash = string.Empty;
            public string sourceKind = "txt";
            public int charCount;
            public int chunkCount;
            public long indexedAtMs;
        }

        [Serializable]
        internal sealed class StudyVaultManifestDto
        {
            public int version = 2;
            public bool ragChatContextEnabled = true;
            public int quizCorrectCount;
            public int quizTotalCount;
            public List<StudyVaultDocCatalogEntry> documents = new List<StudyVaultDocCatalogEntry>();
            public List<RagDocumentSummaryDto> syncedRemoteSummaries = new List<RagDocumentSummaryDto>();
            public List<FsrsCardStateDto> fsrsCards = new List<FsrsCardStateDto>();
        }

        private readonly string _storageRootDir;
        private readonly string _vaultRootDir;
        private readonly string _docsDir;
        private readonly string _vectorsDir;
        private readonly ICryptoProvider _crypto;

        // Bounded LRU cache of decrypted per-doc chunk records (docId -> (contentHash, chunkCount, record))
        private readonly Dictionary<string, (string Hash, int ChunkCount, RagDocumentRecordDto Record)> _docCache =
            new Dictionary<string, (string, int, RagDocumentRecordDto)>(StringComparer.OrdinalIgnoreCase);
        private readonly LinkedList<string> _docCacheLru = new LinkedList<string>();

        // Snapshot of last persisted doc fingerprints so FSRS-only saves skip rewriting unchanged doc shards
        private readonly Dictionary<string, (string Hash, int ChunkCount)> _persistedDocFingerprints =
            new Dictionary<string, (string, int)>(StringComparer.OrdinalIgnoreCase);

        // Guard against catastrophic vault wipe if manifest.dat exists on disk but hit a transient DPAPI/IO error
        private bool _manifestDecryptBlocked;

        public string VaultRootDirectory => _vaultRootDir;
        public string ManifestFullPath => Path.Combine(_vaultRootDir, ManifestFileName);
        public bool IsManifestDecryptBlocked => _manifestDecryptBlocked;

        public StudyVaultStorageService(string storageRootDir, ICryptoProvider cryptoProvider)
        {
            if (string.IsNullOrWhiteSpace(storageRootDir)) throw new ArgumentNullException(nameof(storageRootDir));
            _storageRootDir = Path.GetFullPath(storageRootDir);
            _vaultRootDir = Path.GetFullPath(Path.Combine(_storageRootDir, VaultDirectoryName));
            _docsDir = Path.GetFullPath(Path.Combine(_vaultRootDir, DocsSubdirectoryName));
            _vectorsDir = Path.GetFullPath(Path.Combine(_vaultRootDir, VectorsSubdirectoryName));
            _crypto = cryptoProvider ?? throw new ArgumentNullException(nameof(cryptoProvider));
        }

        public static bool IsValidDocId(string docId)
        {
            return !string.IsNullOrEmpty(docId) &&
                   ValidDocIdRegex.IsMatch(docId) &&
                   !ReservedWindowsDeviceNames.Contains(docId);
        }

        public bool TryResolveSafeShardPath(string subDir, string docId, string extension, out string fullPath)
        {
            fullPath = string.Empty;
            if (!IsValidDocId(docId)) return false;

            string baseDir = Path.GetFullPath(subDir);
            string baseWithSep = baseDir.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? baseDir
                : baseDir + Path.DirectorySeparatorChar;
            string candidate = Path.GetFullPath(Path.Combine(baseDir, docId + extension));
            if (!candidate.StartsWith(baseWithSep, StringComparison.OrdinalIgnoreCase)) return false;
            if (ManagedPdfTextExtractor.HasReparsePointInPath(baseDir) || ManagedPdfTextExtractor.HasReparsePointInPath(candidate))
            {
                return false;
            }
            fullPath = candidate;
            return true;
        }

        public bool HasShardedManifest()
        {
            return File.Exists(ManifestFullPath);
        }

        /// <summary>
        /// Read-only vault loader used by <c>DesktopStateRepository.ApplyBackupBundle</c> Phase 1 so
        /// zero disk writes or legacy migrations occur before Phase 2 pre-encryption &amp; Phase 3 commit.
        /// </summary>
        public RagKnowledgeStoreDto LoadStoreReadOnlyLocked(Func<RagKnowledgeStoreDto> tryReadLegacyStore)
        {
            if (File.Exists(ManifestFullPath))
            {
                if (TryReadEncryptedJson(ManifestFullPath, out StudyVaultManifestDto manifest) && manifest != null)
                {
                    _manifestDecryptBlocked = false;
                    return MaterializeStoreFromManifestLocked(manifest);
                }
                _manifestDecryptBlocked = true;
                return new RagKnowledgeStoreDto();
            }

            RagKnowledgeStoreDto legacy = tryReadLegacyStore != null ? tryReadLegacyStore() : null;
            return legacy != null ? CompanionBackupSerializer.SanitizeRagKnowledgeStore(legacy) : new RagKnowledgeStoreDto();
        }

        /// <summary>
        /// Loads the sharded study vault (or transparently migrates legacy <paramref name="legacyStoreIfPresent"/>
        /// on first read, retiring the legacy file after atomic migration). Caller must hold repository lock.
        /// </summary>
        public RagKnowledgeStoreDto LoadStoreLocked(Func<RagKnowledgeStoreDto> tryReadLegacyStore, string legacyFilePathToRetire = null)
        {
            if (File.Exists(ManifestFullPath))
            {
                if (TryReadEncryptedJson(ManifestFullPath, out StudyVaultManifestDto manifest) && manifest != null)
                {
                    _manifestDecryptBlocked = false;
                    return MaterializeStoreFromManifestLocked(manifest);
                }
                // C-4: Refuse falling through to stale legacy file or pruning shards on transient DPAPI failure
                _manifestDecryptBlocked = true;
                return new RagKnowledgeStoreDto();
            }

            // Transparent one-time migration from legacy single-file rag_knowledge.dat
            RagKnowledgeStoreDto legacy = tryReadLegacyStore != null ? tryReadLegacyStore() : null;
            if (legacy != null)
            {
                RagKnowledgeStoreDto sanitized = CompanionBackupSerializer.SanitizeRagKnowledgeStore(legacy);
                if (sanitized.documents.Count > 0 || sanitized.fsrsCards.Count > 0 || sanitized.syncedRemoteSummaries.Count > 0)
                {
                    SaveStoreLocked(sanitized);
                    TryRetireLegacyFile(legacyFilePathToRetire);
                }
                return sanitized;
            }

            return new RagKnowledgeStoreDto();
        }

        /// <summary>
        /// Persists the store incrementally: pre-encrypts all modified doc shards + manifest and verifies
        /// the 256 MB total encrypted vault quota BEFORE writing any file to disk, refuses destructive writes
        /// if an existing manifest failed to decrypt (C-4), writes changed shards + manifest atomically, and
        /// prunes removed doc/vector shards cleanly.
        /// </summary>
        public void SaveStoreLocked(RagKnowledgeStoreDto store)
        {
            if (_manifestDecryptBlocked && File.Exists(ManifestFullPath))
            {
                throw new IOException("Refusing to overwrite Study Vault while existing manifest.dat failed decryption.");
            }

            RagKnowledgeStoreDto safe = CompanionBackupSerializer.SanitizeRagKnowledgeStore(store);
            EnsureVaultDirectoriesSafe();

            var activeDocIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var manifest = new StudyVaultManifestDto
            {
                version = 2,
                ragChatContextEnabled = safe.ragChatContextEnabled,
                quizCorrectCount = safe.quizCorrectCount,
                quizTotalCount = safe.quizTotalCount,
                syncedRemoteSummaries = safe.syncedRemoteSummaries,
                fsrsCards = safe.fsrsCards
            };

            // Pre-encrypt ALL changed shards and manifest first, enforcing 256 MB quota atomically before any disk write
            var pendingDocWrites = new List<(string DocPath, byte[] EncBytes, RagDocumentRecordDto Doc)>();
            long projectedDiskBytes = GetDiskUsageBytesLocked();

            for (int i = 0; i < safe.documents.Count; i++)
            {
                RagDocumentRecordDto doc = safe.documents[i];
                if (doc == null || !IsValidDocId(doc.docId)) continue;
                activeDocIds.Add(doc.docId);

                manifest.documents.Add(new StudyVaultDocCatalogEntry
                {
                    docId = doc.docId,
                    fileName = doc.fileName,
                    contentHash = doc.contentHash,
                    sourceKind = doc.sourceKind,
                    charCount = doc.charCount,
                    chunkCount = doc.chunks != null ? doc.chunks.Count : 0,
                    indexedAtMs = doc.indexedAtMs
                });

                if (!TryResolveSafeShardPath(_docsDir, doc.docId, ".dat", out string docPath)) continue;

                bool needsWrite = !File.Exists(docPath) ||
                    !_persistedDocFingerprints.TryGetValue(doc.docId, out var prev) ||
                    !string.Equals(prev.Hash, doc.contentHash, StringComparison.Ordinal) ||
                    prev.ChunkCount != (doc.chunks?.Count ?? 0);

                if (needsWrite)
                {
                    byte[] encDoc = EncryptJsonPayload(doc);
                    long existingLen = File.Exists(docPath) ? new FileInfo(docPath).Length : 0L;
                    projectedDiskBytes = projectedDiskBytes - existingLen + encDoc.Length;
                    if (projectedDiskBytes > StudyVaultCaps.MaxVaultDiskBytes)
                    {
                        throw new InvalidOperationException("Encrypted Study Vault exceeded 256 MB storage quota.");
                    }
                    pendingDocWrites.Add((docPath, encDoc, doc));
                }
            }

            byte[] encManifest = EncryptJsonPayload(manifest);
            long existingManifestLen = File.Exists(ManifestFullPath) ? new FileInfo(ManifestFullPath).Length : 0L;
            projectedDiskBytes = projectedDiskBytes - existingManifestLen + encManifest.Length;
            if (projectedDiskBytes > StudyVaultCaps.MaxVaultDiskBytes)
            {
                throw new InvalidOperationException("Encrypted Study Vault exceeded 256 MB storage quota.");
            }

            for (int i = 0; i < pendingDocWrites.Count; i++)
            {
                var item = pendingDocWrites[i];
                WriteBytesAtomic(item.DocPath, item.EncBytes);
                _persistedDocFingerprints[item.Doc.docId] = (item.Doc.contentHash, item.Doc.chunks?.Count ?? 0);
                PutDocInCacheLocked(item.Doc);
            }

            WriteBytesAtomic(ManifestFullPath, encManifest);
            _manifestDecryptBlocked = false;

            // Prune orphaned doc & vector shards cleanly
            PruneOrphanShardsLocked(_docsDir, ".dat", activeDocIds);
            PruneOrphanShardsLocked(_vectorsDir, ".vec", activeDocIds);

            var staleKeys = new List<string>();
            foreach (string key in _persistedDocFingerprints.Keys)
            {
                if (!activeDocIds.Contains(key)) staleKeys.Add(key);
            }
            for (int i = 0; i < staleKeys.Count; i++)
            {
                _persistedDocFingerprints.Remove(staleKeys[i]);
                RemoveDocFromCacheLocked(staleKeys[i]);
            }
        }

        /// <summary>
        /// Pre-encrypts <c>manifest.dat</c> and any missing doc shards purely in memory (zero disk writes
        /// and zero cache mutations before Phase 3 commit!) for atomic inclusion inside
        /// <c>DesktopStateRepository.ApplyBackupBundle</c>.
        /// </summary>
        public List<(string TargetPath, byte[] EncryptedBytes)> BuildBackupApplyBatchEntriesLocked(RagKnowledgeStoreDto safeStore)
        {
            if (_manifestDecryptBlocked && File.Exists(ManifestFullPath))
            {
                throw new IOException("Refusing to overwrite Study Vault during backup apply while existing manifest.dat failed decryption.");
            }
            if (ManagedPdfTextExtractor.HasReparsePointInPath(_storageRootDir) ||
                ManagedPdfTextExtractor.HasReparsePointInPath(_vaultRootDir) ||
                ManagedPdfTextExtractor.HasReparsePointInPath(_docsDir) ||
                ManagedPdfTextExtractor.HasReparsePointInPath(ManifestFullPath))
            {
                throw new IOException("Study Vault contains a reparse point.");
            }

            var entries = new List<(string TargetPath, byte[] EncryptedBytes)>();
            var manifest = new StudyVaultManifestDto
            {
                version = 2,
                ragChatContextEnabled = safeStore.ragChatContextEnabled,
                quizCorrectCount = safeStore.quizCorrectCount,
                quizTotalCount = safeStore.quizTotalCount,
                syncedRemoteSummaries = safeStore.syncedRemoteSummaries,
                fsrsCards = safeStore.fsrsCards
            };

            long projectedDiskBytes = GetDiskUsageBytesLocked();

            if (safeStore.documents != null)
            {
                for (int i = 0; i < safeStore.documents.Count; i++)
                {
                    RagDocumentRecordDto doc = safeStore.documents[i];
                    if (doc == null || !IsValidDocId(doc.docId)) continue;
                    manifest.documents.Add(new StudyVaultDocCatalogEntry
                    {
                        docId = doc.docId,
                        fileName = doc.fileName,
                        contentHash = doc.contentHash,
                        sourceKind = doc.sourceKind,
                        charCount = doc.charCount,
                        chunkCount = doc.chunks != null ? doc.chunks.Count : 0,
                        indexedAtMs = doc.indexedAtMs
                    });
                    if (TryResolveSafeShardPath(_docsDir, doc.docId, ".dat", out string docPath) && !File.Exists(docPath))
                    {
                        byte[] encDoc = EncryptJsonPayload(doc);
                        projectedDiskBytes += encDoc.Length;
                        if (projectedDiskBytes > StudyVaultCaps.MaxVaultDiskBytes)
                        {
                            throw new InvalidOperationException("Encrypted Study Vault exceeded 256 MB storage quota during backup apply.");
                        }
                        entries.Add((docPath, encDoc));
                    }
                }
            }

            byte[] encManifest = EncryptJsonPayload(manifest);
            long existingManifestLen = File.Exists(ManifestFullPath) ? new FileInfo(ManifestFullPath).Length : 0L;
            if (projectedDiskBytes - existingManifestLen + encManifest.Length > StudyVaultCaps.MaxVaultDiskBytes)
            {
                throw new InvalidOperationException("Encrypted Study Vault exceeded 256 MB storage quota during backup apply.");
            }
            entries.Add((ManifestFullPath, encManifest));
            return entries;
        }

        /// <summary>
        /// Updates in-memory fingerprints and LRU cache strictly AFTER Phase 3 atomic commit succeeds.
        /// </summary>
        public void CommitBackupApplyCacheLocked(RagKnowledgeStoreDto committedStore, string legacyFilePathToRetire = null)
        {
            _manifestDecryptBlocked = false;
            if (committedStore?.documents != null)
            {
                for (int i = 0; i < committedStore.documents.Count; i++)
                {
                    RagDocumentRecordDto doc = committedStore.documents[i];
                    if (doc == null || !IsValidDocId(doc.docId)) continue;
                    _persistedDocFingerprints[doc.docId] = (doc.contentHash, doc.chunks?.Count ?? 0);
                    PutDocInCacheLocked(doc);
                }
            }
            TryRetireLegacyFile(legacyFilePathToRetire);
        }

        private static void TryRetireLegacyFile(string legacyPath)
        {
            if (string.IsNullOrWhiteSpace(legacyPath) || !File.Exists(legacyPath)) return;
            if (ManagedPdfTextExtractor.HasReparsePointInPath(legacyPath)) return;
            try { File.Delete(legacyPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        public StudyConceptGraphDto LoadConceptGraphLocked()
        {
            string graphPath = Path.Combine(_vaultRootDir, GraphFileName);
            if (!File.Exists(graphPath) || ManagedPdfTextExtractor.HasReparsePointInPath(graphPath))
            {
                return StudyConceptGraphDto.CreateEmpty();
            }
            if (TryReadEncryptedJson(graphPath, out StudyConceptGraphDto graph) && graph != null)
            {
                graph.nodes ??= new List<StudyConceptNodeDto>();
                graph.edges ??= new List<StudyConceptEdgeDto>();
                return graph;
            }
            return StudyConceptGraphDto.CreateEmpty();
        }

        public void SaveConceptGraphLocked(StudyConceptGraphDto graph)
        {
            EnsureVaultDirectoriesSafe();
            StudyConceptGraphDto safe = graph ?? StudyConceptGraphDto.CreateEmpty();
            safe.nodes ??= new List<StudyConceptNodeDto>();
            safe.edges ??= new List<StudyConceptEdgeDto>();
            string graphPath = Path.Combine(_vaultRootDir, GraphFileName);
            if (ManagedPdfTextExtractor.HasReparsePointInPath(graphPath))
            {
                throw new IOException("Refusing to write Study Concept Graph through a reparse point.");
            }
            byte[] encGraph = EncryptJsonPayload(safe);
            long existingLen = File.Exists(graphPath) ? new FileInfo(graphPath).Length : 0L;
            if (GetDiskUsageBytesLocked() - existingLen + encGraph.Length > StudyVaultCaps.MaxVaultDiskBytes)
            {
                throw new InvalidOperationException("Encrypted Study Vault exceeded 256 MB storage quota while writing concept graph.");
            }
            WriteBytesAtomic(graphPath, encGraph);
        }

        public bool TryLoadDocumentVectorShardLocked(
            string docId,
            out Dictionary<string, (float Scale, sbyte[] Quantized)> vectors,
            out int dim,
            out string backendLabel)
        {
            vectors = new Dictionary<string, (float Scale, sbyte[] Quantized)>(StringComparer.OrdinalIgnoreCase);
            dim = 0;
            backendLabel = string.Empty;

            if (!TryResolveSafeShardPath(_vectorsDir, docId, ".vec", out string vecPath) || !File.Exists(vecPath))
            {
                return false;
            }
            try
            {
                if (!TryReadBoundedFileBytes(vecPath, MaxShardReadBytes, out byte[] encrypted)) return false;
                byte[] plain = _crypto.Unprotect(encrypted);
                return StudyDenseVectorMath.TryDeserializeVectorShard(plain, out vectors, out dim, out backendLabel);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public void SaveDocumentVectorShardLocked(
            string docId,
            int dim,
            string backendLabel,
            IReadOnlyDictionary<string, (float Scale, sbyte[] Quantized)> vectors)
        {
            EnsureVaultDirectoriesSafe();
            if (!TryResolveSafeShardPath(_vectorsDir, docId, ".vec", out string vecPath))
            {
                throw new ArgumentException($"Invalid docId for vector shard: {docId}", nameof(docId));
            }
            byte[] plain = StudyDenseVectorMath.SerializeVectorShard(dim, backendLabel, vectors);
            byte[] encrypted = _crypto.Protect(plain);
            long existingLen = File.Exists(vecPath) ? new FileInfo(vecPath).Length : 0L;
            if (GetDiskUsageBytesLocked() - existingLen + encrypted.Length > StudyVaultCaps.MaxVaultDiskBytes)
            {
                throw new InvalidOperationException("Encrypted Study Vault exceeded 256 MB storage quota while writing vector shard.");
            }
            WriteBytesAtomic(vecPath, encrypted);
        }

        public void DeleteDocumentArtifactsLocked(string docId)
        {
            if (!IsValidDocId(docId)) return;
            _persistedDocFingerprints.Remove(docId);
            RemoveDocFromCacheLocked(docId);
            if (TryResolveSafeShardPath(_docsDir, docId, ".dat", out string docPath) && File.Exists(docPath))
            {
                try { File.Delete(docPath); } catch (IOException) { }
            }
            if (TryResolveSafeShardPath(_vectorsDir, docId, ".vec", out string vecPath) && File.Exists(vecPath))
            {
                try { File.Delete(vecPath); } catch (IOException) { }
            }
        }

        public long GetDiskUsageBytesLocked()
        {
            if (!Directory.Exists(_vaultRootDir) || ManagedPdfTextExtractor.HasReparsePointInPath(_vaultRootDir)) return 0L;
            long total = 0L;
            try
            {
                string[] files = Directory.GetFiles(_vaultRootDir, "*", SearchOption.AllDirectories);
                for (int i = 0; i < files.Length; i++)
                {
                    if (!ManagedPdfTextExtractor.HasReparsePointInPath(files[i]))
                    {
                        total += new FileInfo(files[i]).Length;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return total;
        }

        private RagKnowledgeStoreDto MaterializeStoreFromManifestLocked(StudyVaultManifestDto manifest)
        {
            var store = new RagKnowledgeStoreDto
            {
                version = Math.Max(1, manifest.version),
                ragChatContextEnabled = manifest.ragChatContextEnabled,
                quizCorrectCount = Math.Max(0, manifest.quizCorrectCount),
                quizTotalCount = Math.Max(0, manifest.quizTotalCount),
                syncedRemoteSummaries = manifest.syncedRemoteSummaries ?? new List<RagDocumentSummaryDto>(),
                fsrsCards = manifest.fsrsCards ?? new List<FsrsCardStateDto>(),
                documents = new List<RagDocumentRecordDto>(manifest.documents?.Count ?? 0)
            };

            if (manifest.documents != null)
            {
                for (int i = 0; i < manifest.documents.Count; i++)
                {
                    StudyVaultDocCatalogEntry entry = manifest.documents[i];
                    if (entry == null || !IsValidDocId(entry.docId)) continue;

                    RagDocumentRecordDto record = LoadDocRecordLocked(entry);
                    if (record != null)
                    {
                        store.documents.Add(record);
                        _persistedDocFingerprints[record.docId] = (record.contentHash, record.chunks?.Count ?? 0);
                    }
                }
            }

            return CompanionBackupSerializer.SanitizeRagKnowledgeStore(store);
        }

        private RagDocumentRecordDto LoadDocRecordLocked(StudyVaultDocCatalogEntry entry)
        {
            if (_docCache.TryGetValue(entry.docId, out var cached) &&
                string.Equals(cached.Hash, entry.contentHash, StringComparison.Ordinal) &&
                cached.ChunkCount == entry.chunkCount)
            {
                return cached.Record;
            }

            if (TryResolveSafeShardPath(_docsDir, entry.docId, ".dat", out string docPath) &&
                File.Exists(docPath) &&
                TryReadEncryptedJson(docPath, out RagDocumentRecordDto loaded) &&
                loaded != null)
            {
                PutDocInCacheLocked(loaded);
                return loaded;
            }
            return null;
        }

        private void PutDocInCacheLocked(RagDocumentRecordDto doc)
        {
            if (doc == null || string.IsNullOrEmpty(doc.docId)) return;
            if (_docCache.ContainsKey(doc.docId))
            {
                _docCacheLru.Remove(doc.docId);
            }
            else if (_docCache.Count >= MaxCachedDocShards && _docCacheLru.First != null)
            {
                string evict = _docCacheLru.First.Value;
                _docCacheLru.RemoveFirst();
                _docCache.Remove(evict);
            }
            _docCache[doc.docId] = (doc.contentHash ?? string.Empty, doc.chunks?.Count ?? 0, doc);
            _docCacheLru.AddLast(doc.docId);
        }

        private void RemoveDocFromCacheLocked(string docId)
        {
            if (_docCache.Remove(docId))
            {
                _docCacheLru.Remove(docId);
            }
        }

        private void EnsureVaultDirectoriesSafe()
        {
            if (ManagedPdfTextExtractor.HasReparsePointInPath(_storageRootDir))
            {
                throw new IOException("Refusing to access Study Vault inside a reparse point directory.");
            }
            Directory.CreateDirectory(_vaultRootDir);
            Directory.CreateDirectory(_docsDir);
            Directory.CreateDirectory(_vectorsDir);
            if (ManagedPdfTextExtractor.HasReparsePointInPath(_vaultRootDir) ||
                ManagedPdfTextExtractor.HasReparsePointInPath(_docsDir) ||
                ManagedPdfTextExtractor.HasReparsePointInPath(_vectorsDir))
            {
                throw new IOException("Study Vault subdirectory is a reparse point.");
            }
        }

        private byte[] EncryptJsonPayload<T>(T payload)
        {
            string json = JsonUtility.ToJson(payload, prettyPrint: false);
            byte[] plain = Encoding.UTF8.GetBytes(json);
            return _crypto.Protect(plain);
        }

        private bool TryReadEncryptedJson<T>(string fullPath, out T value)
        {
            value = default;
            if (!File.Exists(fullPath) || ManagedPdfTextExtractor.HasReparsePointInPath(fullPath)) return false;
            try
            {
                if (!TryReadBoundedFileBytes(fullPath, MaxShardReadBytes, out byte[] encrypted)) return false;
                byte[] plain = _crypto.Unprotect(encrypted);
                string json = Encoding.UTF8.GetString(plain);
                if (string.IsNullOrWhiteSpace(json)) return false;
                value = JsonUtility.FromJson<T>(json);
                return value != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryReadBoundedFileBytes(string path, int maxBytes, out byte[] data)
        {
            data = null;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) || ManagedPdfTextExtractor.HasReparsePointInPath(path)) return false;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.Length <= 0 || fs.Length > maxBytes) return false;
            using var ms = new MemoryStream((int)fs.Length);
            byte[] buf = new byte[16384];
            int total = 0;
            int n;
            while ((n = fs.Read(buf, 0, buf.Length)) > 0)
            {
                total += n;
                if (total > maxBytes) return false;
                ms.Write(buf, 0, n);
            }
            data = ms.ToArray();
            return data.Length > 0;
        }

        private static void WriteBytesAtomic(string targetPath, byte[] bytes)
        {
            if (ManagedPdfTextExtractor.HasReparsePointInPath(targetPath))
            {
                throw new IOException($"Refusing to write Study Vault file through a reparse point: {Path.GetFileName(targetPath)}");
            }
            string dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                if (ManagedPdfTextExtractor.HasReparsePointInPath(dir))
                {
                    throw new IOException("Refusing to write into a reparse point directory.");
                }
            }
            string tmpPath = targetPath + ".tmp_" + Guid.NewGuid().ToString("N");
            try
            {
                using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, FileOptions.WriteThrough))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(flushToDisk: true);
                }

                Exception lastErr = null;
                for (int attempt = 0; attempt < AtomicReplaceMaxAttempts; attempt++)
                {
                    try
                    {
                        if (ManagedPdfTextExtractor.HasReparsePointInPath(targetPath))
                        {
                            throw new IOException("Target vault path became a reparse point before atomic swap.");
                        }
                        if (File.Exists(targetPath))
                        {
                            File.Replace(tmpPath, targetPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                        }
                        else
                        {
                            File.Move(tmpPath, targetPath);
                        }
                        lastErr = null;
                        break;
                    }
                    catch (IOException ex) when (attempt + 1 < AtomicReplaceMaxAttempts)
                    {
                        lastErr = ex;
                        System.Threading.Thread.Sleep(15 * (attempt + 1));
                    }
                    catch (UnauthorizedAccessException ex) when (attempt + 1 < AtomicReplaceMaxAttempts)
                    {
                        lastErr = ex;
                        System.Threading.Thread.Sleep(15 * (attempt + 1));
                    }
                }
                if (lastErr != null) throw lastErr;
            }
            finally
            {
                if (File.Exists(tmpPath))
                {
                    try { File.Delete(tmpPath); } catch (IOException) { }
                }
            }
        }

        private void PruneOrphanShardsLocked(string dir, string ext, HashSet<string> activeDocIds)
        {
            if (!Directory.Exists(dir) || ManagedPdfTextExtractor.HasReparsePointInPath(dir)) return;
            try
            {
                string[] files = Directory.GetFiles(dir, "*" + ext, SearchOption.TopDirectoryOnly);
                for (int i = 0; i < files.Length; i++)
                {
                    string id = Path.GetFileNameWithoutExtension(files[i]);
                    if (!activeDocIds.Contains(id) && !ManagedPdfTextExtractor.HasReparsePointInPath(files[i]))
                    {
                        try { File.Delete(files[i]); } catch (IOException) { }
                    }
                }
            }
            catch (IOException) { }
        }
    }
}
