package com.joyfulpascal.companion.voice

import java.util.Locale
import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sqrt

/**
 * Phoneme / articulation categories driving deterministic consonant, vowel, and breath shaping.
 * 1:1 parity with Shared Core `SpeechArticulationEngine.cs`.
 */
enum class ArticulationPhonemeClass {
  Silence,
  BreathInhale,
  Bilabial,       // p, b, m
  Labiodental,    // f, v
  DentalAlveolar, // th, l, t, d, n, r
  Sibilant,       // s, z, sh, ch, j
  Velar,          // k, g, ng, h
  NasalMora,      // Japanese ん / syllabic nasal
  VowelAa,        // open a / ah
  VowelIh,        // close front i / y
  VowelOu,        // rounded u / w / oo
  VowelEe,        // mid front e / eh
  VowelOh         // rounded mid o / aw
}

/**
 * Immutable ARKit-52 speech & upper-face prosody frame (23 ARKit speech/prosody channels + 5 VRM10 vowels).
 * Mirrors Shared Core `SpeechArticulationFrame` 1:1.
 */
data class SpeechArticulationFrame(
  val jawOpen: Float = 0f,
  val mouthClose: Float = 0f,
  val mouthFunnel: Float = 0f,
  val mouthPucker: Float = 0f,
  val mouthRollLower: Float = 0f,
  val mouthRollUpper: Float = 0f,
  val mouthPress: Float = 0f,
  val mouthStretch: Float = 0f,
  val mouthSmile: Float = 0f,
  val mouthLowerDown: Float = 0f,
  val mouthUpperUp: Float = 0f,
  val mouthShrugUpper: Float = 0f,
  val tongueOut: Float = 0f,

  val browInnerUp: Float = 0f,
  val browOuterUp: Float = 0f,
  val cheekSquint: Float = 0f,
  val breathInhale: Float = 0f,
  val syllableStress: Float = 0f,
  val audioRms: Float = 0f,

  val aa: Float = 0f,
  val ih: Float = 0f,
  val ou: Float = 0f,
  val ee: Float = 0f,
  val oh: Float = 0f
) {
  companion object {
    val ZERO = SpeechArticulationFrame()

    fun clampSafe01(v: Float): Float = if (v.isFinite()) v.coerceIn(0f, 1f) else 0f

    fun createBreathInhale(intensity01: Float = 0.45f): SpeechArticulationFrame {
      return SpeechPhonemeCoarticulator.buildFrameForPhoneme(
        ArticulationPhonemeClass.BreathInhale,
        clampSafe01(intensity01)
      )
    }

    fun scaleAll(src: SpeechArticulationFrame, factor01: Float): SpeechArticulationFrame {
      val f = clampSafe01(factor01)
      if (f <= 0.0001f) return ZERO
      if (f >= 0.9999f) return src
      return SpeechArticulationFrame(
        jawOpen = src.jawOpen * f,
        mouthClose = src.mouthClose * f,
        mouthFunnel = src.mouthFunnel * f,
        mouthPucker = src.mouthPucker * f,
        mouthRollLower = src.mouthRollLower * f,
        mouthRollUpper = src.mouthRollUpper * f,
        mouthPress = src.mouthPress * f,
        mouthStretch = src.mouthStretch * f,
        mouthSmile = src.mouthSmile * f,
        mouthLowerDown = src.mouthLowerDown * f,
        mouthUpperUp = src.mouthUpperUp * f,
        mouthShrugUpper = src.mouthShrugUpper * f,
        tongueOut = src.tongueOut * f,
        browInnerUp = src.browInnerUp * f,
        browOuterUp = src.browOuterUp * f,
        cheekSquint = src.cheekSquint * f,
        breathInhale = src.breathInhale * f,
        syllableStress = src.syllableStress * f,
        audioRms = src.audioRms * f,
        aa = src.aa * f,
        ih = src.ih * f,
        ou = src.ou * f,
        ee = src.ee * f,
        oh = src.oh * f
      )
    }

    /**
     * Feature #20 (C9): Computes exaggerated ARKit-52 mouth/lip boost for slow-replay shadowing
     * (up to 1.30x at 0.65x speed). Strictly disabled (1.0x) during Option 1 ASMR.
     */
    fun computeSlowReplayBoostForSpeed(replaySpeed: Float, isAsmrActive: Boolean): Float {
      if (isAsmrActive || !replaySpeed.isFinite() || replaySpeed >= 0.95f) return 1.0f
      val clamped = replaySpeed.coerceIn(0.65f, 1.0f)
      val t = (1.0f - clamped) / 0.35f
      return 1.0f + t * 0.30f
    }

    /**
     * Feature #20 (C9): Exaggerates lower-face ARKit-52 speech & vowel shapes during slow-replay
     * shadowing while clamping strictly to [0..1] and preserving upper-face eyes/brows + ASMR safety.
     */
    fun applySlowReplayBoost(
      src: SpeechArticulationFrame,
      boostFactor: Float,
      isAsmrActive: Boolean
    ): SpeechArticulationFrame {
      if (isAsmrActive || !boostFactor.isFinite() || boostFactor <= 1.001f) return src
      val b = boostFactor.coerceIn(1.0f, 1.35f)
      return src.copy(
        jawOpen = clampSafe01(src.jawOpen * b),
        mouthClose = clampSafe01(src.mouthClose * b),
        mouthFunnel = clampSafe01(src.mouthFunnel * b),
        mouthPucker = clampSafe01(src.mouthPucker * b),
        mouthRollLower = clampSafe01(src.mouthRollLower * b),
        mouthRollUpper = clampSafe01(src.mouthRollUpper * b),
        mouthPress = clampSafe01(src.mouthPress * b),
        mouthStretch = clampSafe01(src.mouthStretch * b),
        mouthSmile = clampSafe01(src.mouthSmile * b),
        mouthLowerDown = clampSafe01(src.mouthLowerDown * b),
        mouthUpperUp = clampSafe01(src.mouthUpperUp * b),
        mouthShrugUpper = clampSafe01(src.mouthShrugUpper * b),
        tongueOut = clampSafe01(src.tongueOut * b),
        syllableStress = clampSafe01(src.syllableStress * b),
        aa = clampSafe01(src.aa * b),
        ih = clampSafe01(src.ih * b),
        ou = clampSafe01(src.ou * b),
        ee = clampSafe01(src.ee * b),
        oh = clampSafe01(src.oh * b)
      )
    }

    fun scaleForProfile(
      src: SpeechArticulationFrame,
      renderProfile: String = "AnimeToon",
      isAsmrWhisper: Boolean = false,
      currentEmotion: String = "neutral"
    ): SpeechArticulationFrame {
      val c = src.clamped()
      val isPbr = renderProfile.equals("SemiRealisticPBR", ignoreCase = true)
      val negativeMood = currentEmotion.equals("angry", ignoreCase = true) ||
        currentEmotion.equals("sad", ignoreCase = true)

      var mouthScale = if (isPbr) 0.96f else 0.86f
      var jawScale = if (isPbr) 0.95f else 0.84f
      var stretchScale = if (isPbr) 0.95f else 0.82f
      var tongueScale = if (isPbr) 0.90f else 0.65f
      var browScale = if (isPbr) 0.95f else 0.82f
      var cheekScale = if (negativeMood) 0f else if (isPbr) 0.95f else 0.90f

      if (isAsmrWhisper) {
        mouthScale *= 0.62f
        jawScale *= 0.60f
        stretchScale *= 0.60f
        tongueScale *= 0.45f
        browScale *= 0.28f
        cheekScale *= 0.65f
      }

      var browInner = (c.browInnerUp * browScale).coerceIn(0f, 1f)
      var browOuter = (c.browOuterUp * browScale).coerceIn(0f, 1f)
      if (isAsmrWhisper) {
        browInner = min(browInner, 0.14f)
        browOuter = min(browOuter, 0.10f)
      }
      val vowelScale = if (isAsmrWhisper) 0.54f else if (isPbr) 0.94f else 0.86f

      return SpeechArticulationFrame(
        jawOpen = c.jawOpen * jawScale,
        mouthClose = c.mouthClose * (if (isAsmrWhisper) 0.72f else 1.0f),
        mouthFunnel = c.mouthFunnel * mouthScale,
        mouthPucker = c.mouthPucker * mouthScale,
        mouthRollLower = c.mouthRollLower * mouthScale,
        mouthRollUpper = c.mouthRollUpper * mouthScale,
        mouthPress = c.mouthPress * (if (isAsmrWhisper) 0.70f else mouthScale),
        mouthStretch = c.mouthStretch * stretchScale,
        mouthSmile = c.mouthSmile * (if (negativeMood) 0.15f else mouthScale),
        mouthLowerDown = c.mouthLowerDown * jawScale,
        mouthUpperUp = c.mouthUpperUp * mouthScale,
        mouthShrugUpper = c.mouthShrugUpper * mouthScale,
        tongueOut = c.tongueOut * tongueScale,

        browInnerUp = browInner,
        browOuterUp = browOuter,
        cheekSquint = c.cheekSquint * cheekScale,
        breathInhale = c.breathInhale * (if (isAsmrWhisper) 0.75f else 1.0f),
        syllableStress = c.syllableStress,
        audioRms = c.audioRms,

        aa = c.aa * vowelScale,
        ih = c.ih * vowelScale,
        ou = c.ou * vowelScale,
        ee = c.ee * vowelScale,
        oh = c.oh * vowelScale
      ).clamped()
    }
  }

  fun isNearZero(eps: Float = 0.002f): Boolean {
    return jawOpen <= eps && mouthClose <= eps && mouthFunnel <= eps &&
      mouthPucker <= eps && mouthRollLower <= eps && mouthRollUpper <= eps &&
      mouthPress <= eps && mouthStretch <= eps && mouthSmile <= eps &&
      mouthLowerDown <= eps && mouthUpperUp <= eps && mouthShrugUpper <= eps &&
      tongueOut <= eps && browInnerUp <= eps && browOuterUp <= eps &&
      cheekSquint <= eps && breathInhale <= eps &&
      aa <= eps && ih <= eps && ou <= eps && ee <= eps && oh <= eps
  }

  fun clamped(): SpeechArticulationFrame = SpeechArticulationFrame(
    jawOpen = clampSafe01(jawOpen),
    mouthClose = clampSafe01(mouthClose),
    mouthFunnel = clampSafe01(mouthFunnel),
    mouthPucker = clampSafe01(mouthPucker),
    mouthRollLower = clampSafe01(mouthRollLower),
    mouthRollUpper = clampSafe01(mouthRollUpper),
    mouthPress = clampSafe01(mouthPress),
    mouthStretch = clampSafe01(mouthStretch),
    mouthSmile = clampSafe01(mouthSmile),
    mouthLowerDown = clampSafe01(mouthLowerDown),
    mouthUpperUp = clampSafe01(mouthUpperUp),
    mouthShrugUpper = clampSafe01(mouthShrugUpper),
    tongueOut = clampSafe01(tongueOut),
    browInnerUp = clampSafe01(browInnerUp),
    browOuterUp = clampSafe01(browOuterUp),
    cheekSquint = clampSafe01(cheekSquint),
    breathInhale = clampSafe01(breathInhale),
    syllableStress = clampSafe01(syllableStress),
    audioRms = clampSafe01(audioRms),
    aa = clampSafe01(aa),
    ih = clampSafe01(ih),
    ou = clampSafe01(ou),
    ee = clampSafe01(ee),
    oh = clampSafe01(oh)
  )

  /**
   * Returns the strongest active VRM10 vowel token (or null during silence/bilabial closure).
   */
  fun dominantViseme(): Pair<String?, Float> {
    if (mouthClose >= 0.45f) return null to 0f
    var bestName: String? = null
    var bestVal = 0.04f
    if (aa > bestVal) { bestVal = aa; bestName = "aa" }
    if (ih > bestVal) { bestVal = ih; bestName = "ih" }
    if (ou > bestVal) { bestVal = ou; bestName = "ou" }
    if (ee > bestVal) { bestVal = ee; bestName = "ee" }
    if (oh > bestVal) { bestVal = oh; bestName = "oh" }
    return bestName to if (bestName != null) bestVal else 0f
  }

  /**
   * Serializes non-zero clamped channels into a compact (<320 byte) JSON object for transient bridge dispatch.
   */
  fun toCompactJson(): String {
    if (isNearZero(0.0005f)) return "{}"
    val sb = StringBuilder(220)
    sb.append('{')
    var first = true
    fun put(k: String, raw: Float) {
      val v = clampSafe01(raw)
      if (v <= 0.0005f) return
      if (!first) sb.append(',')
      first = false
      sb.append('"').append(k).append("\":")
      sb.append(String.format(Locale.US, "%.3f", v))
    }
    put("jo", jawOpen)
    put("mc", mouthClose)
    put("mf", mouthFunnel)
    put("mp", mouthPucker)
    put("mrl", mouthRollLower)
    put("mru", mouthRollUpper)
    put("mpr", mouthPress)
    put("mst", mouthStretch)
    put("msm", mouthSmile)
    put("mld", mouthLowerDown)
    put("muu", mouthUpperUp)
    put("msu", mouthShrugUpper)
    put("to", tongueOut)
    put("biu", browInnerUp)
    put("bou", browOuterUp)
    put("cs", cheekSquint)
    put("br", breathInhale)
    put("ss", syllableStress)
    put("rms", audioRms)
    put("aa", aa)
    put("ih", ih)
    put("ou", ou)
    put("ee", ee)
    put("oh", oh)
    sb.append('}')
    return sb.toString()
  }
}

