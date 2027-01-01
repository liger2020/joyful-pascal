using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    public sealed class RosterGroupModalView
    {
        public GameObject Root;
        public RectTransform Rect;
        public Button CloseButton;
        public Button TabSquadRoomButton;
        public Button TabLiveConcertButton;
        public GameObject SquadRoomTabBody;
        public LiveConcertUiView LiveConcertView;
        public TextMeshProUGUI StatusText;
        public Button AddCloneButton;
        public Button ImportVrmButton;
        public RectTransform RosterCardsContent;
        public Button SquadMinusButton;
        public TextMeshProUGUI SquadCountText;
        public Button SquadPlusButton;
        public readonly Dictionary<string, Button> FormationButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Button> SyncButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public Button CanonLagMinusButton;
        public TextMeshProUGUI CanonLagText;
        public Button CanonLagPlusButton;
        public readonly Dictionary<string, Button> CameraModeButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public Button GroupDanceToggleButton;
        public TextMeshProUGUI GroupDanceToggleLabel;
        public Button GroupChatToggleButton;
        public TextMeshProUGUI GroupChatToggleLabel;
        public Button CoPresenceToggleButton;
        public TextMeshProUGUI CoPresenceToggleLabel;
        public TextMeshProUGUI FeedbackText;
    }

    /// <summary>
    /// Builds the Frosted-Glass Squad &amp; Shared-Room Group Chat / Dance Modal.
    /// </summary>
    internal static class StudioRosterAndGroupBuilder
    {
        internal static void BuildRosterAndGroupModal(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || theme == null || view == null) return;

            var v = new RosterGroupModalView();
            RectTransform rt = UiBuilderPrimitives.CreateStudioRightModal(
                parent, theme, "RosterAndGroupModal", 404f, 504f, 10f, 5f, out GameObject rootGo);
            v.Root = rootGo;
            v.Rect = rt;
            UiBuilderPrimitives.CreateModalHeader(rt, theme, "Squad, Room & Live Concert", out v.CloseButton, rowHeight: 22f, titleFontSize: 12.5f);

            UiBuilderPrimitives.CreateTwoModeSwitcher(
                "RosterModalTabs", rt, theme,
                "TabSquadRoomBtn", "Squad & Room",
                "TabLiveConcertBtn", "Live Concert",
                DesktopUiTheme.TextMuted, 22f, 21f, 9.5f,
                out v.TabSquadRoomButton, out v.TabLiveConcertButton, rowSpacing: 5f);

            RectTransform squadBody = DesktopUiTheme.CreateColumn("SquadRoomTabBody", rt, 4f);
            UiBuilderPrimitives.GetOrAddLayoutElement(squadBody.gameObject).flexibleHeight = 1f;
            v.SquadRoomTabBody = squadBody.gameObject;

            v.StatusText = UiBuilderPrimitives.CreateSectionHeader("SquadStatus", squadBody, theme, "Mode: Solo  |  Dancers: 2", DesktopUiTheme.AccentCyan, 10f, preferredHeight: 15f);

            RectTransform rosterHdrRow = DesktopUiTheme.CreateRow("RosterHdrRow", squadBody, 4f, 22f);
            TextMeshProUGUI rosterHdr = UiBuilderPrimitives.CreateSectionHeader("RosterHdr", rosterHdrRow, theme, "Roster Vault", DesktopUiTheme.AccentCyan, 11f);
            UiBuilderPrimitives.GetOrAddLayoutElement(rosterHdr.gameObject).flexibleWidth = 1f;
            v.AddCloneButton = DesktopUiTheme.CreateButton("AddCloneBtn", rosterHdrRow, theme, "+ Mixed Clone", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentRose, 9.5f, 98f, 21f, false, out _);
            v.ImportVrmButton = DesktopUiTheme.CreateButton("ImportVrmBtn", rosterHdrRow, theme, "+ Import .vrm", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 9.5f, 94f, 21f, false, out _);

            ScrollRect rosterScroll = DesktopUiTheme.CreateScrollView("RosterCardsScroll", squadBody, theme, DesktopUiTheme.InputBg, out v.RosterCardsContent);
            LayoutElement scrollLe = UiBuilderPrimitives.GetOrAddLayoutElement(rosterScroll.gameObject);
            scrollLe.flexibleHeight = 1f;
            scrollLe.minHeight = 96f;

            UiBuilderPrimitives.CreateSectionHeader("GroupDanceHdr", squadBody, theme, "Group Dance Formation & Sync", DesktopUiTheme.AccentRose, 11f);
            UiBuilderPrimitives.CreateStepperRow(squadBody, theme, "Dancers (2-5)", out v.SquadMinusButton, out v.SquadCountText, out v.SquadPlusButton);
            UiBuilderPrimitives.AddButtonRows(squadBody, theme, new[]
            {
                ("Duo", "Duo"), ("Triangle", "Triangle"), ("V-Shape", "VShape"), ("Diamond", "Diamond"), ("Line-5", "Line5")
            }, 5, DesktopUiTheme.TextPrimary, v.FormationButtons);

            UiBuilderPrimitives.AddButtonRows(squadBody, theme, new[]
            {
                ("Unison", "Unison"), ("Mirror", "Mirror"), ("Canon Wave", "CanonWave")
            }, 3, DesktopUiTheme.AccentCyan, v.SyncButtons);

            UiBuilderPrimitives.CreateStepperRow(squadBody, theme, "Canon Beat Lag", out v.CanonLagMinusButton, out v.CanonLagText, out v.CanonLagPlusButton);

            RectTransform camDanceRow = DesktopUiTheme.CreateRow("CamDanceRow", squadBody, 4f, 24f);
            v.CameraModeButtons["WideFormation"] = DesktopUiTheme.CreateButton("CamWideBtn", camDanceRow, theme, "Wide", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.TextPrimary, 9.5f, 56f, 23f, false, out _);
            v.CameraModeButtons["AutoSoloistCuts"] = DesktopUiTheme.CreateButton("CamSoloBtn", camDanceRow, theme, "Soloist Cuts", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.5f, 76f, 23f, false, out _);
            v.GroupDanceToggleButton = UiBuilderPrimitives.CreateFlexButton("GroupDanceBtn", camDanceRow, theme, "Start Group Dance", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10f, 23f, out v.GroupDanceToggleLabel);

            UiBuilderPrimitives.CreateSectionHeader("SharedRoomHdr", squadBody, theme, "Shared-Room Co-Presence & Banter", DesktopUiTheme.AccentEmerald, 11f);
            RectTransform banterRow = DesktopUiTheme.CreateRow("BanterRow", squadBody, 6f, 25f);
            v.GroupChatToggleButton = UiBuilderPrimitives.CreateFlexButton("GroupChatBtn", banterRow, theme, "Group Chat: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, 24f, out v.GroupChatToggleLabel, pill: false);
            v.CoPresenceToggleButton = UiBuilderPrimitives.CreateFlexButton("CoPresenceBtn", banterRow, theme, "Start Co-Presence", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, 24f, out v.CoPresenceToggleLabel);

            StudioLiveConcertBuilder.BuildLiveConcertTab(rt, theme, v);

            v.FeedbackText = UiBuilderPrimitives.CreateWrappedText("Feedback", rt, theme, string.Empty, 9.5f, DesktopUiTheme.TextMuted);
            UiBuilderPrimitives.GetOrAddLayoutElement(v.FeedbackText.gameObject).preferredHeight = 14f;

            view.RosterGroupModalRoot = rootGo;
            view.RosterGroupModalRect = rt;
            view.RosterGroupView = v;
        }
    }
}
