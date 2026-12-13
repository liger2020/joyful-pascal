using System;
using System.Collections.Generic;
using System.Globalization;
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
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.UI
{
    public sealed partial class DesktopCompanionUi
    {
        public const float CinemaCornerAlpha = 0.04f;
        public const float ZenPeekIdleDelaySeconds = 12.0f;
        public const float ZenPeekCornerAlpha = 0.35f;

        private static readonly string[] StudioCameraCycle =
        {
            "Front Seated",
            "3/4 Side Work",
            "Desk Head-Rest ASMR Close-Up",
            "Standing"
        };

        private MiyukiSoundscapeMixer _soundscapeMixer;
        private MiyukiStoryController _storyController;

        private bool _isZenMode;
        private bool _isCinemaHudPinned;
        private float _asmrToastRemaining = -1f;
        private DateTime _displayedCalendarMonth;
        private int _selectedCalendarDay;
        private int _lastPomodoroCompletedCycles;
        private string _lastClockText = string.Empty;
        private int _studioCamIndex;

        private float _currentHudCornerAlpha = 1f;
        private float _pointerIdleSeconds;
        private bool _hasLastPointerPos;
        private Vector2 _lastPointerPos;

        private string _lastTypewriterBeatKey = string.Empty;
        private float _storyTypewriterElapsed;
        private float _storyTypewriterDuration = 2.0f;
        private bool _storyTypewriterCompleted = true;
        private float _pomoTipPulsePhase;

        public bool IsZenMode => _isZenMode;
        public bool IsCinemaHudPinned => _isCinemaHudPinned;
        public float CurrentHudCornerAlpha => _currentHudCornerAlpha;
        public float PointerIdleSeconds => _pointerIdleSeconds;
        public bool IsAsmrHeadphonesToastVisible => _view?.AsmrHeadphonesToastRoot != null && _view.AsmrHeadphonesToastRoot.activeSelf;

        public bool IsCinemaModeActive
        {
            get
            {
                if (_windowController != null && _windowController.CurrentMode != DesktopWindowMode.Studio)
                {
                    return false;
                }
                if (_storyController != null && _storyController.IsStoryActive) return true;
                if (_bridge?.CameraDirector != null && _bridge.CameraDirector.CurrentView == CameraViewAngle.DeskHeadRestAsmr) return true;
                if (_bridge?.ActivityController != null && _bridge.ActivityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest) return true;
                return false;
            }
        }

        public int TypewriterEnglishVisibleCharacters =>
            _view?.StoryEnglishText != null ? _view.StoryEnglishText.maxVisibleCharacters : 0;

        public int TypewriterJapaneseVisibleCharacters =>
            _view?.StoryJapaneseText != null ? _view.StoryJapaneseText.maxVisibleCharacters : 0;

        public void SetCinemaHudPinned(bool pinned)
        {
            _isCinemaHudPinned = pinned;
            if (pinned)
            {
                _pointerIdleSeconds = 0f;
                ApplyCornerHudAlpha(1f);
            }
        }

        public void CompleteStoryTypewriterImmediate()
        {
            _storyTypewriterCompleted = true;
            _storyTypewriterElapsed = _storyTypewriterDuration;
            if (_view?.StoryEnglishText != null)
            {
                _view.StoryEnglishText.maxVisibleCharacters = int.MaxValue;
            }
            if (_view?.StoryJapaneseText != null)
            {
                _view.StoryJapaneseText.maxVisibleCharacters = int.MaxValue;
            }
        }

        public void AdvancePointerIdleForTest(float seconds)
        {
            _pointerIdleSeconds = Mathf.Max(0f, _pointerIdleSeconds + seconds);
        }

        public void ResetPointerIdle()
        {
            _pointerIdleSeconds = 0f;
            if (!IsCinemaModeActive && !_isZenMode)
            {
                ApplyCornerHudAlpha(1f);
            }
        }

        public void SetZenMode(bool zen)
        {
            _isZenMode = zen;
            if (_desktopSettings != null)
            {
                _desktopSettings.hudZenMode = zen;
                SaveDesktopSettings();
            }

            if (_view?.StudioContentRoot != null)
            {
                _view.StudioContentRoot.SetActive(!zen);
            }
            if (_view?.ZenRestoreButton != null)
            {
                _view.ZenRestoreButton.gameObject.SetActive(zen);
            }
        }

        public void ShowAsmrHeadphonesToast(bool visible, bool autoHide = true)
        {
            if (_view?.AsmrHeadphonesToastRoot == null) return;
            _view.AsmrHeadphonesToastRoot.SetActive(visible);
            if (visible)
            {
                _view.AsmrHeadphonesToastRoot.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            _asmrToastRemaining = visible && autoHide ? 4.5f : -1f;
        }

        public void TriggerFloatingStoryIndicator()
        {
            ResetPointerIdle();
            _storyController?.TriggerFloatingIndicatorStory();
        }

        private void InitializeStudioHud()
        {
            _context?.TryGetService(out _soundscapeMixer);
            _context?.TryGetService(out _storyController);

            DateTime now = _context?.Clock != null ? _context.Clock.LocalNow : DateTime.Now;
            _displayedCalendarMonth = new DateTime(now.Year, now.Month, 1);
            _selectedCalendarDay = now.Day;
            _lastPomodoroCompletedCycles = _pomodoroController != null ? _pomodoroController.CompletedFocusCycles : 0;

            if (_soundscapeMixer != null && _desktopSettings != null)
            {
                _soundscapeMixer.ApplySettings(_desktopSettings);
            }

            if (_desktopSettings != null && _desktopSettings.totalFocusSessions >= 1 && !_desktopSettings.keepsakeSnowflakeUnlocked)
            {
                _desktopSettings.keepsakeSnowflakeUnlocked = true;
                SaveDesktopSettings();
            }
            SyncBackdropCustomizations();

            SetZenMode(_desktopSettings != null && _desktopSettings.hudZenMode);
            UpdateStudioClock(force: true);
            UpdateMusicControls();
            UpdateStudioEnvButtons();
            UpdateStudioPillDockHighlights();
            UpdateScheduleStatsText();
            RebuildWeeklyHeatmap();
            RebuildCalendarGrid();
            RebuildPlaylistTracks();
            UpdateStoryUi();
        }

        private void BindStudioUiCallbacks()
        {
            if (_view == null) return;

            // Top-Left Frosted Pomodoro Ring
            _view.StudioPomoPlayPauseButton?.onClick.AddListener(() => { ResetPointerIdle(); _pomodoroController?.ToggleStartPause(); });
            _view.StudioPomoResetButton?.onClick.AddListener(() => { ResetPointerIdle(); _pomodoroController?.Reset(); });
            _view.StudioPomoHomeButton?.onClick.AddListener(() => { ResetPointerIdle(); OnStudioHomeClicked(); });
            _view.StudioPomoSettingsToggleButton?.onClick.AddListener(() =>
            {
                ResetPointerIdle();
                if (_view.StudioPomoSettingsPanel != null)
                {
                    _view.StudioPomoSettingsPanel.SetActive(!_view.StudioPomoSettingsPanel.activeSelf);
                }
            });

            _view.StudioPomoWorkMinusButton?.onClick.AddListener(() => AdjustPomodoroMinutes(workDelta: -1));
            _view.StudioPomoWorkPlusButton?.onClick.AddListener(() => AdjustPomodoroMinutes(workDelta: 1));
            _view.StudioPomoBreakMinusButton?.onClick.AddListener(() => AdjustPomodoroMinutes(shortDelta: -1));
            _view.StudioPomoBreakPlusButton?.onClick.AddListener(() => AdjustPomodoroMinutes(shortDelta: 1));
            _view.StudioPomoLoopMinusButton?.onClick.AddListener(() => AdjustPomodoroCycles(-1));
            _view.StudioPomoLoopPlusButton?.onClick.AddListener(() => AdjustPomodoroCycles(1));

            // Floating Story Indicator
            _view.FloatingStoryIndicatorButton?.onClick.AddListener(TriggerFloatingStoryIndicator);

            // Mini Music Bar
            _view.MiniMusicPrevButton?.onClick.AddListener(() => { ResetPointerIdle(); _soundscapeMixer?.PreviousTrack(autoPlay: true); });
            _view.MiniMusicPlayPauseButton?.onClick.AddListener(() => { ResetPointerIdle(); _soundscapeMixer?.TogglePlayPause(); });
            _view.MiniMusicNextButton?.onClick.AddListener(() => { ResetPointerIdle(); _soundscapeMixer?.NextTrack(autoPlay: true); });
            _view.MiniMusicFavButton?.onClick.AddListener(() => { ResetPointerIdle(); OnToggleCurrentTrackFavorite(); });
            _view.MiniMusicPlaylistButton?.onClick.AddListener(() => { ResetPointerIdle(); ToggleDrawer(ActiveDrawer.Playlist); });

            // Pill Dock
            _view.PillDockScheduleButton?.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.Schedule));
            _view.PillDockEnvButton?.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.Environment));
            _view.PillDockWardrobeButton?.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.Wardrobe));
            _view.PillDockDanceButton?.onClick.AddListener(() => { ResetPointerIdle(); OnToggleDanceModeClicked(); });
            _view.PillDockCameraButton?.onClick.AddListener(() => { ResetPointerIdle(); OnCycleStudioCameraClicked(); });
            _view.PillDockStoryChatButton?.onClick.AddListener(() => { ResetPointerIdle(); OnStoryOrChatClicked(); });
            _view.PillDockOverlayButton?.onClick.AddListener(() => { ResetPointerIdle(); _windowController?.SetMode(DesktopWindowMode.Overlay); });
            _view.PillDockHideHudButton?.onClick.AddListener(() => SetZenMode(true));
            _view.PillDockSettingsButton?.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.Settings));
            _view.ZenRestoreButton?.onClick.AddListener(() => SetZenMode(false));

            // Schedule & To-Do Modal
            _view.ScheduleCloseButton?.onClick.AddListener(() => SetActiveDrawer(ActiveDrawer.None));
            _view.ScheduleMcpButton?.onClick.AddListener(() => ToggleDrawer(ActiveDrawer.McpBridge));
            _view.SchedulePrevMonthButton?.onClick.AddListener(() => ShiftCalendarMonth(-1));
            _view.ScheduleNextMonthButton?.onClick.AddListener(() => ShiftCalendarMonth(1));
            _view.ScheduleTodoAddButton?.onClick.AddListener(OnScheduleAddTodoClicked);
            _view.ScheduleTodoInput?.onSubmit.AddListener(_ => OnScheduleAddTodoClicked());
            _view.ScheduleReminder15Button?.onClick.AddListener(() =>
            {
                _reminderController?.AddOneOffReminder("Focus stretch break", 15);
            });

            // Environment Customizer Modal
            _view.EnvCloseButton?.onClick.AddListener(() => SetActiveDrawer(ActiveDrawer.None));
            foreach (var kvp in _view.EnvWorkPeriodButtons)
            {
                string period = kvp.Key;
                kvp.Value.onClick.AddListener(() => ApplyStudioWorkPeriod(period));
            }
            foreach (var kvp in _view.EnvWeatherButtons)
            {
                string weather = kvp.Key;
                kvp.Value.onClick.AddListener(() => ApplyStudioWeather(weather));
            }
            foreach (var kvp in _view.EnvBackdropButtons)
            {
                string backdrop = kvp.Key;
                kvp.Value.onClick.AddListener(() => ApplyStudioBackdrop(backdrop));
            }
            foreach (var kvp in _view.EnvRoomStageButtons)
            {
                string stage = kvp.Key;
                kvp.Value.onClick.AddListener(() => ApplyStudioBackdrop(stage));
            }
            foreach (var kvp in _view.EnvActivityButtons)
            {
                string activity = kvp.Key;
                kvp.Value.onClick.AddListener(() =>
                {
                    _bridge?.SetActivity(activity, syncCamera: true);
                    UpdateStudioEnvButtons();
                });
            }

            _view.EnvRainSlider?.onValueChanged.AddListener(v => OnAmbientSliderChanged(AmbientLayerKind.Rain, v, _view.EnvRainValueText));
            _view.EnvSnowSlider?.onValueChanged.AddListener(v => OnAmbientSliderChanged(AmbientLayerKind.SnowWind, v, _view.EnvSnowValueText));
            _view.EnvChimesSlider?.onValueChanged.AddListener(v => OnAmbientSliderChanged(AmbientLayerKind.WindChimes, v, _view.EnvChimesValueText));
            _view.EnvNightSlider?.onValueChanged.AddListener(v => OnAmbientSliderChanged(AmbientLayerKind.NightAmbience, v, _view.EnvNightValueText));

            // Round 2.4-A Modular Study Desk Personalization Controls
            _view.EnvKeepsakeButton?.onClick.AddListener(OnCycleDeskKeepsakeClicked);
            _view.EnvTeacupButton?.onClick.AddListener(OnCycleDeskTeacupClicked);
            _view.EnvWallArtButton?.onClick.AddListener(OnCycleDeskWallArtClicked);
            _view.EnvWallArtApplyButton?.onClick.AddListener(OnApplyCustomWallArtClicked);
            _view.EnvWallArtCustomInput?.onSubmit.AddListener(_ => OnApplyCustomWallArtClicked());

            // Round 2.4-A Memory Mind Map & Local MCP Bridge Modals
            BindMemoryMindMapCallbacks();
            BindMcpBridgeCallbacks();
            BindLanSyncCallbacks();
            BindDanceStudioCallbacks();
            BindImportCalibrationCallbacks();

            // Playlist Modal
            _view.PlaylistCloseButton?.onClick.AddListener(() => SetActiveDrawer(ActiveDrawer.None));
            _view.PlaylistShuffleButton?.onClick.AddListener(() =>
            {
                if (_soundscapeMixer == null) return;
                _soundscapeMixer.SetShuffle(!_soundscapeMixer.IsShuffleEnabled);
                PersistSoundscapeSettings();
            });
            _view.PlaylistLoopButton?.onClick.AddListener(() =>
            {
                if (_soundscapeMixer == null) return;
                _soundscapeMixer.CycleLoopMode();
                PersistSoundscapeSettings();
            });
            _view.PlaylistRescanButton?.onClick.AddListener(() =>
            {
                _soundscapeMixer?.RefreshLocalTracks();
                RebuildPlaylistTracks();
            });
            _view.PlaylistVolumeSlider?.onValueChanged.AddListener(v =>
            {
                if (_view.PlaylistVolumeValueText != null) _view.PlaylistVolumeValueText.text = v.ToString("0.00");
                if (_suppressUiEvents || _soundscapeMixer == null) return;
                _soundscapeMixer.SetMusicVolume(v);
                PersistSoundscapeSettings();
            });
            _view.PlaylistDanceButton?.onClick.AddListener(() => { ResetPointerIdle(); OnToggleDanceModeClicked(); });
            _view.PlaylistDanceStageButton?.onClick.AddListener(() => { ResetPointerIdle(); OnToggleDanceStageClicked(); });
            _view.PlaylistDanceImportButton?.onClick.AddListener(() => OnImportExternalDanceClickedAsync().SafeFireAndForget(nameof(OnImportExternalDanceClickedAsync)));

            // Studio Dance Mini-Transport & Selector (Phase 14)
            foreach (var kvp in _view.DanceRoutineButtons)
            {
                string routineId = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    ResetPointerIdle();
                    _bridge?.DanceController?.SelectBuiltInRoutine(routineId, autoPlayMusic: true);
                    if (_bridge?.DanceController != null && !_bridge.DanceController.IsDanceActive)
                    {
                        _bridge.DanceController.EnterDanceMode(routineId);
                    }
                    UpdateDanceUiControls();
                });
            }
            _view.DanceImportButton?.onClick.AddListener(() => OnImportExternalDanceClickedAsync().SafeFireAndForget(nameof(OnImportExternalDanceClickedAsync)));
            _view.DanceStudioOpenButton?.onClick.AddListener(() =>
            {
                ResetPointerIdle();
                SetActiveDrawer(_activeDrawer == ActiveDrawer.DanceStudio ? ActiveDrawer.None : ActiveDrawer.DanceStudio);
            });
            _view.DanceStageButton?.onClick.AddListener(() => { ResetPointerIdle(); OnToggleDanceStageClicked(); });
            _view.DanceMvCamButton?.onClick.AddListener(() =>
            {
                ResetPointerIdle();
                _bridge?.CameraDirector?.ToggleDynamicMvCamera();
                UpdateDanceUiControls();
            });
            _view.DanceExitButton?.onClick.AddListener(() =>
            {
                ResetPointerIdle();
                _bridge?.DanceController?.ExitDanceMode();
                UpdateDanceUiControls();
                UpdateWardrobeControls();
            });

            // Frameless Hybrid Story Cinema Bar
            _view.StoryCloseButton?.onClick.AddListener(() => _storyController?.DismissStory());
            for (int i = 0; i < _view.StoryChoiceButtons.Count; i++)
            {
                int idx = i;
                _view.StoryChoiceButtons[i].onClick.AddListener(() => _storyController?.SelectChoice(idx));
            }

            // Hybrid Wardrobe & .vrm Closet Modal (Phase 12)
            _view.WardrobeCloseButton?.onClick.AddListener(() => SetActiveDrawer(ActiveDrawer.None));
            foreach (var kvp in _view.WardrobeOutfitButtons)
            {
                string outfitKey = kvp.Key;
                kvp.Value.onClick.AddListener(() => OnWardrobeOutfitClicked(outfitKey));
            }
            _view.WardrobeGlassesButton?.onClick.AddListener(OnToggleWardrobeGlassesClicked);
            _view.WardrobeHeadphonesButton?.onClick.AddListener(OnToggleWardrobeHeadphonesClicked);
            _view.WardrobeAutoAttireButton?.onClick.AddListener(OnToggleSmartAutoAttireClicked);
            _view.WardrobeImportVrmButton?.onClick.AddListener(() => OnImportWardrobeSlotClickedAsync().SafeFireAndForget(nameof(OnImportWardrobeSlotClickedAsync)));
            _view.WardrobeReturnBuiltInButton?.onClick.AddListener(OnReturnBuiltInWardrobeClicked);
        }

        private void SubscribeStudioBusEvents()
        {
            if (_bridge?.EnvironmentDirector != null)
            {
                _bridge.EnvironmentDirector.OnWorkPeriodChanged += HandleEnvironmentDirectorChanged;
                _bridge.EnvironmentDirector.OnWeatherPresetChanged += HandleEnvironmentWeatherChanged;
            }
            if (_bridge?.DanceController != null)
            {
                _bridge.DanceController.OnChoreographyBeatChanged += HandleChoreographyBeatChanged;
                _bridge.DanceController.OnRoutineChanged += HandleDanceRoutineChanged;
            }
            UiTooltipTrigger.OnAnyUiHover -= HandleUiHoverTickFoley;
            UiTooltipTrigger.OnAnyUiHover += HandleUiHoverTickFoley;
            if (_eventBus == null) return;
            _eventBus.Subscribe<SoundscapeStateChangedEvent>(HandleSoundscapeStateChanged);
            _eventBus.Subscribe<StoryStateChangedEvent>(HandleStoryStateChanged);
            _eventBus.Subscribe<StoryChatContinuationRequestedEvent>(HandleStoryChatContinuationRequested);
            _eventBus.Subscribe<AsmrSpatialModeChangedEvent>(HandleAsmrSpatialModeChanged);
            _eventBus.Subscribe<PomodoroSettingsUpdatedEvent>(HandlePomodoroSettingsUpdated);
            _eventBus.Subscribe<WardrobeChangedEvent>(HandleWardrobeChanged);
            _eventBus.Subscribe<AvatarChangedEvent>(HandleStudioAvatarChanged);
            _eventBus.Subscribe<MemoryMindMapUpdatedEvent>(HandleMemoryMindMapUpdated);
            _eventBus.Subscribe<McpConsentRequestedEvent>(HandleMcpConsentRequested);
            _eventBus.Subscribe<McpBridgeStateChangedEvent>(HandleMcpBridgeStateChanged);
            _eventBus.Subscribe<LanSyncStateChangedEvent>(HandleLanSyncStateChanged);
        }

        private void UnsubscribeStudioBusEvents()
        {
            UiTooltipTrigger.OnAnyUiHover -= HandleUiHoverTickFoley;
            if (_bridge?.EnvironmentDirector != null)
            {
                _bridge.EnvironmentDirector.OnWorkPeriodChanged -= HandleEnvironmentDirectorChanged;
                _bridge.EnvironmentDirector.OnWeatherPresetChanged -= HandleEnvironmentWeatherChanged;
            }
            if (_bridge?.DanceController != null)
            {
                _bridge.DanceController.OnChoreographyBeatChanged -= HandleChoreographyBeatChanged;
                _bridge.DanceController.OnRoutineChanged -= HandleDanceRoutineChanged;
            }
            if (_eventBus == null) return;
            _eventBus.Unsubscribe<SoundscapeStateChangedEvent>(HandleSoundscapeStateChanged);
            _eventBus.Unsubscribe<StoryStateChangedEvent>(HandleStoryStateChanged);
            _eventBus.Unsubscribe<StoryChatContinuationRequestedEvent>(HandleStoryChatContinuationRequested);
            _eventBus.Unsubscribe<AsmrSpatialModeChangedEvent>(HandleAsmrSpatialModeChanged);
            _eventBus.Unsubscribe<PomodoroSettingsUpdatedEvent>(HandlePomodoroSettingsUpdated);
            _eventBus.Unsubscribe<WardrobeChangedEvent>(HandleWardrobeChanged);
            _eventBus.Unsubscribe<AvatarChangedEvent>(HandleStudioAvatarChanged);
            _eventBus.Unsubscribe<MemoryMindMapUpdatedEvent>(HandleMemoryMindMapUpdated);
            _eventBus.Unsubscribe<McpConsentRequestedEvent>(HandleMcpConsentRequested);
            _eventBus.Unsubscribe<McpBridgeStateChangedEvent>(HandleMcpBridgeStateChanged);
            _eventBus.Unsubscribe<LanSyncStateChangedEvent>(HandleLanSyncStateChanged);
        }

        private float _lastUiHoverTickRealtime = -10f;
        private void HandleUiHoverTickFoley()
        {
            if (_isShutdown || _eventBus == null) return;
            float now = Time.unscaledTime;
            if (now - _lastUiHoverTickRealtime < 0.06f) return;
            _lastUiHoverTickRealtime = now;
            _eventBus.Publish(new FoleyRequestedEvent(FoleyCategory.UiHoverTick, 0.35f));
        }

        private void HandleEnvironmentDirectorChanged(WorkPeriod _) => UpdateStudioEnvButtons();
        private void HandleEnvironmentWeatherChanged(WeatherPreset _) => UpdateStudioEnvButtons();

        private void TickStudioHud(float dt)
        {
            UpdateStudioClock(force: false);
            UpdateAsmrToastTimer(dt);
            UpdateStoryTypewriter(dt);
            UpdateStudioCinemaAndZenPeekFade(dt);
            UpdatePomodoroTipGlowPulse(dt);
            UpdateLanSyncExpiryCountdown();
        }

        private void UpdateCameraModalFraming(ActiveDrawer drawer, bool isStudioMode)
        {
            if (_bridge?.CameraDirector == null) return;

            bool rightSideModalOpen = isStudioMode && (
                drawer == ActiveDrawer.Schedule ||
                drawer == ActiveDrawer.Environment ||
                drawer == ActiveDrawer.Playlist ||
                drawer == ActiveDrawer.Wardrobe ||
                drawer == ActiveDrawer.Settings ||
                drawer == ActiveDrawer.Chat ||
                drawer == ActiveDrawer.Tasks ||
                drawer == ActiveDrawer.SetupWizard ||
                drawer == ActiveDrawer.MemoryMindMap ||
                drawer == ActiveDrawer.McpBridge ||
                drawer == ActiveDrawer.LanSync ||
                drawer == ActiveDrawer.DanceStudio ||
                drawer == ActiveDrawer.ImportCalibration);

            float offset = rightSideModalOpen ? MiyukiCameraDirector.DefaultModalHorizontalOffsetMeters : 0f;
            _bridge.CameraDirector.SetScreenHorizontalOffset(offset);
        }

        private void UpdateStudioCinemaAndZenPeekFade(float dt)
        {
            if (_view == null || _view.StudioHudRoot == null || !_view.StudioHudRoot.activeSelf) return;

            bool pointerMoved = false;
            bool nearEdgeOrCornerCard = false;

            if (TryGetClientPointerNormalized(out Vector2 pointerPx, out Vector2 clientSize))
            {
                if (_hasLastPointerPos && (pointerPx - _lastPointerPos).sqrMagnitude > 2.25f)
                {
                    pointerMoved = true;
                }
                _lastPointerPos = pointerPx;
                _hasLastPointerPos = true;

                const float edgeMarginPx = 92f;
                nearEdgeOrCornerCard =
                    pointerPx.x <= edgeMarginPx ||
                    pointerPx.x >= clientSize.x - edgeMarginPx ||
                    pointerPx.y <= edgeMarginPx ||
                    pointerPx.y >= clientSize.y - edgeMarginPx;

                if (!nearEdgeOrCornerCard)
                {
                    Camera cam = _view.Canvas != null ? _view.Canvas.worldCamera : null;
                    nearEdgeOrCornerCard =
                        (_view.StudioPomodoroRect != null && RectTransformUtility.RectangleContainsScreenPoint(_view.StudioPomodoroRect, pointerPx, cam)) ||
                        (_view.StudioClockRect != null && RectTransformUtility.RectangleContainsScreenPoint(_view.StudioClockRect, pointerPx, cam)) ||
                        (_view.StudioMiniMusicRect != null && RectTransformUtility.RectangleContainsScreenPoint(_view.StudioMiniMusicRect, pointerPx, cam)) ||
                        (_view.StudioPillDockRect != null && RectTransformUtility.RectangleContainsScreenPoint(_view.StudioPillDockRect, pointerPx, cam));
                }
            }

            if (pointerMoved || _activeDrawer != ActiveDrawer.None || _isZenMode)
            {
                _pointerIdleSeconds = 0f;
            }
            else if (!IsCinemaModeActive)
            {
                _pointerIdleSeconds += dt;
            }

            float targetAlpha;
            if (IsCinemaModeActive && !_isCinemaHudPinned && _activeDrawer == ActiveDrawer.None)
            {
                targetAlpha = nearEdgeOrCornerCard ? 1.0f : CinemaCornerAlpha;
                _currentHudCornerAlpha = Mathf.MoveTowards(_currentHudCornerAlpha, targetAlpha, dt * 6.5f);
            }
            else if (_activeDrawer == ActiveDrawer.None && !_isZenMode && _pointerIdleSeconds >= ZenPeekIdleDelaySeconds)
            {
                targetAlpha = ZenPeekCornerAlpha;
                _currentHudCornerAlpha = Mathf.MoveTowards(_currentHudCornerAlpha, targetAlpha, dt * 2.5f);
            }
            else
            {
                if (pointerMoved)
                {
                    _currentHudCornerAlpha = 1.0f;
                }
                else
                {
                    _currentHudCornerAlpha = Mathf.MoveTowards(_currentHudCornerAlpha, 1.0f, dt * 7.5f);
                }
            }

            ApplyCornerHudAlpha(_currentHudCornerAlpha);
        }

        private void ApplyCornerHudAlpha(float alpha)
        {
            _currentHudCornerAlpha = Mathf.Clamp01(alpha);
            bool interactive = _currentHudCornerAlpha > 0.25f;
            bool storyActive = _view?.StoryBarRoot != null && _view.StoryBarRoot.activeSelf;
            float bottomAlpha = (storyActive && _currentHudCornerAlpha <= 0.10f) ? 0f : _currentHudCornerAlpha;

            ApplyGroupAlpha(_view?.StudioPomodoroGroup, _currentHudCornerAlpha, interactive);
            ApplyGroupAlpha(_view?.StudioClockGroup, _currentHudCornerAlpha, interactive);
            ApplyGroupAlpha(_view?.StudioMiniMusicGroup, bottomAlpha, interactive);
            ApplyGroupAlpha(_view?.StudioPillDockGroup, bottomAlpha, interactive);
            ApplyGroupAlpha(_view?.FloatingStoryIndicatorGroup, _currentHudCornerAlpha, interactive);
        }

        private static void ApplyGroupAlpha(CanvasGroup cg, float alpha, bool interactive)
        {
            if (cg == null) return;
            cg.alpha = alpha;
            cg.interactable = interactive;
            cg.blocksRaycasts = interactive;
        }

        private bool TryGetClientPointerNormalized(out Vector2 pointerPx, out Vector2 clientSize)
        {
            if (_windowAdapter != null &&
                _windowAdapter.TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) &&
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

        private void UpdateStoryTypewriter(float dt)
        {
            if (_view == null || _view.StoryBarRoot == null || !_view.StoryBarRoot.activeSelf || _storyTypewriterCompleted)
            {
                return;
            }

            _storyTypewriterElapsed += dt;
            float progress;
            AudioClip activeClip = _voiceManager != null ? _voiceManager.ActiveAudioClip : null;
            AudioSource voiceSrc = _voiceManager != null ? _voiceManager.VoiceAudioSource : null;
            if (activeClip != null && activeClip.length > 0.1f && voiceSrc != null && voiceSrc.isPlaying)
            {
                progress = Mathf.Clamp01(voiceSrc.time / Mathf.Max(0.15f, activeClip.length * 0.92f));
            }
            else
            {
                progress = Mathf.Clamp01(_storyTypewriterElapsed / Mathf.Max(0.25f, _storyTypewriterDuration));
                if (_voiceManager != null && _voiceManager.IsSpeaking && progress >= 0.92f)
                {
                    // Hold last couple characters smoothly until speech finishes (capped cleanly)
                    progress = Mathf.Min(progress, 0.96f);
                }
            }

            if (_view.StoryEnglishText != null)
            {
                int enLen = _view.StoryEnglishText.text != null ? _view.StoryEnglishText.text.Length : 0;
                _view.StoryEnglishText.maxVisibleCharacters = progress >= 1f
                    ? int.MaxValue
                    : Mathf.Clamp(Mathf.CeilToInt(enLen * progress), 0, enLen);
            }
            if (_view.StoryJapaneseText != null)
            {
                int jpLen = _view.StoryJapaneseText.text != null ? _view.StoryJapaneseText.text.Length : 0;
                _view.StoryJapaneseText.maxVisibleCharacters = progress >= 1f
                    ? int.MaxValue
                    : Mathf.Clamp(Mathf.CeilToInt(jpLen * progress), 0, jpLen);
            }

            if (progress >= 1f && (_voiceManager == null || !_voiceManager.IsSpeaking || _storyTypewriterElapsed >= _storyTypewriterDuration + 0.5f))
            {
                CompleteStoryTypewriterImmediate();
            }
        }

        private void UpdatePomodoroTipGlowPulse(float dt)
        {
            if (_view?.StudioPomoTipGlowImage == null || _pomodoroController == null) return;
            bool running = _pomodoroController.CurrentPhase != PomodoroPhase.Idle && !_pomodoroController.IsPaused;
            if (!running)
            {
                _view.StudioPomoTipGlowImage.color = new Color(0.82f, 0.94f, 1.0f, 0.68f);
                _view.StudioPomoTipGlowRect.localScale = Vector3.one;
                return;
            }

            _pomoTipPulsePhase += dt * 3.2f;
            float pulse = 0.5f + 0.5f * Mathf.Sin(_pomoTipPulsePhase);
            Color baseCol = _pomodoroController.CurrentPhase == PomodoroPhase.FocusWork
                ? DesktopUiTheme.AccentRose
                : DesktopUiTheme.AccentEmerald;
            _view.StudioPomoTipGlowImage.color = Color.Lerp(baseCol, Color.white, 0.45f + 0.35f * pulse);
            float scale = 0.92f + 0.24f * pulse;
            _view.StudioPomoTipGlowRect.localScale = new Vector3(scale, scale, 1f);
        }

        private void SyncKeepsakeToBackdrop()
        {
            SyncBackdropCustomizations();
        }

        public void SyncBackdropCustomizations()
        {
            if (_bridge?.BackdropController == null) return;

            bool unlocked = _desktopSettings != null &&
                            (_desktopSettings.keepsakeSnowflakeUnlocked || _desktopSettings.totalFocusSessions >= 1);
            string keepsakeSlot = _desktopSettings != null ? _desktopSettings.deskKeepsakeSlot : "CrystalSnowflake";
            int sessions = _desktopSettings != null ? _desktopSettings.totalFocusSessions : 0;
            if (unlocked && sessions < 1) sessions = 1;

            _bridge.BackdropController.SetSnowflakeKeepsakeUnlocked(unlocked);
            _bridge.BackdropController.SetDeskKeepsake(keepsakeSlot, sessions);
            _bridge.BackdropController.SetDeskTeacupStyle(_desktopSettings != null ? _desktopSettings.deskTeacupStyle : "PorcelainSnowflake");
            _bridge.BackdropController.SetDeskWallArt(
                _desktopSettings != null ? _desktopSettings.deskWallArtPreset : "AcademyCrestArt",
                _desktopSettings?.deskWallArtCustomPath);
        }

        private void ApplyStudioSettingsToServices()
        {
            if (_soundscapeMixer != null && _desktopSettings != null)
            {
                _soundscapeMixer.ApplySettings(_desktopSettings);
            }
            SyncBackdropCustomizations();
        }

        private void SyncStudioControlsFromDto()
        {
            if (_view == null || _desktopSettings == null) return;

            if (_view.StudioPomoWorkValueText != null) _view.StudioPomoWorkValueText.text = _desktopSettings.pomodoroWorkMinutes.ToString();
            if (_view.StudioPomoBreakValueText != null) _view.StudioPomoBreakValueText.text = _desktopSettings.pomodoroShortBreakMinutes.ToString();
            if (_view.StudioPomoLoopValueText != null)
            {
                int loops = _desktopSettings.pomodoroCyclesBeforeLongBreak > 0 ? _desktopSettings.pomodoroCyclesBeforeLongBreak : 4;
                _view.StudioPomoLoopValueText.text = loops.ToString();
            }

            if (_view.EnvRainSlider != null) _view.EnvRainSlider.value = _desktopSettings.ambientRainVolume;
            if (_view.EnvRainValueText != null) _view.EnvRainValueText.text = _desktopSettings.ambientRainVolume.ToString("0.00");
            if (_view.EnvSnowSlider != null) _view.EnvSnowSlider.value = _desktopSettings.ambientSnowVolume;
            if (_view.EnvSnowValueText != null) _view.EnvSnowValueText.text = _desktopSettings.ambientSnowVolume.ToString("0.00");
            if (_view.EnvChimesSlider != null) _view.EnvChimesSlider.value = _desktopSettings.ambientChimesVolume;
            if (_view.EnvChimesValueText != null) _view.EnvChimesValueText.text = _desktopSettings.ambientChimesVolume.ToString("0.00");
            if (_view.EnvNightSlider != null) _view.EnvNightSlider.value = _desktopSettings.ambientNightVolume;
            if (_view.EnvNightValueText != null) _view.EnvNightValueText.text = _desktopSettings.ambientNightVolume.ToString("0.00");

            if (_view.PlaylistVolumeSlider != null) _view.PlaylistVolumeSlider.value = _desktopSettings.musicVolume;
            if (_view.PlaylistVolumeValueText != null) _view.PlaylistVolumeValueText.text = _desktopSettings.musicVolume.ToString("0.00");

            float realism = _companionSettings != null ? Mathf.Clamp01(_companionSettings.roomRealismBlend) : 0f;
            if (_view.EnvRoomRealismSlider != null) _view.EnvRoomRealismSlider.value = realism;
            if (_view.EnvRoomRealismValueText != null) _view.EnvRoomRealismValueText.text = realism.ToString("0.00");

            UpdateStudioEnvButtons();
            UpdateDeskSlotControls();
            UpdateMusicControls();
            UpdateScheduleStatsText();
            RebuildWeeklyHeatmap();
            UpdateWardrobeControls();
            SyncBackdropCustomizations();
        }

        private void OnStudioDrawerActivated(ActiveDrawer drawer)
        {
            if (drawer == ActiveDrawer.Schedule)
            {
                UpdateScheduleStatsText();
                RebuildWeeklyHeatmap();
                RebuildCalendarGrid();
                RebuildScheduleTodoList();
                _view.ScheduleModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            else if (drawer == ActiveDrawer.Environment)
            {
                UpdateStudioEnvButtons();
                UpdateDeskSlotControls();
                SyncStudioControlsFromDto();
                _view.EnvironmentModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            else if (drawer == ActiveDrawer.Playlist)
            {
                UpdateMusicControls();
                RebuildPlaylistTracks();
                _view.PlaylistModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            else if (drawer == ActiveDrawer.Wardrobe)
            {
                UpdateWardrobeControls();
                RebuildWardrobeSlotsList();
                _view.WardrobeModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            else if (drawer == ActiveDrawer.MemoryMindMap)
            {
                RebuildMemoryMindMapList();
                _view.MemoryMindMapModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            else if (drawer == ActiveDrawer.McpBridge)
            {
                SyncMcpBridgeControls();
                _view.McpBridgeModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            else if (drawer == ActiveDrawer.LanSync)
            {
                SyncLanSyncModalControls();
                _view.LanSyncModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            else if (drawer == ActiveDrawer.DanceStudio)
            {
                if (_bridge?.DanceController != null &&
                    _bridge.DanceController.ActiveKind == DanceRoutineKind.CustomChoreography &&
                    _bridge.DanceController.ActiveChoreography != null)
                {
                    _danceStudioSequence = _bridge.DanceController.ActiveChoreography.Clone();
                }
                SyncDanceStudioControls();
                _view.DanceStudioModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            else if (drawer == ActiveDrawer.ImportCalibration)
            {
                SyncImportCalibrationControls();
                _view.ImportCalibrationModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
        }

        private void UpdateStudioPomodoroRing(PomodoroPhase phase, bool paused, int totalSeconds, string clockStr)
        {
            if (_view == null || _pomodoroController == null) return;

            if (_view.StudioPomoTimeText != null)
            {
                _view.StudioPomoTimeText.text = clockStr;
            }
            if (_view.StudioPomoPlayPauseLabel != null)
            {
                bool showPlay = phase == PomodoroPhase.Idle || paused;
                _view.StudioPomoPlayPauseLabel.text = showPlay ? "Play" : "Pause";
                if (_view.StudioPomoPlayPauseIcon != null)
                {
                    _view.StudioPomoPlayPauseIcon.sprite = UiVectorIconFactory.GetIcon(showPlay ? "Play" : "Pause");
                }
            }

            int loops = Math.Max(1, _pomodoroController.CyclesBeforeLongBreak);
            int curCycle = (_pomodoroController.CompletedFocusCycles % loops) + 1;
            if (_view.StudioPomoCycleBadgeText != null)
            {
                _view.StudioPomoCycleBadgeText.text = $"{curCycle}/{loops}";
            }

            float totalPhaseSeconds = phase switch
            {
                PomodoroPhase.FocusWork => Math.Max(1f, _pomodoroController.WorkMinutes * 60f),
                PomodoroPhase.ShortBreak => Math.Max(1f, _pomodoroController.ShortBreakMinutes * 60f),
                PomodoroPhase.LongBreak => Math.Max(1f, _pomodoroController.LongBreakMinutes * 60f),
                _ => Math.Max(1f, _pomodoroController.WorkMinutes * 60f)
            };

            float fill = phase == PomodoroPhase.Idle
                ? 1.0f
                : Mathf.Clamp01(totalSeconds / totalPhaseSeconds);

            if (_view.StudioPomoProgressArc != null)
            {
                _view.StudioPomoProgressArc.fillAmount = fill;
                _view.StudioPomoProgressArc.color = phase switch
                {
                    PomodoroPhase.FocusWork => paused ? DesktopUiTheme.AccentAmber : DesktopUiTheme.AccentRose,
                    PomodoroPhase.ShortBreak or PomodoroPhase.LongBreak => DesktopUiTheme.AccentEmerald,
                    _ => DesktopUiTheme.AccentCyan
                };
            }

            if (_view.StudioPomoTipGlowRect != null)
            {
                const float ringRadius = 32f;
                float angleRad = (90f - fill * 360f) * Mathf.Deg2Rad;
                _view.StudioPomoTipGlowRect.anchoredPosition = new Vector2(
                    Mathf.Cos(angleRad) * ringRadius,
                    Mathf.Sin(angleRad) * ringRadius);
            }

            if (_view.StudioPomoPhaseText != null)
            {
                _view.StudioPomoPhaseText.text = phase switch
                {
                    PomodoroPhase.FocusWork => paused ? "Paused" : "Working",
                    PomodoroPhase.ShortBreak => "Short Break",
                    PomodoroPhase.LongBreak => "Long Break",
                    _ => "Idle  •  Ready"
                };
            }
        }

        private void UpdateStudioClock(bool force)
        {
            if (_view?.StudioClockTimeText == null) return;
            DateTime now = _context?.Clock != null ? _context.Clock.LocalNow : DateTime.Now;
            string hm = now.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (!force && string.Equals(hm, _lastClockText, StringComparison.Ordinal))
            {
                return;
            }
            _lastClockText = hm;
            _view.StudioClockTimeText.text = hm;
            if (_view.StudioClockDateText != null)
            {
                _view.StudioClockDateText.text = now.ToString("ddd, MMM d", CultureInfo.InvariantCulture);
            }
        }

        private void UpdateAsmrToastTimer(float dt)
        {
            if (_view?.AsmrHeadphonesToastRoot == null || !_view.AsmrHeadphonesToastRoot.activeSelf || _asmrToastRemaining < 0f)
            {
                return;
            }
            _asmrToastRemaining -= dt;
            if (_asmrToastRemaining <= 0f)
            {
                _asmrToastRemaining = -1f;
                _view.AsmrHeadphonesToastRoot.SetActive(false);
            }
        }

        private void AdjustPomodoroCycles(int delta)
        {
            if (_desktopSettings == null) return;
            int current = _desktopSettings.pomodoroCyclesBeforeLongBreak > 0 ? _desktopSettings.pomodoroCyclesBeforeLongBreak : 4;
            _desktopSettings.pomodoroCyclesBeforeLongBreak = Math.Clamp(current + delta, 1, 12);
            SaveDesktopSettings();
            _pomodoroController?.Configure(
                _desktopSettings.pomodoroWorkMinutes,
                _desktopSettings.pomodoroShortBreakMinutes,
                _desktopSettings.pomodoroLongBreakMinutes,
                _desktopSettings.pomodoroCyclesBeforeLongBreak);
            SyncStudioControlsFromDto();
            UpdatePomodoroLabels(force: true);
        }

        private void OnStudioHomeClicked()
        {
            SetActiveDrawer(ActiveDrawer.None);
            _storyController?.DismissStory();
            _bridge?.SetBackdropPreset("Cozy Study Desk");
            _bridge?.SetActivity("Idle", syncCamera: true);
            _bridge?.SetCameraPreset("Front Seated");
            _studioCamIndex = 0;
            if (_view?.PillDockCameraLabel != null) _view.PillDockCameraLabel.text = "Cam: Front";
        }

        private void OnCycleStudioCameraClicked()
        {
            _studioCamIndex = (_studioCamIndex + 1) % StudioCameraCycle.Length;
            string camName = StudioCameraCycle[_studioCamIndex];
            _bridge?.SetCameraPreset(camName);
            if (_view?.PillDockCameraLabel != null)
            {
                _view.PillDockCameraLabel.text = _studioCamIndex switch
                {
                    1 => "Cam: 3/4",
                    2 => "Cam: ASMR",
                    3 => "Cam: Stand",
                    _ => "Cam: Front"
                };
            }
        }

        private void OnStoryOrChatClicked()
        {
            if (_storyController != null && !_storyController.IsStoryActive && _activeDrawer != ActiveDrawer.Chat)
            {
                _storyController.TriggerFloatingIndicatorStory();
                return;
            }
            ToggleDrawer(ActiveDrawer.Chat);
        }

        private void OnToggleCurrentTrackFavorite()
        {
            if (_soundscapeMixer?.ActiveTrack == null) return;
            _soundscapeMixer.ToggleFavorite(_soundscapeMixer.ActiveTrack.Id);
            PersistSoundscapeSettings();
        }

        private void OnAmbientSliderChanged(AmbientLayerKind layer, float val, TextMeshProUGUI label)
        {
            if (label != null) label.text = val.ToString("0.00");
            if (_suppressUiEvents || _soundscapeMixer == null) return;
            _soundscapeMixer.SetAmbientLayerVolume(layer, val);
            PersistSoundscapeSettings();
        }

        private void PersistSoundscapeSettings()
        {
            if (_desktopSettings == null || _soundscapeMixer == null) return;
            _soundscapeMixer.WriteToSettings(_desktopSettings);
            SaveDesktopSettings();
        }

        private void ApplyStudioWorkPeriod(string period)
        {
            string normalized = MiyukiEnvironmentDirector.ToWorkPeriodName(MiyukiEnvironmentDirector.ParseWorkPeriod(period));
            if (_companionSettings != null) _companionSettings.workPeriod = normalized;
            _bridge?.SetWorkPeriod(normalized, immediate: false);
            SaveCompanionSettings();
            UpdateWorkPeriodAndWeatherButtons();
            UpdateStudioEnvButtons();
        }

        private void ApplyStudioWeather(string weather)
        {
            string normalized = MiyukiEnvironmentDirector.ToWeatherPresetName(MiyukiEnvironmentDirector.ParseWeatherPreset(weather));
            if (_companionSettings != null) _companionSettings.weatherPreset = normalized;
            _bridge?.SetWeatherPreset(normalized, immediate: false);
            SaveCompanionSettings();
            UpdateWorkPeriodAndWeatherButtons();
            UpdateStudioEnvButtons();
        }

        private void ApplyStudioBackdrop(string backdrop)
        {
            string normalized = MiyukiBackdropController.NormalizePresetName(backdrop);
            if (_companionSettings != null) _companionSettings.backdropPreset = normalized;
            _bridge?.SetBackdropPreset(normalized);
            SaveCompanionSettings();
            UpdateBackdropPresetButtons();
            UpdateStudioEnvButtons();
        }

        private void UpdateStudioPillDockHighlights()
        {
            if (_view == null) return;
            void SetDockActive(Button btn, bool active)
            {
                Image img = btn != null ? btn.GetComponent<Image>() : null;
                if (img != null) img.color = active ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;
            }
            bool storyActive = _storyController != null && _storyController.IsStoryActive;
            bool danceActive = _bridge?.DanceController != null && _bridge.DanceController.IsDanceActive;
            SetDockActive(_view.PillDockScheduleButton, _activeDrawer == ActiveDrawer.Schedule);
            SetDockActive(_view.PillDockEnvButton, _activeDrawer == ActiveDrawer.Environment);
            SetDockActive(_view.PillDockWardrobeButton, _activeDrawer == ActiveDrawer.Wardrobe);
            SetDockActive(_view.PillDockDanceButton, danceActive);
            SetDockActive(_view.PillDockStoryChatButton, storyActive || _activeDrawer == ActiveDrawer.Chat || _activeDrawer == ActiveDrawer.MemoryMindMap);
            SetDockActive(_view.PillDockSettingsButton, _activeDrawer == ActiveDrawer.Settings || _activeDrawer == ActiveDrawer.SetupWizard || _activeDrawer == ActiveDrawer.McpBridge || _activeDrawer == ActiveDrawer.LanSync || _activeDrawer == ActiveDrawer.ImportCalibration);
        }

        private void UpdateStudioEnvButtons()
        {
            if (_view == null) return;
            string rawPeriod = _bridge?.EnvironmentDirector != null
                ? _bridge.EnvironmentDirector.CurrentWorkPeriodName
                : _companionSettings?.workPeriod;
            string activePeriod = MiyukiEnvironmentDirector.ToWorkPeriodName(
                MiyukiEnvironmentDirector.ParseWorkPeriod(rawPeriod));
            foreach (var kvp in _view.EnvWorkPeriodButtons)
            {
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null) img.color = string.Equals(kvp.Key, activePeriod, StringComparison.OrdinalIgnoreCase) ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            }

            string rawWeather = _bridge?.EnvironmentDirector != null
                ? _bridge.EnvironmentDirector.CurrentWeatherPresetName
                : _companionSettings?.weatherPreset;
            string activeWeather = MiyukiEnvironmentDirector.ToWeatherPresetName(
                MiyukiEnvironmentDirector.ParseWeatherPreset(rawWeather));
            foreach (var kvp in _view.EnvWeatherButtons)
            {
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null) img.color = string.Equals(kvp.Key, activeWeather, StringComparison.OrdinalIgnoreCase) ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            }

            string rawBackdrop = _bridge != null ? _bridge.CurrentBackdropPreset : _companionSettings?.backdropPreset;
            string activeBackdrop = MiyukiBackdropController.NormalizePresetName(rawBackdrop);
            foreach (var kvp in _view.EnvBackdropButtons)
            {
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null) img.color = string.Equals(kvp.Key, activeBackdrop, StringComparison.OrdinalIgnoreCase) ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            }
            foreach (var kvp in _view.EnvRoomStageButtons)
            {
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null) img.color = string.Equals(kvp.Key, activeBackdrop, StringComparison.OrdinalIgnoreCase) ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            }

            MiyukiActivityState activeActivity = _bridge?.ActivityController != null
                ? _bridge.ActivityController.CurrentActivity
                : MiyukiActivityState.SeatedIdle;
            foreach (var kvp in _view.EnvActivityButtons)
            {
                bool match = MiyukiActivityController.ParseActivity(kvp.Key) == activeActivity;
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null) img.color = match ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            }
        }

        private void UpdateMusicControls()
        {
            if (_view == null) return;
            SoundscapeTrackInfo track = _soundscapeMixer?.ActiveTrack;
            bool playing = _soundscapeMixer != null && _soundscapeMixer.IsPlaying;

            if (_view.MiniMusicTitleText != null)
            {
                _view.MiniMusicTitleText.text = track != null ? track.Title : "Moonlit Study Rhodes";
            }
            if (_view.MiniMusicSubText != null)
            {
                string artist = track != null ? track.Artist : "Miyuki Lo-Fi";
                string status = playing ? (_soundscapeMixer.IsDucking ? "Ducked" : "Playing") : "Paused";
                _view.MiniMusicSubText.text = $"{artist}  •  {status}";
            }
            if (_view.MiniMusicPlayPauseLabel != null)
            {
                _view.MiniMusicPlayPauseLabel.text = playing ? "Pause" : "Play";
                if (_view.MiniMusicPlayPauseIcon != null)
                {
                    _view.MiniMusicPlayPauseIcon.sprite = UiVectorIconFactory.GetIcon(playing ? "Pause" : "Play");
                }
            }
            if (_view.MiniMusicFavLabel != null)
            {
                bool fav = track != null && track.IsFavorite;
                _view.MiniMusicFavLabel.text = string.Empty;
                _view.MiniMusicFavLabel.color = fav ? DesktopUiTheme.AccentRose : DesktopUiTheme.TextMuted;
                if (_view.MiniMusicFavIcon != null)
                {
                    _view.MiniMusicFavIcon.color = fav ? DesktopUiTheme.AccentRose : DesktopUiTheme.TextMuted;
                }
            }
            if (_view.PlaylistShuffleLabel != null)
            {
                bool shuf = _soundscapeMixer != null && _soundscapeMixer.IsShuffleEnabled;
                _view.PlaylistShuffleLabel.text = shuf ? "Shuffle: On" : "Shuffle: Off";
            }
            if (_view.PlaylistLoopLabel != null)
            {
                SoundscapeLoopMode lm = _soundscapeMixer != null ? _soundscapeMixer.LoopMode : SoundscapeLoopMode.Playlist;
                _view.PlaylistLoopLabel.text = $"Loop: {lm}";
            }
        }

        private void RebuildPlaylistTracks()
        {
            if (_view?.PlaylistTracksContent == null || _theme == null) return;
            ClearChildren(_view.PlaylistTracksContent);
            if (_soundscapeMixer == null) return;

            IReadOnlyList<SoundscapeTrackInfo> tracks = _soundscapeMixer.Tracks;
            for (int i = 0; i < tracks.Count; i++)
            {
                int idx = i;
                SoundscapeTrackInfo t = tracks[i];
                bool isActive = i == _soundscapeMixer.ActiveTrackIndex;

                RectTransform row = DesktopUiTheme.CreateRow($"TrackRow_{i}", _view.PlaylistTracksContent, 4f, 26f);
                Button playBtn = DesktopUiTheme.CreateButton(
                    $"TrackBtn_{i}",
                    row,
                    _theme,
                    t.Title,
                    isActive ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                    isActive ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary,
                    11f,
                    null,
                    24f,
                    false,
                    out _);
                playBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                playBtn.onClick.AddListener(() => _soundscapeMixer.SelectTrack(idx, autoPlay: true));

                string trackId = t.Id;
                Button favBtn = DesktopUiTheme.CreateButton(
                    $"Fav_{i}",
                    row,
                    _theme,
                    string.Empty,
                    DesktopUiTheme.ButtonBg,
                    t.IsFavorite ? DesktopUiTheme.AccentRose : DesktopUiTheme.TextMuted,
                    12f,
                    26f,
                    24f,
                    true,
                    out _);
                UiVectorIconFactory.AttachIconToButton(favBtn, "Heart", t.IsFavorite ? DesktopUiTheme.AccentRose : DesktopUiTheme.TextMuted, 12f, iconOnly: true);
                favBtn.onClick.AddListener(() =>
                {
                    _soundscapeMixer.ToggleFavorite(trackId);
                    PersistSoundscapeSettings();
                });
            }
        }

        private void ShiftCalendarMonth(int monthDelta)
        {
            if (_displayedCalendarMonth == default)
            {
                DateTime now = _context?.Clock != null ? _context.Clock.LocalNow : DateTime.Now;
                _displayedCalendarMonth = new DateTime(now.Year, now.Month, 1);
            }
            _displayedCalendarMonth = _displayedCalendarMonth.AddMonths(monthDelta);
            _selectedCalendarDay = 1;
            RebuildCalendarGrid();
        }

        private void RebuildCalendarGrid()
        {
            if (_view?.ScheduleDayButtons == null || _view.ScheduleDayButtons.Count < 42) return;
            if (_displayedCalendarMonth == default)
            {
                DateTime nowInit = _context?.Clock != null ? _context.Clock.LocalNow : DateTime.Now;
                _displayedCalendarMonth = new DateTime(nowInit.Year, nowInit.Month, 1);
                _selectedCalendarDay = nowInit.Day;
            }

            if (_view.ScheduleMonthTitleText != null)
            {
                _view.ScheduleMonthTitleText.text = _displayedCalendarMonth.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
            }

            DateTime today = _context?.Clock != null ? _context.Clock.LocalNow : DateTime.Now;
            int daysInMonth = DateTime.DaysInMonth(_displayedCalendarMonth.Year, _displayedCalendarMonth.Month);
            int mondayOffset = ((int)_displayedCalendarMonth.DayOfWeek + 6) % 7;

            for (int cell = 0; cell < 42; cell++)
            {
                Button btn = _view.ScheduleDayButtons[cell];
                TextMeshProUGUI lbl = _view.ScheduleDayLabels[cell];
                Image bg = _view.ScheduleDayBgs[cell];
                int dayNum = cell - mondayOffset + 1;

                btn.onClick.RemoveAllListeners();
                if (dayNum < 1 || dayNum > daysInMonth)
                {
                    btn.interactable = false;
                    lbl.text = string.Empty;
                    bg.color = new Color(0f, 0f, 0f, 0.14f);
                    continue;
                }

                bool isToday = today.Year == _displayedCalendarMonth.Year &&
                               today.Month == _displayedCalendarMonth.Month &&
                               today.Day == dayNum;
                bool isSelected = dayNum == _selectedCalendarDay;

                btn.interactable = true;
                lbl.text = dayNum.ToString(CultureInfo.InvariantCulture);
                lbl.color = isToday ? DesktopUiTheme.AccentCyan : (isSelected ? DesktopUiTheme.AccentRose : DesktopUiTheme.TextPrimary);
                bg.color = isToday
                    ? DesktopUiTheme.ButtonActiveBg
                    : (isSelected ? DesktopUiTheme.AccentRoseSoft : DesktopUiTheme.ButtonBg);

                int capturedDay = dayNum;
                btn.onClick.AddListener(() =>
                {
                    _selectedCalendarDay = capturedDay;
                    RebuildCalendarGrid();
                });
            }
        }

        private void OnScheduleAddTodoClicked()
        {
            if (_view?.ScheduleTodoInput == null || _reminderController == null) return;
            string title = _view.ScheduleTodoInput.text;
            if (string.IsNullOrWhiteSpace(title)) return;
            _reminderController.AddTodo(title);
            _view.ScheduleTodoInput.text = string.Empty;
        }

        private void RebuildScheduleTodoList()
        {
            if (_view?.ScheduleTodosContent == null || _reminderController == null || _theme == null) return;
            ClearChildren(_view.ScheduleTodosContent);

            IReadOnlyList<TodoItemDto> todos = _reminderController.Todos;
            if (todos.Count == 0)
            {
                DesktopUiTheme.CreateText("EmptyScheduleTodo", _view.ScheduleTodosContent, _theme, "No tasks yet — add one above!", 11f, DesktopUiTheme.TextMuted);
                return;
            }

            for (int i = 0; i < todos.Count; i++)
            {
                TodoItemDto todo = todos[i];
                RectTransform row = DesktopUiTheme.CreateRow($"SchedTodo_{i}", _view.ScheduleTodosContent, 4f, 24f);
                bool currentCompleted = todo.completed;
                Toggle tgl = DesktopUiTheme.CreateToggle("Done", row, _theme, todo.title, 11f, currentCompleted);
                var tglLabel = tgl.GetComponentInChildren<TextMeshProUGUI>();
                if (tglLabel != null) tglLabel.color = currentCompleted ? DesktopUiTheme.TextMuted : DesktopUiTheme.TextPrimary;
                string todoId = todo.id;
                tgl.onValueChanged.AddListener(val =>
                {
                    if (_suppressUiEvents || _isRebuildingTasks || val == currentCompleted) return;
                    _reminderController.ToggleTodo(todoId);
                });
                Button del = DesktopUiTheme.CreateButton("Del", row, _theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 10f, 22f, 22f, true, out _);
                del.onClick.AddListener(() => _reminderController.DeleteTodo(todoId));
            }
        }

        private void UpdateScheduleStatsText()
        {
            if (_view?.ScheduleFocusStatsText == null || _desktopSettings == null) return;
            string todayIso = (_context?.Clock != null ? _context.Clock.LocalNow : DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            int todayMin = string.Equals(_desktopSettings.lastFocusDateIso, todayIso, StringComparison.Ordinal)
                ? _desktopSettings.todayFocusMinutes
                : 0;
            int totalMin = Math.Max(0, _desktopSettings.totalFocusMinutes);
            int totalH = totalMin / 60;
            int remM = totalMin % 60;
            string totalStr = totalH > 0 ? $"{totalH}h {remM}m" : $"{totalMin}m";
            _view.ScheduleFocusStatsText.text = $"Today: {todayMin}m  •  Total: {totalStr}  •  {_desktopSettings.totalFocusSessions} cycles";
        }

        private void UpdateStoryUi()
        {
            if (_view == null) return;

            bool active = _storyController != null && _storyController.IsStoryActive;
            bool showIndicator = _storyController != null && !active && _storyController.HasPendingIndicator;

            if (_view.FloatingStoryIndicatorRoot != null)
            {
                _view.FloatingStoryIndicatorRoot.SetActive(showIndicator);
            }

            if (_view.StoryBarRoot == null) return;
            _view.StoryBarRoot.SetActive(active);
            if (!active)
            {
                _lastTypewriterBeatKey = string.Empty;
                _storyTypewriterCompleted = true;
                return;
            }

            StoryBeat beat = _storyController.CurrentBeat;
            string beatKey = $"{_storyController.ActiveEpisode?.EpisodeId}:{_storyController.CurrentBeatIndex}";
            bool isNewBeat = !string.Equals(beatKey, _lastTypewriterBeatKey, StringComparison.Ordinal);

            if (_view.StoryEpisodeTitleText != null)
            {
                _view.StoryEpisodeTitleText.text = $"STORY  •  {_storyController.ActiveEpisode?.Title ?? "Miyuki"}";
            }
            if (_view.StoryEnglishText != null)
            {
                _view.StoryEnglishText.text = _storyController.GetDisplayEnglishLine(beat);
            }
            if (_view.StoryJapaneseText != null)
            {
                _view.StoryJapaneseText.text = beat.JapaneseLine;
            }

            if (isNewBeat)
            {
                _lastTypewriterBeatKey = beatKey;
                _storyTypewriterElapsed = 0f;
                int maxChars = Math.Max(beat.EnglishLine != null ? beat.EnglishLine.Length : 0, beat.JapaneseLine != null ? beat.JapaneseLine.Length : 0);
                _storyTypewriterDuration = Mathf.Clamp(maxChars / 38f, 1.15f, 4.2f);
                _storyTypewriterCompleted = maxChars == 0;
                if (_view.StoryEnglishText != null) _view.StoryEnglishText.maxVisibleCharacters = _storyTypewriterCompleted ? int.MaxValue : 0;
                if (_view.StoryJapaneseText != null) _view.StoryJapaneseText.maxVisibleCharacters = _storyTypewriterCompleted ? int.MaxValue : 0;
            }

            for (int i = 0; i < _view.StoryChoiceButtons.Count; i++)
            {
                Button btn = _view.StoryChoiceButtons[i];
                TextMeshProUGUI lbl = _view.StoryChoiceLabels[i];
                if (i < beat.Choices.Count)
                {
                    btn.gameObject.SetActive(true);
                    lbl.text = beat.Choices[i].Label;
                }
                else
                {
                    btn.gameObject.SetActive(false);
                }
            }
        }

        private void HandleSoundscapeStateChanged(SoundscapeStateChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            UpdateMusicControls();
            RebuildPlaylistTracks();
        }

        private void HandleStoryStateChanged(StoryStateChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            UpdateStoryUi();
            UpdateStudioPillDockHighlights();
        }

        private void HandleStoryChatContinuationRequested(StoryChatContinuationRequestedEvent evt)
        {
            HandleStoryChatContinuationRequestedAsync(evt).SafeFireAndForget(nameof(HandleStoryChatContinuationRequestedAsync));
        }

        private async Task HandleStoryChatContinuationRequestedAsync(StoryChatContinuationRequestedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            OpenChatDrawer();
            try
            {
                await SendChatMessageAsync(evt.PromptText, isClipboardAssist: false, displayUserSummary: evt.ChoiceLabel);
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_isShutdown)
                {
                    Debug.LogWarning($"[DesktopCompanionUi] Story chat continuation failed: {ex.Message}");
                }
            }
        }

        private void HandleAsmrSpatialModeChanged(AsmrSpatialModeChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            ShowAsmrHeadphonesToast(evt.Enabled, autoHide: true);
        }

        private void HandlePomodoroSettingsUpdated(PomodoroSettingsUpdatedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            UpdatePomodoroLabels(force: true);
        }

        private void HandleStudioPomodoroPhaseChanged(PomodoroPhaseChangedEvent evt)
        {
            if (_desktopSettings == null) return;

            if (evt.Phase == PomodoroPhase.Idle && evt.CompletedFocusCycles == 0)
            {
                _lastPomodoroCompletedCycles = 0;
                return;
            }

            if ((evt.Phase == PomodoroPhase.ShortBreak || evt.Phase == PomodoroPhase.LongBreak) &&
                evt.CompletedFocusCycles > _lastPomodoroCompletedCycles)
            {
                _lastPomodoroCompletedCycles = evt.CompletedFocusCycles;
                int addMinutes = _pomodoroController != null ? _pomodoroController.WorkMinutes : _desktopSettings.pomodoroWorkMinutes;
                string todayIso = (_context?.Clock != null ? _context.Clock.LocalNow : DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!string.Equals(_desktopSettings.lastFocusDateIso, todayIso, StringComparison.Ordinal))
                {
                    _desktopSettings.lastFocusDateIso = todayIso;
                    _desktopSettings.todayFocusMinutes = 0;
                }
                _desktopSettings.todayFocusMinutes += addMinutes;
                _desktopSettings.totalFocusMinutes += addMinutes;
                _desktopSettings.totalFocusSessions++;
                _desktopSettings.keepsakeSnowflakeUnlocked = true;
                _desktopSettings.dailyFocusHistory ??= new List<DailyFocusBucketDto>();
                FocusAnalyticsUtility.RecordFocusSession(_desktopSettings.dailyFocusHistory, todayIso, addMinutes, 1);
                SaveDesktopSettings();
                UpdateScheduleStatsText();
                RebuildWeeklyHeatmap();
                SyncBackdropCustomizations();
            }
        }

        // ---------------------------------------------------------------------
        // Round 2.4-A Weekly Focus Heatmap, Desk Slots, Memory Mind Map & MCP UI
        // ---------------------------------------------------------------------

        private MemoryCategory? _memoryMapFilter;
        private MemoryCategory _memoryMapAddCategory = MemoryCategory.Preferences;
        private string _activePendingConsentId = string.Empty;

        public void RebuildWeeklyHeatmap()
        {
            if (_view == null || _desktopSettings == null) return;
            DateTime today = _context?.Clock != null ? _context.Clock.LocalNow : DateTime.Now;
            WeeklyFocusHeatmapSummary summary = FocusAnalyticsUtility.BuildWeeklyHeatmap(_desktopSettings.dailyFocusHistory, today);

            if (_view.ScheduleHeatmapStatsText != null)
            {
                _view.ScheduleHeatmapStatsText.text =
                    $"7-Day Focus: {summary.WeeklyTotalMinutes}m ({summary.WeeklyTotalSessions} sessions)  •  Streak: {summary.CurrentStreakDays}d";
            }

            if (_view.ScheduleHeatmapDayBgs != null && _view.ScheduleHeatmapDayLabels != null)
            {
                int count = Math.Min(summary.Days.Count, Math.Min(_view.ScheduleHeatmapDayBgs.Count, _view.ScheduleHeatmapDayLabels.Count));
                for (int i = 0; i < count; i++)
                {
                    WeeklyFocusDaySummary day = summary.Days[i];
                    Image bg = _view.ScheduleHeatmapDayBgs[i];
                    TextMeshProUGUI lbl = _view.ScheduleHeatmapDayLabels[i];
                    if (bg != null) bg.color = ResolveHeatmapTierColor(day.IntensityTier);
                    if (lbl != null)
                    {
                        lbl.text = day.FocusMinutes > 0 ? $"{day.ShortDayLabel}\n{day.FocusMinutes}m" : day.ShortDayLabel;
                        lbl.color = day.IntensityTier >= 2 ? DesktopUiTheme.TextPrimary : DesktopUiTheme.TextMuted;
                    }
                }
            }
        }

        private static Color ResolveHeatmapTierColor(int tier)
        {
            return tier switch
            {
                1 => new Color(0.11f, 0.27f, 0.42f, 0.94f),
                2 => new Color(0.13f, 0.42f, 0.58f, 0.95f),
                3 => new Color(0.16f, 0.62f, 0.68f, 0.96f),
                4 => new Color(0.22f, 0.80f, 0.64f, 0.98f),
                _ => new Color(0.10f, 0.14f, 0.22f, 0.90f)
            };
        }

        private void OnCycleDeskKeepsakeClicked()
        {
            if (_desktopSettings == null) return;
            DeskKeepsakeKind next = DeskSlotHelper.CycleNextKeepsake(_desktopSettings.deskKeepsakeSlot);
            _desktopSettings.deskKeepsakeSlot = DeskSlotHelper.ToKeepsakeId(next);
            SaveDesktopSettings();
            SyncBackdropCustomizations();
            UpdateDeskSlotControls();
        }

        private void OnCycleDeskTeacupClicked()
        {
            if (_desktopSettings == null) return;
            DeskTeacupStyle next = DeskSlotHelper.CycleNextTeacupStyle(_desktopSettings.deskTeacupStyle);
            _desktopSettings.deskTeacupStyle = DeskSlotHelper.ToTeacupStyleId(next);
            SaveDesktopSettings();
            SyncBackdropCustomizations();
            UpdateDeskSlotControls();
        }

        private void OnCycleDeskWallArtClicked()
        {
            if (_desktopSettings == null) return;
            DeskWallArtPreset next = DeskSlotHelper.CycleNextWallArtPreset(_desktopSettings.deskWallArtPreset);
            _desktopSettings.deskWallArtPreset = DeskSlotHelper.ToWallArtPresetId(next);
            _desktopSettings.deskWallArtCustomPath = string.Empty;
            SaveDesktopSettings();
            SyncBackdropCustomizations();
            UpdateDeskSlotControls();
        }

        private void OnApplyCustomWallArtClicked()
        {
            if (_desktopSettings == null || _view?.EnvWallArtCustomInput == null) return;
            string rawPath = _view.EnvWallArtCustomInput.text;
            if (DeskSlotHelper.IsSafeWallArtPath(rawPath, out string canonical, out string err))
            {
                _desktopSettings.deskWallArtPreset = "CustomImage";
                _desktopSettings.deskWallArtCustomPath = canonical;
                SaveDesktopSettings();
                SyncBackdropCustomizations();
                UpdateDeskSlotControls();
                SetSettingsFeedback("Applied custom study wall-art texture.", isError: false);
            }
            else
            {
                SetSettingsFeedback($"Wall art rejected: {err}", isError: true);
            }
        }

        private void UpdateDeskSlotControls()
        {
            if (_view == null || _desktopSettings == null) return;
            if (_view.EnvKeepsakeLabel != null)
            {
                DeskKeepsakeKind k = DeskSlotHelper.ParseKeepsake(_desktopSettings.deskKeepsakeSlot);
                _view.EnvKeepsakeLabel.text = $"Keepsake: {DeskSlotHelper.ToKeepsakeDisplayName(k)}";
            }
            if (_view.EnvTeacupLabel != null)
            {
                DeskTeacupStyle t = DeskSlotHelper.ParseTeacupStyle(_desktopSettings.deskTeacupStyle);
                _view.EnvTeacupLabel.text = $"Teacup: {DeskSlotHelper.ToTeacupDisplayName(t)}";
            }
            if (_view.EnvWallArtLabel != null)
            {
                DeskWallArtPreset w = DeskSlotHelper.ParseWallArtPreset(_desktopSettings.deskWallArtPreset);
                _view.EnvWallArtLabel.text = $"Wall Art: {DeskSlotHelper.ToWallArtDisplayName(w)}";
            }
            if (_view.EnvWallArtCustomInput != null && !string.Equals(_view.EnvWallArtCustomInput.text, _desktopSettings.deskWallArtCustomPath ?? string.Empty, StringComparison.Ordinal))
            {
                _view.EnvWallArtCustomInput.SetTextWithoutNotify(_desktopSettings.deskWallArtCustomPath ?? string.Empty);
            }
        }

        private void BindMemoryMindMapCallbacks()
        {
            if (_view == null) return;
            _view.MemoryMapCloseButton?.onClick.AddListener(() => SetActiveDrawer(ActiveDrawer.None));
            foreach (var kvp in _view.MemoryMapFilterButtons)
            {
                string filterKey = kvp.Key;
                kvp.Value?.onClick.AddListener(() =>
                {
                    _memoryMapFilter = string.Equals(filterKey, "All", StringComparison.OrdinalIgnoreCase)
                        ? (MemoryCategory?)null
                        : MemoryCategoryHelper.Parse(filterKey);
                    RebuildMemoryMindMapList();
                });
            }

            _view.MemoryMapAddCategoryButton?.onClick.AddListener(() =>
            {
                _memoryMapAddCategory = (MemoryCategory)(((int)_memoryMapAddCategory + 1) % 4);
                if (_view.MemoryMapAddCategoryLabel != null)
                {
                    _view.MemoryMapAddCategoryLabel.text = MemoryCategoryHelper.ToDisplayString(_memoryMapAddCategory);
                }
            });

            _view.MemoryMapAddButton?.onClick.AddListener(OnAddMemoryBlockClicked);
            _view.MemoryMapInputField?.onSubmit.AddListener(_ => OnAddMemoryBlockClicked());
            _view.MemoryMapDistillButton?.onClick.AddListener(() => OnDistillMemoryNowClickedAsync().SafeFireAndForget(nameof(OnDistillMemoryNowClickedAsync)));
        }

        private void OnAddMemoryBlockClicked()
        {
            if (_view?.MemoryMapInputField == null) return;
            string text = _view.MemoryMapInputField.text;
            if (string.IsNullOrWhiteSpace(text)) return;

            if (_memoryDistillationService != null)
            {
                _memoryDistillationService.AddBlock(_memoryMapAddCategory, text, isPinned: true);
            }
            else if (_storage != null)
            {
                var list = new List<MemoryBlockDto>(_storage.LoadMemoryBlocks());
                long nowMs = _context?.Clock != null ? _context.Clock.UtcNowMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                list.Add(new MemoryBlockDto
                {
                    id = Guid.NewGuid().ToString("N"),
                    category = MemoryCategoryHelper.ToDisplayString(_memoryMapAddCategory),
                    content = text.Trim(),
                    confidence = 1.0f,
                    createdAtMs = nowMs,
                    updatedAtMs = nowMs,
                    sourceSessionId = "manual",
                    isPinned = true
                });
                _storage.SaveMemoryBlocks(list);
            }

            _view.MemoryMapInputField.text = string.Empty;
            RebuildMemoryMindMapList();
            RebuildMemoriesList();
        }

        private async Task OnDistillMemoryNowClickedAsync()
        {
            if (_memoryDistillationService == null || _isShutdown) return;
            try
            {
                CancellationToken ct = _shutdownCts?.Token ?? CancellationToken.None;
                await _memoryDistillationService.DistillNowAsync(ct);
                if (!_isShutdown && _view != null)
                {
                    RebuildMemoryMindMapList();
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_isShutdown)
                {
                    Debug.LogWarning($"[DesktopCompanionUi] DistillNow failed: {ex.Message}");
                    if (_view?.MemoryMapStatsText != null)
                    {
                        _view.MemoryMapStatsText.text = $"Distillation failed: {ex.Message}";
                        _view.MemoryMapStatsText.color = DesktopUiTheme.AccentDanger;
                    }
                }
            }
        }

        private void HandleMemoryMindMapUpdated(MemoryMindMapUpdatedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            RebuildMemoriesList();
            if (_view.MemoryMindMapModalRoot != null && _view.MemoryMindMapModalRoot.activeSelf)
            {
                RebuildMemoryMindMapList();
            }
        }

        public void RebuildMemoryMindMapList()
        {
            if (_view?.MemoryMapListContent == null || _theme == null || _storage == null) return;

            foreach (var kvp in _view.MemoryMapFilterButtons)
            {
                bool active = (!_memoryMapFilter.HasValue && string.Equals(kvp.Key, "All", StringComparison.OrdinalIgnoreCase)) ||
                              (_memoryMapFilter.HasValue && string.Equals(kvp.Key, MemoryCategoryHelper.ToDisplayString(_memoryMapFilter.Value), StringComparison.OrdinalIgnoreCase));
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null) img.color = active ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            }

            IReadOnlyList<MemoryBlockDto> all = _storage.LoadMemoryBlocks();
            if (_view.MemoryMapStatsText != null)
            {
                bool autoOn = _desktopSettings == null || _desktopSettings.memoryDistillationEnabled;
                _view.MemoryMapStatsText.text = $"{all.Count} memory block(s)  •  Idle distillation: {(autoOn ? "On" : "Off")}";
                _view.MemoryMapStatsText.color = DesktopUiTheme.AccentCyan;
            }

            ClearChildren(_view.MemoryMapListContent);
            int shown = 0;
            for (int i = 0; i < all.Count; i++)
            {
                MemoryBlockDto b = all[i];
                if (b == null) continue;
                if (_memoryMapFilter.HasValue &&
                    !string.Equals(b.category, MemoryCategoryHelper.ToDisplayString(_memoryMapFilter.Value), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                shown++;
                string blockId = b.id;
                RectTransform row = DesktopUiTheme.CreateRow($"MemBlock_{i}", _view.MemoryMapListContent, 4f, 28f);
                Image rowBg = row.gameObject.AddComponent<Image>();
                rowBg.color = DesktopUiTheme.PanelCardBg;

                string label = $"[{MemoryCategoryHelper.Normalize(b.category)}] {b.content}";
                TextMeshProUGUI txt = DesktopUiTheme.CreateText("Txt", row, _theme, label, 10f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, wrap: true);
                txt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                Button pinBtn = DesktopUiTheme.CreateButton("PinBtn", row, _theme, b.isPinned ? "Pinned" : "Pin", b.isPinned ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg, b.isPinned ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextMuted, 9f, 44f, 22f, true, out _);
                pinBtn.onClick.AddListener(() =>
                {
                    if (_memoryDistillationService != null)
                    {
                        _memoryDistillationService.TogglePin(blockId);
                    }
                    else
                    {
                        var list = new List<MemoryBlockDto>(_storage.LoadMemoryBlocks());
                        for (int k = 0; k < list.Count; k++)
                        {
                            if (string.Equals(list[k].id, blockId, StringComparison.Ordinal))
                            {
                                list[k].isPinned = !list[k].isPinned;
                                break;
                            }
                        }
                        _storage.SaveMemoryBlocks(list);
                    }
                    RebuildMemoryMindMapList();
                    RebuildMemoriesList();
                });

                Button delBtn = DesktopUiTheme.CreateButton("DelBtn", row, _theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 9.5f, 22f, 22f, true, out _);
                delBtn.onClick.AddListener(() =>
                {
                    if (_memoryDistillationService != null)
                    {
                        _memoryDistillationService.DeleteBlock(blockId);
                    }
                    else
                    {
                        var list = new List<MemoryBlockDto>(_storage.LoadMemoryBlocks());
                        list.RemoveAll(item => string.Equals(item.id, blockId, StringComparison.Ordinal));
                        _storage.SaveMemoryBlocks(list);
                    }
                    RebuildMemoryMindMapList();
                    RebuildMemoriesList();
                });
            }

            if (shown == 0)
            {
                DesktopUiTheme.CreateText("EmptyMemMap", _view.MemoryMapListContent, _theme, "No memory blocks in this category yet.", 10.5f, DesktopUiTheme.TextMuted);
            }
        }

        private void BindMcpBridgeCallbacks()
        {
            if (_view == null) return;
            _view.McpCloseButton?.onClick.AddListener(() => SetActiveDrawer(ActiveDrawer.None));
            _view.McpApproveOnceButton?.onClick.AddListener(() => ResolvePendingUiConsent(McpConsentResolution.ApproveOnce));
            _view.McpAllowReadOnlyButton?.onClick.AddListener(() => ResolvePendingUiConsent(McpConsentResolution.AllowReadOnly));
            _view.McpDenyButton?.onClick.AddListener(() => ResolvePendingUiConsent(McpConsentResolution.Deny));

            _view.McpIcsPathInput?.onEndEdit.AddListener(_ => SaveMcpPathsFromInputs());
            _view.McpGitPathInput?.onEndEdit.AddListener(_ => SaveMcpPathsFromInputs());
            _view.McpNotesDirInput?.onEndEdit.AddListener(_ => SaveMcpPathsFromInputs());

            _view.McpIcsTestButton?.onClick.AddListener(() => RunMcpToolFromUiAsync(LocalIcsCalendarAdapter.ToolName).SafeFireAndForget(nameof(RunMcpToolFromUiAsync)));
            _view.McpGitTestButton?.onClick.AddListener(() => RunMcpToolFromUiAsync(LocalGitAndBuildLogAdapter.ToolName).SafeFireAndForget(nameof(RunMcpToolFromUiAsync)));
            _view.McpNotesTestButton?.onClick.AddListener(() => RunMcpToolFromUiAsync(LocalStudyNotesAdapter.ListSearchToolName).SafeFireAndForget(nameof(RunMcpToolFromUiAsync)));

            _view.McpDailyBriefingToggle?.onValueChanged.AddListener(val =>
            {
                if (_suppressUiEvents || _desktopSettings == null) return;
                _desktopSettings.dailyBriefingEnabled = val;
                SaveDesktopSettings();
                SyncMcpBridgeControls();
            });
            _view.McpMorningBriefingButton?.onClick.AddListener(() => TriggerBriefingFromUiAsync(DailyBriefingKind.Morning).SafeFireAndForget(nameof(TriggerBriefingFromUiAsync)));
            _view.McpEveningBriefingButton?.onClick.AddListener(() => TriggerBriefingFromUiAsync(DailyBriefingKind.Evening).SafeFireAndForget(nameof(TriggerBriefingFromUiAsync)));
        }

        private void SaveMcpPathsFromInputs()
        {
            if (_suppressUiEvents || _desktopSettings == null || _view == null) return;
            if (_view.McpIcsPathInput != null) _desktopSettings.mcpCalendarIcsPath = _view.McpIcsPathInput.text?.Trim() ?? string.Empty;
            if (_view.McpGitPathInput != null) _desktopSettings.mcpGitRepoPath = _view.McpGitPathInput.text?.Trim() ?? string.Empty;
            if (_view.McpNotesDirInput != null) _desktopSettings.mcpStudyNotesDir = _view.McpNotesDirInput.text?.Trim() ?? string.Empty;
            SaveDesktopSettings();
        }

        private async Task RunMcpToolFromUiAsync(string toolName)
        {
            if (_mcpBridgeService == null || _isShutdown) return;
            SaveMcpPathsFromInputs();
            try
            {
                CancellationToken ct = _shutdownCts?.Token ?? CancellationToken.None;
                McpToolExecutionResult res = await _mcpBridgeService.InvokeToolAsync(toolName, ct: ct);
                if (_isShutdown || _view == null) return;
                if (_view.McpStatusText != null)
                {
                    _view.McpStatusText.text = res.Summary;
                    _view.McpStatusText.color = res.Success ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentAmber;
                }
                SyncMcpBridgeControls();
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_isShutdown && _view?.McpStatusText != null)
                {
                    _view.McpStatusText.text = $"Tool error: {ex.Message}";
                    _view.McpStatusText.color = DesktopUiTheme.AccentDanger;
                }
            }
        }

        private async Task TriggerBriefingFromUiAsync(DailyBriefingKind kind)
        {
            if (_mcpBridgeService == null || _isShutdown) return;
            SaveMcpPathsFromInputs();
            try
            {
                CancellationToken ct = _shutdownCts?.Token ?? CancellationToken.None;
                string summary = await _mcpBridgeService.BuildDailyBriefingAsync(kind, forceManual: true, ct: ct);
                if (!_isShutdown && _view?.McpStatusText != null)
                {
                    _view.McpStatusText.text = summary;
                    _view.McpStatusText.color = DesktopUiTheme.AccentCyan;
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_isShutdown && _view?.McpStatusText != null)
                {
                    _view.McpStatusText.text = $"Briefing error: {ex.Message}";
                    _view.McpStatusText.color = DesktopUiTheme.AccentDanger;
                }
            }
        }

        private void ResolvePendingUiConsent(McpConsentResolution resolution)
        {
            if (_mcpBridgeService == null || string.IsNullOrEmpty(_activePendingConsentId)) return;
            _mcpBridgeService.ResolvePendingConsent(_activePendingConsentId, resolution);
            _activePendingConsentId = string.Empty;
            SyncMcpBridgeControls();
        }

        private void HandleMcpConsentRequested(McpConsentRequestedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            _activePendingConsentId = evt.Request?.RequestId ?? string.Empty;
            SyncMcpBridgeControls();
        }

        private void HandleMcpBridgeStateChanged(McpBridgeStateChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            if (_view.McpBridgeModalRoot != null && _view.McpBridgeModalRoot.activeSelf)
            {
                SyncMcpBridgeControls();
            }
        }

        private void BindLanSyncCallbacks()
        {
            if (_view == null) return;
            _view.LanSyncCloseButton?.onClick.AddListener(() => SetActiveDrawer(ActiveDrawer.None));
            _view.LanSyncStartRefreshButton?.onClick.AddListener(() =>
            {
                ResetPointerIdle();
                _lanQrSyncService?.StartPairingSession();
                SyncLanSyncModalControls();
            });
            _view.LanSyncStopButton?.onClick.AddListener(() =>
            {
                ResetPointerIdle();
                _lanQrSyncService?.StopPairingSession();
                SyncLanSyncModalControls();
            });
            _view.LanSyncCopyUriButton?.onClick.AddListener(() =>
            {
                ResetPointerIdle();
                string uri = _lanQrSyncService != null ? _lanQrSyncService.PairingUri : string.Empty;
                if (!string.IsNullOrEmpty(uri))
                {
                    GUIUtility.systemCopyBuffer = uri;
                    SetSettingsFeedback("Copied pairing URI to clipboard.", isError: false);
                }
            });
        }

        private int _lastAppliedLanSyncCount;

        private void HandleLanSyncStateChanged(LanSyncStateChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            if (evt.LastReport != null && evt.CompletedSyncCount > _lastAppliedLanSyncCount)
            {
                _lastAppliedLanSyncCount = evt.CompletedSyncCount;
                RefreshAllFromStorage();
                ApplyAllSettingsToServices();
            }
            if (_view.LanSyncModalRoot != null && _view.LanSyncModalRoot.activeSelf)
            {
                SyncLanSyncModalControls();
            }
        }

        private void UpdateLanSyncExpiryCountdown()
        {
            if (_view == null || _view.LanSyncModalRoot == null || !_view.LanSyncModalRoot.activeSelf || _view.LanSyncExpiryText == null)
            {
                return;
            }
            if (_lanQrSyncService == null || !_lanQrSyncService.IsListening)
            {
                _view.LanSyncExpiryText.text = "TTL: --:--";
                return;
            }
            long nowMs = _context?.Clock != null ? _context.Clock.UtcNowMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long remSec = Math.Max(0L, (_lanQrSyncService.ExpiresAtUtcMs - nowMs) / 1000L);
            _view.LanSyncExpiryText.text = $"TTL: {remSec / 60:00}:{remSec % 60:00}";
        }

        public void SyncLanSyncModalControls()
        {
            if (_view == null) return;
            bool listening = _lanQrSyncService != null && _lanQrSyncService.IsListening;
            if (_view.LanSyncStatusText != null)
            {
                _view.LanSyncStatusText.text = _lanQrSyncService != null
                    ? _lanQrSyncService.StatusText
                    : "LAN Sync service unavailable.";
                _view.LanSyncStatusText.color = listening ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentCyan;
            }
            if (_view.LanSyncStartRefreshLabel != null)
            {
                _view.LanSyncStartRefreshLabel.text = listening ? "Refresh QR" : "Start QR Session";
            }
            if (_view.LanSyncStopButton != null)
            {
                _view.LanSyncStopButton.interactable = listening;
            }
            if (_view.LanSyncQrRawImage != null)
            {
                Texture2D qrTex = _lanQrSyncService != null ? _lanQrSyncService.QrTexture : null;
                _view.LanSyncQrRawImage.texture = qrTex;
                _view.LanSyncQrRawImage.color = qrTex != null ? Color.white : new Color(0.92f, 0.94f, 0.98f, 1f);
            }
            if (_view.LanSyncUriInput != null)
            {
                _view.LanSyncUriInput.SetTextWithoutNotify(_lanQrSyncService != null ? _lanQrSyncService.PairingUri : string.Empty);
            }
            if (_view.LanSyncSummaryText != null)
            {
                LanSyncMergeReport r = _lanQrSyncService?.LastReport;
                string counts = r != null
                    ? r.ToSummaryString()
                    : "Synced: 0 memories, 0 chat msgs, 0 focus days";
                _view.LanSyncSummaryText.text = $"{counts}\nAES-256-CBC + HMAC-SHA256 • Private LAN Only";
            }
            UpdateLanSyncExpiryCountdown();
        }

        public void SyncMcpBridgeControls()
        {
            if (_view == null) return;
            bool prevSuppress = _suppressUiEvents;
            _suppressUiEvents = true;
            try
            {
                if (_desktopSettings != null)
                {
                    if (_view.McpIcsPathInput != null) _view.McpIcsPathInput.text = _desktopSettings.mcpCalendarIcsPath ?? string.Empty;
                    if (_view.McpGitPathInput != null) _view.McpGitPathInput.text = _desktopSettings.mcpGitRepoPath ?? string.Empty;
                    if (_view.McpNotesDirInput != null) _view.McpNotesDirInput.text = _desktopSettings.mcpStudyNotesDir ?? string.Empty;
                    if (_view.McpDailyBriefingToggle != null) _view.McpDailyBriefingToggle.isOn = _desktopSettings.dailyBriefingEnabled;
                }

                PendingMcpConsentRequest pending = _mcpBridgeService != null && _mcpBridgeService.PendingConsents.Count > 0
                    ? _mcpBridgeService.PendingConsents[0]
                    : null;
                _activePendingConsentId = pending != null ? pending.RequestId : string.Empty;
                if (_view.McpConsentCardRoot != null)
                {
                    _view.McpConsentCardRoot.SetActive(pending != null);
                }
                if (pending != null && _view.McpConsentSummaryText != null)
                {
                    _view.McpConsentSummaryText.text = $"Consent Required: {pending.ToolName} ({pending.Scope}) — {pending.ArgumentsSummary}";
                }

                if (_view.McpAuditListContent != null && _theme != null)
                {
                    ClearChildren(_view.McpAuditListContent);
                    IReadOnlyList<McpAuditEntryDto> entries = _mcpBridgeService != null
                        ? _mcpBridgeService.GetRecentAuditEntries(8)
                        : (_storage != null ? _storage.LoadMcpStore().auditLog : Array.Empty<McpAuditEntryDto>());
                    if (entries.Count == 0)
                    {
                        DesktopUiTheme.CreateText("EmptyAudit", _view.McpAuditListContent, _theme, "No MCP tool calls recorded yet.", 9.5f, DesktopUiTheme.TextMuted);
                    }
                    else
                    {
                        for (int i = 0; i < entries.Count; i++)
                        {
                            McpAuditEntryDto e = entries[i];
                            string line = $"[{e.decision}] {e.toolName}: {e.summary}";
                            DesktopUiTheme.CreateText($"Audit_{i}", _view.McpAuditListContent, _theme, line, 9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, wrap: true);
                        }
                    }
                }
            }
            finally
            {
                _suppressUiEvents = prevSuppress;
            }
        }

        // ---------------------------------------------------------------------
        // Hybrid Wardrobe & Saved External .vrm Closet (Phase 12)
        // ---------------------------------------------------------------------

        private readonly List<Texture2D> _wardrobeThumbnailTextures = new List<Texture2D>();

        private void DisposeWardrobeThumbnailTextures()
        {
            for (int i = 0; i < _wardrobeThumbnailTextures.Count; i++)
            {
                if (_wardrobeThumbnailTextures[i] != null)
                {
                    DestroyObjectSafe(_wardrobeThumbnailTextures[i]);
                }
            }
            _wardrobeThumbnailTextures.Clear();
        }

        private void HandleWardrobeChanged(WardrobeChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            if (_desktopSettings != null && _bridge?.WardrobeController != null)
            {
                _bridge.WardrobeController.WriteToSettings(_desktopSettings);
                SaveDesktopSettings();
            }
            UpdateWardrobeControls();
        }

        private void HandleStudioAvatarChanged(AvatarChangedEvent evt)
        {
            if (_isShutdown || _view == null) return;
            if (_desktopSettings != null && _avatarLoader is VrmRuntimeAvatarLoader slotLoader)
            {
                _desktopSettings.activeWardrobeSlotId = slotLoader.IsCustomAvatarActive
                    ? slotLoader.ActiveWardrobeSlotId
                    : string.Empty;
                SaveDesktopSettings();
            }
            UpdateWardrobeControls();
            if (_view.WardrobeModalRoot != null && _view.WardrobeModalRoot.activeSelf)
            {
                RebuildWardrobeSlotsList();
            }
        }

        private void OnWardrobeOutfitClicked(string outfitKey)
        {
            ResetPointerIdle();
            if (_avatarLoader != null && _avatarLoader.IsCustomAvatarActive)
            {
                if (_avatarLoader is VrmRuntimeAvatarLoader slotLoader)
                {
                    slotLoader.ReturnToBuiltInWardrobe();
                }
                else
                {
                    _avatarLoader.ResetToDefaultAvatar();
                }
            }

            if (_desktopSettings != null)
            {
                _desktopSettings.activeWardrobeSlotId = string.Empty;
            }

            MiyukiWardrobeController wardrobe = _bridge?.WardrobeController;
            if (wardrobe != null)
            {
                wardrobe.SetOutfit(outfitKey, playShimmerFx: true);
                wardrobe.WriteToSettings(_desktopSettings);
            }
            else if (_desktopSettings != null)
            {
                _desktopSettings.activeOutfitId = outfitKey;
            }
            SaveDesktopSettings();
            UpdateWardrobeControls();
            if (_view.WardrobeModalRoot != null && _view.WardrobeModalRoot.activeSelf)
            {
                RebuildWardrobeSlotsList();
            }
        }

        private void OnToggleWardrobeGlassesClicked()
        {
            ResetPointerIdle();
            MiyukiWardrobeController wardrobe = _bridge?.WardrobeController;
            bool next = wardrobe != null ? !wardrobe.GlassesEnabled : !(_desktopSettings != null && _desktopSettings.accessoryGlassesEnabled);
            if (wardrobe != null)
            {
                wardrobe.SetGlassesEnabled(next, playShimmerFx: false);
                wardrobe.WriteToSettings(_desktopSettings);
            }
            else if (_desktopSettings != null)
            {
                _desktopSettings.accessoryGlassesEnabled = next;
            }
            SaveDesktopSettings();
            UpdateWardrobeControls();
        }

        private void OnToggleWardrobeHeadphonesClicked()
        {
            ResetPointerIdle();
            MiyukiWardrobeController wardrobe = _bridge?.WardrobeController;
            bool next = wardrobe != null ? !wardrobe.HeadphonesEnabled : !(_desktopSettings != null && _desktopSettings.accessoryHeadphonesEnabled);
            if (wardrobe != null)
            {
                wardrobe.SetHeadphonesEnabled(next, playShimmerFx: false);
                wardrobe.WriteToSettings(_desktopSettings);
            }
            else if (_desktopSettings != null)
            {
                _desktopSettings.accessoryHeadphonesEnabled = next;
            }
            SaveDesktopSettings();
            UpdateWardrobeControls();
        }

        private void OnToggleSmartAutoAttireClicked()
        {
            ResetPointerIdle();
            MiyukiWardrobeController wardrobe = _bridge?.WardrobeController;
            bool next = wardrobe != null ? !wardrobe.SmartAutoAttireEnabled : !(_desktopSettings != null && _desktopSettings.smartAutoAttireEnabled);
            if (wardrobe != null)
            {
                wardrobe.SetSmartAutoAttireEnabled(next, evaluateNow: true);
                wardrobe.WriteToSettings(_desktopSettings);
            }
            else if (_desktopSettings != null)
            {
                _desktopSettings.smartAutoAttireEnabled = next;
            }
            SaveDesktopSettings();
            UpdateWardrobeControls();
        }

        private async Task OnImportWardrobeSlotClickedAsync()
        {
            ResetPointerIdle();
            if (_isShutdown || _windowAdapter == null) return;
            if (!(_avatarLoader is VrmRuntimeAvatarLoader slotLoader))
            {
                if (_view?.WardrobeStatusText != null)
                {
                    _view.WardrobeStatusText.text = "External .vrm slot storage unavailable.";
                }
                return;
            }

            string path = _windowAdapter.OpenFileDialog(
                "Import External .vrm Outfit",
                "VRM Models (*.vrm)|*.vrm|All Files (*.*)|*.*",
                "vrm");
            if (string.IsNullOrWhiteSpace(path)) return;

            if (_view?.WardrobeStatusText != null)
            {
                _view.WardrobeStatusText.text = "Importing .vrm outfit slot...";
            }

            bool statusSet = false;
            try
            {
                CancellationToken ct = _shutdownCts?.Token ?? CancellationToken.None;
                AvatarLoadResult result = await slotLoader.ImportWardrobeSlotAsync(path, displayName: null, activateImmediately: true, cancellationToken: ct);
                if (_isShutdown || _view == null) return;
                if (result.Success)
                {
                    if (_desktopSettings != null)
                    {
                        _desktopSettings.activeWardrobeSlotId = slotLoader.ActiveWardrobeSlotId;
                        SaveDesktopSettings();
                    }
                    _bridge?.WardrobeController?.TriggerFrostShimmerFx();
                    if (_view.WardrobeStatusText != null)
                    {
                        string fileLabel = System.IO.Path.GetFileNameWithoutExtension(path);
                        _view.WardrobeStatusText.text = $"Equipped external .vrm: {fileLabel}";
                        statusSet = true;
                    }
                }
                else if (_view.WardrobeStatusText != null)
                {
                    _view.WardrobeStatusText.text = $"Import failed: {result.ErrorMessage}";
                    statusSet = true;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (!_isShutdown && _view?.WardrobeStatusText != null)
                {
                    _view.WardrobeStatusText.text = $"Import failed: {ex.Message}";
                    statusSet = true;
                }
            }

            if (_isShutdown || _view == null) return;
            UpdateWardrobeControls(preserveStatusText: statusSet);
            if (_view.WardrobeModalRoot != null && _view.WardrobeModalRoot.activeSelf)
            {
                RebuildWardrobeSlotsList();
            }
        }

        private void OnReturnBuiltInWardrobeClicked()
        {
            ResetPointerIdle();
            if (_avatarLoader is VrmRuntimeAvatarLoader slotLoader)
            {
                slotLoader.ReturnToBuiltInWardrobe();
            }
            else
            {
                _avatarLoader?.ResetToDefaultAvatar();
            }

            if (_desktopSettings != null)
            {
                _desktopSettings.activeWardrobeSlotId = string.Empty;
                SaveDesktopSettings();
            }

            _bridge?.WardrobeController?.ApplyWardrobeVisibilityImmediate();
            _bridge?.WardrobeController?.TriggerFrostShimmerFx();
            UpdateWardrobeControls();
            if (_view.WardrobeModalRoot != null && _view.WardrobeModalRoot.activeSelf)
            {
                RebuildWardrobeSlotsList();
            }
        }

        private void UpdateWardrobeControls(bool preserveStatusText = false)
        {
            if (_view == null) return;

            MiyukiWardrobeController wardrobe = _bridge?.WardrobeController;
            MiyukiOutfitId outfit = wardrobe != null
                ? wardrobe.CurrentOutfit
                : MiyukiWardrobeController.ParseOutfitId(_desktopSettings?.activeOutfitId);
            string activeKey = MiyukiWardrobeController.ToOutfitKey(outfit);
            bool customActive = _avatarLoader != null && _avatarLoader.IsCustomAvatarActive;

            foreach (var kvp in _view.WardrobeOutfitButtons)
            {
                bool selected = !customActive && string.Equals(kvp.Key, activeKey, StringComparison.OrdinalIgnoreCase);
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null) img.color = selected ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;
                TextMeshProUGUI lbl = kvp.Value != null ? kvp.Value.GetComponentInChildren<TextMeshProUGUI>(true) : null;
                if (lbl != null) lbl.color = selected ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary;
            }

            bool glassesOn = wardrobe != null ? wardrobe.GlassesEnabled : (_desktopSettings != null && _desktopSettings.accessoryGlassesEnabled);
            bool phonesOn = wardrobe != null ? wardrobe.HeadphonesEnabled : (_desktopSettings != null && _desktopSettings.accessoryHeadphonesEnabled);
            bool autoOn = wardrobe != null ? wardrobe.SmartAutoAttireEnabled : (_desktopSettings != null && _desktopSettings.smartAutoAttireEnabled);

            if (_view.WardrobeGlassesLabel != null)
            {
                _view.WardrobeGlassesLabel.text = glassesOn ? "Study Glasses: On" : "Study Glasses: Off";
                _view.WardrobeGlassesLabel.color = glassesOn ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary;
            }
            Image glassesImg = _view.WardrobeGlassesButton != null ? _view.WardrobeGlassesButton.GetComponent<Image>() : null;
            if (glassesImg != null) glassesImg.color = glassesOn ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;

            if (_view.WardrobeHeadphonesLabel != null)
            {
                _view.WardrobeHeadphonesLabel.text = phonesOn ? "Headphones: On" : "Headphones: Off";
                _view.WardrobeHeadphonesLabel.color = phonesOn ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextPrimary;
            }
            Image phonesImg = _view.WardrobeHeadphonesButton != null ? _view.WardrobeHeadphonesButton.GetComponent<Image>() : null;
            if (phonesImg != null) phonesImg.color = phonesOn ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;

            if (_view.WardrobeAutoAttireLabel != null)
            {
                _view.WardrobeAutoAttireLabel.text = autoOn ? "Smart Auto-Attire: On" : "Smart Auto-Attire: Off";
                _view.WardrobeAutoAttireLabel.color = autoOn ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentCyan;
            }
            Image autoImg = _view.WardrobeAutoAttireButton != null ? _view.WardrobeAutoAttireButton.GetComponent<Image>() : null;
            if (autoImg != null) autoImg.color = autoOn ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;

            if (!preserveStatusText && _view.WardrobeStatusText != null)
            {
                if (customActive)
                {
                    string activeLabel = System.IO.Path.GetFileName(_avatarLoader.ActiveModelPath);
                    _view.WardrobeStatusText.text = $"Active: External .vrm ({activeLabel})";
                }
                else
                {
                    _view.WardrobeStatusText.text = $"Active: {MiyukiWardrobeController.ToOutfitDisplayName(outfit)} (Built-in)";
                }
            }
        }

        private void RebuildWardrobeSlotsList()
        {
            if (_view == null || _view.WardrobeSlotsContent == null) return;
            DisposeWardrobeThumbnailTextures();
            ClearChildren(_view.WardrobeSlotsContent);

            VrmRuntimeAvatarLoader slotLoader = _avatarLoader as VrmRuntimeAvatarLoader;
            if (slotLoader == null || slotLoader.WardrobeSlots.Count == 0)
            {
                TextMeshProUGUI emptyTxt = DesktopUiTheme.CreateText(
                    "EmptyWardrobeSlots",
                    _view.WardrobeSlotsContent,
                    _theme,
                    "No external .vrm slots saved yet. Click '+ Import .vrm' above.",
                    10f,
                    DesktopUiTheme.TextMuted,
                    TextAlignmentOptions.MidlineLeft);
                emptyTxt.gameObject.AddComponent<LayoutElement>().preferredHeight = 28f;
                return;
            }

            IReadOnlyList<WardrobeSlotEntry> slots = slotLoader.WardrobeSlots;
            for (int i = 0; i < slots.Count; i++)
            {
                WardrobeSlotEntry slot = slots[i];
                string capturedSlotId = slot.slotId;
                bool isActive = slotLoader.IsCustomAvatarActive &&
                                string.Equals(slotLoader.ActiveWardrobeSlotId, capturedSlotId, StringComparison.OrdinalIgnoreCase);

                RectTransform row = DesktopUiTheme.CreateRow($"WardrobeSlot_{i}", _view.WardrobeSlotsContent, 6f, 40f);
                Image rowBg = row.gameObject.AddComponent<Image>();
                rowBg.color = isActive ? DesktopUiTheme.ButtonActiveBg : new Color(0.08f, 0.11f, 0.20f, 0.72f);

                var rowLe = row.gameObject.AddComponent<LayoutElement>();
                rowLe.preferredHeight = 40f;
                rowLe.minHeight = 40f;

                var thumbGo = new GameObject("Thumb", typeof(RectTransform), typeof(RawImage));
                thumbGo.transform.SetParent(row, false);
                var thumbLe = thumbGo.AddComponent<LayoutElement>();
                thumbLe.preferredWidth = 34f;
                thumbLe.preferredHeight = 34f;
                RawImage thumbImg = thumbGo.GetComponent<RawImage>();
                Texture2D thumbTex = slotLoader.LoadSlotThumbnailTexture(slot);
                if (thumbTex != null)
                {
                    _wardrobeThumbnailTextures.Add(thumbTex);
                    thumbImg.texture = thumbTex;
                    thumbImg.color = Color.white;
                }
                else
                {
                    thumbImg.color = DesktopUiTheme.AccentCyanSoft;
                }

                TMP_InputField nameInput = DesktopUiTheme.CreateInputField($"SlotName_{i}", row, _theme, "Slot name", 10f, false, 26f);
                nameInput.text = slot.displayName;
                nameInput.onEndEdit.AddListener(newName =>
                {
                    string trimmed = newName != null ? newName.Trim() : string.Empty;
                    if (!string.IsNullOrWhiteSpace(trimmed))
                    {
                        if (!string.Equals(trimmed, slot.displayName, StringComparison.Ordinal))
                        {
                            slotLoader.RenameWardrobeSlot(capturedSlotId, trimmed);
                        }
                        if (!string.Equals(nameInput.text, trimmed, StringComparison.Ordinal))
                        {
                            nameInput.SetTextWithoutNotify(trimmed);
                        }
                    }
                    else
                    {
                        nameInput.SetTextWithoutNotify(slot.displayName);
                    }
                });

                Button equipBtn = DesktopUiTheme.CreateButton(
                    $"EquipSlot_{i}",
                    row,
                    _theme,
                    isActive ? "Active" : "Equip",
                    isActive ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                    isActive ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentCyan,
                    10f,
                    50f,
                    26f,
                    false,
                    out _);
                equipBtn.onClick.AddListener(() => OnEquipWardrobeSlotClickedAsync(slotLoader, capturedSlotId).SafeFireAndForget(nameof(OnEquipWardrobeSlotClickedAsync)));

                Button delBtn = DesktopUiTheme.CreateButton(
                    $"DelSlot_{i}",
                    row,
                    _theme,
                    "x",
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.AccentRose,
                    10f,
                    24f,
                    26f,
                    true,
                    out _);
                delBtn.onClick.AddListener(() =>
                {
                    ResetPointerIdle();
                    slotLoader.DeleteWardrobeSlot(capturedSlotId);
                    if (_desktopSettings != null &&
                        string.Equals(_desktopSettings.activeWardrobeSlotId, capturedSlotId, StringComparison.OrdinalIgnoreCase))
                    {
                        _desktopSettings.activeWardrobeSlotId = string.Empty;
                        SaveDesktopSettings();
                    }
                    UpdateWardrobeControls();
                    RebuildWardrobeSlotsList();
                });
            }
        }

        private void OnToggleDanceModeClicked()
        {
            if (_bridge?.DanceController == null) return;
            if (_bridge.DanceController.IsDanceActive)
            {
                _bridge.DanceController.ExitDanceMode();
            }
            else
            {
                _bridge.DanceController.RefreshExternalDances();
                _bridge.DanceController.EnterDanceMode();
                if (_activeDrawer == ActiveDrawer.Wardrobe)
                {
                    SetActiveDrawer(ActiveDrawer.None);
                }
            }
            UpdateDanceUiControls();
            UpdateWardrobeControls();
        }

        private void OnToggleDanceStageClicked()
        {
            if (_bridge?.DanceController == null) return;
            _bridge.DanceController.ToggleStageMode();
            if (_danceStudioSequence != null)
            {
                _danceStudioSequence.stageMode = _bridge.DanceController.ActiveStageMode == DanceStageMode.CrystalHoloStage
                    ? "CrystalHoloStage"
                    : "CozyRoomOpenFloor";
            }
            UpdateDanceUiControls();
            UpdateWardrobeControls();
        }

        private async Task OnEquipWardrobeSlotClickedAsync(VrmRuntimeAvatarLoader slotLoader, string slotId)
        {
            ResetPointerIdle();
            if (_isShutdown || slotLoader == null || string.IsNullOrWhiteSpace(slotId)) return;

            bool statusSet = false;
            try
            {
                CancellationToken ct = _shutdownCts?.Token ?? CancellationToken.None;
                AvatarLoadResult result = await slotLoader.ActivateWardrobeSlotAsync(slotId, ct);
                if (_isShutdown || _view == null) return;
                if (result.Success)
                {
                    if (_desktopSettings != null)
                    {
                        _desktopSettings.activeWardrobeSlotId = slotId;
                        SaveDesktopSettings();
                    }
                    _bridge?.WardrobeController?.TriggerFrostShimmerFx();
                    if (_view.WardrobeStatusText != null)
                    {
                        string activeLabel = System.IO.Path.GetFileName(result.ActivePath);
                        _view.WardrobeStatusText.text = $"Equipped external .vrm: {activeLabel}";
                        statusSet = true;
                    }
                }
                else if (_view.WardrobeStatusText != null)
                {
                    _view.WardrobeStatusText.text = $"Load failed: {result.ErrorMessage}";
                    statusSet = true;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (!_isShutdown && _view?.WardrobeStatusText != null)
                {
                    _view.WardrobeStatusText.text = $"Load failed: {ex.Message}";
                    statusSet = true;
                }
            }

            if (_isShutdown || _view == null) return;
            UpdateWardrobeControls(preserveStatusText: statusSet);
            RebuildWardrobeSlotsList();
        }

        private async Task OnImportExternalDanceClickedAsync()
        {
            ResetPointerIdle();
            if (_isShutdown || _windowAdapter == null || _bridge?.DanceController == null) return;
            string path = _windowAdapter.OpenFileDialog(
                "Load Dance Motion (.vrma / .vmd)",
                "Dance Motions (*.vrma;*.vmd)|*.vrma;*.vmd|VRM Animation (*.vrma)|*.vrma|MMD Motion (*.vmd)|*.vmd|All Files (*.*)|*.*",
                "vrma");
            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                CancellationToken ct = _shutdownCts?.Token ?? CancellationToken.None;
                bool ok = await _bridge.DanceController.LoadExternalDanceFileAsync(path, enterDanceIfInactive: true, externalToken: ct);
                if (_isShutdown || _view == null) return;
                if (ok)
                {
                    string fileLabel = System.IO.Path.GetFileName(path);
                    if (_view.DanceStudioStatusText != null)
                    {
                        _view.DanceStudioStatusText.text = $"Loaded dance: {fileLabel}";
                    }
                    UpdateDanceUiControls();
                    UpdateWardrobeControls();
                }
                else
                {
                    string fileLabel = System.IO.Path.GetFileName(path);
                    Debug.LogWarning($"[DesktopCompanionUi] Failed to import dance file '{path}'.");
                    if (_view.DanceStudioStatusText != null)
                    {
                        _view.DanceStudioStatusText.text = $"Failed to load dance: {fileLabel}";
                    }
                    ShowSpeechBubble($"I couldn't load '{fileLabel}' as a dance motion.", "sad", "Think", autoHide: true);
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_isShutdown)
                {
                    Debug.LogWarning($"[DesktopCompanionUi] External dance import failed for '{path}': {ex.Message}");
                    if (_view != null)
                    {
                        if (_view.DanceStudioStatusText != null)
                        {
                            _view.DanceStudioStatusText.text = $"Dance import error: {ex.Message}";
                        }
                        ShowSpeechBubble($"Dance import failed: {ex.Message}", "sad", "Think", autoHide: true);
                    }
                }
            }
        }

        public void UpdateDanceUiControls()
        {
            if (_view == null) return;
            var dc = _bridge?.DanceController;
            bool danceActive = dc != null && dc.IsDanceActive;
            bool isStudio = _windowController == null || _windowController.CurrentMode == DesktopWindowMode.Studio;

            if (_view.StudioDanceBarRoot != null)
            {
                _view.StudioDanceBarRoot.SetActive(danceActive && isStudio);
            }

            Image dockDanceImg = _view.DockDanceButton != null ? _view.DockDanceButton.GetComponent<Image>() : null;
            if (dockDanceImg != null)
            {
                dockDanceImg.color = danceActive ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            }

            if (_view.DanceRoutineButtons != null)
            {
                string activeId = dc != null ? dc.ActiveRoutineId : string.Empty;
                foreach (var kvp in _view.DanceRoutineButtons)
                {
                    Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                    if (img != null)
                    {
                        bool sel = string.Equals(kvp.Key, activeId, StringComparison.OrdinalIgnoreCase);
                        img.color = sel ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                    }
                }
            }

            DanceStageMode stage = dc != null ? dc.ActiveStageMode : DanceStageMode.CozyRoomOpenFloor;
            bool isHolo = stage == DanceStageMode.CrystalHoloStage;
            if (_view.DanceStageLabel != null)
            {
                _view.DanceStageLabel.text = isHolo ? "Stage: Holo" : "Stage: Open";
            }
            if (_view.PlaylistDanceStageLabel != null)
            {
                _view.PlaylistDanceStageLabel.text = isHolo ? "Stage: Holo" : "Stage: Open";
            }
            if (_view.PlaylistDanceLabel != null)
            {
                _view.PlaylistDanceLabel.text = danceActive ? "Stop Dance" : "Dance Mode";
            }

            bool mvOn = _bridge?.CameraDirector == null || _bridge.CameraDirector.DynamicMvCameraEnabled;
            if (_view.DanceMvCamLabel != null)
            {
                _view.DanceMvCamLabel.text = mvOn ? "MV Cam: On" : "MV Cam: Off";
            }
            Image mvImg = _view.DanceMvCamButton != null ? _view.DanceMvCamButton.GetComponent<Image>() : null;
            if (mvImg != null)
            {
                mvImg.color = mvOn ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            }

            UpdateStudioPillDockHighlights();
        }

        private ChoreographySequenceDto _danceStudioSequence;
        private string _selectedBrushMoveId = "IdolWave";
        private bool _isGeneratingDance;
        private bool _isImportingMixamoFbx;

        private ChoreographySequenceDto EnsureDanceStudioSequence()
        {
            if (_danceStudioSequence == null)
            {
                if (_bridge?.DanceController?.ActiveChoreography != null)
                {
                    _danceStudioSequence = ChoreographySequenceSerializer.Sanitize(_bridge.DanceController.ActiveChoreography);
                }
                else
                {
                    _danceStudioSequence = BuildDefaultDanceStudioSequence();
                }
            }

            _danceStudioSequence = ChoreographySequenceSerializer.Sanitize(_danceStudioSequence);
            return _danceStudioSequence;
        }

        private static ChoreographySequenceDto BuildDefaultDanceStudioSequence()
        {
            string[] pattern =
            {
                "IdolWave", "PopBounce", "StarSpin", "CrystalPose",
                "IdolWave", "StepTouch", "ArmGroove", "CrystalPose",
                "MellowSway", "GentleTurn", "PopBounce", "StarSpin",
                "IdolWave", "ArmGroove", "CrystalPose", "HeartFinale"
            };
            var slots = new List<ChoreographyBeatSlot>(16);
            for (int i = 0; i < 16; i++)
            {
                ChoreographyMoveDefinition def = ChoreographyMoveCatalog.GetByIdOrDefault(pattern[i]);
                slots.Add(new ChoreographyBeatSlot
                {
                    beatIndex = i,
                    moveId = def.Id,
                    expression = def.DefaultExpression,
                    cameraCue = (i == 15) ? "Close" : "Auto",
                    energyScale = def.DefaultEnergyScale
                });
            }

            return new ChoreographySequenceDto
            {
                schemaVersion = 1,
                id = "studio_default_16",
                title = "Studio 16-Beat Groove",
                bpm = 120f,
                totalBeats = 16,
                stageMode = "CozyRoomOpenFloor",
                promptSummary = "Studio beat-grid choreography",
                slots = slots
            };
        }

        private void BindDanceStudioCallbacks()
        {
            if (_view == null) return;
            EnsureDanceStudioSequence();

            _view.DanceStudioCloseButton?.onClick.AddListener(() => SetActiveDrawer(ActiveDrawer.None));
            _view.DanceStudioBpmDownButton?.onClick.AddListener(() => AdjustDanceStudioBpm(-5f));
            _view.DanceStudioBpmUpButton?.onClick.AddListener(() => AdjustDanceStudioBpm(5f));
            _view.DanceStudioGenerateButton?.onClick.AddListener(() => OnGenerateDanceFromPromptClickedAsync().SafeFireAndForget(nameof(OnGenerateDanceFromPromptClickedAsync)));
            _view.DanceStudioPromptInput?.onSubmit.AddListener(_ => OnGenerateDanceFromPromptClickedAsync().SafeFireAndForget(nameof(OnGenerateDanceFromPromptClickedAsync)));
            _view.DanceStudioPlayButton?.onClick.AddListener(OnPlayDanceStudioGridClicked);
            _view.DanceStudioSaveButton?.onClick.AddListener(OnSaveDanceStudioChoreoClicked);
            _view.DanceStudioMixamoImportButton?.onClick.AddListener(() => OnImportMixamoFbxClickedAsync().SafeFireAndForget(nameof(OnImportMixamoFbxClickedAsync)));
            _view.DanceStudioExitDanceButton?.onClick.AddListener(() =>
            {
                ResetPointerIdle();
                _bridge?.DanceController?.ExitDanceMode();
                SetActiveDrawer(ActiveDrawer.None);
                UpdateDanceUiControls();
                UpdateWardrobeControls();
            });

            foreach (var kvp in _view.DanceStudioBrushButtons)
            {
                string moveId = kvp.Key;
                kvp.Value.onClick.AddListener(() =>
                {
                    ResetPointerIdle();
                    _selectedBrushMoveId = ChoreographyMoveCatalog.GetByIdOrDefault(moveId).Id;
                    ChoreographyMoveDefinition def = ChoreographyMoveCatalog.GetByIdOrDefault(_selectedBrushMoveId);
                    if (_view.DanceStudioStatusText != null)
                    {
                        _view.DanceStudioStatusText.text = $"Brush: {def.DisplayName} — tap any beat cell to paint.";
                    }
                    SyncDanceStudioControls();
                });
            }

            for (int i = 0; i < _view.DanceStudioBeatButtons.Count; i++)
            {
                int beatIdx = i;
                _view.DanceStudioBeatButtons[i].onClick.AddListener(() => OnDanceStudioBeatCellClicked(beatIdx));
            }
        }

        private void AdjustDanceStudioBpm(float delta)
        {
            ResetPointerIdle();
            ChoreographySequenceDto seq = EnsureDanceStudioSequence();
            seq.bpm = TextToDanceService.ClampBpm(seq.bpm + delta);
            if (_bridge?.DanceController != null &&
                _bridge.DanceController.IsDanceActive &&
                _bridge.DanceController.ActiveKind == DanceRoutineKind.CustomChoreography)
            {
                _bridge.DanceController.PlayCustomChoreography(seq, autoPlayMusic: true);
            }
            SyncDanceStudioControls();
        }

        private void OnDanceStudioBeatCellClicked(int beatIdx)
        {
            ResetPointerIdle();
            ChoreographySequenceDto seq = EnsureDanceStudioSequence();
            if (beatIdx < 0 || beatIdx >= seq.slots.Count) return;

            ChoreographyMoveDefinition brush = ChoreographyMoveCatalog.GetByIdOrDefault(_selectedBrushMoveId);
            seq.slots[beatIdx].moveId = brush.Id;
            seq.slots[beatIdx].expression = brush.DefaultExpression;
            seq.slots[beatIdx].energyScale = brush.DefaultEnergyScale;

            if (_view.DanceStudioStatusText != null)
            {
                _view.DanceStudioStatusText.text = $"Beat {beatIdx + 1} -> {brush.DisplayName}";
            }

            if (_bridge?.DanceController != null &&
                _bridge.DanceController.IsDanceActive &&
                _bridge.DanceController.ActiveKind == DanceRoutineKind.CustomChoreography)
            {
                _bridge.DanceController.PlayCustomChoreography(seq, autoPlayMusic: false);
            }
            SyncDanceStudioControls();
        }

        private async Task OnGenerateDanceFromPromptClickedAsync()
        {
            ResetPointerIdle();
            if (_isShutdown || _isGeneratingDance || _view == null) return;
            _isGeneratingDance = true;

            ChoreographySequenceDto current = EnsureDanceStudioSequence();
            string prompt = _view.DanceStudioPromptInput != null ? _view.DanceStudioPromptInput.text : string.Empty;
            if (_view.DanceStudioStatusText != null)
            {
                _view.DanceStudioStatusText.text = "Generating 16-beat choreography...";
            }

            try
            {
                ChoreographySequenceDto generated;
                string sourceNote;
                CancellationToken ct = _shutdownCts?.Token ?? CancellationToken.None;
                if (_textToDanceService != null)
                {
                    generated = await _textToDanceService.GenerateFromPromptAsync(prompt, current.bpm, 16, ct);
                    sourceNote = _textToDanceService.LastGenerationUsedLlm ? "LLM" : "Preset AI";
                }
                else
                {
                    var fallbackSvc = new TextToDanceService();
                    generated = fallbackSvc.BuildDeterministicChoreographyFromPrompt(prompt, current.bpm, 16);
                    sourceNote = "Preset AI";
                }

                if (_isShutdown || _view == null) return;
                _danceStudioSequence = generated;
                _bridge?.DanceController?.PlayCustomChoreography(_danceStudioSequence, autoPlayMusic: true);
                if (_view.DanceStudioStatusText != null)
                {
                    _view.DanceStudioStatusText.text = $"Playing ({sourceNote}): {_danceStudioSequence.title} @ {Mathf.RoundToInt(_danceStudioSequence.bpm)} BPM";
                }
                UpdateDanceUiControls();
                SyncDanceStudioControls();
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (_isShutdown || _view == null) return;
                if (_view.DanceStudioStatusText != null)
                {
                    _view.DanceStudioStatusText.text = $"Generate failed: {ex.Message}";
                }
            }
            finally
            {
                _isGeneratingDance = false;
            }
        }

        private void OnPlayDanceStudioGridClicked()
        {
            ResetPointerIdle();
            ChoreographySequenceDto seq = EnsureDanceStudioSequence();
            _bridge?.DanceController?.PlayCustomChoreography(seq, autoPlayMusic: true);
            if (_view?.DanceStudioStatusText != null)
            {
                _view.DanceStudioStatusText.text = $"Playing: {seq.title} ({Mathf.RoundToInt(seq.bpm)} BPM)";
            }
            UpdateDanceUiControls();
            SyncDanceStudioControls();
        }

        private void OnSaveDanceStudioChoreoClicked()
        {
            ResetPointerIdle();
            ChoreographySequenceDto seq = EnsureDanceStudioSequence();
            string path = _textToDanceService != null
                ? _textToDanceService.SaveChoreography(seq)
                : new TextToDanceService().SaveChoreography(seq);
            _bridge?.DanceController?.RefreshExternalDances();
            if (_view?.DanceStudioStatusText != null)
            {
                _view.DanceStudioStatusText.text = $"Saved {System.IO.Path.GetFileName(path)}";
            }
        }

        private async Task OnImportMixamoFbxClickedAsync()
        {
            ResetPointerIdle();
            if (_isShutdown || _isImportingMixamoFbx || _windowAdapter == null) return;

            string fbxPath = _windowAdapter.OpenFileDialog(
                "Import Mixamo Motion (.fbx)",
                "Mixamo FBX (*.fbx)|*.fbx|All Files (*.*)|*.*",
                "fbx");
            if (string.IsNullOrWhiteSpace(fbxPath)) return;

            _isImportingMixamoFbx = true;
            if (_view?.DanceStudioStatusText != null)
            {
                _view.DanceStudioStatusText.text = $"Converting {System.IO.Path.GetFileName(fbxPath)} via Blender 5.3...";
            }

            try
            {
                MixamoFbxImportService svc = _mixamoFbxImportService ?? new MixamoFbxImportService(_bridge?.DanceController);
                CancellationToken ct = _shutdownCts?.Token ?? CancellationToken.None;
                MixamoFbxImportResult result = await svc.ImportMixamoFbxAsync(fbxPath, ct);
                if (_isShutdown || _view == null) return;

                if (result.Success)
                {
                    if (_view.DanceStudioStatusText != null)
                    {
                        _view.DanceStudioStatusText.text = $"Loaded Mixamo: {System.IO.Path.GetFileName(result.OutputVrmaPath)}";
                    }
                    UpdateDanceUiControls();
                    UpdateWardrobeControls();
                }
                else if (_view.DanceStudioStatusText != null)
                {
                    _view.DanceStudioStatusText.text = result.ErrorMessage;
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (_isShutdown || _view == null) return;
                if (_view.DanceStudioStatusText != null)
                {
                    _view.DanceStudioStatusText.text = $"Mixamo import error: {ex.Message}";
                }
            }
            finally
            {
                _isImportingMixamoFbx = false;
            }
        }

        private void HandleDanceRoutineChanged(string _)
        {
            if (_isShutdown || _view == null) return;
            var dc = _bridge?.DanceController;
            if (dc != null &&
                dc.ActiveKind == DanceRoutineKind.CustomChoreography &&
                dc.ActiveChoreography != null)
            {
                _danceStudioSequence = dc.ActiveChoreography.Clone();
            }
            UpdateDanceUiControls();
            if (_view.DanceStudioModalRoot != null && _view.DanceStudioModalRoot.activeSelf)
            {
                SyncDanceStudioControls();
            }
        }

        private void HandleChoreographyBeatChanged(int beatIndex)
        {
            if (_isShutdown || _view == null) return;
            if (_view.DanceStudioModalRoot != null && _view.DanceStudioModalRoot.activeSelf)
            {
                SyncDanceStudioControls();
            }
        }

        private void SyncDanceStudioControls()
        {
            if (_view == null) return;
            ChoreographySequenceDto seq = EnsureDanceStudioSequence();

            if (_view.DanceStudioBpmLabel != null)
            {
                _view.DanceStudioBpmLabel.text = $"{Mathf.RoundToInt(seq.bpm)} BPM";
            }

            foreach (var kvp in _view.DanceStudioBrushButtons)
            {
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null)
                {
                    bool selected = string.Equals(kvp.Key, _selectedBrushMoveId, StringComparison.OrdinalIgnoreCase);
                    img.color = selected ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                }
            }

            var dc = _bridge?.DanceController;
            bool playingCustom = dc != null && dc.IsDanceActive && dc.ActiveKind == DanceRoutineKind.CustomChoreography;
            int activeBeat = playingCustom ? dc.ActiveChoreographyBeatIndex : -1;

            int cellCount = Math.Min(_view.DanceStudioBeatButtons.Count, _view.DanceStudioBeatLabels.Count);
            for (int i = 0; i < cellCount; i++)
            {
                ChoreographyBeatSlot slot = i < seq.slots.Count ? seq.slots[i] : null;
                ChoreographyMoveDefinition def = ChoreographyMoveCatalog.GetByIdOrDefault(slot != null ? slot.moveId : "IdolWave");
                bool isPlayhead = playingCustom && i == activeBeat;

                TextMeshProUGUI label = _view.DanceStudioBeatLabels[i];
                if (label != null)
                {
                    label.text = isPlayhead
                        ? $"> {i + 1} <\n{def.ShortLabel}"
                        : $"{i + 1}\n{def.ShortLabel}";
                    label.color = isPlayhead
                        ? DesktopUiTheme.AccentCyan
                        : (ColorUtility.TryParseHtmlString(def.ColorHex, out Color tint) ? tint : DesktopUiTheme.TextPrimary);
                }

                Image cellBg = _view.DanceStudioBeatButtons[i] != null ? _view.DanceStudioBeatButtons[i].GetComponent<Image>() : null;
                if (cellBg != null)
                {
                    if (isPlayhead)
                    {
                        cellBg.color = DesktopUiTheme.ButtonActiveBg;
                    }
                    else if (ColorUtility.TryParseHtmlString(def.ColorHex, out Color catTint))
                    {
                        cellBg.color = Color.Lerp(DesktopUiTheme.ButtonBg, catTint, 0.14f);
                    }
                    else
                    {
                        cellBg.color = DesktopUiTheme.ButtonBg;
                    }
                }
            }
        }

        // ---------------------------------------------------------------------
        // Release 2.4-E Import Calibration Wizard & Room Realism Controls
        // ---------------------------------------------------------------------

        private void BindImportCalibrationCallbacks()
        {
            if (_view == null) return;

            _view.EnvRoomRealismSlider?.onValueChanged.AddListener(v =>
            {
                if (_view.EnvRoomRealismValueText != null) _view.EnvRoomRealismValueText.text = v.ToString("0.00");
                if (_suppressUiEvents) return;
                float clamped = Mathf.Clamp01(v);
                if (_companionSettings != null)
                {
                    _companionSettings.roomRealismBlend = clamped;
                    SaveCompanionSettings();
                }
                _bridge?.SetRoomRealismBlend(clamped);
            });

            _view.ImportCalibCloseButton?.onClick.AddListener(() => SetActiveDrawer(ActiveDrawer.None));
            _view.ImportCalibSeatSlider?.onValueChanged.AddListener(_ => OnImportCalibrationSliderChanged());
            _view.ImportCalibEyeSlider?.onValueChanged.AddListener(_ => OnImportCalibrationSliderChanged());
            _view.ImportCalibGripSlider?.onValueChanged.AddListener(_ => OnImportCalibrationSliderChanged());
            _view.ImportCalibRenderStyleButton?.onClick.AddListener(() =>
            {
                OnCycleAvatarRenderStyleClicked();
                SyncImportCalibrationControls();
            });
            _view.ImportCalibVoicePresetButton?.onClick.AddListener(OnCalibrationCycleVoicePresetClicked);
            _view.ImportCalibVoiceTestButton?.onClick.AddListener(OnCalibrationVoiceTestClicked);
            _view.ImportCalibAutoDetectButton?.onClick.AddListener(OnCalibrationAutoDetectClicked);
            _view.ImportCalibResetButton?.onClick.AddListener(OnCalibrationResetClicked);
            _view.ImportCalibSaveCloseButton?.onClick.AddListener(OnCalibrationSaveAndCloseClicked);
        }

        private void OnImportCalibrationSliderChanged()
        {
            if (_view == null) return;
            float seat = _view.ImportCalibSeatSlider != null ? _view.ImportCalibSeatSlider.value : 0f;
            float eye = _view.ImportCalibEyeSlider != null ? _view.ImportCalibEyeSlider.value : 0f;
            float grip = _view.ImportCalibGripSlider != null ? _view.ImportCalibGripSlider.value : 0f;

            if (_view.ImportCalibSeatValueText != null) _view.ImportCalibSeatValueText.text = seat.ToString("0.00");
            if (_view.ImportCalibEyeValueText != null) _view.ImportCalibEyeValueText.text = eye.ToString("0.00");
            if (_view.ImportCalibGripValueText != null) _view.ImportCalibGripValueText.text = grip.ToString("0.00");

            var profile = new AvatarCalibrationProfile
            {
                seatHeightOffsetMeters = seat,
                eyeLevelOffsetMeters = eye,
                teacupGripOffsetMeters = grip,
                recommendedRenderStyle = _companionSettings?.avatarRenderStyle ?? "Auto"
            }.Clamp();

            _bridge?.ApplyAvatarCalibration(profile);
            if (_suppressUiEvents || _companionSettings == null) return;
            _companionSettings.ApplyCalibrationProfile(profile);
            SaveCompanionSettings();
        }

        private void OnCalibrationAutoDetectClicked()
        {
            AvatarCalibrationProfile detected = _bridge != null
                ? _bridge.AutoCalibrateActiveAvatar()
                : AvatarCalibrationProfile.AutoCalibrateFromAvatar(null, null);

            if (_companionSettings != null)
            {
                _companionSettings.ApplyCalibrationProfile(detected);
                SaveCompanionSettings();
            }
            SyncImportCalibrationControls(detected);
            SetSettingsFeedback("Auto-detected avatar height, seat, eye, and grip calibration.", isError: false);
        }

        private void OnCalibrationResetClicked()
        {
            var zeroProfile = new AvatarCalibrationProfile
            {
                recommendedRenderStyle = _companionSettings?.avatarRenderStyle ?? "Auto"
            }.Clamp();

            _bridge?.ApplyAvatarCalibration(zeroProfile);
            if (_companionSettings != null)
            {
                _companionSettings.ApplyCalibrationProfile(zeroProfile);
                SaveCompanionSettings();
            }
            SyncImportCalibrationControls();
            SetSettingsFeedback("Reset avatar calibration offsets to default.", isError: false);
        }

        private void OnCalibrationCycleVoicePresetClicked()
        {
            if (_desktopSettings == null) return;
            VoiceLanguage lang = VoiceProsodyMapper.ParseLanguage(_desktopSettings.voiceLanguage);
            IReadOnlyList<VoicePresetOption> options = lang == VoiceLanguage.Japanese
                ? VoiceProsodyMapper.GetPresetsForLanguage(lang)
                : VoiceProsodyMapper.GetAllEnglishPresets();
            if (options.Count == 0) return;

            string currentId = lang == VoiceLanguage.Japanese
                ? _desktopSettings.japaneseVoicePreset
                : _desktopSettings.englishVoicePreset;

            int nextIdx = 0;
            for (int i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i].Id, currentId, StringComparison.OrdinalIgnoreCase))
                {
                    nextIdx = (i + 1) % options.Count;
                    break;
                }
            }

            VoicePresetOption chosen = options[nextIdx];
            if (lang == VoiceLanguage.Japanese)
            {
                _desktopSettings.japaneseVoicePreset = chosen.Id;
            }
            else
            {
                _desktopSettings.englishVoicePreset = chosen.Id;
            }

            SaveDesktopSettings();
            ApplyAllSettingsToServices();
            SyncSettingsControlsFromDto();
            SyncImportCalibrationControls();
            SetSettingsFeedback($"Voice preset: {chosen.DisplayName}.", isError: false);
        }

        private void OnCalibrationVoiceTestClicked()
        {
            float rate = _companionSettings != null ? _companionSettings.speechRate : 1.04f;
            float vol = _voiceManager != null ? _voiceManager.Volume : 0.90f;
            _voiceManager?.TestVoice(rate, vol, "Calibration voice check complete. Ready when you are!");
        }

        private void OnCalibrationSaveAndCloseClicked()
        {
            SaveCompanionSettings();
            SaveDesktopSettings();
            SetActiveDrawer(ActiveDrawer.None);
            SetSettingsFeedback("Avatar calibration saved.", isError: false);
        }

        private void SyncImportCalibrationControls(AvatarCalibrationProfile detectedOverride = null)
        {
            if (_view == null || _companionSettings == null) return;
            bool prevSuppress = _suppressUiEvents;
            _suppressUiEvents = true;
            try
            {
                float seat = _companionSettings.avatarSeatHeightOffset;
                float eye = _companionSettings.avatarEyeLevelOffset;
                float grip = _companionSettings.avatarTeacupGripOffset;

                if (_view.ImportCalibSeatSlider != null) _view.ImportCalibSeatSlider.value = seat;
                if (_view.ImportCalibSeatValueText != null) _view.ImportCalibSeatValueText.text = seat.ToString("0.00");
                if (_view.ImportCalibEyeSlider != null) _view.ImportCalibEyeSlider.value = eye;
                if (_view.ImportCalibEyeValueText != null) _view.ImportCalibEyeValueText.text = eye.ToString("0.00");
                if (_view.ImportCalibGripSlider != null) _view.ImportCalibGripSlider.value = grip;
                if (_view.ImportCalibGripValueText != null) _view.ImportCalibGripValueText.text = grip.ToString("0.00");

                if (_view.ImportCalibSummaryText != null)
                {
                    AvatarCalibrationProfile live = detectedOverride ?? (_bridge != null
                        ? AvatarCalibrationProfile.AutoCalibrateFromAvatar(_bridge.AvatarRoot, null)
                        : new AvatarCalibrationProfile());
                    string styleLabel = string.IsNullOrWhiteSpace(live.recommendedRenderStyle)
                        ? "AnimeToon"
                        : live.recommendedRenderStyle;
                    string heightStr = live.detectedHeightMeters > 0.05f
                        ? $"{live.detectedHeightMeters:0.00}m"
                        : "1.65m";
                    _view.ImportCalibSummaryText.text =
                        $"Detected: {styleLabel} • Height {heightStr} • ARKit52: {live.detectedArkit52Count}/52";
                }

                UpdateRenderStyleButtonLabel();
                if (_view.ImportCalibVoicePresetLabel != null && _desktopSettings != null)
                {
                    VoiceLanguage lang = VoiceProsodyMapper.ParseLanguage(_desktopSettings.voiceLanguage);
                    _view.ImportCalibVoicePresetLabel.text = $"Voice: {GetActiveVoicePresetDisplayName(lang)}";
                }
            }
            finally
            {
                _suppressUiEvents = prevSuppress;
            }
        }
    }
}
