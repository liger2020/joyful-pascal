package com.joyfulpascal.companion.ai

import com.joyfulpascal.companion.voice.ArticulationPhonemeClass
import com.joyfulpascal.companion.voice.SpeechArticulationFrame
import com.joyfulpascal.companion.voice.SpeechPhonemeCoarticulator
import java.net.URI
import java.util.Locale
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.ceil
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.floor
import kotlin.math.ln
import kotlin.math.pow
import kotlin.math.roundToInt
import kotlin.math.sin
import kotlin.math.sqrt
import kotlin.math.tanh
import kotlinx.serialization.Serializable

/**
 * Feature #9 (U9) — On-Device Neural Singing Voice Synthesis 2.0 & Sequential Squad Harmony.
 * 1:1 Kotlin mirror of `packages-shared/com.joyfulpascal.miyuki.core/Runtime/SingingV2Contracts.cs`
 * verified against `tests/golden/u9_svs2_harmony_vectors.json`.
 */
enum class SingingHarmonyMode(val voices: Int) {
  Solo1(1),
  Duo2(2),
  Trio3(3)
}

enum class SingingHarmonyInterval {
  Third,
  Fifth,
  Octave
}

enum class SingingTimbrePreset {
  Natural,
  IdolBright,
  WarmBallad
}

enum class SingingVoicePartRole {
  LeadSoprano,
  HarmonyMezzo,
  HarmonyHigh
}

/**
 * Persisted SVS 2.0 preferences ONLY. Zero mic PCM, recordings, or cloning audio paths are stored.
 */
@Serializable
data class SingingV2Preferences(
  val schemaVersion: Int = 1,
  val harmonyVoices: Int = 1,
  val harmonyInterval: String = SingingV2Solver.INTERVAL_THIRD,
  val timbrePreset: String = SingingV2Solver.TIMBRE_NATURAL,
  val vibratoDepthCents: Float = 24f,
  val breathiness01: Float = 0.25f,
  val duetCoachOptIn: Boolean = false,
  val duetHarmonyTarget: String = SingingV2Solver.INTERVAL_THIRD,
  val loopbackSvsUrl: String = "",
  val voiceProfileId: String = SingingVoiceProfileGuard.PROFILE_MIYUKI_SOPRANO,
  val updatedAtUtcMs: Long = 0L
) {
  fun sanitized(): SingingV2Preferences {
    val safeVoices = harmonyVoices.coerceIn(1, 3)
    val safeInterval = SingingV2Solver.toIntervalString(SingingV2Solver.parseInterval(harmonyInterval))
    val safeTimbre = SingingV2Solver.toTimbreString(SingingV2Solver.parseTimbre(timbrePreset))
    val safeVib = if (vibratoDepthCents.isFinite()) vibratoDepthCents.coerceIn(0f, 45f) else 24f
    val safeBreath = if (breathiness01.isFinite()) breathiness01.coerceIn(0f, 0.75f) else 0.25f
    val rawDuetInt = SingingV2Solver.parseInterval(duetHarmonyTarget)
    val safeDuetInt = if (rawDuetInt == SingingHarmonyInterval.Octave) SingingHarmonyInterval.Third else rawDuetInt
    return copy(
      schemaVersion = 1,
      harmonyVoices = safeVoices,
      harmonyInterval = safeInterval,
      timbrePreset = safeTimbre,
      vibratoDepthCents = safeVib,
      breathiness01 = safeBreath,
      duetHarmonyTarget = SingingV2Solver.toIntervalString(safeDuetInt),
      loopbackSvsUrl = SingingV2Solver.sanitizeLoopbackUrl(loopbackSvsUrl),
      voiceProfileId = SingingVoiceProfileGuard.normalizeAuthorizedProfile(voiceProfileId),
      updatedAtUtcMs = updatedAtUtcMs.coerceAtLeast(0L)
    )
  }
}

data class SingingScoreNoteInput(
  val startSeconds: Float,
  val durationSeconds: Float,
  val midiNote: Int,
  val vowel: String,
  val syllable: String = "",
  val velocity01: Float = 0.86f
)

data class SingingCompiledSlice(
  val startSeconds: Float,
  val endSeconds: Float,
  val midiNote: Int,
  val prevMidiNote: Int,
  val isLegatoFromPrev: Boolean,
  val phonemeClass: ArticulationPhonemeClass,
  val vowelToken: String,
  val consonantToken: String,
  val nextVowelToken: String,
  val weight01: Float,
  val isBreathInhale: Boolean,
  val isConsonantOnset: Boolean,
  val noteStartSeconds: Float,
  val noteDurationSeconds: Float
)

data class SingingVoicePartSpec(
  val role: SingingVoicePartRole,
  val voiceProfileId: String,
  val formantScale: Float,
  val gain: Float,
  val pan: Float,
  val vibratoRateHz: Float,
  val vibratoPhaseRad: Float
)

data class SingingV2SynthesisOutput(
  val success: Boolean,
  val samples: FloatArray = FloatArray(0),
  val sampleRate: Int = SingingV2Synthesizer.DEFAULT_SAMPLE_RATE,
  val channels: Int = 1,
  val totalDurationSeconds: Float = 0f,
  val sequentialVoicesRendered: Int = 0,
  val leftRms: Float = 0f,
  val rightRms: Float = 0f,
  val peakAmplitude: Float = 0f,
  val compiledSlices: List<SingingCompiledSlice> = emptyList(),
  val detail: String = ""
)

data class VocalDuetCoachFeedback(
  val isActive: Boolean = false,
  val hasVoicedSignal: Boolean = false,
  val suppressedByAsmr: Boolean = false,
  val detectedHz: Float = 0f,
  val targetMelodyHz: Float = 0f,
  val targetMelodyMidi: Int = 72,
  val centsError: Float = 0f,
  val octaveFoldedCentsError: Float = 0f,
  val accuracy01: Float = 0f,
  val harmonyTargetMidi: Int = 76,
  val harmonyTargetNoteName: String = "E5",
  val detectedNoteName: String = "",
  val coachingCue: String = ""
)

data class PitchContourSample(
  val f0Hz: Float,
  val vibratoSignalSigned: Float,
  val vibratoEnvelope01: Float
)

data class VoiceCloningCheckResult(
  val allowed: Boolean,
  val rejectionReason: String = ""
)

/**
 * Fail-closed guardrail rejecting unauthorized voice cloning / reference audio payloads.
 */
object SingingVoiceProfileGuard {
  const val PROFILE_MIYUKI_SOPRANO = "miyuki_soprano"
  const val PROFILE_MIYUKI_BALLAD = "miyuki_ballad"
  const val PROFILE_SQUAD_MEZZO = "squad_mezzo"
  const val PROFILE_SQUAD_ALTO = "squad_alto"
  const val PROFILE_SQUAD_HIGH = "squad_high"

