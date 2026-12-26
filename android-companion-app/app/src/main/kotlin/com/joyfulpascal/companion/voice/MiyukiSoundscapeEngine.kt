package com.joyfulpascal.companion.voice

import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import com.joyfulpascal.companion.data.SoundscapeSettings
import kotlin.math.PI
import kotlin.math.exp
import kotlin.math.sin
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch

data class SoundscapeTrackMeta(
  val id: String,
  val title: String,
  val subtitle: String
)

data class SoundscapeUiState(
  val settings: SoundscapeSettings = SoundscapeSettings(),
  val isDucking: Boolean = false,
  val currentDuckGain: Float = 1.0f,
  val tracks: List<SoundscapeTrackMeta> = SoundscapePcmSynthesizer.TRACKS
) {
  val activeTrackTitle: String
    get() = tracks.firstOrNull { it.id == settings.activeTrackId }?.title ?: "Moonlit Study Rhodes"
}

/**
 * Pure Kotlin/math 22050 Hz PCM16 procedural synthesizer for 3 lo-fi tracks + 4 ambient layers
 * with smooth TTS speech ducking (DUCK_GAIN_DURING_SPEECH = 0.30f).
 */
object SoundscapePcmSynthesizer {
  const val SAMPLE_RATE = 22050
  const val DUCK_GAIN_DURING_SPEECH = 0.30f
  const val TRACK_RHODES = "proc_lofi_rhodes"
  const val TRACK_MUSIC_BOX = "proc_music_box"
  const val TRACK_MIDNIGHT_KEYS = "proc_midnight_keys"

  val TRACKS = listOf(
    SoundscapeTrackMeta(TRACK_RHODES, "Moonlit Study Rhodes", "Warm electric piano chords"),
    SoundscapeTrackMeta(TRACK_MUSIC_BOX, "First High Music Box", "Delicate bell harmonics"),
    SoundscapeTrackMeta(TRACK_MIDNIGHT_KEYS, "Snowfall Midnight Keys", "Soft minor-7th night keys")
  )

  private val RHODES_CHORDS = arrayOf(
    floatArrayOf(261.63f, 329.63f, 392.00f, 493.88f), // Cmaj7
    floatArrayOf(220.00f, 261.63f, 329.63f, 392.00f), // Am7
    floatArrayOf(174.61f, 220.00f, 261.63f, 329.63f), // Fmaj7
    floatArrayOf(196.00f, 246.94f, 293.66f, 349.23f)  // G7
  )

  private val MUSIC_BOX_NOTES = floatArrayOf(
    523.25f, 659.25f, 783.99f, 987.77f,
    880.00f, 783.99f, 659.25f, 587.33f
  )

  private val MIDNIGHT_CHORDS = arrayOf(
    floatArrayOf(293.66f, 349.23f, 440.00f, 523.25f), // Dm7
    floatArrayOf(196.00f, 246.94f, 293.66f, 349.23f), // G7
    floatArrayOf(261.63f, 311.13f, 392.00f, 466.16f), // Cm7
    floatArrayOf(233.08f, 293.66f, 349.23f, 440.00f)  // Bbmaj7
  )

  private val CHIME_FREQS = floatArrayOf(1046.50f, 1174.66f, 1318.51f, 1567.98f, 1760.00f)

  class SynthState {
    var sampleIndex: Long = 0L
    var rngState: Long = 0x5EED20261211L
    var rainLp: Float = 0f
    var snowLp: Float = 0f
    var snowLp2: Float = 0f
    var chimeEnvelope: Float = 0f
    var chimeFreq: Float = 1318.51f
    var currentDuckGain: Float = 1.0f

    fun nextFloatSigned(): Float {
      rngState = rngState * 6364136223846793005L + 1442695040888963407L
      val bits = ((rngState ushr 40).toInt() and 0xFFFFFF)
      return (bits / 8388607.5f) - 1.0f
    }
  }