data class AcousticSpeechFeatures(
  val rms: Float = 0f,
  val zcr: Float = 0f,
  val f0Energy: Float = 0f,
  val f1LowEnergy: Float = 0f,
  val f1HighEnergy: Float = 0f,
  val f2LowEnergy: Float = 0f,
  val f2HighEnergy: Float = 0f,
  val fricativeEnergy: Float = 0f
)

data class CoarticulationCue(
  val phonemeClass: ArticulationPhonemeClass,
  val intensity: Float,
  val prosodyBoost: Float = 0f,
  val isQuestion: Boolean = false,
  val isExclamation: Boolean = false
)

/**
 * Deterministic 6-band Hann-windowed Goertzel formant & fricative analyzer.
 * Exact 1:1 formula parity with C# `AcousticFeatureExtractor`.
 */
object AcousticFeatureExtractor {
  const val FREQ_F0_HZ = 180f
  const val FREQ_F1_LOW_HZ = 400f
  const val FREQ_F1_HIGH_HZ = 780f
  const val FREQ_F2_LOW_HZ = 1350f
  const val FREQ_F2_HIGH_HZ = 2250f
  const val FREQ_FRIC_HZ = 4800f

  fun extractFromPcm(
    samples: FloatArray,
    startFrame: Int = 0,
    channels: Int = 1,
    sampleRate: Int = 24000,
    maxWindowFrames: Int = 512
  ): AcousticSpeechFeatures {
    if (samples.isEmpty() || sampleRate < 8000) return AcousticSpeechFeatures()
    val ch = max(1, channels)
    val totalFrames = samples.size / ch
    if (totalFrames < 16) return AcousticSpeechFeatures()

    val start = startFrame.coerceIn(0, totalFrames - 1)
    val n = min(maxWindowFrames.coerceIn(64, 1024), totalFrames - start)
    if (n < 16) return AcousticSpeechFeatures()

    val cF0 = goertzelCoeff(FREQ_F0_HZ, sampleRate)
    val cF1L = goertzelCoeff(FREQ_F1_LOW_HZ, sampleRate)
    val cF1H = goertzelCoeff(FREQ_F1_HIGH_HZ, sampleRate)
    val cF2L = goertzelCoeff(FREQ_F2_LOW_HZ, sampleRate)
    val cF2H = goertzelCoeff(FREQ_F2_HIGH_HZ, sampleRate)
    val cFric = goertzelCoeff(FREQ_FRIC_HZ, sampleRate)

    var s1_0 = 0f; var s2_0 = 0f
    var s1_1 = 0f; var s2_1 = 0f
    var s1_2 = 0f; var s2_2 = 0f
    var s1_3 = 0f; var s2_3 = 0f
    var s1_4 = 0f; var s2_4 = 0f
    var s1_5 = 0f; var s2_5 = 0f

    var sumSq = 0.0
    var crossings = 0
    var prev = 0f
    val invNMinus1 = 1f / max(1, n - 1)
    val twoPi = (2.0 * PI).toFloat()

    for (i in 0 until n) {
      val idx = (start + i) * ch
      var raw = if (ch == 1) {
        samples[idx]
      } else {
        var chSum = 0f
        var chCount = 0
        var c = 0
        while (c < ch && idx + c < samples.size) {
          val s = samples[idx + c]
          if (s.isFinite()) {
            chSum += s
            chCount++
          }
          c++
        }
        if (chCount > 0) chSum / chCount else 0f
      }
      if (!raw.isFinite()) raw = 0f

      sumSq += (raw * raw).toDouble()
      if (i > 0 && ((raw >= 0f && prev < 0f) || (raw < 0f && prev >= 0f))) {
        crossings++
      }
      prev = raw

      val win = 0.5f * (1f - cos((twoPi * i * invNMinus1).toDouble()).toFloat())
      val x = raw * win

      var t: Float
      t = x + cF0 * s1_0 - s2_0; s2_0 = s1_0; s1_0 = t
      t = x + cF1L * s1_1 - s2_1; s2_1 = s1_1; s1_1 = t
      t = x + cF1H * s1_2 - s2_2; s2_2 = s1_2; s1_2 = t
      t = x + cF2L * s1_3 - s2_3; s2_3 = s1_3; s1_3 = t
      t = x + cF2H * s1_4 - s2_4; s2_4 = s1_4; s1_4 = t
      t = x + cFric * s1_5 - s2_5; s2_5 = s1_5; s1_5 = t
    }

    val rms = sqrt(sumSq / n).toFloat()
    val zcr = crossings.toFloat() / (n - 1).toFloat()
    val norm = 4.0f / n.toFloat()

    return AcousticSpeechFeatures(
      rms = rms,
      zcr = zcr,
      f0Energy = goertzelMag(s1_0, s2_0, cF0) * norm,
      f1LowEnergy = goertzelMag(s1_1, s2_1, cF1L) * norm,
      f1HighEnergy = goertzelMag(s1_2, s2_2, cF1H) * norm,
      f2LowEnergy = goertzelMag(s1_3, s2_3, cF2L) * norm,
      f2HighEnergy = goertzelMag(s1_4, s2_4, cF2H) * norm,
      fricativeEnergy = goertzelMag(s1_5, s2_5, cFric) * norm
    )
  }

