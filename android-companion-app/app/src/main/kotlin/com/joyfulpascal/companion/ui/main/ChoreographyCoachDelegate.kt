package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.camera.ChoreographyCoachEngine
import com.joyfulpascal.companion.camera.ChoreographyCoachJudgment
import com.joyfulpascal.companion.camera.ChoreographyCoachLimbGroup
import com.joyfulpascal.companion.camera.CoachQuaternion
import com.joyfulpascal.companion.camera.LiveMirrorPoseSample
import com.joyfulpascal.companion.data.ChoreographyCoachRecord
import com.joyfulpascal.companion.data.ChoreographyCoachState
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.sensors.HapticPulseKind
import com.joyfulpascal.companion.sensors.PixelHapticsFeedback
import kotlin.math.floor
import kotlin.math.max
import kotlin.math.roundToInt
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

data class ChoreographyCoachUiState(
  val isActive: Boolean = false,
  val routineId: String = ChoreographyCoachEngine.ROUTINE_CRYSTAL_IDOL,
  val routineDisplayName: String = "Crystal Idol Step",
  val totalScore: Int = 0,
  val currentCombo: Int = 0,
  val maxCombo: Int = 0,
  val liveSimilarity01: Float = 0f,
  val sessionAccuracy01: Float = 0f,
  val lastJudgment: ChoreographyCoachJudgment = ChoreographyCoachJudgment.NONE,
  val weakestLimb: ChoreographyCoachLimbGroup = ChoreographyCoachLimbGroup.NONE,
  val coachingHint: String = "Enable Showdown Coach during Dance Practice!",
  val scoredBeats: Int = 0,
  val perfectCount: Int = 0,
  val greatCount: Int = 0,
  val goodCount: Int = 0,
  val missCount: Int = 0,
  val latencyOffsetMs: Int = 0,
  val bestScoreForRoutine: Int = 0,
  val persistedState: ChoreographyCoachState = ChoreographyCoachState.createDefault()
)

/**
 * Thread-safe ViewModel collaborator for Roadmap #18 (C7) Android Portable Choreography Coach & Rhythm Showdown.
 * All session state transitions and RAM-only scratch buffers are serialized under [sessionLock] with a
 * monotonic [sessionGeneration] token so Camera2 background frames can never race with UI lifecycle teardown,
 * resurrect prior-session scores, or double-commit Bond XP.
 */
class ChoreographyCoachDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val haptics: PixelHapticsFeedback,
  private val isHapticsEnabled: () -> Boolean,
  private val isArDeskActive: () -> Boolean,
  private val isSevereThermal: () -> Boolean,
  private val isMirrored: () -> Boolean,
  private val activeTempoScale: () -> Float,
  private val onApplyCompanionReaction: (emotion: String, gesture: String, durationSec: Float, banner: String?) -> Unit,
  private val onRecordBondInteraction: (kind: String, xpOverride: Int?) -> Unit,
  private val onStatusBanner: (String) -> Unit,
  private val onBeforeStartShowdown: () -> Unit = {},
  private val clockMs: () -> Long = { System.currentTimeMillis() }
) {
  private val sessionLock = Any()
  private val _state = MutableStateFlow(ChoreographyCoachUiState())
  val state: StateFlow<ChoreographyCoachUiState> = _state.asStateFlow()

  private val userPoseScratch = LinkedHashMap<String, CoachQuaternion>(12)
  private val refPoseScratch = LinkedHashMap<String, CoachQuaternion>(12)

  private var sessionGeneration: Long = 0L
  private var firstSampleTimestampMs: Long = Long.MIN_VALUE
  private var lastScoredBeatIndex: Int = Int.MIN_VALUE
  private var lastScoredBeatFloat: Float = -999f
  private var hasHydrated: Boolean = false

  fun hydrateFromStorage() {
    scope.launch(ioDispatcher) {
      val loaded = repository.loadChoreographyCoachState()
      synchronized(sessionLock) {
        if (!hasHydrated) {
          hasHydrated = true
          applyPersistedStateLocked(loaded)
        }
      }
    }
  }

  fun applySyncedState(synced: ChoreographyCoachState?) {
    if (synced == null) return
    val clean = ChoreographyCoachState.sanitize(synced)
    synchronized(sessionLock) {
      hasHydrated = true
      applyPersistedStateLocked(clean)
    }
  }

  fun adjustLatencyOffsetMs(deltaMs: Int) {
    val updated: ChoreographyCoachState? = synchronized(sessionLock) {
      val current = _state.value.persistedState
      val nextOffset = ChoreographyCoachEngine.clampLatencyOffsetMs(current.latencyOffsetMs + deltaMs)
      if (nextOffset == current.latencyOffsetMs) return@synchronized null
      val next = ChoreographyCoachState.sanitize(
        current.copy(latencyOffsetMs = nextOffset, updatedAtUtcMs = clockMs())
      )
      applyPersistedStateLocked(next)
      next
    }
    if (updated != null) {
      scope.launch(ioDispatcher) {
        repository.saveChoreographyCoachState(updated)
      }
    }
  }

  fun startShowdown(routineId: String = ChoreographyCoachEngine.ROUTINE_CRYSTAL_IDOL): Boolean {
    if (isSevereThermal()) {
      dispatchBanner("Severe thermal tier active: Showdown Coach paused to protect Pixel headroom.")
      return false
    }
    if (isArDeskActive()) {
      dispatchBanner("Exit AR Desk Mode before starting front-camera Showdown Coach.")
      return false
    }

    // Mutually exclude LivePracticeMirror so Miyuki stays on the visible reference choreography
    onBeforeStartShowdown()

    val cleanId = routineId.trim().ifEmpty { ChoreographyCoachEngine.ROUTINE_CRYSTAL_IDOL }
    val displayName = ChoreographyCoachEngine.formatRoutineDisplayName(cleanId)

    synchronized(sessionLock) {
      val cur = _state.value
      val bestForRoutine = cur.persistedState.records
        .firstOrNull { it.routineId.equals(cleanId, ignoreCase = true) }
        ?.bestScore ?: 0

      sessionGeneration++
      firstSampleTimestampMs = Long.MIN_VALUE
      lastScoredBeatIndex = Int.MIN_VALUE
      lastScoredBeatFloat = -999f

      _state.value = cur.copy(
        isActive = true,
        routineId = cleanId,
        routineDisplayName = displayName,
        totalScore = 0,
        currentCombo = 0,
        maxCombo = 0,
        liveSimilarity01 = 0f,
        sessionAccuracy01 = 0f,
        lastJudgment = ChoreographyCoachJudgment.NONE,
        weakestLimb = ChoreographyCoachLimbGroup.NONE,
        coachingHint = "Dance with Miyuki! Match her arms and torso on each beat.",
        scoredBeats = 0,
        perfectCount = 0,
        greatCount = 0,
        goodCount = 0,
        missCount = 0,
        bestScoreForRoutine = bestForRoutine
      )
    }

    haptics.play(HapticPulseKind.TICK, isHapticsEnabled())
    dispatchBanner("Showdown Coach active (100% RAM-only, zero camera frames saved).")
    return true
  }

  fun stopShowdown(commitResults: Boolean = true) {
    data class CommitEffect(
      val persisted: ChoreographyCoachState,
      val xp: Int,
      val summaryBanner: String
    )

    val effect: CommitEffect? = synchronized(sessionLock) {
      val cur = _state.value
      if (!cur.isActive) return@synchronized null

      sessionGeneration++
      firstSampleTimestampMs = Long.MIN_VALUE
      lastScoredBeatIndex = Int.MIN_VALUE
      lastScoredBeatFloat = -999f

      val totalBeats = cur.perfectCount + cur.greatCount + cur.goodCount + cur.missCount
      val accuracy = ChoreographyCoachEngine.computeSessionAccuracy01(
        cur.perfectCount, cur.greatCount, cur.goodCount, cur.missCount
      )
      var updatedPersisted = cur.persistedState
      var commitEffect: CommitEffect? = null

      if (commitResults && totalBeats > 0) {
        val nowMs = clockMs()
        val updatedRecords = cur.persistedState.records.toMutableList()
        val existingIdx = updatedRecords.indexOfFirst { it.routineId.equals(cur.routineId, ignoreCase = true) }
        if (existingIdx >= 0) {
          val prev = updatedRecords[existingIdx]
          updatedRecords[existingIdx] = prev.copy(
            routineDisplayName = cur.routineDisplayName,
            bestScore = max(prev.bestScore, cur.totalScore),
            bestAccuracy01 = max(prev.bestAccuracy01, accuracy),
            bestMaxCombo = max(prev.bestMaxCombo, cur.maxCombo),
            sessionsCompleted = (prev.sessionsCompleted + 1).coerceAtMost(1_000_000),
            lastPlayedAtUtcMs = nowMs,
            updatedAtUtcMs = nowMs
          )
        } else {
          updatedRecords.add(
            ChoreographyCoachRecord(
              routineId = cur.routineId,
              routineDisplayName = cur.routineDisplayName,
              bestScore = cur.totalScore,
              bestAccuracy01 = accuracy,
              bestMaxCombo = cur.maxCombo,
              sessionsCompleted = 1,
              lastPlayedAtUtcMs = nowMs,
              updatedAtUtcMs = nowMs
            )
          )
        }

        updatedPersisted = ChoreographyCoachState.sanitize(
          cur.persistedState.copy(
            totalSessionsCompleted = (cur.persistedState.totalSessionsCompleted + 1).coerceAtMost(1_000_000),
            totalPerfectBeats = (cur.persistedState.totalPerfectBeats + cur.perfectCount).coerceAtMost(10_000_000),
            records = updatedRecords,
            updatedAtUtcMs = nowMs
          )
        )

        val xp = ChoreographyCoachEngine.computeBondXpPayout(cur.totalScore, cur.maxCombo, accuracy, totalBeats)
        val pct = (accuracy * 100f).roundToInt()
        val banner = "Showdown done! ${cur.totalScore} pts • $pct% • Max x${cur.maxCombo} (+$xp Bond XP)"
        commitEffect = CommitEffect(updatedPersisted, xp, banner)
      }

      val bestAfter = updatedPersisted.records
        .firstOrNull { it.routineId.equals(cur.routineId, ignoreCase = true) }
        ?.bestScore ?: cur.bestScoreForRoutine

      _state.value = cur.copy(
        isActive = false,
        bestScoreForRoutine = bestAfter,
        persistedState = updatedPersisted
      )
      commitEffect
    }

    if (effect != null) {
      scope.launch(ioDispatcher) {
        repository.saveChoreographyCoachState(effect.persisted)
      }
      scope.launch {
        if (effect.xp > 0) {
          onRecordBondInteraction("choreography_coach", effect.xp)
        }
        onStatusBanner(effect.summaryBanner)
      }
    }
  }

  /**
   * Thread-safe RAM-only pose scoring called from Camera2 background handler or unit tests.
   * Zero JSON parsing, zero WebView traffic, zero disk frames.
   */
  fun onLivePoseSample(sample: LiveMirrorPoseSample) {
    if (isSevereThermal() || isArDeskActive()) {
      val hadBeats = synchronized(sessionLock) { _state.value.isActive && _state.value.scoredBeats > 0 }
      stopShowdown(commitResults = hadBeats)
      return
    }

    var hapticToPlay: HapticPulseKind? = null
    var streakBanner: String? = null

    synchronized(sessionLock) {
      val cur = _state.value
      if (!cur.isActive) return

      if (firstSampleTimestampMs == Long.MIN_VALUE) {
        firstSampleTimestampMs = sample.timestampMs
      }
      val elapsedSec = max(0f, (sample.timestampMs - firstSampleTimestampMs).coerceAtLeast(0L) / 1000f)
      val tempo = activeTempoScale().coerceIn(0.5f, 1.25f)
      val bpm = 120f * tempo
      val rawBeatFloat = elapsedSec * (bpm / 60f)
      val effectiveBeat = ChoreographyCoachEngine.applyLatencyOffsetToBeat(
        rawBeatFloat, bpm, cur.latencyOffsetMs
      )
      val beatIdx = floor(effectiveBeat).toInt()

      ChoreographyCoachEngine.sampleToUpperBodyMap(sample, isMirrored(), userPoseScratch)
      ChoreographyCoachEngine.sampleBuiltInBeatReferencePose(cur.routineId, max(0, beatIdx), refPoseScratch)

      val eval = ChoreographyCoachEngine.evaluateUpperBodyPose(userPoseScratch, refPoseScratch)
      val beatWrapped = effectiveBeat < lastScoredBeatFloat - 0.5f

      if (beatIdx >= 1 && (beatIdx != lastScoredBeatIndex || beatWrapped)) {
        lastScoredBeatIndex = beatIdx
        lastScoredBeatFloat = effectiveBeat

        var p = cur.perfectCount
        var g = cur.greatCount
        var ok = cur.goodCount
        var m = cur.missCount
        val nextCombo = when (eval.judgment) {
          ChoreographyCoachJudgment.PERFECT -> { p++; cur.currentCombo + 1 }
          ChoreographyCoachJudgment.GREAT -> { g++; cur.currentCombo + 1 }
          ChoreographyCoachJudgment.GOOD -> { ok++; cur.currentCombo + 1 }
          else -> { m++; 0 }
        }
        val nextMaxCombo = max(cur.maxCombo, nextCombo)
        val delta = ChoreographyCoachEngine.computeScoreDelta(eval.judgment, nextCombo)
        val nextScore = cur.totalScore + delta
        val acc = ChoreographyCoachEngine.computeSessionAccuracy01(p, g, ok, m)

        if (eval.judgment == ChoreographyCoachJudgment.PERFECT) {
          hapticToPlay = if (nextCombo >= ChoreographyCoachEngine.COMBO_TIER_1_THRESHOLD) {
            HapticPulseKind.DOUBLE_CLICK
          } else {
            HapticPulseKind.TICK
          }
          if (nextCombo == ChoreographyCoachEngine.COMBO_TIER_1_THRESHOLD ||
            nextCombo == ChoreographyCoachEngine.COMBO_TIER_2_THRESHOLD ||
            nextCombo == ChoreographyCoachEngine.COMBO_TIER_3_THRESHOLD
          ) {
            streakBanner = "Showdown x$nextCombo streak! Miyuki cheers you on!"
          }
        }

        _state.value = cur.copy(
          totalScore = nextScore,
          currentCombo = nextCombo,
          maxCombo = nextMaxCombo,
          liveSimilarity01 = eval.similarity01,
          sessionAccuracy01 = acc,
          lastJudgment = eval.judgment,
          weakestLimb = eval.weakestLimb,
          coachingHint = eval.coachingHint,
          scoredBeats = p + g + ok + m,
          perfectCount = p,
          greatCount = g,
          goodCount = ok,
          missCount = m,
          bestScoreForRoutine = max(cur.bestScoreForRoutine, nextScore)
        )
      } else {
        _state.value = cur.copy(
          liveSimilarity01 = eval.similarity01,
          coachingHint = eval.coachingHint
        )
      }
    }

    if (hapticToPlay != null) {
      haptics.play(hapticToPlay, isHapticsEnabled())
    }
    if (streakBanner != null) {
      val msg = streakBanner
      scope.launch {
        onApplyCompanionReaction("happy", "", 0f, msg)
      }
    }
  }

  fun onHostPaused() {
    stopShowdown(commitResults = false)
  }

  fun onCameraError() {
    stopShowdown(commitResults = false)
  }

  fun onThermalTierChanged(tierWireToken: String) {
    if (tierWireToken.equals("severe", ignoreCase = true)) {
      val wasActive = synchronized(sessionLock) { _state.value.isActive }
      if (wasActive) {
        val hadBeats = synchronized(sessionLock) { _state.value.scoredBeats > 0 }
        stopShowdown(commitResults = hadBeats)
        dispatchBanner("Severe thermal tier: Showdown Coach paused (RAM cleared).")
      }
    }
  }

  fun onArDeskModeChanged(isArDesk: Boolean) {
    if (isArDesk) {
      val hadBeats = synchronized(sessionLock) { _state.value.isActive && _state.value.scoredBeats > 0 }
      stopShowdown(commitResults = hadBeats)
    }
  }

  private fun applyPersistedStateLocked(persisted: ChoreographyCoachState) {
    val cur = _state.value
    val best = persisted.records
      .firstOrNull { it.routineId.equals(cur.routineId, ignoreCase = true) }
      ?.bestScore ?: 0
    _state.value = cur.copy(
      latencyOffsetMs = persisted.latencyOffsetMs,
      bestScoreForRoutine = max(best, if (cur.isActive) cur.bestScoreForRoutine else 0),
      persistedState = persisted
    )
  }

  private fun dispatchBanner(msg: String) {
    scope.launch {
      onStatusBanner(msg)
    }
  }
}
