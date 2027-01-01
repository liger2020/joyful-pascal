package com.joyfulpascal.companion.voice

import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import com.joyfulpascal.companion.ai.SingingArticulationCoupler
import com.joyfulpascal.companion.ai.SingingCompiledSlice
import com.joyfulpascal.companion.ai.SingingScoreCompiler
import com.joyfulpascal.companion.ai.SingingScoreNoteInput
import com.joyfulpascal.companion.ai.SingingV2Preferences
import com.joyfulpascal.companion.ai.SingingV2Solver
import com.joyfulpascal.companion.ai.SingingV2SynthesisOutput
import com.joyfulpascal.companion.ai.SingingV2Synthesizer
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong
import java.util.concurrent.atomic.AtomicReference
import kotlin.math.PI
import kotlin.math.ceil
import kotlin.math.exp
import kotlin.math.pow
import kotlin.math.sin
import kotlin.math.tanh
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

data class SingingNote(
  val startSeconds: Float,
  val durationSeconds: Float,
  val midiNote: Int,
  val vowel: String,
  val syllable: String = ""
)

data class SingingLyricLine(
  val startSeconds: Float,
  val endSeconds: Float,
  val text: String
)

data class SingingSongPreset(
  val songId: String,
  val title: String,
  val bpm: Float,
  val lyrics: List<SingingLyricLine>,
  val notes: List<SingingNote>
)

data class SingingUiState(
  val isSinging: Boolean = false,
  val activeSongId: String = SingingPcmSynthesizer.SONG_CRYSTAL_IDOL,
  val activeSongTitle: String = "Crystal Idol Chorus",
  val currentLyricLine: String = "",
  val activeViseme: String? = null
)

/**
 * Pure Kotlin 22050 Hz PCM16 vowel-formant singing synthesizer aligned with Desktop's
 * FormantSingingSynthesisBackend (`aa`, `ih`, `ou`, `ee`, `oh` formants + soprano vibrato).
 */
object SingingPcmSynthesizer {
  const val SAMPLE_RATE = 22050
  const val SONG_CRYSTAL_IDOL = "crystal_idol_chorus"
  const val SONG_MOONLIT_LULLABY = "moonlit_lullaby"

  private data class VowelFormants(
    val f1: Float,
    val b1: Float,
    val f2: Float,
    val b2: Float,
    val f3: Float,
    val b3: Float
  )

  private val FORMANT_TABLE = mapOf(
    "aa" to VowelFormants(730f, 90f, 1180f, 130f, 2550f, 220f),
    "ih" to VowelFormants(370f, 75f, 2150f, 160f, 2850f, 240f),
    "ou" to VowelFormants(320f, 80f, 890f, 120f, 2320f, 210f),
    "ee" to VowelFormants(520f, 85f, 1920f, 145f, 2650f, 230f),
    "oh" to VowelFormants(550f, 90f, 920f, 125f, 2450f, 220f)
  )

