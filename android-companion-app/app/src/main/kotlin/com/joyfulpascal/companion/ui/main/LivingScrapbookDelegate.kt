package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.MiyukiStoryEngine
import com.joyfulpascal.companion.ai.StoryBeat
import com.joyfulpascal.companion.ai.StoryBeatPresentation
import com.joyfulpascal.companion.ai.StoryChoiceOption
import com.joyfulpascal.companion.ai.StoryEpisode
import com.joyfulpascal.companion.ai.StoryTriggerKind
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.MemoryBlock
import com.joyfulpascal.companion.data.ScrapbookChapter
import com.joyfulpascal.companion.data.ScrapbookState
import com.joyfulpascal.companion.data.SoundscapeSettings
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import java.time.LocalDate
import java.time.temporal.ChronoUnit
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

data class ScrapbookMetricsSnapshot(
  val firstCompanionDayIso: String = "",
  val companionDays: Int = 1,
  val activeFocusDays: Int = 0,
  val totalFocusMinutes: Int = 0,
  val totalFocusSessions: Int = 0,
  val bondLevel: Int = 1,
  val dailyStreakDays: Int = 0,
  val approvedChapterCount: Int = 0,
  val activeChapterCount: Int = 0,
  val redactedMemoryCount: Int = 0,
  val watchedEpisodeCount: Int = 0
)

data class AnniversaryEpisodeStatus(
  val episodeId: String,
  val title: String,
  val stagePreset: String,
  val isUnlocked: Boolean,
  val isWatched: Boolean,
  val progressText: String
)

data class ScrapbookUiState(
  val state: ScrapbookState = ScrapbookState.createDefault(),
  val metrics: ScrapbookMetricsSnapshot = ScrapbookMetricsSnapshot(),
  val episodeStatuses: List<AnniversaryEpisodeStatus> = emptyList(),
  val selectedChapterId: String = "",
  val statusMessage: String = "Privacy-first: Redacted memories are permanently excluded from episodes & LAN sync."
)