  fun synthesizeFrame(
    outSamples: ShortArray,
    settings: SoundscapeSettings,
    targetDucking: Boolean,
    state: SynthState = SynthState(),
    immediateDuck: Boolean = false
  ): Float {
    val master = settings.masterVolume.coerceIn(0f, 1f)
    val rainVol = settings.rainVolume.coerceIn(0f, 1f)
    val snowVol = settings.snowWindVolume.coerceIn(0f, 1f)
    val chimesVol = settings.windChimesVolume.coerceIn(0f, 1f)
    val nightVol = settings.nightAmbienceVolume.coerceIn(0f, 1f)
    val targetDuck = if (targetDucking) DUCK_GAIN_DURING_SPEECH else 1.0f
    val duckStep = if (immediateDuck) 1.0f else 0.0018f

    for (i in outSamples.indices) {
      if (immediateDuck) {
        state.currentDuckGain = targetDuck
      } else {
        val diff = targetDuck - state.currentDuckGain
        state.currentDuckGain += diff.coerceIn(-duckStep, duckStep)
      }

      val t = state.sampleIndex.toDouble() / SAMPLE_RATE.toDouble()
      val musicSample = if (settings.isPlaying && master > 0.0001f) {
        synthesizeTrackSample(settings.activeTrackId, t, state) * master
      } else {
        0f
      }

      var ambientSample = 0f
      if (rainVol > 0.0001f) {
        val white = state.nextFloatSigned()
        state.rainLp = state.rainLp * 0.82f + white * 0.18f
        ambientSample += state.rainLp * 0.42f * rainVol
      }
      if (snowVol > 0.0001f) {
        val white = state.nextFloatSigned()
        state.snowLp = state.snowLp * 0.96f + white * 0.04f
        state.snowLp2 = state.snowLp2 * 0.985f + state.snowLp * 0.015f
        val gust = 0.55f + 0.45f * sin(2.0 * PI * 0.14 * t).toFloat()
        ambientSample += state.snowLp2 * 0.90f * gust * snowVol
      }
      if (chimesVol > 0.0001f) {
        if ((state.sampleIndex % (SAMPLE_RATE * 2L)) == 0L) {
          val noteIdx = ((state.sampleIndex / (SAMPLE_RATE * 2L)) % CHIME_FREQS.size).toInt()
          state.chimeFreq = CHIME_FREQS[noteIdx]
          state.chimeEnvelope = 1.0f
        }
        state.chimeEnvelope *= 0.99968f
        val bell = (sin(2.0 * PI * state.chimeFreq * t) +
          0.35 * sin(2.0 * PI * state.chimeFreq * 2.01 * t)).toFloat()
        ambientSample += bell * state.chimeEnvelope * 0.18f * chimesVol
      }
      if (nightVol > 0.0001f) {
        val chirpGate = (0.5f + 0.5f * sin(2.0 * PI * 0.45 * t).toFloat()).let { it * it }
        val pulse = 0.5f + 0.5f * sin(2.0 * PI * 18.0 * t).toFloat()
        val carrier = sin(2.0 * PI * 3650.0 * t).toFloat()
        val air = sin(2.0 * PI * 110.0 * t).toFloat() * 0.12f
        ambientSample += (carrier * chirpGate * pulse * 0.09f + air) * nightVol
      }

      val mixed = ((musicSample + ambientSample) * state.currentDuckGain).coerceIn(-0.98f, 0.98f)
      outSamples[i] = (mixed * 32767.0f).toInt().coerceIn(-32768, 32767).toShort()
      state.sampleIndex++
    }

    return state.currentDuckGain
  }

