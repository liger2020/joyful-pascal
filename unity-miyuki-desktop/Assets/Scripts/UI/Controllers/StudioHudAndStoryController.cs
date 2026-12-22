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
    internal sealed class StudioHudAndStoryController : IDrawerController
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

            UiTooltipTrigger.OnAnyUiHover -= HandleUiHoverTickFoley;
            UiTooltipTrigger.OnAnyUiHover += HandleUiHoverTickFoley;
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
            UiTooltipTrigger.OnAnyUiHover -= HandleUiHoverTickFoley;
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

        private void UpdateStudioCinemaAndZenPeekFade(float dt)
        {
            DesktopUiView view = _ctx?.View;
            if (view?.StudioHudRoot == null || !view.StudioHudRoot.activeSelf) return;

            bool pointerMoved = false;
            bool nearEdgeOrCornerCard = false;

            if (_ctx.TryGetClientPointerNormalized(out Vector2 pointerPx, out Vector2 clientSize))
            {
                if (_hasLastPointerPos && (pointerPx - _lastPointerPos).sqrMagnitude > 2.25f) pointerMoved = true;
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
                    Camera cam = view.Canvas != null ? view.Canvas.worldCamera : null;
                    nearEdgeOrCornerCard =
                        (view.StudioPomodoroRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.StudioPomodoroRect, pointerPx, cam)) ||
                        (view.StudioClockRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.StudioClockRect, pointerPx, cam)) ||
                        (view.WorkspaceModeView?.BarRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.WorkspaceModeView.BarRect, pointerPx, cam)) ||
                        (view.WorkspaceModeView?.ToyBarRect != null && view.WorkspaceModeView.ToyBarRect.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(view.WorkspaceModeView.ToyBarRect, pointerPx, cam)) ||
                        (view.InteractiveRoomPropsView?.PropBarRect != null && view.InteractiveRoomPropsView.PropBarRect.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(view.InteractiveRoomPropsView.PropBarRect, pointerPx, cam)) ||
                        (view.InteractiveRoomPropsView?.RoomAnchorBarRect != null && view.InteractiveRoomPropsView.RoomAnchorBarRect.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(view.InteractiveRoomPropsView.RoomAnchorBarRect, pointerPx, cam)) ||
                        (view.StudioSquadPillRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.StudioSquadPillRect, pointerPx, cam)) ||
                        (view.StudioWatchRagPillRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.StudioWatchRagPillRect, pointerPx, cam)) ||
                        (view.CreativeStudioView?.PillRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.CreativeStudioView.PillRect, pointerPx, cam)) ||
                        (view.StudioMiniMusicRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.StudioMiniMusicRect, pointerPx, cam)) ||
                        (view.StudioPillDockRect != null && RectTransformUtility.RectangleContainsScreenPoint(view.StudioPillDockRect, pointerPx, cam));
                }
            }

            if (pointerMoved || _ctx.ActiveDrawer != ActiveDrawer.None || _isZenMode) _pointerIdleSeconds = 0f;
            else if (!IsCinemaModeActive) _pointerIdleSeconds += dt;

            if (IsCinemaModeActive && !_isCinemaHudPinned && _ctx.ActiveDrawer == ActiveDrawer.None)
            {
                float targetAlpha = nearEdgeOrCornerCard ? 1.0f : CinemaCornerAlpha;
                _currentHudCornerAlpha = Mathf.MoveTowards(_currentHudCornerAlpha, targetAlpha, dt * 6.5f);
            }
            else if (_ctx.ActiveDrawer == ActiveDrawer.None && !_isZenMode && _pointerIdleSeconds >= ZenPeekIdleDelaySeconds)
            {
                _currentHudCornerAlpha = Mathf.MoveTowards(_currentHudCornerAlpha, ZenPeekCornerAlpha, dt * 2.5f);
            }
            else
            {
                _currentHudCornerAlpha = pointerMoved ? 1.0f : Mathf.MoveTowards(_currentHudCornerAlpha, 1.0f, dt * 7.5f);
            }

            ApplyCornerHudAlpha(_currentHudCornerAlpha);
        }

        private void ApplyCornerHudAlpha(float alpha)
        {
            _currentHudCornerAlpha = Mathf.Clamp01(alpha);
            bool interactive = _currentHudCornerAlpha > 0.25f;
            DesktopUiView view = _ctx?.View;
            bool storyActive = view?.StoryBarRoot != null && view.StoryBarRoot.activeSelf;
            float bottomAlpha = (storyActive && _currentHudCornerAlpha <= 0.10f) ? 0f : _currentHudCornerAlpha;

            ApplyGroupAlpha(view?.StudioPomodoroGroup, _currentHudCornerAlpha, interactive);
            ApplyGroupAlpha(view?.WorkspaceModeView?.BarGroup, _currentHudCornerAlpha, interactive);
            ApplyGroupAlpha(view?.StudioClockGroup, _currentHudCornerAlpha, interactive);
            ApplyGroupAlpha(view?.StudioMiniMusicGroup, bottomAlpha, interactive);
            ApplyGroupAlpha(view?.StudioPillDockGroup, bottomAlpha, interactive);
            ApplyGroupAlpha(view?.WorkspaceModeView?.ToyBarGroup, bottomAlpha, interactive);
            ApplyGroupAlpha(view?.InteractiveRoomPropsView?.PropBarGroup, bottomAlpha, interactive);
            ApplyGroupAlpha(view?.InteractiveRoomPropsView?.RoomAnchorBarGroup, bottomAlpha, interactive);
            ApplyGroupAlpha(view?.FloatingStoryIndicatorGroup, _currentHudCornerAlpha, interactive);
            ApplyGroupAlpha(view?.StudioSquadPillGroup, _currentHudCornerAlpha, interactive);
            ApplyGroupAlpha(view?.StudioWatchRagPillGroup, _currentHudCornerAlpha, interactive);
            ApplyGroupAlpha(view?.CreativeStudioView?.PillGroup, _currentHudCornerAlpha, interactive);
            _bondHud.ApplyVisibilityAndAlpha(_currentHudCornerAlpha, _isZenMode, IsCinemaModeActive);
            _workspaceModes.ApplyCozyActivitiesAlpha(_currentHudCornerAlpha);
        }

        private static void ApplyGroupAlpha(CanvasGroup cg, float alpha, bool interactive)
        {
            if (cg == null) return;
            cg.alpha = alpha;
            cg.interactable = interactive;
            cg.blocksRaycasts = interactive;
        }

        private void UpdateStoryTypewriter(float dt)
        {
            DesktopUiView view = _ctx?.View;
            if (view?.StoryBarRoot == null || !view.StoryBarRoot.activeSelf || _storyTypewriterCompleted) return;

            _storyTypewriterElapsed += dt;
            float progress;
            AudioClip activeClip = _ctx.VoiceManager != null ? _ctx.VoiceManager.ActiveAudioClip : null;
            AudioSource voiceSrc = _ctx.VoiceManager != null ? _ctx.VoiceManager.VoiceAudioSource : null;
            if (activeClip != null && activeClip.length > 0.1f && voiceSrc != null && voiceSrc.isPlaying)
            {
                progress = Mathf.Clamp01(voiceSrc.time / Mathf.Max(0.15f, activeClip.length * 0.92f));
            }
            else
            {
                progress = Mathf.Clamp01(_storyTypewriterElapsed / Mathf.Max(0.25f, _storyTypewriterDuration));
                if (_ctx.VoiceManager != null && _ctx.VoiceManager.IsSpeaking && progress >= 0.92f)
                {
                    progress = Mathf.Min(progress, 0.96f);
                }
            }

            if (view.StoryEnglishText != null)
            {
                int enLen = view.StoryEnglishText.text != null ? view.StoryEnglishText.text.Length : 0;
                view.StoryEnglishText.maxVisibleCharacters = progress >= 1f
                    ? int.MaxValue
                    : Mathf.Clamp(Mathf.CeilToInt(enLen * progress), 0, enLen);
            }
            if (view.StoryJapaneseText != null)
            {
                int jpLen = view.StoryJapaneseText.text != null ? view.StoryJapaneseText.text.Length : 0;
                view.StoryJapaneseText.maxVisibleCharacters = progress >= 1f
                    ? int.MaxValue
                    : Mathf.Clamp(Mathf.CeilToInt(jpLen * progress), 0, jpLen);
            }

            if (progress >= 1f && (_ctx.VoiceManager == null || !_ctx.VoiceManager.IsSpeaking || _storyTypewriterElapsed >= _storyTypewriterDuration + 0.5f))
            {
                CompleteStoryTypewriterImmediate();
            }
        }

        private void UpdateStoryUi()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            bool active = _ctx.StoryController != null && _ctx.StoryController.IsStoryActive;
            bool showIndicator = _ctx.StoryController != null && !active && _ctx.StoryController.HasPendingIndicator;

            if (view.FloatingStoryIndicatorRoot != null)
            {
                view.FloatingStoryIndicatorRoot.SetActive(showIndicator && _workspaceModes.IsStoryPillAllowed);
            }
            if (view.StoryBarRoot == null) return;

            view.StoryBarRoot.SetActive(active);
            if (active) _ctx.OnHideSpeechBubble?.Invoke();
            if (!active)
            {
                _lastTypewriterBeatKey = string.Empty;
                _storyTypewriterCompleted = true;
                return;
            }

            StoryBeat beat = _ctx.StoryController.CurrentBeat;
            string beatKey = $"{_ctx.StoryController.ActiveEpisode?.EpisodeId}:{_ctx.StoryController.CurrentBeatIndex}";
            bool isNewBeat = !string.Equals(beatKey, _lastTypewriterBeatKey, StringComparison.Ordinal);

            if (view.StoryEpisodeTitleText != null) view.StoryEpisodeTitleText.text = $"STORY  •  {_ctx.StoryController.ActiveEpisode?.Title ?? "Miyuki"}";
            if (view.StoryEnglishText != null) view.StoryEnglishText.text = _ctx.StoryController.GetDisplayEnglishLine(beat);
            if (view.StoryJapaneseText != null) view.StoryJapaneseText.text = beat.JapaneseLine;

            if (isNewBeat)
            {
                _lastTypewriterBeatKey = beatKey;
                _storyTypewriterElapsed = 0f;
                int maxChars = Math.Max(beat.EnglishLine != null ? beat.EnglishLine.Length : 0, beat.JapaneseLine != null ? beat.JapaneseLine.Length : 0);
                _storyTypewriterDuration = Mathf.Clamp(maxChars / 38f, 1.15f, 4.2f);
                _storyTypewriterCompleted = maxChars == 0;
                if (view.StoryEnglishText != null) view.StoryEnglishText.maxVisibleCharacters = _storyTypewriterCompleted ? int.MaxValue : 0;
                if (view.StoryJapaneseText != null) view.StoryJapaneseText.maxVisibleCharacters = _storyTypewriterCompleted ? int.MaxValue : 0;
            }

            for (int i = 0; i < view.StoryChoiceButtons.Count; i++)
            {
                if (i < beat.Choices.Count)
                {
                    view.StoryChoiceButtons[i].gameObject.SetActive(true);
                    view.StoryChoiceLabels[i].text = beat.Choices[i].Label;
                }
                else
                {
                    view.StoryChoiceButtons[i].gameObject.SetActive(false);
                }
            }
        }

        private void UpdatePomodoroTipGlowPulse(float dt)
        {
            DesktopUiView view = _ctx?.View;
            PomodoroFocusController pomo = _ctx?.PomodoroController;
            if (view?.StudioPomoTipGlowImage == null || pomo == null) return;

            bool running = pomo.CurrentPhase != PomodoroPhase.Idle && !pomo.IsPaused;
            if (!running)
            {
                view.StudioPomoTipGlowImage.color = new Color(0.82f, 0.94f, 1.0f, 0.68f);
                view.StudioPomoTipGlowRect.localScale = Vector3.one;
                return;
            }

            _pomoTipPulsePhase += dt * 3.2f;
            float pulse = 0.5f + 0.5f * Mathf.Sin(_pomoTipPulsePhase);
            Color baseCol = pomo.CurrentPhase == PomodoroPhase.FocusWork ? DesktopUiTheme.AccentRose : DesktopUiTheme.AccentEmerald;
            view.StudioPomoTipGlowImage.color = Color.Lerp(baseCol, Color.white, 0.45f + 0.35f * pulse);
            float scale = 0.92f + 0.24f * pulse;
            view.StudioPomoTipGlowRect.localScale = new Vector3(scale, scale, 1f);
        }

        private void UpdateHoverDockFade(float dt)
        {
            DesktopUiView view = _ctx?.View;
            if (view?.HoverDockGroup == null || view.HoverDockRect == null) return;

            bool isHovered = false;
            if (_ctx.WindowController == null || !_ctx.WindowController.ClickThroughLocked)
            {
                if (_ctx.TryGetUnityClientPointer(out Vector2 unityPos))
                {
                    Camera cam = view.Canvas != null ? view.Canvas.worldCamera : null;
                    isHovered = RectTransformUtility.RectangleContainsScreenPoint(view.HoverDockRect, unityPos, cam);
                }
            }

            bool keepVisible = _hoverDockPinned ||
                               _ctx.ActiveDrawer != ActiveDrawer.None ||
                               (_ctx.WindowController != null && _ctx.WindowController.CurrentMode == DesktopWindowMode.Studio) ||
                               isHovered;

            float targetAlpha = keepVisible ? 1f : 0.14f;
            view.HoverDockGroup.alpha = Mathf.MoveTowards(view.HoverDockGroup.alpha, targetAlpha, dt * 6f);
        }
    }
}
