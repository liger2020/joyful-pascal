package com.joyfulpascal.companion.cinema

import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaCodecList
import android.media.MediaFormat
import android.media.MediaMuxer
import android.os.Build
import java.io.File

/**
 * Round 3 (#11 / U16): Android hardware MediaCodec + MediaMuxer MP4 exporter
 * (`video/av01` -> `video/hevc` -> `video/avc`, 10-bit HDR10 PQ BT.2020 when supported)
 * with injectable [MediaCodecCapabilityProbe] so codec selection, HDR10 signaling,
 * and fallback chains are 100% verifiable in pure JVM unit tests.
 */
data class AndroidMvExportConfig(
  val width: Int = 1920,
  val height: Int = 1080,
  val fps: Int = 60,
  val requestedCodec: String = "auto",
  val hdr10Pq: Boolean = false,
  val bitrateBps: Int = 18_000_000
) {
  fun sanitized(): AndroidMvExportConfig {
    val safeW = (width.coerceIn(160, 3840) and 1.inv()).coerceAtLeast(160)
    val safeH = (height.coerceIn(90, 2160) and 1.inv()).coerceAtLeast(90)
    val safeFps = fps.coerceIn(15, 60)
    val safeBitrate = bitrateBps.coerceIn(2_000_000, 60_000_000)
    return copy(
      width = safeW,
      height = safeH,
      fps = safeFps,
      requestedCodec = requestedCodec.trim().lowercase().ifEmpty { "auto" },
      bitrateBps = safeBitrate
    )
  }
}

data class ProbedCodecMatch(
  val codecName: String,
  val matchedProfile: Int = 0
)

data class ResolvedAndroidEncoderPlan(
  val mimeType: String,
  val codecName: String,
  val hdr10Enabled: Boolean,
  val colorStandard: Int,
  val colorTransfer: Int,
  val colorRange: Int,
  val profile: Int,
  val colorFormat: Int
)

interface MediaCodecCapabilityProbe {
  fun findEncoder(mimeType: String, requireHdr10: Boolean): String?
  fun findEncoderDetailed(mimeType: String, requireHdr10: Boolean): ProbedCodecMatch? {
    val name = findEncoder(mimeType, requireHdr10) ?: return null
    val defaultProfile = if (!requireHdr10) 0 else when (mimeType) {
      AndroidMediaCodecMvExporter.MIME_AV1 -> AndroidMediaCodecMvExporter.AV1_MAIN10_HDR10
      AndroidMediaCodecMvExporter.MIME_HEVC -> AndroidMediaCodecMvExporter.HEVC_MAIN10_HDR10
      else -> 0
    }
    return ProbedCodecMatch(name, defaultProfile)
  }
}

object SystemMediaCodecCapabilityProbe : MediaCodecCapabilityProbe {
  override fun findEncoder(mimeType: String, requireHdr10: Boolean): String? =
    findEncoderDetailed(mimeType, requireHdr10)?.codecName

  override fun findEncoderDetailed(mimeType: String, requireHdr10: Boolean): ProbedCodecMatch? {
    return runCatching {
      val list = MediaCodecList(MediaCodecList.REGULAR_CODECS)
      for (info in list.codecInfos) {
        if (!info.isEncoder) continue
        if (info.supportedTypes.none { it.equals(mimeType, ignoreCase = true) }) continue
        if (!requireHdr10) return@runCatching ProbedCodecMatch(info.name, 0)

        val caps = runCatching { info.getCapabilitiesForType(mimeType) }.getOrNull() ?: continue
        val matched = when (mimeType) {
          MediaFormat.MIMETYPE_VIDEO_AV1 -> {
            if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) null
            else caps.profileLevels.firstOrNull {
              it.profile == MediaCodecInfo.CodecProfileLevel.AV1ProfileMain10HDR10
            } ?: caps.profileLevels.firstOrNull {
              it.profile == MediaCodecInfo.CodecProfileLevel.AV1ProfileMain10
            }
          }
          MediaFormat.MIMETYPE_VIDEO_HEVC -> {
            caps.profileLevels.firstOrNull {
              it.profile == MediaCodecInfo.CodecProfileLevel.HEVCProfileMain10HDR10
            } ?: caps.profileLevels.firstOrNull {
              it.profile == MediaCodecInfo.CodecProfileLevel.HEVCProfileMain10
            }
          }
          else -> null
        }
        if (matched != null) {
          return@runCatching ProbedCodecMatch(info.name, matched.profile)
        }
      }
      null
    }.getOrNull()
  }
}

