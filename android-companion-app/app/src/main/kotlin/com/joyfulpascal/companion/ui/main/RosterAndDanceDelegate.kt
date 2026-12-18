package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.data.CharacterRosterEntry
import com.joyfulpascal.companion.data.CharacterRosterStore
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.ImportedVrmaDance
import com.joyfulpascal.companion.data.RosterStore
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.VrmViewportController
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

/**
 * Focused delegate owning multi-character roster mutations, Group Dance squad orchestration,
 * Dance-With-Me Practice count-in, and Pose-Freeze state for MainScreenViewModel.
 */
internal class RosterAndDanceDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
  private val repository: DataRepository,
  private val viewportController: VrmViewportController,
  private val uiState: MutableStateFlow<CompanionUiState>,
  private val markRosterMutated: () -> Unit,
  private val onSwitchBundledModel: (String) -> Unit,
  private val onSetAvatarRenderStyle: (String) -> Unit,
  private val onSetVrmaDanceSpeed: (Float) -> Unit,
  private val onPlayVrmaDance: (ImportedVrmaDance) -> Unit,
  private val onStopVrmaDance: () -> Unit
) {
  companion object {
    const val CANON_LAG_DEBOUNCE_MS = 200L
  }

  private var dancePracticeJob: Job? = null
  private var saveRosterJob: Job? = null

  fun cancelJobs() {
    dancePracticeJob?.cancel()
    dancePracticeJob = null
    saveRosterJob?.cancel()
    saveRosterJob = null
  }

  private fun persistRosterAsync(updated: CharacterRosterStore, debounceMs: Long = 0L) {
    saveRosterJob?.cancel()
    saveRosterJob = scope.launch(ioDispatcher) {
      if (debounceMs > 0L) {
        delay(debounceMs)
      }
      repository.saveRosterStore(updated)
    }
  }

  fun selectRosterCharacter(characterId: String) {
    markRosterMutated()
    val updated = RosterStore.selectActive(uiState.value.characterRoster, characterId)
    uiState.update { it.copy(characterRoster = updated) }
    syncActiveCharacterToViewport(updated)
    persistRosterAsync(updated)
  }

  fun cloneMixedRosterCharacter(sourceId: String? = null) {
    markRosterMutated()
    val normalizedBefore = RosterStore.sanitizeRosterStore(uiState.value.characterRoster)
    val beforeSize = normalizedBefore.characters.size
    val updated = RosterStore.cloneMixed(normalizedBefore, sourceId)
    uiState.update {
      it.copy(
        characterRoster = updated,
        statusBannerMessage = if (updated.characters.size > beforeSize) {
          "Added mixed-style companion (${updated.characters.size}/${RosterStore.MAX_ROSTER_ANDROID_UI})"
        } else {
          "Mobile Roster Vault cap (${RosterStore.MAX_ROSTER_ANDROID_UI}) reached."
        }
      )
    }
    persistRosterAsync(updated)
  }

  fun cycleRosterCharacterStyle(characterId: String) {
    markRosterMutated()
    val updated = RosterStore.cycleRenderStyle(uiState.value.characterRoster, characterId)
    uiState.update { it.copy(characterRoster = updated) }
    persistRosterAsync(updated)
    val entry = updated.characters.firstOrNull { it.characterId == characterId } ?: return
    if (characterId == updated.activeCharacterId) {
      onSetAvatarRenderStyle(entry.renderStyleMode)
    }
  }

  fun deleteRosterCharacter(characterId: String) {
    markRosterMutated()
    val prevActive = RosterStore.sanitizeRosterStore(uiState.value.characterRoster).activeCharacterId
    val updated = RosterStore.deleteCharacter(uiState.value.characterRoster, characterId)
    uiState.update { it.copy(characterRoster = updated) }
    if (!updated.activeCharacterId.equals(prevActive, ignoreCase = true)) {
      syncActiveCharacterToViewport(updated)
    }
    persistRosterAsync(updated)
  }

  private fun syncActiveCharacterToViewport(roster: CharacterRosterStore) {
    val selected = roster.characters.firstOrNull { it.characterId == roster.activeCharacterId } ?: return
    val leaf = selected.vrmPath.trim().substringAfterLast('/').substringAfterLast('\\')
    val bundledSource = when {
      leaf.equals(DataRepository.DEFAULT_BUNDLED_MODEL, ignoreCase = true) -> DataRepository.DEFAULT_BUNDLED_MODEL
      leaf.equals(DataRepository.MOBILE_V2_BUNDLED_MODEL, ignoreCase = true) -> DataRepository.MOBILE_V2_BUNDLED_MODEL
      else -> null
    }
    if (bundledSource != null && bundledSource != uiState.value.settings.activeModelSource) {
      onSwitchBundledModel(bundledSource)
    }
    val targetStyle = MiyukiBridgeScriptBuilder.normalizeRenderStyle(selected.renderStyleMode)
    if (targetStyle != uiState.value.settings.avatarRenderStyle) {
      onSetAvatarRenderStyle(targetStyle)
    }
  }

  fun toggleRosterSquadMember(characterId: String) {
    markRosterMutated()
    val updated = RosterStore.toggleSquadMember(uiState.value.characterRoster, characterId)
    uiState.update { it.copy(characterRoster = updated) }
    persistRosterAsync(updated)
  }

  fun setGroupSquadCount(count: Int) {
    markRosterMutated()
    val safeCount = count.coerceIn(2, RosterStore.MAX_MOBILE_LAUNCH_SQUAD)
    val updated = RosterStore.updateGroupConfig(uiState.value.characterRoster) { it.copy(squadCount = safeCount) }
    uiState.update { it.copy(characterRoster = updated) }
    persistRosterAsync(updated)
    if (uiState.value.isGroupDanceActive) {
      startGroupDance()
    }
  }

  fun setGroupFormation(formation: String) {
    markRosterMutated()
    val clean = MiyukiBridgeScriptBuilder.normalizeGroupFormation(formation)
    val updated = RosterStore.updateGroupConfig(uiState.value.characterRoster) { it.copy(formation = clean) }
    uiState.update { it.copy(characterRoster = updated) }
    viewportController.setGroupFormation(clean)
    persistRosterAsync(updated)
  }

  fun setGroupSyncPattern(
    pattern: String,
    canonBeatLag: Float = uiState.value.characterRoster.groupConfig.canonBeatLag
  ) {
    applyGroupSyncPattern(pattern, canonBeatLag, debounceMs = 0L)
  }

  fun setGroupCanonBeatLag(lag: Float) {
    applyGroupSyncPattern(
      pattern = uiState.value.characterRoster.groupConfig.syncPattern,
      canonBeatLag = lag,
      debounceMs = CANON_LAG_DEBOUNCE_MS
    )
  }

  private fun applyGroupSyncPattern(pattern: String, canonBeatLag: Float, debounceMs: Long) {
    markRosterMutated()
    val cleanPattern = MiyukiBridgeScriptBuilder.normalizeGroupSyncPattern(pattern)
    val safeLag = if (canonBeatLag.isFinite()) canonBeatLag.coerceIn(0f, 2.0f) else 0.5f
    val updated = RosterStore.updateGroupConfig(uiState.value.characterRoster) {
      it.copy(syncPattern = cleanPattern, canonBeatLag = safeLag)
    }
    uiState.update { it.copy(characterRoster = updated) }
    viewportController.setGroupSyncPattern(cleanPattern, safeLag)
    persistRosterAsync(updated, debounceMs = debounceMs)
  }

  fun startGroupDance() {
    val roster = uiState.value.characterRoster
    val cfg = roster.groupConfig
    val targetCount = cfg.squadCount.coerceIn(2, RosterStore.MAX_MOBILE_LAUNCH_SQUAD)
    val byId = roster.characters.associateBy { it.characterId }
    val ordered = ArrayList<CharacterRosterEntry>(targetCount)
    for (id in cfg.rosterMemberIds) {
      val m = byId[id]
      if (m != null && ordered.none { it.characterId == m.characterId }) {
        ordered.add(m)
      }
      if (ordered.size >= targetCount) break
    }
    for (m in roster.characters) {
      if (ordered.size >= targetCount) break
      if (ordered.none { it.characterId == m.characterId }) ordered.add(m)
    }
    while (ordered.size < targetCount) {
      val idx = ordered.size + 1
      ordered.add(
        CharacterRosterEntry(
          characterId = "backup_$idx",
          displayName = "Dancer #$idx",
          vrmPath = DataRepository.MOBILE_V2_BUNDLED_MODEL,
          renderStyleMode = "SemiRealisticPBR",
          heightScale = 1.0f
        )
      )
    }
    val payloadArray = JsonArray(
      ordered.map { m ->
        buildJsonObject {
          put("characterId", m.characterId)
          put("displayName", m.displayName)
          put("vrmUrl", RosterStore.resolveWebViewVrmUrl(m.vrmPath))
          put("renderStyleMode", m.renderStyleMode)
          put("heightScale", m.heightScale)
        }
      }
    )
    val formation = MiyukiBridgeScriptBuilder.normalizeGroupFormation(cfg.formation)
    val syncPattern = MiyukiBridgeScriptBuilder.normalizeGroupSyncPattern(cfg.syncPattern)
    val safeLag = if (cfg.canonBeatLag.isFinite()) cfg.canonBeatLag.coerceIn(0f, 2.0f) else 0.5f
    viewportController.setGroupFormation(formation)
    viewportController.setGroupSyncPattern(syncPattern, safeLag)
    viewportController.setGroupDanceSquad(payloadArray.toString())
    uiState.update {
      it.copy(
        isGroupDanceActive = true,
        statusBannerMessage = "Group Dance started (${ordered.size} dancers • $formation • $syncPattern)"
      )
    }
  }

  fun stopGroupDance() {
    viewportController.stopGroupDance()
    uiState.update { it.copy(isGroupDanceActive = false) }
  }

  fun setDanceMirror(mirrored: Boolean) {
    uiState.update { it.copy(isDanceMirrored = mirrored) }
    viewportController.setDanceMirror(mirrored)
  }

  fun setPracticeTempo(tempo: Float) {
    val clamped = if (tempo.isFinite()) tempo.coerceIn(0.25f, 2.0f) else 1.0f
    onSetVrmaDanceSpeed(clamped)
  }

  fun startDancePractice(countInStepMs: Long = 500L) {
    dancePracticeJob?.cancel()
    val state = uiState.value
    if (state.isGroupDanceActive) {
      stopGroupDance()
    }
    if (state.isPoseFrozen) {
      setPoseFrozen(false)
    }
    viewportController.setDanceMirror(state.isDanceMirrored)
    viewportController.setVrmaDanceSpeed(state.vrmaDanceSpeed)
    dancePracticeJob = scope.launch {
      val beats = listOf("4", "3", "2", "1")
      for (beat in beats) {
        uiState.update { it.copy(danceCountInLabel = beat, isDancePracticeActive = false) }
        delay(countInStepMs.coerceAtLeast(1L))
      }
      uiState.update { it.copy(danceCountInLabel = "GO!", isDancePracticeActive = true) }
      val current = uiState.value
      val selectedDance = current.importedVrmaDances.firstOrNull { it.id == current.activeVrmaDanceId }
      if (selectedDance != null) {
        onPlayVrmaDance(selectedDance)
      } else {
        viewportController.setSoloPracticeDance(true)
      }
      delay((countInStepMs * 0.8f).toLong().coerceAtLeast(1L))
      uiState.update { it.copy(danceCountInLabel = null) }
    }
  }

  fun stopDancePractice() {
    dancePracticeJob?.cancel()
    dancePracticeJob = null
    viewportController.setSoloPracticeDance(false)
    if (uiState.value.isVrmaDancePlaying) {
      onStopVrmaDance()
    }
    uiState.update {
      it.copy(
        isDancePracticeActive = false,
        danceCountInLabel = null
      )
    }
  }

  fun setPoseFrozen(frozen: Boolean) {
    uiState.update { it.copy(isPoseFrozen = frozen) }
    viewportController.setPoseFrozen(frozen)
  }
}
