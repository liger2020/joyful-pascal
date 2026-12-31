package com.joyfulpascal.companion

import android.content.SharedPreferences
import com.joyfulpascal.companion.ai.SingingArticulationCoupler
import com.joyfulpascal.companion.ai.SingingHarmonyInterval
import com.joyfulpascal.companion.ai.SingingScoreCompiler
import com.joyfulpascal.companion.ai.SingingScoreNoteInput
import com.joyfulpascal.companion.ai.SingingTimbrePreset
import com.joyfulpascal.companion.ai.SingingV2Preferences
import com.joyfulpascal.companion.ai.SingingV2Solver
import com.joyfulpascal.companion.ai.SingingV2Synthesizer
import com.joyfulpascal.companion.ai.SingingVoicePartRole
import com.joyfulpascal.companion.ai.SingingVoiceProfileGuard
import com.joyfulpascal.companion.ai.VocalDuetCoachEvaluator
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.SingingV2StoreManager
import com.joyfulpascal.companion.ui.components.StudioWorkspaceMode
import com.joyfulpascal.companion.voice.ArticulationPhonemeClass
import com.joyfulpascal.companion.voice.MiyukiSingingController
import com.joyfulpascal.companion.voice.SingingPcmSynthesizer
import com.joyfulpascal.companion.voice.SpeechPhonemeCoarticulator
import java.io.File
import java.util.concurrent.ConcurrentHashMap
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.sin
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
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
import org.junit.Assert.fail
import org.junit.Test

