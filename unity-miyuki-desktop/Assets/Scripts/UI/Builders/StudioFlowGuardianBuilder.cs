using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Strongly-typed UI references for Feature #14 (C2) Deep-Work Flow Guardian card inside
    /// Environment &amp; Soundscape modal. Attached on <see cref="VisualLabUiView"/> so
    /// <see cref="DesktopUiView"/> gains zero lines.
    /// </summary>
    public sealed class FlowGuardianUiView
    {
        public GameObject CardRoot;
        public TextMeshProUGUI StatusText;
        public TextMeshProUGUI ReasonText;
        public TextMeshProUGUI FactorsText;
        public Toggle ArmSessionToggle;
        public Button ShieldFlowButton;
        public Button SipTeaButton;
        public Button ReleaseShieldButton;
        public Toggle GitBuildConsentToggle;
        public Toggle CalendarConsentToggle;
        public Toggle SoftenSoundscapeToggle;
        public Toggle AutoSipTeaToggle;
        public TextMeshProUGUI AllowlistSummaryText;
        public TMP_InputField AllowlistInput;
        public Button AllowlistAddButton;
        public Button AllowlistRemoveButton;
        public Toggle AmbientHearthToggle;
        public TMP_InputField AmbientHearthHostInput;
        public Button AmbientHearthApplyButton;
        public TextMeshProUGUI AmbientHearthStatusText;
    }

    /// <summary>
    /// Builds the compact glassmorphic C2 Deep-Work Flow Guardian card inside the Environment modal.
    /// Zero native interop; strictly uGUI + TMP SDF with ASCII-safe labels.
    /// </summary>
    internal static class StudioFlowGuardianBuilder
    {
        internal static void BuildFlowGuardianCard(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || view == null) return;
            view.VisualLabView ??= new VisualLabUiView();
            var ui = new FlowGuardianUiView();
            view.VisualLabView.FlowGuardianView = ui;

            Image card = UiBuilderPrimitives.CreateFeatureCard(
                "C2FlowGuardianCard", parent, theme, DesktopUiTheme.AccentEmerald);
            ui.CardRoot = card.gameObject;
            Transform root = card.transform;

            UiBuilderPrimitives.CreateSectionHeader(
                "FlowHeader", root, theme, "C2 Deep-Work Flow Guardian • Flow Shield", DesktopUiTheme.AccentEmerald);
            ui.StatusText = UiBuilderPrimitives.CreateWrappedText(
                "FlowStatusText", root, theme, "Disarmed (Arm Per Session)", 9.4f, DesktopUiTheme.TextPrimary, FontStyles.Bold);
            ui.ArmSessionToggle = DesktopUiTheme.CreateToggle(
                "FlowArmToggle", root, theme, "Arm Flow Shield (Disarmed On Boot)", 9.6f, false);

            RectTransform actionRow = DesktopUiTheme.CreateRow("FlowActionRow", root, 4f, 22f);
            ui.ShieldFlowButton = UiBuilderPrimitives.CreateFlexButton(
                "FlowShieldBtn", actionRow, theme, "Shield Flow", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 8.8f, 22f);
            ui.SipTeaButton = UiBuilderPrimitives.CreateFlexButton(
                "FlowSipTeaBtn", actionRow, theme, "Sip Tea", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 8.8f, 22f);
            ui.ReleaseShieldButton = UiBuilderPrimitives.CreateFlexButton(
                "FlowReleaseBtn", actionRow, theme, "Release", DesktopUiTheme.ButtonBg, DesktopUiTheme.TextPrimary, 8.8f, 22f);

            ui.ReasonText = UiBuilderPrimitives.CreateWrappedText(
                "FlowReasonText", root, theme, "Flow Guardian disarmed (explicit arm required each session).",
                8.8f, DesktopUiTheme.AccentCyan, alignment: TextAlignmentOptions.TopLeft);
            ui.FactorsText = UiBuilderPrimitives.CreateWrappedText(
                "FlowFactorsText", root, theme, "Load: Churn 0% • Build 0% • Cal 0% • F4 0% | Live Score Strip 0%",
                8.5f, DesktopUiTheme.TextMuted, alignment: TextAlignmentOptions.TopLeft);

            UiBuilderPrimitives.CreateSectionHeader(
                "FlowConsentHeader", root, theme, "Consented Signals & Live Score", DesktopUiTheme.TextMuted, 8.8f);
            ui.SoftenSoundscapeToggle = DesktopUiTheme.CreateToggle("FlowSoftenToggle", root, theme, "Live Score Drum Strip & Warm Pads", 9.2f, true);
            ui.AutoSipTeaToggle = DesktopUiTheme.CreateToggle("FlowSipTeaToggle", root, theme, "Calm Tea Recovery Pose (ASMR-Safe)", 9.2f, true);
            ui.GitBuildConsentToggle = DesktopUiTheme.CreateToggle("FlowGitConsentToggle", root, theme, "Read MCP Git/Build Error Counts", 9.2f, false);
            ui.CalendarConsentToggle = DesktopUiTheme.CreateToggle("FlowCalConsentToggle", root, theme, "Read MCP Calendar Block Density", 9.2f, false);

            ui.AllowlistSummaryText = UiBuilderPrimitives.CreateWrappedText(
                "FlowAllowlistText", root, theme, "Fail-Closed Allowlist: code.exe, unity.exe, obsidian.exe",
                8.5f, DesktopUiTheme.TextMuted, alignment: TextAlignmentOptions.TopLeft);

            RectTransform allowRow = DesktopUiTheme.CreateRow("FlowAllowlistRow", root, 4f, 24f);
            ui.AllowlistInput = DesktopUiTheme.CreateInputField("FlowAllowlistInput", allowRow, theme, "Add/remove process (e.g. blender.exe)", 9.0f, false, 24f);
            ui.AllowlistAddButton = DesktopUiTheme.CreateButton("FlowAllowAddBtn", allowRow, theme, "+", DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentEmerald, 9.5f, 28f, 24f, true, out _);
            ui.AllowlistRemoveButton = DesktopUiTheme.CreateButton("FlowAllowRemBtn", allowRow, theme, "-", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentRose, 9.5f, 28f, 24f, true, out _);

            ui.AmbientHearthToggle = DesktopUiTheme.CreateToggle("FlowAmbientHearthToggle", root, theme, "Local LAN HTTPS Bulb (RFC-1918 Only)", 9.0f, false);

            RectTransform hearthRow = DesktopUiTheme.CreateRow("FlowHearthRow", root, 4f, 24f);
            ui.AmbientHearthHostInput = DesktopUiTheme.CreateInputField("FlowHearthHostInput", hearthRow, theme, "192.168.1.50 (optional RFC-1918 IP)", 9.0f, false, 24f);
            ui.AmbientHearthApplyButton = DesktopUiTheme.CreateButton("FlowHearthApplyBtn", hearthRow, theme, "Set", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 8.8f, 42f, 24f, true, out _);

            ui.AmbientHearthStatusText = UiBuilderPrimitives.CreateWrappedText(
                "FlowHearthStatus", root, theme, "Ambient Hearth Off • On-screen desk warmth active when shielded.",
                8.2f, DesktopUiTheme.TextMuted, FontStyles.Italic, TextAlignmentOptions.TopLeft);
        }
    }
}
