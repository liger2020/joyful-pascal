using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Storage
{
    /// <summary>
    /// Portable JSON backup serializer compatible with Android CompanionModels exports.
    /// Enforces a strict 5 MB UTF-8 cap before parsing and scrubs/clamps every untrusted field.
    /// </summary>
    public static partial class CompanionBackupSerializer
    {
        public const int MaxBackupUtf8Bytes = 5 * 1024 * 1024;
        public const int MaxChatMessages = 200;
        public const int MaxPinnedMemories = 50;
        public const int MaxMemoryBlocks = 80;
        public const int MaxDailyFocusDays = 28;
        public const int MaxMcpAuditEntries = 100;
        public const int MaxTodos = 30;
        public const int MaxReminders = 20;
        public const int MaxLocalReminders = 2000;
        public const int MaxQuickNotes = 200;
        public const int MaxLocalQuickNotes = 5000;
        public const int MaxRosterCharacters = 24;
        public const int MaxGroupSquadMembers = 5;
        public const int MaxRecentGroupTurns = 60;
        public const int MaxRagDocuments = StudyVaultCaps.MaxDocuments;
        public const int MaxRagChunks = StudyVaultCaps.MaxTotalChunks;
        public const int MaxRagChunksPerDocument = StudyVaultCaps.MaxChunksPerDocument;
        public const int MaxPhotoDiaryEntries = 32;
        public const int MaxCreatorModPacks = 32;
        public const int MaxScrapbookChapters = ScrapbookStateDto.MaxChapters;
        public const int MaxScrapbookWatchedEpisodes = ScrapbookStateDto.MaxWatchedEpisodes;
        public const int MaxScrapbookRedactedMemoryIds = ScrapbookStateDto.MaxRedactedMemoryIds;
        public const int MaxScrapbookSourceMemoryIds = ScrapbookStateDto.MaxSourceMemoryIdsPerChapter;
        private static readonly Regex ValidIsoDateRegex = new Regex("^\\d{4}-\\d{2}-\\d{2}$", RegexOptions.Compiled);
        private const int MaxShortStringLength = 64;
        private const int MaxTitleLength = 200;
        private const int MaxMemoryLength = 500;
        private const int MaxPathLength = 512;
        private const int MaxLongTextLength = 4000;

        /// <summary>
        /// Serializes a sanitized <see cref="CompanionBackupBundleDto"/> to JSON.
        /// </summary>
        public static string ExportJson(CompanionBackupBundleDto bundle, bool prettyPrint = true)
        {
            CompanionBackupBundleDto safe = SanitizeBundle(bundle);
            var root = new Dictionary<string, object>
            {
                { "schemaVersion", safe.schemaVersion },
                { "exportedAtMs", safe.exportedAtMs },
                { "settings", SerializeCompanionSettings(safe.settings) },
                { "desktopSettings", SerializeDesktopSettings(safe.desktopSettings) },
                { "pinnedMemories", new List<object>(safe.pinnedMemories) },
                { "memoryBlocks", SerializeMemoryBlocks(safe.memoryBlocks) },
                { "chatHistory", SerializeChatHistory(safe.chatHistory) },
                { "todos", SerializeTodos(safe.todos) },
                { "reminders", SerializeReminders(safe.reminders) },
                { "quickNotes", SerializeQuickNotes(safe.quickNotes) },
                { "storyArcs", SerializeStoryArcProgress(safe.storyArcs) },
                { "ragDocuments", SerializeRagDocumentSummaries(safe.ragDocuments) },
                { "photoDiaryEntries", SerializePhotoDiaryEntries(safe.photoDiaryEntries) }
            };
            root["creatorPacks"] = SerializeModPacks(safe.creatorPacks);
            root["companionBondState"] = SerializeCompanionBondState(safe.companionBondState);
            root["fsrsCards"] = SerializeFsrsCards(safe.fsrsCards);
            root["photoWallState"] = safe.photoWallState != null ? (object)SerializePhotoWallState(safe.photoWallState) : null;
            root["wardrobeStudioState"] = safe.wardrobeStudioState != null ? (object)SerializeWardrobeStudioState(safe.wardrobeStudioState) : null;
            root["socraticDebateState"] = safe.socraticDebateState != null ? (object)SerializeSocraticDebateState(safe.socraticDebateState) : null;
            root["scrapbookState"] = safe.scrapbookState != null ? (object)SerializeScrapbookState(safe.scrapbookState) : null;
            root["choreographyCoachState"] = safe.choreographyCoachState != null ? (object)SerializeChoreographyCoachState(safe.choreographyCoachState) : null;
            root["crdtSyncMeta"] = safe.crdtSyncMeta != null ? (object)SerializeCrdtSyncMeta(safe.crdtSyncMeta) : null;
            if (safe.characterRoster != null) root["characterRoster"] = SerializeCharacterRosterStore(safe.characterRoster);

            return MiniJson.Serialize(root, prettyPrint);
        }

        /// <summary>
        /// Validates UTF-8 size <= 5 MB, parses JSON (including Android exports lacking desktop fields),
        /// scrubs NaN/Infinity, clamps numeric ranges, and re-validates loopback URLs.
        /// </summary>
        public static bool TryImportJson(
            string json,
            out CompanionBackupBundleDto sanitizedBundle,
            out string error)
        {
            sanitizedBundle = null;

            if (string.IsNullOrWhiteSpace(json))
            {
                error = "Backup JSON is empty.";
                return false;
            }

            if (Encoding.UTF8.GetByteCount(json) > MaxBackupUtf8Bytes)
            {
                error = $"Backup JSON exceeds the maximum allowed size of {MaxBackupUtf8Bytes} bytes.";
                return false;
            }

            if (!MiniJson.TryDeserialize(json, out object rootRaw, out string parseError, allowNonFiniteLiterals: true))
            {
                error = $"Invalid backup JSON: {parseError}";
                return false;
            }

            if (rootRaw is not Dictionary<string, object> root)
            {
                error = "Backup JSON root must be an object.";
                return false;
            }

            if (root.TryGetValue("schemaVersion", out object rawSchemaVersion))
            {
                if (!TryReadStrictInt(rawSchemaVersion, out int schemaVersion) ||
                    (schemaVersion != 1 && schemaVersion != CompanionBackupBundleDto.CurrentSchemaVersion))
                {
                    error = $"Unsupported backup schemaVersion '{rawSchemaVersion ?? "null"}'.";
                    return false;
                }
            }
            else
            {
                // Preserve migration support for legacy Android/v1 exports that omit schemaVersion when bundle content exists.
                bool hasBundleContent = root.ContainsKey("settings") ||
                                        root.ContainsKey("pinnedMemories") ||
                                        root.ContainsKey("memoryBlocks") ||
                                        root.ContainsKey("chatHistory") ||
                                        root.ContainsKey("desktopSettings") ||
                                        root.ContainsKey("reminders") ||
                                        root.ContainsKey("quickNotes") ||
                                        root.ContainsKey("storyArcs") ||
                                        root.ContainsKey("companionBondState") ||
                                        root.ContainsKey("fsrsCards") ||
                                        root.ContainsKey("photoWallState") ||
                                        root.ContainsKey("wardrobeStudioState") ||
                                        root.ContainsKey("socraticDebateState") ||
                                        root.ContainsKey("scrapbookState") ||
                                        root.ContainsKey("choreographyCoachState");
                if (!hasBundleContent)
                {
                    error = "Backup JSON is missing required schemaVersion.";
                    return false;
                }
            }

            DesktopSettingsDto parsedDesktop = ParseDesktopSettings(GetObject(root, "desktopSettings"));
            if ((parsedDesktop.dailyFocusHistory == null || parsedDesktop.dailyFocusHistory.Count == 0) &&
                GetArray(root, "dailyFocusHistory") is List<object> topLevelFocusArr)
            {
                parsedDesktop.dailyFocusHistory = ParseDailyFocusHistory(topLevelFocusArr);
            }

            var rawBundle = new CompanionBackupBundleDto
            {
                schemaVersion = CompanionBackupBundleDto.CurrentSchemaVersion,
                exportedAtMs = ReadLong(root, "exportedAtMs", 0L, 0L, long.MaxValue),
                settings = ParseCompanionSettings(GetObject(root, "settings")),
                desktopSettings = parsedDesktop,
                pinnedMemories = ParseStringList(GetArray(root, "pinnedMemories")),
                memoryBlocks = ParseMemoryBlocks(GetArray(root, "memoryBlocks")),
                chatHistory = ParseChatHistory(GetArray(root, "chatHistory")),
                todos = ParseTodos(GetArray(root, "todos")),
                reminders = ParseReminders(GetArray(root, "reminders")),
                quickNotes = ParseQuickNotes(GetArray(root, "quickNotes")),
                storyArcs = ParseStoryArcProgress(GetArray(root, "storyArcs")),
                characterRoster = ParseCharacterRosterStore(GetObject(root, "characterRoster")),
                ragDocuments = ParseRagDocumentSummaries(GetArray(root, "ragDocuments")),
                photoDiaryEntries = ParsePhotoDiaryEntries(GetArray(root, "photoDiaryEntries")),
                creatorPacks = ParseModPacks(GetArray(root, "creatorPacks")),
                companionBondState = ParseCompanionBondState(GetObject(root, "companionBondState")),
                fsrsCards = ParseFsrsCards(GetArray(root, "fsrsCards")),
                photoWallState = ParsePhotoWallState(GetObject(root, "photoWallState")),
                wardrobeStudioState = ParseWardrobeStudioState(GetObject(root, "wardrobeStudioState")),
                socraticDebateState = ParseSocraticDebateState(GetObject(root, "socraticDebateState")),
                scrapbookState = ParseScrapbookState(GetObject(root, "scrapbookState")),
                choreographyCoachState = ParseChoreographyCoachState(GetObject(root, "choreographyCoachState")),
                crdtSyncMeta = ParseCrdtSyncMeta(GetObject(root, "crdtSyncMeta"))
            };

            sanitizedBundle = SanitizeBundle(rawBundle);
            error = string.Empty;
            return true;
        }

        /// <summary>
        /// Computes a deterministic cross-platform ID for legacy pinnedMemories promoted to MemoryBlockDto,
        /// matching Android LanSyncMergeEngine.deterministicLegacyPinId 1:1 ("pin_" + first 24 hex chars of SHA-256).
        /// </summary>
        public static string ComputeDeterministicLegacyPinId(string content)
        {
            string normalized = "pinned:" + (content ?? string.Empty).Trim().ToLowerInvariant();
            byte[] utf8 = Encoding.UTF8.GetBytes(normalized);
            byte[] hash;
            using (SHA256 sha = SHA256.Create())
            {
                hash = sha.ComputeHash(utf8);
            }
            var sb = new StringBuilder(28);
            sb.Append("pin_");
            for (int i = 0; i < 12; i++)
            {
                sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static CompanionBackupBundleDto SanitizeBundle(CompanionBackupBundleDto input)
        {
            CompanionBackupBundleDto src = input ?? new CompanionBackupBundleDto();
            List<string> pinned = SanitizePinnedMemories(src.pinnedMemories);
            List<MemoryBlockDto> blocks = SanitizeMemoryBlocks(src.memoryBlocks);

            // Sync v1 pinnedMemories <-> v2 memoryBlocks losslessly
            var blockContents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < blocks.Count; i++)
            {
                blockContents.Add(blocks[i].content);
                if (blocks[i].isPinned && !pinned.Contains(blocks[i].content) && pinned.Count < MaxPinnedMemories)
                {
                    pinned.Add(blocks[i].content);
                }
            }

            long nowMs = Math.Max(0L, src.exportedAtMs);
            for (int i = 0; i < pinned.Count && blocks.Count < MaxMemoryBlocks; i++)
            {
                if (blockContents.Add(pinned[i]))
                {
                    blocks.Add(new MemoryBlockDto
                    {
                        id = ComputeDeterministicLegacyPinId(pinned[i]),
                        category = MemoryCategoryHelper.ToDisplayString(MemoryCategoryHelper.InferCategoryFromText(pinned[i])),
                        content = pinned[i],
                        confidence = 1.0f,
                        createdAtMs = nowMs,
                        updatedAtMs = nowMs,
                        sourceSessionId = "pinned",
                        isPinned = true
                    });
                }
            }

            return new CompanionBackupBundleDto
            {
                schemaVersion = CompanionBackupBundleDto.CurrentSchemaVersion,
                exportedAtMs = nowMs,
                settings = SanitizeCompanionSettings(src.settings),
                desktopSettings = SanitizeDesktopSettings(src.desktopSettings),
                pinnedMemories = pinned,
                memoryBlocks = blocks,
                chatHistory = SanitizeChatHistory(src.chatHistory),
                todos = SanitizeTodos(src.todos),
                reminders = SanitizeReminders(src.reminders),
                quickNotes = SanitizeQuickNotes(src.quickNotes),
                storyArcs = SanitizeStoryArcProgress(src.storyArcs),
                characterRoster = src.characterRoster != null ? SanitizeCharacterRosterStore(src.characterRoster) : null,
                ragDocuments = SanitizeRagDocumentSummaries(src.ragDocuments),
                photoDiaryEntries = SanitizePhotoDiaryEntries(src.photoDiaryEntries),
                creatorPacks = SanitizeModPacks(src.creatorPacks),
                companionBondState = SanitizeCompanionBondState(src.companionBondState),
                fsrsCards = SanitizeFsrsCards(src.fsrsCards),
                photoWallState = src.photoWallState != null ? SanitizePhotoWallState(src.photoWallState) : null,
                wardrobeStudioState = src.wardrobeStudioState != null ? SanitizeWardrobeStudioState(src.wardrobeStudioState) : null,
                socraticDebateState = src.socraticDebateState != null ? SanitizeSocraticDebateState(src.socraticDebateState) : null,
                scrapbookState = src.scrapbookState != null ? SanitizeScrapbookState(src.scrapbookState) : null,
                choreographyCoachState = src.choreographyCoachState != null ? SanitizeChoreographyCoachState(src.choreographyCoachState) : null,
                crdtSyncMeta = src.crdtSyncMeta != null ? SanitizeCrdtSyncMeta(src.crdtSyncMeta) : null
            };
        }

        private static string CleanPathString(string raw)
        {
            string cleaned = CleanString(raw, string.Empty, MaxPathLength, allowNewlines: false);
            if (cleaned.Length == 0) return string.Empty;
            if (cleaned.Contains("..") || PathSecurityHelper.IsUncOrDevicePath(cleaned))
            {
                return string.Empty;
            }
            return cleaned;
        }

        private static string CleanDateIso(string raw)
        {
            string cleaned = CleanString(raw, string.Empty, 16, allowNewlines: false);
            if (cleaned.Length != 10) return string.Empty;
            return DateTime.TryParseExact(cleaned, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                ? cleaned
                : string.Empty;
        }

        private static float SanitizeFloat(float value, float defaultValue, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return defaultValue;
            }

            return Math.Clamp(value, min, max);
        }

        private static string CleanString(string raw, string fallback, int maxLength, bool allowNewlines)
        {
            if (string.IsNullOrEmpty(raw)) return fallback;

            var sb = new StringBuilder(Math.Min(raw.Length, maxLength));
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                if (ch == '\r')
                {
                    if (allowNewlines)
                    {
                        if (i + 1 < raw.Length && raw[i + 1] == '\n') i++;
                        sb.Append('\n');
                    }
                    continue;
                }

                if ((ch == '\n' || ch == '\t') && allowNewlines)
                {
                    sb.Append(ch);
                    continue;
                }

                if (ch < 0x20 || ch == 0x7F)
                {
                    continue;
                }

                sb.Append(ch);
                if (sb.Length >= maxLength) break;
            }

            string trimmed = sb.ToString().Trim();
            return trimmed.Length > 0 ? trimmed : fallback;
        }

        private static List<string> ParseStringList(List<object> arr)
        {
            var list = new List<string>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is string s) list.Add(s);
            }
            return list;
        }

        private static Dictionary<string, object> GetObject(Dictionary<string, object> parent, string key)
        {
            return parent != null && parent.TryGetValue(key, out object val) && val is Dictionary<string, object> dict
                ? dict
                : null;
        }

        private static List<object> GetArray(Dictionary<string, object> parent, string key)
        {
            return parent != null && parent.TryGetValue(key, out object val) && val is List<object> list
                ? list
                : null;
        }

        private static string ReadString(Dictionary<string, object> obj, string key, string fallback)
        {
            return obj.TryGetValue(key, out object val) && val is string s ? s : fallback;
        }

        private static bool ReadBool(Dictionary<string, object> obj, string key, bool fallback)
        {
            return obj.TryGetValue(key, out object val) && val is bool b ? b : fallback;
        }

        private static bool TryReadStrictInt(object val, out int result)
        {
            result = 0;
            if (val is long l && l >= int.MinValue && l <= int.MaxValue)
            {
                result = (int)l;
                return true;
            }
            if (val is int i)
            {
                result = i;
                return true;
            }
            return false;
        }

        private static int ReadInt(Dictionary<string, object> obj, string key, int fallback, int min, int max)
        {
            if (!obj.TryGetValue(key, out object val) || val == null) return fallback;
            long parsed;
            if (val is long l) parsed = l;
            else if (val is int i) parsed = i;
            else if (val is double d && !double.IsNaN(d) && !double.IsInfinity(d)) parsed = (long)Math.Clamp(d, int.MinValue, int.MaxValue);
            else return fallback;

            return (int)Math.Clamp(parsed, min, max);
        }

        private static long ReadLong(Dictionary<string, object> obj, string key, long fallback, long min, long max)
        {
            if (!obj.TryGetValue(key, out object val) || val == null) return fallback;
            long parsed;
            if (val is long l) parsed = l;
            else if (val is int i) parsed = i;
            else if (val is double d && !double.IsNaN(d) && !double.IsInfinity(d)) parsed = (long)Math.Clamp(d, min, max);
            else return fallback;

            return Math.Clamp(parsed, min, max);
        }

        private static float ReadFloat(Dictionary<string, object> obj, string key, float fallback)
        {
            if (!obj.TryGetValue(key, out object val) || val == null) return fallback;

            switch (val)
            {
                case float f:
                    return float.IsNaN(f) || float.IsInfinity(f) ? fallback : f;
                case double d:
                    if (double.IsNaN(d) || double.IsInfinity(d)) return fallback;
                    float converted = (float)d;
                    return float.IsNaN(converted) || float.IsInfinity(converted) ? fallback : converted;
                case long l:
                    return l;
                case int i:
                    return i;
                case string s:
                    if (string.Equals(s.Trim(), "NaN", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(s.Trim(), "Infinity", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(s.Trim(), "-Infinity", StringComparison.OrdinalIgnoreCase))
                    {
                        return fallback;
                    }
                    if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                    {
                        return float.IsNaN(parsed) || float.IsInfinity(parsed) ? fallback : parsed;
                    }
                    return fallback;
                default:
                    return fallback;
            }
        }

        private static string NormalizeWhitelist(string raw, string fallback, params string[] allowed)
        {
            string clean = CleanString(raw, fallback, MaxShortStringLength, allowNewlines: false);
            for (int i = 0; i < allowed.Length; i++)
            {
                if (string.Equals(clean, allowed[i], StringComparison.OrdinalIgnoreCase)) return allowed[i];
            }
            return fallback;
        }

        public const int MaxSavedDebateTakeaways = 24;
        public const int MaxDebateCitationsPerTakeaway = 6;

        public static string NormalizeIsoDateOrEmpty(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string trimmed = raw.Trim();
            if (!ValidIsoDateRegex.IsMatch(trimmed)) return string.Empty;
            if (!DateTime.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsed) ||
                parsed.Year < 1970)
            {
                return string.Empty;
            }
            return parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        internal static List<string> DedupeCaseInsensitiveOrdinalMin(
            IEnumerable<string> input,
            Func<string, string> cleaner,
            int maxItems,
            HashSet<string> excludeIgnoreCase = null)
        {
            var winners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (input != null)
            {
                foreach (string raw in input)
                {
                    string clean = cleaner != null ? cleaner(raw) : (raw ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(clean)) continue;
                    if (excludeIgnoreCase != null && excludeIgnoreCase.Contains(clean)) continue;
                    if (!winners.TryGetValue(clean, out string existing) ||
                        string.CompareOrdinal(clean, existing) < 0)
                    {
                        winners[clean] = clean;
                    }
                }
            }
            var sorted = new List<string>(winners.Values);
            sorted.Sort(StringComparer.Ordinal);
            if (maxItems >= 0 && sorted.Count > maxItems)
            {
                sorted.RemoveRange(maxItems, sorted.Count - maxItems);
            }
            return sorted;
        }
    }
}
