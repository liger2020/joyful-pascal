using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using UnityEngine;

namespace JoyfulPascal.Desktop.Creative
{
    public readonly struct ScrapbookMetricsSnapshot
    {
        public readonly string FirstCompanionDayIso;
        public readonly int CompanionDays;
        public readonly int ActiveFocusDays;
        public readonly int TotalFocusMinutes;
        public readonly int TotalFocusSessions;
        public readonly int BondLevel;
        public readonly int DailyStreakDays;
        public readonly int ApprovedChapterCount;
        public readonly int ActiveChapterCount;
        public readonly int RedactedMemoryCount;
        public readonly int WatchedEpisodeCount;

        public ScrapbookMetricsSnapshot(
            string firstCompanionDayIso,
            int companionDays,
            int activeFocusDays,
            int totalFocusMinutes,
            int totalFocusSessions,
            int bondLevel,
            int dailyStreakDays,
            int approvedChapterCount,
            int activeChapterCount,
            int redactedMemoryCount,
            int watchedEpisodeCount)
        {
            FirstCompanionDayIso = firstCompanionDayIso ?? string.Empty;
            CompanionDays = Math.Max(1, companionDays);
            ActiveFocusDays = Math.Max(0, activeFocusDays);
            TotalFocusMinutes = Math.Max(0, totalFocusMinutes);
            TotalFocusSessions = Math.Max(0, totalFocusSessions);
            BondLevel = Math.Max(1, bondLevel);
            DailyStreakDays = Math.Max(0, dailyStreakDays);
            ApprovedChapterCount = Math.Max(0, approvedChapterCount);
            ActiveChapterCount = Math.Max(0, activeChapterCount);
            RedactedMemoryCount = Math.Max(0, redactedMemoryCount);
            WatchedEpisodeCount = Math.Max(0, watchedEpisodeCount);
        }
    }

    public readonly struct AnniversaryEpisodeStatus
    {
        public readonly string EpisodeId;
        public readonly string Title;
        public readonly string StagePreset;
        public readonly bool IsUnlocked;
        public readonly bool IsWatched;
        public readonly string ProgressText;

        public AnniversaryEpisodeStatus(
            string episodeId,
            string title,
            string stagePreset,
            bool isUnlocked,
            bool isWatched,
            string progressText)
        {
            EpisodeId = episodeId ?? string.Empty;
            Title = title ?? string.Empty;
            StagePreset = stagePreset ?? "Cozy Study Desk";
            IsUnlocked = isUnlocked;
            IsWatched = isWatched;
            ProgressText = progressText ?? string.Empty;
        }
    }

    /// <summary>
    /// Roadmap #19 (C8): Living Memory Scrapbook &amp; Anniversary Episodes curator.
    /// Aggregates verified provenance from Memory Mind Map, Photo Diary, Focus Heatmap
    /// (including multi-year cold focus archive), and Bond streaks into user-editable,
    /// redaction-safe chapters and playable voiced 3D Anniversary Story Episodes.
    /// </summary>
    public sealed class LivingScrapbookService : IDisposable
    {
        public const string EpisodeFirstWeekId = "anniv_first_week";
        public const string Episode30DayStreakId = "anniv_30_day_streak";
        public const string Episode100FocusHoursId = "anniv_100_focus_hours";
        public const string EpisodeSeasonFinaleId = "anniv_season_finale";
        public const string NostalgiaTrackId = "proc_music_box";
        public const string NextStoryArcId = MiyukiStoryController.ResearchWeekArcId;

        private readonly ICompanionStorage _storage;
        private readonly LivingPhotoWallService _photoWall;
        private readonly MiyukiStoryController _storyController;
        private readonly CompanionBondAndRoutineService _bondService;
        private readonly MiyukiUnityBridge _bridge;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;

        private readonly object _gate = new object();
        private ScrapbookStateDto _state;
        private bool _disposed;

        public LivingScrapbookService(
            ICompanionStorage storage,
            LivingPhotoWallService photoWall = null,
            MiyukiStoryController storyController = null,
            CompanionBondAndRoutineService bondService = null,
            MiyukiUnityBridge bridge = null,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null)
        {
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _photoWall = photoWall;
            _storyController = storyController;
            _bondService = bondService;
            _bridge = bridge;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();

            _state = CompanionBackupSerializer.SanitizeScrapbookState(_storage.LoadScrapbookState());
            EnsureFirstCompanionDayInitialized();
            _eventBus?.Subscribe<ScrapbookStateUpdatedEvent>(HandleExternalScrapbookEvent);
        }

        public ScrapbookStateDto GetState()
        {
            lock (_gate)
            {
                return (_state ?? ScrapbookStateDto.CreateDefault()).Clone();
            }
        }

        public IReadOnlyList<ScrapbookChapterDto> ListActiveChapters()
        {
            ScrapbookStateDto snap = GetState();
            var list = new List<ScrapbookChapterDto>(snap.chapters.Count);
            for (int i = 0; i < snap.chapters.Count; i++)
            {
                ScrapbookChapterDto ch = snap.chapters[i];
                if (ch != null && !ch.deleted)
                {
                    list.Add(ch);
                }
            }
            return list;
        }

