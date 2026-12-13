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
                parent, theme, "RosterAndGroupModal", 404f, 456f, 10f, 5f, out GameObject rootGo);
            v.Root = rootGo;
            v.Rect = rt;

            RectTransform header = DesktopUiTheme.CreateRow("Header", rt, 6f, 22f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                "Title", header, theme, "Squad & Group Room", 13f, DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold, materialPreset: theme.SdfShadowPresetMaterial);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.CloseButton = DesktopUiTheme.CreateButton("CloseBtn", header, theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 11f, 24f, 22f, true, out _);

            v.StatusText = DesktopUiTheme.CreateText("SquadStatus", rt, theme, "Mode: Solo  |  Dancers: 2", 10f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            v.StatusText.gameObject.AddComponent<LayoutElement>().preferredHeight = 15f;

            // Roster Vault actions & card list
            RectTransform rosterHdrRow = DesktopUiTheme.CreateRow("RosterHdrRow", rt, 4f, 22f);
            TextMeshProUGUI rosterHdr = DesktopUiTheme.CreateText("RosterHdr", rosterHdrRow, theme, "Roster Vault", 11f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            rosterHdr.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.AddCloneButton = DesktopUiTheme.CreateButton("AddCloneBtn", rosterHdrRow, theme, "+ Mixed Clone", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentRose, 9.5f, 98f, 21f, false, out _);
            v.ImportVrmButton = DesktopUiTheme.CreateButton("ImportVrmBtn", rosterHdrRow, theme, "+ Import .vrm", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 9.5f, 94f, 21f, false, out _);

            ScrollRect rosterScroll = DesktopUiTheme.CreateScrollView("RosterCardsScroll", rt, theme, DesktopUiTheme.InputBg, out v.RosterCardsContent);
            LayoutElement scrollLe = rosterScroll.gameObject.AddComponent<LayoutElement>();
            scrollLe.flexibleHeight = 1f;
            scrollLe.minHeight = 96f;

            // Group Dance section
            DesktopUiTheme.CreateText("GroupDanceHdr", rt, theme, "Group Dance Formation & Sync", 11f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.CreateStepperRow(rt, theme, "Dancers (2-5)", out v.SquadMinusButton, out v.SquadCountText, out v.SquadPlusButton);
            UiBuilderPrimitives.AddButtonRows(rt, theme, new[]
            {
                ("Duo", "Duo"),
                ("Triangle", "Triangle"),
                ("V-Shape", "VShape"),
                ("Diamond", "Diamond"),
                ("Line-5", "Line5")
            }, 5, DesktopUiTheme.TextPrimary, v.FormationButtons);

            UiBuilderPrimitives.AddButtonRows(rt, theme, new[]
            {
                ("Unison", "Unison"),
                ("Mirror", "Mirror"),
                ("Canon Wave", "CanonWave")
            }, 3, DesktopUiTheme.AccentCyan, v.SyncButtons);

            UiBuilderPrimitives.CreateStepperRow(rt, theme, "Canon Beat Lag", out v.CanonLagMinusButton, out v.CanonLagText, out v.CanonLagPlusButton);

            RectTransform camDanceRow = DesktopUiTheme.CreateRow("CamDanceRow", rt, 4f, 24f);
            Button wideBtn = DesktopUiTheme.CreateButton("CamWideBtn", camDanceRow, theme, "Wide", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.TextPrimary, 9.5f, 56f, 23f, false, out _);
            Button soloBtn = DesktopUiTheme.CreateButton("CamSoloBtn", camDanceRow, theme, "Soloist Cuts", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 9.5f, 76f, 23f, false, out _);
            v.CameraModeButtons["WideFormation"] = wideBtn;
            v.CameraModeButtons["AutoSoloistCuts"] = soloBtn;
            v.GroupDanceToggleButton = DesktopUiTheme.CreateButton("GroupDanceBtn", camDanceRow, theme, "Start Group Dance", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10f, null, 23f, true, out v.GroupDanceToggleLabel);
            v.GroupDanceToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            // Shared-Room Co-Presence & Group Banter
            DesktopUiTheme.CreateText("SharedRoomHdr", rt, theme, "Shared-Room Co-Presence & Banter", 11f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            RectTransform banterRow = DesktopUiTheme.CreateRow("BanterRow", rt, 6f, 25f);
            v.GroupChatToggleButton = DesktopUiTheme.CreateButton("GroupChatBtn", banterRow, theme, "Group Chat: On", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 10f, null, 24f, false, out v.GroupChatToggleLabel);
            v.GroupChatToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            v.CoPresenceToggleButton = DesktopUiTheme.CreateButton("CoPresenceBtn", banterRow, theme, "Start Co-Presence", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 10f, null, 24f, true, out v.CoPresenceToggleLabel);
            v.CoPresenceToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            v.FeedbackText = DesktopUiTheme.CreateText("Feedback", rt, theme, string.Empty, 9.5f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, wrap: true);
            v.FeedbackText.gameObject.AddComponent<LayoutElement>().preferredHeight = 14f;

            view.RosterGroupModalRoot = rootGo;
            view.RosterGroupModalRect = rt;
            view.RosterGroupView = v;
        }
    }
}
