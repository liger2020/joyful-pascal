using System;
using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Nested UI view bindings for Roadmap #18 (C7) Live Webcam Choreography Coach &amp; Rhythm Showdown,
    /// mounted inside Creative Studio Tab 1 (Webcam &amp; Practice | Showdown Coach) plus a compact
    /// floating Showdown HUD overlay when active. Keeps DesktopUiView.cs untouched.
    /// </summary>
    public sealed class ChoreographyCoachUiView
    {
        public Button ModeWebcamPracticeButton;
        public Button ModeShowdownCoachButton;
        public GameObject WebcamPracticeSubBodyRoot;
        public GameObject ShowdownCoachSubBodyRoot;

        public Button StartStopShowdownButton;
        public TextMeshProUGUI StartStopShowdownLabel;
        public Button MirrorToggleButton;
        public TextMeshProUGUI MirrorToggleLabel;
        public readonly Dictionary<string, Button> RoutineButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);

        public Button LatencyMinusButton;
        public TextMeshProUGUI LatencyValueText;
        public Button LatencyPlusButton;

        public TextMeshProUGUI LiveScoreSummaryText;
        public TextMeshProUGUI LiveJudgmentText;
        public TextMeshProUGUI LiveHintText;
        public TextMeshProUGUI PersonalBestsText;

        // Floating Studio Showdown HUD Pill (shown while Showdown Coach is active)
        public GameObject ShowdownHudRoot;
        public TextMeshProUGUI ShowdownHudTitleText;
        public TextMeshProUGUI ShowdownHudJudgmentText;
        public TextMeshProUGUI ShowdownHudHintText;
        public Button ShowdownHudStopButton;
        public Button DanceBarOpenCoachButton;
    }

    /// <summary>
    /// Builds the C7 Choreography Coach &amp; Rhythm Showdown mode switcher, scrollable panel inside
    /// Creative Studio Tab 1, and floating Showdown HUD pill. Zero Win32 P/Invoke.
    /// </summary>
    internal static class StudioChoreographyCoachBuilder
    {
        internal static ChoreographyCoachUiView BuildModeSwitcher(
            Transform tabWebcamRoot,
            DesktopUiThemeResources theme,
            out RectTransform webcamPracticeSubBodyRoot)
        {
            var cv = new ChoreographyCoachUiView();

            RectTransform switchRow = DesktopUiTheme.CreateRow("TabWebcamModeSwitcher", tabWebcamRoot, 4f, 24f);
            cv.ModeWebcamPracticeButton = DesktopUiTheme.CreateButton(
                "ModeWebcamPracticeBtn", switchRow, theme, "Webcam & Practice",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.5f, null, 24f, pill: true, out _);
            cv.ModeWebcamPracticeButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.0f;

            cv.ModeShowdownCoachButton = DesktopUiTheme.CreateButton(
                "ModeShowdownCoachBtn", switchRow, theme, "Showdown Coach",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.5f, null, 24f, pill: true, out _);
            cv.ModeShowdownCoachButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.05f;

            webcamPracticeSubBodyRoot = DesktopUiTheme.CreateColumn("WebcamPracticeSubBody", tabWebcamRoot, 5f);
            webcamPracticeSubBodyRoot.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            cv.WebcamPracticeSubBodyRoot = webcamPracticeSubBodyRoot.gameObject;
            return cv;
        }

        internal static void BuildCoachSubBody(
            Transform tabWebcamRoot,
            DesktopUiThemeResources theme,
            ChoreographyCoachUiView cv)
        {
            if (tabWebcamRoot == null || theme == null || cv == null) return;

            ScrollRect outerScroll = DesktopUiTheme.CreateScrollView(
                "ChoreographyCoachScroll", tabWebcamRoot, theme, new Color(0f, 0f, 0f, 0f), out RectTransform content);
            outerScroll.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            Image scrollBg = outerScroll.GetComponent<Image>();
            if (scrollBg != null) scrollBg.color = new Color(0f, 0f, 0f, 0f);

            // Privacy & RAM-Only notice
            Image privacyCard = DesktopUiTheme.CreatePanel(
                "CoachPrivacyCard", content, theme.RoundedPanelSprite,
                new Color(0.08f, 0.16f, 0.22f, 0.92f), theme.RoundedBorderSprite, DesktopUiTheme.AccentEmerald, raycastTarget: false);
            privacyCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;
            TextMeshProUGUI privacyTxt = DesktopUiTheme.CreateText(
                "CoachPrivacyTxt", privacyCard.transform, theme,
                "RAM-Only Webcam Scoring • Zero Camera Frames Saved",
                9.0f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.Center, FontStyles.Bold);
            DesktopUiTheme.StretchFill(privacyTxt.rectTransform, 6f, 2f);

            // Start / Stop + Mirror Toggle Row
            RectTransform actionRow = DesktopUiTheme.CreateRow("CoachActionRow", content, 6f, 27f);
            cv.StartStopShowdownButton = DesktopUiTheme.CreateButton(
                "CoachStartStopBtn", actionRow, theme, "Start Showdown Coach",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10f, null, 26f, pill: true, out cv.StartStopShowdownLabel);
            cv.StartStopShowdownButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            cv.MirrorToggleButton = DesktopUiTheme.CreateButton(
                "CoachMirrorBtn", actionRow, theme, "Mirror: On",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.5f, 84f, 26f, pill: true, out cv.MirrorToggleLabel);

            // Routine Selector Row
            DesktopUiTheme.CreateText("CoachRoutineHdr", content, theme, "Showdown Routine", 9.8f,
                DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            UiBuilderPrimitives.AddButtonRows(content, theme, new[]
            {
                ("Cozy Pop", MiyukiDanceController.CozyPopGrooveId),
                ("Crystal Idol", MiyukiDanceController.CrystalIdolStepId),
                ("Mellow Sway", MiyukiDanceController.MellowSwayId)
            }, 3, DesktopUiTheme.TextPrimary, cv.RoutineButtons);

            // Latency Offset Calibration (-250..+250 ms)
            UiBuilderPrimitives.CreateStepperRow(
                content, theme, "Webcam Latency Offset",
                out cv.LatencyMinusButton, out cv.LatencyValueText, out cv.LatencyPlusButton);
            cv.LatencyValueText.text = "0 ms";

            // Live Score / Judgment / Limb Hint Card
            Image liveCard = DesktopUiTheme.CreatePanel(
                "CoachLiveCard", content, theme.RoundedPanelSprite,
                new Color(0.09f, 0.13f, 0.24f, 0.94f), theme.RoundedBorderSprite, DesktopUiTheme.AccentAmber, raycastTarget: false);
            var liveVlg = liveCard.gameObject.AddComponent<VerticalLayoutGroup>();
            liveVlg.padding = new RectOffset(8, 8, 6, 6);
            liveVlg.spacing = 4f;
            liveVlg.childControlWidth = true;
            liveVlg.childControlHeight = true;
            liveVlg.childForceExpandWidth = true;
            liveVlg.childForceExpandHeight = false;

            cv.LiveJudgmentText = DesktopUiTheme.CreateText(
                "CoachLiveJudgment", liveCard.transform, theme,
                "READY • 0% Accuracy • Combo x0",
                11.0f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, tabularNumerals: true);
            cv.LiveScoreSummaryText = DesktopUiTheme.CreateText(
                "CoachLiveScore", liveCard.transform, theme,
                "Score: 0 • Perfect 0 • Great 0 • Good 0 • Miss 0",
                9.2f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, tabularNumerals: true);
            cv.LiveHintText = DesktopUiTheme.CreateText(
                "CoachLiveHint", liveCard.transform, theme,
                "Press Start Showdown and mirror Miyuki's upper-body rhythm!",
                9.4f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);

            // Personal Bests Card
            Image bestCard = DesktopUiTheme.CreatePanel(
                "CoachBestCard", content, theme.RoundedPanelSprite,
                DesktopUiTheme.PanelCardBg, theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            var bestVlg = bestCard.gameObject.AddComponent<VerticalLayoutGroup>();
            bestVlg.padding = new RectOffset(8, 8, 6, 6);
            bestVlg.spacing = 3f;
            bestVlg.childControlWidth = true;
            bestVlg.childControlHeight = true;
            bestVlg.childForceExpandWidth = true;
            bestVlg.childForceExpandHeight = false;

            DesktopUiTheme.CreateText(
                "CoachBestHdr", bestCard.transform, theme,
                "Synced Showdown Personal Bests", 9.6f, DesktopUiTheme.AccentRose,
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            cv.PersonalBestsText = DesktopUiTheme.CreateText(
                "CoachBestBody", bestCard.transform, theme,
                "No Showdown sessions completed yet.", 8.9f, DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft, FontStyles.Normal, wrap: true, tabularNumerals: true);

            outerScroll.gameObject.SetActive(false);
            cv.ShowdownCoachSubBodyRoot = outerScroll.gameObject;
        }

        internal static void BuildShowdownHudOverlay(
            RectTransform hudParent,
            DesktopUiThemeResources theme,
            ChoreographyCoachUiView cv)
        {
            if (hudParent == null || theme == null || cv == null) return;

            // Anchor cleanly at top-left below Pomodoro + quick pills so Miyuki's face, idol winks,
            // top-center Bond/Webcam badges, and the right-side Creative Studio modal stay 100% unobstructed.
            Image hud = DesktopUiTheme.CreateFrostedPanel(
                "ChoreographyShowdownHud", hudParent, theme,
                new Color(0.07f, 0.11f, 0.22f, 0.92f), DesktopUiTheme.AccentAmber,
                cornerRadius: 16f, blurRadius: 5f, raycastTarget: true, blockAvatarDrag: false);
            RectTransform rt = hud.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(18f, -162f);
            rt.sizeDelta = new Vector2(322f, 66f);

            var vlg = hud.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 5, 5);
            vlg.spacing = 2f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            RectTransform topRow = DesktopUiTheme.CreateRow("HudTopRow", rt, 6f, 20f);
            cv.ShowdownHudTitleText = DesktopUiTheme.CreateText(
                "HudTitle", topRow, theme, "SHOWDOWN COACH • Crystal Idol Step",
                9.2f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false);
            cv.ShowdownHudTitleText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            cv.ShowdownHudStopButton = DesktopUiTheme.CreateButton(
                "HudStopBtn", topRow, theme, "Stop",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 8.8f, 44f, 18f, pill: true, out _);

            cv.ShowdownHudJudgmentText = DesktopUiTheme.CreateText(
                "HudJudgment", rt, theme, "PERFECT! 96% • Score 1,240 • Combo x8",
                10.5f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false, tabularNumerals: true);
            cv.ShowdownHudHintText = DesktopUiTheme.CreateText(
                "HudHint", rt, theme, "Clean form! Keep the groove!",
                8.8f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: false);

            hud.gameObject.SetActive(false);
            cv.ShowdownHudRoot = hud.gameObject;
        }
    }
}
