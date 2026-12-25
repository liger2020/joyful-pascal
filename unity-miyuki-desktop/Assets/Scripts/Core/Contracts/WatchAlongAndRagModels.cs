using System;
using System.Collections.Generic;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Supported Watch-Along companion commentary modes.
    /// </summary>
    public enum WatchAlongMode
    {
        AnimeMovie = 0,
        Gaming = 1,
        CodingStudy = 2
    }

    public static class WatchAlongModeHelper
    {
        public const string ModeAnimeMovie = "AnimeMovie";
        public const string ModeGaming = "Gaming";
        public const string ModeCodingStudy = "CodingStudy";

        public static WatchAlongMode Parse(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return WatchAlongMode.AnimeMovie;
            string n = raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
            return n switch
            {
                "gaming" or "game" => WatchAlongMode.Gaming,
                "codingstudy" or "coding" or "study" => WatchAlongMode.CodingStudy,
                _ => WatchAlongMode.AnimeMovie
            };
        }

        public static string ToConfigString(WatchAlongMode mode) => mode switch
        {
            WatchAlongMode.Gaming => ModeGaming,
            WatchAlongMode.CodingStudy => ModeCodingStudy,
            _ => ModeAnimeMovie
        };

        public static string Normalize(string raw) => ToConfigString(Parse(raw));
    }

    /// <summary>
    /// Privacy blocklist helper ensuring sensitive password managers, private browsing windows,
    /// banking pages, authenticators, and OS security prompts are never captured or read.
    /// </summary>
    public static class WatchAlongPrivacyFilter
    {
        public static readonly string[] SensitiveWindowTokens =
        {
            "1Password",
            "Bitwarden",
            "KeePass",
            "Dashlane",
            "Proton Pass",
            "LastPass",
            "NordPass",
            "Credential",
            "Keychain",
            "Incognito",
            "InPrivate",
            "Private Browsing",
            "Private Window",
            "Tor Browser",
            "Password",
            "Sign in",
            "Login",
            "2FA",
            "OTP",
            "Bank",
            "Checkout",
            "MetaMask",
            "Ledger",
            "Signal",
            "Authenticator",
            "Windows Security"
        };

        private static readonly object CustomTokensGate = new object();
        private static readonly List<string> CustomBlockedTokens = new List<string>();

        public static void SetCustomBlockedTokens(IEnumerable<string> tokens)
        {
            lock (CustomTokensGate)
            {
                CustomBlockedTokens.Clear();
                if (tokens == null) return;
                foreach (string raw in tokens)
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    string trimmed = raw.Trim();
                    if (trimmed.Length >= 2 && CustomBlockedTokens.Count < 64)
                    {
                        CustomBlockedTokens.Add(trimmed);
                    }
                }
            }
        }

        public static string[] GetCustomBlockedTokens()
        {
            lock (CustomTokensGate)
            {
                return CustomBlockedTokens.ToArray();
            }
        }

        public static bool IsSensitiveWindowTitle(string windowTitle)
        {
            return TryMatchSensitiveToken(windowTitle, out _);
        }

        public static bool TryMatchSensitiveToken(string windowTitle, out string matchedToken)
        {
            return TryMatchSensitiveToken(windowTitle, extraCustomTokens: null, out matchedToken);
        }

        public static bool TryMatchSensitiveToken(
            string windowTitle,
            IEnumerable<string> extraCustomTokens,
            out string matchedToken)
        {
            matchedToken = string.Empty;
            if (string.IsNullOrWhiteSpace(windowTitle))
            {
                return false;
            }

            for (int i = 0; i < SensitiveWindowTokens.Length; i++)
            {
                string token = SensitiveWindowTokens[i];
                if (windowTitle.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    matchedToken = token;
                    return true;
                }
            }

            lock (CustomTokensGate)
            {
                for (int i = 0; i < CustomBlockedTokens.Count; i++)
                {
                    string token = CustomBlockedTokens[i];
                    if (windowTitle.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        matchedToken = token;
                        return true;
                    }
                }
            }

            if (extraCustomTokens != null)
            {
                foreach (string raw in extraCustomTokens)
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    string token = raw.Trim();
                    if (token.Length >= 2 && windowTitle.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        matchedToken = token;
                        return true;
                    }
                }
            }

            return false;
        }

        public static bool TryEvaluateWindowPrivacy(
            string windowTitle,
            string processName,
            bool isProtectedOrElevatedProcess,
            out string blockReason,
            IEnumerable<string> extraCustomTokens = null)
        {
            blockReason = string.Empty;
            if (TryMatchSensitiveToken(windowTitle, extraCustomTokens, out string titleToken))
            {
                blockReason = $"Blocked sensitive window title ({titleToken}).";
                return true;
            }
            if (TryMatchSensitiveToken(processName, extraCustomTokens, out string procToken))
            {
                blockReason = $"Blocked sensitive process ({procToken}).";
                return true;
            }
            if (isProtectedOrElevatedProcess)
            {
                blockReason = "Blocked unqueryable elevated/protected process.";
                return true;
            }
            return false;
        }

        public static bool TryEvaluateMonitorPrivacy(
            IEnumerable<(string Title, string ProcessName, bool IsProtectedProcess)> visibleWindows,
            out string blockReason,
            IEnumerable<string> extraCustomTokens = null)
        {
            blockReason = string.Empty;
            if (visibleWindows == null) return false;
            foreach (var win in visibleWindows)
            {
                if (TryEvaluateWindowPrivacy(win.Title, win.ProcessName, win.IsProtectedProcess, out blockReason, extraCustomTokens))
                {
                    return true;
                }
            }
            return false;
        }
    }
}

