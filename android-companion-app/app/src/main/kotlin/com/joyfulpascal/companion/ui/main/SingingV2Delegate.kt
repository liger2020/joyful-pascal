package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.SingingHarmonyInterval
import com.joyfulpascal.companion.ai.SingingTimbrePreset
import com.joyfulpascal.companion.ai.SingingV2Preferences
import com.joyfulpascal.companion.ai.SingingV2Solver
import com.joyfulpascal.companion.ai.SingingVoiceProfileGuard
import com.joyfulpascal.companion.ai.VocalDuetCoachEvaluator
import com.joyfulpascal.companion.ai.VocalDuetCoachFeedback
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.voice.MiyukiSingingController
import java.util.concurrent.atomic.AtomicBoolean
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

data class SingingV2UiState(
  val preferences: SingingV2Preferences = SingingV2Preferences().sanitized(),
  val duetFeedback: VocalDuetCoachFeedback = VocalDuetCoachFeedback(),
  val engineBadge: String = "Offline SVS 2.0 (1v · 0 MB VRAM)"
)

/**
 * ViewModel delegate for Feature #9 (U9) On-Device Neural SVS 2.0, Sequential Squad Harmony,
 * and opt-in RAM-only Live Vocal Duet Coach.
 */
class SingingV2Delegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val singingController: MiyukiSingingController,
  private val onStatusBanner: (String) -> Unit,
  private val isAsmrActiveProvider: () -> Boolean = { false },
  private val isSingingProvider: () -> Boolean = { singingController.uiState.value.isSinging },
  private val onRestartActiveSong: (String) -> Unit = { songId -> singingController.startSinging(songId) }
) {
  companion object {
    private const val DUET_RING_CAPACITY = 640
    private const val MIC_SAMPLE_RATE = 16000
  }

  private val _state = MutableStateFlow(SingingV2UiState())
  val state: StateFlow<SingingV2UiState> = _state.asStateFlow()

  private val hasUserMutated = AtomicBoolean(false)
  private var saveJob: Job? = null
  private val ramGate = Any()
  private val pcmRing = FloatArray(DUET_RING_CAPACITY)
  private val linearScratch = FloatArray(DUET_RING_CAPACITY)
  private var ringWritePos = 0
  private var ringFilled = 0
  private var samplesSinceEval = 0
  private var lastPublishMs = 0L

  init {
    scope.launch(ioDispatcher) {
      val loaded = runCatching { repository.loadSingingV2Preferences().sanitized() }
        .getOrElse { SingingV2Preferences().sanitized() }
      if (!hasUserMutated.get()) {
        applyPreferences(loaded, persist = false, restartIfSinging = false)
      }
    }
  }

  fun setHarmonyVoices(voices: Int) {
    hasUserMutated.set(true)
    val cur = _state.value.preferences
    val next = cur.copy(harmonyVoices = voices.coerceIn(1, 3), updatedAtUtcMs = System.currentTimeMillis()).sanitized()
    applyPreferences(next, persist = true, restartIfSinging = next.harmonyVoices != cur.harmonyVoices)
  }

  fun setHarmonyInterval(interval: SingingHarmonyInterval) {
    hasUserMutated.set(true)
    val cur = _state.value.preferences
    val nextStr = SingingV2Solver.toIntervalString(interval)
    val next = cur.copy(harmonyInterval = nextStr, updatedAtUtcMs = System.currentTimeMillis()).sanitized()
    applyPreferences(next, persist = true, restartIfSinging = next.harmonyVoices >= 2 && next.harmonyInterval != cur.harmonyInterval)
  }

  fun setTimbrePreset(timbre: SingingTimbrePreset) {
    hasUserMutated.set(true)
    val cur = _state.value.preferences
    val nextStr = SingingV2Solver.toTimbreString(timbre)
    val next = cur.copy(timbrePreset = nextStr, updatedAtUtcMs = System.currentTimeMillis()).sanitized()
    applyPreferences(next, persist = true, restartIfSinging = next.timbrePreset != cur.timbrePreset)
  }

  fun setDuetCoachOptIn(enabled: Boolean) {
    hasUserMutated.set(true)
    val cur = _state.value.preferences
    val next = cur.copy(duetCoachOptIn = enabled, updatedAtUtcMs = System.currentTimeMillis()).sanitized()
    if (!enabled) {
      purgeDuetCoachRam()
    }
    applyPreferences(next, persist = true, restartIfSinging = false)
  }

  fun setDuetHarmonyTarget(interval: SingingHarmonyInterval) {
    hasUserMutated.set(true)
    val safe = if (interval == SingingHarmonyInterval.Fifth) SingingHarmonyInterval.Fifth else SingingHarmonyInterval.Third
    val cur = _state.value.preferences
    val next = cur.copy(duetHarmonyTarget = SingingV2Solver.toIntervalString(safe), updatedAtUtcMs = System.currentTimeMillis()).sanitized()
    applyPreferences(next, persist = true, restartIfSinging = false)
  }

  fun setVoiceProfileId(profileId: String): Boolean {
    if (!SingingVoiceProfileGuard.isAuthorizedProfile(profileId)) {
      onStatusBanner("Unauthorized voice profile rejected.")
      return false
    }
    hasUserMutated.set(true)
    val cur = _state.value.preferences
    val next = cur.copy(
      voiceProfileId = SingingVoiceProfileGuard.normalizeAuthorizedProfile(profileId),
      updatedAtUtcMs = System.currentTimeMillis()
    ).sanitized()
    applyPreferences(next, persist = true, restartIfSinging = false)
    return true
  }

  fun onListeningPcmBuffer(pcm16LittleEndian: ByteArray) {
    val prefs = _state.value.preferences
    if (!prefs.duetCoachOptIn || !isSingingProvider()) return
    if (isAsmrActiveProvider()) {
      purgeDuetCoachRam()
      _state.update {
        it.copy(
          duetFeedback = VocalDuetCoachFeedback(
            isActive = false,
            suppressedByAsmr = true,
            coachingCue = "Duet Coach paused during ASMR Rest"
          )
        )
      }
      return
    }
    if (pcm16LittleEndian.size < 4) return

    val sampleCount = pcm16LittleEndian.size / 2
    var evalSnapshot: FloatArray? = null
    synchronized(ramGate) {
      for (i in 0 until sampleCount) {
        val lo = pcm16LittleEndian[i * 2].toInt() and 0xFF
        val hi = pcm16LittleEndian[i * 2 + 1].toInt()
        val s16 = ((hi shl 8) or lo).toShort()
        pcmRing[ringWritePos] = s16.toFloat() / 32768f
        ringWritePos = (ringWritePos + 1) % DUET_RING_CAPACITY
        if (ringFilled < DUET_RING_CAPACITY) ringFilled++
      }
      samplesSinceEval += sampleCount
      val nowMs = System.currentTimeMillis()
      if (ringFilled >= 512 && samplesSinceEval >= 320 && (lastPublishMs == 0L || nowMs - lastPublishMs >= 80L)) {
        samplesSinceEval = 0
        lastPublishMs = nowMs
        val oldest = (ringWritePos - ringFilled + DUET_RING_CAPACITY) % DUET_RING_CAPACITY
        for (i in 0 until ringFilled) {
          linearScratch[i] = pcmRing[(oldest + i) % DUET_RING_CAPACITY]
        }
        evalSnapshot = linearScratch.copyOf(ringFilled)
      }
    }

    val snapshot = evalSnapshot ?: return
    val targetMidi = singingController.activeTargetMidiNote()
    val desiredInt = SingingV2Solver.parseInterval(prefs.duetHarmonyTarget)
    val fb = VocalDuetCoachEvaluator.evaluateDuetFrame(
      monoSamples = snapshot,
      offset = 0,
      length = snapshot.size,
      sampleRate = MIC_SAMPLE_RATE,
      targetMelodyMidi = targetMidi,
      desiredHarmony = desiredInt,
      isAsmrActive = false
    )
    snapshot.fill(0f)

    if (!_state.value.preferences.duetCoachOptIn || !isSingingProvider() || isAsmrActiveProvider()) {
      return
    }
    _state.update { it.copy(duetFeedback = fb) }
  }

  fun purgeDuetCoachRam() {
    synchronized(ramGate) {
      pcmRing.fill(0f)
      linearScratch.fill(0f)
      ringWritePos = 0
      ringFilled = 0
      samplesSinceEval = 0
      lastPublishMs = 0L
    }
    _state.update { it.copy(duetFeedback = VocalDuetCoachFeedback()) }
  }

  fun cancelJobs() {
    saveJob?.cancel()
    saveJob = null
    purgeDuetCoachRam()
  }

  private fun applyPreferences(next: SingingV2Preferences, persist: Boolean, restartIfSinging: Boolean) {
    singingController.updateV2Preferences(next)
    val badge = if (next.harmonyVoices > 1) {
      "Offline SVS 2.0 (${next.harmonyVoices}v ${next.harmonyInterval} · 0 MB VRAM)"
    } else {
      "Offline SVS 2.0 (Solo · ${next.timbrePreset})"
    }
    _state.update { it.copy(preferences = next, engineBadge = badge) }
    if (persist) {
      val prevSave = saveJob
      saveJob = scope.launch(ioDispatcher) {
        prevSave?.join()
        runCatching { repository.saveSingingV2Preferences(next) }
          .onFailure { onStatusBanner("Could not persist Singing V2 settings (encrypted store locked).") }
      }
    }
    if (restartIfSinging && isSingingProvider() && !isAsmrActiveProvider()) {
      onRestartActiveSong(singingController.uiState.value.activeSongId)
    }
  }
}
