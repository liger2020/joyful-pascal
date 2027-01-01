using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Strongly-typed UI references for Feature #22 (F2) Silent Micro-Gesture &amp; Haptic Pocket Link
    /// ("Quiet Pulse") card inside the LAN Mesh modal. Hosted on <see cref="VisualLabUiView"/>.
    /// </summary>
    public sealed class QuietPulseUiView
    {
        public GameObject CardRoot;
        public Button ToggleBodyButton;
        public TextMeshProUGUI ToggleBodyLabel;
        public GameObject BodyRoot;

        public TextMeshProUGUI StatusText;
        public TextMeshProUGUI IndicatorFeedText;
        public Toggle MasterToggle;
        public Toggle WebcamMicroGestureToggle;
        public Toggle PomodoroHapticToggle;
        public Toggle AsmrBreathHapticToggle;
        public Button AirPinchBindingButton;
        public TextMeshProUGUI AirPinchBindingLabel;
        public Button DoublePinchBindingButton;
        public TextMeshProUGUI DoublePinchBindingLabel;
        public Button PeaceSignBindingButton;
        public TextMeshProUGUI PeaceSignBindingLabel;
        public Button TestHeartbeatButton;
        public Button TestBreakWaveButton;
    }

    /// <summary>
    /// Builds the collapsible glassmorphic F2 Quiet Pulse card inside the LAN Mesh sub-tab.
    /// Strictly uGUI + TMP SDF with TextOverflowModes.Truncate and zero native platform calls.
    /// </summary>
    internal static class StudioQuietPulseBuilder
    {
        internal static void BuildQuietPulseCard(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || view == null) return;
            view.VisualLabView ??= new VisualLabUiView();
            var ui = new QuietPulseUiView();
            view.VisualLabView.QuietPulseView = ui;

            CollapsibleFeatureCardRefs card = UiBuilderPrimitives.CreateCollapsibleFeatureCard(
                parent, theme,
                cardName: "F2QuietPulseCard",
                accentColor: DesktopUiTheme.AccentRose,
                headerRowName: "QuietPulseHdrRow",
                headerName: "QuietPulseHeader",
                headerTitle: "F2 Quiet Pulse • Gestures & Haptics",
                toggleBtnName: "QuietPulseExpandBtn",
                statusName: "QuietPulseStatus",
                initialStatus: "Quiet Pocket Link OFF (Opt-In • RAM-only)",
                bodyName: "QuietPulseBody",
                truncateToggle: true,
                truncateStatus: true);

            ui.CardRoot = card.CardRoot;
            ui.ToggleBodyButton = card.ToggleButton;
            ui.ToggleBodyLabel = card.ToggleLabel;
            ui.StatusText = card.StatusText;
            ui.BodyRoot = card.BodyRoot;
            Transform body = card.BodyRect;

            ui.MasterToggle = DesktopUiTheme.CreateToggle(
                "QuietPulseMasterToggle", body, theme, "Enable Quiet Pocket Link (Encrypted LAN Haptics)", 9.4f, false);
            UiBuilderPrimitives.SetToggleLabelTruncate(ui.MasterToggle);

            ui.WebcamMicroGestureToggle = DesktopUiTheme.CreateToggle(
                "QuietPulseWebcamToggle", body, theme, "Desktop 30-Finger Air-Pinch / Peace Gestures", 9.2f, false);
            UiBuilderPrimitives.SetToggleLabelTruncate(ui.WebcamMicroGestureToggle);

            RectTransform syncToggles = DesktopUiTheme.CreateRow("QuietPulseSyncToggles", body, 4f, 26f);
            ui.PomodoroHapticToggle = DesktopUiTheme.CreateToggle(
                "QuietPulsePomoToggle", syncToggles, theme, "Pomodoro Haptics", 9.0f, true);
            UiBuilderPrimitives.SetToggleLabelTruncate(ui.PomodoroHapticToggle);
            UiBuilderPrimitives.GetOrAddLayoutElement(ui.PomodoroHapticToggle.gameObject).flexibleWidth = 1f;

            ui.AsmrBreathHapticToggle = DesktopUiTheme.CreateToggle(
                "QuietPulseAsmrToggle", syncToggles, theme, "ASMR Breath Pulse", 9.0f, true);
            UiBuilderPrimitives.SetToggleLabelTruncate(ui.AsmrBreathHapticToggle);
            UiBuilderPrimitives.GetOrAddLayoutElement(ui.AsmrBreathHapticToggle.gameObject).flexibleWidth = 1f;

            RectTransform bindRow1 = DesktopUiTheme.CreateRow("QuietPulseBindRow1", body, 4f, 22f);
            ui.AirPinchBindingButton = UiBuilderPrimitives.CreateFlexButton(
                "QuietPulseAirPinchBtn", bindRow1, theme, "Pinch: TogglePomodoro",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 8.8f, 22f, out ui.AirPinchBindingLabel, truncateLabel: true);
            ui.DoublePinchBindingButton = UiBuilderPrimitives.CreateFlexButton(
                "QuietPulseDoublePinchBtn", bindRow1, theme, "2xPinch: SaveBookmark",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 8.8f, 22f, out ui.DoublePinchBindingLabel, truncateLabel: true);

            ui.PeaceSignBindingButton = DesktopUiTheme.CreateButton(
                "QuietPulsePeaceBtn", body, theme, "Peace Sign: SilentCheckIn",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 8.8f, null, 22f, true, out ui.PeaceSignBindingLabel);
            UiBuilderPrimitives.SetTruncate(ui.PeaceSignBindingLabel);

            RectTransform testRow = DesktopUiTheme.CreateRow("QuietPulseTestRow", body, 4f, 22f);
            ui.TestHeartbeatButton = UiBuilderPrimitives.CreateFlexButton(
                "QuietPulseTestHeartBtn", testRow, theme, "Test Heartbeat Pulse",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentRose, 9.0f, 22f, truncateLabel: true);
            ui.TestBreakWaveButton = UiBuilderPrimitives.CreateFlexButton(
                "QuietPulseTestBreakBtn", testRow, theme, "Test Break Wave",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.0f, 22f, truncateLabel: true);

            ui.IndicatorFeedText = UiBuilderPrimitives.CreateWrappedText(
                "QuietPulseFeedText", body, theme,
                "RAM-only ring (0/64) • Zero telemetry persisted • ASMR-safe",
                8.6f, DesktopUiTheme.TextMuted, truncate: true);
        }
    }
}