namespace JoyfulPascal.Desktop.Storage
{
    [Serializable]
    public sealed class WatchAlongSettingsDto
    {
        public bool enabled;
        public string mode = "AnimeMovie";
        public int intervalSeconds = 8;
        public bool groupBanterEnabled;
        public float changeThreshold01 = 0.08f;
        public bool privacyBlocklistEnabled = true;

        public WatchAlongSettingsDto Clone()
        {
            return new WatchAlongSettingsDto
            {
                enabled = enabled,
                mode = AI.WatchAlongModeHelper.Normalize(mode),
                intervalSeconds = Math.Clamp(intervalSeconds, 5, 30),
                groupBanterEnabled = groupBanterEnabled,
                changeThreshold01 = float.IsNaN(changeThreshold01) || float.IsInfinity(changeThreshold01)
                    ? 0.08f
                    : Math.Clamp(changeThreshold01, 0.01f, 0.90f),
                privacyBlocklistEnabled = privacyBlocklistEnabled
            };
        }
    }

    [Serializable]
    public sealed class WatchAlongReactionDto
    {
        public long timestampMs;
        public string windowTitle = string.Empty;
        public string mode = "AnimeMovie";
        public string reactionText = string.Empty;
        public string emotion = "neutral";
        public string gesture = "Idle";
        public bool usedVlm;
        public bool blockedByPrivacy;

        public WatchAlongReactionDto Clone()
        {
            return new WatchAlongReactionDto
            {
                timestampMs = timestampMs,
                windowTitle = windowTitle ?? string.Empty,
                mode = mode ?? "AnimeMovie",
                reactionText = reactionText ?? string.Empty,
                emotion = emotion ?? "neutral",
                gesture = gesture ?? "Idle",
                usedVlm = usedVlm,
                blockedByPrivacy = blockedByPrivacy
            };
        }
    }

    [Serializable]
    public sealed class RagDocumentSummaryDto
    {
        public string docId = string.Empty;
        public string fileName = string.Empty;
        public string contentHash = string.Empty;
        public string sourceKind = string.Empty;
        public int chunkCount;
        public long indexedAtMs;

        public RagDocumentSummaryDto Clone()
        {
            return new RagDocumentSummaryDto
            {
                docId = docId ?? string.Empty,
                fileName = fileName ?? string.Empty,
                contentHash = contentHash ?? string.Empty,
                sourceKind = sourceKind ?? string.Empty,
                chunkCount = chunkCount,
                indexedAtMs = indexedAtMs
            };
        }
    }

    [Serializable]
    public sealed class RagChunkDto
    {
        public string chunkId = string.Empty;
        public string docId = string.Empty;
        public string fileName = string.Empty;
        public string sectionHeading = string.Empty;
        public int chunkIndex;
        public string text = string.Empty;