  /**
   * Zero-allocation Goertzel extraction directly from mono PCM16 ShortArray chunks (for live singing).
   */
  fun extractFromPcm16(
    pcm16: ShortArray,
    startSample: Int,
    length: Int,
    sampleRate: Int = 22050,
    maxWindowSamples: Int = 512
  ): AcousticSpeechFeatures {
    if (pcm16.isEmpty() || sampleRate < 8000 || length < 16) return AcousticSpeechFeatures()
    val start = startSample.coerceIn(0, pcm16.size - 1)
    val avail = min(length, pcm16.size - start)
    val n = min(maxWindowSamples.coerceIn(64, 1024), avail)
    if (n < 16) return AcousticSpeechFeatures()

    val cF0 = goertzelCoeff(FREQ_F0_HZ, sampleRate)
    val cF1L = goertzelCoeff(FREQ_F1_LOW_HZ, sampleRate)
    val cF1H = goertzelCoeff(FREQ_F1_HIGH_HZ, sampleRate)
    val cF2L = goertzelCoeff(FREQ_F2_LOW_HZ, sampleRate)
    val cF2H = goertzelCoeff(FREQ_F2_HIGH_HZ, sampleRate)
    val cFric = goertzelCoeff(FREQ_FRIC_HZ, sampleRate)

    var s1_0 = 0f; var s2_0 = 0f
    var s1_1 = 0f; var s2_1 = 0f
    var s1_2 = 0f; var s2_2 = 0f
    var s1_3 = 0f; var s2_3 = 0f
    var s1_4 = 0f; var s2_4 = 0f
    var s1_5 = 0f; var s2_5 = 0f

    var sumSq = 0.0
    var crossings = 0
    var prev = 0f
    val invNMinus1 = 1f / max(1, n - 1)
    val twoPi = (2.0 * PI).toFloat()
    val inv32768 = 1f / 32768f

    for (i in 0 until n) {
      val raw = pcm16[start + i].toFloat() * inv32768
      sumSq += (raw * raw).toDouble()
      if (i > 0 && ((raw >= 0f && prev < 0f) || (raw < 0f && prev >= 0f))) {
        crossings++
      }
      prev = raw

      val win = 0.5f * (1f - cos((twoPi * i * invNMinus1).toDouble()).toFloat())
      val x = raw * win

      var t: Float
      t = x + cF0 * s1_0 - s2_0; s2_0 = s1_0; s1_0 = t
      t = x + cF1L * s1_1 - s2_1; s2_1 = s1_1; s1_1 = t
      t = x + cF1H * s1_2 - s2_2; s2_2 = s1_2; s1_2 = t
      t = x + cF2L * s1_3 - s2_3; s2_3 = s1_3; s1_3 = t
      t = x + cF2H * s1_4 - s2_4; s2_4 = s1_4; s1_4 = t
      t = x + cFric * s1_5 - s2_5; s2_5 = s1_5; s1_5 = t
    }

    val rms = sqrt(sumSq / n).toFloat()
    val zcr = crossings.toFloat() / (n - 1).toFloat()
    val norm = 4.0f / n.toFloat()

    return AcousticSpeechFeatures(
      rms = rms,
      zcr = zcr,
      f0Energy = goertzelMag(s1_0, s2_0, cF0) * norm,
      f1LowEnergy = goertzelMag(s1_1, s2_1, cF1L) * norm,
      f1HighEnergy = goertzelMag(s1_2, s2_2, cF1H) * norm,
      f2LowEnergy = goertzelMag(s1_3, s2_3, cF2L) * norm,
      f2HighEnergy = goertzelMag(s1_4, s2_4, cF2H) * norm,
      fricativeEnergy = goertzelMag(s1_5, s2_5, cFric) * norm
    )
  }

