package com.joyfulpascal.companion.ai

import java.util.Locale
import kotlin.math.cbrt
import kotlin.math.ln
import kotlin.math.pow
import kotlin.math.roundToInt
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.floatOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull

/**
 * Feature #16 (C5) Digital Twin Reality Lock (+ Wave 3.1 Chameleon Light & Whisper-to-Room Acoustics).
 * 1:1 Kotlin mirror of packages-shared/com.joyfulpascal.miyuki.core/Runtime/RealityLockContracts.cs
 * and tests/golden/c5_reality_lock_vectors.json.
 * Strictly RAM-only scalar telemetry (zero camera frames, zero audio PCM persisted or transmitted).
 */
enum class ChameleonLightSource(val wire: String) {
  Off("Off"),
  SplatRoomDerived("SplatRoomDerived"),
  MonitorBorderAmbient("MonitorBorderAmbient"),
  AndroidLightSensorLan("AndroidLightSensorLan"),
  ManualKelvin("ManualKelvin");

  companion object {
    fun parse(raw: String?): ChameleonLightSource {
      val n = raw?.trim()?.replace("_", "")?.replace("-", "")?.replace(" ", "")?.lowercase() ?: ""
      return when (n) {
        "off" -> Off
        "monitorborderambient", "monitor", "screen" -> MonitorBorderAmbient
        "androidlightsensorlan", "androidlan", "arlight", "lan" -> AndroidLightSensorLan
        "manualkelvin", "manual", "kelvin" -> ManualKelvin
        else -> SplatRoomDerived
      }
    }
  }
}

enum class RoomAcousticPreset(val wire: String) {
  Off("Off"),
  IntimateDesk("IntimateDesk"),
  CozyBedroom("CozyBedroom"),
  CafeLounge("CafeLounge"),
  OpenHall("OpenHall"),
  SplatAutoDerived("SplatAutoDerived");

  companion object {
    fun parse(raw: String?): RoomAcousticPreset {
      val n = raw?.trim()?.replace("_", "")?.replace("-", "")?.replace(" ", "")?.lowercase() ?: ""
      return when (n) {
        "off", "dry" -> Off
        "intimatedesk", "desk" -> IntimateDesk
        "cozybedroom", "bedroom" -> CozyBedroom
        "cafelounge", "cafe" -> CafeLounge
        "openhall", "hall" -> OpenHall
        else -> SplatAutoDerived
      }
    }
  }
}

data class RoomAcousticProfile(
  val preset: RoomAcousticPreset = RoomAcousticPreset.Off,
  val roomVolumeM3: Float = 18f,
  val rt60Sec: Float = 0.18f,
  val earlyReflectionGain01: Float = 0f,
  val preDelayMs: Float = 4f,
  val highFreqDamping01: Float = 0.5f,
  val wetMix01: Float = 0f,
  val isAsmrClamped: Boolean = false
) {
  val isActive: Boolean get() = preset != RoomAcousticPreset.Off && wetMix01 > 0.001f

  companion object {
    val DRY_OFF = RoomAcousticProfile()
  }
}

data class RealityLockScalarSample(
  val luxNormalized01: Float = 0.5f,
  val rawTintR: Float = 1f,
  val rawTintG: Float = 1f,
  val rawTintB: Float = 1f,
  val kelvin: Float = RealityLockSolver.NEUTRAL_KELVIN,
  val roomVolumeM3: Float = 18f,
  val source: ChameleonLightSource = ChameleonLightSource.AndroidLightSensorLan,
  val utcTimestampMs: Long = 0L
)

