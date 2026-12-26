using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Offline-first Local RAG Study Coach: safely ingests PDF/Markdown/Text/Code documents
    /// (rejecting reparse points and &gt;16 MB files, capping &lt;=16 docs / &lt;=400 chunks),
    /// retrieves via hybrid BM25 + character-trigram cosine similarity with [File §Section] citations,
    /// answers study questions, summarizes documents, and runs local quiz cards.
    /// </summary>
    public sealed class LocalRagStudyService : IDisposable
    {
        public const int MaxFileBytes = 16 * 1024 * 1024;
        public const int MaxDocuments = 16;
        public const int MaxTotalChunks = 400;
        public const int ChunkTargetChars = 450;
        public const int ChunkOverlapChars = 80;

        private static readonly HashSet<string> AllowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".pdf", ".md", ".txt", ".cs", ".kt", ".py", ".js", ".ts", ".json", ".csv", ".xml", ".html" };
        private static readonly string[] FallbackQuizDistractors =
            { "Encapsulation", "Polymorphism", "Concurrency", "Normalization", "Backpropagation", "Memoization" };
        private static readonly Regex HeadingLineRegex = new Regex(
            @"^(?:#{1,6}\s+(.+)|(?:Chapter|Section)\s+[\w\.\-]+[:\.\s]*(.*)|(?:\d+(?:\.\d+)*)[.)]\s+([A-Z].{2,64}))$",
            RegexOptions.Compiled);
        private static readonly Regex HtmlScriptStyleRegex = new Regex(
            @"<(script|style)\b[^>]*>[\s\S]*?</\1\s*>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex HtmlTagRegex = new Regex("<[^>]+>", RegexOptions.Compiled);

        private readonly ICompanionStorage _storage;
        private readonly ILlmProvider _llmProvider;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly CancellationTokenSource _disposeCts = new CancellationTokenSource();
        private readonly object _storeWriteGate = new object();
        private int _quizCursor;
        private string _lastQuizFilterDocId = string.Empty;
        private string _lastReviewedCardKey = string.Empty;
        private bool _disposed;

        public bool IsRagChatContextEnabled => _storage?.LoadRagKnowledgeStore()?.ragChatContextEnabled ?? true;

        public LocalRagStudyService(ICompanionStorage storage, ILlmProvider llmProvider = null, CompanionEventBus eventBus = null, ISystemClock clock = null)
        {
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _llmProvider = llmProvider;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
        }

        public RagKnowledgeStoreDto GetStoreSnapshot() => _storage.LoadRagKnowledgeStore();
        public (int Correct, int Total) GetQuizStats() { RagKnowledgeStoreDto s = _storage.LoadRagKnowledgeStore(); return (s.quizCorrectCount, s.quizTotalCount); }

        public IReadOnlyList<RagDocumentSummaryDto> GetDocumentSummaries()
        {
            RagKnowledgeStoreDto store = _storage.LoadRagKnowledgeStore();
            var list = new List<RagDocumentSummaryDto>(store.documents.Count);
            for (int i = 0; i < store.documents.Count; i++)
                if (store.documents[i] != null) list.Add(store.documents[i].ToSummary());
            return list;
        }

        public void SetRagChatContextEnabled(bool enabled)
        {
            RagKnowledgeStoreDto store = _storage.LoadRagKnowledgeStore();
            if (store.ragChatContextEnabled == enabled) return;
            store.ragChatContextEnabled = enabled;
            _storage.SaveRagKnowledgeStore(store);;
            PublishIndexUpdated(store, enabled ? "RAG chat context enabled." : "RAG chat context paused.");
        }

        public RagDocumentRecordDto IngestFile(string filePath, out string error)
        {
            error = string.Empty;
            if (_disposed) { error = "RAG service is disposed."; return null; }
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) { error = "Selected study file does not exist."; return null; }
            if (ManagedPdfTextExtractor.HasReparsePointInPath(filePath)) { error = "Refused reparse point / symlink study file."; return null; }

            string ext = Path.GetExtension(filePath) ?? string.Empty;
            if (!AllowedExtensions.Contains(ext)) { error = $"Unsupported study file extension '{ext}'."; return null; }

            var info = new FileInfo(filePath);
            if (info.Length <= 0) { error = "Selected study file is empty."; return null; }
            if (info.Length > MaxFileBytes) { error = $"File size ({info.Length} bytes) exceeds 16 MB limit."; return null; }

            string fileName = Path.GetFileName(filePath);
            string sourceKind = ext.TrimStart('.').ToLowerInvariant();
            string extracted;
            if (string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase)) { if (!ManagedPdfTextExtractor.TryExtractText(filePath, out extracted, out error)) return null; }
            else
            {
                extracted = File.ReadAllText(filePath, Encoding.UTF8);
                if (string.Equals(ext, ".html", StringComparison.OrdinalIgnoreCase)) extracted = StripHtmlSafely(extracted);
            }
            return IngestText(fileName, extracted, sourceKind, out error);
        }

        public RagDocumentRecordDto IngestText(string fileName, string rawText, string sourceKind, out string error)
        {
            error = string.Empty;
            if (_disposed) { error = "RAG service is disposed."; return null; }
            if (string.IsNullOrWhiteSpace(rawText)) { error = "Document contains no indexable text."; return null; }

            string safeName = string.IsNullOrWhiteSpace(fileName) ? "study_note.txt" : Path.GetFileName(fileName.Trim());
            string safeKind = string.IsNullOrWhiteSpace(sourceKind) ? "txt" : sourceKind.Trim().ToLowerInvariant();
            string normalizedText = NormalizeDocumentText(rawText);
            if (normalizedText.Length == 0) { error = "Document contains no indexable text."; return null; }

            string contentHash = ComputeSha256Hex(normalizedText);
            RagKnowledgeStoreDto store = _storage.LoadRagKnowledgeStore();
            for (int i = 0; i < store.documents.Count; i++)
                if (store.documents[i] != null && string.Equals(store.documents[i].contentHash, contentHash, StringComparison.OrdinalIgnoreCase))
                    return store.documents[i].Clone();

            if (store.documents.Count >= MaxDocuments) { error = $"Maximum indexed documents ({MaxDocuments}) reached."; return null; }
            int remainingChunkBudget = MaxTotalChunks - CountTotalChunks(store);
            if (remainingChunkBudget <= 0) { error = $"Maximum total chunks ({MaxTotalChunks}) reached."; return null; }

            string docId = "rag_" + contentHash.Substring(0, 12);
            List<RagChunkDto> chunks = BuildOverlappingChunks(docId, safeName, normalizedText, remainingChunkBudget);
            if (chunks.Count == 0) { error = "Failed to produce chunks from document."; return null; }

            var record = new RagDocumentRecordDto
            {
                docId = docId, fileName = safeName, contentHash = contentHash, sourceKind = safeKind,
                charCount = normalizedText.Length, chunkCount = chunks.Count, indexedAtMs = _clock.UtcNowMs, chunks = chunks
            };
            store.documents.Add(record);
            if (store.syncedRemoteSummaries != null)
            {
                store.syncedRemoteSummaries.RemoveAll(s =>
                    s != null &&
                    (string.Equals(s.docId, docId, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(s.contentHash, contentHash, StringComparison.OrdinalIgnoreCase)));
            }
            _storage.SaveRagKnowledgeStore(store);
            PublishIndexUpdated(store, $"Indexed {safeName} ({chunks.Count} chunks).");
            return record.Clone();
        }

        public bool RemoveDocument(string docId)
        {
            if (_disposed || string.IsNullOrWhiteSpace(docId)) return false;
            string cleanDocId = docId.Trim();
            lock (_storeWriteGate)
            {
                RagKnowledgeStoreDto store = _storage.LoadRagKnowledgeStore();
                string removedName = null;
                for (int i = 0; i < store.documents.Count; i++)
                {
                    if (string.Equals(store.documents[i]?.docId, cleanDocId, StringComparison.OrdinalIgnoreCase))
                    {
                        removedName = store.documents[i].fileName;
                        store.documents.RemoveAt(i);
                        break;
                    }
                }
                int removedRemote = store.syncedRemoteSummaries != null
                    ? store.syncedRemoteSummaries.RemoveAll(s => s != null && string.Equals(s.docId, cleanDocId, StringComparison.OrdinalIgnoreCase))
                    : 0;
                if (removedName == null && removedRemote == 0) return false;
                if (store.fsrsCards != null)
                {
                    store.fsrsCards.RemoveAll(c => c != null && string.Equals(c.docId, cleanDocId, StringComparison.OrdinalIgnoreCase));
                }
                _storage.SaveRagKnowledgeStore(store);
                PublishIndexUpdated(store, $"Removed {removedName ?? cleanDocId}.");
                return true;
            }
        }

        public const double MinChatInjectionBm25 = 0.35;
        public const double MinChatInjectionTrigram = 0.22;

        private sealed class CachedChunkEntry
        {
            public RagChunkDto Chunk;
            public Dictionary<string, int> TokenFreqs;
            public Dictionary<string, int> Trigrams;
            public int DocLength;
        }

        private sealed class CachedRagIndex
        {
            public long Revision;
            public RagKnowledgeStoreDto Store;
            public List<CachedChunkEntry> Entries = new List<CachedChunkEntry>();
            public Dictionary<string, int> Df = new Dictionary<string, int>(StringComparer.Ordinal);
            public double AvgDocLen = 1.0;
        }

        private static readonly HashSet<string> QueryStopwords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "the", "and", "for", "are", "you", "how", "hey", "hello", "good", "morning", "evening", "night",
            "today", "this", "that", "with", "from", "have", "has", "had", "what", "when", "where", "which",
            "about", "your", "please", "thanks", "thank", "can", "could", "would", "should", "will", "just",
            "like", "into", "over", "does", "did", "was", "were", "been", "being", "there", "their", "they"
        };

        private static readonly HashSet<string> QuizStopwords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "about", "above", "actually", "after", "again", "against", "almost", "already", "also", "although",
            "always", "among", "another", "around", "basically", "because", "before", "being", "below", "between",
            "beyond", "commonly", "completely", "could", "currently", "different", "during", "easily", "especially",
            "essentially", "every", "everything", "example", "examples", "finally", "first", "following", "further",
            "generally", "greatly", "having", "hence", "however", "important", "including", "instead", "largely",
            "mainly", "maybe", "might", "mostly", "nearly", "never", "normally", "often", "other", "otherwise",
            "overall", "particularly", "perhaps", "possibly", "probably", "quickly", "quite", "rather", "really",
            "recently", "simply", "since", "slightly", "slowly", "something", "sometimes", "still", "strongly",
            "their", "there", "therefore", "these", "thing", "things", "those", "though", "through", "together",
            "toward", "towards", "truly", "typically", "under", "unless", "until", "usually", "using", "various",
            "where", "whereas", "whether", "which", "while", "within", "without", "would"
        };

        private CachedRagIndex _cachedIndex;

        public void InvalidateIndexCache()
        {
            _cachedIndex = null;
        }

        private CachedRagIndex GetOrBuildIndexCache()
        {
            long rev = _storage.RagStoreRevision;
            if (_cachedIndex != null && _cachedIndex.Revision == rev)
            {
                return _cachedIndex;
            }

            RagKnowledgeStoreDto store = _storage.LoadRagKnowledgeStore();
            var idx = new CachedRagIndex { Revision = rev, Store = store };
            double totalLen = 0.0;
            for (int d = 0; d < store.documents.Count; d++)
            {
                RagDocumentRecordDto doc = store.documents[d];
                if (doc?.chunks == null) continue;
                for (int c = 0; c < doc.chunks.Count; c++)
                {
                    RagChunkDto ch = doc.chunks[c];
                    if (ch == null) continue;
                    List<string> tokens = TokenizeWords($"{ch.fileName} {ch.sectionHeading} {ch.text}");
                    int docLen = Math.Max(1, tokens.Count);
                    totalLen += docLen;
                    var tf = new Dictionary<string, int>(StringComparer.Ordinal);
                    for (int t = 0; t < tokens.Count; t++) tf[tokens[t]] = tf.TryGetValue(tokens[t], out int p) ? p + 1 : 1;
                    foreach (string uniqueTerm in tf.Keys) idx.Df[uniqueTerm] = idx.Df.TryGetValue(uniqueTerm, out int dc) ? dc + 1 : 1;
                    idx.Entries.Add(new CachedChunkEntry
                    {
                        Chunk = ch,
                        TokenFreqs = tf,
                        Trigrams = BuildCharTrigrams($"{ch.sectionHeading} {ch.text}"),
                        DocLength = docLen
                    });
                }
            }
            idx.AvgDocLen = idx.Entries.Count > 0 ? Math.Max(1.0, totalLen / idx.Entries.Count) : 1.0;
            _cachedIndex = idx;
            return idx;
        }

        public IReadOnlyList<RagSearchHitDto> Search(string query, int topK = 4, string docIdFilter = null)
            => SearchInternal(query, topK, docIdFilter, strictChatGate: false);

        private IReadOnlyList<RagSearchHitDto> SearchInternal(string query, int topK, string docIdFilter, bool strictChatGate)
        {
            if (string.IsNullOrWhiteSpace(query) || topK <= 0) return Array.Empty<RagSearchHitDto>();
            CachedRagIndex cache = GetOrBuildIndexCache();
            if (cache.Entries.Count == 0) return Array.Empty<RagSearchHitDto>();

            string filter = string.IsNullOrWhiteSpace(docIdFilter) ? string.Empty : docIdFilter.Trim();
            List<string> rawTerms = TokenizeWords(query);
            var queryTerms = new List<string>(rawTerms.Count);
            for (int i = 0; i < rawTerms.Count; i++)
            {
                if (!QueryStopwords.Contains(rawTerms[i])) queryTerms.Add(rawTerms[i]);
            }
            if (queryTerms.Count == 0) queryTerms = rawTerms;
            Dictionary<string, int> queryTrigrams = BuildCharTrigrams(query);

            int n = cache.Entries.Count;
            double avgDocLen = cache.AvgDocLen;
            const double k1 = 1.5, b = 0.75;
            double minBm25 = strictChatGate ? MinChatInjectionBm25 : 0.20;
            double minTrigram = strictChatGate ? MinChatInjectionTrigram : 0.14;
            var hits = new List<RagSearchHitDto>(Math.Min(n, 32));

            for (int i = 0; i < n; i++)
            {
                CachedChunkEntry entry = cache.Entries[i];
                RagChunkDto chunk = entry.Chunk;
                if (filter.Length > 0 && !string.Equals(chunk.docId, filter, StringComparison.Ordinal)) continue;

                Dictionary<string, int> tf = entry.TokenFreqs;
                double bm25 = 0.0;
                for (int q = 0; q < queryTerms.Count; q++)
                {
                    if (!tf.TryGetValue(queryTerms[q], out int freq) || freq <= 0) continue;
                    int termDf = cache.Df.TryGetValue(queryTerms[q], out int dCount) ? dCount : 0;
                    double rawIdf = Math.Log((n - termDf + 0.5) / (termDf + 0.5) + 1.0);
                    double idf = n <= 2 ? Math.Max(0.55, rawIdf) : rawIdf;
                    bm25 += idf * ((freq * (k1 + 1.0)) / Math.Max(0.0001, freq + k1 * (1.0 - b + b * (entry.DocLength / avgDocLen))));
                }
                double trigramSim = CosineSimilarity(queryTrigrams, entry.Trigrams);
                if (bm25 < minBm25 && trigramSim < minTrigram) continue;

                double hybridScore = bm25 + trigramSim * 2.5;
                hits.Add(new RagSearchHitDto { docId = chunk.docId, fileName = chunk.fileName, sectionHeading = chunk.sectionHeading, chunkIndex = chunk.chunkIndex, text = chunk.text, score = (float)hybridScore });
            }

            hits.Sort((x, y) => { int c = y.score.CompareTo(x.score); return c != 0 ? c : x.chunkIndex.CompareTo(y.chunkIndex); });
            if (hits.Count > topK) hits.RemoveRange(topK, hits.Count - topK);
            return hits;
        }

        public IReadOnlyList<string> BuildAugmentedPromptContext(string query, int maxChunks = 3)
        {
            if (string.IsNullOrWhiteSpace(query) || maxChunks <= 0) return Array.Empty<string>();
            CachedRagIndex cache = GetOrBuildIndexCache();
            if (cache.Store == null || !cache.Store.ragChatContextEnabled) return Array.Empty<string>();
            IReadOnlyList<RagSearchHitDto> hits = SearchInternal(query, maxChunks, docIdFilter: null, strictChatGate: true);
            if (hits.Count == 0) return Array.Empty<string>();
            var chunks = new List<string>(hits.Count);
            for (int i = 0; i < hits.Count; i++) chunks.Add($"{hits[i].FormatCitation()} {hits[i].text}");
            return chunks;
        }

        public async Task<LlmChatResponse> AskDocumentQuestionAsync(string question, string docId = null, CancellationToken ct = default)
        {
            if (_disposed)
                return new LlmChatResponse(string.Empty, "RAG study service is disposed.", "neutral", "Idle", true, "Disposed", 0f, "rag_offline");
            if (string.IsNullOrWhiteSpace(question))
                return new LlmChatResponse(string.Empty, "Please ask a question about your study material.", "neutral", "Think", true, "Empty question", 0f, "rag_offline");

            IReadOnlyList<RagSearchHitDto> hits = Search(question, topK: 3, docIdFilter: docId);
            if (hits.Count == 0)
                return new LlmChatResponse(string.Empty, "I could not find a matching passage in your indexed study documents yet.", "relaxed", "Think", true, "No RAG hits", 0f, "rag_offline");

            var contextLines = new List<string>(hits.Count);
            var citations = new List<string>(hits.Count);
            for (int i = 0; i < hits.Count; i++)
            {
                string cite = hits[i].FormatCitation();
                contextLines.Add($"{cite} {hits[i].text}");
                if (!citations.Contains(cite)) citations.Add(cite);
            }

            if (_llmProvider != null && !_disposed)
            {
                DesktopSettingsDto desktop = _storage.LoadDesktopSettings();
                var req = new LlmChatRequest
                {
                    BaseUrl = desktop.ResolveActiveLlmUrl(), BackendKind = desktop.ResolveLlmBackendKind(), Model = desktop.ResolveActiveChatModel(),
                    SystemPrompt = "You are Shiba Miyuki acting as a careful study coach. Answer using ONLY the provided Study Material Context and cite [File §Section] inline. Start with [emotion:happy][gesture:Nod].",
                    UserMessage = question.Trim(), RagContextChunks = contextLines, Temperature = 0.25f, MaxTokens = 260, MaxHistoryTurns = 0, LlmEnabled = true,
                    PersonaCacheSlotId = "study", RequestPriority = VramLeasePriority.Normal, ContextTaint = McpTaintContext.FromRag(), LeaseOwnerTag = "LocalRagStudy"
                };
                try
                {
                    using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token, ct);
                    LlmChatResponse resp = await _llmProvider.StreamChatAsync(req, null, linkedCts.Token);
                    if (resp != null && !resp.UsedFallback && !string.IsNullOrWhiteSpace(resp.CleanText))
                    {
                        string answer = resp.CleanText.Trim();
                        if (!answer.Contains("[", StringComparison.Ordinal)) answer = $"{answer} ({string.Join(", ", citations)})";
                        return new LlmChatResponse(resp.RawText, answer, resp.Emotion, resp.Gesture, false, resp.StatusNote, resp.TokensPerSec, resp.ModelUsed, resp.SpokenJapaneseText);
                    }
                }
                catch (ObjectDisposedException) { /* Service disposed concurrently */ }
            }

            string snippet = hits[0].text.Length > 260 ? hits[0].text.Substring(0, 257).TrimEnd() + "..." : hits[0].text;
            string offlineText = $"From {hits[0].FormatCitation()}: {snippet}";
            return new LlmChatResponse(offlineText, offlineText, "relaxed", "Nod", true, "Offline RAG excerpt", 0f, "rag_extractive");
        }

        public async Task<LlmChatResponse> SummarizeDocumentAsync(string docId, CancellationToken ct = default)
        {
            if (_disposed)
                return new LlmChatResponse(string.Empty, "RAG study service is disposed.", "neutral", "Idle", true, "Disposed", 0f, "rag_offline");
            RagKnowledgeStoreDto store = _storage.LoadRagKnowledgeStore();
            RagDocumentRecordDto doc = null;
            for (int i = 0; i < store.documents.Count; i++)
                if (string.Equals(store.documents[i]?.docId, docId, StringComparison.Ordinal)) { doc = store.documents[i]; break; }
            if (doc?.chunks == null || doc.chunks.Count == 0)
                return new LlmChatResponse(string.Empty, "Selected study document was not found.", "neutral", "Think", true, "Missing doc", 0f, "rag_offline");

            var sampled = new List<string>(3);
            int[] indices = doc.chunks.Count <= 3 ? new[] { 0, 1, 2 } : new[] { 0, doc.chunks.Count / 2, doc.chunks.Count - 1 };
            for (int i = 0; i < indices.Length && indices[i] < doc.chunks.Count; i++)
                sampled.Add($"{doc.chunks[indices[i]].FormatCitation()} {doc.chunks[indices[i]].text}");

            if (_llmProvider != null && !_disposed)
            {
                DesktopSettingsDto desktop = _storage.LoadDesktopSettings();
                var req = new LlmChatRequest
                {
                    BaseUrl = desktop.ResolveActiveLlmUrl(), BackendKind = desktop.ResolveLlmBackendKind(), Model = desktop.ResolveActiveChatModel(),
                    SystemPrompt = "Summarize the key study points from the provided document excerpts in 3 concise bullets with [File §Section] citations. Start with [emotion:happy][gesture:Think].",
                    UserMessage = $"Summarize {doc.fileName}", RagContextChunks = sampled, Temperature = 0.3f, MaxTokens = 260, MaxHistoryTurns = 0, LlmEnabled = true,
                    PersonaCacheSlotId = "study", RequestPriority = VramLeasePriority.Normal, ContextTaint = McpTaintContext.FromRag($"Summary of {doc.fileName}"), LeaseOwnerTag = "LocalRagSummary"
                };
                try
                {
                    using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token, ct);
                    LlmChatResponse resp = await _llmProvider.StreamChatAsync(req, null, linkedCts.Token);
                    if (resp != null && !resp.UsedFallback && !string.IsNullOrWhiteSpace(resp.CleanText)) return resp;
                }
                catch (ObjectDisposedException) { /* Service disposed concurrently */ }
            }

            string offlineSummary = $"Summary of [{doc.fileName}] ({doc.chunks.Count} chunks): {sampled[0]}";
            if (offlineSummary.Length > 340) offlineSummary = offlineSummary.Substring(0, 337).TrimEnd() + "...";
            return new LlmChatResponse(offlineSummary, offlineSummary, "relaxed", "Think", true, "Offline summary", 0f, "rag_extractive");
        }

        public void ResetQuizCursor()
        {
            lock (_storeWriteGate)
            {
                _quizCursor = 0;
            }
        }

        public RagQuizCardDto GenerateQuizCard(string docId = null)
        {
            if (_disposed) return null;
            RagKnowledgeStoreDto store = _storage.LoadRagKnowledgeStore();
            long nowUtcMs = _clock.UtcNowMs;
            string filterDocId = string.IsNullOrWhiteSpace(docId) ? string.Empty : docId.Trim();

            var fsrsByKey = new Dictionary<string, FsrsCardStateDto>(StringComparer.OrdinalIgnoreCase);
            if (store.fsrsCards != null)
            {
                for (int i = 0; i < store.fsrsCards.Count; i++)
                {
                    FsrsCardStateDto fc = store.fsrsCards[i];
                    if (fc == null) continue;
                    string key = CompanionBackupSerializer.SanitizeFsrsCardKey(fc.cardKey);
                    if (key.Length > 0 && !fsrsByKey.ContainsKey(key))
                    {
                        fsrsByKey[key] = fc;
                    }
                }
            }

            var candidates = new List<(RagChunkDto Chunk, FsrsCardStateDto Fsrs, int Order)>();
            var vocab = new List<string>();
            int order = 0;
            for (int d = 0; d < store.documents.Count; d++)
            {
                RagDocumentRecordDto doc = store.documents[d];
                if (doc?.chunks == null) continue;
                for (int c = 0; c < doc.chunks.Count; c++)
                {
                    RagChunkDto ch = doc.chunks[c];
                    if (ch == null || string.IsNullOrWhiteSpace(ch.text)) continue;
                    CollectVocabTerms(ch.text, vocab);
                    if (filterDocId.Length == 0 || string.Equals(doc.docId, filterDocId, StringComparison.OrdinalIgnoreCase))
                    {
                        string chKey = CompanionBackupSerializer.SanitizeFsrsCardKey(ch.chunkId);
                        FsrsCardStateDto fsrs = chKey.Length > 0 && fsrsByKey.TryGetValue(chKey, out FsrsCardStateDto found)
                            ? found
                            : null;
                        candidates.Add((ch, fsrs, order++));
                    }
                }
            }
            if (candidates.Count == 0) return null;

            candidates.Sort((a, b) =>
            {
                int bucketA = a.Fsrs == null ? 1 : (a.Fsrs.dueUtcMs <= nowUtcMs ? 0 : 2);
                int bucketB = b.Fsrs == null ? 1 : (b.Fsrs.dueUtcMs <= nowUtcMs ? 0 : 2);
                int bucketCmp = bucketA.CompareTo(bucketB);
                if (bucketCmp != 0) return bucketCmp;

                if (bucketA == 0 || bucketA == 2)
                {
                    int dueCmp = a.Fsrs.dueUtcMs.CompareTo(b.Fsrs.dueUtcMs);
                    if (dueCmp != 0) return dueCmp;
                }
                return a.Order.CompareTo(b.Order);
            });

            int idx;
            lock (_storeWriteGate)
            {
                if (!string.Equals(_lastQuizFilterDocId, filterDocId, StringComparison.OrdinalIgnoreCase))
                {
                    _quizCursor = 0;
                    _lastQuizFilterDocId = filterDocId;
                }
                int rawStep = _quizCursor & int.MaxValue;
                _quizCursor = (rawStep + 1) & int.MaxValue;
                idx = rawStep % candidates.Count;

                // Prevent study-ahead trap: when all top candidates are future-scheduled (bucket 2),
                // avoid repeating the card that was just reviewed if another candidate exists.
                if (candidates.Count > 1 && !string.IsNullOrEmpty(_lastReviewedCardKey))
                {
                    var chosen = candidates[idx];
                    bool chosenIsFuture = chosen.Fsrs != null && chosen.Fsrs.dueUtcMs > nowUtcMs;
                    string chosenKey = CompanionBackupSerializer.SanitizeFsrsCardKey(chosen.Chunk.chunkId);
                    if (chosenIsFuture && string.Equals(chosenKey, _lastReviewedCardKey, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = (idx + 1) % candidates.Count;
                        _quizCursor = ((_quizCursor & int.MaxValue) + 1) & int.MaxValue;
                    }
                }
            }

            RagChunkDto picked = candidates[idx].Chunk;
            ExtractQuestionAndAnswer(picked, out string question, out string answer);

            var options = new List<string>(4) { answer };
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { answer };
            for (int i = 0; i < vocab.Count && options.Count < 4; i++)
                if (used.Add(vocab[(i + idx * 3) % vocab.Count])) options.Add(vocab[(i + idx * 3) % vocab.Count]);
            for (int i = 0; i < FallbackQuizDistractors.Length && options.Count < 4; i++)
                if (used.Add(FallbackQuizDistractors[i])) options.Add(FallbackQuizDistractors[i]);

            int rotate = idx % options.Count;
            if (rotate > 0) { string first = options[0]; options[0] = options[rotate]; options[rotate] = first; }

            return new RagQuizCardDto
            {
                cardId = Guid.NewGuid().ToString("N"),
                chunkId = picked.chunkId ?? string.Empty,
                docId = picked.docId,
                fileName = picked.fileName,
                sectionHeading = picked.sectionHeading,
                question = question,
                answer = answer,
                hint = $"Source: {picked.FormatCitation()}",
                options = options
            };
        }

        public FsrsCardStateDto ReviewQuizCard(RagQuizCardDto card, FsrsRating rating)
        {
            if (_disposed || card == null) return null;
            string rawKey = !string.IsNullOrWhiteSpace(card.chunkId) ? card.chunkId : card.cardId;
            string cardKey = CompanionBackupSerializer.SanitizeFsrsCardKey(rawKey);
            if (cardKey.Length == 0) return null;

            lock (_storeWriteGate)
            {
                if (_disposed) return null;
                RagKnowledgeStoreDto store = _storage.LoadRagKnowledgeStore();
                if (store.fsrsCards == null) store.fsrsCards = new List<FsrsCardStateDto>();

                int keyIndex = -1;
                for (int i = 0; i < store.fsrsCards.Count; i++)
                {
                    FsrsCardStateDto existing = store.fsrsCards[i];
                    if (existing != null && string.Equals(
                        CompanionBackupSerializer.SanitizeFsrsCardKey(existing.cardKey),
                        cardKey,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        keyIndex = i;
                        break;
                    }
                }

                string cleanDocId = CompanionBackupSerializer.SanitizeFsrsCardKey(card.docId);
                FsrsCardStateDto baseline = keyIndex >= 0
                    ? store.fsrsCards[keyIndex]
                    : new FsrsCardStateDto { cardKey = cardKey, docId = cleanDocId };

                FsrsCardStateDto scheduled = FsrsSpacedRepetitionScheduler.ScheduleReview(baseline, rating, _clock.UtcNowMs);
                scheduled.cardKey = cardKey;
                if (string.IsNullOrWhiteSpace(scheduled.docId) && cleanDocId.Length > 0)
                {
                    scheduled.docId = cleanDocId;
                }

                if (keyIndex >= 0)
                {
                    store.fsrsCards[keyIndex] = scheduled;
                }
                else
                {
                    if (store.fsrsCards.Count >= MaxTotalChunks)
                    {
                        EvictOneFsrsCardForCapacity(store);
                    }
                    store.fsrsCards.Add(scheduled);
                }

                store.quizTotalCount++;
                if (rating != FsrsRating.Again) store.quizCorrectCount++;
                _quizCursor = 0;
                _lastReviewedCardKey = cardKey;
                _storage.SaveRagKnowledgeStore(store);
                return scheduled.Clone();
            }
        }

        private static void EvictOneFsrsCardForCapacity(RagKnowledgeStoreDto store)
        {
            if (store?.fsrsCards == null || store.fsrsCards.Count == 0) return;

            var activeChunkKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (store.documents != null)
            {
                for (int d = 0; d < store.documents.Count; d++)
                {
                    RagDocumentRecordDto doc = store.documents[d];
                    if (doc?.chunks == null) continue;
                    for (int c = 0; c < doc.chunks.Count; c++)
                    {
                        string k = CompanionBackupSerializer.SanitizeFsrsCardKey(doc.chunks[c]?.chunkId);
                        if (k.Length > 0) activeChunkKeys.Add(k);
                    }
                }
            }

            // Prefer evicting stale cards whose cardKey does not match any active chunk.
            int evictIdx = -1;
            long oldestUpdated = long.MaxValue;
            for (int i = 0; i < store.fsrsCards.Count; i++)
            {
                FsrsCardStateDto fc = store.fsrsCards[i];
                if (fc == null) { evictIdx = i; break; }
                string k = CompanionBackupSerializer.SanitizeFsrsCardKey(fc.cardKey);
                if (!activeChunkKeys.Contains(k) && fc.updatedAtUtcMs < oldestUpdated)
                {
                    oldestUpdated = fc.updatedAtUtcMs;
                    evictIdx = i;
                }
            }

            if (evictIdx < 0)
            {
                oldestUpdated = long.MaxValue;
                for (int i = 0; i < store.fsrsCards.Count; i++)
                {
                    long ts = store.fsrsCards[i]?.updatedAtUtcMs ?? 0L;
                    if (ts < oldestUpdated)
                    {
                        oldestUpdated = ts;
                        evictIdx = i;
                    }
                }
            }

            if (evictIdx >= 0 && evictIdx < store.fsrsCards.Count)
            {
                store.fsrsCards.RemoveAt(evictIdx);
            }
        }

        public bool EvaluateQuizAnswer(RagQuizCardDto card, string selectedAnswer)
        {
            if (_disposed || card == null || string.IsNullOrWhiteSpace(card.answer)) return false;
            bool correct = !string.IsNullOrWhiteSpace(selectedAnswer) &&
                           string.Equals(selectedAnswer.Trim(), card.answer.Trim(), StringComparison.OrdinalIgnoreCase);
            FsrsCardStateDto updated = ReviewQuizCard(card, correct ? FsrsRating.Good : FsrsRating.Again);
            if (updated == null && !_disposed)
            {
                lock (_storeWriteGate)
                {
                    if (!_disposed)
                    {
                        RagKnowledgeStoreDto store = _storage.LoadRagKnowledgeStore();
                        store.quizTotalCount++;
                        if (correct) store.quizCorrectCount++;
                        _storage.SaveRagKnowledgeStore(store);
                    }
                }
            }
            return correct;
        }

        public int GetDueCardCount(string docId = null)
        {
            if (_disposed) return 0;
            RagKnowledgeStoreDto store = _storage.LoadRagKnowledgeStore();
            long nowUtcMs = _clock.UtcNowMs;
            string filterDocId = string.IsNullOrWhiteSpace(docId) ? string.Empty : docId.Trim();

            var fsrsByKey = new Dictionary<string, FsrsCardStateDto>(StringComparer.OrdinalIgnoreCase);
            if (store.fsrsCards != null)
            {
                for (int i = 0; i < store.fsrsCards.Count; i++)
                {
                    FsrsCardStateDto fc = store.fsrsCards[i];
                    if (fc == null) continue;
                    string key = CompanionBackupSerializer.SanitizeFsrsCardKey(fc.cardKey);
                    if (key.Length > 0 && !fsrsByKey.ContainsKey(key))
                    {
                        fsrsByKey[key] = fc;
                    }
                }
            }

            int dueCount = 0;
            for (int d = 0; d < store.documents.Count; d++)
            {
                RagDocumentRecordDto doc = store.documents[d];
                if (doc?.chunks == null) continue;
                if (filterDocId.Length > 0 && !string.Equals(doc.docId, filterDocId, StringComparison.OrdinalIgnoreCase)) continue;
                for (int c = 0; c < doc.chunks.Count; c++)
                {
                    RagChunkDto ch = doc.chunks[c];
                    if (ch == null || string.IsNullOrWhiteSpace(ch.text)) continue;
                    string chKey = CompanionBackupSerializer.SanitizeFsrsCardKey(ch.chunkId);
                    FsrsCardStateDto fsrs = chKey.Length > 0 && fsrsByKey.TryGetValue(chKey, out FsrsCardStateDto found)
                        ? found
                        : null;
                    if (FsrsSpacedRepetitionScheduler.IsDue(fsrs, nowUtcMs))
                    {
                        dueCount++;
                    }
                }
            }
            return dueCount;
        }


        public void Dispose() { if (_disposed) return; _disposed = true; _disposeCts.Cancel(); _disposeCts.Dispose(); }

        private void PublishIndexUpdated(RagKnowledgeStoreDto store, string note)
            => _eventBus?.Publish(new RagIndexUpdatedEvent(store.documents.Count, CountTotalChunks(store), store.ragChatContextEnabled, note));

        private static int CountTotalChunks(RagKnowledgeStoreDto store)
        {
            int count = 0;
            if (store?.documents != null)
                for (int i = 0; i < store.documents.Count; i++) count += store.documents[i]?.chunks?.Count ?? 0;
            return count;
        }

        private static List<RagChunkDto> BuildOverlappingChunks(string docId, string fileName, string text, int maxChunks)
        {
            var chunks = new List<RagChunkDto>();
            string[] lines = text.Split('\n');
            var sectionBlocks = new List<(string Heading, string Body)>();
            string activeHeading = string.Empty;
            var currentBody = new StringBuilder();

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) { if (currentBody.Length > 0) currentBody.Append('\n'); continue; }
                if (HeadingLineRegex.IsMatch(line) && line.Length <= 80)
                {
                    if (currentBody.Length > 0) { sectionBlocks.Add((activeHeading, currentBody.ToString().Trim())); currentBody.Clear(); }
                    activeHeading = line.TrimStart('#', ' ', '\t').Trim();
                    continue;
                }
                if (currentBody.Length > 0) currentBody.Append(' ');
                currentBody.Append(line);
            }
            if (currentBody.Length > 0) sectionBlocks.Add((activeHeading, currentBody.ToString().Trim()));
            if (sectionBlocks.Count == 0) sectionBlocks.Add((string.Empty, text));

            for (int s = 0; s < sectionBlocks.Count && chunks.Count < maxChunks; s++)
            {
                string heading = sectionBlocks[s].Heading, body = sectionBlocks[s].Body;
                if (string.IsNullOrWhiteSpace(body)) continue;
                for (int start = 0; start < body.Length && chunks.Count < maxChunks;)
                {
                    int end = Math.Min(body.Length, start + ChunkTargetChars);
                    if (end < body.Length) { int split = FindSentenceBreak(body, start + (ChunkTargetChars / 2), end); if (split > start + 80) end = split; }
                    string slice = body.Substring(start, end - start).Trim();
                    if (slice.Length > 0)
                    {
                        int idx = chunks.Count;
                        chunks.Add(new RagChunkDto { chunkId = $"{docId}_c{idx}", docId = docId, fileName = fileName, sectionHeading = heading, chunkIndex = idx, text = slice });
                    }
                    if (end >= body.Length) break;
                    start = Math.Max(start + 1, end - ChunkOverlapChars);
                }
            }
            return chunks;
        }

        private static int FindSentenceBreak(string text, int minIdx, int maxIdx)
        {
            for (int i = maxIdx - 1; i >= minIdx; i--)
                if (text[i] == '.' || text[i] == '!' || text[i] == '?' || text[i] == '\n') return i + 1;
            for (int i = maxIdx - 1; i >= minIdx; i--)
                if (char.IsWhiteSpace(text[i])) return i + 1;
            return maxIdx;
        }

        private static void ExtractQuestionAndAnswer(RagChunkDto chunk, out string question, out string answer)
        {
            string text = chunk.text.Trim();
            string[] sentences = text.Split(new[] { '.', '!', '?', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            string chosen = text;
            for (int i = 0; i < sentences.Length; i++) if (sentences[i].Trim().Length >= 24) { chosen = sentences[i].Trim(); break; }

            string bestWord = string.Empty;
            string fallbackWord = string.Empty;
            string[] words = chosen.Split(new[] { ' ', '\t', ',', ';', ':', '(', ')', '[', ']' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < words.Length; i++)
            {
                string w = words[i].Trim('\'', '"', '`', '.', '!', '?');
                if (w.Length < 5 || !char.IsLetter(w[0])) continue;
                if (w.Length > fallbackWord.Length) fallbackWord = w;
                if (IsGenericQuizStopwordOrAdverb(w)) continue;
                if (w.Length > bestWord.Length) bestWord = w;
            }
            if (string.IsNullOrEmpty(bestWord)) bestWord = fallbackWord;
            if (string.IsNullOrEmpty(bestWord))
            {
                bestWord = words.Length > 0 ? words[0] : "Concept";
                question = $"According to {chunk.FormatCitation()}, which concept completes: \"{chosen} (_____)\"?";
            }
            else
            {
                int pos = chosen.IndexOf(bestWord, StringComparison.Ordinal);
                string blanked = pos >= 0 ? chosen.Substring(0, pos) + "_____" + chosen.Substring(pos + bestWord.Length) : chosen;
                question = $"Fill in the missing term from {chunk.FormatCitation()}: \"{blanked}\"";
            }
            answer = bestWord;
        }

        private static bool IsGenericQuizStopwordOrAdverb(string word)
        {
            if (string.IsNullOrWhiteSpace(word)) return true;
            if (QuizStopwords.Contains(word)) return true;
            if (word.Length >= 6 && word.EndsWith("ly", StringComparison.OrdinalIgnoreCase) &&
                !word.Equals("family", StringComparison.OrdinalIgnoreCase) &&
                !word.Equals("supply", StringComparison.OrdinalIgnoreCase) &&
                !word.Equals("assembly", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        private static void CollectVocabTerms(string text, List<string> vocab)
        {
            string[] words = text.Split(new[] { ' ', '\t', ',', '.', ';', ':', '(', ')', '[', ']', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < words.Length && vocab.Count < 120; i++)
            {
                string w = words[i].Trim('\'', '"', '`');
                if (w.Length >= 5 && char.IsLetter(w[0]) && !IsGenericQuizStopwordOrAdverb(w) && !vocab.Contains(w)) vocab.Add(w);
            }
        }

        private static List<string> TokenizeWords(string text)
        {
            var tokens = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return tokens;
            var cur = new StringBuilder(24);
            for (int i = 0; i < text.Length; i++)
            {
                char ch = char.ToLowerInvariant(text[i]);
                if (char.IsLetterOrDigit(ch)) cur.Append(ch);
                else if (cur.Length > 0) { if (cur.Length >= 2) tokens.Add(cur.ToString()); cur.Clear(); }
            }
            if (cur.Length >= 2) tokens.Add(cur.ToString());
            return tokens;
        }

        private static Dictionary<string, int> BuildCharTrigrams(string text)
        {
            var grams = new Dictionary<string, int>(StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(text)) return grams;
            string clean = Regex.Replace(text.ToLowerInvariant(), @"\s+", " ").Trim();
            if (clean.Length < 3) { if (clean.Length > 0) grams[clean] = 1; return grams; }
            for (int i = 0; i <= clean.Length - 3; i++) { string g = clean.Substring(i, 3); grams[g] = grams.TryGetValue(g, out int c) ? c + 1 : 1; }
            return grams;
        }

        private static double CosineSimilarity(Dictionary<string, int> a, Dictionary<string, int> b)
        {
            if (a.Count == 0 || b.Count == 0) return 0.0;
            double dot = 0.0, normA = 0.0, normB = 0.0;
            foreach (var kv in a) { normA += (double)kv.Value * kv.Value; if (b.TryGetValue(kv.Key, out int bv)) dot += (double)kv.Value * bv; }
            foreach (var kv in b) normB += (double)kv.Value * kv.Value;
            double denom = Math.Sqrt(normA) * Math.Sqrt(normB);
            return denom > 0.0 ? dot / denom : 0.0;
        }

        private static string NormalizeDocumentText(string raw)
        {
            string unified = raw.Replace("\r\n", "\n").Replace('\r', '\n');
            var sb = new StringBuilder(unified.Length);
            for (int i = 0; i < unified.Length; i++) if (unified[i] == '\n' || unified[i] == '\t' || !char.IsControl(unified[i])) sb.Append(unified[i]);
            return sb.ToString().Trim();
        }

        public static string StripHtmlSafely(string html)
        {
            if (string.IsNullOrEmpty(html)) return string.Empty;
            string noBlocks = HtmlScriptStyleRegex.Replace(html, " ");
            return HtmlTagRegex.Replace(noBlocks, " ");
        }

        private static string ComputeSha256Hex(string text)
        {
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
            var sb = new StringBuilder(hash.Length * 2);
            for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
            return sb.ToString();
        }
    }
}
