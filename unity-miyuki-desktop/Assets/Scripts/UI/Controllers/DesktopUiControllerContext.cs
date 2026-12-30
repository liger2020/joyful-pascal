using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Activities;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Shared service registry, UI state, and cross-controller helper hub passed to all <see cref="IDrawerController"/> instances.
    /// </summary>
    internal sealed class DesktopUiControllerContext
    {
        public CompanionContext CompanionContext;
        public CompanionEventBus EventBus;
        public MiyukiUnityBridge Bridge;
        public IWindowNativeAdapter WindowAdapter;
        public IAvatarRuntimeLoader AvatarLoader;
        public ICompanionStorage Storage;
        public ILlmProvider LlmProvider;
        public IGpuVramBudgetScheduler VramBudgetScheduler;
        public MiyukiLongevityService LongevityService;
        public McpActionUndoJournal McpUndoJournal;
        public ILmStudioProcessManager LmStudioManager;
        public DesktopWindowController WindowController;
        public DesktopVoiceManager VoiceManager;
        public IVoiceSidecarManager VoiceSidecarManager;
        public ISttProvider SttProvider;
        public DesktopPushToTalkController PushToTalkController;
        public IdleAutonomyController AutonomyController;
        public PomodoroFocusController PomodoroController;
        public ReminderAndTodoController ReminderController;
        public WindowsStartupManager StartupManager;
        public MemoryDistillationService MemoryDistillationService;
        public LocalMcpBridgeService McpBridgeService;
        public LanQrSyncService LanQrSyncService;
        public TextToDanceService TextToDanceService;
        public MixamoFbxImportService MixamoFbxImportService;
        public MiyukiSoundscapeMixer SoundscapeMixer;
        public MiyukiStoryController StoryController;
        public CharacterRosterService RosterService;
        public GroupChatDirectorService GroupChatService;
        public WatchAlongVlmService WatchAlongService;
        public LocalRagStudyService RagStudyService;
        public MusicVideoDirectorService MusicVideoDirectorService;
        public WebcamPoseMirrorService WebcamPoseMirrorService;
        public ChoreographyCoachService ChoreographyCoachService;
        public PhotoModeDiaryService PhotoModeDiaryService;
        public LivingPhotoWallService LivingPhotoWallService;
        public LivingScrapbookService LivingScrapbookService;
        public WardrobeStudioService WardrobeStudioService;
        public FullDuplexVoiceService FullDuplexVoiceService;
        public MiyukiSingingService SingingService;
        public VirtualCameraOutputService VirtualCameraService;
        public AudioStemRoutingService AudioStemRoutingService;
        public CreatorModPackService CreatorModPackService;
        public LookDevShaderLabService LookDevShaderLabService;
        public PersonalAssistantActionService PersonalAssistantService;
        public CompanionBondAndRoutineService BondAndRoutine;
        public LanternGuardrailsService LanternGuardrailsService;
        public RpsMiniActivityService RpsActivityService;
        public DoodleGuessActivityService DoodleActivityService;
        public StudyTriviaActivityService StudyTriviaService;
        public SocraticDebateService SocraticDebateService;

        public DesktopUiThemeResources Theme;
        public DesktopUiView View;

        public CompanionSettingsDto CompanionSettings = new CompanionSettingsDto();
        public DesktopSettingsDto DesktopSettings = new DesktopSettingsDto();
        public readonly List<string> DiscoveredModels = new List<string>();
        public readonly List<string> DownloadedCliModels = new List<string>();

        public ActiveDrawer ActiveDrawer = ActiveDrawer.None;
        public bool SuppressUiEvents;
        public bool IsInitialized;
        public bool IsShutdown;
        public CancellationToken ShutdownToken;

        public VoiceEngineStatus LastVoiceEngineStatus = VoiceEngineStatus.Stopped;
        public string LastVoiceEngineDetail = string.Empty;
        public WhisperSttStatus LastWhisperStatus = WhisperSttStatus.Stopped;
        public string LastWhisperDetail = string.Empty;

        // Cross-controller coordination delegates wired by DesktopCompanionUi
        public Action<ActiveDrawer> OnSetActiveDrawer;
        public Action<ActiveDrawer> OnToggleDrawer;
        public Action OnResetPointerIdle;
        public Action OnApplyAllSettingsToServices;
        public Action OnRefreshAllFromStorage;
        public Action OnSyncSettingsControlsFromDto;
        public Action<string, string, string, bool> OnShowSpeechBubble;
        public Action OnHideSpeechBubble;
        public Func<string, bool, string, Task<LlmChatResponse>> OnSendChatMessageAsync;
        public Func<string, Task<LmStudioConnectResult>> OnConnectAndLoadLmStudioAsync;
        public Action OnRebuildChatHistory;
        public Action OnRebuildTasksAndReminders;
        public Action OnRebuildMemoriesList;
        public Action OnRebuildModelsList;
        public Action<bool> OnUpdatePomodoroLabels;
        public Action<int, int, int> OnAdjustPomodoroMinutes;
        public Action OnSyncSetupWizardControls;
        public Action OnSyncStudioControlsFromDto;
        public Action OnSyncImportCalibrationControls;
        public Action OnUpdateDanceUiControls;
        public Action<bool> OnUpdateWardrobeControls;
        public Action OnSyncBackdropCustomizations;
        public Action OnToggleDanceMode;
        public Action OnToggleDanceStage;
        public Func<Task> OnImportExternalDanceAsync;
        public Action OnCycleAvatarRenderStyle;
        public Action OnUpdateRenderStyleButtonLabel;
        public Action OnToggleVoiceLanguage;
        public Action OnCycleVoicePreset;
        public Action OnUpdateStudioPillDockHighlights;
        public Action OnOpenShowdownCoach;

        /// <summary>
        /// Resolves all services from <paramref name="context"/> and constructs a shared controller context.
        /// </summary>
        public static DesktopUiControllerContext Create(CompanionContext context)
        {
            var ctx = new DesktopUiControllerContext
            {
                CompanionContext = context,
                EventBus = context.EventBus,
                Bridge = context.Bridge,
                WindowAdapter = context.WindowAdapter,
                AvatarLoader = context.AvatarLoader
            };

            context.TryGetService(out ctx.Storage);
            context.TryGetService(out ctx.LlmProvider);
            context.TryGetService(out ctx.VramBudgetScheduler);
            context.TryGetService(out ctx.LongevityService);
            context.TryGetService(out ctx.LanternGuardrailsService);
            context.TryGetService(out ctx.McpUndoJournal);
            context.TryGetService(out ctx.LmStudioManager);
            context.TryGetService(out ctx.WindowController);
            context.TryGetService(out ctx.VoiceManager);
            context.TryGetService(out ctx.VoiceSidecarManager);
            context.TryGetService(out ctx.SttProvider);
            context.TryGetService(out ctx.PushToTalkController);
            context.TryGetService(out ctx.AutonomyController);
            context.TryGetService(out ctx.PomodoroController);
            context.TryGetService(out ctx.ReminderController);
            context.TryGetService(out ctx.StartupManager);
            context.TryGetService(out ctx.MemoryDistillationService);
            context.TryGetService(out ctx.McpBridgeService);
            context.TryGetService(out ctx.LanQrSyncService);
            context.TryGetService(out ctx.TextToDanceService);
            context.TryGetService(out ctx.MixamoFbxImportService);
            context.TryGetService(out ctx.SoundscapeMixer);
            context.TryGetService(out ctx.StoryController);
            context.TryGetService(out ctx.RosterService);
            context.TryGetService(out ctx.GroupChatService);
            context.TryGetService(out ctx.WatchAlongService);
            context.TryGetService(out ctx.RagStudyService);
            context.TryGetService(out ctx.SocraticDebateService);
            context.TryGetService(out ctx.MusicVideoDirectorService);
            context.TryGetService(out ctx.WebcamPoseMirrorService);
            context.TryGetService(out ctx.ChoreographyCoachService);
            context.TryGetService(out ctx.PhotoModeDiaryService);
            context.TryGetService(out ctx.LivingPhotoWallService);
            context.TryGetService(out ctx.LookDevShaderLabService);
            context.TryGetService(out ctx.LivingScrapbookService);
            context.TryGetService(out ctx.WardrobeStudioService);
            context.TryGetService(out ctx.FullDuplexVoiceService);
            context.TryGetService(out ctx.SingingService);
            context.TryGetService(out ctx.VirtualCameraService);
            context.TryGetService(out ctx.AudioStemRoutingService);
            context.TryGetService(out ctx.CreatorModPackService);
            context.TryGetService(out ctx.PersonalAssistantService);
            context.TryGetService(out ctx.BondAndRoutine);
            context.TryGetService(out ctx.RpsActivityService);
            context.TryGetService(out ctx.DoodleActivityService);
            context.TryGetService(out ctx.StudyTriviaService);

            if (ctx.VoiceSidecarManager != null)
            {
                ctx.LastVoiceEngineStatus = ctx.VoiceSidecarManager.ActiveStatus;
                ctx.LastVoiceEngineDetail = ctx.VoiceSidecarManager.ActiveStatusDetail;
            }
            if (ctx.SttProvider != null)
            {
                ctx.LastWhisperStatus = ctx.SttProvider.Status;
                ctx.LastWhisperDetail = ctx.SttProvider.LastStatusDetail;
            }
            return ctx;
        }

        public void SetActiveDrawer(ActiveDrawer drawer) => OnSetActiveDrawer?.Invoke(drawer);
        public void ToggleDrawer(ActiveDrawer drawer) => OnToggleDrawer?.Invoke(drawer);
        public void ResetPointerIdle() => OnResetPointerIdle?.Invoke();
        public void ApplyAllSettingsToServices() => OnApplyAllSettingsToServices?.Invoke();
        public void RefreshAllFromStorage() => OnRefreshAllFromStorage?.Invoke();
        public void SyncSettingsControlsFromDto() => OnSyncSettingsControlsFromDto?.Invoke();
        public void ShowSpeechBubble(string text, string emotion = "neutral", string gesture = "Idle", bool autoHide = true) =>
            OnShowSpeechBubble?.Invoke(text, emotion, gesture, autoHide);
        public void HideSpeechBubble() => OnHideSpeechBubble?.Invoke();
        public void RebuildChatHistory() => OnRebuildChatHistory?.Invoke();
        public void RebuildTasksAndReminders() => OnRebuildTasksAndReminders?.Invoke();
        public void RebuildMemoriesList() => OnRebuildMemoriesList?.Invoke();
        public void RebuildModelsList() => OnRebuildModelsList?.Invoke();
        public void UpdatePomodoroLabels(bool force) => OnUpdatePomodoroLabels?.Invoke(force);
        public void AdjustPomodoroMinutes(int workDelta = 0, int shortDelta = 0, int longDelta = 0) =>
            OnAdjustPomodoroMinutes?.Invoke(workDelta, shortDelta, longDelta);
        public void SyncSetupWizardControls() => OnSyncSetupWizardControls?.Invoke();
        public void SyncStudioControlsFromDto() => OnSyncStudioControlsFromDto?.Invoke();
        public void SyncImportCalibrationControls() => OnSyncImportCalibrationControls?.Invoke();
        public void UpdateDanceUiControls() => OnUpdateDanceUiControls?.Invoke();
        public void UpdateWardrobeControls(bool preserveStatusText = false) => OnUpdateWardrobeControls?.Invoke(preserveStatusText);
        public void SyncBackdropCustomizations() => OnSyncBackdropCustomizations?.Invoke();
        public void UpdateStudioPillDockHighlights() => OnUpdateStudioPillDockHighlights?.Invoke();

        public void SaveCompanionSettings() => Storage?.SaveCompanionSettings(CompanionSettings);
        public void SaveDesktopSettings() => Storage?.SaveDesktopSettings(DesktopSettings);

        public void SaveCurrentWindowRectToDesktopSettings()
        {
            if (WindowAdapter == null || WindowController == null) return;
            WindowRect rect = WindowAdapter.GetWindowRect();
            if (rect.IsValid)
            {
                DesktopSettings.windowX = rect.X;
                DesktopSettings.windowY = rect.Y;
            }
            DesktopSettings.scale = WindowController.CurrentScale;
            DesktopSettings.windowMode = WindowController.CurrentMode.ToString();
            SaveDesktopSettings();
        }

        public void SetSettingsFeedback(string message, bool isError)
        {
            if (View?.SettingsFeedbackText == null) return;
            View.SettingsFeedbackText.text = message ?? string.Empty;
            View.SettingsFeedbackText.color = isError ? DesktopUiTheme.AccentDanger : DesktopUiTheme.AccentEmerald;
        }

        public bool IsJapaneseLanguageActive()
        {
            return DesktopSettings != null &&
                   VoiceProsodyMapper.ParseLanguage(DesktopSettings.voiceLanguage) == VoiceLanguage.Japanese;
        }

        public string GetActiveVoicePresetDisplayName(VoiceLanguage lang)
        {
            string rawId = lang == VoiceLanguage.Japanese
                ? DesktopSettings?.japaneseVoicePreset
                : DesktopSettings?.englishVoicePreset;
            string normalizedId = VoiceProsodyMapper.NormalizePresetId(lang, rawId);
            IReadOnlyList<VoicePresetOption> options = lang == VoiceLanguage.Japanese
                ? VoiceProsodyMapper.GetPresetsForLanguage(lang)
                : VoiceProsodyMapper.GetAllEnglishPresets();

            for (int i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i].Id, normalizedId, StringComparison.OrdinalIgnoreCase))
                {
                    return options[i].DisplayName;
                }
            }

            if (VoiceProsodyMapper.TryGetCustomVoicePreset(normalizedId, out VoicePresetDescriptor custom) && custom != null)
            {
                return custom.DisplayName;
            }

            return normalizedId;
        }

        public static string FormatShortSapiName(string voiceName)
        {
            if (string.IsNullOrWhiteSpace(voiceName)) return "Zira";
            if (voiceName.IndexOf("Zira", StringComparison.OrdinalIgnoreCase) >= 0) return "Zira";
            return voiceName.Trim();
        }

        public void UpdateTtsButtonLabel()
        {
            if (View?.DockTtsLabel == null) return;
            bool enabled = CompanionSettings != null && CompanionSettings.ttsEnabled;
            View.DockTtsLabel.text = enabled ? "TTS" : "Mute";
            View.DockTtsLabel.color = enabled ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.TextMuted;
        }

        public void UpdateLlmStatusBadge(LlmConnectionState state, string label)
        {
            if (View == null) return;
            string safeLabel = string.IsNullOrWhiteSpace(label) ? "Offline Persona" : label;
            Color badgeColor = state switch
            {
                LlmConnectionState.Connected => DesktopUiTheme.AccentEmerald,
                LlmConnectionState.Discovering => DesktopUiTheme.AccentCyan,
                LlmConnectionState.Error => DesktopUiTheme.AccentDanger,
                _ => DesktopUiTheme.AccentAmber
            };

            if (View.ChatStatusBadgeText != null)
            {
                View.ChatStatusBadgeText.text = safeLabel;
                View.ChatStatusBadgeText.color = badgeColor;
            }
            if (View.AiTabLlmStatusText != null)
            {
                View.AiTabLlmStatusText.text = $"Status: {safeLabel}";
                View.AiTabLlmStatusText.color = badgeColor;
            }
            if (View.WizardLlmStatusText != null)
            {
                View.WizardLlmStatusText.text = $"LLM: {safeLabel}";
                View.WizardLlmStatusText.color = badgeColor;
            }
            if (View.ChatConnectLlmButton != null)
            {
                View.ChatConnectLlmButton.gameObject.SetActive(state != LlmConnectionState.Connected);
            }
        }

        public void UpdateVoiceEngineStatusReadout()
        {
            if (View?.VoiceEngineStatusText == null) return;
            VoiceLanguage lang = VoiceProsodyMapper.ParseLanguage(DesktopSettings?.voiceLanguage);
            string engineName = lang == VoiceLanguage.Japanese ? "VOICEVOX" : "Kokoro";
            string presetName = GetActiveVoicePresetDisplayName(lang);
            string sapiShort = FormatShortSapiName(VoiceManager?.ActiveVoiceName);

            string text;
            Color color;
            switch (LastVoiceEngineStatus)
            {
                case VoiceEngineStatus.Ready:
                    text = $"{engineName} Ready ({presetName})";
                    color = DesktopUiTheme.AccentEmerald;
                    break;
                case VoiceEngineStatus.Starting:
                    text = $"{engineName} Starting...";
                    color = DesktopUiTheme.AccentCyan;
                    break;
                case VoiceEngineStatus.FallbackSapi:
                    text = $"SAPI Fallback ({sapiShort})";
                    color = DesktopUiTheme.AccentAmber;
                    break;
                case VoiceEngineStatus.Unavailable:
                    text = string.IsNullOrWhiteSpace(LastVoiceEngineDetail)
                        ? $"{engineName} Unavailable (SAPI Fallback)"
                        : LastVoiceEngineDetail;
                    color = DesktopUiTheme.AccentDanger;
                    break;
                default:
                    text = DesktopSettings != null && !DesktopSettings.autoManageVoiceEngines
                        ? $"Voice Auto-Start Off (SAPI: {sapiShort})"
                        : $"{engineName} Stopped (SAPI: {sapiShort})";
                    color = DesktopUiTheme.AccentAmber;
                    break;
            }

            View.VoiceEngineStatusText.text = text;
            View.VoiceEngineStatusText.color = color;

            if (View.WizardVoiceStatusText != null)
            {
                View.WizardVoiceStatusText.text = $"Voice ({(lang == VoiceLanguage.Japanese ? "JP" : "EN")}): {text}";
                View.WizardVoiceStatusText.color = color;
            }
        }

        public void UpdateWhisperStatusReadout()
        {
            if (View?.WizardWhisperStatusText == null) return;
            string text;
            Color color;
            switch (LastWhisperStatus)
            {
                case WhisperSttStatus.Ready:
                    text = "Whisper STT: Ready (Loopback)";
                    color = DesktopUiTheme.AccentEmerald;
                    break;
                case WhisperSttStatus.Probing:
                    text = "Whisper STT: Checking...";
                    color = DesktopUiTheme.AccentCyan;
                    break;
                case WhisperSttStatus.Unavailable:
                    text = string.IsNullOrWhiteSpace(LastWhisperDetail)
                        ? "Whisper STT: Unavailable"
                        : $"Whisper STT: {LastWhisperDetail}";
                    color = DesktopUiTheme.AccentDanger;
                    break;
                default:
                    text = "Whisper STT: Idle";
                    color = DesktopUiTheme.AccentAmber;
                    break;
            }

            View.WizardWhisperStatusText.text = text;
            View.WizardWhisperStatusText.color = color;
        }

        public void UpdateLanguageControls()
        {
            if (View == null || DesktopSettings == null) return;
            VoiceLanguage lang = VoiceProsodyMapper.ParseLanguage(DesktopSettings.voiceLanguage);
            bool isJa = lang == VoiceLanguage.Japanese;

            if (View.DockLangLabel != null)
            {
                View.DockLangLabel.text = isJa ? "JP" : "EN";
                View.DockLangLabel.color = isJa ? DesktopUiTheme.AccentRose : DesktopUiTheme.AccentCyan;
            }
            if (View.VoiceLanguageLabel != null)
            {
                View.VoiceLanguageLabel.text = isJa
                    ? "Language: Japanese + EN Subs (VOICEVOX)"
                    : "Language: English (Kokoro)";
            }
            if (View.VoicePresetLabel != null)
            {
                View.VoicePresetLabel.text = $"Voice Preset: {GetActiveVoicePresetDisplayName(lang)}";
            }

            UpdateLivelinessButtons();
            UpdateBackdropPresetButtons();
            UpdateWorkPeriodAndWeatherButtons();
            OnUpdateRenderStyleButtonLabel?.Invoke();
        }

        public void UpdateWorkPeriodAndWeatherButtons()
        {
            string activePeriod = MiyukiEnvironmentDirector.ToWorkPeriodName(
                MiyukiEnvironmentDirector.ParseWorkPeriod(CompanionSettings?.workPeriod));
            HighlightButtonDictionary(View?.WorkPeriodButtons, activePeriod);

            string activeWeather = MiyukiEnvironmentDirector.ToWeatherPresetName(
                MiyukiEnvironmentDirector.ParseWeatherPreset(CompanionSettings?.weatherPreset));
            HighlightButtonDictionary(View?.WeatherPresetButtons, activeWeather);
        }

        public void UpdateBackdropPresetButtons()
        {
            string active = MiyukiBackdropController.NormalizePresetName(CompanionSettings?.backdropPreset);
            HighlightButtonDictionary(View?.BackdropPresetButtons, active);
        }

        public void UpdateLivelinessButtons()
        {
            string active = InteractionLivelinessProfile.Normalize(CompanionSettings?.interactionLiveliness);
            HighlightButtonDictionary(View?.LivelinessPresetButtons, active);
        }

        public static void BindButtonDictionary(Dictionary<string, Button> buttons, Action<string> onClick)
        {
            if (buttons == null || onClick == null) return;
            foreach (var kvp in buttons)
            {
                string key = kvp.Key;
                kvp.Value?.onClick.AddListener(() => onClick(key));
            }
        }

        public static void HighlightButtonDictionary(Dictionary<string, Button> buttons, string activeKey)
        {
            if (buttons == null) return;
            foreach (var kvp in buttons)
            {
                bool selected = string.Equals(kvp.Key, activeKey, StringComparison.OrdinalIgnoreCase);
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null) img.color = selected ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            }
        }

        public static void ValidateUrlFieldStatus(TextMeshProUGUI statusText, string candidateUrl)
        {
            if (statusText == null) return;
            if (LoopbackUrlValidator.TryValidate(candidateUrl, out _, out string err))
            {
                statusText.text = "Valid loopback URL";
                statusText.color = DesktopUiTheme.AccentEmerald;
            }
            else
            {
                statusText.text = err;
                statusText.color = DesktopUiTheme.AccentDanger;
            }
        }

        public string BuildCompanionTurnContextLine(string userPrompt, out LanternTurnEvaluation turnEval)
        {
            turnEval = null;
            string bondLine = BondAndRoutine?.BuildLlmContextLine() ?? string.Empty;
            if (LanternGuardrailsService == null) return bondLine;
            turnEval = LanternGuardrailsService.EvaluateUserTurn(userPrompt);
            string directive = turnEval?.LlmDirectiveLine ?? LanternGuardrailsService.BuildLlmDirectiveLine();
            if (string.IsNullOrWhiteSpace(directive)) return bondLine;
            return string.IsNullOrWhiteSpace(bondLine) ? directive : $"{bondLine} {directive}";
        }

        public bool IsStreamingSentenceAllowedForTts(string sentence, LanternTurnEvaluation turnEval)
        {
            if (turnEval != null && turnEval.NeedsCrisisSupport) return false;
            if (string.IsNullOrWhiteSpace(sentence)) return false;
            LanternGuardrailsPreferences prefs = LanternGuardrailsService?.GetStateSnapshot()?.preferences;
            return !LanternGuardrailsSolver.AuditCompanionReply(sentence, prefs).WasModified;
        }

        public async Task<(LlmChatResponse Response, bool ModifiedOrCrisis)> AuditAssistantResponseAsync(
            string userPrompt,
            LlmChatResponse response,
            LanternTurnEvaluation turnEval,
            CancellationToken ct)
        {
            if (response == null || LanternGuardrailsService == null) return (response, false);
            LanternReplyAuditResult enAudit = await LanternGuardrailsService.RunOptionalLocalReflectionPassAsync(userPrompt, response.CleanText, ct);
            LanternReplyAuditResult jpAudit = !string.IsNullOrWhiteSpace(response.SpokenJapaneseText)
                ? LanternGuardrailsService.AuditAndSanitizeAssistantReply(response.SpokenJapaneseText)
                : null;
            return ApplyReplyAuditToResponse(response, enAudit, jpAudit, turnEval);
        }

        public (LlmChatResponse Response, bool ModifiedOrCrisis) AuditAssistantResponse(
            LlmChatResponse response,
            LanternTurnEvaluation turnEval = null)
        {
            if (response == null || LanternGuardrailsService == null) return (response, false);
            LanternReplyAuditResult enAudit = LanternGuardrailsService.AuditAndSanitizeAssistantReply(response.CleanText);
            LanternReplyAuditResult jpAudit = !string.IsNullOrWhiteSpace(response.SpokenJapaneseText)
                ? LanternGuardrailsService.AuditAndSanitizeAssistantReply(response.SpokenJapaneseText)
                : null;
            return ApplyReplyAuditToResponse(response, enAudit, jpAudit, turnEval);
        }

        private (LlmChatResponse Response, bool ModifiedOrCrisis) ApplyReplyAuditToResponse(
            LlmChatResponse response,
            LanternReplyAuditResult enAudit,
            LanternReplyAuditResult jpAudit,
            LanternTurnEvaluation turnEval)
        {
            bool enModified = enAudit != null && enAudit.WasModified;
            bool jpModified = jpAudit != null && jpAudit.WasModified;
            string finalClean = enModified ? enAudit.SanitizedReply : response.CleanText;
            string finalJp = jpModified ? jpAudit.SanitizedReply : (enModified ? string.Empty : response.SpokenJapaneseText);
            if (!enModified && jpModified && !string.IsNullOrWhiteSpace(finalJp))
            {
                finalClean = "I want to stay grounded and supportive—please rely on qualified professionals and real-world care whenever needed.";
            }

            LanternTurnEvaluation activeEval = turnEval ?? LanternGuardrailsService.GetLastEvaluation();
            bool appendCare = activeEval != null && activeEval.NeedsCrisisSupport &&
                              !string.IsNullOrWhiteSpace(activeEval.CompassPromptSuggestion) &&
                              !LanternGuardrailsSolver.ContainsHelplineGuidance(finalClean);
            if (appendCare)
            {
                finalClean = string.IsNullOrWhiteSpace(finalClean)
                    ? activeEval.CompassPromptSuggestion
                    : $"{finalClean}\n\n{activeEval.CompassPromptSuggestion}";
                finalJp = string.Empty;
            }
            bool changed = enModified || jpModified || appendCare;
            if (!changed) return (response, activeEval != null && activeEval.NeedsCrisisSupport);
            VoiceManager?.Stop();
            return (new LlmChatResponse(
                response.RawText,
                finalClean,
                appendCare ? "relaxed" : response.Emotion,
                appendCare ? "Nod" : response.Gesture,
                response.UsedFallback,
                enModified || jpModified ? $"{response.StatusNote} (Lantern grounded)" : response.StatusNote,
                response.TokensPerSec,
                response.ModelUsed,
                finalJp), true);
        }

        public bool TryGetUnityClientPointer(out Vector2 unityClientPos) =>
            TryGetClientPointerNormalized(out unityClientPos, out _);

        public bool TryGetClientPointerNormalized(out Vector2 pointerPx, out Vector2 clientSize)
        {
            if (WindowAdapter != null &&
                WindowAdapter.TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) &&
                cw > 0 && ch > 0 && cx >= 0 && cx < cw && cy >= 0 && cy < ch)
            {
                pointerPx = new Vector2(cx, ch - 1 - cy);
                clientSize = new Vector2(cw, ch);
                return true;
            }

            pointerPx = default;
            clientSize = default;
            return false;
        }

        public static void ClearChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                GameObject childGo = parent.GetChild(i).gameObject;
                childGo.SetActive(false);
                childGo.transform.SetParent(null, worldPositionStays: false);
                DestroyObjectSafe(childGo);
            }
        }

        public static void DestroyObjectSafe(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        public static string ResolveExecutablePath()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            try
            {
                string moduleFile = Process.GetCurrentProcess()?.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(moduleFile)) return moduleFile;
            }
            catch (Exception)
            {
                // Fall back to command line args below.
            }

            string[] args = Environment.GetCommandLineArgs();
            return args != null && args.Length > 0 ? args[0] : string.Empty;
#else
            return "MiyukiCompanion.exe";
#endif
        }
    }
}
