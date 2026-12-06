using System;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    public class Phase910StudioTests
    {
        private GameObject _tempGo;

        [TearDown]
        public void TearDown()
        {
            if (_tempGo != null)
            {
                UnityEngine.Object.DestroyImmediate(_tempGo);
                _tempGo = null;
            }
        }

        [Test]
        public void StudioProject_Configures44100HzOutputAndLoadsBundledStudioAudioAssets()
        {
            string audioManagerPath = Path.Combine(Application.dataPath, "..", "ProjectSettings", "AudioManager.asset");
            Assert.That(File.Exists(audioManagerPath), Is.True);
            string assetText = File.ReadAllText(audioManagerPath);
            Assert.That(Regex.IsMatch(assetText, @"m_SampleRate:\s*44100\b"), Is.True,
                "Studio AudioManager.asset must target 44,100 Hz.");

            TextAsset manifest = Resources.Load<TextAsset>("Audio/Voice/curated_manifest");
            Assert.That(manifest, Is.Not.Null, "Studio Resources must contain Audio/Voice/curated_manifest.json");
            Assert.That(manifest.text, Does.Contain("story_first_focus_milestone_0"));

            string[] voicePaths =
            {
                "Audio/Voice/en/story_first_focus_milestone_0",
                "Audio/Voice/ja/story_first_focus_milestone_0",
                "Audio/Voice/en/asmr_whisper_breath",
                "Audio/Voice/ja/asmr_whisper_breath"
            };
            foreach (string path in voicePaths)
            {
                AudioClip clip = Resources.Load<AudioClip>(path);
                Assert.That(clip, Is.Not.Null, $"Missing voice asset '{path}' in Studio.");
                Assert.That(clip.frequency, Is.EqualTo(44100));
            }

            string[] musicPaths =
            {
                "Audio/Music/track_01_moonlit_study_rhodes",
                "Audio/Music/track_02_first_high_music_box",
                "Audio/Music/track_03_snowfall_warm_keys",
                "Audio/Music/track_04_crystal_idol_groove"
            };
            foreach (string path in musicPaths)
            {
                AudioClip clip = Resources.Load<AudioClip>(path);
                Assert.That(clip, Is.Not.Null, $"Missing music asset '{path}' in Studio.");
                Assert.That(clip.frequency, Is.EqualTo(44100));
                Assert.That(clip.channels, Is.EqualTo(2));
                Assert.That(clip.length, Is.GreaterThanOrEqualTo(60f));
            }

            string[] ambiencePaths =
            {
                "Audio/Ambience/amb_rain_on_glass",
                "Audio/Ambience/amb_winter_wind",
                "Audio/Ambience/amb_glass_furin_chimes",
                "Audio/Ambience/amb_evening_crickets"
            };
            foreach (string path in ambiencePaths)
            {
                AudioClip clip = Resources.Load<AudioClip>(path);
                Assert.That(clip, Is.Not.Null, $"Missing ambience asset '{path}' in Studio.");
                Assert.That(clip.frequency, Is.EqualTo(44100));
                Assert.That(clip.channels, Is.EqualTo(2));
                Assert.That(clip.length, Is.GreaterThanOrEqualTo(30f));
            }

            string[] foleySamplePaths =
            {
                "Audio/Foley/foley_sleeve_rustle_01",
                "Audio/Foley/foley_teacup_clink_01",
                "Audio/Foley/foley_keystroke_01",
                "Audio/Foley/foley_ui_hover_01",
                "Audio/Foley/foley_wardrobe_shimmer_01"
            };
            foreach (string path in foleySamplePaths)
            {
                AudioClip clip = Resources.Load<AudioClip>(path);
                Assert.That(clip, Is.Not.Null, $"Missing foley asset '{path}' in Studio.");
                Assert.That(clip.frequency, Is.EqualTo(44100));
            }
        }

        [Test]
        public void StudioBinauralAndAmbientFilters_ApplyItdHeadShadowProximityShelfAndRainMuffle()
        {
            _tempGo = new GameObject("StudioDspTest");
            var binaural = _tempGo.AddComponent<MiyukiBinauralAsmrFilter>();
            binaural.FilterEnabled = true;
            binaural.SetManualPanForTest(MiyukiBinauralAsmrFilter.MaxBreathPan);

            const int sr = 44100;
            const int frames = 4096;

            // Sample-domain ITD lag verification (0.45 ms ≈ 20 samples at 44.1 kHz)
            float[] warmup = new float[2048 * 2];
            binaural.ProcessBuffer(warmup, 2, sr);
            float[] pulse = new float[256 * 2];
            pulse[40 * 2] = 0.8f;
            pulse[40 * 2 + 1] = 0.8f;
            binaural.ProcessBuffer(pulse, 2, sr);
            int peakR = -1, peakL = -1;
            float maxR = -1f, maxL = -1f;
            for (int i = 0; i < 256; i++)
            {
                if (pulse[i * 2 + 1] > maxR) { maxR = pulse[i * 2 + 1]; peakR = i; }
                if (pulse[i * 2] > maxL) { maxL = pulse[i * 2]; peakL = i; }
            }
            int expectedLag = Mathf.RoundToInt(MiyukiBinauralAsmrFilter.MaxItdMs * 0.001f * sr);
            Assert.That(peakL - peakR, Is.InRange(expectedLag - 2, expectedLag + 2));

            binaural.ResetDspState();
            binaural.SetManualPanForTest(MiyukiBinauralAsmrFilter.MaxBreathPan);
            float[] buf = new float[frames * 2];
            for (int i = 0; i < frames; i++)
            {
                float s = Mathf.Sin(2f * Mathf.PI * 5500f * (i / (float)sr)) * 0.4f;
                buf[i * 2] = s;
                buf[i * 2 + 1] = s;
            }
            binaural.ProcessBuffer(buf, 2, sr);

            double rmsL = 0.0;
            double rmsR = 0.0;
            for (int i = frames / 2; i < frames; i++)
            {
                rmsL += buf[i * 2] * buf[i * 2];
                rmsR += buf[i * 2 + 1] * buf[i * 2 + 1];
            }
            Assert.That(Math.Sqrt(rmsL), Is.LessThan(Math.Sqrt(rmsR) * 0.45));
            Assert.That(binaural.CurrentItdMs, Is.EqualTo(MiyukiBinauralAsmrFilter.MaxItdMs).Within(0.001f));

            var muffle = _tempGo.AddComponent<MiyukiAmbientMuffleFilter>();
            muffle.SetMuffleImmediate(true);
            float[] rain = new float[frames * 2];
            double dryRms = 0.0;
            for (int i = 0; i < frames; i++)
            {
                float s = Mathf.Sin(2f * Mathf.PI * 4000f * (i / (float)sr)) * 0.4f;
                rain[i * 2] = s;
                rain[i * 2 + 1] = s;
                if (i >= frames / 2) dryRms += s * s;
            }
            muffle.ProcessBuffer(rain, 2, sr);
            double wetRms = 0.0;
            for (int i = frames / 2; i < frames; i++)
            {
                wetRms += rain[i * 2] * rain[i * 2];
            }
            Assert.That(Math.Sqrt(wetRms), Is.LessThan(Math.Sqrt(dryRms) * 0.25));
        }
    }
}