  fun evaluateFrameFromAcoustics(
    feat: AcousticSpeechFeatures,
    prevRms: Float = 0f,
    currentEmotion: String = "neutral"
  ): SpeechArticulationFrame {
    if (!feat.rms.isFinite() || feat.rms < 0.014f) return SpeechArticulationFrame.ZERO

    val loudness = ((feat.rms - 0.014f) * 4.2f).coerceIn(0f, 1f)
    val onset = ((feat.rms - max(0f, prevRms)) * 6.5f).coerceIn(0f, 1f)

    val totalBand = feat.f0Energy + feat.f1LowEnergy + feat.f1HighEnergy +
      feat.f2LowEnergy + feat.f2HighEnergy + feat.fricativeEnergy + 1e-5f

    val rF1L = feat.f1LowEnergy / totalBand
    val rF1H = feat.f1HighEnergy / totalBand
    val rF2L = feat.f2LowEnergy / totalBand
    val rF2H = feat.f2HighEnergy / totalBand
    val rFric = feat.fricativeEnergy / totalBand

    val fricativeScore = (rFric * 2.2f + max(0f, feat.zcr - 0.22f) * 2.5f).coerceIn(0f, 1f)
    val openScore = ((rF1H * 2.4f + rF2L * 0.7f) * (1f - fricativeScore * 0.75f)).coerceIn(0f, 1f)
    val roundScore = ((rF1L * 2.4f) * (1f - rF2H * 0.85f) * (1f - rF1H * 0.65f) * (1f - fricativeScore * 0.75f)).coerceIn(0f, 1f)
    val spreadScore = ((rF2H * 2.3f + rF1L * 0.25f) * (1f - fricativeScore * 0.35f)).coerceIn(0f, 1f)

    val chordSum = openScore + roundScore + spreadScore + 1e-4f
    val wOpen = openScore / chordSum
    val wRound = roundScore / chordSum
    val wSpread = spreadScore / chordSum

    val aa = (loudness * (wOpen * 1.05f) * (1f - fricativeScore * 0.75f)).coerceIn(0f, 1f)
    val oh = (loudness * (wOpen * 0.32f + wRound * 0.62f) * (1f - fricativeScore * 0.65f)).coerceIn(0f, 1f)
    val ou = (loudness * (wRound * 0.92f) * (1f - rF1H * 0.60f) * (1f - fricativeScore * 0.70f)).coerceIn(0f, 1f)
    val ih = (loudness * (wSpread * 0.78f + fricativeScore * 0.26f)).coerceIn(0f, 1f)
    val ee = (loudness * (wSpread * 0.62f + wOpen * 0.18f)).coerceIn(0f, 1f)

    val negativeMood = currentEmotion.equals("angry", ignoreCase = true) ||
      currentEmotion.equals("sad", ignoreCase = true)

    val jawOpen = (
      loudness * (0.76f * wOpen + 0.34f * wRound + 0.22f * wSpread) * (1f - fricativeScore * 0.65f) +
        fricativeScore * loudness * 0.14f
      ).coerceIn(0f, 1f)

    val stress = (onset * 0.70f + max(0f, loudness - 0.55f) * 0.65f).coerceIn(0f, 1f)

    return SpeechArticulationFrame(
      jawOpen = jawOpen,
      mouthClose = 0f,
      mouthFunnel = (loudness * (oh * 0.72f + ou * 0.38f + fricativeScore * 0.22f)).coerceIn(0f, 1f),
      mouthPucker = (loudness * (ou * 0.85f + oh * 0.24f)).coerceIn(0f, 1f),
      mouthRollLower = (fricativeScore * loudness * 0.34f).coerceIn(0f, 1f),
      mouthRollUpper = 0f,
      mouthPress = 0f,
      mouthStretch = (loudness * (spreadScore * 0.72f + fricativeScore * 0.52f)).coerceIn(0f, 1f),
      mouthSmile = ((if (negativeMood) 0.05f else 1f) * loudness * (ee * 0.45f + ih * 0.28f)).coerceIn(0f, 1f),
      mouthLowerDown = (jawOpen * 0.48f).coerceIn(0f, 1f),
      mouthUpperUp = (loudness * (fricativeScore * 0.30f + ih * 0.24f)).coerceIn(0f, 1f),
      mouthShrugUpper = (fricativeScore * loudness * 0.18f).coerceIn(0f, 1f),
      tongueOut = 0f,

      browInnerUp = (stress * 0.34f).coerceIn(0f, 1f),
      browOuterUp = (stress * 0.24f).coerceIn(0f, 1f),
      cheekSquint = if (negativeMood) 0f else (loudness * 0.22f + stress * 0.16f).coerceIn(0f, 1f),
      breathInhale = 0f,
      syllableStress = stress,
      audioRms = loudness,

      aa = aa,
      ih = ih,
      ou = ou,
      ee = ee,
      oh = oh
    ).clamped()
  }

  private fun goertzelCoeff(targetHz: Float, sampleRate: Int): Float {
    val clampedHz = targetHz.coerceIn(20f, sampleRate * 0.45f)
    val omega = (2.0 * PI * clampedHz.toDouble()) / sampleRate.toDouble()
    return (2.0 * cos(omega)).toFloat()
  }

  private fun goertzelMag(s1: Float, s2: Float, coeff: Float): Float {
    val power = s1 * s1 + s2 * s2 - coeff * s1 * s2
    return if (power > 1e-12f) sqrt(power.toDouble()).toFloat() else 0f
  }
}

/**
 * EN + JA phoneme/mora/SAPI-5 co-articulation generator & acoustic fusion engine.
 * Exact 1:1 parity with Shared Core `SpeechPhonemeCoarticulator`.
 */
object SpeechPhonemeCoarticulator {
  fun mapSapiVisemeId(sapiVisemeId: Int): ArticulationPhonemeClass = when (sapiVisemeId) {
    0 -> ArticulationPhonemeClass.Silence
    21 -> ArticulationPhonemeClass.Bilabial
    18 -> ArticulationPhonemeClass.Labiodental
    15, 16 -> ArticulationPhonemeClass.Sibilant
    14, 17, 19 -> ArticulationPhonemeClass.DentalAlveolar
    20 -> ArticulationPhonemeClass.Velar
    7 -> ArticulationPhonemeClass.VowelOu
    3, 8, 10, 13 -> ArticulationPhonemeClass.VowelOh
    1, 2, 9, 11 -> ArticulationPhonemeClass.VowelAa
    4, 5 -> ArticulationPhonemeClass.VowelEe
    6, 12 -> ArticulationPhonemeClass.VowelIh
    else -> ArticulationPhonemeClass.Silence
  }

