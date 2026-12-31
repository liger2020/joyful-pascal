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

            Image card = DesktopUiTheme.CreatePanel(
                "F1DeskWindow3DCard",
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

            RectTransform hdrRow = DesktopUiTheme.CreateRow("DeskWindow3DHdrRow", card.transform, 4f, 22f);
            TextMeshProUGUI hdr = DesktopUiTheme.CreateText(
                "DeskWindow3DHeader",
                hdrRow,
                theme,
                "F1 3D Desk Window • Off-Axis",
                10.0f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            hdr.overflowMode = TextOverflowModes.Truncate;
            hdr.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            ui.ToggleBodyButton = DesktopUiTheme.CreateButton(
                "DeskWindow3DExpandBtn",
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
                "DeskWindow3DStatus",
                card.transform,
                theme,
                "3D Desk Window OFF (Opt-In • RAM-only)",
                9.2f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                wrap: true);

            var bodyGo = new GameObject("DeskWindow3DBody", typeof(RectTransform), typeof(VerticalLayoutGroup));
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
                "DeskWindow3DMasterToggle",
                bodyGo.transform,
                theme,
                "Enable Glass-Free 3D Desk Window",
                9.5f,
                false);

            RectTransform modeRow = DesktopUiTheme.CreateRow("DeskWindow3DModeRow", bodyGo.transform, 4f, 22f);
            ui.ModeCycleButton = DesktopUiTheme.CreateButton(
                "DeskWindow3DModeBtn",
                modeRow,
                theme,
                "Mode: 2D Off-Axis",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan,
                9.2f,
                null,
                22f,
                true,
                out ui.ModeCycleLabel);
            ui.ModeCycleButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            ui.InputSourceButton = DesktopUiTheme.CreateButton(
                "DeskWindow3DInputBtn",
                modeRow,
                theme,
                "Input: Mouse",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentEmerald,
                9.2f,
                null,
                22f,
                true,
                out ui.InputSourceLabel);
            ui.InputSourceButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            ui.DepthStrengthSlider = DesktopUiTheme.CreateLabeledSlider(
                "DeskWindow3DDepthSlider",
                bodyGo.transform,
                theme,
                "Parallax Depth Strength",
                0f,
                1f,
                0.65f,
                out ui.DepthStrengthValueText,
                DesktopUiTheme.AccentCyan);

            ui.ComfortIpdSlider = DesktopUiTheme.CreateLabeledSlider(
                "DeskWindow3DIpdSlider",
                bodyGo.transform,
                theme,
                "Comfort Stereo IPD (25-65 mm)",
                25f,
                65f,
                50f,
                out ui.ComfortIpdValueText,
                DesktopUiTheme.AccentRose);

            ui.RecenterNeutralButton = DesktopUiTheme.CreateButton(
                "DeskWindow3DRecenterBtn",
                bodyGo.transform,
                theme,
                "Recenter Neutral Head Pose",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald,
                9.2f,
                null,
                22f,
                true,
                out _);

            ui.CapabilityBadgeText = DesktopUiTheme.CreateText(
                "DeskWindow3DCapabilityBadge",
                bodyGo.transform,
                theme,
                "Display: Standard 2D Monitor • RAM-only (Yields in ASMR/Overlay/Capture)",
                8.8f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                wrap: true);
        }
    }
}
