package com.joyfulpascal.companion.ai

import kotlin.math.max

/**
 * Round 1 (#42 / C14): Canonical Emotional Context-Aware Living Stage ("Mood Weather Engine")
 * 1:1 mirror of Shared Core `MoodWeatherContracts.cs` & `tests/golden/c14_mood_weather_engine_vectors.json`.
 */
enum class MoodAtmospherePreset(val id: String, val displayLabel: String) {
  SereneClear("SereneClear", "Serene Clear"),
  IndigoRainFocus("IndigoRainFocus", "Indigo Rain"),
  GoldenSakuraFinish("GoldenSakuraFinish", "Golden Sakura"),
  StarlitQuietNight("StarlitQuietNight", "Starlit Quiet"),
  CrispSnowCalm("CrispSnowCalm", "Crisp Snow"),
  WarmHearthUnwind("WarmHearthUnwind", "Warm Hearth");

  companion object {
    fun parse(raw: String?): MoodAtmospherePreset {
      val t = raw?.trim().orEmpty()
      if (t.equals("IndigoRainFocus", true) || t.equals("IndigoRain", true)) return IndigoRainFocus
      if (t.equals("GoldenSakuraFinish", true) || t.equals("GoldenSakura", true)) return GoldenSakuraFinish
      if (t.equals("StarlitQuietNight", true) || t.equals("StarlitNight", true)) return StarlitQuietNight
      if (t.equals("CrispSnowCalm", true) || t.equals("CrispSnow", true)) return CrispSnowCalm
      if (t.equals("WarmHearthUnwind", true) || t.equals("WarmHearth", true)) return WarmHearthUnwind
      return SereneClear
    }
  }
}

/**
 * Optional read-only relaxation/biometric signal boundary (e.g., optional Health Connect HRV).
 * Strictly ephemeral RAM-only scalar with zero mandatory permissions and non-medical framing.
 */
interface MoodBiometricSignalSource {
  val isAvailable: Boolean
  fun tryGetRelaxationIndex01(): Float
}

data class MoodWeatherSignalInput(
  val moodKind: String = "Cozy",
  val energy01: Float = 0.65f,
  val routineSlot: String = "DaytimeFocus",
  val pomodoroPhase: String = "Idle",
  val justCompletedFocusSprint: Boolean = false,
  val uninterruptedFocusMinutes: Float = 0f,
  val recentSentiment01: Float = 0.52f,
  val optionalHrvRelaxation01: Float = -1f,
  val asmrActive: Boolean = false,
  val thermalTier: String = "nominal",
  val intensityScale: Float = 0.75f
)

data class MoodWeatherAtmosphereSpec(
  val preset: MoodAtmospherePreset = MoodAtmospherePreset.SereneClear,
  val weather: String = "Clear",
  val density01: Float = 0.35f,
  val tintR: Float = 1f,
  val tintG: Float = 1f,
  val tintB: Float = 1f,
  val fogDensityScale: Float = 1f,
  val sunbeamScale: Float = 1.05f,
  val rainAudioOffset: Float = 0f,
  val snowAudioOffset: Float = 0f,
  val chimesAudioOffset: Float = 0.06f,
  val nightAudioOffset: Float = 0f,
  val padWarmth01: Float = 0.25f,
  val reasonSummary: String = "Balanced serene daylight"
) {
  val canonicalWeatherId: String
    get() = weather.replace(" ", "")

  fun toBridgeJson(active: Boolean): String {
    val safePreset = preset.id
    val safeWeather = weather.replace("\"", "")
    return """{"preset":"$safePreset","weather":"$safeWeather","density":${"%.4f".format(java.util.Locale.US, density01)},"tintR":${"%.4f".format(java.util.Locale.US, tintR)},"tintG":${"%.4f".format(java.util.Locale.US, tintG)},"tintB":${"%.4f".format(java.util.Locale.US, tintB)},"active":$active}"""
  }
}

data class MoodWeatherHysteresisState(
  val activePreset: MoodAtmospherePreset = MoodAtmospherePreset.SereneClear,
  val pendingPreset: MoodAtmospherePreset = MoodAtmospherePreset.SereneClear,
  val lastTransitionEpochSec: Double = 0.0,
  val pendingDwellSec: Float = 0f,
  val hasInitialized: Boolean = false
)