  private val AUTHORIZED_PROFILES = setOf(
    PROFILE_MIYUKI_SOPRANO,
    PROFILE_MIYUKI_BALLAD,
    PROFILE_SQUAD_MEZZO,
    PROFILE_SQUAD_ALTO,
    PROFILE_SQUAD_HIGH
  )

  private val FORBIDDEN_KEY_FRAGMENTS = listOf(
    "reference", "clone", "speaker_wav", "prompt_audio",
    "ref_audio", "voice_sample", "target_audio", "audio_b64",
    "speaker_embedding", "timbre_transfer"
  )

  private val FORBIDDEN_AUDIO_EXTS = listOf(
    ".wav", ".mp3", ".flac", ".ogg", ".m4a", ".opus", ".aac", ".wma", "data:audio/"
  )

  fun isAuthorizedProfile(profileId: String?): Boolean {
    if (profileId.isNullOrBlank()) return false
    return AUTHORIZED_PROFILES.contains(profileId.trim().lowercase(Locale.US))
  }

  fun normalizeAuthorizedProfile(raw: String?): String {
    if (raw.isNullOrBlank()) return PROFILE_MIYUKI_SOPRANO
    val clean = raw.trim().lowercase(Locale.US)
    return if (AUTHORIZED_PROFILES.contains(clean)) clean else PROFILE_MIYUKI_SOPRANO
  }

  fun validateLoopbackEndpointUrl(url: String?): VoiceCloningCheckResult {
    if (url.isNullOrBlank()) return VoiceCloningCheckResult(true, "")
    val sanitized = SingingV2Solver.sanitizeLoopbackUrl(url)
    if (sanitized.isEmpty()) {
      return VoiceCloningCheckResult(
        false,
        "Loopback URL rejected: only plain http://127.0.0.1, localhost, or [::1] without query/fragment/credentials is allowed."
      )
    }
    val lower = sanitized.lowercase(Locale.US)
    if (FORBIDDEN_KEY_FRAGMENTS.any { lower.contains(it) }) {
      return VoiceCloningCheckResult(false, "Voice-cloning token rejected in loopback endpoint path.")
    }
    if (FORBIDDEN_AUDIO_EXTS.any { lower.contains(it) }) {
      return VoiceCloningCheckResult(false, "Audio file extension rejected in loopback endpoint path.")
    }
    return VoiceCloningCheckResult(true, "")
  }

  fun validateSynthesisRequest(
    voiceProfileId: String?,
    referenceAudioPath: String? = null,
    extraFields: Map<String, String> = emptyMap()
  ): VoiceCloningCheckResult {
    if (!isAuthorizedProfile(voiceProfileId)) {
      return VoiceCloningCheckResult(false, "Unauthorized vocal profile rejected; only built-in character profiles are permitted.")
    }
    if (!referenceAudioPath.isNullOrBlank()) {
      return VoiceCloningCheckResult(false, "Reference-audio voice cloning is disabled by safety policy.")
    }
    for ((kRaw, vRaw) in extraFields) {
      val k = kRaw.trim().lowercase(Locale.US)
      val v = vRaw.trim().lowercase(Locale.US)
      if (FORBIDDEN_KEY_FRAGMENTS.any { k.contains(it) }) {
        return VoiceCloningCheckResult(false, "Disallowed voice-cloning parameter '$kRaw' rejected.")
      }
      if (v.contains("..")) {
        return VoiceCloningCheckResult(false, "Path traversal token rejected in SVS request.")
      }
      if (FORBIDDEN_AUDIO_EXTS.any { v.contains(it) }) {
        return VoiceCloningCheckResult(false, "External audio file/blob reference rejected; unauthorized voice cloning blocked.")
      }
    }
    return VoiceCloningCheckResult(true, "")
  }
}

object SingingScoreCompiler {
  const val BREATH_GAP_THRESHOLD_SEC = 0.22f
  const val MIN_BREATH_DURATION_SEC = 0.12f
  const val MAX_BREATH_DURATION_SEC = 0.18f
  const val LEGATO_GAP_THRESHOLD_SEC = 0.14f

  fun compileScore(
    notes: List<SingingScoreNoteInput>,
    tempoScale: Float = 1.0f
  ): List<SingingCompiledSlice> {
    if (notes.isEmpty()) return emptyList()
    val safeTempo = if (tempoScale.isFinite()) tempoScale.coerceIn(0.50f, 1.50f) else 1.0f
    val invTempo = 1.0f / safeTempo
    val out = ArrayList<SingingCompiledSlice>(notes.size * 2)

    var prevEnd = -1.0f
    var prevMidi = notes[0].midiNote.coerceIn(48, 88)

    for (i in notes.indices) {
      val n = notes[i]
      val safeStart = if (n.startSeconds.isFinite()) n.startSeconds.coerceAtLeast(0f) else 0f
      val safeDur = if (n.durationSeconds.isFinite()) n.durationSeconds.coerceAtLeast(0.05f) else 0.25f
      val start = safeStart * invTempo
      val dur = (safeDur * invTempo).coerceAtLeast(0.06f)
      val end = start + dur
      val midi = n.midiNote.coerceIn(48, 88)
      val vowel = SingingV2Solver.normalizeVowel(n.vowel)
      val vel = if (n.velocity01.isFinite()) n.velocity01.coerceIn(0.1f, 1f) else 0.86f
      val nextVowel = if (i + 1 < notes.size) SingingV2Solver.normalizeVowel(notes[i + 1].vowel) else ""

      if (prevEnd >= 0f) {
        val gap = start - prevEnd
        if (gap >= BREATH_GAP_THRESHOLD_SEC) {
          val breathDur = (gap * 0.45f).coerceIn(MIN_BREATH_DURATION_SEC, MAX_BREATH_DURATION_SEC)
          val breathStart = maxOf(prevEnd + 0.02f, start - breathDur - 0.015f)
          val breathEnd = minOf(start - 0.01f, breathStart + breathDur)
          if (breathEnd - breathStart >= 0.08f) {
            out.add(
              SingingCompiledSlice(
                startSeconds = breathStart,
                endSeconds = breathEnd,
                midiNote = midi,
                prevMidiNote = prevMidi,
                isLegatoFromPrev = false,
                phonemeClass = ArticulationPhonemeClass.BreathInhale,
                vowelToken = "",
                consonantToken = "breath",
                nextVowelToken = vowel,
                weight01 = 0.46f,
                isBreathInhale = true,
                isConsonantOnset = false,
                noteStartSeconds = start,
                noteDurationSeconds = dur
              )
            )
          }
        }
      }

      val isLegato = prevEnd >= 0f && (start - prevEnd) <= (LEGATO_GAP_THRESHOLD_SEC * invTempo) && (start - prevEnd) >= -0.02f

      var onsetConsonant = ArticulationPhonemeClass.Silence
      if (n.syllable.isNotBlank()) {
        val cues = SpeechPhonemeCoarticulator.extractTextCoarticulationSequence(n.syllable)
        if (cues.isNotEmpty()) {
          val c0 = cues[0].phonemeClass
          if (!SpeechPhonemeCoarticulator.isVowelClass(c0) &&
            c0 != ArticulationPhonemeClass.Silence &&
            c0 != ArticulationPhonemeClass.BreathInhale
          ) {
            onsetConsonant = c0
          }
        }
      }

      var vowelStart = start
      if (onsetConsonant != ArticulationPhonemeClass.Silence && dur >= 0.14f) {
        val consDur = minOf((dur * 0.16f).coerceIn(0.038f, 0.065f), dur * 0.28f)
        val consEnd = start + consDur
        out.add(
          SingingCompiledSlice(
            startSeconds = start,
            endSeconds = consEnd,
            midiNote = midi,
            prevMidiNote = prevMidi,
            isLegatoFromPrev = isLegato,
            phonemeClass = onsetConsonant,
            vowelToken = "",
            consonantToken = mapConsonantClassToToken(onsetConsonant),
            nextVowelToken = vowel,
            weight01 = (vel * 0.90f).coerceIn(0.40f, 0.95f),
            isBreathInhale = false,
            isConsonantOnset = true,
            noteStartSeconds = start,
            noteDurationSeconds = dur
          )
        )
        vowelStart = consEnd
      }

      val vowelCls = SpeechPhonemeCoarticulator.mapVisemeToken(vowel).let {
        if (it == ArticulationPhonemeClass.Silence) ArticulationPhonemeClass.VowelAa else it
      }
      out.add(
        SingingCompiledSlice(
          startSeconds = vowelStart,
          endSeconds = end,
          midiNote = midi,
          prevMidiNote = prevMidi,
          isLegatoFromPrev = isLegato,
          phonemeClass = vowelCls,
          vowelToken = vowel,
          consonantToken = "",
          nextVowelToken = nextVowel,
          weight01 = vel,
          isBreathInhale = false,
          isConsonantOnset = false,
          noteStartSeconds = start,
          noteDurationSeconds = dur
        )
      )

      prevEnd = end
      prevMidi = midi
    }

    return out
  }

