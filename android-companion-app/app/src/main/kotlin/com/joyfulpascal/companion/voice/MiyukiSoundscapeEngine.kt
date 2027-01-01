package com.joyfulpascal.companion.voice

import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import com.joyfulpascal.companion.data.SoundscapeSettings
import java.util.concurrent.atomic.AtomicLong
import java.util.concurrent.atomic.AtomicReference
import kotlin.math.PI
import kotlin.math.exp
import kotlin.math.sin
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch

data class MoodWeatherAudioOverlay(
  val rainOffset: Float = 0f,
  val snowOffset: Float = 0f,
  val chimesOffset: Float = 0f,
  val nightOffset: Float = 0f,
  val padWarmth01: Float = 0f
) {
  val hasAnyAudio: Boolean
    get() = rainOffset > 0.005f || snowOffset > 0.005f || chimesOffset > 0.005f || nightOffset > 0.005f

  fun sanitized(): MoodWeatherAudioOverlay = MoodWeatherAudioOverlay(
    rainOffset = if (!rainOffset.isFinite()) 0f else rainOffset.coerceIn(0f, 1f),
    snowOffset = if (!snowOffset.isFinite()) 0f else snowOffset.coerceIn(0f, 1f),
    chimesOffset = if (!chimesOffset.isFinite()) 0f else chimesOffset.coerceIn(0f, 1f),
    nightOffset = if (!nightOffset.isFinite()) 0f else nightOffset.coerceIn(0f, 1f),
    padWarmth01 = if (!padWarmth01.isFinite()) 0f else padWarmth01.coerceIn(0f, 1f)
  )
}

/**
 * Feature #14 (C2): Non-destructive Live Score percussion softening & warm pad bed overlay.
 */
data class FlowGuardianAudioProfile(
  val drumStrip01: Float = 0f,
  val padWarmth01: Float = 0f
) {
  fun sanitized(): FlowGuardianAudioProfile = FlowGuardianAudioProfile(
    drumStrip01 = if (!drumStrip01.isFinite()) 0f else drumStrip01.coerceIn(0f, 1f),
    padWarmth01 = if (!padWarmth01.isFinite()) 0f else padWarmth01.coerceIn(0f, 1f)
  )
}

/**
 * Feature #17 (C6): Non-destructive Sleep Sanctuary audio profile adding gentle 1/f pink-noise
 * sleep bed, lullaby warmth low-pass softening, and smooth exponential fadeout down to 0.0 silence.
 */