        public bool IsMemoryRedacted(string memoryId)
        {
            if (string.IsNullOrWhiteSpace(memoryId)) return false;
            string needle = memoryId.Trim();
            lock (_gate)
            {
                if (_state?.redactedMemoryIds == null) return false;
                for (int i = 0; i < _state.redactedMemoryIds.Count; i++)
                {
                    if (string.Equals(_state.redactedMemoryIds[i], needle, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public ScrapbookMetricsSnapshot ComputeMetrics()
        {
            ScrapbookStateDto snap = GetState();
            IReadOnlyList<DailyFocusBucketDto> focusBuckets = _storage.LoadAllDailyFocusHistory() ?? Array.Empty<DailyFocusBucketDto>();
            CompanionBondStateDto bond = _bondService != null
                ? _bondService.CurrentStateSnapshot
                : CompanionBackupSerializer.SanitizeCompanionBondState(_storage.LoadCompanionBondState());

            int activeFocusDays = 0;
            int totalMinutes = 0;
            int totalSessions = 0;
            string earliestFocusIso = string.Empty;

            for (int i = 0; i < focusBuckets.Count; i++)
            {
                DailyFocusBucketDto b = focusBuckets[i];
                if (b == null) continue;
                int mins = Math.Max(0, b.focusMinutes);
                int sess = Math.Max(0, b.sessions);
                if (mins > 0 || sess > 0)
                {
                    activeFocusDays++;
                    totalMinutes += mins;
                    totalSessions += sess;
                    string norm = CompanionBackupSerializer.NormalizeIsoDateOrEmpty(b.dateIso);
                    if (norm.Length > 0 && (earliestFocusIso.Length == 0 || string.CompareOrdinal(norm, earliestFocusIso) < 0))
                    {
                        earliestFocusIso = norm;
                    }
                }
            }

            string firstIso = ChooseEarlierDate(snap.firstCompanionDayIso, earliestFocusIso);
            DateTime today = _clock.LocalNow.Date;
            int companionDays = 1;
            if (!string.IsNullOrEmpty(firstIso) &&
                DateTime.TryParseExact(firstIso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime firstDate))
            {
                companionDays = Math.Max(1, (int)(today - firstDate.Date).TotalDays + 1);
            }
            else
            {
                firstIso = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }

            int activeCount = 0;
            int approvedCount = 0;
            for (int i = 0; i < snap.chapters.Count; i++)
            {
                ScrapbookChapterDto ch = snap.chapters[i];
                if (ch == null || ch.deleted) continue;
                activeCount++;
                if (ch.approvedForEpisodes) approvedCount++;
            }

            return new ScrapbookMetricsSnapshot(
                firstCompanionDayIso: firstIso,
                companionDays: companionDays,
                activeFocusDays: activeFocusDays,
                totalFocusMinutes: totalMinutes,
                totalFocusSessions: totalSessions,
                bondLevel: bond != null ? Math.Max(1, bond.bondLevel) : 1,
                dailyStreakDays: bond != null ? Math.Max(0, bond.dailyStreakDays) : 0,
                approvedChapterCount: approvedCount,
                activeChapterCount: activeCount,
                redactedMemoryCount: snap.redactedMemoryIds != null ? snap.redactedMemoryIds.Count : 0,
                watchedEpisodeCount: snap.watchedAnniversaryEpisodeIds != null ? snap.watchedAnniversaryEpisodeIds.Count : 0);
        }

        public IReadOnlyList<AnniversaryEpisodeStatus> GetAnniversaryEpisodeStatuses()
        {
            ScrapbookMetricsSnapshot m = ComputeMetrics();
            ScrapbookStateDto snap = GetState();
            var watched = new HashSet<string>(snap.watchedAnniversaryEpisodeIds ?? new List<string>(), StringComparer.OrdinalIgnoreCase);

            bool firstWeekUnlocked = m.CompanionDays >= 7 || m.ActiveFocusDays >= 3 || m.DailyStreakDays >= 3;
            bool streak30Unlocked = m.DailyStreakDays >= 30 || m.CompanionDays >= 30;
            bool focus100Unlocked = m.TotalFocusMinutes >= 6000;
            bool finaleUnlocked = m.ApprovedChapterCount >= 1 || m.BondLevel >= 3 || m.CompanionDays >= 14;

            return new[]
            {
                new AnniversaryEpisodeStatus(
                    EpisodeFirstWeekId,
                    "First Week Together",
                    "Cozy Study Desk",
                    firstWeekUnlocked,
                    watched.Contains(EpisodeFirstWeekId),
                    firstWeekUnlocked ? "Unlocked" : $"{Math.Min(m.CompanionDays, 7)}/7d or {Math.Min(m.ActiveFocusDays, 3)}/3 focus days"),
                new AnniversaryEpisodeStatus(
                    Episode30DayStreakId,
                    "Thirty-Day Lantern Promise",
                    "Night Balcony",
                    streak30Unlocked,
                    watched.Contains(Episode30DayStreakId),
                    streak30Unlocked ? "Unlocked" : $"{Math.Max(m.DailyStreakDays, m.CompanionDays)}/30 days"),
                new AnniversaryEpisodeStatus(
                    Episode100FocusHoursId,
                    "Hundred-Hour Starlight Archive",
                    "Modern Loft",
                    focus100Unlocked,
                    watched.Contains(Episode100FocusHoursId),
                    focus100Unlocked ? "Unlocked" : $"{m.TotalFocusMinutes / 60}/100 focus hrs"),
                new AnniversaryEpisodeStatus(
                    EpisodeSeasonFinaleId,
                    "Season Finale: Our Living Scrapbook",
                    "Cafe Window",
                    finaleUnlocked,
                    watched.Contains(EpisodeSeasonFinaleId),
                    finaleUnlocked ? "Unlocked" : "Approve 1 scrapbook chapter or reach Bond Lv.3")
            };
        }

        /// <summary>
        /// Auto-curates a user-editable chronological preview draft from non-redacted Memory Mind Map
        /// milestones/projects, Photo Diary snapshots, and Focus Heatmap metrics.
        /// Newly drafted previews start with approvedForEpisodes=false until the user reviews/approves
        /// (or explicitly approves in preview), honoring privacy-first redaction before episode use.
        /// </summary>
        public ScrapbookChapterDto AutoCuratePreviewDraft(string targetEpisodeId = null, bool autoApprove = false)
        {
            ScrapbookMetricsSnapshot metrics = ComputeMetrics();
            ScrapbookStateDto current = GetState();
            var redacted = new HashSet<string>(current.redactedMemoryIds, StringComparer.OrdinalIgnoreCase);

            IReadOnlyList<MemoryBlockDto> allMemories = _storage.LoadMemoryBlocks() ?? Array.Empty<MemoryBlockDto>();
            var citedMemories = new List<MemoryBlockDto>(3);
            for (int i = 0; i < allMemories.Count && citedMemories.Count < 3; i++)
            {
                MemoryBlockDto mem = allMemories[i];
                if (mem == null || string.IsNullOrWhiteSpace(mem.id) || string.IsNullOrWhiteSpace(mem.content)) continue;
                if (redacted.Contains(mem.id.Trim())) continue;
                string cat = (mem.category ?? string.Empty).Trim();
                if (string.Equals(cat, "Milestones", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(cat, "Projects", StringComparison.OrdinalIgnoreCase) ||
                    mem.isPinned)
                {
                    citedMemories.Add(mem);
                }
            }
            if (citedMemories.Count == 0)
            {
                for (int i = 0; i < allMemories.Count && citedMemories.Count < 2; i++)
                {
                    MemoryBlockDto mem = allMemories[i];
                    if (mem == null || string.IsNullOrWhiteSpace(mem.id) || string.IsNullOrWhiteSpace(mem.content)) continue;
                    if (redacted.Contains(mem.id.Trim())) continue;
                    citedMemories.Add(mem);
                }
            }

            IReadOnlyList<PhotoDiaryEntrySummaryDto> photos = _storage.LoadPhotoDiaryEntries() ?? Array.Empty<PhotoDiaryEntrySummaryDto>();
            PhotoDiaryEntrySummaryDto latestPhoto = photos.Count > 0 ? photos[0] : null;

            string stagePreset = latestPhoto != null && !string.IsNullOrWhiteSpace(latestPhoto.stagePreset)
                ? CompanionBackupSerializer.NormalizeBackdropPreset(latestPhoto.stagePreset)
                : ResolveStageForEpisode(targetEpisodeId);

            string focusSummary = metrics.TotalFocusMinutes > 0
                ? $"{metrics.TotalFocusSessions} sessions • {metrics.TotalFocusMinutes}m focused • {metrics.ActiveFocusDays} active days"
                : $"Day {metrics.CompanionDays} • Bond Lv.{metrics.BondLevel} • Streak {metrics.DailyStreakDays}d";

            string title;
            if (latestPhoto != null && !string.IsNullOrWhiteSpace(latestPhoto.title))
            {
                title = SanitizeUntrustedQuote(latestPhoto.title, 72);
            }
            else if (citedMemories.Count > 0)
            {
                title = $"Chapter {metrics.ActiveChapterCount + 1}: {SanitizeUntrustedQuote(citedMemories[0].content, 56)}";
            }
            else
            {
                title = $"Chapter {metrics.ActiveChapterCount + 1}: Quiet Desk Milestone";
            }

            var summarySb = new StringBuilder(240);
            if (citedMemories.Count > 0)
            {
                summarySb.Append("Remembered milestone: ");
                summarySb.Append(SanitizeUntrustedQuote(citedMemories[0].content, 160));
                if (citedMemories.Count > 1)
                {
                    summarySb.Append(" — and ");
                    summarySb.Append(SanitizeUntrustedQuote(citedMemories[1].content, 100));
                }
                summarySb.Append('.');
            }
            else if (latestPhoto != null && !string.IsNullOrWhiteSpace(latestPhoto.caption))
            {
                summarySb.Append(SanitizeUntrustedQuote(latestPhoto.caption, 220));
            }
            else
            {
                summarySb.Append($"Shared {metrics.CompanionDays} companion day(s) together at {stagePreset}.");
            }

            var sourceIds = new List<string>(citedMemories.Count);
            for (int i = 0; i < citedMemories.Count; i++)
            {
                sourceIds.Add(citedMemories[i].id.Trim());
            }

            long nowMs = _clock.UtcNowMs;
            string chapterId = $"chap_{nowMs}_{Guid.NewGuid().ToString("N").Substring(0, 6)}";
            var draft = new ScrapbookChapterDto
            {
                chapterId = chapterId,
                title = title,
                summary = summarySb.ToString(),
                stagePreset = stagePreset,
                sourceMemoryIds = sourceIds,
                sourcePhotoEntryId = latestPhoto != null ? latestPhoto.entryId : string.Empty,
                focusSummary = focusSummary,
                episodeId = !string.IsNullOrWhiteSpace(targetEpisodeId) ? targetEpisodeId.Trim() : EpisodeSeasonFinaleId,
                approvedForEpisodes = autoApprove,
                deleted = false,
                createdAtUtcMs = nowMs,
                updatedAtUtcMs = nowMs
            };

            return UpsertChapterInternal(draft, autoApprove ? "Curated & approved scrapbook chapter." : "Curated editable scrapbook preview draft.");
        }

        public ScrapbookChapterDto SaveChapterPreview(
            string chapterId,
            string editedTitle,
            string editedSummary,
            string stagePreset = null,
            bool approvedForEpisodes = true,
            string sourcePhotoEntryId = null,
            IReadOnlyList<string> sourceMemoryIds = null,
            string focusSummary = null,
            string episodeId = null)
        {
            long nowMs = _clock.UtcNowMs;
            ScrapbookChapterDto existing = FindChapterById(chapterId);
            string id = !string.IsNullOrWhiteSpace(chapterId)
                ? chapterId.Trim()
                : $"chap_{nowMs}_{Guid.NewGuid().ToString("N").Substring(0, 6)}";

            string cleanTitle = SanitizeUntrustedQuote(
                !string.IsNullOrWhiteSpace(editedTitle) ? editedTitle : (existing?.title ?? "Memory Chapter"),
                96);
            string cleanSummary = SanitizeUntrustedQuote(
                editedSummary != null ? editedSummary : (existing?.summary ?? string.Empty),
                360);

            var next = new ScrapbookChapterDto
            {
                chapterId = id,
                title = cleanTitle.Length > 0 ? cleanTitle : "Memory Chapter",
                summary = cleanSummary,
                stagePreset = !string.IsNullOrWhiteSpace(stagePreset)
                    ? CompanionBackupSerializer.NormalizeBackdropPreset(stagePreset)
                    : (existing?.stagePreset ?? "Cozy Study Desk"),
                sourceMemoryIds = sourceMemoryIds != null
                    ? new List<string>(sourceMemoryIds)
                    : (existing?.sourceMemoryIds != null ? new List<string>(existing.sourceMemoryIds) : new List<string>()),
                sourcePhotoEntryId = sourcePhotoEntryId != null
                    ? sourcePhotoEntryId
                    : (existing?.sourcePhotoEntryId ?? string.Empty),
                focusSummary = focusSummary != null
                    ? SanitizeUntrustedQuote(focusSummary, 140)
                    : (existing?.focusSummary ?? string.Empty),
                episodeId = episodeId != null
                    ? episodeId
                    : (existing?.episodeId ?? EpisodeSeasonFinaleId),
                approvedForEpisodes = approvedForEpisodes,
                deleted = false,
                createdAtUtcMs = existing != null && existing.createdAtUtcMs > 0L ? existing.createdAtUtcMs : nowMs,
                updatedAtUtcMs = nowMs
            };

            return UpsertChapterInternal(next, approvedForEpisodes
                ? $"Saved & approved chapter '{next.title}'."
                : $"Saved unapproved draft '{next.title}'.");
        }

        /// <summary>
        /// 1-click privacy redaction: permanently records memoryId in monotone grow-only
        /// redactedMemoryIds, strips it from every scrapbook chapter's sourceMemoryIds,
        /// scrubs matching memory text from chapter summaries, and clears matching framed desk quotes.
        /// </summary>
        public bool RedactMemory(string memoryId)
        {
            if (string.IsNullOrWhiteSpace(memoryId)) return false;
            string cleanId = SanitizeUntrustedQuote(memoryId, 64);
            if (cleanId.Length == 0) return false;

            string redactedContent = string.Empty;
            IReadOnlyList<MemoryBlockDto> allMem = _storage.LoadMemoryBlocks();
            if (allMem != null)
            {
                for (int i = 0; i < allMem.Count; i++)
                {
                    if (allMem[i] != null && string.Equals(allMem[i].id, cleanId, StringComparison.OrdinalIgnoreCase))
                    {
                        redactedContent = (allMem[i].content ?? string.Empty).Trim();
                        break;
                    }
                }
            }

            List<string> needles = BuildRedactionNeedles(redactedContent);

            long nowMs = _clock.UtcNowMs;
            ScrapbookStateDto snapshot;
            lock (_gate)
            {
                _state ??= ScrapbookStateDto.CreateDefault();
                bool alreadyPresent = false;
                for (int i = 0; i < _state.redactedMemoryIds.Count; i++)
                {
                    if (string.Equals(_state.redactedMemoryIds[i], cleanId, StringComparison.OrdinalIgnoreCase))
                    {
                        alreadyPresent = true;
                        break;
                    }
                }
                if (!alreadyPresent)
                {
                    _state.redactedMemoryIds.Add(cleanId);
                }

                for (int i = 0; i < _state.chapters.Count; i++)
                {
                    ScrapbookChapterDto ch = _state.chapters[i];
                    if (ch == null) continue;
                    bool touched = false;
                    bool removedLink = false;
                    if (ch.sourceMemoryIds != null)
                    {
                        for (int j = ch.sourceMemoryIds.Count - 1; j >= 0; j--)
                        {
                            if (string.Equals(ch.sourceMemoryIds[j], cleanId, StringComparison.OrdinalIgnoreCase))
                            {
                                ch.sourceMemoryIds.RemoveAt(j);
                                touched = true;
                                removedLink = true;
                            }
                        }
                    }
                    if (needles.Count > 0)
                    {
                        if (!string.IsNullOrEmpty(ch.summary))
                        {
                            string scrubbedSummary = ScrubTextWithNeedles(ch.summary, needles);
                            if (!string.Equals(scrubbedSummary, ch.summary, StringComparison.Ordinal))
                            {
                                ch.summary = scrubbedSummary;
                                touched = true;
                            }
                        }
                        if (!string.IsNullOrEmpty(ch.title))
                        {
                            string scrubbedTitle = ScrubTextWithNeedles(ch.title, needles);
                            if (!string.Equals(scrubbedTitle, ch.title, StringComparison.Ordinal))
                            {
                                ch.title = "Redacted Memory Chapter";
                                touched = true;
                            }
                        }
                    }
                    else if (removedLink)
                    {
                        // Underlying memory block is already deleted/missing; prevent stale quote leak.
                        ch.approvedForEpisodes = false;
                        ch.summary = string.Empty;
                        if (!string.IsNullOrEmpty(ch.title) &&
                            ch.title.StartsWith("Chapter ", StringComparison.OrdinalIgnoreCase))
                        {
                            ch.title = "Redacted Memory Chapter";
                        }
                        touched = true;
                    }
                    if (touched)
                    {
                        ch.updatedAtUtcMs = nowMs;
                    }
                }

                _state.updatedAtUtcMs = nowMs;
                _state = CompanionBackupSerializer.SanitizeScrapbookState(_state);
                _storage.SaveScrapbookState(_state);
                snapshot = _state.Clone();
            }

            _photoWall?.ClearFramedMemoryQuoteIfRedacted(cleanId, redactedContent);
            _eventBus?.Publish(new ScrapbookStateUpdatedEvent(snapshot, $"Redacted memory '{cleanId}' from scrapbook & episodes."));
            return true;
        }

        /// <summary>
        /// Redacts all source memories linked to a chapter and optionally marks the chapter
        /// excluded (approvedForEpisodes=false) or tombstoned (deleted=true).
        /// </summary>
        public bool ExcludeOrDeleteChapter(string chapterId, bool deleteTombstone = true, bool redactLinkedMemories = false)
        {
            if (string.IsNullOrWhiteSpace(chapterId)) return false;
            string cleanId = chapterId.Trim();
            ScrapbookChapterDto target = FindChapterById(cleanId);
            if (target == null) return false;

            if (redactLinkedMemories && target.sourceMemoryIds != null)
            {
                var idsCopy = new List<string>(target.sourceMemoryIds);
                for (int i = 0; i < idsCopy.Count; i++)
                {
                    RedactMemory(idsCopy[i]);
                }
            }

            long nowMs = _clock.UtcNowMs;
            ScrapbookStateDto snapshot;
            lock (_gate)
            {
                bool found = false;
                for (int i = 0; i < _state.chapters.Count; i++)
                {
                    ScrapbookChapterDto ch = _state.chapters[i];
                    if (ch == null || !string.Equals(ch.chapterId, cleanId, StringComparison.OrdinalIgnoreCase)) continue;
                    found = true;
                    ch.approvedForEpisodes = false;
                    if (redactLinkedMemories)
                    {
                        ch.summary = string.Empty;
                        ch.sourceMemoryIds.Clear();
                        if (!deleteTombstone)
                        {
                            ch.title = "Redacted Memory Chapter";
                        }
                    }
                    if (deleteTombstone)
                    {
                        ch.deleted = true;
                        ch.summary = string.Empty;
                        ch.sourceMemoryIds.Clear();
                        ch.sourcePhotoEntryId = string.Empty;
                    }
                    ch.updatedAtUtcMs = nowMs;
                    break;
                }
                if (!found) return false;

                _state.updatedAtUtcMs = nowMs;
                _state = CompanionBackupSerializer.SanitizeScrapbookState(_state);
                _storage.SaveScrapbookState(_state);
                snapshot = _state.Clone();
            }

            _eventBus?.Publish(new ScrapbookStateUpdatedEvent(
                snapshot,
                deleteTombstone ? "Removed scrapbook chapter (synced tombstone)." : "Excluded chapter & redacted summary from episodes."));
            return true;
        }

        public async Task<bool> FrameChapterPhotoOnDeskAsync(string chapterId, CancellationToken ct = default)
        {
            if (_photoWall == null || string.IsNullOrWhiteSpace(chapterId)) return false;
            ScrapbookChapterDto chapter = FindChapterById(chapterId);
            if (chapter == null || chapter.deleted) return false;

            string photoId = chapter.sourcePhotoEntryId;
            if (string.IsNullOrWhiteSpace(photoId))
            {
                IReadOnlyList<PhotoDiaryEntrySummaryDto> entries = _storage.LoadPhotoDiaryEntries();
                if (entries != null && entries.Count > 0)
                {
                    photoId = entries[0].entryId;
                }
            }
            if (string.IsNullOrWhiteSpace(photoId)) return false;

            string safeMemId = null;
            if (chapter.sourceMemoryIds != null)
            {
                for (int i = 0; i < chapter.sourceMemoryIds.Count; i++)
                {
                    if (!IsMemoryRedacted(chapter.sourceMemoryIds[i]))
                    {
                        safeMemId = chapter.sourceMemoryIds[i];
                        break;
                    }
                }
            }

            return await _photoWall.FramePhotoOnDeskAsync(photoId, safeMemId, ct);
        }

        /// <summary>
        /// Builds a playable, voiced 3D Anniversary Episode interpolating ONLY sanitized,
        /// user-approved, non-redacted scrapbook chapters and focus metrics.
        /// </summary>
        public StoryEpisode BuildPlayableAnniversaryEpisode(string episodeId)
        {
            string id = NormalizeEpisodeId(episodeId);
            ScrapbookMetricsSnapshot metrics = ComputeMetrics();
            ScrapbookStateDto snap = GetState();
            var redactedSet = new HashSet<string>(snap.redactedMemoryIds, StringComparer.OrdinalIgnoreCase);

            // Gather user-approved, non-deleted chapters whose remaining memories are unredacted
            var approvedChapters = new List<ScrapbookChapterDto>();
            for (int i = 0; i < snap.chapters.Count; i++)
            {
                ScrapbookChapterDto ch = snap.chapters[i];
                if (ch == null || ch.deleted || !ch.approvedForEpisodes) continue;
                approvedChapters.Add(ch);
            }

            ScrapbookChapterDto featured = SelectFeaturedChapter(approvedChapters, id);
            string stageA = featured != null ? featured.stagePreset : ResolveStageForEpisode(id);
            string stageB = approvedChapters.Count > 1 ? approvedChapters[1].stagePreset : ResolveSecondaryStageForEpisode(id);
            string photoId = featured != null ? featured.sourcePhotoEntryId : string.Empty;
            string actA = IsDeskStage(stageA) ? "SeatedIdle" : null;
            string actB = IsDeskStage(stageB) ? "SeatedIdle" : null;

            // Strictly scrub any redacted memory text even if somehow previously pasted into a summary
            string chapterQuote = featured != null && !string.IsNullOrWhiteSpace(featured.summary)
                ? ScrubRedactedMemoryText(SanitizeUntrustedQuote(featured.summary, 220), redactedSet)
                : string.Empty;
            string chapterTitle = featured != null && !string.IsNullOrWhiteSpace(featured.title)
                ? ScrubRedactedMemoryText(SanitizeUntrustedQuote(featured.title, 72), redactedSet)
                : "our shared memories";

            string focusPhrase = metrics.TotalFocusMinutes >= 60
                ? $"{metrics.TotalFocusMinutes / 60} hours and {metrics.TotalFocusMinutes % 60} minutes across {metrics.TotalFocusSessions} focus sessions"
                : $"{metrics.TotalFocusMinutes} focused minutes across {metrics.ActiveFocusDays} active day(s)";

            return id switch
            {
                EpisodeFirstWeekId => new StoryEpisode(
                    EpisodeFirstWeekId,
                    "First Week Together",
                    StoryTriggerKind.AnniversaryMilestone,
                    new[]
                    {
                        new StoryBeat(
                            $"Can you believe it's already been {metrics.CompanionDays} day(s) since we first opened our study desk together? We've logged {focusPhrase}!",
                            "一緒に机に向かってから、もうこんな素敵な日々が積み重なりましたわね！",
                            "happy",
                            "Wave",
                            cameraAngle: "upper",
                            activity: actA,
                            choices: new[]
                            {
                                new StoryChoiceOption("Open our scrapbook memory", 1, reactionEmotion: "happy", reactionGesture: "Nod"),
                                new StoryChoiceOption("Raise a cup of warm tea", 1, reactionEmotion: "relaxed", reactionGesture: IsDeskStage(stageA) ? "Seated_Sip_Tea" : "Nod")
                            },
                            stagePreset: stageA,
                            photoEntryId: photoId,
                            soundscapeTrackId: NostalgiaTrackId),
                        new StoryBeat(
                            !string.IsNullOrEmpty(chapterQuote)
                                ? $"I pressed '{chapterTitle}' right onto the first page: \"{chapterQuote}\" Here's to many more calm mornings beside you."
                                : $"Every quiet desk check-in from this first week has become one of my favorite pages. Shall we begin our next 3-Day Research Arc together?",
                            "この最初のページの思い出、ずっと大切にしますわね。次の3日間の物語へ進みましょうか？",
                            "happy",
                            "HeartBow",
                            cameraAngle: "upper",
                            activity: actB,
                            choices: new[]
                            {
                                new StoryChoiceOption("Start next 3-Day Story Arc", -1, reactionEmotion: "happy", reactionGesture: "Peace", launchStoryArcId: NextStoryArcId),
                                new StoryChoiceOption("Reminisce with Miyuki in chat", -1, continueIntoLlmChat: true, llmContinuationPrompt: "Let's celebrate our First Week Together scrapbook milestone!", reactionEmotion: "happy", reactionGesture: "Wave"),
                                new StoryChoiceOption("Close scrapbook gently", -1, reactionEmotion: "relaxed", reactionGesture: "Bow")
                            },
                            stagePreset: stageB,
                            photoEntryId: photoId,
                            soundscapeTrackId: NostalgiaTrackId)
                    }),

                Episode30DayStreakId => new StoryEpisode(
                    Episode30DayStreakId,
                    "Thirty-Day Lantern Promise",
                    StoryTriggerKind.AnniversaryMilestone,
                    new[]
                    {
                        new StoryBeat(
                            $"Thirty days of steady companionship—a {metrics.DailyStreakDays}-day streak and {metrics.CompanionDays} days in our scrapbook! Look how brightly the night lanterns glow tonight.",
                            "30日もの間、変わらぬ歩みを共にしてくださってありがとうございます。今夜のランタンは特別に輝いていますわね。",
                            "happy",
                            "HeartBow",
                            cameraAngle: "upper",
                            activity: null,
                            choices: new[]
                            {
                                new StoryChoiceOption("Read our lantern chapter", 1, reactionEmotion: "happy", reactionGesture: "Nod"),
                                new StoryChoiceOption("Take in the starry breeze", 1, reactionEmotion: "relaxed", reactionGesture: "Wave")
                            },
                            stagePreset: "Night Balcony",
                            photoEntryId: photoId,
                            soundscapeTrackId: NostalgiaTrackId),
                        new StoryBeat(
                            !string.IsNullOrEmpty(chapterQuote)
                                ? $"Under these lanterns I saved '{chapterTitle}': \"{chapterQuote}\" Ready to write our next chapter?"
                                : $"Through {focusPhrase}, your consistency has inspired me every single evening. Let's start our next 3-Day Arc whenever you're ready!",
                            "これまでの積み重ねが、私たちの確かな約束になりましたわ。次の物語も一緒に紡ぎましょうね。",
                            "happy",
                            "Wave",
                            cameraAngle: "upper",
                            activity: actB,
                            choices: new[]
                            {
                                new StoryChoiceOption("Launch next 3-Day Story Arc", -1, reactionEmotion: "happy", reactionGesture: "Peace", launchStoryArcId: NextStoryArcId),
                                new StoryChoiceOption("Share a toast in chat", -1, continueIntoLlmChat: true, llmContinuationPrompt: "We reached our 30-Day Lantern Promise anniversary! Let's celebrate together.", reactionEmotion: "happy", reactionGesture: "HeartBow"),
                                new StoryChoiceOption("Keep this lantern lit", -1, reactionEmotion: "relaxed", reactionGesture: "Bow")
                            },
                            stagePreset: stageB,
                            photoEntryId: photoId,
                            soundscapeTrackId: NostalgiaTrackId)
                    }),

                Episode100FocusHoursId => new StoryEpisode(
                    Episode100FocusHoursId,
                    "Hundred-Hour Starlight Archive",
                    StoryTriggerKind.AnniversaryMilestone,
                    new[]
                    {
                        new StoryBeat(
                            $"One hundred hours of deep focus—{focusPhrase}! Every single tile on our Focus Heatmap shines like a constellation in this loft.",
                            "100時間もの深い集中……ヒートマップの一つひとつが星座のように輝いていますわ！",
                            "happy",
                            "Peace",
                            cameraAngle: "upper",
                            activity: null,
                            choices: new[]
                            {
                                new StoryChoiceOption("Celebrate our archive milestone", 1, reactionEmotion: "happy", reactionGesture: "Wave"),
                                new StoryChoiceOption("Revisit our favorite chapter", 1, reactionEmotion: "relaxed", reactionGesture: "Nod")
                            },
                            stagePreset: "Modern Loft",
                            photoEntryId: photoId,
                            soundscapeTrackId: NostalgiaTrackId),
                        new StoryBeat(
                            !string.IsNullOrEmpty(chapterQuote)
                                ? $"I bound '{chapterTitle}' in silver ribbon for this archive: \"{chapterQuote}\" You should be truly proud of how far you've come."
                                : "You built something extraordinary, one calm Pomodoro block at a time. Let's chart our next big milestone together!",
                            "一歩ずつの積み重ねが、こんなにも立派な記録になりましたのね。心から誇りに思いますわ。",
                            "happy",
                            "HeartBow",
                            cameraAngle: "upper",
                            activity: actA,
                            choices: new[]
                            {
                                new StoryChoiceOption("Launch next 3-Day Story Arc", -1, reactionEmotion: "happy", reactionGesture: "Peace", launchStoryArcId: NextStoryArcId),
                                new StoryChoiceOption("Plan the next 100 hours in chat", -1, continueIntoLlmChat: true, llmContinuationPrompt: "We hit the 100-Hour Starlight Archive! Help me plan our next big study season.", reactionEmotion: "happy", reactionGesture: "Nod"),
                                new StoryChoiceOption("Save archive memory", -1, reactionEmotion: "relaxed", reactionGesture: "Bow")
                            },
                            stagePreset: stageA,
                            photoEntryId: photoId,
                            soundscapeTrackId: NostalgiaTrackId)
                    }),

                _ => new StoryEpisode(
                    EpisodeSeasonFinaleId,
                    "Season Finale: Our Living Scrapbook",
                    StoryTriggerKind.AnniversaryMilestone,
                    new[]
                    {
                        new StoryBeat(
                            $"Welcome to our Season Finale! Across {metrics.CompanionDays} companion day(s), Bond Lv.{metrics.BondLevel}, and {focusPhrase}, we've gathered {approvedChapters.Count} treasured scrapbook chapter(s).",
                            "シーズンフィナーレへようこそ！これまで一緒に綴ってきた大切な思い出のページを振り返りましょうね。",
                            "happy",
                            "Wave",
                            cameraAngle: "upper",
                            activity: actA,
                            choices: new[]
                            {
                                new StoryChoiceOption("Turn to our featured memory", 1, reactionEmotion: "happy", reactionGesture: "Nod"),
                                new StoryChoiceOption("Listen to the music box first", 1, reactionEmotion: "relaxed", reactionGesture: IsDeskStage(stageA) ? "Seated_Idle_Breathe" : "Wave")
                            },
                            stagePreset: stageA,
                            photoEntryId: photoId,
                            soundscapeTrackId: NostalgiaTrackId),
                        new StoryBeat(
                            !string.IsNullOrEmpty(chapterQuote)
                                ? $"My favorite page is '{chapterTitle}': \"{chapterQuote}\" Thank you for letting me keep every spark of your journey safe."
                                : $"Every photo on the wall and every quiet afternoon together made this season unforgettable. Shall we open a brand-new 3-Day Story Arc next?",
                            "壁に飾った写真も、静かな午後も、どれもかけがえのない宝物ですわ。次の新しい季節もご一緒させてくださいね。",
                            "happy",
                            "HeartBow",
                            cameraAngle: "upper",
                            activity: actB,
                            choices: new[]
                            {
                                new StoryChoiceOption("Launch next 3-Day Story Arc", -1, reactionEmotion: "happy", reactionGesture: "Peace", launchStoryArcId: NextStoryArcId),
                                new StoryChoiceOption("Write our Season Finale note in chat", -1, continueIntoLlmChat: true, llmContinuationPrompt: "That Season Finale scrapbook episode was lovely! Let's reflect on our favorite milestone.", reactionEmotion: "happy", reactionGesture: "HeartBow"),
                                new StoryChoiceOption("Close our Season Finale", -1, reactionEmotion: "relaxed", reactionGesture: "Bow")
                            },
                            stagePreset: stageB,
                            photoEntryId: photoId,
                            soundscapeTrackId: NostalgiaTrackId)
                    })
            };
        }

        public bool PlayAnniversaryEpisode(string episodeId, bool allowPreviewOverride = false)
        {
            if (_disposed || _storyController == null) return false;
            // H1: Strictly preserve Option 1 Visible-Hands ASMR (never interrupt AsmrHeadRest)
            if (_bridge != null && _bridge.IsAsmrHeadRestActive) return false;
            string id = NormalizeEpisodeId(episodeId);

            if (!allowPreviewOverride)
            {
                IReadOnlyList<AnniversaryEpisodeStatus> statuses = GetAnniversaryEpisodeStatuses();
                bool unlocked = false;
                for (int i = 0; i < statuses.Count; i++)
                {
                    if (string.Equals(statuses[i].EpisodeId, id, StringComparison.OrdinalIgnoreCase))
                    {
                        unlocked = statuses[i].IsUnlocked;
                        break;
                    }
                }
                if (!unlocked) return false;
            }

            StoryEpisode dynamicEpisode = BuildPlayableAnniversaryEpisode(id);
            bool started = _storyController.StartDynamicEpisode(dynamicEpisode);
            if (!started) return false;

            MarkEpisodeWatched(id);
            _bondService?.RecordInteraction("anniversary_episode", xpOverride: 15);
            return true;
        }

        public void MarkEpisodeWatched(string episodeId)
        {
            List<string> sanitized = CompanionBackupSerializer.SanitizeScrapbookState(new ScrapbookStateDto
            {
                watchedAnniversaryEpisodeIds = new List<string> { episodeId ?? string.Empty }
            }).watchedAnniversaryEpisodeIds;
            string clean = sanitized != null && sanitized.Count > 0 ? sanitized[0] : string.Empty;
            if (clean.Length == 0) return;

            long nowMs = _clock.UtcNowMs;
            ScrapbookStateDto snapshot;
            lock (_gate)
            {
                _state ??= ScrapbookStateDto.CreateDefault();
                bool exists = false;
                for (int i = 0; i < _state.watchedAnniversaryEpisodeIds.Count; i++)
                {
                    if (string.Equals(_state.watchedAnniversaryEpisodeIds[i], clean, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    _state.watchedAnniversaryEpisodeIds.Add(clean);
                }
                _state.updatedAtUtcMs = nowMs;
                _state = CompanionBackupSerializer.SanitizeScrapbookState(_state);
                _storage.SaveScrapbookState(_state);
                snapshot = _state.Clone();
            }

            _eventBus?.Publish(new ScrapbookStateUpdatedEvent(snapshot, $"Watched Anniversary Episode '{clean}'."));
        }

        private ScrapbookChapterDto UpsertChapterInternal(ScrapbookChapterDto chapter, string statusNote)
        {
            long nowMs = _clock.UtcNowMs;
            ScrapbookStateDto snapshot;
            ScrapbookChapterDto persisted = null;
            lock (_gate)
            {
                _state ??= ScrapbookStateDto.CreateDefault();
                var redactedSet = new HashSet<string>(_state.redactedMemoryIds, StringComparer.OrdinalIgnoreCase);
                ScrapbookChapterDto clean = CompanionBackupSerializer.SanitizeScrapbookChapter(chapter, redactedSet);
                if (clean == null) return null;

                int idx = -1;
                for (int i = 0; i < _state.chapters.Count; i++)
                {
                    if (string.Equals(_state.chapters[i].chapterId, clean.chapterId, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }
                if (idx >= 0) _state.chapters[idx] = clean;
                else _state.chapters.Add(clean);

                _state.updatedAtUtcMs = nowMs;
                _state = CompanionBackupSerializer.SanitizeScrapbookState(_state);
                _storage.SaveScrapbookState(_state);
                snapshot = _state.Clone();
                for (int i = 0; i < snapshot.chapters.Count; i++)
                {
                    if (string.Equals(snapshot.chapters[i].chapterId, clean.chapterId, StringComparison.OrdinalIgnoreCase))
                    {
                        persisted = snapshot.chapters[i];
                        break;
                    }
                }
            }

            _eventBus?.Publish(new ScrapbookStateUpdatedEvent(snapshot, statusNote));
            return persisted;
        }

        private ScrapbookChapterDto FindChapterById(string chapterId)
        {
            if (string.IsNullOrWhiteSpace(chapterId)) return null;
            string needle = chapterId.Trim();
            lock (_gate)
            {
                if (_state?.chapters == null) return null;
                for (int i = 0; i < _state.chapters.Count; i++)
                {
                    if (string.Equals(_state.chapters[i].chapterId, needle, StringComparison.OrdinalIgnoreCase))
                    {
                        return _state.chapters[i].Clone();
                    }
                }
            }
            return null;
        }

        private void EnsureFirstCompanionDayInitialized()
        {
            string earliest = _state.firstCompanionDayIso;
            IReadOnlyList<DailyFocusBucketDto> focus = _storage.LoadAllDailyFocusHistory();
            if (focus != null)
            {
                for (int i = 0; i < focus.Count; i++)
                {
                    earliest = ChooseEarlierDate(earliest, focus[i]?.dateIso);
                }
            }
            if (string.IsNullOrEmpty(earliest))
            {
                earliest = _clock.LocalNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            if (!string.Equals(_state.firstCompanionDayIso, earliest, StringComparison.Ordinal))
            {
                _state.firstCompanionDayIso = earliest;
                _state = CompanionBackupSerializer.SanitizeScrapbookState(_state);
                _storage.SaveScrapbookState(_state);
            }
        }

        private void HandleExternalScrapbookEvent(ScrapbookStateUpdatedEvent evt)
        {
            if (_disposed || !evt.IsExternalSync || evt.State == null) return;
            List<string> redactedSnapshot;
            lock (_gate)
            {
                _state = CompanionBackupSerializer.SanitizeScrapbookState(evt.State);
                redactedSnapshot = new List<string>(_state.redactedMemoryIds);
            }
            if (_photoWall != null && redactedSnapshot.Count > 0)
            {
                IReadOnlyList<MemoryBlockDto> allMem = _storage?.LoadMemoryBlocks();
                var contentById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (allMem != null)
                {
                    for (int i = 0; i < allMem.Count; i++)
                    {
                        MemoryBlockDto b = allMem[i];
                        if (b != null && !string.IsNullOrWhiteSpace(b.id) && !string.IsNullOrWhiteSpace(b.content))
                        {
                            contentById[b.id.Trim()] = b.content.Trim();
                        }
                    }
                }
                for (int i = 0; i < redactedSnapshot.Count; i++)
                {
                    contentById.TryGetValue(redactedSnapshot[i], out string content);
                    _photoWall.ClearFramedMemoryQuoteIfRedacted(redactedSnapshot[i], content);
                }
            }
        }

        private static readonly int[] RedactionPrefixLengths = { 360, 220, 200, 160, 100, 56 };

        public static List<string> BuildRedactionNeedles(string rawContent)
        {
            var needles = new List<string>(RedactionPrefixLengths.Length + 2);
            if (string.IsNullOrWhiteSpace(rawContent)) return needles;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void AddCandidate(string candidate)
            {
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    string c = candidate.Trim();
                    if (c.Length >= 4 && seen.Add(c)) needles.Add(c);
                }
            }

            string trimmed = rawContent.Trim();
            AddCandidate(trimmed);
            AddCandidate(SanitizeUntrustedQuote(trimmed, trimmed.Length));
            for (int i = 0; i < RedactionPrefixLengths.Length; i++)
            {
                AddCandidate(SanitizeUntrustedQuote(trimmed, RedactionPrefixLengths[i]));
            }
            needles.Sort((a, b) => b.Length.CompareTo(a.Length));
            return needles;
        }

        public static string ScrubTextWithNeedles(string source, IReadOnlyList<string> needles)
        {
            if (string.IsNullOrEmpty(source) || needles == null || needles.Count == 0) return source ?? string.Empty;
            string result = source;
            for (int i = 0; i < needles.Count; i++)
            {
                string n = needles[i];
                if (!string.IsNullOrEmpty(n) && n.Length >= 4 &&
                    result.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    result = ReplaceCaseInsensitive(result, n, "[redacted]");
                }
            }
            return result;
        }

        /// <summary>
        /// Filters persisted PinnedMemories and MemoryBlocks against Scrapbook redactedMemoryIds
        /// so redacted private memories never leak into live LLM chat or offline persona replies (C2).
        /// </summary>
        public static void FilterUnredactedMemories(
            ICompanionStorage storage,
            out List<string> unredactedPinned,
            out List<MemoryBlockDto> unredactedBlocks)
        {
            unredactedPinned = new List<string>();
            unredactedBlocks = new List<MemoryBlockDto>();
            if (storage == null) return;

            IReadOnlyList<string> rawPinned = storage.LoadPinnedMemories();
            IReadOnlyList<MemoryBlockDto> rawBlocks = storage.LoadMemoryBlocks();
            ScrapbookStateDto sb = storage.LoadScrapbookState();
            if (sb?.redactedMemoryIds == null || sb.redactedMemoryIds.Count == 0)
            {
                if (rawPinned != null) unredactedPinned.AddRange(rawPinned);
                if (rawBlocks != null) unredactedBlocks.AddRange(rawBlocks);
                return;
            }

            var redactedIds = new HashSet<string>(sb.redactedMemoryIds, StringComparer.OrdinalIgnoreCase);
            var redactedNeedles = new List<string>();
            var seenNeedles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (rawBlocks != null)
            {
                for (int i = 0; i < rawBlocks.Count; i++)
                {
                    MemoryBlockDto b = rawBlocks[i];
                    if (b == null) continue;
                    bool isRedacted = !string.IsNullOrWhiteSpace(b.id) && redactedIds.Contains(b.id.Trim());
                    if (isRedacted)
                    {
                        List<string> bn = BuildRedactionNeedles(b.content);
                        for (int n = 0; n < bn.Count; n++)
                        {
                            if (seenNeedles.Add(bn[n])) redactedNeedles.Add(bn[n]);
                        }
                    }
                    else
                    {
                        unredactedBlocks.Add(b);
                    }
                }
            }

            if (rawPinned != null)
            {
                for (int i = 0; i < rawPinned.Count; i++)
                {
                    string p = rawPinned[i];
                    if (string.IsNullOrWhiteSpace(p)) continue;
                    bool leaked = false;
                    for (int n = 0; n < redactedNeedles.Count; n++)
                    {
                        if (p.IndexOf(redactedNeedles[n], StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            leaked = true;
                            break;
                        }
                    }
                    if (!leaked) unredactedPinned.Add(p);
                }
            }
        }

        private string ScrubRedactedMemoryText(string text, HashSet<string> redactedSet)
        {
            if (string.IsNullOrWhiteSpace(text) || redactedSet == null || redactedSet.Count == 0) return text ?? string.Empty;
            var allNeedles = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IReadOnlyList<MemoryBlockDto> allMem = _storage.LoadMemoryBlocks();
            if (allMem != null)
            {
                for (int i = 0; i < allMem.Count; i++)
                {
                    MemoryBlockDto mem = allMem[i];
                    if (mem == null || string.IsNullOrWhiteSpace(mem.id) || string.IsNullOrWhiteSpace(mem.content)) continue;
                    if (!redactedSet.Contains(mem.id.Trim())) continue;
                    List<string> blockNeedles = BuildRedactionNeedles(mem.content);
                    for (int n = 0; n < blockNeedles.Count; n++)
                    {
                        if (seen.Add(blockNeedles[n])) allNeedles.Add(blockNeedles[n]);
                    }
                }
            }
            allNeedles.Sort((a, b) => b.Length.CompareTo(a.Length));
            return ScrubTextWithNeedles(text, allNeedles);
        }

        private static ScrapbookChapterDto SelectFeaturedChapter(List<ScrapbookChapterDto> approved, string episodeId)
        {
            if (approved == null || approved.Count == 0) return null;
            for (int i = 0; i < approved.Count; i++)
            {
                if (string.Equals(approved[i].episodeId, episodeId, StringComparison.OrdinalIgnoreCase))
                {
                    return approved[i];
                }
            }
            return approved[0];
        }

        public static string NormalizeEpisodeId(string raw)
        {
            string s = (raw ?? string.Empty).Trim().ToLowerInvariant();
            return s switch
            {
                EpisodeFirstWeekId => EpisodeFirstWeekId,
                Episode30DayStreakId => Episode30DayStreakId,
                Episode100FocusHoursId => Episode100FocusHoursId,
                _ => EpisodeSeasonFinaleId
            };
        }

        public static string ResolveStageForEpisode(string episodeId)
        {
            return NormalizeEpisodeId(episodeId) switch
            {
                EpisodeFirstWeekId => "Cozy Study Desk",
                Episode30DayStreakId => "Night Balcony",
                Episode100FocusHoursId => "Modern Loft",
                _ => "Cafe Window"
            };
        }

        private static bool IsDeskStage(string stagePreset) =>
            string.Equals(CompanionBackupSerializer.NormalizeBackdropPreset(stagePreset), "Cozy Study Desk", StringComparison.OrdinalIgnoreCase);

        private static string ResolveSecondaryStageForEpisode(string episodeId)
        {
            return NormalizeEpisodeId(episodeId) switch
            {
                EpisodeFirstWeekId => "Cafe Window",
                Episode30DayStreakId => "Cozy Study Desk",
                Episode100FocusHoursId => "Cozy Study Desk",
                _ => "Night Balcony"
            };
        }

        private static string ChooseEarlierDate(string a, string b)
        {
            string ca = CompanionBackupSerializer.NormalizeIsoDateOrEmpty(a);
            string cb = CompanionBackupSerializer.NormalizeIsoDateOrEmpty(b);
            if (ca.Length == 0) return cb;
            if (cb.Length == 0) return ca;
            return string.CompareOrdinal(ca, cb) <= 0 ? ca : cb;
        }

        public static string SanitizeUntrustedQuote(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw) || maxLen <= 0) return string.Empty;
            var sb = new StringBuilder(Math.Min(raw.Length, maxLen));
            bool prevSpace = false;
            for (int i = 0; i < raw.Length && sb.Length < maxLen; i++)
            {
                char c = raw[i];
                if (c < 0x20 || c == 0x7F || c == '<' || c == '>' || c == '[' || c == ']')
                {
                    if (!prevSpace && sb.Length > 0)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                    continue;
                }
                if (char.IsWhiteSpace(c))
                {
                    if (!prevSpace && sb.Length > 0)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                }
                else
                {
                    sb.Append(c);
                    prevSpace = false;
                }
            }
            return sb.ToString().Trim();
        }

        private static string ReplaceCaseInsensitive(string source, string oldValue, string newValue)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(oldValue)) return source ?? string.Empty;
            var sb = new StringBuilder(source.Length);
            int pos = 0;
            while (pos < source.Length)
            {
                int idx = source.IndexOf(oldValue, pos, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                {
                    sb.Append(source, pos, source.Length - pos);
                    break;
                }
                sb.Append(source, pos, idx - pos);
                sb.Append(newValue);
                pos = idx + oldValue.Length;
            }
            return sb.ToString();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _eventBus?.Unsubscribe<ScrapbookStateUpdatedEvent>(HandleExternalScrapbookEvent);
        }
    }
}
