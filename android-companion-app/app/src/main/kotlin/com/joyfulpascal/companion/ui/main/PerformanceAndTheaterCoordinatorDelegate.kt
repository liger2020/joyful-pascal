package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.voice.MiyukiSingingController
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope

/**
 * Single coordinator delegate hosted on [MainScreenViewModel] for Year-2 Music, Live Concert &
 * Bilingual Theater features:
 *  - Round 1 (#9 U9): [singingV2] Neural SVS 2.0, Sequential Squad Harmony & Live Duet Coach
 *  - Round 2 (#15 C3): Live Concert Broadcast Remote (added in Round 2)
 *  - Round 3 (#20 C9): Bilingual EN-JA Roleplay & Lyric-Shadowing Theater (added in Round 3)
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
  onRestartActiveSong: (String) -> Unit = { songId -> singingController.startSinging(songId) }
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

  fun onListeningPcmBuffer(pcm16LittleEndian: ByteArray) {
    singingV2.onListeningPcmBuffer(pcm16LittleEndian)
  }

  fun cancelJobs() {
    singingV2.cancelJobs()
    liveConcert.cancelJobs()
  }
}