  private fun synthesizeTrackSample(trackId: String, t: Double, state: SynthState): Float {
    return when (trackId) {
      TRACK_MUSIC_BOX -> {
        val stepDuration = 0.55
        val stepIdx = (t / stepDuration).toInt()
        val localT = t - stepIdx * stepDuration
        val freq = MUSIC_BOX_NOTES[stepIdx % MUSIC_BOX_NOTES.size]
        val env = exp(-localT * 4.2).toFloat() * (1f - exp(-localT * 180.0).toFloat())
        val sig = sin(2.0 * PI * freq * t) + 0.30 * sin(2.0 * PI * freq * 2.0 * t)
        (sig.toFloat() * env * 0.28f)
      }
      TRACK_MIDNIGHT_KEYS -> {
        val barDuration = 2.4
        val barIdx = (t / barDuration).toInt()
        val localT = t - barIdx * barDuration
        val chord = MIDNIGHT_CHORDS[barIdx % MIDNIGHT_CHORDS.size]
        val env = exp(-localT * 1.15).toFloat() * (1f - exp(-localT * 45.0).toFloat())
        var sum = 0.0
        for (f in chord) {
          sum += sin(2.0 * PI * f * t) * 0.22 + sin(2.0 * PI * (f * 0.5) * t) * 0.08
        }
        (sum.toFloat() * env * 0.42f)
      }
      else -> {
        // TRACK_RHODES
        val barDuration = 2.0
        val barIdx = (t / barDuration).toInt()
        val localT = t - barIdx * barDuration
        val chord = RHODES_CHORDS[barIdx % RHODES_CHORDS.size]
        val env = exp(-localT * 1.35).toFloat() * (1f - exp(-localT * 60.0).toFloat())
        val tremolo = 0.88f + 0.12f * sin(2.0 * PI * 3.8 * t).toFloat()
        var sum = 0.0
        for (f in chord) {
          sum += sin(2.0 * PI * f * t) * 0.24 + sin(2.0 * PI * (f * 2.0) * t) * 0.06
        }
        val vinylNoise = state.nextFloatSigned() * 0.004f
        (sum.toFloat() * env * tremolo * 0.45f) + vinylNoise
      }
    }
  }
}