  fun mapConsonantClassToToken(cls: ArticulationPhonemeClass): String = when (cls) {
    ArticulationPhonemeClass.Bilabial -> "p"
    ArticulationPhonemeClass.Labiodental -> "f"
    ArticulationPhonemeClass.Sibilant -> "s"
    ArticulationPhonemeClass.DentalAlveolar -> "t"
    ArticulationPhonemeClass.Velar -> "k"
    ArticulationPhonemeClass.NasalMora -> "nn"
    else -> ""
  }
}

object SingingV2Solver {
  const val INTERVAL_THIRD = "third"
  const val INTERVAL_FIFTH = "fifth"
  const val INTERVAL_OCTAVE = "octave"

  const val TIMBRE_NATURAL = "natural"
  const val TIMBRE_IDOL_BRIGHT = "idol_bright"
  const val TIMBRE_WARM_BALLAD = "warm_ballad"

  const val PORTAMENTO_DURATION_SEC = 0.038f
  const val ONSET_SCOOP_CENTS = -30f
  const val ONSET_SCOOP_TAU_SEC = 0.022f
  const val VIBRATO_DELAY_SEC = 0.11f
  const val VIBRATO_RAMP_SEC = 0.22f
  const val MAX_SYNTHESIS_DURATION_SEC = 600f

  private val DIATONIC_UPPER_THIRD = intArrayOf(4, 3, 3, 4, 3, 4, 3, 4, 4, 3, 4, 3)
  private val DIATONIC_LOWER_THIRD = intArrayOf(-3, -3, -3, -4, -4, -3, -3, -3, -4, -4, -3, -4)
  private val NOTE_NAMES = arrayOf("C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B")

  fun parseHarmonyMode(voices: Int): SingingHarmonyMode = when {
    voices >= 3 -> SingingHarmonyMode.Trio3
    voices == 2 -> SingingHarmonyMode.Duo2
    else -> SingingHarmonyMode.Solo1
  }

  fun parseInterval(raw: String?): SingingHarmonyInterval = when (raw?.trim()?.lowercase(Locale.US).orEmpty()) {
    "fifth", "5th", "5" -> SingingHarmonyInterval.Fifth
    "octave", "oct", "8th", "8" -> SingingHarmonyInterval.Octave
    else -> SingingHarmonyInterval.Third
  }

  fun toIntervalString(interval: SingingHarmonyInterval): String = when (interval) {
    SingingHarmonyInterval.Fifth -> INTERVAL_FIFTH
    SingingHarmonyInterval.Octave -> INTERVAL_OCTAVE
    SingingHarmonyInterval.Third -> INTERVAL_THIRD
  }

  fun parseTimbre(raw: String?): SingingTimbrePreset = when (raw?.trim()?.lowercase(Locale.US).orEmpty()) {
    "idol_bright", "idol", "bright" -> SingingTimbrePreset.IdolBright
    "warm_ballad", "ballad", "warm" -> SingingTimbrePreset.WarmBallad
    else -> SingingTimbrePreset.Natural
  }

  fun toTimbreString(timbre: SingingTimbrePreset): String = when (timbre) {
    SingingTimbrePreset.IdolBright -> TIMBRE_IDOL_BRIGHT
    SingingTimbrePreset.WarmBallad -> TIMBRE_WARM_BALLAD
    SingingTimbrePreset.Natural -> TIMBRE_NATURAL
  }

  fun normalizeVowel(raw: String?): String = when (raw?.trim()?.lowercase(Locale.US).orEmpty()) {
    "ih", "i" -> "ih"
    "ou", "u" -> "ou"
    "ee", "e" -> "ee"
    "oh", "o" -> "oh"
    else -> "aa"
  }

  fun midiToHz(midi: Float): Float = (440.0 * 2.0.pow((midi - 69.0) / 12.0)).toFloat()

  fun hzToMidiFloat(hz: Float): Float {
    if (!hz.isFinite() || hz <= 1f) return 0f
    return (69.0 + 12.0 * (ln((hz / 440.0)) / ln(2.0))).toFloat()
  }

  fun formatMidiNoteName(midiNote: Int): String {
    val clamped = midiNote.coerceIn(24, 108)
    val pc = ((clamped % 12) + 12) % 12
    val octave = (clamped / 12) - 1
    return "${NOTE_NAMES[pc]}$octave"
  }

