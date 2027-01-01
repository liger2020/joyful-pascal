using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;

namespace JoyfulPascal.Desktop.Storage
{
    public static partial class CompanionBackupSerializer
    {
        private static readonly HashSet<string> ValidRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "USER", "ASSISTANT", "SYSTEM"
        };

        public static List<ChatMessageDto> SanitizeChatHistory(IEnumerable<ChatMessageDto> input)
        {
            List<ChatMessageDto> result = SanitizeChatMessagesUnbounded(input);
            if (result.Count > MaxChatMessages)
            {
                result.RemoveRange(0, result.Count - MaxChatMessages);
            }

            return result;
        }

        public static List<ChatMessageDto> SanitizeChatMessagesUnbounded(IEnumerable<ChatMessageDto> input)
        {
            var result = new List<ChatMessageDto>();
            if (input == null) return result;

            foreach (ChatMessageDto item in input)
            {
                if (item == null) continue;

                string text = CleanString(item.text, string.Empty, MaxLongTextLength, allowNewlines: true);
                if (text.Length == 0) continue;

                string role = CleanString(item.role, "USER", 16, allowNewlines: false).ToUpperInvariant();
                if (!ValidRoles.Contains(role)) role = "USER";

                result.Add(new ChatMessageDto
                {
                    id = CleanString(item.id, Guid.NewGuid().ToString("N"), MaxShortStringLength, allowNewlines: false),
                    role = role,
                    text = text,
                    emotion = EmotionGestureParser.NormalizeEmotion(item.emotion),
                    gesture = EmotionGestureParser.NormalizeGesture(item.gesture),
                    timestampMs = Math.Max(0L, item.timestampMs),
                    tokensPerSec = SanitizeFloat(item.tokensPerSec, 0f, 0f, 10000f)
                });
            }

            return result;
        }

        public static List<string> SanitizePinnedMemories(IEnumerable<string> input)
        {
            var result = new List<string>();
            if (input == null) return result;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string raw in input)
            {
                if (result.Count >= MaxPinnedMemories) break;

                string cleaned = CleanString(raw, string.Empty, MaxMemoryLength, allowNewlines: false);
                if (cleaned.Length > 0 && seen.Add(cleaned))
                {
                    result.Add(cleaned);
                }
            }

