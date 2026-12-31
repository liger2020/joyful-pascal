package com.joyfulpascal.companion.ui.main

import android.app.Application
import android.net.Uri
import com.joyfulpascal.companion.ai.MiyukiStoryEngine
import com.joyfulpascal.companion.ai.StoryBeatPresentation
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.ImportedVrmaDance
import com.joyfulpascal.companion.ui.components.ThermalPerformanceMonitor
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.voice.MiyukiSingingController
import com.joyfulpascal.companion.voice.MiyukiSoundscapeEngine
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager
import com.joyfulpascal.companion.widget.MiyukiQuickWidgetProvider
import com.joyfulpascal.companion.widget.WidgetCompanionSummary
import com.joyfulpascal.companion.widget.WidgetSummaryCache
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/**
 * Extracted ViewModel collaborator owning Story presentation/choices, VRMA dance import/playback,
 * Android quick-widget routing & summary sync, and F8 Eco Longevity + SQLite WAL checkpoint triggers.
 * Keeps [MainScreenViewModel] cleanly below its strict line-budget cap.
 */
internal class AudioVoiceAndWidgetDelegate(
  private val application: Application,
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val viewportController: VrmViewportController,
  private val storyEngine: MiyukiStoryEngine,
  private val soundscapeEngine: MiyukiSoundscapeEngine,
  private val singingController: MiyukiSingingController,
  private val voiceManager: VoiceAndLipSyncManager,
  private val thermalMonitor: ThermalPerformanceMonitor,
  private val bondDelegate: CompanionBondDelegate,
  private val interactivePlay: InteractivePlayDelegate,
  private val photoWall: LivingPhotoWallDelegate,
  private val debate: SocraticDebateDelegate,
  private val scrapbook: LivingScrapbookDelegate,
  private val uiState: MutableStateFlow<CompanionUiState>,
  private val isDanceHigherPriority: () -> Boolean,
  private val cancelCozyActivities: () -> Unit,
  private val onSetEmotion: (String) -> Unit,
  private val onSetGesture: (String, Float) -> Unit,
  private val onSetCameraPreset: (String) -> Unit,
  private val onSetActivity: (String) -> Unit,
  private val onSendMessage: (String) -> Unit,
  private val onToggleVoiceListening: () -> Unit,
  private val onToggleSoundscapePlayPause: () -> Unit,
  private val onSetStudioSheetOpen: (Boolean, Int) -> Unit,
  private val onYieldBilingualTheater: (String) -> Unit = {}
) {

  @Volatile private var hasUserToggledEco: Boolean = false

  fun setEcoLongevityMode(enabled: Boolean) {
    hasUserToggledEco = true
    uiState.update {
      it.copy(
        ecoLongevityEnabled = enabled,
        statusBannerMessage = if (enabled) {
          "Eco Longevity Mode enabled (45 FPS / adaptive SpringBone & splat cadence)."
        } else {
          "Eco Longevity Mode disabled (Full adaptive performance)."
        }
      )
    }
    thermalMonitor.setEcoLongevityEnabled(enabled)
    scope.launch(ioDispatcher) {
      repository.saveEcoLongevityEnabled(enabled)
    }
  }

  fun hydrateEcoLongevityMode(enabled: Boolean) {
    if (hasUserToggledEco) return
    uiState.update { it.copy(ecoLongevityEnabled = enabled) }
    thermalMonitor.setEcoLongevityEnabled(enabled)
  }

  fun checkpointWalOnBackground() {
    scope.launch(ioDispatcher) {
      repository.checkpointDatabaseWal("PASSIVE")
    }
  }

  fun startStoryEpisode(episodeId: String) {
    if (isDanceHigherPriority()) return
    if (bondDelegate.checkStoryUnlockedOrNotify(storyEngine, episodeId)) {
      storyEngine.startEpisodeWithBondCheck(episodeId, uiState.value.bondState)?.let(::applyStoryPresentation)
    }
  }

  fun startTimeOfDayStory() {
    if (isDanceHigherPriority()) return
    val presentation = storyEngine.startTimeOfDayEpisode() ?: return
    applyStoryPresentation(presentation)
  }

  fun startOrResumeResearchArc() {
    if (isDanceHigherPriority()) return
    val presentation = storyEngine.startOrResumeStoryArc() ?: return
    applyStoryPresentation(presentation)
  }

  fun selectStoryChoice(choiceIndex: Int) {
    val state = uiState.value
    val outcome = storyEngine.selectChoice(
      choiceIndex = choiceIndex,
      settings = state.settings,
      memoryBlocks = state.memoryBlocks,
      pinnedMemories = state.pinnedMemories,
      dailyFocusHistory = state.dailyFocusHistory,
      redactedMemoryIds = scrapbook.redactedMemoryIdsSnapshot()
    ) ?: return

    onSetEmotion(outcome.reactionEmotion)
    onSetGesture(outcome.reactionGesture, 2.6f)
    outcome.reactionCameraPreset?.let(onSetCameraPreset)
    outcome.reactionActivity?.let(onSetActivity)

    outcome.presentation?.let(::applyStoryPresentation)
    outcome.continuation?.let { cont ->
      onSendMessage(cont.enrichedPrompt)
    }
  }

  fun dismissStory() {
    storyEngine.dismissStory()
    scrapbook.storyPriorStagePreset?.let {
      scrapbook.storyPriorStagePreset = null
      viewportController.setRoomStage(it)
    }
    scrapbook.storyPriorSoundscape?.let {
      scrapbook.storyPriorSoundscape = null
      soundscapeEngine.updateSettings(it, persist = false)
    }
    if (scrapbook.storyTransientWallArtApplied) {
      scrapbook.storyTransientWallArtApplied = false
      photoWall.reapplyVisualsToViewport()
    }
  }

  fun applyStoryPresentation(presentation: StoryBeatPresentation) {
    interactivePlay.clearTransientPlayForHigherPriority()
    cancelCozyActivities()
    debate.yieldForHigherPriority("Debate paused for Story episode.")
    onYieldBilingualTheater("Theater paused for Story episode.")
    onSetEmotion(presentation.emotion)
    onSetGesture(presentation.gesture, 3.0f)
    presentation.cameraPreset?.let(onSetCameraPreset)
    presentation.activity?.let(onSetActivity)
    if (!presentation.isAsmrWhisper) {
      presentation.stagePreset?.takeIf { it.isNotBlank() }?.let {
        scrapbook.storyPriorStagePreset = scrapbook.storyPriorStagePreset ?: uiState.value.settings.backdropPreset
        viewportController.setRoomStage(it)
      }
    }
    presentation.photoEntryId?.takeIf { it.isNotBlank() }?.let {
      scrapbook.storyTransientWallArtApplied = true
      photoWall.previewPhotoOnDeskTransient(it)
    }
    presentation.soundscapeTrackId?.takeIf { it.isNotBlank() }?.let {
      scrapbook.storyPriorSoundscape = scrapbook.storyPriorSoundscape ?: soundscapeEngine.uiState.value.settings
      soundscapeEngine.selectTrack(it, autoPlay = true, persist = false)
    }

    val settings = uiState.value.settings
    if (settings.ttsEnabled && presentation.englishLine.isNotBlank()) {
      singingController.stopSinging()
      val rate = if (presentation.isAsmrWhisper) (settings.speechRate * 0.90f).coerceIn(0.6f, 1.4f) else settings.speechRate
      val pitch = if (presentation.isAsmrWhisper) (settings.speechPitch * 0.96f).coerceIn(0.6f, 1.4f) else settings.speechPitch
      voiceManager.speak(presentation.englishLine, rate = rate, pitch = pitch)
    }
  }

  fun importVrmaDanceFromUri(uri: Uri) {
    scope.launch {
      val imported = withContext(ioDispatcher) { repository.importVrmaDance(uri) }
      if (imported == null) {
        uiState.update {
          it.copy(statusBannerMessage = "Invalid .vrma file (missing VRMC_vrm_animation or >32MB).")
        }
        return@launch
      }
      val (dance, _) = imported
      val list = withContext(ioDispatcher) { repository.loadImportedVrmaDances() }
      uiState.update {
        it.copy(
          importedVrmaDances = list,
          statusBannerMessage = "Imported dance '${dance.displayName}'"
        )
      }
      playVrmaDance(dance)
    }
  }

  fun playVrmaDance(dance: ImportedVrmaDance) {
    dismissStory()
    interactivePlay.clearTransientPlayForHigherPriority()
    cancelCozyActivities()
    debate.yieldForHigherPriority("Debate paused for dance.")
    onYieldBilingualTheater("Theater paused for dance.")
    val url = repository.buildCustomDanceUrl(dance.fileName)
    val speed = uiState.value.vrmaDanceSpeed.coerceIn(0.25f, 2.0f)
    viewportController.setVrmaDanceSpeed(speed)
    viewportController.loadVrmaDance(url, dance.displayName, loop = true)
    uiState.update {
      it.copy(
        activeVrmaDanceId = dance.id,
        activeVrmaDanceName = dance.displayName,
        isVrmaDancePlaying = true
      )
    }
  }

  fun stopVrmaDance() {
    viewportController.stopVrmaDance()
    uiState.update { it.copy(isVrmaDancePlaying = false) }
  }

  fun setVrmaDanceSpeed(speed: Float) {
    val clamped = if (speed.isFinite()) speed.coerceIn(0.25f, 2.0f) else 1.0f
    viewportController.setVrmaDanceSpeed(clamped)
    uiState.update { it.copy(vrmaDanceSpeed = clamped) }
  }

  fun deleteVrmaDance(dance: ImportedVrmaDance) {
    if (uiState.value.activeVrmaDanceId == dance.id && uiState.value.isVrmaDancePlaying) {
      stopVrmaDance()
    }
    uiState.update {
      it.copy(
        importedVrmaDances = it.importedVrmaDances.filterNot { item -> item.id == dance.id },
        activeVrmaDanceId = if (it.activeVrmaDanceId == dance.id) null else it.activeVrmaDanceId,
        activeVrmaDanceName = if (it.activeVrmaDanceId == dance.id) null else it.activeVrmaDanceName
      )
    }
    scope.launch(ioDispatcher) {
      repository.deleteImportedVrmaDance(dance.id)
    }
  }

  fun handleWidgetAction(rawToken: String?) {
    val action = MiyukiQuickWidgetProvider.sanitizeWidgetAction(rawToken) ?: return
    when (action) {
      MiyukiQuickWidgetProvider.ACTION_CHAT -> {
        uiState.update {
          it.copy(
            isStudioSheetOpen = false,
            isPureAvatarMode = false,
            isChatExpanded = true
          )
        }
      }
      MiyukiQuickWidgetProvider.ACTION_VOICE -> {
        uiState.update { it.copy(isStudioSheetOpen = false) }
        if (!uiState.value.isListeningVoice) {
          onToggleVoiceListening()
        }
      }
      MiyukiQuickWidgetProvider.ACTION_SOUNDSCAPE -> {
        onToggleSoundscapePlayPause()
      }
      MiyukiQuickWidgetProvider.ACTION_PHOTO_DIARY -> {
        onSetStudioSheetOpen(true, 7)
      }
      MiyukiQuickWidgetProvider.ACTION_POMODORO_TOGGLE -> {
        uiState.update {
          it.copy(statusBannerMessage = "Pomodoro Focus toggled from Home-Screen Glance Widget.")
        }
        syncWidgetSummaryCache()
      }
      MiyukiQuickWidgetProvider.ACTION_STUDY_FLASHCARD -> {
        onSetStudioSheetOpen(true, 6)
      }
      MiyukiQuickWidgetProvider.ACTION_LAN_SYNC_NOW -> {
        onSetStudioSheetOpen(true, 4)
      }
    }
  }

  fun syncWidgetSummaryCache() {
    val state = uiState.value
    val latestFocus = state.dailyFocusHistory.lastOrNull()?.focusMinutes ?: 0
    val dueCards = state.ragDueCardCount
    val safePrompt = if (dueCards > 0) {
      "Review $dueCards due flashcard(s) in Study Coach."
    } else {
      "All caught up on FSRS flashcards."
    }
    val appCtx = application.applicationContext
    // M6: Never invoke KeyStore AES-GCM / repoLock synchronously on the UI thread!
    // Write immediately with non-sensitive UI snapshot, then enrich peer status on ioDispatcher.
    val prev = WidgetSummaryCache.loadSummary(appCtx)
    val immediateSummary = WidgetCompanionSummary(
      companionName = state.settings.characterName,
      mood = state.activeEmotion,
      stage = state.settings.backdropPreset,
      focusMinutes = latestFocus,
      soundscapePlaying = state.soundscapeState.settings.isPlaying,
      focusRemainingSec = prev.focusRemainingSec,
      focusTimerRunning = prev.focusTimerRunning,
      dueCardCount = dueCards,
      safeFlashcardFrontPrompt = WidgetSummaryCache.scrubSafeFlashcardPrompt(safePrompt),
      lanMeshStatus = if (state.isLanSyncing) "Syncing" else prev.lanMeshStatus,
      pairedPeerCount = prev.pairedPeerCount,
      flowShieldActive = prev.flowShieldActive,
      flowShieldMinutes = prev.flowShieldMinutes,
      flowShieldLabel = prev.flowShieldLabel,
      updatedAtUtcMs = System.currentTimeMillis()
    )
    WidgetSummaryCache.saveSummary(appCtx, immediateSummary)
    WidgetSummaryCache.requestWidgetRefresh(appCtx)

    scope.launch(ioDispatcher) {
      val peerStore = runCatching { repository.loadPairedLanPeers() }.getOrNull() ?: return@launch
      val activePeers = peerStore.peers.count { !it.revoked }
      val meshLabel = when {
        uiState.value.isLanSyncing -> "Syncing"
        peerStore.autoMeshEnabled && activePeers > 0 -> "Mesh ($activePeers)"
        activePeers > 0 -> "Paired ($activePeers)"
        else -> "Idle"
      }
      if (meshLabel != immediateSummary.lanMeshStatus || activePeers != immediateSummary.pairedPeerCount) {
        val latest = WidgetSummaryCache.loadSummary(appCtx)
        WidgetSummaryCache.saveSummary(
          appCtx,
          latest.copy(
            lanMeshStatus = meshLabel,
            pairedPeerCount = activePeers,
            updatedAtUtcMs = System.currentTimeMillis()
          )
        )
        WidgetSummaryCache.requestWidgetRefresh(appCtx)
      }
    }
  }
}
