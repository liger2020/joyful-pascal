using System;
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
        public TextMeshProUGUI VramUnloadBrainLabel;

        // MCP Consent Card: Taint Firewall & Dry-Run Diff Preview
        public GameObject McpConsentTaintBannerRoot;
        public TextMeshProUGUI McpConsentTaintBannerText;
        public TextMeshProUGUI McpConsentDryRunDiffText;

        // MCP Bridge Modal: Reversible Action Undo Journal
        public Button McpUndoLastButton;
        public RectTransform McpUndoJournalListContent;
    }

    /// <summary>
    /// Builds compact glassmorphic U14 UI widgets inside the Settings AI tab and Local MCP Bridge modal.
    /// Zero Win32 P/Invoke; strictly SDF TextMeshProUGUI &amp; uGUI.
    /// </summary>
    internal static class StudioU14InfraBuilder
    {
        private static U14InfraUiView EnsureView(DesktopUiView view)
        {
            if (view.U14InfraView == null)
            {
                view.U14InfraView = new U14InfraUiView();
            }
            return view.U14InfraView;
        }

        internal static void BuildVramBudgetSection(Transform parent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            U14InfraUiView u14 = EnsureView(view);

            Image card = DesktopUiTheme.CreatePanel(
                "U14VramBudgetCard",
                parent,
                theme.RoundedPanelSprite,
                DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite,
                DesktopUiTheme.BorderCyan,
                raycastTarget: false);
            var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            u14.VramCardRoot = card.gameObject;

            RectTransform hdr = DesktopUiTheme.CreateRow("VramHeaderRow", card.transform, 4f, 20f);
            TextMeshProUGUI title = DesktopUiTheme.CreateText(
                "VramHeader",
                hdr,
                theme,
                "3-Slot GPU VRAM Budget & KV Cache",
                10.5f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            u14.VramUnloadBrainButton = DesktopUiTheme.CreateButton(
                "VramUnloadBrainBtn",
                hdr,
                theme,
                "Park Brain",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentAmber,
                9.2f,
                74f,
                20f,
                true,
                out u14.VramUnloadBrainLabel);

            u14.VramProfileSummaryText = DesktopUiTheme.CreateText(
                "VramProfileSummary",
                card.transform,
                theme,
                "Profile: 12 GB Desktop (2.4 / 12.0 GB allocated)",
                9.8f,
                DesktopUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold,
                wrap: true);

            RectTransform profRow = DesktopUiTheme.CreateRow("VramProfileRow", card.transform, 3f, 22f);
            u14.VramProfileButtons.Clear();
            var profiles = new[]
            {
                ("Auto", VramProfileKind.Auto),
                ("12 GB", VramProfileKind.Desktop12Gb),
                ("8 GB", VramProfileKind.Laptop8Gb),
                ("6 GB", VramProfileKind.Longevity6Gb)
            };
            for (int i = 0; i < profiles.Length; i++)
            {
                (string lbl, VramProfileKind kind) = profiles[i];
                Button btn = DesktopUiTheme.CreateButton(
                    $"VramProf_{kind}",
                    profRow,
                    theme,
                    lbl,
                    DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.TextPrimary,
                    9.2f,
                    null,
                    22f,
                    true,
                    out _);
                btn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                u14.VramProfileButtons[kind] = btn;
            }

            u14.VramSlot1Text = DesktopUiTheme.CreateText(
                "VramSlot1",
                card.transform,
                theme,
                "Slot 1 [Render/Voice]: 2.4 GB Permanent Reserve",
                9.3f,
                DesktopUiTheme.AccentEmerald,
                TextAlignmentOptions.MidlineLeft,
                wrap: true);

            u14.VramSlot2Text = DesktopUiTheme.CreateText(
                "VramSlot2",
                card.transform,
                theme,
                "Slot 2 [Unified Brain]: Idle (budget 4.5 GB)",
                9.3f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineLeft,
                wrap: true);

            u14.VramSlot3Text = DesktopUiTheme.CreateText(
                "VramSlot3",
                card.transform,
                theme,
                "Slot 3 [Transient Burst]: Idle (budget 2.8 GB)",
                9.3f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                wrap: true);

            u14.VramCacheStatsText = DesktopUiTheme.CreateText(
                "VramCacheStats",
                card.transform,
                theme,
                "Pinned-RAM KV Cache: 0 hits / 0 misses • 0 reloads",
                9.0f,
                DesktopUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft,
                wrap: true);

            u14.VramPrefixCacheToggle = DesktopUiTheme.CreateToggle(
                "VramPrefixCacheToggle",
                card.transform,
                theme,
                "Pinned-RAM Persona Prefix KV-Cache",
                10.2f,
                true);
        }

        internal static void BuildMcpConsentTaintAndDryRun(Transform consentCardTransform, DesktopUiThemeResources theme, DesktopUiView view)
        {
            U14InfraUiView u14 = EnsureView(view);

            Image taintBanner = DesktopUiTheme.CreatePanel(
                "McpTaintWarningBanner",
                consentCardTransform,
                theme.RoundedPanelSprite,
                new Color(0.42f, 0.16f, 0.08f, 0.92f),
                theme.RoundedBorderSprite,
                DesktopUiTheme.AccentAmber,
                raycastTarget: false);
            var tVlg = taintBanner.gameObject.AddComponent<VerticalLayoutGroup>();
            tVlg.padding = new RectOffset(6, 6, 4, 4);
            tVlg.childForceExpandWidth = true;
            tVlg.childForceExpandHeight = false;
            tVlg.childControlWidth = true;
            tVlg.childControlHeight = true;

            u14.McpConsentTaintBannerText = DesktopUiTheme.CreateText(
                "TaintBannerText",
                taintBanner.transform,
                theme,
                "TAINT FIREWALL: Untrusted context active — manual verification required.",
                9.3f,
                DesktopUiTheme.AccentAmber,
                TextAlignmentOptions.TopLeft,
                FontStyles.Bold,
                wrap: true);
            taintBanner.gameObject.SetActive(false);
            u14.McpConsentTaintBannerRoot = taintBanner.gameObject;

            u14.McpConsentDryRunDiffText = DesktopUiTheme.CreateText(
                "ConsentDryRunDiff",
                consentCardTransform,
                theme,
                string.Empty,
                9.2f,
                DesktopUiTheme.AccentCyan,
                TextAlignmentOptions.TopLeft,
                FontStyles.Normal,
                wrap: true);
            u14.McpConsentDryRunDiffText.gameObject.SetActive(false);
        }

        internal static void BuildMcpUndoJournalSection(Transform contentParent, DesktopUiThemeResources theme, DesktopUiView view)
        {
            U14InfraUiView u14 = EnsureView(view);

            RectTransform undoHdr = DesktopUiTheme.CreateRow("McpUndoHdrRow", contentParent, 4f, 22f);
            TextMeshProUGUI undoTitle = DesktopUiTheme.CreateText(
                "UndoHdr",
                undoHdr,
                theme,
                "Reversible Action Undo Journal",
                10.5f,
                DesktopUiTheme.AccentRose,
                TextAlignmentOptions.MidlineLeft,
                FontStyles.Bold);
            undoTitle.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            u14.McpUndoLastButton = DesktopUiTheme.CreateButton(
                "McpUndoLastBtn",
                undoHdr,
                theme,
                "Undo Last",
                DesktopUiTheme.ButtonBg,
                DesktopUiTheme.AccentAmber,
                9.0f,
                70f,
                20f,
                true,
                out _);

            u14.McpUndoJournalListContent = DesktopUiTheme.CreateColumn("McpUndoJournalList", contentParent, 3f);
        }
    }
}
