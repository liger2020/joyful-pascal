package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.ConcertRemoteAckSnapshot
import com.joyfulpascal.companion.ai.ConcertRemoteCommandVerb
import com.joyfulpascal.companion.ai.LiveConcertCatalog
import com.joyfulpascal.companion.ai.LiveConcertSolver
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.sync.LanMeshSyncClient
import com.joyfulpascal.companion.sync.PairedLanPeerRecord
import java.util.concurrent.atomic.AtomicLong
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.serialization.json.Json

data class LiveConcertRemoteUiState(
  val snapshot: ConcertRemoteAckSnapshot = ConcertRemoteAckSnapshot(),
  val isPairedDesktopAvailable: Boolean = false,
  val isOfflinePreview: Boolean = true,
  val isSending: Boolean = false,
  val statusDetail: String = "Offline Preview · Pair PC in LAN Mesh for Live Remote"
)

/**
 * Feature #15 (C3) Android Backstage Remote delegate hosted inside [PerformanceAndTheaterCoordinatorDelegate].
 * Dispatches authenticated v3 LAN commands (`<= 4 KB`, `>= 220 ms` tap debounce staying cleanly under Desktop's
 * `<= 5 cmds/sec` cap) on [ioDispatcher], with graceful offline preview fallback when unpaired.
 */
class LiveConcertRemoteDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val onStatusBanner: (String) -> Unit,
  private val meshClient: LanMeshSyncClient = LanMeshSyncClient(ioDispatcher = ioDispatcher)
) {
  companion object {
    const val TAP_DEBOUNCE_MS = 220L
  }

  private val json = Json { ignoreUnknownKeys = true }
  private val _state = MutableStateFlow(LiveConcertRemoteUiState())
  val state: StateFlow<LiveConcertRemoteUiState> = _state.asStateFlow()

  private val lastDispatchMs = AtomicLong(0L)
  private var activeCommandJob: Job? = null
  private var pollJob: Job? = null
  private var offlinePausedFromEncore: Boolean = false

  fun sendCommand(verb: ConcertRemoteCommandVerb, arg: String = "") {
    val nowMs = System.currentTimeMillis()
    if (verb != ConcertRemoteCommandVerb.StatusPoll) {
      val prev = lastDispatchMs.get()
      if (nowMs - prev < TAP_DEBOUNCE_MS || !lastDispatchMs.compareAndSet(prev, nowMs)) {
        return
      }
    }

    val payloadPreview = """{"verb":"${verb.name}","arg":"$arg"}"""
    val byteCount = payloadPreview.toByteArray(Charsets.UTF_8).size
    val validation = LiveConcertSolver.tryValidateRemoteCommand(verb.name, arg, byteCount)
    if (!validation.valid) {
      onStatusBanner(validation.error)
      return
    }

    val cleanArg = validation.command?.arg.orEmpty()
    val runner: suspend () -> Unit = {
      val peer = findPrimaryActiveDesktopPeer()
      if (peer == null) {
        applyOfflinePreviewCommand(verb, cleanArg)
      } else {
        _state.update {
          it.copy(
            isPairedDesktopAvailable = true,
            isOfflinePreview = false,
            isSending = true,
            statusDetail = "Sending ${verb.name} to ${peer.deviceName}..."
          )
        }

        val res = meshClient.sendConcertRemoteCommandToPeer(peer, verb.name, cleanArg)
        res.onSuccess { ackJson ->
          val ack = runCatching { json.decodeFromString<ConcertRemoteAckSnapshot>(ackJson) }.getOrNull()
          if (ack != null) {
            _state.update {
              it.copy(
                snapshot = ack,
                isPairedDesktopAvailable = true,
                isOfflinePreview = false,
                isSending = false,
                statusDetail = if (ack.accepted) {
                  "Connected (${peer.deviceName}) · ${ack.phase} · ${ack.vramTierLabel}"
                } else {
                  "Rejected: ${ack.error}"
                }
              )
            }
          } else {
            _state.update {
              it.copy(isSending = false, statusDetail = "Connected (${peer.deviceName}) · ACK parse fallback")
            }
          }
        }.onFailure { err ->
          applyOfflinePreviewCommand(verb, cleanArg, fallbackReason = err.message)
        }
      }
    }

    // Keep StatusPoll on its own Job so polling NEVER cancels an in-flight mutating command (Play/Encore/Formation)!
    if (verb == ConcertRemoteCommandVerb.StatusPoll) {
      pollJob?.cancel()
      pollJob = scope.launch(ioDispatcher) { runner() }
    } else {
      activeCommandJob?.cancel()
      activeCommandJob = scope.launch(ioDispatcher) { runner() }
    }
  }

  fun pollDesktopStatus() = sendCommand(ConcertRemoteCommandVerb.StatusPoll)

  fun cancelJobs() {
    activeCommandJob?.cancel()
    activeCommandJob = null
    pollJob?.cancel()
    pollJob = null
  }

  private fun findPrimaryActiveDesktopPeer(): PairedLanPeerRecord? {
    val store = runCatching { repository.loadPairedLanPeers() }.getOrNull() ?: return null
    return store.peers.firstOrNull { !it.revoked && it.lastKnownHost.isNotBlank() && it.lastKnownPort in 1..65535 }
  }

  private fun resolveOfflineSetlistIdx(arg: String, fallback: Int): Int {
    if (arg.isBlank()) return fallback
    if (arg.all { it.isDigit() }) {
      arg.toIntOrNull()?.let { return it.coerceIn(0, LiveConcertCatalog.MAIN_SETLIST.lastIndex) }
    }
    val found = LiveConcertCatalog.findMainSetlistIndex(arg)
    return if (found >= 0) found else fallback
  }

  private fun applyOfflinePreviewCommand(
    verb: ConcertRemoteCommandVerb,
    arg: String,
    fallbackReason: String? = null
  ) {
    val cur = _state.value.snapshot
    val isLive = cur.phase == "Performing" || cur.phase == "Encore" || cur.phase == "Countdown"
    val next = when (verb) {
      ConcertRemoteCommandVerb.Play -> {
        if (cur.phase == "Paused") {
          cur.copy(phase = if (offlinePausedFromEncore) "Encore" else "Performing")
        } else {
          offlinePausedFromEncore = false
          val idx = resolveOfflineSetlistIdx(arg, cur.setlistIndex)
          val entry = LiveConcertCatalog.getSetlistEntry(idx)
          val (form, cnt) = LiveConcertSolver.clampFormationAndSquadCount(entry.defaultFormation, cur.maxDancersForVram, cur.maxDancersForVram)
          cur.copy(
            accepted = true, phase = "Performing", setlistIndex = idx, trackTitle = entry.title, bpm = entry.bpm,
            activeFormation = form, activeSyncPattern = entry.defaultSyncPattern, activeDancerCount = cnt, hypeMeter01 = 0.35f
          )
        }
      }
      ConcertRemoteCommandVerb.Pause -> {
        if (isLive) {
          offlinePausedFromEncore = cur.phase == "Encore"
          cur.copy(phase = "Paused")
        } else {
          cur
        }
      }
      ConcertRemoteCommandVerb.Stop -> {
        offlinePausedFromEncore = false
        cur.copy(phase = "Idle", hypeMeter01 = 0f)
      }
      ConcertRemoteCommandVerb.NextTrack -> {
        offlinePausedFromEncore = false
        val defaultNext = (cur.setlistIndex + 1) % LiveConcertCatalog.MAIN_SETLIST.size
        val nextIdx = resolveOfflineSetlistIdx(arg, defaultNext)
        val entry = LiveConcertCatalog.getSetlistEntry(nextIdx)
        val (form, cnt) = LiveConcertSolver.clampFormationAndSquadCount(entry.defaultFormation, cur.maxDancersForVram, cur.maxDancersForVram)
        cur.copy(
          phase = "Performing", setlistIndex = nextIdx, trackTitle = entry.title, bpm = entry.bpm,
          activeFormation = form, activeSyncPattern = entry.defaultSyncPattern, activeDancerCount = cnt
        )
      }
      ConcertRemoteCommandVerb.Encore -> {
        offlinePausedFromEncore = true
        val enc = LiveConcertCatalog.ENCORE_ENTRY
        val (form, cnt) = LiveConcertSolver.clampFormationAndSquadCount(enc.defaultFormation, cur.maxDancersForVram, cur.maxDancersForVram)
        cur.copy(
          phase = "Encore", trackTitle = enc.title, bpm = enc.bpm,
          activeFormation = form, activeSyncPattern = enc.defaultSyncPattern, activeDancerCount = cnt, hypeMeter01 = 1.0f
        )
      }
      ConcertRemoteCommandVerb.SetFormation -> {
        val (form, cnt) = LiveConcertSolver.clampFormationAndSquadCount(arg, cur.activeDancerCount, cur.maxDancersForVram)
        cur.copy(activeFormation = form, activeDancerCount = cnt)
      }
      ConcertRemoteCommandVerb.SetSyncPattern -> cur.copy(activeSyncPattern = LiveConcertSolver.normalizeSyncPattern(arg))
      ConcertRemoteCommandVerb.HypePulse -> cur.copy(hypeMeter01 = (cur.hypeMeter01 + 0.40f).coerceIn(0f, 1f))
      ConcertRemoteCommandVerb.CameraCut,
      ConcertRemoteCommandVerb.StatusPoll -> cur
    }
    val detail = if (fallbackReason.isNullOrBlank()) {
      "Offline Preview · Pair PC in LAN Mesh for Live Remote"
    } else {
      "Offline Preview (PC unreachable: ${fallbackReason.take(48)})"
    }
    _state.update {
      it.copy(
        snapshot = next.copy(serverUtcMs = System.currentTimeMillis()),
        isPairedDesktopAvailable = false,
        isOfflinePreview = true,
        isSending = false,
        statusDetail = detail
      )
    }
  }
}
