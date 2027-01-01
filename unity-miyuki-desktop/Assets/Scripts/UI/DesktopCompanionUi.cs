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
    public sealed partial class DesktopCompanionUi : ICompanionModule, ICompanionChatDispatcher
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
    }
}
