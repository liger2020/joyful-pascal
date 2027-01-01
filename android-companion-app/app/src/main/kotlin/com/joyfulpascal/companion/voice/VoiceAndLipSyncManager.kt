package com.joyfulpascal.companion.voice

import android.content.Context
import android.content.Intent
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.os.Bundle
import android.speech.RecognitionListener
import android.speech.RecognizerIntent
import android.speech.SpeechRecognizer
import android.speech.tts.TextToSpeech
import android.speech.tts.UtteranceProgressListener
import com.joyfulpascal.companion.ai.CompanionBondAndRoutineEngine
import com.joyfulpascal.companion.ai.CompanionMoodKind
import com.joyfulpascal.companion.ai.CompanionVoiceProsodyModifiers
import java.util.Locale
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicLong
import java.util.concurrent.atomic.AtomicReference
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch

data class VoicePackProfile(
  val packId: String,
  val displayName: String,
  val locale: Locale = Locale.US,
  val rateScale: Float = 1.0f,
  val pitchScale: Float = 1.0f,
  val preferredVoiceName: String = ""
)

class VoiceAndLipSyncManager(
  private val context: Context,
  private val scope: CoroutineScope,
  private val onSpeakingStateChanged: (Boolean) -> Unit,
  private val onVisemeChanged: (String?, Float) -> Unit,
  private val onListeningStateChanged: (Boolean) -> Unit,
  private val onPartialTranscript: (String) -> Unit,
  private val onFinalTranscript: (String) -> Unit,
  private val onVoiceError: (String) -> Unit,
  private val onListeningRmsChanged: (Float) -> Unit = {},
  private val onListeningPcmBuffer: (ByteArray) -> Unit = {},
  private val onSpeechArticulationFrame: (SpeechArticulationFrame?) -> Unit = {}
) {

  companion object {
    val BUILTIN_VOICE_PACKS: List<VoicePackProfile> = listOf(
      VoicePackProfile("miyuki_graceful", "Miyuki Graceful (EN)", Locale.US, 1.00f, 1.00f),
      VoicePackProfile("miyuki_warm", "Miyuki Warm (EN)", Locale.US, 0.95f, 0.96f),
      VoicePackProfile("miyuki_cool", "Miyuki Cool (EN)", Locale.US, 1.03f, 1.04f),
      VoicePackProfile("aria_natural", "Aria Natural (EN)", Locale.US, 1.00f, 0.98f),
      VoicePackProfile("claire_studio", "Claire Studio (EN)", Locale.US, 0.98f, 1.02f),
      VoicePackProfile("elena_warm", "Elena Warm (EN)", Locale.US, 0.94f, 0.95f),
      VoicePackProfile("whitecul", "WhiteCUL (JA)", Locale.JAPAN, 1.00f, 1.04f),
      VoicePackProfile("kyushu_sora", "Kyushu Sora (JA)", Locale.JAPAN, 0.96f, 1.00f),
      VoicePackProfile("shikoku_metan", "Shikoku Metan (JA)", Locale.JAPAN, 1.03f, 1.08f)
    )

    fun resolveBuiltInVoicePack(packId: String?): VoicePackProfile? {
      val clean = packId?.trim().orEmpty()
      return BUILTIN_VOICE_PACKS.firstOrNull { it.packId.equals(clean, ignoreCase = true) }
    }

    fun computeMoodProsodyModifiers(
      mood: CompanionMoodKind,
      energy01: Float
    ): CompanionVoiceProsodyModifiers {
      return CompanionBondAndRoutineEngine.computeVoiceProsodyModifiers(mood, energy01)
    }

    internal fun buildWordCoarticulationFrames(
      fullText: String,
      start: Int,
      end: Int
    ): List<SpeechArticulationFrame> {
      if (fullText.isEmpty() || start !in 0 until fullText.length) {
        return listOf(SpeechArticulationFrame.ZERO)
      }
      val safeEnd = end.coerceIn(start + 1, fullText.length)
      var scanEnd = safeEnd
      while (scanEnd < fullText.length && fullText[scanEnd] in "?!？！.,。、…") {
        scanEnd++
      }
      val snippet = fullText.substring(start, scanEnd)
      val cues = SpeechPhonemeCoarticulator.extractTextCoarticulationSequence(snippet)
      if (cues.isEmpty()) {
        if (snippet.none { it.isLetterOrDigit() }) {
          return listOf(SpeechArticulationFrame.ZERO)
        }
        val lower = fullText.substring(start, safeEnd).lowercase(Locale.US)
        val dom = when {
          lower.contains("oo") || lower.contains("ou") || lower.contains("u") || lower.contains("w") -> "ou"
          lower.contains("ee") || lower.contains("ea") || lower.contains("i") || lower.contains("y") -> "ih"
          lower.contains("oh") || lower.contains("oa") || lower.contains("o") -> "oh"
          lower.contains("a") -> "aa"
          lower.contains("e") -> "ee"
          else -> "aa"
        }
        return listOf(
          SpeechPhonemeCoarticulator.buildFrameForPhoneme(
            SpeechPhonemeCoarticulator.mapVisemeToken(dom),
            intensity01 = 0.85f
          )
        )
      }
      val bounded = if (cues.size <= 6) {
        cues
      } else {
        // Stride-sample long words while preserving both onset consonant and trailing sentence prosody
        val sampled = ArrayList<CoarticulationCue>(6)
        val lastIdx = cues.lastIndex
        for (slot in 0 until 6) {
          val srcIdx = ((slot.toFloat() / 5f) * lastIdx).toInt().coerceIn(0, lastIdx)
          sampled.add(cues[srcIdx])
        }
        sampled
      }
      val out = ArrayList<SpeechArticulationFrame>(bounded.size)
      for (i in bounded.indices) {
        val cue = bounded[i]
        val nextCls = if (i + 1 < bounded.size) bounded[i + 1].phonemeClass else ArticulationPhonemeClass.Silence
        val intensity = if (i == 0) (cue.intensity * 1.06f).coerceIn(0f, 1f) else cue.intensity
        out.add(
          SpeechPhonemeCoarticulator.buildFrameForPhoneme(
            cls = cue.phonemeClass,
            intensity01 = intensity,
            nextRoundness01 = SpeechPhonemeCoarticulator.getClassRoundness(nextCls),
            nextOpenness01 = SpeechPhonemeCoarticulator.getClassOpenness(nextCls),
            prosodyBoost01 = cue.prosodyBoost,
            isQuestion = cue.isQuestion,
            isExclamation = cue.isExclamation
          )
        )
      }
      return out
    }
  }

  private data class QueuedSpeech(
    val text: String,
    val rate: Float,
    val pitch: Float,
    val flushFirst: Boolean,
    val localeOverride: Locale? = null,
    val articulationBoost: Float = 1.0f,
    val isAsmrActive: Boolean = false
  )

  @Volatile private var activeVoicePackId: String = "miyuki_graceful"
  @Volatile private var activeVoiceLocale: Locale = Locale.US
  @Volatile private var activeRateScale: Float = 1.0f
  @Volatile private var activePitchScale: Float = 1.0f
  @Volatile private var activeMoodRateMultiplier: Float = 1.0f
  @Volatile private var activeMoodPitchMultiplier: Float = 1.0f
  @Volatile private var activePreferredVoiceName: String = ""

  @Volatile private var tts: TextToSpeech? = null
  private val ttsLifecycleLock = Any()
  @Volatile private var isTtsInitialized = false
  @Volatile private var isShutdown = false
  @Volatile private var isStoppingRecognitionManually = false
  private val speechGeneration = AtomicLong(0L)
  private data class UtteranceEntry(
    val text: String,
    val generation: Long,
    val articulationBoost: Float = 1.0f,
    val isAsmrActive: Boolean = false
  )
  @Volatile private var activeArticulationBoost: Float = 1.0f
  @Volatile private var activeAsmrSuppressBoost: Boolean = false

  private val speechStateLock = Any()
  private val pendingSpeechQueue = ArrayDeque<QueuedSpeech>()
  private val activeUtterances = ConcurrentHashMap<String, UtteranceEntry>()
  private val lipSyncFallbackJob = AtomicReference<Job?>(null)
  private val wordSubStepJob = AtomicReference<Job?>(null)
  @Volatile private var lastRangeVisemeTimestampMs: Long = 0L
  private var speechRecognizer: SpeechRecognizer? = null

  internal var isRecognitionAvailableForTest: (() -> Boolean)? = null
  internal var speechRecognizerFactoryForTest: ((Context) -> SpeechRecognizer)? = null
  internal var ttsSpeakForTest: ((String, Int, String) -> Int)? = null

  private val audioManager = context.getSystemService(Context.AUDIO_SERVICE) as? AudioManager
  private var audioFocusRequest: AudioFocusRequest? = null
  private val audioFocusLock = Any()

  init {
    initTextToSpeech()
  }

  private fun requestAudioFocus(usage: Int, focusGain: Int): Boolean {
    val am = audioManager ?: return false
    synchronized(audioFocusLock) {
      audioFocusRequest?.let { existing ->
        am.abandonAudioFocusRequest(existing)
        audioFocusRequest = null
      }
      val playbackAttributes = AudioAttributes.Builder()
        .setUsage(usage)
        .setContentType(AudioAttributes.CONTENT_TYPE_SPEECH)
        .build()

      val focusRequest = AudioFocusRequest.Builder(focusGain)
        .setAudioAttributes(playbackAttributes)
        .setAcceptsDelayedFocusGain(false)
        .setOnAudioFocusChangeListener { focusChange ->
          if (focusChange == AudioManager.AUDIOFOCUS_LOSS ||
            focusChange == AudioManager.AUDIOFOCUS_LOSS_TRANSIENT
          ) {
            stopSpeaking()
            stopVoiceListening()
          }
        }
        .build()

      audioFocusRequest = focusRequest
      return am.requestAudioFocus(focusRequest) == AudioManager.AUDIOFOCUS_REQUEST_GRANTED
    }
  }

  private fun abandonAudioFocus() {
    val am = audioManager ?: return
    synchronized(audioFocusLock) {
      audioFocusRequest?.let { req ->
        am.abandonAudioFocusRequest(req)
        audioFocusRequest = null
      }
    }
  }

  private fun abandonAudioFocusIfGenerationMatches(expectedGen: Long) {
    val am = audioManager ?: return
    synchronized(audioFocusLock) {
      val stillIdleForGen = synchronized(speechStateLock) {
        speechGeneration.get() == expectedGen && activeUtterances.isEmpty()
      }
      if (!stillIdleForGen) return
      audioFocusRequest?.let { req ->
        am.abandonAudioFocusRequest(req)
        audioFocusRequest = null
      }
    }
  }

  private fun onUtteranceFinished(utteranceId: String?) {
    val finishedGen: Long? = synchronized(speechStateLock) {
      utteranceId?.let { activeUtterances.remove(it) }
      if (activeUtterances.isEmpty()) {
        activeArticulationBoost = 1.0f
        activeAsmrSuppressBoost = false
        speechGeneration.incrementAndGet()
      } else {
        null
      }
    }
    if (finishedGen != null) {
      if (speechGeneration.get() == finishedGen) {
        wordSubStepJob.getAndSet(null)?.cancel()
      }
      abandonAudioFocusIfGenerationMatches(finishedGen)
      stopPhonemeCadenceJob(finishedGen)
    }
  }

  private fun handleTtsInitialized(engine: TextToSpeech, status: Int) {
    if (isShutdown) {
      runCatching {
        engine.stop()
        engine.shutdown()
      }
      return
    }
    if (status == TextToSpeech.SUCCESS) {
      applyActiveVoiceToTtsEngine(engine)
      engine.setOnUtteranceProgressListener(object : UtteranceProgressListener() {
        override fun onStart(utteranceId: String?) {
          val entry = synchronized(speechStateLock) {
            val found = utteranceId?.let { activeUtterances[it] } ?: return
            if (isShutdown || speechGeneration.get() != found.generation) return
            found
          }
          val gen = entry.generation
          wordSubStepJob.getAndSet(null)?.cancel()
          scope.launch(Dispatchers.Main) {
            if (!isShutdown && speechGeneration.get() == gen) {
              onSpeakingStateChanged(true)
              onSpeechArticulationFrame(SpeechArticulationFrame.createBreathInhale(0.45f))
            }
          }
          startPhonemeCadenceJob(
            entry.text,
            generation = gen,
            initialBreathDelayMs = 48L,
            articulationBoost = entry.articulationBoost,
            isAsmrActive = entry.isAsmrActive
          )
        }

        override fun onRangeStart(utteranceId: String?, start: Int, end: Int, frame: Int) {
          val entry = synchronized(speechStateLock) {
            val found = utteranceId?.let { activeUtterances[it] } ?: return
            if (isShutdown || speechGeneration.get() != found.generation) return
            found
          }
          val gen = entry.generation
          val fullText = entry.text
          if (start in 0 until fullText.length) {
            val safeEnd = end.coerceIn(start + 1, fullText.length)
            val stepFrames = buildWordCoarticulationFrames(fullText, start, safeEnd)
            lastRangeVisemeTimestampMs = System.currentTimeMillis()
            val subJob = scope.launch(Dispatchers.Main) {
              for ((idx, artFrame) in stepFrames.withIndex()) {
                val stillActive = synchronized(speechStateLock) {
                  !isShutdown && speechGeneration.get() == gen && activeUtterances.containsKey(utteranceId)
                }
                if (!isActive || !stillActive) {
                  break
                }
                lastRangeVisemeTimestampMs = System.currentTimeMillis()
                val boosted = SpeechArticulationFrame.applySlowReplayBoost(artFrame, entry.articulationBoost, entry.isAsmrActive)
                val (domVowel, domWeight) = boosted.dominantViseme()
                onSpeechArticulationFrame(boosted)
                onVisemeChanged(domVowel, if (domVowel != null) domWeight.coerceAtLeast(0.55f) else 0f)
                if (idx < stepFrames.lastIndex) {
                  delay(42L)
                }
              }
            }
            wordSubStepJob.getAndSet(subJob)?.cancel()
            val stillValid = synchronized(speechStateLock) {
              !isShutdown && speechGeneration.get() == gen && activeUtterances.containsKey(utteranceId)
            }
            if (!stillValid) {
              subJob.cancel()
            }
          }
        }

        override fun onDone(utteranceId: String?) = onUtteranceFinished(utteranceId)

        @Deprecated("Deprecated in Java")
        override fun onError(utteranceId: String?) = onUtteranceFinished(utteranceId)

        override fun onStop(utteranceId: String?, interrupted: Boolean) = onUtteranceFinished(utteranceId)
      })
      val drained = synchronized(speechStateLock) {
        isTtsInitialized = !isShutdown
        val copy = pendingSpeechQueue.toList()
        pendingSpeechQueue.clear()
        copy
      }
      if (!isShutdown) {
        drained.forEach { queued ->
          enqueueSentence(
            queued.text, queued.rate, queued.pitch, queued.flushFirst,
            queued.localeOverride, queued.articulationBoost, queued.isAsmrActive
          )
        }
      }
    }
  }

  private fun initTextToSpeech() {
    val engineRef = AtomicReference<TextToSpeech?>(null)
    val pendingInitStatus = AtomicReference<Int?>(null)
    val engine = TextToSpeech(context.applicationContext) { status ->
      val boundEngine = engineRef.get()
      if (boundEngine == null) {
        pendingInitStatus.set(status)
        val raceEngine = engineRef.get()
        if (raceEngine != null && pendingInitStatus.getAndSet(null) != null) {
          handleTtsInitialized(raceEngine, status)
        }
      } else {
        handleTtsInitialized(boundEngine, status)
      }
    }
    val published = synchronized(ttsLifecycleLock) {
      if (isShutdown) {
        false
      } else {
        tts = engine
        engineRef.set(engine)
        true
      }
    }
    if (!published) {
      runCatching {
        engine.stop()
        engine.shutdown()
      }
      return
    }
    val earlyStatus = pendingInitStatus.getAndSet(null)
    if (earlyStatus != null) {
      handleTtsInitialized(engine, earlyStatus)
    }
  }

  fun applyVoicePack(
    packId: String,
    locale: Locale = resolveBuiltInVoicePack(packId)?.locale ?: Locale.US,
    rateScale: Float = resolveBuiltInVoicePack(packId)?.rateScale ?: 1.0f,
    pitchScale: Float = resolveBuiltInVoicePack(packId)?.pitchScale ?: 1.0f,
    preferredVoiceName: String = resolveBuiltInVoicePack(packId)?.preferredVoiceName.orEmpty()
  ) {
    activeVoicePackId = packId.trim().ifEmpty { "miyuki_graceful" }
    activeVoiceLocale = locale
    activeRateScale = if (rateScale.isFinite()) rateScale.coerceIn(0.6f, 1.5f) else 1.0f
    activePitchScale = if (pitchScale.isFinite()) pitchScale.coerceIn(0.6f, 1.5f) else 1.0f
    activePreferredVoiceName = preferredVoiceName.trim()
    if (isTtsInitialized) {
      applyActiveVoiceToTtsEngine()
    }
  }

  /**
   * Routes companion Mood + Energy into subtle TTS prosody bounds:
   * rate multiplier strictly clamped to [0.90, 1.08], pitch multiplier to [0.95, 1.06].
   */
  fun setCompanionMoodProsody(mood: CompanionMoodKind, energy01: Float) {
    val mod = computeMoodProsodyModifiers(mood, energy01)
    activeMoodRateMultiplier = mod.rateMultiplier.coerceIn(
      CompanionBondAndRoutineEngine.MIN_PROSODY_RATE_MULTIPLIER,
      CompanionBondAndRoutineEngine.MAX_PROSODY_RATE_MULTIPLIER
    )
    activeMoodPitchMultiplier = mod.pitchMultiplier.coerceIn(
      CompanionBondAndRoutineEngine.MIN_PROSODY_PITCH_MULTIPLIER,
      CompanionBondAndRoutineEngine.MAX_PROSODY_PITCH_MULTIPLIER
    )
  }

  private fun applyActiveVoiceToTtsEngine(targetEngine: TextToSpeech? = tts) {
    val engine = targetEngine ?: return
    runCatching {
      val langResult = engine.setLanguage(activeVoiceLocale)
      if (langResult == TextToSpeech.LANG_MISSING_DATA || langResult == TextToSpeech.LANG_NOT_SUPPORTED) {
        engine.language = Locale.getDefault()
      }
      val preferred = activePreferredVoiceName
      if (preferred.isNotEmpty()) {
        val match = engine.voices?.firstOrNull { v ->
          v.name.equals(preferred, ignoreCase = true) ||
            v.name.contains(preferred, ignoreCase = true)
        }
        if (match != null) {
          engine.voice = match
        }
      }
    }
  }

  fun speak(text: String, rate: Float = 1.04f, pitch: Float = 1.10f) {
    enqueueSentence(text = text, rate = rate, pitch = pitch, flushFirst = true)
  }

  fun enqueueSentence(
    text: String,
    rate: Float = 1.04f,
    pitch: Float = 1.10f,
    flushFirst: Boolean = false,
    localeOverride: Locale? = null,
    articulationBoost: Float = 1.0f,
    isAsmrActive: Boolean = false
  ) {
    if (isShutdown) return
    val clean = text.trim()
    if (clean.isEmpty()) return

    val safeBoost = if (articulationBoost.isFinite()) articulationBoost.coerceIn(1.0f, 1.35f) else 1.0f
    val autoStopMs = (clean.length * 55L).coerceIn(1200L, 6500L)
    if (flushFirst) {
      wordSubStepJob.getAndSet(null)?.cancel()
    }

    var initializedNow = false
    var wasEmpty = false
    var utteranceId: String? = null
    var utteranceGen = 0L
    synchronized(speechStateLock) {
      if (isShutdown) return
      if (flushFirst) {
        speechGeneration.incrementAndGet()
        activeUtterances.clear()
        pendingSpeechQueue.clear()
      }
      wasEmpty = activeUtterances.isEmpty()
      activeArticulationBoost = safeBoost
      activeAsmrSuppressBoost = isAsmrActive
      if (!isTtsInitialized) {
        pendingSpeechQueue.addLast(QueuedSpeech(clean, rate, pitch, flushFirst, localeOverride, safeBoost, isAsmrActive))
        initializedNow = false
        utteranceGen = speechGeneration.get()
      } else {
        initializedNow = true
        if (wasEmpty && !flushFirst) {
          speechGeneration.incrementAndGet()
        }
        utteranceGen = speechGeneration.get()
        val id = "utt_${UUID.randomUUID()}"
        activeUtterances[id] = UtteranceEntry(clean, utteranceGen, safeBoost, isAsmrActive)
        utteranceId = id
      }
    }

    if (!initializedNow) {
      if (flushFirst || lipSyncFallbackJob.get()?.isActive != true) {
        // Animate visemes even if TTS engine is still warming up
        startPhonemeCadenceJob(clean, autoStopAfterMs = autoStopMs, generation = utteranceGen)
      }
      return
    }

    val activeEngine = tts
    val needFocus = synchronized(audioFocusLock) { audioFocusRequest == null } || flushFirst || wasEmpty
    if (needFocus) {
      requestAudioFocus(AudioAttributes.USAGE_ASSISTANT, AudioManager.AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK)
    }

    if (localeOverride != null) {
      runCatching { activeEngine?.setLanguage(localeOverride) }
    } else {
      applyActiveVoiceToTtsEngine(activeEngine)
    }
    val effRate = if (localeOverride != null || safeBoost > 1.01f) {
      rate.coerceIn(0.6f, 1.8f)
    } else {
      (rate * activeRateScale * activeMoodRateMultiplier).coerceIn(0.6f, 1.8f)
    }
    activeEngine?.setSpeechRate(effRate)
    activeEngine?.setPitch((pitch * activePitchScale * activeMoodPitchMultiplier).coerceIn(0.6f, 1.6f))
    val id = utteranceId ?: return
    val queueMode = if (flushFirst) TextToSpeech.QUEUE_FLUSH else TextToSpeech.QUEUE_ADD
    val ttsParams = buildTtsAcousticsBundle(isAsmrActive)
    val result = ttsSpeakForTest?.invoke(clean, queueMode, id)
      ?: activeEngine?.speak(clean, queueMode, ttsParams, id)
      ?: TextToSpeech.ERROR
    if (result == TextToSpeech.ERROR) {
      val shouldFallback = synchronized(speechStateLock) {
        activeUtterances.remove(id)
        activeUtterances.isEmpty() && !isShutdown && speechGeneration.get() == utteranceGen
      }
      if (shouldFallback) {
        startPhonemeCadenceJob(
          clean,
          autoStopAfterMs = autoStopMs,
          generation = utteranceGen,
          articulationBoost = safeBoost,
          isAsmrActive = isAsmrActive
        )
      }
    }
  }

  fun stopSpeaking() {
    val nextGen = synchronized(speechStateLock) {
      val gen = speechGeneration.incrementAndGet()
      activeArticulationBoost = 1.0f
      activeAsmrSuppressBoost = false
      pendingSpeechQueue.clear()
      activeUtterances.clear()
      gen
    }
    wordSubStepJob.getAndSet(null)?.cancel()
    runCatching { tts?.stop() }
    abandonAudioFocus()
    stopPhonemeCadenceJob(nextGen)
  }

  private fun startPhonemeCadenceJob(
    text: String,
    autoStopAfterMs: Long? = null,
    generation: Long = speechGeneration.get(),
    initialBreathDelayMs: Long = 0L,
    articulationBoost: Float = activeArticulationBoost,
    isAsmrActive: Boolean = activeAsmrSuppressBoost
  ) {
    lastRangeVisemeTimestampMs = 0L
    val cues = SpeechPhonemeCoarticulator.extractTextCoarticulationSequence(text)
    val vowels = extractVowelSequence(text)
    val newJob = scope.launch(Dispatchers.Main) {
      if (isShutdown || speechGeneration.get() != generation) return@launch
      onSpeakingStateChanged(true)
      if (initialBreathDelayMs > 0L) {
        delay(initialBreathDelayMs)
      }
      val startTime = System.currentTimeMillis()
      var idx = 0
      while (isActive && !isShutdown && speechGeneration.get() == generation) {
        if (autoStopAfterMs != null && System.currentTimeMillis() - startTime >= autoStopAfterMs) {
          break
        }
        val timeSinceLastRangeViseme = System.currentTimeMillis() - lastRangeVisemeTimestampMs
        // Prioritize real-time word-boundary phonemes emitted by TTS onRangeStart.
        // The synthetic cadence loop only emits if no onRangeStart event occurred recently (>= 300ms)
        // or if onRangeStart is not supported by the platform TTS (lastRangeVisemeTimestampMs == 0L).
        if (lastRangeVisemeTimestampMs == 0L || timeSinceLastRangeViseme >= 300L) {
          if (cues.isNotEmpty()) {
            val cueIdx = idx % cues.size
            val cue = cues[cueIdx]
            val nextCls = if (cueIdx + 1 < cues.size) cues[cueIdx + 1].phonemeClass else ArticulationPhonemeClass.Silence
            val env = 0.72f + (idx % 3) * 0.10f
            val artFrame = SpeechPhonemeCoarticulator.buildFrameForPhoneme(
              cls = cue.phonemeClass,
              intensity01 = (cue.intensity * env).coerceIn(0f, 1f),
              nextRoundness01 = SpeechPhonemeCoarticulator.getClassRoundness(nextCls),
              nextOpenness01 = SpeechPhonemeCoarticulator.getClassOpenness(nextCls),
              prosodyBoost01 = cue.prosodyBoost,
              isQuestion = cue.isQuestion,
              isExclamation = cue.isExclamation
            )
            val boosted = SpeechArticulationFrame.applySlowReplayBoost(artFrame, articulationBoost, isAsmrActive)
            val (domVowel, domWeight) = boosted.dominantViseme()
            onSpeechArticulationFrame(boosted)
            onVisemeChanged(domVowel, domWeight)
          } else {
            val v = vowels[idx % vowels.size]
            val weight = 0.55f + (idx % 3) * 0.16f
            val rawFrame = SpeechPhonemeCoarticulator.buildFrameForPhoneme(
              SpeechPhonemeCoarticulator.mapVisemeToken(v),
              intensity01 = weight
            )
            val artFrame = SpeechArticulationFrame.applySlowReplayBoost(rawFrame, articulationBoost, isAsmrActive)
            onSpeechArticulationFrame(artFrame)
            onVisemeChanged(v, weight)
          }
          idx++
        }
        delay(68L)
      }
      val shouldClearSpeaking = synchronized(speechStateLock) {
        activeUtterances.isEmpty() && !isShutdown && speechGeneration.get() == generation
      }
      if (shouldClearSpeaking) {
        onSpeechArticulationFrame(SpeechArticulationFrame.ZERO)
        onVisemeChanged(null, 0f)
        onSpeakingStateChanged(false)
        abandonAudioFocusIfGenerationMatches(generation)
      }
    }
    val previousJob = lipSyncFallbackJob.getAndSet(newJob)
    previousJob?.cancel()
    if (isShutdown || speechGeneration.get() != generation) {
      newJob.cancel()
    }
  }

  private fun stopPhonemeCadenceJob(expectedGen: Long) {
    val job = lipSyncFallbackJob.getAndSet(null)
    job?.cancel()
    lastRangeVisemeTimestampMs = 0L
    scope.launch(Dispatchers.Main) {
      if (!isShutdown && speechGeneration.get() == expectedGen) {
        onSpeechArticulationFrame(SpeechArticulationFrame.ZERO)
        onVisemeChanged(null, 0f)
        onSpeakingStateChanged(false)
      }
    }
  }

  private fun extractVowelSequence(text: String): List<String> {
    val result = mutableListOf<String>()
    for (ch in text.lowercase(Locale.US)) {
      when (ch) {
        'a' -> result.add("aa")
        'i', 'y' -> result.add("ih")
        'u', 'w' -> result.add("ou")
        'e' -> result.add("ee")
        'o' -> result.add("oh")
      }
    }
    return if (result.isEmpty()) listOf("aa", "ee", "ih", "oh", "ou") else result
  }

  fun startVoiceListening(languageTagOverride: String? = null) {
    if (isShutdown) return
    isStoppingRecognitionManually = false
    stopSpeaking()
    if (isShutdown) return
    requestAudioFocus(AudioAttributes.USAGE_ASSISTANT, AudioManager.AUDIOFOCUS_GAIN_TRANSIENT_EXCLUSIVE)
    scope.launch(Dispatchers.Main) {
      if (isShutdown) {
        abandonAudioFocus()
        return@launch
      }
      isStoppingRecognitionManually = false
      try {
        val recognitionAvailable = isRecognitionAvailableForTest?.invoke()
          ?: SpeechRecognizer.isRecognitionAvailable(context)
        if (!recognitionAvailable) {
          abandonAudioFocus()
          onVoiceError("On-device Speech Recognition is not available on this device.")
          return@launch
        }
        if (isShutdown) {
          abandonAudioFocus()
          return@launch
        }
        if (speechRecognizer == null) {
          val created = speechRecognizerFactoryForTest?.invoke(context)
            ?: SpeechRecognizer.createSpeechRecognizer(context)
          if (isShutdown) {
            runCatching { created.destroy() }
            abandonAudioFocus()
            return@launch
          }
          speechRecognizer = created.apply {
            setRecognitionListener(object : RecognitionListener {
              override fun onReadyForSpeech(params: Bundle?) {
                onListeningStateChanged(true)
              }

              override fun onBeginningOfSpeech() {
                onListeningStateChanged(true)
              }

              override fun onRmsChanged(rmsdB: Float) {
                val normalized = ((rmsdB + 2f) / 12f).coerceIn(0f, 1f)
                onListeningRmsChanged(normalized)
              }
              override fun onBufferReceived(buffer: ByteArray?) {
                if (buffer != null && buffer.isNotEmpty()) {
                  onListeningPcmBuffer(buffer)
                }
              }

              override fun onEndOfSpeech() {
                onListeningStateChanged(false)
              }

              override fun onError(error: Int) {
                onListeningStateChanged(false)
                abandonAudioFocus()
                // Cleanly destroy dead instance synchronously on main thread so subsequent attempts
                // allocate a fresh instance without ERROR_CLIENT (code 5) or service deadlock
                runCatching {
                  speechRecognizer?.destroy()
                  speechRecognizer = null
                }
                if (isStoppingRecognitionManually) {
                  isStoppingRecognitionManually = false
                  return
                }
                val msg = when (error) {
                  SpeechRecognizer.ERROR_NO_MATCH -> "Didn't catch that—tap the mic to try again."
                  SpeechRecognizer.ERROR_SPEECH_TIMEOUT -> "Voice input timed out."
                  SpeechRecognizer.ERROR_INSUFFICIENT_PERMISSIONS -> "Microphone permission is required for voice chat."
                  SpeechRecognizer.ERROR_CLIENT -> "Voice recognition client reset."
                  else -> "Voice recognition note (code $error)."
                }
                onVoiceError(msg)
              }

              override fun onResults(results: Bundle?) {
                isStoppingRecognitionManually = false
                onListeningStateChanged(false)
                abandonAudioFocus()
                val matches = results?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION)
                val best = matches?.firstOrNull()?.trim().orEmpty()
                if (best.isNotEmpty()) {
                  onFinalTranscript(best)
                }
              }

              override fun onPartialResults(partialResults: Bundle?) {
                val matches = partialResults?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION)
                val partial = matches?.firstOrNull()?.trim().orEmpty()
                if (partial.isNotEmpty()) {
                  onPartialTranscript(partial)
                }
              }

              override fun onEvent(eventType: Int, params: Bundle?) {}
            })
          }
        }

        val intent = Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH).apply {
          putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
          val safeTag = languageTagOverride?.trim().orEmpty()
          if (safeTag.isNotEmpty()) {
            putExtra(RecognizerIntent.EXTRA_LANGUAGE, safeTag)
            putExtra(RecognizerIntent.EXTRA_LANGUAGE_PREFERENCE, safeTag)
          } else {
            putExtra(RecognizerIntent.EXTRA_LANGUAGE, Locale.getDefault())
          }
          putExtra(RecognizerIntent.EXTRA_PARTIAL_RESULTS, true)
          putExtra(RecognizerIntent.EXTRA_MAX_RESULTS, 1)
        }
        if (isShutdown) {
          abandonAudioFocus()
          return@launch
        }
        speechRecognizer?.startListening(intent)
      } catch (e: Exception) {
        onListeningStateChanged(false)
        abandonAudioFocus()
        onVoiceError("Could not start microphone: ${e.message}")
      }
    }
  }

  private val reverbLock = Any()
  @Volatile private var activeRoomAcoustics: com.joyfulpascal.companion.ai.RoomAcousticProfile =
    com.joyfulpascal.companion.ai.RoomAcousticProfile.DRY_OFF
  @Volatile private var ttsAudioSessionId: Int = 0
  @Volatile private var reverbUnavailable: Boolean = false
  private var ttsEnvironmentalReverb: android.media.audiofx.EnvironmentalReverb? = null

  /**
   * Feature #16 (C5) / Wave 3.1 Whisper-to-Room Acoustics: configures optional Android
   * EnvironmentalReverb on the TTS voice session, strictly attenuated in Option 1 ASMR mode,
   * synchronized across threads, releasing native handles on disable, and latching unavailability
   * cleanly on emulators/Robolectric.
   */
  fun setRoomAcousticProfile(profile: com.joyfulpascal.companion.ai.RoomAcousticProfile, isAsmr: Boolean) {
    val safe = com.joyfulpascal.companion.ai.RealityLockSolver.applyAsmrSafetyClamp(profile, isAsmr)
    activeRoomAcoustics = safe
    applyTtsReverbSafe(safe, isAsmr)
  }

  fun clearRoomAcousticProfile() {
    activeRoomAcoustics = com.joyfulpascal.companion.ai.RoomAcousticProfile.DRY_OFF
    releaseTtsReverbLocked()
  }

  private fun releaseTtsReverbLocked() {
    synchronized(reverbLock) {
      val rev = ttsEnvironmentalReverb
      ttsEnvironmentalReverb = null
      if (rev != null) {
        runCatching { rev.enabled = false }
        runCatching { rev.release() }
      }
    }
  }

  private fun buildTtsAcousticsBundle(isAsmrActive: Boolean): android.os.Bundle? {
    if (isShutdown || reverbUnavailable) return null
    val prof = activeRoomAcoustics
    if (!prof.isActive) return null
    val attached = applyTtsReverbSafe(prof, isAsmrActive)
    if (!attached) return null
    val sid = ttsAudioSessionId
    if (sid <= 0) return null
    return runCatching {
      android.os.Bundle().apply {
        putInt(TextToSpeech.Engine.KEY_PARAM_SESSION_ID, sid)
      }
    }.getOrNull()
  }

  private fun ensureTtsReverbSessionIdLocked(): Int {
    if (ttsAudioSessionId > 0) return ttsAudioSessionId
    val generated = runCatching {
      val am = context.getSystemService(Context.AUDIO_SERVICE) as? AudioManager
      am?.generateAudioSessionId() ?: AudioManager.ERROR
    }.getOrDefault(AudioManager.ERROR)
    if (generated > 0) {
      ttsAudioSessionId = generated
    }
    return ttsAudioSessionId
  }

  private fun applyTtsReverbSafe(profile: com.joyfulpascal.companion.ai.RoomAcousticProfile, isAsmr: Boolean): Boolean {
    val safe = com.joyfulpascal.companion.ai.RealityLockSolver.applyAsmrSafetyClamp(profile, isAsmr)
    synchronized(reverbLock) {
      if (isShutdown || !safe.isActive) {
        val rev = ttsEnvironmentalReverb
        ttsEnvironmentalReverb = null
        if (rev != null) {
          runCatching { rev.enabled = false }
          runCatching { rev.release() }
        }
        return false
      }
      if (reverbUnavailable) return false
      val sid = ensureTtsReverbSessionIdLocked()
      if (sid <= 0) return false
      return runCatching {
        val rev = ttsEnvironmentalReverb ?: android.media.audiofx.EnvironmentalReverb(0, sid).also {
          ttsEnvironmentalReverb = it
        }
        val decayMs = (safe.rt60Sec * 1000f).toInt().coerceIn(150, 1650)
        val reflDelayMs = safe.preDelayMs.toInt().coerceIn(4, 30)
        val roomMb = (-2400 + (safe.wetMix01 * 2000f).toInt()).coerceIn(-2400, -400).toShort()
        val reverbMb = (-2000 + (safe.wetMix01 * 1800f).toInt()).coerceIn(-2000, -200).toShort()
        rev.decayTime = decayMs
        rev.reflectionsDelay = reflDelayMs
        rev.roomLevel = roomMb
        rev.reverbLevel = reverbMb
        rev.enabled = true
        true
      }.getOrElse {
        reverbUnavailable = true
        val rev = ttsEnvironmentalReverb
        ttsEnvironmentalReverb = null
        if (rev != null) {
          runCatching { rev.release() }
        }
        false
      }
    }
  }

  fun stopVoiceListening() {
    isStoppingRecognitionManually = true
    scope.launch(Dispatchers.Main.immediate) {
      isStoppingRecognitionManually = true
      runCatching { speechRecognizer?.stopListening() }
      onListeningStateChanged(false)
      abandonAudioFocus()
    }
  }

  fun shutdown() {
    val wasActive = synchronized(speechStateLock) {
      val active = activeUtterances.isNotEmpty() || lipSyncFallbackJob.get()?.isActive == true
      isShutdown = true
      isTtsInitialized = false
      speechGeneration.incrementAndGet()
      pendingSpeechQueue.clear()
      activeUtterances.clear()
      active
    }
    wordSubStepJob.getAndSet(null)?.cancel()
    val job = lipSyncFallbackJob.getAndSet(null)
    job?.cancel()
    lastRangeVisemeTimestampMs = 0L
    if (wasActive) {
      runCatching {
        onSpeechArticulationFrame(SpeechArticulationFrame.ZERO)
        onVisemeChanged(null, 0f)
        onSpeakingStateChanged(false)
      }
    }
    abandonAudioFocus()
    val sr = speechRecognizer
    speechRecognizer = null
    if (sr != null) {
      android.os.Handler(android.os.Looper.getMainLooper()).post {
        runCatching { sr.destroy() }
      }
    }
    releaseTtsReverbLocked()
    val engineToClose = synchronized(ttsLifecycleLock) {
      val cur = tts
      tts = null
      cur
    }
    runCatching {
      engineToClose?.stop()
      engineToClose?.shutdown()
    }
  }

  internal fun markTtsInitializedForTest(initialized: Boolean) {
    synchronized(speechStateLock) {
      isTtsInitialized = initialized
    }
  }

  internal fun simulateUtteranceDoneForTest(utteranceId: String?) {
    onUtteranceFinished(utteranceId)
  }

  internal fun getSpeechGenerationForTest(): Long = speechGeneration.get()

  internal fun getActiveUtteranceGenerationsForTest(): Map<String, Long> =
    synchronized(speechStateLock) {
      activeUtterances.mapValues { it.value.generation }
    }

  internal fun hasSpeechRecognizerForTest(): Boolean = speechRecognizer != null
}
