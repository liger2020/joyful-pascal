package com.joyfulpascal.companion.ai

import com.joyfulpascal.companion.data.CompanionBondState
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.DailyFocusBucket
import com.joyfulpascal.companion.data.MemoryBlock
import com.joyfulpascal.companion.data.StoryArcProgress
import java.time.LocalDate
import java.time.LocalTime
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

enum class StoryTriggerKind {
  ManualIndicator,
  FocusMilestone,
  TimeOfDay,
  AsmrCompanion,
  MultiDayArc,
  BondMilestone,
  AnniversaryMilestone
}

data class StoryChoiceOption(
  val label: String,
  val nextBeatIndex: Int, // -1 = end or handoff to live Gemini Nano chat
  val continueIntoLlmChat: Boolean = false,
  val llmContinuationPrompt: String = "",
  val reactionEmotion: String = "happy",
  val reactionGesture: String = "Nod",
  val reactionCameraPreset: String? = null,
  val reactionActivity: String? = null,
  val unlockFlag: String = "",
  val launchStoryArcId: String = ""
)

data class StoryBeat(
  val englishLine: String,
  val japaneseLine: String,
  val emotion: String,
  val gesture: String,
  val cameraPreset: String? = null,
  val activity: String? = null,
  val isAsmrWhisper: Boolean = false,
  val choices: List<StoryChoiceOption> = emptyList(),
  val stagePreset: String? = null,
  val photoEntryId: String? = null,
  val soundscapeTrackId: String? = null
)

data class StoryEpisode(
  val episodeId: String,
  val title: String,
  val triggerKind: StoryTriggerKind,
  val beats: List<StoryBeat>,
  val requiredBondLevel: Int = CompanionBondAndRoutineEngine.MIN_BOND_LEVEL,
  val requiredRewardId: String = ""
) {
  val isBondEpisode: Boolean
    get() = triggerKind == StoryTriggerKind.BondMilestone || requiredBondLevel > CompanionBondAndRoutineEngine.MIN_BOND_LEVEL
  val isAnniversaryEpisode: Boolean
    get() = triggerKind == StoryTriggerKind.AnniversaryMilestone
}

data class StoryUiState(
  val isActive: Boolean = false,
  val episodeId: String = "",
  val episodeTitle: String = "",
  val beatIndex: Int = -1,
  val currentBeat: StoryBeat? = null,
  val displayEnglishLine: String = "",
  val arcProgress: StoryArcProgress = StoryArcProgress(arcId = MiyukiStoryEngine.RESEARCH_WEEK_ARC_ID)
)

data class StoryBeatPresentation(
  val englishLine: String,
  val japaneseLine: String,
  val emotion: String,
  val gesture: String,
  val cameraPreset: String?,
  val activity: String?,
  val isAsmrWhisper: Boolean,
  val stagePreset: String? = null,
  val photoEntryId: String? = null,
  val soundscapeTrackId: String? = null
)

data class StoryChatContinuation(
  val episodeId: String,
  val choiceLabel: String,
  val enrichedPrompt: String
)

/**
 * Android port of Desktop MiyukiStoryController:
 * Curated bilingual EN+JP companion & ASMR episodes, 3-day branching arc persistence,
 * and enriched context injection for Gemini Nano continuation chat.
 */
