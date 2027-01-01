using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Storage
{
    public static partial class CompanionBackupSerializer
    {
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

        private static string SanitizeActiveModelSource(string raw)
        {
            string cleaned = CleanPathString(raw);
            if (cleaned.Length > 256) cleaned = cleaned.Substring(0, 256);
            return cleaned.Length > 0 ? cleaned : "shiba_miyuki.vrm";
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
    }
}
