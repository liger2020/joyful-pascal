using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Main glassmorphic UI coordinator implementing <see cref="ICompanionModule"/> with zero Win32 P/Invoke
    /// and SDF TextMeshProUGUI. Orchestrates focused <see cref="IDrawerController"/> modules under <c>UI/Controllers/</c>.
    /// </summary>
    public sealed class DesktopCompanionUi : ICompanionModule, ICompanionChatDispatcher
    {
        public const float CinemaCornerAlpha = StudioHudAndStoryController.CinemaCornerAlpha;
        public const float ZenPeekIdleDelaySeconds = StudioHudAndStoryController.ZenPeekIdleDelaySeconds;
        public const float ZenPeekCornerAlpha = StudioHudAndStoryController.ZenPeekCornerAlpha;

        private DesktopUiView _view; // Preserved private field name for reflection contract tests
        private DesktopUiThemeResources _theme;
        private DesktopUiControllerContext _ctx;
        private CancellationTokenSource _shutdownCts;
        private bool _initialized;
        private bool _isShutdown;

        private readonly List<IDrawerController> _controllers = new List<IDrawerController>(15);
        private readonly List<Action> _busUnsubscribers = new List<Action>(24);
        private ChatDrawerController _chatCtrl;
        private TasksScheduleDrawerController _tasksScheduleCtrl;
        private SettingsDrawerController _settingsCtrl;
        private SetupWizardController _setupWizardCtrl;
        private EnvironmentAndDeskSlotsController _envCtrl;
        private PlaylistSoundscapeController _playlistCtrl;
        private WardrobeDrawerController _wardrobeCtrl;
        private ImportCalibrationController _importCalibCtrl;
        private MemoryAndMcpController _memoryMcpCtrl;
        private LanSyncController _lanSyncCtrl;
        private DanceAndStudioController _danceCtrl;
        private RosterAndGroupController _rosterGroupCtrl;
        private WatchAlongRagController _watchRagCtrl;
        private CreativeStudioController _creativeCtrl;
        private StudioHudAndStoryController _hudCtrl;

        public string ModuleId => nameof(DesktopCompanionUi);
        public DesktopUiView View => _view;
        public bool IsSpeechBubbleVisible => _chatCtrl != null && _chatCtrl.IsSpeechBubbleVisible;
        public bool IsStreamingChat => _chatCtrl != null && _chatCtrl.IsStreamingChat;
        public bool IsZenMode => _hudCtrl != null && _hudCtrl.IsZenMode;
        public bool IsCinemaHudPinned => _hudCtrl != null && _hudCtrl.IsCinemaHudPinned;
        public float CurrentHudCornerAlpha => _hudCtrl != null ? _hudCtrl.CurrentHudCornerAlpha : 1f;
        public float PointerIdleSeconds => _hudCtrl != null ? _hudCtrl.PointerIdleSeconds : 0f;
        public bool IsAsmrHeadphonesToastVisible => _hudCtrl != null && _hudCtrl.IsAsmrHeadphonesToastVisible;
        public bool IsCinemaModeActive => _hudCtrl != null && _hudCtrl.IsCinemaModeActive;
        public DesktopWorkspaceMode ActiveWorkspaceMode => _hudCtrl != null ? _hudCtrl.ActiveWorkspaceMode : DesktopWorkspaceMode.Assistant;
        public void SetWorkspaceMode(DesktopWorkspaceMode mode) => _hudCtrl?.SetWorkspaceMode(mode);
        public int TypewriterEnglishVisibleCharacters => _hudCtrl != null ? _hudCtrl.TypewriterEnglishVisibleCharacters : 0;
        public int TypewriterJapaneseVisibleCharacters => _hudCtrl != null ? _hudCtrl.TypewriterJapaneseVisibleCharacters : 0;

        /// <summary>
        /// Builds the UI canvas, resolves services, initializes controllers, and subscribes to the event bus.
        /// </summary>
        public void Initialize(CompanionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (_initialized) return;

            _isShutdown = false;
            _shutdownCts = new CancellationTokenSource();

            _ctx = BuildControllerContext(context);
            Camera worldCam = _ctx.Bridge != null && _ctx.Bridge.MainCamera != null ? _ctx.Bridge.MainCamera : Camera.main;
            _theme = DesktopUiTheme.CreateThemeResources();
            _view = DesktopUiBuilder.Build(worldCam, _theme);
            _ctx.Theme = _theme;
            _ctx.View = _view;
            _ctx.ShutdownToken = _shutdownCts.Token;

            CreateAndBindControllers();
            BindHoverDockNavigation();
            SubscribeBusEvents();

            _ctx.IsInitialized = true;
            RefreshAllFromStorage();

            if (_ctx.SoundscapeMixer != null && _ctx.DesktopSettings != null)
            {
                _ctx.SoundscapeMixer.ApplySettings(_ctx.DesktopSettings);
                _playlistCtrl.SyncFromState();
            }

            if (_ctx.DesktopSettings != null && _ctx.DesktopSettings.totalFocusSessions >= 1 && !_ctx.DesktopSettings.keepsakeSnowflakeUnlocked)
            {
                _ctx.DesktopSettings.keepsakeSnowflakeUnlocked = true;
                _ctx.SaveDesktopSettings();
            }
            _envCtrl.SyncBackdropCustomizations();

            if (_ctx.WindowController != null)
            {
                _view.ApplyWindowLayout(_ctx.WindowController.CurrentMode);
                UpdateModeButtons(_ctx.WindowController.CurrentMode);
            }

            _tasksScheduleCtrl.UpdatePomodoroLabels(force: true);
            _ctx.UpdateTtsButtonLabel();
            _ctx.UpdateLanguageControls();
            _ctx.UpdateVoiceEngineStatusReadout();
            _ctx.UpdateLlmStatusBadge(
                _ctx.LlmProvider != null ? _ctx.LlmProvider.LastConnectionState : LlmConnectionState.Unknown,
                _ctx.LlmProvider != null ? _ctx.LlmProvider.ActiveBackendLabel : "Offline Persona");

            _initialized = true;
        }

        /// <summary>
        /// Advances all UI controllers each frame.
        /// </summary>
        public void Tick(float deltaTime)
        {
            if (!_initialized || _isShutdown || _view == null) return;
            float dt = Mathf.Max(0f, deltaTime);

            if (_view.UiOverlayCamera != null && _view.UiOverlayCamera.enabled)
            {
                _view.UiOverlayCamera.orthographic = true;
            }

            for (int i = 0; i < _controllers.Count; i++)
            {
                _controllers[i].Tick(dt);
            }
        }

        /// <summary>
        /// Cancels async UI work, unsubscribes events, disposes all controllers, and destroys runtime UI objects.
        /// </summary>
        public void Shutdown()
        {
            if (_isShutdown) return;
            _isShutdown = true;
            _initialized = false;
            if (_ctx != null)
            {
                _ctx.IsShutdown = true;
                _ctx.IsInitialized = false;
            }

            for (int i = 0; i < _controllers.Count; i++)
            {
                _controllers[i].Dispose();
            }
            _controllers.Clear();
            _chatCtrl = null; _tasksScheduleCtrl = null; _settingsCtrl = null; _setupWizardCtrl = null;
            _envCtrl = null; _playlistCtrl = null; _wardrobeCtrl = null; _importCalibCtrl = null;
            _memoryMcpCtrl = null; _lanSyncCtrl = null; _danceCtrl = null; _rosterGroupCtrl = null; _watchRagCtrl = null; _creativeCtrl = null; _hudCtrl = null;

            if (_shutdownCts != null)
            {
                _shutdownCts.Cancel();
                _shutdownCts.Dispose();
                _shutdownCts = null;
            }

            UnsubscribeBusEvents();

            if (_view != null)
            {
                if (_view.BaseWorldCamera != null)
                {
                    _view.BaseWorldCamera.cullingMask |= 1 << 5;
                    var baseData = _view.BaseWorldCamera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                    if (baseData != null && baseData.cameraStack != null && _view.UiOverlayCamera != null)
                    {
                        baseData.cameraStack.Remove(_view.UiOverlayCamera);
                    }
                }
                if (_view.UiOverlayCamera != null) DesktopUiControllerContext.DestroyObjectSafe(_view.UiOverlayCamera.gameObject);
                if (_view.CanvasRoot != null) DesktopUiControllerContext.DestroyObjectSafe(_view.CanvasRoot);
            }
            _view = null;

            _theme?.Dispose();
            _theme = null;
            _ctx = null;
        }

        // ---------------------------------------------------------------------
        // Public UI & Automation Facades
        // ---------------------------------------------------------------------

        public void OpenChatDrawer() => SetActiveDrawer(ActiveDrawer.Chat);
        public void OpenTasksPopover() => SetActiveDrawer(ActiveDrawer.Tasks);
        public void OpenClipboardMenu() => SetActiveDrawer(ActiveDrawer.Clipboard);
        public void OpenScheduleModal() => SetActiveDrawer(ActiveDrawer.Schedule);
        public void OpenEnvironmentModal() => SetActiveDrawer(ActiveDrawer.Environment);
        public void OpenPlaylistModal() => SetActiveDrawer(ActiveDrawer.Playlist);
        public void OpenWardrobeModal() => SetActiveDrawer(ActiveDrawer.Wardrobe);
        public void OpenSetupWizard() => SetActiveDrawer(ActiveDrawer.SetupWizard);
        public void OpenMemoryMindMapModal() => SetActiveDrawer(ActiveDrawer.MemoryMindMap);
        public void OpenMcpBridgeModal() => SetActiveDrawer(ActiveDrawer.McpBridge);
        public void OpenLanSyncModal() => SetActiveDrawer(ActiveDrawer.LanSync);
        public void OpenDanceStudioModal() => SetActiveDrawer(ActiveDrawer.DanceStudio);
        public void OpenImportCalibrationModal() => SetActiveDrawer(ActiveDrawer.ImportCalibration);
        public void OpenRosterAndGroupModal() => SetActiveDrawer(ActiveDrawer.RosterAndGroup);
        public void OpenWatchAlongAndRagModal(int tabIndex = 0) { SetActiveDrawer(ActiveDrawer.WatchAlongAndRag); _watchRagCtrl?.SelectTab(tabIndex); }
        public void OpenCreativeStudioModal(int tabIndex = 0) { SetActiveDrawer(ActiveDrawer.CreativeStudio); _creativeCtrl?.SelectTab(tabIndex); }
        public void OpenCozyPlayDrawer(int tabIndex = 1) => _hudCtrl?.CozyActivities?.OpenDrawer(tabIndex);
        public void CloseCozyPlayDrawer() => _hudCtrl?.CozyActivities?.CloseDrawer();
        public bool StartRhythmCheer(float durationSec = 60f) => _hudCtrl?.CozyActivities?.StartRhythmCheerOnStage(durationSec) == true;
        public void CloseAllDrawers() { _hudCtrl?.CozyActivities?.CloseDrawer(); SetActiveDrawer(ActiveDrawer.None); }

        public void OpenSettingsDrawer(int tabIndex = 0)
        {
            SetActiveDrawer(ActiveDrawer.Settings);
            _settingsCtrl?.SelectSettingsTab(tabIndex);
        }

        public void InterruptActiveSpeechAndChat() => _chatCtrl?.InterruptActiveSpeechAndChat();
        public void SetHoverDockPinned(bool pinned) => _hudCtrl?.SetHoverDockPinned(pinned);

        public void ShowSpeechBubble(string text, string emotion = "neutral", string gesture = "Idle", bool autoHide = true) =>
            _chatCtrl?.ShowSpeechBubble(text, emotion, gesture, autoHide);

        public void HideSpeechBubble() => _chatCtrl?.HideSpeechBubble();
        public int GetChatMessageCount() => _chatCtrl != null ? _chatCtrl.GetChatMessageCount() : 0;

        public Task<LlmChatResponse> SendChatMessageAsync(string rawMessage, bool isClipboardAssist = false, string displayUserSummary = null) =>
            _chatCtrl != null ? _chatCtrl.SendChatMessageAsync(rawMessage, isClipboardAssist, displayUserSummary) : Task.FromResult<LlmChatResponse>(null);

        public Task<bool> TriggerClipboardActionAsync(ClipboardActionMode mode, string customQuestion = null) =>
            _chatCtrl != null ? _chatCtrl.TriggerClipboardActionAsync(mode, customQuestion) : Task.FromResult(false);

        public void ToggleVoiceLanguage() => _settingsCtrl?.ToggleVoiceLanguage();
        public void CycleVoicePreset() => _settingsCtrl?.CycleVoicePreset();
        public void CyclePreferredLmStudioModel() => _settingsCtrl?.CyclePreferredLmStudioModel();

        public Task<LmStudioConnectResult> ConnectAndLoadLmStudioAsync(string preferredModelOverride = null) =>
            _settingsCtrl != null
                ? _settingsCtrl.ConnectAndLoadLmStudioAsync(preferredModelOverride)
                : Task.FromResult(new LmStudioConnectResult(false, string.Empty, "LM Studio manager is unavailable."));

        public void SetCinemaHudPinned(bool pinned) => _hudCtrl?.SetCinemaHudPinned(pinned);
        public void CompleteStoryTypewriterImmediate() => _hudCtrl?.CompleteStoryTypewriterImmediate();
        public void AdvancePointerIdleForTest(float seconds) => _hudCtrl?.AdvancePointerIdleForTest(seconds);
        public void ResetPointerIdle() => _hudCtrl?.ResetPointerIdle();
        public void SetZenMode(bool zen) => _hudCtrl?.SetZenMode(zen);
        public void ShowAsmrHeadphonesToast(bool visible, bool autoHide = true) => _hudCtrl?.ShowAsmrHeadphonesToast(visible, autoHide);
        public void TriggerFloatingStoryIndicator() => _hudCtrl?.TriggerFloatingStoryIndicator();
        public void SyncBackdropCustomizations() => _envCtrl?.SyncBackdropCustomizations();
        public void RebuildWeeklyHeatmap() => _tasksScheduleCtrl?.RebuildWeeklyHeatmap();
        public void RebuildMemoryMindMapList() => _memoryMcpCtrl?.RebuildMemoryMindMapList();
        public void SyncLanSyncModalControls() => _lanSyncCtrl?.SyncLanSyncModalControls();
        public void SyncMcpBridgeControls() => _memoryMcpCtrl?.SyncMcpBridgeControls();
        public void UpdateDanceUiControls() => _danceCtrl?.UpdateDanceUiControls();

        /// <summary>
        /// Reloads DTOs from encrypted storage and synchronizes every UI controller without firing change events.
        /// </summary>
        public void RefreshAllFromStorage()
        {
            if (_ctx?.Storage == null || _view == null) return;

            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                _ctx.CompanionSettings = _ctx.Storage.LoadCompanionSettings();
                _ctx.DesktopSettings = _ctx.Storage.LoadDesktopSettings();
                if (_ctx.StartupManager != null)
                {
                    _ctx.DesktopSettings.launchOnStartup = _ctx.StartupManager.IsStartupEnabled();
                }

                for (int i = 0; i < _controllers.Count; i++)
                {
                    _controllers[i].SyncFromState();
                }
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }
        }

        /// <summary>
        /// Pushes persisted companion and desktop settings into all live runtime services.
        /// </summary>
        public void ApplyAllSettingsToServices()
        {
            CompanionSettingsDto cs = _ctx?.CompanionSettings;
            DesktopSettingsDto ds = _ctx?.DesktopSettings;
            if (cs == null || ds == null) return;

            _ctx.Bridge?.SetBackdropPreset(cs.backdropPreset);
            _ctx.Bridge?.SetEnvironmentPreset(cs.environmentPreset);
            _ctx.Bridge?.SetWorkPeriod(cs.workPeriod, immediate: true);
            _ctx.Bridge?.SetWeatherPreset(cs.weatherPreset, immediate: true);
            _ctx.Bridge?.SetLiveliness(cs.interactionLiveliness);
            _ctx.Bridge?.SetAvatarRenderStyle(cs.avatarRenderStyle);
            _ctx.Bridge?.SetRoomRealismBlend(cs.roomRealismBlend);
            _ctx.Bridge?.ApplyAvatarCalibration(cs.ToCalibrationProfile());
            if (cs.bodyProportions != null)
            {
                _ctx.Bridge?.SetBodyProportions(
                    cs.bodyProportions.bustSize,
                    cs.bodyProportions.waistSlim,
                    cs.bodyProportions.hipWidth,
                    cs.bodyProportions.thighFull);
            }

            _ctx.VoiceManager?.UpdateSettings(cs, ds);
            _ctx.PushToTalkController?.ApplySettings(ds);
            _ctx.FullDuplexVoiceService?.ApplySettings(ds);
            if (_ctx.Bridge?.EnvironmentDirector != null)
            {
                _ctx.Bridge.EnvironmentDirector.QuietLateNightWarmthEnabled = ds.quietCompanionReactionsEnabled;
            }
            _ctx.VoiceSidecarManager?.Configure(
                VoiceProsodyMapper.ParseLanguage(ds.voiceLanguage),
                ds.autoManageVoiceEngines,
                ds.neuralTtsUrl,
                ds.voiceVoxUrl);
            (_ctx.LmStudioManager as LmStudioProcessManager)?.ConfigureBaseUrl(ds.lmStudioUrl);
            if (_ctx.VramBudgetScheduler != null) { _ctx.VramBudgetScheduler.ConfigureProfile(VramProfileCatalog.ParseConfigString(ds.vramProfileMode)); _ctx.VramBudgetScheduler.PromptPrefixCacheEnabled = ds.vramPromptPrefixCacheEnabled; }
            _ctx.LongevityService?.ApplySettings(ds);

            _ctx.AutonomyController?.ConfigureFromSettings(ds);
            _ctx.PomodoroController?.Configure(
                ds.pomodoroWorkMinutes,
                ds.pomodoroShortBreakMinutes,
                ds.pomodoroLongBreakMinutes,
                ds.pomodoroCyclesBeforeLongBreak > 0 ? ds.pomodoroCyclesBeforeLongBreak : 4);
            _ctx.SoundscapeMixer?.ApplySettings(ds);
            _envCtrl?.SyncBackdropCustomizations();

            if (_ctx.WindowController != null)
            {
                _ctx.WindowController.SetFullscreenDndEnabled(ds.fullscreenDndEnabled);
                _ctx.WindowController.SetClickThroughLocked(ds.clickThroughLocked);
                _ctx.WindowController.SetScale(ds.scale);
            }

            _ctx.UpdateTtsButtonLabel();
            _ctx.UpdateLanguageControls();
            _ctx.UpdateVoiceEngineStatusReadout();
            _tasksScheduleCtrl?.UpdatePomodoroLabels(force: true);
        }

        // ---------------------------------------------------------------------
        // Internal Wiring & Event Bus
        // ---------------------------------------------------------------------

        private DesktopUiControllerContext BuildControllerContext(CompanionContext context)
        {
            DesktopUiControllerContext ctx = DesktopUiControllerContext.Create(context);
            ctx.OnSetActiveDrawer = SetActiveDrawer;
            ctx.OnToggleDrawer = ToggleDrawer;
            ctx.OnResetPointerIdle = ResetPointerIdle;
            ctx.OnApplyAllSettingsToServices = ApplyAllSettingsToServices;
            ctx.OnRefreshAllFromStorage = RefreshAllFromStorage;
            ctx.OnSyncSettingsControlsFromDto = () => _settingsCtrl?.SyncSettingsControlsFromDto();
            ctx.OnShowSpeechBubble = ShowSpeechBubble;
            ctx.OnHideSpeechBubble = HideSpeechBubble;
            ctx.OnSendChatMessageAsync = SendChatMessageAsync;
            ctx.OnConnectAndLoadLmStudioAsync = ConnectAndLoadLmStudioAsync;
            ctx.OnRebuildChatHistory = () => _chatCtrl?.RebuildChatHistory();
            ctx.OnRebuildTasksAndReminders = () => _tasksScheduleCtrl?.RebuildTasksAndReminders();
            ctx.OnRebuildMemoriesList = () => _settingsCtrl?.RebuildMemoriesList();
            ctx.OnRebuildModelsList = () => _settingsCtrl?.RebuildModelsList();
            ctx.OnUpdatePomodoroLabels = force => _tasksScheduleCtrl?.UpdatePomodoroLabels(force);
            ctx.OnAdjustPomodoroMinutes = (w, s, l) => _tasksScheduleCtrl?.AdjustPomodoroMinutes(w, s, l);
            ctx.OnSyncSetupWizardControls = () => _setupWizardCtrl?.SyncWizardControls();
            ctx.OnSyncStudioControlsFromDto = SyncStudioControlsFromDto;
            ctx.OnSyncImportCalibrationControls = () => _importCalibCtrl?.SyncImportCalibrationControls();
            ctx.OnUpdateDanceUiControls = () => _danceCtrl?.UpdateDanceUiControls();
            ctx.OnUpdateWardrobeControls = preserve => _wardrobeCtrl?.UpdateWardrobeControls(preserve);
            ctx.OnSyncBackdropCustomizations = () => _envCtrl?.SyncBackdropCustomizations();
            ctx.OnToggleDanceMode = () => _danceCtrl?.OnToggleDanceModeClicked();
            ctx.OnToggleDanceStage = () => _danceCtrl?.OnToggleDanceStageClicked();
            ctx.OnImportExternalDanceAsync = () => _danceCtrl != null ? _danceCtrl.OnImportExternalDanceClickedAsync() : Task.CompletedTask;
            ctx.OnCycleAvatarRenderStyle = () => _settingsCtrl?.OnCycleAvatarRenderStyleClicked();
            ctx.OnUpdateRenderStyleButtonLabel = () => _settingsCtrl?.UpdateRenderStyleButtonLabel();
            ctx.OnToggleVoiceLanguage = ToggleVoiceLanguage;
            ctx.OnCycleVoicePreset = CycleVoicePreset;
            ctx.OnUpdateStudioPillDockHighlights = () => _hudCtrl?.UpdateStudioPillDockHighlights();
            ctx.OnOpenShowdownCoach = () => { SetActiveDrawer(ActiveDrawer.CreativeStudio); _creativeCtrl?.OpenShowdownCoachTab(); };
            return ctx;
        }

        private void CreateAndBindControllers()
        {
            _controllers.Clear();
            _chatCtrl = Register(new ChatDrawerController());
            _tasksScheduleCtrl = Register(new TasksScheduleDrawerController());
            _settingsCtrl = Register(new SettingsDrawerController());
            _setupWizardCtrl = Register(new SetupWizardController());
            _envCtrl = Register(new EnvironmentAndDeskSlotsController());
            _playlistCtrl = Register(new PlaylistSoundscapeController());
            _wardrobeCtrl = Register(new WardrobeDrawerController());
            _importCalibCtrl = Register(new ImportCalibrationController());
            _memoryMcpCtrl = Register(new MemoryAndMcpController());
            _lanSyncCtrl = Register(new LanSyncController());
            _danceCtrl = Register(new DanceAndStudioController());
            _rosterGroupCtrl = Register(new RosterAndGroupController());
            _watchRagCtrl = Register(new WatchAlongRagController());
            _creativeCtrl = Register(new CreativeStudioController());
            _hudCtrl = Register(new StudioHudAndStoryController());

            for (int i = 0; i < _controllers.Count; i++)
            {
                _controllers[i].Bind(_ctx);
            }
        }

        private T Register<T>(T controller) where T : class, IDrawerController
        {
            _controllers.Add(controller);
            return controller;
        }

        private void BindHoverDockNavigation()
        {
            _view.DockChatButton?.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.Chat));
            _view.DockClipButton?.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.Clipboard));
            _view.DockTasksButton?.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.Tasks));
            _view.DockDanceButton?.onClick.AddListener(() => _danceCtrl?.OnToggleDanceModeClicked());
            _view.DockWardrobeButton?.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.Wardrobe));
            _view.DockStudioButton?.onClick.AddListener(() => _ctx.WindowController?.ToggleMode());
            _view.DockLangButton?.onClick.AddListener(ToggleVoiceLanguage);
            _view.DockTtsButton?.onClick.AddListener(() => _settingsCtrl?.OnToggleTtsQuickClicked());
            _view.DockGearButton?.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.Settings));
            _view.DockTrayButton?.onClick.AddListener(() => _ctx.WindowController?.SetUserVisible(false));
        }

        private void SubscribeBusEvents()
        {
            _busUnsubscribers.Clear();
            if (_ctx?.Bridge?.EnvironmentDirector != null)
            {
                _ctx.Bridge.EnvironmentDirector.OnWorkPeriodChanged += HandleEnvironmentDirectorChanged;
                _ctx.Bridge.EnvironmentDirector.OnWeatherPresetChanged += HandleEnvironmentWeatherChanged;
            }
            if (_ctx?.EventBus == null) return;

            CompanionEventBus bus = _ctx.EventBus;
            SubscribeBus<ChatMessageAddedEvent>(bus, _chatCtrl.HandleChatMessageAdded);
            SubscribeBus<CompanionSpeechRequestedEvent>(bus, _chatCtrl.HandleSpeechRequested);
            SubscribeBus<TasksAndRemindersUpdatedEvent>(bus, _tasksScheduleCtrl.HandleTasksUpdated);
            SubscribeBus<PomodoroPhaseChangedEvent>(bus, _tasksScheduleCtrl.HandlePomodoroPhaseChanged);
            SubscribeBus<ReminderTriggeredEvent>(bus, _tasksScheduleCtrl.HandleReminderTriggered);
            SubscribeBus<PomodoroSettingsUpdatedEvent>(bus, _tasksScheduleCtrl.HandlePomodoroSettingsUpdated);
            SubscribeBus<SoundscapeStateChangedEvent>(bus, _playlistCtrl.HandleSoundscapeStateChanged);
            SubscribeBus<StoryStateChangedEvent>(bus, _hudCtrl.HandleStoryStateChanged);
            SubscribeBus<StoryChatContinuationRequestedEvent>(bus, _hudCtrl.HandleStoryChatContinuationRequested);
            SubscribeBus<AsmrSpatialModeChangedEvent>(bus, _hudCtrl.HandleAsmrSpatialModeChanged);
            SubscribeBus<WardrobeChangedEvent>(bus, _wardrobeCtrl.HandleWardrobeChanged);
            SubscribeBus<MemoryMindMapUpdatedEvent>(bus, _memoryMcpCtrl.HandleMemoryMindMapUpdated);
            SubscribeBus<McpConsentRequestedEvent>(bus, _memoryMcpCtrl.HandleMcpConsentRequested);
            SubscribeBus<McpBridgeStateChangedEvent>(bus, _memoryMcpCtrl.HandleMcpBridgeStateChanged);
            SubscribeBus<VramBudgetChangedEvent>(bus, _settingsCtrl.HandleVramBudgetChanged);
            SubscribeBus<LanSyncStateChangedEvent>(bus, _lanSyncCtrl.HandleLanSyncStateChanged);
            SubscribeBus<LlmStatusChangedEvent>(bus, HandleLlmStatusChanged);
            SubscribeBus<VoiceEngineStatusChangedEvent>(bus, HandleVoiceEngineStatusChanged);
            SubscribeBus<WhisperSttStatusChangedEvent>(bus, HandleWhisperSttStatusChanged);
            SubscribeBus<SettingsUpdatedEvent>(bus, HandleSettingsUpdated);
            SubscribeBus<WindowModeChangedEvent>(bus, HandleWindowModeChanged);
            SubscribeBus<AvatarChangedEvent>(bus, HandleAvatarChanged);
            SubscribeBus<AvatarInteractionEvent>(bus, HandleAvatarInteraction);
        }

        private void SubscribeBus<TEvent>(CompanionEventBus bus, Action<TEvent> handler)
        {
            bus.Subscribe(handler);
            _busUnsubscribers.Add(() => bus.Unsubscribe(handler));
        }

        private void UnsubscribeBusEvents()
        {
            if (_ctx?.Bridge?.EnvironmentDirector != null)
            {
                _ctx.Bridge.EnvironmentDirector.OnWorkPeriodChanged -= HandleEnvironmentDirectorChanged;
                _ctx.Bridge.EnvironmentDirector.OnWeatherPresetChanged -= HandleEnvironmentWeatherChanged;
            }
            for (int i = 0; i < _busUnsubscribers.Count; i++)
            {
                _busUnsubscribers[i]?.Invoke();
            }
            _busUnsubscribers.Clear();
        }

        private void HandleEnvironmentDirectorChanged(WorkPeriod _) => _envCtrl?.UpdateStudioEnvButtons();
        private void HandleEnvironmentWeatherChanged(WeatherPreset _) => _envCtrl?.UpdateStudioEnvButtons();

        private void HandleLlmStatusChanged(LlmStatusChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            _ctx.UpdateLlmStatusBadge(evt.State, evt.BackendLabel);
        }

        private void HandleVoiceEngineStatusChanged(VoiceEngineStatusChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            _ctx.LastVoiceEngineStatus = evt.Status;
            _ctx.LastVoiceEngineDetail = evt.Detail;
            _ctx.UpdateVoiceEngineStatusReadout();
        }

        private void HandleWhisperSttStatusChanged(WhisperSttStatusChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            _ctx.LastWhisperStatus = evt.Status;
            _ctx.LastWhisperDetail = evt.Detail;
            _ctx.UpdateWhisperStatusReadout();
        }

        private void HandleSettingsUpdated(SettingsUpdatedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            if (evt.CompanionSettings != null) _ctx.CompanionSettings = evt.CompanionSettings.Clone();
            if (evt.DesktopSettings != null) _ctx.DesktopSettings = evt.DesktopSettings.Clone();
            _settingsCtrl?.SyncSettingsControlsFromDto();
            _ctx.UpdateTtsButtonLabel();
            _ctx.UpdateLanguageControls();
            _ctx.UpdateVoiceEngineStatusReadout();
        }

        private void HandleWindowModeChanged(WindowModeChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            _view.ApplyWindowLayout(evt.Mode);
            UpdateModeButtons(evt.Mode);
            _danceCtrl?.UpdateDanceUiControls();
            _hudCtrl?.UpdateCameraModalFraming(_ctx.ActiveDrawer, evt.Mode == DesktopWindowMode.Studio);

            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                if (_view.ClickThroughLockToggle != null) _view.ClickThroughLockToggle.isOn = evt.ClickThroughLocked;
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }

            _ctx.DesktopSettings.windowMode = evt.Mode.ToString();
            _ctx.DesktopSettings.clickThroughLocked = evt.ClickThroughLocked;
            _ctx.SaveDesktopSettings();
        }

        private void HandleAvatarChanged(AvatarChangedEvent evt)
        {
            _settingsCtrl?.HandleAvatarChanged(evt);
            _wardrobeCtrl?.HandleStudioAvatarChanged(evt);
            _importCalibCtrl?.HandleAvatarChanged(evt);
        }

        private void HandleAvatarInteraction(AvatarInteractionEvent evt)
        {
            if (evt.InteractionKind == AvatarInteractionKind.Dragged)
            {
                _ctx?.SaveCurrentWindowRectToDesktopSettings();
            }
        }

        private void ToggleDrawer(ActiveDrawer target) =>
            SetActiveDrawer(_ctx.ActiveDrawer == target ? ActiveDrawer.None : target);

        private void SetActiveDrawer(ActiveDrawer drawer)
        {
            if (_view == null || _ctx == null) return;
            _ctx.ActiveDrawer = drawer;

            _view.ChatDrawerRoot.SetActive(drawer == ActiveDrawer.Chat);
            _view.TasksPopoverRoot.SetActive(drawer == ActiveDrawer.Tasks);
            _view.SettingsDrawerRoot.SetActive(drawer == ActiveDrawer.Settings);
            _view.ClipboardMenuRoot.SetActive(drawer == ActiveDrawer.Clipboard);
            if (_view.ScheduleModalRoot != null) _view.ScheduleModalRoot.SetActive(drawer == ActiveDrawer.Schedule);
            if (_view.EnvironmentModalRoot != null) _view.EnvironmentModalRoot.SetActive(drawer == ActiveDrawer.Environment);
            if (_view.PlaylistModalRoot != null) _view.PlaylistModalRoot.SetActive(drawer == ActiveDrawer.Playlist);
            if (_view.WardrobeModalRoot != null) _view.WardrobeModalRoot.SetActive(drawer == ActiveDrawer.Wardrobe);
            if (_view.SetupWizardRoot != null) _view.SetupWizardRoot.SetActive(drawer == ActiveDrawer.SetupWizard);
            if (_view.MemoryMindMapModalRoot != null) _view.MemoryMindMapModalRoot.SetActive(drawer == ActiveDrawer.MemoryMindMap);
            if (_view.McpBridgeModalRoot != null) _view.McpBridgeModalRoot.SetActive(drawer == ActiveDrawer.McpBridge);
            if (_view.LanSyncModalRoot != null) _view.LanSyncModalRoot.SetActive(drawer == ActiveDrawer.LanSync);
            if (_view.DanceStudioModalRoot != null) _view.DanceStudioModalRoot.SetActive(drawer == ActiveDrawer.DanceStudio);
            if (_view.ImportCalibrationModalRoot != null) _view.ImportCalibrationModalRoot.SetActive(drawer == ActiveDrawer.ImportCalibration);
            if (_view.RosterGroupModalRoot != null) _view.RosterGroupModalRoot.SetActive(drawer == ActiveDrawer.RosterAndGroup);
            if (_view.WatchAlongRagModalRoot != null) _view.WatchAlongRagModalRoot.SetActive(drawer == ActiveDrawer.WatchAlongAndRag);
            if (_view.CreativeStudioView?.Root != null) _view.CreativeStudioView.Root.SetActive(drawer == ActiveDrawer.CreativeStudio);

            bool isStudioMode = _ctx.WindowController == null || _ctx.WindowController.CurrentMode == DesktopWindowMode.Studio;
            _hudCtrl?.UpdateCameraModalFraming(drawer, isStudioMode);
            _hudCtrl?.UpdateStudioPillDockHighlights();
            _hudCtrl?.ResetPointerIdle();

            if (drawer == ActiveDrawer.Clipboard) _chatCtrl?.OnClipboardActivated();
            else if (drawer == ActiveDrawer.Schedule) _tasksScheduleCtrl?.OnScheduleActivated();
            else if (drawer == ActiveDrawer.McpBridge) _memoryMcpCtrl?.OnMcpBridgeActivated();
            else
            {
                for (int i = 0; i < _controllers.Count; i++)
                {
                    if (_controllers[i].DrawerKind == drawer && drawer != ActiveDrawer.None)
                    {
                        _controllers[i].OnActivated();
                        break;
                    }
                }
            }
        }

        private void SyncStudioControlsFromDto()
        {
            if (_view == null || _ctx == null) return;
            _tasksScheduleCtrl?.SyncStudioInlineValues();
            _envCtrl?.SyncFromState();
            _playlistCtrl?.SyncVolumeAndMusicControls();
            _wardrobeCtrl?.UpdateWardrobeControls();
            _danceCtrl?.UpdateDanceUiControls();
            _rosterGroupCtrl?.SyncFromState();
            _watchRagCtrl?.SyncFromState();
            _creativeCtrl?.SyncFromState();
            _hudCtrl?.SyncFromState();
        }

        private void UpdateModeButtons(DesktopWindowMode mode)
        {
            if (_view?.DockStudioLabel != null)
            {
                _view.DockStudioLabel.text = mode == DesktopWindowMode.Studio ? "Overlay" : "Studio";
            }
        }
    }
}