  fun mapVoiceVoxConsonant(consonantToken: String?): ArticulationPhonemeClass {
    val c = consonantToken?.trim()?.lowercase(Locale.US).orEmpty()
    if (c.isEmpty()) return ArticulationPhonemeClass.Silence
    return when (c) {
      "p", "b", "m", "py", "by", "my" -> ArticulationPhonemeClass.Bilabial
      "f", "v" -> ArticulationPhonemeClass.Labiodental
      "s", "sh", "z", "j", "ts", "ch" -> ArticulationPhonemeClass.Sibilant
      "t", "d", "n", "ny", "r", "ry", "l" -> ArticulationPhonemeClass.DentalAlveolar
      "w" -> ArticulationPhonemeClass.VowelOu
      "y" -> ArticulationPhonemeClass.VowelIh
      "k", "g", "ky", "gy", "h", "hy" -> ArticulationPhonemeClass.Velar
      "n_mora", "nn" -> ArticulationPhonemeClass.NasalMora
      else -> ArticulationPhonemeClass.Silence
    }
  }

  fun mapVisemeToken(visemeToken: String?): ArticulationPhonemeClass {
    return when (visemeToken?.trim()?.lowercase(Locale.US).orEmpty()) {
      "aa" -> ArticulationPhonemeClass.VowelAa
      "ih" -> ArticulationPhonemeClass.VowelIh
      "ou" -> ArticulationPhonemeClass.VowelOu
      "ee" -> ArticulationPhonemeClass.VowelEe
      "oh" -> ArticulationPhonemeClass.VowelOh
      else -> ArticulationPhonemeClass.Silence
    }
  }

  fun getClassRoundness(cls: ArticulationPhonemeClass): Float = when (cls) {
    ArticulationPhonemeClass.VowelOu -> 1.0f
    ArticulationPhonemeClass.VowelOh -> 0.72f
    ArticulationPhonemeClass.BreathInhale -> 0.35f
    else -> 0f
  }

  fun getClassOpenness(cls: ArticulationPhonemeClass): Float = when (cls) {
    ArticulationPhonemeClass.VowelAa -> 1.0f
    ArticulationPhonemeClass.VowelOh -> 0.70f
    ArticulationPhonemeClass.VowelEe -> 0.45f
    else -> 0f
  }

  fun isVowelClass(cls: ArticulationPhonemeClass): Boolean = when (cls) {
    ArticulationPhonemeClass.VowelAa,
    ArticulationPhonemeClass.VowelIh,
    ArticulationPhonemeClass.VowelOu,
    ArticulationPhonemeClass.VowelEe,
    ArticulationPhonemeClass.VowelOh -> true
    else -> false
  }

  fun buildFrameForPhoneme(
    cls: ArticulationPhonemeClass,
    intensity01: Float = 0.85f,
    nextRoundness01: Float = 0f,
    nextOpenness01: Float = 0f,
    prosodyBoost01: Float = 0f,
    isQuestion: Boolean = false,
    isExclamation: Boolean = false
  ): SpeechArticulationFrame {
    val w = SpeechArticulationFrame.clampSafe01(intensity01)
    val roundAhead = SpeechArticulationFrame.clampSafe01(nextRoundness01)
    val openAhead = SpeechArticulationFrame.clampSafe01(nextOpenness01)
    val boost = SpeechArticulationFrame.clampSafe01(prosodyBoost01)

    if (cls == ArticulationPhonemeClass.Silence || w <= 0.001f) {
      return SpeechArticulationFrame.ZERO
    }

    var jawOpen = 0f
    var mouthClose = 0f
    var mouthFunnel = 0f
    var mouthPucker = 0f
    var mouthRollLower = 0f
    var mouthRollUpper = 0f
    var mouthPress = 0f
    var mouthStretch = 0f
    var mouthSmile = 0f
    var mouthLowerDown = 0f
    var mouthUpperUp = 0f
    var mouthShrugUpper = 0f
    var tongueOut = 0f
    var browInnerUp = 0f
    var browOuterUp = 0f
    var cheekSquint = 0f
    var breathInhale = 0f
    var aa = 0f
    var ih = 0f
    var ou = 0f
    var ee = 0f
    var oh = 0f

    when (cls) {
      ArticulationPhonemeClass.BreathInhale -> {
        jawOpen = 0.16f * w
        mouthFunnel = 0.24f * w
        mouthPucker = 0.18f * w
        browInnerUp = 0.14f * w
        breathInhale = 0.75f * w
        ou = 0.26f * w
      }
      ArticulationPhonemeClass.Bilabial -> {
        jawOpen = 0f
        mouthClose = 0.88f * w
        mouthPress = 0.76f * w
        mouthRollLower = 0.42f * w
        mouthRollUpper = 0.42f * w
        mouthShrugUpper = 0.26f * w
        mouthPucker = 0.18f * roundAhead * w
      }
      ArticulationPhonemeClass.Labiodental -> {
        jawOpen = 0.12f * w
        mouthRollLower = 0.68f * w
        mouthUpperUp = 0.38f * w
        mouthFunnel = (0.20f + 0.18f * roundAhead) * w
        mouthStretch = 0.18f * w
        ih = 0.26f * w
        ou = (0.18f + 0.12f * roundAhead) * w
      }
      ArticulationPhonemeClass.DentalAlveolar -> {
        jawOpen = (0.24f + 0.10f * openAhead) * w
        mouthLowerDown = 0.20f * w
        mouthStretch = 0.22f * w
        tongueOut = 0.28f * w
        mouthPucker = 0.22f * roundAhead * w
        ih = 0.26f * w
        ee = 0.18f * w
        aa = 0.14f * openAhead * w
      }
      ArticulationPhonemeClass.Sibilant -> {
        jawOpen = 0.14f * w
        mouthStretch = 0.58f * w
        mouthUpperUp = 0.30f * w
        mouthFunnel = (0.24f + 0.22f * roundAhead) * w
        mouthSmile = 0.18f * w
        ih = 0.40f * w
        ee = 0.22f * w
      }
      ArticulationPhonemeClass.Velar -> {
        jawOpen = (0.26f + 0.14f * openAhead) * w
        mouthLowerDown = 0.18f * w
        mouthFunnel = 0.18f * roundAhead * w
        aa = (0.22f + 0.16f * openAhead) * w
        oh = 0.14f * roundAhead * w
      }
      ArticulationPhonemeClass.NasalMora -> {
        jawOpen = 0.08f * w
        mouthClose = 0.42f * w
        mouthPress = 0.36f * w
        mouthPucker = 0.22f * w
        ou = 0.28f * w
      }
      ArticulationPhonemeClass.VowelAa -> {
        jawOpen = 0.80f * w
        mouthLowerDown = 0.42f * w
        mouthFunnel = 0.18f * w
        mouthSmile = 0.14f * w
        aa = 0.92f * w
        oh = 0.16f * w
      }
      ArticulationPhonemeClass.VowelIh -> {
        jawOpen = 0.24f * w
        mouthStretch = 0.58f * w
        mouthUpperUp = 0.28f * w
        mouthSmile = 0.32f * w
        ih = 0.88f * w
        ee = 0.20f * w
      }
      ArticulationPhonemeClass.VowelOu -> {
        jawOpen = 0.26f * w
        mouthPucker = 0.82f * w
        mouthFunnel = 0.46f * w
        ou = 0.90f * w
        oh = 0.18f * w
      }
      ArticulationPhonemeClass.VowelEe -> {
        jawOpen = 0.32f * w
        mouthStretch = 0.64f * w
        mouthSmile = 0.44f * w
        mouthLowerDown = 0.18f * w
        ee = 0.88f * w
        ih = 0.18f * w
      }
      ArticulationPhonemeClass.VowelOh -> {
        jawOpen = 0.54f * w
        mouthFunnel = 0.82f * w
        mouthPucker = 0.36f * w
        mouthLowerDown = 0.22f * w
        oh = 0.90f * w
        aa = 0.18f * w
      }
      ArticulationPhonemeClass.Silence -> return SpeechArticulationFrame.ZERO
    }

    val browInner = boost * 0.26f + (if (isQuestion) 0.36f * w else 0f) + (if (isExclamation) 0.24f * w else 0f)
    val browOuter = boost * 0.20f + (if (isQuestion) 0.22f * w else 0f) + (if (isExclamation) 0.28f * w else 0f)
    val cheek = (aa * 0.14f + ee * 0.24f + ih * 0.18f) + boost * 0.16f + (if (isExclamation) 0.22f * w else 0f)

    browInnerUp = max(browInnerUp, browInner)
    browOuterUp = max(browOuterUp, browOuter)
    cheekSquint = max(cheekSquint, cheek)

    return SpeechArticulationFrame(
      jawOpen = jawOpen,
      mouthClose = mouthClose,
      mouthFunnel = mouthFunnel,
      mouthPucker = mouthPucker,
      mouthRollLower = mouthRollLower,
      mouthRollUpper = mouthRollUpper,
      mouthPress = mouthPress,
      mouthStretch = mouthStretch,
      mouthSmile = mouthSmile,
      mouthLowerDown = mouthLowerDown,
      mouthUpperUp = mouthUpperUp,
      mouthShrugUpper = mouthShrugUpper,
      tongueOut = tongueOut,
      browInnerUp = browInnerUp,
      browOuterUp = browOuterUp,
      cheekSquint = cheekSquint,
      breathInhale = breathInhale,
      syllableStress = (boost + if (isExclamation) 0.35f else 0f).coerceIn(0f, 1f),
      audioRms = w,
      aa = aa,
      ih = ih,
      ou = ou,
      ee = ee,
      oh = oh
    ).clamped()
  }