@Serializable
data class RealityLockPreferences(
  val schemaVersion: Int = 1,
  val masterEnabled: Boolean = false,
  val chameleonLightSource: String = ChameleonLightSource.AndroidLightSensorLan.wire,
  val chameleonStrength01: Float = 0.75f,
  val manualKelvin: Float = 5200f,
  val acousticsPreset: String = RoomAcousticPreset.SplatAutoDerived.wire,
  val acousticsWetScale01: Float = 0.65f,
  val lanScalarSyncEnabled: Boolean = true,
  val ambientHearthSyncEnabled: Boolean = false,
  val updatedAtUtcMs: Long = 0L
) {
  fun sanitized(): RealityLockPreferences = copy(
    schemaVersion = 1,
    chameleonLightSource = ChameleonLightSource.parse(chameleonLightSource).wire,
    chameleonStrength01 = RealityLockSolver.safeClamp(chameleonStrength01, 0f, 1f, 0.75f),
    manualKelvin = RealityLockSolver.safeClamp(manualKelvin, RealityLockSolver.MIN_KELVIN, RealityLockSolver.MAX_KELVIN, 5200f),
    acousticsPreset = RoomAcousticPreset.parse(acousticsPreset).wire,
    acousticsWetScale01 = RealityLockSolver.safeClamp(acousticsWetScale01, 0f, 1f, 0.65f),
    updatedAtUtcMs = updatedAtUtcMs.coerceAtLeast(0L)
  )
}

data class RealityLockEffectiveState(
  val isActive: Boolean = false,
  val clampedTintR: Float = 1f,
  val clampedTintG: Float = 1f,
  val clampedTintB: Float = 1f,
  val lightWeight01: Float = 0f,
  val luxNormalized01: Float = 0.5f,
  val estimatedKelvin: Float = RealityLockSolver.NEUTRAL_KELVIN,
  val acoustics: RoomAcousticProfile = RoomAcousticProfile.DRY_OFF,
  val activeSource: ChameleonLightSource = ChameleonLightSource.Off,
  val isAsmrSafeClamped: Boolean = false,
  val glassBoxSummary: String = "Reality Lock OFF (default opt-in)."
) {
  companion object {
    val INACTIVE = RealityLockEffectiveState()
  }
}

object RealityLockSolver {
  const val MAX_CEL_SAFE_TINT_DEVIATION = 0.18f // [0.82, 1.18]
  const val MIN_CEL_SAFE_TINT = 0.82f
  const val MAX_CEL_SAFE_TINT = 1.18f
  const val MIN_KELVIN = 2400f
  const val MAX_KELVIN = 9000f
  const val NEUTRAL_KELVIN = 6500f

  const val MIN_ROOM_VOLUME_M3 = 6.0f
  const val MAX_ROOM_VOLUME_M3 = 600.0f
  const val MAX_NORMAL_WET_MIX_01 = 0.42f

  const val ASMR_MAX_WET_MIX_01 = 0.08f
  const val ASMR_MAX_RT60_SEC = 0.25f
  const val ASMR_MAX_PRE_DELAY_MS = 8.0f
  const val ASMR_MAX_EARLY_REFL_GAIN_01 = 0.14f

  const val MAX_WIRE_PAYLOAD_BYTES = 2048
  const val MAX_LAN_SYNC_COMMANDS_PER_SEC = 5

  private val wireJson = Json { ignoreUnknownKeys = false }
  private val allowedWireKeys = setOf(
    "schemaVersion", "isActive", "luxNorm", "tintR", "tintG", "tintB",
    "kelvin", "roomVolumeM3", "rt60Sec", "wetMix01", "source", "timestampMs"
  )
  private val exactSourceNames = setOf(
    "Off", "SplatRoomDerived", "MonitorBorderAmbient", "AndroidLightSensorLan", "ManualKelvin"
  )

  fun safeClamp(value: Float, min: Float, max: Float, fallback: Float): Float =
    if (value.isFinite()) value.coerceIn(min, max) else fallback

  fun clampExternalTintChannel(v: Float): Float =
    safeClamp(v, MIN_CEL_SAFE_TINT, MAX_CEL_SAFE_TINT, 1f)