  fun computeHarmonyMidiNote(
    leadMidi: Int,
    interval: SingingHarmonyInterval,
    role: SingingVoicePartRole
  ): Int {
    val clampedLead = leadMidi.coerceIn(48, 88)
    if (role == SingingVoicePartRole.LeadSoprano) return clampedLead
    val pc = ((clampedLead % 12) + 12) % 12
    val shift = if (role == SingingVoicePartRole.HarmonyMezzo) {
      when (interval) {
        SingingHarmonyInterval.Fifth -> -7
        SingingHarmonyInterval.Octave -> -12
        SingingHarmonyInterval.Third -> DIATONIC_LOWER_THIRD[pc]
      }
    } else {
      when (interval) {
        SingingHarmonyInterval.Fifth -> 7
        SingingHarmonyInterval.Octave -> 12
        SingingHarmonyInterval.Third -> DIATONIC_UPPER_THIRD[pc]
      }
    }
    return (clampedLead + shift).coerceIn(48, 88)
  }

  fun resolveLeadVibratoRateHz(timbre: SingingTimbrePreset): Float = when (timbre) {
    SingingTimbrePreset.IdolBright -> 5.8f
    SingingTimbrePreset.WarmBallad -> 5.1f
    SingingTimbrePreset.Natural -> 5.4f
  }

  fun buildVoicePartLayout(
    mode: SingingHarmonyMode,
    timbre: SingingTimbrePreset,
    leadProfileId: String = SingingVoiceProfileGuard.PROFILE_MIYUKI_SOPRANO
  ): List<SingingVoicePartSpec> {
    val safeLead = SingingVoiceProfileGuard.normalizeAuthorizedProfile(leadProfileId)
    val baseFormant = when (timbre) {
      SingingTimbrePreset.IdolBright -> 1.04f
      SingingTimbrePreset.WarmBallad -> 0.96f
      SingingTimbrePreset.Natural -> 1.00f
    }
    val baseVibRate = resolveLeadVibratoRateHz(timbre)
    return when (mode) {
      SingingHarmonyMode.Solo1 -> listOf(
        SingingVoicePartSpec(SingingVoicePartRole.LeadSoprano, safeLead, baseFormant, 1.00f, 0.0f, baseVibRate, 0.0f)
      )
      SingingHarmonyMode.Duo2 -> listOf(
        SingingVoicePartSpec(SingingVoicePartRole.LeadSoprano, safeLead, baseFormant, 0.96f, -0.25f, baseVibRate, 0.0f),
        SingingVoicePartSpec(
          SingingVoicePartRole.HarmonyMezzo,
          SingingVoiceProfileGuard.PROFILE_SQUAD_MEZZO,
          (baseFormant * 0.91f).coerceIn(0.88f, 1.08f),
          0.62f,
          0.25f,
          baseVibRate + 0.35f,
          2.0943951f
        )
      )
      SingingHarmonyMode.Trio3 -> listOf(
        SingingVoicePartSpec(SingingVoicePartRole.LeadSoprano, safeLead, baseFormant, 0.94f, 0.0f, baseVibRate, 0.0f),
        SingingVoicePartSpec(
          SingingVoicePartRole.HarmonyMezzo,
          SingingVoiceProfileGuard.PROFILE_SQUAD_MEZZO,
          (baseFormant * 0.91f).coerceIn(0.88f, 1.08f),
          0.58f,
          -0.45f,
          baseVibRate + 0.30f,
          2.0943951f
        ),
        SingingVoicePartSpec(
          SingingVoicePartRole.HarmonyHigh,
          SingingVoiceProfileGuard.PROFILE_SQUAD_HIGH,
          (baseFormant * 1.06f).coerceIn(0.88f, 1.08f),
          0.46f,
          0.45f,
          baseVibRate - 0.25f,
          4.1887902f
        )
      )
    }
  }

  fun evaluateInstantaneousPitchHz(
    targetMidi: Int,
    prevMidi: Int,
    isLegatoFromPrev: Boolean,
    localTimeSec: Float,
    vibratoDepthCents: Float,
    vibratoRateHz: Float,
    vibratoPhaseRad: Float
  ): PitchContourSample {
    val t = if (localTimeSec.isFinite()) localTimeSec.coerceAtLeast(0f) else 0f
    val safePhase = if (vibratoPhaseRad.isFinite()) vibratoPhaseRad else 0f
    val targetF0 = midiToHz(targetMidi.coerceIn(48, 88).toFloat())
    val baseF0 = if (isLegatoFromPrev && prevMidi != targetMidi) {
      val startF0 = midiToHz(prevMidi.coerceIn(48, 88).toFloat())
      val u = (t / PORTAMENTO_DURATION_SEC).coerceIn(0f, 1f)
      val smooth = u * u * (3f - 2f * u)
      startF0 + (targetF0 - startF0) * smooth
    } else {
      val scoopCents = ONSET_SCOOP_CENTS * exp((-t / ONSET_SCOOP_TAU_SEC).toDouble()).toFloat()
      targetF0 * 2.0.pow((scoopCents / 1200.0)).toFloat()
    }

    val safeDepth = if (vibratoDepthCents.isFinite()) vibratoDepthCents.coerceIn(0f, 45f) else 24f
    val safeRate = if (vibratoRateHz.isFinite()) vibratoRateHz.coerceIn(3.5f, 7.5f) else 5.4f
    val vibEnv = ((t - VIBRATO_DELAY_SEC) / VIBRATO_RAMP_SEC).coerceIn(0f, 1f)
    val vibSig = sin((2.0 * PI * safeRate * t + safePhase)).toFloat()
    val vibCents = safeDepth * vibEnv * vibSig
    val f0 = baseF0 * 2.0.pow((vibCents / 1200.0)).toFloat()
    return PitchContourSample(f0, vibSig, vibEnv)
  }