object MoodWeatherSolver {
  const val MIN_HYSTERESIS_SECONDS: Double = 300.0
  const val DEFAULT_DWELL_SECONDS: Float = 20.0f
  const val MAX_TINT_DEVIATION: Float = 0.18f

  fun getThermalDensityMultiplier(thermalTier: String?): Float =
    when (thermalTier?.trim()?.lowercase()) {
      "severe" -> 0.20f
      "moderate_30" -> 0.45f
      "moderate" -> 0.72f
      else -> 1.00f
    }

  private fun sanitize01(v: Float, fallback: Float): Float =
    if (v.isNaN() || v.isInfinite()) fallback else v.coerceIn(0f, 1f)

  private fun clampTintChannel(v: Float): Float {
    val lo = 1f - MAX_TINT_DEVIATION
    val hi = 1f + MAX_TINT_DEVIATION
    return if (v.isNaN() || v.isInfinite()) 1f else v.coerceIn(lo, hi)
  }

  private fun lerp(a: Float, b: Float, t: Float): Float = a + (b - a) * t

  fun buildPresetSpec(
    preset: MoodAtmospherePreset,
    intensityScale: Float = 0.75f,
    thermalTier: String = "nominal",
    asmrSanctuaryClamp: Boolean = false,
    reasonSummary: String? = null
  ): MoodWeatherAtmosphereSpec {
    val inten = sanitize01(intensityScale, 0.75f)
    val thermalMul = getThermalDensityMultiplier(thermalTier)

    if (asmrSanctuaryClamp) {
      return MoodWeatherAtmosphereSpec(
        preset = MoodAtmospherePreset.StarlitQuietNight,
        weather = "Clear",
        density01 = (0.25f * thermalMul).coerceIn(0f, 1f),
        tintR = clampTintChannel(0.95f),
        tintG = clampTintChannel(0.95f),
        tintB = clampTintChannel(1.06f),
        fogDensityScale = 1.04f,
        sunbeamScale = 0.45f,
        rainAudioOffset = 0f,
        snowAudioOffset = 0f,
        chimesAudioOffset = 0f,
        nightAudioOffset = (0.12f * inten).coerceIn(0f, 1f),
        padWarmth01 = (0.85f * inten).coerceIn(0f, 1f),
        reasonSummary = reasonSummary?.takeIf { it.isNotBlank() }
          ?: "ASMR sanctuary active — gentle quiet warmth"
      )
    }

    val weather: String
    val baseDensity: Float
    val r: Float; val g: Float; val b: Float
    val baseFog: Float; val baseSun: Float
    val rainA: Float; val snowA: Float; val chimesA: Float; val nightA: Float; val padW: Float
    val defaultReason: String

    when (preset) {
      MoodAtmospherePreset.IndigoRainFocus -> {
        weather = "Light Rain"; baseDensity = 0.78f
        r = 0.88f; g = 0.94f; b = 1.12f
        baseFog = 1.22f; baseSun = 0.42f
        rainA = 0.34f; snowA = 0f; chimesA = 0f; nightA = 0.08f; padW = 0.78f
        defaultReason = "Deep focus cadence — calming indigo rain & warm pads"
      }
      MoodAtmospherePreset.GoldenSakuraFinish -> {
        weather = "Cherry Blossoms"; baseDensity = 0.85f
        r = 1.12f; g = 1.01f; b = 0.90f
        baseFog = 0.94f; baseSun = 1.22f
        rainA = 0f; snowA = 0f; chimesA = 0.24f; nightA = 0f; padW = 0.62f
        defaultReason = "Bright upbeat mood — soft golden sakura breeze"
      }
      MoodAtmospherePreset.StarlitQuietNight -> {
        weather = "Shooting Stars"; baseDensity = 0.65f
        r = 0.86f; g = 0.92f; b = 1.14f
        baseFog = 1.12f; baseSun = 0.30f
        rainA = 0f; snowA = 0f; chimesA = 0.04f; nightA = 0.28f; padW = 0.84f
        defaultReason = "Late-night quiet hours — starlit calm ambience"
      }
      MoodAtmospherePreset.CrispSnowCalm -> {
        weather = "Snowflakes"; baseDensity = 0.72f
        r = 0.92f; g = 0.98f; b = 1.10f
        baseFog = 1.16f; baseSun = 0.68f
        rainA = 0f; snowA = 0.28f; chimesA = 0.08f; nightA = 0.06f; padW = 0.55f
        defaultReason = "Steady focus flow — crisp calm snow"
      }
      MoodAtmospherePreset.WarmHearthUnwind -> {
        weather = "Clear"; baseDensity = 0.50f
        r = 1.14f; g = 1.00f; b = 0.88f
        baseFog = 1.04f; baseSun = 0.92f
        rainA = 0.08f; snowA = 0f; chimesA = 0.10f; nightA = 0.12f; padW = 0.90f
        defaultReason = "Evening unwind — warm amber hearth glow"
      }
      MoodAtmospherePreset.SereneClear -> {
        weather = "Clear"; baseDensity = 0.35f
        r = 1f; g = 1f; b = 1f
        baseFog = 1f; baseSun = 1.05f
        rainA = 0f; snowA = 0f; chimesA = 0.06f; nightA = 0f; padW = 0.25f
        defaultReason = "Balanced serene daylight"
      }
    }

    return MoodWeatherAtmosphereSpec(
      preset = preset,
      weather = weather,
      density01 = (baseDensity * inten * thermalMul).coerceIn(0f, 1f),
      tintR = clampTintChannel(lerp(1f, r, inten)),
      tintG = clampTintChannel(lerp(1f, g, inten)),
      tintB = clampTintChannel(lerp(1f, b, inten)),
      fogDensityScale = lerp(1f, baseFog, inten),
      sunbeamScale = lerp(1f, baseSun, inten),
      rainAudioOffset = (rainA * inten).coerceIn(0f, 1f),
      snowAudioOffset = (snowA * inten).coerceIn(0f, 1f),
      chimesAudioOffset = (chimesA * inten).coerceIn(0f, 1f),
      nightAudioOffset = (nightA * inten).coerceIn(0f, 1f),
      padWarmth01 = (padW * inten).coerceIn(0f, 1f),
      reasonSummary = reasonSummary?.takeIf { it.isNotBlank() } ?: defaultReason
    )
  }