  fun kelvinToCelSafeTint(kelvin: Float, strength01: Float = 1f): Triple<Float, Float, Float> {
    val k = safeClamp(kelvin, MIN_KELVIN, MAX_KELVIN, NEUTRAL_KELVIN)
    val temp = k / 100f
    var r: Float
    var g: Float
    var b: Float
    if (temp <= 66f) {
      r = 255f
      g = (99.4708025861 * ln(maxOf(1f, temp).toDouble()) - 161.1195681661).toFloat()
      b = if (temp <= 19f) 0f else (138.5177312231 * ln(maxOf(1f, temp - 10f).toDouble()) - 305.0447927307).toFloat()
    } else {
      r = (329.698727446 * maxOf(1f, temp - 60f).toDouble().pow(-0.1332047592)).toFloat()
      g = (288.1221695283 * maxOf(1f, temp - 60f).toDouble().pow(-0.0755148492)).toFloat()
      b = 255f
    }
    r = (r / 255f).coerceIn(0.05f, 1f)
    g = (g / 255f).coerceIn(0.05f, 1f)
    b = (b / 255f).coerceIn(0.05f, 1f)
    return clampChameleonTint(r, g, b, strength01)
  }

  fun clampChameleonTint(rawR: Float, rawG: Float, rawB: Float, strength01: Float = 1f): Triple<Float, Float, Float> {
    val r = safeClamp(rawR, 0.01f, 4f, 1f)
    val g = safeClamp(rawG, 0.01f, 4f, 1f)
    val b = safeClamp(rawB, 0.01f, 4f, 1f)
    val s = safeClamp(strength01, 0f, 1f, 1f)
    val mean = ((r + g + b) / 3f).let { if (it <= 1e-4f) 1f else it }
    val nr = 1f + ((r / mean) - 1f) * s
    val ng = 1f + ((g / mean) - 1f) * s
    val nb = 1f + ((b / mean) - 1f) * s
    return Triple(clampExternalTintChannel(nr), clampExternalTintChannel(ng), clampExternalTintChannel(nb))
  }

  fun estimateKelvinFromTint(r: Float, g: Float, b: Float): Float {
    val sr = safeClamp(r, 0.1f, 2f, 1f)
    val sb = safeClamp(b, 0.1f, 2f, 1f)
    val warmthBias = (sr - sb) / maxOf(0.2f, sr + sb)
    return (NEUTRAL_KELVIN - warmthBias * 16500f).coerceIn(MIN_KELVIN, MAX_KELVIN)
  }

  fun composeCelSafeTints(
    tintAR: Float, tintAG: Float, tintAB: Float, weightA: Float,
    tintBR: Float, tintBG: Float, tintBB: Float, weightB: Float
  ): Triple<Float, Float, Float> {
    val wa = safeClamp(weightA, 0f, 1f, 0f)
    val wb = safeClamp(weightB, 0f, 1f, 0f)
    val ar = 1f + (clampExternalTintChannel(tintAR) - 1f) * wa
    val ag = 1f + (clampExternalTintChannel(tintAG) - 1f) * wa
    val ab = 1f + (clampExternalTintChannel(tintAB) - 1f) * wa
    val br = 1f + (clampExternalTintChannel(tintBR) - 1f) * wb
    val bg = 1f + (clampExternalTintChannel(tintBG) - 1f) * wb
    val bb = 1f + (clampExternalTintChannel(tintBB) - 1f) * wb
    return Triple(clampExternalTintChannel(ar * br), clampExternalTintChannel(ag * bg), clampExternalTintChannel(ab * bb))
  }