class MiyukiSoundscapeEngine(
  private val scope: CoroutineScope,
  initialSettings: SoundscapeSettings = SoundscapeSettings(),
  private val onSettingsPersist: (SoundscapeSettings) -> Unit = {}
) {
  private val _uiState = MutableStateFlow(SoundscapeUiState(settings = initialSettings))
  val uiState: StateFlow<SoundscapeUiState> = _uiState.asStateFlow()

  private val synthState = SoundscapePcmSynthesizer.SynthState()
  @Volatile private var isDuckingFlag: Boolean = false
  @Volatile private var isShutdown: Boolean = false
  private var playbackJob: Job? = null

  init {
    if (shouldRunAudioLoop(initialSettings)) {
      startPlaybackLoopIfNeeded()
    }
  }

  fun setTtsDucking(ducking: Boolean) {
    isDuckingFlag = ducking
    _uiState.update {
      it.copy(
        isDucking = ducking,
        currentDuckGain = if (ducking) SoundscapePcmSynthesizer.DUCK_GAIN_DURING_SPEECH else 1.0f
      )
    }
  }

  fun togglePlayPause() {
    val next = !_uiState.value.settings.isPlaying
    updateSettings(_uiState.value.settings.copy(isPlaying = next))
  }

  fun setPlaying(playing: Boolean) {
    updateSettings(_uiState.value.settings.copy(isPlaying = playing))
  }

  fun selectTrack(trackId: String, autoPlay: Boolean = true, persist: Boolean = true) {
    val validId = SoundscapePcmSynthesizer.TRACKS.firstOrNull { it.id == trackId }?.id
      ?: SoundscapePcmSynthesizer.TRACK_RHODES
    updateSettings(_uiState.value.settings.copy(activeTrackId = validId, isPlaying = autoPlay), persist = persist)
  }

  fun setMasterVolume(volume: Float) {
    updateSettings(_uiState.value.settings.copy(masterVolume = volume.coerceIn(0f, 1f)))
  }

  fun setAmbientVolumes(
    rain: Float = _uiState.value.settings.rainVolume,
    snowWind: Float = _uiState.value.settings.snowWindVolume,
    windChimes: Float = _uiState.value.settings.windChimesVolume,
    nightAmbience: Float = _uiState.value.settings.nightAmbienceVolume
  ) {
    updateSettings(
      _uiState.value.settings.copy(
        rainVolume = rain.coerceIn(0f, 1f),
        snowWindVolume = snowWind.coerceIn(0f, 1f),
        windChimesVolume = windChimes.coerceIn(0f, 1f),
        nightAmbienceVolume = nightAmbience.coerceIn(0f, 1f)
      )
    )
  }

  fun updateSettings(newSettings: SoundscapeSettings, persist: Boolean = true) {
    val clamped = newSettings.copy(
      masterVolume = newSettings.masterVolume.coerceIn(0f, 1f),
      rainVolume = newSettings.rainVolume.coerceIn(0f, 1f),
      snowWindVolume = newSettings.snowWindVolume.coerceIn(0f, 1f),
      windChimesVolume = newSettings.windChimesVolume.coerceIn(0f, 1f),
      nightAmbienceVolume = newSettings.nightAmbienceVolume.coerceIn(0f, 1f)
    )
    _uiState.update { it.copy(settings = clamped) }
    if (persist) {
      onSettingsPersist(clamped)
    }
    if (shouldRunAudioLoop(clamped)) {
      startPlaybackLoopIfNeeded()
    } else {
      stopPlaybackLoop()
    }
  }

  fun shutdown() {
    isShutdown = true
    stopPlaybackLoop()
  }

  private fun shouldRunAudioLoop(s: SoundscapeSettings): Boolean {
    val hasAmbient = s.rainVolume > 0.005f ||
      s.snowWindVolume > 0.005f ||
      s.windChimesVolume > 0.005f ||
      s.nightAmbienceVolume > 0.005f
    return (s.isPlaying && s.masterVolume > 0.005f) || hasAmbient
  }

  private fun startPlaybackLoopIfNeeded() {
    if (isShutdown || playbackJob?.isActive == true) return
    playbackJob = scope.launch(Dispatchers.Default) {
      val frameSize = 1024
      val pcmBuffer = ShortArray(frameSize)
      val audioTrack = createAudioTrackOrNull(frameSize * 4)
      if (audioTrack != null) {
        runCatching { audioTrack.play() }
      }
      try {
        while (isActive && !isShutdown) {
          val settings = _uiState.value.settings
          if (!shouldRunAudioLoop(settings)) break
          val gain = SoundscapePcmSynthesizer.synthesizeFrame(
            outSamples = pcmBuffer,
            settings = settings,
            targetDucking = isDuckingFlag,
            state = synthState
          )
          _uiState.update { it.copy(currentDuckGain = gain, isDucking = isDuckingFlag) }
          if (audioTrack != null) {
            runCatching {
              audioTrack.write(pcmBuffer, 0, pcmBuffer.size, AudioTrack.WRITE_BLOCKING)
            }
          } else {
            delay(46L)
          }
        }
      } finally {
        if (audioTrack != null) {
          runCatching {
            audioTrack.pause()
            audioTrack.flush()
            audioTrack.release()
          }
        }
      }
    }
  }

  private fun stopPlaybackLoop() {
    playbackJob?.cancel()
    playbackJob = null
  }

  private fun createAudioTrackOrNull(bufferBytes: Int): AudioTrack? {
    return runCatching {
      val minBuf = AudioTrack.getMinBufferSize(
        SoundscapePcmSynthesizer.SAMPLE_RATE,
        AudioFormat.CHANNEL_OUT_MONO,
        AudioFormat.ENCODING_PCM_16BIT
      )
      if (minBuf <= 0) return@runCatching null
      val size = maxOf(minBuf, bufferBytes)
      AudioTrack.Builder()
        .setAudioAttributes(
          AudioAttributes.Builder()
            .setUsage(AudioAttributes.USAGE_MEDIA)
            .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
            .build()
        )
        .setAudioFormat(
          AudioFormat.Builder()
            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
            .setSampleRate(SoundscapePcmSynthesizer.SAMPLE_RATE)
            .setChannelMask(AudioFormat.CHANNEL_OUT_MONO)
            .build()
        )
        .setBufferSizeInBytes(size)
        .setTransferMode(AudioTrack.MODE_STREAM)
        .build()
    }.getOrNull()
  }
}