  fun fusePhonemeWithAcoustics(
    phonemeFrame: SpeechArticulationFrame,
    acousticFrame: SpeechArticulationFrame,
    acousticWeight01: Float = 0.45f
  ): SpeechArticulationFrame {
    val aw = SpeechArticulationFrame.clampSafe01(acousticWeight01)
    if (phonemeFrame.mouthClose >= 0.45f) {
      return phonemeFrame.copy(
        browInnerUp = max(phonemeFrame.browInnerUp, acousticFrame.browInnerUp),
        browOuterUp = max(phonemeFrame.browOuterUp, acousticFrame.browOuterUp),
        cheekSquint = max(phonemeFrame.cheekSquint, acousticFrame.cheekSquint),
        syllableStress = max(phonemeFrame.syllableStress, acousticFrame.syllableStress),
        audioRms = max(phonemeFrame.audioRms, acousticFrame.audioRms)
      ).clamped()
    }

    val rmsMod = if (acousticFrame.audioRms > 0.01f) lerp(0.65f, 1.08f, acousticFrame.audioRms) else 1.0f

    return SpeechArticulationFrame(
      jawOpen = lerp(phonemeFrame.jawOpen * rmsMod, acousticFrame.jawOpen, aw * 0.55f),
      mouthClose = max(phonemeFrame.mouthClose, acousticFrame.mouthClose),
      mouthFunnel = lerp(phonemeFrame.mouthFunnel * rmsMod, acousticFrame.mouthFunnel, aw * 0.45f),
      mouthPucker = lerp(phonemeFrame.mouthPucker * rmsMod, acousticFrame.mouthPucker, aw * 0.45f),
      mouthRollLower = max(phonemeFrame.mouthRollLower, acousticFrame.mouthRollLower * aw),
      mouthRollUpper = max(phonemeFrame.mouthRollUpper, acousticFrame.mouthRollUpper * aw),
      mouthPress = max(phonemeFrame.mouthPress, acousticFrame.mouthPress * aw),
      mouthStretch = lerp(phonemeFrame.mouthStretch * rmsMod, acousticFrame.mouthStretch, aw * 0.45f),
      mouthSmile = max(phonemeFrame.mouthSmile * rmsMod, acousticFrame.mouthSmile * aw),
      mouthLowerDown = lerp(phonemeFrame.mouthLowerDown * rmsMod, acousticFrame.mouthLowerDown, aw * 0.50f),
      mouthUpperUp = max(phonemeFrame.mouthUpperUp, acousticFrame.mouthUpperUp * aw),
      mouthShrugUpper = max(phonemeFrame.mouthShrugUpper, acousticFrame.mouthShrugUpper * aw),
      tongueOut = phonemeFrame.tongueOut,

      browInnerUp = max(phonemeFrame.browInnerUp, acousticFrame.browInnerUp),
      browOuterUp = max(phonemeFrame.browOuterUp, acousticFrame.browOuterUp),
      cheekSquint = max(phonemeFrame.cheekSquint, acousticFrame.cheekSquint),
      breathInhale = max(phonemeFrame.breathInhale, acousticFrame.breathInhale),
      syllableStress = max(phonemeFrame.syllableStress, acousticFrame.syllableStress),
      audioRms = max(phonemeFrame.audioRms * 0.5f, acousticFrame.audioRms),

      aa = lerp(phonemeFrame.aa * rmsMod, acousticFrame.aa, aw * 0.45f),
      ih = lerp(phonemeFrame.ih * rmsMod, acousticFrame.ih, aw * 0.45f),
      ou = lerp(phonemeFrame.ou * rmsMod, acousticFrame.ou, aw * 0.45f),
      ee = lerp(phonemeFrame.ee * rmsMod, acousticFrame.ee, aw * 0.45f),
      oh = lerp(phonemeFrame.oh * rmsMod, acousticFrame.oh, aw * 0.45f)
    ).clamped()
  }

