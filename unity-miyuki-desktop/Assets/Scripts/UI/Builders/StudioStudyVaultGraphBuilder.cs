using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Nested UI bindings for Round 3 (#10 / U11) Multimodal Dense-Vector + Concept Knowledge-Graph
    /// Study Vault &amp; Offline PDF Diagram/Math OCR inside Watch-Along &amp; Study Tab 1.
    /// Zero lines added to DesktopUiView.cs; zero native interop.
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

            UiBuilderPrimitives.CreateTwoModeSwitcher(
                "TabRagModeSwitcher", tabRagRoot, theme,
                "ModeDocsQuizBtn", "Docs & Quiz",
                "ModeVaultGraphBtn", "Vault & Concept Graph",
                DesktopUiTheme.AccentAmber, 22f, 21f, 9.2f,
                out sv.ModeDocsQuizButton, out sv.ModeVaultGraphButton);

            RectTransform docsCol = DesktopUiTheme.CreateColumn("DocsQuizSubBody", tabRagRoot, 4f);
            UiBuilderPrimitives.GetOrAddLayoutElement(docsCol.gameObject).flexibleHeight = 1f;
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
            UiBuilderPrimitives.GetOrAddLayoutElement(col.gameObject).flexibleHeight = 1f;

            Image statsCard = UiBuilderPrimitives.CreateFeatureCard(
                "StudyVaultStatsCard", col, theme, DesktopUiTheme.BorderCyan, spacing: 2f, padH: 8, padV: 5);
            UiBuilderPrimitives.GetOrAddLayoutElement(statsCard.gameObject).preferredHeight = 56f;

            sv.VaultCapacityText = DesktopUiTheme.CreateText(
                "VaultCapacityText", statsCard.transform, theme,
                "Vault: 0 / 1,000 docs • 0 / 25,000 chunks • Sharded DPAPI",
                9.2f, DesktopUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, wrap: false, tabularNumerals: true);
            UiBuilderPrimitives.ConfigureAutoSize(sv.VaultCapacityText, 7.8f, 9.2f, truncate: true);
            UiBuilderPrimitives.GetOrAddLayoutElement(sv.VaultCapacityText.gameObject).preferredHeight = 18f;

            sv.VectorBackendBadgeText = UiBuilderPrimitives.CreateWrappedText(
                "VectorBackendText", statsCard.transform, theme,
                "Hybrid: offline-hash-256 • 0 vectors • 0 concepts / 0 edges • 0 OCR diagrams",
                8.6f, DesktopUiTheme.AccentEmerald, tabularNumerals: true);
            UiBuilderPrimitives.ConfigureAutoSize(sv.VectorBackendBadgeText, 7.4f, 8.6f, truncate: true);
            UiBuilderPrimitives.GetOrAddLayoutElement(sv.VectorBackendBadgeText.gameObject).preferredHeight = 24f;

            RectTransform ocrRow = DesktopUiTheme.CreateRow("VaultOcrActionRow", col, 5f, 26f);
            sv.OcrImportButton = UiBuilderPrimitives.CreateFlexButton(
                "OcrImportBtn", ocrRow, theme, "+ OCR PDF / Diagram",
                DesktopUiTheme.ButtonActiveBg, DesktopUiTheme.AccentAmber, 9.4f, 25f, 1.4f);
            sv.RefreshEmbeddingsButton = DesktopUiTheme.CreateButton(
                "RefreshEmbBtn", ocrRow, theme, "Embed Local",
                DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentCyan, 9.2f, 94f, 25f, pill: true, out _);

            Image statusBanner = DesktopUiTheme.CreatePanel(
                "OcrStatusBanner", col, theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                theme.RoundedBorderSprite, DesktopUiTheme.BorderSubtle, raycastTarget: false);
            statusBanner.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;
            sv.OcrStatusText = UiBuilderPrimitives.CreateWrappedText(
                "OcrStatusText", statusBanner.transform, theme,
                "Slot-3 VLM OCR extracts PDF charts/equations strictly tagged untrusted RAG taint.",
                8.4f, DesktopUiTheme.TextMuted);
            DesktopUiTheme.StretchFill(sv.OcrStatusText.rectTransform, 8f, 2f);

            UiBuilderPrimitives.CreateSectionHeader(
                "ConceptGraphHdr", col, theme, "Concept Knowledge-Graph • Weakest Mastery Clusters", DesktopUiTheme.AccentRose, 9.5f);

            ScrollRect conceptScroll = DesktopUiTheme.CreateScrollView(
                "ConceptGraphScroll", col, theme, DesktopUiTheme.InputBg, out sv.ConceptListContent);
            LayoutElement scrollLe = UiBuilderPrimitives.GetOrAddLayoutElement(conceptScroll.gameObject);
            scrollLe.flexibleHeight = 1f;
            scrollLe.minHeight = 160f;

            col.gameObject.SetActive(false);
            sv.VaultGraphSubBodyRoot = col.gameObject;
        }
    }
}
