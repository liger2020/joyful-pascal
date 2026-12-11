package com.joyfulpascal.companion.voice

import com.joyfulpascal.companion.data.SoundscapeSettings
import kotlin.math.sqrt
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class MiyukiSoundscapeEngineTest {

  private fun rms(samples: ShortArray): Double {
    var sumSq = 0.0
    for (s in samples) {
      val d = s.toDouble()
      sumSq += d * d
    }
    return sqrt(sumSq / samples.size.coerceAtLeast(1))
  }

  @Test
  fun synthesizer_producesNonSilentPcm_acrossAllThreeTracksAndFourAmbientLayers() {
    val tracks = listOf(
      SoundscapePcmSynthesizer.TRACK_RHODES,
      SoundscapePcmSynthesizer.TRACK_MUSIC_BOX,
      SoundscapePcmSynthesizer.TRACK_MIDNIGHT_KEYS
    )

    for (track in tracks) {
      val buf = ShortArray(2048)
      SoundscapePcmSynthesizer.synthesizeFrame(
        outSamples = buf,
        settings = SoundscapeSettings(isPlaying = true, activeTrackId = track, masterVolume = 0.6f),
        targetDucking = false,
        state = SoundscapePcmSynthesizer.SynthState()
      )
      assertTrue("Track $track must produce audible RMS > 10", rms(buf) > 10.0)
    }

    val ambientConfigs = listOf(
      SoundscapeSettings(isPlaying = false, rainVolume = 0.7f),
      SoundscapeSettings(isPlaying = false, snowWindVolume = 0.7f),
      SoundscapeSettings(isPlaying = false, windChimesVolume = 0.7f),
      SoundscapeSettings(isPlaying = false, nightAmbienceVolume = 0.7f)
    )
    ambientConfigs.forEachIndexed { idx, cfg ->
      val buf = ShortArray(2048)
      SoundscapePcmSynthesizer.synthesizeFrame(
        outSamples = buf,
        settings = cfg,
        targetDucking = false,
        state = SoundscapePcmSynthesizer.SynthState()
      )
      assertTrue("Ambient layer #$idx must produce audible RMS > 5", rms(buf) > 5.0)
    }
  }

  @Test
  fun synthesizer_ttsDuckingAttenuatesToThirtyPercent_andRestoresCleanly() {
    val settings = SoundscapeSettings(
      isPlaying = true,
      activeTrackId = SoundscapePcmSynthesizer.TRACK_RHODES,
      masterVolume = 0.8f
    )

    val fullBuf = ShortArray(2048)
    val fullGain = SoundscapePcmSynthesizer.synthesizeFrame(
      outSamples = fullBuf,
      settings = settings,
      targetDucking = false,
      state = SoundscapePcmSynthesizer.SynthState(),
      immediateDuck = true
    )

    val duckedBuf = ShortArray(2048)
    val duckedGain = SoundscapePcmSynthesizer.synthesizeFrame(
      outSamples = duckedBuf,
      settings = settings,
      targetDucking = true,
      state = SoundscapePcmSynthesizer.SynthState(),
      immediateDuck = true
    )

    assertEquals(1.0f, fullGain, 0.0001f)
    assertEquals(0.30f, duckedGain, 0.0001f)
    val ratio = rms(duckedBuf) / rms(fullBuf)
    assertEquals(0.30, ratio, 0.03)
  }

  @Test
  fun engine_clampsVolumesAndTogglesDuckingWithoutAudioHardware() {
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
    var persisted: SoundscapeSettings? = null
    val engine = MiyukiSoundscapeEngine(scope = scope) { persisted = it }

    try {
      engine.setMasterVolume(2.5f)
      assertEquals(1.0f, engine.uiState.value.settings.masterVolume, 0.0001f)

      engine.setAmbientVolumes(rain = -0.5f, snowWind = 1.8f, windChimes = 0.4f, nightAmbience = 0.25f)
      assertEquals(0.0f, engine.uiState.value.settings.rainVolume, 0.0001f)
      assertEquals(1.0f, engine.uiState.value.settings.snowWindVolume, 0.0001f)
      assertEquals(0.4f, engine.uiState.value.settings.windChimesVolume, 0.0001f)
      assertEquals(0.25f, engine.uiState.value.settings.nightAmbienceVolume, 0.0001f)

      engine.setTtsDucking(true)
      assertTrue(engine.uiState.value.isDucking)
      assertEquals(0.30f, engine.uiState.value.currentDuckGain, 0.0001f)

      engine.setTtsDucking(false)
      assertFalse(engine.uiState.value.isDucking)
      assertEquals(1.0f, engine.uiState.value.currentDuckGain, 0.0001f)

      assertEquals(0.4f, persisted?.windChimesVolume ?: 0f, 0.0001f)
    } finally {
      engine.shutdown()
      scope.cancel()
    }
  }
}
