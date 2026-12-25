package com.joyfulpascal.companion.voice

import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.UnityCommandEnvelopeBuilder
import com.joyfulpascal.companion.ui.components.VrmViewportController
import java.io.File
import kotlin.math.PI
import kotlin.math.sin
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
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

class Arkit52LipSyncCoarticulationTest {

  private fun locateGoldenVectorsFile(): File {
    val candidates = listOf(
      File("tests/golden/u8_arkit52_lipsync_vectors.json"),
      File("../tests/golden/u8_arkit52_lipsync_vectors.json"),
      File("../../tests/golden/u8_arkit52_lipsync_vectors.json"),
      File("../../../tests/golden/u8_arkit52_lipsync_vectors.json")
    )
    return candidates.firstOrNull { it.isFile }
      ?: error("Could not locate tests/golden/u8_arkit52_lipsync_vectors.json from ${File(".").absolutePath}")
  }

  private fun synthesizeSineSumFloat(sampleRate: Int, count: Int, freqs: List<Float>, amps: List<Float>): FloatArray {
    val buf = FloatArray(count)
    for (i in 0 until count) {
      val t = i.toDouble() / sampleRate.toDouble()
      var sum = 0.0
      for (k in freqs.indices) {
        sum += amps[k].toDouble() * sin(2.0 * PI * freqs[k].toDouble() * t)
      }
      buf[i] = sum.toFloat()
    }
    return buf
  }

  private fun toPcm16(floats: FloatArray): ShortArray {
    return ShortArray(floats.size) { i ->
      (floats[i].coerceIn(-1f, 1f) * 32767f).toInt().coerceIn(-32768, 32767).toShort()
    }
  }

