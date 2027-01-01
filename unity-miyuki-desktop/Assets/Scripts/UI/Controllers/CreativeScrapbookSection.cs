using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Collaborator section owned by <see cref="CreativePhotoDiarySection"/> managing the
    /// Living Memory Scrapbook &amp; Anniversary Episodes sub-panel inside Creative Studio Tab 2
    /// without adding a 16th drawer controller (_controllers.Count remains 15).
    /// </summary>
    internal sealed class CreativeScrapbookSection : IUiSectionController
    {
        private readonly DesktopUiControllerContext _ctx;
        private ScrapbookUiView _view;
        private bool _showingScrapbookMode;
        private string _selectedChapterId = string.Empty;
        private bool _disposed;

        public bool IsShowingScrapbookMode => _showingScrapbookMode;

        public CreativeScrapbookSection(DesktopUiControllerContext ctx)
        {
            _ctx = ctx;
        }

        public void Bind(CreativeStudioModalView creativeView)
        {
            _view = creativeView?.ScrapbookView;
            if (_view == null) return;

            _view.ModeDiaryButton?.onClick.AddListener(() => SelectSubMode(showScrapbook: false));
            _view.ModeScrapbookButton?.onClick.AddListener(() => SelectSubMode(showScrapbook: true));
            _view.AutoCurateDraftButton?.onClick.AddListener(OnAutoCurateDraftClicked);
            _view.PreviewSaveApproveButton?.onClick.AddListener(OnSaveApprovePreviewClicked);
            _view.PreviewFrameWallButton?.onClick.AddListener(() =>
                OnFrameSelectedChapterAsync().SafeFireAndForget(nameof(OnFrameSelectedChapterAsync)));
            _view.PreviewPlayFinaleButton?.onClick.AddListener(() =>
                OnPlayAnniversaryEpisodeClicked(LivingScrapbookService.EpisodeSeasonFinaleId));
            _view.PreviewRedactButton?.onClick.AddListener(OnRedactSelectedChapterClicked);
            _view.PreviewDeleteButton?.onClick.AddListener(OnDeleteSelectedChapterClicked);

            foreach (var kvp in _view.EpisodeButtons)
            {
                string epId = kvp.Key;
                kvp.Value?.onClick.AddListener(() => OnPlayAnniversaryEpisodeClicked(epId));
            }

            if (_view.MemoryMapJumpButton == null && _ctx?.View?.MemoryMindMapModalRoot != null)
            {
                Transform jumpTf = _ctx.View.MemoryMindMapModalRoot.transform.Find("Header/ScrapbookJumpBtn");
                if (jumpTf != null) _view.MemoryMapJumpButton = jumpTf.GetComponent<Button>();
            }
            _view.MemoryMapJumpButton?.onClick.AddListener(OnJumpFromMemoryMapClicked);

            WireTypingRelay(_view.PreviewTitleInput);
            WireTypingRelay(_view.PreviewSummaryInput);

            _ctx?.EventBus?.Subscribe<ScrapbookStateUpdatedEvent>(HandleScrapbookUpdated);
            SelectSubMode(showScrapbook: false);
        }

        public void SelectSubMode(bool showScrapbook)
        {
            _showingScrapbookMode = showScrapbook;
            if (_view == null) return;

            _view.PhotoDiarySubBodyRoot?.SetActive(!showScrapbook);
            _view.ScrapbookSubBodyRoot?.SetActive(showScrapbook);

            SetTabPillColor(_view.ModeDiaryButton, !showScrapbook);
            SetTabPillColor(_view.ModeScrapbookButton, showScrapbook);

            if (showScrapbook)
            {
                SyncControls(rebuildTimeline: true);
            }
        }

        public void SyncControls(bool rebuildTimeline)
        {
            if (_disposed || _view == null) return;
            LivingScrapbookService svc = _ctx?.LivingScrapbookService;
            if (svc == null) return;

            ScrapbookMetricsSnapshot metrics = svc.ComputeMetrics();
            if (_view.StatsSummaryText != null)
            {
                int hrs = metrics.TotalFocusMinutes / 60;
                int remMin = metrics.TotalFocusMinutes % 60;
                _view.StatsSummaryText.text =
                    $"Day {metrics.CompanionDays} • {hrs}h {remMin}m focused • Bond Lv.{metrics.BondLevel} ({metrics.DailyStreakDays}d streak)\n" +
                    $"Chapters: {metrics.ActiveChapterCount} ({metrics.ApprovedChapterCount} approved) • Watched: {metrics.WatchedEpisodeCount}/4 • Redacted: {metrics.RedactedMemoryCount}";
            }

            IReadOnlyList<AnniversaryEpisodeStatus> statuses = svc.GetAnniversaryEpisodeStatuses();
            for (int i = 0; i < statuses.Count; i++)
            {
                AnniversaryEpisodeStatus st = statuses[i];
                if (_view.EpisodeButtons.TryGetValue(st.EpisodeId, out Button btn) && btn != null)
                {
                    Image img = btn.GetComponent<Image>();
                    if (img != null)
                    {
                        img.color = st.IsUnlocked ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
                    }
                }
                if (_view.EpisodeLabels.TryGetValue(st.EpisodeId, out TextMeshProUGUI lbl) && lbl != null)
                {
                    string shortTitle = st.EpisodeId switch
                    {
                        LivingScrapbookService.EpisodeFirstWeekId => "First Week",
                        LivingScrapbookService.Episode30DayStreakId => "30d Lantern",
                        LivingScrapbookService.Episode100FocusHoursId => "100h Archive",
                        _ => "Season Finale"
                    };
                    string badge = st.IsWatched ? "[Done]" : (st.IsUnlocked ? "▶" : "Lock:");
                    lbl.text = $"{badge} {shortTitle}";
                    lbl.color = st.IsUnlocked ? DesktopUiTheme.AccentAmber : DesktopUiTheme.TextMuted;
                }
            }

            IReadOnlyList<ScrapbookChapterDto> activeChapters = svc.ListActiveChapters();
            ScrapbookChapterDto selected = ResolveSelectedChapter(activeChapters);
            PopulatePreviewFields(selected);

            if (rebuildTimeline)
            {
                RebuildTimelineList(activeChapters);
            }
        }

        private void OnJumpFromMemoryMapClicked()
        {
            _ctx?.ResetPointerIdle();
            SelectSubMode(showScrapbook: true);
            _ctx?.SetActiveDrawer(ActiveDrawer.CreativeStudio);
            _ctx?.View?.CreativeStudioView?.TabPhotoButton?.onClick.Invoke();
        }

        private void OnAutoCurateDraftClicked()
        {
            LivingScrapbookService svc = _ctx?.LivingScrapbookService;
            if (svc == null) return;
            _ctx.ResetPointerIdle();

            ScrapbookChapterDto draft = svc.AutoCuratePreviewDraft(LivingScrapbookService.EpisodeSeasonFinaleId, autoApprove: false);
            if (draft != null)
            {
                _selectedChapterId = draft.chapterId;
                SetStatus($"Drafted editable preview '{draft.title}'. Review & click Save & Approve before playing.", DesktopUiTheme.AccentCyan);
            }
            if (_ctx.EventBus == null) SyncControls(rebuildTimeline: true);
        }

        private void OnSaveApprovePreviewClicked()
        {
            LivingScrapbookService svc = _ctx?.LivingScrapbookService;
            if (svc == null || _view == null) return;
            _ctx.ResetPointerIdle();

            string title = _view.PreviewTitleInput != null ? _view.PreviewTitleInput.text : string.Empty;
            string summary = _view.PreviewSummaryInput != null ? _view.PreviewSummaryInput.text : string.Empty;
            if (string.IsNullOrWhiteSpace(_selectedChapterId) &&
                string.IsNullOrWhiteSpace(title) &&
                string.IsNullOrWhiteSpace(summary))
            {
                SetStatus("Enter a chapter title/summary or click '+ Curate Draft' first.", DesktopUiTheme.AccentAmber);
                return;
            }
            ScrapbookChapterDto saved = svc.SaveChapterPreview(
                _selectedChapterId,
                title,
                summary,
                approvedForEpisodes: true);
            if (saved != null)
            {
                _selectedChapterId = saved.chapterId;
                SetStatus($"Approved '{saved.title}' for Anniversary Episodes.", DesktopUiTheme.AccentEmerald);
            }
            if (_ctx.EventBus == null) SyncControls(rebuildTimeline: true);
        }

        private void OnRedactSelectedChapterClicked()
        {
            LivingScrapbookService svc = _ctx?.LivingScrapbookService;
            if (svc == null || string.IsNullOrWhiteSpace(_selectedChapterId)) return;
            _ctx.ResetPointerIdle();

            bool ok = svc.ExcludeOrDeleteChapter(_selectedChapterId, deleteTombstone: false, redactLinkedMemories: true);
            if (ok)
            {
                SetStatus("Redacted linked memories & excluded chapter from episodes.", DesktopUiTheme.AccentRose);
            }
            SyncControls(rebuildTimeline: true);
        }

        private void OnDeleteSelectedChapterClicked()
        {
            LivingScrapbookService svc = _ctx?.LivingScrapbookService;
            if (svc == null || string.IsNullOrWhiteSpace(_selectedChapterId)) return;
            _ctx.ResetPointerIdle();

            string target = _selectedChapterId;
            if (svc.ExcludeOrDeleteChapter(target, deleteTombstone: true, redactLinkedMemories: false))
            {
                _selectedChapterId = string.Empty;
                SetStatus("Deleted scrapbook chapter (tombstone synced across devices).", DesktopUiTheme.AccentDanger);
            }
            SyncControls(rebuildTimeline: true);
        }

        private async Task OnFrameSelectedChapterAsync()
        {
            LivingScrapbookService svc = _ctx?.LivingScrapbookService;
            if (svc == null || string.IsNullOrWhiteSpace(_selectedChapterId) || _disposed || _ctx.IsShutdown) return;
            _ctx.ResetPointerIdle();

            bool ok = await svc.FrameChapterPhotoOnDeskAsync(_selectedChapterId, _ctx.ShutdownToken);
            if (_disposed || _ctx.IsShutdown) return;
            SetStatus(
                ok ? "Framed scrapbook chapter photo onto Miyuki's 3D desk wall!" : "Snap a Photo Diary shot first to frame this chapter.",
                ok ? DesktopUiTheme.AccentEmerald : DesktopUiTheme.AccentAmber);
        }

        private void OnPlayAnniversaryEpisodeClicked(string episodeId)
        {
            LivingScrapbookService svc = _ctx?.LivingScrapbookService;
            if (svc == null) return;
            _ctx.ResetPointerIdle();

            IReadOnlyList<AnniversaryEpisodeStatus> statuses = svc.GetAnniversaryEpisodeStatuses();
            AnniversaryEpisodeStatus? matched = null;
            for (int i = 0; i < statuses.Count; i++)
            {
                if (string.Equals(statuses[i].EpisodeId, episodeId, StringComparison.OrdinalIgnoreCase))
                {
                    matched = statuses[i];
                    break;
                }
            }

            if (matched.HasValue && !matched.Value.IsUnlocked)
            {
                SetStatus($"Locked ({matched.Value.ProgressText}). Curate & approve a chapter to unlock Season Finale!", DesktopUiTheme.AccentAmber);
                return;
            }

            _ctx.SetActiveDrawer(ActiveDrawer.None);
            bool started = svc.PlayAnniversaryEpisode(episodeId, allowPreviewOverride: false);
            if (!started)
            {
                _ctx.SetActiveDrawer(ActiveDrawer.CreativeStudio);
                SetStatus("Pause Dance, ASMR, or Overlay mode first to play a 3D Anniversary Episode.", DesktopUiTheme.AccentAmber);
            }
        }

        private void HandleScrapbookUpdated(ScrapbookStateUpdatedEvent evt)
        {
            if (_disposed || _ctx == null || _ctx.IsShutdown) return;
            if (_showingScrapbookMode)
            {
                SyncControls(rebuildTimeline: true);
            }
            if (!string.IsNullOrWhiteSpace(evt.StatusNote))
            {
                SetStatus(evt.StatusNote, DesktopUiTheme.AccentCyan);
            }
        }

        private ScrapbookChapterDto ResolveSelectedChapter(IReadOnlyList<ScrapbookChapterDto> activeChapters)
        {
            if (activeChapters == null || activeChapters.Count == 0)
            {
                _selectedChapterId = string.Empty;
                return null;
            }
            for (int i = 0; i < activeChapters.Count; i++)
            {
                if (string.Equals(activeChapters[i].chapterId, _selectedChapterId, StringComparison.OrdinalIgnoreCase))
                {
                    return activeChapters[i];
                }
            }
            _selectedChapterId = activeChapters[0].chapterId;
            return activeChapters[0];
        }

        private void PopulatePreviewFields(ScrapbookChapterDto selected)
        {
            if (_view == null) return;
            bool prevSup = _ctx != null && _ctx.SuppressUiEvents;
            if (_ctx != null) _ctx.SuppressUiEvents = true;
            try
            {
                if (selected == null)
                {
                    if (_view.PreviewHeaderText != null) _view.PreviewHeaderText.text = "Editable Chapter Preview — Click '+ Curate Draft'";
                    _view.PreviewTitleInput?.SetTextWithoutNotify(string.Empty);
                    _view.PreviewSummaryInput?.SetTextWithoutNotify(string.Empty);
                    if (_view.PreviewCitationsText != null) _view.PreviewCitationsText.text = "No chapter selected yet.";
                    return;
                }

                string stateBadge = selected.approvedForEpisodes ? "Approved" : "Draft Preview (Not Yet Approved)";
                if (_view.PreviewHeaderText != null)
                {
                    _view.PreviewHeaderText.text = $"Preview • {stateBadge} • {selected.stagePreset}";
                }
                _view.PreviewTitleInput?.SetTextWithoutNotify(selected.title ?? string.Empty);
                _view.PreviewSummaryInput?.SetTextWithoutNotify(selected.summary ?? string.Empty);
                if (_view.PreviewCitationsText != null)
                {
                    int memCount = selected.sourceMemoryIds != null ? selected.sourceMemoryIds.Count : 0;
                    string photoFlag = string.IsNullOrWhiteSpace(selected.sourcePhotoEntryId) ? "None" : selected.sourcePhotoEntryId;
                    _view.PreviewCitationsText.text = $"Sources: {memCount} memory ref(s) • Photo: {photoFlag} • {selected.focusSummary}";
                }
            }
            finally
            {
                if (_ctx != null) _ctx.SuppressUiEvents = prevSup;
            }
        }

        private void RebuildTimelineList(IReadOnlyList<ScrapbookChapterDto> chapters)
        {
            if (_view?.TimelineListContent == null || _ctx?.Theme == null) return;
            DesktopUiControllerContext.ClearChildren(_view.TimelineListContent);

            if (chapters == null || chapters.Count == 0)
            {
                DesktopUiTheme.CreateText(
                    "EmptyScrapbook", _view.TimelineListContent, _ctx.Theme,
                    "No scrapbook chapters yet. Click '+ Curate Draft' to assemble milestones from your Memory Mind Map, Photo Diary & Focus Heatmap.",
                    9f, DesktopUiTheme.TextMuted, TextAlignmentOptions.MidlineLeft, wrap: true);
                return;
            }

            for (int i = 0; i < chapters.Count; i++)
            {
                ScrapbookChapterDto ch = chapters[i];
                if (ch == null) continue;
                string cid = ch.chapterId;
                bool isSel = string.Equals(cid, _selectedChapterId, StringComparison.OrdinalIgnoreCase);

                Image card = DesktopUiTheme.CreatePanel(
                    $"ScrapbookCard_{i}", _view.TimelineListContent, _ctx.Theme.RoundedPanelSprite,
                    isSel ? new Color(0.14f, 0.22f, 0.34f, 0.96f) : DesktopUiTheme.PanelCardBg,
                    _ctx.Theme.RoundedBorderSprite,
                    isSel ? DesktopUiTheme.AccentCyan : DesktopUiTheme.BorderSubtle,
                    raycastTarget: true);
                var hlg = card.gameObject.AddComponent<HorizontalLayoutGroup>();
                hlg.padding = new RectOffset(7, 6, 5, 5);
                hlg.spacing = 4f;
                hlg.childAlignment = TextAnchor.MiddleLeft;
                hlg.childControlWidth = true;
                hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = false;

                string tag = ch.approvedForEpisodes ? "Approved" : "Draft";
                int memCount = ch.sourceMemoryIds != null ? ch.sourceMemoryIds.Count : 0;
                TextMeshProUGUI lbl = DesktopUiTheme.CreateText(
                    "ChapterLbl", card.transform, _ctx.Theme,
                    $"[{tag}] {ch.title}\n{ch.stagePreset} • {memCount} mem • {ch.focusSummary}",
                    8.6f, DesktopUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, wrap: true);
                lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                Button editBtn = DesktopUiTheme.CreateButton(
                    "EditBtn", card.transform, _ctx.Theme, isSel ? "Editing" : "Preview",
                    isSel ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg,
                    DesktopUiTheme.AccentCyan, 8.5f, 54f, 22f, pill: true, out _);
                editBtn.onClick.AddListener(() =>
                {
                    _selectedChapterId = cid;
                    SyncControls(rebuildTimeline: true);
                });
            }
        }

        private void WireTypingRelay(TMP_InputField field)
        {
            if (field == null) return;
            var relay = field.gameObject.AddComponent<TypingFocusRelay>();
            relay.OnTypingFocusChanged = typing => _ctx?.AutonomyController?.SetUserTyping(typing);
        }

        private void SetStatus(string text, Color color)
        {
            if (_view?.StatusText == null) return;
            _view.StatusText.text = text ?? string.Empty;
            _view.StatusText.color = color;
        }

        private static void SetTabPillColor(Button btn, bool active)
        {
            if (btn == null) return;
            Image img = btn.GetComponent<Image>();
            if (img != null) img.color = active ? DesktopUiTheme.ButtonActiveBg : DesktopUiTheme.ButtonBg;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _ctx?.EventBus?.Unsubscribe<ScrapbookStateUpdatedEvent>(HandleScrapbookUpdated);
        }
    }
}