  fun evaluate(input: MoodWeatherSignalInput): MoodWeatherAtmosphereSpec {
    val energy = sanitize01(input.energy01, 0.55f)
    val focusMin = if (input.uninterruptedFocusMinutes.isNaN() || input.uninterruptedFocusMinutes.isInfinite()) {
      0f
    } else {
      max(0f, input.uninterruptedFocusMinutes)
    }
    val sentiment = sanitize01(input.recentSentiment01, 0.50f)
    val hrv = if (input.optionalHrvRelaxation01.isNaN() || input.optionalHrvRelaxation01.isInfinite()) {
      -1f
    } else {
      input.optionalHrvRelaxation01
    }
    val inten = sanitize01(input.intensityScale, 0.75f)
    val mood = input.moodKind.trim()
    val slot = input.routineSlot.trim()
    val pomo = input.pomodoroPhase.trim()

    if (input.asmrActive) {
      return buildPresetSpec(
        MoodAtmospherePreset.StarlitQuietNight,
        inten,
        input.thermalTier,
        asmrSanctuaryClamp = true,
        reasonSummary = "ASMR sanctuary active — gentle quiet warmth"
      )
    }
    if (input.justCompletedFocusSprint) {
      return buildPresetSpec(
        MoodAtmospherePreset.GoldenSakuraFinish,
        inten,
        input.thermalTier,
        reasonSummary = "Focus sprint complete — golden sakura celebration"
      )
    }

    var stress = 0f
    if (focusMin >= 40f) stress += 0.45f else if (focusMin >= 25f) stress += 0.25f
    if (sentiment < 0.38f) stress += (0.38f - sentiment) * 1.4f
    if (hrv >= 0f && hrv < 0.38f) stress += (0.38f - hrv) * 1.2f
    if (energy < 0.30f) stress += 0.20f
    stress = stress.coerceIn(0f, 1f)

    val isFocusWork = pomo.equals("FocusWork", true)
    val isLate = slot.equals("LateNightSleepy", true)
    val isEvening = slot.equals("EveningChill", true)
    val isBreak = pomo.equals("ShortBreak", true) || pomo.equals("LongBreak", true)

    if (isFocusWork && (stress >= 0.40f || isLate || isEvening)) {
      return buildPresetSpec(
        MoodAtmospherePreset.IndigoRainFocus,
        inten,
        input.thermalTier,
        reasonSummary = "Deep focus cadence — calming indigo rain & warm pads"
      )
    }
    if (stress >= 0.48f) {
      return buildPresetSpec(
        MoodAtmospherePreset.IndigoRainFocus,
        inten,
        input.thermalTier,
        reasonSummary = "Busy session cadence — gentle rain to soften pace"
      )
    }
    if (isLate || mood.equals("Sleepy", true) || energy <= 0.28f) {
      return buildPresetSpec(
        MoodAtmospherePreset.StarlitQuietNight,
        inten,
        input.thermalTier,
        reasonSummary = "Late-night quiet hours — starlit calm ambience"
      )
    }
    if (isFocusWork || mood.equals("Focused", true)) {
      val target = if (focusMin >= 15f) MoodAtmospherePreset.CrispSnowCalm else MoodAtmospherePreset.SereneClear
      return buildPresetSpec(
        target,
        inten,
        input.thermalTier,
        reasonSummary = if (target == MoodAtmospherePreset.CrispSnowCalm) "Steady focus flow — crisp calm snow" else "Clear daytime focus"
      )
    }
    if (isEvening || isBreak || mood.equals("Cozy", true)) {
      return buildPresetSpec(
        MoodAtmospherePreset.WarmHearthUnwind,
        inten,
        input.thermalTier,
        reasonSummary = "Evening unwind — warm amber hearth glow"
      )
    }
    if (mood.equals("Joyful", true) || mood.equals("Playful", true) || sentiment >= 0.72f) {
      return buildPresetSpec(
        MoodAtmospherePreset.GoldenSakuraFinish,
        inten,
        input.thermalTier,
        reasonSummary = "Bright upbeat mood — soft golden sakura breeze"
      )
    }
    return buildPresetSpec(MoodAtmospherePreset.SereneClear, inten, input.thermalTier)
  }