class AndroidMediaCodecMvExporter(
  private val probe: MediaCodecCapabilityProbe = SystemMediaCodecCapabilityProbe
) {
  fun resolveEncoderPlan(config: AndroidMvExportConfig): ResolvedAndroidEncoderPlan {
    val safe = config.sanitized()
    val mimeChain: List<String> = when (safe.requestedCodec) {
      "av1" -> if (safe.hdr10Pq) listOf(MIME_AV1, MIME_HEVC) else listOf(MIME_AV1, MIME_HEVC, MIME_AVC)
      "hevc" -> if (safe.hdr10Pq) listOf(MIME_HEVC, MIME_AV1) else listOf(MIME_HEVC, MIME_AVC)
      "h264" -> if (safe.hdr10Pq) listOf(MIME_HEVC, MIME_AV1) else listOf(MIME_AVC)
      else -> if (safe.hdr10Pq) listOf(MIME_AV1, MIME_HEVC) else listOf(MIME_AV1, MIME_HEVC, MIME_AVC)
    }

    if (safe.hdr10Pq) {
      for (mime in mimeChain) {
        val match = probe.findEncoderDetailed(mime, requireHdr10 = true)
        if (match != null && match.codecName.isNotBlank()) {
          return ResolvedAndroidEncoderPlan(
            mimeType = mime,
            codecName = match.codecName,
            hdr10Enabled = true,
            colorStandard = COLOR_STANDARD_BT2020,
            colorTransfer = COLOR_TRANSFER_ST2084,
            colorRange = COLOR_RANGE_LIMITED,
            profile = match.matchedProfile,
            colorFormat = COLOR_FORMAT_YUV_P010
          )
        }
      }
    }

    val sdrChain = if (MIME_AVC in mimeChain) mimeChain else mimeChain + MIME_AVC
    for (mime in sdrChain) {
      val match = probe.findEncoderDetailed(mime, requireHdr10 = false)
      if (match != null && match.codecName.isNotBlank()) {
        return ResolvedAndroidEncoderPlan(
          mimeType = mime,
          codecName = match.codecName,
          hdr10Enabled = false,
          colorStandard = COLOR_STANDARD_BT709,
          colorTransfer = COLOR_TRANSFER_SDR_VIDEO,
          colorRange = COLOR_RANGE_LIMITED,
          profile = 0,
          colorFormat = COLOR_FORMAT_YUV420_FLEXIBLE
        )
      }
    }

    return ResolvedAndroidEncoderPlan(
      mimeType = MIME_AVC,
      codecName = "c2.android.avc.encoder",
      hdr10Enabled = false,
      colorStandard = COLOR_STANDARD_BT709,
      colorTransfer = COLOR_TRANSFER_SDR_VIDEO,
      colorRange = COLOR_RANGE_LIMITED,
      profile = 0,
      colorFormat = COLOR_FORMAT_YUV420_FLEXIBLE
    )
  }

  /**
   * Encodes YUV420 / P010 frames into an MP4 file via Android hardware MediaCodec + MediaMuxer.
   * Finalizes codec & muxer (writing the MP4 moov box) BEFORE atomic temp-file promotion.
   */
  fun encodeFramesToMp4(
    outputFile: File,
    config: AndroidMvExportConfig,
    frameCount: Int,
    frameYuvProvider: (Int) -> ByteArray?
  ): Result<ResolvedAndroidEncoderPlan> {
    if (frameCount <= 0) return Result.failure(IllegalArgumentException("frameCount must be > 0"))
    val safe = config.sanitized()
    val plan = resolveEncoderPlan(safe)
    outputFile.parentFile?.mkdirs()
    val tmpFile = File(outputFile.parentFile, "${outputFile.name}.tmp")

    var codec: MediaCodec? = null
    var muxer: MediaMuxer? = null
    var muxerStarted = false
    var trackIndex = -1

    return runCatching {
      val useP010 = plan.hdr10Enabled && Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU
      val format = MediaFormat.createVideoFormat(plan.mimeType, safe.width, safe.height).apply {
        setInteger(
          MediaFormat.KEY_COLOR_FORMAT,
          if (useP010) MediaCodecInfo.CodecCapabilities.COLOR_FormatYUVP010 else MediaCodecInfo.CodecCapabilities.COLOR_FormatYUV420Flexible
        )
        setInteger(MediaFormat.KEY_BIT_RATE, safe.bitrateBps)
        setInteger(MediaFormat.KEY_FRAME_RATE, safe.fps)
        setInteger(MediaFormat.KEY_I_FRAME_INTERVAL, 1)
        setInteger(MediaFormat.KEY_COLOR_STANDARD, plan.colorStandard)
        setInteger(MediaFormat.KEY_COLOR_TRANSFER, plan.colorTransfer)
        setInteger(MediaFormat.KEY_COLOR_RANGE, plan.colorRange)
        if (plan.hdr10Enabled && plan.profile > 0) {
          setInteger(MediaFormat.KEY_PROFILE, plan.profile)
        }
      }

      val activeCodec = MediaCodec.createByCodecName(plan.codecName)
      codec = activeCodec
      activeCodec.configure(format, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE)
      activeCodec.start()
      val activeMuxer = MediaMuxer(tmpFile.absolutePath, MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4)
      muxer = activeMuxer

      val bufInfo = MediaCodec.BufferInfo()
      val frameDurationUs = 1_000_000L / safe.fps.toLong()
      for (i in 0 until frameCount) {
        val yuv = frameYuvProvider(i) ?: break
        val (inIdx, nextTrack, nextStarted) = acquireInputBufferOrDrain(
          activeCodec, activeMuxer, bufInfo, trackIndex, muxerStarted
        )
        trackIndex = nextTrack
        muxerStarted = nextStarted
        if (inIdx < 0) throw IllegalStateException("MediaCodec input buffer timed out at frame $i")
        val inBuf = activeCodec.getInputBuffer(inIdx)
          ?: throw IllegalStateException("MediaCodec returned null input buffer at frame $i")
        inBuf.clear()
        val copyLen = minOf(yuv.size, inBuf.remaining())
        inBuf.put(yuv, 0, copyLen)
        activeCodec.queueInputBuffer(inIdx, 0, copyLen, i * frameDurationUs, 0)

        drainCodec(activeCodec, activeMuxer, bufInfo, trackIndex, muxerStarted, drainUntilEos = false).also { (t, s) ->
          trackIndex = t
          muxerStarted = s
        }
      }

      val (eosIdx, tAfter, sAfter) = acquireInputBufferOrDrain(
        activeCodec, activeMuxer, bufInfo, trackIndex, muxerStarted
      )
      trackIndex = tAfter
      muxerStarted = sAfter
      if (eosIdx < 0) throw IllegalStateException("MediaCodec EOS input buffer timed out")
      activeCodec.queueInputBuffer(eosIdx, 0, 0, frameCount * frameDurationUs, MediaCodec.BUFFER_FLAG_END_OF_STREAM)
      drainCodec(activeCodec, activeMuxer, bufInfo, trackIndex, muxerStarted, drainUntilEos = true)

      // Finalize encoder & MP4 moov box BEFORE promoting tmpFile -> outputFile!
      activeCodec.stop()
      activeCodec.release()
      codec = null
      if (!muxerStarted) throw IllegalStateException("MediaMuxer never received video output format before EOS.")
      activeMuxer.stop()
      activeMuxer.release()
      muxer = null
      muxerStarted = false

      if (!tmpFile.exists() || tmpFile.length() <= 0L) {
        throw IllegalStateException("Finalized MP4 temp file is missing or empty.")
      }
      if (outputFile.exists()) outputFile.delete()
      if (!tmpFile.renameTo(outputFile)) {
        throw IllegalStateException("Failed atomic promotion of MP4 temp file to ${outputFile.absolutePath}")
      }
      plan
    }.also { result ->
      runCatching { codec?.stop() }
      runCatching { codec?.release() }
      runCatching { if (muxerStarted) muxer?.stop() }
      runCatching { muxer?.release() }
      if (result.isFailure) tmpFile.delete()
    }
  }

  private fun acquireInputBufferOrDrain(
    codec: MediaCodec,
    muxer: MediaMuxer,
    bufInfo: MediaCodec.BufferInfo,
    initialTrack: Int,
    initialStarted: Boolean
  ): Triple<Int, Int, Boolean> {
    var track = initialTrack
    var started = initialStarted
    val deadlineNs = System.nanoTime() + 5_000_000_000L
    while (System.nanoTime() < deadlineNs) {
      val idx = codec.dequeueInputBuffer(10_000L)
      if (idx >= 0) return Triple(idx, track, started)
      drainCodec(codec, muxer, bufInfo, track, started, drainUntilEos = false).also { (t, s) ->
        track = t
        started = s
      }
    }
    return Triple(-1, track, started)
  }

  private fun drainCodec(
    codec: MediaCodec,
    muxer: MediaMuxer,
    bufInfo: MediaCodec.BufferInfo,
    initialTrack: Int,
    initialStarted: Boolean,
    drainUntilEos: Boolean
  ): Pair<Int, Boolean> {
    var track = initialTrack
    var started = initialStarted
    val deadlineNs = System.nanoTime() + 5_000_000_000L
    while (System.nanoTime() < deadlineNs) {
      val outIdx = codec.dequeueOutputBuffer(bufInfo, if (drainUntilEos) 10_000L else 0L)
      if (outIdx == MediaCodec.INFO_TRY_AGAIN_LATER) {
        if (!drainUntilEos) break
      } else if (outIdx == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
        if (!started) {
          track = muxer.addTrack(codec.outputFormat)
          muxer.start()
          started = true
        }
      } else if (outIdx >= 0) {
        val outBuf = codec.getOutputBuffer(outIdx)
        if (outBuf != null && bufInfo.size > 0 && started && (bufInfo.flags and MediaCodec.BUFFER_FLAG_CODEC_CONFIG) == 0) {
          outBuf.position(bufInfo.offset)
          outBuf.limit(bufInfo.offset + bufInfo.size)
          muxer.writeSampleData(track, outBuf, bufInfo)
        }
        codec.releaseOutputBuffer(outIdx, false)
        if ((bufInfo.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM) != 0) break
      }
    }
    return track to started
  }

  companion object {
    const val MIME_AV1 = "video/av01"
    const val MIME_HEVC = "video/hevc"
    const val MIME_AVC = "video/avc"
    const val COLOR_STANDARD_BT709 = 1
    const val COLOR_STANDARD_BT2020 = 6
    const val COLOR_TRANSFER_SDR_VIDEO = 3
    const val COLOR_TRANSFER_ST2084 = 6
    const val COLOR_RANGE_LIMITED = 2
    const val COLOR_FORMAT_YUV420_FLEXIBLE = 2135033992
    const val COLOR_FORMAT_YUV_P010 = 54
    const val AV1_MAIN10 = 2
    const val AV1_MAIN10_HDR10 = 4096
    const val HEVC_MAIN10 = 2
    const val HEVC_MAIN10_HDR10 = 4096
  }
}
