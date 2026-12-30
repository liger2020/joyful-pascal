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
    /// Zero Win32 P/Invoke; strictly uGUI + TMP SDF with ASCII-safe labels.
    /// </summary>
    internal static class StudioFlowGuardianBuilder
    {
        internal static void BuildFlowGuardianCard(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            if (parent == null || view == null) return;
            view.VisualLabView ??= new VisualLabUiView();
            var ui = new FlowGuardianUiView();
            view.VisualLabView.FlowGuardianView = ui;

            Image card = DesktopUiTheme.CreatePanel(
                "C2FlowGuardianCard",
                parent,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.AccentEmerald,
                raycastTarget: false);
            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            ui.CardRoot = card.gameObject;

            DesktopUiTheme.CreateText(
                "FlowHeader",
                card.transform,
                theme,
                "C2 Deep-Work Flow Guardian • Flow Shield",
                10.5f,
                DesktopUiTheme.AccentEmerald,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);

            ui.StatusText = DesktopUiTheme.CreateText(
                "FlowStatusText",
                card.transform,
                theme,
                "Disarmed (Arm Per Session)",
                9.4f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                wrap: true);

            ui.ArmSessionToggle = DesktopUiTheme.CreateToggle(
                "FlowArmToggle",
                card.transform,
                theme,
                "Arm Flow Shield (Disarmed On Boot)",
                9.6f,
                false);

            RectTransform actionRow = DesktopUiTheme.CreateRow("FlowActionRow", card.transform, 4f, 22f);
            ui.ShieldFlowButton = DesktopUiTheme.CreateButton(
                "FlowShieldBtn",
                actionRow,
                theme,
                "Shield Flow",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentCyan,
                8.8f,
                null,
                22f,
                true,
                out _);
            ui.ShieldFlowButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            ui.SipTeaButton = DesktopUiTheme.CreateButton(
                "FlowSipTeaBtn",
                actionRow,
                theme,
                "Sip Tea",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentAmber,
                8.8f,
                null,
                22f,
                true,
                out _);
            ui.SipTeaButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            ui.ReleaseShieldButton = DesktopUiTheme.CreateButton(
                "FlowReleaseBtn",
                actionRow,
                theme,
                "Release",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.TextPrimary,
                8.8f,
                null,
                22f,
                true,
                out _);
            ui.ReleaseShieldButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            ui.ReasonText = DesktopUiTheme.CreateText(
                "FlowReasonText",
                card.transform,
                theme,
                "Flow Guardian disarmed (explicit arm required each session).",
                8.8f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.TopLeft,
                wrap: true);

            ui.FactorsText = DesktopUiTheme.CreateText(
                "FlowFactorsText",
                card.transform,
                theme,
                "Load: Churn 0% • Build 0% • Cal 0% • F4 0% | Live Score Strip 0%",
                8.5f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.TopLeft,
                wrap: true);

            DesktopUiTheme.CreateText(
                "FlowConsentHeader",
                card.transform,
                theme,
                "Consented Signals & Live Score",
                8.8f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);

            ui.SoftenSoundscapeToggle = DesktopUiTheme.CreateToggle(
                "FlowSoftenToggle",
                card.transform,
                theme,
                "Live Score Drum Strip & Warm Pads",
                9.2f,
                true);

            ui.AutoSipTeaToggle = DesktopUiTheme.CreateToggle(
                "FlowSipTeaToggle",
                card.transform,
                theme,
                "Calm Tea Recovery Pose (ASMR-Safe)",
                9.2f,
                true);

            ui.GitBuildConsentToggle = DesktopUiTheme.CreateToggle(
                "FlowGitConsentToggle",
                card.transform,
                theme,
                "Read MCP Git/Build Error Counts",
                9.2f,
                false);

            ui.CalendarConsentToggle = DesktopUiTheme.CreateToggle(
                "FlowCalConsentToggle",
                card.transform,
                theme,
                "Read MCP Calendar Block Density",
                9.2f,
                false);

            ui.AllowlistSummaryText = DesktopUiTheme.CreateText(
                "FlowAllowlistText",
                card.transform,
                theme,
                "Fail-Closed Allowlist: code.exe, unity.exe, obsidian.exe",
                8.5f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.TopLeft,
                wrap: true);

            RectTransform allowRow = DesktopUiTheme.CreateRow("FlowAllowlistRow", card.transform, 4f, 24f);
            ui.AllowlistInput = DesktopUiTheme.CreateInputField(
                "FlowAllowlistInput",
                allowRow,
                theme,
                "Add/remove process (e.g. blender.exe)",
                9.0f,
                false,
                24f);
            ui.AllowlistAddButton = DesktopUiTheme.CreateButton(
                "FlowAllowAddBtn",
                allowRow,
                theme,
                "+",
                DesktopUiTheme.ButtonActiveBg,
                DesktopUiTheme.AccentEmerald,
                9.5f,
                28f,
                24f,
                true,
                out _);
            ui.AllowlistRemoveButton = DesktopUiTheme.CreateButton(
                "FlowAllowRemBtn",
                allowRow,
                theme,
                "-",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentRose,
                9.5f,
                28f,
                24f,
                true,
                out _);

            ui.AmbientHearthToggle = DesktopUiTheme.CreateToggle(
                "FlowAmbientHearthToggle",
                card.transform,
                theme,
                "Local LAN HTTPS Bulb (RFC-1918 Only)",
                9.0f,
                false);

            RectTransform hearthRow = DesktopUiTheme.CreateRow("FlowHearthRow", card.transform, 4f, 24f);
            ui.AmbientHearthHostInput = DesktopUiTheme.CreateInputField(
                "FlowHearthHostInput",
                hearthRow,
                theme,
                "192.168.1.50 (optional RFC-1918 IP)",
                9.0f,
                false,
                24f);
            ui.AmbientHearthApplyButton = DesktopUiTheme.CreateButton(
                "FlowHearthApplyBtn",
                hearthRow,
                theme,
                "Set",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentCyan,
                8.8f,
                42f,
                24f,
                true,
                out _);

            ui.AmbientHearthStatusText = DesktopUiTheme.CreateText(
                "FlowHearthStatus",
                card.transform,
                theme,
                "Ambient Hearth Off • On-screen desk warmth active when shielded.",
                8.2f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.TopLeft,
                FontStyles.Italic,
                wrap: true);
        }
    }
}
