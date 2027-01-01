using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Strongly-typed UI references for Feature #17 (C6) Bio-Synchronized ASMR Sleep Sanctuary
    /// card mounted inside the Playlist modal. Attached on <see cref="VisualLabUiView"/> so
    /// <see cref="DesktopUiView"/> gains zero lines.
    /// </summary>
    public sealed class SleepSanctuaryUiView
    {
        public GameObject CardRoot;
        public Button ToggleBodyButton;
        public TextMeshProUGUI ToggleBodyLabel;
        public GameObject BodyRoot;

        public TextMeshProUGUI StatusText;
        public TextMeshProUGUI BreathCueText;
        public Image BreathProgressFill;

        public readonly Dictionary<SleepBreathPreset, Button> PresetButtons = new Dictionary<SleepBreathPreset, Button>();
        public readonly Dictionary<int, Button> TimerButtons = new Dictionary<int, Button>();

        public Button StartStopButton;
        public TextMeshProUGUI StartStopLabel;
        public Button FadeNowButton;
        public Button TapPaceButton;

        public Toggle MicPaceToggle;
        public Toggle LanHrvToggle;
        public Toggle NightDimToggle;
        public Button PurgeRamButton;
    }

    /// <summary>
    /// Builds the compact collapsible C6 ASMR Sleep Sanctuary card inside the Playlist modal.
    /// Zero native interop; strictly uGUI + TMP SDF with ASCII-safe labels and zero duplicate LayoutElements.
    /// </summary>
    internal static class StudioSleepSanctuaryBuilder
    {
        private static readonly (string label, SleepBreathPreset preset)[] PresetEntries =
        {
            ("5.5 BPM", SleepBreathPreset.Coherent55),
            ("4-7-8", SleepBreathPreset.Relaxed478),
            ("Box 4s", SleepBreathPreset.Box4444),
            ("Gentle", SleepBreathPreset.GentleDefault),
            ("Bio-Sync", SleepBreathPreset.AdaptiveBioSync)
        };

        private static readonly (string label, int mins)[] TimerEntries =
        {
            ("15m", 15), ("25m", 25), ("45m", 45), ("60m", 60)
        };

        internal static void BuildSleepSanctuaryCard(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || view == null) return;
            view.VisualLabView ??= new VisualLabUiView();
            var ui = new SleepSanctuaryUiView();
            view.VisualLabView.SleepSanctuaryView = ui;

            CollapsibleFeatureCardRefs card = UiBuilderPrimitives.CreateCollapsibleFeatureCard(
                parent, theme,
                cardName: "C6SleepSanctuaryCard",
                accentColor: DesktopUiTheme.AccentCyan,
                headerRowName: "SleepHeaderRow",
                headerName: "SleepHeaderText",
                headerTitle: "C6 ASMR Sleep Sanctuary",
                toggleBtnName: "SleepToggleBodyBtn",
                statusName: "SleepStatusText",
                initialStatus: "Ready · Coherent 5.5 BPM (25m)",
                bodyName: "SleepSanctuaryBody",
                toggleLabel: "[+]",
                toggleTextColor: DesktopUiTheme.TextPrimary,
                cardSpacing: 3f,
                padH: 7,
                padV: 4,
                headerRowSpacing: 6f,
                headerRowHeight: 20f,
                toggleFontSize: 9.2f,
                toggleWidth: 34f,
                toggleHeight: 19f,
                statusFontSize: 8.8f,
                statusStyle: FontStyles.Normal,
                bodySpacing: 3f,
                truncateHeader: false,
                cardFlexibleHeight: 0f);

            ui.CardRoot = card.CardRoot;
            ui.ToggleBodyButton = card.ToggleButton;
            ui.ToggleBodyLabel = card.ToggleLabel;
            ui.StatusText = card.StatusText;
            ui.BodyRoot = card.BodyRoot;
            Transform body = card.BodyRect;

            ui.BreathCueText = UiBuilderPrimitives.CreateWrappedText(
                "SleepBreathCueText", body, theme, "Cue: Ready  |  Audio Fade: 100%",
                8.8f, DesktopUiTheme.AccentAmber, FontStyles.Bold);

            ui.BreathProgressFill = UiBuilderPrimitives.CreateHorizontalProgressBar(
                "SleepBreathBarBg", "SleepBreathBarFill", body, theme, 5f, DesktopUiTheme.AccentCyan, 0f);

            RectTransform presetRow = DesktopUiTheme.CreateRow("SleepPresetRow", body, 3f, 20f);
            UiBuilderPrimitives.PopulateChipRow(
                presetRow, theme, PresetEntries, "SleepPreset_", DesktopUiTheme.TextPrimary, 8.5f, 20f, ui.PresetButtons);

            RectTransform timerRow = DesktopUiTheme.CreateRow("SleepTimerRow", body, 3f, 20f);
            TextMeshProUGUI timerLbl = UiBuilderPrimitives.CreateSectionHeader(
                "SleepTimerLabel", timerRow, theme, "Timer:", DesktopUiTheme.TextMuted, 8.5f);
            UiBuilderPrimitives.GetOrAddLayoutElement(timerLbl.gameObject).preferredWidth = 38f;
            UiBuilderPrimitives.PopulateChipRow(
                timerRow, theme, TimerEntries, "SleepTimer_", DesktopUiTheme.TextPrimary, 8.5f, 20f,
                ui.TimerButtons, buttonNameSuffix: "m");

            RectTransform actionRow = DesktopUiTheme.CreateRow("SleepActionRow", body, 4f, 22f);
            ui.StartStopButton = UiBuilderPrimitives.CreateFlexButton(
                "SleepStartStopBtn", actionRow, theme, "Start Sanctuary",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.0f, 22f, out ui.StartStopLabel, 1.4f);
            ui.FadeNowButton = UiBuilderPrimitives.CreateFlexButton(
                "SleepFadeNowBtn", actionRow, theme, "Fade Now",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 8.8f, 22f);
            ui.TapPaceButton = UiBuilderPrimitives.CreateFlexButton(
                "SleepTapPaceBtn", actionRow, theme, "Tap Pace",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 8.8f, 22f);

            RectTransform bioRow = DesktopUiTheme.CreateRow("SleepBioRow", body, 6f, 20f);
            ui.MicPaceToggle = DesktopUiTheme.CreateToggle("SleepMicPaceToggle", bioRow, theme, "Mic Breath (RAM)", 8.5f, false);
            UiBuilderPrimitives.GetOrAddLayoutElement(ui.MicPaceToggle.gameObject).flexibleWidth = 1f;
            ui.LanHrvToggle = DesktopUiTheme.CreateToggle("SleepLanHrvToggle", bioRow, theme, "LAN HRV (RAM)", 8.5f, false);
            UiBuilderPrimitives.GetOrAddLayoutElement(ui.LanHrvToggle.gameObject).flexibleWidth = 1f;

            RectTransform nightRow = DesktopUiTheme.CreateRow("SleepNightRow", body, 6f, 20f);
            ui.NightDimToggle = DesktopUiTheme.CreateToggle("SleepNightDimToggle", nightRow, theme, "Warm Night Dim", 8.5f, true);
            UiBuilderPrimitives.GetOrAddLayoutElement(ui.NightDimToggle.gameObject).flexibleWidth = 1f;
            ui.PurgeRamButton = DesktopUiTheme.CreateButton(
                "SleepPurgeRamBtn", nightRow, theme, "Purge RAM",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.TextMuted, 8.4f, 72f, 19f, true, out _);

            UiBuilderPrimitives.CreateWrappedText(
                "SleepWellnessNotice", body, theme, SleepSanctuarySolver.NonMedicalWellnessNotice,
                7.8f, DesktopUiTheme.TextMuted, FontStyles.Italic);
        }
    }
}
