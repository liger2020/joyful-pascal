using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopC6SleepSanctuaryTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1_767_100_000_000L;
            public DateTime LocalNow => DateTimeOffset.FromUnixTimeMilliseconds(UtcNowMs).LocalDateTime;
            public float RealtimeSinceStartup => (float)((UtcNowMs - 1_767_100_000_000L) / 1000.0);
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiC6Edit_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [Test]
        public void GoldenVectors_Presets_AdaptiveBioSync_FadeCurve_AndRateLimits_Match1to1()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string path = Path.Combine(repoRoot, "tests", "golden", "c6_sleep_sanctuary_vectors.json");
            Assert.That(File.Exists(path), Is.True, $"Missing golden vector file: {path}");

            Assert.That(MiniJson.TryDeserialize(File.ReadAllText(path), out object parsedRoot, out string jsonErr), Is.True, jsonErr);
            var doc = parsedRoot as Dictionary<string, object>;
            Assert.That(doc, Is.Not.Null);

            var presetCases = doc["presetHzCases"] as List<object>;
            Assert.That(presetCases, Is.Not.Null.And.Not.Empty);
            foreach (object obj in presetCases)
            {
                var c = (Dictionary<string, object>)obj;
                var preset = (SleepBreathPreset)Enum.Parse(typeof(SleepBreathPreset), c["preset"].ToString());
                float expected = Convert.ToSingle(c["expectedHz"], CultureInfo.InvariantCulture);
                float tol = Convert.ToSingle(c["tolerance"], CultureInfo.InvariantCulture);
                Assert.That(SleepSanctuarySolver.ResolvePresetBaseHz(preset), Is.EqualTo(expected).Within(tol), $"Preset {preset}");
            }

            var adaptiveCases = doc["adaptiveBioSyncCases"] as List<object>;
            Assert.That(adaptiveCases, Is.Not.Null.And.Not.Empty);
            foreach (object obj in adaptiveCases)
            {
                var c = (Dictionary<string, object>)obj;
                float relax = Convert.ToSingle(c["relaxationIndex01"], CultureInfo.InvariantCulture);
                float measured = Convert.ToSingle(c["measuredBreathHz"], CultureInfo.InvariantCulture);
                float expected = Convert.ToSingle(c["expectedHz"], CultureInfo.InvariantCulture);
                float tol = Convert.ToSingle(c["tolerance"], CultureInfo.InvariantCulture);
                float got = SleepSanctuarySolver.ComputeAdaptiveBreathRateHz(relax, measured);
                Assert.That(got, Is.EqualTo(expected).Within(tol), $"Adaptive case {c["id"]}");
                Assert.That(got, Is.InRange(SleepSanctuarySolver.MinBreathRateHz, SleepSanctuarySolver.MaxBreathRateHz));
            }

            var fadeCases = doc["exponentialFadeCases"] as List<object>;
            Assert.That(fadeCases, Is.Not.Null.And.Not.Empty);
            foreach (object obj in fadeCases)
            {
                var c = (Dictionary<string, object>)obj;
                float p = Convert.ToSingle(c["progress01"], CultureInfo.InvariantCulture);
                float expected = Convert.ToSingle(c["expectedGain"], CultureInfo.InvariantCulture);
                float tol = Convert.ToSingle(c["tolerance"], CultureInfo.InvariantCulture);
                Assert.That(SleepSanctuarySolver.ComputeExponentialFadeGain(p), Is.EqualTo(expected).Within(tol), $"Fade progress {p}");
            }

            var timelineCases = doc["stageTimelineCases"] as List<object>;
            Assert.That(timelineCases, Is.Not.Null.And.Not.Empty);
            foreach (object obj in timelineCases)
            {
                var c = (Dictionary<string, object>)obj;
                var prefs = new SleepSanctuaryPreferences
                {
                    timerMinutes = Convert.ToInt32(c["timerMinutes"], CultureInfo.InvariantCulture),
                    fadeOutMinutes = Convert.ToInt32(c["fadeOutMinutes"], CultureInfo.InvariantCulture),
                    softenNightLamp = true
                };
                SleepSanctuaryEvaluation eval = SleepSanctuarySolver.Evaluate(
                    prefs,
                    Convert.ToBoolean(c["isActive"]),
                    Convert.ToSingle(c["elapsedSeconds"], CultureInfo.InvariantCulture),
                    Convert.ToBoolean(c["forceFadeNow"]),
                    0f,
                    SleepBioSignalSample.Unavailable,
                    1_767_100_000.0,
                    0.2f);
                var expectedStage = (SleepSanctuaryStage)Enum.Parse(typeof(SleepSanctuaryStage), c["expectedStage"].ToString());
                Assert.That(eval.Stage, Is.EqualTo(expectedStage), $"Stage case {c["id"]}");
                float minGain = Convert.ToSingle(c["expectedAudioGainMin"], CultureInfo.InvariantCulture);
                float maxGain = Convert.ToSingle(c["expectedAudioGainMax"], CultureInfo.InvariantCulture);
                Assert.That(eval.AudioFadeGain01, Is.InRange(minGain, maxGain), $"Audio gain case {c["id"]}");
                Assert.That(eval.ShouldLockAsmrPose, Is.EqualTo(Convert.ToBoolean(c["expectedAsmrLock"])));
                Assert.That(eval.ShouldMuteEndChime, Is.True);
                Assert.That(eval.WarmthTintR, Is.InRange(0.82f, 1.18f));
                Assert.That(eval.WarmthTintG, Is.InRange(0.82f, 1.18f));
                Assert.That(eval.WarmthTintB, Is.InRange(0.82f, 1.18f));
            }

            var rateCases = doc["ambientHearthRateLimitCases"] as List<object>;
            foreach (object obj in rateCases)
            {
                var c = (Dictionary<string, object>)obj;
                long lastMs = Convert.ToInt64(c["lastUpdateMs"], CultureInfo.InvariantCulture);
                long nowMs = Convert.ToInt64(c["nowMs"], CultureInfo.InvariantCulture);
                bool expected = Convert.ToBoolean(c["expectedAllowed"]);
                Assert.That(SleepSanctuarySolver.ShouldAllowAmbientHearthUpdate(lastMs, nowMs), Is.EqualTo(expected));
            }

            var hrvCases = doc["hrvNormalizationCases"] as List<object>;
            foreach (object obj in hrvCases)
            {
                var c = (Dictionary<string, object>)obj;
                float rmssd = Convert.ToSingle(c["rmssdMs"], CultureInfo.InvariantCulture);
                float hr = Convert.ToSingle(c["heartRateBpm"], CultureInfo.InvariantCulture);
                float min = Convert.ToSingle(c["expectedMin"], CultureInfo.InvariantCulture);
                float max = Convert.ToSingle(c["expectedMax"], CultureInfo.InvariantCulture);
                float got = SleepSanctuarySolver.NormalizeHrvAndHrToRelaxationScalar(rmssd, hr);
                Assert.That(got, Is.InRange(min, max));
            }
        }

        [Test]
        public void NonMedicalWellnessNotice_PassesLanternGuardrailsF5AuditWithoutModification()
        {
            var prefs = new LanternGuardrailsPreferences();
            prefs.Sanitize();
            LanternReplyAuditResult audit = LanternGuardrailsSolver.AuditCompanionReply(
                SleepSanctuarySolver.NonMedicalWellnessNotice,
                prefs);
            Assert.That(audit.WasModified, Is.False, "C6 wellness notice must be F5-clean without manipulation or medical claims.");
            Assert.That(SleepSanctuarySolver.NonMedicalWellnessNotice.ToLowerInvariant(), Does.Contain("not a medical device"));
            Assert.That(SleepSanctuarySolver.NonMedicalWellnessNotice.ToLowerInvariant(), Does.Contain("never saved to disk"));
        }

        [Test]
        public void OrganicLayerEvaluator_LegacyDefaultBitExact_AndSmoothBreathOverride()
        {
            var legacy = new OrganicLayerEvaluator();
            var entrained = new OrganicLayerEvaluator();

            legacy.StepInputs(0.05f, false, false, 0f, false, false, Vector2.zero, Vector2.zero);
            entrained.StepInputs(0.05f, false, false, 0f, false, false, Vector2.zero, Vector2.zero);

            Vector3 legDefault = legacy.EvaluateAdditiveEulerRad("chest", 3.25f, 1.0f, 1.0f, true);
            Vector3 entDefault = entrained.EvaluateAdditiveEulerRad("chest", 3.25f, 1.0f, 1.0f, true);
            Assert.That(entDefault.x, Is.EqualTo(legDefault.x).Within(1e-7f), "Override <= 0 must match legacy 1.76 rad/s bit-for-bit.");

            entrained.BreathRateHzOverride = SleepSanctuarySolver.Coherent55Hz;
            Assert.That(entrained.BreathRateHzOverride, Is.EqualTo(SleepSanctuarySolver.Coherent55Hz).Within(1e-5f));
            for (int i = 0; i < 30; i++)
            {
                entrained.StepInputs(0.1f, false, false, 0f, false, false, Vector2.zero, Vector2.zero);
            }
            Vector3 slowBreath = entrained.EvaluateAdditiveEulerRad("chest", 3.25f, 1.0f, 1.0f, true);
            Assert.That(Mathf.Abs(slowBreath.x - legDefault.x), Is.GreaterThan(0.001f));

            entrained.BreathRateHzOverride = 0f;
            Vector3 restored = entrained.EvaluateAdditiveEulerRad("chest", 3.25f, 1.0f, 1.0f, true);
            Assert.That(restored.x, Is.EqualTo(legDefault.x).Within(1e-7f));
        }

        [Test]
        public void Service_PersistsPreferencesOnly_EnforcesRamOnlyBiometrics_AndSmoothlyFadesToSilence()
        {
            var repo = new DesktopStateRepository(_tempDir);
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            using var mixer = new MiyukiSoundscapeMixer(_tempDir);
            mixer.Initialize(new CompanionContext(clock: clock, eventBus: bus));
            int hearthCalls = 0;
            using var hearth = new LocalAmbientHearthClient((url, json, pin) =>
            {
                hearthCalls++;
                return true;
            });

            bool lastWarmActive = false;
            float lastWarmR = 1f;
            using var svc = new SleepSanctuaryService(
                repo,
                bridge: null,
                voiceManager: null,
                soundscapeMixer: mixer,
                ambientHearth: hearth,
                ambientHearthConfigProbe: () => (true, "192.168.1.55", 443, string.Empty),
                eventBus: bus,
                clock: clock,
                onWarmthTintChanged: (r, g, b, active) => { lastWarmR = r; lastWarmActive = active; });

            Assert.That(svc.IsActive, Is.False);
            svc.SetPreset(SleepBreathPreset.AdaptiveBioSync);
            svc.SetTimerMinutes(20);
            svc.SetAllowAmbientHearthDim(true);

            // Opt-in LAN HRV scalar rejected while toggle is OFF
            string rejected = svc.ReceiveEphemeralLanBioJson($"{{\"schemaVersion\":1,\"relaxationIndex01\":0.85,\"sentAtUtcMs\":{clock.UtcNowMs},\"ttlMs\":45000}}");
            Assert.That(rejected, Does.Contain("\"accepted\":false"));

            svc.SetAllowLanHrvScalar(true);
            svc.SetAllowMicPacedBreathing(true);
            svc.StartSanctuary();
            Assert.That(svc.IsActive, Is.True);
            Assert.That(lastWarmActive, Is.True);
            Assert.That(lastWarmR, Is.InRange(0.82f, 1.18f));
            Assert.That(hearthCalls, Is.EqualTo(1), "First Ambient Hearth dim should fire.");

            // Immediate 2nd tick within 20 ms must respect <= 10 Hz rate clamp
            clock.UtcNowMs += 20;
            svc.Tick(0.02f);
            Assert.That(hearthCalls, Is.EqualTo(1), "Rate limiter must cap Ambient Hearth updates to <= 10 Hz.");

            // Fail-closed JSON hardening: reject boolean, stale timestamp, oversize, and invalid TTL
            Assert.That(svc.ReceiveEphemeralLanBioJson($"{{\"schemaVersion\":1,\"relaxationIndex01\":true,\"sentAtUtcMs\":{clock.UtcNowMs},\"ttlMs\":45000}}"), Does.Contain("\"accepted\":false"));
            Assert.That(svc.ReceiveEphemeralLanBioJson($"{{\"schemaVersion\":1,\"relaxationIndex01\":0.8,\"sentAtUtcMs\":{clock.UtcNowMs - 120_000},\"ttlMs\":45000}}"), Does.Contain("\"accepted\":false"));
            Assert.That(svc.ReceiveEphemeralLanBioJson($"{{\"schemaVersion\":1,\"relaxationIndex01\":0.8,\"sentAtUtcMs\":{clock.UtcNowMs},\"ttlMs\":500}}"), Does.Contain("\"accepted\":false"));
            Assert.That(svc.ReceiveEphemeralLanBioJson(new string(' ', LanMeshProtocol.MaxSleepBioJsonBytes + 16)), Does.Contain("\"accepted\":false"));

            // Accept fresh RAM-only LAN HRV scalar and advance past Settling (90s) via 5s-clamped ticks
            string accepted = svc.ReceiveEphemeralLanBioJson($"{{\"schemaVersion\":1,\"relaxationIndex01\":0.92,\"sentAtUtcMs\":{clock.UtcNowMs},\"ttlMs\":45000}}");
            Assert.That(accepted, Does.Contain("\"accepted\":true"));
            clock.UtcNowMs += 150;
            for (int i = 0; i < 24; i++) svc.Tick(5f);
            Assert.That(svc.HasActiveBioSignal, Is.True);
            Assert.That(svc.LastEvaluation.ActiveBioSource, Is.EqualTo(SleepBioSourceKind.LanHrvScalar));
            Assert.That(svc.LastEvaluation.TargetBreathRateHz, Is.LessThan(0.09f));

            // Feed synthetic 0.125 Hz (8 s period) mic RMS swell into RAM ring buffer
            for (int i = 0; i < 64; i++)
            {
                clock.UtcNowMs += 250;
                float tSec = i * 0.25f;
                float rms = 0.08f + 0.07f * Mathf.Sin(2f * Mathf.PI * 0.125f * tSec);
                svc.IngestMicRmsSample(Mathf.Max(0.01f, rms));
            }
            Assert.That(svc.BufferedMicRmsSampleCount, Is.GreaterThanOrEqualTo(16));

            // Trigger Fade Now and advance past fadeOutMinutes into SilentSleep (0.0 audio) via 5s-clamped ticks
            svc.TriggerFadeNow();
            for (int i = 0; i < 80; i++)
            {
                clock.UtcNowMs += 5_000;
                svc.Tick(5f);
            }
            Assert.That(svc.LastEvaluation.Stage, Is.EqualTo(SleepSanctuaryStage.SilentSleep));
            Assert.That(svc.LastEvaluation.AudioFadeGain01, Is.EqualTo(0f));
            Assert.That(svc.LastEvaluation.PinkSleepBed01, Is.EqualTo(0f));
            Assert.That(svc.LastEvaluation.LullabyWarmth01, Is.EqualTo(0f));

            // Verify ambient layer obeys sleepFadeGain == 0f (no silence leak!)
            for (int i = 0; i < 16; i++) mixer.Tick(0.25f);
            mixer.SetAmbientLayerVolume(AmbientLayerKind.Rain, 0.7f);
            if (mixer.AmbientAudioSources.TryGetValue(AmbientLayerKind.Rain, out AudioSource rainSrc) && rainSrc != null)
            {
                Assert.That(rainSrc.volume, Is.LessThanOrEqualTo(0.01f), "Ambient slider must stay silent during SilentSleep.");
            }

            // OnHostPaused / StopSanctuary unconditionally purges all RAM buffers
            svc.OnHostPaused();
            Assert.That(svc.BufferedMicRmsSampleCount, Is.EqualTo(0));
            Assert.That(svc.HasActiveBioSignal, Is.False);

            // Verify persisted preferences file contains preferences ONLY (zero biometrics/HRV/RMS)
            string persistedJson = JsonUtility.ToJson(repo.LoadSleepSanctuaryPreferences());
            Assert.That(persistedJson, Does.Not.Contain("relaxation"));
            Assert.That(persistedJson, Does.Not.Contain("rmssd"));
            Assert.That(persistedJson, Does.Not.Contain("heartRate"));
            Assert.That(persistedJson, Does.Not.Contain("micRms"));
            Assert.That(repo.LoadSleepSanctuaryPreferences().timerMinutes, Is.EqualTo(20));

            // DND event cleanly stops sanctuary, clears warmth, and smoothly restores user ambient slider
            bus.Publish(new FullscreenDndChangedEvent(true));
            Assert.That(svc.IsActive, Is.False);
            Assert.That(lastWarmActive, Is.False);
            for (int i = 0; i < 16; i++) mixer.Tick(0.25f);
            if (mixer.AmbientAudioSources.TryGetValue(AmbientLayerKind.Rain, out AudioSource restoredRain) && restoredRain != null)
            {
                Assert.That(restoredRain.volume, Is.EqualTo(0.7f).Within(0.02f), "User Rain ambient slider must restore non-destructively after Sleep Sanctuary ends.");
            }
        }
    }
}
