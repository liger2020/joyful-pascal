using System;
using System.Collections.Generic;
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
    /// Controls the Memory Mind Map modal (category filters, pin/delete, distillation)
    /// and the Local MCP Bridge modal (consent card, approved paths, daily briefings, audit log).
    /// </summary>
    internal sealed class MemoryAndMcpController : IDrawerController
    {
        private DesktopUiControllerContext _ctx;
        private MemoryCategory? _memoryMapFilter;
        private MemoryCategory _memoryMapAddCategory = MemoryCategory.Preferences;
        private string _activePendingConsentId = string.Empty;

        public ActiveDrawer DrawerKind => ActiveDrawer.MemoryMindMap;
        public GameObject RootObject => _ctx?.View?.MemoryMindMapModalRoot;

        /// <summary>
        /// Binds Memory Mind Map and Local MCP Bridge controls.
        /// </summary>
        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            BindMemoryMindMapCallbacks();
            BindMcpBridgeCallbacks();
        }

        public void OnActivated()
        {
            RebuildMemoryMindMapList();
            _ctx?.View?.MemoryMindMapModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        public void OnMcpBridgeActivated()
        {
            SyncMcpBridgeControls();
            _ctx?.View?.McpBridgeModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        public void SyncFromState()
        {
            RebuildMemoryMindMapList();
            SyncMcpBridgeControls();
        }

        public void Tick(float dt) { }
        public void Dispose() { }

        public void HandleMemoryMindMapUpdated(MemoryMindMapUpdatedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            _ctx.RebuildMemoriesList();
            if (_ctx.View.MemoryMindMapModalRoot != null && _ctx.View.MemoryMindMapModalRoot.activeSelf)
            {
                RebuildMemoryMindMapList();
            }
        }

        public void HandleMcpConsentRequested(McpConsentRequestedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            _activePendingConsentId = evt.Request?.RequestId ?? string.Empty;
            SyncMcpBridgeControls();
        }

        public void HandleMcpBridgeStateChanged(McpBridgeStateChangedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            if (_ctx.View.McpBridgeModalRoot != null && _ctx.View.McpBridgeModalRoot.activeSelf)
            {
                SyncMcpBridgeControls();
            }
        }

        public void RebuildMemoryMindMapList()
        {
            DesktopUiView view = _ctx?.View;
            if (view?.MemoryMapListContent == null || _ctx.Theme == null || _ctx.Storage == null) return;

            foreach (var kvp in view.MemoryMapFilterButtons)
            {
                bool active = (!_memoryMapFilter.HasValue && string.Equals(kvp.Key, "All", StringComparison.OrdinalIgnoreCase)) ||
                              (_memoryMapFilter.HasValue && string.Equals(kvp.Key, MemoryCategoryHelper.ToDisplayString(_memoryMapFilter.Value), StringComparison.OrdinalIgnoreCase));
                Image img = kvp.Value != null ? kvp.Value.GetComponent<Image>() : null;
                if (img != null) img.color = active ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
            }

            IReadOnlyList<MemoryBlockDto> all = _ctx.Storage.LoadMemoryBlocks();
            if (view.MemoryMapStatsText != null)
            {
                bool autoOn = _ctx.DesktopSettings == null || _ctx.DesktopSettings.memoryDistillationEnabled;
                view.MemoryMapStatsText.text = $"{all.Count} memory block(s)  •  Idle distillation: {(autoOn ? "On" : "Off")}";
                view.MemoryMapStatsText.color = DesktopUiTheme.AccentCyan;
            }

            DesktopUiControllerContext.ClearChildren(view.MemoryMapListContent);
            int shown = 0;
            for (int i = 0; i < all.Count; i++)
            {
                MemoryBlockDto b = all[i];
                if (b == null) continue;
                if (_memoryMapFilter.HasValue &&
                    !string.Equals(b.category, MemoryCategoryHelper.ToDisplayString(_memoryMapFilter.Value), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                shown++;
                string blockId = b.id;
                RectTransform row = DesktopUiTheme.CreateRow($"MemBlock_{i}", view.MemoryMapListContent, 4f, 28f);
                Image rowBg = row.gameObject.AddComponent<Image>();
                rowBg.color = DesktopUiTheme.PanelCardBg;

                string label = $"[{MemoryCategoryHelper.Normalize(b.category)}] {b.content}";
                TextMeshProUGUI txt = DesktopUiTheme.CreateText("Txt", row, _ctx.Theme, label, 10f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, wrap: true);
                txt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                Button pinBtn = DesktopUiTheme.CreateButton("PinBtn", row, _ctx.Theme, b.isPinned ? "Pinned" : "Pin", b.isPinned ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg, b.isPinned ? DesktopUiTheme.AccentCyan : DesktopUiTheme.TextMuted, 9f, 44f, 22f, true, out _);
                pinBtn.onClick.AddListener(() =>
                {
                    if (_ctx.MemoryDistillationService != null)
                    {
                        _ctx.MemoryDistillationService.TogglePin(blockId);
                    }
                    else
                    {
                        var list = new List<MemoryBlockDto>(_ctx.Storage.LoadMemoryBlocks());
                        for (int k = 0; k < list.Count; k++)
                        {
                            if (string.Equals(list[k].id, blockId, StringComparison.Ordinal))
                            {
                                list[k].isPinned = !list[k].isPinned;
                                break;
                            }
                        }
                        _ctx.Storage.SaveMemoryBlocks(list);
                    }
                    RebuildMemoryMindMapList();
                    _ctx.RebuildMemoriesList();
                });

                Button delBtn = DesktopUiTheme.CreateButton("DelBtn", row, _ctx.Theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 9.5f, 22f, 22f, true, out _);
                delBtn.onClick.AddListener(() =>
                {
                    if (_ctx.MemoryDistillationService != null)
                    {
                        _ctx.MemoryDistillationService.DeleteBlock(blockId);
                    }
                    else
                    {
                        var list = new List<MemoryBlockDto>(_ctx.Storage.LoadMemoryBlocks());
                        list.RemoveAll(item => string.Equals(item.id, blockId, StringComparison.Ordinal));
                        _ctx.Storage.SaveMemoryBlocks(list);
                    }
                    RebuildMemoryMindMapList();
                    _ctx.RebuildMemoriesList();
                });
            }

            if (shown == 0)
            {
                DesktopUiTheme.CreateText("EmptyMemMap", view.MemoryMapListContent, _ctx.Theme, "No memory blocks in this category yet.", 10.5f, DesktopUiTheme.TextMuted);
            }
        }

        public void SyncMcpBridgeControls()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;
            bool prevSuppress = _ctx.SuppressUiEvents;
            _ctx.SuppressUiEvents = true;
            try
            {
                if (_ctx.DesktopSettings != null)
                {
                    if (view.McpIcsPathInput != null) view.McpIcsPathInput.text = _ctx.DesktopSettings.mcpCalendarIcsPath ?? string.Empty;
                    if (view.McpGitPathInput != null) view.McpGitPathInput.text = _ctx.DesktopSettings.mcpGitRepoPath ?? string.Empty;
                    if (view.McpNotesDirInput != null) view.McpNotesDirInput.text = _ctx.DesktopSettings.mcpStudyNotesDir ?? string.Empty;
                    if (view.McpDailyBriefingToggle != null) view.McpDailyBriefingToggle.isOn = _ctx.DesktopSettings.dailyBriefingEnabled;
                }

                PendingMcpConsentRequest pending = _ctx.McpBridgeService != null && _ctx.McpBridgeService.PendingConsents.Count > 0
                    ? _ctx.McpBridgeService.PendingConsents[0]
                    : null;
                _activePendingConsentId = pending != null ? pending.RequestId : string.Empty;
                if (view.McpConsentCardRoot != null) view.McpConsentCardRoot.SetActive(pending != null);
                if (pending != null && view.McpConsentSummaryText != null)
                {
                    view.McpConsentSummaryText.text = $"Consent Required: {pending.ToolName} ({pending.Scope}) — {pending.ArgumentsSummary}";
                }
                SyncConsentTaintAndDryRun(view, pending);

                if (view.McpPermissionsListContent != null && _ctx.Theme != null && _ctx.McpBridgeService != null)
                {
                    DesktopUiControllerContext.ClearChildren(view.McpPermissionsListContent);
                    IReadOnlyList<McpToolDescriptor> tools = _ctx.McpBridgeService.Tools;
                    for (int i = 0; i < tools.Count; i++)
                    {
                        McpToolDescriptor tool = tools[i];
                        McpPermissionDecision dec = _ctx.McpBridgeService.GetToolPermission(tool.ToolName);
                        RectTransform row = DesktopUiTheme.CreateRow($"McpPermRow_{i}", view.McpPermissionsListContent, 4f, 22f);
                        string shortName = tool.Scope == McpAccessScope.ReadWrite ? $"{tool.ToolName} [W]" : tool.ToolName;
                        TextMeshProUGUI nameLbl = DesktopUiTheme.CreateText($"PermName_{i}", row, _ctx.Theme, shortName, 9.0f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
                        nameLbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                        string decLabel = dec switch
                        {
                            McpPermissionDecision.AllowReadOnly => "Read-Only",
                            McpPermissionDecision.Deny => "Deny",
                            _ => "Ask"
                        };
                        Color decColor = dec switch
                        {
                            McpPermissionDecision.AllowReadOnly => DesktopUiTheme.AccentEmerald,
                            McpPermissionDecision.Deny => DesktopUiTheme.AccentDanger,
                            _ => DesktopUiTheme.AccentCyan
                        };
                        string capturedName = tool.ToolName;
                        Button cycleBtn = DesktopUiTheme.CreateButton($"PermCycle_{i}", row, _ctx.Theme, decLabel, DesktopUiTheme.ButtonBg, decColor, 8.8f, 64f, 21f, true, out _);
                        cycleBtn.onClick.AddListener(() =>
                        {
                            _ctx.McpBridgeService?.CycleToolPermission(capturedName);
                            SyncMcpBridgeControls();
                        });
                        if (dec != McpPermissionDecision.AskBeforeRun)
                        {
                            Button resetBtn = DesktopUiTheme.CreateButton($"PermReset_{i}", row, _ctx.Theme, "Reset", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 8.5f, 44f, 21f, true, out _);
                            resetBtn.onClick.AddListener(() =>
                            {
                                _ctx.McpBridgeService?.ResetToolPermission(capturedName);
                                SyncMcpBridgeControls();
                            });
                        }
                    }
                }

                RebuildUndoJournalList(view);

                if (view.McpAuditListContent != null && _ctx.Theme != null)
                {
                    DesktopUiControllerContext.ClearChildren(view.McpAuditListContent);
                    IReadOnlyList<McpAuditEntryDto> entries = _ctx.McpBridgeService != null
                        ? _ctx.McpBridgeService.GetRecentAuditEntries(8)
                        : (_ctx.Storage != null ? _ctx.Storage.LoadMcpStore().auditLog : Array.Empty<McpAuditEntryDto>());
                    if (entries.Count == 0)
                    {
                        DesktopUiTheme.CreateText("EmptyAudit", view.McpAuditListContent, _ctx.Theme, "No MCP tool calls recorded yet.", 9.5f, DesktopUiTheme.TextMuted);
                    }
                    else
                    {
                        for (int i = 0; i < entries.Count; i++)
                        {
                            McpAuditEntryDto e = entries[i];
                            string taintPrefix = !string.IsNullOrWhiteSpace(e.taintLabel) ? $"[TAINT:{e.taintLabel}] " : string.Empty;
                            string line = $"{taintPrefix}[{e.decision}] {e.toolName}: {e.summary}";
                            Color lineColor = !string.IsNullOrWhiteSpace(e.taintLabel) ? DesktopUiTheme.AccentAmber : DesktopUiTheme.TextMuted;
                            DesktopUiTheme.CreateText($"Audit_{i}", view.McpAuditListContent, _ctx.Theme, line, 9.5f, lineColor, TextAlignmentOptions.MidlineLeft, wrap: true);
                        }
                    }
                }
            }
            finally
            {
                _ctx.SuppressUiEvents = prevSuppress;
            }
        }

        private void BindMemoryMindMapCallbacks()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;
            view.MemoryMapCloseButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.None));
            DesktopUiControllerContext.BindButtonDictionary(view.MemoryMapFilterButtons, filterKey =>
            {
                _memoryMapFilter = string.Equals(filterKey, "All", StringComparison.OrdinalIgnoreCase)
                    ? (MemoryCategory?)null
                    : MemoryCategoryHelper.Parse(filterKey);
                RebuildMemoryMindMapList();
            });

            view.MemoryMapAddCategoryButton?.onClick.AddListener(() =>
            {
                _memoryMapAddCategory = (MemoryCategory)(((int)_memoryMapAddCategory + 1) % 4);
                if (view.MemoryMapAddCategoryLabel != null)
                {
                    view.MemoryMapAddCategoryLabel.text = MemoryCategoryHelper.ToDisplayString(_memoryMapAddCategory);
                }
            });

            view.MemoryMapAddButton?.onClick.AddListener(OnAddMemoryBlockClicked);
            view.MemoryMapInputField?.onSubmit.AddListener(_ => OnAddMemoryBlockClicked());
            view.MemoryMapDistillButton?.onClick.AddListener(() => OnDistillMemoryNowClickedAsync().SafeFireAndForget(nameof(OnDistillMemoryNowClickedAsync)));
        }

        private void BindMcpBridgeCallbacks()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;
            view.McpCloseButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.None));
            view.McpApproveOnceButton?.onClick.AddListener(() => ResolvePendingUiConsent(McpConsentResolution.ApproveOnce));
            view.McpAllowReadOnlyButton?.onClick.AddListener(() => ResolvePendingUiConsent(McpConsentResolution.AllowReadOnly));
            view.McpDenyButton?.onClick.AddListener(() => ResolvePendingUiConsent(McpConsentResolution.Deny));

            view.McpIcsPathInput?.onEndEdit.AddListener(_ => SaveMcpPathsFromInputs());
            view.McpIcsBrowseButton?.onClick.AddListener(OnBrowseMcpIcsClicked);
            view.McpGitPathInput?.onEndEdit.AddListener(_ => SaveMcpPathsFromInputs());
            view.McpNotesDirInput?.onEndEdit.AddListener(_ => SaveMcpPathsFromInputs());

            view.McpIcsTestButton?.onClick.AddListener(() => RunMcpToolFromUiAsync(LocalIcsCalendarAdapter.ToolName).SafeFireAndForget(nameof(RunMcpToolFromUiAsync)));
            view.McpGitTestButton?.onClick.AddListener(() => RunMcpToolFromUiAsync(LocalGitAndBuildLogAdapter.ToolName).SafeFireAndForget(nameof(RunMcpToolFromUiAsync)));
            view.McpNotesTestButton?.onClick.AddListener(() => RunMcpToolFromUiAsync(LocalStudyNotesAdapter.ListSearchToolName).SafeFireAndForget(nameof(RunMcpToolFromUiAsync)));
            view.McpResetAllPermissionsButton?.onClick.AddListener(() =>
            {
                _ctx.McpBridgeService?.ResetAllToolPermissions();
                if (view.McpStatusText != null)
                {
                    view.McpStatusText.text = "All MCP tool permissions reset to AskBeforeRun.";
                    view.McpStatusText.color = DesktopUiTheme.AccentEmerald;
                }
                SyncMcpBridgeControls();
            });

            view.McpDailyBriefingToggle?.onValueChanged.AddListener(val =>
            {
                if (_ctx.SuppressUiEvents || _ctx.DesktopSettings == null) return;
                _ctx.DesktopSettings.dailyBriefingEnabled = val;
                _ctx.SaveDesktopSettings();
                SyncMcpBridgeControls();
            });
            view.McpMorningBriefingButton?.onClick.AddListener(() => TriggerBriefingFromUiAsync(DailyBriefingKind.Morning).SafeFireAndForget(nameof(TriggerBriefingFromUiAsync)));
            view.McpEveningBriefingButton?.onClick.AddListener(() => TriggerBriefingFromUiAsync(DailyBriefingKind.Evening).SafeFireAndForget(nameof(TriggerBriefingFromUiAsync)));
            view.U14InfraView?.McpUndoLastButton?.onClick.AddListener(OnUndoLastWriteClicked);
        }

        private void SyncConsentTaintAndDryRun(DesktopUiView view, PendingMcpConsentRequest pending)
        {
            U14InfraUiView u14 = view?.U14InfraView;
            bool isTainted = pending != null && pending.Taint != null && pending.Taint.IsTainted;
            if (view.McpAllowReadOnlyButton != null)
            {
                bool canAllowReadOnly = pending != null && pending.Scope == McpAccessScope.ReadOnly && !isTainted;
                view.McpAllowReadOnlyButton.gameObject.SetActive(canAllowReadOnly);
            }
            if (u14 == null) return;

            if (u14.McpConsentTaintBannerRoot != null)
            {
                u14.McpConsentTaintBannerRoot.SetActive(isTainted);
                if (isTainted && u14.McpConsentTaintBannerText != null)
                {
                    string prov = string.IsNullOrWhiteSpace(pending.Taint.ProvenanceSummary)
                        ? "Untrusted prompt context active"
                        : pending.Taint.ProvenanceSummary;
                    u14.McpConsentTaintBannerText.text = $"TAINT FIREWALL [{pending.Taint.SourceLabel}]: {prov}. Explicit confirmation required.";
                }
            }

            if (u14.McpConsentDryRunDiffText != null)
            {
                McpDryRunPreview preview = pending?.DryRunPreview;
                bool showDiff = preview != null && !string.IsNullOrWhiteSpace(preview.ProposedDiffPreview);
                u14.McpConsentDryRunDiffText.gameObject.SetActive(showDiff);
                if (showDiff)
                {
                    string rev = preview.IsReversible ? "Reversible (Undo Journal)" : "Read-Only";
                    u14.McpConsentDryRunDiffText.text = $"Dry-Run [{rev}] -> {preview.TargetPathOrStore}\n{preview.ProposedDiffPreview}";
                }
            }
        }

        private void RebuildUndoJournalList(DesktopUiView view)
        {
            RectTransform listRoot = view?.U14InfraView?.McpUndoJournalListContent;
            if (listRoot == null || _ctx.Theme == null) return;
            DesktopUiControllerContext.ClearChildren(listRoot);

            IReadOnlyList<McpUndoJournalEntryDto> entries = _ctx.McpBridgeService != null
                ? _ctx.McpBridgeService.GetRecentUndoEntries(6)
                : (_ctx.McpUndoJournal != null ? _ctx.McpUndoJournal.GetRecentEntries(6) : Array.Empty<McpUndoJournalEntryDto>());
            if (entries.Count == 0)
            {
                DesktopUiTheme.CreateText("EmptyUndo", listRoot, _ctx.Theme, "No reversible write actions recorded yet.", 9.2f, DesktopUiTheme.TextMuted);
                return;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                McpUndoJournalEntryDto entry = entries[i];
                string capturedId = entry.entryId;
                RectTransform row = DesktopUiTheme.CreateRow($"UndoRow_{i}", listRoot, 4f, 24f);
                string taintTag = !string.IsNullOrWhiteSpace(entry.taintLabel) ? $"[{entry.taintLabel}] " : string.Empty;
                string statusTag = entry.rolledBack ? "[Undone] " : string.Empty;
                TextMeshProUGUI lbl = DesktopUiTheme.CreateText(
                    $"UndoLbl_{i}", row, _ctx.Theme, $"{statusTag}{taintTag}{entry.toolName}: {entry.summary}",
                    9.0f, entry.rolledBack ? DesktopUiTheme.TextMuted : DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, wrap: true);
                lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                if (!entry.rolledBack)
                {
                    Button undoBtn = DesktopUiTheme.CreateButton($"UndoBtn_{i}", row, _ctx.Theme, "Undo", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentAmber, 8.8f, 48f, 21f, true, out _);
                    undoBtn.onClick.AddListener(() => OnUndoEntryClicked(capturedId));
                }
            }
        }

        private void OnUndoLastWriteClicked()
        {
            McpUndoResult res = _ctx.McpBridgeService != null
                ? _ctx.McpBridgeService.UndoLastWrite()
                : _ctx.McpUndoJournal?.UndoLastActive();
            ApplyUndoResult(res);
        }

        private void OnUndoEntryClicked(string entryId)
        {
            McpUndoResult res = _ctx.McpBridgeService != null
                ? _ctx.McpBridgeService.UndoEntry(entryId)
                : _ctx.McpUndoJournal?.RollbackEntry(entryId);
            ApplyUndoResult(res);
        }

        private void ApplyUndoResult(McpUndoResult res)
        {
            if (res == null || _ctx.View == null) return;
            if (_ctx.View.McpStatusText != null)
            {
                _ctx.View.McpStatusText.text = res.Summary;
                _ctx.View.McpStatusText.color = res.Success ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentAmber;
            }
            _ctx.RebuildTasksAndReminders();
            SyncMcpBridgeControls();
        }

        private void OnBrowseMcpIcsClicked()
        {
            DesktopUiView view = _ctx?.View;
            if (view == null) return;
            _ctx.ResetPointerIdle();
            string selected = _ctx.WindowAdapter?.OpenFileDialog(
                "Select Calendar (.ics)",
                "Calendar Files (*.ics)|*.ics|All Files (*.*)|*.*",
                "ics");
            if (string.IsNullOrWhiteSpace(selected)) return;
            if (view.McpIcsPathInput != null) view.McpIcsPathInput.text = selected;
            SaveMcpPathsFromInputs();
            if (view.McpStatusText != null)
            {
                view.McpStatusText.text = $"Selected calendar: {System.IO.Path.GetFileName(selected)}";
                view.McpStatusText.color = DesktopUiTheme.AccentCyan;
            }
            SyncMcpBridgeControls();
        }

        private void OnAddMemoryBlockClicked()
        {
            DesktopUiView view = _ctx?.View;
            if (view?.MemoryMapInputField == null) return;
            string text = view.MemoryMapInputField.text;
            if (string.IsNullOrWhiteSpace(text)) return;

            if (_ctx.MemoryDistillationService != null)
            {
                _ctx.MemoryDistillationService.AddBlock(_memoryMapAddCategory, text, isPinned: true);
            }
            else if (_ctx.Storage != null)
            {
                var list = new List<MemoryBlockDto>(_ctx.Storage.LoadMemoryBlocks());
                long nowMs = _ctx.CompanionContext?.Clock != null
                    ? _ctx.CompanionContext.Clock.UtcNowMs
                    : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                list.Add(new MemoryBlockDto
                {
                    id = Guid.NewGuid().ToString("N"),
                    category = MemoryCategoryHelper.ToDisplayString(_memoryMapAddCategory),
                    content = text.Trim(),
                    confidence = 1.0f,
                    createdAtMs = nowMs,
                    updatedAtMs = nowMs,
                    sourceSessionId = "manual",
                    isPinned = true
                });
                _ctx.Storage.SaveMemoryBlocks(list);
            }

            view.MemoryMapInputField.text = string.Empty;
            RebuildMemoryMindMapList();
            _ctx.RebuildMemoriesList();
        }

        private async Task OnDistillMemoryNowClickedAsync()
        {
            if (_ctx.MemoryDistillationService == null || _ctx.IsShutdown) return;
            try
            {
                await _ctx.MemoryDistillationService.DistillNowAsync(_ctx.ShutdownToken);
                if (!_ctx.IsShutdown && _ctx.View != null)
                {
                    RebuildMemoryMindMapList();
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown)
                {
                    Debug.LogWarning($"[DesktopCompanionUi] DistillNow failed: {ex.Message}");
                    if (_ctx.View?.MemoryMapStatsText != null)
                    {
                        _ctx.View.MemoryMapStatsText.text = $"Distillation failed: {ex.Message}";
                        _ctx.View.MemoryMapStatsText.color = DesktopUiTheme.AccentDanger;
                    }
                }
            }
        }

        private void SaveMcpPathsFromInputs()
        {
            DesktopUiView view = _ctx?.View;
            if (_ctx.SuppressUiEvents || _ctx.DesktopSettings == null || view == null) return;
            if (view.McpIcsPathInput != null) _ctx.DesktopSettings.mcpCalendarIcsPath = view.McpIcsPathInput.text?.Trim() ?? string.Empty;
            if (view.McpGitPathInput != null) _ctx.DesktopSettings.mcpGitRepoPath = view.McpGitPathInput.text?.Trim() ?? string.Empty;
            if (view.McpNotesDirInput != null) _ctx.DesktopSettings.mcpStudyNotesDir = view.McpNotesDirInput.text?.Trim() ?? string.Empty;
            _ctx.SaveDesktopSettings();
        }

        private async Task RunMcpToolFromUiAsync(string toolName)
        {
            if (_ctx.McpBridgeService == null || _ctx.IsShutdown) return;
            SaveMcpPathsFromInputs();
            try
            {
                McpToolExecutionResult res = await _ctx.McpBridgeService.InvokeToolAsync(toolName, ct: _ctx.ShutdownToken);
                if (_ctx.IsShutdown || _ctx.View == null) return;
                if (_ctx.View.McpStatusText != null)
                {
                    _ctx.View.McpStatusText.text = res.Summary;
                    _ctx.View.McpStatusText.color = res.Success ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentAmber;
                }
                SyncMcpBridgeControls();
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown && _ctx.View?.McpStatusText != null)
                {
                    _ctx.View.McpStatusText.text = $"Tool error: {ex.Message}";
                    _ctx.View.McpStatusText.color = DesktopUiTheme.AccentDanger;
                }
            }
        }

        private async Task TriggerBriefingFromUiAsync(DailyBriefingKind kind)
        {
            if (_ctx.McpBridgeService == null || _ctx.IsShutdown) return;
            SaveMcpPathsFromInputs();
            try
            {
                string summary = await _ctx.McpBridgeService.BuildDailyBriefingAsync(kind, forceManual: true, ct: _ctx.ShutdownToken);
                if (!_ctx.IsShutdown && _ctx.View?.McpStatusText != null)
                {
                    _ctx.View.McpStatusText.text = summary;
                    _ctx.View.McpStatusText.color = DesktopUiTheme.AccentCyan;
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored on shutdown
            }
            catch (Exception ex)
            {
                if (!_ctx.IsShutdown && _ctx.View?.McpStatusText != null)
                {
                    _ctx.View.McpStatusText.text = $"Briefing error: {ex.Message}";
                    _ctx.View.McpStatusText.color = DesktopUiTheme.AccentDanger;
                }
            }
        }

        private void ResolvePendingUiConsent(McpConsentResolution resolution)
        {
            if (_ctx.McpBridgeService == null || string.IsNullOrEmpty(_activePendingConsentId)) return;
            _ctx.McpBridgeService.ResolvePendingConsent(_activePendingConsentId, resolution);
            _activePendingConsentId = string.Empty;
            SyncMcpBridgeControls();
        }
    }
}
