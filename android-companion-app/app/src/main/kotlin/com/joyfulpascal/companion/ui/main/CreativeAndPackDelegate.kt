package com.joyfulpascal.companion.ui.main

import android.net.Uri
import com.joyfulpascal.companion.voice.MiyukiSingingController
import com.joyfulpascal.companion.voice.SingingPcmSynthesizer
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.ModPackManifest
import com.joyfulpascal.companion.data.ModPackSummary
import com.joyfulpascal.companion.data.PhotoDiaryEntrySummary
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.SnapshotCapturedPayload
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager
import java.util.Locale
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/**
 * Focused delegate owning encrypted Photo Diary snapshots, 3D Gaussian Splat room imports,
 * AR light estimation, Singing mode, and Creator Mod Pack installation/application.
 */
internal class CreativeAndPackDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val viewportController: VrmViewportController,
  private val voiceManager: VoiceAndLipSyncManager,
  private val singingController: MiyukiSingingController,
  private val uiState: MutableStateFlow<CompanionUiState>,
  private val onSetRoomStage: (String) -> Unit,
  private val onSetEmotion: (String) -> Unit
) {
  private var snapshotTimeoutJob: Job? = null
  private var pendingPhotoTitle: String = ""
  private var pendingPhotoCaption: String = ""

  fun cancelJobs() {
    snapshotTimeoutJob?.cancel()
    snapshotTimeoutJob = null
  }

  fun cancelPendingSnapshot(statusMessage: String? = null) {
    snapshotTimeoutJob?.cancel()
    snapshotTimeoutJob = null
    if (uiState.value.isCapturingSnapshot || statusMessage != null) {
      pendingPhotoTitle = ""
      pendingPhotoCaption = ""
      uiState.update { state ->
        state.copy(
          isCapturingSnapshot = false,
          statusBannerMessage = statusMessage ?: state.statusBannerMessage
        )
      }
    }
  }

  fun snapPhotoDiaryEntry(
    customTitle: String = "",
    customCaption: String = "",
    timeoutMs: Long = 6000L
  ) {
    if (uiState.value.isCapturingSnapshot) return
    pendingPhotoTitle = customTitle.trim()
    pendingPhotoCaption = customCaption.trim()
    uiState.update { it.copy(isCapturingSnapshot = true) }
    snapshotTimeoutJob?.cancel()
    snapshotTimeoutJob = scope.launch {
      delay(timeoutMs.coerceAtLeast(100L))
      if (uiState.value.isCapturingSnapshot) {
        pendingPhotoTitle = ""
        pendingPhotoCaption = ""
        uiState.update {
          it.copy(
            isCapturingSnapshot = false,
            statusBannerMessage = "3D Snapshot timed out (WebView busy)."
          )
        }
      }
    }
    viewportController.captureSnapshot(720, 0.86f)
  }

  fun onSnapshotPayloadReceived(payload: SnapshotCapturedPayload) {
    // Reject unsolicited snapshots from JS when no user-initiated capture is pending.
    if (!uiState.value.isCapturingSnapshot) {
      return
    }
    snapshotTimeoutJob?.cancel()
    snapshotTimeoutJob = null
    if (payload.dataUrl.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_SNAPSHOT_CHARS) {
      pendingPhotoTitle = ""
      pendingPhotoCaption = ""
      uiState.update {
        it.copy(
          isCapturingSnapshot = false,
          statusBannerMessage = "3D Snapshot exceeded safety size limit."
        )
      }
      return
    }
    val rawDataUrl = payload.dataUrl.trim()
    val base64Part = rawDataUrl.substringAfter("base64,", "")
    if (base64Part.isBlank()) {
      pendingPhotoTitle = ""
      pendingPhotoCaption = ""
      uiState.update {
        it.copy(
          isCapturingSnapshot = false,
          statusBannerMessage = "3D Snapshot could not be captured yet (renderer busy)."
        )
      }
      return
    }

    val stateSnapshot = uiState.value
    val title = pendingPhotoTitle.ifBlank { "${payload.stage} Moment" }
    val caption = pendingPhotoCaption
    pendingPhotoTitle = ""
    pendingPhotoCaption = ""
    val nowMs = System.currentTimeMillis()
    val entry = PhotoDiaryEntrySummary(
      entryId = "",
      title = title,
      caption = caption,
      mood = payload.emotion.ifBlank { stateSnapshot.activeEmotion },
      stagePreset = payload.stage.ifBlank { stateSnapshot.settings.backdropPreset },
      weather = stateSnapshot.settings.weatherPreset,
      characterNames = stateSnapshot.characterRoster.characters
        .firstOrNull { it.characterId == stateSnapshot.characterRoster.activeCharacterId }
        ?.displayName ?: stateSnapshot.settings.characterName,
      contentHash = "",
      capturedAtMs = nowMs,
      sourceDevice = "Android"
    )

    scope.launch {
      val jpegBytes = withContext(ioDispatcher) {
        runCatching {
          java.util.Base64.getDecoder().decode(base64Part.replace("\n", "").replace("\r", ""))
        }.getOrNull()
      }
      if (jpegBytes == null || jpegBytes.isEmpty()) {
        uiState.update {
          it.copy(
            isCapturingSnapshot = false,
            statusBannerMessage = "3D Snapshot image payload was invalid."
          )
        }
        return@launch
      }
      val saveRes = withContext(ioDispatcher) {
        repository.savePhotoDiaryEntry(entry, jpegBytes)
      }
      val store = withContext(ioDispatcher) { repository.loadPhotoDiaryStore() }
      saveRes.onSuccess { saved ->
        uiState.update {
          it.copy(
            isCapturingSnapshot = false,
            photoDiaryEntries = store.entries,
            photoDiaryRemoteSummaries = store.syncedRemoteSummaries,
            statusBannerMessage = "Saved encrypted Photo Card '${saved.title}'"
          )
        }
      }.onFailure { err ->
        uiState.update {
          it.copy(
            isCapturingSnapshot = false,
            statusBannerMessage = "Photo Diary encryption failed: ${err.message ?: "unknown error"}"
          )
        }
      }
    }
  }

  fun deletePhotoDiaryEntry(entryId: String) {
    scope.launch {
      val store = withContext(ioDispatcher) { repository.deletePhotoDiaryEntry(entryId) }
      uiState.update {
        it.copy(
          photoDiaryEntries = store.entries,
          photoDiaryRemoteSummaries = store.syncedRemoteSummaries,
          statusBannerMessage = "Removed Photo Card from Diary."
        )
      }
    }
  }

  fun loadPhotoDiaryBitmapBytes(entryId: String): ByteArray? = repository.loadPhotoDiaryImageBytes(entryId)

  fun onArLightEstimateChanged(luxNormalized: Float, r: Float, g: Float, b: Float) {
    if (uiState.value.settings.environmentPreset != "AR Desk Mode") return
    viewportController.setArLightEstimate(luxNormalized, r, g, b)
  }

  fun importGaussianSplatFromUri(uri: Uri) {
    scope.launch {
      uiState.update { it.copy(statusBannerMessage = "Importing 3D Gaussian Splat room...") }
      val result = withContext(ioDispatcher) { repository.importCustomSplatUri(uri) }
      result.onSuccess { (url, displayName) ->
        onSetRoomStage("Gaussian Splat Room")
        viewportController.loadGaussianSplat(url)
        uiState.update {
          it.copy(
            activeSplatName = displayName,
            statusBannerMessage = "Loaded Gaussian Splat Room: $displayName"
          )
        }
      }.onFailure { err ->
        uiState.update {
          it.copy(statusBannerMessage = "Splat import failed: ${err.message ?: "Unsupported file"}")
        }
      }
    }
  }

  fun startSinging(songId: String = SingingPcmSynthesizer.SONG_CRYSTAL_IDOL) {
    if (uiState.value.activeActivity == "AsmrHeadRest") {
      uiState.update { it.copy(statusBannerMessage = "Singing paused during ASMR Rest") }
      return
    }
    voiceManager.stopSpeaking()
    val song = SingingPcmSynthesizer.findSong(songId)
    onSetEmotion("happy")
    singingController.startSinging(song.songId)
    uiState.update {
      it.copy(statusBannerMessage = "Singing: ${song.title}")
    }
  }

  fun stopSinging() {
    singingController.stopSinging()
  }

  fun importCreatorPackFromUri(uri: Uri) {
    scope.launch {
      uiState.update { it.copy(statusBannerMessage = "Validating & installing Creator Mod Pack...") }
      val res = withContext(ioDispatcher) { repository.importCreatorPackUri(uri) }
      val store = withContext(ioDispatcher) { repository.loadModPackStore() }
      res.onSuccess { pack ->
        uiState.update {
          it.copy(
            installedModPacks = store.packs,
            syncedRemoteModPacks = store.syncedRemotePacks,
            activeSplatName = store.activeSplatFileName.ifBlank { it.activeSplatName },
            statusBannerMessage = "Installed Mod Pack '${pack.name}' (${pack.kind})"
          )
        }
        applyCreatorPack(pack)
      }.onFailure { err ->
        uiState.update {
          it.copy(statusBannerMessage = "Mod Pack rejected: ${err.message ?: "Invalid archive"}")
        }
      }
    }
  }

  fun selectVoicePack(voicePresetId: String) {
    scope.launch {
      val (updated, manifest) = withContext(ioDispatcher) {
        val store = repository.setActiveVoicePack(voicePresetId)
        store to resolveVoiceManifestLockedIo(store.activeVoicePackId, store.packs)
      }
      applyVoicePackToManager(updated.activeVoicePackId, manifest)
      uiState.update {
        it.copy(
          activeVoicePackId = updated.activeVoicePackId,
          statusBannerMessage = "Active voice pack: ${updated.activeVoicePackId}"
        )
      }
    }
  }

  fun applyCreatorPack(pack: ModPackSummary) {
    scope.launch {
      val (splatFileName, splatUrl) = withContext(ioDispatcher) {
        val fileName = repository.resolveCreatorPackSplatFileName(pack.packId)
        val url = repository.resolveCreatorPackSplatUrl(pack.packId)
        fileName to url
      }
      if (pack.voicePresetId.isNotBlank()) {
        val (updated, manifest) = withContext(ioDispatcher) {
          val store = repository.setActiveVoicePack(pack.voicePresetId)
          store to resolveVoiceManifestLockedIo(store.activeVoicePackId, store.packs)
        }
        applyVoicePackToManager(updated.activeVoicePackId, manifest)
        uiState.update { it.copy(activeVoicePackId = updated.activeVoicePackId) }
      }
      if (splatUrl != null && splatFileName != null) {
        withContext(ioDispatcher) { repository.setActiveSplatFileName(splatFileName) }
        onSetRoomStage("Gaussian Splat Room")
        viewportController.loadGaussianSplat(splatUrl)
        uiState.update { it.copy(activeSplatName = pack.name) }
      }
      uiState.update {
        it.copy(statusBannerMessage = "Applied Creator Pack '${pack.name}'")
      }
    }
  }

  fun removeCreatorPack(packId: String) {
    scope.launch {
      val (prevActiveSplat, updated, manifest) = withContext(ioDispatcher) {
        val beforeSplat = repository.loadModPackStore().activeSplatFileName
        val store = repository.removeCreatorPack(packId)
        val voiceManifest = resolveVoiceManifestLockedIo(store.activeVoicePackId, store.packs)
        Triple(beforeSplat, store, voiceManifest)
      }
      applyVoicePackToManager(updated.activeVoicePackId, manifest)
      if (prevActiveSplat.isNotBlank() && updated.activeSplatFileName.isBlank()) {
        viewportController.clearGaussianSplat()
      }
      uiState.update {
        it.copy(
          installedModPacks = updated.packs,
          syncedRemoteModPacks = updated.syncedRemotePacks,
          activeVoicePackId = updated.activeVoicePackId,
          activeSplatName = updated.activeSplatFileName.ifBlank { null },
          statusBannerMessage = "Removed Creator Pack '$packId'"
        )
      }
    }
  }

  fun resolveVoiceManifestLockedIo(
    voicePresetId: String,
    installedPacks: List<ModPackSummary>
  ): ModPackManifest? {
    if (VoiceAndLipSyncManager.resolveBuiltInVoicePack(voicePresetId) != null) return null
    val ownerPack = installedPacks.firstOrNull { it.voicePresetId.equals(voicePresetId, ignoreCase = true) }
    return ownerPack?.let { repository.resolveCreatorPackManifest(it.packId) }
  }

  fun applyVoicePackToManager(
    voicePresetId: String,
    manifest: ModPackManifest?
  ) {
    val builtIn = VoiceAndLipSyncManager.resolveBuiltInVoicePack(voicePresetId)
    if (builtIn != null) {
      voiceManager.applyVoicePack(
        packId = builtIn.packId,
        locale = builtIn.locale,
        rateScale = builtIn.rateScale,
        pitchScale = builtIn.pitchScale,
        preferredVoiceName = builtIn.preferredVoiceName
      )
      return
    }
    val locale = if (manifest?.voiceLanguage.equals("ja", ignoreCase = true)) Locale.JAPAN else Locale.US
    voiceManager.applyVoicePack(
      packId = voicePresetId,
      locale = locale,
      rateScale = manifest?.rateScale ?: 1.0f,
      pitchScale = manifest?.pitchScale ?: 1.0f,
      preferredVoiceName = manifest?.preferredVoiceName.orEmpty()
    )
  }
}
