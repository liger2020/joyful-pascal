package com.joyfulpascal.companion

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.BilingualTheaterCatalog
import com.joyfulpascal.companion.ai.BilingualTheaterMode
import com.joyfulpascal.companion.ai.BilingualTheaterSolver
import com.joyfulpascal.companion.ai.BilingualTheaterStateDto
import com.joyfulpascal.companion.ai.LanternGuardrailsSolver
import com.joyfulpascal.companion.data.BilingualTheaterStoreManager
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.ui.components.StudioWorkspaceMode
import com.joyfulpascal.companion.voice.SpeechArticulationFrame
import java.io.File
import kotlin.math.PI
import kotlin.math.sin
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.float
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class C9BilingualTheaterAndroidTest {
  private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }

  private fun locateRepoRoot(): File {
    var cur: File? = File(".").absoluteFile
    while (cur != null) {
      if (File(cur, "tests/golden/c9_bilingual_theater_vectors.json").isFile) return cur
      cur = cur.parentFile
    }
    error("Could not locate repo root from ${File(".").absolutePath}")
  }

  private fun synthesizeContourPcm(moraF0Hz: FloatArray, sampleRate: Int = 16000, moraSec: Float = 0.25f): FloatArray {
    val perMora = (sampleRate * moraSec).toInt()
    val pcm = FloatArray(perMora * moraF0Hz.size)
    var phase = 0.0
    var idx = 0
    for (f0 in moraF0Hz) {
      val dPhase = 2.0 * PI * f0 / sampleRate
      for (i in 0 until perMora) {
        pcm[idx++] = (0.55 * sin(phase) + 0.25 * sin(2.0 * phase) + 0.12 * sin(3.0 * phase)).toFloat()
        phase += dPhase
      }
    }
    return pcm
  }

  @Test
  fun goldenVectors_slowReplayBoostTimingPitchContourEchoAsciiAndFsrs_match1to1() {
    val root = locateRepoRoot()
    val doc = json.parseToJsonElement(
      File(root, "tests/golden/c9_bilingual_theater_vectors.json").readText(Charsets.UTF_8)
    ).jsonObject

    assertEquals(3, BilingualTheaterCatalog.SCENARIOS.count { it.mode == BilingualTheaterMode.Roleplay })
    assertEquals(2, BilingualTheaterCatalog.SCENARIOS.count { it.mode == BilingualTheaterMode.LyricShadow })

    doc["slowReplayBoostCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val speed = c["speed"]!!.jsonPrimitive.float
      val isAsmr = c["isAsmr"]!!.jsonPrimitive.boolean
      val boost = SpeechArticulationFrame.computeSlowReplayBoostForSpeed(speed, isAsmr)
      assertEquals("Boost ${c["id"]}", c["expectedBoost"]!!.jsonPrimitive.float, boost, 1e-3f)

      val src = SpeechArticulationFrame(jawOpen = c["baseJaw"]!!.jsonPrimitive.float, browInnerUp = 0.4f)
      val dst = SpeechArticulationFrame.applySlowReplayBoost(src, boost, isAsmr)
      assertEquals("Jaw ${c["id"]}", c["expectedJaw"]!!.jsonPrimitive.float, dst.jawOpen, 1e-3f)
      assertEquals(0.4f, dst.browInnerUp, 1e-5f)
    }

    doc["timingScoreCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val sc = BilingualTheaterSolver.computeTimingScore(
        c["observedSec"]!!.jsonPrimitive.float,
        c["baseExpectedSec"]!!.jsonPrimitive.float,
        c["replaySpeed"]!!.jsonPrimitive.float
      )
      assertEquals("Timing ${c["id"]}", c["expectedScore"]!!.jsonPrimitive.int, sc)
    }

    doc["pitchContourCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val found = BilingualTheaterCatalog.findPhrase(c["phraseId"]!!.jsonPrimitive.content)!!
      val line = found.first.lines[found.second]
      assertEquals(c["expectedTarget"]!!.jsonPrimitive.content, line.formatTargetPitchRibbon())

      val freqs = c["moraF0Hz"]!!.jsonArray.map { it.jsonPrimitive.float }.toFloatArray()
      val pcm = synthesizeContourPcm(freqs)
      val res = BilingualTheaterSolver.evaluateUtterance(
        line, pcm, 16000, 1.0f, line.romaji, line.expectedDurationSec, playbackBleedRms01 = 0.02f
      )
      assertTrue("Case ${c["id"]} must use PCM pitch", res.usedPcmPitchTracking)
      assertTrue("Case ${c["id"]} pitch=${res.pitchContourScore0100} det=${res.detectedContour}",
        res.pitchContourScore0100 >= c["expectedMinPitchScore"]!!.jsonPrimitive.int)
      assertFalse(res.echoRiskDetected)
      assertFalse(LanternGuardrailsSolver.auditCompanionReply(res.coachingFeedback, null).wasModified)
    }

    val refLine = BilingualTheaterCatalog.SCENARIOS.first().lines.first()
    val cleanScore = BilingualTheaterSolver.evaluateUtterance(refLine, null, 16000, 1.0f, refLine.romaji, refLine.expectedDurationSec, 0.04f)
    val echoScore = BilingualTheaterSolver.evaluateUtterance(refLine, null, 16000, 1.0f, refLine.romaji, refLine.expectedDurationSec, 0.30f)
    assertFalse(cleanScore.echoRiskDetected)
    assertTrue(echoScore.echoRiskDetected)
    assertEquals(BilingualTheaterSolver.HEADPHONE_ECHO_ADVISORY_TEXT, echoScore.echoAdvisory)
    assertEquals(cleanScore.overallScore0100, echoScore.overallScore0100)

    doc["asciiSanitizeCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      assertEquals(c["expected"]!!.jsonPrimitive.content, BilingualTheaterSolver.sanitizeHoloChalkAscii(c["input"]!!.jsonPrimitive.content, 64))
    }

    doc["fsrsKeyCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      assertEquals(c["expectedKey"]!!.jsonPrimitive.content, BilingualTheaterSolver.buildFsrsCardKey(c["phraseId"]!!.jsonPrimitive.content))
    }
  }

  @Test
  fun holoChalkJson_storeFailClosed_andViewModelCeiling_remainLocked() {
    val chalkJson = BilingualTheaterSolver.buildHoloChalkBoardJson(
      BilingualTheaterCatalog.SCENARIOS.first(), 0, 0.65f, null, showRomaji = true
    )
    val obj = json.parseToJsonElement(chalkJson).jsonObject
    assertTrue(obj["topic"]!!.jsonPrimitive.content.contains("C9 THEATER"))
    assertEquals(3, obj["proBullets"]!!.jsonArray.size)
    assertTrue(obj.containsKey("proSpeaker"))
    assertTrue(obj.containsKey("conSpeaker"))
    assertTrue(obj["statusBadge"]!!.jsonPrimitive.content.contains("0.65x SLOW"))

    assertEquals(3, StudioWorkspaceMode.entries.size)
    assertEquals(9, StudioWorkspaceMode.entries.sumOf { it.tabs.size })
    val vmFile = File(locateRepoRoot(), "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
    val vmLines = vmFile.readLines().size
    assertTrue("MainScreenViewModel.kt ($vmLines lines) must stay < 1350", vmLines < 1350)
    assertEquals("miyuki_bilingual_theater_state_v1", BilingualTheaterStoreManager.KEY_BILINGUAL_THEATER_STATE)
    assertTrue(CryptoManager.ENCRYPTION_PREFIX.startsWith("enc:"))
    assertEquals("shibuya_cafe", BilingualTheaterStateDto(lastScenarioId = "invalid").sanitized().lastScenarioId)
  }

  @Test
  fun bilingualTheaterStoreManager_enforcesFailClosedEncryptionAndCorruptRefusal() {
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
        override fun putString(key: String?, value: String?): SharedPreferences.Editor { if (key != null) backing[key] = value; return this }
        override fun putStringSet(key: String?, values: MutableSet<String>?): SharedPreferences.Editor = this
        override fun putInt(key: String?, value: Int): SharedPreferences.Editor = this
        override fun putLong(key: String?, value: Long): SharedPreferences.Editor = this
        override fun putFloat(key: String?, value: Float): SharedPreferences.Editor = this
        override fun putBoolean(key: String?, value: Boolean): SharedPreferences.Editor = this
        override fun remove(key: String?): SharedPreferences.Editor { backing.remove(key); return this }
        override fun clear(): SharedPreferences.Editor { backing.clear(); return this }
        override fun commit(): Boolean = true
        override fun apply() {}
      }
    }

    val crypto = CryptoManager()
    val prefix = CryptoManager.ENCRYPTION_PREFIX
    val mgr = BilingualTheaterStoreManager(
      prefs = fakePrefs,
      json = json,
      cryptoManager = crypto,
      repoLock = Any(),
      encryptFn = { plain -> "$prefix$plain" },
      decryptFn = { raw -> if (raw.startsWith(prefix)) raw.removePrefix(prefix) else null }
    )

    val saved = mgr.saveState(BilingualTheaterStateDto(lastScenarioId = "moonlit_balcony", replaySpeed = 0.65f))
    assertEquals("moonlit_balcony", saved.lastScenarioId)
    assertEquals(0.65f, mgr.loadState().replaySpeed, 1e-4f)

    // Corrupt plaintext entry must fail-closed on overwrite!
    backing[BilingualTheaterStoreManager.KEY_BILINGUAL_THEATER_STATE] = """{"plaintext":true}"""
    var refused = false
    try {
      mgr.saveState(BilingualTheaterStateDto())
    } catch (_: IllegalStateException) {
      refused = true
    }
    assertTrue("StoreManager must refuse to overwrite unencrypted/undecryptable state", refused)
  }
}
