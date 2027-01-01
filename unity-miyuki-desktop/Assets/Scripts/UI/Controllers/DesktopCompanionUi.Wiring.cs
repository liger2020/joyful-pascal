using System;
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

namespace JoyfulPascal.Desktop.UI
{
    public sealed partial class DesktopCompanionUi
    {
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