data class SleepSanctuaryAudioProfile(
  val isActive: Boolean = false,
  val lullabyWarmth01: Float = 0f,
  val pinkSleepBed01: Float = 0f,
  val sleepFadeGain01: Float = 1f
) {
  val hasSleepBed: Boolean
    get() = isActive && pinkSleepBed01 > 0.005f && sleepFadeGain01 > 0.002f

  fun sanitized(): SleepSanctuaryAudioProfile = SleepSanctuaryAudioProfile(
    isActive = isActive,
    lullabyWarmth01 = if (!lullabyWarmth01.isFinite()) 0f else lullabyWarmth01.coerceIn(0f, 1f),
    pinkSleepBed01 = if (!pinkSleepBed01.isFinite()) 0f else pinkSleepBed01.coerceIn(0f, 1f),
    sleepFadeGain01 = if (!sleepFadeGain01.isFinite()) 1f else sleepFadeGain01.coerceIn(0f, 1f)
  )
}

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
    @Volatile var currentDuckGain: Float = 1.0f
    var musicWarmLp: Float = 0f
    var musicWarmLp2: Float = 0f
    var curRainOffset: Float = 0f
    var curSnowOffset: Float = 0f
    var curChimesOffset: Float = 0f
    var curNightOffset: Float = 0f
    var curPadWarmth: Float = 0f
    var curFlowDrumStrip: Float = 0f
    var curFlowPadWarmth: Float = 0f
    var curSleepWarmth: Float = 0f
    var curSleepPinkBed: Float = 0f
    @Volatile var curSleepFadeGain: Float = 1f
    var pinkB0: Float = 0f
    var pinkB1: Float = 0f
    var pinkB2: Float = 0f
    var pinkLp: Float = 0f
    val acousticDelayBuf: FloatArray = FloatArray(2048)
    var acousticDelayWrite: Int = 0
    var acousticCombLp: Float = 0f
    var acousticWasActive: Boolean = false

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
    immediateDuck: Boolean = false,
    moodOverlay: MoodWeatherAudioOverlay = MoodWeatherAudioOverlay(),
    flowProfile: FlowGuardianAudioProfile = FlowGuardianAudioProfile(),
    sleepProfile: SleepSanctuaryAudioProfile = SleepSanctuaryAudioProfile(),
    roomAcoustics: com.joyfulpascal.companion.ai.RoomAcousticProfile = com.joyfulpascal.companion.ai.RoomAcousticProfile.DRY_OFF
  ): Float {
    val master = settings.masterVolume.coerceIn(0f, 1f)
    val baseRain = settings.rainVolume.coerceIn(0f, 1f)
    val baseSnow = settings.snowWindVolume.coerceIn(0f, 1f)
    val baseChimes = settings.windChimesVolume.coerceIn(0f, 1f)
    val baseNight = settings.nightAmbienceVolume.coerceIn(0f, 1f)
    val safeOverlay = moodOverlay.sanitized()
    val safeFlow = flowProfile.sanitized()
    val safeSleep = sleepProfile.sanitized()
    val targetSleepWarmth = if (safeSleep.isActive) safeSleep.lullabyWarmth01 else 0f
    val targetSleepPink = if (safeSleep.isActive) safeSleep.pinkSleepBed01 else 0f
    val targetSleepFade = if (safeSleep.isActive) safeSleep.sleepFadeGain01 else 1f
    // ~2.0 s smooth fade across 22,050 Hz PCM frames without abrupt audio clicks
    val overlayStep = if (immediateDuck) 1.0f else 0.00002f
    val targetDuck = if (targetDucking) DUCK_GAIN_DURING_SPEECH else 1.0f
    val duckStep = if (immediateDuck) 1.0f else 0.0018f

    // Hoist finite-guarded room acoustics params outside the sample loop; flush stale buffer on disable
    val safeWet = if (roomAcoustics.isActive && roomAcoustics.wetMix01.isFinite()) roomAcoustics.wetMix01.coerceIn(0f, 0.36f) else 0f
    val acousticsActive = safeWet > 0.001f
    if (!acousticsActive && state.acousticWasActive) {
      state.acousticDelayBuf.fill(0f)
      state.acousticCombLp = 0f
      state.acousticDelayWrite = 0
      state.acousticWasActive = false
    } else if (acousticsActive) {
      state.acousticWasActive = true
    }
    val safePreMs = if (roomAcoustics.preDelayMs.isFinite()) roomAcoustics.preDelayMs.coerceIn(4f, 32f) else 6f
    val safeEarlyGain = if (roomAcoustics.earlyReflectionGain01.isFinite()) roomAcoustics.earlyReflectionGain01.coerceIn(0f, 0.45f) else 0.16f
    val safeRt60 = if (roomAcoustics.rt60Sec.isFinite()) roomAcoustics.rt60Sec.coerceIn(0.14f, 1.65f) else 0.26f
    val safeDamp = if (roomAcoustics.highFreqDamping01.isFinite()) roomAcoustics.highFreqDamping01.coerceIn(0.20f, 0.88f) else 0.65f
    val acBuf = state.acousticDelayBuf
    val acMask = acBuf.size - 1
    val acTap1 = (SAMPLE_RATE * (safePreMs * 0.001f)).toInt().coerceIn(16, acBuf.size - 32)
    val acTap2 = (acTap1 + (SAMPLE_RATE * 0.011f).toInt()).coerceIn(32, acBuf.size - 16)
    val acFb = (0.15f + (safeRt60 / 1.65f) * 0.42f).coerceIn(0.10f, 0.58f)
    val acDryScale = 1f - safeWet * 0.22f

    for (i in outSamples.indices) {
      if (immediateDuck) {
        state.currentDuckGain = targetDuck
        state.curRainOffset = safeOverlay.rainOffset
        state.curSnowOffset = safeOverlay.snowOffset
        state.curChimesOffset = safeOverlay.chimesOffset
        state.curNightOffset = safeOverlay.nightOffset
        state.curPadWarmth = safeOverlay.padWarmth01
        state.curFlowDrumStrip = safeFlow.drumStrip01
        state.curFlowPadWarmth = safeFlow.padWarmth01
        state.curSleepWarmth = targetSleepWarmth
        state.curSleepPinkBed = targetSleepPink
        state.curSleepFadeGain = targetSleepFade
      } else {
        val diff = targetDuck - state.currentDuckGain
        state.currentDuckGain += diff.coerceIn(-duckStep, duckStep)
        state.curRainOffset += (safeOverlay.rainOffset - state.curRainOffset).coerceIn(-overlayStep, overlayStep)
        state.curSnowOffset += (safeOverlay.snowOffset - state.curSnowOffset).coerceIn(-overlayStep, overlayStep)
        state.curChimesOffset += (safeOverlay.chimesOffset - state.curChimesOffset).coerceIn(-overlayStep, overlayStep)
        state.curNightOffset += (safeOverlay.nightOffset - state.curNightOffset).coerceIn(-overlayStep, overlayStep)
        state.curPadWarmth += (safeOverlay.padWarmth01 - state.curPadWarmth).coerceIn(-overlayStep, overlayStep)
        state.curFlowDrumStrip += (safeFlow.drumStrip01 - state.curFlowDrumStrip).coerceIn(-overlayStep, overlayStep)
        state.curFlowPadWarmth += (safeFlow.padWarmth01 - state.curFlowPadWarmth).coerceIn(-overlayStep, overlayStep)
        state.curSleepWarmth += (targetSleepWarmth - state.curSleepWarmth).coerceIn(-overlayStep, overlayStep)
        state.curSleepPinkBed += (targetSleepPink - state.curSleepPinkBed).coerceIn(-overlayStep, overlayStep)
        state.curSleepFadeGain += (targetSleepFade - state.curSleepFadeGain).coerceIn(-overlayStep, overlayStep)
      }

      val rainVol = (baseRain + state.curRainOffset).coerceIn(0f, 1f)
      val snowVol = (baseSnow + state.curSnowOffset).coerceIn(0f, 1f)
      val chimesVol = (baseChimes + state.curChimesOffset).coerceIn(0f, 1f)
      val nightVol = (baseNight + state.curNightOffset).coerceIn(0f, 1f)

      val t = state.sampleIndex.toDouble() / SAMPLE_RATE.toDouble()
      val rawMusic = if (settings.isPlaying && master > 0.0001f) {
        synthesizeTrackSample(settings.activeTrackId, t, state) * master
      } else {
        0f
      }
      val effectiveWarmth = maxOf(state.curPadWarmth, maxOf(state.curFlowPadWarmth, state.curSleepWarmth))
      val effectiveSoftStrip = maxOf(state.curFlowDrumStrip, state.curSleepWarmth * 0.72f)
      val musicSample = if (effectiveWarmth > 0.05f || effectiveSoftStrip > 0.05f) {
        val alpha = (0.28f - effectiveSoftStrip * 0.16f).coerceIn(0.08f, 0.28f)
        state.musicWarmLp = state.musicWarmLp * (1f - alpha) + rawMusic * alpha
        state.musicWarmLp2 = state.musicWarmLp2 * (1f - alpha) + state.musicWarmLp * alpha
        val lpMix = maxOf(effectiveWarmth * 0.35f, effectiveSoftStrip * 0.72f).coerceIn(0f, 0.85f)
        rawMusic * (1f - lpMix) + state.musicWarmLp2 * lpMix
      } else {
        rawMusic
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

      if (state.curSleepPinkBed > 0.001f) {
        val white = state.nextFloatSigned()
        state.pinkB0 = 0.99765f * state.pinkB0 + white * 0.0990460f
        state.pinkB1 = 0.96300f * state.pinkB1 + white * 0.2965164f
        state.pinkB2 = 0.57000f * state.pinkB2 + white * 1.0526913f
        val pink = (state.pinkB0 + state.pinkB1 + state.pinkB2 + white * 0.1848f) * 0.13f
        state.pinkLp = state.pinkLp * 0.91f + pink * 0.09f
        ambientSample += state.pinkLp * 0.45f * state.curSleepPinkBed
      }

      var mixed = ((musicSample + ambientSample) * state.currentDuckGain * state.curSleepFadeGain).coerceIn(-0.98f, 0.98f)
      if (acousticsActive) {
        val w = state.acousticDelayWrite
        val er = (acBuf[(w - acTap1) and acMask] * 0.60f + acBuf[(w - acTap2) and acMask] * 0.40f) * safeEarlyGain
        val delayed = acBuf[(w - acTap2) and acMask]
        var lp = delayed * (1f - safeDamp) + state.acousticCombLp * safeDamp
        if (!lp.isFinite() || kotlin.math.abs(lp) < 1e-18f) lp = 0f
        state.acousticCombLp = lp
        var nextBuf = mixed + lp * acFb
        if (!nextBuf.isFinite() || kotlin.math.abs(nextBuf) < 1e-18f) nextBuf = 0f
        acBuf[w] = nextBuf.coerceIn(-0.98f, 0.98f)
        state.acousticDelayWrite = (w + 1) and acMask
        val cand = mixed * acDryScale + (er + lp * 0.35f) * safeWet
        mixed = if (cand.isFinite()) cand.coerceIn(-0.98f, 0.98f) else 0f
      }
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
  private val audioIoDispatcher: CoroutineDispatcher = Dispatchers.IO,
  private val onSettingsPersist: (SoundscapeSettings) -> Unit = {}
) {
  private val _uiState = MutableStateFlow(SoundscapeUiState(settings = initialSettings))
  val uiState: StateFlow<SoundscapeUiState> = _uiState.asStateFlow()

  private val synthState = SoundscapePcmSynthesizer.SynthState()
  private val playbackLock = Any()
  private val playbackGeneration = AtomicLong(0L)
  private val activeAudioTrack = AtomicReference<AudioTrack?>(null)
  @Volatile private var isDuckingFlag: Boolean = false
  @Volatile private var isShutdown: Boolean = false
  @Volatile private var moodOverlay: MoodWeatherAudioOverlay = MoodWeatherAudioOverlay()
  @Volatile private var flowProfile: FlowGuardianAudioProfile = FlowGuardianAudioProfile()
  @Volatile private var sleepProfile: SleepSanctuaryAudioProfile = SleepSanctuaryAudioProfile()
  @Volatile private var roomAcousticProfile: com.joyfulpascal.companion.ai.RoomAcousticProfile =
    com.joyfulpascal.companion.ai.RoomAcousticProfile.DRY_OFF
  private var activePlaybackJob: Job? = null
  private var lastPlaybackJob: Job? = null

  internal var onLoopFrameForTest: (suspend (Long, ShortArray) -> Unit)? = null
  internal var onLoopLifecycleForTest: ((Long, Boolean) -> Unit)? = null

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

  fun setMoodWeatherAudioOverlay(overlay: MoodWeatherAudioOverlay) {
    val safe = overlay.sanitized()
    moodOverlay = safe
    if (shouldRunAudioLoop(_uiState.value.settings)) {
      startPlaybackLoopIfNeeded()
    } else {
      stopPlaybackLoop()
    }
  }

  fun clearMoodWeatherAudioOverlay() {
    setMoodWeatherAudioOverlay(MoodWeatherAudioOverlay())
  }

  fun currentFlowProfile(): FlowGuardianAudioProfile = flowProfile

  fun setFlowGuardianStemProfile(drumStrip01: Float, padWarmth01: Float) {
    flowProfile = FlowGuardianAudioProfile(drumStrip01, padWarmth01).sanitized()
  }

  fun clearFlowGuardianStemProfile() {
    flowProfile = FlowGuardianAudioProfile()
  }

  fun setSleepSanctuaryAudioProfile(lullabyWarmth01: Float, pinkSleepBed01: Float, sleepFadeGain01: Float) {
    val next = SleepSanctuaryAudioProfile(
      isActive = true,
      lullabyWarmth01 = lullabyWarmth01,
      pinkSleepBed01 = pinkSleepBed01,
      sleepFadeGain01 = sleepFadeGain01
    ).sanitized()
    sleepProfile = next
    if (shouldRunAudioLoop(_uiState.value.settings)) {
      startPlaybackLoopIfNeeded()
    } else {
      stopPlaybackLoop()
    }
  }

  fun clearSleepSanctuaryAudioProfile() {
    sleepProfile = SleepSanctuaryAudioProfile()
    if (shouldRunAudioLoop(_uiState.value.settings)) {
      startPlaybackLoopIfNeeded()
    } else {
      stopPlaybackLoop()
    }
  }

  fun setRoomAcousticProfile(profile: com.joyfulpascal.companion.ai.RoomAcousticProfile) {
    roomAcousticProfile = profile
  }

  fun clearRoomAcousticProfile() {
    roomAcousticProfile = com.joyfulpascal.companion.ai.RoomAcousticProfile.DRY_OFF
  }

  fun shutdown() {
    isShutdown = true
    stopPlaybackLoop()
  }

  private fun shouldRunAudioLoop(s: SoundscapeSettings): Boolean {
    if (sleepProfile.isActive && sleepProfile.sleepFadeGain01 <= 0.0005f && synthState.curSleepFadeGain <= 0.0005f) {
      return false
    }
    val hasAmbient = s.rainVolume > 0.005f ||
      s.snowWindVolume > 0.005f ||
      s.windChimesVolume > 0.005f ||
      s.nightAmbienceVolume > 0.005f ||
      moodOverlay.hasAnyAudio ||
      sleepProfile.hasSleepBed ||
      (sleepProfile.isActive && synthState.curSleepFadeGain > 0.0005f)
    return (s.isPlaying && s.masterVolume > 0.005f) || hasAmbient
  }

  private fun startPlaybackLoopIfNeeded() {
    synchronized(playbackLock) {
      if (isShutdown || activePlaybackJob?.isActive == true) return
      val previousJob = lastPlaybackJob
      val gen = playbackGeneration.incrementAndGet()
      val newJob = scope.launch(audioIoDispatcher) {
        // Serialize restarts: wait for any prior playback loop & its finally cleanup before touching synthState/AudioTrack.
        previousJob?.cancelAndJoin()
        if (!isActive || isShutdown || playbackGeneration.get() != gen) return@launch
        runPlaybackLoop(gen)
      }
      activePlaybackJob = newJob
      lastPlaybackJob = newJob
    }
  }

  private suspend fun runPlaybackLoop(gen: Long) {
    val frameSize = 1024
    val pcmBuffer = ShortArray(frameSize)
    var audioTrack: AudioTrack? = null
    onLoopLifecycleForTest?.invoke(gen, true)
    try {
      if (isShutdown || playbackGeneration.get() != gen) return
      audioTrack = createAudioTrackOrNull(frameSize * 4)
      if (audioTrack != null) {
        activeAudioTrack.set(audioTrack)
        if (isShutdown || playbackGeneration.get() != gen) {
          activeAudioTrack.compareAndSet(audioTrack, null)
          runCatching { audioTrack.release() }
          audioTrack = null
          return
        }
        runCatching { audioTrack.play() }
      }
      while (kotlinx.coroutines.currentCoroutineContext().isActive && !isShutdown && playbackGeneration.get() == gen) {
        val settings = _uiState.value.settings
        if (!shouldRunAudioLoop(settings)) break
        val gain = SoundscapePcmSynthesizer.synthesizeFrame(
          outSamples = pcmBuffer,
          settings = settings,
          targetDucking = isDuckingFlag,
          state = synthState,
          moodOverlay = moodOverlay,
          flowProfile = flowProfile,
          sleepProfile = sleepProfile,
          roomAcoustics = roomAcousticProfile
        )
        _uiState.update { it.copy(currentDuckGain = gain, isDucking = isDuckingFlag) }
        val testHook = onLoopFrameForTest
        if (testHook != null) {
          testHook(gen, pcmBuffer)
        } else if (audioTrack != null) {
          runCatching {
            audioTrack.write(pcmBuffer, 0, pcmBuffer.size, AudioTrack.WRITE_BLOCKING)
          }
        } else {
          delay(46L)
        }
      }
    } finally {
      if (audioTrack != null) {
        activeAudioTrack.compareAndSet(audioTrack, null)
        runCatching {
          audioTrack.pause()
          audioTrack.flush()
          audioTrack.release()
        }
      }
      // Reset synth overlay ramps strictly on the serialized playback coroutine after AudioTrack stops,
      // preserving active sleep fade gain so a stopped/faded sleep sanctuary never snaps back to 1.0.
      synthState.curRainOffset = 0f
      synthState.curSnowOffset = 0f
      synthState.curChimesOffset = 0f
      synthState.curNightOffset = 0f
      synthState.curPadWarmth = 0f
      synthState.curFlowDrumStrip = 0f
      synthState.curFlowPadWarmth = 0f
      synthState.curSleepWarmth = 0f
      synthState.curSleepPinkBed = 0f
      val sleepSnap = sleepProfile
      synthState.curSleepFadeGain = if (sleepSnap.isActive) sleepSnap.sleepFadeGain01 else 1f
      onLoopLifecycleForTest?.invoke(gen, false)
    }
  }

  private fun stopPlaybackLoop() {
    val jobToCancel = synchronized(playbackLock) {
      playbackGeneration.incrementAndGet()
      val j = activePlaybackJob
      activePlaybackJob = null
      j
    }
    jobToCancel?.cancel()
    activeAudioTrack.get()?.let { track ->
      runCatching { track.stop() }
    }
  }

  internal fun curSleepFadeGainForTest(): Float = synthState.curSleepFadeGain

  internal suspend fun awaitPlaybackStoppedForTest() {
    val job = synchronized(playbackLock) { lastPlaybackJob }
    job?.join()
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
