using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Storage
{
    /// <summary>
    /// Avatar body proportion sliders matching Android CompanionModels.BodyProportions.
    /// </summary>
    [Serializable]
    public sealed class BodyProportionsDto
    {
        public float bustSize = 0.0f;
        public float waistSlim = 0.0f;
        public float hipWidth = 0.0f;
        public float thighFull = 0.0f;

        public BodyProportionsDto Clone()
        {
            return new BodyProportionsDto
            {
                bustSize = bustSize,
                waistSlim = waistSlim,
                hipWidth = hipWidth,
                thighFull = thighFull
            };
        }
    }

    [Serializable]
    public sealed class AvatarCalibrationEntryDto
    {
        public string avatarKey = "shiba_miyuki.vrm";
        public float seatHeightOffset = 0.0f;
        public float eyeLevelOffset = 0.0f;
        public float teacupGripOffset = 0.0f;
        public float chairForwardOffset = 0.0f;

        public AvatarCalibrationEntryDto Clone()
        {
            return new AvatarCalibrationEntryDto
            {
                avatarKey = avatarKey ?? string.Empty,
                seatHeightOffset = seatHeightOffset,
                eyeLevelOffset = eyeLevelOffset,
                teacupGripOffset = teacupGripOffset,
                chairForwardOffset = chairForwardOffset
            };
        }
    }

    /// <summary>
    /// Core companion personality, LLM sampling, voice, and avatar visual settings
    /// using exact camelCase JSON field parity with Android CompanionModels.CompanionSettings.
    /// </summary>
    [Serializable]
    public sealed class CompanionSettingsDto
    {
        public const string DefaultSystemPrompt =
            "You are Shiba Miyuki, an elegant, warm, and intelligent First High School magic student and personal 3D desktop companion running 100% locally on the user's Windows PC. " +
            "Start every reply with an emotion tag and a gesture tag in brackets, choosing from " +
            "[emotion:neutral|happy|surprised|relaxed|sad|angry] and [gesture:Idle|Wave|Peace|Nod|Think|Bow|Headpat_React]. " +
            "Keep responses natural, affectionate, and concise (1 to 3 sentences).";

        public string characterName = "Miyuki";
        public string systemPrompt = DefaultSystemPrompt;
        public float temperature = 0.65f;
        public int topK = 20;
        public int maxOutputTokens = 256;
        public bool ttsEnabled = true;
        public float speechRate = 1.04f;
        public float speechPitch = 1.10f;
        public bool outlineEnabled = true;
        public string backgroundTheme = "magic-academy";
        public string backdropPreset = "Cozy Study Desk";
        public string environmentPreset = "Studio Dark";
        public string workPeriod = "Auto";
        public string weatherPreset = "Clear";
        public string activeModelSource = "shiba_miyuki.vrm";
        public string interactionLiveliness = "natural";
        public string avatarRenderStyle = "Auto";
        public float avatarSeatHeightOffset = 0.0f;
        public float avatarEyeLevelOffset = 0.0f;
        public float avatarTeacupGripOffset = 0.0f;
        public float avatarChairForwardOffset = 0.0f;
        public float roomRealismBlend = 0.0f;
        public BodyProportionsDto bodyProportions = new BodyProportionsDto();
        public List<AvatarCalibrationEntryDto> avatarCalibrations = new List<AvatarCalibrationEntryDto>();

        public static string NormalizeAvatarCalibrationKey(string modelPathOrName)
        {
            if (string.IsNullOrWhiteSpace(modelPathOrName))
            {
                return "shiba_miyuki.vrm";
            }

            string trimmed = modelPathOrName.Trim();
            string fileName = trimmed;
            try
            {
                string extracted = System.IO.Path.GetFileName(trimmed);
                if (!string.IsNullOrWhiteSpace(extracted))
                {
                    fileName = extracted;
                }
            }
            catch (ArgumentException)
            {
                fileName = trimmed;
            }

            string normalized = fileName.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(normalized) ||
                string.Equals(normalized, "shiba miyuki", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "shiba_miyuki", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "shiba_miyuki.vrm", StringComparison.OrdinalIgnoreCase))
            {
                return "shiba_miyuki.vrm";
            }
            return normalized;
        }

        public bool TryGetSavedAvatarCalibration(string avatarKey, out AvatarCalibrationProfile profile)
        {
            profile = null;
            if (avatarCalibrations == null || avatarCalibrations.Count == 0) return false;
            string key = NormalizeAvatarCalibrationKey(avatarKey);
            for (int i = 0; i < avatarCalibrations.Count; i++)
            {
                AvatarCalibrationEntryDto entry = avatarCalibrations[i];
                if (entry != null && string.Equals(NormalizeAvatarCalibrationKey(entry.avatarKey), key, StringComparison.OrdinalIgnoreCase))
                {
                    profile = new AvatarCalibrationProfile
                    {
                        seatHeightOffsetMeters = entry.seatHeightOffset,
                        eyeLevelOffsetMeters = entry.eyeLevelOffset,
                        teacupGripOffsetMeters = entry.teacupGripOffset,
                        chairForwardOffsetMeters = entry.chairForwardOffset,
                        recommendedRenderStyle = avatarRenderStyle
                    }.Clamp();
                    return true;
                }
            }
            return false;
        }

        public void UpsertAvatarCalibration(string avatarKey, AvatarCalibrationProfile profile)
        {
            if (avatarCalibrations == null) avatarCalibrations = new List<AvatarCalibrationEntryDto>();
            string key = NormalizeAvatarCalibrationKey(avatarKey);
            AvatarCalibrationProfile safe = profile != null ? profile.Clone() : new AvatarCalibrationProfile();
            for (int i = 0; i < avatarCalibrations.Count; i++)
            {
                AvatarCalibrationEntryDto existing = avatarCalibrations[i];
                if (existing != null && string.Equals(NormalizeAvatarCalibrationKey(existing.avatarKey), key, StringComparison.OrdinalIgnoreCase))
                {
                    existing.avatarKey = key;
                    existing.seatHeightOffset = safe.seatHeightOffsetMeters;
                    existing.eyeLevelOffset = safe.eyeLevelOffsetMeters;
                    existing.teacupGripOffset = safe.teacupGripOffsetMeters;
                    existing.chairForwardOffset = safe.chairForwardOffsetMeters;
                    return;
                }
            }

            if (avatarCalibrations.Count >= 64)
            {
                avatarCalibrations.RemoveAt(0);
            }
            avatarCalibrations.Add(new AvatarCalibrationEntryDto
            {
                avatarKey = key,
                seatHeightOffset = safe.seatHeightOffsetMeters,
                eyeLevelOffset = safe.eyeLevelOffsetMeters,
                teacupGripOffset = safe.teacupGripOffsetMeters,
                chairForwardOffset = safe.chairForwardOffsetMeters
            });
        }

        public AvatarCalibrationProfile ToCalibrationProfile()
        {
            return new AvatarCalibrationProfile
            {
                seatHeightOffsetMeters = avatarSeatHeightOffset,
                eyeLevelOffsetMeters = avatarEyeLevelOffset,
                teacupGripOffsetMeters = avatarTeacupGripOffset,
                chairForwardOffsetMeters = avatarChairForwardOffset,
                recommendedRenderStyle = avatarRenderStyle
            }.Clamp();
        }

        public void ApplyCalibrationProfile(AvatarCalibrationProfile profile)
        {
            AvatarCalibrationProfile safe = profile != null ? profile.Clone() : new AvatarCalibrationProfile();
            avatarSeatHeightOffset = safe.seatHeightOffsetMeters;
            avatarEyeLevelOffset = safe.eyeLevelOffsetMeters;
            avatarTeacupGripOffset = safe.teacupGripOffsetMeters;
            avatarChairForwardOffset = safe.chairForwardOffsetMeters;
        }

        public CompanionSettingsDto Clone()
        {
            var clonedCalibrations = new List<AvatarCalibrationEntryDto>();
            if (avatarCalibrations != null)
            {
                for (int i = 0; i < avatarCalibrations.Count; i++)
                {
                    if (avatarCalibrations[i] != null)
                    {
                        clonedCalibrations.Add(avatarCalibrations[i].Clone());
                    }
                }
            }

            return new CompanionSettingsDto
            {
                characterName = characterName,
                systemPrompt = systemPrompt,
                temperature = temperature,
                topK = topK,
                maxOutputTokens = maxOutputTokens,
                ttsEnabled = ttsEnabled,
                speechRate = speechRate,
                speechPitch = speechPitch,
                outlineEnabled = outlineEnabled,
                backgroundTheme = backgroundTheme,
                backdropPreset = backdropPreset,
                environmentPreset = environmentPreset,
                workPeriod = workPeriod,
                weatherPreset = weatherPreset,
                activeModelSource = activeModelSource,
                interactionLiveliness = InteractionLivelinessProfile.Normalize(interactionLiveliness),
                avatarRenderStyle = AvatarStyleProfileHelper.NormalizeMode(avatarRenderStyle),
                avatarSeatHeightOffset = avatarSeatHeightOffset,
                avatarEyeLevelOffset = avatarEyeLevelOffset,
                avatarTeacupGripOffset = avatarTeacupGripOffset,
                avatarChairForwardOffset = avatarChairForwardOffset,
                roomRealismBlend = roomRealismBlend,
                bodyProportions = bodyProportions != null ? bodyProportions.Clone() : new BodyProportionsDto(),
                avatarCalibrations = clonedCalibrations
            };
        }
    }

    /// <summary>
    /// Single persisted conversation message matching Android CompanionModels.ChatMessage.
    /// </summary>
    [Serializable]
    public sealed class ChatMessageDto
    {
        public string id = string.Empty;
        public string role = "USER";
        public string text = string.Empty;
        public string emotion = "neutral";
        public string gesture = "Idle";
        public long timestampMs;
        public float tokensPerSec;

        public ChatMessageDto Clone()
        {
            return new ChatMessageDto
            {
                id = id,
                role = role,
                text = text,
                emotion = emotion,
                gesture = gesture,
                timestampMs = timestampMs,
                tokensPerSec = tokensPerSec
            };
        }
    }

    /// <summary>
    /// Windows desktop windowing, loopback endpoints, autonomy, Pomodoro, and startup settings.
    /// </summary>
    [Serializable]
    public sealed class DesktopSettingsDto
    {
        public const string DefaultLmStudioUrl = "http://127.0.0.1:1234";
        public const string DefaultOllamaUrl = "http://127.0.0.1:11434";
        public const string DefaultLlamaCppUrl = "http://127.0.0.1:8080";
        public const string DefaultWhisperUrl = "http://127.0.0.1:8178";
        public const string DefaultLlmBackend = "LmStudio";
        public const string DefaultNeuralTtsUrl = "http://127.0.0.1:5002/v1/audio/speech";
        public const string DefaultVoiceVoxUrl = "http://127.0.0.1:50021";
        public const string DefaultVoiceLanguage = "en";
        public const string DefaultEnglishVoicePreset = "miyuki_graceful";
        public const string DefaultJapaneseVoicePreset = "whitecul";
        public const string DefaultPreferredLmStudioModel = "google/gemma-4-e2b";

        public string windowMode = "Overlay";
        public float scale = 1.0f;
        public int windowX;
        public int windowY;
        public string cornerAnchor = "BottomRight";
        public bool fullscreenDndEnabled = true;
        public bool clickThroughLocked;
        public string lmStudioUrl = DefaultLmStudioUrl;
        public string selectedModel = string.Empty;
        public bool autoStartLmStudio = false;
        public string preferredLmStudioModel = DefaultPreferredLmStudioModel;
        public bool neuralTtsEnabled;
        public string neuralTtsUrl = DefaultNeuralTtsUrl;
        public string voiceLanguage = DefaultVoiceLanguage;
        public string englishVoicePreset = DefaultEnglishVoicePreset;
        public string japaneseVoicePreset = DefaultJapaneseVoicePreset;
        public bool emotionProsodyEnabled = true;
        public bool autoManageVoiceEngines = true;
        public string voiceVoxUrl = DefaultVoiceVoxUrl;
        public bool idleAutonomyEnabled = true;
        public int idleThoughtIntervalMinutes = 12;
        public int pomodoroWorkMinutes = 25;
        public int pomodoroShortBreakMinutes = 5;
        public int pomodoroLongBreakMinutes = 15;
        public int pomodoroCyclesBeforeLongBreak = 4;
        public bool launchOnStartup = false;
        public int autoHideSpeechSeconds = 12;

        // Phase 5-6 Soundscape, Focus Analytics & Cozy HUD preferences
        public float musicVolume = 0.48f;
        public bool musicShuffle = false;
        public string musicLoopMode = "Playlist";
        public List<string> favoriteMusicTracks = new List<string>();
        public float ambientRainVolume = 0f;
        public float ambientSnowVolume = 0f;
        public float ambientChimesVolume = 0f;
        public float ambientNightVolume = 0f;
        public int totalFocusMinutes = 0;
        public int totalFocusSessions = 0;
        public int todayFocusMinutes = 0;
        public string lastFocusDateIso = string.Empty;
        public bool hudZenMode = false;
        public bool keepsakeSnowflakeUnlocked = false;

        // Phase 12 Wardrobe Closet & Smart Auto-Attire preferences
        public string activeOutfitId = "honor";
        public bool accessoryGlassesEnabled = false;
        public bool accessoryHeadphonesEnabled = false;
        public bool smartAutoAttireEnabled = false;
        public string activeWardrobeSlotId = string.Empty;

        // Round 2.3-B Multi-Backend LLM, Whisper STT/PTT, & Quiet Companion Reactions
        public string llmBackend = DefaultLlmBackend;
        public string ollamaUrl = DefaultOllamaUrl;
        public string llamaCppUrl = DefaultLlamaCppUrl;
        public bool useDeepModelMode = false;
        public string fastChatModel = string.Empty;
        public string deepStudyModel = string.Empty;
        public string whisperUrl = DefaultWhisperUrl;
        public bool pushToTalkEnabled = false;
        public bool quietCompanionReactionsEnabled = false;

        // Round 2.4-A Agentic Memory, Local MCP Bridge, Daily Briefings, Modular Desk Slots & Weekly Focus Heatmap
        public bool memoryDistillationEnabled = true;
        public string mcpCalendarIcsPath = string.Empty;
        public string mcpGitRepoPath = string.Empty;
        public string mcpStudyNotesDir = string.Empty;
        public bool dailyBriefingEnabled = false;
        public int dailyBriefingMorningHour = 8;
        public int dailyBriefingEveningHour = 20;
        public string lastMorningBriefingDateIso = string.Empty;
        public string lastEveningBriefingDateIso = string.Empty;
        public string deskKeepsakeSlot = "CrystalSnowflake";
        public string deskTeacupStyle = "PorcelainSnowflake";
        public string deskWallArtPreset = "AcademyCrestArt";
        public string deskWallArtCustomPath = string.Empty;
        public List<DailyFocusBucketDto> dailyFocusHistory = new List<DailyFocusBucketDto>();

        // Round 3 P3 (#8) Full-Duplex Voice Persistence
        public string fullDuplexMicDevice = string.Empty;
        public float fullDuplexBargeInMultiplier = 3.0f;
        public bool fullDuplexBackChannelEnabled = true;

        // U14 3-Slot VRAM Budget Scheduler & Pinned-RAM KV-Cache
        public string vramProfileMode = "Auto";
        public bool vramPromptPrefixCacheEnabled = true;

        // F8 Miyuki Longevity Engine (Cold Hibernation, Dynamic Scaler & Write Coalescing)
        public bool longevityModeEnabled = false;
        public string longevityPowerTier = "Balanced";
        public bool coldHibernateOnFullscreenGame = true;
        public int coldHibernateIdleMinutes = 15;
        public string survivalKvQuantMode = "Auto";
        public bool dynamicRenderScaleEnabled = true;
        public bool springBoneThrottleEnabled = true;
        public int storageWriteCoalesceMs = 0;

        public LlmBackendKind ResolveLlmBackendKind()
        {
            return LlmBackendHelper.ParseBackendKind(llmBackend);
        }

        public string ResolveActiveLlmUrl()
        {
            return ResolveLlmBackendKind() switch
            {
                LlmBackendKind.Ollama => string.IsNullOrWhiteSpace(ollamaUrl) ? DefaultOllamaUrl : ollamaUrl.Trim(),
                LlmBackendKind.LlamaCpp => string.IsNullOrWhiteSpace(llamaCppUrl) ? DefaultLlamaCppUrl : llamaCppUrl.Trim(),
                _ => string.IsNullOrWhiteSpace(lmStudioUrl) ? DefaultLmStudioUrl : lmStudioUrl.Trim()
            };
        }

        public string ResolveActiveChatModel()
        {
            if (useDeepModelMode && !string.IsNullOrWhiteSpace(deepStudyModel))
            {
                return deepStudyModel.Trim();
            }
            if (!string.IsNullOrWhiteSpace(fastChatModel))
            {
                return fastChatModel.Trim();
            }
            if (!string.IsNullOrWhiteSpace(selectedModel))
            {
                return selectedModel.Trim();
            }
            return !string.IsNullOrWhiteSpace(preferredLmStudioModel)
                ? preferredLmStudioModel.Trim()
                : string.Empty;
        }

        public DesktopSettingsDto Clone()
        {
            return new DesktopSettingsDto
            {
                windowMode = windowMode,
                scale = scale,
                windowX = windowX,
                windowY = windowY,
                cornerAnchor = cornerAnchor,
                fullscreenDndEnabled = fullscreenDndEnabled,
                clickThroughLocked = clickThroughLocked,
                lmStudioUrl = lmStudioUrl,
                selectedModel = selectedModel,
                autoStartLmStudio = autoStartLmStudio,
                preferredLmStudioModel = preferredLmStudioModel,
                neuralTtsEnabled = neuralTtsEnabled,
                neuralTtsUrl = neuralTtsUrl,
                voiceLanguage = voiceLanguage,
                englishVoicePreset = englishVoicePreset,
                japaneseVoicePreset = japaneseVoicePreset,
                emotionProsodyEnabled = emotionProsodyEnabled,
                autoManageVoiceEngines = autoManageVoiceEngines,
                voiceVoxUrl = voiceVoxUrl,
                idleAutonomyEnabled = idleAutonomyEnabled,
                idleThoughtIntervalMinutes = idleThoughtIntervalMinutes,
                pomodoroWorkMinutes = pomodoroWorkMinutes,
                pomodoroShortBreakMinutes = pomodoroShortBreakMinutes,
                pomodoroLongBreakMinutes = pomodoroLongBreakMinutes,
                pomodoroCyclesBeforeLongBreak = pomodoroCyclesBeforeLongBreak,
                launchOnStartup = launchOnStartup,
                autoHideSpeechSeconds = autoHideSpeechSeconds,
                musicVolume = musicVolume,
                musicShuffle = musicShuffle,
                musicLoopMode = musicLoopMode,
                favoriteMusicTracks = favoriteMusicTracks != null ? new List<string>(favoriteMusicTracks) : new List<string>(),
                ambientRainVolume = ambientRainVolume,
                ambientSnowVolume = ambientSnowVolume,
                ambientChimesVolume = ambientChimesVolume,
                ambientNightVolume = ambientNightVolume,
                totalFocusMinutes = totalFocusMinutes,
                totalFocusSessions = totalFocusSessions,
                todayFocusMinutes = todayFocusMinutes,
                lastFocusDateIso = lastFocusDateIso,
                hudZenMode = hudZenMode,
                keepsakeSnowflakeUnlocked = keepsakeSnowflakeUnlocked,
                activeOutfitId = activeOutfitId,
                accessoryGlassesEnabled = accessoryGlassesEnabled,
                accessoryHeadphonesEnabled = accessoryHeadphonesEnabled,
                smartAutoAttireEnabled = smartAutoAttireEnabled,
                activeWardrobeSlotId = activeWardrobeSlotId,
                llmBackend = llmBackend,
                ollamaUrl = ollamaUrl,
                llamaCppUrl = llamaCppUrl,
                useDeepModelMode = useDeepModelMode,
                fastChatModel = fastChatModel,
                deepStudyModel = deepStudyModel,
                whisperUrl = whisperUrl,
                pushToTalkEnabled = pushToTalkEnabled,
                quietCompanionReactionsEnabled = quietCompanionReactionsEnabled,
                memoryDistillationEnabled = memoryDistillationEnabled,
                mcpCalendarIcsPath = mcpCalendarIcsPath,
                mcpGitRepoPath = mcpGitRepoPath,
                mcpStudyNotesDir = mcpStudyNotesDir,
                dailyBriefingEnabled = dailyBriefingEnabled,
                dailyBriefingMorningHour = dailyBriefingMorningHour,
                dailyBriefingEveningHour = dailyBriefingEveningHour,
                lastMorningBriefingDateIso = lastMorningBriefingDateIso,
                lastEveningBriefingDateIso = lastEveningBriefingDateIso,
                deskKeepsakeSlot = deskKeepsakeSlot,
                deskTeacupStyle = deskTeacupStyle,
                deskWallArtPreset = deskWallArtPreset,
                deskWallArtCustomPath = deskWallArtCustomPath,
                dailyFocusHistory = CloneFocusHistory(dailyFocusHistory),
                fullDuplexMicDevice = fullDuplexMicDevice,
                fullDuplexBargeInMultiplier = fullDuplexBargeInMultiplier,
                fullDuplexBackChannelEnabled = fullDuplexBackChannelEnabled,
                vramProfileMode = vramProfileMode,
                vramPromptPrefixCacheEnabled = vramPromptPrefixCacheEnabled,
                longevityModeEnabled = longevityModeEnabled,
                longevityPowerTier = longevityPowerTier,
                coldHibernateOnFullscreenGame = coldHibernateOnFullscreenGame,
                coldHibernateIdleMinutes = coldHibernateIdleMinutes,
                survivalKvQuantMode = survivalKvQuantMode,
                dynamicRenderScaleEnabled = dynamicRenderScaleEnabled,
                springBoneThrottleEnabled = springBoneThrottleEnabled,
                storageWriteCoalesceMs = storageWriteCoalesceMs
            };
        }

        private static List<DailyFocusBucketDto> CloneFocusHistory(List<DailyFocusBucketDto> source)
        {
            var copy = new List<DailyFocusBucketDto>(source != null ? source.Count : 0);
            if (source == null) return copy;
            for (int i = 0; i < source.Count; i++)
            {
                if (source[i] != null) copy.Add(source[i].Clone());
            }
            return copy;
        }
    }

    /// <summary>
    /// Desktop quick to-do entry.
    /// </summary>
    [Serializable]
    public sealed class TodoItemDto
    {
        public string id = string.Empty;
        public string title = string.Empty;
        public bool completed;
        public long createdAtMs;

        public TodoItemDto Clone()
        {
            return new TodoItemDto
            {
                id = id,
                title = title,
                completed = completed,
                createdAtMs = createdAtMs
            };
        }
    }

    /// <summary>
    /// Desktop local reminder entry matching Android PersonalAssistantAction.CompanionReminder.
    /// </summary>
    [Serializable]
    public sealed class CompanionReminderDto
    {
        public string id = string.Empty;
        public string title = string.Empty;
        public long dueAtMs;
        public int repeatIntervalMinutes;
        public bool enabled = true;
        public long updatedAtMs;
        public bool deleted;

        public CompanionReminderDto Clone()
        {
            return new CompanionReminderDto
            {
                id = id,
                title = title,
                dueAtMs = dueAtMs,
                repeatIntervalMinutes = repeatIntervalMinutes,
                enabled = enabled,
                updatedAtMs = updatedAtMs,
                deleted = deleted
            };
        }
    }

    /// <summary>
    /// Structured Quick Note entry matching Android PersonalAssistantAction.QuickNoteItem.
    /// </summary>
    [Serializable]
    public sealed class QuickNoteDto
    {
        public string id = string.Empty;
        public string title = string.Empty;
        public string body = string.Empty;
        public long createdAtMs;
        public long updatedAtMs;
        public bool deleted;
        public bool pinned;

        public QuickNoteDto Clone()
        {
            return new QuickNoteDto
            {
                id = id,
                title = title,
                body = body,
                createdAtMs = createdAtMs,
                updatedAtMs = updatedAtMs,
                deleted = deleted,
                pinned = pinned
            };
        }
    }

    /// <summary>
    /// Persisted DPAPI container for long-term structured Quick Notes.
    /// </summary>
    [Serializable]
    public sealed class QuickNoteStoreDto
    {
        public int version = 1;
        public List<QuickNoteDto> notes = new List<QuickNoteDto>();
    }

    /// <summary>
    /// Persisted container for quick to-dos and reminders.
    /// </summary>
    [Serializable]
    public sealed class TasksAndRemindersStateDto
    {
        public List<TodoItemDto> todos = new List<TodoItemDto>();
        public List<CompanionReminderDto> reminders = new List<CompanionReminderDto>();

        public TasksAndRemindersStateDto Clone()
        {
            var copy = new TasksAndRemindersStateDto();
            if (todos != null)
            {
                for (int i = 0; i < todos.Count; i++)
                {
                    if (todos[i] != null) copy.todos.Add(todos[i].Clone());
                }
            }

            if (reminders != null)
            {
                for (int i = 0; i < reminders.Count; i++)
                {
                    if (reminders[i] != null) copy.reminders.Add(reminders[i].Clone());
                }
            }

            return copy;
        }
    }

    public enum MemoryCategory
    {
        Identity = 0,
        Preferences = 1,
        Projects = 2,
        Milestones = 3
    }

    public static class MemoryCategoryHelper
    {
        public static MemoryCategory Parse(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return MemoryCategory.Preferences;
            switch (raw.Trim().ToLowerInvariant())
            {
                case "identity": return MemoryCategory.Identity;
                case "projects":
                case "project": return MemoryCategory.Projects;
                case "milestones":
                case "milestone": return MemoryCategory.Milestones;
                default: return MemoryCategory.Preferences;
            }
        }

        public static string Normalize(string raw)
        {
            return ToDisplayString(Parse(raw));
        }

        public static string ToDisplayString(MemoryCategory category)
        {
            return category switch
            {
                MemoryCategory.Identity => "Identity",
                MemoryCategory.Projects => "Projects",
                MemoryCategory.Milestones => "Milestones",
                _ => "Preferences"
            };
        }

        public static MemoryCategory InferCategoryFromText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return MemoryCategory.Preferences;
            string lower = text.Trim().ToLowerInvariant();
            if (lower.Contains("my name") || lower.Contains("call me") || lower.Contains("i am a ") ||
                lower.Contains("i'm a ") || lower.Contains("live in") || lower.Contains("timezone") ||
                lower.Contains("major in") || lower.Contains("role is"))
            {
                return MemoryCategory.Identity;
            }
            if (lower.Contains("finished") || lower.Contains("shipped") || lower.Contains("completed") ||
                lower.Contains("graduated") || lower.Contains("milestone") || lower.Contains("achieved") ||
                lower.Contains("unlocked"))
            {
                return MemoryCategory.Milestones;
            }
            if (lower.Contains("working on") || lower.Contains("project") || lower.Contains("building") ||
                lower.Contains("repo") || lower.Contains("studying") || lower.Contains("developing") ||
                lower.Contains("research"))
            {
                return MemoryCategory.Projects;
            }
            return MemoryCategory.Preferences;
        }
    }

    [Serializable]
    public sealed class MemoryBlockDto
    {
        public string id = string.Empty;
        public string category = "Preferences";
        public string content = string.Empty;
        public float confidence = 0.85f;
        public long createdAtMs;
        public long updatedAtMs;
        public string sourceSessionId = string.Empty;
        public bool isPinned;

        public MemoryBlockDto Clone()
        {
            return new MemoryBlockDto
            {
                id = id,
                category = category,
                content = content,
                confidence = confidence,
                createdAtMs = createdAtMs,
                updatedAtMs = updatedAtMs,
                sourceSessionId = sourceSessionId,
                isPinned = isPinned
            };
        }
    }

    [Serializable]
    public sealed class MemoryMindMapStoreDto
    {
        public bool hasSeeded;
        public List<MemoryBlockDto> blocks = new List<MemoryBlockDto>();
        public long lastDistilledAtMs;
    }

    [Serializable]
    public sealed class DailyFocusBucketDto
    {
        public string dateIso = string.Empty;
        public int focusMinutes;
        public int sessions;

        public DailyFocusBucketDto Clone()
        {
            return new DailyFocusBucketDto
            {
                dateIso = dateIso,
                focusMinutes = focusMinutes,
                sessions = sessions
            };
        }
    }

    /// <summary>
    /// Persisted DPAPI container for multi-year cold focus analytics buckets.
    /// </summary>
    [Serializable]
    public sealed class DailyFocusArchiveStoreDto
    {
        public int version = 1;
        public List<DailyFocusBucketDto> buckets = new List<DailyFocusBucketDto>();
    }

    [Serializable]
    public sealed class StoryArcProgressDto
    {
        public string arcId = string.Empty;
        public int currentChapterIndex;
        public List<string> completedChapterIds = new List<string>();
        public string lastChapterDateIso = string.Empty;
        public List<string> unlockedFlags = new List<string>();

        public StoryArcProgressDto Clone()
        {
            return new StoryArcProgressDto
            {
                arcId = arcId,
                currentChapterIndex = currentChapterIndex,
                completedChapterIds = completedChapterIds != null ? new List<string>(completedChapterIds) : new List<string>(),
                lastChapterDateIso = lastChapterDateIso,
                unlockedFlags = unlockedFlags != null ? new List<string>(unlockedFlags) : new List<string>()
            };
        }
    }

    [Serializable]
    public sealed class StoryArcStoreDto
    {
        public List<StoryArcProgressDto> arcs = new List<StoryArcProgressDto>();
    }

    [Serializable]
    public sealed class McpToolPermissionDto
    {
        public string toolName = string.Empty;
        public string decision = "AskBeforeRun";
        public string allowedScope = "ReadOnly";
        public long updatedAtMs;

        public McpToolPermissionDto Clone()
        {
            return new McpToolPermissionDto
            {
                toolName = toolName,
                decision = decision,
                allowedScope = allowedScope,
                updatedAtMs = updatedAtMs
            };
        }
    }

    [Serializable]
    public sealed class McpAuditEntryDto
    {
        public long timestampMs;
        public string toolName = string.Empty;
        public string scope = "ReadOnly";
        public string decision = "AskBeforeRun";
        public string summary = string.Empty;
        public string taintLabel = string.Empty;
        public string taintProvenance = string.Empty;

        public McpAuditEntryDto Clone()
        {
            return new McpAuditEntryDto
            {
                timestampMs = timestampMs,
                toolName = toolName,
                scope = scope,
                decision = decision,
                summary = summary,
                taintLabel = taintLabel,
                taintProvenance = taintProvenance
            };
        }
    }

    [Serializable]
    public sealed class McpBridgeStoreDto
    {
        public List<McpToolPermissionDto> permissions = new List<McpToolPermissionDto>();
        public List<McpAuditEntryDto> auditLog = new List<McpAuditEntryDto>();
        public List<McpUndoJournalEntryDto> undoJournal = new List<McpUndoJournalEntryDto>();

        public McpBridgeStoreDto Clone()
        {
            var copy = new McpBridgeStoreDto();
            if (permissions != null)
            {
                for (int i = 0; i < permissions.Count; i++)
                {
                    if (permissions[i] != null) copy.permissions.Add(permissions[i].Clone());
                }
            }
            if (auditLog != null)
            {
                for (int i = 0; i < auditLog.Count; i++)
                {
                    if (auditLog[i] != null) copy.auditLog.Add(auditLog[i].Clone());
                }
            }
            if (undoJournal != null)
            {
                for (int i = 0; i < undoJournal.Count; i++)
                {
                    if (undoJournal[i] != null) copy.undoJournal.Add(undoJournal[i].Clone());
                }
            }
            return copy;
        }
    }

    /// <summary>
    /// Persistent living mood, energy, trust XP, bond level, daily streak, additive reward unlocks,
    /// and circadian routine override shared 1:1 with Android CompanionBondState.
    /// </summary>
    [Serializable]
    public sealed class CompanionBondStateDto
    {
        public string mood = "Cozy";
        public float moodScore01 = 0.65f;
        public float energy01 = 0.75f;
        public int trustXp = 0;
        public int bondLevel = 1;
        public int dailyStreakDays = 0;
        public long lastInteractionUtcMs = 0L;
        public long stateUpdatedUtcMs = 0L;
        public List<string> unlockedRewardIds = new List<string>();
        public string routineOverride = "Auto";

        public static CompanionBondStateDto CreateDefault()
        {
            return new CompanionBondStateDto
            {
                mood = "Cozy",
                moodScore01 = 0.65f,
                energy01 = 0.75f,
                trustXp = 0,
                bondLevel = 1,
                dailyStreakDays = 0,
                lastInteractionUtcMs = 0L,
                stateUpdatedUtcMs = 0L,
                unlockedRewardIds = new List<string>(),
                routineOverride = "Auto"
            };
        }

        public CompanionBondStateDto Clone()
        {
            return new CompanionBondStateDto
            {
                mood = mood ?? "Cozy",
                moodScore01 = moodScore01,
                energy01 = energy01,
                trustXp = trustXp,
                bondLevel = bondLevel,
                dailyStreakDays = dailyStreakDays,
                lastInteractionUtcMs = lastInteractionUtcMs,
                stateUpdatedUtcMs = stateUpdatedUtcMs,
                unlockedRewardIds = unlockedRewardIds != null ? new List<string>(unlockedRewardIds) : new List<string>(),
                routineOverride = routineOverride ?? "Auto"
            };
        }
    }

    /// <summary>
    /// Portable Wardrobe 2.0 &amp; Live Fabric Studio preferences synced across Desktop &amp; Android via DTO v2.
    /// Device-local custom .glb file paths remain local and are never transmitted over LAN sync.
    /// </summary>
    [Serializable]
    public sealed class WardrobeStudioStateDto
    {
        public string fabricPresetId = "HonorAcademy";
        public string weaveMode = "Smooth";
        public string primaryTintHex = "#FFFFFF";
        public string accentTintHex = "#FFFFFF";
        public float roughness01 = 0.72f;
        public float sheen01 = 0.0f;
        public float metallicTrim01 = 0.0f;
        public string eyewearId = "None";
        public string headwearId = "None";
        public string neckwearId = "None";
        public string shouldersId = "None";
        public bool deskChairCollidersEnabled = true;
        public long updatedAtUtcMs;

        public static WardrobeStudioStateDto CreateDefault() => new WardrobeStudioStateDto();

        public WardrobeStudioStateDto Clone()
        {
            return new WardrobeStudioStateDto
            {
                fabricPresetId = fabricPresetId,
                weaveMode = weaveMode,
                primaryTintHex = primaryTintHex,
                accentTintHex = accentTintHex,
                roughness01 = roughness01,
                sheen01 = sheen01,
                metallicTrim01 = metallicTrim01,
                eyewearId = eyewearId,
                headwearId = headwearId,
                neckwearId = neckwearId,
                shouldersId = shouldersId,
                deskChairCollidersEnabled = deskChairCollidersEnabled,
                updatedAtUtcMs = updatedAtUtcMs
            };
        }

        public FabricStudioProfile ToFabricProfile()
        {
            return new FabricStudioProfile
            {
                presetId = fabricPresetId,
                weaveMode = weaveMode,
                primaryTintHex = primaryTintHex,
                accentTintHex = accentTintHex,
                roughness01 = roughness01,
                sheen01 = sheen01,
                metallicTrim01 = metallicTrim01
            };
        }
    }

    /// <summary>
    /// Portable Socratic Chalkboard Debate takeaway card synced across Desktop &amp; Android via DTO v2.
    /// </summary>
    [Serializable]
    public sealed class SocraticDebateTakeawayDto
    {
        public string takeawayId = string.Empty;
        public string topic = string.Empty;
        public string proSummary = string.Empty;
        public string conSummary = string.Empty;
        public string synthesis = string.Empty;
        public List<string> citations = new List<string>();
        public string sourceDocId = string.Empty;
        public string fsrsCardKey = string.Empty;
        public long createdAtUtcMs;
        public long updatedAtUtcMs;
        public bool deleted;

        public SocraticDebateTakeawayDto Clone()
        {
            return new SocraticDebateTakeawayDto
            {
                takeawayId = takeawayId,
                topic = topic,
                proSummary = proSummary,
                conSummary = conSummary,
                synthesis = synthesis,
                citations = citations != null ? new List<string>(citations) : new List<string>(),
                sourceDocId = sourceDocId,
                fsrsCardKey = fsrsCardKey,
                createdAtUtcMs = createdAtUtcMs,
                updatedAtUtcMs = updatedAtUtcMs,
                deleted = deleted
            };
        }
    }

    /// <summary>
    /// Portable Socratic Chalkboard Debate Team state &amp; saved takeaways synced across Desktop &amp; Android via DTO v2.
    /// </summary>
    [Serializable]
    public sealed class SocraticDebateStateDto
    {
        public const string PartnerAnimeClassmate = "AnimeClassmate";
        public const string PartnerSemiRealProfessor = "SemiRealProfessor";
        public const string PartnerRosterPartner = "RosterPartner";

        public string activePartnerPresetId = PartnerAnimeClassmate;
        public string activePartnerCharacterId = string.Empty;
        public bool boardVisibleOnDesk = true;
        public int completedDebatesCount;
        public List<SocraticDebateTakeawayDto> savedTakeaways = new List<SocraticDebateTakeawayDto>();
        public long updatedAtUtcMs;

        public static SocraticDebateStateDto CreateDefault() => new SocraticDebateStateDto();

        public SocraticDebateStateDto Clone()
        {
            var copy = new SocraticDebateStateDto
            {
                activePartnerPresetId = activePartnerPresetId,
                activePartnerCharacterId = activePartnerCharacterId,
                boardVisibleOnDesk = boardVisibleOnDesk,
                completedDebatesCount = completedDebatesCount,
                savedTakeaways = new List<SocraticDebateTakeawayDto>(savedTakeaways != null ? savedTakeaways.Count : 0),
                updatedAtUtcMs = updatedAtUtcMs
            };
            if (savedTakeaways != null)
            {
                for (int i = 0; i < savedTakeaways.Count; i++)
                {
                    if (savedTakeaways[i] != null) copy.savedTakeaways.Add(savedTakeaways[i].Clone());
                }
            }
            return copy;
        }
    }

    /// <summary>
    /// Portable Living Memory Scrapbook chapter synced across Desktop &amp; Android via DTO v2.
    /// </summary>
    [Serializable]
    public sealed class ScrapbookChapterDto
    {
        public string chapterId = string.Empty;
        public string title = string.Empty;
        public string summary = string.Empty;
        public string stagePreset = "Cozy Study Desk";
        public List<string> sourceMemoryIds = new List<string>();
        public string sourcePhotoEntryId = string.Empty;
        public string focusSummary = string.Empty;
        public string episodeId = string.Empty;
        public bool approvedForEpisodes = true;
        public bool deleted;
        public long createdAtUtcMs;
        public long updatedAtUtcMs;

        public ScrapbookChapterDto Clone()
        {
            return new ScrapbookChapterDto
            {
                chapterId = chapterId,
                title = title,
                summary = summary,
                stagePreset = stagePreset,
                sourceMemoryIds = sourceMemoryIds != null ? new List<string>(sourceMemoryIds) : new List<string>(),
                sourcePhotoEntryId = sourcePhotoEntryId,
                focusSummary = focusSummary,
                episodeId = episodeId,
                approvedForEpisodes = approvedForEpisodes,
                deleted = deleted,
                createdAtUtcMs = createdAtUtcMs,
                updatedAtUtcMs = updatedAtUtcMs
            };
        }
    }

    /// <summary>
    /// Portable Living Memory Scrapbook &amp; Anniversary Episodes state synced across Desktop &amp; Android via DTO v2.
    /// </summary>
    [Serializable]
    public sealed class ScrapbookStateDto
    {
        public const int MaxChapters = 24;
        public const int MaxWatchedEpisodes = 16;
        public const int MaxRedactedMemoryIds = 128;
        public const int MaxSourceMemoryIdsPerChapter = 12;

        public string firstCompanionDayIso = string.Empty;
        public List<ScrapbookChapterDto> chapters = new List<ScrapbookChapterDto>();
        public List<string> watchedAnniversaryEpisodeIds = new List<string>();
        public List<string> redactedMemoryIds = new List<string>();
        public long updatedAtUtcMs;

        public static ScrapbookStateDto CreateDefault() => new ScrapbookStateDto();

        public ScrapbookStateDto Clone()
        {
            var copy = new ScrapbookStateDto
            {
                firstCompanionDayIso = firstCompanionDayIso,
                chapters = new List<ScrapbookChapterDto>(chapters != null ? chapters.Count : 0),
                watchedAnniversaryEpisodeIds = watchedAnniversaryEpisodeIds != null ? new List<string>(watchedAnniversaryEpisodeIds) : new List<string>(),
                redactedMemoryIds = redactedMemoryIds != null ? new List<string>(redactedMemoryIds) : new List<string>(),
                updatedAtUtcMs = updatedAtUtcMs
            };
            if (chapters != null)
            {
                for (int i = 0; i < chapters.Count; i++)
                {
                    if (chapters[i] != null) copy.chapters.Add(chapters[i].Clone());
                }
            }
            return copy;
        }
    }

    /// <summary>
    /// Portable JSON backup bundle compatible with Android CompanionModels exports.
    /// </summary>
    [Serializable]
    public sealed class CompanionBackupBundleDto
    {
        public const int CurrentSchemaVersion = 2;

        public int schemaVersion = CurrentSchemaVersion;
        public long exportedAtMs;
        public CompanionSettingsDto settings = new CompanionSettingsDto();
        public DesktopSettingsDto desktopSettings = new DesktopSettingsDto();
        public List<string> pinnedMemories = new List<string>();
        public List<MemoryBlockDto> memoryBlocks = new List<MemoryBlockDto>();
        public List<ChatMessageDto> chatHistory = new List<ChatMessageDto>();
        public List<TodoItemDto> todos = new List<TodoItemDto>();
        public List<CompanionReminderDto> reminders = new List<CompanionReminderDto>();
        public List<QuickNoteDto> quickNotes = new List<QuickNoteDto>();
        public List<StoryArcProgressDto> storyArcs = new List<StoryArcProgressDto>();
        public CharacterRosterStoreDto characterRoster;
        public List<RagDocumentSummaryDto> ragDocuments = new List<RagDocumentSummaryDto>();
        public List<PhotoDiaryEntrySummaryDto> photoDiaryEntries = new List<PhotoDiaryEntrySummaryDto>();
        public List<ModPackSummaryDto> creatorPacks = new List<ModPackSummaryDto>();
        public CompanionBondStateDto companionBondState = CompanionBondStateDto.CreateDefault();
        public List<FsrsCardStateDto> fsrsCards = new List<FsrsCardStateDto>();
        public PhotoWallStateDto photoWallState = PhotoWallStateDto.CreateDefault();
        public WardrobeStudioStateDto wardrobeStudioState = WardrobeStudioStateDto.CreateDefault();
        public SocraticDebateStateDto socraticDebateState = SocraticDebateStateDto.CreateDefault();
        public ScrapbookStateDto scrapbookState = ScrapbookStateDto.CreateDefault();
        public ChoreographyCoachStateDto choreographyCoachState = ChoreographyCoachStateDto.CreateDefault();
        public CrdtSyncMetaDto crdtSyncMeta = null;
    }

    /// <summary>
    /// Per-routine personal best record for Roadmap #18 (C7) Live Webcam Choreography Coach &amp; Rhythm Showdown.
    /// Matches Android CompanionModels.ChoreographyCoachRecord 1:1 (8 fields).
    /// </summary>
    [Serializable]
    public sealed class ChoreographyCoachRecordDto
    {
        public string routineId = string.Empty;
        public string routineDisplayName = string.Empty;
        public int bestScore;
        public float bestAccuracy01;
        public int bestMaxCombo;
        public int sessionsCompleted;
        public long lastPlayedAtUtcMs;
        public long updatedAtUtcMs;

        public ChoreographyCoachRecordDto Clone()
        {
            return new ChoreographyCoachRecordDto
            {
                routineId = routineId,
                routineDisplayName = routineDisplayName,
                bestScore = bestScore,
                bestAccuracy01 = bestAccuracy01,
                bestMaxCombo = bestMaxCombo,
                sessionsCompleted = sessionsCompleted,
                lastPlayedAtUtcMs = lastPlayedAtUtcMs,
                updatedAtUtcMs = updatedAtUtcMs
            };
        }
    }

    /// <summary>
    /// Encrypted synced state for Roadmap #18 (C7) Live Webcam Choreography Coach &amp; Rhythm Showdown.
    /// Matches Android CompanionModels.ChoreographyCoachState 1:1 (5 fields).
    /// </summary>
    [Serializable]
    public sealed class ChoreographyCoachStateDto
    {
        public const int MaxRecords = 64;

        public int latencyOffsetMs;
        public int totalSessionsCompleted;
        public int totalPerfectBeats;
        public List<ChoreographyCoachRecordDto> records = new List<ChoreographyCoachRecordDto>();
        public long updatedAtUtcMs;

        public static ChoreographyCoachStateDto CreateDefault() => new ChoreographyCoachStateDto();

        public ChoreographyCoachStateDto Clone()
        {
            var copy = new ChoreographyCoachStateDto
            {
                latencyOffsetMs = latencyOffsetMs,
                totalSessionsCompleted = totalSessionsCompleted,
                totalPerfectBeats = totalPerfectBeats,
                records = new List<ChoreographyCoachRecordDto>(records != null ? records.Count : 0),
                updatedAtUtcMs = updatedAtUtcMs
            };
            if (records != null)
            {
                for (int i = 0; i < records.Count; i++)
                {
                    if (records[i] != null) copy.records.Add(records[i].Clone());
                }
            }
            return copy;
        }
    }

    /// <summary>
    /// Per-domain CRDT delta watermark entry for Roadmap #12 (U18) Continuous Encrypted LAN CRDT Mesh Sync.
    /// Matches Android CompanionModels.CrdtDomainWatermark 1:1 (2 fields).
    /// </summary>
    [Serializable]
    public sealed class CrdtDomainWatermarkDto
    {
        public string domain = string.Empty;
        public long watermarkMs;

        public CrdtDomainWatermarkDto Clone()
        {
            return new CrdtDomainWatermarkDto
            {
                domain = domain,
                watermarkMs = watermarkMs
            };
        }
    }

    /// <summary>
    /// Per-item CRDT deletion tombstone entry for Roadmap #12 (U18) Continuous Encrypted LAN CRDT Mesh Sync.
    /// Matches Android CompanionModels.CrdtTombstone 1:1 (3 fields).
    /// </summary>
    [Serializable]
    public sealed class CrdtTombstoneDto
    {
        public string domain = string.Empty;
        public string itemId = string.Empty;
        public long deletedAtMs;

        public CrdtTombstoneDto Clone()
        {
            return new CrdtTombstoneDto
            {
                domain = domain,
                itemId = itemId,
                deletedAtMs = deletedAtMs
            };
        }
    }

    /// <summary>
    /// Hybrid logical clock &amp; domain delta watermark metadata for Roadmap #12 (U18) LAN CRDT Mesh Sync.
    /// Matches Android CompanionModels.CrdtSyncMeta 1:1 (4 fields).
    /// </summary>
    [Serializable]
    public sealed class CrdtSyncMetaDto
    {
        public const int MaxDomainWatermarks = 32;
        public const int MaxTombstones = 512;

        public string peerId = string.Empty;
        public long hlcUtcMs;
        public List<CrdtDomainWatermarkDto> domainWatermarks = new List<CrdtDomainWatermarkDto>();
        public List<CrdtTombstoneDto> tombstones = new List<CrdtTombstoneDto>();

        public static CrdtSyncMetaDto CreateDefault() => new CrdtSyncMetaDto();

        public CrdtSyncMetaDto Clone()
        {
            var copy = new CrdtSyncMetaDto
            {
                peerId = peerId,
                hlcUtcMs = hlcUtcMs,
                domainWatermarks = new List<CrdtDomainWatermarkDto>(domainWatermarks != null ? domainWatermarks.Count : 0),
                tombstones = new List<CrdtTombstoneDto>(tombstones != null ? tombstones.Count : 0)
            };
            if (domainWatermarks != null)
            {
                for (int i = 0; i < domainWatermarks.Count; i++)
                {
                    if (domainWatermarks[i] != null) copy.domainWatermarks.Add(domainWatermarks[i].Clone());
                }
            }
            if (tombstones != null)
            {
                for (int i = 0; i < tombstones.Count; i++)
                {
                    if (tombstones[i] != null) copy.tombstones.Add(tombstones[i].Clone());
                }
            }
            return copy;
        }
    }

    /// <summary>
    /// Internal encrypted store envelope tracking whether initial default welcome message was seeded.
    /// </summary>
    [Serializable]
    public sealed class ChatHistoryStoreDto
    {
        public bool hasSeeded;
        public List<ChatMessageDto> messages = new List<ChatMessageDto>();
    }

    /// <summary>
    /// Internal encrypted store envelope tracking whether default pinned memories were seeded.
    /// </summary>
    [Serializable]
    public sealed class PinnedMemoriesStoreDto
    {
        public bool hasSeeded;
        public List<string> memories = new List<string>();
    }

    /// <summary>
    /// Published on CompanionEventBus when a new chat message is persisted.
    /// </summary>
    public readonly struct ChatMessageAddedEvent
    {
        public readonly ChatMessageDto Message;

        public ChatMessageAddedEvent(ChatMessageDto message)
        {
            Message = message;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when the local LLM connection state updates.
    /// </summary>
    public readonly struct LlmStatusChangedEvent
    {
        public readonly LlmConnectionState State;
        public readonly string BackendLabel;
        public readonly string StatusNote;

        public LlmStatusChangedEvent(LlmConnectionState state, string backendLabel, string statusNote)
        {
            State = state;
            BackendLabel = backendLabel ?? string.Empty;
            StatusNote = statusNote ?? string.Empty;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when companion or desktop settings are persisted.
    /// </summary>
    public readonly struct SettingsUpdatedEvent
    {
        public readonly CompanionSettingsDto CompanionSettings;
        public readonly DesktopSettingsDto DesktopSettings;

        public SettingsUpdatedEvent(CompanionSettingsDto companionSettings, DesktopSettingsDto desktopSettings)
        {
            CompanionSettings = companionSettings;
            DesktopSettings = desktopSettings;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when to-dos or reminders are updated.
    /// </summary>
    public readonly struct TasksAndRemindersUpdatedEvent
    {
        public readonly TasksAndRemindersStateDto State;

        public TasksAndRemindersUpdatedEvent(TasksAndRemindersStateDto state)
        {
            State = state;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when the categorized Memory Mind Map is updated.
    /// </summary>
    public readonly struct MemoryMindMapUpdatedEvent
    {
        public readonly IReadOnlyList<MemoryBlockDto> Blocks;

        public MemoryMindMapUpdatedEvent(IReadOnlyList<MemoryBlockDto> blocks)
        {
            Blocks = blocks;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when structured Quick Notes are created, updated, or synced.
    /// </summary>
    public readonly struct QuickNotesUpdatedEvent
    {
        public readonly IReadOnlyList<QuickNoteDto> Notes;

        public QuickNotesUpdatedEvent(IReadOnlyList<QuickNoteDto> notes)
        {
            Notes = notes;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when Miyuki's living mood, energy, bond level, or circadian routine updates.
    /// </summary>
    public readonly struct CompanionBondStateChangedEvent
    {
        public readonly CompanionBondStateDto State;
        public readonly string ActiveRoutineSlot;
        public readonly bool IsExternalSync;

        public CompanionBondStateChangedEvent(
            CompanionBondStateDto state,
            string activeRoutineSlot = null,
            bool isExternalSync = false)
        {
            State = state;
            ActiveRoutineSlot = activeRoutineSlot ?? string.Empty;
            IsExternalSync = isExternalSync;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when Wardrobe 2.0 &amp; Live Fabric Studio state updates or syncs.
    /// </summary>
    public readonly struct WardrobeStudioStateUpdatedEvent
    {
        public readonly WardrobeStudioStateDto State;
        public readonly string StatusNote;
        public readonly bool IsExternalSync;

        public WardrobeStudioStateUpdatedEvent(
            WardrobeStudioStateDto state,
            string statusNote = null,
            bool isExternalSync = false)
        {
            State = state;
            StatusNote = statusNote ?? string.Empty;
            IsExternalSync = isExternalSync;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when Socratic Chalkboard Debate Team state updates or syncs.
    /// </summary>
    public readonly struct SocraticDebateStateUpdatedEvent
    {
        public readonly SocraticDebateStateDto State;
        public readonly string StatusNote;
        public readonly bool IsExternalSync;

        public SocraticDebateStateUpdatedEvent(
            SocraticDebateStateDto state,
            string statusNote = null,
            bool isExternalSync = false)
        {
            State = state;
            StatusNote = statusNote ?? string.Empty;
            IsExternalSync = isExternalSync;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when Living Memory Scrapbook &amp; Anniversary Episodes state updates or syncs.
    /// </summary>
    public readonly struct ScrapbookStateUpdatedEvent
    {
        public readonly ScrapbookStateDto State;
        public readonly string StatusNote;
        public readonly bool IsExternalSync;

        public ScrapbookStateUpdatedEvent(
            ScrapbookStateDto state,
            string statusNote = null,
            bool isExternalSync = false)
        {
            State = state;
            StatusNote = statusNote ?? string.Empty;
            IsExternalSync = isExternalSync;
        }
    }

    /// <summary>
    /// Published on CompanionEventBus when Live Webcam Choreography Coach &amp; Rhythm Showdown state updates or syncs.
    /// </summary>
    public readonly struct ChoreographyCoachStateUpdatedEvent
    {
        public readonly ChoreographyCoachStateDto State;
        public readonly string StatusNote;
        public readonly bool IsExternalSync;

        public ChoreographyCoachStateUpdatedEvent(
            ChoreographyCoachStateDto state,
            string statusNote = null,
            bool isExternalSync = false)
        {
            State = state;
            StatusNote = statusNote ?? string.Empty;
            IsExternalSync = isExternalSync;
        }
    }
}
