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
        public BodyProportionsDto bodyProportions = new BodyProportionsDto();

        public CompanionSettingsDto Clone()
        {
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
                bodyProportions = bodyProportions != null ? bodyProportions.Clone() : new BodyProportionsDto()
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
                quietCompanionReactionsEnabled = quietCompanionReactionsEnabled
            };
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
    /// Desktop local reminder entry.
    /// </summary>
    [Serializable]
    public sealed class CompanionReminderDto
    {
        public string id = string.Empty;
        public string title = string.Empty;
        public long dueAtMs;
        public int repeatIntervalMinutes;
        public bool enabled = true;

        public CompanionReminderDto Clone()
        {
            return new CompanionReminderDto
            {
                id = id,
                title = title,
                dueAtMs = dueAtMs,
                repeatIntervalMinutes = repeatIntervalMinutes,
                enabled = enabled
            };
        }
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

    /// <summary>
    /// Portable JSON backup bundle compatible with Android CompanionModels exports.
    /// </summary>
    [Serializable]
    public sealed class CompanionBackupBundleDto
    {
        public const int CurrentSchemaVersion = 1;

        public int schemaVersion = CurrentSchemaVersion;
        public long exportedAtMs;
        public CompanionSettingsDto settings = new CompanionSettingsDto();
        public DesktopSettingsDto desktopSettings = new DesktopSettingsDto();
        public List<string> pinnedMemories = new List<string>();
        public List<ChatMessageDto> chatHistory = new List<ChatMessageDto>();
        public List<TodoItemDto> todos = new List<TodoItemDto>();
        public List<CompanionReminderDto> reminders = new List<CompanionReminderDto>();
    }

    /// <summary>
    /// Internal encrypted store envelope tracking whether initial default welcome message was seeded.
    /// </summary>
    [Serializable]
    internal sealed class ChatHistoryStoreDto
    {
        public bool hasSeeded;
        public List<ChatMessageDto> messages = new List<ChatMessageDto>();
    }

    /// <summary>
    /// Internal encrypted store envelope tracking whether default pinned memories were seeded.
    /// </summary>
    [Serializable]
    internal sealed class PinnedMemoriesStoreDto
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
}
