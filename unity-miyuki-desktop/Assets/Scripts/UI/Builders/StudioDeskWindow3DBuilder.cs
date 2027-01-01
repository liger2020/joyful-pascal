using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Strongly-typed UI references for Feature #21 (F1) Head-Tracked 3D Desk Window &amp; Optional
    /// Light-Field Parallax card inside Settings -> Avatar.
    /// Hosted on <see cref="VisualLabUiView"/> so <see cref="DesktopUiView"/> gains zero lines.
    /// </summary>
    public sealed class DeskWindow3DUiView
    {
        public GameObject CardRoot;
        public Button ToggleBodyButton;
        public TextMeshProUGUI ToggleBodyLabel;
        public GameObject BodyRoot;

        public TextMeshProUGUI StatusText;
        public TextMeshProUGUI CapabilityBadgeText;
        public Toggle MasterToggle;
        public Button ModeCycleButton;
        public TextMeshProUGUI ModeCycleLabel;
        public Button InputSourceButton;
        public TextMeshProUGUI InputSourceLabel;
        public Slider DepthStrengthSlider;
        public TextMeshProUGUI DepthStrengthValueText;
        public Slider ComfortIpdSlider;
        public TextMeshProUGUI ComfortIpdValueText;
        public Button RecenterNeutralButton;
    }

    /// <summary>
    /// Builds the collapsible glassmorphic F1 3D Desk Window card inside Settings -> Avatar.
    /// Strictly uGUI + TMP SDF using TextOverflowModes.Truncate and zero native platform calls.
    /// </summary>
    internal static class StudioDeskWindow3DBuilder
    {
        internal static void BuildDeskWindow3DCard(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || view == null) return;
            view.VisualLabView ??= new VisualLabUiView();
            var ui = new DeskWindow3DUiView();
            view.VisualLabView.DeskWindow3DView = ui;

            CollapsibleFeatureCardRefs card = UiBuilderPrimitives.CreateCollapsibleFeatureCard(
                parent, theme,
                cardName: "F1DeskWindow3DCard",
                accentColor: DesktopUiTheme.AccentCyan,
                headerRowName: "DeskWindow3DHdrRow",
                headerName: "DeskWindow3DHeader",
                headerTitle: "F1 3D Desk Window • Off-Axis",
                toggleBtnName: "DeskWindow3DExpandBtn",
                statusName: "DeskWindow3DStatus",
                initialStatus: "3D Desk Window OFF (Opt-In • RAM-only)",
                bodyName: "DeskWindow3DBody");

            ui.CardRoot = card.CardRoot;
            ui.ToggleBodyButton = card.ToggleButton;
            ui.ToggleBodyLabel = card.ToggleLabel;
            ui.StatusText = card.StatusText;
            ui.BodyRoot = card.BodyRoot;
            Transform body = card.BodyRect;

            ui.MasterToggle = DesktopUiTheme.CreateToggle(
                "DeskWindow3DMasterToggle", body, theme, "Enable Glass-Free 3D Desk Window", 9.5f, false);

            RectTransform modeRow = DesktopUiTheme.CreateRow("DeskWindow3DModeRow", body, 4f, 22f);
            ui.ModeCycleButton = UiBuilderPrimitives.CreateFlexButton(
                "DeskWindow3DModeBtn", modeRow, theme, "Mode: 2D Off-Axis",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.2f, 22f, out ui.ModeCycleLabel);
            ui.InputSourceButton = UiBuilderPrimitives.CreateFlexButton(
                "DeskWindow3DInputBtn", modeRow, theme, "Input: Mouse",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 9.2f, 22f, out ui.InputSourceLabel);

            ui.DepthStrengthSlider = DesktopUiTheme.CreateLabeledSlider(
                "DeskWindow3DDepthSlider", body, theme, "Parallax Depth Strength",
                0f, 1f, 0.65f, out ui.DepthStrengthValueText, DesktopUiTheme.AccentCyan);
            ui.ComfortIpdSlider = DesktopUiTheme.CreateLabeledSlider(
                "DeskWindow3DIpdSlider", body, theme, "Comfort Stereo IPD (25-65 mm)",
                25f, 65f, 50f, out ui.ComfortIpdValueText, DesktopUiTheme.AccentRose);

            ui.RecenterNeutralButton = DesktopUiTheme.CreateButton(
                "DeskWindow3DRecenterBtn", body, theme, "Recenter Neutral Head Pose",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.2f, null, 22f, true, out _);

            ui.CapabilityBadgeText = UiBuilderPrimitives.CreateWrappedText(
                "DeskWindow3DCapabilityBadge", body, theme,
                "Display: Standard 2D Monitor • RAM-only (Yields in ASMR/Overlay/Capture)",
                8.8f, DesktopUiTheme.TextMuted);
        }
    }
}
