using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Nested UI bindings for Round 3 (#10 / U11) Multimodal Dense-Vector + Concept Knowledge-Graph
    /// Study Vault &amp; Offline PDF Diagram/Math OCR inside Watch-Along &amp; Study Tab 1.
    /// Zero lines added to DesktopUiView.cs; zero Win32 P/Invoke.
    /// </summary>
    public sealed class StudyVaultGraphUiView
    {
        public Button ModeDocsQuizButton;
        public Button ModeVaultGraphButton;
        public GameObject DocsQuizSubBodyRoot;
        public GameObject VaultGraphSubBodyRoot;

        public TextMeshProUGUI VaultCapacityText;
        public TextMeshProUGUI VectorBackendBadgeText;
        public Button OcrImportButton;
        public TextMeshProUGUI OcrImportLabel;
        public Button RefreshEmbeddingsButton;
        public TextMeshProUGUI OcrStatusText;
        public RectTransform ConceptListContent;
    }

    internal static class StudioStudyVaultGraphBuilder
    {
        internal static StudyVaultGraphUiView BuildModeSwitcher(
            Transform tabRagRoot,
            DesktopUiThemeResources theme,
            out RectTransform docsQuizSubBodyRoot)
        {
            var sv = new StudyVaultGraphUiView();

            RectTransform switchRow = DesktopUiTheme.CreateRow("TabRagModeSwitcher", tabRagRoot, 4f, 22f);
            sv.ModeDocsQuizButton = DesktopUiTheme.CreateButton(
                "ModeDocsQuizBtn", switchRow, theme, "Docs & Quiz",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentCyan, 9.2f, null, 21f, pill: true, out _);
            sv.ModeDocsQuizButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            sv.ModeVaultGraphButton = DesktopUiTheme.CreateButton(
                "ModeVaultGraphBtn", switchRow, theme, "Vault & Concept Graph",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 9.2f, null, 21f, pill: true, out _);
            sv.ModeVaultGraphButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            RectTransform docsCol = DesktopUiTheme.CreateColumn("DocsQuizSubBody", tabRagRoot, 4f);
            docsCol.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            sv.DocsQuizSubBodyRoot = docsCol.gameObject;
            docsQuizSubBodyRoot = docsCol;
            return sv;
        }

        internal static void BuildVaultGraphSubBody(
            Transform tabRagRoot,
            DesktopUiThemeResources theme,
            StudyVaultGraphUiView sv)
        {
            if (tabRagRoot == null || theme == null || sv == null) return;

            RectTransform col = DesktopUiTheme.CreateColumn("VaultGraphSubBody", tabRagRoot, 5f);
            col.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

            // Sharded Vault & Hybrid Vector Status Card
            Image statsCard = DesktopUiTheme.CreatePanel(
                "StudyVaultStatsCard", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderCyan, raycastTarget: false);
            statsCard.gameObject.AddComponent<LayoutElement>().preferredHeight = 56f;
            var sVlg = statsCard.gameObject.AddComponent<VerticalLayoutGroup>();
            sVlg.padding = new RectOffset(8, 8, 5, 5);
            sVlg.spacing = 2f;
            sVlg.childControlWidth = true;
            sVlg.childControlHeight = true;
            sVlg.childForceExpandWidth = true;
            sVlg.childForceExpandHeight = false;

            sv.VaultCapacityText = DesktopUiTheme.CreateText(
                "VaultCapacityText", statsCard.transform, theme,
                "Vault: 0 / 1,000 docs • 0 / 25,000 chunks • Sharded DPAPI",
                9.2f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false, tabularNumerals: true);
            sv.VaultCapacityText.enableAutoSizing = true;
            sv.VaultCapacityText.fontSizeMin = 7.8f;
            sv.VaultCapacityText.fontSizeMax = 9.2f;
            sv.VaultCapacityText.overflowMode = TextOverflowModes.Truncate;
            sv.VaultCapacityText.gameObject.AddComponent<LayoutElement>().preferredHeight = 18f;

            sv.VectorBackendBadgeText = DesktopUiTheme.CreateText(
                "VectorBackendText", statsCard.transform, theme,
                "Hybrid: offline-hash-256 • 0 vectors • 0 concepts / 0 edges • 0 OCR diagrams",
                8.6f, DesktopUiTheme.AccentEmerald, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true, tabularNumerals: true);
            sv.VectorBackendBadgeText.enableAutoSizing = true;
            sv.VectorBackendBadgeText.fontSizeMin = 7.4f;
            sv.VectorBackendBadgeText.fontSizeMax = 8.6f;
            sv.VectorBackendBadgeText.overflowMode = TextOverflowModes.Truncate;
            sv.VectorBackendBadgeText.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

            // Diagram / Math OCR + Local Embeddings Action Row
            RectTransform ocrRow = DesktopUiTheme.CreateRow("VaultOcrActionRow", col, 5f, 26f);
            sv.OcrImportButton = DesktopUiTheme.CreateButton(
                "OcrImportBtn", ocrRow, theme, "+ OCR PDF / Diagram",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentAmber, 9.4f, null, 25f, pill: true, out sv.OcrImportLabel);
            sv.OcrImportButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.4f;

            sv.RefreshEmbeddingsButton = DesktopUiTheme.CreateButton(
                "RefreshEmbBtn", ocrRow, theme, "Embed Local",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.2f, 94f, 25f, pill: true, out _);

            Image statusBanner = DesktopUiTheme.CreatePanel(
                "OcrStatusBanner", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            statusBanner.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;
            sv.OcrStatusText = DesktopUiTheme.CreateText(
                "OcrStatusText", statusBanner.transform, theme,
                "Slot-3 VLM OCR extracts PDF charts/equations strictly tagged untrusted RAG taint.",
                8.4f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);
            DesktopUiTheme.StretchFill(sv.OcrStatusText.rectTransform, 8f, 2f);

            // Weakest Concept Clusters Header + Scrollable Mastery Map
            DesktopUiTheme.CreateText(
                "ConceptGraphHdr", col, theme,
                "Concept Knowledge-Graph • Weakest Mastery Clusters",
                9.5f, DesktopUiTheme.AccentRose, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

            ScrollRect conceptScroll = DesktopUiTheme.CreateScrollView(
                "ConceptGraphScroll", col, theme, DesktopUiTheme.InputBg, out sv.ConceptListContent);
            LayoutElement scrollLe = conceptScroll.gameObject.AddComponent<LayoutElement>();
            scrollLe.flexibleHeight = 1f;
            scrollLe.minHeight = 160f;

            col.gameObject.SetActive(false);
            sv.VaultGraphSubBodyRoot = col.gameObject;
        }
    }
}