  val SONGS: List<SingingSongPreset> = listOf(
    SingingSongPreset(
      songId = SONG_CRYSTAL_IDOL,
      title = "Crystal Idol Chorus",
      bpm = 124f,
      lyrics = listOf(
        SingingLyricLine(0.0f, 2.4f, "Shining crystal starlight on our stage tonight!"),
        SingingLyricLine(2.4f, 4.8f, "Singing hand in hand beneath the winter sky!"),
        SingingLyricLine(4.8f, 7.2f, "La la la, our melody will brightly glow!")
      ),
      notes = listOf(
        SingingNote(0.00f, 0.45f, 69, "aa", "Shi-"),
        SingingNote(0.45f, 0.45f, 71, "ih", "ning"),
        SingingNote(0.90f, 0.50f, 73, "ee", "crys-"),
        SingingNote(1.40f, 0.45f, 76, "aa", "tal"),
        SingingNote(1.85f, 0.55f, 78, "oh", "light"),
        SingingNote(2.40f, 0.45f, 76, "ih", "Sing-"),
        SingingNote(2.85f, 0.45f, 74, "aa", "ing"),
        SingingNote(3.30f, 0.50f, 73, "ee", "be-"),
        SingingNote(3.80f, 0.45f, 71, "ou", "neath"),
        SingingNote(4.25f, 0.55f, 73, "aa", "sky"),
        SingingNote(4.80f, 0.45f, 74, "aa", "La"),
        SingingNote(5.25f, 0.45f, 76, "aa", "la"),
        SingingNote(5.70f, 0.50f, 78, "ee", "mel-"),
        SingingNote(6.20f, 0.95f, 81, "oh", "glow")
      )
    ),
    SingingSongPreset(
      songId = SONG_MOONLIT_LULLABY,
      title = "Moonlit Lullaby",
      bpm = 84f,
      lyrics = listOf(
        SingingLyricLine(0.0f, 3.0f, "Softly falls the silver moon across your desk..."),
        SingingLyricLine(3.0f, 6.2f, "Rest your weary thoughts, I am right beside you...")
      ),
      notes = listOf(
        SingingNote(0.00f, 0.70f, 67, "oh", "Soft-"),
        SingingNote(0.70f, 0.70f, 69, "aa", "ly"),
        SingingNote(1.40f, 0.75f, 71, "ou", "moon"),
        SingingNote(2.15f, 0.85f, 69, "ee", "desk"),
        SingingNote(3.00f, 0.75f, 67, "ee", "Rest"),
        SingingNote(3.75f, 0.75f, 64, "oh", "your"),
        SingingNote(4.50f, 0.75f, 66, "ih", "be-"),
        SingingNote(5.25f, 0.95f, 67, "ou", "you")
      )
    )
  )

  fun findSong(songId: String?): SingingSongPreset {
    val clean = songId?.trim().orEmpty()
    return SONGS.firstOrNull { it.songId.equals(clean, ignoreCase = true) } ?: SONGS.first()
  }

  fun normalizeVowel(raw: String): String {
    return when (raw.trim().lowercase()) {
      "ih", "i" -> "ih"
      "ou", "u" -> "ou"
      "ee", "e" -> "ee"
      "oh", "o" -> "oh"
      else -> "aa"
    }
  }

  fun resolveActiveVisemeAndLyric(song: SingingSongPreset, elapsedSeconds: Float): Pair<String?, String> {
    val activeNote = song.notes.firstOrNull {
      elapsedSeconds >= it.startSeconds && elapsedSeconds < (it.startSeconds + it.durationSeconds)
    }
    val activeLyric = song.lyrics.firstOrNull {
      elapsedSeconds >= it.startSeconds && elapsedSeconds < it.endSeconds
    }?.text ?: song.lyrics.lastOrNull()?.text.orEmpty()
    return Pair(activeNote?.let { normalizeVowel(it.vowel) }, activeLyric)
  }