  @Test
  fun goldenVectors_acousticsPhonemesSapiVoiceVoxAndScaling_matchSharedCore1To1() {
    val rawJson = locateGoldenVectorsFile().readText(Charsets.UTF_8)
    val root = Json.parseToJsonElement(rawJson).jsonObject

    // 1. Acoustic spectral vectors (both FloatArray and ShortArray PCM16 extractors)
    val acousticVectors = root["acousticVectors"]!!.jsonArray
    assertTrue(acousticVectors.size >= 5)
    for (el in acousticVectors) {
      val vec = el.jsonObject
      val id = vec["id"]!!.jsonPrimitive.content
      val sr = vec["sampleRate"]!!.jsonPrimitive.int
      val kind = vec["kind"]!!.jsonPrimitive.content
      val pcm = if (kind == "silence") {
        FloatArray(512)
      } else {
        val freqs = vec["freqsHz"]!!.jsonArray.map { it.jsonPrimitive.float }
        val amps = vec["amps"]!!.jsonArray.map { it.jsonPrimitive.float }
        synthesizeSineSumFloat(sr, 512, freqs, amps)
      }

      val featF = AcousticFeatureExtractor.extractFromPcm(pcm, 0, 1, sr)
      val frameF = AcousticFeatureExtractor.evaluateFrameFromAcoustics(featF, 0f, "neutral")
      val feat16 = AcousticFeatureExtractor.extractFromPcm16(toPcm16(pcm), 0, pcm.size, sr)
      val frame16 = AcousticFeatureExtractor.evaluateFrameFromAcoustics(feat16, 0f, "neutral")

      for ((tag, frame) in listOf("float" to frameF, "pcm16" to frame16)) {
        vec["expectMaxJawOpen"]?.let { assertTrue("$id ($tag) max jawOpen", frame.jawOpen <= it.jsonPrimitive.float) }
        vec["expectMinJawOpen"]?.let { assertTrue("$id ($tag) min jawOpen", frame.jawOpen >= it.jsonPrimitive.float) }
        vec["expectMaxAa"]?.let { assertTrue("$id ($tag) max aa", frame.aa <= it.jsonPrimitive.float) }
        vec["expectMinAa"]?.let { assertTrue("$id ($tag) min aa", frame.aa >= it.jsonPrimitive.float) }
        vec["expectMaxAudioRms"]?.let { assertTrue("$id ($tag) max rms", frame.audioRms <= it.jsonPrimitive.float) }
        vec["expectMaxMouthClose"]?.let { assertTrue("$id ($tag) max mouthClose", frame.mouthClose <= it.jsonPrimitive.float) }
        vec["expectMinMouthPucker"]?.let { assertTrue("$id ($tag) min mouthPucker", frame.mouthPucker >= it.jsonPrimitive.float) }
        vec["expectMinOuOrOh"]?.let {
          assertTrue("$id ($tag) min ou/oh", maxOf(frame.ou, frame.oh) >= it.jsonPrimitive.float)
        }
        vec["expectMinMouthStretch"]?.let { assertTrue("$id ($tag) min mouthStretch", frame.mouthStretch >= it.jsonPrimitive.float) }
        vec["expectMinIhOrEe"]?.let {
          assertTrue("$id ($tag) min ih/ee", maxOf(frame.ih, frame.ee) >= it.jsonPrimitive.float)
        }
      }
    }

    // 2. EN/JA phoneme text vectors + per-sentence punctuation isolation
    val textVectors = root["phonemeTextVectors"]!!.jsonArray
    for (el in textVectors) {
      val vec = el.jsonObject
      val id = vec["id"]!!.jsonPrimitive.content
      val text = vec["text"]!!.jsonPrimitive.content
      val cues = SpeechPhonemeCoarticulator.extractTextCoarticulationSequence(text)
      assertTrue("$id must produce cues", cues.isNotEmpty())

      vec["expectClassesPresent"]?.jsonArray?.forEach { expected ->
        val expectedName = expected.jsonPrimitive.content
        assertTrue(
          "$id missing expected class $expectedName in ${cues.map { it.phonemeClass.name }}",
          cues.any { it.phonemeClass.name == expectedName }
        )
      }
      if (vec["expectHasQuestion"]?.jsonPrimitive?.boolean == true) {
        assertTrue("$id expects question cue", cues.any { it.isQuestion })
      }
      if (vec["expectHasExclamation"]?.jsonPrimitive?.boolean == true) {
        assertTrue("$id expects exclamation cue", cues.any { it.isExclamation })
      }
      vec["expectMinPeakBrowInnerUp"]?.let { minBrow ->
        val peak = cues.maxOf {
          SpeechPhonemeCoarticulator.buildFrameForPhoneme(
            it.phonemeClass, it.intensity, 0f, 0f, it.prosodyBoost, it.isQuestion, it.isExclamation
          ).browInnerUp
        }
        assertTrue("$id peak browInnerUp $peak < ${minBrow.jsonPrimitive.float}", peak >= minBrow.jsonPrimitive.float)
      }
      vec["expectMinPeakCheekSquint"]?.let { minCheek ->
        val peak = cues.maxOf {
          SpeechPhonemeCoarticulator.buildFrameForPhoneme(
            it.phonemeClass, it.intensity, 0f, 0f, it.prosodyBoost, it.isQuestion, it.isExclamation
          ).cheekSquint
        }
        assertTrue("$id peak cheekSquint $peak < ${minCheek.jsonPrimitive.float}", peak >= minCheek.jsonPrimitive.float)
      }
    }

    // Multi-sentence punctuation prosody must not bleed question lift into a trailing declarative sentence
    val multiSentence = SpeechPhonemeCoarticulator.extractTextCoarticulationSequence("Really? Yes.")
    val silenceIdx = multiSentence.indexOfFirst { it.phonemeClass == ArticulationPhonemeClass.Silence }
    assertTrue(silenceIdx > 0)
    assertTrue(multiSentence.take(silenceIdx).any { it.isQuestion })
    assertFalse(multiSentence.drop(silenceIdx + 1).any { it.isQuestion })

    // 3. SAPI 5 viseme vectors
    for (el in root["sapiVisemeVectors"]!!.jsonArray) {
      val vec = el.jsonObject
      val vid = vec["visemeId"]!!.jsonPrimitive.int
      val expected = vec["expectedClass"]!!.jsonPrimitive.content
      assertEquals("SAPI viseme $vid", expected, SpeechPhonemeCoarticulator.mapSapiVisemeId(vid).name)
    }

    // 4. VOICEVOX consonant vectors
    for (el in root["voiceVoxConsonantVectors"]!!.jsonArray) {
      val vec = el.jsonObject
      val consonant = vec["consonant"]!!.jsonPrimitive.content
      val expected = vec["expectedClass"]!!.jsonPrimitive.content
      assertEquals("VOICEVOX consonant $consonant", expected, SpeechPhonemeCoarticulator.mapVoiceVoxConsonant(consonant).name)
    }

    // 5. Render profile & ASMR whisper scaling bounds
    val scaleObj = root["profileScalingExpectations"]!!.jsonObject
    val full = SpeechArticulationFrame(jawOpen = 1f, browInnerUp = 1f, aa = 1f)
    val anime = SpeechArticulationFrame.scaleForProfile(full, "AnimeToon", isAsmrWhisper = false, "happy")
    val pbr = SpeechArticulationFrame.scaleForProfile(full, "SemiRealisticPBR", isAsmrWhisper = false, "happy")
    val asmr = SpeechArticulationFrame.scaleForProfile(full, "AnimeToon", isAsmrWhisper = true, "relaxed")
    assertTrue(anime.jawOpen <= scaleObj["animeJawScaleMax"]!!.jsonPrimitive.float)
    assertTrue(pbr.jawOpen >= scaleObj["pbrJawScaleMin"]!!.jsonPrimitive.float)
    assertTrue(asmr.jawOpen <= scaleObj["asmrWhisperJawScaleMax"]!!.jsonPrimitive.float)
    assertTrue(asmr.browInnerUp <= scaleObj["asmrWhisperBrowMax"]!!.jsonPrimitive.float)
  }