        public string FormatCitation()
        {
            string safeFile = string.IsNullOrWhiteSpace(fileName) ? "Document" : fileName.Trim();
            return string.IsNullOrWhiteSpace(sectionHeading)
                ? $"[{safeFile}]"
                : $"[{safeFile} §{sectionHeading.Trim()}]";
        }

        public RagChunkDto Clone()
        {
            return new RagChunkDto
            {
                chunkId = chunkId ?? string.Empty,
                docId = docId ?? string.Empty,
                fileName = fileName ?? string.Empty,
                sectionHeading = sectionHeading ?? string.Empty,
                chunkIndex = chunkIndex,
                text = text ?? string.Empty
            };
        }
    }

    [Serializable]
    public sealed class RagDocumentRecordDto
    {
        public string docId = string.Empty;
        public string fileName = string.Empty;
        public string contentHash = string.Empty;
        public string sourceKind = string.Empty;
        public int charCount;
        public int chunkCount;
        public long indexedAtMs;
        public List<RagChunkDto> chunks = new List<RagChunkDto>();

        public RagDocumentSummaryDto ToSummary()
        {
            return new RagDocumentSummaryDto
            {
                docId = docId ?? string.Empty,
                fileName = fileName ?? string.Empty,
                contentHash = contentHash ?? string.Empty,
                sourceKind = sourceKind ?? string.Empty,
                chunkCount = chunks != null && chunks.Count > 0 ? chunks.Count : chunkCount,
                indexedAtMs = indexedAtMs
            };
        }

        public RagDocumentRecordDto Clone()
        {
            var copy = new RagDocumentRecordDto
            {
                docId = docId ?? string.Empty,
                fileName = fileName ?? string.Empty,
                contentHash = contentHash ?? string.Empty,
                sourceKind = sourceKind ?? string.Empty,
                charCount = charCount,
                chunkCount = chunkCount,
                indexedAtMs = indexedAtMs,
                chunks = new List<RagChunkDto>(chunks != null ? chunks.Count : 0)
            };
            if (chunks != null)
            {
                for (int i = 0; i < chunks.Count; i++)
                {
                    if (chunks[i] != null) copy.chunks.Add(chunks[i].Clone());
                }
            }
            return copy;
        }
    }

    [Serializable]
    public sealed class FsrsCardStateDto
    {
        public string cardKey = string.Empty;
        public string docId = string.Empty;
        public float stabilityDays = 0f;
        public float difficulty = 5.0f;
        public int reps = 0;
        public int lapses = 0;
        public string state = "New";
        public long lastReviewUtcMs = 0L;
        public long dueUtcMs = 0L;
        public long updatedAtUtcMs = 0L;

        public FsrsCardStateDto Clone()
        {
            float safeStability = float.IsNaN(stabilityDays) || float.IsInfinity(stabilityDays)
                ? 0f
                : Math.Clamp(stabilityDays, 0f, 3650.0f);
            float safeDifficulty = float.IsNaN(difficulty) || float.IsInfinity(difficulty)
                ? 5.0f
                : Math.Clamp(difficulty, 1.0f, 10.0f);
            return new FsrsCardStateDto
            {
                cardKey = cardKey ?? string.Empty,
                docId = docId ?? string.Empty,
                stabilityDays = safeStability,
                difficulty = safeDifficulty,
                reps = Math.Max(0, reps),
                lapses = Math.Max(0, lapses),
                state = string.IsNullOrWhiteSpace(state) ? "New" : state.Trim(),
                lastReviewUtcMs = Math.Max(0L, lastReviewUtcMs),
                dueUtcMs = Math.Max(0L, dueUtcMs),
                updatedAtUtcMs = Math.Max(0L, updatedAtUtcMs)
            };
        }
    }

    [Serializable]
    public sealed class RagKnowledgeStoreDto
    {
        public int version = 1;
        public bool ragChatContextEnabled = true;
        public int quizCorrectCount;
        public int quizTotalCount;
        public List<RagDocumentRecordDto> documents = new List<RagDocumentRecordDto>();
        public List<RagDocumentSummaryDto> syncedRemoteSummaries = new List<RagDocumentSummaryDto>();
        public List<FsrsCardStateDto> fsrsCards = new List<FsrsCardStateDto>();

