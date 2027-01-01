using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Strongly-typed UI references for Feature #16 (C5) Digital Twin Reality Lock
    /// (+ Wave 3.1 Chameleon Light &amp; Whisper-to-Room Acoustics) card inside Environment modal.
    /// Hosted on <see cref="VisualLabUiView"/> so <see cref="DesktopUiView"/> gains zero lines.
    /// </summary>
    public sealed class RealityLockUiView
    {
        public GameObject CardRoot;
        public Button ToggleBodyButton;
        public TextMeshProUGUI ToggleBodyLabel;
        public GameObject BodyRoot;

        public TextMeshProUGUI StatusText;
        public TextMeshProUGUI SummaryText;
        public Toggle MasterToggle;
        public Button LightSourceButton;
        public TextMeshProUGUI LightSourceLabel;
        public Button SampleMonitorButton;
        public Slider StrengthSlider;
        public TextMeshProUGUI StrengthValueText;
        public Slider ManualKelvinSlider;
        public TextMeshProUGUI ManualKelvinValueText;
        public Button AcousticsPresetButton;
        public TextMeshProUGUI AcousticsPresetLabel;
        public Slider AcousticsWetSlider;
        public TextMeshProUGUI AcousticsWetValueText;
        public Toggle LanScalarSyncToggle;
        public Toggle HearthSyncToggle;
        public TextMeshProUGUI HearthStatusText;
    }

    /// <summary>
    /// Builds the collapsible glassmorphic C5 Digital Twin Reality Lock card inside Environment modal.
    /// Strictly uGUI + TMP SDF with ASCII-safe labels and zero native platform calls.
    /// </summary>
    internal static class StudioRealityLockBuilder
    {
        internal static void BuildRealityLockCard(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || view == null) return;
            view.VisualLabView ??= new VisualLabUiView();
            var ui = new RealityLockUiView();
            view.VisualLabView.RealityLockView = ui;

            CollapsibleFeatureCardRefs card = UiBuilderPrimitives.CreateCollapsibleFeatureCard(
                parent, theme,
                cardName: "C5RealityLockCard",
                accentColor: DesktopUiTheme.AccentCyan,
                headerRowName: "RealityLockHdrRow",
                headerName: "RealityLockHeader",
                headerTitle: "C5 Reality Lock • Chameleon & Acoustics",
                toggleBtnName: "RealityLockExpandBtn",
                statusName: "RealityLockStatus",
                initialStatus: "Reality Lock OFF (Opt-In • +/-18% Cel-Safe)",
                bodyName: "RealityLockBody");

            ui.CardRoot = card.CardRoot;
            ui.ToggleBodyButton = card.ToggleButton;
            ui.ToggleBodyLabel = card.ToggleLabel;
            ui.StatusText = card.StatusText;
            ui.BodyRoot = card.BodyRoot;
            Transform body = card.BodyRect;

            ui.MasterToggle = DesktopUiTheme.CreateToggle(
                "RealityLockMasterToggle", body, theme, "Enable Reality Lock (Chameleon Light + Acoustics)", 9.5f, false);

            RectTransform srcRow = DesktopUiTheme.CreateRow("RealityLockSrcRow", body, 4f, 22f);
            ui.LightSourceButton = UiBuilderPrimitives.CreateFlexButton(
                "RealityLockSrcBtn", srcRow, theme, "Light: SplatRoomDerived",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.2f, 22f, out ui.LightSourceLabel);
            ui.SampleMonitorButton = DesktopUiTheme.CreateButton(
                "RealityLockSampleBtn", srcRow, theme, "Sample",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.2f, 62f, 22f, true, out _);

            ui.StrengthSlider = DesktopUiTheme.CreateLabeledSlider(
                "RealityLockStrengthSlider", body, theme, "Chameleon Light Strength (+/-18% Cap)",
                0f, 1f, 0.75f, out ui.StrengthValueText, DesktopUiTheme.AccentCyan);
            ui.ManualKelvinSlider = DesktopUiTheme.CreateLabeledSlider(
                "RealityLockKelvinSlider", body, theme, "Manual Room Color Temp (K)",
                2400f, 9000f, 5200f, out ui.ManualKelvinValueText, DesktopUiTheme.AccentRose);

            ui.AcousticsPresetButton = DesktopUiTheme.CreateButton(
                "RealityLockAcousticsBtn", body, theme, "Acoustics: SplatAutoDerived",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.2f, null, 22f, true, out ui.AcousticsPresetLabel);
            ui.AcousticsWetSlider = DesktopUiTheme.CreateLabeledSlider(
                "RealityLockWetSlider", body, theme, "Whisper-to-Room Wet Mix (ASMR-Clamped)",
                0f, 1f, 0.65f, out ui.AcousticsWetValueText, DesktopUiTheme.AccentEmerald);

            ui.LanScalarSyncToggle = DesktopUiTheme.CreateToggle(
                "RealityLockLanToggle", body, theme, "Accept Android LAN Light Scalars (Zero Pixels)", 9.2f, true);
            ui.HearthSyncToggle = DesktopUiTheme.CreateToggle(
                "RealityLockHearthToggle", body, theme, "Sync Optional Local Ambient Hearth Bulb", 9.2f, false);

            ui.SummaryText = UiBuilderPrimitives.CreateWrappedText(
                "RealityLockSummary", body, theme,
                "RAM-only scalars. Studio 11 Baseline constants preserved.", 8.8f, DesktopUiTheme.TextMuted);
            ui.HearthStatusText = UiBuilderPrimitives.CreateWrappedText(
                "RealityLockHearthStatus", body, theme, "Hearth Off", 8.6f, DesktopUiTheme.TextMuted);
        }
    }
}
