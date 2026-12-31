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

            Image card = DesktopUiTheme.CreatePanel(
                "C5RealityLockCard",
                parent,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.AccentCyan,
                raycastTarget: false);
            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            ui.CardRoot = card.gameObject;

            RectTransform hdrRow = DesktopUiTheme.CreateRow("RealityLockHdrRow", card.transform, 4f, 22f);
            TextMeshProUGUI hdr = DesktopUiTheme.CreateText(
                "RealityLockHeader",
                hdrRow,
                theme,
                "C5 Reality Lock • Chameleon & Acoustics",
                10.0f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            hdr.overflowMode = TextOverflowModes.Truncate;
            hdr.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            ui.ToggleBodyButton = DesktopUiTheme.CreateButton(
                "RealityLockExpandBtn",
                hdrRow,
                theme,
                "Expand",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan,
                9f,
                56f,
                20f,
                true,
                out ui.ToggleBodyLabel);

            ui.StatusText = DesktopUiTheme.CreateText(
                "RealityLockStatus",
                card.transform,
                theme,
                "Reality Lock OFF (Opt-In • +/-18% Cel-Safe)",
                9.2f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                wrap: true);

            var bodyGo = new GameObject("RealityLockBody", typeof(RectTransform), typeof(VerticalLayoutGroup));
            bodyGo.transform.SetParent(card.transform, false);
            var bodyVlg = bodyGo.GetComponent<VerticalLayoutGroup>();
            bodyVlg.spacing = 4f;
            bodyVlg.childForceExpandWidth = true;
            bodyVlg.childForceExpandHeight = false;
            bodyVlg.childControlWidth = true;
            bodyVlg.childControlHeight = true;
            ui.BodyRoot = bodyGo;
            bodyGo.SetActive(false);

            ui.MasterToggle = DesktopUiTheme.CreateToggle(
                "RealityLockMasterToggle",
                bodyGo.transform,
                theme,
                "Enable Reality Lock (Chameleon Light + Acoustics)",
                9.5f,
                false);

            RectTransform srcRow = DesktopUiTheme.CreateRow("RealityLockSrcRow", bodyGo.transform, 4f, 22f);
            ui.LightSourceButton = DesktopUiTheme.CreateButton(
                "RealityLockSrcBtn",
                srcRow,
                theme,
                "Light: SplatRoomDerived",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan,
                9.2f,
                null,
                22f,
                true,
                out ui.LightSourceLabel);
            ui.LightSourceButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            ui.SampleMonitorButton = DesktopUiTheme.CreateButton(
                "RealityLockSampleBtn",
                srcRow,
                theme,
                "Sample",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald,
                9.2f,
                62f,
                22f,
                true,
                out _);

            ui.StrengthSlider = DesktopUiTheme.CreateLabeledSlider(
                "RealityLockStrengthSlider",
                bodyGo.transform,
                theme,
                "Chameleon Light Strength (+/-18% Cap)",
                0f,
                1f,
                0.75f,
                out ui.StrengthValueText,
                DesktopUiTheme.AccentCyan);

            ui.ManualKelvinSlider = DesktopUiTheme.CreateLabeledSlider(
                "RealityLockKelvinSlider",
                bodyGo.transform,
                theme,
                "Manual Room Color Temp (K)",
                2400f,
                9000f,
                5200f,
                out ui.ManualKelvinValueText,
                DesktopUiTheme.AccentRose);

            ui.AcousticsPresetButton = DesktopUiTheme.CreateButton(
                "RealityLockAcousticsBtn",
                bodyGo.transform,
                theme,
                "Acoustics: SplatAutoDerived",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentRose,
                9.2f,
                null,
                22f,
                true,
                out ui.AcousticsPresetLabel);

            ui.AcousticsWetSlider = DesktopUiTheme.CreateLabeledSlider(
                "RealityLockWetSlider",
                bodyGo.transform,
                theme,
                "Whisper-to-Room Wet Mix (ASMR-Clamped)",
                0f,
                1f,
                0.65f,
                out ui.AcousticsWetValueText,
                DesktopUiTheme.AccentEmerald);

            ui.LanScalarSyncToggle = DesktopUiTheme.CreateToggle(
                "RealityLockLanToggle",
                bodyGo.transform,
                theme,
                "Accept Android LAN Light Scalars (Zero Pixels)",
                9.2f,
                true);

            ui.HearthSyncToggle = DesktopUiTheme.CreateToggle(
                "RealityLockHearthToggle",
                bodyGo.transform,
                theme,
                "Sync Optional Local Ambient Hearth Bulb",
                9.2f,
                false);

            ui.SummaryText = DesktopUiTheme.CreateText(
                "RealityLockSummary",
                bodyGo.transform,
                theme,
                "RAM-only scalars. Studio 11 Baseline constants preserved.",
                8.8f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                wrap: true);

            ui.HearthStatusText = DesktopUiTheme.CreateText(
                "RealityLockHearthStatus",
                bodyGo.transform,
                theme,
                "Hearth Off",
                8.6f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                wrap: true);
        }
    }
}
