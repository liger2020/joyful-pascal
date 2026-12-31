package com.joyfulpascal.companion.ui.main

import android.content.Context
import com.joyfulpascal.companion.ai.LocalRagStudyEngine
import com.joyfulpascal.companion.ai.MiyukiStoryEngine
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.sync.LanMeshProtocol
import com.joyfulpascal.companion.sync.LanMeshSyncClient
import com.joyfulpascal.companion.sync.LanMeshSyncWorker
import com.joyfulpascal.companion.sync.LanSyncClient
import com.joyfulpascal.companion.sync.LanSyncPairingUri
import com.joyfulpascal.companion.sync.LanSyncResult
import com.joyfulpascal.companion.sync.PairedLanPeerRecord
import com.joyfulpascal.companion.ui.components.VrmViewportController
import java.util.Base64
import java.util.concurrent.atomic.AtomicInteger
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

data class LanMeshUiState(
  val autoMeshEnabled: Boolean = false,
  val peers: List<PairedLanPeerRecord> = emptyList(),
  val meshStatusText: String = "Pair once via QR to enable background Wi-Fi CRDT mesh sync.",
  val isMeshSyncing: Boolean = false
)

/**
 * Coordinates Encrypted LAN QR Sync (v2) AND U18 Continuous Encrypted LAN CRDT Mesh Sync (v3),
 * paired peer management, Wi-Fi-only WorkManager scheduling, and post-sync hydration off
 * MainScreenViewModel so MainScreenViewModel remains strictly under 1,350 lines.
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
  private val wellnessSafety: WellnessAndSafetyCoordinatorDelegate? = null,
  private val viewportController: VrmViewportController,
  private val uiState: MutableStateFlow<CompanionUiState>,
  private val onSyncWidgetSummaryCache: () -> Unit,
  private val appContext: Context? = null,
  private val meshClient: LanMeshSyncClient = LanMeshSyncClient(ioDispatcher = ioDispatcher)
) {

  private var lanSyncJob: Job? = null
  private val _meshState = MutableStateFlow(LanMeshUiState())
  val meshState: StateFlow<LanMeshUiState> = _meshState.asStateFlow()

  init {
    refreshMeshStateAsync()
  }

  fun updateLanSyncUriDraft(uri: String) {
    uiState.update { it.copy(lanSyncUriDraft = uri) }
  }

  fun refreshMeshStateAsync() {
    scope.launch {
      val store = withContext(ioDispatcher) { repository.loadPairedLanPeers() }
      val activeCount = store.peers.count { !it.revoked }
      _meshState.update {
        it.copy(
          autoMeshEnabled = store.autoMeshEnabled,
          peers = store.peers,
          meshStatusText = if (store.autoMeshEnabled && activeCount > 0) {
            "Wi-Fi Auto-Mesh armed ($activeCount paired peer(s), battery-safe WorkManager)."
          } else if (activeCount > 0) {
            "$activeCount paired peer(s) saved — toggle Auto-Mesh for background Wi-Fi CRDT sync."
          } else {
            "Pair once via QR to enable background Wi-Fi CRDT mesh sync."
          }
        )
      }
    }
  }

  fun setAutoMeshEnabled(enabled: Boolean) {
    scope.launch {
      val updated = withContext(ioDispatcher) { repository.setLanAutoMeshEnabled(enabled) }
      val activeCount = updated.peers.count { !it.revoked }
      appContext?.let { LanMeshSyncWorker.scheduleOrCancel(it, updated.autoMeshEnabled, activeCount) }
      _meshState.update {
        it.copy(
          autoMeshEnabled = updated.autoMeshEnabled,
          peers = updated.peers,
          meshStatusText = if (updated.autoMeshEnabled && activeCount > 0) {
            "Wi-Fi Auto-Mesh enabled ($activeCount paired peer(s))."
          } else {
            "Wi-Fi Auto-Mesh paused."
          }
        )
      }
      onSyncWidgetSummaryCache()
    }
  }

  fun setPeerBinarySyncEnabled(peerId: String, enabled: Boolean) {
    scope.launch {
      val updated = withContext(ioDispatcher) { repository.setLanPeerBinarySyncEnabled(peerId, enabled) }
      _meshState.update { it.copy(peers = updated.peers) }
    }
  }

  fun revokePeer(peerId: String) {
    scope.launch {
      val updated = withContext(ioDispatcher) { repository.revokePairedLanPeer(peerId) }
      val activeCount = updated.peers.count { !it.revoked }
      appContext?.let { LanMeshSyncWorker.scheduleOrCancel(it, updated.autoMeshEnabled, activeCount) }
      _meshState.update {
        it.copy(
          peers = updated.peers,
          meshStatusText = "Revoked peer '$peerId' (trust key wiped)."
        )
      }
      onSyncWidgetSummaryCache()
    }
  }

  fun syncPairedPeerNow(peerId: String) {
    if (lanSyncJob?.isActive == true || uiState.value.isLanSyncing) return
    val peer = _meshState.value.peers.firstOrNull { it.peerId == peerId && !it.revoked } ?: return

    uiState.update {
      it.copy(isLanSyncing = true, lanSyncStatusText = "Mesh CRDT sync with '${peer.deviceName}'...")
    }
    _meshState.update { it.copy(isMeshSyncing = true, meshStatusText = "Syncing v3 CRDT delta with ${peer.deviceName}...") }

    lanSyncJob = scope.launch {
      try {
        val result = withContext(ioDispatcher) {
          runCatching {
            val localBundle = repository.exportSyncBundle()
            meshClient.syncCrdtDeltaWithPeer(peer, localBundle).map { syncRes ->
              val finalBundle = repository.applyMergedSyncBundleWithLocalCatchup(
                merged = syncRes.mergedBundle,
                exportedLocalBundle = localBundle
              )
              LanSyncResult(
                mergedBundle = finalBundle,
                report = syncRes.report.copy(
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
              )
            }.getOrThrow()
          }
        }
        result.onSuccess { syncRes ->
          hydrateAfterSyncSuccess(syncRes)
          wellnessSafety?.let { ws ->
            runCatching {
              val mergedWb = meshClient.syncWellbeingStateWithPeer(peer, ws.lanternGuardrails.exportStateJson()).getOrNull()
              if (!mergedWb.isNullOrBlank()) ws.lanternGuardrails.mergeRemoteStateJson(mergedWb)
            }
            runCatching {
              val flowJson = kotlinx.serialization.json.Json { ignoreUnknownKeys = true; encodeDefaults = true }
              val localSnap = ws.flowGuardian.state.value.widgetSnapshot
              val mergedFlowRaw = meshClient.syncFlowShieldWithPeer(
                peer,
                flowJson.encodeToString(com.joyfulpascal.companion.ai.FlowShieldWidgetSnapshot.serializer(), localSnap)
              ).getOrNull()
              if (!mergedFlowRaw.isNullOrBlank()) {
                val remoteSnap = flowJson.decodeFromString(
                  com.joyfulpascal.companion.ai.FlowShieldWidgetSnapshot.serializer(),
                  mergedFlowRaw
                ).sanitized()
                ws.flowGuardian.mergeRemoteWidgetSnapshot(remoteSnap)
              }
            }
          }
          _meshState.update { it.copy(isMeshSyncing = false, meshStatusText = "Mesh sync complete: ${syncRes.report.toSummaryString()}") }
        }.onFailure { err ->
          if (err is CancellationException) throw err
          val msg = err.message ?: "Mesh connection error"
          uiState.update { it.copy(isLanSyncing = false, lanSyncStatusText = "Mesh sync failed: $msg") }
          _meshState.update { it.copy(isMeshSyncing = false, meshStatusText = "Mesh sync failed: $msg") }
        }
      } finally {
        uiState.update { if (it.isLanSyncing) it.copy(isLanSyncing = false) else it }
        _meshState.update { if (it.isMeshSyncing) it.copy(isMeshSyncing = false) else it }
      }
    }
  }

  fun performLanSync(rawUri: String = uiState.value.lanSyncUriDraft) {
    if (lanSyncJob?.isActive == true || uiState.value.isLanSyncing) return
    val trimmed = rawUri.trim()
    if (trimmed.isEmpty()) {
      uiState.update { it.copy(lanSyncStatusText = "Enter or paste a miyuki-sync://v2 URI first.") }
      return
    }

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
              // Auto-enroll persistent paired peer when QR URI carries optional U18 mesh hints
              val parsedUri = LanSyncPairingUri.parse(trimmed, System.currentTimeMillis()).getOrNull()
              val hints = LanMeshProtocol.extractMeshHintsFromQrUri(trimmed)
              if (parsedUri != null && hints != null) {
                val derivedLtk = LanMeshProtocol.deriveLongTermPeerKey(parsedUri.masterKey, parsedUri.sessionId, hints.peerId)
                val peerRec = PairedLanPeerRecord(
                  peerId = hints.peerId,
                  deviceName = "Miyuki Desktop (${parsedUri.host})",
                  longTermKeyB64 = Base64.getEncoder().encodeToString(derivedLtk),
                  lastKnownHost = parsedUri.host,
                  lastKnownPort = hints.meshPort,
                  lastSyncWatermarkUtcMs = finalBundle.crdtSyncMeta?.hlcUtcMs ?: System.currentTimeMillis(),
                  binarySyncEnabled = true,
                  revoked = false,
                  pairedAtUtcMs = System.currentTimeMillis(),
                  lastSyncedAtUtcMs = System.currentTimeMillis()
                )
                val updated = repository.enrollPairedLanPeer(peerRec)
                appContext?.let { ctx ->
                  LanMeshSyncWorker.scheduleOrCancel(ctx, updated.autoMeshEnabled, updated.peers.count { !it.revoked })
                }
              }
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
          hydrateAfterSyncSuccess(syncRes)
          refreshMeshStateAsync()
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

  private suspend fun hydrateAfterSyncSuccess(syncRes: LanSyncResult) {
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
  }

  /**
   * Feature #17 (C6): Best-effort push of an ephemeral RAM-only relaxation scalar [0, 1]
   * to the primary active paired Desktop peer over encrypted v3 LAN Mesh. Never persisted.
   */
  fun pushEphemeralSleepBioScalar(relaxationIndex01: Float) {
    if (!relaxationIndex01.isFinite() || relaxationIndex01 !in 0f..1f) return
    scope.launch(ioDispatcher) {
      val store = runCatching { repository.loadPairedLanPeers() }.getOrNull() ?: return@launch
      val peer = store.peers.firstOrNull { !it.revoked && it.lastKnownHost.isNotBlank() && it.lastKnownPort in 1..65535 }
        ?: return@launch
      runCatching {
        meshClient.pushEphemeralSleepBioScalarToPeer(peer, relaxationIndex01)
      }
    }
  }

  private var realityLockPushJob: Job? = null
  @Volatile private var realityLockBackoffUntilMs: Long = 0L

  /**
   * Feature #16 (C5): Single-flight best-effort push of strictly scalar Reality Lock light &amp; room-volume JSON
   * (zero camera pixels, zero audio PCM) to the primary active paired Desktop peer over encrypted v3 LAN Mesh.
   * Uses 15s connect-failure backoff so offline Desktop peers never pile up sockets or KeyStore decrypts.
   */
  fun pushEphemeralRealityLockScalars(scalarWireJson: String) {
    if (scalarWireJson.isBlank() ||
      scalarWireJson.toByteArray(Charsets.UTF_8).size > LanMeshProtocol.MAX_REALITY_LOCK_JSON_BYTES) return
    val nowMs = System.currentTimeMillis()
    if (nowMs < realityLockBackoffUntilMs) return
    if (realityLockPushJob?.isActive == true) return
    realityLockPushJob = scope.launch(ioDispatcher) {
      val store = runCatching { repository.loadPairedLanPeers() }.getOrNull() ?: return@launch
      val peer = store.peers.firstOrNull { !it.revoked && it.lastKnownHost.isNotBlank() && it.lastKnownPort in 1..65535 }
        ?: return@launch
      val res = runCatching {
        meshClient.pushEphemeralRealityLockScalarsToPeer(peer, scalarWireJson)
      }.getOrElse { Result.failure(it) }
      if (res.isFailure) {
        realityLockBackoffUntilMs = System.currentTimeMillis() + 15_000L
      } else {
        realityLockBackoffUntilMs = 0L
      }
    }
  }

  private val quietPulseMutex = Mutex()
  private val quietPulseJobsLock = Any()
  private val quietPulseActiveJobs = HashSet<Job>()
  private val quietPulsePendingImmediate = AtomicInteger(0)
  @Volatile private var quietPulseBackoffUntilMs: Long = 0L

  /**
   * Feature #22 (F2): Mutex-serialized encrypted v3 LAN Mesh exchange for Quiet Pulse signals and
   * armed Wi-Fi polling (zero listening sockets on Android, 15s offline backoff for polls).
   * Polls skip when busy; immediate user actions await the mutex instead of cancelling in-flight
   * sockets that may have already drained Desktop's outbound pulse queue.
   */
  fun exchangeQuietPulseSignal(
    signalWireJson: String,
    forceImmediate: Boolean = false,
    onResponseJson: (String) -> Unit = {}
  ) {
    if (signalWireJson.isBlank() ||
      signalWireJson.toByteArray(Charsets.UTF_8).size > com.joyfulpascal.companion.ai.QuietPulseEngine.MAX_SIGNAL_JSON_BYTES) return
    val nowMs = System.currentTimeMillis()
    if (!forceImmediate) {
      if (nowMs < quietPulseBackoffUntilMs || quietPulseMutex.isLocked) return
    } else {
      if (quietPulsePendingImmediate.get() >= 4) return
      quietPulsePendingImmediate.incrementAndGet()
    }

    var launchedJob: Job? = null
    launchedJob = scope.launch(ioDispatcher) {
      try {
        if (!forceImmediate) {
          if (!quietPulseMutex.tryLock()) return@launch
          try {
            executeQuietPulseExchangeLocked(signalWireJson, onResponseJson)
          } finally {
            quietPulseMutex.unlock()
          }
        } else {
          quietPulseMutex.withLock {
            executeQuietPulseExchangeLocked(signalWireJson, onResponseJson)
          }
        }
      } finally {
        if (forceImmediate) quietPulsePendingImmediate.decrementAndGet()
        synchronized(quietPulseJobsLock) { launchedJob?.let { quietPulseActiveJobs.remove(it) } }
      }
    }
    synchronized(quietPulseJobsLock) {
      if (launchedJob.isActive) quietPulseActiveJobs.add(launchedJob)
    }
  }

  private suspend fun executeQuietPulseExchangeLocked(
    signalWireJson: String,
    onResponseJson: (String) -> Unit
  ) {
    val store = runCatching { repository.loadPairedLanPeers() }.getOrNull() ?: return
    val peer = store.peers.firstOrNull { !it.revoked && it.lastKnownHost.isNotBlank() && it.lastKnownPort in 1..65535 }
      ?: return
    val res = try {
      meshClient.exchangeQuietPulseSignalWithPeer(peer, signalWireJson)
    } catch (ce: CancellationException) {
      throw ce
    } catch (t: Throwable) {
      Result.failure(t)
    }
    if (res.isFailure) {
      quietPulseBackoffUntilMs = System.currentTimeMillis() + 15_000L
    } else {
      quietPulseBackoffUntilMs = 0L
      res.getOrNull()?.let { responseJson ->
        runCatching { onResponseJson(responseJson) }
      }
    }
  }

  fun cancelJobs() {
    lanSyncJob?.cancel()
    realityLockPushJob?.cancel()
    val toCancel = synchronized(quietPulseJobsLock) {
      val copy = quietPulseActiveJobs.toList()
      quietPulseActiveJobs.clear()
      copy
    }
    toCancel.forEach { it.cancel() }
  }
}
