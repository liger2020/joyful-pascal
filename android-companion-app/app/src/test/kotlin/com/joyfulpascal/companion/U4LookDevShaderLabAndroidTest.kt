package com.joyfulpascal.companion

import android.content.SharedPreferences
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.LookDevLabStoreManager
import com.joyfulpascal.companion.data.LookDevShaderLabProfile
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.StudioWorkspaceMode
import com.joyfulpascal.companion.ui.components.UnityCommandEnvelopeBuilder
import java.io.File
import java.security.MessageDigest
import java.util.concurrent.ConcurrentHashMap
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class U4LookDevShaderLabAndroidTest {

  private class InMemoryPrefs : SharedPreferences {
    private val map = ConcurrentHashMap<String, Any>()
    override fun getAll(): MutableMap<String, *> = HashMap(map)
    override fun getString(key: String?, defValue: String?): String? = (key?.let { map[it] } as? String) ?: defValue
    @Suppress("UNCHECKED_CAST")
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? =
      (key?.let { map[it] } as? MutableSet<String>) ?: defValues
    override fun getInt(key: String?, defValue: Int): Int = (key?.let { map[it] } as? Int) ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = (key?.let { map[it] } as? Long) ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = (key?.let { map[it] } as? Float) ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = (key?.let { map[it] } as? Boolean) ?: defValue
    override fun contains(key: String?): Boolean = key != null && map.containsKey(key)
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      private val pending = LinkedHashMap<String, Any?>()
      private var clearAll = false
      override fun putString(key: String?, value: String?) = apply { if (key != null) pending[key] = value }
      override fun putStringSet(key: String?, values: MutableSet<String>?) = apply { if (key != null) pending[key] = values }
      override fun putInt(key: String?, value: Int) = apply { if (key != null) pending[key] = value }
      override fun putLong(key: String?, value: Long) = apply { if (key != null) pending[key] = value }
      override fun putFloat(key: String?, value: Float) = apply { if (key != null) pending[key] = value }
      override fun putBoolean(key: String?, value: Boolean) = apply { if (key != null) pending[key] = value }
      override fun remove(key: String?) = apply { if (key != null) pending[key] = null }
      override fun clear() = apply { clearAll = true }
      override fun commit(): Boolean { apply(); return true }
      override fun apply() {
        if (clearAll) map.clear()
        for ((k, v) in pending) {
          if (v == null) map.remove(k) else map[k] = v
        }
      }
    }
  }

  private fun locateRepoRoot(): File {
    var cur: File? = File(".").absoluteFile
    while (cur != null) {
      if (File(cur, "tests/golden/u4_sdf_microcrease_shaderlab_vectors.json").isFile) return cur
      cur = cur.parentFile
    }
    error("Could not locate repo root from ${File(".").absolutePath}")
  }

  @Test
  fun microDetailEvaluator_matchesAll6GoldenVectors_andRejectsNaN() {
    val root = locateRepoRoot()
    val goldenText = File(root, "tests/golden/u4_sdf_microcrease_shaderlab_vectors.json").readText(Charsets.UTF_8)
    val doc = Json.parseToJsonElement(goldenText).jsonObject
    val cases = doc["micro_detail_formula"]!!.jsonObject["cases"]!!.jsonArray
    assertEquals(6, cases.size)

    for (elem in cases) {
      val obj = elem.jsonObject
      val name = obj["name"]!!.jsonPrimitive.content
      val arkit = obj["arkit"]?.jsonObject?.mapValues { it.value.jsonPrimitive.content.toFloat() } ?: emptyMap()
      val emotions = obj["emotions"]?.jsonObject?.mapValues { it.value.jsonPrimitive.content.toFloat() } ?: emptyMap()
      val micro = obj["micro"]?.jsonObject?.mapValues { it.value.jsonPrimitive.content.toFloat() } ?: emptyMap()
      val expected = obj["expected"]!!.jsonArray.map { it.jsonPrimitive.content.toFloat() }

      val got = LookDevShaderLabProfile.evaluateFaceMicroDetail(arkit, emotions, micro)
      for (i in 0 until 4) {
        assertEquals("Case $name ch[$i]", expected[i], got[i], 1e-4f)
      }
    }

    val bad = LookDevShaderLabProfile.evaluateFaceMicroDetail(
      arkit = mapOf("browDownLeft" to Float.NaN, "mouthSmileLeft" to Float.POSITIVE_INFINITY),
      emotions = mapOf("angry" to Float.NEGATIVE_INFINITY)
    )
    for (i in 0 until 4) {
      assertEquals(0f, bad[i], 1e-6f)
    }
  }

  @Test
  fun shaderLabProfiles_clampSanitize_andBridgeScriptsUseSiblingNamespace() {
    assertEquals(5, LookDevShaderLabProfile.ORDERED_PRESET_IDS.size)

    val sanitized = LookDevShaderLabProfile.sanitize(
      LookDevShaderLabProfile(
        presetId = "invalid_preset",
        sdfSoftness = Float.NaN,
        coralSssStrength = 9f,
        pbrSkinSssStrength = -2f,
        rimIntensityScale = Float.POSITIVE_INFINITY,
        outlineWidthScale = 7f,
        hairAnisoStrength = -1f,
        microCreaseStrength = 9f,
        tearMeniscusBoost = Float.NEGATIVE_INFINITY,
        blushBoost = 5f,
        lumenMirrorTier = "BadTier"
      )
    )
    assertEquals(LookDevShaderLabProfile.PRESET_MIYUKI_CALIBRATED, sanitized.presetId)
    assertEquals(0.030f, sanitized.sdfSoftness, 1e-5f)
    assertEquals(1.0f, sanitized.coralSssStrength, 1e-5f)
    assertEquals(0.0f, sanitized.pbrSkinSssStrength, 1e-5f)
    assertEquals(1.0f, sanitized.rimIntensityScale, 1e-5f)
    assertEquals(2.0f, sanitized.outlineWidthScale, 1e-5f)
    assertEquals(1.5f, sanitized.microCreaseStrength, 1e-5f)
    assertEquals("Auto", sanitized.lumenMirrorTier)

    // Bridge scripts must target sibling window.MiyukiVisualLabBridge (keeping CompanionBridge at 61 methods)
    val applyJs = MiyukiBridgeScriptBuilder.buildApplyLookDevProfile("""{"presetId":"WarmGolden"}""")
    assertTrue(applyJs.contains("window.MiyukiVisualLabBridge"))
    assertFalse(applyJs.contains("window.CompanionBridge"))

    val xssJs = MiyukiBridgeScriptBuilder.buildApplyLookDevProfile("""{"presetId":"<script>alert(1)</script>"}""")
    assertFalse(xssJs.contains("<script>"))

    val resetJs = MiyukiBridgeScriptBuilder.buildResetLookDevProfile()
    assertTrue(resetJs.contains("window.MiyukiVisualLabBridge"))

    val rebakeJs = MiyukiBridgeScriptBuilder.buildRebakeFaceSdf(true)
    assertTrue(rebakeJs.contains("window.MiyukiVisualLabBridge"))

    val unityEnv = UnityCommandEnvelopeBuilder.buildApplyLookDevProfile("""{"presetId":"CelCrisp"}""")
    assertTrue(unityEnv.contains("\"cmd\":\"applyLookDevProfile\""))
  }

  @Test
  fun u4ArchitecturalAndAssetLocksRemainIntact() {
    val root = locateRepoRoot()

    // 1. lookDevLab.js registered in ViewerTestBundle.MODULE_ORDER
    assertTrue(ViewerTestBundle.MODULE_ORDER.contains("lookDevLab.js"))

    // 2. Android locked VRM SHA-256 & exact 5 model files
    val modelsDir = File(root, "android-companion-app/app/src/main/assets/models")
    val modelFiles = modelsDir.listFiles()?.filter { it.isFile } ?: emptyList()
    assertEquals(5, modelFiles.size)
    val vrmBytes = File(modelsDir, "shiba_miyuki.vrm").readBytes()
    val sha = MessageDigest.getInstance("SHA-256").digest(vrmBytes).joinToString("") { "%02X".format(it) }
    assertEquals("2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF", sha)

    // 3. MainScreenViewModel.kt strictly < 1,350 lines
    val vmFile = File(root, "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
    val vmLines = vmFile.readLines(Charsets.UTF_8).size
    assertTrue("MainScreenViewModel.kt lines=$vmLines must stay < 1350", vmLines < 1350)

    // 4. CompanionSettings exact 24 fields
    assertEquals(24, CompanionSettings.serializer().descriptor.elementsCount)

    // 5. StudioWorkspaceMode locked to 3 modes x 3 tabs = 9 tabs (0..8)
    assertEquals(3, StudioWorkspaceMode.entries.size)
    assertEquals((0..8).toSet(), StudioWorkspaceMode.entries.flatMap { it.tabs }.map { it.tabIndex }.toSet())
  }

  @Test
  fun lookDevLabStoreManager_enforcesFailClosedEncryptionAndCorruptRecovery() {
    val prefs = InMemoryPrefs()
    val crypto = CryptoManager(context = null)
    val json = Json { encodeDefaults = true; ignoreUnknownKeys = true }
    val mgr = LookDevLabStoreManager(prefs, json, crypto, Any())

    val saved = mgr.saveProfile(LookDevShaderLabProfile.createPreset(LookDevShaderLabProfile.PRESET_WARM_GOLDEN))
    assertEquals(LookDevShaderLabProfile.PRESET_WARM_GOLDEN, saved.presetId)
    val storedRaw = prefs.getString(LookDevLabStoreManager.KEY_LOOKDEV_LAB_ENCRYPTED, null)
    assertTrue("Expected encrypted payload stored in prefs", storedRaw != null && crypto.isEncrypted(storedRaw))
    assertFalse("Must not store plaintext presetId", storedRaw!!.contains("WarmGolden"))

    val reloaded = mgr.loadProfile()
    assertEquals(LookDevShaderLabProfile.PRESET_WARM_GOLDEN, reloaded.presetId)
    assertEquals(0.68f, reloaded.coralSssStrength, 1e-4f)

    // Fail-closed: when encryptFn returns null, MUST throw and MUST NOT write plaintext
    val failPrefs = InMemoryPrefs()
    val failingMgr = LookDevLabStoreManager(failPrefs, json, crypto, Any(), encryptFn = { null })
    assertThrows(IllegalStateException::class.java) {
      failingMgr.saveProfile(LookDevShaderLabProfile.createPreset(LookDevShaderLabProfile.PRESET_MIDNIGHT_NEON))
    }
    assertFalse(failPrefs.contains(LookDevLabStoreManager.KEY_LOOKDEV_LAB_ENCRYPTED))

    // Corrupted ciphertext recovers cleanly to calibrated defaults
    prefs.edit().putString(LookDevLabStoreManager.KEY_LOOKDEV_LAB_ENCRYPTED, "corrupted_not_valid_json").apply()
    val recovered = mgr.loadProfile()
    assertEquals(LookDevShaderLabProfile.PRESET_MIYUKI_CALIBRATED, recovered.presetId)
  }
}
