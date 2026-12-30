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
        public TextMeshProUGUI NonMedicalNoticeText;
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
    /// inside the Settings Drawer AI &amp; Memory tab. Zero Win32 P/Invoke; strictly uGUI + TMP SDF.
    /// </summary>
    internal static class StudioLanternGuardrailsBuilder
    {
        internal static void BuildLanternGuardrailsSection(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (view == null || parent == null) return;
            if (view.U14InfraView == null)
            {
                view.U14InfraView = new U14InfraUiView();
            }

            var ui = new LanternGuardrailsUiView();
            view.U14InfraView.LanternView = ui;

            Image card = DesktopUiTheme.CreatePanel(
                "F5LanternGuardrailsCard",
                parent,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.AccentRose,
                raycastTarget: false);
            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            ui.CardRoot = card.gameObject;

            RectTransform hdr = DesktopUiTheme.CreateRow("LanternHeaderRow", card.transform, 4f, 20f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                "LanternHeader",
                hdr,
                theme,
                "F5 Lantern Guardrails • Agency",
                10.5f,
                DesktopUiTheme.AccentRose,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            ui.SnoozeButton = DesktopUiTheme.CreateButton(
                "LanternSnoozeBtn",
                hdr,
                theme,
                "Snooze 1h",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentAmber,
                9.0f,
                74f,
                20f,
                true,
                out ui.SnoozeButtonLabel);

            ui.StatusText = DesktopUiTheme.CreateText(
                "LanternStatusText",
                card.transform,
                theme,
                "Active (Balanced) • 0 turns audited • 0 softened • 0 compass nudges",
                9.4f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                wrap: true);

            ui.CompassInsightText = DesktopUiTheme.CreateText(
                "LanternInsightText",
                card.transform,
                theme,
                "Healthy balanced cadence — locally owned, zero cloud telemetry.",
                9.1f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                wrap: true);

            ui.EnabledToggle = DesktopUiTheme.CreateToggle(
                "LanternEnabledToggle",
                card.transform,
                theme,
                "Enable Healthy-Attachment & Agency Guardrails",
                10.0f,
                true);

            RectTransform postureRow = DesktopUiTheme.CreateRow("LanternPostureRow", card.transform, 3f, 22f);
            ui.PostureButtons.Clear();
            var postures = new[]
            {
                ("Gentle", LanternPosture.Gentle),
                ("Balanced", LanternPosture.Balanced),
                ("Proactive", LanternPosture.Proactive)
            };
            for (int i = 0; i < postures.Length; i++)
            {
                (string lbl, LanternPosture p) = postures[i];
                Button btn = DesktopUiTheme.CreateButton(
                    $"LanternPosture_{p}",
                    postureRow,
                    theme,
                    lbl,
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.TextPrimary,
                    9.0f,
                    null,
                    22f,
                    true,
                    out _);
                btn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                ui.PostureButtons[p] = btn;
            }

            ui.AntiManipulationToggle = DesktopUiTheme.CreateToggle(
                "LanternAntiManipToggle",
                card.transform,
                theme,
                "Anti-Manipulation & Anti-Sycophancy Reply Audit",
                9.6f,
                true);

            ui.HumanCompassToggle = DesktopUiTheme.CreateToggle(
                "LanternHumanCompassToggle",
                card.transform,
                theme,
                "Human-Connection Compass Micro-Prompts",
                9.6f,
                true);

            ui.LocalReflectionToggle = DesktopUiTheme.CreateToggle(
                "LanternLocalReflectionToggle",
                card.transform,
                theme,
                "Optional <=150-Token Local Slot-2 Reflection Pass",
                9.4f,
                false);

            RectTransform quietRow = DesktopUiTheme.CreateRow("LanternQuietRow", card.transform, 4f, 22f);
            ui.QuietHoursText = DesktopUiTheme.CreateText(
                "LanternQuietText",
                quietRow,
                theme,
                "Quiet Hours: 01:00–05:00",
                9.2f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft);
            ui.QuietHoursText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            ui.QuietWindowCycleButton = DesktopUiTheme.CreateButton(
                "LanternQuietCycleBtn",
                quietRow,
                theme,
                "Cycle Window",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan,
                8.8f,
                84f,
                20f,
                true,
                out _);

            RectTransform marathonRow = DesktopUiTheme.CreateRow("LanternMarathonRow", card.transform, 4f, 22f);
            ui.MarathonThresholdText = DesktopUiTheme.CreateText(
                "LanternMarathonText",
                marathonRow,
                theme,
                "Rest Check-in: 90 min",
                9.2f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft);
            ui.MarathonThresholdText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            ui.MarathonMinusButton = DesktopUiTheme.CreateButton(
                "LanternMarathonMinusBtn",
                marathonRow,
                theme,
                "-15m",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextPrimary,
                8.8f,
                42f,
                20f,
                true,
                out _);
            ui.MarathonPlusButton = DesktopUiTheme.CreateButton(
                "LanternMarathonPlusBtn",
                marathonRow,
                theme,
                "+15m",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextPrimary,
                8.8f,
                42f,
                20f,
                true,
                out _);

            RectTransform agencyRow = DesktopUiTheme.CreateRow("LanternAgencyRow", card.transform, 3f, 22f);
            ui.TookBreakButton = DesktopUiTheme.CreateButton(
                "LanternTookBreakBtn",
                agencyRow,
                theme,
                "Took Break",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentEmerald,
                8.8f,
                null,
                20f,
                true,
                out _);
            ui.TookBreakButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            ui.ReachedOutButton = DesktopUiTheme.CreateButton(
                "LanternReachedOutBtn",
                agencyRow,
                theme,
                "Called Friend",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan,
                8.8f,
                null,
                20f,
                true,
                out _);
            ui.ReachedOutButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            ui.ClearAuditButton = DesktopUiTheme.CreateButton(
                "LanternClearAuditBtn",
                agencyRow,
                theme,
                "Clear Log",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentAmber,
                8.8f,
                64f,
                20f,
                true,
                out _);

            ui.AuditLogSummaryText = DesktopUiTheme.CreateText(
                "LanternAuditLogSummary",
                card.transform,
                theme,
                "PII-Free Local Audit Log: No guardrail interventions recorded.",
                8.8f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.TopLeft,
                wrap: true);

            ui.NonMedicalNoticeText = DesktopUiTheme.CreateText(
                "LanternNonMedicalNotice",
                card.transform,
                theme,
                LanternGuardrailsSolver.NonMedicalWellnessNotice,
                8.4f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.TopLeft,
                FontStyles.Italic,
                wrap: true);
        }
    }
}