  fun sanitizeLoopbackUrl(rawUrl: String?): String {
    if (rawUrl.isNullOrBlank()) return ""
    val trimmed = rawUrl.trim()
    if (trimmed.length > 256) return ""
    for (ch in trimmed) {
      if (ch.isWhitespace() || ch.isISOControl() || ch == '\\' || ch == '?' || ch == '#' || ch == '@') {
        return ""
      }
    }
    if (trimmed.contains("..")) return ""
    if (!trimmed.startsWith("http://", ignoreCase = true)) return ""

    val afterScheme = trimmed.substring("http://".length)
    val slashIdx = afterScheme.indexOf('/')
    val authority = if (slashIdx >= 0) afterScheme.substring(0, slashIdx) else afterScheme
    if (authority.isEmpty()) return ""

    val rawHost: String
    val rawPort: String
    if (authority.startsWith("[")) {
      val closeIdx = authority.indexOf(']')
      if (closeIdx < 0) return ""
      rawHost = authority.substring(0, closeIdx + 1)
      rawPort = if (closeIdx + 1 < authority.length) {
        if (authority[closeIdx + 1] != ':') return ""
        authority.substring(closeIdx + 2)
      } else ""
    } else {
      val colonIdx = authority.indexOf(':')
      if (colonIdx >= 0) {
        if (authority.indexOf(':', colonIdx + 1) >= 0) return ""
        rawHost = authority.substring(0, colonIdx)
        rawPort = authority.substring(colonIdx + 1)
      } else {
        rawHost = authority
        rawPort = ""
      }
    }

    val isLiteralLoopback = rawHost.equals("127.0.0.1", ignoreCase = true) ||
      rawHost.equals("localhost", ignoreCase = true) ||
      rawHost.equals("[::1]", ignoreCase = true)
    if (!isLiteralLoopback) return ""

    if (rawPort.isNotEmpty()) {
      val port = rawPort.toIntOrNull() ?: return ""
      if (port !in 1..65535) return ""
    }

    val uri = runCatching { URI(trimmed) }.getOrNull() ?: return ""
    if (!uri.scheme.equals("http", ignoreCase = true)) return ""
    if (!uri.userInfo.isNullOrEmpty() || !uri.rawQuery.isNullOrEmpty() || !uri.rawFragment.isNullOrEmpty()) return ""
    val effectivePort = if (uri.port == -1) 80 else uri.port
    if (effectivePort !in 1..65535) return ""
    return trimmed
  }
}

object SingingV2Synthesizer {
  const val DEFAULT_SAMPLE_RATE = 22050

  private data class VowelFormants4(
    val f1: Float, val b1: Float,
    val f2: Float, val b2: Float,
    val f3: Float, val b3: Float,
    val f4: Float, val b4: Float
  )

  private val FORMANT_TABLE_4 = mapOf(
    "aa" to VowelFormants4(730f, 90f, 1180f, 130f, 2550f, 220f, 3350f, 260f),
    "ih" to VowelFormants4(370f, 75f, 2150f, 160f, 2850f, 240f, 3500f, 270f),
    "ou" to VowelFormants4(320f, 80f, 890f, 120f, 2320f, 210f, 3200f, 260f),
    "ee" to VowelFormants4(520f, 85f, 1920f, 145f, 2650f, 230f, 3420f, 260f),
    "oh" to VowelFormants4(550f, 90f, 920f, 125f, 2450f, 220f, 3280f, 260f)
  )

  fun synthesizeSequentialHarmony(
    notes: List<SingingScoreNoteInput>,
    preferences: SingingV2Preferences = SingingV2Preferences(),
    sampleRate: Int = DEFAULT_SAMPLE_RATE,
    tempoScale: Float = 1.0f
  ): SingingV2SynthesisOutput {
    if (notes.isEmpty()) {
      return SingingV2SynthesisOutput(success = false, detail = "No singing notes provided.")
    }
    val safePrefs = preferences.sanitized()
    val guard = SingingVoiceProfileGuard.validateSynthesisRequest(safePrefs.voiceProfileId)
    if (!guard.allowed) {
      return SingingV2SynthesisOutput(success = false, detail = guard.rejectionReason)
    }

    val sr = sampleRate.coerceIn(16000, 48000)
    val compiled = SingingScoreCompiler.compileScore(notes, tempoScale)
    if (compiled.isEmpty()) {
      return SingingV2SynthesisOutput(success = false, detail = "Score compiled to zero slices.")
    }

    val maxEnd = compiled.maxOf { it.endSeconds }
    val totalDuration = (maxEnd + 0.16f).coerceIn(0.5f, SingingV2Solver.MAX_SYNTHESIS_DURATION_SEC)
    val totalFrames = ceil(totalDuration * sr).toInt()

    val mode = SingingV2Solver.parseHarmonyMode(safePrefs.harmonyVoices)
    val interval = SingingV2Solver.parseInterval(safePrefs.harmonyInterval)
    val timbre = SingingV2Solver.parseTimbre(safePrefs.timbrePreset)
    val parts = SingingV2Solver.buildVoicePartLayout(mode, timbre, safePrefs.voiceProfileId)
    val channels = if (mode == SingingHarmonyMode.Solo1) 1 else 2

    val mixBuffer = FloatArray(totalFrames * channels)
    val scratchVoice = FloatArray(totalFrames)

    for (p in parts.indices) {
      scratchVoice.fill(0f)
      renderSingleVoiceIntoMonoBuffer(
        slices = compiled,
        part = parts[p],
        interval = interval,
        timbre = timbre,
        vibratoDepthCents = safePrefs.vibratoDepthCents,
        breathiness01 = safePrefs.breathiness01,
        sr = sr,
        dstMono = scratchVoice,
        seedOffset = (p.toLong() * 0x9E3779B9L).toInt()
      )

      if (channels == 1) {
        val g = parts[p].gain
        for (f in 0 until totalFrames) {
          mixBuffer[f] += scratchVoice[f] * g
        }
      } else {
        val panAngle = (parts[p].pan.coerceIn(-1f, 1f) + 1f) * 0.25f * PI.toFloat()
        val gL = cos(panAngle.toDouble()).toFloat() * parts[p].gain
        val gR = sin(panAngle.toDouble()).toFloat() * parts[p].gain
        for (f in 0 until totalFrames) {
          val s = scratchVoice[f]
          val idx = f * 2
          mixBuffer[idx] += s * gL
          mixBuffer[idx + 1] += s * gR
        }
      }
    }

    var lpL = 0f
    var lpR = 0f
    val lpAlpha = when (timbre) {
      SingingTimbrePreset.IdolBright -> 0.62f
      SingingTimbrePreset.WarmBallad -> 0.42f
      SingingTimbrePreset.Natural -> 0.50f
    }
    val mixHeadroomScale = when (parts.size) {
      1 -> 1.15f
      2 -> 0.96f
      else -> 0.86f
    }
    var sumSqL = 0.0
    var sumSqR = 0.0
    var peak = 0f

    if (channels == 1) {
      for (f in 0 until totalFrames) {
        val v = if (mixBuffer[f].isFinite()) mixBuffer[f] else 0f
        lpL += lpAlpha * (v - lpL)
        val y = (0.86 * tanh((lpL * mixHeadroomScale).toDouble())).toFloat()
        mixBuffer[f] = y
        sumSqL += y * y
        val a = abs(y)
        if (a > peak) peak = a
      }
      sumSqR = sumSqL
    } else {
      for (f in 0 until totalFrames) {
        val idx = f * 2
        val vl = if (mixBuffer[idx].isFinite()) mixBuffer[idx] else 0f
        val vr = if (mixBuffer[idx + 1].isFinite()) mixBuffer[idx + 1] else 0f
        lpL += lpAlpha * (vl - lpL)
        lpR += lpAlpha * (vr - lpR)
        val yl = (0.86 * tanh((lpL * mixHeadroomScale).toDouble())).toFloat()
        val yr = (0.86 * tanh((lpR * mixHeadroomScale).toDouble())).toFloat()
        mixBuffer[idx] = yl
        mixBuffer[idx + 1] = yr
        sumSqL += yl * yl
        sumSqR += yr * yr
        val al = abs(yl)
        val ar = abs(yr)
        if (al > peak) peak = al
        if (ar > peak) peak = ar
      }
    }

    val leftRms = if (totalFrames > 0) sqrt(sumSqL / totalFrames).toFloat() else 0f
    val rightRms = if (totalFrames > 0) sqrt(sumSqR / totalFrames).toFloat() else 0f

    return SingingV2SynthesisOutput(
      success = true,
      samples = mixBuffer,
      sampleRate = sr,
      channels = channels,
      totalDurationSeconds = totalDuration,
      sequentialVoicesRendered = parts.size,
      leftRms = leftRms,
      rightRms = rightRms,
      peakAmplitude = peak,
      compiledSlices = compiled,
      detail = if (parts.size == 1) {
        "Offline SVS 2.0 (${SingingV2Solver.toTimbreString(timbre)}, Solo)"
      } else {
        "Offline SVS 2.0 Sequential ${parts.size}-Voice Squad Harmony (${SingingV2Solver.toIntervalString(interval)})"
      }
    )
  }