  fun deriveAcousticsFromSplatBounds(
    sizeX: Float,
    sizeY: Float,
    sizeZ: Float,
    absorption01: Float,
    wetScale01: Float,
    isAsmrActive: Boolean
  ): RoomAcousticProfile {
    val dx = safeClamp(sizeX, 1.5f, 30f, 3.6f)
    val dy = safeClamp(sizeY, 1.8f, 12f, 2.7f)
    val dz = safeClamp(sizeZ, 1.5f, 30f, 3.8f)
    val abs = safeClamp(absorption01, 0.1f, 0.95f, 0.55f)
    val wetScale = safeClamp(wetScale01, 0f, 1f, 0.65f)

    val volume = (dx * dy * dz).coerceIn(MIN_ROOM_VOLUME_M3, MAX_ROOM_VOLUME_M3)
    val logRatio = ln((volume / MIN_ROOM_VOLUME_M3).toDouble()).toFloat()
    val rt60 = (0.18f + 0.15f * logRatio * (1.15f - 0.50f * abs)).coerceIn(0.18f, 1.65f)
    val preDelayMs = (4.0f + 3.0f * cbrt(volume.toDouble()).toFloat()).coerceIn(4.0f, 30.0f)
    val earlyGain = (0.18f + 0.22f * (1f - 0.45f * abs)).coerceIn(0.12f, 0.42f)
    val hfDamp = (0.32f + 0.48f * abs).coerceIn(0.20f, 0.88f)
    val wet = ((0.12f + 0.26f * (rt60 / 1.65f)) * wetScale).coerceIn(0f, MAX_NORMAL_WET_MIX_01)

    return applyAsmrSafetyClamp(
      RoomAcousticProfile(RoomAcousticPreset.SplatAutoDerived, volume, rt60, earlyGain, preDelayMs, hfDamp, wet, false),
      isAsmrActive
    )
  }

  fun resolvePresetAcoustics(
    preset: RoomAcousticPreset,
    wetScale01: Float,
    isAsmrActive: Boolean
  ): RoomAcousticProfile {
    val wetScale = safeClamp(wetScale01, 0f, 1f, 0.65f)
    val raw = when (preset) {
      RoomAcousticPreset.Off -> RoomAcousticProfile.DRY_OFF
      RoomAcousticPreset.IntimateDesk -> RoomAcousticProfile(preset, 14f, 0.26f, 0.16f, 6.0f, 0.72f, 0.15f * wetScale, false)
      RoomAcousticPreset.CozyBedroom -> RoomAcousticProfile(preset, 32f, 0.42f, 0.22f, 9.5f, 0.64f, 0.22f * wetScale, false)
      RoomAcousticPreset.CafeLounge -> RoomAcousticProfile(preset, 95f, 0.68f, 0.28f, 14.0f, 0.50f, 0.29f * wetScale, false)
      RoomAcousticPreset.OpenHall -> RoomAcousticProfile(preset, 280f, 1.18f, 0.34f, 21.0f, 0.38f, 0.36f * wetScale, false)
      RoomAcousticPreset.SplatAutoDerived -> RoomAcousticProfile(RoomAcousticPreset.CozyBedroom, 32f, 0.42f, 0.22f, 9.5f, 0.64f, 0.22f * wetScale, false)
    }
    return applyAsmrSafetyClamp(raw, isAsmrActive)
  }

  fun applyAsmrSafetyClamp(raw: RoomAcousticProfile, isAsmrActive: Boolean): RoomAcousticProfile {
    if (raw.preset == RoomAcousticPreset.Off) return RoomAcousticProfile.DRY_OFF
    if (!isAsmrActive) return raw
    return raw.copy(
      rt60Sec = minOf(raw.rt60Sec, ASMR_MAX_RT60_SEC),
      earlyReflectionGain01 = minOf(raw.earlyReflectionGain01, ASMR_MAX_EARLY_REFL_GAIN_01),
      preDelayMs = minOf(raw.preDelayMs, ASMR_MAX_PRE_DELAY_MS),
      highFreqDamping01 = maxOf(raw.highFreqDamping01, 0.75f),
      wetMix01 = minOf(raw.wetMix01, ASMR_MAX_WET_MIX_01),
      isAsmrClamped = true
    )
  }

