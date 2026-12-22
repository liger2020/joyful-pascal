package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.CircadianRoutineSlot
import com.joyfulpascal.companion.ai.CompanionBondAndRoutineEngine
import com.joyfulpascal.companion.ai.MiyukiStoryEngine
import com.joyfulpascal.companion.data.CompanionBondState
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

/**
 * Modular ViewModel delegate owning Miyuki's living mood, circadian routine slot,
 * bond XP/level progression, voice prosody sync, and Bond Story gating on Android.
 */
internal class CompanionBondDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val voiceManager: VoiceAndLipSyncManager,
  private val uiState: MutableStateFlow<CompanionUiState>
) {
  fun hydrateFromDisk(savedBond: CompanionBondState): Pair<CompanionBondState, CircadianRoutineSlot> {
    val safe = CompanionBondAndRoutineEngine.reconcileMilestoneRewards(savedBond)
    val slot = resolveSlot(safe)
    applyProsody(safe)
    return safe to slot
  }

  fun formatLlmContextLine(): String =
    CompanionBondAndRoutineEngine.formatLlmContextLine(uiState.value.bondState)

  fun recordInteraction(interactionKind: String, xpOverride: Int? = null) {
    val updated = CompanionBondAndRoutineEngine.applyInteractionBoost(
      current = uiState.value.bondState,
      interactionKind = interactionKind,
      xpOverride = xpOverride
    )
    applyAndPersist(updated)
  }

  fun cycleRoutineOverride() {
    val updated = CompanionBondAndRoutineEngine.cycleRoutineOverride(uiState.value.bondState)
    applyAndPersist(updated)
  }

  fun applySyncedBondState(mergedBond: CompanionBondState?): Pair<CompanionBondState, CircadianRoutineSlot> {
    val safe = CompanionBondAndRoutineEngine.reconcileMilestoneRewards(
      mergedBond ?: repository.loadCompanionBondState()
    )
    val slot = resolveSlot(safe)
    applyProsody(safe)
    return safe to slot
  }

  fun checkStoryUnlockedOrNotify(storyEngine: MiyukiStoryEngine, episodeId: String): Boolean {
    val bond = uiState.value.bondState
    if (storyEngine.isEpisodeUnlocked(episodeId, bond)) return true
    val ep = storyEngine.episodes.firstOrNull { it.episodeId == episodeId.trim() }
    val reqLv = ep?.requiredBondLevel ?: 2
    uiState.update {
      it.copy(statusBannerMessage = "Bond Lv.$reqLv unlocks \"${ep?.title ?: episodeId}\" (all default stories stay unlocked at Lv.1!).")
    }
    return false
  }

  private fun applyAndPersist(updated: CompanionBondState) {
    val safe = CompanionBondAndRoutineEngine.reconcileMilestoneRewards(updated)
    val slot = resolveSlot(safe)
    applyProsody(safe)
    uiState.update { it.copy(bondState = safe, activeRoutineSlot = slot) }
    scope.launch(ioDispatcher) { repository.saveCompanionBondState(safe) }
  }

  private fun resolveSlot(state: CompanionBondState): CircadianRoutineSlot =
    CompanionBondAndRoutineEngine.resolveSlot(
      overrideMode = CompanionBondAndRoutineEngine.parseRoutineOverride(state.routineOverride)
    )

  private fun applyProsody(state: CompanionBondState) {
    voiceManager.setCompanionMoodProsody(
      CompanionBondAndRoutineEngine.parseMood(state.mood),
      state.energy01
    )
  }
}
