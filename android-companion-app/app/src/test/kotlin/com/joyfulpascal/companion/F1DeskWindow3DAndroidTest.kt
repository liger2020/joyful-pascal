package com.joyfulpascal.companion

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.DeskWindow3DEngine
import com.joyfulpascal.companion.ai.DeskWindow3DMode
import com.joyfulpascal.companion.ai.DeskWindow3DPreferences
import com.joyfulpascal.companion.ai.DeskWindowInputSource
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DeskWindow3DStoreManager
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.UnityCommandEnvelopeBuilder
import java.io.File
import kotlin.math.abs
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.double
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class F1DeskWindow3DAndroidTest {
  private val json = Json { ignoreUnknownKeys = true }

  private fun locateGoldenFile(): File {
    val candidates = listOf(
      File("../tests/golden/f1_desk_window_3d_vectors.json"),
      File("tests/golden/f1_desk_window_3d_vectors.json"),
      File("../../tests/golden/f1_desk_window_3d_vectors.json")
    )
    return candidates.firstOrNull { it.exists() }
      ?: error("Could not locate tests/golden/f1_desk_window_3d_vectors.json from ${File(".").absolutePath}")
  }

  @Test
  fun goldenVectors_matchKotlinKooimaAndComfortStereoExactParity() {
    val doc = json.parseToJsonElement(locateGoldenFile().readText()).jsonObject
    val frustumCases = doc["frustumCases"]!!.jsonArray
    assertTrue(frustumCases.size >= 5)

    for (elem in frustumCases) {
      val c = elem.jsonObject
      val name = c["name"]!!.jsonPrimitive.content
      val inp = c["input"]!!.jsonObject
      val exp = c["expected"]!!.jsonObject

      val got = DeskWindow3DEngine.solveOffAxisFrustum(
        headOffsetXMeters = inp["dx"]!!.jsonPrimitive.double.toFloat(),
        headOffsetYMeters = inp["dy"]!!.jsonPrimitive.double.toFloat(),
        eyeDistanceMeters = inp["dz"]!!.jsonPrimitive.double.toFloat(),
        baseFovDeg = inp["fovDeg"]!!.jsonPrimitive.double.toFloat(),
        aspect = inp["aspect"]!!.jsonPrimitive.double.toFloat(),
        nearClip = inp["near"]!!.jsonPrimitive.double.toFloat(),
        farClip = inp["far"]!!.jsonPrimitive.double.toFloat(),
        convergenceDistanceMeters = inp["convDist"]!!.jsonPrimitive.double.toFloat()
      )

      assertTrue(name, got.isActive)
      assertTrue(name, got.left < got.right)
      assertTrue(name, got.bottom < got.top)
      assertEquals("$name.left", exp["left"]!!.jsonPrimitive.double.toFloat(), got.left, 1e-4f)
      assertEquals("$name.right", exp["right"]!!.jsonPrimitive.double.toFloat(), got.right, 1e-4f)
      assertEquals("$name.bottom", exp["bottom"]!!.jsonPrimitive.double.toFloat(), got.bottom, 1e-4f)
      assertEquals("$name.top", exp["top"]!!.jsonPrimitive.double.toFloat(), got.top, 1e-4f)
      assertEquals("$name.eyeOffsetX", exp["eyeOffsetX"]!!.jsonPrimitive.double.toFloat(), got.eyeOffsetX, 1e-4f)
      assertEquals("$name.eyeOffsetY", exp["eyeOffsetY"]!!.jsonPrimitive.double.toFloat(), got.eyeOffsetY, 1e-4f)
      assertEquals("$name.eyeOffsetZ", exp["eyeOffsetZ"]!!.jsonPrimitive.double.toFloat(), got.eyeOffsetZ, 1e-4f)
    }

    val stereoCases = doc["stereoCases"]!!.jsonArray
    for (elem in stereoCases) {
      val c = elem.jsonObject
      val name = c["name"]!!.jsonPrimitive.content
      val inp = c["input"]!!.jsonObject
      val exp = c["expected"]!!.jsonObject

      val pair = DeskWindow3DEngine.solveStereoPair(
        headOffsetXMeters = inp["dx"]!!.jsonPrimitive.double.toFloat(),
        headOffsetYMeters = inp["dy"]!!.jsonPrimitive.double.toFloat(),
        eyeDistanceMeters = inp["dz"]!!.jsonPrimitive.double.toFloat(),
        requestedIpdMeters = inp["requestedIpdMeters"]!!.jsonPrimitive.double.toFloat(),
        baseFovDeg = inp["fovDeg"]!!.jsonPrimitive.double.toFloat(),
        aspect = inp["aspect"]!!.jsonPrimitive.double.toFloat(),
        nearClip = inp["near"]!!.jsonPrimitive.double.toFloat(),
        farClip = inp["far"]!!.jsonPrimitive.double.toFloat(),
        convergenceDistanceMeters = inp["convDist"]!!.jsonPrimitive.double.toFloat()
      )

      assertTrue(name, pair.clampedPhysicalIpdMeters in 0.025f..0.065f)
      assertTrue(name, pair.disparityScreenFraction <= 0.02501f)
      assertEquals("$name.ipd", exp["clampedPhysicalIpdMeters"]!!.jsonPrimitive.double.toFloat(), pair.clampedPhysicalIpdMeters, 1e-4f)
      assertEquals("$name.disp", exp["disparityScreenFraction"]!!.jsonPrimitive.double.toFloat(), pair.disparityScreenFraction, 1e-4f)
      assertEquals("$name.clamped", exp["isDisparityClamped"]!!.jsonPrimitive.boolean, pair.isDisparityClamped)
    }
  }

  @Test
  fun solver_clampsNaNAndRecenterCalibratesNeutralTilt() {
    val nanRes = DeskWindow3DEngine.solveOffAxisFrustum(
      Float.NaN, Float.POSITIVE_INFINITY, Float.NEGATIVE_INFINITY,
      Float.NaN, 0f, -2f, Float.NaN, Float.NaN
    )
    assertTrue(nanRes.left.isFinite() && nanRes.right.isFinite())
    assertTrue(nanRes.left < nanRes.right)
    assertTrue(nanRes.bottom < nanRes.top)

    val tiltNeutral = DeskWindow3DEngine.solvePhoneTiltHeadPose(
      tiltX = 0.32f,
      tiltY = -0.18f,
      neutralTiltX = 0.32f,
      neutralTiltY = -0.18f
    )
    assertTrue(abs(tiltNeutral.x) < 1e-5f)
    assertTrue(abs(tiltNeutral.y) < 1e-5f)
  }

  @Test
  fun storeManager_isFailClosedAndRoundTripsEncryptedPrefs() {
    val map = mutableMapOf<String, String?>()
    val fakePrefs = FakeStringSharedPreferences(map)
    val crypto = CryptoManager()
    val lock = Any()
    val store = DeskWindow3DStoreManager(
      prefs = fakePrefs,
      json = json,
      cryptoManager = crypto,
      repoLock = lock,
      encryptFn = { "${CryptoManager.ENCRYPTION_PREFIX}$it" },
      decryptFn = { raw ->
        if (raw.startsWith(CryptoManager.ENCRYPTION_PREFIX)) raw.removePrefix(CryptoManager.ENCRYPTION_PREFIX) else null
      }
    )

    assertFalse(store.loadPreferences().enabled)

    val saved = store.savePreferences(
      DeskWindow3DPreferences(
        enabled = true,
        mode = DeskWindow3DMode.SIDE_BY_SIDE_STEREO,
        inputSource = DeskWindowInputSource.PHONE_TILT_GYRO,
        depthStrength01 = 0.80f,
        comfortIpdMm = 90f // should clamp to 65 mm
      )
    )
    assertEquals(65f, saved.comfortIpdMm, 1e-4f)
    assertTrue(map[DeskWindow3DStoreManager.KEY_DESK_WINDOW_3D_PREFS]!!.startsWith(CryptoManager.ENCRYPTION_PREFIX))

    val reloaded = store.loadPreferences()
    assertTrue(reloaded.enabled)
    assertEquals(DeskWindow3DMode.SIDE_BY_SIDE_STEREO, reloaded.mode)
    assertEquals(65f, reloaded.comfortIpdMm, 1e-4f)

    // Fail-closed: corrupt/plaintext entry cannot be overwritten silently
    map[DeskWindow3DStoreManager.KEY_DESK_WINDOW_3D_PREFS] = "{\"enabled\":true}"
    assertThrows(IllegalStateException::class.java) {
      store.savePreferences(DeskWindow3DPreferences(enabled = false))
    }
  }

  @Test
  fun bridgeBuilders_sanitizeDeskWindowPayloadAndRejectXss() {
    val clean = MiyukiBridgeScriptBuilder.buildSetDeskWindow3DState("{\"active\":true,\"mode\":1,\"dx\":0.1}")
    assertTrue(clean.contains("window.MiyukiDeskWindow3DBridge"))
    assertTrue(clean.contains("setDeskWindow3DState"))

    val xss = MiyukiBridgeScriptBuilder.sanitizeDeskWindow3DStateJson("<script>alert(1)</script>")
    assertEquals("""{"active":false,"mode":0}""", xss)

    val env = UnityCommandEnvelopeBuilder.buildSetDeskWindow3DState("{\"active\":true,\"mode\":1}")
    assertTrue(env.contains("\"cmd\":\"setDeskWindow3DState\""))
    val clearEnv = UnityCommandEnvelopeBuilder.buildClearDeskWindow3D()
    assertTrue(clearEnv.contains("\"cmd\":\"clearDeskWindow3D\""))
  }

  private class FakeStringSharedPreferences(
    private val map: MutableMap<String, String?>
  ) : SharedPreferences {
    override fun getAll(): MutableMap<String, *> = map
    override fun getString(key: String?, defValue: String?): String? = map[key] ?: defValue
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? = defValues
    override fun getInt(key: String?, defValue: Int): Int = defValue
    override fun getLong(key: String?, defValue: Long): Long = defValue
    override fun getFloat(key: String?, defValue: Float): Float = defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = defValue
    override fun contains(key: String?): Boolean = map.containsKey(key)
    override fun registerOnSharedPreferenceChangeListener(l: SharedPreferences.OnSharedPreferenceChangeListener?) {}
    override fun unregisterOnSharedPreferenceChangeListener(l: SharedPreferences.OnSharedPreferenceChangeListener?) {}
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      override fun putString(key: String?, value: String?): SharedPreferences.Editor {
        if (key != null) map[key] = value
        return this
      }
      override fun putStringSet(key: String?, values: MutableSet<String>?): SharedPreferences.Editor = this
      override fun putInt(key: String?, value: Int): SharedPreferences.Editor = this
      override fun putLong(key: String?, value: Long): SharedPreferences.Editor = this
      override fun putFloat(key: String?, value: Float): SharedPreferences.Editor = this
      override fun putBoolean(key: String?, value: Boolean): SharedPreferences.Editor = this
      override fun remove(key: String?): SharedPreferences.Editor { if (key != null) map.remove(key); return this }
      override fun clear(): SharedPreferences.Editor { map.clear(); return this }
      override fun commit(): Boolean = true
      override fun apply() {}
    }
  }
}