  fun evaluate(
    prefs: RealityLockPreferences?,
    externalSample: RealityLockScalarSample? = null,
    hasSplatRoom: Boolean = false,
    splatSizeX: Float = 3.8f,
    splatSizeY: Float = 2.8f,
    splatSizeZ: Float = 4.0f,
    splatAmbientRgb: Triple<Float, Float, Float> = Triple(1f, 1f, 1f),
    splatKeyRgb: Triple<Float, Float, Float> = Triple(1f, 1f, 1f),
    splatAbsorption01: Float = 0.55f,
    isAsmrActive: Boolean = false
  ): RealityLockEffectiveState {
    if (prefs == null || !prefs.masterEnabled) return RealityLockEffectiveState.INACTIVE
    val clean = prefs.sanitized()
    val reqSource = ChameleonLightSource.parse(clean.chameleonLightSource)
    val reqAcoustic = RoomAcousticPreset.parse(clean.acousticsPreset)

    var activeSource = reqSource
    var clamped = Triple(1f, 1f, 1f)
    var lightWeight = 0f
    var luxNorm = 0.5f
    var estKelvin = NEUTRAL_KELVIN

    when {
      reqSource == ChameleonLightSource.ManualKelvin -> {
        clamped = kelvinToCelSafeTint(clean.manualKelvin, clean.chameleonStrength01)
        lightWeight = clean.chameleonStrength01
        estKelvin = clean.manualKelvin
      }
      (reqSource == ChameleonLightSource.MonitorBorderAmbient ||
        reqSource == ChameleonLightSource.AndroidLightSensorLan) &&
        externalSample != null &&
        externalSample.source == reqSource -> {
        clamped = clampChameleonTint(externalSample.rawTintR, externalSample.rawTintG, externalSample.rawTintB, clean.chameleonStrength01)
        luxNorm = safeClamp(externalSample.luxNormalized01, 0f, 1f, 0.5f)
        lightWeight = (clean.chameleonStrength01 * (0.45f + 0.55f * luxNorm)).coerceIn(0f, 1f)
        estKelvin = if (externalSample.kelvin in MIN_KELVIN..MAX_KELVIN) externalSample.kelvin
        else estimateKelvinFromTint(clamped.first, clamped.second, clamped.third)
      }
      hasSplatRoom && reqSource != ChameleonLightSource.Off -> {
        activeSource = ChameleonLightSource.SplatRoomDerived
        val r = 0.55f * splatKeyRgb.first + 0.45f * splatAmbientRgb.first
        val g = 0.55f * splatKeyRgb.second + 0.45f * splatAmbientRgb.second
        val b = 0.55f * splatKeyRgb.third + 0.45f * splatAmbientRgb.third
        clamped = clampChameleonTint(r, g, b, clean.chameleonStrength01)
        luxNorm = (0.2126f * r + 0.7152f * g + 0.0722f * b).coerceIn(0.15f, 1f)
        lightWeight = clean.chameleonStrength01 * 0.80f
        estKelvin = estimateKelvinFromTint(clamped.first, clamped.second, clamped.third)
      }
      reqSource != ChameleonLightSource.Off -> {
        clamped = kelvinToCelSafeTint(clean.manualKelvin, clean.chameleonStrength01 * 0.65f)
        lightWeight = clean.chameleonStrength01 * 0.50f
        estKelvin = clean.manualKelvin
      }
    }

    val acoustics = if (reqAcoustic == RoomAcousticPreset.SplatAutoDerived) {
      when {
        hasSplatRoom -> deriveAcousticsFromSplatBounds(
          splatSizeX, splatSizeY, splatSizeZ, splatAbsorption01, clean.acousticsWetScale01, isAsmrActive
        )
        externalSample != null && externalSample.roomVolumeM3 >= MIN_ROOM_VOLUME_M3 -> {
          val side = cbrt(externalSample.roomVolumeM3.toDouble()).toFloat()
          deriveAcousticsFromSplatBounds(
            side, (side * 0.85f).coerceIn(2.2f, 8f), side, 0.55f, clean.acousticsWetScale01, isAsmrActive
          )
        }
        else -> resolvePresetAcoustics(RoomAcousticPreset.IntimateDesk, clean.acousticsWetScale01, isAsmrActive)
      }
    } else {
      resolvePresetAcoustics(reqAcoustic, clean.acousticsWetScale01, isAsmrActive)
    }

    val summary = String.format(
      Locale.US,
      "Reality Lock (%s): %dK tint [%.2f,%.2f,%.2f] | RT60 %.2fs wet %d%%%s",
      activeSource.wire,
      estKelvin.roundToInt(),
      clamped.first, clamped.second, clamped.third,
      acoustics.rt60Sec,
      (acoustics.wetMix01 * 100f).roundToInt(),
      if (acoustics.isAsmrClamped) " (ASMR intimate clamp)" else ""
    )

    return RealityLockEffectiveState(
      isActive = true,
      clampedTintR = clamped.first,
      clampedTintG = clamped.second,
      clampedTintB = clamped.third,
      lightWeight01 = lightWeight,
      luxNormalized01 = luxNorm,
      estimatedKelvin = estKelvin,
      acoustics = acoustics,
      activeSource = activeSource,
      isAsmrSafeClamped = acoustics.isAsmrClamped,
      glassBoxSummary = summary
    )
  }