            return result;
        }

        public static List<MemoryBlockDto> SanitizeMemoryBlocks(IEnumerable<MemoryBlockDto> input)
        {
            var result = new List<MemoryBlockDto>();
            if (input == null) return result;

            var seenContent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (MemoryBlockDto item in input)
            {
                if (result.Count >= MaxMemoryBlocks) break;
                if (item == null) continue;

                string content = CleanString(item.content, string.Empty, MaxMemoryLength, allowNewlines: false);
                if (content.Length == 0 || !seenContent.Add(content)) continue;

                string category = MemoryCategoryHelper.Normalize(item.category);
                result.Add(new MemoryBlockDto
                {
                    id = CleanString(item.id, Guid.NewGuid().ToString("N"), MaxShortStringLength, allowNewlines: false),
                    category = category,
                    content = content,
                    confidence = SanitizeFloat(item.confidence <= 0f ? 0.85f : item.confidence, 0.85f, 0.05f, 1.0f),
                    createdAtMs = Math.Max(0L, item.createdAtMs),
                    updatedAtMs = Math.Max(0L, item.updatedAtMs),
                    sourceSessionId = CleanString(item.sourceSessionId, string.Empty, MaxShortStringLength, allowNewlines: false),
                    isPinned = item.isPinned
                });
            }

            return result;
        }

        public static McpBridgeStoreDto SanitizeMcpStore(McpBridgeStoreDto input)
        {
            McpBridgeStoreDto src = input ?? new McpBridgeStoreDto();
            var clean = new McpBridgeStoreDto();

            var seenTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (src.permissions != null)
            {
                for (int i = 0; i < src.permissions.Count; i++)
                {
                    McpToolPermissionDto p = src.permissions[i];
                    if (p == null) continue;
                    string toolName = CleanString(p.toolName, string.Empty, MaxShortStringLength, allowNewlines: false);
                    if (toolName.Length == 0 || !seenTools.Add(toolName)) continue;

                    string dec = NormalizeMcpDecision(p.decision);
                    string scope = string.Equals(p.allowedScope, "ReadWrite", StringComparison.OrdinalIgnoreCase)
                        ? "ReadWrite"
                        : "ReadOnly";
                    clean.permissions.Add(new McpToolPermissionDto
                    {
                        toolName = toolName,
                        decision = dec,
                        allowedScope = scope,
                        updatedAtMs = Math.Max(0L, p.updatedAtMs)
                    });
                }
            }

            if (src.auditLog != null)
            {
                for (int i = 0; i < src.auditLog.Count; i++)
                {
                    McpAuditEntryDto e = src.auditLog[i];
                    if (e == null) continue;
                    string toolName = CleanString(e.toolName, string.Empty, MaxShortStringLength, allowNewlines: false);
                    if (toolName.Length == 0) continue;

                    clean.auditLog.Add(new McpAuditEntryDto
                    {
                        timestampMs = Math.Max(0L, e.timestampMs),
                        toolName = toolName,
                        scope = string.Equals(e.scope, "ReadWrite", StringComparison.OrdinalIgnoreCase) ? "ReadWrite" : "ReadOnly",
                        decision = CleanString(e.decision, "AskBeforeRun", 32, allowNewlines: false),
                        summary = CleanString(e.summary, string.Empty, MaxTitleLength, allowNewlines: false),
                        taintLabel = CleanString(e.taintLabel, string.Empty, 64, allowNewlines: false),
                        taintProvenance = CleanString(e.taintProvenance, string.Empty, MaxTitleLength, allowNewlines: false)
                    });
                }

                if (clean.auditLog.Count > MaxMcpAuditEntries)
                {
                    clean.auditLog.RemoveRange(0, clean.auditLog.Count - MaxMcpAuditEntries);
                }
            }

            if (src.undoJournal != null)
            {
                const int MaxMcpUndoEntries = 32;
                const int MaxSnapshotB64Chars = 360_000;
                var seenUndoIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < src.undoJournal.Count; i++)
                {
                    McpUndoJournalEntryDto u = src.undoJournal[i];
                    if (u == null) continue;
                    string entryId = CleanString(u.entryId, string.Empty, 64, allowNewlines: false);
                    string toolName = CleanString(u.toolName, string.Empty, MaxShortStringLength, allowNewlines: false);
                    string actionKind = CleanString(u.actionKind, string.Empty, 48, allowNewlines: false);
                    if (entryId.Length == 0 || toolName.Length == 0 || actionKind.Length == 0 || !seenUndoIds.Add(entryId))
                    {
                        continue;
                    }

                    string snapB64 = u.preWriteSnapshotBase64 ?? string.Empty;
                    if (snapB64.Length > MaxSnapshotB64Chars)
                    {
                        snapB64 = string.Empty;
                    }

                    clean.undoJournal.Add(new McpUndoJournalEntryDto
                    {
                        entryId = entryId,
                        timestampMs = Math.Max(0L, u.timestampMs),
                        toolName = toolName,
                        actionKind = actionKind,
                        targetPath = CleanPathString(u.targetPath),
                        recordId = CleanString(u.recordId, string.Empty, 96, allowNewlines: false),
                        summary = CleanString(u.summary, string.Empty, MaxTitleLength, allowNewlines: false),
                        taintLabel = CleanString(u.taintLabel, string.Empty, 64, allowNewlines: false),
                        preWriteByteLength = Math.Max(0L, u.preWriteByteLength),
                        preWriteFileExisted = u.preWriteFileExisted,
                        preWriteSha256 = CleanString(u.preWriteSha256, string.Empty, 64, allowNewlines: false),
                        postWriteSha256 = CleanString(u.postWriteSha256, string.Empty, 64, allowNewlines: false),
                        preWriteSnapshotBase64 = snapB64,
                        appendedPayloadPreview = CleanString(u.appendedPayloadPreview, string.Empty, MaxTitleLength, allowNewlines: false),
                        rolledBack = u.rolledBack,
                        rolledBackAtMs = Math.Max(0L, u.rolledBackAtMs)
                    });
                }

                if (clean.undoJournal.Count > MaxMcpUndoEntries)
                {
                    clean.undoJournal.RemoveRange(0, clean.undoJournal.Count - MaxMcpUndoEntries);
                }

                // Cap aggregate snapshot payload size across undoJournal (~1.5 MB base64) so mcp_bridge.dat stays fast.
                const int MaxTotalSnapshotB64Chars = 1_572_864;
                int totalSnapChars = 0;
                for (int i = clean.undoJournal.Count - 1; i >= 0; i--)
                {
                    McpUndoJournalEntryDto item = clean.undoJournal[i];
                    if (item.rolledBack)
                    {
                        item.preWriteSnapshotBase64 = string.Empty;
                        continue;
                    }
                    int len = item.preWriteSnapshotBase64 != null ? item.preWriteSnapshotBase64.Length : 0;
                    if (totalSnapChars + len > MaxTotalSnapshotB64Chars)
                    {
                        item.preWriteSnapshotBase64 = string.Empty;
                    }
                    else
                    {
                        totalSnapChars += len;
                    }
                }
            }

            return clean;
        }

        private static string NormalizeMcpDecision(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "AskBeforeRun";
            string n = raw.Trim().ToLowerInvariant();
            if (n == "allowreadonly" || n == "allow_readonly" || n == "allow") return "AllowReadOnly";
            if (n == "deny" || n == "denied") return "Deny";
            return "AskBeforeRun";
        }

        private static List<MemoryBlockDto> ParseMemoryBlocks(List<object> arr)
        {
            var list = new List<MemoryBlockDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new MemoryBlockDto
                {
                    id = ReadString(item, "id", string.Empty),
                    category = ReadString(item, "category", "Preferences"),
                    content = ReadString(item, "content", string.Empty),
                    confidence = ReadFloat(item, "confidence", 0.85f),
                    createdAtMs = ReadLong(item, "createdAtMs", 0L, 0L, long.MaxValue),
                    updatedAtMs = ReadLong(item, "updatedAtMs", 0L, 0L, long.MaxValue),
                    sourceSessionId = ReadString(item, "sourceSessionId", string.Empty),
                    isPinned = ReadBool(item, "isPinned", false)
                });
            }
            return list;
        }

        private static List<ChatMessageDto> ParseChatHistory(List<object> arr)
        {
            var list = new List<ChatMessageDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new ChatMessageDto
                {
                    id = ReadString(item, "id", string.Empty),
                    role = ReadString(item, "role", "USER"),
                    text = ReadString(item, "text", string.Empty),
                    emotion = ReadString(item, "emotion", "neutral"),
                    gesture = ReadString(item, "gesture", "Idle"),
                    timestampMs = ReadLong(item, "timestampMs", 0L, 0L, long.MaxValue),
                    tokensPerSec = ReadFloat(item, "tokensPerSec", 0f)
                });
            }
            return list;
        }

        private static List<object> SerializeMemoryBlocks(IReadOnlyList<MemoryBlockDto> blocks)
        {
            var list = new List<object>(blocks != null ? blocks.Count : 0);
            if (blocks == null) return list;
            for (int i = 0; i < blocks.Count; i++)
            {
                MemoryBlockDto b = blocks[i];
                if (b == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "id", b.id },
                    { "category", b.category },
                    { "content", b.content },
                    { "confidence", b.confidence },
                    { "createdAtMs", b.createdAtMs },
                    { "updatedAtMs", b.updatedAtMs },
                    { "sourceSessionId", b.sourceSessionId },
                    { "isPinned", b.isPinned }
                });
            }
            return list;
        }

        private static List<object> SerializeChatHistory(IReadOnlyList<ChatMessageDto> messages)
        {
            var list = new List<object>(messages.Count);
            for (int i = 0; i < messages.Count; i++)
            {
                ChatMessageDto m = messages[i];
                list.Add(new Dictionary<string, object>
                {
                    { "id", m.id },
                    { "role", m.role },
                    { "text", m.text },
                    { "emotion", m.emotion },
                    { "gesture", m.gesture },
                    { "timestampMs", m.timestampMs },
                    { "tokensPerSec", m.tokensPerSec }
                });
            }
            return list;
        }

        public static WatchAlongSettingsDto SanitizeWatchAlongSettings(WatchAlongSettingsDto input)
        {
            WatchAlongSettingsDto src = input ?? new WatchAlongSettingsDto();
            return new WatchAlongSettingsDto
            {
                enabled = false, // Always disarmed on disk load/save
                mode = WatchAlongModeHelper.Normalize(src.mode),
                intervalSeconds = Math.Clamp(src.intervalSeconds <= 0 ? 8 : src.intervalSeconds, 5, 30),
                groupBanterEnabled = src.groupBanterEnabled,
                changeThreshold01 = SanitizeFloat(src.changeThreshold01 <= 0f ? 0.08f : src.changeThreshold01, 0.08f, 0.01f, 0.90f),
                privacyBlocklistEnabled = src.privacyBlocklistEnabled
            };
        }

        public static RagKnowledgeStoreDto SanitizeRagKnowledgeStore(RagKnowledgeStoreDto input)
        {
            RagKnowledgeStoreDto src = input ?? new RagKnowledgeStoreDto();
            var safe = new RagKnowledgeStoreDto
            {
                version = Math.Max(1, src.version),
                ragChatContextEnabled = src.ragChatContextEnabled,
                quizCorrectCount = Math.Max(0, src.quizCorrectCount),
                quizTotalCount = Math.Max(0, src.quizTotalCount),
                documents = new List<RagDocumentRecordDto>()
            };
            if (safe.quizCorrectCount > safe.quizTotalCount)
            {
                safe.quizCorrectCount = safe.quizTotalCount;
            }

            var seenDocIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int totalChunks = 0;

            if (src.documents != null)
            {
                for (int i = 0; i < src.documents.Count && safe.documents.Count < MaxRagDocuments && totalChunks < MaxRagChunks; i++)
                {
                    RagDocumentRecordDto raw = src.documents[i];
                    if (raw == null) continue;

                    string docId = CleanString(raw.docId, string.Empty, MaxShortStringLength, allowNewlines: false);
                    string fileName = CleanString(raw.fileName, string.Empty, MaxTitleLength, allowNewlines: false);
                    if (docId.Length == 0 || fileName.Length == 0 || !seenDocIds.Add(docId)) continue;

                    string hash = CleanString(raw.contentHash, string.Empty, 128, allowNewlines: false);
                    if (hash.Length > 0 && !seenHashes.Add(hash)) continue;

                    var chunks = new List<RagChunkDto>();
                    if (raw.chunks != null)
                    {
                        for (int c = 0; c < raw.chunks.Count && chunks.Count < MaxRagChunksPerDocument && totalChunks < MaxRagChunks; c++)
                        {
                            RagChunkDto rc = raw.chunks[c];
                            if (rc == null) continue;
                            string text = CleanString(rc.text, string.Empty, MaxLongTextLength, allowNewlines: true);
                            if (text.Length == 0) continue;

                            string fallbackChunkId = $"{docId}_c{chunks.Count}";
                            if (fallbackChunkId.Length > MaxShortStringLength)
                            {
                                fallbackChunkId = fallbackChunkId.Substring(0, MaxShortStringLength);
                            }

                            chunks.Add(new RagChunkDto
                            {
                                chunkId = CleanString(rc.chunkId, fallbackChunkId, MaxShortStringLength, allowNewlines: false),
                                docId = docId,
                                fileName = fileName,
                                sectionHeading = CleanString(rc.sectionHeading, string.Empty, MaxTitleLength, allowNewlines: false),
                                chunkIndex = Math.Max(0, rc.chunkIndex),
                                text = text
                            });
                            totalChunks++;
                        }
                    }

                    safe.documents.Add(new RagDocumentRecordDto
                    {
                        docId = docId,
                        fileName = fileName,
                        contentHash = hash,
                        sourceKind = CleanString(raw.sourceKind, "txt", 32, allowNewlines: false),
                        charCount = Math.Max(0, raw.charCount),
                        chunkCount = chunks.Count,
                        indexedAtMs = Math.Max(0L, raw.indexedAtMs),
                        chunks = chunks
                    });
                }
            }

            if (src.syncedRemoteSummaries != null)
            {
                var seenRemoteKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < src.syncedRemoteSummaries.Count && safe.syncedRemoteSummaries.Count < MaxRagDocuments; i++)
                {
                    RagDocumentSummaryDto rawSum = src.syncedRemoteSummaries[i];
                    if (rawSum == null) continue;
                    string rDocId = CleanString(rawSum.docId, string.Empty, MaxShortStringLength, allowNewlines: false);
                    string rFileName = CleanString(rawSum.fileName, string.Empty, MaxTitleLength, allowNewlines: false);
                    if (rDocId.Length == 0 || rFileName.Length == 0) continue;
                    string rHash = CleanString(rawSum.contentHash, string.Empty, 128, allowNewlines: false);
                    if (seenDocIds.Contains(rDocId) || (rHash.Length > 0 && seenHashes.Contains(rHash))) continue;
                    string dedupKey = rHash.Length > 0 ? rHash : rDocId;
                    if (!seenRemoteKeys.Add(dedupKey)) continue;
                    safe.syncedRemoteSummaries.Add(new RagDocumentSummaryDto
                    {
                        docId = rDocId,
                        fileName = rFileName,
                        contentHash = rHash,
                        sourceKind = CleanString(rawSum.sourceKind, "txt", 32, allowNewlines: false),
                        chunkCount = Math.Clamp(rawSum.chunkCount, 0, MaxRagChunks),
                        indexedAtMs = Math.Max(0L, rawSum.indexedAtMs)
                    });
                }
            }

            var knownDocIds = new HashSet<string>(seenDocIds, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < safe.syncedRemoteSummaries.Count; i++)
            {
                knownDocIds.Add(safe.syncedRemoteSummaries[i].docId);
            }

            safe.fsrsCards = SanitizeFsrsCards(src.fsrsCards, allowedDocIds: knownDocIds, maxItems: MaxRagChunks);

            return safe;
        }

        public static string SanitizeFsrsCardKey(string rawKey)
        {
            return CleanString(rawKey, string.Empty, MaxShortStringLength, allowNewlines: false);
        }

        public static FsrsCardStateDto SanitizeFsrsCard(FsrsCardStateDto rawCard)
        {
            if (rawCard == null) return null;
            string cardKey = SanitizeFsrsCardKey(rawCard.cardKey);
            if (cardKey.Length == 0) return null;

            string cardDocId = CleanString(rawCard.docId, string.Empty, MaxShortStringLength, allowNewlines: false);
            float stability = float.IsNaN(rawCard.stabilityDays) || float.IsInfinity(rawCard.stabilityDays)
                ? 0f
                : (float)Math.Round(Math.Clamp(rawCard.stabilityDays, 0f, 3650.0f), 4, MidpointRounding.AwayFromZero);
            if (stability == 0f) stability = 0f;
            float difficulty = float.IsNaN(rawCard.difficulty) || float.IsInfinity(rawCard.difficulty)
                ? 5.0f
                : (float)Math.Round(Math.Clamp(rawCard.difficulty, 1.0f, 10.0f), 4, MidpointRounding.AwayFromZero);

            return new FsrsCardStateDto
            {
                cardKey = cardKey,
                docId = cardDocId,
                stabilityDays = stability,
                difficulty = difficulty,
                reps = Math.Max(0, rawCard.reps),
                lapses = Math.Max(0, rawCard.lapses),
                state = NormalizeFsrsState(rawCard.state),
                lastReviewUtcMs = Math.Max(0L, rawCard.lastReviewUtcMs),
                dueUtcMs = Math.Max(0L, rawCard.dueUtcMs),
                updatedAtUtcMs = Math.Max(0L, rawCard.updatedAtUtcMs)
            };
        }

        public static List<FsrsCardStateDto> SanitizeFsrsCards(
            IEnumerable<FsrsCardStateDto> input,
            HashSet<string> allowedDocIds = null,
            int maxItems = MaxRagChunks)
        {
            var result = new List<FsrsCardStateDto>();
            if (input == null || maxItems <= 0) return result;

            var seenCardKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (FsrsCardStateDto rawCard in input)
            {
                if (result.Count >= maxItems) break;
                FsrsCardStateDto clean = SanitizeFsrsCard(rawCard);
                if (clean == null || !seenCardKeys.Add(clean.cardKey)) continue;
                if (allowedDocIds != null && clean.docId.Length > 0 && !allowedDocIds.Contains(clean.docId)) continue;
                result.Add(clean);
            }
            return result;
        }

        public static List<FsrsCardStateDto> ParseFsrsCards(List<object> arr)
        {
            var list = new List<FsrsCardStateDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count && list.Count < MaxRagChunks; i++)
            {
                if (arr[i] is not Dictionary<string, object> obj) continue;
                FsrsCardStateDto clean = SanitizeFsrsCard(new FsrsCardStateDto
                {
                    cardKey = ReadString(obj, "cardKey", string.Empty),
                    docId = ReadString(obj, "docId", string.Empty),
                    stabilityDays = ReadFloat(obj, "stabilityDays", 0f),
                    difficulty = ReadFloat(obj, "difficulty", 5.0f),
                    reps = ReadInt(obj, "reps", 0, 0, int.MaxValue),
                    lapses = ReadInt(obj, "lapses", 0, 0, int.MaxValue),
                    state = ReadString(obj, "state", "New"),
                    lastReviewUtcMs = ReadLong(obj, "lastReviewUtcMs", 0L, 0L, long.MaxValue),
                    dueUtcMs = ReadLong(obj, "dueUtcMs", 0L, 0L, long.MaxValue),
                    updatedAtUtcMs = ReadLong(obj, "updatedAtUtcMs", 0L, 0L, long.MaxValue)
                });
                if (clean != null) list.Add(clean);
            }
            return SanitizeFsrsCards(list);
        }

        public static List<object> SerializeFsrsCards(List<FsrsCardStateDto> cards)
        {
            List<FsrsCardStateDto> safe = SanitizeFsrsCards(cards);
            var list = new List<object>(safe.Count);
            for (int i = 0; i < safe.Count; i++)
            {
                FsrsCardStateDto c = safe[i];
                list.Add(new Dictionary<string, object>
                {
                    { "cardKey", c.cardKey },
                    { "docId", c.docId },
                    { "stabilityDays", Math.Round(c.stabilityDays, 4, MidpointRounding.AwayFromZero) },
                    { "difficulty", Math.Round(c.difficulty, 4, MidpointRounding.AwayFromZero) },
                    { "reps", c.reps },
                    { "lapses", c.lapses },
                    { "state", c.state },
                    { "lastReviewUtcMs", c.lastReviewUtcMs },
                    { "dueUtcMs", c.dueUtcMs },
                    { "updatedAtUtcMs", c.updatedAtUtcMs }
                });
            }
            return list;
        }

        public static string NormalizeFsrsState(string rawState)
        {
            if (string.IsNullOrWhiteSpace(rawState)) return "New";
            string trimmed = rawState.Trim();
            if (string.Equals(trimmed, "Learning", StringComparison.OrdinalIgnoreCase)) return "Learning";
            if (string.Equals(trimmed, "Review", StringComparison.OrdinalIgnoreCase)) return "Review";
            if (string.Equals(trimmed, "Relearning", StringComparison.OrdinalIgnoreCase)) return "Relearning";
            return "New";
        }

        public static List<RagDocumentSummaryDto> SanitizeRagDocumentSummaries(IEnumerable<RagDocumentSummaryDto> input)
        {
            var result = new List<RagDocumentSummaryDto>();
            if (input == null) return result;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (RagDocumentSummaryDto item in input)
            {
                if (result.Count >= MaxRagDocuments) break;
                if (item == null) continue;

                string docId = CleanString(item.docId, string.Empty, MaxShortStringLength, allowNewlines: false);
                string fileName = CleanString(item.fileName, string.Empty, MaxTitleLength, allowNewlines: false);
                if (docId.Length == 0 || fileName.Length == 0 || !seen.Add(docId)) continue;

                result.Add(new RagDocumentSummaryDto
                {
                    docId = docId,
                    fileName = fileName,
                    contentHash = CleanString(item.contentHash, string.Empty, 128, allowNewlines: false),
                    sourceKind = CleanString(item.sourceKind, "txt", 32, allowNewlines: false),
                    chunkCount = Math.Clamp(item.chunkCount, 0, MaxRagChunks),
                    indexedAtMs = Math.Max(0L, item.indexedAtMs)
                });
            }
            return result;
        }

        private static List<RagDocumentSummaryDto> ParseRagDocumentSummaries(List<object> arr)
        {
            var list = new List<RagDocumentSummaryDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new RagDocumentSummaryDto
                {
                    docId = ReadString(item, "docId", string.Empty),
                    fileName = ReadString(item, "fileName", string.Empty),
                    contentHash = ReadString(item, "contentHash", string.Empty),
                    sourceKind = ReadString(item, "sourceKind", string.Empty),
                    chunkCount = ReadInt(item, "chunkCount", 0, 0, MaxRagChunks),
                    indexedAtMs = ReadLong(item, "indexedAtMs", 0L, 0L, long.MaxValue)
                });
            }
            return list;
        }

        private static List<object> SerializeRagDocumentSummaries(IReadOnlyList<RagDocumentSummaryDto> docs)
        {
            var list = new List<object>(docs != null ? docs.Count : 0);
            if (docs == null) return list;
            for (int i = 0; i < docs.Count; i++)
            {
                RagDocumentSummaryDto d = docs[i];
                if (d == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "docId", d.docId },
                    { "fileName", d.fileName },
                    { "contentHash", d.contentHash },
                    { "sourceKind", d.sourceKind },
                    { "chunkCount", d.chunkCount },
                    { "indexedAtMs", d.indexedAtMs }
                });
            }
            return list;
        }

        public static string NormalizeDebatePartnerPreset(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return SocraticDebateStateDto.PartnerAnimeClassmate;
            string token = raw.Trim().Replace("_", "").Replace("-", "").Replace(" ", "").ToLowerInvariant();
            if (token == "semirealprofessor" || token == "professor" || token == "semirealisticpbr")
            {
                return SocraticDebateStateDto.PartnerSemiRealProfessor;
            }
            if (token == "rosterpartner" || token == "roster" || token == "cohost")
            {
                return SocraticDebateStateDto.PartnerRosterPartner;
            }
            return SocraticDebateStateDto.PartnerAnimeClassmate;
        }

        public static SocraticDebateTakeawayDto SanitizeSocraticDebateTakeaway(SocraticDebateTakeawayDto input)
        {
            if (input == null) return null;
            string id = CleanPhotoEntryId(input.takeawayId);
            string topic = CleanString(input.topic, string.Empty, 160, allowNewlines: false);
            if (id.Length == 0 || topic.Length == 0) return null;

            var cleanCitations = new List<string>();
            var seenCitations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (input.citations != null)
            {
                for (int i = 0; i < input.citations.Count && cleanCitations.Count < MaxDebateCitationsPerTakeaway; i++)
                {
                    string c = CleanString(input.citations[i], string.Empty, 120, allowNewlines: false);
                    if (c.Length > 0 && seenCitations.Add(c))
                    {
                        cleanCitations.Add(c);
                    }
                }
            }

            long created = Math.Max(0L, input.createdAtUtcMs);
            long updated = Math.Max(created, input.updatedAtUtcMs);

            return new SocraticDebateTakeawayDto
            {
                takeawayId = id,
                topic = topic,
                proSummary = CleanString(input.proSummary, string.Empty, 360, allowNewlines: false),
                conSummary = CleanString(input.conSummary, string.Empty, 360, allowNewlines: false),
                synthesis = CleanString(input.synthesis, string.Empty, 420, allowNewlines: false),
                citations = cleanCitations,
                sourceDocId = CleanString(input.sourceDocId, string.Empty, 64, allowNewlines: false),
                fsrsCardKey = CleanString(input.fsrsCardKey, string.Empty, 96, allowNewlines: false),
                createdAtUtcMs = created,
                updatedAtUtcMs = updated,
                deleted = input.deleted
            };
        }

        public static SocraticDebateStateDto ParseSocraticDebateState(Dictionary<string, object> obj)
        {
            if (obj == null) return null;
            var takeaways = new List<SocraticDebateTakeawayDto>();
            List<object> arr = GetArray(obj, "savedTakeaways");
            if (arr != null)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i] is not Dictionary<string, object> item) continue;
                    takeaways.Add(new SocraticDebateTakeawayDto
                    {
                        takeawayId = ReadString(item, "takeawayId", string.Empty),
                        topic = ReadString(item, "topic", string.Empty),
                        proSummary = ReadString(item, "proSummary", string.Empty),
                        conSummary = ReadString(item, "conSummary", string.Empty),
                        synthesis = ReadString(item, "synthesis", string.Empty),
                        citations = ParseStringList(GetArray(item, "citations")),
                        sourceDocId = ReadString(item, "sourceDocId", string.Empty),
                        fsrsCardKey = ReadString(item, "fsrsCardKey", string.Empty),
                        createdAtUtcMs = ReadLong(item, "createdAtUtcMs", 0L, 0L, long.MaxValue),
                        updatedAtUtcMs = ReadLong(item, "updatedAtUtcMs", 0L, 0L, long.MaxValue),
                        deleted = ReadBool(item, "deleted", false)
                    });
                }
            }

            return SanitizeSocraticDebateState(new SocraticDebateStateDto
            {
                activePartnerPresetId = ReadString(obj, "activePartnerPresetId", SocraticDebateStateDto.PartnerAnimeClassmate),
                activePartnerCharacterId = ReadString(obj, "activePartnerCharacterId", string.Empty),
                boardVisibleOnDesk = ReadBool(obj, "boardVisibleOnDesk", true),
                completedDebatesCount = ReadInt(obj, "completedDebatesCount", 0, 0, 1000000),
                savedTakeaways = takeaways,
                updatedAtUtcMs = ReadLong(obj, "updatedAtUtcMs", 0L, 0L, long.MaxValue)
            });
        }

        public static SocraticDebateStateDto SanitizeSocraticDebateState(SocraticDebateStateDto input)
        {
            SocraticDebateStateDto src = input ?? SocraticDebateStateDto.CreateDefault();
            var byId = new Dictionary<string, SocraticDebateTakeawayDto>(StringComparer.OrdinalIgnoreCase);
            if (src.savedTakeaways != null)
            {
                for (int i = 0; i < src.savedTakeaways.Count; i++)
                {
                    SocraticDebateTakeawayDto clean = SanitizeSocraticDebateTakeaway(src.savedTakeaways[i]);
                    if (clean == null) continue;
                    if (!byId.TryGetValue(clean.takeawayId, out SocraticDebateTakeawayDto existing) ||
                        CompareSocraticTakeawayForDedup(clean, existing) > 0)
                    {
                        byId[clean.takeawayId] = clean;
                    }
                }
            }

            var list = new List<SocraticDebateTakeawayDto>(byId.Values);
            list.Sort((a, b) =>
            {
                int upd = b.updatedAtUtcMs.CompareTo(a.updatedAtUtcMs);
                if (upd != 0) return upd;
                int cr = b.createdAtUtcMs.CompareTo(a.createdAtUtcMs);
                return cr != 0 ? cr : string.CompareOrdinal(a.takeawayId, b.takeawayId);
            });
            if (list.Count > MaxSavedDebateTakeaways)
            {
                list.RemoveRange(MaxSavedDebateTakeaways, list.Count - MaxSavedDebateTakeaways);
            }

            return new SocraticDebateStateDto
            {
                activePartnerPresetId = NormalizeDebatePartnerPreset(src.activePartnerPresetId),
                activePartnerCharacterId = CleanString(src.activePartnerCharacterId, string.Empty, 64, allowNewlines: false),
                boardVisibleOnDesk = src.boardVisibleOnDesk,
                completedDebatesCount = Math.Clamp(src.completedDebatesCount, 0, 1000000),
                savedTakeaways = list,
                updatedAtUtcMs = Math.Max(0L, src.updatedAtUtcMs)
            };
        }

        internal static int CompareSocraticTakeawayForDedup(SocraticDebateTakeawayDto a, SocraticDebateTakeawayDto b)
        {
            int cmp = a.updatedAtUtcMs.CompareTo(b.updatedAtUtcMs);
            if (cmp != 0) return cmp;
            cmp = a.deleted.CompareTo(b.deleted);
            if (cmp != 0) return cmp;
            cmp = a.createdAtUtcMs.CompareTo(b.createdAtUtcMs);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.topic ?? string.Empty, b.topic ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.synthesis ?? string.Empty, b.synthesis ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.proSummary ?? string.Empty, b.proSummary ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.conSummary ?? string.Empty, b.conSummary ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.sourceDocId ?? string.Empty, b.sourceDocId ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.fsrsCardKey ?? string.Empty, b.fsrsCardKey ?? string.Empty);
            if (cmp != 0) return cmp;
            int aCount = a.citations != null ? a.citations.Count : 0;
            int bCount = b.citations != null ? b.citations.Count : 0;
            cmp = aCount.CompareTo(bCount);
            if (cmp != 0) return cmp;
            for (int i = 0; i < aCount; i++)
            {
                cmp = string.CompareOrdinal(a.citations[i] ?? string.Empty, b.citations[i] ?? string.Empty);
                if (cmp != 0) return cmp;
            }
            return string.CompareOrdinal(a.takeawayId ?? string.Empty, b.takeawayId ?? string.Empty);
        }

        public static Dictionary<string, object> SerializeSocraticDebateTakeaway(SocraticDebateTakeawayDto input)
        {
            SocraticDebateTakeawayDto safe = SanitizeSocraticDebateTakeaway(input);
            if (safe == null) return null;
            return new Dictionary<string, object>
            {
                { "takeawayId", safe.takeawayId },
                { "topic", safe.topic },
                { "proSummary", safe.proSummary },
                { "conSummary", safe.conSummary },
                { "synthesis", safe.synthesis },
                { "citations", new List<object>(safe.citations) },
                { "sourceDocId", safe.sourceDocId },
                { "fsrsCardKey", safe.fsrsCardKey },
                { "createdAtUtcMs", safe.createdAtUtcMs },
                { "updatedAtUtcMs", safe.updatedAtUtcMs },
                { "deleted", safe.deleted }
            };
        }

        public static Dictionary<string, object> SerializeSocraticDebateState(SocraticDebateStateDto input)
        {
            SocraticDebateStateDto safe = SanitizeSocraticDebateState(input);
            var takeawaysOut = new List<object>(safe.savedTakeaways.Count);
            for (int i = 0; i < safe.savedTakeaways.Count; i++)
            {
                Dictionary<string, object> item = SerializeSocraticDebateTakeaway(safe.savedTakeaways[i]);
                if (item != null) takeawaysOut.Add(item);
            }
            return new Dictionary<string, object>
            {
                { "activePartnerPresetId", safe.activePartnerPresetId },
                { "activePartnerCharacterId", safe.activePartnerCharacterId },
                { "boardVisibleOnDesk", safe.boardVisibleOnDesk },
                { "completedDebatesCount", safe.completedDebatesCount },
                { "savedTakeaways", takeawaysOut },
                { "updatedAtUtcMs", safe.updatedAtUtcMs }
            };
        }
    }
}