  fun extractTextCoarticulationSequence(text: String?): List<CoarticulationCue> {
    if (text.isNullOrBlank()) return emptyList()
    val out = ArrayList<CoarticulationCue>(min(text.length, 64))
    val len = text.length
    var lastCls = ArticulationPhonemeClass.Silence
    var sentenceStart = 0
    var boundary = findSentenceBoundary(text, 0)

    var i = 0
    while (i < len && out.size < 160) {
      if (i > boundary.endIndex) {
        sentenceStart = i
        boundary = findSentenceBoundary(text, i)
      }
      val raw = text[i]
      val ch = raw.lowercaseChar()
      val next = if (i + 1 < len) text[i + 1].lowercaseChar() else '\u0000'
      val nearEnd = i >= max(sentenceStart, boundary.endIndex - 4)
      val cueQuestion = boundary.isQuestion && nearEnd
      val cueExclaim = boundary.isExclamation && (nearEnd || i == sentenceStart)
      val stress = if (cueExclaim) 0.35f else if (cueQuestion) 0.25f else 0.08f

      if (raw == ',' || raw == '、' || raw == ';' || raw == '…') {
        out.add(CoarticulationCue(ArticulationPhonemeClass.BreathInhale, 0.45f))
        lastCls = ArticulationPhonemeClass.BreathInhale
        i++; continue
      }
      if (raw == '.' || raw == '。' || raw == '?' || raw == '？' || raw == '!' || raw == '！') {
        if (lastCls != ArticulationPhonemeClass.Silence) {
          out.add(CoarticulationCue(ArticulationPhonemeClass.Silence, 0f, 0f, cueQuestion, cueExclaim))
          lastCls = ArticulationPhonemeClass.Silence
        }
        i++; continue
      }

      val ja = tryMapJapaneseKana(raw)
      if (ja != null) {
        if (ja.first != ArticulationPhonemeClass.Silence && ja.first != lastCls) {
          out.add(CoarticulationCue(ja.first, 0.72f, stress * 0.5f, cueQuestion, cueExclaim))
          lastCls = ja.first
        }
        if (ja.second != ArticulationPhonemeClass.Silence) {
          out.add(CoarticulationCue(ja.second, 0.84f, stress, cueQuestion, cueExclaim))
          lastCls = ja.second
        }
        i++; continue
      }

      if (ch == 't' && next == 'h') {
        lastCls = emitUnique(out, ArticulationPhonemeClass.DentalAlveolar, 0.78f, stress, cueQuestion, cueExclaim, lastCls)
        i += 2; continue
      }
      if ((ch == 's' || ch == 'c') && next == 'h') {
        lastCls = emitUnique(out, ArticulationPhonemeClass.Sibilant, 0.78f, stress, cueQuestion, cueExclaim, lastCls)
        i += 2; continue
      }
      if (ch == 'p' && next == 'h') {
        lastCls = emitUnique(out, ArticulationPhonemeClass.Labiodental, 0.78f, stress, cueQuestion, cueExclaim, lastCls)
        i += 2; continue
      }
      if (ch == 'o' && (next == 'o' || next == 'u' || next == 'w')) {
        lastCls = emitUnique(out, ArticulationPhonemeClass.VowelOu, 0.86f, stress, cueQuestion, cueExclaim, lastCls)
        i += 2; continue
      }
      if (ch == 'e' && (next == 'e' || next == 'a')) {
        lastCls = emitUnique(out, ArticulationPhonemeClass.VowelEe, 0.86f, stress, cueQuestion, cueExclaim, lastCls)
        i += 2; continue
      }

      val mapped = when (ch) {
        'p', 'b', 'm' -> ArticulationPhonemeClass.Bilabial
        'f', 'v' -> ArticulationPhonemeClass.Labiodental
        's', 'z', 'x', 'j' -> ArticulationPhonemeClass.Sibilant
        't', 'd', 'n', 'l', 'r' -> ArticulationPhonemeClass.DentalAlveolar
        'k', 'g', 'c', 'q', 'h' -> ArticulationPhonemeClass.Velar
        'a' -> ArticulationPhonemeClass.VowelAa
        'i', 'y' -> ArticulationPhonemeClass.VowelIh
        'u', 'w' -> ArticulationPhonemeClass.VowelOu
        'e' -> ArticulationPhonemeClass.VowelEe
        'o' -> ArticulationPhonemeClass.VowelOh
        else -> ArticulationPhonemeClass.Silence
      }

      if (mapped != ArticulationPhonemeClass.Silence) {
        val amp = if (isVowelClass(mapped)) 0.84f else 0.72f
        lastCls = emitUnique(out, mapped, amp, stress, cueQuestion, cueExclaim, lastCls)
      }
      i++
    }
    return out
  }

  private data class SentenceBoundary(val endIndex: Int, val isQuestion: Boolean, val isExclamation: Boolean)

  private fun findSentenceBoundary(text: String, startIndex: Int): SentenceBoundary {
    for (k in startIndex until text.length) {
      when (text[k]) {
        '?', '？' -> return SentenceBoundary(k, isQuestion = true, isExclamation = false)
        '!', '！' -> return SentenceBoundary(k, isQuestion = false, isExclamation = true)
        '.', '。' -> return SentenceBoundary(k, isQuestion = false, isExclamation = false)
      }
    }
    return SentenceBoundary(text.length - 1, isQuestion = false, isExclamation = false)
  }

  private fun emitUnique(
    list: MutableList<CoarticulationCue>,
    cls: ArticulationPhonemeClass,
    intensity: Float,
    stress: Float,
    isQuestion: Boolean,
    isExclaim: Boolean,
    lastCls: ArticulationPhonemeClass
  ): ArticulationPhonemeClass {
    if (cls == lastCls && !isVowelClass(cls)) return lastCls
    list.add(CoarticulationCue(cls, intensity, stress, isQuestion, isExclaim))
    return cls
  }

  private fun tryMapJapaneseKana(raw: Char): Pair<ArticulationPhonemeClass, ArticulationPhonemeClass>? {
    val h = if (raw in '\u30A1'..'\u30F6') (raw.code - 0x60).toChar() else raw
    if (h !in '\u3041'..'\u3096') return null
    val s = ArticulationPhonemeClass.Silence
    val vA = ArticulationPhonemeClass.VowelAa
    val vI = ArticulationPhonemeClass.VowelIh
    val vU = ArticulationPhonemeClass.VowelOu
    val vE = ArticulationPhonemeClass.VowelEe
    val vO = ArticulationPhonemeClass.VowelOh
    return when (h) {
      'あ', 'ぁ' -> s to vA
      'い', 'ぃ' -> s to vI
      'う', 'ぅ' -> s to vU
      'え', 'ぇ' -> s to vE
      'お', 'ぉ' -> s to vO
      'ん' -> s to ArticulationPhonemeClass.NasalMora
      'っ' -> s to s

      'か', 'が' -> ArticulationPhonemeClass.Velar to vA
      'き', 'ぎ' -> ArticulationPhonemeClass.Velar to vI
      'く', 'ぐ' -> ArticulationPhonemeClass.Velar to vU
      'け', 'げ' -> ArticulationPhonemeClass.Velar to vE
      'こ', 'ご' -> ArticulationPhonemeClass.Velar to vO

      'さ', 'ざ' -> ArticulationPhonemeClass.Sibilant to vA
      'し', 'じ' -> ArticulationPhonemeClass.Sibilant to vI
      'す', 'ず' -> ArticulationPhonemeClass.Sibilant to vU
      'せ', 'ぜ' -> ArticulationPhonemeClass.Sibilant to vE
      'そ', 'ぞ' -> ArticulationPhonemeClass.Sibilant to vO

      'た', 'だ' -> ArticulationPhonemeClass.DentalAlveolar to vA
      'ち', 'ぢ' -> ArticulationPhonemeClass.Sibilant to vI
      'つ', 'づ' -> ArticulationPhonemeClass.Sibilant to vU
      'て', 'で' -> ArticulationPhonemeClass.DentalAlveolar to vE
      'と', 'ど' -> ArticulationPhonemeClass.DentalAlveolar to vO

      'な', 'ら' -> ArticulationPhonemeClass.DentalAlveolar to vA
      'に', 'り' -> ArticulationPhonemeClass.DentalAlveolar to vI
      'ぬ', 'る' -> ArticulationPhonemeClass.DentalAlveolar to vU
      'ね', 'れ' -> ArticulationPhonemeClass.DentalAlveolar to vE
      'の', 'ろ' -> ArticulationPhonemeClass.DentalAlveolar to vO

      'は' -> ArticulationPhonemeClass.Velar to vA
      'ひ' -> ArticulationPhonemeClass.Velar to vI
      'ふ' -> ArticulationPhonemeClass.Labiodental to vU
      'へ' -> ArticulationPhonemeClass.Velar to vE
      'ほ' -> ArticulationPhonemeClass.Velar to vO

      'ば', 'ぱ', 'ま' -> ArticulationPhonemeClass.Bilabial to vA
      'び', 'ぴ', 'み' -> ArticulationPhonemeClass.Bilabial to vI
      'ぶ', 'ぷ', 'む' -> ArticulationPhonemeClass.Bilabial to vU
      'べ', 'ぺ', 'め' -> ArticulationPhonemeClass.Bilabial to vE
      'ぼ', 'ぽ', 'も' -> ArticulationPhonemeClass.Bilabial to vO

      'や', 'ゃ' -> vI to vA
      'ゆ', 'ゅ' -> vI to vU
      'よ', 'ょ' -> vI to vO
      'わ', 'ゎ' -> vU to vA
      'を' -> s to vO
      else -> null
    }
  }

