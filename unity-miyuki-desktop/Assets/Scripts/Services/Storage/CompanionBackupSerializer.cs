using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Storage
{
    /// <summary>
    /// Portable JSON backup serializer compatible with Android CompanionModels exports.
    /// Enforces a strict 5 MB UTF-8 cap before parsing and scrubs/clamps every untrusted field.
    /// </summary>
    public static class CompanionBackupSerializer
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

        private static readonly Regex ValidPhotoEntryIdRegex = new Regex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.Compiled);
        private static readonly Regex ValidModPackIdRegex = new Regex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.Compiled);

        private const int MaxShortStringLength = 64;
        private const int MaxTitleLength = 200;
        private const int MaxMemoryLength = 500;
        private const int MaxPathLength = 512;
        private const int MaxLongTextLength = 4000;

        private static readonly HashSet<string> ValidRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "USER", "ASSISTANT", "SYSTEM"
        };

        private static readonly HashSet<string> ValidWindowModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Overlay", "Studio"
        };

        private static readonly Dictionary<string, string> CanonicalCornerAnchors =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "BottomRight", "BottomRight" },
                { "BottomLeft", "BottomLeft" },
                { "TopRight", "TopRight" },
                { "TopLeft", "TopLeft" },
                { "Center", "Center" }
            };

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

        public static CompanionSettingsDto SanitizeCompanionSettings(CompanionSettingsDto input)
        {
            CompanionSettingsDto src = input ?? new CompanionSettingsDto();
            BodyProportionsDto body = src.bodyProportions ?? new BodyProportionsDto();

            return new CompanionSettingsDto
            {
                characterName = CleanString(src.characterName, "Miyuki", MaxShortStringLength, allowNewlines: false),
                systemPrompt = CleanString(src.systemPrompt, CompanionSettingsDto.DefaultSystemPrompt, MaxLongTextLength, allowNewlines: true),
                temperature = SanitizeFloat(src.temperature, 0.65f, 0f, 2f),
                topK = Math.Clamp(src.topK <= 0 ? 20 : src.topK, 1, 100),
                maxOutputTokens = Math.Clamp(src.maxOutputTokens <= 0 ? 256 : src.maxOutputTokens, 32, 2048),
                ttsEnabled = src.ttsEnabled,
                speechRate = SanitizeFloat(src.speechRate, 1.04f, 0.5f, 2f),
                speechPitch = SanitizeFloat(src.speechPitch, 1.10f, 0.5f, 2f),
                outlineEnabled = src.outlineEnabled,
                backgroundTheme = CleanString(src.backgroundTheme, "magic-academy", MaxShortStringLength, allowNewlines: false),
                backdropPreset = NormalizeBackdropPreset(src.backdropPreset),
                environmentPreset = NormalizeEnvironmentPreset(src.environmentPreset),
                workPeriod = NormalizeWorkPeriod(src.workPeriod),
                weatherPreset = NormalizeWeatherPreset(src.weatherPreset),
                activeModelSource = SanitizeActiveModelSource(src.activeModelSource),
                interactionLiveliness = InteractionLivelinessProfile.Normalize(src.interactionLiveliness),
                avatarRenderStyle = AvatarStyleProfileHelper.NormalizeMode(src.avatarRenderStyle),
                avatarSeatHeightOffset = SanitizeFloat(
                    src.avatarSeatHeightOffset,
                    0f,
                    AvatarCalibrationProfile.MinSeatHeightOffsetMeters,
                    AvatarCalibrationProfile.MaxSeatHeightOffsetMeters),
                avatarEyeLevelOffset = SanitizeFloat(
                    src.avatarEyeLevelOffset,
                    0f,
                    AvatarCalibrationProfile.MinEyeLevelOffsetMeters,
                    AvatarCalibrationProfile.MaxEyeLevelOffsetMeters),
                avatarTeacupGripOffset = SanitizeFloat(
                    src.avatarTeacupGripOffset,
                    0f,
                    AvatarCalibrationProfile.MinTeacupGripOffsetMeters,
                    AvatarCalibrationProfile.MaxTeacupGripOffsetMeters),
                avatarChairForwardOffset = SanitizeFloat(
                    src.avatarChairForwardOffset,
                    0f,
                    AvatarCalibrationProfile.MinChairForwardOffsetMeters,
                    AvatarCalibrationProfile.MaxChairForwardOffsetMeters),
                roomRealismBlend = SanitizeFloat(src.roomRealismBlend, 0f, 0f, 1f),
                bodyProportions = new BodyProportionsDto
                {
                    bustSize = SanitizeFloat(body.bustSize, 0f, 0f, 1.5f),
                    waistSlim = SanitizeFloat(body.waistSlim, 0f, 0f, 1.5f),
                    hipWidth = SanitizeFloat(body.hipWidth, 0f, 0f, 1.5f),
                    thighFull = SanitizeFloat(body.thighFull, 0f, 0f, 1.5f)
                },
                avatarCalibrations = SanitizeAvatarCalibrations(src.avatarCalibrations)
            };
        }

        private static List<AvatarCalibrationEntryDto> SanitizeAvatarCalibrations(List<AvatarCalibrationEntryDto> source)
        {
            var result = new List<AvatarCalibrationEntryDto>();
            if (source == null || source.Count == 0) return result;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int limit = Math.Min(source.Count, 64);
            for (int i = 0; i < limit; i++)
            {
                AvatarCalibrationEntryDto item = source[i];
                if (item == null || string.IsNullOrWhiteSpace(item.avatarKey)) continue;
                string key = CompanionSettingsDto.NormalizeAvatarCalibrationKey(
                    CleanString(item.avatarKey, string.Empty, 128, allowNewlines: false));
                if (string.IsNullOrWhiteSpace(key) || !seen.Add(key)) continue;

                result.Add(new AvatarCalibrationEntryDto
                {
                    avatarKey = key,
                    seatHeightOffset = SanitizeFloat(item.seatHeightOffset, 0f, AvatarCalibrationProfile.MinSeatHeightOffsetMeters, AvatarCalibrationProfile.MaxSeatHeightOffsetMeters),
                    eyeLevelOffset = SanitizeFloat(item.eyeLevelOffset, 0f, AvatarCalibrationProfile.MinEyeLevelOffsetMeters, AvatarCalibrationProfile.MaxEyeLevelOffsetMeters),
                    teacupGripOffset = SanitizeFloat(item.teacupGripOffset, 0f, AvatarCalibrationProfile.MinTeacupGripOffsetMeters, AvatarCalibrationProfile.MaxTeacupGripOffsetMeters),
                    chairForwardOffset = SanitizeFloat(item.chairForwardOffset, 0f, AvatarCalibrationProfile.MinChairForwardOffsetMeters, AvatarCalibrationProfile.MaxChairForwardOffsetMeters)
                });
            }
            return result;
        }

        public static DesktopSettingsDto SanitizeDesktopSettings(DesktopSettingsDto input)
        {
            DesktopSettingsDto src = input ?? new DesktopSettingsDto();
            string mode = CleanString(src.windowMode, "Overlay", MaxShortStringLength, allowNewlines: false);
            if (!ValidWindowModes.Contains(mode))
            {
                mode = "Overlay";
            }
            else
            {
                mode = string.Equals(mode, "Studio", StringComparison.OrdinalIgnoreCase) ? "Studio" : "Overlay";
            }

            string anchorRaw = CleanString(src.cornerAnchor, "BottomRight", MaxShortStringLength, allowNewlines: false);
            string anchor = CanonicalCornerAnchors.TryGetValue(anchorRaw, out string canonicalAnchor)
                ? canonicalAnchor
                : "BottomRight";

            string safeLmUrl = LoopbackUrlValidator.IsValidLoopbackUrl(src.lmStudioUrl)
                ? src.lmStudioUrl.Trim()
                : DesktopSettingsDto.DefaultLmStudioUrl;

            string safeTtsUrl = LoopbackUrlValidator.IsValidLoopbackUrl(src.neuralTtsUrl)
                ? src.neuralTtsUrl.Trim()
                : DesktopSettingsDto.DefaultNeuralTtsUrl;

            string safeVoiceVoxUrl = LoopbackUrlValidator.IsValidLoopbackUrl(src.voiceVoxUrl)
                ? src.voiceVoxUrl.Trim()
                : DesktopSettingsDto.DefaultVoiceVoxUrl;

            string safeOllamaUrl = LoopbackUrlValidator.IsValidLoopbackUrl(src.ollamaUrl)
                ? src.ollamaUrl.Trim()
                : DesktopSettingsDto.DefaultOllamaUrl;

            string safeLlamaCppUrl = LoopbackUrlValidator.IsValidLoopbackUrl(src.llamaCppUrl)
                ? src.llamaCppUrl.Trim()
                : DesktopSettingsDto.DefaultLlamaCppUrl;

            string safeWhisperUrl = LoopbackUrlValidator.IsValidLoopbackUrl(src.whisperUrl)
                ? src.whisperUrl.Trim()
                : DesktopSettingsDto.DefaultWhisperUrl;

            string safeLlmBackend = LlmBackendHelper.ToConfigString(LlmBackendHelper.ParseBackendKind(src.llmBackend));

            string safeFastModel = CleanString(src.fastChatModel, string.Empty, 256, allowNewlines: false);
            if (safeFastModel.Length > 0 && !LmStudioProcessManager.IsSafeModelIdentifier(safeFastModel))
            {
                safeFastModel = string.Empty;
            }

            string safeDeepModel = CleanString(src.deepStudyModel, string.Empty, 256, allowNewlines: false);
            if (safeDeepModel.Length > 0 && !LmStudioProcessManager.IsSafeModelIdentifier(safeDeepModel))
            {
                safeDeepModel = string.Empty;
            }

            string safeVoiceLanguage = VoiceProsodyMapper.ToLanguageCode(VoiceProsodyMapper.ParseLanguage(src.voiceLanguage));
            string safeEnPreset = VoiceProsodyMapper.NormalizePresetId(VoiceLanguage.English, src.englishVoicePreset);
            string safeJaPreset = VoiceProsodyMapper.NormalizePresetId(VoiceLanguage.Japanese, src.japaneseVoicePreset);

            string safeSelectedModel = CleanString(src.selectedModel, string.Empty, 256, allowNewlines: false);
            if (safeSelectedModel.Length > 0 && !LmStudioProcessManager.IsSafeModelIdentifier(safeSelectedModel))
            {
                safeSelectedModel = string.Empty;
            }

            string safePreferredLmModel = CleanString(
                src.preferredLmStudioModel,
                DesktopSettingsDto.DefaultPreferredLmStudioModel,
                256,
                allowNewlines: false);
            if (safePreferredLmModel.Length > 0 && !LmStudioProcessManager.IsSafeModelIdentifier(safePreferredLmModel))
            {
                safePreferredLmModel = DesktopSettingsDto.DefaultPreferredLmStudioModel;
            }

            string safeKeepsake = DeskSlotHelper.ToKeepsakeId(DeskSlotHelper.ParseKeepsake(src.deskKeepsakeSlot));
            string safeTeacup = DeskSlotHelper.ToTeacupStyleId(DeskSlotHelper.ParseTeacupStyle(src.deskTeacupStyle));
            string safeWallPreset = DeskSlotHelper.ToWallArtPresetId(DeskSlotHelper.ParseWallArtPreset(src.deskWallArtPreset));
            string safeWallCustom = CleanPathString(src.deskWallArtCustomPath);
            if (safeWallCustom.Length > 0 && DeskSlotHelper.IsSafeWallArtPath(safeWallCustom, out string validCanonical, out _))
            {
                safeWallCustom = validCanonical;
            }
            else
            {
                safeWallCustom = string.Empty;
                if (safeWallPreset == "CustomImage")
                {
                    safeWallPreset = "AcademyCrestArt";
                }
            }

            return new DesktopSettingsDto
            {
                windowMode = mode,
                scale = SanitizeFloat(src.scale, 1.0f, 0.55f, 1.60f),
                windowX = Math.Clamp(src.windowX, -16384, 16384),
                windowY = Math.Clamp(src.windowY, -16384, 16384),
                cornerAnchor = anchor,
                fullscreenDndEnabled = src.fullscreenDndEnabled,
                clickThroughLocked = src.clickThroughLocked,
                lmStudioUrl = safeLmUrl,
                selectedModel = safeSelectedModel,
                autoStartLmStudio = src.autoStartLmStudio,
                preferredLmStudioModel = safePreferredLmModel,
                neuralTtsEnabled = src.neuralTtsEnabled,
                neuralTtsUrl = safeTtsUrl,
                voiceLanguage = safeVoiceLanguage,
                englishVoicePreset = safeEnPreset,
                japaneseVoicePreset = safeJaPreset,
                emotionProsodyEnabled = src.emotionProsodyEnabled,
                autoManageVoiceEngines = src.autoManageVoiceEngines,
                voiceVoxUrl = safeVoiceVoxUrl,
                idleAutonomyEnabled = src.idleAutonomyEnabled,
                idleThoughtIntervalMinutes = Math.Clamp(src.idleThoughtIntervalMinutes <= 0 ? 12 : src.idleThoughtIntervalMinutes, 1, 240),
                pomodoroWorkMinutes = Math.Clamp(src.pomodoroWorkMinutes <= 0 ? 25 : src.pomodoroWorkMinutes, 1, 120),
                pomodoroShortBreakMinutes = Math.Clamp(src.pomodoroShortBreakMinutes <= 0 ? 5 : src.pomodoroShortBreakMinutes, 1, 120),
                pomodoroLongBreakMinutes = Math.Clamp(src.pomodoroLongBreakMinutes <= 0 ? 15 : src.pomodoroLongBreakMinutes, 1, 120),
                pomodoroCyclesBeforeLongBreak = Math.Clamp(src.pomodoroCyclesBeforeLongBreak <= 0 ? 4 : src.pomodoroCyclesBeforeLongBreak, 1, 12),
                launchOnStartup = src.launchOnStartup,
                autoHideSpeechSeconds = Math.Clamp(src.autoHideSpeechSeconds, 0, 120),
                musicVolume = SanitizeFloat(src.musicVolume, 0.48f, 0f, 1f),
                musicShuffle = src.musicShuffle,
                musicLoopMode = NormalizeMusicLoopMode(src.musicLoopMode),
                favoriteMusicTracks = SanitizePinnedMemories(src.favoriteMusicTracks),
                ambientRainVolume = SanitizeFloat(src.ambientRainVolume, 0f, 0f, 1f),
                ambientSnowVolume = SanitizeFloat(src.ambientSnowVolume, 0f, 0f, 1f),
                ambientChimesVolume = SanitizeFloat(src.ambientChimesVolume, 0f, 0f, 1f),
                ambientNightVolume = SanitizeFloat(src.ambientNightVolume, 0f, 0f, 1f),
                totalFocusMinutes = Math.Clamp(src.totalFocusMinutes, 0, 10_000_000),
                totalFocusSessions = Math.Clamp(src.totalFocusSessions, 0, 1_000_000),
                todayFocusMinutes = Math.Clamp(src.todayFocusMinutes, 0, 1440),
                lastFocusDateIso = CleanString(src.lastFocusDateIso, string.Empty, 32, allowNewlines: false),
                hudZenMode = src.hudZenMode,
                keepsakeSnowflakeUnlocked = src.keepsakeSnowflakeUnlocked || src.totalFocusSessions >= 1,
                activeOutfitId = CleanString(src.activeOutfitId, "honor", MaxShortStringLength, allowNewlines: false),
                accessoryGlassesEnabled = src.accessoryGlassesEnabled,
                accessoryHeadphonesEnabled = src.accessoryHeadphonesEnabled,
                smartAutoAttireEnabled = src.smartAutoAttireEnabled,
                activeWardrobeSlotId = CleanString(src.activeWardrobeSlotId, string.Empty, 128, allowNewlines: false),
                llmBackend = safeLlmBackend,
                ollamaUrl = safeOllamaUrl,
                llamaCppUrl = safeLlamaCppUrl,
                useDeepModelMode = src.useDeepModelMode,
                fastChatModel = safeFastModel,
                deepStudyModel = safeDeepModel,
                whisperUrl = safeWhisperUrl,
                pushToTalkEnabled = src.pushToTalkEnabled,
                quietCompanionReactionsEnabled = src.quietCompanionReactionsEnabled,
                memoryDistillationEnabled = src.memoryDistillationEnabled,
                mcpCalendarIcsPath = CleanPathString(src.mcpCalendarIcsPath),
                mcpGitRepoPath = CleanPathString(src.mcpGitRepoPath),
                mcpStudyNotesDir = CleanPathString(src.mcpStudyNotesDir),
                dailyBriefingEnabled = src.dailyBriefingEnabled,
                dailyBriefingMorningHour = Math.Clamp(src.dailyBriefingMorningHour, 0, 23),
                dailyBriefingEveningHour = Math.Clamp(src.dailyBriefingEveningHour, 0, 23),
                lastMorningBriefingDateIso = CleanDateIso(src.lastMorningBriefingDateIso),
                lastEveningBriefingDateIso = CleanDateIso(src.lastEveningBriefingDateIso),
                deskKeepsakeSlot = safeKeepsake,
                deskTeacupStyle = safeTeacup,
                deskWallArtPreset = safeWallPreset,
                deskWallArtCustomPath = safeWallCustom,
                dailyFocusHistory = SanitizeDailyFocusHistory(src.dailyFocusHistory),
                fullDuplexMicDevice = CleanString(src.fullDuplexMicDevice, string.Empty, 160, allowNewlines: false),
                fullDuplexBargeInMultiplier = SanitizeFloat(src.fullDuplexBargeInMultiplier, 3.0f, 3.0f, 5.0f),
                fullDuplexBackChannelEnabled = src.fullDuplexBackChannelEnabled,
                vramProfileMode = VramProfileCatalog.ToConfigString(VramProfileCatalog.ParseConfigString(src.vramProfileMode)),
                vramPromptPrefixCacheEnabled = src.vramPromptPrefixCacheEnabled,
                longevityModeEnabled = src.longevityModeEnabled,
                longevityPowerTier = LongevityProfileCatalog.ToConfigString(LongevityProfileCatalog.ParsePowerTier(src.longevityPowerTier)),
                coldHibernateOnFullscreenGame = src.coldHibernateOnFullscreenGame,
                coldHibernateIdleMinutes = Math.Clamp(src.coldHibernateIdleMinutes, LongevityProfileCatalog.MinIdleHibernateMinutes, LongevityProfileCatalog.MaxIdleHibernateMinutes),
                survivalKvQuantMode = LongevityProfileCatalog.ToConfigString(LongevityProfileCatalog.ParseKvQuantMode(src.survivalKvQuantMode)),
                dynamicRenderScaleEnabled = src.dynamicRenderScaleEnabled,
                springBoneThrottleEnabled = src.springBoneThrottleEnabled,
                storageWriteCoalesceMs = Math.Clamp(src.storageWriteCoalesceMs, LongevityProfileCatalog.MinCoalesceWindowMs, LongevityProfileCatalog.MaxCoalesceWindowMs)
            };
        }

        public static string NormalizeMusicLoopMode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Playlist";
            string t = raw.Trim().ToLowerInvariant();
            if (t == "single" || t == "one" || t == "track") return "Single";
            if (t == "off" || t == "none") return "Off";
            return "Playlist";
        }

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

        public static List<DailyFocusBucketDto> SanitizeDailyFocusHistory(IEnumerable<DailyFocusBucketDto> input)
        {
            var merged = new Dictionary<string, DailyFocusBucketDto>(StringComparer.Ordinal);
            if (input != null)
            {
                foreach (DailyFocusBucketDto item in input)
                {
                    if (item == null) continue;
                    string dateIso = CleanDateIso(item.dateIso);
                    if (dateIso.Length == 0) continue;

                    int mins = Math.Clamp(item.focusMinutes, 0, 1440);
                    int sess = Math.Clamp(item.sessions, 0, 200);
                    if (merged.TryGetValue(dateIso, out DailyFocusBucketDto existing))
                    {
                        existing.focusMinutes = Math.Clamp(existing.focusMinutes + mins, 0, 1440);
                        existing.sessions = Math.Clamp(existing.sessions + sess, 0, 200);
                    }
                    else
                    {
                        merged[dateIso] = new DailyFocusBucketDto
                        {
                            dateIso = dateIso,
                            focusMinutes = mins,
                            sessions = sess
                        };
                    }
                }
            }

            var list = new List<DailyFocusBucketDto>(merged.Values);
            list.Sort((a, b) => string.CompareOrdinal(a.dateIso, b.dateIso));
            if (list.Count > MaxDailyFocusDays)
            {
                list.RemoveRange(0, list.Count - MaxDailyFocusDays);
            }
            return list;
        }

        public static List<StoryArcProgressDto> SanitizeStoryArcProgress(IEnumerable<StoryArcProgressDto> input)
        {
            var result = new List<StoryArcProgressDto>();
            if (input == null) return result;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (StoryArcProgressDto item in input)
            {
                if (item == null) continue;
                string arcId = CleanString(item.arcId, string.Empty, MaxShortStringLength, allowNewlines: false);
                if (arcId.Length == 0 || !seen.Add(arcId)) continue;

                result.Add(new StoryArcProgressDto
                {
                    arcId = arcId,
                    currentChapterIndex = Math.Clamp(item.currentChapterIndex, 0, 50),
                    completedChapterIds = SanitizePinnedMemories(item.completedChapterIds),
                    lastChapterDateIso = CleanDateIso(item.lastChapterDateIso),
                    unlockedFlags = SanitizePinnedMemories(item.unlockedFlags)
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

        private static string SanitizeActiveModelSource(string raw)
        {
            string cleaned = CleanPathString(raw);
            if (cleaned.Length > 256) cleaned = cleaned.Substring(0, 256);
            return cleaned.Length > 0 ? cleaned : "shiba_miyuki.vrm";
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

        public static TasksAndRemindersStateDto SanitizeTasksAndReminders(
            TasksAndRemindersStateDto input,
            int maxReminders = MaxReminders)
        {
            TasksAndRemindersStateDto src = input ?? new TasksAndRemindersStateDto();
            return new TasksAndRemindersStateDto
            {
                todos = SanitizeTodos(src.todos),
                reminders = SanitizeReminders(src.reminders, maxReminders)
            };
        }

        public static List<TodoItemDto> SanitizeTodos(IEnumerable<TodoItemDto> input)
        {
            var result = new List<TodoItemDto>();
            if (input == null) return result;

            foreach (TodoItemDto item in input)
            {
                if (result.Count >= MaxTodos) break;
                if (item == null) continue;

                string title = CleanString(item.title, string.Empty, MaxTitleLength, allowNewlines: false);
                if (title.Length == 0) continue;

                result.Add(new TodoItemDto
                {
                    id = CleanString(item.id, Guid.NewGuid().ToString("N"), MaxShortStringLength, allowNewlines: false),
                    title = title,
                    completed = item.completed,
                    createdAtMs = Math.Max(0L, item.createdAtMs)
                });
            }

            return result;
        }

        public static List<CompanionReminderDto> SanitizeReminders(
            IEnumerable<CompanionReminderDto> input,
            int maxItems = MaxReminders)
        {
            var result = new List<CompanionReminderDto>();
            if (input == null) return result;
            int cap = Math.Max(0, maxItems);
            if (cap == 0) return result;

            var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (CompanionReminderDto item in input)
            {
                if (item == null) continue;

                string title = CleanString(item.title, string.Empty, MaxTitleLength, allowNewlines: false);
                if (title.Length == 0 && !item.deleted) continue;

                string cleanId = CleanString(item.id, Guid.NewGuid().ToString("N"), MaxShortStringLength, allowNewlines: false);
                long safeDue = Math.Max(0L, item.dueAtMs);
                long safeUpdated = Math.Max(0L, item.updatedAtMs);
                var cleaned = new CompanionReminderDto
                {
                    id = cleanId,
                    title = title,
                    dueAtMs = safeDue,
                    repeatIntervalMinutes = Math.Clamp(item.repeatIntervalMinutes, 0, 10080),
                    enabled = !item.deleted && item.enabled,
                    updatedAtMs = safeUpdated,
                    deleted = item.deleted
                };

                if (indexById.TryGetValue(cleanId, out int existingIdx))
                {
                    CompanionReminderDto existing = result[existingIdx];
                    if (cleaned.updatedAtMs > existing.updatedAtMs ||
                        (cleaned.updatedAtMs == existing.updatedAtMs && cleaned.deleted && !existing.deleted))
                    {
                        result[existingIdx] = cleaned;
                    }
                    continue;
                }

                if (result.Count >= cap) continue;
                indexById[cleanId] = result.Count;
                result.Add(cleaned);
            }

            return result;
        }

        public static List<QuickNoteDto> SanitizeQuickNotes(
            IEnumerable<QuickNoteDto> input,
            int maxItems = MaxQuickNotes)
        {
            var result = new List<QuickNoteDto>();
            if (input == null) return result;
            int cap = Math.Max(0, maxItems);
            if (cap == 0) return result;

            var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (QuickNoteDto item in input)
            {
                if (item == null) continue;

                string title = CleanString(item.title, string.Empty, MaxTitleLength, allowNewlines: false);
                string body = CleanString(item.body, string.Empty, MaxLongTextLength, allowNewlines: true);
                if (title.Length == 0 && body.Length == 0 && !item.deleted) continue;

                string cleanId = CleanString(item.id, Guid.NewGuid().ToString("N"), MaxShortStringLength, allowNewlines: false);
                long safeCreated = Math.Max(0L, item.createdAtMs);
                long safeUpdated = item.updatedAtMs > 0L ? item.updatedAtMs : safeCreated;
                var cleaned = new QuickNoteDto
                {
                    id = cleanId,
                    title = title,
                    body = body,
                    createdAtMs = safeCreated,
                    updatedAtMs = Math.Max(0L, safeUpdated),
                    deleted = item.deleted,
                    pinned = !item.deleted && item.pinned
                };

                if (indexById.TryGetValue(cleanId, out int existingIdx))
                {
                    QuickNoteDto existing = result[existingIdx];
                    if (cleaned.updatedAtMs > existing.updatedAtMs ||
                        (cleaned.updatedAtMs == existing.updatedAtMs && cleaned.deleted && !existing.deleted))
                    {
                        result[existingIdx] = cleaned;
                    }
                    continue;
                }

                indexById[cleanId] = result.Count;
                result.Add(cleaned);
            }

            result.Sort((a, b) =>
            {
                int delCmp = a.deleted.CompareTo(b.deleted);
                if (delCmp != 0) return delCmp;
                int pinCmp = b.pinned.CompareTo(a.pinned);
                if (pinCmp != 0) return pinCmp;
                int tsCmp = b.updatedAtMs.CompareTo(a.updatedAtMs);
                return tsCmp != 0 ? tsCmp : string.CompareOrdinal(a.id, b.id);
            });

            if (result.Count > cap)
            {
                result.RemoveRange(cap, result.Count - cap);
            }

            return result;
        }

        public static string NormalizeBackdropPreset(string raw)
        {
            return MiyukiBackdropController.NormalizePresetName(raw);
        }

        public static string NormalizeEnvironmentPreset(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Studio Dark";
            switch (raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", ""))
            {
                case "daylightsun": return "Daylight Sun";
                case "sunsetwarmth": return "Sunset Warmth";
                case "midnightneon": return "Midnight Neon";
                case "ardeskmode": return "AR Desk Mode";
                default: return "Studio Dark";
            }
        }

        public static string NormalizeWorkPeriod(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Auto";
            switch (raw.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", ""))
            {
                case "morning": return "Morning";
                case "noon":
                case "day":
                case "daylight": return "Noon";
                case "sunset":
                case "evening":
                case "dusk": return "Sunset";
                case "night":
                case "midnight": return "Night";
                default: return "Auto";
            }
        }

        public static string NormalizeWeatherPreset(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Clear";
            string n = raw.Trim().ToLowerInvariant().Replace("_", " ").Replace("-", " ");
            if (n.Contains("rain")) return "Light Rain";
            if (n.Contains("snow")) return "Snowflakes";
            if (n.Contains("cherry") || n.Contains("sakura") || n.Contains("blossom")) return "Cherry Blossoms";
            if (n.Contains("star") || n.Contains("meteor")) return "Shooting Stars";
            if (n.Contains("firework")) return "Fireworks";
            return "Clear";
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

        private static CompanionSettingsDto ParseCompanionSettings(Dictionary<string, object> obj)
        {
            var dto = new CompanionSettingsDto();
            if (obj == null) return dto;

            dto.characterName = ReadString(obj, "characterName", dto.characterName);
            dto.systemPrompt = ReadString(obj, "systemPrompt", dto.systemPrompt);
            dto.temperature = ReadFloat(obj, "temperature", dto.temperature);
            dto.topK = ReadInt(obj, "topK", dto.topK, int.MinValue, int.MaxValue);
            dto.maxOutputTokens = ReadInt(obj, "maxOutputTokens", dto.maxOutputTokens, int.MinValue, int.MaxValue);
            dto.ttsEnabled = ReadBool(obj, "ttsEnabled", dto.ttsEnabled);
            dto.speechRate = ReadFloat(obj, "speechRate", dto.speechRate);
            dto.speechPitch = ReadFloat(obj, "speechPitch", dto.speechPitch);
            dto.outlineEnabled = ReadBool(obj, "outlineEnabled", dto.outlineEnabled);
            dto.backgroundTheme = ReadString(obj, "backgroundTheme", dto.backgroundTheme);
            dto.backdropPreset = ReadString(obj, "backdropPreset", dto.backdropPreset);
            dto.environmentPreset = ReadString(obj, "environmentPreset", dto.environmentPreset);
            dto.workPeriod = ReadString(obj, "workPeriod", dto.workPeriod);
            dto.weatherPreset = ReadString(obj, "weatherPreset", dto.weatherPreset);
            dto.activeModelSource = ReadString(obj, "activeModelSource", dto.activeModelSource);
            dto.interactionLiveliness = ReadString(obj, "interactionLiveliness", dto.interactionLiveliness);
            dto.avatarRenderStyle = ReadString(obj, "avatarRenderStyle", dto.avatarRenderStyle);
            dto.avatarSeatHeightOffset = ReadFloat(obj, "avatarSeatHeightOffset", dto.avatarSeatHeightOffset);
            dto.avatarEyeLevelOffset = ReadFloat(obj, "avatarEyeLevelOffset", dto.avatarEyeLevelOffset);
            dto.avatarTeacupGripOffset = ReadFloat(obj, "avatarTeacupGripOffset", dto.avatarTeacupGripOffset);
            dto.avatarChairForwardOffset = ReadFloat(obj, "avatarChairForwardOffset", dto.avatarChairForwardOffset);
            dto.roomRealismBlend = ReadFloat(obj, "roomRealismBlend", dto.roomRealismBlend);

            Dictionary<string, object> bodyObj = GetObject(obj, "bodyProportions");
            if (bodyObj != null)
            {
                dto.bodyProportions = new BodyProportionsDto
                {
                    bustSize = ReadFloat(bodyObj, "bustSize", 0f),
                    waistSlim = ReadFloat(bodyObj, "waistSlim", 0f),
                    hipWidth = ReadFloat(bodyObj, "hipWidth", 0f),
                    thighFull = ReadFloat(bodyObj, "thighFull", 0f)
                };
            }

            List<object> calibArr = GetArray(obj, "avatarCalibrations");
            if (calibArr != null)
            {
                dto.avatarCalibrations = new List<AvatarCalibrationEntryDto>();
                for (int i = 0; i < calibArr.Count && i < 64; i++)
                {
                    if (calibArr[i] is Dictionary<string, object> cObj)
                    {
                        string key = ReadString(cObj, "avatarKey", string.Empty);
                        if (!string.IsNullOrWhiteSpace(key))
                        {
                            dto.avatarCalibrations.Add(new AvatarCalibrationEntryDto
                            {
                                avatarKey = key,
                                seatHeightOffset = ReadFloat(cObj, "seatHeightOffset", 0f),
                                eyeLevelOffset = ReadFloat(cObj, "eyeLevelOffset", 0f),
                                teacupGripOffset = ReadFloat(cObj, "teacupGripOffset", 0f),
                                chairForwardOffset = ReadFloat(cObj, "chairForwardOffset", 0f)
                            });
                        }
                    }
                }
            }

            return dto;
        }

        private static DesktopSettingsDto ParseDesktopSettings(Dictionary<string, object> obj)
        {
            var dto = new DesktopSettingsDto();
            if (obj == null) return dto;

            dto.windowMode = ReadString(obj, "windowMode", dto.windowMode);
            dto.scale = ReadFloat(obj, "scale", dto.scale);
            dto.windowX = ReadInt(obj, "windowX", dto.windowX, int.MinValue, int.MaxValue);
            dto.windowY = ReadInt(obj, "windowY", dto.windowY, int.MinValue, int.MaxValue);
            dto.cornerAnchor = ReadString(obj, "cornerAnchor", dto.cornerAnchor);
            dto.fullscreenDndEnabled = ReadBool(obj, "fullscreenDndEnabled", dto.fullscreenDndEnabled);
            dto.clickThroughLocked = ReadBool(obj, "clickThroughLocked", dto.clickThroughLocked);
            dto.lmStudioUrl = ReadString(obj, "lmStudioUrl", dto.lmStudioUrl);
            dto.selectedModel = ReadString(obj, "selectedModel", dto.selectedModel);
            dto.autoStartLmStudio = ReadBool(obj, "autoStartLmStudio", dto.autoStartLmStudio);
            dto.preferredLmStudioModel = ReadString(obj, "preferredLmStudioModel", dto.preferredLmStudioModel);
            dto.neuralTtsEnabled = ReadBool(obj, "neuralTtsEnabled", dto.neuralTtsEnabled);
            dto.neuralTtsUrl = ReadString(obj, "neuralTtsUrl", dto.neuralTtsUrl);
            dto.voiceLanguage = ReadString(obj, "voiceLanguage", dto.voiceLanguage);
            dto.englishVoicePreset = ReadString(obj, "englishVoicePreset", dto.englishVoicePreset);
            dto.japaneseVoicePreset = ReadString(obj, "japaneseVoicePreset", dto.japaneseVoicePreset);
            dto.emotionProsodyEnabled = ReadBool(obj, "emotionProsodyEnabled", dto.emotionProsodyEnabled);
            dto.autoManageVoiceEngines = ReadBool(obj, "autoManageVoiceEngines", dto.autoManageVoiceEngines);
            dto.voiceVoxUrl = ReadString(obj, "voiceVoxUrl", dto.voiceVoxUrl);
            dto.idleAutonomyEnabled = ReadBool(obj, "idleAutonomyEnabled", dto.idleAutonomyEnabled);
            dto.idleThoughtIntervalMinutes = ReadInt(obj, "idleThoughtIntervalMinutes", dto.idleThoughtIntervalMinutes, int.MinValue, int.MaxValue);
            dto.pomodoroWorkMinutes = ReadInt(obj, "pomodoroWorkMinutes", dto.pomodoroWorkMinutes, int.MinValue, int.MaxValue);
            dto.pomodoroShortBreakMinutes = ReadInt(obj, "pomodoroShortBreakMinutes", dto.pomodoroShortBreakMinutes, int.MinValue, int.MaxValue);
            dto.pomodoroLongBreakMinutes = ReadInt(obj, "pomodoroLongBreakMinutes", dto.pomodoroLongBreakMinutes, int.MinValue, int.MaxValue);
            dto.pomodoroCyclesBeforeLongBreak = ReadInt(obj, "pomodoroCyclesBeforeLongBreak", dto.pomodoroCyclesBeforeLongBreak, int.MinValue, int.MaxValue);
            dto.launchOnStartup = ReadBool(obj, "launchOnStartup", dto.launchOnStartup);
            dto.autoHideSpeechSeconds = ReadInt(obj, "autoHideSpeechSeconds", dto.autoHideSpeechSeconds, int.MinValue, int.MaxValue);
            dto.musicVolume = ReadFloat(obj, "musicVolume", dto.musicVolume);
            dto.musicShuffle = ReadBool(obj, "musicShuffle", dto.musicShuffle);
            dto.musicLoopMode = ReadString(obj, "musicLoopMode", dto.musicLoopMode);
            dto.favoriteMusicTracks = ParseStringList(GetArray(obj, "favoriteMusicTracks"));
            dto.ambientRainVolume = ReadFloat(obj, "ambientRainVolume", dto.ambientRainVolume);
            dto.ambientSnowVolume = ReadFloat(obj, "ambientSnowVolume", dto.ambientSnowVolume);
            dto.ambientChimesVolume = ReadFloat(obj, "ambientChimesVolume", dto.ambientChimesVolume);
            dto.ambientNightVolume = ReadFloat(obj, "ambientNightVolume", dto.ambientNightVolume);
            dto.totalFocusMinutes = ReadInt(obj, "totalFocusMinutes", dto.totalFocusMinutes, 0, 10_000_000);
            dto.totalFocusSessions = ReadInt(obj, "totalFocusSessions", dto.totalFocusSessions, 0, 1_000_000);
            dto.todayFocusMinutes = ReadInt(obj, "todayFocusMinutes", dto.todayFocusMinutes, 0, 1440);
            dto.lastFocusDateIso = ReadString(obj, "lastFocusDateIso", dto.lastFocusDateIso);
            dto.hudZenMode = ReadBool(obj, "hudZenMode", dto.hudZenMode);
            dto.keepsakeSnowflakeUnlocked = ReadBool(obj, "keepsakeSnowflakeUnlocked", dto.keepsakeSnowflakeUnlocked);
            dto.activeOutfitId = ReadString(obj, "activeOutfitId", dto.activeOutfitId);
            dto.accessoryGlassesEnabled = ReadBool(obj, "accessoryGlassesEnabled", dto.accessoryGlassesEnabled);
            dto.accessoryHeadphonesEnabled = ReadBool(obj, "accessoryHeadphonesEnabled", dto.accessoryHeadphonesEnabled);
            dto.smartAutoAttireEnabled = ReadBool(obj, "smartAutoAttireEnabled", dto.smartAutoAttireEnabled);
            dto.activeWardrobeSlotId = ReadString(obj, "activeWardrobeSlotId", dto.activeWardrobeSlotId);
            dto.llmBackend = ReadString(obj, "llmBackend", dto.llmBackend);
            dto.ollamaUrl = ReadString(obj, "ollamaUrl", dto.ollamaUrl);
            dto.llamaCppUrl = ReadString(obj, "llamaCppUrl", dto.llamaCppUrl);
            dto.useDeepModelMode = ReadBool(obj, "useDeepModelMode", dto.useDeepModelMode);
            dto.fastChatModel = ReadString(obj, "fastChatModel", dto.fastChatModel);
            dto.deepStudyModel = ReadString(obj, "deepStudyModel", dto.deepStudyModel);
            dto.whisperUrl = ReadString(obj, "whisperUrl", dto.whisperUrl);
            dto.pushToTalkEnabled = ReadBool(obj, "pushToTalkEnabled", dto.pushToTalkEnabled);
            dto.quietCompanionReactionsEnabled = ReadBool(obj, "quietCompanionReactionsEnabled", dto.quietCompanionReactionsEnabled);
            dto.memoryDistillationEnabled = ReadBool(obj, "memoryDistillationEnabled", dto.memoryDistillationEnabled);
            dto.mcpCalendarIcsPath = ReadString(obj, "mcpCalendarIcsPath", dto.mcpCalendarIcsPath);
            dto.mcpGitRepoPath = ReadString(obj, "mcpGitRepoPath", dto.mcpGitRepoPath);
            dto.mcpStudyNotesDir = ReadString(obj, "mcpStudyNotesDir", dto.mcpStudyNotesDir);
            dto.dailyBriefingEnabled = ReadBool(obj, "dailyBriefingEnabled", dto.dailyBriefingEnabled);
            dto.dailyBriefingMorningHour = ReadInt(obj, "dailyBriefingMorningHour", dto.dailyBriefingMorningHour, 0, 23);
            dto.dailyBriefingEveningHour = ReadInt(obj, "dailyBriefingEveningHour", dto.dailyBriefingEveningHour, 0, 23);
            dto.lastMorningBriefingDateIso = ReadString(obj, "lastMorningBriefingDateIso", dto.lastMorningBriefingDateIso);
            dto.lastEveningBriefingDateIso = ReadString(obj, "lastEveningBriefingDateIso", dto.lastEveningBriefingDateIso);
            dto.deskKeepsakeSlot = ReadString(obj, "deskKeepsakeSlot", dto.deskKeepsakeSlot);
            dto.deskTeacupStyle = ReadString(obj, "deskTeacupStyle", dto.deskTeacupStyle);
            dto.deskWallArtPreset = ReadString(obj, "deskWallArtPreset", dto.deskWallArtPreset);
            dto.deskWallArtCustomPath = ReadString(obj, "deskWallArtCustomPath", dto.deskWallArtCustomPath);
            dto.dailyFocusHistory = ParseDailyFocusHistory(GetArray(obj, "dailyFocusHistory"));
            dto.fullDuplexMicDevice = ReadString(obj, "fullDuplexMicDevice", dto.fullDuplexMicDevice);
            dto.fullDuplexBargeInMultiplier = ReadFloat(obj, "fullDuplexBargeInMultiplier", dto.fullDuplexBargeInMultiplier);
            dto.fullDuplexBackChannelEnabled = ReadBool(obj, "fullDuplexBackChannelEnabled", dto.fullDuplexBackChannelEnabled);
            dto.vramProfileMode = ReadString(obj, "vramProfileMode", dto.vramProfileMode);
            dto.vramPromptPrefixCacheEnabled = ReadBool(obj, "vramPromptPrefixCacheEnabled", dto.vramPromptPrefixCacheEnabled);
            dto.longevityModeEnabled = ReadBool(obj, "longevityModeEnabled", dto.longevityModeEnabled);
            dto.longevityPowerTier = ReadString(obj, "longevityPowerTier", dto.longevityPowerTier);
            dto.coldHibernateOnFullscreenGame = ReadBool(obj, "coldHibernateOnFullscreenGame", dto.coldHibernateOnFullscreenGame);
            dto.coldHibernateIdleMinutes = ReadInt(obj, "coldHibernateIdleMinutes", dto.coldHibernateIdleMinutes, int.MinValue, int.MaxValue);
            dto.survivalKvQuantMode = ReadString(obj, "survivalKvQuantMode", dto.survivalKvQuantMode);
            dto.dynamicRenderScaleEnabled = ReadBool(obj, "dynamicRenderScaleEnabled", dto.dynamicRenderScaleEnabled);
            dto.springBoneThrottleEnabled = ReadBool(obj, "springBoneThrottleEnabled", dto.springBoneThrottleEnabled);
            dto.storageWriteCoalesceMs = ReadInt(obj, "storageWriteCoalesceMs", dto.storageWriteCoalesceMs, int.MinValue, int.MaxValue);
            return dto;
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

        private static List<DailyFocusBucketDto> ParseDailyFocusHistory(List<object> arr)
        {
            var list = new List<DailyFocusBucketDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new DailyFocusBucketDto
                {
                    dateIso = ReadString(item, "dateIso", string.Empty),
                    focusMinutes = ReadInt(item, "focusMinutes", 0, 0, int.MaxValue),
                    sessions = ReadInt(item, "sessions", 0, 0, int.MaxValue)
                });
            }
            return list;
        }

        private static List<StoryArcProgressDto> ParseStoryArcProgress(List<object> arr)
        {
            var list = new List<StoryArcProgressDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new StoryArcProgressDto
                {
                    arcId = ReadString(item, "arcId", string.Empty),
                    currentChapterIndex = ReadInt(item, "currentChapterIndex", 0, 0, 50),
                    completedChapterIds = ParseStringList(GetArray(item, "completedChapterIds")),
                    lastChapterDateIso = ReadString(item, "lastChapterDateIso", string.Empty),
                    unlockedFlags = ParseStringList(GetArray(item, "unlockedFlags"))
                });
            }
            return list;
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

        private static List<TodoItemDto> ParseTodos(List<object> arr)
        {
            var list = new List<TodoItemDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new TodoItemDto
                {
                    id = ReadString(item, "id", string.Empty),
                    title = ReadString(item, "title", string.Empty),
                    completed = ReadBool(item, "completed", false),
                    createdAtMs = ReadLong(item, "createdAtMs", 0L, 0L, long.MaxValue)
                });
            }
            return list;
        }

        private static List<CompanionReminderDto> ParseReminders(List<object> arr)
        {
            var list = new List<CompanionReminderDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new CompanionReminderDto
                {
                    id = ReadString(item, "id", string.Empty),
                    title = ReadString(item, "title", string.Empty),
                    dueAtMs = ReadLong(item, "dueAtMs", 0L, 0L, long.MaxValue),
                    repeatIntervalMinutes = ReadInt(item, "repeatIntervalMinutes", 0, 0, int.MaxValue),
                    enabled = ReadBool(item, "enabled", true),
                    updatedAtMs = ReadLong(item, "updatedAtMs", 0L, 0L, long.MaxValue),
                    deleted = ReadBool(item, "deleted", false)
                });
            }
            return list;
        }

        private static List<QuickNoteDto> ParseQuickNotes(List<object> arr)
        {
            var list = new List<QuickNoteDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                long created = ReadLong(item, "createdAtMs", 0L, 0L, long.MaxValue);
                list.Add(new QuickNoteDto
                {
                    id = ReadString(item, "id", string.Empty),
                    title = ReadString(item, "title", string.Empty),
                    body = ReadString(item, "body", string.Empty),
                    createdAtMs = created,
                    updatedAtMs = ReadLong(item, "updatedAtMs", created, 0L, long.MaxValue),
                    deleted = ReadBool(item, "deleted", false),
                    pinned = ReadBool(item, "pinned", false)
                });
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

        private static Dictionary<string, object> SerializeCompanionSettings(CompanionSettingsDto s)
        {
            BodyProportionsDto b = s.bodyProportions ?? new BodyProportionsDto();
            return new Dictionary<string, object>
            {
                { "characterName", s.characterName },
                { "systemPrompt", s.systemPrompt },
                { "temperature", s.temperature },
                { "topK", s.topK },
                { "maxOutputTokens", s.maxOutputTokens },
                { "ttsEnabled", s.ttsEnabled },
                { "speechRate", s.speechRate },
                { "speechPitch", s.speechPitch },
                { "outlineEnabled", s.outlineEnabled },
                { "backgroundTheme", s.backgroundTheme },
                { "backdropPreset", NormalizeBackdropPreset(s.backdropPreset) },
                { "environmentPreset", NormalizeEnvironmentPreset(s.environmentPreset) },
                { "workPeriod", NormalizeWorkPeriod(s.workPeriod) },
                { "weatherPreset", NormalizeWeatherPreset(s.weatherPreset) },
                { "activeModelSource", s.activeModelSource },
                { "interactionLiveliness", InteractionLivelinessProfile.Normalize(s.interactionLiveliness) },
                { "avatarRenderStyle", AvatarStyleProfileHelper.NormalizeMode(s.avatarRenderStyle) },
                { "avatarSeatHeightOffset", s.avatarSeatHeightOffset },
                { "avatarEyeLevelOffset", s.avatarEyeLevelOffset },
                { "avatarTeacupGripOffset", s.avatarTeacupGripOffset },
                { "avatarChairForwardOffset", s.avatarChairForwardOffset },
                { "roomRealismBlend", s.roomRealismBlend },
                {
                    "bodyProportions", new Dictionary<string, object>
                    {
                        { "bustSize", b.bustSize },
                        { "waistSlim", b.waistSlim },
                        { "hipWidth", b.hipWidth },
                        { "thighFull", b.thighFull }
                    }
                },
                { "avatarCalibrations", SerializeAvatarCalibrations(s.avatarCalibrations) }
            };
        }

        private static List<object> SerializeAvatarCalibrations(List<AvatarCalibrationEntryDto> list)
        {
            var output = new List<object>();
            if (list == null) return output;
            int limit = Math.Min(list.Count, 64);
            for (int i = 0; i < limit; i++)
            {
                AvatarCalibrationEntryDto e = list[i];
                if (e == null || string.IsNullOrWhiteSpace(e.avatarKey)) continue;
                output.Add(new Dictionary<string, object>
                {
                    { "avatarKey", e.avatarKey },
                    { "seatHeightOffset", e.seatHeightOffset },
                    { "eyeLevelOffset", e.eyeLevelOffset },
                    { "teacupGripOffset", e.teacupGripOffset },
                    { "chairForwardOffset", e.chairForwardOffset }
                });
            }
            return output;
        }

        private static Dictionary<string, object> SerializeDesktopSettings(DesktopSettingsDto d)
        {
            return new Dictionary<string, object>
            {
                { "windowMode", d.windowMode },
                { "scale", d.scale },
                { "windowX", d.windowX },
                { "windowY", d.windowY },
                { "cornerAnchor", d.cornerAnchor },
                { "fullscreenDndEnabled", d.fullscreenDndEnabled },
                { "clickThroughLocked", d.clickThroughLocked },
                { "lmStudioUrl", d.lmStudioUrl },
                { "selectedModel", d.selectedModel },
                { "autoStartLmStudio", d.autoStartLmStudio },
                { "preferredLmStudioModel", d.preferredLmStudioModel },
                { "neuralTtsEnabled", d.neuralTtsEnabled },
                { "neuralTtsUrl", d.neuralTtsUrl },
                { "voiceLanguage", d.voiceLanguage },
                { "englishVoicePreset", d.englishVoicePreset },
                { "japaneseVoicePreset", d.japaneseVoicePreset },
                { "emotionProsodyEnabled", d.emotionProsodyEnabled },
                { "autoManageVoiceEngines", d.autoManageVoiceEngines },
                { "voiceVoxUrl", d.voiceVoxUrl },
                { "idleAutonomyEnabled", d.idleAutonomyEnabled },
                { "idleThoughtIntervalMinutes", d.idleThoughtIntervalMinutes },
                { "pomodoroWorkMinutes", d.pomodoroWorkMinutes },
                { "pomodoroShortBreakMinutes", d.pomodoroShortBreakMinutes },
                { "pomodoroLongBreakMinutes", d.pomodoroLongBreakMinutes },
                { "pomodoroCyclesBeforeLongBreak", d.pomodoroCyclesBeforeLongBreak },
                { "launchOnStartup", d.launchOnStartup },
                { "autoHideSpeechSeconds", d.autoHideSpeechSeconds },
                { "musicVolume", d.musicVolume },
                { "musicShuffle", d.musicShuffle },
                { "musicLoopMode", d.musicLoopMode },
                { "favoriteMusicTracks", new List<object>(d.favoriteMusicTracks ?? new List<string>()) },
                { "ambientRainVolume", d.ambientRainVolume },
                { "ambientSnowVolume", d.ambientSnowVolume },
                { "ambientChimesVolume", d.ambientChimesVolume },
                { "ambientNightVolume", d.ambientNightVolume },
                { "totalFocusMinutes", d.totalFocusMinutes },
                { "totalFocusSessions", d.totalFocusSessions },
                { "todayFocusMinutes", d.todayFocusMinutes },
                { "lastFocusDateIso", d.lastFocusDateIso },
                { "hudZenMode", d.hudZenMode },
                { "keepsakeSnowflakeUnlocked", d.keepsakeSnowflakeUnlocked },
                { "activeOutfitId", d.activeOutfitId },
                { "accessoryGlassesEnabled", d.accessoryGlassesEnabled },
                { "accessoryHeadphonesEnabled", d.accessoryHeadphonesEnabled },
                { "smartAutoAttireEnabled", d.smartAutoAttireEnabled },
                { "activeWardrobeSlotId", d.activeWardrobeSlotId },
                { "llmBackend", d.llmBackend },
                { "ollamaUrl", d.ollamaUrl },
                { "llamaCppUrl", d.llamaCppUrl },
                { "useDeepModelMode", d.useDeepModelMode },
                { "fastChatModel", d.fastChatModel },
                { "deepStudyModel", d.deepStudyModel },
                { "whisperUrl", d.whisperUrl },
                { "pushToTalkEnabled", d.pushToTalkEnabled },
                { "quietCompanionReactionsEnabled", d.quietCompanionReactionsEnabled },
                { "memoryDistillationEnabled", d.memoryDistillationEnabled },
                { "mcpCalendarIcsPath", d.mcpCalendarIcsPath ?? string.Empty },
                { "mcpGitRepoPath", d.mcpGitRepoPath ?? string.Empty },
                { "mcpStudyNotesDir", d.mcpStudyNotesDir ?? string.Empty },
                { "dailyBriefingEnabled", d.dailyBriefingEnabled },
                { "dailyBriefingMorningHour", d.dailyBriefingMorningHour },
                { "dailyBriefingEveningHour", d.dailyBriefingEveningHour },
                { "lastMorningBriefingDateIso", d.lastMorningBriefingDateIso ?? string.Empty },
                { "lastEveningBriefingDateIso", d.lastEveningBriefingDateIso ?? string.Empty },
                { "deskKeepsakeSlot", d.deskKeepsakeSlot ?? "CrystalSnowflake" },
                { "deskTeacupStyle", d.deskTeacupStyle ?? "PorcelainSnowflake" },
                { "deskWallArtPreset", d.deskWallArtPreset ?? "AcademyCrestArt" },
                { "deskWallArtCustomPath", d.deskWallArtCustomPath ?? string.Empty },
                { "dailyFocusHistory", SerializeDailyFocusHistory(d.dailyFocusHistory) },
                { "fullDuplexMicDevice", d.fullDuplexMicDevice ?? string.Empty },
                { "fullDuplexBargeInMultiplier", d.fullDuplexBargeInMultiplier },
                { "fullDuplexBackChannelEnabled", d.fullDuplexBackChannelEnabled },
                { "vramProfileMode", d.vramProfileMode ?? "Auto" },
                { "vramPromptPrefixCacheEnabled", d.vramPromptPrefixCacheEnabled },
                { "longevityModeEnabled", d.longevityModeEnabled },
                { "longevityPowerTier", d.longevityPowerTier ?? "Balanced" },
                { "coldHibernateOnFullscreenGame", d.coldHibernateOnFullscreenGame },
                { "coldHibernateIdleMinutes", d.coldHibernateIdleMinutes },
                { "survivalKvQuantMode", d.survivalKvQuantMode ?? "Auto" },
                { "dynamicRenderScaleEnabled", d.dynamicRenderScaleEnabled },
                { "springBoneThrottleEnabled", d.springBoneThrottleEnabled },
                { "storageWriteCoalesceMs", d.storageWriteCoalesceMs }
            };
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

        private static List<object> SerializeDailyFocusHistory(IReadOnlyList<DailyFocusBucketDto> history)
        {
            var list = new List<object>(history != null ? history.Count : 0);
            if (history == null) return list;
            for (int i = 0; i < history.Count; i++)
            {
                DailyFocusBucketDto b = history[i];
                if (b == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "dateIso", b.dateIso },
                    { "focusMinutes", b.focusMinutes },
                    { "sessions", b.sessions }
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

        private static List<object> SerializeStoryArcProgress(IReadOnlyList<StoryArcProgressDto> arcs)
        {
            var list = new List<object>(arcs != null ? arcs.Count : 0);
            if (arcs == null) return list;
            for (int i = 0; i < arcs.Count; i++)
            {
                StoryArcProgressDto a = arcs[i];
                if (a == null || string.IsNullOrWhiteSpace(a.arcId)) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "arcId", a.arcId },
                    { "currentChapterIndex", a.currentChapterIndex },
                    { "completedChapterIds", new List<object>(a.completedChapterIds ?? new List<string>()) },
                    { "lastChapterDateIso", a.lastChapterDateIso ?? string.Empty },
                    { "unlockedFlags", new List<object>(a.unlockedFlags ?? new List<string>()) }
                });
            }
            return list;
        }

        private static List<object> SerializeTodos(IReadOnlyList<TodoItemDto> todos)
        {
            var list = new List<object>(todos.Count);
            for (int i = 0; i < todos.Count; i++)
            {
                TodoItemDto t = todos[i];
                list.Add(new Dictionary<string, object>
                {
                    { "id", t.id },
                    { "title", t.title },
                    { "completed", t.completed },
                    { "createdAtMs", t.createdAtMs }
                });
            }
            return list;
        }

        public static CharacterRosterStoreDto SanitizeCharacterRosterStore(CharacterRosterStoreDto input)
        {
            CharacterRosterStoreDto src = input ?? new CharacterRosterStoreDto();
            var safe = new CharacterRosterStoreDto
            {
                version = Math.Max(1, src.version),
                activeCharacterId = CleanString(src.activeCharacterId, "miyuki_primary", MaxShortStringLength, allowNewlines: false),
                characters = new List<CharacterRosterEntryDto>(),
                groupConfig = SanitizeGroupDanceConfig(src.groupConfig),
                recentGroupTurns = new List<GroupChatTurnDto>()
            };

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (src.characters != null)
            {
                for (int i = 0; i < src.characters.Count && safe.characters.Count < MaxRosterCharacters; i++)
                {
                    CharacterRosterEntryDto raw = src.characters[i];
                    if (raw == null) continue;
                    string id = CleanString(raw.characterId, string.Empty, MaxShortStringLength, allowNewlines: false);
                    if (string.IsNullOrEmpty(id) || !seenIds.Add(id)) continue;

                    string cleanVrmPath = CleanPathString(raw.vrmPath);

                    string style = CleanString(raw.renderStyleMode, "Auto", MaxShortStringLength, allowNewlines: false);
                    if (!string.Equals(style, "AnimeToon", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(style, "SemiRealisticPBR", StringComparison.OrdinalIgnoreCase))
                    {
                        style = "Auto";
                    }
                    else if (string.Equals(style, "AnimeToon", StringComparison.OrdinalIgnoreCase)) style = "AnimeToon";
                    else style = "SemiRealisticPBR";

                    string color = CleanString(raw.accentColorHex, "#60A5FA", 16, allowNewlines: false);
                    if (!color.StartsWith("#", StringComparison.Ordinal) || (color.Length != 7 && color.Length != 9)) color = "#60A5FA";

                    safe.characters.Add(new CharacterRosterEntryDto
                    {
                        characterId = id,
                        displayName = CleanString(raw.displayName, id, MaxTitleLength, allowNewlines: false),
                        personaPrompt = CleanString(raw.personaPrompt, string.Empty, MaxLongTextLength, allowNewlines: true),
                        vrmPath = cleanVrmPath,
                        renderStyleMode = style,
                        voiceLanguage = CleanString(raw.voiceLanguage, "en", 16, allowNewlines: false),
                        voicePresetId = CleanString(raw.voicePresetId, "miyuki_graceful", MaxShortStringLength, allowNewlines: false),
                        accentColorHex = color,
                        outfitId = CleanString(raw.outfitId, "HonorUniform", MaxShortStringLength, allowNewlines: false),
                        heightScale = SanitizeFloat(raw.heightScale, 1.0f, 0.65f, 1.45f),
                        isDefault = raw.isDefault,
                        updatedAtMs = Math.Max(0L, raw.updatedAtMs)
                    });
                }
            }

            if (src.recentGroupTurns != null)
            {
                int start = Math.Max(0, src.recentGroupTurns.Count - MaxRecentGroupTurns);
                for (int i = start; i < src.recentGroupTurns.Count; i++)
                {
                    GroupChatTurnDto t = src.recentGroupTurns[i];
                    if (t == null) continue;
                    string text = CleanString(t.text, string.Empty, MaxLongTextLength, allowNewlines: true);
                    if (string.IsNullOrEmpty(text)) continue;
                    safe.recentGroupTurns.Add(new GroupChatTurnDto
                    {
                        turnId = CleanString(t.turnId, Guid.NewGuid().ToString("N"), MaxShortStringLength, allowNewlines: false),
                        speakerId = CleanString(t.speakerId, "miyuki_primary", MaxShortStringLength, allowNewlines: false),
                        speakerName = CleanString(t.speakerName, "Shiba Miyuki", MaxTitleLength, allowNewlines: false),
                        accentColorHex = CleanString(t.accentColorHex, "#60A5FA", 16, allowNewlines: false),
                        text = text,
                        emotion = CleanString(t.emotion, "neutral", MaxShortStringLength, allowNewlines: false),
                        gesture = CleanString(t.gesture, "Idle", MaxShortStringLength, allowNewlines: false),
                        voicePresetId = CleanString(t.voicePresetId, string.Empty, MaxShortStringLength, allowNewlines: false),
                        isBanterReply = t.isBanterReply,
                        timestampMs = Math.Max(0L, t.timestampMs)
                    });
                }
            }

            return safe;
        }

        private static GroupDanceConfigDto SanitizeGroupDanceConfig(GroupDanceConfigDto input)
        {
            GroupDanceConfigDto src = input ?? new GroupDanceConfigDto();
            var ids = new List<string>(MaxGroupSquadMembers);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (src.rosterMemberIds != null)
            {
                for (int i = 0; i < src.rosterMemberIds.Count && ids.Count < MaxGroupSquadMembers; i++)
                {
                    string id = CleanString(src.rosterMemberIds[i], string.Empty, MaxShortStringLength, allowNewlines: false);
                    if (!string.IsNullOrEmpty(id) && seen.Add(id)) ids.Add(id);
                }
            }

            return new GroupDanceConfigDto
            {
                squadCount = Math.Clamp(src.squadCount, 2, MaxGroupSquadMembers),
                formation = NormalizeWhitelist(src.formation, "Duo", "Duo", "Triangle", "VShape", "Diamond", "Line5"),
                syncPattern = NormalizeWhitelist(src.syncPattern, "Unison", "Unison", "Mirror", "CanonWave"),
                canonBeatLag = SanitizeFloat(src.canonBeatLag, 0.5f, 0f, 2.0f),
                cameraMode = NormalizeWhitelist(src.cameraMode, "WideFormation", "WideFormation", "AutoSoloistCuts"),
                stageMode = NormalizeWhitelist(src.stageMode, "CrystalHoloStage", "CrystalHoloStage", "CozyRoomOpenFloor", "NightBalcony", "GaussianSplatRoom"),
                groupBanterEnabled = src.groupBanterEnabled,
                rosterMemberIds = ids
            };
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

        private static Dictionary<string, object> SerializeCharacterRosterStore(CharacterRosterStoreDto s)
        {
            var chars = new List<object>(s.characters?.Count ?? 0);
            if (s.characters != null)
            {
                for (int i = 0; i < s.characters.Count; i++)
                {
                    CharacterRosterEntryDto c = s.characters[i];
                    if (c == null) continue;
                    chars.Add(new Dictionary<string, object>
                    {
                        { "characterId", c.characterId }, { "displayName", c.displayName },
                        { "personaPrompt", c.personaPrompt }, { "vrmPath", c.vrmPath },
                        { "renderStyleMode", c.renderStyleMode }, { "voiceLanguage", c.voiceLanguage },
                        { "voicePresetId", c.voicePresetId }, { "accentColorHex", c.accentColorHex },
                        { "outfitId", c.outfitId }, { "heightScale", c.heightScale },
                        { "isDefault", c.isDefault }, { "updatedAtMs", c.updatedAtMs }
                    });
                }
            }
            GroupDanceConfigDto cfg = s.groupConfig ?? new GroupDanceConfigDto();
            var turns = new List<object>(s.recentGroupTurns?.Count ?? 0);
            if (s.recentGroupTurns != null)
            {
                for (int i = 0; i < s.recentGroupTurns.Count; i++)
                {
                    GroupChatTurnDto t = s.recentGroupTurns[i];
                    if (t == null) continue;
                    turns.Add(new Dictionary<string, object>
                    {
                        { "turnId", t.turnId }, { "speakerId", t.speakerId }, { "speakerName", t.speakerName },
                        { "accentColorHex", t.accentColorHex }, { "text", t.text }, { "emotion", t.emotion },
                        { "gesture", t.gesture }, { "voicePresetId", t.voicePresetId },
                        { "isBanterReply", t.isBanterReply }, { "timestampMs", t.timestampMs }
                    });
                }
            }
            return new Dictionary<string, object>
            {
                { "version", s.version },
                { "activeCharacterId", s.activeCharacterId },
                { "characters", chars },
                { "groupConfig", new Dictionary<string, object>
                    {
                        { "squadCount", cfg.squadCount }, { "formation", cfg.formation },
                        { "syncPattern", cfg.syncPattern }, { "canonBeatLag", cfg.canonBeatLag },
                        { "cameraMode", cfg.cameraMode }, { "stageMode", cfg.stageMode },
                        { "groupBanterEnabled", cfg.groupBanterEnabled },
                        { "rosterMemberIds", new List<object>(cfg.rosterMemberIds ?? new List<string>()) }
                    }
                },
                { "recentGroupTurns", turns }
            };
        }

        private static CharacterRosterStoreDto ParseCharacterRosterStore(Dictionary<string, object> obj)
        {
            if (obj == null) return null;
            var store = new CharacterRosterStoreDto
            {
                version = ReadInt(obj, "version", 1, 1, 100),
                activeCharacterId = ReadString(obj, "activeCharacterId", "miyuki_primary")
            };
            List<object> charArr = GetArray(obj, "characters");
            if (charArr != null)
            {
                for (int i = 0; i < charArr.Count; i++)
                {
                    if (charArr[i] is not Dictionary<string, object> item) continue;
                    store.characters.Add(new CharacterRosterEntryDto
                    {
                        characterId = ReadString(item, "characterId", string.Empty),
                        displayName = ReadString(item, "displayName", string.Empty),
                        personaPrompt = ReadString(item, "personaPrompt", string.Empty),
                        vrmPath = ReadString(item, "vrmPath", string.Empty),
                        renderStyleMode = ReadString(item, "renderStyleMode", "Auto"),
                        voiceLanguage = ReadString(item, "voiceLanguage", "en"),
                        voicePresetId = ReadString(item, "voicePresetId", "miyuki_graceful"),
                        accentColorHex = ReadString(item, "accentColorHex", "#60A5FA"),
                        outfitId = ReadString(item, "outfitId", "HonorUniform"),
                        heightScale = ReadFloat(item, "heightScale", 1.0f),
                        isDefault = ReadBool(item, "isDefault", false),
                        updatedAtMs = ReadLong(item, "updatedAtMs", 0L, 0L, long.MaxValue)
                    });
                }
            }
            Dictionary<string, object> cfgObj = GetObject(obj, "groupConfig");
            if (cfgObj != null)
            {
                store.groupConfig = new GroupDanceConfigDto
                {
                    squadCount = ReadInt(cfgObj, "squadCount", 2, 2, MaxGroupSquadMembers),
                    formation = ReadString(cfgObj, "formation", "Duo"),
                    syncPattern = ReadString(cfgObj, "syncPattern", "Unison"),
                    canonBeatLag = ReadFloat(cfgObj, "canonBeatLag", 0.5f),
                    cameraMode = ReadString(cfgObj, "cameraMode", "WideFormation"),
                    stageMode = ReadString(cfgObj, "stageMode", "CrystalHoloStage"),
                    groupBanterEnabled = ReadBool(cfgObj, "groupBanterEnabled", true),
                    rosterMemberIds = ParseStringList(GetArray(cfgObj, "rosterMemberIds"))
                };
            }
            List<object> turnsArr = GetArray(obj, "recentGroupTurns");
            if (turnsArr != null)
            {
                for (int i = 0; i < turnsArr.Count; i++)
                {
                    if (turnsArr[i] is not Dictionary<string, object> item) continue;
                    store.recentGroupTurns.Add(new GroupChatTurnDto
                    {
                        turnId = ReadString(item, "turnId", string.Empty),
                        speakerId = ReadString(item, "speakerId", string.Empty),
                        speakerName = ReadString(item, "speakerName", string.Empty),
                        accentColorHex = ReadString(item, "accentColorHex", "#60A5FA"),
                        text = ReadString(item, "text", string.Empty),
                        emotion = ReadString(item, "emotion", "neutral"),
                        gesture = ReadString(item, "gesture", "Idle"),
                        voicePresetId = ReadString(item, "voicePresetId", string.Empty),
                        isBanterReply = ReadBool(item, "isBanterReply", false),
                        timestampMs = ReadLong(item, "timestampMs", 0L, 0L, long.MaxValue)
                    });
                }
            }
            return store;
        }

        private static List<object> SerializeReminders(IReadOnlyList<CompanionReminderDto> reminders)
        {
            var list = new List<object>(reminders != null ? reminders.Count : 0);
            if (reminders == null) return list;
            for (int i = 0; i < reminders.Count; i++)
            {
                CompanionReminderDto r = reminders[i];
                if (r == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "id", r.id },
                    { "title", r.title },
                    { "dueAtMs", r.dueAtMs },
                    { "repeatIntervalMinutes", r.repeatIntervalMinutes },
                    { "enabled", r.enabled },
                    { "updatedAtMs", r.updatedAtMs },
                    { "deleted", r.deleted }
                });
            }
            return list;
        }

        private static List<object> SerializeQuickNotes(IReadOnlyList<QuickNoteDto> notes)
        {
            var list = new List<object>(notes != null ? notes.Count : 0);
            if (notes == null) return list;
            for (int i = 0; i < notes.Count; i++)
            {
                QuickNoteDto n = notes[i];
                if (n == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "id", n.id },
                    { "title", n.title },
                    { "body", n.body },
                    { "createdAtMs", n.createdAtMs },
                    { "updatedAtMs", n.updatedAtMs },
                    { "deleted", n.deleted },
                    { "pinned", n.pinned }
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

        public static List<PhotoDiaryEntrySummaryDto> ParsePhotoDiaryEntries(List<object> arr)
        {
            var list = new List<PhotoDiaryEntrySummaryDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new PhotoDiaryEntrySummaryDto
                {
                    entryId = ReadString(item, "entryId", string.Empty),
                    title = ReadString(item, "title", string.Empty),
                    caption = ReadString(item, "caption", string.Empty),
                    mood = ReadString(item, "mood", "neutral"),
                    stagePreset = ReadString(item, "stagePreset", "Cozy Study Desk"),
                    weather = ReadString(item, "weather", "Clear"),
                    characterNames = ReadString(item, "characterNames", "Shiba Miyuki"),
                    contentHash = ReadString(item, "contentHash", string.Empty),
                    capturedAtMs = ReadLong(item, "capturedAtMs", 0L, 0L, long.MaxValue),
                    sourceDevice = ReadString(item, "sourceDevice", "Desktop")
                });
            }
            return list;
        }

        public static List<PhotoDiaryEntrySummaryDto> SanitizePhotoDiaryEntries(IEnumerable<PhotoDiaryEntrySummaryDto> input)
        {
            var result = new List<PhotoDiaryEntrySummaryDto>();
            if (input == null) return result;

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PhotoDiaryEntrySummaryDto item in input)
            {
                if (item == null) continue;

                string entryId = CleanString(item.entryId, string.Empty, 64, allowNewlines: false);
                if (entryId.Length == 0 || !ValidPhotoEntryIdRegex.IsMatch(entryId) || !seenIds.Add(entryId))
                {
                    continue;
                }

                result.Add(new PhotoDiaryEntrySummaryDto
                {
                    entryId = entryId,
                    title = CleanString(item.title, "Photo Moment", 120, allowNewlines: false),
                    caption = CleanString(item.caption, string.Empty, 400, allowNewlines: true),
                    mood = CleanString(item.mood, "neutral", 32, allowNewlines: false),
                    stagePreset = CleanString(item.stagePreset, "Cozy Study Desk", 64, allowNewlines: false),
                    weather = CleanString(item.weather, "Clear", 32, allowNewlines: false),
                    characterNames = CleanString(item.characterNames, "Shiba Miyuki", 200, allowNewlines: false),
                    contentHash = CleanString(item.contentHash, string.Empty, 128, allowNewlines: false),
                    capturedAtMs = Math.Max(0L, item.capturedAtMs),
                    sourceDevice = CleanString(item.sourceDevice, "Desktop", 64, allowNewlines: false)
                });
            }

            result.Sort((a, b) =>
            {
                int tsCmp = b.capturedAtMs.CompareTo(a.capturedAtMs);
                return tsCmp != 0 ? tsCmp : string.Compare(a.entryId, b.entryId, StringComparison.OrdinalIgnoreCase);
            });
            if (result.Count > MaxPhotoDiaryEntries)
            {
                result.RemoveRange(MaxPhotoDiaryEntries, result.Count - MaxPhotoDiaryEntries);
            }
            return result;
        }

        public static List<object> SerializePhotoDiaryEntries(IReadOnlyList<PhotoDiaryEntrySummaryDto> entries)
        {
            var list = new List<object>(entries != null ? entries.Count : 0);
            if (entries == null) return list;
            for (int i = 0; i < entries.Count; i++)
            {
                PhotoDiaryEntrySummaryDto p = entries[i];
                if (p == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "entryId", p.entryId },
                    { "title", p.title },
                    { "caption", p.caption },
                    { "mood", p.mood },
                    { "stagePreset", p.stagePreset },
                    { "weather", p.weather },
                    { "characterNames", p.characterNames },
                    { "contentHash", p.contentHash },
                    { "capturedAtMs", p.capturedAtMs },
                    { "sourceDevice", p.sourceDevice }
                });
            }
            return list;
        }

        public static List<ModPackSummaryDto> ParseModPacks(List<object> arr)
        {
            var list = new List<ModPackSummaryDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new ModPackSummaryDto
                {
                    packId = ReadString(item, "packId", string.Empty),
                    name = ReadString(item, "name", string.Empty),
                    author = ReadString(item, "author", string.Empty),
                    version = ReadString(item, "version", string.Empty),
                    kind = ReadString(item, "kind", "Bundle"),
                    voicePresetId = ReadString(item, "voicePresetId", string.Empty),
                    entryCount = ReadInt(item, "entryCount", 0, 0, CreatorModPackService.MaxEntries),
                    contentHash = ReadString(item, "contentHash", string.Empty),
                    installedAtMs = ReadLong(item, "installedAtMs", 0L, 0L, long.MaxValue)
                });
            }
            return list;
        }

        public static List<ModPackSummaryDto> SanitizeModPacks(IEnumerable<ModPackSummaryDto> input)
        {
            var result = new List<ModPackSummaryDto>();
            if (input == null) return result;

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModPackSummaryDto item in input)
            {
                if (item == null) continue;

                string packId = CleanString(item.packId, string.Empty, 64, allowNewlines: false);
                if (packId.Length == 0 || !ValidModPackIdRegex.IsMatch(packId) || !seenIds.Add(packId))
                {
                    continue;
                }

                string rawVoiceId = CleanString(item.voicePresetId, string.Empty, 64, allowNewlines: false);
                string cleanVoiceId = rawVoiceId.Length > 0 && ValidModPackIdRegex.IsMatch(rawVoiceId)
                    ? rawVoiceId
                    : string.Empty;

                result.Add(new ModPackSummaryDto
                {
                    packId = packId,
                    name = CleanString(item.name, packId, 120, allowNewlines: false),
                    author = CleanString(item.author, "Community Creator", 80, allowNewlines: false),
                    version = CleanString(item.version, "1.0.0", 32, allowNewlines: false),
                    kind = ModPackKindHelper.Normalize(item.kind),
                    voicePresetId = cleanVoiceId,
                    entryCount = Math.Clamp(item.entryCount, 0, CreatorModPackService.MaxEntries),
                    contentHash = CleanString(item.contentHash, string.Empty, 128, allowNewlines: false),
                    installedAtMs = Math.Max(0L, item.installedAtMs)
                });
            }

            result.Sort((a, b) =>
            {
                int tsCmp = b.installedAtMs.CompareTo(a.installedAtMs);
                return tsCmp != 0 ? tsCmp : string.Compare(a.packId, b.packId, StringComparison.OrdinalIgnoreCase);
            });
            if (result.Count > MaxCreatorModPacks)
            {
                result.RemoveRange(MaxCreatorModPacks, result.Count - MaxCreatorModPacks);
            }
            return result;
        }

        public static List<object> SerializeModPacks(IReadOnlyList<ModPackSummaryDto> packs)
        {
            var list = new List<object>(packs != null ? packs.Count : 0);
            if (packs == null) return list;
            for (int i = 0; i < packs.Count; i++)
            {
                ModPackSummaryDto p = packs[i];
                if (p == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "packId", p.packId },
                    { "name", p.name },
                    { "author", p.author },
                    { "version", p.version },
                    { "kind", p.kind },
                    { "voicePresetId", p.voicePresetId },
                    { "entryCount", p.entryCount },
                    { "contentHash", p.contentHash },
                    { "installedAtMs", p.installedAtMs }
                });
            }
            return list;
        }

        public static CompanionBondStateDto ParseCompanionBondState(Dictionary<string, object> obj)
        {
            if (obj == null)
            {
                return CompanionBondStateDto.CreateDefault();
            }

            return SanitizeCompanionBondState(new CompanionBondStateDto
            {
                mood = ReadString(obj, "mood", "Cozy"),
                moodScore01 = ReadFloat(obj, "moodScore01", CircadianRoutineSchedule.DefaultMoodScore01),
                energy01 = ReadFloat(obj, "energy01", CircadianRoutineSchedule.DefaultEnergy01),
                trustXp = ReadInt(obj, "trustXp", 0, 0, 10_000_000),
                bondLevel = ReadInt(obj, "bondLevel", CircadianRoutineSchedule.MinBondLevel, CircadianRoutineSchedule.MinBondLevel, CircadianRoutineSchedule.MaxBondLevel),
                dailyStreakDays = ReadInt(obj, "dailyStreakDays", 0, 0, 36500),
                lastInteractionUtcMs = ReadLong(obj, "lastInteractionUtcMs", 0L, 0L, long.MaxValue),
                stateUpdatedUtcMs = ReadLong(obj, "stateUpdatedUtcMs", 0L, 0L, long.MaxValue),
                unlockedRewardIds = ParseStringList(GetArray(obj, "unlockedRewardIds")),
                routineOverride = ReadString(obj, "routineOverride", "Auto")
            });
        }

        public static CompanionBondStateDto SanitizeCompanionBondState(CompanionBondStateDto input)
        {
            CompanionBondStateDto src = input ?? CompanionBondStateDto.CreateDefault();
            int safeXp = Math.Clamp(src.trustXp, 0, 10_000_000);
            int computedLevel = CircadianRoutineSchedule.LevelFromXp(safeXp);
            int safeLevel = Math.Clamp(Math.Max(src.bondLevel, computedLevel), CircadianRoutineSchedule.MinBondLevel, CircadianRoutineSchedule.MaxBondLevel);

            var rewardSet = new HashSet<string>(StringComparer.Ordinal);
            var cleanRewards = new List<string>();
            if (src.unlockedRewardIds != null)
            {
                int limit = Math.Min(src.unlockedRewardIds.Count, 64);
                for (int i = 0; i < limit; i++)
                {
                    string cleanId = CleanString(src.unlockedRewardIds[i], string.Empty, 64, allowNewlines: false);
                    if (cleanId.Length > 0 && rewardSet.Add(cleanId))
                    {
                        cleanRewards.Add(cleanId);
                    }
                }
            }
            cleanRewards.Sort(StringComparer.Ordinal);

            return new CompanionBondStateDto
            {
                mood = CircadianRoutineSchedule.NormalizeMoodString(src.mood),
                moodScore01 = SanitizeFloat(src.moodScore01, CircadianRoutineSchedule.DefaultMoodScore01, 0f, 1f),
                energy01 = SanitizeFloat(src.energy01, CircadianRoutineSchedule.DefaultEnergy01, 0f, 1f),
                trustXp = safeXp,
                bondLevel = safeLevel,
                dailyStreakDays = Math.Clamp(src.dailyStreakDays, 0, 36500),
                lastInteractionUtcMs = Math.Max(0L, src.lastInteractionUtcMs),
                stateUpdatedUtcMs = Math.Max(0L, src.stateUpdatedUtcMs),
                unlockedRewardIds = cleanRewards,
                routineOverride = CircadianRoutineSchedule.NormalizeRoutineOverrideString(src.routineOverride)
            };
        }

        public static Dictionary<string, object> SerializeCompanionBondState(CompanionBondStateDto input)
        {
            CompanionBondStateDto safe = SanitizeCompanionBondState(input);
            var rewards = new List<object>(safe.unlockedRewardIds.Count);
            for (int i = 0; i < safe.unlockedRewardIds.Count; i++)
            {
                rewards.Add(safe.unlockedRewardIds[i]);
            }

            return new Dictionary<string, object>
            {
                { "mood", safe.mood },
                { "moodScore01", Math.Round(safe.moodScore01, 4, MidpointRounding.AwayFromZero) },
                { "energy01", Math.Round(safe.energy01, 4, MidpointRounding.AwayFromZero) },
                { "trustXp", safe.trustXp },
                { "bondLevel", safe.bondLevel },
                { "dailyStreakDays", safe.dailyStreakDays },
                { "lastInteractionUtcMs", safe.lastInteractionUtcMs },
                { "stateUpdatedUtcMs", safe.stateUpdatedUtcMs },
                { "unlockedRewardIds", rewards },
                { "routineOverride", safe.routineOverride }
            };
        }

        public static PhotoWallStateDto ParsePhotoWallState(Dictionary<string, object> obj)
        {
            if (obj == null)
            {
                return null;
            }

            return SanitizePhotoWallState(new PhotoWallStateDto
            {
                framedPhotoEntryId = ReadString(obj, "framedPhotoEntryId", string.Empty),
                framedMemoryBlockId = ReadString(obj, "framedMemoryBlockId", string.Empty),
                framedMemoryQuote = ReadString(obj, "framedMemoryQuote", string.Empty),
                activeKeepsakeSlot = ReadString(obj, "activeKeepsakeSlot", "CrystalSnowflake"),
                activeTeacupStyle = ReadString(obj, "activeTeacupStyle", "PorcelainSnowflake"),
                unlockedKeepsakeIds = ParseStringList(GetArray(obj, "unlockedKeepsakeIds")),
                unlockedTeacupIds = ParseStringList(GetArray(obj, "unlockedTeacupIds")),
                seenMilestoneMemoryIds = ParseStringList(GetArray(obj, "seenMilestoneMemoryIds")),
                pendingOfferMemoryId = ReadString(obj, "pendingOfferMemoryId", string.Empty),
                recollectionCount = ReadInt(obj, "recollectionCount", 0, 0, 1_000_000),
                updatedAtUtcMs = ReadLong(obj, "updatedAtUtcMs", 0L, 0L, long.MaxValue)
            });
        }

        public static PhotoWallStateDto SanitizePhotoWallState(PhotoWallStateDto input)
        {
            PhotoWallStateDto src = input ?? PhotoWallStateDto.CreateDefault();
            string framedEntry = CleanPhotoEntryId(src.framedPhotoEntryId);
            string framedMemId = CleanString(src.framedMemoryBlockId, string.Empty, MaxShortStringLength, allowNewlines: false);
            string framedQuote = CleanString(src.framedMemoryQuote, string.Empty, 240, allowNewlines: false);
            string activeKeepsake = DeskSlotHelper.ToKeepsakeId(DeskSlotHelper.ParseKeepsake(src.activeKeepsakeSlot));
            string activeTeacup = DeskSlotHelper.ToTeacupStyleId(DeskSlotHelper.ParseTeacupStyle(src.activeTeacupStyle));

            var keepsakeSet = new HashSet<string>(DeskSlotHelper.DefaultUnlockedKeepsakeIds, StringComparer.Ordinal);
            if (src.unlockedKeepsakeIds != null)
            {
                for (int i = 0; i < src.unlockedKeepsakeIds.Count; i++)
                {
                    if (string.IsNullOrWhiteSpace(src.unlockedKeepsakeIds[i])) continue;
                    keepsakeSet.Add(DeskSlotHelper.ToKeepsakeId(DeskSlotHelper.ParseKeepsake(src.unlockedKeepsakeIds[i])));
                }
            }
            keepsakeSet.Add(activeKeepsake);
            var cleanKeepsakes = new List<string>(keepsakeSet);
            cleanKeepsakes.Sort(StringComparer.Ordinal);
            if (cleanKeepsakes.Count > 16) cleanKeepsakes.RemoveRange(16, cleanKeepsakes.Count - 16);

            var teacupSet = new HashSet<string>(DeskSlotHelper.DefaultUnlockedTeacupIds, StringComparer.Ordinal);
            if (src.unlockedTeacupIds != null)
            {
                for (int i = 0; i < src.unlockedTeacupIds.Count; i++)
                {
                    if (string.IsNullOrWhiteSpace(src.unlockedTeacupIds[i])) continue;
                    teacupSet.Add(DeskSlotHelper.ToTeacupStyleId(DeskSlotHelper.ParseTeacupStyle(src.unlockedTeacupIds[i])));
                }
            }
            teacupSet.Add(activeTeacup);
            var cleanTeacups = new List<string>(teacupSet);
            cleanTeacups.Sort(StringComparer.Ordinal);
            if (cleanTeacups.Count > 16) cleanTeacups.RemoveRange(16, cleanTeacups.Count - 16);

            var seenSet = new HashSet<string>(StringComparer.Ordinal);
            if (src.seenMilestoneMemoryIds != null)
            {
                for (int i = 0; i < src.seenMilestoneMemoryIds.Count; i++)
                {
                    string cleanId = CleanString(src.seenMilestoneMemoryIds[i], string.Empty, MaxShortStringLength, allowNewlines: false);
                    if (cleanId.Length > 0) seenSet.Add(cleanId);
                }
            }
            var cleanSeen = new List<string>(seenSet);
            cleanSeen.Sort(StringComparer.Ordinal);
            if (cleanSeen.Count > 64) cleanSeen.RemoveRange(64, cleanSeen.Count - 64);

            return new PhotoWallStateDto
            {
                framedPhotoEntryId = framedEntry,
                framedMemoryBlockId = framedMemId,
                framedMemoryQuote = framedQuote,
                activeKeepsakeSlot = activeKeepsake,
                activeTeacupStyle = activeTeacup,
                unlockedKeepsakeIds = cleanKeepsakes,
                unlockedTeacupIds = cleanTeacups,
                seenMilestoneMemoryIds = cleanSeen,
                pendingOfferMemoryId = CleanString(src.pendingOfferMemoryId, string.Empty, MaxShortStringLength, allowNewlines: false),
                recollectionCount = Math.Clamp(src.recollectionCount, 0, 1_000_000),
                updatedAtUtcMs = Math.Max(0L, src.updatedAtUtcMs)
            };
        }

        public static Dictionary<string, object> SerializePhotoWallState(PhotoWallStateDto input)
        {
            PhotoWallStateDto safe = SanitizePhotoWallState(input);
            var keepsakes = new List<object>(safe.unlockedKeepsakeIds.Count);
            for (int i = 0; i < safe.unlockedKeepsakeIds.Count; i++) keepsakes.Add(safe.unlockedKeepsakeIds[i]);
            var teacups = new List<object>(safe.unlockedTeacupIds.Count);
            for (int i = 0; i < safe.unlockedTeacupIds.Count; i++) teacups.Add(safe.unlockedTeacupIds[i]);
            var seen = new List<object>(safe.seenMilestoneMemoryIds.Count);
            for (int i = 0; i < safe.seenMilestoneMemoryIds.Count; i++) seen.Add(safe.seenMilestoneMemoryIds[i]);

            return new Dictionary<string, object>
            {
                { "framedPhotoEntryId", safe.framedPhotoEntryId },
                { "framedMemoryBlockId", safe.framedMemoryBlockId },
                { "framedMemoryQuote", safe.framedMemoryQuote },
                { "activeKeepsakeSlot", safe.activeKeepsakeSlot },
                { "activeTeacupStyle", safe.activeTeacupStyle },
                { "unlockedKeepsakeIds", keepsakes },
                { "unlockedTeacupIds", teacups },
                { "seenMilestoneMemoryIds", seen },
                { "pendingOfferMemoryId", safe.pendingOfferMemoryId },
                { "recollectionCount", safe.recollectionCount },
                { "updatedAtUtcMs", safe.updatedAtUtcMs }
            };
        }

        private static string CleanPhotoEntryId(string raw)
        {
            string s = CleanString(raw, string.Empty, MaxShortStringLength, allowNewlines: false);
            if (s.Length == 0) return string.Empty;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                bool ok = (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-';
                if (!ok) return string.Empty;
            }
            return s;
        }

        public static WardrobeStudioStateDto ParseWardrobeStudioState(Dictionary<string, object> obj)
        {
            if (obj == null) return null;
            return SanitizeWardrobeStudioState(new WardrobeStudioStateDto
            {
                fabricPresetId = ReadString(obj, "fabricPresetId", "HonorAcademy"),
                weaveMode = ReadString(obj, "weaveMode", "Smooth"),
                primaryTintHex = ReadString(obj, "primaryTintHex", "#FFFFFF"),
                accentTintHex = ReadString(obj, "accentTintHex", "#FFFFFF"),
                roughness01 = ReadFloat(obj, "roughness01", 0.72f),
                sheen01 = ReadFloat(obj, "sheen01", 0.0f),
                metallicTrim01 = ReadFloat(obj, "metallicTrim01", 0.0f),
                eyewearId = ReadString(obj, "eyewearId", "None"),
                headwearId = ReadString(obj, "headwearId", "None"),
                neckwearId = ReadString(obj, "neckwearId", "None"),
                shouldersId = ReadString(obj, "shouldersId", "None"),
                deskChairCollidersEnabled = ReadBool(obj, "deskChairCollidersEnabled", true),
                updatedAtUtcMs = ReadLong(obj, "updatedAtUtcMs", 0L, 0L, long.MaxValue)
            });
        }

        public static WardrobeStudioStateDto SanitizeWardrobeStudioState(WardrobeStudioStateDto input)
        {
            WardrobeStudioStateDto src = input ?? WardrobeStudioStateDto.CreateDefault();
            return new WardrobeStudioStateDto
            {
                fabricPresetId = WardrobeStudioCatalog.ToPresetIdString(WardrobeStudioCatalog.ParsePresetId(src.fabricPresetId)),
                weaveMode = WardrobeStudioCatalog.ToWeaveModeString(WardrobeStudioCatalog.ParseWeaveMode(src.weaveMode)),
                primaryTintHex = WardrobeStudioCatalog.NormalizeHexColor(src.primaryTintHex, "#FFFFFF"),
                accentTintHex = WardrobeStudioCatalog.NormalizeHexColor(src.accentTintHex, "#FFFFFF"),
                roughness01 = SanitizeFloat(src.roughness01, 0.72f, 0f, 1f),
                sheen01 = SanitizeFloat(src.sheen01, 0.0f, 0f, 1f),
                metallicTrim01 = SanitizeFloat(src.metallicTrim01, 0.0f, 0f, 1f),
                eyewearId = WardrobeStudioCatalog.ToAccessoryIdString(WardrobeStudioCatalog.NormalizeAccessoryForSlot(WardrobeLayerSlot.Eyewear, src.eyewearId)),
                headwearId = WardrobeStudioCatalog.ToAccessoryIdString(WardrobeStudioCatalog.NormalizeAccessoryForSlot(WardrobeLayerSlot.Headwear, src.headwearId)),
                neckwearId = WardrobeStudioCatalog.ToAccessoryIdString(WardrobeStudioCatalog.NormalizeAccessoryForSlot(WardrobeLayerSlot.Neckwear, src.neckwearId)),
                shouldersId = WardrobeStudioCatalog.ToAccessoryIdString(WardrobeStudioCatalog.NormalizeAccessoryForSlot(WardrobeLayerSlot.Shoulders, src.shouldersId)),
                deskChairCollidersEnabled = src.deskChairCollidersEnabled,
                updatedAtUtcMs = Math.Max(0L, src.updatedAtUtcMs)
            };
        }

        public static Dictionary<string, object> SerializeWardrobeStudioState(WardrobeStudioStateDto input)
        {
            WardrobeStudioStateDto safe = SanitizeWardrobeStudioState(input);
            return new Dictionary<string, object>
            {
                { "fabricPresetId", safe.fabricPresetId },
                { "weaveMode", safe.weaveMode },
                { "primaryTintHex", safe.primaryTintHex },
                { "accentTintHex", safe.accentTintHex },
                { "roughness01", Math.Round(safe.roughness01, 4, MidpointRounding.AwayFromZero) },
                { "sheen01", Math.Round(safe.sheen01, 4, MidpointRounding.AwayFromZero) },
                { "metallicTrim01", Math.Round(safe.metallicTrim01, 4, MidpointRounding.AwayFromZero) },
                { "eyewearId", safe.eyewearId },
                { "headwearId", safe.headwearId },
                { "neckwearId", safe.neckwearId },
                { "shouldersId", safe.shouldersId },
                { "deskChairCollidersEnabled", safe.deskChairCollidersEnabled },
                { "updatedAtUtcMs", safe.updatedAtUtcMs }
            };
        }

        public const int MaxSavedDebateTakeaways = 24;
        public const int MaxDebateCitationsPerTakeaway = 6;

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

        public static ScrapbookChapterDto SanitizeScrapbookChapter(
            ScrapbookChapterDto input,
            HashSet<string> redactedMemorySet = null)
        {
            if (input == null) return null;
            string id = CleanPhotoEntryId(input.chapterId);
            string title = CleanString(input.title, string.Empty, 96, allowNewlines: false);
            if (id.Length == 0 || title.Length == 0) return null;

            List<string> cleanSourceIds = DedupeCaseInsensitiveOrdinalMin(
                input.sourceMemoryIds,
                s => CleanString(s, string.Empty, 64, allowNewlines: false),
                MaxScrapbookSourceMemoryIds,
                redactedMemorySet);

            long created = Math.Max(0L, input.createdAtUtcMs);
            long updated = Math.Max(created, input.updatedAtUtcMs);

            return new ScrapbookChapterDto
            {
                chapterId = id,
                title = title,
                summary = CleanString(input.summary, string.Empty, 360, allowNewlines: false),
                stagePreset = NormalizeBackdropPreset(input.stagePreset),
                sourceMemoryIds = cleanSourceIds,
                sourcePhotoEntryId = CleanPhotoEntryId(input.sourcePhotoEntryId),
                focusSummary = CleanString(input.focusSummary, string.Empty, 140, allowNewlines: false),
                episodeId = CleanPhotoEntryId(input.episodeId),
                approvedForEpisodes = !input.deleted && input.approvedForEpisodes,
                deleted = input.deleted,
                createdAtUtcMs = created,
                updatedAtUtcMs = updated
            };
        }

        public static ScrapbookStateDto ParseScrapbookState(Dictionary<string, object> obj)
        {
            if (obj == null) return null;
            var chapters = new List<ScrapbookChapterDto>();
            List<object> arr = GetArray(obj, "chapters");
            if (arr != null)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i] is not Dictionary<string, object> item) continue;
                    chapters.Add(new ScrapbookChapterDto
                    {
                        chapterId = ReadString(item, "chapterId", string.Empty),
                        title = ReadString(item, "title", string.Empty),
                        summary = ReadString(item, "summary", string.Empty),
                        stagePreset = ReadString(item, "stagePreset", "Cozy Study Desk"),
                        sourceMemoryIds = ParseStringList(GetArray(item, "sourceMemoryIds")),
                        sourcePhotoEntryId = ReadString(item, "sourcePhotoEntryId", string.Empty),
                        focusSummary = ReadString(item, "focusSummary", string.Empty),
                        episodeId = ReadString(item, "episodeId", string.Empty),
                        approvedForEpisodes = ReadBool(item, "approvedForEpisodes", true),
                        deleted = ReadBool(item, "deleted", false),
                        createdAtUtcMs = ReadLong(item, "createdAtUtcMs", 0L, 0L, long.MaxValue),
                        updatedAtUtcMs = ReadLong(item, "updatedAtUtcMs", 0L, 0L, long.MaxValue)
                    });
                }
            }

            return SanitizeScrapbookState(new ScrapbookStateDto
            {
                firstCompanionDayIso = ReadString(obj, "firstCompanionDayIso", string.Empty),
                chapters = chapters,
                watchedAnniversaryEpisodeIds = ParseStringList(GetArray(obj, "watchedAnniversaryEpisodeIds")),
                redactedMemoryIds = ParseStringList(GetArray(obj, "redactedMemoryIds")),
                updatedAtUtcMs = ReadLong(obj, "updatedAtUtcMs", 0L, 0L, long.MaxValue)
            });
        }

        public static ScrapbookStateDto SanitizeScrapbookState(ScrapbookStateDto input)
        {
            ScrapbookStateDto src = input ?? ScrapbookStateDto.CreateDefault();

            List<string> cleanRedacted = DedupeCaseInsensitiveOrdinalMin(
                src.redactedMemoryIds,
                s => CleanString(s, string.Empty, 64, allowNewlines: false),
                MaxScrapbookRedactedMemoryIds);
            var redactedSet = new HashSet<string>(cleanRedacted, StringComparer.OrdinalIgnoreCase);

            List<string> cleanWatched = DedupeCaseInsensitiveOrdinalMin(
                src.watchedAnniversaryEpisodeIds,
                CleanPhotoEntryId,
                MaxScrapbookWatchedEpisodes);

            var byId = new Dictionary<string, ScrapbookChapterDto>(StringComparer.OrdinalIgnoreCase);
            if (src.chapters != null)
            {
                for (int i = 0; i < src.chapters.Count; i++)
                {
                    ScrapbookChapterDto clean = SanitizeScrapbookChapter(src.chapters[i], redactedSet);
                    if (clean == null) continue;
                    if (!byId.TryGetValue(clean.chapterId, out ScrapbookChapterDto existing) ||
                        CompareScrapbookChapterForDedup(clean, existing) > 0)
                    {
                        byId[clean.chapterId] = clean;
                    }
                }
            }

            var chapterList = new List<ScrapbookChapterDto>(byId.Values);
            chapterList.Sort((a, b) =>
            {
                int upd = b.updatedAtUtcMs.CompareTo(a.updatedAtUtcMs);
                if (upd != 0) return upd;
                int cr = b.createdAtUtcMs.CompareTo(a.createdAtUtcMs);
                return cr != 0 ? cr : string.CompareOrdinal(a.chapterId, b.chapterId);
            });
            if (chapterList.Count > MaxScrapbookChapters)
            {
                chapterList.RemoveRange(MaxScrapbookChapters, chapterList.Count - MaxScrapbookChapters);
            }

            return new ScrapbookStateDto
            {
                firstCompanionDayIso = NormalizeIsoDateOrEmpty(src.firstCompanionDayIso),
                chapters = chapterList,
                watchedAnniversaryEpisodeIds = cleanWatched,
                redactedMemoryIds = cleanRedacted,
                updatedAtUtcMs = Math.Max(0L, src.updatedAtUtcMs)
            };
        }

        internal static int CompareScrapbookChapterForDedup(ScrapbookChapterDto a, ScrapbookChapterDto b)
        {
            int cmp = a.updatedAtUtcMs.CompareTo(b.updatedAtUtcMs);
            if (cmp != 0) return cmp;
            cmp = a.deleted.CompareTo(b.deleted);
            if (cmp != 0) return cmp;
            cmp = a.createdAtUtcMs.CompareTo(b.createdAtUtcMs);
            if (cmp != 0) return cmp;
            cmp = a.approvedForEpisodes.CompareTo(b.approvedForEpisodes);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.title ?? string.Empty, b.title ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.summary ?? string.Empty, b.summary ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.stagePreset ?? string.Empty, b.stagePreset ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.sourcePhotoEntryId ?? string.Empty, b.sourcePhotoEntryId ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.focusSummary ?? string.Empty, b.focusSummary ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.episodeId ?? string.Empty, b.episodeId ?? string.Empty);
            if (cmp != 0) return cmp;
            int aCount = a.sourceMemoryIds != null ? a.sourceMemoryIds.Count : 0;
            int bCount = b.sourceMemoryIds != null ? b.sourceMemoryIds.Count : 0;
            cmp = aCount.CompareTo(bCount);
            if (cmp != 0) return cmp;
            for (int i = 0; i < aCount; i++)
            {
                cmp = string.CompareOrdinal(a.sourceMemoryIds[i] ?? string.Empty, b.sourceMemoryIds[i] ?? string.Empty);
                if (cmp != 0) return cmp;
            }
            return string.CompareOrdinal(a.chapterId ?? string.Empty, b.chapterId ?? string.Empty);
        }

        public static Dictionary<string, object> SerializeScrapbookChapter(ScrapbookChapterDto input)
        {
            ScrapbookChapterDto safe = SanitizeScrapbookChapter(input);
            if (safe == null) return null;
            return new Dictionary<string, object>
            {
                { "chapterId", safe.chapterId },
                { "title", safe.title },
                { "summary", safe.summary },
                { "stagePreset", safe.stagePreset },
                { "sourceMemoryIds", new List<object>(safe.sourceMemoryIds) },
                { "sourcePhotoEntryId", safe.sourcePhotoEntryId },
                { "focusSummary", safe.focusSummary },
                { "episodeId", safe.episodeId },
                { "approvedForEpisodes", safe.approvedForEpisodes },
                { "deleted", safe.deleted },
                { "createdAtUtcMs", safe.createdAtUtcMs },
                { "updatedAtUtcMs", safe.updatedAtUtcMs }
            };
        }

        public static Dictionary<string, object> SerializeScrapbookState(ScrapbookStateDto input)
        {
            ScrapbookStateDto safe = SanitizeScrapbookState(input);
            var chaptersOut = new List<object>(safe.chapters.Count);
            for (int i = 0; i < safe.chapters.Count; i++)
            {
                Dictionary<string, object> item = SerializeScrapbookChapter(safe.chapters[i]);
                if (item != null) chaptersOut.Add(item);
            }
            return new Dictionary<string, object>
            {
                { "firstCompanionDayIso", safe.firstCompanionDayIso },
                { "chapters", chaptersOut },
                { "watchedAnniversaryEpisodeIds", new List<object>(safe.watchedAnniversaryEpisodeIds) },
                { "redactedMemoryIds", new List<object>(safe.redactedMemoryIds) },
                { "updatedAtUtcMs", safe.updatedAtUtcMs }
            };
        }

        public static ChoreographyCoachStateDto ParseChoreographyCoachState(Dictionary<string, object> obj)
        {
            if (obj == null) return null;
            var records = new List<ChoreographyCoachRecordDto>();
            List<object> rawRecords = GetArray(obj, "records");
            if (rawRecords != null)
            {
                for (int i = 0; i < rawRecords.Count; i++)
                {
                    if (rawRecords[i] is not Dictionary<string, object> recObj) continue;
                    records.Add(new ChoreographyCoachRecordDto
                    {
                        routineId = ReadString(recObj, "routineId", string.Empty),
                        routineDisplayName = ReadString(recObj, "routineDisplayName", string.Empty),
                        bestScore = ReadInt(recObj, "bestScore", 0, 0, 1_000_000),
                        bestAccuracy01 = ReadFloat(recObj, "bestAccuracy01", 0f),
                        bestMaxCombo = ReadInt(recObj, "bestMaxCombo", 0, 0, 10_000),
                        sessionsCompleted = ReadInt(recObj, "sessionsCompleted", 0, 0, 1_000_000),
                        lastPlayedAtUtcMs = ReadLong(recObj, "lastPlayedAtUtcMs", 0L, 0L, long.MaxValue),
                        updatedAtUtcMs = ReadLong(recObj, "updatedAtUtcMs", 0L, 0L, long.MaxValue)
                    });
                }
            }

            return SanitizeChoreographyCoachState(new ChoreographyCoachStateDto
            {
                latencyOffsetMs = ReadInt(obj, "latencyOffsetMs", 0, -250, 250),
                totalSessionsCompleted = ReadInt(obj, "totalSessionsCompleted", 0, 0, 1_000_000),
                totalPerfectBeats = ReadInt(obj, "totalPerfectBeats", 0, 0, 10_000_000),
                records = records,
                updatedAtUtcMs = ReadLong(obj, "updatedAtUtcMs", 0L, 0L, long.MaxValue)
            });
        }

        public static ChoreographyCoachRecordDto SanitizeChoreographyCoachRecord(ChoreographyCoachRecordDto input)
        {
            if (input == null) return null;
            string rid = CleanString(input.routineId, string.Empty, 96, allowNewlines: false);
            if (rid.Length == 0) return null;
            string display = CleanString(input.routineDisplayName, rid, 96, allowNewlines: false);
            return new ChoreographyCoachRecordDto
            {
                routineId = rid,
                routineDisplayName = display,
                bestScore = Math.Clamp(input.bestScore, 0, 1_000_000),
                bestAccuracy01 = SanitizeFloat(input.bestAccuracy01, 0f, 0f, 1f),
                bestMaxCombo = Math.Clamp(input.bestMaxCombo, 0, 10_000),
                sessionsCompleted = Math.Clamp(input.sessionsCompleted, 0, 1_000_000),
                lastPlayedAtUtcMs = Math.Max(0L, input.lastPlayedAtUtcMs),
                updatedAtUtcMs = Math.Max(0L, input.updatedAtUtcMs)
            };
        }

        public static ChoreographyCoachStateDto SanitizeChoreographyCoachState(ChoreographyCoachStateDto input)
        {
            ChoreographyCoachStateDto src = input ?? ChoreographyCoachStateDto.CreateDefault();
            var dedup = new Dictionary<string, ChoreographyCoachRecordDto>(StringComparer.OrdinalIgnoreCase);
            if (src.records != null)
            {
                for (int i = 0; i < src.records.Count; i++)
                {
                    ChoreographyCoachRecordDto clean = SanitizeChoreographyCoachRecord(src.records[i]);
                    if (clean == null) continue;
                    if (!dedup.TryGetValue(clean.routineId, out ChoreographyCoachRecordDto existing))
                    {
                        dedup[clean.routineId] = clean;
                    }
                    else
                    {
                        bool preferCleanName = clean.updatedAtUtcMs > existing.updatedAtUtcMs ||
                            (clean.updatedAtUtcMs == existing.updatedAtUtcMs &&
                             string.CompareOrdinal(clean.routineDisplayName, existing.routineDisplayName) > 0);
                        string canonicalId = string.CompareOrdinal(clean.routineId, existing.routineId) < 0
                            ? clean.routineId
                            : existing.routineId;
                        dedup[clean.routineId] = new ChoreographyCoachRecordDto
                        {
                            routineId = canonicalId,
                            routineDisplayName = preferCleanName ? clean.routineDisplayName : existing.routineDisplayName,
                            bestScore = Math.Max(existing.bestScore, clean.bestScore),
                            bestAccuracy01 = Math.Max(existing.bestAccuracy01, clean.bestAccuracy01),
                            bestMaxCombo = Math.Max(existing.bestMaxCombo, clean.bestMaxCombo),
                            sessionsCompleted = Math.Max(existing.sessionsCompleted, clean.sessionsCompleted),
                            lastPlayedAtUtcMs = Math.Max(existing.lastPlayedAtUtcMs, clean.lastPlayedAtUtcMs),
                            updatedAtUtcMs = Math.Max(existing.updatedAtUtcMs, clean.updatedAtUtcMs)
                        };
                    }
                }
            }

            var list = new List<ChoreographyCoachRecordDto>(dedup.Values);
            list.Sort((a, b) =>
            {
                int cmp = b.bestScore.CompareTo(a.bestScore);
                if (cmp != 0) return cmp;
                cmp = b.updatedAtUtcMs.CompareTo(a.updatedAtUtcMs);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.routineId, b.routineId);
            });
            if (list.Count > ChoreographyCoachStateDto.MaxRecords)
            {
                list.RemoveRange(ChoreographyCoachStateDto.MaxRecords, list.Count - ChoreographyCoachStateDto.MaxRecords);
            }

            return new ChoreographyCoachStateDto
            {
                latencyOffsetMs = ChoreographyCoachEvaluator.ClampLatencyOffsetMs(src.latencyOffsetMs),
                totalSessionsCompleted = Math.Clamp(src.totalSessionsCompleted, 0, 1_000_000),
                totalPerfectBeats = Math.Clamp(src.totalPerfectBeats, 0, 10_000_000),
                records = list,
                updatedAtUtcMs = Math.Max(0L, src.updatedAtUtcMs)
            };
        }

        public static Dictionary<string, object> SerializeChoreographyCoachRecord(ChoreographyCoachRecordDto input)
        {
            ChoreographyCoachRecordDto safe = SanitizeChoreographyCoachRecord(input);
            if (safe == null) return null;
            return new Dictionary<string, object>
            {
                { "routineId", safe.routineId },
                { "routineDisplayName", safe.routineDisplayName },
                { "bestScore", safe.bestScore },
                { "bestAccuracy01", safe.bestAccuracy01 },
                { "bestMaxCombo", safe.bestMaxCombo },
                { "sessionsCompleted", safe.sessionsCompleted },
                { "lastPlayedAtUtcMs", safe.lastPlayedAtUtcMs },
                { "updatedAtUtcMs", safe.updatedAtUtcMs }
            };
        }

        public static Dictionary<string, object> SerializeChoreographyCoachState(ChoreographyCoachStateDto input)
        {
            ChoreographyCoachStateDto safe = SanitizeChoreographyCoachState(input);
            var recordsOut = new List<object>(safe.records.Count);
            for (int i = 0; i < safe.records.Count; i++)
            {
                Dictionary<string, object> item = SerializeChoreographyCoachRecord(safe.records[i]);
                if (item != null) recordsOut.Add(item);
            }
            return new Dictionary<string, object>
            {
                { "latencyOffsetMs", safe.latencyOffsetMs },
                { "totalSessionsCompleted", safe.totalSessionsCompleted },
                { "totalPerfectBeats", safe.totalPerfectBeats },
                { "records", recordsOut },
                { "updatedAtUtcMs", safe.updatedAtUtcMs }
            };
        }

        public static CrdtSyncMetaDto ParseCrdtSyncMeta(Dictionary<string, object> obj)
        {
            if (obj == null) return null;

            var watermarks = new List<CrdtDomainWatermarkDto>();
            List<object> wmArr = GetArray(obj, "domainWatermarks");
            if (wmArr != null)
            {
                for (int i = 0; i < wmArr.Count; i++)
                {
                    if (wmArr[i] is not Dictionary<string, object> item) continue;
                    watermarks.Add(new CrdtDomainWatermarkDto
                    {
                        domain = ReadString(item, "domain", string.Empty),
                        watermarkMs = ReadLong(item, "watermarkMs", 0L, 0L, long.MaxValue)
                    });
                }
            }

            var tombstones = new List<CrdtTombstoneDto>();
            List<object> tombArr = GetArray(obj, "tombstones");
            if (tombArr != null)
            {
                for (int i = 0; i < tombArr.Count; i++)
                {
                    if (tombArr[i] is not Dictionary<string, object> item) continue;
                    tombstones.Add(new CrdtTombstoneDto
                    {
                        domain = ReadString(item, "domain", string.Empty),
                        itemId = ReadString(item, "itemId", string.Empty),
                        deletedAtMs = ReadLong(item, "deletedAtMs", 0L, 0L, long.MaxValue)
                    });
                }
            }

            return SanitizeCrdtSyncMeta(new CrdtSyncMetaDto
            {
                peerId = ReadString(obj, "peerId", string.Empty),
                hlcUtcMs = ReadLong(obj, "hlcUtcMs", 0L, 0L, long.MaxValue),
                domainWatermarks = watermarks,
                tombstones = tombstones
            });
        }

        public static CrdtSyncMetaDto SanitizeCrdtSyncMeta(CrdtSyncMetaDto input)
        {
            if (input == null) return null;

            var wmMap = new Dictionary<string, long>(StringComparer.Ordinal);
            if (input.domainWatermarks != null)
            {
                for (int i = 0; i < input.domainWatermarks.Count; i++)
                {
                    CrdtDomainWatermarkDto w = input.domainWatermarks[i];
                    if (w == null) continue;
                    string domain = CleanString(w.domain, string.Empty, 64, allowNewlines: false);
                    if (domain.Length == 0) continue;
                    long ts = Math.Max(0L, w.watermarkMs);
                    if (!wmMap.TryGetValue(domain, out long existing) || ts > existing)
                    {
                        wmMap[domain] = ts;
                    }
                }
            }
            var wmList = new List<CrdtDomainWatermarkDto>(wmMap.Count);
            foreach (var kvp in wmMap)
            {
                wmList.Add(new CrdtDomainWatermarkDto { domain = kvp.Key, watermarkMs = kvp.Value });
            }
            wmList.Sort((a, b) => string.CompareOrdinal(a.domain, b.domain));
            if (wmList.Count > CrdtSyncMetaDto.MaxDomainWatermarks)
            {
                wmList.RemoveRange(CrdtSyncMetaDto.MaxDomainWatermarks, wmList.Count - CrdtSyncMetaDto.MaxDomainWatermarks);
            }

            var tombMap = new Dictionary<string, CrdtTombstoneDto>(StringComparer.Ordinal);
            if (input.tombstones != null)
            {
                for (int i = 0; i < input.tombstones.Count; i++)
                {
                    CrdtTombstoneDto t = input.tombstones[i];
                    if (t == null) continue;
                    string domain = CleanString(t.domain, string.Empty, 64, allowNewlines: false);
                    string itemId = CleanString(t.itemId, string.Empty, 128, allowNewlines: false);
                    if (domain.Length == 0 || itemId.Length == 0) continue;
                    long ts = Math.Max(0L, t.deletedAtMs);
                    string key = domain + ":" + itemId;
                    if (!tombMap.TryGetValue(key, out CrdtTombstoneDto existing) || ts > existing.deletedAtMs)
                    {
                        tombMap[key] = new CrdtTombstoneDto { domain = domain, itemId = itemId, deletedAtMs = ts };
                    }
                }
            }
            var tombList = new List<CrdtTombstoneDto>(tombMap.Values);
            tombList.Sort((a, b) =>
            {
                int cmp = b.deletedAtMs.CompareTo(a.deletedAtMs);
                if (cmp != 0) return cmp;
                cmp = string.CompareOrdinal(a.domain, b.domain);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.itemId, b.itemId);
            });
            if (tombList.Count > CrdtSyncMetaDto.MaxTombstones)
            {
                tombList.RemoveRange(CrdtSyncMetaDto.MaxTombstones, tombList.Count - CrdtSyncMetaDto.MaxTombstones);
            }

            return new CrdtSyncMetaDto
            {
                peerId = CleanString(input.peerId, string.Empty, 64, allowNewlines: false),
                hlcUtcMs = Math.Max(0L, input.hlcUtcMs),
                domainWatermarks = wmList,
                tombstones = tombList
            };
        }

        public static Dictionary<string, object> SerializeCrdtDomainWatermark(CrdtDomainWatermarkDto input)
        {
            if (input == null) return null;
            string domain = CleanString(input.domain, string.Empty, 64, allowNewlines: false);
            if (domain.Length == 0) return null;
            return new Dictionary<string, object>
            {
                { "domain", domain },
                { "watermarkMs", Math.Max(0L, input.watermarkMs) }
            };
        }

        public static Dictionary<string, object> SerializeCrdtTombstone(CrdtTombstoneDto input)
        {
            if (input == null) return null;
            string domain = CleanString(input.domain, string.Empty, 64, allowNewlines: false);
            string itemId = CleanString(input.itemId, string.Empty, 128, allowNewlines: false);
            if (domain.Length == 0 || itemId.Length == 0) return null;
            return new Dictionary<string, object>
            {
                { "domain", domain },
                { "itemId", itemId },
                { "deletedAtMs", Math.Max(0L, input.deletedAtMs) }
            };
        }

        public static Dictionary<string, object> SerializeCrdtSyncMeta(CrdtSyncMetaDto input)
        {
            CrdtSyncMetaDto safe = SanitizeCrdtSyncMeta(input);
            if (safe == null) return null;
            var wmOut = new List<object>(safe.domainWatermarks.Count);
            for (int i = 0; i < safe.domainWatermarks.Count; i++)
            {
                Dictionary<string, object> item = SerializeCrdtDomainWatermark(safe.domainWatermarks[i]);
                if (item != null) wmOut.Add(item);
            }
            var tombOut = new List<object>(safe.tombstones.Count);
            for (int i = 0; i < safe.tombstones.Count; i++)
            {
                Dictionary<string, object> item = SerializeCrdtTombstone(safe.tombstones[i]);
                if (item != null) tombOut.Add(item);
            }
            return new Dictionary<string, object>
            {
                { "peerId", safe.peerId },
                { "hlcUtcMs", safe.hlcUtcMs },
                { "domainWatermarks", wmOut },
                { "tombstones", tombOut }
            };
        }
    }
}