  /**
   * Renders a full song preset to 22050 Hz mono PCM16 samples using 3-band Gaussian vowel formants + soprano vibrato.
   */
  fun synthesizeSongPcm16(song: SingingSongPreset, sampleRate: Int = SAMPLE_RATE): ShortArray {
    val sr = sampleRate.coerceIn(16000, 48000)
    if (song.notes.isEmpty()) return ShortArray(0)

    val maxEnd = song.notes.maxOf { it.startSeconds + it.durationSeconds }
    val totalDuration = maxOf(maxEnd + 0.15f, 0.5f)
    val totalSamples = ceil(totalDuration * sr).toInt()
    val floatBuf = FloatArray(totalSamples)
    val nyquist = sr * 0.45f
    val invSr = 1.0f / sr
    val harmGains = FloatArray(12)

    for (note in song.notes) {
      val midi = note.midiNote.coerceIn(48, 88)
      val f0 = (440.0 * 2.0.pow((midi - 69) / 12.0)).toFloat()
      val vowel = normalizeVowel(note.vowel)
      val fmt = FORMANT_TABLE[vowel] ?: FORMANT_TABLE.getValue("aa")

      val startSample = (note.startSeconds * sr).toInt().coerceIn(0, totalSamples - 1)
      val noteSamples = maxOf(1, (note.durationSeconds * sr).toInt())
      val endSample = minOf(totalSamples, startSample + noteSamples)

      var harmCount = 0
      var gainSum = 0f
      for (k in 1..12) {
        val freq = f0 * k
        if (freq >= nyquist) break
        val g1 = gaussianFormant(freq, fmt.f1, fmt.b1) * 1.00f
        val g2 = gaussianFormant(freq, fmt.f2, fmt.b2) * 0.72f
        val g3 = gaussianFormant(freq, fmt.f3, fmt.b3) * 0.38f
        val tilt = 1.0f / k.toDouble().pow(0.65).toFloat()
        val g = (g1 + g2 + g3 + 0.08f) * tilt
        harmGains[harmCount++] = g
        gainSum += g
      }
      if (harmCount == 0 || gainSum <= 1e-6f) continue
      val norm = 0.58f / gainSum

      val attackSec = minOf(0.055f, note.durationSeconds * 0.25f)
      val releaseSec = minOf(0.085f, note.durationSeconds * 0.30f)
      var phase = 0.0

      for (s in startSample until endSample) {
        val localT = (s - startSample) * invSr
        val remT = note.durationSeconds - localT
        val env = when {
          localT < attackSec -> localT / maxOf(0.001f, attackSec)
          remT < releaseSec -> maxOf(0f, remT / maxOf(0.001f, releaseSec))
          else -> 1f
        }
        val vibRamp = ((localT - 0.10f) / 0.20f).coerceIn(0f, 1f)
        val vibFactor = 1f + 0.0045f * vibRamp * sin(2.0 * PI * 5.4 * localT).toFloat()
        phase += 2.0 * PI * (f0 * vibFactor) * invSr

        var sample = 0f
        for (h in 0 until harmCount) {
          sample += harmGains[h] * sin(phase * (h + 1)).toFloat()
        }
        floatBuf[s] += sample * norm * env
      }
    }

    val pcm16 = ShortArray(totalSamples)
    for (i in 0 until totalSamples) {
      val clipped = (tanh(floatBuf[i].toDouble() * 1.15) * 0.85).toFloat().coerceIn(-0.98f, 0.98f)
      pcm16[i] = (clipped * 32767f).toInt().coerceIn(-32768, 32767).toShort()
    }
    return pcm16
  }

  /**
   * Renders Feature #9 (U9) SVS 2.0 4-formant + consonant + breath + sequential 1..3-voice Squad Harmony PCM16.
   */
  fun synthesizeSongV2Pcm16(
    song: SingingSongPreset,
    preferences: SingingV2Preferences = SingingV2Preferences(),
    sampleRate: Int = SAMPLE_RATE,
    tempoScale: Float = 1.0f
  ): Pair<ShortArray, SingingV2SynthesisOutput> {
    val inputs = song.notes.map { n ->
      SingingScoreNoteInput(
        startSeconds = n.startSeconds,
        durationSeconds = n.durationSeconds,
        midiNote = n.midiNote,
        vowel = n.vowel,
        syllable = n.syllable,
        velocity01 = 0.86f
      )
    }
    val out = SingingV2Synthesizer.synthesizeSequentialHarmony(
      notes = inputs,
      preferences = preferences,
      sampleRate = sampleRate,
      tempoScale = tempoScale
    )
    return if (out.success && out.samples.isNotEmpty()) {
      Pair(SingingV2Synthesizer.toPcm16(out.samples), out)
    } else {
      Pair(synthesizeSongPcm16(song, sampleRate), out)
    }
  }

  private fun gaussianFormant(freq: Float, center: Float, bandwidth: Float): Float {
    val d = (freq - center) / maxOf(1f, bandwidth)
    return exp((-0.5f * d * d).toDouble()).toFloat()
  }
}