        public RagKnowledgeStoreDto Clone()
        {
            var copy = new RagKnowledgeStoreDto
            {
                version = version,
                ragChatContextEnabled = ragChatContextEnabled,
                quizCorrectCount = quizCorrectCount,
                quizTotalCount = quizTotalCount,
                documents = new List<RagDocumentRecordDto>(documents != null ? documents.Count : 0),
                syncedRemoteSummaries = new List<RagDocumentSummaryDto>(syncedRemoteSummaries != null ? syncedRemoteSummaries.Count : 0),
                fsrsCards = new List<FsrsCardStateDto>(fsrsCards != null ? fsrsCards.Count : 0)
            };
            if (documents != null)
            {
                for (int i = 0; i < documents.Count; i++)
                {
                    if (documents[i] != null) copy.documents.Add(documents[i].Clone());
                }
            }
            if (syncedRemoteSummaries != null)
            {
                for (int i = 0; i < syncedRemoteSummaries.Count; i++)
                {
                    if (syncedRemoteSummaries[i] != null) copy.syncedRemoteSummaries.Add(syncedRemoteSummaries[i].Clone());
                }
            }
            if (fsrsCards != null)
            {
                for (int i = 0; i < fsrsCards.Count; i++)
                {
                    if (fsrsCards[i] != null) copy.fsrsCards.Add(fsrsCards[i].Clone());
                }
            }
            return copy;
        }
    }

    [Serializable]
    public sealed class RagSearchHitDto
    {
        public string docId = string.Empty;
        public string fileName = string.Empty;
        public string sectionHeading = string.Empty;
        public int chunkIndex;
        public string text = string.Empty;
        public float score;

        public string FormatCitation()
        {
            string safeFile = string.IsNullOrWhiteSpace(fileName) ? "Document" : fileName.Trim();
            return string.IsNullOrWhiteSpace(sectionHeading)
                ? $"[{safeFile}]"
                : $"[{safeFile} §{sectionHeading.Trim()}]";
        }
    }

    [Serializable]
    public sealed class RagQuizCardDto
    {
        public string cardId = string.Empty;
        public string chunkId = string.Empty;
        public string docId = string.Empty;
        public string fileName = string.Empty;
        public string sectionHeading = string.Empty;
        public string question = string.Empty;
        public string answer = string.Empty;
        public string hint = string.Empty;
        public List<string> options = new List<string>();
    }

    public readonly struct WatchAlongStateChangedEvent
    {
        public readonly bool IsWatching;
        public readonly string Mode;
        public readonly int IntervalSeconds;
        public readonly bool GroupBanterEnabled;
        public readonly string StatusNote;

        public WatchAlongStateChangedEvent(
            bool isWatching,
            string mode,
            int intervalSeconds,
            bool groupBanterEnabled,
            string statusNote = null)
        {
            IsWatching = isWatching;
            Mode = mode ?? "AnimeMovie";
            IntervalSeconds = intervalSeconds;
            GroupBanterEnabled = groupBanterEnabled;
            StatusNote = statusNote ?? string.Empty;
        }
    }

    public readonly struct WatchAlongObservationEvent
    {
        public readonly WatchAlongReactionDto Reaction;
        public readonly bool IsQuestionResponse;

        public WatchAlongObservationEvent(WatchAlongReactionDto reaction, bool isQuestionResponse = false)
        {
            Reaction = reaction;
            IsQuestionResponse = isQuestionResponse;
        }
    }

    public readonly struct RagIndexUpdatedEvent
    {
        public readonly int DocumentCount;
        public readonly int TotalChunkCount;
        public readonly bool RagChatContextEnabled;
        public readonly string StatusNote;

        public RagIndexUpdatedEvent(
            int documentCount,
            int totalChunkCount,
            bool ragChatContextEnabled,
            string statusNote = null)
        {
            DocumentCount = documentCount;
            TotalChunkCount = totalChunkCount;
            RagChatContextEnabled = ragChatContextEnabled;
            StatusNote = statusNote ?? string.Empty;
        }
    }
}
