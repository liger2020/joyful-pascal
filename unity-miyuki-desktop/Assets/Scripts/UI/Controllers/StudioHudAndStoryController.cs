using System;
using System.Globalization;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Controls the Studio HUD chrome (Clock pill, Pill Dock, Cinema/Zen HUD alpha fading,
    /// camera modal framing, Pomodoro tip glow pulse, ASMR toast, and Hybrid Story Cinema bar + typewriter).
    /// </summary>
    internal sealed partial class StudioHudAndStoryController : IDrawerController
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

        private DesktopUiControllerContext _ctx;
        private bool _isZenMode;
        private bool _isCinemaHudPinned;
        private bool _hoverDockPinned;
        private float _asmrToastRemaining = -1f;
        private int _lastClockMinuteKey = -1;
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
        private float _lastUiHoverTickRealtime = -10f;
        private bool _hoverFoleySubscribed;
        private readonly StudioWorkspaceModeSection _workspaceModes = new StudioWorkspaceModeSection();
        private readonly CompanionBondHudSection _bondHud = new CompanionBondHudSection();

        public ActiveDrawer DrawerKind => ActiveDrawer.None;
        public GameObject RootObject => _ctx?.View?.StudioHudRoot;
        public DesktopWorkspaceMode ActiveWorkspaceMode => _workspaceModes.ActiveMode;
        public CozyActivitiesController CozyActivities => _workspaceModes.CozyActivities;

        public bool IsZenMode => _isZenMode;
        public bool IsCinemaHudPinned => _isCinemaHudPinned;
        public float CurrentHudCornerAlpha => _currentHudCornerAlpha;
        public float PointerIdleSeconds => _pointerIdleSeconds;
        public bool IsAsmrHeadphonesToastVisible => _ctx?.View?.AsmrHeadphonesToastRoot != null && _ctx.View.AsmrHeadphonesToastRoot.activeSelf;

        public bool IsCinemaModeActive
        {
            get
            {
                if (_ctx?.WindowController != null && _ctx.WindowController.CurrentMode != DesktopWindowMode.Studio)
                {
                    return false;
                }
                if (_ctx?.StoryController != null && _ctx.StoryController.IsStoryActive) return true;
                if (_ctx?.Bridge?.CameraDirector != null && _ctx.Bridge.CameraDirector.CurrentView == CameraViewAngle.DeskHeadRestAsmr) return true;
                if (_ctx?.Bridge?.ActivityController != null && _ctx.Bridge.ActivityController.CurrentActivity == MiyukiActivityState.AsmrHeadRest) return true;
                return false;
            }
        }

        public int TypewriterEnglishVisibleCharacters =>
            _ctx?.View?.StoryEnglishText != null ? _ctx.View.StoryEnglishText.maxVisibleCharacters : 0;

        public int TypewriterJapaneseVisibleCharacters =>
            _ctx?.View?.StoryJapaneseText != null ? _ctx.View.StoryJapaneseText.maxVisibleCharacters : 0;

        /// <summary>
        /// Binds Studio Pill Dock, Home button, Story Cinema bar, and hover foley events.
        /// </summary>
        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            _workspaceModes.Bind(_ctx);
            _bondHud.Bind(_ctx);
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            view.StudioPomoHomeButton?.onClick.AddListener(() => { ResetPointerIdle(); OnStudioHomeClicked(); });
            view.FloatingStoryIndicatorButton?.onClick.AddListener(TriggerFloatingStoryIndicator);
            view.StudioSquadPillButton?.onClick.AddListener(() => { ResetPointerIdle(); _ctx.ToggleDrawer(ActiveDrawer.RosterAndGroup); });

            // Pill Dock
            view.PillDockScheduleButton?.onClick.AddListener(() => _ctx.ToggleDrawer(ActiveDrawer.Schedule));
            view.PillDockEnvButton?.onClick.AddListener(() => _ctx.ToggleDrawer(ActiveDrawer.Environment));
            view.PillDockWardrobeButton?.onClick.AddListener(() => _ctx.ToggleDrawer(ActiveDrawer.Wardrobe));
            view.PillDockDanceButton?.onClick.AddListener(() => { ResetPointerIdle(); _ctx.OnToggleDanceMode?.Invoke(); });
            view.PillDockCameraButton?.onClick.AddListener(() => { ResetPointerIdle(); OnCycleStudioCameraClicked(); });
            view.PillDockStoryChatButton?.onClick.AddListener(() => { ResetPointerIdle(); OnStoryOrChatClicked(); });
            view.PillDockOverlayButton?.onClick.AddListener(() => { ResetPointerIdle(); _ctx.WindowController?.SetMode(DesktopWindowMode.Overlay); });
            view.PillDockHideHudButton?.onClick.AddListener(() => SetZenMode(true));
            view.PillDockSettingsButton?.onClick.AddListener(() => _ctx.ToggleDrawer(ActiveDrawer.Settings));
            view.ZenRestoreButton?.onClick.AddListener(() => SetZenMode(false));

            // Frameless Hybrid Story Cinema Bar
            view.StoryCloseButton?.onClick.AddListener(() => _ctx.StoryController?.DismissStory());
            for (int i = 0; i < view.StoryChoiceButtons.Count; i++)
            {
                int idx = i;
                view.StoryChoiceButtons[i].onClick.AddListener(() => _ctx.StoryController?.SelectChoice(idx));
            }

            if (!_hoverFoleySubscribed)
            {
                UiTooltipTrigger.OnAnyUiHover += HandleUiHoverTickFoley;
                _hoverFoleySubscribed = true;
            }
        }

        public void OnActivated() { }

        public void SyncFromState()
        {
            ApplyZenModeUi(_ctx?.DesktopSettings != null && _ctx.DesktopSettings.hudZenMode);
            UpdateStudioClock(force: true);
            _workspaceModes.ApplyVisualState();
            _bondHud.RefreshFromState(force: true);
            UpdateStudioPillDockHighlights();
            UpdateStoryUi();
        }

        public void SetWorkspaceMode(DesktopWorkspaceMode mode)
        {
            ResetPointerIdle();
            _workspaceModes.SetMode(mode);
            UpdateStudioPillDockHighlights();
        }

        public void Tick(float dt)
        {
            UpdateHoverDockFade(dt);
            UpdateStudioClock(force: false);
            UpdateAsmrToastTimer(dt);
            UpdateStoryTypewriter(dt);
            UpdateStudioCinemaAndZenPeekFade(dt);
            UpdatePomodoroTipGlowPulse(dt);
            _workspaceModes.SyncToyStateTick();
            _bondHud.RefreshFromState(force: false);
            _bondHud.ApplyVisibilityAndAlpha(_currentHudCornerAlpha, _isZenMode, IsCinemaModeActive);
            _workspaceModes.ApplyCozyActivitiesAlpha(_currentHudCornerAlpha);
        }

        public void SetHoverDockPinned(bool pinned)
        {
            _hoverDockPinned = pinned;
            if (pinned && _ctx?.View?.HoverDockGroup != null) _ctx.View.HoverDockGroup.alpha = 1f;
        }

        public void Dispose()
        {
            _workspaceModes.Dispose();
            _bondHud.Dispose();
            if (_hoverFoleySubscribed)
            {
                UiTooltipTrigger.OnAnyUiHover -= HandleUiHoverTickFoley;
                _hoverFoleySubscribed = false;
            }
        }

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
            if (_ctx?.View?.StoryEnglishText != null) _ctx.View.StoryEnglishText.maxVisibleCharacters = int.MaxValue;
            if (_ctx?.View?.StoryJapaneseText != null) _ctx.View.StoryJapaneseText.maxVisibleCharacters = int.MaxValue;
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
            ApplyZenModeUi(zen);
            if (_ctx?.DesktopSettings != null)
            {
                _ctx.DesktopSettings.hudZenMode = zen;
                _ctx.SaveDesktopSettings();
            }
        }

        private void ApplyZenModeUi(bool zen)
        {
            _isZenMode = zen;
            if (_ctx?.View?.StudioContentRoot != null) _ctx.View.StudioContentRoot.SetActive(!zen);
            if (_ctx?.View?.ZenRestoreButton != null) _ctx.View.ZenRestoreButton.gameObject.SetActive(zen);
        }

        public void ShowAsmrHeadphonesToast(bool visible, bool autoHide = true)
        {
            if (_ctx?.View?.AsmrHeadphonesToastRoot == null) return;
            _ctx.View.AsmrHeadphonesToastRoot.SetActive(visible);
            if (visible)
            {
                _ctx.View.AsmrHeadphonesToastRoot.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
            }
            _asmrToastRemaining = visible && autoHide ? 4.5f : -1f;
        }

        public void TriggerFloatingStoryIndicator()
        {
            ResetPointerIdle();
            _ctx?.StoryController?.TriggerFloatingIndicatorStory();
        }

        public void UpdateCameraModalFraming(ActiveDrawer drawer, bool isStudioMode)
        {
            if (_ctx?.Bridge?.CameraDirector == null) return;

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
                drawer == ActiveDrawer.ImportCalibration ||
                drawer == ActiveDrawer.RosterAndGroup ||
                drawer == ActiveDrawer.WatchAlongAndRag ||
                drawer == ActiveDrawer.CreativeStudio);

            float offset = rightSideModalOpen ? MiyukiCameraDirector.DefaultModalHorizontalOffsetMeters : 0f;
            _ctx.Bridge.CameraDirector.SetScreenHorizontalOffset(offset);
            if (_ctx.View?.SpeechBubbleRect != null && isStudioMode)
            {
                _ctx.View.SpeechBubbleRect.anchoredPosition = rightSideModalOpen
                    ? new Vector2(-442f, -58f)
                    : new Vector2(-18f, -88f);
            }
        }

        public void UpdateStudioPillDockHighlights()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            void SetDockActive(Button btn, bool active)
            {
                Image img = btn != null ? btn.GetComponent<Image>() : null;
                if (img != null) img.color = active ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;
            }

            ActiveDrawer active = _ctx.ActiveDrawer;
            bool storyActive = _ctx.StoryController != null && _ctx.StoryController.IsStoryActive;
            bool danceActive = _ctx.Bridge?.DanceController != null && _ctx.Bridge.DanceController.IsDanceActive;
            _workspaceModes.SyncModeForDrawer(active, danceActive, storyActive);

            SetDockActive(view.PillDockScheduleButton, active == ActiveDrawer.Schedule);
            SetDockActive(view.PillDockEnvButton, active == ActiveDrawer.Environment);
            SetDockActive(view.PillDockWardrobeButton, active == ActiveDrawer.Wardrobe);
            SetDockActive(view.PillDockDanceButton, danceActive);
            SetDockActive(view.PillDockStoryChatButton, storyActive || active == ActiveDrawer.Chat || active == ActiveDrawer.MemoryMindMap);
            SetDockActive(view.PillDockSettingsButton, active == ActiveDrawer.Settings || active == ActiveDrawer.SetupWizard || active == ActiveDrawer.McpBridge || active == ActiveDrawer.LanSync || active == ActiveDrawer.ImportCalibration);
            void SetPillFrost(Button btn, bool on, Color onTint, Color offBorder)
            {
                Image img = btn != null ? btn.GetComponent<Image>() : null;
                if (img == null || img.material == null || !img.material.HasProperty("_FrostTint")) return;
                img.material.SetColor("_FrostTint", on ? onTint : new Color(0.08f, 0.14f, 0.25f, 0.78f));
                img.material.SetColor("_BorderColor", on ? DesktopUiTheme.AccentEmerald : offBorder);
            }
            SetPillFrost(view.StudioSquadPillButton, active == ActiveDrawer.RosterAndGroup || (_ctx.RosterService?.IsGroupDanceActive == true) || (_ctx.RosterService?.IsSharedRoomActive == true), new Color(0.24f, 0.12f, 0.28f, 0.86f), DesktopUiTheme.AccentRose);
            SetPillFrost(view.StudioWatchRagPillButton, active == ActiveDrawer.WatchAlongAndRag || (_ctx.WatchAlongService?.IsWatching == true), new Color(0.10f, 0.25f, 0.42f, 0.86f), DesktopUiTheme.AccentCyan);
            SetPillFrost(view.CreativeStudioView?.PillButton, active == ActiveDrawer.CreativeStudio || (_ctx.MusicVideoDirectorService?.IsDirectorActive == true) || (_ctx.WebcamPoseMirrorService?.IsMirrorEnabled == true) || (_ctx.PhotoModeDiaryService?.IsPoseFrozen == true), new Color(0.24f, 0.10f, 0.30f, 0.86f), DesktopUiTheme.AccentRose);
        }

        public void HandleStoryStateChanged(StoryStateChangedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            UpdateStoryUi();
            UpdateStudioPillDockHighlights();
        }

        public void HandleStoryChatContinuationRequested(StoryChatContinuationRequestedEvent evt)
        {
            HandleStoryChatContinuationRequestedAsync(evt).SafeFireAndForget(nameof(HandleStoryChatContinuationRequestedAsync));
        }

        public void HandleAsmrSpatialModeChanged(AsmrSpatialModeChangedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            ShowAsmrHeadphonesToast(evt.Enabled, autoHide: true);
        }

        private async Task HandleStoryChatContinuationRequestedAsync(StoryChatContinuationRequestedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null || _ctx.OnSendChatMessageAsync == null) return;
            _ctx.SetActiveDrawer(ActiveDrawer.Chat);
            try
            {
                await _ctx.OnSendChatMessageAsync(evt.PromptText, false, evt.ChoiceLabel);
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown) Debug.LogWarning($"[DesktopCompanionUi] Story chat continuation failed: {ex.Message}");
            }
        }

        private void HandleUiHoverTickFoley()
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.EventBus == null) return;
            float now = Time.unscaledTime;
            if (now - _lastUiHoverTickRealtime < 0.06f) return;
            _lastUiHoverTickRealtime = now;
            _ctx.EventBus.Publish(new FoleyRequestedEvent(FoleyCategory.UiHoverTick, 0.35f));
        }

        private void OnStudioHomeClicked()
        {
            _ctx.SetActiveDrawer(ActiveDrawer.None);
            _ctx.StoryController?.DismissStory();
            _ctx.Bridge?.SetBackdropPreset("Cozy Study Desk");
            _ctx.Bridge?.SetActivity("Idle", syncCamera: true);
            _ctx.Bridge?.SetCameraPreset("Front Seated");
            _studioCamIndex = 0;
            if (_ctx.View?.PillDockCameraLabel != null) _ctx.View.PillDockCameraLabel.text = "Cam: Front";
        }

        private void OnCycleStudioCameraClicked()
        {
            _studioCamIndex = (_studioCamIndex + 1) % StudioCameraCycle.Length;
            string camName = StudioCameraCycle[_studioCamIndex];
            _ctx.Bridge?.SetCameraPreset(camName);
            if (_ctx.View?.PillDockCameraLabel != null)
            {
                _ctx.View.PillDockCameraLabel.text = _studioCamIndex switch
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
            if (_workspaceModes.ActiveMode != DesktopWorkspaceMode.Assistant &&
                _ctx.StoryController != null && !_ctx.StoryController.IsStoryActive && _ctx.ActiveDrawer != ActiveDrawer.Chat)
            {
                _ctx.StoryController.TriggerFloatingIndicatorStory();
                return;
            }
            _ctx.ToggleDrawer(ActiveDrawer.Chat);
        }

        private void UpdateStudioClock(bool force)
        {
            DesktopUiView view = _ctx?.View;
            if (view?.StudioClockTimeText == null) return;
            DateTime now = _ctx.CompanionContext?.Clock != null ? _ctx.CompanionContext.Clock.LocalNow : DateTime.Now;
            int minuteKey = now.DayOfYear * 1440 + now.Hour * 60 + now.Minute;
            if (!force && minuteKey == _lastClockMinuteKey) return;
            _lastClockMinuteKey = minuteKey;
            view.StudioClockTimeText.text = now.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (view.StudioClockDateText != null) view.StudioClockDateText.text = now.ToString("ddd, MMM d", CultureInfo.InvariantCulture);
        }

        private void UpdateAsmrToastTimer(float dt)
        {
            DesktopUiView view = _ctx?.View;
            if (view?.AsmrHeadphonesToastRoot == null || !view.AsmrHeadphonesToastRoot.activeSelf || _asmrToastRemaining < 0f) return;
            _asmrToastRemaining -= dt;
            if (_asmrToastRemaining <= 0f)
            {
                _asmrToastRemaining = -1f;
                view.AsmrHeadphonesToastRoot.SetActive(false);
            }
        }
    }
}
