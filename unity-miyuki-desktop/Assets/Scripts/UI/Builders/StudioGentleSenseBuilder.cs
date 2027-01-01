using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Strongly-typed UI references for Feature #23 (F4) Gentle Sense Fatigue Guardian card inside
    /// Settings -> Voice &amp; Desktop tab. Attached on <see cref="VisualLabUiView"/> so
    /// <see cref="DesktopUiView"/> gains zero lines.
    /// </summary>
    public sealed class GentleSenseUiView
    {
        public GameObject CardRoot;
        public TextMeshProUGUI StatusText;
        public Toggle MasterOptInToggle;
        public Toggle VocalProsodyToggle;
        public Toggle CadenceTimestampsToggle;
        public Toggle FeedMoodWeatherToggle;
        public Toggle GentleNudgesToggle;
        public readonly Dictionary<GentleSenseSensitivityProfile, Button> ProfileButtons =
            new Dictionary<GentleSenseSensitivityProfile, Button>();
        public Button PurgeRamButton;
        public Button CalibrateButton;
        public Button WhyToggleButton;
        public TextMeshProUGUI WhyToggleLabel;
        public GameObject WhyInspectorRoot;
        public TextMeshProUGUI WhySummaryText;
        public TextMeshProUGUI WhyFactorsText;
    }

    /// <summary>
    /// Builds the compact glassmorphic F4 Gentle Sense card inside Settings -> Voice &amp; Desktop tab.
    /// Zero native interop; strictly uGUI + TMP SDF.
    /// </summary>
    internal static class StudioGentleSenseBuilder
    {
        private static readonly (string label, GentleSenseSensitivityProfile profile)[] ProfileEntries =
        {
            ("Standard", GentleSenseSensitivityProfile.Standard),
            ("Wide (ND)", GentleSenseSensitivityProfile.WideCadence),
            ("Quiet", GentleSenseSensitivityProfile.QuietMinimal)
        };

        internal static void BuildGentleSenseSection(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || view == null) return;
            view.VisualLabView ??= new VisualLabUiView();
            var ui = new GentleSenseUiView();
            view.VisualLabView.GentleSenseView = ui;

            Image card = UiBuilderPrimitives.CreateFeatureCard(
                "F4GentleSenseCard", parent, theme, DesktopUiTheme.AccentAmber);
            ui.CardRoot = card.gameObject;
            Transform root = card.transform;

            UiBuilderPrimitives.CreateHeaderActionRow(
                "GentleHeaderRow", root, theme,
                "GentleHeader", "F4 Gentle Sense • Local DSP", DesktopUiTheme.AccentAmber,
                "GentlePurgeRamBtn", "Purge RAM", DesktopUiTheme.AccentRose, 74f,
                out ui.PurgeRamButton, out _,
                rowSpacing: 4f, rowHeight: 20f, titleFontSize: 10.5f, buttonFontSize: 8.8f);

            ui.StatusText = UiBuilderPrimitives.CreateWrappedText(
                "GentleStatusText", root, theme, "Off (Opt-In Required • 0 Telemetry)", 9.3f, DesktopUiTheme.TextPrimary, FontStyles.Bold);
            ui.MasterOptInToggle = DesktopUiTheme.CreateToggle(
                "GentleMasterOptInToggle", root, theme, "Enable Gentle Sense (RAM-Only Opt-In)", 9.8f, false);

            UiBuilderPrimitives.CreateSectionHeader(
                "GentleKillSwitchesHeader", root, theme, "Per-Signal Kill Switches", DesktopUiTheme.TextMuted, 8.8f);
            ui.VocalProsodyToggle = DesktopUiTheme.CreateToggle("GentleVocalToggle", root, theme, "Vocal Prosody Pitch/RMS (No Audio)", 9.2f, true);
            ui.CadenceTimestampsToggle = DesktopUiTheme.CreateToggle("GentleCadenceToggle", root, theme, "Burst/Pause Timestamps (0 Keystrokes)", 9.2f, true);
            ui.FeedMoodWeatherToggle = DesktopUiTheme.CreateToggle("GentleMoodFeedToggle", root, theme, "Feed C14 Mood Weather & Warmth", 9.2f, true);
            ui.GentleNudgesToggle = DesktopUiTheme.CreateToggle("GentleNudgesToggle", root, theme, "Gentle Break Suggestions", 9.2f, true);

            RectTransform profRow = DesktopUiTheme.CreateRow("GentleProfileRow", root, 3f, 22f);
            ui.ProfileButtons.Clear();
            UiBuilderPrimitives.PopulateChipRow(
                profRow, theme, ProfileEntries, "GentleProf_", DesktopUiTheme.TextPrimary, 8.8f, 22f, ui.ProfileButtons);

            RectTransform actionRow = DesktopUiTheme.CreateRow("GentleActionRow", root, 4f, 22f);
            ui.WhyToggleButton = UiBuilderPrimitives.CreateFlexButton(
                "GentleWhyBtn", actionRow, theme, "Why did you notice? [+]",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 8.8f, 22f, out ui.WhyToggleLabel);
            ui.CalibrateButton = DesktopUiTheme.CreateButton(
                "GentleCalibrateBtn", actionRow, theme, "Calibrate",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 8.8f, 68f, 22f, true, out _);

            Image inspectorPanel = UiBuilderPrimitives.CreateFeatureCard(
                "GentleWhyInspector", root, theme, DesktopUiTheme.BorderCyan,
                spacing: 3f, padH: 6, padV: 5, bgColor: DesktopUiTheme.InputBg);
            ui.WhyInspectorRoot = inspectorPanel.gameObject;

            ui.WhySummaryText = UiBuilderPrimitives.CreateWrappedText(
                "GentleWhySummary", inspectorPanel.transform, theme,
                "Gentle Sense is OFF (opt-in required). Zero vocal or cadence telemetry active.",
                8.8f, DesktopUiTheme.AccentCyan, alignment: TextAlignmentOptions.TopLeft);
            ui.WhyFactorsText = UiBuilderPrimitives.CreateWrappedText(
                "GentleWhyFactors", inspectorPanel.transform, theme,
                "Factors: Vocal 0% • Cadence 0% • Session 0% • Night 0% (RAM: 0v / 0c)",
                8.6f, DesktopUiTheme.TextMuted, alignment: TextAlignmentOptions.TopLeft);
            ui.WhyInspectorRoot.SetActive(false);

            UiBuilderPrimitives.CreateWrappedText(
                "GentleNonDiagnosticNotice", root, theme, GentleSenseSolver.NonDiagnosticNotice,
                8.3f, DesktopUiTheme.TextMuted, FontStyles.Italic, TextAlignmentOptions.TopLeft);
        }
    }
}