class U9SingingV2AndroidTest {
  private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }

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
      if (File(cur, "tests/golden/u9_svs2_harmony_vectors.json").isFile) return cur
      cur = cur.parentFile
    }
    error("Could not locate repo root from ${File(".").absolutePath}")
  }

  @Test
  fun goldenVectors_harmonyLayoutsPitchContoursCloningGuardAndDuetCoach_match1to1() {
    val root = locateRepoRoot()
    val doc = json.parseToJsonElement(
      File(root, "tests/golden/u9_svs2_harmony_vectors.json").readText(Charsets.UTF_8)
    ).jsonObject

    doc["harmonyMidiCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val lead = c["leadMidi"]!!.jsonPrimitive.int
      val iv = SingingV2Solver.parseInterval(c["interval"]!!.jsonPrimitive.content)
      assertEquals(c["expectedMezzoMidi"]!!.jsonPrimitive.int, SingingV2Solver.computeHarmonyMidiNote(lead, iv, SingingVoicePartRole.HarmonyMezzo))
      val high = SingingV2Solver.computeHarmonyMidiNote(lead, iv, SingingVoicePartRole.HarmonyHigh)
      assertEquals(c["expectedHighMidi"]!!.jsonPrimitive.int, high)
      assertEquals(c["expectedHighName"]!!.jsonPrimitive.content, SingingV2Solver.formatMidiNoteName(high))
    }

    doc["voiceLayoutCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val voices = c["voices"]!!.jsonPrimitive.int
      val pans = c["expectedPans"]!!.jsonArray.map { it.jsonPrimitive.float }
      val scales = c["expectedFormantScales"]!!.jsonArray.map { it.jsonPrimitive.float }
      val layout = SingingV2Solver.buildVoicePartLayout(SingingV2Solver.parseHarmonyMode(voices), SingingTimbrePreset.Natural)
      assertEquals(voices, layout.size)
      for (i in 0 until voices) {
        assertEquals(pans[i], layout[i].pan, 1e-3f)
        assertEquals(scales[i], layout[i].formantScale, 1e-3f)
      }
    }

    doc["pitchContourCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val sample = SingingV2Solver.evaluateInstantaneousPitchHz(
        targetMidi = c["targetMidi"]!!.jsonPrimitive.int,
        prevMidi = c["prevMidi"]!!.jsonPrimitive.int,
        isLegatoFromPrev = c["isLegato"]!!.jsonPrimitive.boolean,
        localTimeSec = c["localTimeSec"]!!.jsonPrimitive.float,
        vibratoDepthCents = c["vibratoDepthCents"]!!.jsonPrimitive.float,
        vibratoRateHz = c["vibratoRateHz"]!!.jsonPrimitive.float,
        vibratoPhaseRad = c["vibratoPhaseRad"]!!.jsonPrimitive.float
      )
      assertEquals(c["expectedVibEnv"]!!.jsonPrimitive.float, sample.vibratoEnvelope01, 1e-3f)
      if (c.containsKey("expectedHz")) {
        assertEquals(c["expectedHz"]!!.jsonPrimitive.float, sample.f0Hz, c["toleranceHz"]!!.jsonPrimitive.float)
      } else {
        assertTrue(sample.f0Hz in c["expectedHzMin"]!!.jsonPrimitive.float..c["expectedHzMax"]!!.jsonPrimitive.float)
      }
    }

    doc["scoreCompileCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val slices = SingingScoreCompiler.compileScore(
        listOf(SingingScoreNoteInput(0f, 0.45f, 72, c["vowel"]!!.jsonPrimitive.content, c["syllable"]!!.jsonPrimitive.content))
      )
      assertEquals(2, slices.size)
      assertTrue(slices[0].isConsonantOnset)
      assertEquals(c["expectedConsonantToken"]!!.jsonPrimitive.content, slices[0].consonantToken)
      assertEquals(c["vowel"]!!.jsonPrimitive.content, slices[1].vowelToken)
    }

    doc["duetCoachCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val inputHz = c["inputHz"]!!.jsonPrimitive.float
      val pcm = FloatArray(640) { i -> (0.25 * sin(2.0 * PI * inputHz * i / 16000.0)).toFloat() }
      val fb = VocalDuetCoachEvaluator.evaluateDuetFrame(
        monoSamples = pcm,
        offset = 0,
        length = pcm.size,
        sampleRate = 16000,
        targetMelodyMidi = c["targetMelodyMidi"]!!.jsonPrimitive.int,
        desiredHarmony = SingingV2Solver.parseInterval(c["desiredHarmony"]!!.jsonPrimitive.content),
        isAsmrActive = false
      )
      assertTrue(fb.hasVoicedSignal)
      assertTrue(abs(fb.octaveFoldedCentsError) <= c["maxAbsFoldedCents"]!!.jsonPrimitive.float)
      assertTrue(fb.accuracy01 >= c["minAccuracy01"]!!.jsonPrimitive.float)
      assertEquals(c["expectedHarmonyMidi"]!!.jsonPrimitive.int, fb.harmonyTargetMidi)
      assertEquals(c["expectedHarmonyName"]!!.jsonPrimitive.content, fb.harmonyTargetNoteName)
    }

    doc["voiceCloningGuardCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val extra = c["extra"]!!.jsonObject.entries.associate { it.key to it.value.jsonPrimitive.content }
      val res = SingingVoiceProfileGuard.validateSynthesisRequest(
        voiceProfileId = c["profileId"]!!.jsonPrimitive.content,
        referenceAudioPath = c["refAudioPath"]!!.jsonPrimitive.content,
        extraFields = extra
      )
      assertEquals("Case ${c["id"]}", c["expectedAllowed"]!!.jsonPrimitive.boolean, res.allowed)
    }

    doc["loopbackUrlCases"]!!.jsonArray.forEach { el ->
      val c = el.jsonObject
      val valid = SingingV2Solver.sanitizeLoopbackUrl(c["url"]!!.jsonPrimitive.content).isNotEmpty()
      assertEquals(c["expectedValid"]!!.jsonPrimitive.boolean, valid)
    }
  }

  @Test
  fun sequentialTrioHarmony_arkitCoupler_encryptedStoreFailClosed_andLockedContracts_pass() {
    val notes = listOf(
      SingingScoreNoteInput(0.00f, 0.45f, 72, "aa", "Star"),
      SingingScoreNoteInput(0.48f, 0.45f, 76, "ih", "light"),
      SingingScoreNoteInput(1.30f, 0.60f, 81, "oh", "Moon")
    )
    val trio = SingingV2Synthesizer.synthesizeSequentialHarmony(
      notes = notes,
      preferences = SingingV2Preferences(harmonyVoices = 3, harmonyInterval = "third", timbrePreset = "idol_bright")
    )
    assertTrue(trio.success)
    assertEquals(2, trio.channels)
    assertEquals(3, trio.sequentialVoicesRendered)
    assertTrue(trio.leftRms > 0.04f && trio.rightRms > 0.04f)
    assertTrue(trio.peakAmplitude <= 0.88f)
    assertTrue(trio.compiledSlices.any { it.isBreathInhale })

    val baseAa = SpeechPhonemeCoarticulator.buildFrameForPhoneme(ArticulationPhonemeClass.VowelAa, 0.8f)
    val highFrame = SingingArticulationCoupler.applySingingExpression(baseAa, 81, 0.8f, 1.0f, false, 0f, false)
    val lowFrame = SingingArticulationCoupler.applySingingExpression(baseAa, 69, 0f, 0f, false, 0f, false)
    assertTrue(highFrame.browInnerUp > lowFrame.browInnerUp + 0.18f)
    val asmrFrame = SingingArticulationCoupler.applySingingExpression(baseAa, 81, 1f, 1f, false, 0f, true)
    assertEquals(0f, asmrFrame.jawOpen, 1e-5f)

    // Fail-closed encrypted SingingV2StoreManager
    val prefs = InMemoryPrefs()
    val crypto = CryptoManager()
    val lock = Any()
    var decryptWorks = true
    val store = SingingV2StoreManager(
      prefs = prefs,
      json = json,
      cryptoManager = crypto,
      repoLock = lock,
      encryptFn = { plain -> "${CryptoManager.ENCRYPTION_PREFIX}$plain" },
      decryptFn = { raw -> if (decryptWorks && raw.startsWith(CryptoManager.ENCRYPTION_PREFIX)) raw.removePrefix(CryptoManager.ENCRYPTION_PREFIX) else null }
    )
    val saved = store.savePreferences(
      SingingV2Preferences(harmonyVoices = 3, harmonyInterval = "fifth", timbrePreset = "warm_ballad", loopbackSvsUrl = "https://evil.example.com")
    )
    assertEquals(3, saved.harmonyVoices)
    assertEquals("", saved.loopbackSvsUrl)
    val loaded = store.loadPreferences()
    assertEquals(3, loaded.harmonyVoices)
    assertEquals("fifth", loaded.harmonyInterval)
    assertEquals("warm_ballad", loaded.timbrePreset)

    // Simulate undecryptable keystore -> fail-closed refuses to overwrite BOTH before and after loadPreferences()
    decryptWorks = false
    val freshStoreBeforeLoad = SingingV2StoreManager(
      prefs = prefs,
      json = json,
      cryptoManager = crypto,
      repoLock = lock,
      encryptFn = { plain -> "${CryptoManager.ENCRYPTION_PREFIX}$plain" },
      decryptFn = { null }
    )
    try {
      freshStoreBeforeLoad.savePreferences(SingingV2Preferences(harmonyVoices = 2))
      fail("Expected fail-closed IllegalStateException even before loadPreferences() runs.")
    } catch (_: IllegalStateException) {
      // Expected
    }
    val fallback = store.loadPreferences()
    assertEquals(1, fallback.harmonyVoices)
    try {
      store.savePreferences(SingingV2Preferences(harmonyVoices = 2))
      fail("Expected fail-closed IllegalStateException on undecryptable overwrite.")
    } catch (_: IllegalStateException) {
      // Expected
    }

    // Legacy & architectural contracts intact
    assertEquals(2, SingingPcmSynthesizer.SONGS.size)
    assertEquals(3, StudioWorkspaceMode.entries.size)
    assertEquals(9, StudioWorkspaceMode.entries.sumOf { it.tabs.size })
    assertEquals(24, CompanionSettings::class.java.declaredFields.count { !it.isSynthetic && !java.lang.reflect.Modifier.isStatic(it.modifiers) })

    val vmFile = File(locateRepoRoot(), "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
    val vmLines = vmFile.readLines().size
    assertTrue("MainScreenViewModel.kt ($vmLines lines) must stay < 1350", vmLines < 1350)

    // ASMR refuses singing start on MiyukiSingingController
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
    try {
      var asmr = true
      val ctrl = MiyukiSingingController(
        scope = scope,
        workerDispatcher = Dispatchers.Unconfined,
        mainDispatcher = Dispatchers.Unconfined,
        isAsmrActiveProvider = { asmr }
      )
      ctrl.startSinging(SingingPcmSynthesizer.SONG_CRYSTAL_IDOL)
      assertFalse(ctrl.uiState.value.isSinging)
      ctrl.shutdown()
    } finally {
      scope.cancel()
    }
  }
}