  fun buildScalarWireJson(state: RealityLockEffectiveState, utcNowMs: Long): String = buildJsonObject {
    put("schemaVersion", JsonPrimitive(1))
    put("isActive", JsonPrimitive(state.isActive))
    put("luxNorm", JsonPrimitive(safeClamp(state.luxNormalized01, 0f, 1f, 0.5f)))
    put("tintR", JsonPrimitive(clampExternalTintChannel(state.clampedTintR)))
    put("tintG", JsonPrimitive(clampExternalTintChannel(state.clampedTintG)))
    put("tintB", JsonPrimitive(clampExternalTintChannel(state.clampedTintB)))
    put("kelvin", JsonPrimitive(safeClamp(state.estimatedKelvin, MIN_KELVIN, MAX_KELVIN, NEUTRAL_KELVIN)))
    put("roomVolumeM3", JsonPrimitive(safeClamp(state.acoustics.roomVolumeM3, MIN_ROOM_VOLUME_M3, MAX_ROOM_VOLUME_M3, 18f)))
    put("rt60Sec", JsonPrimitive(safeClamp(state.acoustics.rt60Sec, 0.12f, 1.65f, 0.26f)))
    put("wetMix01", JsonPrimitive(safeClamp(state.acoustics.wetMix01, 0f, MAX_NORMAL_WET_MIX_01, 0f)))
    put("source", JsonPrimitive(state.activeSource.wire))
    put("timestampMs", JsonPrimitive(utcNowMs.coerceAtLeast(0L)))
  }.toString()

  fun buildViewportStateJson(state: RealityLockEffectiveState): String = buildJsonObject {
    put("active", JsonPrimitive(state.isActive))
    put("r", JsonPrimitive(clampExternalTintChannel(state.clampedTintR)))
    put("g", JsonPrimitive(clampExternalTintChannel(state.clampedTintG)))
    put("b", JsonPrimitive(clampExternalTintChannel(state.clampedTintB)))
    put("weight", JsonPrimitive(safeClamp(state.lightWeight01, 0f, 1f, 0f)))
    put("lux", JsonPrimitive(safeClamp(state.luxNormalized01, 0f, 1f, 0.5f)))
    put("kelvin", JsonPrimitive(safeClamp(state.estimatedKelvin, MIN_KELVIN, MAX_KELVIN, NEUTRAL_KELVIN)))
  }.toString()

