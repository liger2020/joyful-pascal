package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.FsrsRating
import com.joyfulpascal.companion.ai.GeminiNanoEngine
import com.joyfulpascal.companion.ai.LocalRagStudyEngine
import com.joyfulpascal.companion.ai.SocraticDebateEngine
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.FsrsCardState
import com.joyfulpascal.companion.data.RagKnowledgeStore
import com.joyfulpascal.companion.data.RagKnowledgeStoreManager
import com.joyfulpascal.companion.data.RagQuizCard
import com.joyfulpascal.companion.data.RagSearchHit
import com.joyfulpascal.companion.data.SocraticDebateState
import com.joyfulpascal.companion.data.SocraticDebateTakeaway
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager
import java.util.Locale
import java.util.UUID
import java.util.concurrent.atomic.AtomicLong
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull

typealias SocraticPartnerSpec = com.joyfulpascal.companion.ai.SocraticPartnerSpec
typealias SocraticBuiltInTopicSpec = com.joyfulpascal.companion.ai.SocraticBuiltInTopicSpec
typealias SocraticDebateTurn = com.joyfulpascal.companion.ai.SocraticDebateTurn

data class SocraticDebateUiState(
  val persisted: SocraticDebateState = SocraticDebateState.createDefault(),
  val isActive: Boolean = false,
  val isPausedByHigherPriority: Boolean = false,
  val isGenerating: Boolean = false,
  val sessionId: String = "",
  val topic: String = "",
  val topicSlug: String = "",
  val sourceDocId: String = "",
  val primaryChunkId: String = "",
  val roundIndex: Int = 0,
  val maxRounds: Int = SocraticDebateDelegate.MAX_ROUNDS_PER_DEBATE,
  val partner: SocraticPartnerSpec = SocraticDebateDelegate.PARTNER_ARCHETYPES[0],
  val proBullets: List<String> = emptyList(),
  val conBullets: List<String> = emptyList(),
  val citations: List<String> = emptyList(),
  val transcript: List<SocraticDebateTurn> = emptyList(),
  val activeCitation: String = "",
  val synthesisText: String = "",
  val winnerVote: String = "None", // "None", "Pro", "Con", "Draw"
  val hasCountedCompletion: Boolean = false,
  val hasExportedFsrs: Boolean = false,
  val exportedFsrsCardKey: String = "",
  val hasSavedTakeaway: Boolean = false,
  val statusNote: String = "",
  val highlightSide: String = "none",
  internal val evidenceHits: List<RagSearchHit> = emptyList(),
  internal val builtInTopic: SocraticBuiltInTopicSpec? = null
)

/**
 * Roadmap #5 (C1): Android modular delegate for Socratic Chalkboard Debate Team.
 * Pure domain logic (sanitization, prompts, grounded offline turns, Holo-Chalk JSON serializer,
 * partner resolution, citations, and synthesis) lives in [SocraticDebateEngine].
 */
class SocraticDebateDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val ragStudyEngine: LocalRagStudyEngine,
  private val geminiNanoEngine: GeminiNanoEngine,
  private val viewportController: VrmViewportController,
  private val voiceManager: VoiceAndLipSyncManager,
  private val uiState: StateFlow<CompanionUiState>,
  private val isBlockedByHigherPriority: () -> Boolean,
  private val onApplyCompanionReaction: (emotion: String, gesture: String, durationSec: Float, banner: String?) -> Unit,
  private val onRecordBondInteraction: (kind: String, xpOverride: Int?) -> Unit,
  private val onRagStoreUpdated: (RagKnowledgeStore) -> Unit,
  private val onStatusBanner: (String) -> Unit,
  private val onBeforeSpeak: () -> Unit = {},
  private val onYieldSiblingActivities: () -> Unit = {},
  private val nowMsProvider: () -> Long = { System.currentTimeMillis() },
  private val studyReplyProvider: suspend (String, String, List<String>) -> String? = { sys, prompt, chunks ->
    geminiNanoEngine.generateStudyReplyOrNull(
      systemInstruction = sys,
      userPrompt = prompt,
      ragContextChunks = chunks,
      temperature = 0.45f,
      maxOutputTokens = 140
    )
  }
) {

  companion object {
    const val MAX_ROUNDS_PER_DEBATE = SocraticDebateEngine.MAX_ROUNDS_PER_DEBATE
    const val DEBATE_COMPLETION_BOND_XP = SocraticDebateEngine.DEBATE_COMPLETION_BOND_XP
    private const val NANO_TURN_TIMEOUT_MS = 4_500L

    val PARTNER_ARCHETYPES: List<SocraticPartnerSpec> = SocraticDebateEngine.PARTNER_ARCHETYPES
    val BUILT_IN_TOPICS: List<SocraticBuiltInTopicSpec> = SocraticDebateEngine.BUILT_IN_TOPICS

    fun sanitizeUntrustedDebateText(raw: String?, maxChars: Int = 360): String =
      SocraticDebateEngine.sanitizeUntrustedDebateText(raw, maxChars)

    fun sanitizeCitation(raw: String?): String =
      SocraticDebateEngine.sanitizeCitation(raw)

    fun wrapUntrustedDebateTurn(speaker: String, rawTurnText: String): String =
      SocraticDebateEngine.wrapUntrustedDebateTurn(speaker, rawTurnText)

    fun buildSafeSlug(raw: String?): String =
      SocraticDebateEngine.buildSafeSlug(raw)

    fun buildHoloChalkBoardJson(snapshot: SocraticDebateUiState): String =
      SocraticDebateEngine.buildHoloChalkBoardJson(
        topic = snapshot.topic,
        partner = snapshot.partner,
        proBullets = snapshot.proBullets,
        conBullets = snapshot.conBullets,
        activeCitation = snapshot.activeCitation,
        synthesisText = snapshot.synthesisText,
        highlightSide = snapshot.highlightSide,
        winnerVote = snapshot.winnerVote,
        isGenerating = snapshot.isGenerating,
        roundIndex = snapshot.roundIndex,
        maxRounds = snapshot.maxRounds
      )
  }

  private val _state = MutableStateFlow(SocraticDebateUiState())
  val state: StateFlow<SocraticDebateUiState> = _state.asStateFlow()

  private val stateMutex = Mutex()
  private val turnMutex = Mutex()
  private val fsrsExportMutex = Mutex()
  private val jobLock = Any()

  private val sessionGeneration = AtomicLong(0L)
  private val turnGeneration = AtomicLong(0L)
  private var activeTurnJob: Job? = null
  private var activeActionJob: Job? = null
  @Volatile private var hasHydrated: Boolean = false

  private fun replaceTurnJob(newJob: Job) {
    val prev = synchronized(jobLock) {
      val old = activeTurnJob
      activeTurnJob = newJob
      old
    }
    prev?.cancel()
  }

  private fun replaceActionJob(newJob: Job) {
    val prev = synchronized(jobLock) {
      val old = activeActionJob
      activeActionJob = newJob
      old
    }
    prev?.cancel()
  }

  private fun cancelTrackedJobs(): Boolean {
    val (tJob, aJob) = synchronized(jobLock) {
      val t = activeTurnJob
      val a = activeActionJob
      activeTurnJob = null
      activeActionJob = null
      t to a
    }
    val hadRunning = (tJob?.isActive == true) || (aJob?.isActive == true)
    tJob?.cancel()
    aJob?.cancel()
    return hadRunning
  }

  private fun monotonicUpdatedMs(currentUpdatedMs: Long): Long =
    maxOf(nowMsProvider(), currentUpdatedMs + 1L)

  private suspend fun ensureHydratedLocked(): SocraticDebateState {
    if (hasHydrated) return _state.value.persisted
    val loaded = withContext(ioDispatcher) { repository.loadSocraticDebateState() }
    hasHydrated = true
    val partner = resolvePartnerSpec(loaded.activePartnerPresetId, loaded.activePartnerCharacterId)
    _state.update { it.copy(persisted = loaded, partner = partner) }
    return loaded
  }

  fun cancelJobs() {
    sessionGeneration.incrementAndGet()
    turnGeneration.incrementAndGet()
    cancelTrackedJobs()
  }

  suspend fun hydrateFromDisk() {
    val persisted = stateMutex.withLock { ensureHydratedLocked() }
    val snap = _state.value
    if (snap.isActive && !snap.isPausedByHigherPriority && persisted.boardVisibleOnDesk && !isCurrentlyBlocked()) {
      pushBoardToViewport(snap)
    }
  }

  fun reapplyVisualsToViewport() {
    val snap = _state.value
    if (snap.isActive && !snap.isPausedByHigherPriority && snap.persisted.boardVisibleOnDesk && !isCurrentlyBlocked()) {
      pushBoardToViewport(snap)
    } else if (hasHydrated || !snap.isActive) {
      viewportController.clearHoloChalkBoard()
    }
  }

  suspend fun applySyncedState(@Suppress("UNUSED_PARAMETER") synced: SocraticDebateState?) {
    val persisted = stateMutex.withLock {
      val loaded = withContext(ioDispatcher) { repository.loadSocraticDebateState() }
      hasHydrated = true
      val partner = resolvePartnerSpec(loaded.activePartnerPresetId, loaded.activePartnerCharacterId)
      _state.update { it.copy(persisted = loaded, partner = partner) }
      loaded
    }
    val snap = _state.value
    if (snap.isActive) {
      if (!snap.isPausedByHigherPriority && persisted.boardVisibleOnDesk && !isCurrentlyBlocked()) {
        pushBoardToViewport(snap)
      } else {
        viewportController.clearHoloChalkBoard()
      }
    }
  }

  fun resolvePartnerSpec(
    presetIdOverride: String? = null,
    characterIdOverride: String? = null
  ): SocraticPartnerSpec {
    val persisted = _state.value.persisted
    return SocraticDebateEngine.resolvePartnerSpec(
      presetId = presetIdOverride ?: persisted.activePartnerPresetId,
      preferredCharacterId = characterIdOverride ?: persisted.activePartnerCharacterId,
      roster = uiState.value.characterRoster.characters
    )
  }

  fun setPartnerPreset(presetId: String, characterId: String? = null) {
    val cleanPreset = SocraticDebateState.normalizePartnerPreset(presetId)
    scope.launch { setPartnerPresetSuspend(cleanPreset, characterId) }
  }

  internal suspend fun setPartnerPresetSuspend(presetId: String, characterId: String? = null) {
    val cleanPreset = SocraticDebateState.normalizePartnerPreset(presetId)
    val partner = resolvePartnerSpec(cleanPreset, characterId)
    stateMutex.withLock {
      val cur = ensureHydratedLocked()
      val updated = cur.copy(
        activePartnerPresetId = cleanPreset,
        activePartnerCharacterId = characterId?.let { SocraticDebateTakeaway.cleanSingleLine(it, 64) }
          ?: cur.activePartnerCharacterId,
        updatedAtUtcMs = monotonicUpdatedMs(cur.updatedAtUtcMs)
      )
      val saved = withContext(ioDispatcher) { repository.saveSocraticDebateState(updated) }
      _state.update { it.copy(persisted = saved, partner = partner) }
    }
    val snap = _state.value
    if (snap.isActive && !snap.isPausedByHigherPriority && snap.persisted.boardVisibleOnDesk && !isCurrentlyBlocked()) {
      pushBoardToViewport(snap)
    }
    onStatusBanner("Debate partner set to ${partner.displayName}.")
  }

  fun setBoardVisibleOnDesk(visible: Boolean) {
    scope.launch { setBoardVisibleOnDeskSuspend(visible) }
  }

  internal suspend fun setBoardVisibleOnDeskSuspend(visible: Boolean) {
    stateMutex.withLock {
      val cur = ensureHydratedLocked()
      val updated = cur.copy(
        boardVisibleOnDesk = visible,
        updatedAtUtcMs = monotonicUpdatedMs(cur.updatedAtUtcMs)
      )
      val saved = withContext(ioDispatcher) { repository.saveSocraticDebateState(updated) }
      _state.update { it.copy(persisted = saved) }
    }
    val snap = _state.value
    if (snap.isActive) {
      if (visible && !snap.isPausedByHigherPriority && !isCurrentlyBlocked()) pushBoardToViewport(snap)
      else viewportController.clearHoloChalkBoard()
    }
    onStatusBanner(if (visible) "3D Holo-Chalk Board enabled." else "3D Holo-Chalk Board hidden.")
  }

  fun resumeLiveDebate() {
    val snap = _state.value
    if (!snap.isActive) return
    val blockedReason = resolveHigherPriorityBlockReason()
    if (blockedReason != null) {
      onStatusBanner(blockedReason)
      return
    }
    _state.update { it.copy(isPausedByHigherPriority = false) }
    val updated = _state.value
    if (updated.persisted.boardVisibleOnDesk) {
      pushBoardToViewport(updated)
    }
  }

  fun yieldForHigherPriority(reason: String = "Debate paused for higher-priority activity.") {
    val cur = _state.value
    val wasActive = cur.isActive
    val wasGenerating = cur.isGenerating
    sessionGeneration.incrementAndGet()
    turnGeneration.incrementAndGet()
    val cancelledJob = cancelTrackedJobs()
    if (wasActive || wasGenerating || cancelledJob) {
      viewportController.clearHoloChalkBoard()
      if (wasActive || wasGenerating) {
        voiceManager.stopSpeaking()
      }
    }
    if (wasActive || wasGenerating) {
      _state.update {
        it.copy(
          isGenerating = false,
          isPausedByHigherPriority = it.isActive,
          statusNote = reason
        )
      }
    }
  }

  fun onArDeskModeChanged(isArDesk: Boolean) {
    if (isArDesk) {
      yieldForHigherPriority("3D Holo-Chalk Board yields in AR Desk Mode.")
    } else if (_state.value.isActive && !_state.value.isPausedByHigherPriority &&
      _state.value.persisted.boardVisibleOnDesk && !isCurrentlyBlocked()
    ) {
      pushBoardToViewport(_state.value)
    }
  }

  fun startDebate(
    topicOrEmpty: String = "",
    docIdFilter: String? = null,
    partnerPresetOverride: String? = null
  ) {
    val blockedReason = resolveHigherPriorityBlockReason()
    if (blockedReason != null) {
      _state.update { it.copy(statusNote = blockedReason) }
      onStatusBanner(blockedReason)
      return
    }
    onYieldSiblingActivities()

    val sGen = sessionGeneration.incrementAndGet()
    val tGen = turnGeneration.incrementAndGet()
    val job = scope.launch {
      startDebateSuspend(sGen, tGen, topicOrEmpty, docIdFilter, partnerPresetOverride)
    }
    replaceTurnJob(job)
  }

  internal suspend fun startDebateSuspend(
    expectedSessionGen: Long = sessionGeneration.incrementAndGet(),
    expectedTurnGen: Long = turnGeneration.incrementAndGet(),
    topicOrEmpty: String = "",
    docIdFilter: String? = null,
    partnerPresetOverride: String? = null
  ): SocraticDebateUiState {
    val blockedReason = resolveHigherPriorityBlockReason()
    if (blockedReason != null) {
      _state.update { it.copy(statusNote = blockedReason) }
      onStatusBanner(blockedReason)
      return _state.value
    }

    stateMutex.withLock {
      val hydrated = ensureHydratedLocked()
      if (!partnerPresetOverride.isNullOrBlank()) {
        val cleanPreset = SocraticDebateState.normalizePartnerPreset(partnerPresetOverride)
        val saved = withContext(ioDispatcher) {
          repository.saveSocraticDebateState(
            hydrated.copy(
              activePartnerPresetId = cleanPreset,
              updatedAtUtcMs = monotonicUpdatedMs(hydrated.updatedAtUtcMs)
            )
          )
        }
        _state.update { it.copy(persisted = saved, partner = resolvePartnerSpec(cleanPreset)) }
      }
    }

    if (expectedSessionGen != sessionGeneration.get() || expectedTurnGen != turnGeneration.get()) {
      return _state.value
    }

    val partner = resolvePartnerSpec()
    val trimmedTopic = sanitizeUntrustedDebateText(topicOrEmpty, 140)
    val hits = withContext(ioDispatcher) {
      val searchQuery = trimmedTopic.ifEmpty { resolveDefaultRagTopicQuery(docIdFilter) }
      if (searchQuery.isNotBlank()) {
        ragStudyEngine.search(searchQuery, topK = 4, docIdFilter = docIdFilter)
      } else {
        emptyList()
      }
    }

    if (expectedSessionGen != sessionGeneration.get() || expectedTurnGen != turnGeneration.get()) {
      return _state.value
    }

    val resolvedTopic: String
    val topicSlug: String
    val sourceDocId: String
    val primaryChunkId: String
    val initialCitation: String
    var pickedBuiltIn: SocraticBuiltInTopicSpec? = null

    if (hits.isNotEmpty()) {
      val topHit = hits[0]
      sourceDocId = topHit.docId
      primaryChunkId = "${sourceDocId}_c${maxOf(0, topHit.chunkIndex)}"
      initialCitation = sanitizeCitation(topHit.formatCitation())
      resolvedTopic = trimmedTopic.ifEmpty { SocraticDebateEngine.buildTopicFromRagHit(topHit) }
      topicSlug = buildSafeSlug(resolvedTopic)
    } else {
      val picked = SocraticDebateEngine.resolveBuiltInTopic(trimmedTopic)
      pickedBuiltIn = picked
      resolvedTopic = trimmedTopic.ifEmpty { picked.topic }
      topicSlug = if (trimmedTopic.isNotEmpty()) buildSafeSlug(trimmedTopic) else picked.slug
      sourceDocId = ""
      primaryChunkId = "debate_$topicSlug"
      initialCitation = sanitizeCitation(picked.citation)
    }

    val startedOk = turnMutex.withLock {
      if (expectedSessionGen != sessionGeneration.get() || expectedTurnGen != turnGeneration.get()) {
        return@withLock false
      }
      val postLookupBlock = resolveHigherPriorityBlockReason()
      if (postLookupBlock != null) {
        _state.update { it.copy(statusNote = postLookupBlock) }
        onStatusBanner(postLookupBlock)
        return@withLock false
      }
      val sessionId = "deb_" + UUID.randomUUID().toString().replace("-", "").take(10)
      _state.update { cur ->
        cur.copy(
          isActive = true,
          isPausedByHigherPriority = false,
          isGenerating = false,
          sessionId = sessionId,
          topic = resolvedTopic,
          topicSlug = topicSlug,
          sourceDocId = sourceDocId,
          primaryChunkId = primaryChunkId,
          roundIndex = 0,
          maxRounds = MAX_ROUNDS_PER_DEBATE,
          partner = partner,
          proBullets = emptyList(),
          conBullets = emptyList(),
          citations = listOf(initialCitation),
          transcript = emptyList(),
          activeCitation = initialCitation,
          synthesisText = "",
          winnerVote = "None",
          hasCountedCompletion = false,
          hasExportedFsrs = false,
          exportedFsrsCardKey = "",
          hasSavedTakeaway = false,
          highlightSide = "none",
          evidenceHits = hits,
          builtInTopic = pickedBuiltIn,
          statusNote = if (hits.isNotEmpty()) {
            "Grounded in ${hits.size} study excerpt(s) — Round 1 starting..."
          } else {
            "Built-in offline topic active — Round 1 starting..."
          }
        )
      }
      true
    }
    if (!startedOk || expectedSessionGen != sessionGeneration.get() || expectedTurnGen != turnGeneration.get()) {
      return _state.value
    }

    pushBoardToViewport(_state.value)
    runDebateRoundInternal(expectedSessionGen, expectedTurnGen, userChallenge = null)
    return _state.value
  }

  fun advanceRound() {
    val cur = _state.value
    if (!cur.isActive) return
    val blockedReason = resolveHigherPriorityBlockReason()
    if (blockedReason != null) {
      _state.update { it.copy(statusNote = blockedReason) }
      onStatusBanner(blockedReason)
      return
    }
    if (cur.roundIndex >= cur.maxRounds) {
      _state.update { it.copy(statusNote = "All $MAX_ROUNDS_PER_DEBATE rounds complete — vote a winner or challenge a claim!") }
      return
    }
    onYieldSiblingActivities()
    val sGen = sessionGeneration.get()
    val tGen = turnGeneration.incrementAndGet()
    val job = scope.launch { runDebateRoundInternal(sGen, tGen, userChallenge = null) }
    replaceTurnJob(job)
  }

  fun challengeClaim(rawChallenge: String) {
    val cur = _state.value
    if (!cur.isActive) return
    val blockedReason = resolveHigherPriorityBlockReason()
    if (blockedReason != null) {
      _state.update { it.copy(statusNote = blockedReason) }
      onStatusBanner(blockedReason)
      return
    }
    val cleanChallenge = sanitizeUntrustedDebateText(rawChallenge, 240)
      .ifEmpty { "What is the strongest concrete counter-example to that claim?" }
    onYieldSiblingActivities()
    val sGen = sessionGeneration.get()
    val tGen = turnGeneration.incrementAndGet()
    val job = scope.launch { runDebateRoundInternal(sGen, tGen, userChallenge = cleanChallenge) }
    replaceTurnJob(job)
  }

  internal suspend fun runDebateRoundInternal(
    expectedSessionGen: Long,
    expectedTurnGen: Long,
    userChallenge: String?
  ): SocraticDebateUiState {
    fun isStillCurrent(): Boolean =
      expectedSessionGen == sessionGeneration.get() && expectedTurnGen == turnGeneration.get()

    if (!isStillCurrent() || !_state.value.isActive) return _state.value
    return turnMutex.withLock {
      if (!isStillCurrent() || !_state.value.isActive) return@withLock _state.value
      val blockedReason = resolveHigherPriorityBlockReason()
      if (blockedReason != null) {
        _state.update { it.copy(isGenerating = false, isPausedByHigherPriority = true, statusNote = blockedReason) }
        return@withLock _state.value
      }
      try {
        val current = _state.value
        val nextTranscript = ArrayList(current.transcript)
        if (!userChallenge.isNullOrBlank()) {
          nextTranscript.add(
            SocraticDebateTurn(
              roundNumber = maxOf(1, current.roundIndex),
              side = "user",
              speakerName = "You (Challenge)",
              text = userChallenge,
              citation = current.activeCitation,
              timestampMs = nowMsProvider()
            )
          )
        }

        val targetRoundNum = minOf(MAX_ROUNDS_PER_DEBATE, current.roundIndex + 1)
        _state.update {
          it.copy(
            isPausedByHigherPriority = false,
            isGenerating = true,
            transcript = nextTranscript,
            statusNote = "Round $targetRoundNum/${it.maxRounds}: Miyuki (PRO) formulating claim..."
          )
        }

        val snapshotForTurn = _state.value
        val lastCon = snapshotForTurn.conBullets.lastOrNull().orEmpty()
        val (proText, proCite) = generateTurn(
          snapshot = snapshotForTurn,
          isProSide = true,
          roundNum = targetRoundNum,
          opponentLastTurn = lastCon,
          userChallenge = userChallenge
        )
        if (!isStillCurrent()) return@withLock _state.value

        _state.update { s ->
          val nextPro = (s.proBullets + proText).takeLast(3)
          val nextCites = SocraticDebateEngine.addCitationUnique(s.citations, proCite)
          val turn = SocraticDebateTurn(
            roundNumber = targetRoundNum,
            side = "pro",
            speakerName = "Miyuki (PRO)",
            text = proText,
            citation = proCite,
            timestampMs = nowMsProvider()
          )
          s.copy(
            roundIndex = targetRoundNum,
            proBullets = nextPro,
            citations = nextCites,
            activeCitation = proCite,
            highlightSide = "pro",
            transcript = s.transcript + turn,
            statusNote = "Round $targetRoundNum/${s.maxRounds}: ${s.partner.shortName} (CON) preparing counter-argument..."
          )
        }

        val afterPro = _state.value
        pushBoardToViewport(afterPro)
        if (afterPro.persisted.boardVisibleOnDesk && !isCurrentlyBlocked()) {
          viewportController.pointAtHoloChalk("pro", maxOf(0, afterPro.proBullets.size - 1), 3.0f)
        }
        onApplyCompanionReaction("happy", "", 0f, null)
        speakDebateTurn(proText, isPartner = false, flushFirst = true)

        val (conText, conCite) = generateTurn(
          snapshot = afterPro,
          isProSide = false,
          roundNum = targetRoundNum,
          opponentLastTurn = proText,
          userChallenge = userChallenge
        )
        if (!isStillCurrent()) return@withLock _state.value

        _state.update { s ->
          val nextCon = (s.conBullets + conText).takeLast(3)
          val nextCites = SocraticDebateEngine.addCitationUnique(s.citations, conCite)
          val turn = SocraticDebateTurn(
            roundNumber = targetRoundNum,
            side = "con",
            speakerName = "${s.partner.shortName} (CON)",
            text = conText,
            citation = conCite,
            timestampMs = nowMsProvider()
          )
          val note = if (targetRoundNum >= s.maxRounds) {
            "Round $targetRoundNum/${s.maxRounds} complete — Vote Winner or Challenge Claim!"
          } else {
            "Round $targetRoundNum/${s.maxRounds} complete — Next Round, Ask Proof, or Vote!"
          }
          s.copy(
            roundIndex = targetRoundNum,
            conBullets = nextCon,
            citations = nextCites,
            activeCitation = conCite,
            highlightSide = "con",
            transcript = s.transcript + turn,
            isGenerating = false,
            statusNote = note
          )
        }

        val afterCon = _state.value
        pushBoardToViewport(afterCon)
        if (afterCon.persisted.boardVisibleOnDesk && !isCurrentlyBlocked()) {
          viewportController.pointAtHoloChalk("con", maxOf(0, afterCon.conBullets.size - 1), 2.6f)
        }
        onApplyCompanionReaction("relaxed", "", 0f, null)
        speakDebateTurn(conText, isPartner = true, flushFirst = false)
        afterCon
      } catch (e: CancellationException) {
        if (isStillCurrent()) _state.update { it.copy(isGenerating = false) }
        throw e
      } catch (e: Exception) {
        if (isStillCurrent()) {
          _state.update { it.copy(isGenerating = false, statusNote = "Debate turn fallback (${e.message ?: "error"})") }
        }
        _state.value
      }
    }
  }

  fun askProof(): SocraticDebateUiState {
    val cur = _state.value
    if (!cur.isActive) return cur
    val blockedReason = resolveHigherPriorityBlockReason()
    if (blockedReason != null) {
      _state.update { it.copy(statusNote = blockedReason) }
      onStatusBanner(blockedReason)
      return _state.value
    }

    val (proofText, citation) = SocraticDebateEngine.buildProofLine(
      cur.evidenceHits, cur.builtInTopic, cur.roundIndex, cur.activeCitation
    )

    _state.update { s ->
      if (!s.isActive || s.sessionId != cur.sessionId) return@update s
      val turn = SocraticDebateTurn(
        roundNumber = maxOf(1, s.roundIndex),
        side = "pro",
        speakerName = "Miyuki (Proof)",
        text = proofText,
        citation = citation,
        timestampMs = nowMsProvider()
      )
      s.copy(
        isPausedByHigherPriority = false,
        activeCitation = citation,
        citations = SocraticDebateEngine.addCitationUnique(s.citations, citation),
        highlightSide = "pro",
        statusNote = "Proof cited: $citation",
        transcript = s.transcript + turn
      )
    }

    val updated = _state.value
    pushBoardToViewport(updated)
    if (updated.persisted.boardVisibleOnDesk && !isCurrentlyBlocked()) {
      viewportController.pointAtHoloChalk("pro", maxOf(0, updated.proBullets.size - 1), 3.4f)
    }
    onApplyCompanionReaction("relaxed", "Think", 2.2f, null)
    speakDebateTurn(proofText, isPartner = false, flushFirst = true)
    return updated
  }

  fun voteWinner(choice: String) {
    val job = scope.launch { voteWinnerSuspend(choice) }
    replaceActionJob(job)
  }

  internal suspend fun voteWinnerSuspend(choice: String): SocraticDebateUiState {
    val cur = _state.value
    if (!cur.isActive) return cur
    val blockedReason = resolveHigherPriorityBlockReason()
    if (blockedReason != null) {
      _state.update { it.copy(statusNote = blockedReason) }
      onStatusBanner(blockedReason)
      return _state.value
    }
    val normalizedVote = when (choice.trim().lowercase(Locale.US)) {
      "pro", "miyuki" -> "Pro"
      "con", "partner" -> "Con"
      "draw", "synthesize", "synthesis" -> "Draw"
      else -> return cur
    }

    val expectedGen = sessionGeneration.get()
    val expectedSessionId = cur.sessionId
    var shouldGrantBondXp = false
    var appliedWinnerLabel: String? = null
    var appliedSynthesis: String? = null

    val applied = stateMutex.withLock {
      val hydrated = ensureHydratedLocked()
      val latest = _state.value
      if (!latest.isActive || latest.sessionId != expectedSessionId ||
        expectedGen != sessionGeneration.get() || resolveHigherPriorityBlockReason() != null
      ) {
        return@withLock false
      }
      val winnerLabel = when (normalizedVote) {
        "Pro" -> "Miyuki (PRO)"
        "Con" -> "${latest.partner.shortName} (CON)"
        else -> "Balanced Synthesis (Draw)"
      }
      val synthesis = SocraticDebateEngine.buildSynthesisLine(
        latest.topic, latest.builtInTopic, latest.activeCitation, normalizedVote
      )
      val nextPersisted = if (!latest.hasCountedCompletion) {
        shouldGrantBondXp = true
        val next = hydrated.copy(
          completedDebatesCount = minOf(1_000_000, hydrated.completedDebatesCount + 1),
          updatedAtUtcMs = monotonicUpdatedMs(hydrated.updatedAtUtcMs)
        )
        withContext(ioDispatcher) { repository.saveSocraticDebateState(next) }
      } else {
        hydrated
      }

      if (expectedGen != sessionGeneration.get() || !_state.value.isActive ||
        _state.value.sessionId != expectedSessionId || resolveHigherPriorityBlockReason() != null
      ) {
        return@withLock false
      }

      appliedWinnerLabel = winnerLabel
      appliedSynthesis = synthesis
      _state.update { s ->
        if (!s.isActive || s.sessionId != expectedSessionId) return@update s
        val turn = SocraticDebateTurn(
          roundNumber = maxOf(1, s.roundIndex),
          side = "synthesis",
          speakerName = "Synthesis ($winnerLabel)",
          text = synthesis,
          citation = s.activeCitation,
          timestampMs = nowMsProvider()
        )
        s.copy(
          persisted = nextPersisted,
          isPausedByHigherPriority = false,
          winnerVote = normalizedVote,
          synthesisText = synthesis,
          highlightSide = "synthesis",
          hasCountedCompletion = true,
          statusNote = "Verdict: $winnerLabel — ready to Export FSRS or Save Takeaway!",
          transcript = s.transcript + turn
        )
      }
      true
    }

    if (!applied || expectedGen != sessionGeneration.get() || resolveHigherPriorityBlockReason() != null) {
      return _state.value
    }
    if (shouldGrantBondXp) {
      onRecordBondInteraction("socratic_debate", DEBATE_COMPLETION_BOND_XP)
    }

    val updated = _state.value
    pushBoardToViewport(updated)
    if (updated.persisted.boardVisibleOnDesk && !isCurrentlyBlocked()) {
      viewportController.pointAtHoloChalk("synthesis", 0, 3.0f)
    }
    onApplyCompanionReaction(if (normalizedVote == "Con") "surprised" else "happy", "Nod", 2.4f, null)
    speakDebateTurn(
      "Verdict recorded for ${appliedWinnerLabel.orEmpty()}. ${appliedSynthesis.orEmpty()}",
      isPartner = false,
      flushFirst = true
    )
    return updated
  }

  fun exportToFsrs(initialRating: FsrsRating = FsrsRating.HARD) {
    scope.launch { exportToFsrsSuspend(initialRating) }
  }

  internal suspend fun exportToFsrsSuspend(initialRating: FsrsRating = FsrsRating.HARD): FsrsCardState? {
    return fsrsExportMutex.withLock {
      val cur = _state.value
      if (!cur.isActive) return@withLock null
      val expectedSessionId = cur.sessionId

      if (cur.hasExportedFsrs && cur.exportedFsrsCardKey.isNotBlank()) {
        val existingStore = withContext(ioDispatcher) { ragStudyEngine.loadStore() }
        val existingCard = existingStore.fsrsCards.firstOrNull {
          it.cardKey.equals(cur.exportedFsrsCardKey, ignoreCase = true)
        }
        if (existingCard != null) {
          if (_state.value.isActive && _state.value.sessionId == expectedSessionId) {
            _state.update { it.copy(statusNote = "Already exported to FSRS (${existingCard.cardKey}).") }
          }
          onStatusBanner("Already exported to FSRS (${existingCard.cardKey}).")
          return@withLock existingCard
        }
      }

      val (scheduled, latestStore) = withContext(ioDispatcher) {
        val store = ragStudyEngine.loadStore()
        val hasDocInStore = cur.sourceDocId.isNotBlank() && (
          store.documents.any { it.docId.equals(cur.sourceDocId, ignoreCase = true) } ||
            store.syncedRemoteSummaries.any { it.docId.equals(cur.sourceDocId, ignoreCase = true) }
          )
        val targetDocId = if (hasDocInStore) cur.sourceDocId.trim() else ""
        val rawKey = if (hasDocInStore) {
          cur.primaryChunkId.trim().ifEmpty { "${targetDocId}_c0" }
        } else {
          "debate_${buildSafeSlug(cur.topicSlug.ifBlank { cur.topic })}"
        }
        val cleanKey = RagKnowledgeStoreManager.cleanString(
          rawKey, "debate_socratic_card", RagKnowledgeStoreManager.MAX_DOC_ID_LEN, allowNewlines = false
        )
        val quizCard = RagQuizCard(
          cardId = cleanKey,
          docId = targetDocId,
          fileName = if (targetDocId.isNotEmpty()) cur.activeCitation else "SocraticDebate",
          sectionHeading = cur.topic,
          question = "Synthesize the PRO vs CON evidence for: ${cur.topic}",
          answer = cur.synthesisText.ifBlank {
            SocraticDebateEngine.buildSynthesisLine(cur.topic, cur.builtInTopic, cur.activeCitation, cur.winnerVote)
          },
          hint = cur.activeCitation,
          chunkId = cleanKey
        )
        val card = ragStudyEngine.reviewQuizCard(quizCard, initialRating)
        card to ragStudyEngine.loadStore()
      }

      if (scheduled != null) {
        onRagStoreUpdated(latestStore)
        val note = String.format(
          Locale.US,
          "Exported to FSRS (%s) — due in %.1fd.",
          scheduled.cardKey,
          scheduled.stabilityDays
        )
        _state.update { s ->
          if (!s.isActive || s.sessionId != expectedSessionId) s
          else s.copy(
            hasExportedFsrs = true,
            exportedFsrsCardKey = scheduled.cardKey,
            statusNote = note
          )
        }
        onStatusBanner(note)
      }
      scheduled
    }
  }

  fun saveTakeaway() {
    scope.launch { saveTakeawaySuspend() }
  }

  internal suspend fun saveTakeawaySuspend(): SocraticDebateTakeaway? {
    val snapshot = _state.value
    if (!snapshot.isActive) return null
    val expectedSessionId = snapshot.sessionId

    return stateMutex.withLock {
      val hydrated = ensureHydratedLocked()
      val latest = _state.value
      if (!latest.isActive || latest.sessionId != expectedSessionId) return@withLock null

      val nowMs = nowMsProvider()
      val rawId = "tk_" + buildSafeSlug(latest.sessionId.ifBlank { UUID.randomUUID().toString().take(10) })
      val takeawayId = rawId.take(64)

      val existing = hydrated.savedTakeaways.firstOrNull {
        it.takeawayId.equals(takeawayId, ignoreCase = true)
      }
      val createdMs = existing?.createdAtUtcMs?.takeIf { it > 0L } ?: nowMs
      val updatedMs = maxOf(nowMs, (existing?.updatedAtUtcMs ?: 0L) + 1L)
      val candidate = SocraticDebateTakeaway.sanitize(
        SocraticDebateTakeaway(
          takeawayId = takeawayId,
          topic = latest.topic,
          proSummary = latest.proBullets.lastOrNull().orEmpty(),
          conSummary = latest.conBullets.lastOrNull().orEmpty(),
          synthesis = latest.synthesisText.ifBlank {
            SocraticDebateEngine.buildSynthesisLine(latest.topic, latest.builtInTopic, latest.activeCitation, latest.winnerVote)
          },
          citations = latest.citations,
          sourceDocId = latest.sourceDocId,
          fsrsCardKey = latest.exportedFsrsCardKey,
          createdAtUtcMs = createdMs,
          updatedAtUtcMs = updatedMs,
          deleted = false
        )
      ) ?: return@withLock null

      val remaining = hydrated.savedTakeaways.filterNot {
        it.takeawayId.equals(candidate.takeawayId, ignoreCase = true)
      }
      val nextPersisted = hydrated.copy(
        savedTakeaways = listOf(candidate) + remaining,
        updatedAtUtcMs = monotonicUpdatedMs(hydrated.updatedAtUtcMs)
      )
      val saved = withContext(ioDispatcher) { repository.saveSocraticDebateState(nextPersisted) }
      val activeCount = saved.savedTakeaways.count { !it.deleted }
      val note = "Saved takeaway ($activeCount/${SocraticDebateState.MAX_SAVED_TAKEAWAYS})."
      _state.update { s ->
        s.copy(
          persisted = saved,
          hasSavedTakeaway = if (s.isActive && s.sessionId == expectedSessionId) true else s.hasSavedTakeaway,
          statusNote = if (s.isActive && s.sessionId == expectedSessionId) note else s.statusNote
        )
      }
      onStatusBanner(note)
      candidate
    }
  }

  fun deleteTakeaway(takeawayId: String) {
    scope.launch { deleteTakeawaySuspend(takeawayId) }
  }

  internal suspend fun deleteTakeawaySuspend(takeawayId: String): Boolean {
    val cleanId = takeawayId.trim()
    if (cleanId.isEmpty()) return false
    return stateMutex.withLock {
      val current = ensureHydratedLocked()
      val nowMs = nowMsProvider()
      var found = false
      val updatedList = current.savedTakeaways.map { tk ->
        if (tk.takeawayId.equals(cleanId, ignoreCase = true)) {
          found = true
          tk.copy(deleted = true, updatedAtUtcMs = maxOf(nowMs, tk.updatedAtUtcMs + 1L))
        } else {
          tk
        }
      }
      if (!found) return@withLock false
      val saved = withContext(ioDispatcher) {
        repository.saveSocraticDebateState(
          current.copy(
            savedTakeaways = updatedList,
            updatedAtUtcMs = monotonicUpdatedMs(current.updatedAtUtcMs)
          )
        )
      }
      _state.update { it.copy(persisted = saved) }
      onStatusBanner("Removed debate takeaway.")
      true
    }
  }

  fun closeDebate() {
    val wasActive = _state.value.isActive
    val wasGenerating = _state.value.isGenerating
    sessionGeneration.incrementAndGet()
    turnGeneration.incrementAndGet()
    cancelTrackedJobs()
    if (wasActive || wasGenerating) {
      voiceManager.stopSpeaking()
    }
    viewportController.clearHoloChalkBoard()
    _state.update { s ->
      SocraticDebateUiState(
        persisted = s.persisted,
        partner = s.partner,
        isActive = false,
        statusNote = "Debate closed."
      )
    }
  }

  private fun isCurrentlyBlocked(): Boolean {
    return isBlockedByHigherPriority() ||
      uiState.value.settings.environmentPreset == "AR Desk Mode"
  }

  private fun resolveHigherPriorityBlockReason(): String? {
    if (uiState.value.settings.environmentPreset == "AR Desk Mode") {
      return "Switch out of AR Desk Mode to summon the 3D Holo-Chalk Board."
    }
    val main = uiState.value
    if (main.storyState.isActive) return "Finish the active Story episode before starting a Socratic debate."
    if (main.activeActivity == "AsmrHeadRest") return "Socratic Chalkboard Debate yields while Miyuki is resting in ASMR mode."
    if (main.isGroupDanceActive || main.isVrmaDancePlaying || main.isDancePracticeActive) {
      return "Pause the active dance before starting a Socratic debate."
    }
    if (isBlockedByHigherPriority()) return "Pause higher-priority companion activity before starting a Socratic debate."
    return null
  }

  private fun pushBoardToViewport(snapshot: SocraticDebateUiState) {
    if (!snapshot.isActive || snapshot.isPausedByHigherPriority ||
      !snapshot.persisted.boardVisibleOnDesk || isCurrentlyBlocked()
    ) {
      viewportController.clearHoloChalkBoard()
      return
    }
    viewportController.setHoloChalkBoard(buildHoloChalkBoardJson(snapshot))
  }

  private suspend fun generateTurn(
    snapshot: SocraticDebateUiState,
    isProSide: Boolean,
    roundNum: Int,
    opponentLastTurn: String,
    userChallenge: String?
  ): Pair<String, String> {
    val defaultCitation = SocraticDebateEngine.resolveEvidenceCitation(
      snapshot.evidenceHits, snapshot.builtInTopic, isProSide, roundNum
    )
    val ragChunks = SocraticDebateEngine.buildSanitizedRagChunksForPrompt(snapshot.evidenceHits)
    val (sysPrompt, userPrompt) = SocraticDebateEngine.buildTurnPrompts(
      snapshot.topic, roundNum, snapshot.maxRounds, isProSide, snapshot.partner, opponentLastTurn, userChallenge
    )

    val rawReply = try {
      withTimeoutOrNull(NANO_TURN_TIMEOUT_MS) {
        studyReplyProvider(sysPrompt, userPrompt, ragChunks)
      }
    } catch (e: CancellationException) {
      throw e
    } catch (_: Exception) {
      null
    }

    if (!rawReply.isNullOrBlank()) {
      val cleaned = sanitizeUntrustedDebateText(rawReply, 260)
      if (cleaned.length >= 14) {
        return cleaned to sanitizeCitation(SocraticDebateEngine.extractFirstCitationOrDefault(cleaned, defaultCitation))
      }
    }

    return SocraticDebateEngine.buildOfflineGroundedTurn(
      snapshot.evidenceHits, snapshot.builtInTopic, isProSide, roundNum, userChallenge, defaultCitation
    )
  }

  private fun speakDebateTurn(text: String, isPartner: Boolean, flushFirst: Boolean) {
    val settings = uiState.value.settings
    if (!settings.ttsEnabled || text.isBlank() || isCurrentlyBlocked()) return
    onBeforeSpeak()
    val partner = _state.value.partner
    val rate = if (isPartner) (settings.speechRate * partner.rateScale).coerceIn(0.65f, 1.35f) else settings.speechRate
    val pitch = if (isPartner) (settings.speechPitch * partner.pitchScale).coerceIn(0.65f, 1.35f) else settings.speechPitch
    voiceManager.enqueueSentence(text = text, rate = rate, pitch = pitch, flushFirst = flushFirst)
  }

  private fun resolveDefaultRagTopicQuery(docIdFilter: String?): String {
    val docs = ragStudyEngine.loadStore().documents
    if (docs.isEmpty()) return ""
    val cleanFilter = docIdFilter?.trim().orEmpty()
    if (cleanFilter.isNotEmpty()) {
      docs.firstOrNull { it.docId.equals(cleanFilter, ignoreCase = true) }?.let { return it.fileName }
    }
    return docs.first().fileName
  }
}