  private fun lerp(a: Float, b: Float, t: Float): Float = a + (b - a) * t.coerceIn(0f, 1f)
}

/**
 * Asymmetric per-channel exponential damper mirroring Shared Core `SpeechArticulationDamper`.
 */
class SpeechArticulationDamper {
  companion object {
    const val BILABIAL_ATTACK_TAU = 0.022f
    const val BILABIAL_RELEASE_TAU = 0.055f
    const val MOUTH_ATTACK_TAU = 0.032f
    const val MOUTH_RELEASE_TAU = 0.078f
    const val PROSODY_ATTACK_TAU = 0.065f
    const val PROSODY_RELEASE_TAU = 0.130f
  }

  var target: SpeechArticulationFrame = SpeechArticulationFrame.ZERO
    private set
  var current: SpeechArticulationFrame = SpeechArticulationFrame.ZERO
    private set

  fun setTarget(frame: SpeechArticulationFrame) {
    target = frame.clamped()
  }

  fun reset() {
    target = SpeechArticulationFrame.ZERO
    current = SpeechArticulationFrame.ZERO
  }

  fun step(dt: Float): SpeechArticulationFrame {
    if (!dt.isFinite() || dt <= 1e-6f) return current
    val safeDt = min(dt, 0.10f)
    val vowelCloseTau = if (target.mouthClose > 0.45f) BILABIAL_ATTACK_TAU else MOUTH_RELEASE_TAU

    current = SpeechArticulationFrame(
      jawOpen = stepChannel(current.jawOpen, target.jawOpen, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU),
      mouthClose = stepChannel(current.mouthClose, target.mouthClose, safeDt, BILABIAL_ATTACK_TAU, BILABIAL_RELEASE_TAU),
      mouthFunnel = stepChannel(current.mouthFunnel, target.mouthFunnel, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU),
      mouthPucker = stepChannel(current.mouthPucker, target.mouthPucker, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU),
      mouthRollLower = stepChannel(current.mouthRollLower, target.mouthRollLower, safeDt, BILABIAL_ATTACK_TAU, MOUTH_RELEASE_TAU),
      mouthRollUpper = stepChannel(current.mouthRollUpper, target.mouthRollUpper, safeDt, BILABIAL_ATTACK_TAU, MOUTH_RELEASE_TAU),
      mouthPress = stepChannel(current.mouthPress, target.mouthPress, safeDt, BILABIAL_ATTACK_TAU, BILABIAL_RELEASE_TAU),
      mouthStretch = stepChannel(current.mouthStretch, target.mouthStretch, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU),
      mouthSmile = stepChannel(current.mouthSmile, target.mouthSmile, safeDt, MOUTH_ATTACK_TAU, PROSODY_RELEASE_TAU),
      mouthLowerDown = stepChannel(current.mouthLowerDown, target.mouthLowerDown, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU),
      mouthUpperUp = stepChannel(current.mouthUpperUp, target.mouthUpperUp, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU),
      mouthShrugUpper = stepChannel(current.mouthShrugUpper, target.mouthShrugUpper, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU),
      tongueOut = stepChannel(current.tongueOut, target.tongueOut, safeDt, MOUTH_ATTACK_TAU, BILABIAL_RELEASE_TAU),
      browInnerUp = stepChannel(current.browInnerUp, target.browInnerUp, safeDt, PROSODY_ATTACK_TAU, PROSODY_RELEASE_TAU),
      browOuterUp = stepChannel(current.browOuterUp, target.browOuterUp, safeDt, PROSODY_ATTACK_TAU, PROSODY_RELEASE_TAU),
      cheekSquint = stepChannel(current.cheekSquint, target.cheekSquint, safeDt, PROSODY_ATTACK_TAU, PROSODY_RELEASE_TAU),
      breathInhale = stepChannel(current.breathInhale, target.breathInhale, safeDt, PROSODY_ATTACK_TAU, PROSODY_RELEASE_TAU),
      syllableStress = stepChannel(current.syllableStress, target.syllableStress, safeDt, MOUTH_ATTACK_TAU, PROSODY_RELEASE_TAU),
      audioRms = stepChannel(current.audioRms, target.audioRms, safeDt, MOUTH_ATTACK_TAU, MOUTH_RELEASE_TAU),
      aa = stepChannel(current.aa, target.aa, safeDt, MOUTH_ATTACK_TAU, vowelCloseTau),
      ih = stepChannel(current.ih, target.ih, safeDt, MOUTH_ATTACK_TAU, vowelCloseTau),
      ou = stepChannel(current.ou, target.ou, safeDt, MOUTH_ATTACK_TAU, vowelCloseTau),
      ee = stepChannel(current.ee, target.ee, safeDt, MOUTH_ATTACK_TAU, vowelCloseTau),
      oh = stepChannel(current.oh, target.oh, safeDt, MOUTH_ATTACK_TAU, vowelCloseTau)
    )
    return current
  }

  private fun stepChannel(cur: Float, goal: Float, dt: Float, attackTau: Float, releaseTau: Float): Float {
    val tau = max(0.004f, if (goal > cur) attackTau else releaseTau)
    val alpha = (1.0 - exp((-dt / tau).toDouble())).toFloat()
    val next = cur + (goal - cur) * alpha
    return if (next < 0.001f && goal <= 0.001f) 0f else next.coerceIn(0f, 1f)
  }
}