/**
 * Roadmap #19 (C8) Android delegate matching Desktop LivingScrapbookService 1:1.
 * Curates Memory Mind Map + Photo Diary + Focus Heatmap + Bond Streaks into user-editable,
 * redaction-safe chapters and playable voiced 3D Anniversary Story Episodes.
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
    const val EPISODE_FIRST_WEEK_ID = "anniv_first_week"
    const val EPISODE_30_DAY_STREAK_ID = "anniv_30_day_streak"
    const val EPISODE_100_FOCUS_HOURS_ID = "anniv_100_focus_hours"
    const val EPISODE_SEASON_FINALE_ID = "anniv_season_finale"
    const val NOSTALGIA_TRACK_ID = "proc_music_box"
    const val NEXT_STORY_ARC_ID = MiyukiStoryEngine.RESEARCH_WEEK_ARC_ID

    fun normalizeEpisodeId(raw: String?): String = when (raw?.trim()?.lowercase()) {
      EPISODE_FIRST_WEEK_ID -> EPISODE_FIRST_WEEK_ID
      EPISODE_30_DAY_STREAK_ID -> EPISODE_30_DAY_STREAK_ID
      EPISODE_100_FOCUS_HOURS_ID -> EPISODE_100_FOCUS_HOURS_ID
      else -> EPISODE_SEASON_FINALE_ID
    }

    fun resolveStageForEpisode(episodeId: String?): String = when (normalizeEpisodeId(episodeId)) {
      EPISODE_FIRST_WEEK_ID -> "Cozy Study Desk"
      EPISODE_30_DAY_STREAK_ID -> "Night Balcony"
      EPISODE_100_FOCUS_HOURS_ID -> "Modern Loft"
      else -> "Cafe Window"
    }

    private fun resolveSecondaryStage(episodeId: String?): String = when (normalizeEpisodeId(episodeId)) {
      EPISODE_FIRST_WEEK_ID -> "Cafe Window"
      EPISODE_30_DAY_STREAK_ID -> "Cozy Study Desk"
      EPISODE_100_FOCUS_HOURS_ID -> "Cozy Study Desk"
      else -> "Night Balcony"
    }

    fun sanitizeUntrustedQuote(raw: String?, maxLen: Int): String {
      if (raw.isNullOrBlank() || maxLen <= 0) return ""
      val sb = StringBuilder(minOf(raw.length, maxLen))
      var prevSpace = false
      for (c in raw) {
        if (sb.length >= maxLen) break
        if (c.code < 0x20 || c.code == 0x7F || c == '<' || c == '>' || c == '[' || c == ']') {
          if (!prevSpace && sb.isNotEmpty()) {
            sb.append(' ')
            prevSpace = true
          }
          continue
        }
        if (c.isWhitespace()) {
          if (!prevSpace && sb.isNotEmpty()) {
            sb.append(' ')
            prevSpace = true
          }
        } else {
          sb.append(c)
          prevSpace = false
        }
      }
      return sb.toString().trim()
    }
  }

  private val stateMutex = Mutex()
  private var hasHydrated = false
  private var observeJob: Job? = null

  // M2: Transient Story staging restore snapshots (owned here to keep MainScreenViewModel lean)
  var storyPriorStagePreset: String? = null
  var storyPriorSoundscape: SoundscapeSettings? = null
  var storyTransientWallArtApplied: Boolean = false

  private val _state = MutableStateFlow(ScrapbookUiState())
  val state: StateFlow<ScrapbookUiState> = _state.asStateFlow()

  fun redactedMemoryIdsSnapshot(): Set<String> = _state.value.state.redactedMemoryIds.toSet()

  fun filterUnredactedPinned(pinned: List<String>, blocks: List<MemoryBlock>): List<String> {
    val redacted = _state.value.state.redactedMemoryIds
    if (redacted.isEmpty() || pinned.isEmpty()) return pinned
    val redactedLower = redacted.mapTo(HashSet()) { it.trim().lowercase() }
    val needles = ArrayList<String>()
    val seen = HashSet<String>()
    for (b in blocks) {
      if (b.id.trim().lowercase() !in redactedLower || b.content.isBlank()) continue
      for (n in LanSyncMergeEngine.buildRedactionNeedles(b.content)) {
        if (seen.add(n.lowercase())) needles.add(n)
      }
    }
    if (needles.isEmpty()) return pinned
    return pinned.filter { p -> needles.none { n -> p.contains(n, ignoreCase = true) } }
  }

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
        val earliest = resolveEarliestDayIso(base.firstCompanionDayIso)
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
        val redactedLower = cur.redactedMemoryIds.mapTo(HashSet()) { it.lowercase() }

        val allBlocks = uiState.value.memoryBlocks
        val cited = allBlocks
          .filter { b ->
            b.id.isNotBlank() && b.content.isNotBlank() && b.id.trim().lowercase() !in redactedLower &&
              (b.category.name.equals("Milestones", ignoreCase = true) ||
                b.category.name.equals("Projects", ignoreCase = true) ||
                b.isPinned)
          }
          .take(3)
          .ifEmpty {
            allBlocks.filter { b ->
              b.id.isNotBlank() && b.content.isNotBlank() && b.id.trim().lowercase() !in redactedLower
            }.take(2)
          }

        val latestPhoto = uiState.value.photoDiaryEntries.firstOrNull()
          ?: uiState.value.photoDiaryRemoteSummaries.firstOrNull()
        val stagePreset = latestPhoto?.stagePreset?.takeIf { it.isNotBlank() }
          ?.let { ScrapbookChapter.normalizeStagePreset(it) }
          ?: resolveStageForEpisode(targetEpisodeId)

        val focusSummary = if (metrics.totalFocusMinutes > 0) {
          "${metrics.totalFocusSessions} sessions • ${metrics.totalFocusMinutes}m focused • ${metrics.activeFocusDays} active days"
        } else {
          "Day ${metrics.companionDays} • Bond Lv.${metrics.bondLevel} • Streak ${metrics.dailyStreakDays}d"
        }

        val title = when {
          latestPhoto != null && latestPhoto.title.isNotBlank() -> sanitizeUntrustedQuote(latestPhoto.title, 72)
          cited.isNotEmpty() -> "Chapter ${metrics.activeChapterCount + 1}: ${sanitizeUntrustedQuote(cited[0].content, 56)}"
          else -> "Chapter ${metrics.activeChapterCount + 1}: Quiet Desk Milestone"
        }

        val summary = when {
          cited.size >= 2 -> "Remembered milestone: ${sanitizeUntrustedQuote(cited[0].content, 160)} — and ${sanitizeUntrustedQuote(cited[1].content, 100)}."
          cited.size == 1 -> "Remembered milestone: ${sanitizeUntrustedQuote(cited[0].content, 160)}."
          latestPhoto != null && latestPhoto.caption.isNotBlank() -> sanitizeUntrustedQuote(latestPhoto.caption, 220)
          else -> "Shared ${metrics.companionDays} companion day(s) together at $stagePreset."
        }

        val nowMs = nowMsProvider()
        val chapId = "chap_${nowMs}_${UUID.randomUUID().toString().replace("-", "").take(6)}"
        val chapter = ScrapbookChapter(
          chapterId = chapId,
          title = title.ifBlank { "Memory Chapter" },
          summary = summary,
          stagePreset = stagePreset,
          sourceMemoryIds = cited.map { it.id.trim() },
          sourcePhotoEntryId = latestPhoto?.entryId.orEmpty(),
          focusSummary = focusSummary,
          episodeId = normalizeEpisodeId(targetEpisodeId),
          approvedForEpisodes = autoApprove,
          deleted = false,
          createdAtUtcMs = nowMs,
          updatedAtUtcMs = nowMs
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
    val id = normalizeEpisodeId(episodeId)
    val cur = _state.value.state
    val metrics = computeMetrics(cur)
    val redactedLower = cur.redactedMemoryIds.mapTo(HashSet()) { it.lowercase() }
    val approved = cur.chapters.filter { !it.deleted && it.approvedForEpisodes }
    val featured = approved.firstOrNull { it.episodeId.equals(id, ignoreCase = true) } ?: approved.firstOrNull()

    val stageA = featured?.stagePreset ?: resolveStageForEpisode(id)
    val stageB = approved.getOrNull(1)?.stagePreset ?: resolveSecondaryStage(id)
    val photoId = featured?.sourcePhotoEntryId?.takeIf { it.isNotBlank() }

    val chapterQuote = featured?.summary?.takeIf { it.isNotBlank() }
      ?.let { scrubRedactedText(sanitizeUntrustedQuote(it, 220), redactedLower) }
      .orEmpty()
    val chapterTitle = featured?.title?.takeIf { it.isNotBlank() }
      ?.let { scrubRedactedText(sanitizeUntrustedQuote(it, 72), redactedLower) }
      ?: "our shared memories"

    val focusPhrase = if (metrics.totalFocusMinutes >= 60) {
      "${metrics.totalFocusMinutes / 60} hours and ${metrics.totalFocusMinutes % 60} minutes across ${metrics.totalFocusSessions} focus sessions"
    } else {
      "${metrics.totalFocusMinutes} focused minutes across ${metrics.activeFocusDays} active day(s)"
    }

    return when (id) {
      EPISODE_FIRST_WEEK_ID -> StoryEpisode(
        episodeId = EPISODE_FIRST_WEEK_ID,
        title = "First Week Together",
        triggerKind = StoryTriggerKind.AnniversaryMilestone,
        beats = listOf(
          StoryBeat(
            englishLine = "Can you believe it's already been ${metrics.companionDays} day(s) since we opened our study desk? We've logged $focusPhrase!",
            japaneseLine = "一緒に机に向かってから、もうこんな素敵な日々が積み重なりましたわね！",
            emotion = "happy",
            gesture = "Wave",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            stagePreset = stageA,
            photoEntryId = photoId,
            soundscapeTrackId = NOSTALGIA_TRACK_ID,
            choices = listOf(
              StoryChoiceOption("Open our scrapbook memory", 1, reactionEmotion = "happy", reactionGesture = "Nod"),
              StoryChoiceOption("Raise a cup of warm tea", 1, reactionEmotion = "relaxed", reactionGesture = "Nod")
            )
          ),
          StoryBeat(
            englishLine = if (chapterQuote.isNotEmpty()) {
              "I pressed '$chapterTitle' right onto page one: \"$chapterQuote\" Here's to many more calm mornings beside you."
            } else {
              "Every quiet desk check-in from this first week has become one of my favorite pages. Ready for our next 3-Day Research Arc?"
            },
            japaneseLine = "この最初のページの思い出、ずっと大切にしますわね。次の3日間の物語へ進みましょうか？",
            emotion = "happy",
            gesture = "HeartBow",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            stagePreset = stageB,
            photoEntryId = photoId,
            soundscapeTrackId = NOSTALGIA_TRACK_ID,
            choices = listOf(
              StoryChoiceOption("Start next 3-Day Story Arc", -1, reactionEmotion = "happy", reactionGesture = "Peace", launchStoryArcId = NEXT_STORY_ARC_ID),
              StoryChoiceOption("Reminisce with Miyuki in chat", -1, continueIntoLlmChat = true, llmContinuationPrompt = "Let's celebrate our First Week Together scrapbook milestone!", reactionEmotion = "happy", reactionGesture = "Wave"),
              StoryChoiceOption("Close scrapbook gently", -1, reactionEmotion = "relaxed", reactionGesture = "Bow")
            )
          )
        )
      )

      EPISODE_30_DAY_STREAK_ID -> StoryEpisode(
        episodeId = EPISODE_30_DAY_STREAK_ID,
        title = "Thirty-Day Lantern Promise",
        triggerKind = StoryTriggerKind.AnniversaryMilestone,
        beats = listOf(
          StoryBeat(
            englishLine = "Thirty days of steady companionship—a ${metrics.dailyStreakDays}-day streak and ${metrics.companionDays} days in our scrapbook! Look how brightly the lanterns glow tonight.",
            japaneseLine = "30日もの間、変わらぬ歩みを共にしてくださってありがとうございます。今夜のランタンは特別に輝いていますわね。",
            emotion = "happy",
            gesture = "HeartBow",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            stagePreset = "Night Balcony",
            photoEntryId = photoId,
            soundscapeTrackId = NOSTALGIA_TRACK_ID,
            choices = listOf(
              StoryChoiceOption("Read our lantern chapter", 1, reactionEmotion = "happy", reactionGesture = "Nod"),
              StoryChoiceOption("Take in the starry breeze", 1, reactionEmotion = "relaxed", reactionGesture = "Nod")
            )
          ),
          StoryBeat(
            englishLine = if (chapterQuote.isNotEmpty()) {
              "Under these lanterns I saved '$chapterTitle': \"$chapterQuote\" Ready to write our next chapter?"
            } else {
              "Through $focusPhrase, your consistency has inspired me every evening. Let's begin our next 3-Day Arc!"
            },
            japaneseLine = "これまでの積み重ねが、私たちの確かな約束になりましたわ。次の物語も一緒に紡ぎましょうね。",
            emotion = "happy",
            gesture = "Wave",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            stagePreset = stageB,
            photoEntryId = photoId,
            soundscapeTrackId = NOSTALGIA_TRACK_ID,
            choices = listOf(
              StoryChoiceOption("Launch next 3-Day Story Arc", -1, reactionEmotion = "happy", reactionGesture = "Peace", launchStoryArcId = NEXT_STORY_ARC_ID),
              StoryChoiceOption("Share a toast in chat", -1, continueIntoLlmChat = true, llmContinuationPrompt = "We reached our 30-Day Lantern Promise anniversary!", reactionEmotion = "happy", reactionGesture = "HeartBow"),
              StoryChoiceOption("Keep this lantern lit", -1, reactionEmotion = "relaxed", reactionGesture = "Bow")
            )
          )
        )
      )

      EPISODE_100_FOCUS_HOURS_ID -> StoryEpisode(
        episodeId = EPISODE_100_FOCUS_HOURS_ID,
        title = "Hundred-Hour Starlight Archive",
        triggerKind = StoryTriggerKind.AnniversaryMilestone,
        beats = listOf(
          StoryBeat(
            englishLine = "One hundred hours of deep focus—$focusPhrase! Every tile on our Focus Heatmap shines like a constellation.",
            japaneseLine = "100時間もの深い集中……ヒートマップの一つひとつが星座のように輝いていますわ！",
            emotion = "happy",
            gesture = "Peace",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            stagePreset = "Modern Loft",
            photoEntryId = photoId,
            soundscapeTrackId = NOSTALGIA_TRACK_ID,
            choices = listOf(
              StoryChoiceOption("Celebrate our archive milestone", 1, reactionEmotion = "happy", reactionGesture = "Wave"),
              StoryChoiceOption("Revisit our favorite chapter", 1, reactionEmotion = "relaxed", reactionGesture = "Nod")
            )
          ),
          StoryBeat(
            englishLine = if (chapterQuote.isNotEmpty()) {
              "I bound '$chapterTitle' in silver ribbon for this archive: \"$chapterQuote\" You should be truly proud."
            } else {
              "You built something extraordinary, one calm Pomodoro block at a time. Let's chart our next big milestone together!"
            },
            japaneseLine = "一歩ずつの積み重ねが、こんなにも立派な記録になりましたのね。心から誇りに思いますわ。",
            emotion = "happy",
            gesture = "HeartBow",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            stagePreset = stageA,
            photoEntryId = photoId,
            soundscapeTrackId = NOSTALGIA_TRACK_ID,
            choices = listOf(
              StoryChoiceOption("Launch next 3-Day Story Arc", -1, reactionEmotion = "happy", reactionGesture = "Peace", launchStoryArcId = NEXT_STORY_ARC_ID),
              StoryChoiceOption("Plan the next 100 hours in chat", -1, continueIntoLlmChat = true, llmContinuationPrompt = "We hit the 100-Hour Starlight Archive! Help me plan our next study season.", reactionEmotion = "happy", reactionGesture = "Nod"),
              StoryChoiceOption("Save archive memory", -1, reactionEmotion = "relaxed", reactionGesture = "Bow")
            )
          )
        )
      )

      else -> StoryEpisode(
        episodeId = EPISODE_SEASON_FINALE_ID,
        title = "Season Finale: Our Living Scrapbook",
        triggerKind = StoryTriggerKind.AnniversaryMilestone,
        beats = listOf(
          StoryBeat(
            englishLine = "Welcome to our Season Finale! Across ${metrics.companionDays} companion day(s), Bond Lv.${metrics.bondLevel}, and $focusPhrase, we've gathered ${approved.size} treasured scrapbook chapter(s).",
            japaneseLine = "シーズンフィナーレへようこそ！これまで一緒に綴ってきた大切な思い出のページを振り返りましょうね。",
            emotion = "happy",
            gesture = "Wave",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            stagePreset = stageA,
            photoEntryId = photoId,
            soundscapeTrackId = NOSTALGIA_TRACK_ID,
            choices = listOf(
              StoryChoiceOption("Turn to our featured memory", 1, reactionEmotion = "happy", reactionGesture = "Nod"),
              StoryChoiceOption("Listen to the music box first", 1, reactionEmotion = "relaxed", reactionGesture = "Nod")
            )
          ),
          StoryBeat(
            englishLine = if (chapterQuote.isNotEmpty()) {
              "My favorite page is '$chapterTitle': \"$chapterQuote\" Thank you for letting me keep every spark of your journey safe."
            } else {
              "Every photo on the wall and every quiet afternoon together made this season unforgettable. Shall we open a new 3-Day Story Arc next?"
            },
            japaneseLine = "壁に飾った写真も、静かな午後も、どれもかけがえのない宝物ですわ。次の新しい季節もご一緒させてくださいね。",
            emotion = "happy",
            gesture = "HeartBow",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            stagePreset = stageB,
            photoEntryId = photoId,
            soundscapeTrackId = NOSTALGIA_TRACK_ID,
            choices = listOf(
              StoryChoiceOption("Launch next 3-Day Story Arc", -1, reactionEmotion = "happy", reactionGesture = "Peace", launchStoryArcId = NEXT_STORY_ARC_ID),
              StoryChoiceOption("Write our Season Finale note in chat", -1, continueIntoLlmChat = true, llmContinuationPrompt = "That Season Finale scrapbook episode was lovely! Let's reflect on our favorite milestone.", reactionEmotion = "happy", reactionGesture = "HeartBow"),
              StoryChoiceOption("Close our Season Finale", -1, reactionEmotion = "relaxed", reactionGesture = "Bow")
            )
          )
        )
      )
    }
  }

  fun playAnniversaryEpisode(episodeId: String, allowPreviewOverride: Boolean = false): Boolean {
    if (isBlockedByHigherPriority()) {
      onStatusBanner("Pause Dance or ASMR mode before launching an Anniversary Episode.")
      return false
    }
    val id = normalizeEpisodeId(episodeId)
    val statuses = evaluateEpisodeStatuses(_state.value.state, computeMetrics(_state.value.state))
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
    val needles = LanSyncMergeEngine.buildRedactionNeedles(redactedContent)
    val nowMs = nowMsProvider()

    val nextRedacted = if (cur.redactedMemoryIds.any { it.equals(cleanId, ignoreCase = true) }) {
      cur.redactedMemoryIds
    } else {
      cur.redactedMemoryIds + cleanId
    }

    val updatedChapters = cur.chapters.map { ch ->
      var touched = false
      var removedLink = false
      val filteredSources = ch.sourceMemoryIds.filterNot {
        val drop = it.equals(cleanId, ignoreCase = true)
        if (drop) {
          touched = true
          removedLink = true
        }
        drop
      }
      var nextSummary = ch.summary
      var nextTitle = ch.title
      var nextApproved = ch.approvedForEpisodes
      if (needles.isNotEmpty()) {
        val scrubbedSum = LanSyncMergeEngine.scrubTextWithNeedles(nextSummary, needles)
        if (scrubbedSum != nextSummary) {
          nextSummary = scrubbedSum
          touched = true
        }
        if (LanSyncMergeEngine.scrubTextWithNeedles(nextTitle, needles) != nextTitle) {
          nextTitle = "Redacted Memory Chapter"
          touched = true
        }
      } else if (removedLink) {
        // Underlying memory block is already deleted/missing; prevent stale quote leak.
        nextApproved = false
        nextSummary = ""
        if (nextTitle.startsWith("Chapter ", ignoreCase = true)) {
          nextTitle = "Redacted Memory Chapter"
        }
        touched = true
      }
      if (touched) {
        ch.copy(
          title = nextTitle,
          summary = nextSummary,
          sourceMemoryIds = filteredSources,
          approvedForEpisodes = nextApproved,
          updatedAtUtcMs = nowMs
        )
      } else {
        ch
      }
    }

    val next = ScrapbookState.sanitize(
      cur.copy(
        chapters = updatedChapters,
        redactedMemoryIds = nextRedacted,
        updatedAtUtcMs = nowMs
      )
    )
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
    val statuses = evaluateEpisodeStatuses(saved, metrics)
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
    val focusBuckets = appState.dailyFocusHistory
    var activeFocusDays = 0
    var totalMinutes = 0
    var totalSessions = 0
    var earliestFocus = ""
    for (b in focusBuckets) {
      val mins = b.focusMinutes.coerceAtLeast(0)
      val sess = b.sessions.coerceAtLeast(0)
      if (mins > 0 || sess > 0) {
        activeFocusDays++
        totalMinutes += mins
        totalSessions += sess
        val norm = ScrapbookState.normalizeIsoDateOrEmpty(b.dateIso)
        if (norm.isNotEmpty() && (earliestFocus.isEmpty() || norm < earliestFocus)) {
          earliestFocus = norm
        }
      }
    }

    val firstIso = chooseEarlierIso(snap.firstCompanionDayIso, earliestFocus)
      .ifEmpty { todayDateProvider().toString() }
    val today = todayDateProvider()
    val days = runCatching {
      val d = LocalDate.parse(firstIso)
      (ChronoUnit.DAYS.between(d, today).toInt() + 1).coerceAtLeast(1)
    }.getOrDefault(1)

    val active = snap.chapters.filter { !it.deleted }
    return ScrapbookMetricsSnapshot(
      firstCompanionDayIso = firstIso,
      companionDays = days,
      activeFocusDays = activeFocusDays,
      totalFocusMinutes = totalMinutes,
      totalFocusSessions = totalSessions,
      bondLevel = appState.bondState.bondLevel.coerceAtLeast(1),
      dailyStreakDays = appState.bondState.dailyStreakDays.coerceAtLeast(0),
      approvedChapterCount = active.count { it.approvedForEpisodes },
      activeChapterCount = active.size,
      redactedMemoryCount = snap.redactedMemoryIds.size,
      watchedEpisodeCount = snap.watchedAnniversaryEpisodeIds.size
    )
  }

  private fun evaluateEpisodeStatuses(
    snap: ScrapbookState,
    m: ScrapbookMetricsSnapshot
  ): List<AnniversaryEpisodeStatus> {
    val watched = snap.watchedAnniversaryEpisodeIds.mapTo(HashSet()) { it.lowercase() }
    val firstWeekUnlocked = m.companionDays >= 7 || m.activeFocusDays >= 3 || m.dailyStreakDays >= 3
    val streak30Unlocked = m.dailyStreakDays >= 30 || m.companionDays >= 30
    val focus100Unlocked = m.totalFocusMinutes >= 6000
    val finaleUnlocked = m.approvedChapterCount >= 1 || m.bondLevel >= 3 || m.companionDays >= 14

    return listOf(
      AnniversaryEpisodeStatus(
        EPISODE_FIRST_WEEK_ID, "First Week Together", "Cozy Study Desk", firstWeekUnlocked,
        EPISODE_FIRST_WEEK_ID in watched,
        if (firstWeekUnlocked) "Unlocked" else "${minOf(m.companionDays, 7)}/7d or ${minOf(m.activeFocusDays, 3)}/3 focus days"
      ),
      AnniversaryEpisodeStatus(
        EPISODE_30_DAY_STREAK_ID, "Thirty-Day Lantern Promise", "Night Balcony", streak30Unlocked,
        EPISODE_30_DAY_STREAK_ID in watched,
        if (streak30Unlocked) "Unlocked" else "${maxOf(m.dailyStreakDays, m.companionDays)}/30 days"
      ),
      AnniversaryEpisodeStatus(
        EPISODE_100_FOCUS_HOURS_ID, "Hundred-Hour Starlight Archive", "Modern Loft", focus100Unlocked,
        EPISODE_100_FOCUS_HOURS_ID in watched,
        if (focus100Unlocked) "Unlocked" else "${m.totalFocusMinutes / 60}/100 focus hrs"
      ),
      AnniversaryEpisodeStatus(
        EPISODE_SEASON_FINALE_ID, "Season Finale: Our Living Scrapbook", "Cafe Window", finaleUnlocked,
        EPISODE_SEASON_FINALE_ID in watched,
        if (finaleUnlocked) "Unlocked" else "Approve 1 scrapbook chapter or Bond Lv.3"
      )
    )
  }

  private fun resolveEarliestDayIso(stored: String): String {
    var best = ScrapbookState.normalizeIsoDateOrEmpty(stored)
    for (b in uiState.value.dailyFocusHistory) {
      best = chooseEarlierIso(best, b.dateIso)
    }
    return best.ifEmpty { todayDateProvider().toString() }
  }

  private fun chooseEarlierIso(a: String, b: String): String {
    val ca = ScrapbookState.normalizeIsoDateOrEmpty(a)
    val cb = ScrapbookState.normalizeIsoDateOrEmpty(b)
    if (ca.isEmpty()) return cb
    if (cb.isEmpty()) return ca
    return if (ca <= cb) ca else cb
  }

  private fun scrubRedactedText(text: String, redactedLower: Set<String>): String {
    if (text.isBlank() || redactedLower.isEmpty()) return text
    val needles = ArrayList<String>()
    val seen = HashSet<String>()
    for (mem in uiState.value.memoryBlocks) {
      if (mem.id.trim().lowercase() !in redactedLower || mem.content.isBlank()) continue
      for (n in LanSyncMergeEngine.buildRedactionNeedles(mem.content)) {
        if (seen.add(n.lowercase())) needles.add(n)
      }
    }
    needles.sortByDescending { it.length }
    return LanSyncMergeEngine.scrubTextWithNeedles(text, needles)
  }
}
