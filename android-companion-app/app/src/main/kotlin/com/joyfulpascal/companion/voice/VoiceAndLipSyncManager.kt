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
  private val onListeningRmsChanged: (Float) -> Unit = {}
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
  }

  private data class QueuedSpeech(
    val text: String,
    val rate: Float,
    val pitch: Float,
    val flushFirst: Boolean
  )

  @Volatile private var activeVoicePackId: String = "miyuki_graceful"
  @Volatile private var activeVoiceLocale: Locale = Locale.US
  @Volatile private var activeRateScale: Float = 1.0f
  @Volatile private var activePitchScale: Float = 1.0f
  @Volatile private var activeMoodRateMultiplier: Float = 1.0f
  @Volatile private var activeMoodPitchMultiplier: Float = 1.0f
  @Volatile private var activePreferredVoiceName: String = ""

  private var tts: TextToSpeech? = null
  @Volatile private var isTtsInitialized = false
  @Volatile private var isShutdown = false
  @Volatile private var isStoppingRecognitionManually = false
  private val speechGeneration = AtomicLong(0L)
  private val pendingSpeechLock = Any()
  private val pendingSpeechQueue = ArrayDeque<QueuedSpeech>()
  private val activeUtterances = ConcurrentHashMap<String, String>()
  private val lipSyncFallbackJob = AtomicReference<Job?>(null)
  private val wordSubStepJob = AtomicReference<Job?>(null)
  @Volatile private var lastRangeVisemeTimestampMs: Long = 0L
  private var speechRecognizer: SpeechRecognizer? = null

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

  private fun initTextToSpeech() {
    val engine = TextToSpeech(context.applicationContext) { status ->
      if (isShutdown) {
        runCatching {
          tts?.stop()
          tts?.shutdown()
        }
        return@TextToSpeech
      }
      if (status == TextToSpeech.SUCCESS) {
        applyActiveVoiceToTtsEngine()
        tts?.setOnUtteranceProgressListener(object : UtteranceProgressListener() {
          override fun onStart(utteranceId: String?) {
            val gen = speechGeneration.get()
            wordSubStepJob.getAndSet(null)?.cancel()
            scope.launch(Dispatchers.Main) {
              if (!isShutdown && speechGeneration.get() == gen) {
                onSpeakingStateChanged(true)
              }
            }
            val text = utteranceId?.let { activeUtterances[it] }.orEmpty()
            startPhonemeCadenceJob(text, generation = gen)
          }

          override fun onRangeStart(utteranceId: String?, start: Int, end: Int, frame: Int) {
            val gen = speechGeneration.get()
            val fullText = utteranceId?.let { activeUtterances[it] } ?: return
            if (isShutdown) return
            if (start in 0 until fullText.length) {
              val safeEnd = end.coerceIn(start + 1, fullText.length)
              val word = fullText.substring(start, safeEnd)
              val stepVowels = extractWordVowelSequence(word)
              lastRangeVisemeTimestampMs = System.currentTimeMillis()
              val subJob = scope.launch(Dispatchers.Main) {
                for ((idx, vowel) in stepVowels.withIndex()) {
                  if (!isActive || isShutdown || speechGeneration.get() != gen || !activeUtterances.containsKey(utteranceId)) {
                    break
                  }
                  lastRangeVisemeTimestampMs = System.currentTimeMillis()
                  val weight = if (idx == 0) 0.90f else 0.78f
                  onVisemeChanged(vowel, weight)
                  if (idx < stepVowels.lastIndex) {
                    delay(65L)
                  }
                }
              }
              wordSubStepJob.getAndSet(subJob)?.cancel()
              if (speechGeneration.get() != gen || !activeUtterances.containsKey(utteranceId)) {
                subJob.cancel()
              }
            }
          }

          override fun onDone(utteranceId: String?) {
            utteranceId?.let { activeUtterances.remove(it) }
            if (activeUtterances.isEmpty()) {
              speechGeneration.incrementAndGet()
              wordSubStepJob.getAndSet(null)?.cancel()
              abandonAudioFocus()
              stopPhonemeCadenceJob()
            }
          }

          @Deprecated("Deprecated in Java")
          override fun onError(utteranceId: String?) {
            utteranceId?.let { activeUtterances.remove(it) }
            if (activeUtterances.isEmpty()) {
              speechGeneration.incrementAndGet()
              wordSubStepJob.getAndSet(null)?.cancel()
              abandonAudioFocus()
              stopPhonemeCadenceJob()
            }
          }

          override fun onStop(utteranceId: String?, interrupted: Boolean) {
            utteranceId?.let { activeUtterances.remove(it) }
            if (activeUtterances.isEmpty()) {
              speechGeneration.incrementAndGet()
              wordSubStepJob.getAndSet(null)?.cancel()
              abandonAudioFocus()
              stopPhonemeCadenceJob()
            }
          }
        })
        val drained = synchronized(pendingSpeechLock) {
          isTtsInitialized = !isShutdown
          val copy = pendingSpeechQueue.toList()
          pendingSpeechQueue.clear()
          copy
        }
        if (!isShutdown) {
          drained.forEach { queued ->
            enqueueSentence(queued.text, queued.rate, queued.pitch, queued.flushFirst)
          }
        }
      }
    }
    if (isShutdown) {
      runCatching { engine.shutdown() }
    } else {
      tts = engine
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

  fun clearCompanionMoodProsody() {
    activeMoodRateMultiplier = 1.0f
    activeMoodPitchMultiplier = 1.0f
  }

  fun currentMoodProsodyModifiers(): Pair<Float, Float> =
    activeMoodRateMultiplier to activeMoodPitchMultiplier

  private fun applyActiveVoiceToTtsEngine() {
    val engine = tts ?: return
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
    flushFirst: Boolean = false
  ) {
    if (isShutdown) return
    val clean = text.trim()
    if (clean.isEmpty()) return

    val autoStopMs = (clean.length * 55L).coerceIn(1200L, 6500L)
    if (flushFirst) {
      speechGeneration.incrementAndGet()
      wordSubStepJob.getAndSet(null)?.cancel()
      activeUtterances.clear()
      synchronized(pendingSpeechLock) {
        pendingSpeechQueue.clear()
      }
    }

    val initializedNow = synchronized(pendingSpeechLock) {
      if (!isTtsInitialized) {
        pendingSpeechQueue.addLast(QueuedSpeech(clean, rate, pitch, flushFirst))
        false
      } else {
        true
      }
    }
    if (!initializedNow) {
      if (flushFirst || lipSyncFallbackJob.get()?.isActive != true) {
        // Animate visemes even if TTS engine is still warming up
        startPhonemeCadenceJob(clean, autoStopAfterMs = autoStopMs, generation = speechGeneration.get())
      }
      return
    }

    val needFocus = synchronized(audioFocusLock) { audioFocusRequest == null } || flushFirst
    if (needFocus) {
      requestAudioFocus(AudioAttributes.USAGE_ASSISTANT, AudioManager.AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK)
    }

    tts?.setSpeechRate((rate * activeRateScale * activeMoodRateMultiplier).coerceIn(0.6f, 1.8f))
    tts?.setPitch((pitch * activePitchScale * activeMoodPitchMultiplier).coerceIn(0.6f, 1.6f))
    val utteranceId = "utt_${UUID.randomUUID()}"
    activeUtterances[utteranceId] = clean
    val queueMode = if (flushFirst) TextToSpeech.QUEUE_FLUSH else TextToSpeech.QUEUE_ADD
    val result = tts?.speak(clean, queueMode, null, utteranceId) ?: TextToSpeech.ERROR
    if (result == TextToSpeech.ERROR) {
      activeUtterances.remove(utteranceId)
      if (activeUtterances.isEmpty()) {
        startPhonemeCadenceJob(clean, autoStopAfterMs = autoStopMs, generation = speechGeneration.get())
      }
    }
  }

  fun stopSpeaking() {
    speechGeneration.incrementAndGet()
    synchronized(pendingSpeechLock) {
      pendingSpeechQueue.clear()
    }
    wordSubStepJob.getAndSet(null)?.cancel()
    runCatching { tts?.stop() }
    activeUtterances.clear()
    abandonAudioFocus()
    stopPhonemeCadenceJob()
  }

  private fun startPhonemeCadenceJob(
    text: String,
    autoStopAfterMs: Long? = null,
    generation: Long = speechGeneration.get()
  ) {
    lastRangeVisemeTimestampMs = 0L
    val vowels = extractVowelSequence(text)
    val newJob = scope.launch(Dispatchers.Main) {
      if (isShutdown || speechGeneration.get() != generation) return@launch
      onSpeakingStateChanged(true)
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
          val v = vowels[idx % vowels.size]
          val weight = 0.55f + (idx % 3) * 0.16f
          onVisemeChanged(v, weight)
          idx++
        }
        delay(95L)
      }
      if (activeUtterances.isEmpty() && speechGeneration.get() == generation) {
        onVisemeChanged(null, 0f)
        onSpeakingStateChanged(false)
        abandonAudioFocus()
      }
    }
    val previousJob = lipSyncFallbackJob.getAndSet(newJob)
    previousJob?.cancel()
  }

  private fun stopPhonemeCadenceJob() {
    val job = lipSyncFallbackJob.getAndSet(null)
    job?.cancel()
    lastRangeVisemeTimestampMs = 0L
    scope.launch(Dispatchers.Main) {
      onVisemeChanged(null, 0f)
      onSpeakingStateChanged(false)
    }
  }

  private fun extractDominantViseme(word: String): String {
    val lower = word.lowercase()
    return when {
      lower.contains("oo") || lower.contains("ou") || lower.contains("u") || lower.contains("w") -> "ou"
      lower.contains("ee") || lower.contains("ea") || lower.contains("i") || lower.contains("y") -> "ih"
      lower.contains("oh") || lower.contains("oa") || lower.contains("o") -> "oh"
      lower.contains("a") -> "aa"
      lower.contains("e") -> "ee"
      else -> "aa"
    }
  }

  private fun extractWordVowelSequence(word: String): List<String> {
    val result = mutableListOf<String>()
    for (ch in word.lowercase()) {
      val v = when (ch) {
        'a' -> "aa"
        'i', 'y' -> "ih"
        'u', 'w' -> "ou"
        'e' -> "ee"
        'o' -> "oh"
        else -> null
      }
      if (v != null && result.lastOrNull() != v) {
        result.add(v)
        if (result.size >= 3) break
      }
    }
    return if (result.isEmpty()) listOf(extractDominantViseme(word)) else result
  }

  private fun extractVowelSequence(text: String): List<String> {
    val result = mutableListOf<String>()
    for (ch in text.lowercase()) {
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

  fun startVoiceListening() {
    isStoppingRecognitionManually = false
    stopSpeaking()
    requestAudioFocus(AudioAttributes.USAGE_ASSISTANT, AudioManager.AUDIOFOCUS_GAIN_TRANSIENT_EXCLUSIVE)
    scope.launch(Dispatchers.Main) {
      isStoppingRecognitionManually = false
      try {
        if (!SpeechRecognizer.isRecognitionAvailable(context)) {
          abandonAudioFocus()
          onVoiceError("On-device Speech Recognition is not available on this device.")
          return@launch
        }
        if (speechRecognizer == null) {
          speechRecognizer = SpeechRecognizer.createSpeechRecognizer(context).apply {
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
              override fun onBufferReceived(buffer: ByteArray?) {}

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
          putExtra(RecognizerIntent.EXTRA_LANGUAGE, Locale.getDefault())
          putExtra(RecognizerIntent.EXTRA_PARTIAL_RESULTS, true)
          putExtra(RecognizerIntent.EXTRA_MAX_RESULTS, 1)
        }
        speechRecognizer?.startListening(intent)
      } catch (e: Exception) {
        onListeningStateChanged(false)
        abandonAudioFocus()
        onVoiceError("Could not start microphone: ${e.message}")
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
    isShutdown = true
    isTtsInitialized = false
    speechGeneration.incrementAndGet()
    synchronized(pendingSpeechLock) {
      pendingSpeechQueue.clear()
    }
    wordSubStepJob.getAndSet(null)?.cancel()
    val job = lipSyncFallbackJob.getAndSet(null)
    job?.cancel()
    lastRangeVisemeTimestampMs = 0L
    activeUtterances.clear()
    abandonAudioFocus()
    val sr = speechRecognizer
    speechRecognizer = null
    if (sr != null) {
      android.os.Handler(android.os.Looper.getMainLooper()).post {
        runCatching { sr.destroy() }
      }
    }
    runCatching {
      tts?.stop()
      tts?.shutdown()
      tts = null
    }
  }
}