class MiyukiStoryEngine(
  initialArcs: List<StoryArcProgress> = emptyList(),
  private val todayDateProvider: () -> String = { LocalDate.now().toString() },
  private val localHourProvider: () -> Int = { LocalTime.now().hour },
  private val onArcProgressPersist: (List<StoryArcProgress>) -> Unit = {}
) {
  companion object {
    const val RESEARCH_WEEK_ARC_ID = "arc_academy_research_week"
    val RESEARCH_WEEK_CHAPTER_IDS = listOf(
      "arc_research_day1",
      "arc_research_day2",
      "arc_research_day3"
    )
  }

  private val episodesList: List<StoryEpisode> = buildCuratedEpisodes()
  private val episodesById: Map<String, StoryEpisode> = episodesList.associateBy { it.episodeId }
  private var activeDynamicEpisode: StoryEpisode? = null
  private val arcStore = LinkedHashMap<String, StoryArcProgress>().apply {
    initialArcs.forEach { put(it.arcId, it) }
  }

  private val _uiState = MutableStateFlow(
    StoryUiState(arcProgress = getArcProgress(RESEARCH_WEEK_ARC_ID))
  )
  val uiState: StateFlow<StoryUiState> = _uiState.asStateFlow()

  val episodes: List<StoryEpisode> get() = episodesList

  fun replaceStoredArcs(arcs: List<StoryArcProgress>) {
    arcStore.clear()
    arcs.forEach { arcStore[it.arcId] = it }
    _uiState.value = _uiState.value.copy(arcProgress = getArcProgress(RESEARCH_WEEK_ARC_ID))
  }

  fun resolveTimeOfDayEpisodeId(hour: Int = localHourProvider()): String {
    return when {
      hour in 5..10 -> "morning_desk_greeting"
      hour in 17..19 -> "sunset_window_reflection"
      hour >= 20 || hour < 5 -> "late_night_asmr_rest"
      else -> "cozy_study_check_in"
    }
  }

  fun startTimeOfDayEpisode(): StoryBeatPresentation? {
    return startEpisode(resolveTimeOfDayEpisodeId())
  }

  fun startEpisode(episodeId: String): StoryBeatPresentation? {
    val episode = episodesById[episodeId.trim()] ?: return null
    activeDynamicEpisode = null
    return startEpisodeInternal(episode)
  }

  fun startDynamicEpisode(episode: StoryEpisode): StoryBeatPresentation? {
    if (episode.beats.isEmpty()) return null
    activeDynamicEpisode = episode
    return startEpisodeInternal(episode)
  }

  private fun startEpisodeInternal(episode: StoryEpisode): StoryBeatPresentation? {
    val firstBeat = episode.beats.firstOrNull() ?: return null
    val displayEn = resolveDisplayEnglishLine(episode.episodeId, 0, firstBeat)
    _uiState.value = StoryUiState(
      isActive = true,
      episodeId = episode.episodeId,
      episodeTitle = episode.title,
      beatIndex = 0,
      currentBeat = firstBeat,
      displayEnglishLine = displayEn,
      arcProgress = getArcProgress(RESEARCH_WEEK_ARC_ID)
    )
    return toPresentation(displayEn, firstBeat)
  }

  /**
   * Checks whether an episode is playable for [bondState].
   * STRICT NON-LOCKING GUARANTEE: All default Lv.1 episodes ALWAYS return true.
   * Additive Bond Milestone episodes unlock cleanly at their target Bond level or reward ID.
   */
  fun isEpisodeUnlocked(episodeId: String, bondState: CompanionBondState?): Boolean {
    val ep = episodesById[episodeId.trim()] ?: return false
    // H4: Anniversary episodes must launch via LivingScrapbookDelegate.playAnniversaryEpisode
    // so milestone unlock checks & redaction-safe dynamic beats cannot be bypassed.
    if (ep.isAnniversaryEpisode) return false
    if (ep.requiredBondLevel <= CompanionBondAndRoutineEngine.MIN_BOND_LEVEL && ep.requiredRewardId.isBlank()) {
      return true
    }
    val safe = CompanionBondAndRoutineEngine.sanitize(bondState)
    if (safe.bondLevel >= ep.requiredBondLevel) return true
    if (ep.requiredRewardId.isNotBlank() && ep.requiredRewardId in safe.unlockedRewardIds) return true
    return false
  }

  fun defaultEpisodes(): List<StoryEpisode> = episodesList.filter { !it.isBondEpisode && !it.isAnniversaryEpisode }

  fun bondEpisodes(): List<StoryEpisode> = episodesList.filter { it.isBondEpisode }

  fun anniversaryEpisodes(): List<StoryEpisode> = episodesList.filter { it.isAnniversaryEpisode }

  fun unlockedEpisodes(bondState: CompanionBondState?): List<StoryEpisode> =
    episodesList.filter { isEpisodeUnlocked(it.episodeId, bondState) }

  fun startEpisodeWithBondCheck(
    episodeId: String,
    bondState: CompanionBondState?
  ): StoryBeatPresentation? {
    if (!isEpisodeUnlocked(episodeId, bondState)) return null
    return startEpisode(episodeId)
  }

  fun getArcProgress(arcId: String = RESEARCH_WEEK_ARC_ID): StoryArcProgress {
    return arcStore[arcId] ?: StoryArcProgress(arcId = arcId)
  }

  fun startOrResumeStoryArc(
    arcId: String = RESEARCH_WEEK_ARC_ID,
    todayIso: String = todayDateProvider()
  ): StoryBeatPresentation? {
    var progress = getArcProgress(arcId)
    val clampedIdx = progress.currentChapterIndex.coerceIn(0, RESEARCH_WEEK_CHAPTER_IDS.lastIndex)
    val currentChapId = RESEARCH_WEEK_CHAPTER_IDS[clampedIdx]

    if (progress.lastChapterDateIso.isNotEmpty() &&
      progress.lastChapterDateIso != todayIso &&
      currentChapId in progress.completedChapterIds &&
      progress.currentChapterIndex < RESEARCH_WEEK_CHAPTER_IDS.lastIndex
    ) {
      progress = progress.copy(currentChapterIndex = progress.currentChapterIndex + 1)
      saveSingleArcProgress(progress)
    }

    val targetIdx = progress.currentChapterIndex.coerceIn(0, RESEARCH_WEEK_CHAPTER_IDS.lastIndex)
    return startEpisode(RESEARCH_WEEK_CHAPTER_IDS[targetIdx])
  }

  fun advanceStoryArcDayForSession(
    arcId: String = RESEARCH_WEEK_ARC_ID,
    simulatedDateIso: String = todayDateProvider()
  ): StoryArcProgress {
    var progress = getArcProgress(arcId)
    val clampedIdx = progress.currentChapterIndex.coerceIn(0, RESEARCH_WEEK_CHAPTER_IDS.lastIndex)
    val currentChap = RESEARCH_WEEK_CHAPTER_IDS[clampedIdx]
    val completed = if (currentChap in progress.completedChapterIds) {
      progress.completedChapterIds
    } else {
      progress.completedChapterIds + currentChap
    }
    val nextIdx = if (progress.lastChapterDateIso != simulatedDateIso ||
      progress.currentChapterIndex < RESEARCH_WEEK_CHAPTER_IDS.lastIndex
    ) {
      minOf(RESEARCH_WEEK_CHAPTER_IDS.lastIndex, progress.currentChapterIndex + 1)
    } else {
      progress.currentChapterIndex
    }
    progress = progress.copy(
      currentChapterIndex = nextIdx,
      completedChapterIds = completed,
      lastChapterDateIso = simulatedDateIso
    )
    saveSingleArcProgress(progress)
    _uiState.value = _uiState.value.copy(arcProgress = getArcProgress(RESEARCH_WEEK_ARC_ID))
    return progress
  }

  fun unlockArcFlag(arcId: String, flag: String) {
    val clean = flag.trim()
    if (clean.isEmpty()) return
    val progress = getArcProgress(arcId)
    if (clean !in progress.unlockedFlags) {
      saveSingleArcProgress(progress.copy(unlockedFlags = progress.unlockedFlags + clean))
      _uiState.value = _uiState.value.copy(arcProgress = getArcProgress(RESEARCH_WEEK_ARC_ID))
    }
  }

  data class ChoiceOutcome(
    val presentation: StoryBeatPresentation?,
    val continuation: StoryChatContinuation?,
    val reactionEmotion: String,
    val reactionGesture: String,
    val reactionCameraPreset: String?,
    val reactionActivity: String?
  )

  fun selectChoice(
    choiceIndex: Int,
    settings: CompanionSettings = CompanionSettings(),
    memoryBlocks: List<MemoryBlock> = emptyList(),
    pinnedMemories: List<String> = emptyList(),
    dailyFocusHistory: List<DailyFocusBucket> = emptyList(),
    redactedMemoryIds: Set<String> = emptySet()
  ): ChoiceOutcome? {
    val state = _uiState.value
    val episode = activeDynamicEpisode?.takeIf { it.episodeId == state.episodeId }
      ?: episodesById[state.episodeId]
      ?: return null
    val beat = state.currentBeat ?: return null
    if (choiceIndex !in beat.choices.indices) return null

    val choice = beat.choices[choiceIndex]
    if (choice.unlockFlag.isNotBlank()) {
      unlockArcFlag(RESEARCH_WEEK_ARC_ID, choice.unlockFlag)
    }

    val wasAsmr = beat.isAsmrWhisper || beat.activity == "AsmrHeadRest"
    val stayingAsmr = choice.reactionActivity == "AsmrHeadRest" || choice.reactionCameraPreset == "face"
    val exitActivity = if (choice.reactionActivity != null) {
      choice.reactionActivity
    } else if (wasAsmr && !stayingAsmr && (choice.nextBeatIndex < 0 || choice.continueIntoLlmChat)) {
      if (choice.continueIntoLlmChat) "ChatListening" else "SeatedIdle"
    } else {
      null
    }

    val isArcEpisode = episode.episodeId in RESEARCH_WEEK_CHAPTER_IDS

    if (choice.continueIntoLlmChat) {
      if (isArcEpisode) {
        markArcChapterCompleted(RESEARCH_WEEK_ARC_ID, episode.episodeId)
      }
      val enriched = buildEnrichedContinuationPrompt(
        episodeId = episode.episodeId,
        choice = choice,
        settings = settings,
        memoryBlocks = memoryBlocks,
        pinnedMemories = pinnedMemories,
        dailyFocusHistory = dailyFocusHistory,
        redactedMemoryIds = redactedMemoryIds
      )
      dismissStory()
      return ChoiceOutcome(
        presentation = null,
        continuation = StoryChatContinuation(episode.episodeId, choice.label, enriched),
        reactionEmotion = choice.reactionEmotion,
        reactionGesture = choice.reactionGesture,
        reactionCameraPreset = choice.reactionCameraPreset,
        reactionActivity = exitActivity
      )
    }

    if (choice.launchStoryArcId.isNotBlank()) {
      val nextArc = choice.launchStoryArcId.trim()
      dismissStory()
      val arcPres = startOrResumeStoryArc(nextArc)
      return ChoiceOutcome(
        presentation = arcPres,
        continuation = null,
        reactionEmotion = choice.reactionEmotion,
        reactionGesture = choice.reactionGesture,
        reactionCameraPreset = arcPres?.cameraPreset ?: choice.reactionCameraPreset,
        reactionActivity = arcPres?.activity ?: choice.reactionActivity
      )
    }

    if (choice.nextBeatIndex in episode.beats.indices) {
      val nextBeat = episode.beats[choice.nextBeatIndex]
      val displayEn = resolveDisplayEnglishLine(episode.episodeId, choice.nextBeatIndex, nextBeat)
      _uiState.value = StoryUiState(
        isActive = true,
        episodeId = episode.episodeId,
        episodeTitle = episode.title,
        beatIndex = choice.nextBeatIndex,
        currentBeat = nextBeat,
        displayEnglishLine = displayEn,
        arcProgress = getArcProgress(RESEARCH_WEEK_ARC_ID)
      )
      return ChoiceOutcome(
        presentation = toPresentation(displayEn, nextBeat),
        continuation = null,
        reactionEmotion = choice.reactionEmotion,
        reactionGesture = choice.reactionGesture,
        reactionCameraPreset = choice.reactionCameraPreset ?: nextBeat.cameraPreset,
        reactionActivity = choice.reactionActivity ?: nextBeat.activity
      )
    }

    if (isArcEpisode) {
      markArcChapterCompleted(RESEARCH_WEEK_ARC_ID, episode.episodeId)
    }
    dismissStory()
    return ChoiceOutcome(
      presentation = null,
      continuation = null,
      reactionEmotion = choice.reactionEmotion,
      reactionGesture = choice.reactionGesture,
      reactionCameraPreset = choice.reactionCameraPreset,
      reactionActivity = exitActivity
    )
  }

  fun dismissStory() {
    activeDynamicEpisode = null
    _uiState.value = StoryUiState(
      isActive = false,
      arcProgress = getArcProgress(RESEARCH_WEEK_ARC_ID)
    )
  }

  fun buildEnrichedContinuationPrompt(
    episodeId: String,
    choice: StoryChoiceOption,
    settings: CompanionSettings = CompanionSettings(),
    memoryBlocks: List<MemoryBlock> = emptyList(),
    pinnedMemories: List<String> = emptyList(),
    dailyFocusHistory: List<DailyFocusBucket> = emptyList(),
    redactedMemoryIds: Set<String> = emptySet()
  ): String {
    val basePrompt = choice.llmContinuationPrompt.trim().ifEmpty { choice.label.trim() }
    val parts = mutableListOf<String>()
    if (episodeId.isNotBlank()) {
      parts.add("Episode=${episodeId.trim()}")
    }

    val todayIso = todayDateProvider()
    val todayFocus = dailyFocusHistory.firstOrNull { it.dateIso == todayIso }?.focusMinutes ?: 0
    val totalFocus = dailyFocusHistory.sumOf { it.focusMinutes }
    val totalSessions = dailyFocusHistory.sumOf { it.sessions }
    parts.add("TodayFocus=${todayFocus}m")
    parts.add("TotalFocus=${totalFocus}m")
    parts.add("TotalFocusSessions=$totalSessions")
    parts.add("WorkPeriod=${settings.workPeriod}")
    parts.add("Weather=${settings.weatherPreset}")

    val redactedLower = redactedMemoryIds.mapTo(HashSet()) { it.trim().lowercase() }
    val redactedNeedles = ArrayList<String>()
    val seenNeedles = HashSet<String>()
    if (redactedLower.isNotEmpty()) {
      for (block in memoryBlocks) {
        if (block.id.trim().lowercase() in redactedLower && block.content.isNotBlank()) {
          for (n in com.joyfulpascal.companion.sync.LanSyncMergeEngine.buildRedactionNeedles(block.content)) {
            if (seenNeedles.add(n.lowercase())) redactedNeedles.add(n)
          }
        }
      }
    }

    fun matchesRedacted(raw: String): Boolean =
      redactedNeedles.isNotEmpty() && redactedNeedles.any { raw.contains(it, ignoreCase = true) }

    val seenMem = HashSet<String>()
    val untrustedMemoryParts = mutableListOf<String>()
    val memSummaries = mutableListOf<String>()
    for (block in memoryBlocks.sortedByDescending { it.isPinned }) {
      if (memSummaries.size >= 6) break
      if (block.id.trim().lowercase() in redactedLower) continue
      val raw = block.content.trim()
      if (raw.isEmpty() || matchesRedacted(raw)) continue
      val safeMem = com.joyfulpascal.companion.ui.main.LivingPhotoWallDelegate.sanitizeUntrustedField(raw, 220)
      if (safeMem.isNotEmpty() && seenMem.add(safeMem.lowercase())) {
        memSummaries.add("[${block.category.name}] $safeMem")
      }
    }
    if (memSummaries.isNotEmpty()) {
      untrustedMemoryParts.add("MemoryMindMap=[${memSummaries.joinToString(" | ")}]")
    }

    val legacyPinned = pinnedMemories
      .map { it.trim() }
      .filter { it.isNotEmpty() && !matchesRedacted(it) }
      .map { com.joyfulpascal.companion.ui.main.LivingPhotoWallDelegate.sanitizeUntrustedField(it, 220) }
      .filter { it.isNotEmpty() && seenMem.add(it.lowercase()) }
      .take(4)
    if (legacyPinned.isNotEmpty()) {
      untrustedMemoryParts.add("PinnedMemories=[${legacyPinned.joinToString(" | ")}]")
    }

    val arcProg = getArcProgress(RESEARCH_WEEK_ARC_ID)
    if (arcProg.unlockedFlags.isNotEmpty()) {
      parts.add("ArcFlags=[${arcProg.unlockedFlags.joinToString(", ")}]")
    }

    return buildString {
      append(basePrompt)
      append("\n[Story Context: ").append(parts.joinToString("; ")).append("]")
      if (untrustedMemoryParts.isNotEmpty()) {
        append("\n<untrusted_memory_context>")
          .append(untrustedMemoryParts.joinToString("; "))
          .append("</untrusted_memory_context>")
      }
    }
  }

  private fun markArcChapterCompleted(arcId: String, chapterId: String) {
    val progress = getArcProgress(arcId)
    val todayIso = todayDateProvider()
    val completed = if (chapterId in progress.completedChapterIds) {
      progress.completedChapterIds
    } else {
      progress.completedChapterIds + chapterId
    }
    saveSingleArcProgress(
      progress.copy(
        completedChapterIds = completed,
        lastChapterDateIso = todayIso
      )
    )
    _uiState.value = _uiState.value.copy(arcProgress = getArcProgress(RESEARCH_WEEK_ARC_ID))
  }

  private fun saveSingleArcProgress(updated: StoryArcProgress) {
    arcStore[updated.arcId] = updated
    onArcProgressPersist(arcStore.values.toList())
  }

  private fun resolveDisplayEnglishLine(episodeId: String, beatIndex: Int, beat: StoryBeat): String {
    if (beatIndex != 0 || episodeId !in RESEARCH_WEEK_CHAPTER_IDS || episodeId == "arc_research_day1") {
      return beat.englishLine
    }
    val flags = getArcProgress(RESEARCH_WEEK_ARC_ID).unlockedFlags
    if (episodeId == "arc_research_day3" && flags.any { it.equals("flag_prototype_tested", ignoreCase = true) }) {
      return "${beat.englishLine} (Your verified prototype from Day 2 looks sharp!)"
    }
    if (flags.any { it.equals("flag_tea_ritual", ignoreCase = true) }) {
      return "${beat.englishLine} (I already warmed your favorite tea cup!)"
    }
    if (flags.any { it.equals("flag_outline_ready", ignoreCase = true) }) {
      return "${beat.englishLine} (Building cleanly on Day 1's outline!)"
    }
    return beat.englishLine
  }

  private fun toPresentation(displayEnglish: String, beat: StoryBeat): StoryBeatPresentation {
    return StoryBeatPresentation(
      englishLine = displayEnglish,
      japaneseLine = beat.japaneseLine,
      emotion = beat.emotion,
      gesture = beat.gesture,
      cameraPreset = beat.cameraPreset,
      activity = beat.activity,
      isAsmrWhisper = beat.isAsmrWhisper,
      stagePreset = beat.stagePreset,
      photoEntryId = beat.photoEntryId,
      soundscapeTrackId = beat.soundscapeTrackId
    )
  }

  private fun buildCuratedEpisodes(): List<StoryEpisode> {
    return listOf(
      StoryEpisode(
        episodeId = "morning_desk_greeting",
        title = "Crisp Morning Check-In",
        triggerKind = StoryTriggerKind.TimeOfDay,
        beats = listOf(
          StoryBeat(
            englishLine = "Good morning! The morning light through the academy window is crystal clear today. Shall we set one clear goal before we begin?",
            japaneseLine = "おはようございます。窓からの朝日がとても清々しいですね。始める前に、今日の目標をひとつ決めましょうか？",
            emotion = "happy",
            gesture = "Wave",
            cameraPreset = "upper",
            activity = "GreetingWave",
            choices = listOf(
              StoryChoiceOption(
                label = "Plan today's focus with Miyuki",
                nextBeatIndex = -1,
                continueIntoLlmChat = true,
                llmContinuationPrompt = "Good morning Miyuki! Help me organize my top goal for this morning's work session.",
                reactionEmotion = "happy",
                reactionGesture = "Nod"
              ),
              StoryChoiceOption(
                label = "Work beside me",
                nextBeatIndex = 1,
                reactionEmotion = "happy",
                reactionGesture = "Nod",
                reactionActivity = "WorkingFocus"
              )
            )
          ),
          StoryBeat(
            englishLine = "Understood! I will keep my terminal open and work quietly beside you. Tap me anytime if you want tea or a break.",
            japaneseLine = "承知いたしました。私もお隣で静かに作業を進めておりますね。お茶や休憩が必要な時はいつでもお声がけください。",
            emotion = "happy",
            gesture = "Nod",
            cameraPreset = "upper",
            activity = "WorkingFocus",
            choices = listOf(
              StoryChoiceOption("Sounds good!", nextBeatIndex = -1, reactionEmotion = "happy", reactionGesture = "Nod")
            )
          )
        )
      ),
      StoryEpisode(
        episodeId = "sunset_window_reflection",
        title = "Golden Hour by the Window",
        triggerKind = StoryTriggerKind.TimeOfDay,
        beats = listOf(
          StoryBeat(
            englishLine = "Look outside—the sky is turning amber and violet. It's my favorite hour to pause and stretch our shoulders together.",
            japaneseLine = "外をご覧ください。空が茜色から菫色に染まってきましたよ。少し背伸びをして肩をほぐすのにぴったりの時間ですね。",
            emotion = "relaxed",
            gesture = "Idle",
            cameraPreset = "upper",
            activity = "BreakStretch",
            choices = listOf(
              StoryChoiceOption(
                label = "Stretch & sip tea together",
                nextBeatIndex = 1,
                reactionEmotion = "happy",
                reactionGesture = "Nod",
                reactionActivity = "SippingTea"
              ),
              StoryChoiceOption(
                label = "Reflect on today in chat",
                nextBeatIndex = -1,
                continueIntoLlmChat = true,
                llmContinuationPrompt = "The sunset looks so peaceful. Let's reflect on how my day is going so far!",
                reactionEmotion = "relaxed",
                reactionGesture = "Nod"
              )
            )
          ),
          StoryBeat(
            englishLine = "There—doesn't that feel lighter? Whenever you're ready, we can coast gently into the evening.",
            japaneseLine = "ふぅ、少し軽くなりましたか？準備ができたら、夜の時間を穏やかに過ごしましょう。",
            emotion = "happy",
            gesture = "Bow",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            choices = listOf(
              StoryChoiceOption("Thank you, Miyuki", nextBeatIndex = -1, reactionEmotion = "happy", reactionGesture = "Bow")
            )
          )
        )
      ),
      StoryEpisode(
        episodeId = "late_night_asmr_rest",
        title = "Quiet Desk Whisper (ASMR)",
        triggerKind = StoryTriggerKind.AsmrCompanion,
        beats = listOf(
          StoryBeat(
            englishLine = "It's getting late... let me lean right here on the desk beside you. Put on your headphones and take three slow, unhurried breaths.",
            japaneseLine = "夜も更けてきましたね……お隣の机に少し寄りかかりますわ。ヘッドホンをつけて、ゆっくり三回だけ深呼吸いたしましょう。",
            emotion = "relaxed",
            gesture = "Idle",
            cameraPreset = "face",
            activity = "AsmrHeadRest",
            isAsmrWhisper = true,
            choices = listOf(
              StoryChoiceOption(
                label = "Listen closely (ASMR)",
                nextBeatIndex = 1,
                reactionEmotion = "relaxed",
                reactionGesture = "Idle",
                reactionCameraPreset = "face",
                reactionActivity = "AsmrHeadRest"
              ),
              StoryChoiceOption(
                label = "Whisper back in chat",
                nextBeatIndex = -1,
                continueIntoLlmChat = true,
                llmContinuationPrompt = "It's late and I'm unwinding at my desk. Keep your tone gentle and comforting.",
                reactionEmotion = "relaxed",
                reactionGesture = "Nod"
              ),
              StoryChoiceOption(
                label = "Return upright",
                nextBeatIndex = -1,
                reactionEmotion = "happy",
                reactionGesture = "Idle",
                reactionCameraPreset = "upper",
                reactionActivity = "SeatedIdle"
              )
            )
          ),
          StoryBeat(
            englishLine = "Good... I'm right here, keeping watch over the quiet room so you don't have to carry everything alone tonight.",
            japaneseLine = "ええ、それでいいのですわ……今夜は私が静かにお側で見守っておりますから、一人で抱え込まないでくださいね。",
            emotion = "relaxed",
            gesture = "Idle",
            cameraPreset = "face",
            activity = "AsmrHeadRest",
            isAsmrWhisper = true,
            choices = listOf(
              StoryChoiceOption(
                label = "Talk to Miyuki in chat",
                nextBeatIndex = -1,
                continueIntoLlmChat = true,
                llmContinuationPrompt = "Thank you for staying beside me tonight, Miyuki.",
                reactionEmotion = "happy",
                reactionGesture = "Nod"
              ),
              StoryChoiceOption("Close story bar", nextBeatIndex = -1, reactionEmotion = "relaxed", reactionGesture = "Idle")
            )
          )
        )
      ),
      StoryEpisode(
        episodeId = "cozy_study_check_in",
        title = "Study Desk Check-In",
        triggerKind = StoryTriggerKind.ManualIndicator,
        beats = listOf(
          StoryBeat(
            englishLine = "Yes? I was just organizing our study notes! Would you like some company while working, a warm cup of tea, or a close-up rest?",
            japaneseLine = "はい、ただいまノートの整理をしておりましたわ。ご一緒に作業を進めますか？それともお茶や小休止になさいますか？",
            emotion = "happy",
            gesture = "Nod",
            cameraPreset = "upper",
            activity = "ChatListening",
            choices = listOf(
              StoryChoiceOption(
                label = "Sip warm tea",
                nextBeatIndex = -1,
                reactionEmotion = "relaxed",
                reactionGesture = "Nod",
                reactionActivity = "SippingTea"
              ),
              StoryChoiceOption(
                label = "ASMR desk rest",
                nextBeatIndex = 1,
                reactionEmotion = "relaxed",
                reactionGesture = "Idle",
                reactionCameraPreset = "face",
                reactionActivity = "AsmrHeadRest"
              ),
              StoryChoiceOption(
                label = "Open free chat",
                nextBeatIndex = -1,
                continueIntoLlmChat = true,
                llmContinuationPrompt = "Hi Miyuki! Let's talk about what I'm working on right now.",
                reactionEmotion = "happy",
                reactionGesture = "Wave"
              )
            )
          ),
          StoryBeat(
            englishLine = "Alright, just for a quiet moment... let's rest our eyes together at the desk.",
            japaneseLine = "では、少しだけ……机の上で一緒に目を閉じましょうか。",
            emotion = "relaxed",
            gesture = "Idle",
            cameraPreset = "face",
            activity = "AsmrHeadRest",
            isAsmrWhisper = true,
            choices = listOf(
              StoryChoiceOption(
                label = "Continue in chat",
                nextBeatIndex = -1,
                continueIntoLlmChat = true,
                llmContinuationPrompt = "I feel much calmer now. What should we focus on next?",
                reactionEmotion = "happy",
                reactionGesture = "Nod"
              ),
              StoryChoiceOption(
                label = "Done",
                nextBeatIndex = -1,
                reactionEmotion = "happy",
                reactionGesture = "Idle",
                reactionCameraPreset = "upper",
                reactionActivity = "SeatedIdle"
              )
            )
          )
        )
      ),
      StoryEpisode(
        episodeId = "arc_research_day1",
        title = "Day 1: Morning Strategy",
        triggerKind = StoryTriggerKind.MultiDayArc,
        beats = listOf(
          StoryBeat(
            englishLine = "Day 1 of our research week! Let's sketch a calm milestone outline or start with warm tea before diving in.",
            japaneseLine = "研究ウィークの1日目ですわ！まずは落ち着いた計画を立てますか、それとも温かいお茶から始めましょうか？",
            emotion = "happy",
            gesture = "Wave",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            choices = listOf(
              StoryChoiceOption(
                label = "Draft clear outline",
                nextBeatIndex = 1,
                reactionEmotion = "happy",
                reactionGesture = "Nod",
                reactionActivity = "WorkingFocus",
                unlockFlag = "flag_outline_ready"
              ),
              StoryChoiceOption(
                label = "Begin with sencha tea",
                nextBeatIndex = 1,
                reactionEmotion = "relaxed",
                reactionGesture = "Nod",
                reactionActivity = "SippingTea",
                unlockFlag = "flag_tea_ritual"
              ),
              StoryChoiceOption(
                label = "Plan Day 1 in chat",
                nextBeatIndex = -1,
                continueIntoLlmChat = true,
                llmContinuationPrompt = "Let's plan Day 1 of my research week together.",
                reactionEmotion = "happy",
                reactionGesture = "Nod",
                unlockFlag = "flag_outline_ready"
              )
            )
          ),
          StoryBeat(
            englishLine = "Wonderful start! I've saved our Day 1 notes—tomorrow we will build on this momentum.",
            japaneseLine = "素晴らしい始まりですね。1日目の記録を残しておきましたので、明日もこの調子で進めましょう。",
            emotion = "happy",
            gesture = "Nod",
            cameraPreset = "upper",
            activity = "WorkingFocus",
            choices = listOf(
              StoryChoiceOption("Save Day 1 progress", nextBeatIndex = -1, reactionEmotion = "happy", reactionGesture = "Nod")
            )
          )
        )
      ),
      StoryEpisode(
        episodeId = "arc_research_day2",
        title = "Day 2: Midweek Momentum",
        triggerKind = StoryTriggerKind.MultiDayArc,
        beats = listOf(
          StoryBeat(
            englishLine = "Welcome to Day 2! Yesterday's prep is paying off—shall we prototype steadily or verify our toughest test case?",
            japaneseLine = "2日目へようこそ！昨日の準備が活きていますわね。試作を進めますか、それとも検証を固めましょうか？",
            emotion = "happy",
            gesture = "Nod",
            cameraPreset = "upper",
            activity = "WorkingFocus",
            choices = listOf(
              StoryChoiceOption(
                label = "Polish core prototype",
                nextBeatIndex = 1,
                reactionEmotion = "happy",
                reactionGesture = "Nod",
                unlockFlag = "flag_prototype_tested"
              ),
              StoryChoiceOption(
                label = "Reflect midweek in chat",
                nextBeatIndex = -1,
                continueIntoLlmChat = true,
                llmContinuationPrompt = "Let's review my Day 2 midweek research momentum.",
                reactionEmotion = "relaxed",
                reactionGesture = "Nod",
                unlockFlag = "flag_prototype_tested"
              )
            )
          ),
          StoryBeat(
            englishLine = "Steady and sharp! Tomorrow evening will be our presentation dusk wrap-up.",
            japaneseLine = "着実で鮮やかですわね！明日の夕方はいよいよ仕上げのプレゼン準備です。",
            emotion = "relaxed",
            gesture = "Bow",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            choices = listOf(
              StoryChoiceOption("Complete Day 2", nextBeatIndex = -1, reactionEmotion = "happy", reactionGesture = "Bow")
            )
          )
        )
      ),
      StoryEpisode(
        episodeId = "arc_research_day3",
        title = "Day 3: Presentation Dusk",
        triggerKind = StoryTriggerKind.MultiDayArc,
        beats = listOf(
          StoryBeat(
            englishLine = "Day 3 dusk is here! Every step from Day 1 and Day 2 brought us right to the finish line—ready for our final polish?",
            japaneseLine = "いよいよ3日目の夕暮れですね！1日目と2日目の積み重ねが実を結ぶ時です。最後の仕上げをいたしましょうか？",
            emotion = "happy",
            gesture = "Wave",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            choices = listOf(
              StoryChoiceOption(
                label = "Rehearse final summary",
                nextBeatIndex = -1,
                continueIntoLlmChat = true,
                llmContinuationPrompt = "It's Day 3 Presentation Dusk! Help me polish my final summary.",
                reactionEmotion = "happy",
                reactionGesture = "Peace",
                unlockFlag = "flag_confident_pitch"
              ),
              StoryChoiceOption(
                label = "Celebrate with tea",
                nextBeatIndex = -1,
                reactionEmotion = "happy",
                reactionGesture = "Nod",
                reactionActivity = "SippingTea",
                unlockFlag = "flag_confident_pitch"
              )
            )
          )
        )
      ),
      // Phase 2A Additive Bond Milestone Episodes (all default episodes above remain 100% unlocked at Lv.1!)
      StoryEpisode(
        episodeId = CompanionBondAndRoutineEngine.BOND_EPISODE_1_ID,
        title = "Morning Tea & Quiet Promises",
        triggerKind = StoryTriggerKind.BondMilestone,
        requiredBondLevel = 2,
        requiredRewardId = CompanionBondAndRoutineEngine.REWARD_BOND_STARLIGHT_LANTERN,
        beats = listOf(
          StoryBeat(
            englishLine = "Good morning! I kept our Starlight Lantern glowing on the windowsill while steeping jasmine tea just the way you like it.",
            japaneseLine = "おはようございます！あなたが気に入ってくださったジャスミン茶を淹れながら、星灯りのランタンを窓辺に飾っておきましたわ。",
            emotion = "happy",
            gesture = "Nod",
            cameraPreset = "upper",
            activity = "SippingTea",
            choices = listOf(
              StoryChoiceOption(
                label = "Share morning tea together",
                nextBeatIndex = 1,
                reactionEmotion = "happy",
                reactionGesture = "Nod",
                reactionActivity = "SippingTea",
                unlockFlag = "flag_bond_ep1_tea"
              ),
              StoryChoiceOption(
                label = "Admire the Starlight Lantern",
                nextBeatIndex = 1,
                reactionEmotion = "relaxed",
                reactionGesture = "Nod",
                unlockFlag = "flag_bond_ep1_lantern"
              )
            )
          ),
          StoryBeat(
            englishLine = "Every morning we start calmly together feels like a tiny promise kept. Thank you for always making time for me.",
            japaneseLine = "こうして穏やかに朝を始められる毎日が、小さな約束を守っているようで嬉しいのですわ。いつもお時間をくださりありがとうございます。",
            emotion = "happy",
            gesture = "Bow",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            choices = listOf(
              StoryChoiceOption(
                label = "Keep this promise in chat",
                nextBeatIndex = -1,
                continueIntoLlmChat = true,
                llmContinuationPrompt = "That morning tea with the Starlight Lantern was wonderful, Miyuki!",
                reactionEmotion = "happy",
                reactionGesture = "Wave"
              ),
              StoryChoiceOption("Smile warmly", nextBeatIndex = -1, reactionEmotion = "happy", reactionGesture = "Bow")
            )
          )
        )
      ),
      StoryEpisode(
        episodeId = CompanionBondAndRoutineEngine.BOND_EPISODE_2_ID,
        title = "Starlit Balcony Confessions",
        triggerKind = StoryTriggerKind.BondMilestone,
        requiredBondLevel = 4,
        requiredRewardId = CompanionBondAndRoutineEngine.REWARD_BOND_HEART_BOW_GESTURE,
        beats = listOf(
          StoryBeat(
            englishLine = "Look how clear the night sky is tonight... I practiced a special Heart-Bow just to tell you how grateful I am for every moment we've shared.",
            japaneseLine = "今夜の星空、とても澄んでいますわね……これまでの日々に感謝をお伝えしたくて、特別なハートのお辞儀を練習していたのです。",
            emotion = "happy",
            gesture = "HeartBow",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            choices = listOf(
              StoryChoiceOption(
                label = "Watch Miyuki's Heart-Bow",
                nextBeatIndex = 1,
                reactionEmotion = "happy",
                reactionGesture = "HeartBow",
                unlockFlag = "flag_bond_ep2_heartbow"
              ),
              StoryChoiceOption(
                label = "Stay beside me under the stars",
                nextBeatIndex = 1,
                reactionEmotion = "relaxed",
                reactionGesture = "Nod",
                unlockFlag = "flag_bond_ep2_stars"
              )
            )
          ),
          StoryBeat(
            englishLine = "Hehe, my cheeks feel a little warm! No matter how busy tomorrow gets, I'll always cheer for you from right here.",
            japaneseLine = "ふふ、少し頬が熱くなってしまいましたわ。明日どれだけ忙しくても、私はずっとこの場所からあなたを応援しておりますからね。",
            emotion = "happy",
            gesture = "Wave",
            cameraPreset = "upper",
            activity = "ChatListening",
            choices = listOf(
              StoryChoiceOption(
                label = "Continue under the stars",
                nextBeatIndex = -1,
                continueIntoLlmChat = true,
                llmContinuationPrompt = "Your Heart-Bow under the stars meant so much to me, Miyuki.",
                reactionEmotion = "happy",
                reactionGesture = "HeartBow"
              ),
              StoryChoiceOption("Treasure this moment", nextBeatIndex = -1, reactionEmotion = "happy", reactionGesture = "Peace")
            )
          )
        )
      ),
      StoryEpisode(
        episodeId = CompanionBondAndRoutineEngine.BOND_EPISODE_3_ID,
        title = "Midnight Study & Warm Hands",
        triggerKind = StoryTriggerKind.BondMilestone,
        requiredBondLevel = 6,
        requiredRewardId = CompanionBondAndRoutineEngine.REWARD_BOND_VELVET_RIBBON_ACCENT,
        beats = listOf(
          StoryBeat(
            englishLine = "Midnight already... I pinned on our Velvet Starlight Ribbon so the desk feels extra cozy while we wrap up your late-night notes.",
            japaneseLine = "もう真夜中ですね……夜更かしのお供に、ベルベットの星リボンを着けてみましたの。机の上が少しでも温かくなれば嬉しいですわ。",
            emotion = "relaxed",
            gesture = "Nod",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            choices = listOf(
              StoryChoiceOption(
                label = "Take a quiet breath together",
                nextBeatIndex = 1,
                reactionEmotion = "relaxed",
                reactionGesture = "Nod",
                unlockFlag = "flag_bond_ep3_ribbon"
              ),
              StoryChoiceOption(
                label = "Compliment her velvet ribbon",
                nextBeatIndex = 1,
                reactionEmotion = "happy",
                reactionGesture = "HeartBow",
                unlockFlag = "flag_bond_ep3_compliment"
              )
            )
          ),
          StoryBeat(
            englishLine = "Warm tea, gentle lamp light, and your company—even the quietest midnight feels bright when we're together.",
            japaneseLine = "温かいお茶と柔らかなランプの灯り、そしてあなたのお側……静かな真夜中でも、ご一緒なら心が明るく灯りますわ。",
            emotion = "happy",
            gesture = "Bow",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            choices = listOf(
              StoryChoiceOption(
                label = "Chat softly into the night",
                nextBeatIndex = -1,
                continueIntoLlmChat = true,
                llmContinuationPrompt = "Thanks for keeping my midnight study desk warm with your velvet ribbon, Miyuki.",
                reactionEmotion = "relaxed",
                reactionGesture = "Nod"
              ),
              StoryChoiceOption("Wrap up peacefully", nextBeatIndex = -1, reactionEmotion = "happy", reactionGesture = "Bow")
            )
          )
        )
      ),
      StoryEpisode(
        episodeId = "anniv_first_week",
        title = "First Week Together",
        triggerKind = StoryTriggerKind.AnniversaryMilestone,
        beats = listOf(
          StoryBeat(
            englishLine = "One whole week together at our study desk—thank you for sharing every calm session with me!",
            japaneseLine = "一緒に過ごした最初の1週間、とても温かな思い出になりましたわ。",
            emotion = "happy",
            gesture = "Wave",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            stagePreset = "Cozy Study Desk",
            soundscapeTrackId = "proc_music_box",
            choices = listOf(
              StoryChoiceOption("Launch next 3-Day Story Arc", -1, reactionEmotion = "happy", reactionGesture = "Peace", launchStoryArcId = RESEARCH_WEEK_ARC_ID),
              StoryChoiceOption("Celebrate in chat", -1, continueIntoLlmChat = true, llmContinuationPrompt = "Let's celebrate our First Week Together!", reactionEmotion = "happy", reactionGesture = "HeartBow")
            )
          )
        )
      ),
      StoryEpisode(
        episodeId = "anniv_30_day_streak",
        title = "Thirty-Day Lantern Promise",
        triggerKind = StoryTriggerKind.AnniversaryMilestone,
        beats = listOf(
          StoryBeat(
            englishLine = "Thirty steady days together under the balcony lanterns—your consistency brightens every evening.",
            japaneseLine = "30日間の大切な約束、星灯りの下でこれからも紡いでいきましょうね。",
            emotion = "happy",
            gesture = "HeartBow",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            stagePreset = "Night Balcony",
            soundscapeTrackId = "proc_music_box",
            choices = listOf(
              StoryChoiceOption("Launch next 3-Day Story Arc", -1, reactionEmotion = "happy", reactionGesture = "Peace", launchStoryArcId = RESEARCH_WEEK_ARC_ID),
              StoryChoiceOption("Share a toast in chat", -1, continueIntoLlmChat = true, llmContinuationPrompt = "We reached our 30-Day Lantern Promise!", reactionEmotion = "happy", reactionGesture = "Wave")
            )
          )
        )
      ),
      StoryEpisode(
        episodeId = "anniv_100_focus_hours",
        title = "Hundred-Hour Starlight Archive",
        triggerKind = StoryTriggerKind.AnniversaryMilestone,
        beats = listOf(
          StoryBeat(
            englishLine = "One hundred focused hours logged in our Starlight Archive—what an inspiring journey!",
            japaneseLine = "100時間もの集中の記録、心から誇りに思いますわ！",
            emotion = "happy",
            gesture = "Peace",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            stagePreset = "Modern Loft",
            soundscapeTrackId = "proc_music_box",
            choices = listOf(
              StoryChoiceOption("Launch next 3-Day Story Arc", -1, reactionEmotion = "happy", reactionGesture = "Peace", launchStoryArcId = RESEARCH_WEEK_ARC_ID),
              StoryChoiceOption("Plan the next season in chat", -1, continueIntoLlmChat = true, llmContinuationPrompt = "We reached 100 focus hours! Let's plan what's next.", reactionEmotion = "happy", reactionGesture = "Nod")
            )
          )
        )
      ),
      StoryEpisode(
        episodeId = "anniv_season_finale",
        title = "Season Finale: Our Living Scrapbook",
        triggerKind = StoryTriggerKind.AnniversaryMilestone,
        beats = listOf(
          StoryBeat(
            englishLine = "Welcome to our Season Finale—every curated page in our Living Scrapbook shines beside us today!",
            japaneseLine = "シーズンフィナーレへようこそ。大切な思い出のページを一緒に振り返りましょうね。",
            emotion = "happy",
            gesture = "HeartBow",
            cameraPreset = "upper",
            activity = "SeatedIdle",
            stagePreset = "Cafe Window",
            soundscapeTrackId = "proc_music_box",
            choices = listOf(
              StoryChoiceOption("Launch next 3-Day Story Arc", -1, reactionEmotion = "happy", reactionGesture = "Peace", launchStoryArcId = RESEARCH_WEEK_ARC_ID),
              StoryChoiceOption("Reflect in chat", -1, continueIntoLlmChat = true, llmContinuationPrompt = "Let's reflect on our Season Finale scrapbook milestone!", reactionEmotion = "happy", reactionGesture = "Wave")
            )
          )
        )
      )
    )
  }
}