  fun toPcm16(samples: FloatArray): ShortArray {
    val out = ShortArray(samples.size)
    for (i in samples.indices) {
      val s = if (samples[i].isFinite()) samples[i].coerceIn(-0.98f, 0.98f) else 0f
      out[i] = (s * 32767f).toInt().coerceIn(-32768, 32767).toShort()
    }
    return out
  }

  private fun renderSingleVoiceIntoMonoBuffer(
    slices: List<SingingCompiledSlice>,
    part: SingingVoicePartSpec,
    interval: SingingHarmonyInterval,
    timbre: SingingTimbrePreset,
    vibratoDepthCents: Float,
    breathiness01: Float,
    sr: Int,
    dstMono: FloatArray,
    seedOffset: Int
  ) {
    val totalFrames = dstMono.size
    val invSr = 1f / sr
    val nyquist = sr * 0.45f
    var rng = 0x5A17C3E9 xor seedOffset
    val harmGains = FloatArray(16)

    val f4Boost = when (timbre) {
      SingingTimbrePreset.IdolBright -> 0.34f
      SingingTimbrePreset.WarmBallad -> 0.14f
      SingingTimbrePreset.Natural -> 0.22f
    }
    val glottalExp = when (timbre) {
      SingingTimbrePreset.IdolBright -> 0.90f
      SingingTimbrePreset.WarmBallad -> 1.12f
      SingingTimbrePreset.Natural -> 1.00f
    }
    val breathScale = (0.008f + 0.026f * breathiness01) * (if (timbre == SingingTimbrePreset.WarmBallad) 1.18f else 1.0f)

    for (sl in slices) {
      val startSample = (sl.startSeconds * sr).toInt().coerceIn(0, totalFrames - 1)
      val endSample = (sl.endSeconds * sr).toInt().coerceIn(startSample, totalFrames)
      val len = endSample - startSample
      if (len <= 0) continue

      val sliceDur = (sl.endSeconds - sl.startSeconds).coerceAtLeast(0.01f)

      if (sl.isBreathInhale) {
        val voiceBreathGain = (if (part.role == SingingVoicePartRole.LeadSoprano) 1.0f else 0.25f) *
          (0.022f + 0.036f * breathiness01)
        var prevNoise = 0f
        var lpBreath = 0f
        for (s in startSample until endSample) {
          val u = (s - startSample).toFloat() / maxOf(1, len - 1).toFloat()
          val env = sin(PI * u).toFloat()
          rng = rng * 1664525 + 1013904223
          val white = ((rng ushr 9) / 4194304f) - 1f
          val hp = white - prevNoise * 0.78f
          prevNoise = white
          lpBreath += 0.35f * (hp - lpBreath)
          dstMono[s] += lpBreath * env * voiceBreathGain
        }
        continue
      }

      if (sl.isConsonantOnset) {
        val consGain = if (part.role == SingingVoicePartRole.LeadSoprano) 1.0f else 0.35f
        var prevN = 0f
        var prevN2 = 0f
        var nasalPhase = 0.0
        val nasalF0 = SingingV2Solver.midiToHz(SingingV2Solver.computeHarmonyMidiNote(sl.midiNote, interval, part.role).toFloat())
        for (s in startSample until endSample) {
          val u = (s - startSample).toFloat() / maxOf(1, len - 1).toFloat()
          rng = rng * 1664525 + 1013904223
          val white = ((rng ushr 9) / 4194304f) - 1f
          val sample = when (sl.phonemeClass) {
            ArticulationPhonemeClass.Sibilant -> {
              val hp2 = white - 1.35f * prevN + 0.55f * prevN2
              hp2 * 0.095f * sin(PI * u).toFloat()
            }
            ArticulationPhonemeClass.Labiodental -> (white - 0.85f * prevN) * 0.060f * sin(PI * u).toFloat()
            ArticulationPhonemeClass.Bilabial -> {
              val burstEnv = if (u > 0.55f) sin(PI * ((u - 0.55f) / 0.45f)).toFloat() else 0f
              (white * 0.5f + prevN * 0.5f) * 0.085f * burstEnv
            }
            ArticulationPhonemeClass.DentalAlveolar,
            ArticulationPhonemeClass.Velar -> {
              val tapEnv = exp((-abs(u - 0.65f) * 8f).toDouble()).toFloat()
              (white - 0.4f * prevN) * 0.075f * tapEnv
            }
            ArticulationPhonemeClass.NasalMora -> {
              nasalPhase += 2.0 * PI * nasalF0 * invSr
              sin(nasalPhase).toFloat() * 0.14f * sin(PI * u).toFloat()
            }
            else -> 0f
          }
          prevN2 = prevN
          prevN = white
          dstMono[s] += sample * consGain * sl.weight01
        }
        continue
      }

      val targetMidi = SingingV2Solver.computeHarmonyMidiNote(sl.midiNote, interval, part.role)
      val prevMidi = SingingV2Solver.computeHarmonyMidiNote(sl.prevMidiNote, interval, part.role)
      val targetF0 = SingingV2Solver.midiToHz(targetMidi.toFloat())
      val vowelKey = SingingV2Solver.normalizeVowel(sl.vowelToken)
      val baseFmt = FORMANT_TABLE_4[vowelKey] ?: FORMANT_TABLE_4.getValue("aa")
      val fs = part.formantScale

      var harmCount = 0
      var gainSum = 0f
      for (k in 1..16) {
        val freq = targetF0 * k
        if (freq >= nyquist) break
        val g1 = gaussianFormant(freq, baseFmt.f1 * fs, baseFmt.b1 * fs) * 1.05f
        val g2 = gaussianFormant(freq, baseFmt.f2 * fs, baseFmt.b2 * fs) * 0.70f
        val g3 = gaussianFormant(freq, baseFmt.f3 * fs, baseFmt.b3 * fs) * 0.34f
        val g4 = gaussianFormant(freq, baseFmt.f4 * fs, baseFmt.b4 * fs) * f4Boost
        val tilt = 1f / k.toDouble().pow(glottalExp.toDouble()).toFloat()
        val g = (g1 + g2 + g3 + g4 + 0.012f) * tilt
        harmGains[harmCount++] = g
        gainSum += g
      }
      if (harmCount == 0 || gainSum <= 1e-6f) continue
      val norm = (0.58f * sl.weight01) / gainSum

      var phase = 0.0
      val attackSec = minOf(0.052f, sliceDur * 0.26f)
      val releaseSec = minOf(0.090f, sliceDur * 0.32f)
      var breathPrev = 0f

      for (s in startSample until endSample) {
        val localT = (s - startSample) * invSr
        val remT = sliceDur - localT
        val env = when {
          localT < attackSec -> {
            val u = (localT / maxOf(0.001f, attackSec)).coerceIn(0f, 1f)
            0.5f * (1f - cos(PI * u).toFloat())
          }
          remT < releaseSec -> {
            val u = (remT / maxOf(0.001f, releaseSec)).coerceIn(0f, 1f)
            0.5f * (1f - cos(PI * u).toFloat())
          }
          else -> 1f
        }

        val pitch = SingingV2Solver.evaluateInstantaneousPitchHz(
          targetMidi = targetMidi,
          prevMidi = prevMidi,
          isLegatoFromPrev = sl.isLegatoFromPrev,
          localTimeSec = localT,
          vibratoDepthCents = vibratoDepthCents,
          vibratoRateHz = part.vibratoRateHz,
          vibratoPhaseRad = part.vibratoPhaseRad
        )
        phase += 2.0 * PI * pitch.f0Hz * invSr

        var sample = 0f
        for (h in 0 until harmCount) {
          sample += harmGains[h] * sin(phase * (h + 1)).toFloat()
        }

        rng = rng * 1664525 + 1013904223
        val white = ((rng ushr 9) / 4194304f) - 1f
        val breathHp = white - breathPrev * 0.84f
        breathPrev = white
        val breathEnv = breathScale * (0.45f + 0.55f * exp((-localT * 9f).toDouble()).toFloat())

        dstMono[s] += (sample * norm + breathHp * breathEnv) * env
      }
    }
  }

