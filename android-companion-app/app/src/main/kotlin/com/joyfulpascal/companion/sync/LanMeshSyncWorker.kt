package com.joyfulpascal.companion.sync

import android.content.Context
import androidx.work.BackoffPolicy
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.NetworkType
import androidx.work.PeriodicWorkRequest
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import com.joyfulpascal.companion.ai.LanternGuardrailsSolver
import com.joyfulpascal.companion.ai.FlowShieldWidgetSnapshot
import com.joyfulpascal.companion.ai.LanternGuardrailsState
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.widget.WidgetSummaryCache
import java.util.concurrent.TimeUnit
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Roadmap #12 (U18): Wi-Fi-only, battery-respecting background Encrypted LAN CRDT Mesh sync worker.
 * Strictly zero foreground-service nag, zero cleartext HTTP, exponential backoff on LAN unreachable,
 * and immediate no-op when auto-mesh is disabled or no active paired peer exists.
 */
class LanMeshSyncWorker(
  appContext: Context,
  workerParams: WorkerParameters
) : CoroutineWorker(appContext, workerParams) {

  companion object {
    const val UNIQUE_WORK_NAME = "miyuki_lan_mesh_periodic_sync"
    const val DEFAULT_INTERVAL_MINUTES = 15L

    fun buildWifiOnlyConstraints(): Constraints {
      return Constraints.Builder()
        .setRequiredNetworkType(NetworkType.UNMETERED)
        .setRequiresBatteryNotLow(true)
        .build()
    }

    fun buildPeriodicRequest(intervalMinutes: Long = DEFAULT_INTERVAL_MINUTES): PeriodicWorkRequest {
      val clamped = intervalMinutes.coerceAtLeast(DEFAULT_INTERVAL_MINUTES)
      return PeriodicWorkRequestBuilder<LanMeshSyncWorker>(clamped, TimeUnit.MINUTES)
        .setConstraints(buildWifiOnlyConstraints())
        .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30L, TimeUnit.SECONDS)
        .build()
    }

    fun scheduleOrCancel(context: Context, autoMeshEnabled: Boolean, activePeerCount: Int) {
      runCatching {
        val wm = WorkManager.getInstance(context.applicationContext)
        if (autoMeshEnabled && activePeerCount > 0) {
          wm.enqueueUniquePeriodicWork(
            UNIQUE_WORK_NAME,
            ExistingPeriodicWorkPolicy.UPDATE,
            buildPeriodicRequest()
          )
        } else {
          wm.cancelUniqueWork(UNIQUE_WORK_NAME)
        }
      }
    }

    internal suspend fun executeSyncWork(
      appCtx: Context,
      repoFactory: (Context) -> DataRepository = { DataRepository(it) },
      clientFactory: () -> LanMeshSyncClient = { LanMeshSyncClient() }
    ): Result {
      val repo = repoFactory(appCtx)
      return try {
        val peerStore = repo.loadPairedLanPeers()
        val activePeers = peerStore.peers.filter { !it.revoked && it.lastKnownHost.isNotEmpty() && it.lastKnownPort in 1..65535 }
        if (!peerStore.autoMeshEnabled || activePeers.isEmpty()) {
          return Result.success()
        }

        val client = clientFactory()
        var anySuccess = false
        val syncedPeerWatermarks = mutableMapOf<String, Long>()
        for (peer in activePeers) {
          val localBundle = repo.exportSyncBundle()
          val res = client.syncCrdtDeltaWithPeer(peer, localBundle)
          if (res.isSuccess) {
            val synced = res.getOrThrow()
            repo.applyMergedSyncBundleWithLocalCatchup(synced.mergedBundle, localBundle)
            runCatching {
              val wbJson = Json { ignoreUnknownKeys = true; encodeDefaults = true }
              val localWb = repo.loadLanternGuardrailsState()
              val mergedWbRaw = client.syncWellbeingStateWithPeer(peer, wbJson.encodeToString(localWb)).getOrNull()
              if (!mergedWbRaw.isNullOrBlank() &&
                mergedWbRaw.toByteArray(Charsets.UTF_8).size <= LanMeshProtocol.MAX_WELLBEING_STATE_JSON_BYTES
              ) {
                val remoteWb = wbJson.decodeFromString<LanternGuardrailsState>(mergedWbRaw)
                repo.mergeAndSaveLanternGuardrailsState(remoteWb)
              }
              val localFlow = repo.loadFlowShieldSnapshot()
              val mergedFlowRaw = client.syncFlowShieldWithPeer(peer, wbJson.encodeToString(localFlow)).getOrNull()
              if (!mergedFlowRaw.isNullOrBlank() &&
                mergedFlowRaw.toByteArray(Charsets.UTF_8).size <= LanMeshProtocol.MAX_FLOW_SHIELD_JSON_BYTES
              ) {
                val remoteFlow = wbJson.decodeFromString<FlowShieldWidgetSnapshot>(mergedFlowRaw).sanitized()
                repo.mergeAndSaveFlowShieldSnapshot(remoteFlow)
              }
            }
            syncedPeerWatermarks[peer.peerId] = synced.mergedBundle.crdtSyncMeta?.hlcUtcMs ?: System.currentTimeMillis()
            anySuccess = true
          }
        }
        if (syncedPeerWatermarks.isNotEmpty()) {
          runCatching {
            val latest = repo.loadPairedLanPeers()
            val nowMs = System.currentTimeMillis()
            val updatedPeers = latest.peers.map { p ->
              val wm = syncedPeerWatermarks[p.peerId]
              if (wm != null && !p.revoked) {
                p.copy(lastSyncedAtUtcMs = nowMs, lastSyncWatermarkUtcMs = maxOf(p.lastSyncWatermarkUtcMs, wm))
              } else p
            }
            repo.savePairedLanPeers(latest.copy(peers = updatedPeers))
          }
        }

        val flowSnap = runCatching { repo.loadFlowShieldSnapshot().sanitized() }.getOrNull()
        val summary = WidgetSummaryCache.loadSummary(appCtx)
        WidgetSummaryCache.saveSummary(
          appCtx,
          summary.copy(
            lanMeshStatus = if (anySuccess) "Mesh Synced" else "LAN Idle",
            pairedPeerCount = activePeers.size,
            flowShieldActive = flowSnap?.isShieldActive ?: summary.flowShieldActive,
            flowShieldMinutes = flowSnap?.protectedStreakMinutes ?: summary.flowShieldMinutes,
            flowShieldLabel = flowSnap?.shieldReasonLabel ?: summary.flowShieldLabel,
            updatedAtUtcMs = System.currentTimeMillis()
          )
        )
        WidgetSummaryCache.requestWidgetRefresh(appCtx)
        if (anySuccess) Result.success() else Result.retry()
      } finally {
        runCatching { repo.close() }
      }
    }
  }

  override suspend fun doWork(): Result = executeSyncWork(applicationContext)
}
