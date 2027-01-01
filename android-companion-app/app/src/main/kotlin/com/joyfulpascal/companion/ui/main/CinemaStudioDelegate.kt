package com.joyfulpascal.companion.ui.main

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import com.joyfulpascal.companion.cinema.AndroidMediaCodecMvExporter
import com.joyfulpascal.companion.cinema.AndroidMvExportConfig
import com.joyfulpascal.companion.cinema.HdrPhotoBurstBlender
import com.joyfulpascal.companion.cinema.ResolvedAndroidEncoderPlan
import com.joyfulpascal.companion.data.CinemaCameraKeyframe
import com.joyfulpascal.companion.data.CinemaCueEvent
import com.joyfulpascal.companion.data.CinemaStudioPrefsState
import com.joyfulpascal.companion.data.CinemaTimelineDocument
import com.joyfulpascal.companion.data.CinemaTimelineEvaluator
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.PhotoDiaryEntrySummary
import com.joyfulpascal.companion.ui.components.SnapshotCapturedPayload
import com.joyfulpascal.companion.ui.components.VrmViewportController
import java.io.ByteArrayOutputStream
import java.io.File
import java.util.Base64
import java.util.UUID
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Deferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.add
import kotlinx.serialization.json.addJsonObject
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import kotlinx.serialization.json.putJsonArray

data class CinemaStudioUiState(
  val prefs: CinemaStudioPrefsState = CinemaStudioPrefsState(),
  val scrubBeat: Float = 0f,
  val isPreviewActive: Boolean = false,
  val isCapturingHdrBurst: Boolean = false,
  val encoderPlan: ResolvedAndroidEncoderPlan? = null,
  val statusNote: String = "Non-Linear Timeline 2.0 & 3/5-EV HDR Burst ready."
)

/**
 * Round 3 (#11 / U16): Dedicated ViewModel delegate for Non-Linear MV Timeline 2.0,
 * Android MediaCodec AV1/HEVC HDR10 encoding, and true multi-EV Mertens HDR Photo Burst.
 * Keeps MainScreenViewModel strictly below 1,350 lines.
 */
class CinemaStudioDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
  private val repository: DataRepository,
  private val viewportController: VrmViewportController,
  private val isBlockedByAsmr: () -> Boolean = { false },
  private val onStatusBanner: (String) -> Unit = {},
  private val onPhotoDiaryRefreshed: (List<PhotoDiaryEntrySummary>, List<PhotoDiaryEntrySummary>, String) -> Unit = { _, _, _ -> },
  private val exporter: AndroidMediaCodecMvExporter = AndroidMediaCodecMvExporter(),
  private val decodeImageToArgb: (ByteArray) -> Triple<IntArray, Int, Int>? = ::decodeAndroidBitmapToArgb,
  private val encodeArgbToJpeg: (IntArray, Int, Int) -> ByteArray? = ::encodeAndroidArgbToJpeg
) {
  private val json = Json { encodeDefaults = true; ignoreUnknownKeys = true }
  private val _state = MutableStateFlow(CinemaStudioUiState())
  val state: StateFlow<CinemaStudioUiState> = _state.asStateFlow()

  private var cueCycle = 0
  private var burstTimeoutJob: Job? = null
  private var pendingBurstEvs: List<Float> = emptyList()
  private var pendingBurstIndex: Int = 0
  private val pendingBurstDecodeJobs = mutableListOf<Deferred<Triple<IntArray, Int, Int>?>>()
  private var lastBurstMeta: SnapshotCapturedPayload? = null

  init {
    scope.launch(ioDispatcher) {
      val loaded = runCatching { repository.loadCinemaStudioState() }.getOrDefault(CinemaStudioPrefsState())
      val plan = resolvePlanFor(loaded)
      _state.update { it.copy(prefs = loaded, encoderPlan = plan) }
    }
  }

  fun scrubBeat(beat: Float) {
    val cur = _state.value
    val tl = cur.prefs.activeTimeline
    val snapped = CinemaTimelineEvaluator.snapBeat(beat, tl.beatSnapDivision).coerceIn(0f, tl.durationBeats)
    if (isBlockedByAsmr()) {
      stopPreview()
      return
    }
    _state.update { it.copy(scrubBeat = snapped, isPreviewActive = true) }
    val sample = CinemaTimelineEvaluator.evaluateCamera(tl.keyframes, snapped)
    val payloadJson = buildCinemaCameraPayloadJson(
      snapped, sample.position, sample.target, sample.fov, sample.rollDeg, sample.bokehEnabled, tl.cues
    )
    viewportController.evaluateCinemaCameraJson(payloadJson)
  }

  fun stopPreview() {
    cancelPendingHdrBurst()
    _state.update { it.copy(isPreviewActive = false) }
    viewportController.clearCinemaCamera()
  }

  fun addKeyframeAtPlayhead(hardCut: Boolean) {
    val cur = _state.value
    val tl = cur.prefs.activeTimeline
    val beat = CinemaTimelineEvaluator.snapBeat(cur.scrubBeat, tl.beatSnapDivision)
    val sample = CinemaTimelineEvaluator.evaluateCamera(tl.keyframes, beat)
    val kf = CinemaCameraKeyframe(
      keyframeId = "kf_${UUID.randomUUID().toString().take(8)}",
      beat = beat,
      position = sample.position,
      target = sample.target,
      fov = sample.fov,
      rollDeg = sample.rollDeg,
      bokehEnabled = sample.bokehEnabled,
      autoFocusEye = sample.autoFocusEye,
      focusDistance = sample.focusDistance,
      aperture = sample.aperture,
      focalLength = sample.focalLength,
      hardCut = hardCut
    )
    updateTimeline(tl.copy(keyframes = tl.keyframes + kf), "Added ${if (hardCut) "Hard Cut" else "Spline"} KF @ ${"%.2f".format(beat)}b")
  }

  fun deleteNearestKeyframe() {
    val cur = _state.value
    val tl = cur.prefs.activeTimeline
    if (tl.keyframes.size <= 1) return
    val nearestIdx = tl.keyframes.indices.minByOrNull { kotlin.math.abs(tl.keyframes[it].beat - cur.scrubBeat) } ?: return
    val nextKfs = tl.keyframes.filterIndexed { i, _ -> i != nearestIdx }
    updateTimeline(tl.copy(keyframes = nextKfs), "Removed camera keyframe.")
  }

  fun addQuickCueAtPlayhead(kind: String) {
    val cur = _state.value
    val tl = cur.prefs.activeTimeline
    val beat = CinemaTimelineEvaluator.snapBeat(cur.scrubBeat, tl.beatSnapDivision)
    cueCycle++
    val (payload, dur) = when (kind) {
      "Wardrobe" -> listOf("crystal_idol", "cozy_knit", "dress_shirt", "honor")[cueCycle % 4] to 0f
      "Weather" -> listOf("CherryBlossoms", "ShootingStars", "Snowflakes", "LightRain")[cueCycle % 4] to 0f
      "Expression" -> listOf("happy", "surprised", "relaxed", "neutral")[cueCycle % 4] to 4f
      "SparkleBurst" -> "burst" to 2f
      else -> listOf("Studio Stage", "Night Balcony", "Modern Loft", "Cafe Window")[cueCycle % 4] to 0f
    }
    val cue = CinemaCueEvent(
      cueId = "cue_${UUID.randomUUID().toString().take(8)}",
      beat = beat,
      durationBeats = dur,
      kind = kind,
      payload = payload,
      floatValue = 0.9f
    )
    updateTimeline(tl.copy(cues = tl.cues + cue), "Added $kind ($payload) @ ${"%.2f".format(beat)}b")
  }

  fun cycleExportResolution() {
    val cur = _state.value.prefs
    val next = when (cur.exportResolution) {
      "1080p60" -> "1440p60"
      "1440p60" -> "4K60"
      else -> "1080p60"
    }
    updatePrefs(cur.copy(exportResolution = next), "Export target: $next")
  }

  fun cycleExportCodec() {
    val cur = _state.value.prefs
    val next = when (cur.exportCodec) {
      "auto" -> "av1"
      "av1" -> "hevc"
      "hevc" -> "h264"
      else -> "auto"
    }
    updatePrefs(cur.copy(exportCodec = next), "Encoder preference: ${next.uppercase()}")
  }

  fun toggleHdr10() {
    val cur = _state.value.prefs
    val next = !cur.exportHdr10
    updatePrefs(cur.copy(exportHdr10 = next), if (next) "10-bit HDR10 PQ BT.2020 enabled" else "8-bit SDR mode")
  }

  fun selectAspectPreset(preset: String) {
    val cur = _state.value.prefs
    updatePrefs(cur.copy(photoAspectPreset = preset), "Photo aspect: $preset")
  }

  fun toggleBracketCount() {
    val cur = _state.value.prefs
    val next = if (cur.hdrBracketCount >= 5) 3 else 5
    updatePrefs(cur.copy(hdrBracketCount = next), "HDR Burst brackets: $next EV")
  }

  /**
   * Starts a genuine multi-EV exposure-bracket capture sequence across the 3D viewport,
   * sweeping exposure bias via `window.MiyukiCinemaBridge.setCinemaExposureBias(ev)` / Unity Vulkan
   * and fusing the collected brackets with [HdrPhotoBurstBlender.fuseExposureBracketsArgb].
   */
  fun startHdrBurstCapture(timeoutMs: Long = 10_000L): Boolean {
    if (_state.value.isCapturingHdrBurst) return false
    if (isBlockedByAsmr()) {
      onStatusBanner("HDR Burst paused during Option 1 ASMR head-rest.")
      return false
    }
    val prefs = _state.value.prefs
    pendingBurstEvs = if (prefs.hdrBracketCount >= 5) listOf(-2.0f, -1.0f, 0.0f, 1.0f, 2.0f) else listOf(-1.5f, 0.0f, 1.5f)
    pendingBurstIndex = 0
    pendingBurstDecodeJobs.forEach { it.cancel() }
    pendingBurstDecodeJobs.clear()
    lastBurstMeta = null
    _state.update { it.copy(isCapturingHdrBurst = true, statusNote = "Capturing ${pendingBurstEvs.size}-EV HDR Burst...") }

    burstTimeoutJob?.cancel()
    burstTimeoutJob = scope.launch {
      delay(timeoutMs.coerceAtLeast(250L))
      if (_state.value.isCapturingHdrBurst) {
        cancelPendingHdrBurst("HDR Burst timed out; restored exposure.")
      }
    }
    requestNextBurstBracket()
    return true
  }

  /**
   * Intercepts viewport snapshot frames while a multi-EV HDR burst is active, returning `true`
   * if consumed so standard single-shot Photo Diary handling skips intermediate EV brackets.
   */
  fun consumeHdrBurstFrameIfActive(payload: SnapshotCapturedPayload): Boolean {
    if (!_state.value.isCapturingHdrBurst || pendingBurstEvs.isEmpty()) return false
    val raw = payload.dataUrl.trim().substringAfter("base64,", "")
    if (raw.isBlank()) {
      cancelPendingHdrBurst("HDR Burst frame invalid; restored exposure.")
      return true
    }

    // BP-19: Offload Base64 + BitmapFactory + getPixels decoding asynchronously onto ioDispatcher
    // in bracket order so Main thread never blocks during 3/5-EV HDR burst captures.
    val decodeJob = scope.async(ioDispatcher) {
      val decodedBytes = runCatching {
        Base64.getDecoder().decode(raw.replace("\n", "").replace("\r", ""))
      }.getOrNull()
      decodedBytes?.let { decodeImageToArgb(it) }
    }
    pendingBurstDecodeJobs.add(decodeJob)
    lastBurstMeta = payload
    pendingBurstIndex++
    if (pendingBurstIndex < pendingBurstEvs.size) {
      requestNextBurstBracket()
      return true
    }

    // All EV brackets captured -> immediately restore neutral 0 EV exposure and fuse asynchronously via Mertens!
    burstTimeoutJob?.cancel()
    burstTimeoutJob = null
    viewportController.setCinemaExposureBias(0.0f)
    val decodeJobsCopy = pendingBurstDecodeJobs.toList()
    val meta = lastBurstMeta ?: payload
    val prefs = _state.value.prefs
    pendingBurstDecodeJobs.clear()
    pendingBurstEvs = emptyList()
    pendingBurstIndex = 0
    _state.update { it.copy(isCapturingHdrBurst = false, statusNote = "Fusing ${decodeJobsCopy.size}-EV Mertens HDR...") }

    scope.launch {
      val decodedFrames = withContext(ioDispatcher) { decodeJobsCopy.awaitAll() }
      if (decodedFrames.any { it == null } || decodedFrames.isEmpty()) {
        _state.update { it.copy(statusNote = "HDR Burst decode failed; restored exposure.") }
        return@launch
      }
      val framesCopy = decodedFrames.filterNotNull()
      val (fusedBytes, cropLabel) = withContext(ioDispatcher) {
        val baseW = framesCopy[0].second
        val baseH = framesCopy[0].third
        val aligned = framesCopy.filter { it.second == baseW && it.third == baseH }.map { it.first }
        val (fusedArgb, crop) = HdrPhotoBurstBlender.fuseExposureBracketsArgb(aligned, baseW, baseH, prefs.photoAspectPreset)
        val encoded = encodeArgbToJpeg(fusedArgb, crop.width, crop.height)
        encoded to "${crop.width}x${crop.height}"
      }
      if (fusedBytes == null || fusedBytes.isEmpty()) {
        _state.update { it.copy(statusNote = "HDR Burst encoding failed.") }
        return@launch
      }
      val entry = PhotoDiaryEntrySummary(
        entryId = "",
        title = "${meta.stage.ifBlank { "Studio" }} HDR Burst (${framesCopy.size}EV)",
        caption = "Mertens HDR Fusion • ${prefs.photoAspectPreset.removePrefix("Ratio")} ($cropLabel)",
        mood = meta.emotion.ifBlank { "neutral" },
        stagePreset = meta.stage.ifBlank { "Cozy Study Desk" },
        weather = "Clear",
        characterNames = "Shiba Miyuki",
        contentHash = "",
        capturedAtMs = System.currentTimeMillis(),
        sourceDevice = "Android"
      )
      val saveRes = withContext(ioDispatcher) { repository.savePhotoDiaryEntry(entry, fusedBytes) }
      val store = withContext(ioDispatcher) { repository.loadPhotoDiaryStore() }
      saveRes.onSuccess { saved ->
        val note = "Saved ${framesCopy.size}-EV HDR Burst '${saved.title}' ($cropLabel)!"
        _state.update { it.copy(statusNote = note) }
        onPhotoDiaryRefreshed(store.entries, store.syncedRemoteSummaries, note)
      }.onFailure { err ->
        val note = "HDR Burst save failed: ${err.message ?: "encryption error"}"
        _state.update { it.copy(statusNote = note) }
        onStatusBanner(note)
      }
    }
    return true
  }

  /**
   * Exports timeline frames via hardware MediaCodec + MediaMuxer using the active export preferences.
   */
  suspend fun exportTimelineMp4(
    outputFile: File,
    frameCount: Int,
    frameYuvProvider: (Int) -> ByteArray?
  ): Result<ResolvedAndroidEncoderPlan> = withContext(ioDispatcher) {
    val prefs = _state.value.prefs
    val (w, h, fps) = resolutionTriple(prefs.exportResolution)
    val cfg = AndroidMvExportConfig(
      width = w,
      height = h,
      fps = fps,
      requestedCodec = prefs.exportCodec,
      hdr10Pq = prefs.exportHdr10
    )
    exporter.encodeFramesToMp4(outputFile, cfg, frameCount, frameYuvProvider)
  }

  fun onHostPaused() {
    cancelPendingHdrBurst()
    if (_state.value.isPreviewActive) {
      stopPreview()
    } else {
      viewportController.setCinemaExposureBias(0.0f)
    }
  }

  private fun requestNextBurstBracket() {
    val ev = pendingBurstEvs.getOrNull(pendingBurstIndex) ?: 0.0f
    viewportController.setCinemaExposureBias(ev)
    viewportController.captureCinemaFrame(1080, 0.94f)
  }

  private fun cancelPendingHdrBurst(reason: String? = null) {
    burstTimeoutJob?.cancel()
    burstTimeoutJob = null
    if (_state.value.isCapturingHdrBurst || pendingBurstEvs.isNotEmpty() || pendingBurstDecodeJobs.isNotEmpty()) {
      pendingBurstEvs = emptyList()
      pendingBurstIndex = 0
      pendingBurstDecodeJobs.forEach { it.cancel() }
      pendingBurstDecodeJobs.clear()
      lastBurstMeta = null
      viewportController.setCinemaExposureBias(0.0f)
      _state.update { it.copy(isCapturingHdrBurst = false, statusNote = reason ?: it.statusNote) }
    }
  }

  private fun updateTimeline(nextDoc: CinemaTimelineDocument, note: String) {
    val cur = _state.value.prefs
    updatePrefs(cur.copy(activeTimeline = nextDoc.sanitized()), note)
  }

  private fun updatePrefs(next: CinemaStudioPrefsState, note: String) {
    val safe = next.sanitized()
    val plan = resolvePlanFor(safe)
    _state.update { it.copy(prefs = safe, encoderPlan = plan, statusNote = note) }
    scope.launch(ioDispatcher) {
      runCatching { repository.saveCinemaStudioState(safe) }
    }
  }

  private fun resolvePlanFor(prefs: CinemaStudioPrefsState): ResolvedAndroidEncoderPlan {
    val (w, h, fps) = resolutionTriple(prefs.exportResolution)
    return exporter.resolveEncoderPlan(
      AndroidMvExportConfig(
        width = w,
        height = h,
        fps = fps,
        requestedCodec = prefs.exportCodec,
        hdr10Pq = prefs.exportHdr10
      )
    )
  }

  private fun resolutionTriple(res: String): Triple<Int, Int, Int> = when (res) {
    "4K60" -> Triple(3840, 2160, 60)
    "1440p60" -> Triple(2560, 1440, 60)
    else -> Triple(1920, 1080, 60)
  }

  private fun buildCinemaCameraPayloadJson(
    beat: Float,
    pos: List<Float>,
    tgt: List<Float>,
    fov: Float,
    rollDeg: Float,
    bokeh: Boolean,
    cues: List<CinemaCueEvent>
  ): String {
    val obj = buildJsonObject {
      put("beat", beat)
      putJsonArray("position") { pos.forEach { add(it) } }
      putJsonArray("target") { tgt.forEach { add(it) } }
      put("fov", fov)
      put("rollDeg", rollDeg)
      put("bokehEnabled", bokeh)
      putJsonArray("cues") {
        cues.forEach { c ->
          addJsonObject {
            put("cueId", c.cueId)
            put("beat", c.beat)
            put("durationBeats", c.durationBeats)
            put("kind", c.kind)
            put("payload", c.payload)
            put("floatValue", c.floatValue)
          }
        }
      }
    }
    return json.encodeToString(obj)
  }

  companion object {
    private fun decodeAndroidBitmapToArgb(bytes: ByteArray): Triple<IntArray, Int, Int>? {
      val bmp = runCatching { BitmapFactory.decodeByteArray(bytes, 0, bytes.size) }.getOrNull() ?: return null
      return try {
        val w = bmp.width
        val h = bmp.height
        if (w <= 0 || h <= 0) return null
        val argb = IntArray(w * h)
        bmp.getPixels(argb, 0, w, 0, 0, w, h)
        Triple(argb, w, h)
      } finally {
        bmp.recycle()
      }
    }

    private fun encodeAndroidArgbToJpeg(argb: IntArray, width: Int, height: Int): ByteArray? {
      if (argb.isEmpty() || width <= 0 || height <= 0) return null
      val bmp = runCatching { Bitmap.createBitmap(argb, width, height, Bitmap.Config.ARGB_8888) }.getOrNull() ?: return null
      return try {
        val baos = ByteArrayOutputStream()
        if (bmp.compress(Bitmap.CompressFormat.JPEG, 92, baos)) baos.toByteArray() else null
      } finally {
        bmp.recycle()
      }
    }
  }
}