  @Test
  fun damper_asymmetricAttackRelease_andNaNGuard_behaveDeterministically() {
    val damper = SpeechArticulationDamper()
    val bilabial = SpeechPhonemeCoarticulator.buildFrameForPhoneme(ArticulationPhonemeClass.Bilabial, 0.95f)
    damper.setTarget(bilabial)
    val after25ms = damper.step(0.025f)
    assertTrue("Bilabial should close rapidly within 25ms", after25ms.mouthClose > 0.50f)

    // NaN dt must never advance or corrupt state
    val afterNan = damper.step(Float.NaN)
    assertEquals(after25ms.mouthClose, afterNan.mouthClose, 1e-5f)

    // Release back to zero cleanly
    damper.setTarget(SpeechArticulationFrame.ZERO)
    var cur = damper.current
    repeat(30) { cur = damper.step(0.025f) }
    assertTrue("Damper must cleanly decay to zero", cur.isNearZero())
  }

  @Test
  fun singingController_emitsLivePcmCoarticulationFrames_andClearsToZeroOnStop() = runBlocking {
    val emittedFrames = mutableListOf<SpeechArticulationFrame>()
    val controller = MiyukiSingingController(
      scope = this,
      workerDispatcher = Dispatchers.Default,
      mainDispatcher = Dispatchers.Default,
      onSpeechArticulationFrame = { frame ->
        if (frame != null) {
          synchronized(emittedFrames) { emittedFrames.add(frame) }
        }
      }
    )

    // Direct unit check on buildSingingArticulationFrame onset consonant + vowel + acoustic fusion
    val song = SingingPcmSynthesizer.findSong(SingingPcmSynthesizer.SONG_CRYSTAL_IDOL)
    val pcm = SingingPcmSynthesizer.synthesizeSongPcm16(song, SingingPcmSynthesizer.SAMPLE_RATE)
    val feat = AcousticFeatureExtractor.extractFromPcm16(pcm, 2048, 1024, SingingPcmSynthesizer.SAMPLE_RATE)
    val acoustic = AcousticFeatureExtractor.evaluateFrameFromAcoustics(feat, 0f, "happy")
    val onsetFrame = controller.buildSingingArticulationFrame(song, 0.01f, acoustic) // "Shi-" onset sibilant
    val vowelFrame = controller.buildSingingArticulationFrame(song, 0.20f, acoustic) // open "aa" sustain
    assertTrue("Singing 'Shi-' onset should activate mouthStretch", onsetFrame.mouthStretch > 0.20f)
    assertTrue("Singing 'aa' body should activate jawOpen & aa", vowelFrame.jawOpen > 0.35f && vowelFrame.aa > 0.35f)

    // Streaming loop check + clean ZERO on stop
    controller.startSinging(SingingPcmSynthesizer.SONG_CRYSTAL_IDOL)
    delay(180L)
    controller.stopSinging()
    val snapshot = synchronized(emittedFrames) { emittedFrames.toList() }
    assertTrue("Singing loop must emit live speech articulation frames", snapshot.any { !it.isNearZero() })
    assertTrue("Stop singing must emit SpeechArticulationFrame.ZERO", snapshot.last().isNearZero())
    controller.shutdown()
  }