class MiyukiSingingController(
  private val scope: CoroutineScope,
  private val onSingingStateChanged: (SingingUiState) -> Unit = {},
  private val onVisemeChanged: (String?, Float) -> Unit = { _, _ -> },
  private val onDuckSoundscape: (Boolean) -> Unit = {},
  private val workerDispatcher: CoroutineDispatcher = Dispatchers.IO,
  private val mainDispatcher: CoroutineDispatcher = Dispatchers.Main,
  private val onSpeechArticulationFrame: (SpeechArticulationFrame?) -> Unit = {},
  private val isAsmrActiveProvider: () -> Boolean = { false }
) {
  private val _uiState = MutableStateFlow(SingingUiState())
  val uiState: StateFlow<SingingUiState> = _uiState.asStateFlow()

  private val singingLock = Any()
  private var activeSingingJob: Job? = null
  private var lastSingingJob: Job? = null
  private val activeAudioTrack = AtomicReference<AudioTrack?>(null)
  @Volatile private var isShutdown: Boolean = false
  @Volatile private var v2Prefs: SingingV2Preferences = SingingV2Preferences().sanitized()
  @Volatile private var currentElapsedSec: Float = 0f
  @Volatile private var currentSongPreset: SingingSongPreset = SingingPcmSynthesizer.SONGS.first()
  @Volatile private var currentTempoScale: Float = 1.0f
  private val activeGeneration = AtomicLong(0L)
  private val latestSpeechFrame = AtomicReference<SpeechArticulationFrame?>(null)
  private val speechDispatchPending = AtomicBoolean(false)

  internal var onChunkLifecycleForTest: ((Long, Boolean) -> Unit)? = null

  fun updateV2Preferences(preferences: SingingV2Preferences) {
    v2Prefs = preferences.sanitized()
  }

  fun activeTargetMidiNote(): Int {
    val song = currentSongPreset
    val t = currentElapsedSec * currentTempoScale
    val active = song.notes.firstOrNull { t >= it.startSeconds && t < (it.startSeconds + it.durationSeconds) }
    return active?.midiNote ?: song.notes.firstOrNull()?.midiNote ?: 72
  }

  fun startSinging(
    songId: String = SingingPcmSynthesizer.SONG_CRYSTAL_IDOL,
    tempoScale: Float = 1.0f
  ) {
    if (isShutdown || isAsmrActiveProvider()) return
    stopSinging()

    val gen = activeGeneration.incrementAndGet()
    latestSpeechFrame.set(null)
    speechDispatchPending.set(false)
    val song = SingingPcmSynthesizer.findSong(songId)
    val safeTempo = if (tempoScale.isFinite()) tempoScale.coerceIn(0.50f, 1.50f) else 1.0f
    currentSongPreset = song
    currentTempoScale = safeTempo
    currentElapsedSec = 0f
    val prefsSnapshot = v2Prefs.sanitized()

    val initialState = SingingUiState(
      isSinging = true,
      activeSongId = song.songId,
      activeSongTitle = song.title,
      currentLyricLine = song.lyrics.firstOrNull()?.text.orEmpty(),
      activeViseme = song.notes.firstOrNull()?.let { SingingPcmSynthesizer.normalizeVowel(it.vowel) }
    )
    _uiState.value = initialState
    onSingingStateChanged(initialState)
    onDuckSoundscape(true)

    synchronized(singingLock) {
      val previousJob = lastSingingJob
      val newJob = scope.launch(workerDispatcher) {
        // Serialize restarts: await any prior singing AudioTrack teardown before starting a new track.
        previousJob?.cancelAndJoin()
        if (!isActive || isShutdown || isAsmrActiveProvider() || activeGeneration.get() != gen) {
          return@launch
        }
        val (pcm, v2Out) = SingingPcmSynthesizer.synthesizeSongV2Pcm16(
          song = song,
          preferences = prefsSnapshot,
          sampleRate = SingingPcmSynthesizer.SAMPLE_RATE,
          tempoScale = safeTempo
        )
        val channels = v2Out.channels.coerceIn(1, 2)
        val compiledSlices = v2Out.compiledSlices
        val chunkFrames = 1024
        val chunkSamples = chunkFrames * channels
        val monoScratch = ShortArray(chunkFrames)
        var audioTrack: AudioTrack? = null
        var lastViseme: String? = null
        var lastLyric = ""
        var lastVisemeEmitSec = -1f
        var prevChunkRms = 0f
        onChunkLifecycleForTest?.invoke(gen, true)
        try {
          if (!isActive || isShutdown || isAsmrActiveProvider() || activeGeneration.get() != gen) {
            return@launch
          }
          audioTrack = createAudioTrackOrNull(chunkSamples * 4, channels)
          if (audioTrack != null) {
            activeAudioTrack.set(audioTrack)
            if (!isActive || isShutdown || isAsmrActiveProvider() || activeGeneration.get() != gen) {
              activeAudioTrack.compareAndSet(audioTrack, null)
              runCatching { audioTrack.release() }
              audioTrack = null
              return@launch
            }
            runCatching { audioTrack.play() }
          }
          var offset = 0
          while (isActive && !isShutdown && !isAsmrActiveProvider() && activeGeneration.get() == gen && offset < pcm.size) {
            val len = minOf(chunkSamples, pcm.size - offset)
            val framesInChunk = maxOf(1, len / channels)
            val elapsedSec = (offset / channels).toFloat() / SingingPcmSynthesizer.SAMPLE_RATE.toFloat()
            currentElapsedSec = elapsedSec
            val scoreTimeSec = elapsedSec * safeTempo
            val (viseme, lyric) = SingingPcmSynthesizer.resolveActiveVisemeAndLyric(song, scoreTimeSec)
            val stateChanged = viseme != lastViseme || lyric != lastLyric
            // Refresh active singing viseme every ~0.20s so bridge.js explicitVisemeTimer (0.35s) never expires mid-note
            val needsVisemeKeepAlive = viseme != null && (elapsedSec - lastVisemeEmitSec) >= 0.20f

            // Downmix stereo harmony to mono scratch for acoustic RMS/formant extraction (zero allocation per chunk)
            val acousticFeat = if (channels == 1) {
              AcousticFeatureExtractor.extractFromPcm16(pcm, offset, len, SingingPcmSynthesizer.SAMPLE_RATE)
            } else {
              for (f in 0 until framesInChunk) {
                val i2 = offset + f * 2
                val l = pcm[i2].toInt()
                val r = if (i2 + 1 < pcm.size) pcm[i2 + 1].toInt() else l
                monoScratch[f] = ((l + r) / 2).toShort()
              }
              AcousticFeatureExtractor.extractFromPcm16(monoScratch, 0, framesInChunk, SingingPcmSynthesizer.SAMPLE_RATE)
            }
            val acousticFrame = AcousticFeatureExtractor.evaluateFrameFromAcoustics(acousticFeat, prevChunkRms, "happy")
            prevChunkRms = acousticFeat.rms
            val singingArtFrame = buildSingingArticulationFrameV2(
              song = song,
              elapsedSec = elapsedSec,
              scoreTimeSec = scoreTimeSec,
              compiledSlices = compiledSlices,
              vibratoDepthCents = prefsSnapshot.vibratoDepthCents,
              timbrePreset = prefsSnapshot.timbrePreset,
              acousticFrame = acousticFrame
            )

            // Coalesced non-blocking speech articulation dispatch so audioTrack.write never stalls on Main thread
            latestSpeechFrame.set(singingArtFrame)
            if (speechDispatchPending.compareAndSet(false, true)) {
              scope.launch(mainDispatcher) {
                speechDispatchPending.set(false)
                val pendingFrame = latestSpeechFrame.getAndSet(null)
                if (pendingFrame != null && !isShutdown && activeGeneration.get() == gen && _uiState.value.isSinging) {
                  onSpeechArticulationFrame(pendingFrame)
                }
              }
            }

            if (stateChanged || needsVisemeKeepAlive) {
              lastViseme = viseme
              lastLyric = lyric
              lastVisemeEmitSec = elapsedSec
              val next = SingingUiState(
                isSinging = true,
                activeSongId = song.songId,
                activeSongTitle = song.title,
                currentLyricLine = lyric,
                activeViseme = viseme
              )
              if (stateChanged) {
                _uiState.value = next
              }
              scope.launch(mainDispatcher) {
                if (!isShutdown && activeGeneration.get() == gen && _uiState.value.isSinging) {
                  if (stateChanged) {
                    onSingingStateChanged(next)
                  }
                  onVisemeChanged(viseme, if (viseme != null) 0.86f else 0f)
                }
              }
            }
            if (audioTrack != null) {
              runCatching {
                audioTrack.write(pcm, offset, len, AudioTrack.WRITE_BLOCKING)
              }
            } else {
              val sleepMs = ((framesInChunk * 1000L) / SingingPcmSynthesizer.SAMPLE_RATE).coerceAtLeast(16L)
              delay(sleepMs)
            }
            offset += len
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
          onChunkLifecycleForTest?.invoke(gen, false)
          // Always clean up whenever this generation still owns singing (natural end, ASMR interrupt, or error)
          if (!isShutdown && activeGeneration.get() == gen && _uiState.value.isSinging) {
            val stopped = _uiState.value.copy(isSinging = false, activeViseme = null)
            _uiState.value = stopped
            withContext(NonCancellable + mainDispatcher) {
              if (!isShutdown && activeGeneration.get() == gen) {
                latestSpeechFrame.set(null)
                onDuckSoundscape(false)
                onSpeechArticulationFrame(SpeechArticulationFrame.ZERO)
                onVisemeChanged(null, 0f)
                onSingingStateChanged(stopped)
              }
            }
          }
        }
      }
      activeSingingJob = newJob
      lastSingingJob = newJob
    }
  }

  internal fun buildSingingArticulationFrameV2(
    song: SingingSongPreset,
    elapsedSec: Float,
    scoreTimeSec: Float,
    compiledSlices: List<SingingCompiledSlice>,
    vibratoDepthCents: Float,
    timbrePreset: String,
    acousticFrame: SpeechArticulationFrame
  ): SpeechArticulationFrame {
    val asmr = isAsmrActiveProvider()
    if (asmr) return SpeechArticulationFrame.ZERO

    val slice = compiledSlices.firstOrNull { elapsedSec >= it.startSeconds && elapsedSec < it.endSeconds }
    if (slice != null && slice.isBreathInhale) {
      val baseBreath = SpeechArticulationFrame.createBreathInhale(slice.weight01)
      return SingingArticulationCoupler.applySingingExpression(
        baseFrame = baseBreath,
        midiNote = slice.midiNote,
        vibratoSignalSigned = 0f,
        vibratoEnvelope01 = 0f,
        isBreathInhale = true,
        breathIntensity01 = slice.weight01,
        isAsmrActive = false
      )
    }

    val base = buildSingingArticulationFrame(song, scoreTimeSec, acousticFrame)
    if (slice == null) return base
    val vibRateHz = SingingV2Solver.resolveLeadVibratoRateHz(SingingV2Solver.parseTimbre(timbrePreset))
    val pitch = SingingV2Solver.evaluateInstantaneousPitchHz(
      targetMidi = slice.midiNote,
      prevMidi = slice.prevMidiNote,
      isLegatoFromPrev = slice.isLegatoFromPrev,
      localTimeSec = (elapsedSec - slice.startSeconds).coerceAtLeast(0f),
      vibratoDepthCents = vibratoDepthCents,
      vibratoRateHz = vibRateHz,
      vibratoPhaseRad = 0f
    )
    return SingingArticulationCoupler.applySingingExpression(
      baseFrame = base,
      midiNote = slice.midiNote,
      vibratoSignalSigned = pitch.vibratoSignalSigned,
      vibratoEnvelope01 = pitch.vibratoEnvelope01,
      isBreathInhale = false,
      breathIntensity01 = 0f,
      isAsmrActive = false
    )
  }

  internal fun buildSingingArticulationFrame(
    song: SingingSongPreset,
    elapsedSec: Float,
    acousticFrame: SpeechArticulationFrame
  ): SpeechArticulationFrame {
    val noteIdx = song.notes.indexOfFirst {
      elapsedSec >= it.startSeconds && elapsedSec < (it.startSeconds + it.durationSeconds)
    }
    if (noteIdx < 0) return SpeechArticulationFrame.ZERO
    val note = song.notes[noteIdx]
    val nextCls = if (noteIdx + 1 < song.notes.size) {
      SpeechPhonemeCoarticulator.mapVisemeToken(SingingPcmSynthesizer.normalizeVowel(song.notes[noteIdx + 1].vowel))
    } else {
      ArticulationPhonemeClass.Silence
    }
    val localT = elapsedSec - note.startSeconds
    var cls = SpeechPhonemeCoarticulator.mapVisemeToken(SingingPcmSynthesizer.normalizeVowel(note.vowel))
    if (localT < 0.055f && note.syllable.isNotBlank()) {
      val onset = SpeechPhonemeCoarticulator.extractTextCoarticulationSequence(note.syllable).firstOrNull()?.phonemeClass
      if (onset != null && !SpeechPhonemeCoarticulator.isVowelClass(onset) && onset != ArticulationPhonemeClass.Silence) {
        cls = onset
      }
    }
    val pitchBoost = ((note.midiNote - 69).coerceAtLeast(0) / 14f).coerceIn(0f, 0.45f)
    val phonemeFrame = SpeechPhonemeCoarticulator.buildFrameForPhoneme(
      cls = cls,
      intensity01 = 0.88f,
      nextRoundness01 = SpeechPhonemeCoarticulator.getClassRoundness(nextCls),
      nextOpenness01 = SpeechPhonemeCoarticulator.getClassOpenness(nextCls),
      prosodyBoost01 = maxOf(pitchBoost, acousticFrame.syllableStress),
      isQuestion = false,
      isExclamation = pitchBoost >= 0.30f
    )
    return SpeechPhonemeCoarticulator.fusePhonemeWithAcoustics(phonemeFrame, acousticFrame, acousticWeight01 = 0.40f)
  }

  fun stopSinging() {
    val stopGen = activeGeneration.incrementAndGet()
    latestSpeechFrame.set(null)
    speechDispatchPending.set(false)
    val jobToCancel = synchronized(singingLock) {
      val j = activeSingingJob
      activeSingingJob = null
      j
    }
    val wasSinging = _uiState.value.isSinging || jobToCancel?.isActive == true
    jobToCancel?.cancel()
    activeAudioTrack.get()?.let { track ->
      runCatching { track.stop() }
    }
    if (wasSinging) {
      val stopped = _uiState.value.copy(isSinging = false, activeViseme = null)
      _uiState.value = stopped
      onDuckSoundscape(false)
      onSpeechArticulationFrame(SpeechArticulationFrame.ZERO)
      onVisemeChanged(null, 0f)
      onSingingStateChanged(stopped)
      if (!isShutdown) {
        scope.launch(mainDispatcher) {
          if (!isShutdown && activeGeneration.get() == stopGen && !_uiState.value.isSinging) {
            onSpeechArticulationFrame(SpeechArticulationFrame.ZERO)
          }
        }
      }
    }
  }

  internal suspend fun awaitSingingStoppedForTest() {
    val job = synchronized(singingLock) { lastSingingJob }
    job?.join()
  }

  fun shutdown() {
    isShutdown = true
    stopSinging()
  }

  private fun createAudioTrackOrNull(bufferBytes: Int, channels: Int = 1): AudioTrack? {
    val channelMask = if (channels >= 2) AudioFormat.CHANNEL_OUT_STEREO else AudioFormat.CHANNEL_OUT_MONO
    return runCatching {
      val minBuf = AudioTrack.getMinBufferSize(
        SingingPcmSynthesizer.SAMPLE_RATE,
        channelMask,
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
            .setSampleRate(SingingPcmSynthesizer.SAMPLE_RATE)
            .setChannelMask(channelMask)
            .build()
        )
        .setBufferSizeInBytes(size)
        .setTransferMode(AudioTrack.MODE_STREAM)
        .build()
    }.getOrNull()
  }
}