  fun parseScalarWireJson(rawJson: String?): Result<RealityLockScalarSample> = runCatching {
    require(!rawJson.isNullOrBlank()) { "Empty Reality Lock wire payload." }
    require(rawJson.toByteArray(Charsets.UTF_8).size <= MAX_WIRE_PAYLOAD_BYTES) {
      "Reality Lock wire payload exceeds 2 KB scalar cap."
    }
    val rootEl = wireJson.parseToJsonElement(rawJson)
    require(rootEl is kotlinx.serialization.json.JsonObject) { "Expected flat JSON object." }
    val obj = rootEl.jsonObject
    for ((k, v) in obj.entries) {
      require(k in allowedWireKeys) { "Rejected non-allowlisted key '$k' in Reality Lock scalar payload." }
      require(v is JsonPrimitive) { "Nested objects/arrays are forbidden in Reality Lock scalar payload." }
    }

    val schemaPrim = obj["schemaVersion"] as? JsonPrimitive
    require(schemaPrim != null && !schemaPrim.isString && schemaPrim.intOrNull == 1) {
      "Unsupported Reality Lock wire schemaVersion."
    }

    fun reqFiniteFloat(key: String): Float {
      val p = obj[key] as? JsonPrimitive
      require(p != null && !p.isString) { "Missing or non-numeric scalar '$key'." }
      val f = p.floatOrNull
      require(f != null && f.isFinite()) { "Non-finite scalar '$key'." }
      return f
    }

    val rawLux = reqFiniteFloat("luxNorm")
    val rawR = reqFiniteFloat("tintR")
    val rawG = reqFiniteFloat("tintG")
    val rawB = reqFiniteFloat("tintB")
    require(rawLux in 0f..1.5f && rawR > 0f && rawR <= 4f && rawG > 0f && rawG <= 4f && rawB > 0f && rawB <= 4f) {
      "Reality Lock light scalars out of valid physical bounds."
    }

    val lux = rawLux.coerceIn(0f, 1f)
    val clamped = clampChameleonTint(rawR, rawG, rawB, 1f)
    val kelvin = if (obj.containsKey("kelvin")) reqFiniteFloat("kelvin").coerceIn(MIN_KELVIN, MAX_KELVIN)
      else estimateKelvinFromTint(clamped.first, clamped.second, clamped.third)
    val vol = if (obj.containsKey("roomVolumeM3")) reqFiniteFloat("roomVolumeM3").coerceIn(MIN_ROOM_VOLUME_M3, MAX_ROOM_VOLUME_M3)
      else 18f
    if (obj.containsKey("rt60Sec")) reqFiniteFloat("rt60Sec")
    if (obj.containsKey("wetMix01")) reqFiniteFloat("wetMix01")

    var src = ChameleonLightSource.AndroidLightSensorLan
    if (obj.containsKey("source")) {
      val sp = obj["source"] as? JsonPrimitive
      require(sp != null && sp.isString && sp.content.length <= 32 && sp.content in exactSourceNames) {
        "Invalid or unknown Reality Lock light source token."
      }
      src = ChameleonLightSource.parse(sp.content)
    }

    val ts = if (obj.containsKey("timestampMs")) {
      val tp = obj["timestampMs"] as? JsonPrimitive
      require(tp != null && !tp.isString) { "Invalid timestampMs." }
      val l = tp.longOrNull
      require(l != null && l >= 0L) { "Negative or malformed timestampMs." }
      l
    } else 0L

    RealityLockScalarSample(
      luxNormalized01 = lux,
      rawTintR = clamped.first,
      rawTintG = clamped.second,
      rawTintB = clamped.third,
      kelvin = kelvin,
      roomVolumeM3 = vol,
      source = if (src == ChameleonLightSource.Off) ChameleonLightSource.AndroidLightSensorLan else src,
      utcTimestampMs = ts
    )
  }
}