  @Test
  fun bridgeSanitization_andTransientDropBeforePageReady_preventQueueFloodAndInjection() {
    val frame = SpeechPhonemeCoarticulator.buildFrameForPhoneme(
      ArticulationPhonemeClass.VowelAa, 0.92f, 0f, 0f, 0.4f, isQuestion = true
    )
    val compact = frame.toCompactJson()
    assertTrue("Compact JSON must stay < 320 bytes (was ${compact.length})", compact.length < 320)
    assertTrue(compact.contains("\"jo\":"))
    assertTrue(compact.contains("\"aa\":"))
    assertTrue(compact.contains("\"biu\":"))

    // Script builder + Unity envelope sanitization
    val safeScript = MiyukiBridgeScriptBuilder.buildSetSpeechArticulationFrame(compact)
    assertTrue(safeScript.startsWith("window.CompanionBridge && window.CompanionBridge.setSpeechArticulationFrame("))

    val clamped = MiyukiBridgeScriptBuilder.sanitizeSpeechArticulationJson("""{"jawOpen":5.5,"mc":-2.0,"evil":1.0,"aa":"bad","browInnerUp":0.42}""")
    assertTrue("CamelCase jawOpen must canonicalize to compact 'jo'", clamped.contains("\"jo\":1.000"))
    assertTrue("CamelCase browInnerUp must canonicalize to compact 'biu'", clamped.contains("\"biu\":0.420"))
    assertFalse(clamped.contains("jawOpen"))
    assertFalse(clamped.contains("evil"))
    assertFalse(clamped.contains("bad"))
    assertFalse(clamped.contains("mc"))

    // Reject XSS / angle brackets / oversize payloads
    assertEquals("{}", MiyukiBridgeScriptBuilder.sanitizeSpeechArticulationJson("""{"jo":0.5,"x":"<script>alert(1)</script>"}"""))
    assertEquals("{}", MiyukiBridgeScriptBuilder.sanitizeSpeechArticulationJson("{" + "\"a\":1,".repeat(300) + "}"))

    val unityEnv = UnityCommandEnvelopeBuilder.buildSetSpeechArticulationFrame(compact)
    assertTrue(unityEnv.contains("\"cmd\":\"setSpeechArticulationFrame\""))

    // Verify onRangeStart word-boundary bilabial, labiodental, question prosody, pure punctuation, and long-word sampling
    val pleaseFrames = VoiceAndLipSyncManager.buildWordCoarticulationFrames("Please stay very close, really?", 0, 6)
    assertTrue("Word 'Please' must open with bilabial closure", pleaseFrames.first().mouthClose > 0.55f)
    val veryFrames = VoiceAndLipSyncManager.buildWordCoarticulationFrames("Please stay very close, really?", 12, 16)
    assertTrue("Word 'very' must open with labiodental lip tuck", veryFrames.first().mouthRollLower > 0.45f)
    val reallyQFrames = VoiceAndLipSyncManager.buildWordCoarticulationFrames("Please stay very close, really?", 24, 30)
    assertTrue("Word 'really?' must carry question brow lift", reallyQFrames.any { it.browInnerUp > 0.20f })
    val punctOnlyFrames = VoiceAndLipSyncManager.buildWordCoarticulationFrames("   ---   ", 0, 9)
    assertTrue("Pure punctuation/whitespace span must emit ZERO, not open 'aa'", punctOnlyFrames.all { it.isNearZero() })
    val longQuestionFrames = VoiceAndLipSyncManager.buildWordCoarticulationFrames("extraordinary?", 0, 13)
    assertTrue("Long word (>6 cues) must still preserve trailing question brow lift", longQuestionFrames.any { it.browInnerUp > 0.20f })

    // Transient WebView dispatch MUST NOT grow pendingScripts when page is not ready!
    val controller = VrmViewportController()
    val pendingBefore = controller.pendingScripts.size
    repeat(30) {
      controller.setSpeechArticulationFrame(compact)
    }
    assertEquals(
      "High-frequency speech articulation frames must drop transiently before WebView ready",
      pendingBefore,
      controller.pendingScripts.size
    )
  }
}
