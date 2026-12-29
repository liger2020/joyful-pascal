package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import androidx.core.content.edit
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Non-destructive Dual-Style Shader Lab profile (Round 2 / #25 U4) stored in a dedicated
 * encrypted SharedPreferences key so [CompanionSettings] remains strictly locked at 24 fields.
 */
@Serializable
data class LookDevShaderLabProfile(
  val presetId: String = PRESET_MIYUKI_CALIBRATED,
  val sdfSoftness: Float = 0.030f,
  val coralSssStrength: Float = 0.40f,
  val pbrSkinSssStrength: Float = 0.44f,
  val rimIntensityScale: Float = 1.00f,
  val outlineWidthScale: Float = 1.00f,
  val hairAnisoStrength: Float = 1.00f,
  val microCreaseStrength: Float = 0.45f,
  val tearMeniscusBoost: Float = 0.35f,
  val blushBoost: Float = 0.25f,
  val lumenMirrorTier: String = "Auto"
) {
  companion object {
    const val PRESET_MIYUKI_CALIBRATED = "MiyukiCalibrated"
    const val PRESET_CEL_CRISP = "CelCrisp"
    const val PRESET_PORCELAIN_EDITORIAL = "PorcelainEditorial"
    const val PRESET_WARM_GOLDEN = "WarmGolden"
    const val PRESET_MIDNIGHT_NEON = "MidnightNeon"
    const val PRESET_CUSTOM = "Custom"

    val ORDERED_PRESET_IDS: List<String> = listOf(
      PRESET_MIYUKI_CALIBRATED,
      PRESET_CEL_CRISP,
      PRESET_PORCELAIN_EDITORIAL,
      PRESET_WARM_GOLDEN,
      PRESET_MIDNIGHT_NEON
    )

    private val VALID_LUMEN_TIERS = setOf("Auto", "Ultra12Gb", "Balanced8Gb", "Compact6Gb", "EcoOff")

    fun createCalibratedDefault(): LookDevShaderLabProfile = LookDevShaderLabProfile()

    fun createPreset(presetId: String): LookDevShaderLabProfile = when (normalizePresetId(presetId)) {
      PRESET_CEL_CRISP -> LookDevShaderLabProfile(
        presetId = PRESET_CEL_CRISP,
        sdfSoftness = 0.012f,
        coralSssStrength = 0.26f,
        pbrSkinSssStrength = 0.32f,
        rimIntensityScale = 1.18f,
        outlineWidthScale = 1.25f,
        hairAnisoStrength = 1.15f,
        microCreaseStrength = 0.35f,
        tearMeniscusBoost = 0.40f,
        blushBoost = 0.28f
      )
      PRESET_PORCELAIN_EDITORIAL -> LookDevShaderLabProfile(
        presetId = PRESET_PORCELAIN_EDITORIAL,
        sdfSoftness = 0.055f,
        coralSssStrength = 0.56f,
        pbrSkinSssStrength = 0.62f,
        rimIntensityScale = 0.92f,
        outlineWidthScale = 0.78f,
        hairAnisoStrength = 1.32f,
        microCreaseStrength = 0.55f,
        tearMeniscusBoost = 0.52f,
        blushBoost = 0.34f
      )
      PRESET_WARM_GOLDEN -> LookDevShaderLabProfile(
        presetId = PRESET_WARM_GOLDEN,
        sdfSoftness = 0.044f,
        coralSssStrength = 0.68f,
        pbrSkinSssStrength = 0.58f,
        rimIntensityScale = 1.28f,
        outlineWidthScale = 0.92f,
        hairAnisoStrength = 1.22f,
        microCreaseStrength = 0.48f,
        tearMeniscusBoost = 0.44f,
        blushBoost = 0.42f
      )
      PRESET_MIDNIGHT_NEON -> LookDevShaderLabProfile(
        presetId = PRESET_MIDNIGHT_NEON,
        sdfSoftness = 0.022f,
        coralSssStrength = 0.34f,
        pbrSkinSssStrength = 0.48f,
        rimIntensityScale = 1.62f,
        outlineWidthScale = 1.12f,
        hairAnisoStrength = 1.48f,
        microCreaseStrength = 0.52f,
        tearMeniscusBoost = 0.68f,
        blushBoost = 0.30f
      )
      else -> createCalibratedDefault()
    }

    fun normalizePresetId(raw: String?): String {
      val t = raw?.trim().orEmpty()
      if (t.equals(PRESET_CUSTOM, ignoreCase = true)) return PRESET_CUSTOM
      return ORDERED_PRESET_IDS.firstOrNull { it.equals(t, ignoreCase = true) } ?: PRESET_MIYUKI_CALIBRATED
    }

    fun normalizeLumenTier(raw: String?): String {
      val t = raw?.trim().orEmpty()
      return VALID_LUMEN_TIERS.firstOrNull { it.equals(t, ignoreCase = true) } ?: "Auto"
    }

    fun displayLabel(presetId: String): String = when (normalizePresetId(presetId)) {
      PRESET_CEL_CRISP -> "Cel Crisp"
      PRESET_PORCELAIN_EDITORIAL -> "Porcelain"
      PRESET_WARM_GOLDEN -> "Warm Gold"
      PRESET_MIDNIGHT_NEON -> "Midnight"
      PRESET_CUSTOM -> "Custom"
      else -> "Calibrated"
    }

    fun sanitize(input: LookDevShaderLabProfile): LookDevShaderLabProfile {
      val def = createCalibratedDefault()
      return LookDevShaderLabProfile(
        presetId = normalizePresetId(input.presetId),
        sdfSoftness = safeClamp(input.sdfSoftness, 0.005f, 0.12f, def.sdfSoftness),
        coralSssStrength = safeClamp(input.coralSssStrength, 0.0f, 1.0f, def.coralSssStrength),
        pbrSkinSssStrength = safeClamp(input.pbrSkinSssStrength, 0.0f, 1.0f, def.pbrSkinSssStrength),
        rimIntensityScale = safeClamp(input.rimIntensityScale, 0.0f, 2.0f, def.rimIntensityScale),
        outlineWidthScale = safeClamp(input.outlineWidthScale, 0.0f, 2.0f, def.outlineWidthScale),
        hairAnisoStrength = safeClamp(input.hairAnisoStrength, 0.0f, 2.0f, def.hairAnisoStrength),
        microCreaseStrength = safeClamp(input.microCreaseStrength, 0.0f, 1.5f, def.microCreaseStrength),
        tearMeniscusBoost = safeClamp(input.tearMeniscusBoost, 0.0f, 1.5f, def.tearMeniscusBoost),
        blushBoost = safeClamp(input.blushBoost, 0.0f, 1.5f, def.blushBoost),
        lumenMirrorTier = normalizeLumenTier(input.lumenMirrorTier)
      )
    }

    /**
     * Pure deterministic ARKit-52 micro-detail evaluator matching
     * tests/golden/u4_sdf_microcrease_shaderlab_vectors.json.
     */
    fun evaluateFaceMicroDetail(
      arkit: Map<String, Float> = emptyMap(),
      emotions: Map<String, Float> = emptyMap(),
      micro: Map<String, Float> = emptyMap()
    ): FloatArray {
      fun a(k: String): Float = safe01(arkit[k] ?: 0f)
      fun e(k: String): Float = safe01(emotions[k] ?: 0f)
      fun m(k: String): Float = safe01(micro[k] ?: 0f)

      val browDown = 0.5f * (a("browDownLeft") + a("browDownRight"))
      val noseSneer = 0.5f * (a("noseSneerLeft") + a("noseSneerRight"))
      val smileAvg = 0.5f * (a("mouthSmileLeft") + a("mouthSmileRight"))
      val cheekSquint = 0.5f * (a("cheekSquintLeft") + a("cheekSquintRight"))
      val eyeSquint = 0.5f * (a("eyeSquintLeft") + a("eyeSquintRight"))
      val eyeWide = 0.5f * (a("eyeWideLeft") + a("eyeWideRight"))
      val browInnerUp = a("browInnerUp")
      val cheekPuff = a("cheekPuff")

      val happy = e("happy")
      val angry = e("angry")
      val sad = e("sad")
      val surprised = e("surprised")

      val cheekBlushMicro = m("cheekBlush")
      val softCatSmile = m("softCatSmile")

      val browFurrow = safe01(0.70f * browDown + 0.35f * noseSneer + 0.55f * angry + 0.25f * sad * (1.0f - smileAvg))
      val smileDimple = safe01(0.65f * smileAvg + 0.35f * cheekSquint + 0.45f * happy + 0.30f * softCatSmile)
      val cheekBlush = safe01(0.85f * cheekBlushMicro + 0.30f * cheekSquint + 0.22f * happy + 0.15f * angry + 0.20f * cheekPuff)
      val tearMeniscus = safe01(0.55f * sad + 0.35f * browInnerUp + 0.25f * eyeSquint + 0.20f * happy * cheekSquint + 0.18f * eyeWide * surprised)
      return floatArrayOf(browFurrow, smileDimple, cheekBlush, tearMeniscus)
    }

    private fun safe01(v: Float): Float = if (v.isFinite()) v.coerceIn(0f, 1f) else 0f
    private fun safeClamp(v: Float, lo: Float, hi: Float, fallback: Float): Float =
      if (v.isFinite()) v.coerceIn(lo, hi) else fallback
  }
}

/**
 * Fail-closed AES-256-GCM encrypted store for [LookDevShaderLabProfile].
 */
internal class LookDevLabStoreManager(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any,
  private val encryptFn: (String) -> String? = cryptoManager::encryptOrNull
) {

  companion object {
    private const val TAG = "LookDevLabStoreManager"
    const val KEY_LOOKDEV_LAB_ENCRYPTED = "lookdev_shader_lab_encrypted"
  }

  fun loadProfile(): LookDevShaderLabProfile = synchronized(repoLock) {
    val encrypted = prefs.getString(KEY_LOOKDEV_LAB_ENCRYPTED, null)
      ?: return@synchronized LookDevShaderLabProfile.createCalibratedDefault()
    runCatching {
      val decrypted = cryptoManager.decrypt(encrypted)
      if (cryptoManager.isEncrypted(decrypted) || decrypted.isBlank()) {
        LookDevShaderLabProfile.createCalibratedDefault()
      } else {
        LookDevShaderLabProfile.sanitize(json.decodeFromString<LookDevShaderLabProfile>(decrypted))
      }
    }.getOrElse { e ->
      safeRepoLogW(TAG, "Failed decoding LookDevShaderLabProfile; returning defaults", e)
      LookDevShaderLabProfile.createCalibratedDefault()
    }
  }

  fun saveProfile(profile: LookDevShaderLabProfile): LookDevShaderLabProfile = synchronized(repoLock) {
    val safe = LookDevShaderLabProfile.sanitize(profile)
    val encrypted = encryptFn(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for LookDevShaderLabProfile; refusing plaintext write.")
    prefs.edit { putString(KEY_LOOKDEV_LAB_ENCRYPTED, encrypted) }
    safe
  }
}
