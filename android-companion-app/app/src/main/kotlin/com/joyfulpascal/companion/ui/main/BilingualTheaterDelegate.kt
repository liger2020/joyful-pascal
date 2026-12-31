package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.BilingualPhraseBestDto
import com.joyfulpascal.companion.ai.BilingualShadowingScore
import com.joyfulpascal.companion.ai.BilingualTheaterCatalog
import com.joyfulpascal.companion.ai.BilingualTheaterLine
import com.joyfulpascal.companion.ai.BilingualTheaterMode
import com.joyfulpascal.companion.ai.BilingualTheaterScenario
import com.joyfulpascal.companion.ai.BilingualTheaterSessionPhase
import com.joyfulpascal.companion.ai.BilingualTheaterSolver
import com.joyfulpascal.companion.ai.BilingualTheaterStateDto
import com.joyfulpascal.companion.ai.FsrsRating
import com.joyfulpascal.companion.ai.LocalRagStudyEngine
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.RagKnowledgeStore
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.voice.MiyukiSingingController
import com.joyfulpascal.companion.voice.SpeechArticulationFrame
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.Locale
import java.util.concurrent.atomic.AtomicBoolean
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

data class BilingualTheaterUiState(
  val isOpen: Boolean = false,
  val phase: BilingualTheaterSessionPhase = BilingualTheaterSessionPhase.Idle,
  val scenario: BilingualTheaterScenario = BilingualTheaterCatalog.SCENARIOS.first(),
  val lineIndex: Int = 0,
  val persisted: BilingualTheaterStateDto = BilingualTheaterStateDto(),
  val lastScore: BilingualShadowingScore? = null,
  val statusMessage: String = "Bilingual EN-JA Theater Ready"
) {
  val currentLine: BilingualTheaterLine
    get() = scenario.lines.getOrElse(lineIndex.coerceIn(0, (scenario.lines.size - 1).coerceAtLeast(0))) {
      BilingualTheaterCatalog.SCENARIOS.first().lines.first()
    }
}

/**
 * Feature #20 (C9) Android Bilingual EN-JA Roleplay & Lyric-Shadowing Theater delegate hosted inside
 * [PerformanceAndTheaterCoordinatorDelegate] (+0 lines on MainScreenViewModel).
 * Strictly RAM-only PCM capture for live pitch-accent scoring; persists only preferences & best phrase scores.
 */
class BilingualTheaterDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val voiceManager: VoiceAndLipSyncManager?,
  private val singingController: MiyukiSingingController,
  private val viewportController: VrmViewportController?,
  private val ragStudyEngine: LocalRagStudyEngine?,
  private val onStatusBanner: (String) -> Unit,
  private val isAsmrActiveProvider: () -> Boolean = { false },
  private val isBlockedStageProvider: () -> Boolean = { false },
  private val onYieldSiblingActivities: () -> Unit = {},
  private val onRagStoreUpdated: (RagKnowledgeStore) -> Unit = {}
) {
  companion object {
    private const val MAX_RAM_PCM_SAMPLES = 16_000 * 8 // 8 s cap strictly in RAM
  }

  private val _state = MutableStateFlow(BilingualTheaterUiState())
  val state: StateFlow<BilingualTheaterUiState> = _state.asStateFlow()

  private val userMutatedState = AtomicBoolean(false)
  private val pcmLock = Any()
  private val ramPcmSamples = ArrayList<Float>(8192)
  @Volatile private var listenStartMs: Long = 0L
  @Volatile private var peakPlaybackBleedRms01: Float = 0f
  @Volatile private var holoChalkOwned: Boolean = false
  private var tailJob: Job? = null

  init {
    scope.launch(ioDispatcher) {
      val loaded = runCatching { repository.loadBilingualTheaterState() }
        .getOrElse { BilingualTheaterStateDto().sanitized() }
      if (!userMutatedState.get()) {
        val scen = BilingualTheaterCatalog.findScenario(loaded.lastScenarioId) ?: BilingualTheaterCatalog.SCENARIOS.first()
        _state.update { cur ->
          if (userMutatedState.get()) cur else cur.copy(persisted = loaded, scenario = scen, lineIndex = 0)
        }
      }
    }
  }

  fun openScenario(scenarioId: String? = null, lineIndex: Int = 0) {
    if (isAsmrActiveProvider() || isBlockedStageProvider()) {
      onStatusBanner("Bilingual Theater yields during ASMR, Story, Dance, or AR Desk Mode.")
      return
    }
    userMutatedState.set(true)
    onYieldSiblingActivities()
    val cur = _state.value
    val scen = BilingualTheaterCatalog.findScenario(scenarioId)
      ?: BilingualTheaterCatalog.findScenario(cur.persisted.lastScenarioId)
      ?: BilingualTheaterCatalog.SCENARIOS.first()
    val safeIdx = if (scen.lines.isNotEmpty()) lineIndex.coerceIn(0, scen.lines.lastIndex) else 0
    val nextPersisted = cur.persisted.copy(
      lastScenarioId = scen.scenarioId,
      preferredMode = scen.mode.name
    ).sanitized()
    peakPlaybackBleedRms01 = 0f
    _state.update {
      it.copy(
        isOpen = true,
        phase = BilingualTheaterSessionPhase.Idle,
        scenario = scen,
        lineIndex = safeIdx,
        persisted = nextPersisted,
        lastScore = null,
        statusMessage = "${scen.title} (Turn ${safeIdx + 1}/${scen.lines.size})"
      )
    }
    persistAsync(nextPersisted)
    pushHoloChalkIfAllowed()
  }

  fun setMode(mode: BilingualTheaterMode) {
    val target = BilingualTheaterCatalog.getDefaultScenario(mode)
    openScenario(target.scenarioId, 0)
  }

  fun cycleScenario() {
    val cur = _state.value
    val matching = BilingualTheaterCatalog.SCENARIOS.filter { it.mode == cur.scenario.mode }
    if (matching.isEmpty()) return
    val idx = matching.indexOfFirst { it.scenarioId == cur.scenario.scenarioId }.let { if (it < 0) 0 else (it + 1) % matching.size }
    openScenario(matching[idx].scenarioId, 0)
  }

  fun playCurrentLine(slowReplay: Boolean = false) {
    if (isAsmrActiveProvider() || isBlockedStageProvider()) {
      yieldToHigherPriority("Bilingual Theater yielded to higher-priority mode.")
      return
    }
    userMutatedState.set(true)
    val cur = _state.value
    val line = cur.currentLine
    val speed = if (slowReplay) BilingualTheaterSolver.MIN_REPLAY_SPEED else cur.persisted.replaySpeed
    val boost = SpeechArticulationFrame.computeSlowReplayBoostForSpeed(speed, isAsmrActiveProvider())
    peakPlaybackBleedRms01 = 0f

    _state.update {
      it.copy(
        isOpen = true,
        phase = BilingualTheaterSessionPhase.PlayingPrompt,
        statusMessage = if (slowReplay) "Slow Replay (0.65x U8 boost)" else "Listening (${String.format(Locale.US, "%.2fx", speed)})"
      )
    }

    // Cross-stop opposing vocal engine before starting singing or TTS
    if (cur.scenario.mode == BilingualTheaterMode.LyricShadow && cur.scenario.singingSongId.isNotBlank()) {
      voiceManager?.stopSpeaking()
      singingController.startSinging(cur.scenario.singingSongId, tempoScale = speed)
    } else {
      if (singingController.uiState.value.isSinging) singingController.stopSinging()
      val locale = if (line.language.name == "English") Locale.US else Locale.JAPAN
      val spoken = if (line.language.name == "English") line.enText else line.jaKanji
      voiceManager?.enqueueSentence(
        text = spoken,
        rate = speed,
        pitch = 1.06f,
        flushFirst = true,
        localeOverride = locale,
        articulationBoost = boost,
        isAsmrActive = isAsmrActiveProvider()
      )
    }
    pushHoloChalkIfAllowed(overrideSpeed = speed)
  }

  fun armShadowMic() {
    if (isAsmrActiveProvider() || isBlockedStageProvider()) {
      yieldToHigherPriority("Bilingual Theater yielded to higher-priority mode.")
      return
    }
    userMutatedState.set(true)
    voiceManager?.stopSpeaking()
    if (singingController.uiState.value.isSinging) singingController.stopSinging()
    purgeRamPcm()

    val line = _state.value.currentLine
    val langTag = if (line.language.name == "English") "en-US" else "ja-JP"
    _state.update {
      it.copy(
        isOpen = true,
        phase = BilingualTheaterSessionPhase.SettlingTail,
        statusMessage = "Settling room tail (180 ms)..."
      )
    }
    tailJob?.cancel()
    tailJob = scope.launch {
      delay(BilingualTheaterSolver.HALF_DUPLEX_ROOM_TAIL_MS)
      if (!_state.value.isOpen || isAsmrActiveProvider() || isBlockedStageProvider()) return@launch
      listenStartMs = System.currentTimeMillis()
      _state.update {
        it.copy(
          phase = BilingualTheaterSessionPhase.ListeningShadow,
          statusMessage = "Shadow Mic Armed ($langTag) — Speak now!"
        )
      }
      voiceManager?.startVoiceListening(languageTagOverride = langTag)
    }
  }

  fun onListeningRmsChanged(rms01: Float) {
    val cur = _state.value
    if (!cur.isOpen || !rms01.isFinite()) return
    if (cur.phase == BilingualTheaterSessionPhase.PlayingPrompt || cur.phase == BilingualTheaterSessionPhase.SettlingTail) {
      val clamped = rms01.coerceIn(0f, 1f)
      if (clamped > peakPlaybackBleedRms01) peakPlaybackBleedRms01 = clamped
    }
  }

  fun onListeningPcmBuffer(pcm16LittleEndian: ByteArray) {
    if (_state.value.phase != BilingualTheaterSessionPhase.ListeningShadow) return
    if (isAsmrActiveProvider()) {
      purgeRamPcm()
      return
    }
    val sampleCount = pcm16LittleEndian.size / 2
    if (sampleCount <= 0) return
    val bb = ByteBuffer.wrap(pcm16LittleEndian).order(ByteOrder.LITTLE_ENDIAN)
    synchronized(pcmLock) {
      for (i in 0 until sampleCount) {
        if (ramPcmSamples.size >= MAX_RAM_PCM_SAMPLES) break
        ramPcmSamples.add(bb.short.toFloat() / 32768f)
      }
    }
  }

  fun onListeningEndedOrError() {
    val cur = _state.value
    if (cur.isOpen && cur.phase == BilingualTheaterSessionPhase.ListeningShadow) {
      purgeRamPcm()
      _state.update {
        it.copy(
          phase = BilingualTheaterSessionPhase.Idle,
          statusMessage = "Shadow Mic paused — tap Shadow Mic to try again."
        )
      }
    }
  }

  fun handleFinalTranscriptIfActive(transcript: String): Boolean {
    val cur = _state.value
    if (!cur.isOpen) return false
    // Swallow speaker-bleed transcripts during prompt playback or settle tail so chat stays clean!
    if (cur.phase == BilingualTheaterSessionPhase.PlayingPrompt || cur.phase == BilingualTheaterSessionPhase.SettlingTail) {
      return true
    }
    if (cur.phase != BilingualTheaterSessionPhase.ListeningShadow) return false
    val pcmCopy: FloatArray
    synchronized(pcmLock) {
      pcmCopy = ramPcmSamples.toFloatArray()
      ramPcmSamples.clear()
    }
    val elapsedSec = ((System.currentTimeMillis() - listenStartMs).coerceAtLeast(200L)) / 1000f
    val bleed = peakPlaybackBleedRms01
    peakPlaybackBleedRms01 = 0f
    evaluateShadowSubmission(pcmCopy, 16_000, transcript, elapsedSec, playbackBleedRms01 = bleed)
    return true
  }

  fun evaluateShadowSubmission(
    monoPcm: FloatArray?,
    sampleRate: Int,
    transcript: String?,
    observedDurationSec: Float,
    playbackBleedRms01: Float = 0f
  ): BilingualShadowingScore {
    userMutatedState.set(true)
    val cur = _state.value
    val line = cur.currentLine
    val score = BilingualTheaterSolver.evaluateUtterance(
      targetLine = line,
      monoPcmSamples = monoPcm,
      sampleRate = sampleRate,
      replaySpeed = cur.persisted.replaySpeed,
      sttTranscript = transcript,
      observedDurationSec = observedDurationSec,
      playbackBleedRms01 = maxOf(playbackBleedRms01, peakPlaybackBleedRms01)
    )
    peakPlaybackBleedRms01 = 0f
    val updatedPersisted = upsertPhraseBest(cur.persisted, line.phraseId, score.overallScore0100, exported = null)
    _state.update {
      it.copy(
        phase = BilingualTheaterSessionPhase.Scored,
        persisted = updatedPersisted,
        lastScore = score,
        statusMessage = if (score.echoRiskDetected) {
          "Score ${score.overallScore0100}% · ${score.echoAdvisory}"
        } else {
          "Score ${score.overallScore0100}% (Pitch ${score.pitchContourScore0100}% · Time ${score.timingScore0100}%)"
        }
      )
    }
    persistAsync(updatedPersisted)
    pushHoloChalkIfAllowed()
    return score
  }

  fun nextLine() {
    userMutatedState.set(true)
    val cur = _state.value
    val scen = cur.scenario
    if (scen.lines.isEmpty()) return
    val completed = cur.lineIndex + 1 >= scen.lines.size
    val nextIdx = if (completed) 0 else cur.lineIndex + 1
    val nextPersisted = if (completed && scen.scenarioId !in cur.persisted.completedScenarioIds) {
      cur.persisted.copy(completedScenarioIds = cur.persisted.completedScenarioIds + scen.scenarioId).sanitized()
    } else cur.persisted
    peakPlaybackBleedRms01 = 0f
    _state.update {
      it.copy(
        lineIndex = nextIdx,
        phase = BilingualTheaterSessionPhase.Idle,
        persisted = nextPersisted,
        lastScore = null,
        statusMessage = if (completed) "Completed ${scen.title}! Looped to Turn 1." else "Turn ${nextIdx + 1}/${scen.lines.size}"
      )
    }
    if (completed) persistAsync(nextPersisted)
    pushHoloChalkIfAllowed()
  }

  fun setReplaySpeed(speed: Float) {
    userMutatedState.set(true)
    val clamped = if (speed.isFinite()) speed.coerceIn(BilingualTheaterSolver.MIN_REPLAY_SPEED, BilingualTheaterSolver.MAX_REPLAY_SPEED) else 1.0f
    val nextPersisted = _state.value.persisted.copy(replaySpeed = clamped).sanitized()
    _state.update {
      it.copy(
        persisted = nextPersisted,
        statusMessage = if (clamped < 0.95f) "Slow Replay ${String.format(Locale.US, "%.2fx", clamped)} (U8 Exaggeration)" else "Replay Speed 1.00x"
      )
    }
    persistAsync(nextPersisted)
    pushHoloChalkIfAllowed()
  }

  fun setDisplayOptions(showFurigana: Boolean? = null, showRomaji: Boolean? = null, showHoloChalk: Boolean? = null) {
    userMutatedState.set(true)
    val p = _state.value.persisted
    val nextPersisted = p.copy(
      showFurigana = showFurigana ?: p.showFurigana,
      showRomaji = showRomaji ?: p.showRomaji,
      showHoloChalk = showHoloChalk ?: p.showHoloChalk
    ).sanitized()
    _state.update { it.copy(persisted = nextPersisted) }
    persistAsync(nextPersisted)
    if (_state.value.isOpen) {
      if (nextPersisted.showHoloChalk) pushHoloChalkIfAllowed() else clearOwnedHoloChalk()
    }
  }

  fun exportCurrentPhraseToFsrs() {
    userMutatedState.set(true)
    val cur = _state.value
    val line = cur.currentLine
    val key = BilingualTheaterSolver.buildFsrsCardKey(line.phraseId)
    if (key.isEmpty()) return
    scope.launch(ioDispatcher) {
      ragStudyEngine?.upsertExternalFsrsCard(key, FsrsRating.HARD)
      val refreshedStore = runCatching { repository.loadRagKnowledgeStore() }.getOrNull()
      val nextPersisted = upsertPhraseBest(_state.value.persisted, line.phraseId, _state.value.lastScore?.overallScore0100 ?: 0, exported = true)
      runCatching { repository.saveBilingualTheaterState(nextPersisted) }
      withContext(Dispatchers.Main) {
        if (refreshedStore != null) onRagStoreUpdated(refreshedStore)
        _state.update { it.copy(persisted = nextPersisted, statusMessage = "Exported '${line.phraseId}' to FSRS ($key) — syncs to PC!") }
        onStatusBanner("Saved '${line.phraseId}' to FSRS flashcards ($key).")
      }
    }
  }

  fun drillNextDueFsrsPhrase() {
    userMutatedState.set(true)
    scope.launch(ioDispatcher) {
      val keys = ragStudyEngine?.getExternalFsrsCardKeys(BilingualTheaterSolver.FSRS_KEY_PREFIX, dueOnly = true)
        ?.ifEmpty { ragStudyEngine.getExternalFsrsCardKeys(BilingualTheaterSolver.FSRS_KEY_PREFIX, dueOnly = false) }
        .orEmpty()
      for (k in keys) {
        val pid = BilingualTheaterSolver.extractPhraseIdFromFsrsKey(k)
        val found = BilingualTheaterCatalog.findPhrase(pid)
        if (found != null) {
          withContext(Dispatchers.Main) {
            openScenario(found.first.scenarioId, found.second)
            _state.update { it.copy(statusMessage = "FSRS Drill: ${found.first.lines[found.second].romaji}") }
          }
          return@launch
        }
      }
      withContext(Dispatchers.Main) {
        onStatusBanner("No C9 FSRS phrases exported yet — tap '+ FSRS' on any tricky line.")
      }
    }
  }

  fun closeTheater() {
    tailJob?.cancel()
    tailJob = null
    purgeRamPcm()
    peakPlaybackBleedRms01 = 0f
    if (_state.value.isOpen) {
      voiceManager?.stopSpeaking()
      if (singingController.uiState.value.isSinging) singingController.stopSinging()
    }
    clearOwnedHoloChalk()
    _state.update { it.copy(isOpen = false, phase = BilingualTheaterSessionPhase.Idle, statusMessage = "Bilingual Theater closed.") }
  }

  fun yieldToHigherPriority(reason: String) {
    if (!_state.value.isOpen && _state.value.phase != BilingualTheaterSessionPhase.ListeningShadow) return
    tailJob?.cancel()
    tailJob = null
    purgeRamPcm()
    peakPlaybackBleedRms01 = 0f
    voiceManager?.stopSpeaking()
    if (singingController.uiState.value.isSinging) singingController.stopSinging()
    clearOwnedHoloChalk()
    _state.update { it.copy(isOpen = false, phase = BilingualTheaterSessionPhase.Yielded, statusMessage = reason) }
  }

  fun cancelJobs() {
    tailJob?.cancel()
    tailJob = null
    purgeRamPcm()
  }

  private fun purgeRamPcm() {
    synchronized(pcmLock) { ramPcmSamples.clear() }
  }

  private fun pushHoloChalkIfAllowed(overrideSpeed: Float? = null) {
    val cur = _state.value
    if (!cur.isOpen || !cur.persisted.showHoloChalk || isAsmrActiveProvider() || isBlockedStageProvider()) {
      clearOwnedHoloChalk()
      return
    }
    val json = BilingualTheaterSolver.buildHoloChalkBoardJson(
      cur.scenario, cur.lineIndex, overrideSpeed ?: cur.persisted.replaySpeed, cur.lastScore, cur.persisted.showRomaji
    )
    viewportController?.setHoloChalkBoard(json)
    holoChalkOwned = true
  }

  private fun clearOwnedHoloChalk() {
    if (holoChalkOwned) {
      holoChalkOwned = false
      viewportController?.clearHoloChalkBoard()
    }
  }

  private fun upsertPhraseBest(
    state: BilingualTheaterStateDto,
    phraseId: String,
    score: Int,
    exported: Boolean?
  ): BilingualTheaterStateDto {
    val sid = BilingualTheaterSolver.sanitizePhraseId(phraseId)
    val list = state.phraseScores.toMutableList()
    val idx = list.indexOfFirst { it.phraseId.equals(sid, ignoreCase = true) }
    val existing = if (idx >= 0) list[idx] else BilingualPhraseBestDto(phraseId = sid)
    val updated = existing.copy(
      bestOverallScore = maxOf(existing.bestOverallScore, score.coerceIn(0, 100)),
      attempts = if (exported == null) existing.attempts + 1 else existing.attempts,
      exportedToFsrs = exported ?: existing.exportedToFsrs,
      lastPracticedUtcMs = System.currentTimeMillis()
    )
    if (idx >= 0) list[idx] = updated else list.add(updated)
    return state.copy(phraseScores = list).sanitized()
  }

  private fun persistAsync(next: BilingualTheaterStateDto) {
    scope.launch(ioDispatcher) { runCatching { repository.saveBilingualTheaterState(next) } }
  }
}
