using System;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Coordinates Companion-mode Interactive 3D Prop hand-off pills and Room Anchor navigation pills.
    /// Owned by <see cref="StudioWorkspaceModeSection"/> to preserve the 15-controller UI contract.
    /// Strictly free of Win32 P/Invoke.
    /// </summary>
    internal sealed class InteractiveRoomAndPropsSection : IUiSectionController
    {
        private DesktopUiControllerContext _ctx;
        private DesktopWorkspaceMode _activeMode = DesktopWorkspaceMode.Assistant;
        private InteractivePropKind _lastObservedProp = InteractivePropKind.None;
        private RoomAnchorKind _lastObservedAnchor = RoomAnchorKind.Desk;
        private bool _lastShouldShowPropBar;
        private bool _lastShouldShowAnchorBar;

        public void Bind(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
            InteractiveRoomAndPropsView rp = _ctx?.View?.InteractiveRoomPropsView;
            if (rp == null) return;

            rp.PropTeaButton?.onClick.AddListener(() => SelectProp(InteractivePropKind.TeaCup));
            rp.PropSnackButton?.onClick.AddListener(() => SelectProp(InteractivePropKind.Snack));
            rp.PropPlushButton?.onClick.AddListener(() => SelectProp(InteractivePropKind.Plushie));
            rp.PropBookButton?.onClick.AddListener(() => SelectProp(InteractivePropKind.Notebook));
            rp.PropUmbrellaButton?.onClick.AddListener(() => SelectProp(InteractivePropKind.Umbrella));

            rp.AnchorDeskButton?.onClick.AddListener(() => SelectRoomAnchor(RoomAnchorKind.Desk));
            rp.AnchorSofaButton?.onClick.AddListener(() => SelectRoomAnchor(RoomAnchorKind.Sofa));
            rp.AnchorWindowButton?.onClick.AddListener(() => SelectRoomAnchor(RoomAnchorKind.Window));
            rp.AnchorBalconyButton?.onClick.AddListener(() => SelectRoomAnchor(RoomAnchorKind.Balcony));
            rp.AnchorCloseButton?.onClick.AddListener(() => SelectRoomAnchor(RoomAnchorKind.CloseUp));
        }

        public void SelectProp(InteractivePropKind kind)
        {
            _ctx?.ResetPointerIdle();
            if (_ctx?.Bridge != null)
            {
                if (kind != InteractivePropKind.None && _ctx.Bridge.ActiveInteractiveProp == kind)
                {
                    _ctx.Bridge.ReleaseInteractiveProp();
                }
                else
                {
                    _ctx.Bridge.BeginPropHandOff(kind);
                }
                _lastObservedProp = _ctx.Bridge.ActiveInteractiveProp;
            }
            else
            {
                _lastObservedProp = (_lastObservedProp == kind) ? InteractivePropKind.None : kind;
            }
            ApplyVisualState(_activeMode);
        }

        public void SelectRoomAnchor(RoomAnchorKind anchor)
        {
            _ctx?.ResetPointerIdle();
            if (_ctx?.Bridge != null)
            {
                _ctx.Bridge.TryWalkToRoomAnchor(anchor);
                _lastObservedAnchor = _ctx.Bridge.RoomNavigationController.TargetAnchor;
            }
            else
            {
                _lastObservedAnchor = anchor;
            }
            ApplyVisualState(_activeMode);
        }

        public void SyncStateTick(DesktopWorkspaceMode activeMode)
        {
            if (_ctx?.Bridge == null) return;
            InteractivePropKind prop = _ctx.Bridge.ActiveInteractiveProp;
            RoomAnchorKind anchor = _ctx.Bridge.IsWalkingBetweenAnchors
                ? _ctx.Bridge.RoomNavigationController.TargetAnchor
                : _ctx.Bridge.CurrentRoomAnchor;
            bool showProp = ComputeShouldShowPropBar(activeMode, prop);
            bool showAnchor = ComputeShouldShowAnchorBar(activeMode);

            if (prop != _lastObservedProp ||
                anchor != _lastObservedAnchor ||
                showProp != _lastShouldShowPropBar ||
                showAnchor != _lastShouldShowAnchorBar)
            {
                _lastObservedProp = prop;
                _lastObservedAnchor = anchor;
                _lastShouldShowPropBar = showProp;
                _lastShouldShowAnchorBar = showAnchor;
                ApplyVisualState(activeMode);
            }
        }

        public void ApplyVisualState(DesktopWorkspaceMode activeMode)
        {
            _activeMode = activeMode;
            InteractiveRoomAndPropsView rp = _ctx?.View?.InteractiveRoomPropsView;
            if (rp == null) return;

            InteractivePropKind activeProp = _ctx.Bridge != null ? _ctx.Bridge.ActiveInteractiveProp : _lastObservedProp;
            RoomAnchorKind activeAnchor = _ctx.Bridge != null
                ? (_ctx.Bridge.IsWalkingBetweenAnchors ? _ctx.Bridge.RoomNavigationController.TargetAnchor : _ctx.Bridge.CurrentRoomAnchor)
                : _lastObservedAnchor;

            bool showProp = ComputeShouldShowPropBar(activeMode, activeProp);
            bool showAnchor = ComputeShouldShowAnchorBar(activeMode);
            _lastObservedProp = activeProp;
            _lastObservedAnchor = activeAnchor;
            _lastShouldShowPropBar = showProp;
            _lastShouldShowAnchorBar = showAnchor;

            if (rp.PropBarRoot != null)
            {
                rp.PropBarRoot.SetActive(showProp);
                StylePill(rp.PropTeaButton, rp.PropTeaLabel, activeProp == InteractivePropKind.TeaCup, DesktopUiTheme.AccentAmber);
                StylePill(rp.PropSnackButton, rp.PropSnackLabel, activeProp == InteractivePropKind.Snack, DesktopUiTheme.AccentEmerald);
                StylePill(rp.PropPlushButton, rp.PropPlushLabel, activeProp == InteractivePropKind.Plushie, DesktopUiTheme.AccentRose);
                StylePill(rp.PropBookButton, rp.PropBookLabel, activeProp == InteractivePropKind.Notebook, DesktopUiTheme.AccentCyan);
                StylePill(rp.PropUmbrellaButton, rp.PropUmbrellaLabel, activeProp == InteractivePropKind.Umbrella, DesktopUiTheme.AccentCyan);
            }

            if (rp.RoomAnchorBarRoot != null)
            {
                rp.RoomAnchorBarRoot.SetActive(showAnchor);
                StylePill(rp.AnchorDeskButton, rp.AnchorDeskLabel, activeAnchor == RoomAnchorKind.Desk, DesktopUiTheme.AccentCyan);
                StylePill(rp.AnchorSofaButton, rp.AnchorSofaLabel, activeAnchor == RoomAnchorKind.Sofa, DesktopUiTheme.AccentAmber);
                StylePill(rp.AnchorWindowButton, rp.AnchorWindowLabel, activeAnchor == RoomAnchorKind.Window, DesktopUiTheme.AccentCyan);
                StylePill(rp.AnchorBalconyButton, rp.AnchorBalconyLabel, activeAnchor == RoomAnchorKind.Balcony, DesktopUiTheme.AccentRose);
                StylePill(rp.AnchorCloseButton, rp.AnchorCloseLabel, activeAnchor == RoomAnchorKind.CloseUp, DesktopUiTheme.AccentEmerald);
            }
        }

        private bool ComputeShouldShowPropBar(DesktopWorkspaceMode activeMode, InteractivePropKind activeProp)
        {
            if (IsBlockedByModeOrDrawer()) return false;
            bool isOverlay = (_ctx.Bridge != null && _ctx.Bridge.IsDesktopOverlayMode) ||
                             (_ctx.WindowController != null && _ctx.WindowController.CurrentMode == DesktopWindowMode.Overlay);
            return !isOverlay && activeMode == DesktopWorkspaceMode.Companion;
        }

        private bool ComputeShouldShowAnchorBar(DesktopWorkspaceMode activeMode)
        {
            if (IsBlockedByModeOrDrawer()) return false;
            bool isOverlay = (_ctx.Bridge != null && _ctx.Bridge.IsDesktopOverlayMode) ||
                             (_ctx.WindowController != null && _ctx.WindowController.CurrentMode == DesktopWindowMode.Overlay);
            return !isOverlay && activeMode == DesktopWorkspaceMode.Companion;
        }

        private bool IsBlockedByModeOrDrawer()
        {
            bool danceRunning = _ctx.Bridge?.DanceController?.IsDanceActive == true ||
                                _ctx.Bridge?.IsGroupDanceActive == true ||
                                _ctx.Bridge?.IsRhythmCheerActive == true ||
                                _ctx.RosterService?.IsGroupDanceActive == true;
            bool asmrRunning = _ctx.Bridge?.IsAsmrHeadRestActive == true;
            bool storyActive = _ctx.StoryController != null && _ctx.StoryController.IsStoryActive;
            bool drawerOpen = _ctx.ActiveDrawer != ActiveDrawer.None ||
                              (_ctx.View?.CozyActivitiesView?.DrawerRoot != null && _ctx.View.CozyActivitiesView.DrawerRoot.activeSelf);
            return danceRunning || asmrRunning || storyActive || drawerOpen;
        }

        public void Dispose()
        {
            _ctx = null;
        }

        private static void StylePill(Button btn, TextMeshProUGUI lbl, bool selected, Color activeAccent)
        {
            Image img = btn != null ? btn.GetComponent<Image>() : null;
            if (img != null) img.color = selected ? DesktopUiTheme.ButtonSelectedBg : DesktopUiTheme.ButtonBg;
            if (lbl != null)
            {
                lbl.color = selected ? activeAccent : DesktopUiTheme.TextMuted;
                lbl.fontStyle = selected ? FontStyles.Bold : FontStyles.Normal;
            }
        }
    }
}
