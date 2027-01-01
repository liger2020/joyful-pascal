package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.LivingScrapbookEngine
import com.joyfulpascal.companion.ai.MiyukiStoryEngine
import com.joyfulpascal.companion.ai.StoryBeatPresentation
import com.joyfulpascal.companion.ai.StoryEpisode
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.MemoryBlock
import com.joyfulpascal.companion.data.ScrapbookChapter
import com.joyfulpascal.companion.data.ScrapbookState
import com.joyfulpascal.companion.data.SoundscapeSettings
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import java.time.LocalDate
import java.util.UUID
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext

typealias ScrapbookMetricsSnapshot = com.joyfulpascal.companion.ai.ScrapbookMetricsSnapshot
typealias AnniversaryEpisodeStatus = com.joyfulpascal.companion.ai.AnniversaryEpisodeStatus

data class ScrapbookUiState(
  val state: ScrapbookState = ScrapbookState.createDefault(),
  val metrics: ScrapbookMetricsSnapshot = ScrapbookMetricsSnapshot(),
  val episodeStatuses: List<AnniversaryEpisodeStatus> = emptyList(),
  val selectedChapterId: String = "",
  val statusMessage: String = "Privacy-first: Redacted memories are permanently excluded from episodes & LAN sync."
)

/**
 * Roadmap #19 (C8) Android delegate matching Desktop LivingScrapbookService 1:1.
 * Pure domain logic (metrics, episode unlocks, redaction scrubbing, chapter drafting,
 * and Anniversary Story Episode builders) lives in [LivingScrapbookEngine].
 */
class LivingScrapbookDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val storyEngine: MiyukiStoryEngine,
  private val photoWall: LivingPhotoWallDelegate,
  private val uiState: MutableStateFlow<CompanionUiState>,
  private val isBlockedByHigherPriority: () -> Boolean,
  private val onApplyStoryPresentation: (StoryBeatPresentation) -> Unit,
  private val onRecordBondInteraction: (kind: String, xpOverride: Int) -> Unit,
  private val onStatusBanner: (String) -> Unit,
  private val todayDateProvider: () -> LocalDate = { LocalDate.now() },
  private val nowMsProvider: () -> Long = { System.currentTimeMillis() }
) {
  companion object {
    const val EPISODE_FIRST_WEEK_ID = LivingScrapbookEngine.EPISODE_FIRST_WEEK_ID
    const val EPISODE_30_DAY_STREAK_ID = LivingScrapbookEngine.EPISODE_30_DAY_STREAK_ID
    const val EPISODE_100_FOCUS_HOURS_ID = LivingScrapbookEngine.EPISODE_100_FOCUS_HOURS_ID
    const val EPISODE_SEASON_FINALE_ID = LivingScrapbookEngine.EPISODE_SEASON_FINALE_ID
    const val NOSTALGIA_TRACK_ID = LivingScrapbookEngine.NOSTALGIA_TRACK_ID
    const val NEXT_STORY_ARC_ID = LivingScrapbookEngine.NEXT_STORY_ARC_ID

    fun normalizeEpisodeId(raw: String?): String = LivingScrapbookEngine.normalizeEpisodeId(raw)
    fun resolveStageForEpisode(episodeId: String?): String = LivingScrapbookEngine.resolveStageForEpisode(episodeId)
    fun sanitizeUntrustedQuote(raw: String?, maxLen: Int): String = LivingScrapbookEngine.sanitizeUntrustedQuote(raw, maxLen)
  }

  private val stateMutex = Mutex()
  private var hasHydrated = false
  private var observeJob: Job? = null

  var storyPriorStagePreset: String? = null
  var storyPriorSoundscape: SoundscapeSettings? = null
  var storyTransientWallArtApplied: Boolean = false

  private val _state = MutableStateFlow(ScrapbookUiState())
  val state: StateFlow<ScrapbookUiState> = _state.asStateFlow()

  fun redactedMemoryIdsSnapshot(): Set<String> = _state.value.state.redactedMemoryIds.toSet()

  fun filterUnredactedPinned(pinned: List<String>, blocks: List<MemoryBlock>): List<String> =
    LivingScrapbookEngine.filterUnredactedPinned(pinned, blocks, _state.value.state.redactedMemoryIds)

  fun startObservingState() {
    observeJob?.cancel()
    observeJob = scope.launch {
      uiState
        .map { Triple(it.bondState, it.dailyFocusHistory, it.memoryBlocks) }
        .distinctUntilChanged()
        .collect {
          stateMutex.withLock {
            refreshDerivedLocked(_state.value.state, _state.value.statusMessage)
          }
        }
    }
  }

  fun cancelJobs() {
    observeJob?.cancel()
    observeJob = null
  }

  private suspend fun ensureHydratedLocked() {
    if (hasHydrated) return
    val loaded = withContext(ioDispatcher) { repository.loadScrapbookState() }
    val base = if (_state.value.state != ScrapbookState.createDefault()) {
      LanSyncMergeEngine.mergeScrapbookStates(loaded, _state.value.state)
    } else {
      loaded
    }
    hasHydrated = true
    refreshDerivedLocked(base, _state.value.statusMessage)
  }

  fun hydrateFromDisk() {
    scope.launch {
      stateMutex.withLock {
        val loaded = withContext(ioDispatcher) { repository.loadScrapbookState() }
        var base = if (hasHydrated) {
          LanSyncMergeEngine.mergeScrapbookStates(loaded, _state.value.state)
        } else {
          loaded
        }
        val earliest = LivingScrapbookEngine.resolveEarliestDayIso(
          base.firstCompanionDayIso, uiState.value.dailyFocusHistory, todayDateProvider()
        )
        if (earliest != base.firstCompanionDayIso) {
          base = ScrapbookState.sanitize(base.copy(firstCompanionDayIso = earliest))
        }
        hasHydrated = true
        if (base != loaded) {
          val ok = persistAndRefreshLocked(base, _state.value.statusMessage)
          if (!ok) refreshDerivedLocked(loaded, _state.value.statusMessage)
        } else {
          refreshDerivedLocked(loaded, _state.value.statusMessage)
        }
      }
    }
  }

  fun applySyncedState(@Suppress("UNUSED_PARAMETER") synced: ScrapbookState?) {
    scope.launch {
      stateMutex.withLock {
        val persisted = withContext(ioDispatcher) { repository.loadScrapbookState() }
        hasHydrated = true
        refreshDerivedLocked(persisted, "Synced Living Memory Scrapbook state.")
      }
    }
  }

  fun selectChapter(chapterId: String) {
    _state.update { it.copy(selectedChapterId = chapterId.trim()) }
  }

  fun autoCuratePreviewDraft(targetEpisodeId: String? = EPISODE_SEASON_FINALE_ID, autoApprove: Boolean = false) {
    scope.launch {
      val draft = stateMutex.withLock {
        ensureHydratedLocked()
        val cur = _state.value.state
        val metrics = computeMetrics(cur)
        val latestPhoto = uiState.value.photoDiaryEntries.firstOrNull()
          ?: uiState.value.photoDiaryRemoteSummaries.firstOrNull()
        val nowMs = nowMsProvider()
        val chapId = "chap_${nowMs}_${UUID.randomUUID().toString().replace("-", "").take(6)}"
        val chapter = LivingScrapbookEngine.curateChapterDraft(
          cur, metrics, uiState.value.memoryBlocks, latestPhoto, targetEpisodeId, autoApprove, nowMs, chapId
        )
        upsertChapterLocked(
          chapter,
          if (autoApprove) "Curated & approved scrapbook chapter." else "Drafted editable preview. Review & approve before playing."
        )
      }
      if (draft != null) onStatusBanner("Scrapbook draft ready: ${draft.title}")
    }
  }

  fun saveChapterPreview(
    chapterId: String,
    editedTitle: String,
    editedSummary: String,
    stagePreset: String? = null,
    approvedForEpisodes: Boolean = true
  ) {
    if (chapterId.isBlank() && editedTitle.isBlank() && editedSummary.isBlank()) {
      _state.update { it.copy(statusMessage = "Enter a chapter title/summary or tap '+ Curate Draft' first.") }
      return
    }
    scope.launch {
      val saved = stateMutex.withLock {
        ensureHydratedLocked()
        val nowMs = nowMsProvider()
        val existing = _state.value.state.chapters.firstOrNull { it.chapterId.equals(chapterId.trim(), ignoreCase = true) }
        val resolvedId = chapterId.trim().ifEmpty { "chap_${nowMs}_${UUID.randomUUID().toString().replace("-", "").take(6)}" }
        val cleanTitle = sanitizeUntrustedQuote(editedTitle.ifBlank { existing?.title ?: "Memory Chapter" }, 96).ifBlank { "Memory Chapter" }
        val cleanSummary = sanitizeUntrustedQuote(editedSummary, 360)
        val next = ScrapbookChapter(
          chapterId = resolvedId,
          title = cleanTitle,
          summary = cleanSummary,
          stagePreset = ScrapbookChapter.normalizeStagePreset(stagePreset ?: existing?.stagePreset),
          sourceMemoryIds = existing?.sourceMemoryIds.orEmpty(),
          sourcePhotoEntryId = existing?.sourcePhotoEntryId.orEmpty(),
          focusSummary = existing?.focusSummary.orEmpty(),
          episodeId = existing?.episodeId?.ifBlank { EPISODE_SEASON_FINALE_ID } ?: EPISODE_SEASON_FINALE_ID,
          approvedForEpisodes = approvedForEpisodes,
          deleted = false,
          createdAtUtcMs = existing?.createdAtUtcMs?.takeIf { it > 0L } ?: nowMs,
          updatedAtUtcMs = nowMs
        )
        upsertChapterLocked(
          next,
          if (approvedForEpisodes) "Approved '${next.title}' for Anniversary Episodes." else "Saved draft '${next.title}'."
        )
      }
      if (saved != null) onStatusBanner(if (approvedForEpisodes) "Approved scrapbook chapter '${saved.title}'." else "Saved scrapbook draft.")
    }
  }

  fun redactMemory(memoryId: String) {
    val cleanId = sanitizeUntrustedQuote(memoryId, 64)
    if (cleanId.isEmpty()) return
    scope.launch {
      val redactedContent = uiState.value.memoryBlocks
        .firstOrNull { it.id.equals(cleanId, ignoreCase = true) }
        ?.content?.trim().orEmpty()
      val ok = stateMutex.withLock {
        ensureHydratedLocked()
        redactMemoryLocked(cleanId)
      }
      if (ok) {
        photoWall.clearFramedMemoryQuoteIfRedacted(cleanId, redactedContent)
        onStatusBanner("Redacted memory from scrapbook, episodes & Photo-Wall.")
      }
    }
  }

  fun excludeOrDeleteChapter(chapterId: String, deleteTombstone: Boolean = true, redactLinkedMemories: Boolean = false) {
    val cleanId = chapterId.trim()
    if (cleanId.isEmpty()) return
    scope.launch {
      val redactedPairs = ArrayList<Pair<String, String>>()
      stateMutex.withLock {
        ensureHydratedLocked()
        val cur = _state.value.state
        val target = cur.chapters.firstOrNull { it.chapterId.equals(cleanId, ignoreCase = true) } ?: return@withLock
        if (redactLinkedMemories) {
          for (mid in target.sourceMemoryIds) {
            val content = uiState.value.memoryBlocks
              .firstOrNull { it.id.equals(mid, ignoreCase = true) }
              ?.content?.trim().orEmpty()
            if (redactMemoryLocked(mid)) {
              redactedPairs.add(mid to content)
            }
          }
        }
        val nowMs = nowMsProvider()
        val refreshed = _state.value.state
        val updatedChapters = refreshed.chapters.map { ch ->
          if (!ch.chapterId.equals(cleanId, ignoreCase = true)) {
            ch
          } else if (deleteTombstone) {
            ch.copy(
              approvedForEpisodes = false,
              deleted = true,
              summary = "",
              sourceMemoryIds = emptyList(),
              sourcePhotoEntryId = "",
              updatedAtUtcMs = nowMs
            )
          } else if (redactLinkedMemories) {
            ch.copy(
              title = "Redacted Memory Chapter",
              summary = "",
              sourceMemoryIds = emptyList(),
              approvedForEpisodes = false,
              updatedAtUtcMs = nowMs
            )
          } else {
            ch.copy(approvedForEpisodes = false, updatedAtUtcMs = nowMs)
          }
        }
        val next = ScrapbookState.sanitize(refreshed.copy(chapters = updatedChapters, updatedAtUtcMs = nowMs))
        persistAndRefreshLocked(
          next,
          if (deleteTombstone) "Deleted scrapbook chapter (tombstone synced)." else "Excluded chapter & redacted summary."
        )
      }
      for ((mid, content) in redactedPairs) {
        photoWall.clearFramedMemoryQuoteIfRedacted(mid, content)
      }
    }
  }

  fun frameChapterPhotoOnDesk(chapterId: String) {
    val chapter = _state.value.state.chapters.firstOrNull {
      !it.deleted && it.chapterId.equals(chapterId.trim(), ignoreCase = true)
    } ?: return
    val photoId = chapter.sourcePhotoEntryId.ifBlank {
      uiState.value.photoDiaryEntries.firstOrNull()?.entryId
        ?: uiState.value.photoDiaryRemoteSummaries.firstOrNull()?.entryId
        ?: ""
    }
    if (photoId.isBlank()) {
      onStatusBanner("Snap a Photo Diary shot first to frame this chapter.")
      return
    }
    val redactedLower = _state.value.state.redactedMemoryIds.mapTo(HashSet()) { it.lowercase() }
    val safeMemId = chapter.sourceMemoryIds.firstOrNull { it.lowercase() !in redactedLower }
    photoWall.framePhotoOnDesk(photoId, memoryBlockId = safeMemId)
  }

  fun buildPlayableAnniversaryEpisode(episodeId: String): StoryEpisode {
    val cur = _state.value.state
    return LivingScrapbookEngine.buildPlayableAnniversaryEpisode(
      episodeId = episodeId,
      cur = cur,
      metrics = computeMetrics(cur),
      memoryBlocks = uiState.value.memoryBlocks
    )
  }

  fun playAnniversaryEpisode(episodeId: String, allowPreviewOverride: Boolean = false): Boolean {
    if (isBlockedByHigherPriority()) {
      onStatusBanner("Pause Dance or ASMR mode before launching an Anniversary Episode.")
      return false
    }
    val id = normalizeEpisodeId(episodeId)
    val statuses = LivingScrapbookEngine.evaluateEpisodeStatuses(_state.value.state, computeMetrics(_state.value.state))
    val target = statuses.firstOrNull { it.episodeId.equals(id, ignoreCase = true) }
    if (!allowPreviewOverride && target != null && !target.isUnlocked) {
      onStatusBanner("Locked (${target.progressText}). Approve a scrapbook chapter to unlock Season Finale!")
      return false
    }
    val ep = buildPlayableAnniversaryEpisode(id)
    val presentation = storyEngine.startDynamicEpisode(ep) ?: return false
    onApplyStoryPresentation(presentation)
    onRecordBondInteraction("anniversary_episode", 15)

    scope.launch {
      stateMutex.withLock {
        ensureHydratedLocked()
        val cur = _state.value.state
        val watched = if (cur.watchedAnniversaryEpisodeIds.any { it.equals(id, ignoreCase = true) }) {
          cur.watchedAnniversaryEpisodeIds
        } else {
          cur.watchedAnniversaryEpisodeIds + id
        }
        val next = ScrapbookState.sanitize(cur.copy(watchedAnniversaryEpisodeIds = watched, updatedAtUtcMs = nowMsProvider()))
        persistAndRefreshLocked(next, "Playing Anniversary Episode: ${ep.title}")
      }
    }
    return true
  }

  private suspend fun upsertChapterLocked(chapter: ScrapbookChapter, statusNote: String): ScrapbookChapter? {
    val cur = _state.value.state
    val redactedLower = cur.redactedMemoryIds.mapTo(HashSet()) { it.lowercase() }
    val clean = ScrapbookChapter.sanitize(chapter, redactedLower) ?: return null
    val remaining = cur.chapters.filterNot { it.chapterId.equals(clean.chapterId, ignoreCase = true) }
    val next = ScrapbookState.sanitize(
      cur.copy(
        chapters = remaining + clean,
        updatedAtUtcMs = nowMsProvider()
      )
    )
    if (!persistAndRefreshLocked(next, statusNote, selectedIdOverride = clean.chapterId)) return null
    return _state.value.state.chapters.firstOrNull { it.chapterId.equals(clean.chapterId, ignoreCase = true) }
  }

  private suspend fun redactMemoryLocked(cleanId: String): Boolean {
    val cur = _state.value.state
    val redactedContent = uiState.value.memoryBlocks
      .firstOrNull { it.id.equals(cleanId, ignoreCase = true) }
      ?.content?.trim().orEmpty()
    val next = LivingScrapbookEngine.applyMemoryRedaction(cur, cleanId, redactedContent, nowMsProvider())
    return persistAndRefreshLocked(next, "Redacted memory '$cleanId' from scrapbook & episodes.")
  }

  private suspend fun persistAndRefreshLocked(
    next: ScrapbookState,
    statusMessage: String,
    selectedIdOverride: String? = null
  ): Boolean {
    val result = withContext(ioDispatcher) {
      runCatching { repository.saveScrapbookState(next) }
    }
    return result.fold(
      onSuccess = { saved ->
        refreshDerivedLocked(saved, statusMessage, selectedIdOverride)
        true
      },
      onFailure = {
        val errMsg = "Could not encrypt scrapbook state; changes not saved."
        _state.update { it.copy(statusMessage = errMsg) }
        onStatusBanner(errMsg)
        false
      }
    )
  }

  private fun refreshDerivedLocked(
    saved: ScrapbookState,
    statusMessage: String,
    selectedIdOverride: String? = null
  ) {
    val metrics = computeMetrics(saved)
    val statuses = LivingScrapbookEngine.evaluateEpisodeStatuses(saved, metrics)
    val activeChapters = saved.chapters.filter { !it.deleted }
    val curSel = selectedIdOverride ?: _state.value.selectedChapterId
    val resolvedSel = activeChapters.firstOrNull { it.chapterId.equals(curSel, ignoreCase = true) }?.chapterId
      ?: activeChapters.firstOrNull()?.chapterId.orEmpty()
    _state.value = ScrapbookUiState(
      state = saved,
      metrics = metrics,
      episodeStatuses = statuses,
      selectedChapterId = resolvedSel,
      statusMessage = statusMessage
    )
  }

  private fun computeMetrics(snap: ScrapbookState): ScrapbookMetricsSnapshot {
    val appState = uiState.value
    return LivingScrapbookEngine.computeMetrics(
      snap = snap,
      focusBuckets = appState.dailyFocusHistory,
      bondLevel = appState.bondState.bondLevel,
      dailyStreakDays = appState.bondState.dailyStreakDays,
      today = todayDateProvider()
    )
  }
}
