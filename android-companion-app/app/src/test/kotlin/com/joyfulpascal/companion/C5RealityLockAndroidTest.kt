package com.joyfulpascal.companion

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.ChameleonLightSource
import com.joyfulpascal.companion.ai.RealityLockPreferences
import com.joyfulpascal.companion.ai.RealityLockScalarSample
import com.joyfulpascal.companion.ai.RealityLockSolver
import com.joyfulpascal.companion.ai.RoomAcousticPreset
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.RealityLockStoreManager
import com.joyfulpascal.companion.sync.LanMeshProtocol
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.UnityCommandEnvelopeBuilder
import com.joyfulpascal.companion.data.SoundscapeSettings
import com.joyfulpascal.companion.voice.SoundscapePcmSynthesizer
import java.io.File
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.float
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class C5RealityLockAndroidTest {
  private val json = Json { ignoreUnknownKeys = true }

  private fun locateRepoRoot(): File {
    var cur: File? = File(System.getProperty("user.dir") ?: ".").absoluteFile
    repeat(6) {
      val dir = cur
      if (dir != null && File(dir, "tests/golden/c5_reality_lock_vectors.json").exists()) return dir
      cur = dir?.parentFile
    }
    return File(".").absoluteFile
  }

  @Test
  fun goldenVectors_kelvinClampAcousticsAndWireRejection_match1to1() {
    val root = locateRepoRoot()
    val doc = json.parseToJsonElement(
      File(root, "tests/golden/c5_reality_lock_vectors.json").readText(Charsets.UTF_8)
    ).jsonObject

    doc["kelvinTintCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val (r, g, b) = RealityLockSolver.kelvinToCelSafeTint(
        c["kelvin"]!!.jsonPrimitive.float,
        c["strength"]!!.jsonPrimitive.float
      )
      assertEquals("R ${c["id"]}", c["expectedR"]!!.jsonPrimitive.float, r, 2e-3f)
      assertEquals("G ${c["id"]}", c["expectedG"]!!.jsonPrimitive.float, g, 2e-3f)
      assertEquals("B ${c["id"]}", c["expectedB"]!!.jsonPrimitive.float, b, 2e-3f)
      assertTrue(r in 0.82f..1.18f && g in 0.82f..1.18f && b in 0.82f..1.18f)
    }

    doc["chameleonClampCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val (r, g, b) = RealityLockSolver.clampChameleonTint(
        c["rawR"]!!.jsonPrimitive.float,
        c["rawG"]!!.jsonPrimitive.float,
        c["rawB"]!!.jsonPrimitive.float,
        c["strength"]!!.jsonPrimitive.float
      )
      assertEquals("ClampR ${c["id"]}", c["expectedR"]!!.jsonPrimitive.float, r, 2e-3f)
      assertEquals("ClampG ${c["id"]}", c["expectedG"]!!.jsonPrimitive.float, g, 2e-3f)
      assertEquals("ClampB ${c["id"]}", c["expectedB"]!!.jsonPrimitive.float, b, 2e-3f)
    }

    doc["splatAcousticsCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val prof = RealityLockSolver.deriveAcousticsFromSplatBounds(
        c["sizeX"]!!.jsonPrimitive.float,
        c["sizeY"]!!.jsonPrimitive.float,
        c["sizeZ"]!!.jsonPrimitive.float,
        c["absorption"]!!.jsonPrimitive.float,
        c["wetScale"]!!.jsonPrimitive.float,
        c["isAsmr"]!!.jsonPrimitive.boolean
      )
      assertEquals("Vol ${c["id"]}", c["expectedVolumeM3"]!!.jsonPrimitive.float, prof.roomVolumeM3, 1e-2f)
      assertEquals("RT60 ${c["id"]}", c["expectedRt60Sec"]!!.jsonPrimitive.float, prof.rt60Sec, 2e-3f)
      assertEquals("PreDelay ${c["id"]}", c["expectedPreDelayMs"]!!.jsonPrimitive.float, prof.preDelayMs, 5e-2f)
      assertEquals("Wet ${c["id"]}", c["expectedWetMix01"]!!.jsonPrimitive.float, prof.wetMix01, 2e-3f)
      assertEquals("ASMR ${c["id"]}", c["expectedAsmrClamped"]!!.jsonPrimitive.boolean, prof.isAsmrClamped)
    }

    doc["wireRejectCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val res = RealityLockSolver.parseScalarWireJson(c["json"]!!.jsonPrimitive.content)
      assertTrue("Case ${c["id"]} must be rejected", res.isFailure)
    }

    // Valid wire round-trip
    val eff = RealityLockSolver.evaluate(
      prefs = RealityLockPreferences(
        masterEnabled = true,
        chameleonLightSource = ChameleonLightSource.ManualKelvin.wire,
        manualKelvin = 3200f,
        acousticsPreset = RoomAcousticPreset.CafeLounge.wire
      ),
      isAsmrActive = false
    )
    val wire = RealityLockSolver.buildScalarWireJson(eff, 1_735_660_000_000L)
    assertTrue(wire.toByteArray(Charsets.UTF_8).size <= RealityLockSolver.MAX_WIRE_PAYLOAD_BYTES)
    val parsed = RealityLockSolver.parseScalarWireJson(wire).getOrThrow()
    assertTrue(parsed.rawTintR in 0.82f..1.18f)
    assertTrue(parsed.rawTintB in 0.82f..1.18f)

    // Layered tint composition stays strictly inside [0.82, 1.18]
    val (cr, cg, cb) = RealityLockSolver.composeCelSafeTints(1.18f, 1.0f, 0.82f, 1.0f, 1.18f, 1.0f, 0.82f, 1.0f)
    assertTrue(cr in 0.82f..1.18f && cg in 0.82f..1.18f && cb in 0.82f..1.18f)
  }

  @Test
  fun bridgeSanitization_soundscapeAcoustics_andViewModelCeiling_remainLocked() {
    val js = MiyukiBridgeScriptBuilder.buildSetRealityLockState("""{"active":true,"r":1.10,"g":1.0,"b":0.90,"weight":0.8}""")
    assertTrue(js.contains("MiyukiRealityLockBridge.setRealityLockState"))
    val injected = MiyukiBridgeScriptBuilder.sanitizeRealityLockStateJson("""<script>alert(1)</script>""")
    assertEquals("""{"active":false}""", injected)

    val env = UnityCommandEnvelopeBuilder.buildSetRealityLockState("""{"active":true,"r":1.05,"g":1.0,"b":0.95,"weight":0.7}""")
    assertTrue(env.contains("setRealityLockState"))
    assertEquals("REALITY_LOCK_SYNC_REQ", LanMeshProtocol.KIND_REALITY_LOCK_SYNC_REQ)
    assertEquals(2048, LanMeshProtocol.MAX_REALITY_LOCK_JSON_BYTES)

    // Soundscape pure-Kotlin room acoustics alters wet frame deterministically without clipping
    val dryBuf = ShortArray(1024)
    val wetBuf = ShortArray(1024)
    val s = SoundscapeSettings(isPlaying = true, masterVolume = 0.7f)
    val prof = RealityLockSolver.resolvePresetAcoustics(RoomAcousticPreset.OpenHall, 1.0f, isAsmrActive = false)
    SoundscapePcmSynthesizer.synthesizeFrame(dryBuf, s, targetDucking = false, state = SoundscapePcmSynthesizer.SynthState())
    SoundscapePcmSynthesizer.synthesizeFrame(wetBuf, s, targetDucking = false, state = SoundscapePcmSynthesizer.SynthState(), roomAcoustics = prof)
    assertTrue("Room acoustics must modify PCM frame", (0 until 1024).any { dryBuf[it] != wetBuf[it] })

    val vmFile = File(locateRepoRoot(), "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
    val vmLines = vmFile.readLines().size
    assertTrue("MainScreenViewModel.kt ($vmLines lines) must stay < 1350", vmLines < 1350)
  }

  @Test
  fun realityLockStoreManager_enforcesFailClosedEncryptionAndCorruptRefusal() {
    val backing = LinkedHashMap<String, String?>()
    val fakePrefs = object : SharedPreferences {
      override fun getAll(): MutableMap<String, *> = HashMap(backing)
      override fun getString(key: String?, defValue: String?): String? = backing[key] ?: defValue
      override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? = defValues
      override fun getInt(key: String?, defValue: Int): Int = defValue
      override fun getLong(key: String?, defValue: Long): Long = defValue
      override fun getFloat(key: String?, defValue: Float): Float = defValue
      override fun getBoolean(key: String?, defValue: Boolean): Boolean = defValue
      override fun contains(key: String?): Boolean = backing.containsKey(key)
      override fun registerOnSharedPreferenceChangeListener(l: SharedPreferences.OnSharedPreferenceChangeListener?) {}
      override fun unregisterOnSharedPreferenceChangeListener(l: SharedPreferences.OnSharedPreferenceChangeListener?) {}
      override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
        override fun putString(key: String?, value: String?): SharedPreferences.Editor { backing[key!!] = value; return this }
        override fun putStringSet(k: String?, v: MutableSet<String>?): SharedPreferences.Editor = this
        override fun putInt(k: String?, v: Int): SharedPreferences.Editor = this
        override fun putLong(k: String?, v: Long): SharedPreferences.Editor = this
        override fun putFloat(k: String?, v: Float): SharedPreferences.Editor = this
        override fun putBoolean(k: String?, v: Boolean): SharedPreferences.Editor = this
        override fun remove(k: String?): SharedPreferences.Editor { backing.remove(k); return this }
        override fun clear(): SharedPreferences.Editor { backing.clear(); return this }
        override fun commit(): Boolean = true
        override fun apply() {}
      }
    }

    val crypto = CryptoManager(null)
    val store = RealityLockStoreManager(
      prefs = fakePrefs,
      json = json,
      cryptoManager = crypto,
      repoLock = Any(),
      encryptFn = { plain -> "${CryptoManager.ENCRYPTION_PREFIX}rev_${plain.reversed()}" },
      decryptFn = { raw ->
        if (raw.startsWith("${CryptoManager.ENCRYPTION_PREFIX}rev_")) raw.removePrefix("${CryptoManager.ENCRYPTION_PREFIX}rev_").reversed() else null
      }
    )

    val saved = store.savePreferences(RealityLockPreferences(masterEnabled = true, manualKelvin = 3800f))
    assertTrue(saved.masterEnabled)
    val storedRaw = backing[RealityLockStoreManager.KEY_REALITY_LOCK_PREFS]!!
    assertTrue(storedRaw.startsWith(CryptoManager.ENCRYPTION_PREFIX))
    val loaded = store.loadPreferences()
    assertTrue(loaded.masterEnabled)
    assertEquals(3800f, loaded.manualKelvin, 1e-2f)

    // Corrupt ciphertext -> fail-closed load default + refuse overwrite!
    backing[RealityLockStoreManager.KEY_REALITY_LOCK_PREFS] = "${CryptoManager.ENCRYPTION_PREFIX}corrupt_bytes"
    assertFalse(store.loadPreferences().masterEnabled)
    var threw = false
    try {
      store.savePreferences(RealityLockPreferences(masterEnabled = true))
    } catch (_: IllegalStateException) {
      threw = true
    }
    assertTrue("Corrupt existing entry must refuse overwrite", threw)

    // Unencrypted plaintext -> fail-closed refuse overwrite!
    backing[RealityLockStoreManager.KEY_REALITY_LOCK_PREFS] = """{"masterEnabled":true}"""
    assertFalse(store.loadPreferences().masterEnabled)
    var threwPlain = false
    try {
      store.savePreferences(RealityLockPreferences(masterEnabled = true))
    } catch (_: IllegalStateException) {
      threwPlain = true
    }
    assertTrue("Unencrypted existing entry must refuse overwrite", threwPlain)
  }
}
