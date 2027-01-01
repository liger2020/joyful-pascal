package com.joyfulpascal.companion.ai

import com.joyfulpascal.companion.data.DailyFocusBucket
import com.joyfulpascal.companion.data.MemoryBlock
import com.joyfulpascal.companion.data.PhotoDiaryEntrySummary
import com.joyfulpascal.companion.data.ScrapbookChapter
import com.joyfulpascal.companion.data.ScrapbookState
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import java.time.LocalDate
import java.time.temporal.ChronoUnit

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

/**
 * Pure domain engine for Roadmap #19 (C8) Living Memory Scrapbook & Anniversary Story Episodes.
 * Zero coroutine/UI coupling (strictly acyclic `ai` package).
 */
object LivingScrapbookEngine {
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

  fun resolveSecondaryStage(episodeId: String?): String = when (normalizeEpisodeId(episodeId)) {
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

  fun filterUnredactedPinned(
    pinned: List<String>,
    blocks: List<MemoryBlock>,
    redactedIds: List<String>
  ): List<String> {
    if (redactedIds.isEmpty() || pinned.isEmpty()) return pinned
    val redactedLower = redactedIds.mapTo(HashSet()) { it.trim().lowercase() }
    val needles = collectRedactionNeedles(blocks, redactedLower)
    if (needles.isEmpty()) return pinned
    return pinned.filter { p -> needles.none { n -> p.contains(n, ignoreCase = true) } }
  }

  fun scrubRedactedText(
    text: String,
    blocks: List<MemoryBlock>,
    redactedLower: Set<String>
  ): String {
    if (text.isBlank() || redactedLower.isEmpty()) return text
    val needles = collectRedactionNeedles(blocks, redactedLower)
    needles.sortByDescending { it.length }
    return LanSyncMergeEngine.scrubTextWithNeedles(text, needles)
  }

  private fun collectRedactionNeedles(blocks: List<MemoryBlock>, redactedLower: Set<String>): ArrayList<String> {
    val needles = ArrayList<String>()
    val seen = HashSet<String>()
    for (mem in blocks) {
      if (mem.id.trim().lowercase() !in redactedLower || mem.content.isBlank()) continue
      for (n in LanSyncMergeEngine.buildRedactionNeedles(mem.content)) {
        if (seen.add(n.lowercase())) needles.add(n)
      }
    }
    return needles
  }

  fun chooseEarlierIso(a: String, b: String): String {
    val ca = ScrapbookState.normalizeIsoDateOrEmpty(a)
    val cb = ScrapbookState.normalizeIsoDateOrEmpty(b)
    if (ca.isEmpty()) return cb
    if (cb.isEmpty()) return ca
    return if (ca <= cb) ca else cb
  }

  fun resolveEarliestDayIso(stored: String, focusHistory: List<DailyFocusBucket>, today: LocalDate): String {
    var best = ScrapbookState.normalizeIsoDateOrEmpty(stored)
    for (b in focusHistory) {
      best = chooseEarlierIso(best, b.dateIso)
    }
    return best.ifEmpty { today.toString() }
  }

  fun computeMetrics(
    snap: ScrapbookState,
    focusBuckets: List<DailyFocusBucket>,
    bondLevel: Int,
    dailyStreakDays: Int,
    today: LocalDate
  ): ScrapbookMetricsSnapshot {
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
      .ifEmpty { today.toString() }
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
      bondLevel = bondLevel.coerceAtLeast(1),
      dailyStreakDays = dailyStreakDays.coerceAtLeast(0),
      approvedChapterCount = active.count { it.approvedForEpisodes },
      activeChapterCount = active.size,
      redactedMemoryCount = snap.redactedMemoryIds.size,
      watchedEpisodeCount = snap.watchedAnniversaryEpisodeIds.size
    )
  }

  fun evaluateEpisodeStatuses(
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

  fun curateChapterDraft(
    cur: ScrapbookState,
    metrics: ScrapbookMetricsSnapshot,
    allBlocks: List<MemoryBlock>,
    latestPhoto: PhotoDiaryEntrySummary?,
    targetEpisodeId: String?,
    autoApprove: Boolean,
    nowMs: Long,
    chapterId: String
  ): ScrapbookChapter {
    val redactedLower = cur.redactedMemoryIds.mapTo(HashSet()) { it.lowercase() }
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

    return ScrapbookChapter(
      chapterId = chapterId,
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
  }

  fun applyMemoryRedaction(
    cur: ScrapbookState,
    cleanId: String,
    redactedContent: String,
    nowMs: Long
  ): ScrapbookState {
    val needles = LanSyncMergeEngine.buildRedactionNeedles(redactedContent)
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

    return ScrapbookState.sanitize(
      cur.copy(
        chapters = updatedChapters,
        redactedMemoryIds = nextRedacted,
        updatedAtUtcMs = nowMs
      )
    )
  }

  fun buildPlayableAnniversaryEpisode(
    episodeId: String,
    cur: ScrapbookState,
    metrics: ScrapbookMetricsSnapshot,
    memoryBlocks: List<MemoryBlock>
  ): StoryEpisode {
    val id = normalizeEpisodeId(episodeId)
    val redactedLower = cur.redactedMemoryIds.mapTo(HashSet()) { it.lowercase() }
    val approved = cur.chapters.filter { !it.deleted && it.approvedForEpisodes }
    val featured = approved.firstOrNull { it.episodeId.equals(id, ignoreCase = true) } ?: approved.firstOrNull()

    val stageA = featured?.stagePreset ?: resolveStageForEpisode(id)
    val stageB = approved.getOrNull(1)?.stagePreset ?: resolveSecondaryStage(id)
    val photoId = featured?.sourcePhotoEntryId?.takeIf { it.isNotBlank() }

    val chapterQuote = featured?.summary?.takeIf { it.isNotBlank() }
      ?.let { scrubRedactedText(sanitizeUntrustedQuote(it, 220), memoryBlocks, redactedLower) }
      .orEmpty()
    val chapterTitle = featured?.title?.takeIf { it.isNotBlank() }
      ?.let { scrubRedactedText(sanitizeUntrustedQuote(it, 72), memoryBlocks, redactedLower) }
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
}
