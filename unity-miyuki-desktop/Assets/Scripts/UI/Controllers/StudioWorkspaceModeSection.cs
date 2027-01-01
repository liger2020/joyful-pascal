using System;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Coordinates Desktop Studio HUD progressive disclosure across the 3 Option A workspace modes:
    /// Assistant (default), Companion, and Creative.
    /// </summary>
    internal sealed class StudioWorkspaceModeSection : IUiSectionController
    {
        private const float AssistantDockWidth = 416f;
        private const float CompanionDockWidth = 468f;
        private const float CreativeDockWidth = 528f;

        private readonly InteractiveRoomAndPropsSection _roomPropsSection = new InteractiveRoomAndPropsSection();
        private readonly CozyActivitiesController _cozyActivities = new CozyActivitiesController();
        private DesktopUiControllerContext _ctx;
        private DesktopWorkspaceMode _activeMode = DesktopWorkspaceMode.Assistant;
        private CursorToyKind _lastObservedToy = CursorToyKind.None;
        private bool _lastToyBarShouldShow;
        private bool _lastDanceActive;

        public DesktopWorkspaceMode ActiveMode => _activeMode;
        public bool IsStoryPillAllowed => _activeMode == DesktopWorkspaceMode.Companion;
        public CozyActivitiesController CozyActivities => _cozyActivities;

        public void Bind(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
            StudioWorkspaceModeView modeView = _ctx?.View?.WorkspaceModeView;
            if (modeView == null) return;

            modeView.AssistantButton?.onClick.AddListener(() => SetMode(DesktopWorkspaceMode.Assistant));
            modeView.CompanionButton?.onClick.AddListener(() => SetMode(DesktopWorkspaceMode.Companion));
            modeView.CreativeButton?.onClick.AddListener(() => SetMode(DesktopWorkspaceMode.Creative));

            modeView.ToyFireflyButton?.onClick.AddListener(() => SelectCursorToy(CursorToyKind.GlowingFirefly));
            modeView.ToyPlaneButton?.onClick.AddListener(() => SelectCursorToy(CursorToyKind.PaperPlane));
            modeView.ToyPenButton?.onClick.AddListener(() => SelectCursorToy(CursorToyKind.FloatingPen));
            modeView.ToyOffButton?.onClick.AddListener(() => SelectCursorToy(CursorToyKind.None));
            _roomPropsSection.Bind(ctx);
            _cozyActivities.Bind(ctx);

            ApplyVisualState();
        }

        public void SelectCursorToy(CursorToyKind kind)
        {
            _ctx?.ResetPointerIdle();
            if (_ctx?.Bridge != null)
            {
                CursorToyKind next = (kind != CursorToyKind.None && _ctx.Bridge.ActiveCursorToy == kind)
                    ? CursorToyKind.None
                    : kind;
                if (next == CursorToyKind.None) _ctx.Bridge.ClearCursorToy();
                else _ctx.Bridge.SetActiveCursorToy(next);
                _lastObservedToy = _ctx.Bridge.ActiveCursorToy;
            }
            else
            {
                _lastObservedToy = (kind != CursorToyKind.None && _lastObservedToy == kind) ? CursorToyKind.None : kind;
            }
            ApplyVisualState();
        }

        public void SyncToyStateTick()
        {
            if (_ctx?.Bridge != null)
            {
                CursorToyKind current = _ctx.Bridge.ActiveCursorToy;
                bool shouldShow = ComputeShouldShowToyBar(current);
                bool danceNow = _ctx.Bridge.DanceController != null && _ctx.Bridge.DanceController.IsDanceActive;
                if (current != _lastObservedToy || shouldShow != _lastToyBarShouldShow || danceNow != _lastDanceActive)
                {
                    _lastObservedToy = current;
                    _lastToyBarShouldShow = shouldShow;
                    _lastDanceActive = danceNow;
                    ApplyVisualState();
                }
                _roomPropsSection.SyncStateTick(_activeMode);
            }
            _cozyActivities.SyncStateTick(_activeMode);
        }

        public void ApplyCozyActivitiesAlpha(float alpha) => _cozyActivities.ApplyCornerHudAlpha(alpha);
        public void Dispose()
        {
            _roomPropsSection.Dispose();
            _cozyActivities.Dispose();
        }

        private bool ComputeShouldShowToyBar(CursorToyKind activeToy)
        {
            bool danceRunning = _ctx.Bridge?.DanceController?.IsDanceActive == true ||
                                _ctx.Bridge?.IsGroupDanceActive == true ||
                                _ctx.Bridge?.IsRhythmCheerActive == true ||
                                _ctx.RosterService?.IsGroupDanceActive == true;
            bool asmrRunning = _ctx.Bridge?.IsAsmrHeadRestActive == true;
            bool storyActive = _ctx.StoryController != null && _ctx.StoryController.IsStoryActive;
            bool playDrawerOpen = _cozyActivities.IsDrawerOpen;
            return !danceRunning && !asmrRunning && !storyActive && !playDrawerOpen &&
                   (_activeMode == DesktopWorkspaceMode.Companion || activeToy != CursorToyKind.None);
        }

        public void SetMode(DesktopWorkspaceMode mode)
        {
            _activeMode = mode;
            ApplyVisualState();
        }

        public void SyncModeForDrawer(ActiveDrawer drawer, bool danceActive, bool storyActive)
        {
            if (danceActive ||
                drawer == ActiveDrawer.RosterAndGroup ||
                drawer == ActiveDrawer.CreativeStudio ||
                drawer == ActiveDrawer.DanceStudio)
            {
                _activeMode = DesktopWorkspaceMode.Creative;
            }
            else if (storyActive ||
                     drawer == ActiveDrawer.Environment ||
                     drawer == ActiveDrawer.Wardrobe)
            {
                _activeMode = DesktopWorkspaceMode.Companion;
            }
            else if (drawer == ActiveDrawer.Schedule ||
                     drawer == ActiveDrawer.Tasks ||
                     drawer == ActiveDrawer.MemoryMindMap ||
                     drawer == ActiveDrawer.McpBridge ||
                     drawer == ActiveDrawer.LanSync)
            {
                _activeMode = DesktopWorkspaceMode.Assistant;
            }

            ApplyVisualState();
        }

        public void ApplyVisualState()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;

            StudioWorkspaceModeView mv = view.WorkspaceModeView;
            if (mv != null)
            {
                StyleSegment(mv.AssistantButton, mv.AssistantLabel, _activeMode == DesktopWorkspaceMode.Assistant, DesktopUiTheme.AccentCyan);
                StyleSegment(mv.CompanionButton, mv.CompanionLabel, _activeMode == DesktopWorkspaceMode.Companion, DesktopUiTheme.AccentRose);
                StyleSegment(mv.CreativeButton, mv.CreativeLabel, _activeMode == DesktopWorkspaceMode.Creative, DesktopUiTheme.AccentAmber);
            }

            bool isAssistant = _activeMode == DesktopWorkspaceMode.Assistant;
            bool isCompanion = _activeMode == DesktopWorkspaceMode.Companion;
            bool isCreative = _activeMode == DesktopWorkspaceMode.Creative;

            bool storyActive = _ctx.StoryController != null && _ctx.StoryController.IsStoryActive;
            bool storyIndicatorReady = _ctx.StoryController != null && !storyActive && _ctx.StoryController.HasPendingIndicator;
            bool squadActive = (_ctx.RosterService?.IsGroupDanceActive == true) ||
                               (_ctx.RosterService?.IsSharedRoomActive == true) ||
                               _ctx.ActiveDrawer == ActiveDrawer.RosterAndGroup;
            bool watchActive = (_ctx.WatchAlongService?.IsWatching == true) ||
                               _ctx.ActiveDrawer == ActiveDrawer.WatchAlongAndRag;
            bool creativeActive = (_ctx.MusicVideoDirectorService?.IsDirectorActive == true) ||
                                  (_ctx.WebcamPoseMirrorService?.IsMirrorEnabled == true) ||
                                  (_ctx.PhotoModeDiaryService?.IsPoseFrozen == true) ||
                                  _ctx.ActiveDrawer == ActiveDrawer.CreativeStudio;

            // Tier 1: Top-left quick pills scoped cleanly to the active mode (always visible if actively running)
            if (view.FloatingStoryIndicatorRoot != null)
            {
                view.FloatingStoryIndicatorRoot.SetActive(storyIndicatorReady && isCompanion);
            }
            if (view.StudioSquadPillRoot != null)
            {
                view.StudioSquadPillRoot.SetActive(isCreative || squadActive);
            }
            if (view.StudioWatchRagPillRect != null)
            {
                view.StudioWatchRagPillRect.gameObject.SetActive(isAssistant || isCompanion || watchActive);
            }
            if (view.CreativeStudioView?.PillRect != null)
            {
                view.CreativeStudioView.PillRect.gameObject.SetActive(isCreative || creativeActive);
            }
            if (mv?.ToyBarRoot != null)
            {
                CursorToyKind activeToy = _ctx.Bridge != null ? _ctx.Bridge.ActiveCursorToy : _lastObservedToy;
                _lastObservedToy = activeToy;
                bool showToyBar = ComputeShouldShowToyBar(activeToy);
                _lastToyBarShouldShow = showToyBar;
                mv.ToyBarRoot.SetActive(showToyBar);
                StyleSegment(mv.ToyFireflyButton, mv.ToyFireflyLabel, activeToy == CursorToyKind.GlowingFirefly, DesktopUiTheme.AccentAmber);
                StyleSegment(mv.ToyPlaneButton, mv.ToyPlaneLabel, activeToy == CursorToyKind.PaperPlane, DesktopUiTheme.AccentCyan);
                StyleSegment(mv.ToyPenButton, mv.ToyPenLabel, activeToy == CursorToyKind.FloatingPen, DesktopUiTheme.AccentRose);
                StyleSegment(mv.ToyOffButton, mv.ToyOffLabel, activeToy == CursorToyKind.None, DesktopUiTheme.TextPrimary);
            }
            _roomPropsSection.ApplyVisualState(_activeMode);
            _cozyActivities.SyncStateTick(_activeMode);

            // Tier 2: Bottom Pill Dock shows only the controls relevant to the active mode + universal controls
            SetButtonActive(view.PillDockScheduleButton, isAssistant);
            SetButtonActive(view.PillDockEnvButton, isCompanion || isCreative);
            SetButtonActive(view.PillDockWardrobeButton, isCompanion || isCreative);
            bool danceActive = _ctx.Bridge?.DanceController?.IsDanceActive == true;
            SetButtonActive(view.PillDockDanceButton, isCreative || danceActive);

            // Keep Chat/Story button concise in Assistant mode
            TextMeshProUGUI storyChatLbl = view.PillDockStoryChatButton != null
                ? view.PillDockStoryChatButton.GetComponentInChildren<TextMeshProUGUI>(includeInactive: true)
                : null;
            if (storyChatLbl != null)
            {
                storyChatLbl.text = isAssistant ? "Chat" : "Story/Chat";
            }

            if (view.StudioPillDockRect != null)
            {
                float targetWidth = isAssistant
                    ? (danceActive ? CompanionDockWidth : AssistantDockWidth)
                    : ((isCreative || danceActive) ? CreativeDockWidth : CompanionDockWidth);
                if (Mathf.Abs(view.StudioPillDockRect.sizeDelta.x - targetWidth) > 0.5f)
                {
                    view.StudioPillDockRect.sizeDelta = new Vector2(targetWidth, view.StudioPillDockRect.sizeDelta.y);
                }
                LayoutRebuilder.ForceRebuildLayoutImmediate(view.StudioPillDockRect);
            }
        }

        private static void SetButtonActive(Button btn, bool visible)
        {
            if (btn != null && btn.gameObject.activeSelf != visible)
            {
                btn.gameObject.SetActive(visible);
            }
        }

        private static void StyleSegment(Button btn, TextMeshProUGUI lbl, bool selected, Color activeAccent)
        {
            Image img = btn != null ? btn.GetComponent<Image>() : null;
            if (img != null)
            {
                img.color = selected ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;
            }
            if (lbl != null)
            {
                lbl.color = selected ? activeAccent : DesktopUiTheme.TextMuted;
                lbl.fontStyle = selected ? FontStyles.Bold : FontStyles.Normal;
            }
        }
    }
}