  private fun gaussianFormant(freq: Float, center: Float, bandwidth: Float): Float {
    val d = (freq - center) / maxOf(20f, bandwidth)
    return exp((-0.5f * d * d).toDouble()).toFloat()
  }
}

object SingingArticulationCoupler {
  fun applySingingExpression(
    baseFrame: SpeechArticulationFrame,
    midiNote: Int,
    vibratoSignalSigned: Float,
    vibratoEnvelope01: Float,
    isBreathInhale: Boolean,
    breathIntensity01: Float,
    isAsmrActive: Boolean
  ): SpeechArticulationFrame {
    if (isAsmrActive) return SpeechArticulationFrame.ZERO

    if (isBreathInhale) {
      val b = if (breathIntensity01.isFinite()) breathIntensity01.coerceIn(0.30f, 0.55f) else 0.42f
      return baseFrame.copy(
        breathInhale = maxOf(baseFrame.breathInhale, b),
        jawOpen = maxOf(baseFrame.jawOpen, 0.16f + 0.10f * b).coerceIn(0f, 0.32f),
        mouthFunnel = maxOf(baseFrame.mouthFunnel, 0.22f * b),
        browInnerUp = maxOf(baseFrame.browInnerUp, 0.16f * b)
      ).clamped()
    }

    val vibEnv = if (vibratoEnvelope01.isFinite()) vibratoEnvelope01.coerceIn(0f, 1f) else 0f
    val vibSig = if (vibratoSignalSigned.isFinite()) vibratoSignalSigned.coerceIn(-1f, 1f) else 0f

    var jaw = baseFrame.jawOpen + 0.055f * vibEnv * vibSig
    var lowerDown = baseFrame.mouthLowerDown + 0.045f * vibEnv * vibSig
    var cheek = baseFrame.cheekSquint + (if (vibSig > 0f) 0.040f * vibEnv * vibSig else 0f)
    var browInner = baseFrame.browInnerUp
    var browOuter = baseFrame.browOuterUp
    var upperUp = baseFrame.mouthUpperUp

    val isClosedBilabial = baseFrame.mouthClose >= 0.45f
    if (midiNote > 72) {
      val highLift = ((midiNote - 72) / 10f).coerceIn(0f, 1f)
      browInner += 0.26f * highLift
      browOuter += 0.18f * highLift
      cheek += 0.10f * highLift
      if (!isClosedBilabial) {
        upperUp += 0.16f * highLift
        jaw += 0.08f * highLift
      }
    }

    return baseFrame.copy(
      jawOpen = jaw,
      mouthLowerDown = lowerDown,
      mouthUpperUp = upperUp,
      browInnerUp = browInner,
      browOuterUp = browOuter,
      cheekSquint = cheek
    ).clamped()
  }
}

object VocalDuetCoachEvaluator {
  const val MIN_PITCH_HZ = 80f
  const val MAX_PITCH_HZ = 880f
  const val MIN_VOICED_RMS = 0.015f
  const val MAX_VOICED_ZCR = 0.45f
  const val MIN_AUTOCORR_VOICING = 0.45

