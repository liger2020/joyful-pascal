using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopC14MoodWeatherTests
    {
        [Serializable] private sealed class GoldenPresetDef { public string id; public string weather; public float base_density; public float[] tint; }
        [Serializable] private sealed class GoldenSignalInput
        {
            public string mood;
            public float energy01;
            public string routine_slot;
            public string pomodoro_phase;
            public bool just_completed_focus;
            public float uninterrupted_focus_min;
            public float recent_sentiment01;
            public float hrv_relaxation01;
            public bool asmr_active;
            public string thermal_tier;
            public float intensity_scale;
        }
        [Serializable] private sealed class GoldenSolverCase
        {
            public string name;
            public GoldenSignalInput input;
            public string expected_preset;
            public string expected_weather;
            public float expected_density;
            public float expected_rain_audio;
        }
        [Serializable] private sealed class GoldenHystStep
        {
            public double now_epoch;
            public float dt;
            public string candidate;
            public bool auto_enabled;
            public bool manual_lock;
            public string expected_active;
            public bool expected_switched;
        }
        [Serializable] private sealed class GoldenHystSeq
        {
            public string initial_preset;
            public double initial_transition_epoch;
            public GoldenHystStep[] steps;
        }
        [Serializable] private sealed class GoldenC14Doc
        {
            public string feature_id;
            public double hysteresis_min_seconds;
            public float dwell_seconds;
            public GoldenPresetDef[] preset_definitions;
            public GoldenSolverCase[] solver_cases;
            public GoldenHystSeq hysteresis_sequence;
        }

        private sealed class FakeBiometricSource : IMoodBiometricSignalSource
        {
            public bool IsAvailable { get; set; }
            public float Value { get; set; }
            public float TryGetRelaxationIndex01() => Value;
        }

        private sealed class FixedClock : ISystemClock
        {
            public DateTime UtcNow { get; set; } = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
            public long UtcNowMs => new DateTimeOffset(UtcNow).ToUnixTimeMilliseconds();
            public DateTime LocalNow => UtcNow.ToLocalTime();
            public float RealtimeSinceStartup => 0f;
        }

        private string _tempDir;
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiC14Edit_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [Test]
        public void C14_GoldenVectors_PresetsSolverAnd300sHysteresis_MatchExactly()
        {
            string goldenPath = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "..", "tests", "golden", "c14_mood_weather_engine_vectors.json"));
            Assert.That(File.Exists(goldenPath), Is.True);
            var doc = JsonUtility.FromJson<GoldenC14Doc>(File.ReadAllText(goldenPath, Encoding.UTF8));
            Assert.That(doc, Is.Not.Null);
            Assert.That(doc.feature_id, Is.EqualTo("C14"));
            Assert.That(doc.hysteresis_min_seconds, Is.EqualTo(300.0).Within(1e-5));

            foreach (var p in doc.preset_definitions)
            {
                var spec = MoodWeatherSolver.BuildPresetSpec(MoodWeatherSolver.ParsePreset(p.id), 1.0f, "nominal");
                Assert.That(spec.BounceTint.r, Is.InRange(0.82f, 1.18f));
                Assert.That(spec.BounceTint.g, Is.InRange(0.82f, 1.18f));
                Assert.That(spec.BounceTint.b, Is.InRange(0.82f, 1.18f));
                Assert.That(spec.Density01, Is.EqualTo(p.base_density).Within(1e-4f));
            }

            Assert.That(doc.solver_cases.Length, Is.EqualTo(8));
            foreach (var c in doc.solver_cases)
            {
                var sig = new MoodWeatherSignalInput
                {
                    MoodKind = c.input.mood,
                    Energy01 = c.input.energy01,
                    RoutineSlot = c.input.routine_slot,
                    PomodoroPhase = c.input.pomodoro_phase,
                    JustCompletedFocusSprint = c.input.just_completed_focus,
                    UninterruptedFocusMinutes = c.input.uninterrupted_focus_min,
                    RecentSentiment01 = c.input.recent_sentiment01,
                    OptionalHrvRelaxation01 = c.input.hrv_relaxation01,
                    AsmrActive = c.input.asmr_active,
                    ThermalTier = c.input.thermal_tier,
                    IntensityScale = c.input.intensity_scale
                };
                MoodWeatherAtmosphereSpec got = MoodWeatherSolver.Evaluate(in sig);
                Assert.That(MoodWeatherSolver.ToConfigString(got.Preset), Is.EqualTo(c.expected_preset), c.name);
                Assert.That(got.Weather.ToString(), Is.EqualTo(c.expected_weather), c.name);
                Assert.That(got.Density01, Is.EqualTo(c.expected_density).Within(1e-4f), c.name);
                Assert.That(got.RainAudioOffset, Is.EqualTo(c.expected_rain_audio).Within(1e-4f), c.name);
            }

            var hyst = new MoodWeatherHysteresisState
            {
                ActivePreset = MoodWeatherSolver.ParsePreset(doc.hysteresis_sequence.initial_preset),
                PendingPreset = MoodWeatherSolver.ParsePreset(doc.hysteresis_sequence.initial_preset),
                LastTransitionEpochSec = doc.hysteresis_sequence.initial_transition_epoch,
                PendingDwellSec = 0f,
                HasInitialized = true
            };
            foreach (var step in doc.hysteresis_sequence.steps)
            {
                bool switched = MoodWeatherSolver.StepHysteresis(
                    ref hyst,
                    MoodWeatherSolver.ParsePreset(step.candidate),
                    step.now_epoch,
                    step.dt,
                    step.auto_enabled,
                    step.manual_lock,
                    doc.hysteresis_min_seconds,
                    doc.dwell_seconds);
                Assert.That(switched, Is.EqualTo(step.expected_switched));
                Assert.That(MoodWeatherSolver.ToConfigString(hyst.ActivePreset), Is.EqualTo(step.expected_active));
            }
        }

        [Test]
        public void C14_ServiceOptInDefault_ManualLock_NonDestructiveSoundscape_AndPersistence()
        {
            var eventBus = new CompanionEventBus();
            var clock = new FixedClock();
            var soundscape = new MiyukiSoundscapeMixer(_tempDir);
            var ctx = new CompanionContext(clock, eventBus);
            soundscape.Initialize(ctx);

            // User keeps manual rain slider at 0.10
            var userSettings = new DesktopSettingsDto { ambientRainVolume = 0.10f };
            soundscape.ApplySettings(userSettings);
            Assert.That(soundscape.GetAmbientLayerVolume(AmbientLayerKind.Rain), Is.EqualTo(0.10f).Within(1e-4f));

            bool higherPriorityStage = false;
            using (var svc = new MoodWeatherEngineService(
                null,
                soundscape,
                null,
                null,
                null,
                eventBus,
                clock,
                _tempDir,
                isHigherPriorityStageActive: () => higherPriorityStage))
            {
                // Ethical F5 guardrail: opt-in Auto MUST default to OFF
                Assert.That(svc.AutoEnabled, Is.False);
                Assert.That(svc.ManualStageLock, Is.False);

                // Previewing IndigoRainFocus engages ManualStageLock and applies non-destructive audio overlay
                svc.PreviewManualPreset(MoodAtmospherePreset.IndigoRainFocus, lockStage: true, persist: true);
                for (int i = 0; i < 24; i++) soundscape.Tick(0.25f);
                Assert.That(svc.ManualStageLock, Is.True);
                Assert.That(svc.ActivePreset, Is.EqualTo(MoodAtmospherePreset.IndigoRainFocus));
                Assert.That(soundscape.GetAmbientLayerVolume(AmbientLayerKind.Rain), Is.EqualTo(0.10f).Within(1e-4f),
                    "Persisted manual rain volume must never be mutated by Mood Weather overlay.");
                Assert.That(soundscape.GetEffectiveAmbientLayerVolume(AmbientLayerKind.Rain), Is.GreaterThan(0.30f));

                // Manual Environment override clears audio overlay cleanly and restores exact manual volume
                svc.NotifyManualEnvironmentOverride("Weather");
                for (int i = 0; i < 24; i++) soundscape.Tick(0.25f);
                Assert.That(soundscape.GetEffectiveAmbientLayerVolume(AmbientLayerKind.Rain), Is.EqualTo(0.10f).Within(1e-4f));

                // Chat sentiment filter ignores ASSISTANT/MIYUKI lines and only samples USER lines
                float baseSentiment = svc.RecentSentiment01;
                eventBus.Publish(new ChatMessageAddedEvent(new ChatMessageDto { role = "MIYUKI", text = "I hope you are not stressed or overwhelmed!" }));
                Assert.That(svc.RecentSentiment01, Is.EqualTo(baseSentiment).Within(1e-5f),
                    "Assistant messages must not pollute user sentiment EMA.");
                eventBus.Publish(new ChatMessageAddedEvent(new ChatMessageDto { role = "USER", text = "I feel super stressed and overwhelmed today" }));
                Assert.That(svc.RecentSentiment01, Is.LessThan(baseSentiment - 0.04f));

                // Optional RAM-only biometric signal + Auto opt-in respects >=300s hysteresis & higher-priority Dance/Story yield
                var bio = new FakeBiometricSource { IsAvailable = true, Value = 0.08f };
                svc.SetOptionalBiometricSource(bio);
                svc.SetManualStageLock(false, persist: true);
                svc.SetAutoEnabled(true, persist: true);
                Assert.That(svc.AutoEnabled, Is.True);

                // Trigger a Pomodoro focus sprint completion (0 -> 1 cycles) so candidate shifts to GoldenSakuraFinish
                bio.Value = 0.90f;
                eventBus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.FocusWork, 60f, 0));
                eventBus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.ShortBreak, 300f, 1));

                double t0 = clock.UtcNowMs / 1000.0;
                // Yield to Dance/GroupDance/Story while higherPriorityStage == true
                higherPriorityStage = true;
                Assert.That(svc.StepEvaluation(25f, t0 + 360.0), Is.False, "Must yield while Dance/Story is active.");
                higherPriorityStage = false;

                // Blocked before 300s hysteresis expires
                Assert.That(svc.StepEvaluation(25f, t0 + 120.0), Is.False, "Must enforce >= 300s hysteresis.");
                // Commits once >= 300s hysteresis + >= 20s dwell elapsed
                Assert.That(svc.StepEvaluation(25f, t0 + 360.0), Is.True, "Must commit once >= 300s & dwell met.");
                Assert.That(svc.ActivePreset, Is.EqualTo(MoodAtmospherePreset.GoldenSakuraFinish));

                // ASMR sanctuary enter suppresses weather/rain immediately, and ASMR exit restores prior atmosphere cleanly
                eventBus.Publish(new AsmrSpatialModeChangedEvent(true));
                Assert.That(svc.ActiveSpec.Weather, Is.EqualTo(WeatherPreset.Clear));
                Assert.That(svc.ActiveSpec.RainAudioOffset, Is.EqualTo(0f).Within(1e-5f));
                eventBus.Publish(new AsmrSpatialModeChangedEvent(false));
                Assert.That(svc.ActiveSpec.Preset, Is.EqualTo(MoodAtmospherePreset.GoldenSakuraFinish));
                Assert.That(svc.ActiveSpec.Weather, Is.EqualTo(WeatherPreset.CherryBlossoms));
            }

            // Reload from sidecar JSON confirms persistence without touching DesktopSettingsDto (82 fields)
            using (var reloaded = new MoodWeatherEngineService(null, soundscape, null, null, null, eventBus, clock, _tempDir))
            {
                Assert.That(reloaded.AutoEnabled, Is.True);
                Assert.That(reloaded.ActivePreset, Is.EqualTo(MoodAtmospherePreset.GoldenSakuraFinish));
            }

            soundscape.Dispose();
        }
    }
}
