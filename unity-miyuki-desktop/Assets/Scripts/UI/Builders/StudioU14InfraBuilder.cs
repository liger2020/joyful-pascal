using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Strongly-typed UI reference container for U14 3-Slot VRAM Budget Scheduler,
    /// Taint-Tracked MCP 2.0 Dry-Run warnings, and Reversible Undo Journal.
    /// Attached as a single field on DesktopUiView to keep DesktopUiView safely under 700 lines.
    /// </summary>
    public sealed class U14InfraUiView
    {
        // Settings AI Tab: 3-Slot VRAM Budget & Pinned-RAM KV-Cache
        public GameObject VramCardRoot;
        public TextMeshProUGUI VramProfileSummaryText;
        public TextMeshProUGUI VramSlot1Text;
        public TextMeshProUGUI VramSlot2Text;
        public TextMeshProUGUI VramSlot3Text;
        public TextMeshProUGUI VramCacheStatsText;
        public readonly Dictionary<VramProfileKind, Button> VramProfileButtons = new Dictionary<VramProfileKind, Button>();
        public Toggle VramPrefixCacheToggle;
        public Button VramUnloadBrainButton;

        // MCP Consent Card: Taint Firewall & Dry-Run Diff Preview
        public GameObject McpConsentTaintBannerRoot;
        public TextMeshProUGUI McpConsentTaintBannerText;
        public TextMeshProUGUI McpConsentDryRunDiffText;

        // MCP Bridge Modal: Reversible Action Undo Journal
        public Button McpUndoLastButton;
        public RectTransform McpUndoJournalListContent;

        // Settings AI Tab: F8 Miyuki Longevity Engine (Cold Hibernation, Dynamic Scaler & Write Coalescing)
        public GameObject LongevityCardRoot;
        public TextMeshProUGUI LongevityStatusText;
        public TextMeshProUGUI LongevityHardwareText;
        public Toggle LongevityEnabledToggle;
        public Button LongevityHibernateButton;
        public TextMeshProUGUI LongevityHibernateLabel;
        public Toggle LongevityFullscreenHibernateToggle;
        public Toggle LongevityDynamicScaleToggle;
        public Toggle LongevitySpringBoneThrottleToggle;
        public Button LongevityFlushWritesButton;
        public readonly Dictionary<LongevityPowerTier, Button> LongevityTierButtons = new Dictionary<LongevityPowerTier, Button>();
        public readonly Dictionary<KvCacheQuantMode, Button> LongevityKvButtons = new Dictionary<KvCacheQuantMode, Button>();

        // LAN Sync Modal & Overlay: U18 Continuous Encrypted LAN CRDT Mesh & Windows Live Mini-Widget
        public LanMeshSyncUiView LanMeshView;

        // Settings AI Tab: F5 Lantern Guardrails (Wellbeing & Agency Dashboard)
        public LanternGuardrailsUiView LanternView;
    }

    /// <summary>
    /// Builds compact glassmorphic U14 UI widgets inside the Settings AI tab and Local MCP Bridge modal.
    /// Zero native interop; strictly SDF TextMeshProUGUI &amp; uGUI.
    /// </summary>
    internal static class StudioU14InfraBuilder
    {
        private static readonly (string label, VramProfileKind kind)[] VramProfiles =
        {
            ("Auto", VramProfileKind.Auto),
            ("12 GB", VramProfileKind.Desktop12Gb),
            ("8 GB", VramProfileKind.Laptop8Gb),
            ("6 GB", VramProfileKind.Longevity6Gb)
        };

        private static readonly (string label, LongevityPowerTier tier)[] LongevityTiers =
        {
            ("Perf", LongevityPowerTier.Performance),
            ("Balanced", LongevityPowerTier.Balanced),
            ("Eco", LongevityPowerTier.EcoBattery),
            ("6GB", LongevityPowerTier.Survival6Gb)
        };

        private static readonly (string label, KvCacheQuantMode mode)[] KvQuantModes =
        {
            ("KV Auto", KvCacheQuantMode.Auto),
            ("Q8_0", KvCacheQuantMode.Q8_0),
            ("Q4_0", KvCacheQuantMode.Q4_0),
            ("1.58b", KvCacheQuantMode.Ternary158)
        };

        private static U14InfraUiView EnsureView(DesktopUiView view) => view.U14InfraView ??= new U14InfraUiView();

        internal static void BuildVramBudgetSection(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            U14InfraUiView u14 = EnsureView(view);

            Image card = UiBuilderPrimitives.CreateFeatureCard("U14VramBudgetCard", parent, theme, DesktopUiTheme.BorderCyan);
            u14.VramCardRoot = card.gameObject;
            Transform root = card.transform;

            UiBuilderPrimitives.CreateHeaderActionRow(
                "VramHeaderRow", root, theme,
                "VramHeader", "3-Slot GPU VRAM Budget & KV Cache", DesktopUiTheme.AccentCyan,
                "VramUnloadBrainBtn", "Park Brain", DesktopUiTheme.AccentAmber, 74f,
                out u14.VramUnloadBrainButton, out _,
                rowSpacing: 4f, rowHeight: 20f, titleFontSize: 10.5f, buttonFontSize: 9.2f);

            u14.VramProfileSummaryText = UiBuilderPrimitives.CreateWrappedText(
                "VramProfileSummary", root, theme, "Profile: 12 GB Desktop (2.4 / 12.0 GB allocated)",
                9.8f, DesktopUiTheme.TextPrimary, FontStyles.Bold);

            RectTransform profRow = DesktopUiTheme.CreateRow("VramProfileRow", root, 3f, 22f);
            u14.VramProfileButtons.Clear();
            UiBuilderPrimitives.PopulateChipRow(
                profRow, theme, VramProfiles, "VramProf_", DesktopUiTheme.TextPrimary, 9.2f, 22f, u14.VramProfileButtons);

            u14.VramSlot1Text = UiBuilderPrimitives.CreateWrappedText("VramSlot1", root, theme, "Slot 1 [Render/Voice]: 2.4 GB Permanent Reserve", 9.3f, DesktopUiTheme.AccentEmerald);
            u14.VramSlot2Text = UiBuilderPrimitives.CreateWrappedText("VramSlot2", root, theme, "Slot 2 [Unified Brain]: Idle (budget 4.5 GB)", 9.3f, DesktopUiTheme.AccentCyan);
            u14.VramSlot3Text = UiBuilderPrimitives.CreateWrappedText("VramSlot3", root, theme, "Slot 3 [Transient Burst]: Idle (budget 2.8 GB)", 9.3f, DesktopUiTheme.TextMuted);
            u14.VramCacheStatsText = UiBuilderPrimitives.CreateWrappedText("VramCacheStats", root, theme, "Pinned-RAM KV Cache: 0 hits / 0 misses • 0 reloads", 9.0f, DesktopUiTheme.TextMuted);
            u14.VramPrefixCacheToggle = DesktopUiTheme.CreateToggle("VramPrefixCacheToggle", root, theme, "Pinned-RAM Persona Prefix KV-Cache", 10.2f, true);
        }

        internal static void BuildLongevityEngineSection(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            U14InfraUiView u14 = EnsureView(view);

            Image card = UiBuilderPrimitives.CreateFeatureCard("F8LongevityEngineCard", parent, theme, DesktopUiTheme.AccentEmerald);
            u14.LongevityCardRoot = card.gameObject;
            Transform root = card.transform;

            UiBuilderPrimitives.CreateHeaderActionRow(
                "LongevityHeaderRow", root, theme,
                "LongevityHeader", "F8 Longevity Engine & Cold Hibernation", DesktopUiTheme.AccentEmerald,
                "LongevityHibernateBtn", "Hibernate", DesktopUiTheme.AccentAmber, 74f,
                out u14.LongevityHibernateButton, out u14.LongevityHibernateLabel,
                rowSpacing: 4f, rowHeight: 20f, titleFontSize: 10.5f, buttonFontSize: 9.2f);

            u14.LongevityStatusText = UiBuilderPrimitives.CreateWrappedText(
                "LongevityStatus", root, theme, "Tier: Performance • Scale: 100% • 60 FPS • AI VRAM Active",
                9.4f, DesktopUiTheme.TextPrimary, FontStyles.Bold);
            u14.LongevityHardwareText = UiBuilderPrimitives.CreateWrappedText(
                "LongevityHardware", root, theme, "Power: AC • Write Coalescing: Off (0 avoided)", 9.0f, DesktopUiTheme.TextMuted);
            u14.LongevityEnabledToggle = DesktopUiTheme.CreateToggle("LongevityEnabledToggle", root, theme, "Enable F8 Longevity & Eco Scaling", 10.2f, false);

            RectTransform tierRow = DesktopUiTheme.CreateRow("LongevityTierRow", root, 3f, 22f);
            u14.LongevityTierButtons.Clear();
            UiBuilderPrimitives.PopulateChipRow(
                tierRow, theme, LongevityTiers, "LongevityTier_", DesktopUiTheme.TextPrimary, 9.0f, 22f, u14.LongevityTierButtons);

            RectTransform kvRow = DesktopUiTheme.CreateRow("LongevityKvRow", root, 3f, 22f);
            u14.LongevityKvButtons.Clear();
            UiBuilderPrimitives.PopulateChipRow(
                kvRow, theme, KvQuantModes, "LongevityKv_", DesktopUiTheme.AccentCyan, 8.8f, 22f, u14.LongevityKvButtons);

            u14.LongevityFullscreenHibernateToggle = DesktopUiTheme.CreateToggle("LongevityFullscreenHibernateToggle", root, theme, "Zero-VRAM Cold Hibernate on Fullscreen Game", 9.8f, true);
            u14.LongevityDynamicScaleToggle = DesktopUiTheme.CreateToggle("LongevityDynamicScaleToggle", root, theme, "Dynamic URP Render Scale & Splat Density", 9.8f, true);

            RectTransform footerRow = DesktopUiTheme.CreateRow("LongevityFooterRow", root, 4f, 22f);
            u14.LongevitySpringBoneThrottleToggle = DesktopUiTheme.CreateToggle("LongevitySpringThrottleToggle", footerRow, theme, "30Hz Eco SpringBone", 9.4f, true);
            UiBuilderPrimitives.GetOrAddLayoutElement(u14.LongevitySpringBoneThrottleToggle.gameObject).flexibleWidth = 1f;
            u14.LongevityFlushWritesButton = DesktopUiTheme.CreateButton("LongevityFlushWritesBtn", footerRow, theme, "Flush Disk", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentEmerald, 8.8f, 68f, 20f, true, out _);
        }

        internal static void BuildMcpConsentTaintAndDryRun(Transform consentCardTransform, DesktopUiThemeResources theme, DesktopUiView view)
        {
            U14InfraUiView u14 = EnsureView(view);

            Image taintBanner = UiBuilderPrimitives.CreateFeatureCard(
                "McpTaintWarningBanner", consentCardTransform, theme, DesktopUiTheme.AccentAmber,
                spacing: 0f, padH: 6, padV: 4, bgColor: new Color(0.42f, 0.16f, 0.08f, 0.92f));
            u14.McpConsentTaintBannerText = UiBuilderPrimitives.CreateWrappedText(
                "TaintBannerText", taintBanner.transform, theme,
                "TAINT FIREWALL: Untrusted context active — manual verification required.",
                9.3f, DesktopUiTheme.AccentAmber, FontStyles.Bold, TextAlignmentOptions.TopLeft);
            taintBanner.gameObject.SetActive(false);
            u14.McpConsentTaintBannerRoot = taintBanner.gameObject;

            u14.McpConsentDryRunDiffText = UiBuilderPrimitives.CreateWrappedText(
                "ConsentDryRunDiff", consentCardTransform, theme, string.Empty,
                9.2f, DesktopUiTheme.AccentCyan, alignment: TextAlignmentOptions.TopLeft);
            u14.McpConsentDryRunDiffText.gameObject.SetActive(false);
        }

        internal static void BuildMcpUndoJournalSection(Transform contentParent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            U14InfraUiView u14 = EnsureView(view);

            UiBuilderPrimitives.CreateHeaderActionRow(
                "McpUndoHdrRow", contentParent, theme,
                "UndoHdr", "Reversible Action Undo Journal", DesktopUiTheme.AccentRose,
                "McpUndoLastBtn", "Undo Last", DesktopUiTheme.AccentAmber, 70f,
                out u14.McpUndoLastButton, out _,
                rowSpacing: 4f, rowHeight: 22f, titleFontSize: 10.5f, buttonFontSize: 9.0f, buttonHeight: 20f);

            u14.McpUndoJournalListContent = DesktopUiTheme.CreateColumn("McpUndoJournalList", contentParent, 3f);
        }
    }
}
