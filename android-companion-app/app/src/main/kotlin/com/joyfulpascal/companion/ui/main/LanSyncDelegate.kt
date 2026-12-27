package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.LocalRagStudyEngine
import com.joyfulpascal.companion.ai.MiyukiStoryEngine
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.sync.LanSyncClient
import com.joyfulpascal.companion.sync.LanSyncResult
import com.joyfulpascal.companion.ui.components.VrmViewportController
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/**
 * Coordinates Round 2.4-B Encrypted LAN QR Sync (AES-256-CBC + HMAC-SHA256) and post-sync
 * hydration across repositories, delegates, and viewport controls off MainScreenViewModel
 * (giving MainScreenViewModel ~130 lines of architectural headroom below the 1,550-line cap).
 */
internal class LanSyncDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val lanSyncClient: LanSyncClient,
  private val storyEngine: MiyukiStoryEngine,
  private val ragStudyEngine: LocalRagStudyEngine,
  private val bondDelegate: CompanionBondDelegate,
  private val photoWall: LivingPhotoWallDelegate,
  private val wardrobe: WardrobeStudioDelegate,
  private val debate: SocraticDebateDelegate,
  private val scrapbook: LivingScrapbookDelegate,
  private val choreographyCoach: ChoreographyCoachDelegate? = null,
  private val viewportController: VrmViewportController,
  private val uiState: MutableStateFlow<CompanionUiState>,
  private val onSyncWidgetSummaryCache: () -> Unit
) {

  private var lanSyncJob: Job? = null

  fun updateLanSyncUriDraft(uri: String) {
    uiState.update { it.copy(lanSyncUriDraft = uri) }
  }

  fun performLanSync(rawUri: String = uiState.value.lanSyncUriDraft) {
    if (lanSyncJob?.isActive == true || uiState.value.isLanSyncing) return
    val trimmed = rawUri.trim()
    if (trimmed.isEmpty()) {
      uiState.update { it.copy(lanSyncStatusText = "Enter or paste a miyuki-sync://v2 URI first.") }
      return
    }

    // Set syncing flag synchronously before launch to close rapid double-tap re-entrancy window.
    uiState.update {
      it.copy(
        isLanSyncing = true,
        lanSyncStatusText = "Connecting & authenticating via AES-256-CBC + HMAC-SHA256..."
      )
    }

    lanSyncJob = scope.launch {
      try {
        val result = withContext(ioDispatcher) {
          runCatching {
            val localBundle = repository.exportSyncBundle()
            lanSyncClient.syncWithDesktop(trimmed, localBundle).map { syncRes ->
              val finalBundle = repository.applyMergedSyncBundleWithLocalCatchup(
                merged = syncRes.mergedBundle,
                exportedLocalBundle = localBundle
              )
              val finalReport = syncRes.report.copy(
                memoriesCount = finalBundle.memoryBlocks.size,
                chatMessagesCount = finalBundle.chatHistory.size,
                focusDaysCount = finalBundle.resolveDailyFocusHistory().size,
                ragDocumentsCount = finalBundle.ragDocuments.size,
                photoDiaryCount = finalBundle.photoDiaryEntries.size,
                creatorPacksCount = finalBundle.creatorPacks.size,
                remindersCount = finalBundle.reminders.count { !it.deleted },
                quickNotesCount = finalBundle.quickNotes.count { !it.deleted },
                fsrsCardsCount = finalBundle.fsrsCards.size
              )
              LanSyncResult(mergedBundle = finalBundle, report = finalReport)
            }.getOrThrow()
          }
        }

        result.onSuccess { syncRes ->
          val merged = syncRes.mergedBundle
          val summary = syncRes.report.toSummaryString()
          storyEngine.replaceStoredArcs(merged.storyArcs)
          val syncedRoster = merged.characterRoster ?: withContext(ioDispatcher) { repository.loadRosterStore() }
          val syncedRag = withContext(ioDispatcher) { repository.loadRagKnowledgeStore() }
          val syncedPhotoDiary = withContext(ioDispatcher) { repository.loadPhotoDiaryStore() }
          val syncedModPacks = withContext(ioDispatcher) { repository.loadModPackStore() }
          val syncedAssistantVault = withContext(ioDispatcher) { repository.loadAssistantVaultStore() }
          val (syncedBondState, syncedRoutineSlot) = withContext(ioDispatcher) {
            bondDelegate.applySyncedBondState(merged.companionBondState)
          }
          val syncedChatPage = withContext(ioDispatcher) { repository.loadChatHistoryPage(limit = 60) }
          val displayedMessages = if (syncedChatPage.messages.isNotEmpty()) syncedChatPage.messages else merged.chatHistory
          uiState.update {
            it.copy(
              isLanSyncing = false,
              settings = merged.settings,
              messages = displayedMessages,
              pinnedMemories = merged.pinnedMemories,
              memoryBlocks = merged.memoryBlocks,
              dailyFocusHistory = merged.resolveDailyFocusHistory(),
              storyState = storyEngine.uiState.value,
              bondState = syncedBondState,
              activeRoutineSlot = syncedRoutineSlot,
              characterRoster = syncedRoster,
              ragDocuments = syncedRag.documents,
              ragRemoteSummaries = syncedRag.syncedRemoteSummaries,
              ragTotalChunkCount = syncedRag.documents.sumOf { doc -> doc.chunks.size },
              ragChatContextEnabled = syncedRag.ragChatContextEnabled,
              ragQuizCorrectCount = syncedRag.quizCorrectCount,
              ragQuizTotalCount = syncedRag.quizTotalCount,
              ragDueCardCount = ragStudyEngine.countDueCards(syncedRag),
              photoDiaryEntries = syncedPhotoDiary.entries,
              photoDiaryRemoteSummaries = syncedPhotoDiary.syncedRemoteSummaries,
              installedModPacks = syncedModPacks.packs,
              syncedRemoteModPacks = syncedModPacks.syncedRemotePacks,
              assistantReminders = syncedAssistantVault.reminders,
              assistantQuickNotes = syncedAssistantVault.quickNotes,
              chatHistoryState = it.chatHistoryState.copy(
                hasMoreOlder = syncedChatPage.hasMoreOlder,
                totalMessageCount = maxOf(syncedChatPage.totalCount, displayedMessages.size)
              ),
              lanSyncStatusText = "Sync complete! $summary",
              lanSyncLastSummary = summary,
              statusBannerMessage = "LAN Sync complete: $summary"
            )
          }
          onSyncWidgetSummaryCache()
          scrapbook.applySyncedState(merged.scrapbookState)
          photoWall.applySyncedState(merged.photoWallState, merged.memoryBlocks)
          viewportController.applyBodyProportions(merged.settings.bodyProportions)
          viewportController.setOutline(merged.settings.outlineEnabled)
          viewportController.setWorkPeriod(merged.settings.workPeriod)
          viewportController.setWeatherPreset(merged.settings.weatherPreset)
          viewportController.setLiveliness(merged.settings.interactionLiveliness)
          viewportController.setRenderStyle(merged.settings.avatarRenderStyle)
          viewportController.setRoomStage(merged.settings.backdropPreset)
          viewportController.setRoomRealismBlend(merged.settings.roomRealismBlend)
          wardrobe.applySyncedState(merged.wardrobeStudioState)
          debate.applySyncedState(merged.socraticDebateState)
          choreographyCoach?.applySyncedState(merged.choreographyCoachState)
        }.onFailure { err ->
          if (err is CancellationException) throw err
          uiState.update {
            it.copy(
              isLanSyncing = false,
              lanSyncStatusText = "Sync failed: ${err.message ?: "Unknown error"}",
              statusBannerMessage = "LAN Sync failed: ${err.message ?: "Connection error"}"
            )
          }
        }
      } catch (e: CancellationException) {
        throw e
      } catch (e: Throwable) {
        uiState.update {
          it.copy(
            isLanSyncing = false,
            lanSyncStatusText = "Sync failed: ${e.message ?: "Unexpected error"}",
            statusBannerMessage = "LAN Sync failed: ${e.message ?: "Unexpected error"}"
          )
        }
      } finally {
        uiState.update { if (it.isLanSyncing) it.copy(isLanSyncing = false) else it }
      }
    }
  }

  fun cancelJobs() {
    lanSyncJob?.cancel()
  }
}
