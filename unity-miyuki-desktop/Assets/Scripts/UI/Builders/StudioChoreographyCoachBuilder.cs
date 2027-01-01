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
    /// Creative Studio Tab 1, and floating Showdown HUD pill. Zero native interop.
    /// </summary>
    internal static class StudioChoreographyCoachBuilder
    {
        internal static ChoreographyCoachUiView BuildModeSwitcher(
            Transform tabWebcamRoot,
            DesktopUiThemeResources theme,
            out RectTransform webcamPracticeSubBodyRoot)
        {
            var cv = new ChoreographyCoachUiView();

            UiBuilderPrimitives.CreateTwoModeSwitcher(
                "TabWebcamModeSwitcher", tabWebcamRoot, theme,
                "ModeWebcamPracticeBtn", "Webcam & Practice",
                "ModeShowdownCoachBtn", "Showdown Coach",
                DesktopUiTheme.AccentAmber, 24f, 24f, 9.5f,
                out cv.ModeWebcamPracticeButton, out cv.ModeShowdownCoachButton,
                leftFlex: 1.0f, rightFlex: 1.05f);

            webcamPracticeSubBodyRoot = DesktopUiTheme.CreateColumn("WebcamPracticeSubBody", tabWebcamRoot, 5f);
            UiBuilderPrimitives.GetOrAddLayoutElement(webcamPracticeSubBodyRoot.gameObject).flexibleHeight = 1f;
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
            UiBuilderPrimitives.GetOrAddLayoutElement(outerScroll.gameObject).flexibleHeight = 1f;
            Image scrollBg = outerScroll.GetComponent<Image>();
            if (scrollBg != null) scrollBg.color = new Color(0f, 0f, 0f, 0f);

            Image privacyCard = DesktopUiTheme.CreatePanel(
                "CoachPrivacyCard", content, theme.RoundedPanelSprite,
                new Color(0.08f, 0.16f, 0.22f, 0.92f), theme.RoundedBorderSprite, DesktopUiTheme.AccentEmerald, raycastTarget: false);
            privacyCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;
            TextMeshProUGUI privacyTxt = DesktopUiTheme.CreateText(
                "CoachPrivacyTxt", privacyCard.transform, theme,
                "RAM-Only Webcam Scoring • Zero Camera Frames Saved",
                9.0f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.Center, FontStyles.Bold);
            DesktopUiTheme.StretchFill(privacyTxt.rectTransform, 6f, 2f);

            RectTransform actionRow = DesktopUiTheme.CreateRow("CoachActionRow", content, 6f, 27f);
            cv.StartStopShowdownButton = UiBuilderPrimitives.CreateFlexButton(
                "CoachStartStopBtn", actionRow, theme, "Start Showdown Coach",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 10f, 26f, out cv.StartStopShowdownLabel);
            cv.MirrorToggleButton = DesktopUiTheme.CreateButton(
                "CoachMirrorBtn", actionRow, theme, "Mirror: On",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.5f, 84f, 26f, pill: true, out cv.MirrorToggleLabel);

            UiBuilderPrimitives.CreateSectionHeader("CoachRoutineHdr", content, theme, "Showdown Routine", DesktopUiTheme.AccentCyan, 9.8f);
            UiBuilderPrimitives.AddButtonRows(content, theme, new[]
            {
                ("Cozy Pop", MiyukiDanceController.CozyPopGrooveId),
                ("Crystal Idol", MiyukiDanceController.CrystalIdolStepId),
                ("Mellow Sway", MiyukiDanceController.MellowSwayId)
            }, 3, DesktopUiTheme.TextPrimary, cv.RoutineButtons);

            UiBuilderPrimitives.CreateStepperRow(
                content, theme, "Webcam Latency Offset",
                out cv.LatencyMinusButton, out cv.LatencyValueText, out cv.LatencyPlusButton);
            cv.LatencyValueText.text = "0 ms";

            Image liveCard = UiBuilderPrimitives.CreateFeatureCard(
                "CoachLiveCard", content, theme, DesktopUiTheme.AccentAmber,
                bgColor: new Color(0.09f, 0.13f, 0.24f, 0.94f));
            cv.LiveJudgmentText = DesktopUiTheme.CreateText(
                "CoachLiveJudgment", liveCard.transform, theme, "READY • 0% Accuracy • Combo x0",
                11.0f, DesktopUiTheme.AccentAmber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, tabularNumerals: true);
            cv.LiveScoreSummaryText = DesktopUiTheme.CreateText(
                "CoachLiveScore", liveCard.transform, theme, "Score: 0 • Perfect 0 • Great 0 • Good 0 • Miss 0",
                9.2f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, tabularNumerals: true);
            cv.LiveHintText = UiBuilderPrimitives.CreateWrappedText(
                "CoachLiveHint", liveCard.transform, theme,
                "Press Start Showdown and mirror Miyuki's upper-body rhythm!", 9.4f, DesktopUiTheme.AccentCyan);

            Image bestCard = UiBuilderPrimitives.CreateFeatureCard(
                "CoachBestCard", content, theme, DesktopUiTheme.BorderSubtle, spacing: 3f);
            UiBuilderPrimitives.CreateSectionHeader("CoachBestHdr", bestCard.transform, theme, "Synced Showdown Personal Bests", DesktopUiTheme.AccentRose, 9.6f);
            cv.PersonalBestsText = UiBuilderPrimitives.CreateWrappedText(
                "CoachBestBody", bestCard.transform, theme, "No Showdown sessions completed yet.",
                8.9f, DesktopUiTheme.TextPrimary, alignment: TextAlignmentOptions.TopLeft, tabularNumerals: true);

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
            Image hud = StudioHudLayoutHelper.CreateAnchoredFrostedPanel(
                "ChoreographyShowdownHud", hudParent, theme, new Vector2(0f, 1f),
                new Vector2(18f, -162f), new Vector2(322f, 66f),
                cornerRadius: 16f, blurRadius: 5f,
                frostTint: new Color(0.07f, 0.11f, 0.22f, 0.92f),
                borderColor: DesktopUiTheme.AccentAmber,
                raycastTarget: true, blockAvatarDrag: false);

            RectTransform rt = hud.rectTransform;
            UiBuilderPrimitives.ConfigureVerticalLayout(hud.gameObject, 2f, new RectOffset(10, 10, 5, 5));

            cv.ShowdownHudTitleText = UiBuilderPrimitives.CreateHeaderActionRow(
                "HudTopRow", rt, theme,
                "HudTitle", "SHOWDOWN COACH • Crystal Idol Step", DesktopUiTheme.AccentCyan,
                "HudStopBtn", "Stop", DesktopUiTheme.AccentDanger, 44f,
                out cv.ShowdownHudStopButton, out _,
                rowSpacing: 6f, rowHeight: 20f, titleFontSize: 9.2f, buttonFontSize: 8.8f, buttonHeight: 18f);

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
