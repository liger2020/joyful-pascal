using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Strongly-typed UI reference container for Feature #24 (F5) Lantern Guardrails
    /// Wellbeing &amp; Agency Dashboard. Attached as a single field on <see cref="U14InfraUiView"/>
    /// so <see cref="DesktopUiView"/> gains zero lines and stays under 700 lines.
    /// </summary>
    public sealed class LanternGuardrailsUiView
    {
        public GameObject CardRoot;
        public TextMeshProUGUI StatusText;
        public TextMeshProUGUI CompassInsightText;
        public Toggle EnabledToggle;
        public Toggle AntiManipulationToggle;
        public Toggle HumanCompassToggle;
        public Toggle LocalReflectionToggle;
        public Button SnoozeButton;
        public TextMeshProUGUI SnoozeButtonLabel;
        public readonly Dictionary<LanternPosture, Button> PostureButtons = new Dictionary<LanternPosture, Button>();
        public TextMeshProUGUI QuietHoursText;
        public Button QuietWindowCycleButton;
        public TextMeshProUGUI MarathonThresholdText;
        public Button MarathonMinusButton;
        public Button MarathonPlusButton;
        public Button TookBreakButton;
        public Button ReachedOutButton;
        public Button ClearAuditButton;
        public TextMeshProUGUI AuditLogSummaryText;
    }

    /// <summary>
    /// Builds the compact glassmorphic F5 Lantern Guardrails Wellbeing &amp; Agency Dashboard card
    /// inside the Settings Drawer AI &amp; Memory tab. Zero native interop; strictly uGUI + TMP SDF.
    /// </summary>
    internal static class StudioLanternGuardrailsBuilder
    {
        private static readonly (string label, LanternPosture posture)[] PostureEntries =
        {
            ("Gentle", LanternPosture.Gentle),
            ("Balanced", LanternPosture.Balanced),
            ("Proactive", LanternPosture.Proactive)
        };

        internal static void BuildLanternGuardrailsSection(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (view == null || parent == null) return;
            view.U14InfraView ??= new U14InfraUiView();
            var ui = new LanternGuardrailsUiView();
            view.U14InfraView.LanternView = ui;

            Image card = UiBuilderPrimitives.CreateFeatureCard(
                "F5LanternGuardrailsCard", parent, theme, DesktopUiTheme.AccentRose);
            ui.CardRoot = card.gameObject;
            Transform root = card.transform;

            UiBuilderPrimitives.CreateHeaderActionRow(
                "LanternHeaderRow", root, theme,
                "LanternHeader", "F5 Lantern Guardrails • Agency", DesktopUiTheme.AccentRose,
                "LanternSnoozeBtn", "Snooze 1h", DesktopUiTheme.AccentAmber, 74f,
                out ui.SnoozeButton, out ui.SnoozeButtonLabel,
                rowSpacing: 4f, rowHeight: 20f, titleFontSize: 10.5f, buttonFontSize: 9.0f);

            ui.StatusText = UiBuilderPrimitives.CreateWrappedText(
                "LanternStatusText", root, theme, "Active (Balanced) • 0 turns audited • 0 softened • 0 compass nudges",
                9.4f, DesktopUiTheme.TextPrimary, FontStyles.Bold);
            ui.CompassInsightText = UiBuilderPrimitives.CreateWrappedText(
                "LanternInsightText", root, theme, "Healthy balanced cadence — locally owned, zero cloud telemetry.",
                9.1f, DesktopUiTheme.AccentCyan);
            ui.EnabledToggle = DesktopUiTheme.CreateToggle(
                "LanternEnabledToggle", root, theme, "Enable Healthy-Attachment & Agency Guardrails", 10.0f, true);

            RectTransform postureRow = DesktopUiTheme.CreateRow("LanternPostureRow", root, 3f, 22f);
            ui.PostureButtons.Clear();
            UiBuilderPrimitives.PopulateChipRow(
                postureRow, theme, PostureEntries, "LanternPosture_", DesktopUiTheme.TextPrimary, 9.0f, 22f, ui.PostureButtons);

            ui.AntiManipulationToggle = DesktopUiTheme.CreateToggle("LanternAntiManipToggle", root, theme, "Anti-Manipulation & Anti-Sycophancy Reply Audit", 9.6f, true);
            ui.HumanCompassToggle = DesktopUiTheme.CreateToggle("LanternHumanCompassToggle", root, theme, "Human-Connection Compass Micro-Prompts", 9.6f, true);
            ui.LocalReflectionToggle = DesktopUiTheme.CreateToggle("LanternLocalReflectionToggle", root, theme, "Optional <=150-Token Local Slot-2 Reflection Pass", 9.4f, false);

            RectTransform quietRow = DesktopUiTheme.CreateRow("LanternQuietRow", root, 4f, 22f);
            ui.QuietHoursText = DesktopUiTheme.CreateText("LanternQuietText", quietRow, theme, "Quiet Hours: 01:00–05:00", 9.2f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
            UiBuilderPrimitives.GetOrAddLayoutElement(ui.QuietHoursText.gameObject).flexibleWidth = 1f;
            ui.QuietWindowCycleButton = DesktopUiTheme.CreateButton("LanternQuietCycleBtn", quietRow, theme, "Cycle Window", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 8.8f, 84f, 20f, true, out _);

            RectTransform marathonRow = DesktopUiTheme.CreateRow("LanternMarathonRow", root, 4f, 22f);
            ui.MarathonThresholdText = DesktopUiTheme.CreateText("LanternMarathonText", marathonRow, theme, "Rest Check-in: 90 min", 9.2f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
            UiBuilderPrimitives.GetOrAddLayoutElement(ui.MarathonThresholdText.gameObject).flexibleWidth = 1f;
            ui.MarathonMinusButton = DesktopUiTheme.CreateButton("LanternMarathonMinusBtn", marathonRow, theme, "-15m", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 8.8f, 42f, 20f, true, out _);
            ui.MarathonPlusButton = DesktopUiTheme.CreateButton("LanternMarathonPlusBtn", marathonRow, theme, "+15m", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 8.8f, 42f, 20f, true, out _);

            RectTransform agencyRow = DesktopUiTheme.CreateRow("LanternAgencyRow", root, 3f, 22f);
            ui.TookBreakButton = UiBuilderPrimitives.CreateFlexButton("LanternTookBreakBtn", agencyRow, theme, "Took Break", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 8.8f, 20f);
            ui.ReachedOutButton = UiBuilderPrimitives.CreateFlexButton("LanternReachedOutBtn", agencyRow, theme, "Called Friend", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 8.8f, 20f);
            ui.ClearAuditButton = DesktopUiTheme.CreateButton("LanternClearAuditBtn", agencyRow, theme, "Clear Log", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 8.8f, 64f, 20f, true, out _);

            ui.AuditLogSummaryText = UiBuilderPrimitives.CreateWrappedText(
                "LanternAuditLogSummary", root, theme, "PII-Free Local Audit Log: No guardrail interventions recorded.",
                8.8f, DesktopUiTheme.TextMuted, alignment: TextAlignmentOptions.TopLeft);
            UiBuilderPrimitives.CreateWrappedText(
                "LanternNonMedicalNotice", root, theme, LanternGuardrailsSolver.NonMedicalWellnessNotice,
                8.4f, DesktopUiTheme.TextMuted, FontStyles.Italic, TextAlignmentOptions.TopLeft);
        }
    }
}
