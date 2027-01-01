using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator section owned by <see cref="WatchAlongRagController"/> managing the
    /// Round 3 (#10 / U11) Sharded Study Vault, Concept Knowledge-Graph weakness map,
    /// 1-click weak-concept FSRS drills, and bounded PDF/Diagram Slot-3 OCR ingestion.
    /// Zero Win32 P/Invoke; uses Task fire-and-forget safety; keeps WatchAlongRagController.cs strictly under 650 lines.
    /// </summary>
    internal sealed class StudyVaultGraphSection : IUiSectionController
    {
        private DesktopUiControllerContext _ctx;
        private StudyVaultGraphUiView _view;
        private Action<string> _onDrillConcept;
        private bool _showingVaultGraph;
        private bool _isBusy;
        private bool _disposed;

        public bool IsShowingVaultGraph => _showingVaultGraph;

        public void Bind(DesktopUiControllerContext ctx, StudyVaultGraphUiView view, Action<string> onDrillConcept)
        {
            _ctx = ctx;
            _view = view;
            _onDrillConcept = onDrillConcept;
            if (_view == null || _ctx == null) return;

            _view.ModeDocsQuizButton?.onClick.AddListener(() => SetVaultGraphVisible(false));
            _view.ModeVaultGraphButton?.onClick.AddListener(() => SetVaultGraphVisible(true));
            _view.OcrImportButton?.onClick.AddListener(() => OnOcrImportClickedAsync().SafeFireAndForget(nameof(OnOcrImportClickedAsync)));
            _view.RefreshEmbeddingsButton?.onClick.AddListener(() => OnRefreshEmbeddingsClickedAsync().SafeFireAndForget(nameof(OnRefreshEmbeddingsClickedAsync)));
        }

        public void SetVaultGraphVisible(bool show)
        {
            _showingVaultGraph = show;
            if (_view == null) return;
            if (_view.DocsQuizSubBodyRoot != null) _view.DocsQuizSubBodyRoot.SetActive(!show);
            if (_view.VaultGraphSubBodyRoot != null) _view.VaultGraphSubBodyRoot.SetActive(show);
            SetHighlight(_view.ModeDocsQuizButton, !show, DesktopUiTheme.AccentCyan, DesktopUiTheme.TextMuted);
            SetHighlight(_view.ModeVaultGraphButton, show, DesktopUiTheme.AccentAmber, DesktopUiTheme.TextMuted);
            if (show) SyncFromState();
        }

        public void SyncFromState()
        {
            if (_disposed || _view == null || _ctx?.RagStudyService == null) return;
            LocalRagStudyService rag = _ctx.RagStudyService;
            StudyVaultStatsDto stats = rag.GetVaultStats();

            if (_view.VaultCapacityText != null)
            {
                string diskLabel = stats.DiskUsageBytes >= 1024 * 1024
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB", stats.DiskUsageBytes / (1024.0 * 1024.0))
                    : string.Format(CultureInfo.InvariantCulture, "{0} KB", Math.Max(0, (int)(stats.DiskUsageBytes / 1024)));
                string storageTag = stats.IsShardedVault ? $"Sharded DPAPI ({diskLabel})" : "Local Vault";
                _view.VaultCapacityText.text = string.Format(
                    CultureInfo.InvariantCulture,
                    "Vault: {0:N0} / {1:N0} docs • {2:N0} / {3:N0} chunks • {4}",
                    stats.DocumentCount, stats.MaxDocuments, stats.TotalChunkCount, stats.MaxTotalChunks, storageTag);
            }

            if (_view.VectorBackendBadgeText != null)
            {
                _view.VectorBackendBadgeText.text = string.Format(
                    CultureInfo.InvariantCulture,
                    "Hybrid: {0} • {1:N0} vectors • {2} concepts / {3} edges • {4} OCR diagrams",
                    stats.VectorBackendLabel, stats.VectorChunkCount, stats.ConceptNodeCount, stats.ConceptEdgeCount, stats.OcrDiagramChunkCount);
            }

            RebuildConceptList(rag.GetWeakestConcepts(topN: 10));
        }

        private void RebuildConceptList(IReadOnlyList<StudyConceptNodeDto> concepts)
        {
            if (_view?.ConceptListContent == null || _ctx?.Theme == null) return;
            RectTransform list = _view.ConceptListContent;
            for (int i = list.childCount - 1; i >= 0; i--)
            {
                GameObject child = list.GetChild(i).gameObject;
                if (Application.isPlaying) UnityEngine.Object.Destroy(child);
                else UnityEngine.Object.DestroyImmediate(child);
            }

            if (concepts == null || concepts.Count == 0)
            {
                DesktopUiTheme.CreateText(
                    "NoConceptsLabel", list, _ctx.Theme,
                    "Index study docs or OCR diagrams to build your Concept Knowledge-Graph.",
                    9.0f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Italic, wrap: true);
                return;
            }

            for (int i = 0; i < concepts.Count; i++)
            {
                StudyConceptNodeDto node = concepts[i];
                if (node == null) continue;

                int pct = Mathf.Clamp(Mathf.RoundToInt(node.mastery01 * 100f), 0, 100);
                Color masteryColor = pct < 40
                    ? DesktopUiTheme.AccentDanger
                    : (pct < 70 ? DesktopUiTheme.AccentAmber : DesktopUiTheme.AccentEmerald);

                RectTransform row = DesktopUiTheme.CreateRow($"ConceptRow_{i}", list, 4f, 26f);
                Image pill = DesktopUiTheme.CreatePanel(
                    "ConceptBadge", row, _ctx.Theme.RoundedPanelSprite, DesktopUiTheme.PanelCardBg,
                    _ctx.Theme.RoundedBorderSprite, masteryColor, raycastTarget: false);
                pill.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                int docCnt = node.docIds?.Count ?? 0;
                TextMeshProUGUI lbl = DesktopUiTheme.CreateText(
                    "ConceptLbl", pill.transform, _ctx.Theme,
                    $"{node.label}  •  {pct}% mastery ({node.mentionCount}x, {docCnt} doc{(docCnt == 1 ? "" : "s")})",
                    8.8f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: false, tabularNumerals: true);
                lbl.enableAutoSizing = true;
                lbl.fontSizeMin = 7.4f;
                lbl.fontSizeMax = 8.8f;
                lbl.overflowMode = TextOverflowModes.Truncate;
                DesktopUiTheme.StretchFill(lbl.rectTransform, 6f, 1f);

                string cid = node.conceptId;
                Button drillBtn = DesktopUiTheme.CreateButton(
                    $"DrillBtn_{i}", row, _ctx.Theme, "Drill",
                    DesktopUiTheme.ButtonActiveBg, masteryColor, 8.6f, 44f, 24f, pill: true, out _);
                drillBtn.onClick.AddListener(() =>
                {
                    SetVaultGraphVisible(false);
                    _onDrillConcept?.Invoke(cid);
                });
            }
        }

        private async Task OnOcrImportClickedAsync()
        {
            if (_disposed || _isBusy || _ctx?.RagStudyService == null || _ctx.WindowAdapter == null) return;
            _ctx.ResetPointerIdle();

            string path = _ctx.WindowAdapter.OpenFileDialog(
                "Select Study PDF or Diagram Image for OCR",
                "PDF & Diagrams (*.pdf;*.png;*.jpg;*.jpeg;*.webp)\0*.pdf;*.png;*.jpg;*.jpeg;*.webp\0All Files (*.*)\0*.*\0",
                "pdf");
            if (string.IsNullOrWhiteSpace(path)) return;

            _isBusy = true;
            SetOcrStatus("Running bounded Slot-3 diagram OCR (untrusted RAG taint enforced)...", DesktopUiTheme.AccentCyan);
            try
            {
                var result = await _ctx.RagStudyService.IngestFileWithDiagramOcrAsync(path);
                if (_disposed) return;
                if (result.Record == null)
                {
                    SetOcrStatus(string.IsNullOrEmpty(result.Error) ? "Failed to ingest diagram/PDF." : result.Error, DesktopUiTheme.AccentDanger);
                }
                else
                {
                    SetOcrStatus(
                        $"Indexed {result.Record.fileName} ({result.Record.chunkCount} chunks, {result.OcrDiagramCount} OCR diagrams).",
                        DesktopUiTheme.AccentEmerald);
                    SyncFromState();
                }
            }
            catch (Exception ex)
            {
                SetOcrStatus($"OCR ingest error: {ex.Message}", DesktopUiTheme.AccentDanger);
            }
            finally
            {
                _isBusy = false;
            }
        }

        private async Task OnRefreshEmbeddingsClickedAsync()
        {
            if (_disposed || _isBusy || _ctx?.RagStudyService == null) return;
            _ctx.ResetPointerIdle();
            _isBusy = true;
            SetOcrStatus("Probing local loopback /v1/embeddings or /api/embed...", DesktopUiTheme.AccentCyan);
            try
            {
                IReadOnlyList<RagDocumentSummaryDto> docs = _ctx.RagStudyService.GetDocumentSummaries();
                int upgraded = 0;
                for (int i = 0; i < docs.Count; i++)
                {
                    if (_disposed) return;
                    if (await _ctx.RagStudyService.RefreshDocumentEmbeddingsAsync(docs[i].docId))
                    {
                        upgraded++;
                    }
                    else
                    {
                        break;
                    }
                }
                if (_disposed) return;
                if (upgraded > 0)
                {
                    SetOcrStatus($"Upgraded {upgraded} document(s) to local dense embeddings.", DesktopUiTheme.AccentEmerald);
                }
                else
                {
                    SetOcrStatus("Local embedding endpoint offline — using deterministic Offline Hash-256 dense vectors.", DesktopUiTheme.AccentAmber);
                }
                SyncFromState();
            }
            catch (Exception ex)
            {
                SetOcrStatus($"Embedding refresh error: {ex.Message}", DesktopUiTheme.AccentDanger);
            }
            finally
            {
                _isBusy = false;
            }
        }

        private void SetOcrStatus(string message, Color color)
        {
            if (_view?.OcrStatusText == null) return;
            _view.OcrStatusText.text = message;
            _view.OcrStatusText.color = color;
        }

        private static void SetHighlight(Button btn, bool active, Color activeText, Color inactiveText)
        {
            if (btn == null) return;
            if (btn.targetGraphic != null) btn.targetGraphic.color = active ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            TextMeshProUGUI lbl = btn.GetComponentInChildren<TextMeshProUGUI>();
            if (lbl != null) lbl.color = active ? activeText : inactiveText;
        }

        public void Dispose()
        {
            _disposed = true;
        }
    }
}
