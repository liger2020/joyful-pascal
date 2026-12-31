package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.LocalRagStudyEngine
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.RagKnowledgeStore
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.voice.MiyukiSingingController
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope

/**
 * Single coordinator delegate hosted on [MainScreenViewModel] for Year-2 Music, Live Concert &
 * Bilingual Theater features:
 *  - Round 1 (#9 U9): [singingV2] Neural SVS 2.0, Sequential Squad Harmony & Live Duet Coach
 *  - Round 2 (#15 C3): [liveConcert] Live Concert Broadcast Remote
 *  - Round 3 (#20 C9): [bilingualTheater] Bilingual EN-JA Roleplay & Lyric-Shadowing Theater
 * Keeps [MainScreenViewModel] well under the 1,350-line architectural ceiling.
 */
class PerformanceAndTheaterCoordinatorDelegate(
  scope: CoroutineScope,
  ioDispatcher: CoroutineDispatcher,
  repository: DataRepository,
  singingController: MiyukiSingingController,
  onStatusBanner: (String) -> Unit,
  isAsmrActiveProvider: () -> Boolean = { false },
  isSingingProvider: () -> Boolean = { singingController.uiState.value.isSinging },
  onRestartActiveSong: (String) -> Unit = { songId -> singingController.startSinging(songId) },
  voiceManager: VoiceAndLipSyncManager? = null,
  viewportController: VrmViewportController? = null,
  ragStudyEngine: LocalRagStudyEngine? = null,
  isBlockedStageProvider: () -> Boolean = { false },
  onYieldSiblingActivities: () -> Unit = {},
  onRagStoreUpdated: (RagKnowledgeStore) -> Unit = {}
) {
  val singingV2 = SingingV2Delegate(
    scope = scope,
    ioDispatcher = ioDispatcher,
    repository = repository,
    singingController = singingController,
    onStatusBanner = onStatusBanner,
    isAsmrActiveProvider = isAsmrActiveProvider,
    isSingingProvider = isSingingProvider,
    onRestartActiveSong = onRestartActiveSong
  )

  val liveConcert = LiveConcertRemoteDelegate(
    scope = scope,
    ioDispatcher = ioDispatcher,
    repository = repository,
    onStatusBanner = onStatusBanner
  )

  val bilingualTheater = BilingualTheaterDelegate(
    scope = scope,
    ioDispatcher = ioDispatcher,
    repository = repository,
    voiceManager = voiceManager,
    singingController = singingController,
    viewportController = viewportController,
    ragStudyEngine = ragStudyEngine,
    onStatusBanner = onStatusBanner,
    isAsmrActiveProvider = isAsmrActiveProvider,
    isBlockedStageProvider = isBlockedStageProvider,
    onYieldSiblingActivities = onYieldSiblingActivities,
    onRagStoreUpdated = onRagStoreUpdated
  )

  fun onListeningPcmBuffer(pcm16LittleEndian: ByteArray) {
    singingV2.onListeningPcmBuffer(pcm16LittleEndian)
    bilingualTheater.onListeningPcmBuffer(pcm16LittleEndian)
  }

  fun handleFinalTranscriptIfActive(finalTranscript: String, isSingingActive: Boolean): Boolean {
    if (bilingualTheater.handleFinalTranscriptIfActive(finalTranscript)) return true
    if (isSingingActive && singingV2.state.value.preferences.duetCoachOptIn) return true
    return false
  }

  fun cancelJobs() {
    singingV2.cancelJobs()
    liveConcert.cancelJobs()
    bilingualTheater.cancelJobs()
  }
}
