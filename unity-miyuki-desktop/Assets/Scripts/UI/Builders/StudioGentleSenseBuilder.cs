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
        public TextMeshProUGUI NonDiagnosticNoticeText;
    }

    /// <summary>
    /// Builds the compact glassmorphic F4 Gentle Sense card inside Settings -> Voice &amp; Desktop tab.
    /// Zero Win32 P/Invoke; strictly uGUI + TMP SDF.
    /// </summary>
    internal static class StudioGentleSenseBuilder
    {
        internal static void BuildGentleSenseSection(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || view == null) return;
            if (view.VisualLabView == null)
            {
                view.VisualLabView = new VisualLabUiView();
            }

            var ui = new GentleSenseUiView();
            view.VisualLabView.GentleSenseView = ui;

            Image card = DesktopUiTheme.CreatePanel(
                "F4GentleSenseCard",
                parent,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.AccentAmber,
                raycastTarget: false);
            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            ui.CardRoot = card.gameObject;

            RectTransform hdr = DesktopUiTheme.CreateRow("GentleHeaderRow", card.transform, 4f, 20f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                "GentleHeader",
                hdr,
                theme,
                "F4 Gentle Sense • Local DSP",
                10.5f,
                DesktopUiTheme.AccentAmber,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            ui.PurgeRamButton = DesktopUiTheme.CreateButton(
                "GentlePurgeRamBtn",
                hdr,
                theme,
                "Purge RAM",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentRose,
                8.8f,
                74f,
                20f,
                true,
                out _);

            ui.StatusText = DesktopUiTheme.CreateText(
                "GentleStatusText",
                card.transform,
                theme,
                "Off (Opt-In Required • 0 Telemetry)",
                9.3f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                wrap: true);

            ui.MasterOptInToggle = DesktopUiTheme.CreateToggle(
                "GentleMasterOptInToggle",
                card.transform,
                theme,
                "Enable Gentle Sense (RAM-Only Opt-In)",
                9.8f,
                false);

            DesktopUiTheme.CreateText(
                "GentleKillSwitchesHeader",
                card.transform,
                theme,
                "Per-Signal Kill Switches",
                8.8f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);

            ui.VocalProsodyToggle = DesktopUiTheme.CreateToggle(
                "GentleVocalToggle",
                card.transform,
                theme,
                "Vocal Prosody Pitch/RMS (No Audio)",
                9.2f,
                true);

            ui.CadenceTimestampsToggle = DesktopUiTheme.CreateToggle(
                "GentleCadenceToggle",
                card.transform,
                theme,
                "Burst/Pause Timestamps (0 Keystrokes)",
                9.2f,
                true);

            ui.FeedMoodWeatherToggle = DesktopUiTheme.CreateToggle(
                "GentleMoodFeedToggle",
                card.transform,
                theme,
                "Feed C14 Mood Weather & Warmth",
                9.2f,
                true);

            ui.GentleNudgesToggle = DesktopUiTheme.CreateToggle(
                "GentleNudgesToggle",
                card.transform,
                theme,
                "Gentle Break Suggestions",
                9.2f,
                true);

            RectTransform profRow = DesktopUiTheme.CreateRow("GentleProfileRow", card.transform, 3f, 22f);
            ui.ProfileButtons.Clear();
            var profiles = new[]
            {
                ("Standard", GentleSenseSensitivityProfile.Standard),
                ("Wide (ND)", GentleSenseSensitivityProfile.WideCadence),
                ("Quiet", GentleSenseSensitivityProfile.QuietMinimal)
            };
            for (int i = 0; i < profiles.Length; i++)
            {
                (string lbl, GentleSenseSensitivityProfile prof) = profiles[i];
                Button btn = DesktopUiTheme.CreateButton(
                    $"GentleProf_{prof}",
                    profRow,
                    theme,
                    lbl,
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.TextPrimary,
                    8.8f,
                    null,
                    22f,
                    true,
                    out _);
                btn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                ui.ProfileButtons[prof] = btn;
            }

            RectTransform actionRow = DesktopUiTheme.CreateRow("GentleActionRow", card.transform, 4f, 22f);
            ui.WhyToggleButton = DesktopUiTheme.CreateButton(
                "GentleWhyBtn",
                actionRow,
                theme,
                "Why did you notice? [+]",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan,
                8.8f,
                null,
                22f,
                true,
                out ui.WhyToggleLabel);
            ui.WhyToggleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            ui.CalibrateButton = DesktopUiTheme.CreateButton(
                "GentleCalibrateBtn",
                actionRow,
                theme,
                "Calibrate",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentEmerald,
                8.8f,
                68f,
                22f,
                true,
                out _);

            Image inspectorPanel = DesktopUiTheme.CreatePanel(
                "GentleWhyInspector",
                card.transform,
                theme.RoundedPanelSprite,
                DesktopUiTheme.InputBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: false);
            var iVlg = inspectorPanel.gameObject.AddComponent<VerticalLayoutGroup>();
            iVlg.padding = new RectOffset(6, 6, 5, 5);
            iVlg.spacing = 3f;
            iVlg.childForceExpandWidth = true;
            iVlg.childForceExpandHeight = false;
            iVlg.childControlWidth = true;
            iVlg.childControlHeight = true;
            ui.WhyInspectorRoot = inspectorPanel.gameObject;

            ui.WhySummaryText = DesktopUiTheme.CreateText(
                "GentleWhySummary",
                inspectorPanel.transform,
                theme,
                "Gentle Sense is OFF (opt-in required). Zero vocal or cadence telemetry active.",
                8.8f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.TopLeft,
                wrap: true);

            ui.WhyFactorsText = DesktopUiTheme.CreateText(
                "GentleWhyFactors",
                inspectorPanel.transform,
                theme,
                "Factors: Vocal 0% • Cadence 0% • Session 0% • Night 0% (RAM: 0v / 0c)",
                8.6f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.TopLeft,
                wrap: true);

            ui.WhyInspectorRoot.SetActive(false);

            ui.NonDiagnosticNoticeText = DesktopUiTheme.CreateText(
                "GentleNonDiagnosticNotice",
                card.transform,
                theme,
                GentleSenseSolver.NonDiagnosticNotice,
                8.3f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.TopLeft,
                FontStyles.Italic,
                wrap: true);
        }
    }
}
