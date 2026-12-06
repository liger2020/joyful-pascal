using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using UnityEngine;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    public class Phase910AudioTests
    {
        private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
        private readonly List<string> _tempDirs = new List<string>();

        [TearDown]
        public void TearDown()
        {
            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                }
            }
            _createdObjects.Clear();

            for (int i = 0; i < _tempDirs.Count; i++)
            {
                try
                {
                    if (Directory.Exists(_tempDirs[i]))
                    {
                        Directory.Delete(_tempDirs[i], recursive: true);
                    }
                }
                catch
                {
                    // Best-effort cleanup
                }
            }
            _tempDirs.Clear();
        }

        private sealed class SpyVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; private set; }
            public string ActiveVoiceName => "SpySapi";
            public int SpeakCount { get; private set; }
            public void Speak(string text, float rate, float volume) { SpeakCount++; IsSpeaking = true; }
            public void Stop() => IsSpeaking = false;
            public void Dispose() => IsSpeaking = false;
        }

        private string CreateTempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "MiyukiPhase910Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            _tempDirs.Add(dir);
            return dir;
        }

        [Test]
        public void CuratedVoiceCatalog_LoadsAll25Bilingual44kHzStemsAndPhonemeTimelines()
        {
            CuratedVoiceCatalog.EnsureManifestLoaded(forceReload: true);
            IReadOnlyList<CuratedVoiceEntry> entries = CuratedVoiceCatalog.Entries;

            Assert.That(entries.Count, Is.EqualTo(25), "Expected 25 pre-baked curated bilingual lines.");

            for (int i = 0; i < entries.Count; i++)
            {
                CuratedVoiceEntry entry = entries[i];
                Assert.That(entry.LineId, Is.Not.Empty);
                Assert.That(entry.EnText, Is.Not.Empty);
                Assert.That(entry.JaText, Is.Not.Empty);
                Assert.That(entry.SampleRate, Is.EqualTo(44100));

                AudioClip enClip = CuratedVoiceCatalog.LoadAudioClip(entry, VoiceLanguage.English);
                AudioClip jaClip = CuratedVoiceCatalog.LoadAudioClip(entry, VoiceLanguage.Japanese);
                Assert.That(enClip, Is.Not.Null, $"Missing EN .ogg clip for '{entry.LineId}'");
                Assert.That(jaClip, Is.Not.Null, $"Missing JA .ogg clip for '{entry.LineId}'");
                Assert.That(enClip.frequency, Is.EqualTo(44100), $"EN clip '{entry.LineId}' must be 44.1 kHz.");
                Assert.That(jaClip.frequency, Is.EqualTo(44100), $"JA clip '{entry.LineId}' must be 44.1 kHz.");
                Assert.That(enClip.length, Is.GreaterThan(0.5f));
                Assert.That(jaClip.length, Is.GreaterThan(0.5f));

                PhonemeVisemeTimeline enTimeline = CuratedVoiceCatalog.LoadTimeline(entry, VoiceLanguage.English);
                PhonemeVisemeTimeline jaTimeline = CuratedVoiceCatalog.LoadTimeline(entry, VoiceLanguage.Japanese);
                Assert.That(enTimeline, Is.Not.Null, $"Missing EN timeline JSON for '{entry.LineId}'");
                Assert.That(jaTimeline, Is.Not.Null, $"Missing JA timeline JSON for '{entry.LineId}'");
                Assert.That(enTimeline.Slices.Count, Is.GreaterThan(0), $"EN timeline empty for '{entry.LineId}'");
                Assert.That(jaTimeline.Slices.Count, Is.GreaterThan(0), $"JA timeline empty for '{entry.LineId}'");
                Assert.That(enTimeline.TotalDurationSeconds, Is.GreaterThan(0.3f));
                Assert.That(jaTimeline.TotalDurationSeconds, Is.GreaterThan(0.3f));
            }
        }

        [Test]
        public void DesktopVoiceManager_CuratedLines_PlayBundledAtZeroLatencyWithPreBreathAndZeroSapiFallback()
        {
            Assert.That(CuratedVoiceCatalog.TryFindByLineId("story_first_focus_milestone_2", out CuratedVoiceEntry entry), Is.True);

            var emitterGo = new GameObject("TestVoiceEmitter");
            _createdObjects.Add(emitterGo);
            var audioSource = emitterGo.AddComponent<AudioSource>();

            var companion = new CompanionSettingsDto { ttsEnabled = true, speechRate = 1.0f };
            // Even with neuralTtsEnabled = false, curated lines MUST still use bundled neural clips and ZERO SAPI fallback.
            var desktop = new DesktopSettingsDto
            {
                neuralTtsEnabled = false,
                voiceLanguage = "en",
                autoManageVoiceEngines = false
            };

            var voiceManager = new DesktopVoiceManager(
                voiceProvider: null,
                audioSource: audioSource,
                companionSettings: companion,
                desktopSettings: desktop);
            var context = new CompanionContext(clock: null, eventBus: new CompanionEventBus(), bridge: null);

            try
            {
                voiceManager.Initialize(context);
                context.EventBus.Publish(new CompanionSpeechRequestedEvent(
                    entry.EnText,
                    emotion: "neutral",
                    speakVoice: true,
                    isAmbient: false));

                Assert.That(voiceManager.LastPlaybackUsedBundledClip, Is.True);
                Assert.That(voiceManager.LastPlaybackUsedSapiFallback, Is.False);
                Assert.That(voiceManager.LastBundledLineId, Is.EqualTo("story_first_focus_milestone_2"));
                Assert.That(voiceManager.ActiveAudioClip, Is.Not.Null);
                Assert.That(voiceManager.ActiveAudioClip.frequency, Is.EqualTo(44100));
                Assert.That(voiceManager.ActivePhonemeTimeline, Is.Not.Null);
                Assert.That(voiceManager.ActivePhonemeTimeline.Slices.Count, Is.GreaterThan(0));
                Assert.That(voiceManager.IsInPreUtteranceBreath, Is.True);
                Assert.That(voiceManager.PreUtteranceBreathRemaining,
                    Is.InRange(DesktopVoiceManager.PreUtteranceBreathSeconds - 0.01f, DesktopVoiceManager.PreUtteranceBreathSeconds + 0.01f));

                // Switch to Japanese and trigger via SpeakCuratedLine
                desktop.voiceLanguage = "ja";
                voiceManager.UpdateSettings(companion, desktop);
                bool started = voiceManager.SpeakCuratedLine("asmr_whisper_presence");
                Assert.That(started, Is.True);
                Assert.That(voiceManager.LastPlaybackUsedBundledClip, Is.True);
                Assert.That(voiceManager.LastPlaybackUsedSapiFallback, Is.False);
                Assert.That(voiceManager.LastBundledLineId, Is.EqualTo("asmr_whisper_presence"));
                Assert.That(voiceManager.ActiveAudioClip, Is.Not.Null);
                Assert.That(voiceManager.ActiveAudioClip.frequency, Is.EqualTo(44100));
                Assert.That(voiceManager.BinauralFilter, Is.Not.Null);
            }
            finally
            {
                voiceManager.Shutdown();
            }
        }

        [Test]
        public void SoundscapeMixer_Loads44kHzBundledMusicAmbienceAnd21FoleyWithRoundRobinRandomization()
        {
            var mixer = new MiyukiSoundscapeMixer(CreateTempDir());
            try
            {
                string[] musicIds =
                {
                    "proc_lofi_rhodes",
                    "proc_music_box",
                    "proc_midnight_keys",
                    MiyukiSoundscapeMixer.DanceIdolTrackId
                };
                for (int i = 0; i < musicIds.Length; i++)
                {
                    AudioClip clip = mixer.EnsureTrackClipLoaded(musicIds[i]);
                    Assert.That(clip, Is.Not.Null, $"Music track '{musicIds[i]}' failed to load.");
                    Assert.That(clip.frequency, Is.EqualTo(44100));
                    Assert.That(clip.channels, Is.EqualTo(2));
                    Assert.That(clip.length, Is.GreaterThanOrEqualTo(60f));
                }

                AmbientLayerKind[] layers =
                {
                    AmbientLayerKind.Rain,
                    AmbientLayerKind.SnowWind,
                    AmbientLayerKind.WindChimes,
                    AmbientLayerKind.NightAmbience
                };
                for (int i = 0; i < layers.Length; i++)
                {
                    AudioClip amb = mixer.EnsureAmbientClipLoaded(layers[i]);
                    Assert.That(amb, Is.Not.Null, $"Ambience '{layers[i]}' failed to load.");
                    Assert.That(amb.frequency, Is.EqualTo(44100));
                    Assert.That(amb.channels, Is.EqualTo(2));
                    Assert.That(amb.length, Is.GreaterThanOrEqualTo(30f));
                }

                int totalFoley = 0;
                foreach (FoleyCategory cat in Enum.GetValues(typeof(FoleyCategory)))
                {
                    totalFoley += mixer.GetFoleyClipCount(cat);
                }
                Assert.That(totalFoley, Is.EqualTo(21), "Expected 21 bundled round-robin foley clips (4+4+6+3+4).");

                int prevIdx = -1;
                var seenIndices = new HashSet<int>();
                for (int n = 0; n < 16; n++)
                {
                    AudioClip foley = mixer.SelectNextFoleyClip(FoleyCategory.Keystroke, out int idx, out float pitch, out float vol);
                    Assert.That(foley, Is.Not.Null);
                    Assert.That(foley.frequency, Is.EqualTo(44100));
                    Assert.That(pitch, Is.InRange(0.94f, 1.06f));
                    Assert.That(vol, Is.GreaterThan(0.4f));
                    if (prevIdx >= 0)
                    {
                        Assert.That(idx, Is.Not.EqualTo(prevIdx), "Round-robin shuffle must avoid immediate repeats.");
                    }
                    prevIdx = idx;
                    seenIndices.Add(idx);
                }
                Assert.That(seenIndices.Count, Is.EqualTo(6), "All 6 keystroke variations should rotate across cycles.");
            }
            finally
            {
                mixer.Dispose();
            }
        }

        [Test]
        public void BinauralAsmrFilter_AppliesItdHeadShadowProximityShelfAndBreathPan()
        {
            var go = new GameObject("BinauralFilterTest");
            _createdObjects.Add(go);
            var filter = go.AddComponent<MiyukiBinauralAsmrFilter>();
            filter.FilterEnabled = true;

            Assert.That(MiyukiBinauralAsmrFilter.ComputeTargetItdMs(0f), Is.EqualTo(0f));
            float itdHalf = MiyukiBinauralAsmrFilter.ComputeTargetItdMs(0.14f);
            float itdMax = MiyukiBinauralAsmrFilter.ComputeTargetItdMs(MiyukiBinauralAsmrFilter.MaxBreathPan);
            Assert.That(itdHalf, Is.InRange(MiyukiBinauralAsmrFilter.MinItdMs, MiyukiBinauralAsmrFilter.MaxItdMs));
            Assert.That(itdMax, Is.EqualTo(MiyukiBinauralAsmrFilter.MaxItdMs).Within(0.001f));

            const int sr = 44100;
            const int frames = 4096;

            // 1b. Actual sample-domain ITD lag verification (0.45 ms ≈ 19.8 samples at 44.1 kHz)
            filter.ResetDspState();
            filter.SetManualPanForTest(MiyukiBinauralAsmrFilter.MaxBreathPan);
            float[] warmup = new float[2048 * 2];
            filter.ProcessBuffer(warmup, 2, sr); // settle _smoothedDelayL to ~19.845 samples while input is 0

            float[] pulseBuf = new float[256 * 2];
            const int pulseAt = 40;
            pulseBuf[pulseAt * 2] = 0.8f;
            pulseBuf[pulseAt * 2 + 1] = 0.8f;
            filter.ProcessBuffer(pulseBuf, 2, sr);

            int peakR = -1;
            float maxR = -1f;
            int peakL = -1;
            float maxL = -1f;
            for (int i = 0; i < 256; i++)
            {
                if (pulseBuf[i * 2 + 1] > maxR) { maxR = pulseBuf[i * 2 + 1]; peakR = i; }
                if (pulseBuf[i * 2] > maxL) { maxL = pulseBuf[i * 2]; peakL = i; }
            }
            int measuredLagSamples = peakL - peakR;
            int expectedLagSamples = Mathf.RoundToInt(MiyukiBinauralAsmrFilter.MaxItdMs * 0.001f * sr); // ~20 samples
            Assert.That(measuredLagSamples, Is.InRange(expectedLagSamples - 2, expectedLagSamples + 2),
                $"Expected ~{expectedLagSamples} samples ITD delay on contralateral left ear, measured {measuredLagSamples}.");

            // 1. High-frequency (6 kHz) contralateral head-shadow check with pan = +0.28 (right ear lead, left ear shadowed)
            filter.ResetDspState();
            filter.SetManualPanForTest(MiyukiBinauralAsmrFilter.MaxBreathPan);
            float[] hfBuffer = new float[frames * 2];
            for (int i = 0; i < frames; i++)
            {
                float s = Mathf.Sin(2f * Mathf.PI * 6000f * (i / (float)sr)) * 0.4f;
                hfBuffer[i * 2] = s;
                hfBuffer[i * 2 + 1] = s;
            }
            filter.ProcessBuffer(hfBuffer, 2, sr);

            double rmsL = 0.0;
            double rmsR = 0.0;
            for (int i = frames / 2; i < frames; i++)
            {
                rmsL += hfBuffer[i * 2] * hfBuffer[i * 2];
                rmsR += hfBuffer[i * 2 + 1] * hfBuffer[i * 2 + 1];
            }
            rmsL = Math.Sqrt(rmsL / (frames / 2));
            rmsR = Math.Sqrt(rmsR / (frames / 2));
            Assert.That(rmsL, Is.LessThan(rmsR * 0.45), "Contralateral ear (left) should be attenuated by 2.8 kHz head shadow.");

            // 2. Proximity bass-warmth (100 Hz) boost relative to dry RMS when pan = 0
            filter.ResetDspState();
            filter.SetManualPanForTest(0f);
            float[] lfBuffer = new float[frames * 2];
            double dryLfRms = 0.0;
            for (int i = 0; i < frames; i++)
            {
                float s = Mathf.Sin(2f * Mathf.PI * 100f * (i / (float)sr)) * 0.35f;
                lfBuffer[i * 2] = s;
                lfBuffer[i * 2 + 1] = s;
                if (i >= frames / 2) dryLfRms += s * s;
            }
            dryLfRms = Math.Sqrt(dryLfRms / (frames / 2));
            filter.ProcessBuffer(lfBuffer, 2, sr);

            double wetLfRms = 0.0;
            for (int i = frames / 2; i < frames; i++)
            {
                wetLfRms += lfBuffer[i * 2] * lfBuffer[i * 2];
            }
            wetLfRms = Math.Sqrt(wetLfRms / (frames / 2));
            Assert.That(wetLfRms, Is.GreaterThan(dryLfRms * 1.15), "120 Hz proximity shelf should boost close-mic low-end warmth.");

            // 3. Breathing-coupled binaural panning (+/- 0.28)
            filter.ResetDspState();
            filter.SetManualPanForTest(null);
            filter.BreathRateHz = 0.5f;
            float minPan = float.MaxValue;
            float maxPan = float.MinValue;
            float[] chunk = new float[2205 * 2];
            for (int step = 0; step < 50; step++)
            {
                Array.Clear(chunk, 0, chunk.Length);
                filter.ProcessBuffer(chunk, 2, sr);
                minPan = Mathf.Min(minPan, filter.CurrentPan);
                maxPan = Mathf.Max(maxPan, filter.CurrentPan);
            }
            Assert.That(maxPan, Is.GreaterThan(0.22f).And.LessThanOrEqualTo(0.281f));
            Assert.That(minPan, Is.LessThan(-0.22f).And.GreaterThanOrEqualTo(-0.281f));

            // 4. Exterior rain low-pass muffling under headphones
            var rainGo = new GameObject("AmbientMuffleTest");
            _createdObjects.Add(rainGo);
            var muffle = rainGo.AddComponent<MiyukiAmbientMuffleFilter>();
            muffle.SetMuffleImmediate(true);
            float[] rainHigh = new float[frames * 2];
            double dryRainRms = 0.0;
            for (int i = 0; i < frames; i++)
            {
                float s = Mathf.Sin(2f * Mathf.PI * 4200f * (i / (float)sr)) * 0.4f;
                rainHigh[i * 2] = s;
                rainHigh[i * 2 + 1] = s;
                if (i >= frames / 2) dryRainRms += s * s;
            }
            dryRainRms = Math.Sqrt(dryRainRms / (frames / 2));
            muffle.ProcessBuffer(rainHigh, 2, sr);
            double wetRainRms = 0.0;
            for (int i = frames / 2; i < frames; i++)
            {
                wetRainRms += rainHigh[i * 2] * rainHigh[i * 2];
            }
            wetRainRms = Math.Sqrt(wetRainRms / (frames / 2));
            Assert.That(wetRainRms, Is.LessThan(dryRainRms * 0.25), "950 Hz headphone muffle filter should attenuate 4.2 kHz rain hiss.");
        }

        [Test]
        public void AudioManagerAsset_ConfiguredFor44100HzOutput()
        {
            string audioManagerPath = Path.Combine(Application.dataPath, "..", "ProjectSettings", "AudioManager.asset");
            Assert.That(File.Exists(audioManagerPath), Is.True);
            string text = File.ReadAllText(audioManagerPath);
            Assert.That(Regex.IsMatch(text, @"m_SampleRate:\s*44100\b"), Is.True,
                "ProjectSettings/AudioManager.asset m_SampleRate must be 44100.");
        }

        [Test]
        public void PomodoroAndAsmrCuratedLines_AndMidBreathInterruptions_UseZeroSapiFallback()
        {
            var emitterGo = new GameObject("TestCuratedVoiceEmitter");
            _createdObjects.Add(emitterGo);
            var audioSource = emitterGo.AddComponent<AudioSource>();
            var spySapi = new SpyVoiceProvider();
            var bus = new CompanionEventBus();
            var context = new CompanionContext(clock: null, eventBus: bus, bridge: null);

            var voiceManager = new DesktopVoiceManager(
                voiceProvider: spySapi,
                audioSource: audioSource,
                companionSettings: new CompanionSettingsDto { ttsEnabled = true, speechRate = 1.0f },
                desktopSettings: new DesktopSettingsDto { neuralTtsEnabled = false, voiceLanguage = "ja", autoManageVoiceEngines = false });
            var pomodoro = new PomodoroFocusController();

            try
            {
                voiceManager.Initialize(context);
                pomodoro.Initialize(context);
                pomodoro.Configure(workMin: 1, shortBreakMin: 1, longBreakMin: 2, cyclesBeforeLongBreak: 4);

                // Pomodoro focus complete -> must hit bundled JA stem 'pomodoro_focus_complete' with ZERO SAPI fallback
                pomodoro.StartFocus();
                pomodoro.SkipPhase();
                Assert.That(voiceManager.LastPlaybackUsedBundledClip, Is.True);
                Assert.That(voiceManager.LastPlaybackUsedSapiFallback, Is.False);
                Assert.That(voiceManager.LastBundledLineId, Is.EqualTo("pomodoro_focus_complete"));
                Assert.That(spySapi.SpeakCount, Is.EqualTo(0));

                // Pomodoro break finished -> must hit bundled JA stem 'pomodoro_break_finished' with ZERO SAPI fallback
                pomodoro.SkipPhase();
                Assert.That(voiceManager.LastPlaybackUsedBundledClip, Is.True);
                Assert.That(voiceManager.LastPlaybackUsedSapiFallback, Is.False);
                Assert.That(voiceManager.LastBundledLineId, Is.EqualTo("pomodoro_break_finished"));
                Assert.That(spySapi.SpeakCount, Is.EqualTo(0));

                // Rapid mid-180ms-breath interruption + Stop()
                Assert.That(voiceManager.SpeakCuratedLine("asmr_whisper_breath"), Is.True);
                Assert.That(voiceManager.IsInPreUtteranceBreath, Is.True);
                voiceManager.Tick(0.05f);
                Assert.That(voiceManager.SpeakCuratedLine("asmr_whisper_presence"), Is.True);
                Assert.That(voiceManager.LastBundledLineId, Is.EqualTo("asmr_whisper_presence"));
                Assert.That(voiceManager.IsInPreUtteranceBreath, Is.True);

                voiceManager.Stop();
                Assert.That(voiceManager.IsSpeaking, Is.False);
                Assert.That(voiceManager.IsInPreUtteranceBreath, Is.False);
                Assert.That(voiceManager.ActiveAudioClip, Is.Null);
                Assert.That(spySapi.SpeakCount, Is.EqualTo(0));
            }
            finally
            {
                pomodoro.Shutdown();
                voiceManager.Shutdown();
            }
        }

        [Test]
        public void SoundscapeMixer_RefreshLocalTracks_PreservesDanceIdolTrackOnceAdded()
        {
            var mixer = new MiyukiSoundscapeMixer(CreateTempDir());
            try
            {
                Assert.That(mixer.Tracks.Count, Is.EqualTo(3));
                mixer.EnsureDanceIdolTrackInPlaylist();
                Assert.That(mixer.Tracks.Count, Is.EqualTo(4));
                mixer.SelectTrack(3, autoPlay: false);
                Assert.That(mixer.ActiveTrack?.Id, Is.EqualTo(MiyukiSoundscapeMixer.DanceIdolTrackId));

                mixer.RefreshLocalTracks();
                Assert.That(mixer.Tracks.Count, Is.EqualTo(4));
                Assert.That(mixer.ActiveTrack?.Id, Is.EqualTo(MiyukiSoundscapeMixer.DanceIdolTrackId));
            }
            finally
            {
                mixer.Dispose();
            }
        }
    }
}