  fun stepHysteresis(
    state: MoodWeatherHysteresisState,
    candidate: MoodAtmospherePreset,
    nowEpochSec: Double,
    dtSeconds: Float,
    autoEnabled: Boolean,
    manualStageLock: Boolean,
    hysteresisSeconds: Double = MIN_HYSTERESIS_SECONDS,
    dwellSeconds: Float = DEFAULT_DWELL_SECONDS
  ): Pair<MoodWeatherHysteresisState, Boolean> {
    val safeHyst = if (hysteresisSeconds.isNaN() || hysteresisSeconds.isInfinite()) {
      MIN_HYSTERESIS_SECONDS
    } else {
      max(MIN_HYSTERESIS_SECONDS, hysteresisSeconds)
    }
    val safeDwell = if (dwellSeconds.isNaN() || dwellSeconds.isInfinite()) DEFAULT_DWELL_SECONDS else max(0f, dwellSeconds)
    val safeDt = if (dtSeconds.isNaN() || dtSeconds.isInfinite()) 0f else max(0f, dtSeconds)
    if (nowEpochSec.isNaN() || nowEpochSec.isInfinite()) {
      return state to false
    }

    val initState = if (!state.hasInitialized) {
      state.copy(
        hasInitialized = true,
        pendingPreset = state.activePreset,
        pendingDwellSec = 0f,
        lastTransitionEpochSec = if (state.lastTransitionEpochSec <= 0.0) nowEpochSec else state.lastTransitionEpochSec
      )
    } else {
      state
    }

    if (!autoEnabled || manualStageLock) {
      return initState.copy(pendingPreset = initState.activePreset, pendingDwellSec = 0f) to false
    }
    if (candidate == initState.activePreset) {
      return initState.copy(pendingPreset = initState.activePreset, pendingDwellSec = 0f) to false
    }

    val nextDwell = if (candidate != initState.pendingPreset) safeDt else (initState.pendingDwellSec + safeDt)
    val elapsed = nowEpochSec - initState.lastTransitionEpochSec
    if (elapsed >= safeHyst && nextDwell >= safeDwell) {
      return initState.copy(
        activePreset = candidate,
        pendingPreset = candidate,
        pendingDwellSec = 0f,
        lastTransitionEpochSec = nowEpochSec
      ) to true
    }

    return initState.copy(pendingPreset = candidate, pendingDwellSec = nextDwell) to false
  }
}