  fun evaluateDuetFrame(
    monoSamples: FloatArray,
    offset: Int,
    length: Int,
    sampleRate: Int,
    targetMelodyMidi: Int,
    desiredHarmony: SingingHarmonyInterval,
    isAsmrActive: Boolean
  ): VocalDuetCoachFeedback {
    val clampedTarget = targetMelodyMidi.coerceIn(48, 88)
    val safeHarm = if (desiredHarmony == SingingHarmonyInterval.Fifth) {
      SingingHarmonyInterval.Fifth
    } else {
      SingingHarmonyInterval.Third
    }
    val harmonyMidi = SingingV2Solver.computeHarmonyMidiNote(clampedTarget, safeHarm, SingingVoicePartRole.HarmonyHigh)
    val harmonyName = SingingV2Solver.formatMidiNoteName(harmonyMidi)
    val targetHz = SingingV2Solver.midiToHz(clampedTarget.toFloat())

    if (isAsmrActive) {
      return VocalDuetCoachFeedback(
        isActive = false,
        suppressedByAsmr = true,
        targetMelodyMidi = clampedTarget,
        targetMelodyHz = targetHz,
        harmonyTargetMidi = harmonyMidi,
        harmonyTargetNoteName = harmonyName,
        coachingCue = "Duet Coach paused during ASMR Rest"
      )
    }

    val detectedHz = estimateSingingPitchHz(monoSamples, offset, length, sampleRate)
    if (detectedHz < MIN_PITCH_HZ || detectedHz > MAX_PITCH_HZ) {
      return VocalDuetCoachFeedback(
        isActive = true,
        hasVoicedSignal = false,
        targetMelodyMidi = clampedTarget,
        targetMelodyHz = targetHz,
        harmonyTargetMidi = harmonyMidi,
        harmonyTargetNoteName = harmonyName,
        coachingCue = "Sing along or harmonize on $harmonyName (${SingingV2Solver.toIntervalString(safeHarm)})"
      )
    }

    val rawCents = (1200.0 * (ln((detectedHz / targetHz).toDouble()) / ln(2.0))).toFloat()
    var folded = rawCents
    while (folded > 600f) folded -= 1200f
    while (folded < -600f) folded += 1200f

    val absErr = abs(folded)
    val accuracy = if (absErr <= 15f) 1.0f else (1.0f - (absErr - 15f) / 85f).coerceIn(0f, 1f)
    val detectedMidi = SingingV2Solver.hzToMidiFloat(detectedHz).roundToInt()
    val detectedName = SingingV2Solver.formatMidiNoteName(detectedMidi)

    val rawCue = when {
      absErr <= 20f -> "Right on pitch ($detectedName)! Try harmonizing on $harmonyName."
      folded > 20f -> "Slightly bright (+${folded.roundToInt()}c) — relax gently toward $harmonyName."
      else -> "Slightly warm (${folded.roundToInt()}c) — lift gently or aim for $harmonyName."
    }
    val vettedCue = LanternGuardrailsSolver.auditCompanionReply(rawCue, null).sanitizedReply

    return VocalDuetCoachFeedback(
      isActive = true,
      hasVoicedSignal = true,
      detectedHz = detectedHz,
      targetMelodyHz = targetHz,
      targetMelodyMidi = clampedTarget,
      centsError = rawCents,
      octaveFoldedCentsError = folded,
      accuracy01 = accuracy,
      harmonyTargetMidi = harmonyMidi,
      harmonyTargetNoteName = harmonyName,
      detectedNoteName = detectedName,
      coachingCue = vettedCue
    )
  }

  fun estimateSingingPitchHz(monoSamples: FloatArray, offset: Int, length: Int, sampleRate: Int): Float {
    if (length < 128 || offset < 0 || offset > monoSamples.size || length > monoSamples.size - offset || sampleRate < 8000) return 0f

    var sum = 0.0
    for (i in 0 until length) {
      val s = monoSamples[offset + i]
      if (s.isFinite()) sum += s
    }
    val mean = (sum / length).toFloat()

    var energy = 0.0
    var crossings = 0
    var prev = 0f
    for (i in 0 until length) {
      val raw = monoSamples[offset + i]
      val v = (if (raw.isFinite()) raw else 0f) - mean
      energy += v * v
      if (i > 0 && ((prev >= 0f && v < 0f) || (prev < 0f && v >= 0f))) crossings++
      prev = v
    }

    val rms = sqrt(energy / length).toFloat()
    val zcr = crossings.toFloat() / (length - 1).toFloat()
    if (rms < MIN_VOICED_RMS || zcr > MAX_VOICED_ZCR || energy <= 1e-9) return 0f

    val minLag = maxOf(8, floor(sampleRate / MAX_PITCH_HZ.toDouble()).toInt())
    val maxLag = minOf(length / 2, ceil(sampleRate / MIN_PITCH_HZ.toDouble()).toInt())
    if (minLag >= maxLag) return 0f

    val lagCount = maxLag - minLag + 1
    val corrs = DoubleArray(lagCount)
    var globalBestIdx = -1
    var maxCorr = 0.0

    for (idx in 0 until lagCount) {
      val lag = minLag + idx
      var dot = 0.0
      var e0 = 0.0
      var e1 = 0.0
      val n = length - lag
      for (i in 0 until n) {
        val aRaw = monoSamples[offset + i]
        val bRaw = monoSamples[offset + i + lag]
        val a = (if (aRaw.isFinite()) aRaw else 0f) - mean
        val b = (if (bRaw.isFinite()) bRaw else 0f) - mean
        dot += a * b
        e0 += a * a
        e1 += b * b
      }
      val denom = sqrt(e0 * e1)
      val corr = if (denom > 1e-9) dot / denom else 0.0
      corrs[idx] = corr
      if (corr > maxCorr) {
        maxCorr = corr
        globalBestIdx = idx
      }
    }

    if (globalBestIdx < 0 || maxCorr < MIN_AUTOCORR_VOICING) return 0f

    val threshold = maxOf(MIN_AUTOCORR_VOICING, maxCorr * 0.90)
    var chosenIdx = -1
    for (idx in 1 until lagCount - 1) {
      val c = corrs[idx]
      if (c >= threshold && c >= corrs[idx - 1] && c >= corrs[idx + 1]) {
        chosenIdx = idx
        break
      }
    }
    if (chosenIdx < 0) chosenIdx = globalBestIdx

    var refinedLag = (minLag + chosenIdx).toDouble()
    if (chosenIdx > 0 && chosenIdx < lagCount - 1) {
      val cPrev = corrs[chosenIdx - 1]
      val cMid = corrs[chosenIdx]
      val cNext = corrs[chosenIdx + 1]
      val quadDenom = cPrev - 2.0 * cMid + cNext
      if (abs(quadDenom) > 1e-12) {
        refinedLag += (0.5 * (cPrev - cNext) / quadDenom).coerceIn(-0.5, 0.5)
      }
    }

    val f0 = if (refinedLag > 1.0) (sampleRate / refinedLag).toFloat() else 0f
    return if (f0 in MIN_PITCH_HZ..MAX_PITCH_HZ) f0 else 0f
  }
}
