using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopF4GentleSenseTests
    {
        private string _tempDir;

        private sealed class FixedClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1_767_100_000_000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 30, 14, 0, 0, DateTimeKind.Local);
            public DateTime UtcNow => DateTimeOffset.FromUnixTimeMilliseconds(UtcNowMs).UtcDateTime;
            public float RealtimeSinceStartup { get; set; } = 10f;
        }

        private sealed class StubIdleWindowAdapter : IWindowNativeAdapter, IWin32LongevityProbe
        {
            public double IdleSeconds { get; set; } = 5.0;
            public bool FullscreenActive { get; set; }

            public event Action<TrayMenuCommand> OnTrayCommand { add { } remove { } }
            public event Action OnSummonHotkeyPressed { add { } remove { } }
            public event Action OnPushToTalkHotkeyPressed { add { } remove { } }
            public event Action OnDisplayChanged { add { } remove { } }

            public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough) { }
            public void SetClickThrough(bool clickThrough) { }
            public void ShowWindow(bool visible) { }
            public bool IsWindowVisible() => true;
            public bool IsWindowMinimized() => false;
            public WindowRect GetWindowRect() => new WindowRect(0, 0, 1280, 720);
            public void SetWindowRect(int x, int y, int width, int height) { }
            public Vector2Int GetCursorScreenPos() => Vector2Int.zero;
            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) { cx = cy = cw = ch = 0; return false; }
            public bool IsFullscreenAppActive() => FullscreenActive;
            public IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1") };
            public MonitorWorkArea GetPrimaryWorkArea() => new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1");
            public MonitorWorkArea GetCurrentMonitorWorkArea() => GetPrimaryWorkArea();
            public void ShowTrayIcon(string tooltip) { }
            public void UpdateTrayMenuState(bool isVisible, DesktopWindowMode mode, bool clickThroughLocked, bool focusTimerRunning = false) { }
            public void HideTrayIcon() { }
            public bool RegisterSummonHotkey() => true;
            public void UnregisterSummonHotkey() { }
            public bool RegisterPushToTalkHotkey() => true;
            public void UnregisterPushToTalkHotkey() { }
            public string OpenFileDialog(string title, string filter, string defaultExt) => null;
            public string SaveFileDialog(string title, string filter, string defaultExt, string defaultFileName) => null;
            public void ProcessNativeMessages() { }
            public void Dispose() { }

            public bool TryGetSystemIdleSeconds(out double idleSeconds)
            {
                idleSeconds = IdleSeconds;
                return true;
            }

            public bool TryGetPowerStatus(out bool onAcPower, out int batteryPercent)
            {
                onAcPower = true;
                batteryPercent = 100;
                return true;
            }

            public bool TryGetMemoryStatus(out float memoryLoadPercent, out ulong availablePhysicalMb)
            {
                memoryLoadPercent = 32f;
                availablePhysicalMb = 16384UL;
                return true;
            }
        }

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiF4Edit_" + Guid.NewGuid().ToString("N"));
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

        private static string ResolveGoldenPath()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            return Path.Combine(repoRoot, "tests", "golden", "f4_gentle_sense_vectors.json");
        }

        private static float[] GenerateSine(int sampleRate, float freqHz, float amplitude, int length)
        {
            var buf = new float[length];
            for (int i = 0; i < length; i++)
            {
                buf[i] = amplitude * Mathf.Sin(2f * Mathf.PI * freqHz * i / sampleRate);
            }
            return buf;
        }

        [Test]
        public void GoldenVectors_PitchEstimation_AndEvaluations_Match1To1()
        {
            string path = ResolveGoldenPath();
            Assert.That(File.Exists(path), Is.True, $"Missing golden file at {path}");
            Assert.That(MiniJson.TryDeserialize(File.ReadAllText(path), out object rawObj, out string err), Is.True, err);
            var doc = (Dictionary<string, object>)rawObj;

            // 1. Pitch estimation vectors (including 260/330/400 Hz subharmonic regression tests)
            var pVectors = (List<object>)doc["pitchEstimationVectors"];
            Assert.That(pVectors.Count, Is.GreaterThanOrEqualTo(5));
            foreach (object item in pVectors)
            {
                var d = (Dictionary<string, object>)item;
                string id = Convert.ToString(d["id"]);
                int sr = Convert.ToInt32(d["sampleRate"]);
                float freq = Convert.ToSingle(d["frequencyHz"]);
                float amp = Convert.ToSingle(d["amplitude"]);
                int len = Convert.ToInt32(d["length"]);
                float[] pcm = GenerateSine(sr, freq, amp, len);
                GentleSenseVocalFeatureSample sample = GentleSenseSolver.AnalyzeVocalPcmFrame(pcm, 0, len, sr, 1000.0);
                bool expVoiced = Convert.ToBoolean(d["expectedVoiced"]);
                Assert.That(sample.IsVoiced, Is.EqualTo(expVoiced), id);
                if (expVoiced)
                {
                    Assert.That(sample.F0Hz, Is.InRange(Convert.ToSingle(d["expectedF0HzMin"]), Convert.ToSingle(d["expectedF0HzMax"])), id);
                }
            }

            // 2. Evaluation vectors
            var eVectors = (List<object>)doc["evaluationVectors"];
            Assert.That(eVectors.Count, Is.GreaterThanOrEqualTo(6));
            foreach (object item in eVectors)
            {
                var d = (Dictionary<string, object>)item;
                string id = Convert.ToString(d["id"]);
                var pDict = (Dictionary<string, object>)d["preferences"];
                var prefs = new GentleSensePreferences
                {
                    masterOptIn = Convert.ToBoolean(pDict["masterOptIn"]),
                    vocalProsodyEnabled = Convert.ToBoolean(pDict["vocalProsodyEnabled"]),
                    cadenceTimestampsEnabled = Convert.ToBoolean(pDict["cadenceTimestampsEnabled"]),
                    feedMoodWeatherEnabled = Convert.ToBoolean(pDict["feedMoodWeatherEnabled"]),
                    gentleBreakNudgesEnabled = Convert.ToBoolean(pDict["gentleBreakNudgesEnabled"]),
                    sensitivityProfile = Convert.ToString(pDict["sensitivityProfile"]),
                    nudgeCooldownMinutes = Convert.ToInt32(pDict["nudgeCooldownMinutes"])
                };

                var f0List = (List<object>)d["vocalF0Hz"];
                var rmsList = (List<object>)d["vocalRms01"];
                var vocalSamples = new List<GentleSenseVocalFeatureSample>(f0List.Count);
                for (int i = 0; i < f0List.Count; i++)
                {
                    vocalSamples.Add(new GentleSenseVocalFeatureSample(
                        1000.0 + i * 0.5,
                        Convert.ToSingle(f0List[i]),
                        Convert.ToSingle(rmsList[i]),
                        true));
                }

                var rawCad = (List<object>)d["cadenceIntervalsSec"];
                var cadIntervals = new List<float>(rawCad.Count);
                for (int i = 0; i < rawCad.Count; i++) cadIntervals.Add(Convert.ToSingle(rawCad[i]));

                GentleSenseEvaluation eval = GentleSenseSolver.Evaluate(
                    prefs,
                    vocalSamples,
                    cadIntervals,
                    Convert.ToSingle(d["continuousSessionMinutes"]),
                    Convert.ToInt32(d["localHour"]),
                    1020.0,
                    0.0,
                    Convert.ToBoolean(d["isAsmrActive"]),
                    Convert.ToBoolean(d["isFullscreenDndActive"]));

                Assert.That(GentleSenseSolver.ToTierString(eval.Tier), Is.EqualTo(Convert.ToString(d["expectedTier"])), id);
                Assert.That(eval.ShouldSuggestGentleBreak, Is.EqualTo(Convert.ToBoolean(d["expectedSuggestBreak"])), id);
                Assert.That(eval.WarmthTintR, Is.InRange(0.82f, 1.18f), id);
                Assert.That(eval.WarmthTintG, Is.InRange(0.82f, 1.18f), id);
                Assert.That(eval.WarmthTintB, Is.InRange(0.82f, 1.18f), id);
                if (d.TryGetValue("expectedRelaxationIndex01", out object expRel))
                {
                    Assert.That(eval.RelaxationIndex01, Is.EqualTo(Convert.ToSingle(expRel)).Within(1e-4f), id);
                }
                if (d.TryGetValue("expectedFatigueMin", out object expMin))
                {
                    Assert.That(eval.FatigueScore01, Is.GreaterThanOrEqualTo(Convert.ToSingle(expMin)), id);
                }
                if (d.TryGetValue("expectedFatigueMax", out object expMax))
                {
                    Assert.That(eval.FatigueScore01, Is.LessThanOrEqualTo(Convert.ToSingle(expMax)), id);
                }
            }
        }

        [Test]
        public void Service_PrivacyKillSwitches_WarmthTint_AsmrGate_IdleEpoch_AndCalibrationGuards()
        {
            var clock = new FixedClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, clock: clock, eventBus: bus);
            var idleStub = new StubIdleWindowAdapter { IdleSeconds = 4.0 };
            bool asmrFlag = false;
            bool warmthActive = false;
            Color lastWarmth = Color.white;

            using var svc = new GentleSenseFatigueService(
                repo,
                idleStub,
                bus,
                clock,
                isAsmrProbe: () => asmrFlag,
                onWarmthTintChanged: (r, g, b, active) =>
                {
                    warmthActive = active;
                    lastWarmth = new Color(r, g, b, 1f);
                });

            Assert.That(svc.MasterOptIn, Is.False, "F4 Gentle Sense must default to opt-in OFF.");
            Assert.That(svc.IsAvailable, Is.False);
            Assert.That(svc.TryGetRelaxationIndex01(), Is.EqualTo(-1f));

            // Opted out: PCM & timestamps are ignored cleanly
            float[] monotonePcm = GenerateSine(16000, 180f, 0.04f, 4096);
            Assert.That(svc.IngestVocalUtterancePcm(monotonePcm, 16000), Is.EqualTo(0));
            svc.RecordInteractionTimestamp();
            Assert.That(svc.RamVocalSampleCount, Is.EqualTo(0));
            Assert.That(svc.RamCadenceTimestampCount, Is.EqualTo(0));

            // Opt in: a SINGLE 256 ms utterance pushes <= 2 spaced frames -> stays WarmingUp (zero single-word false positive)
            svc.SetMasterOptIn(true);
            double t0 = clock.UtcNowMs / 1000.0;
            int firstWord = svc.IngestVocalUtterancePcm(monotonePcm, 16000, epochSecOverride: t0 - 14.0);
            Assert.That(firstWord, Is.InRange(1, 2));
            Assert.That(svc.GetLastEvaluation().Tier, Is.EqualTo(GentleSenseTier.WarmingUp));

            // 3 separate utterances + erratic cadence reach RestRecommended + emit cel-safe warmth tint
            svc.IngestVocalUtterancePcm(monotonePcm, 16000, epochSecOverride: t0 - 12.0);
            svc.IngestVocalUtterancePcm(monotonePcm, 16000, epochSecOverride: t0 - 10.0);
            double[] erraticOffsets = { -10.0, -9.86, -7.0, -6.86, -3.5, -3.35, -0.4, -0.25 };
            for (int i = 0; i < erraticOffsets.Length; i++) svc.RecordInteractionTimestamp(t0 + erraticOffsets[i]);

            GentleSenseEvaluation eval = svc.EvaluateNow(
                allowNudgeEmit: false,
                localHourOverride: 1,
                continuousSessionMinutesOverride: 95f,
                nowEpochSecOverride: t0);
            Assert.That(eval.Tier, Is.EqualTo(GentleSenseTier.RestRecommended));
            Assert.That(eval.HasSufficientSignal, Is.True);
            Assert.That(svc.IsAvailable, Is.True);
            Assert.That(svc.TryGetRelaxationIndex01(), Is.InRange(0f, 0.35f));
            Assert.That(warmthActive, Is.True);
            Assert.That(lastWarmth.r, Is.GreaterThan(1.0f).And.LessThanOrEqualTo(1.18f));
            Assert.That(lastWarmth.b, Is.LessThan(1.0f).And.GreaterThanOrEqualTo(0.82f));
            Assert.That(eval.GlassBoxSummary, Does.Contain("vocal flatness"));
            Assert.That(eval.GlassBoxSummary, Does.Contain("cadence pauses"));

            // Calibration REFUSES to poison baseline while Tier == RestRecommended
            Assert.That(svc.CalibrateBaselineFromCurrentRam(nowEpochSecOverride: t0), Is.False);

            // Idle probe tracks continuous steady typing (0.05 -> 0.09 -> 0.14 across 1s ticks) via OS last-input epoch
            int beforeCad = svc.RamCadenceTimestampCount;
            clock.UtcNowMs += 1100L;
            svc.Tick(1.1f); // seeds _lastObservedInputEpochSec (idle=4.0)
            idleStub.IdleSeconds = 0.05;
            clock.UtcNowMs += 1100L;
            svc.Tick(1.1f);
            idleStub.IdleSeconds = 0.09; // slightly larger idleSec, but lastInputEpoch advanced +1.06s!
            clock.UtcNowMs += 1100L;
            svc.Tick(1.1f);
            Assert.That(svc.RamCadenceTimestampCount, Is.EqualTo(beforeCad + 2));

            // Option 1 ASMR gates vocal ingestion and clears warmth tint
            asmrFlag = true;
            bus.Publish(new AsmrSpatialModeChangedEvent(true));
            Assert.That(warmthActive, Is.False);
            Assert.That(svc.IngestVocalUtterancePcm(monotonePcm, 16000), Is.EqualTo(0));
            asmrFlag = false;
            bus.Publish(new AsmrSpatialModeChangedEvent(false));

            // Per-signal kill switch immediately purges ONLY its own RAM ring buffer
            Assert.That(svc.RamVocalSampleCount, Is.GreaterThan(0));
            Assert.That(svc.RamCadenceTimestampCount, Is.GreaterThan(0));
            svc.SetVocalProsodyEnabled(false);
            Assert.That(svc.RamVocalSampleCount, Is.EqualTo(0));
            Assert.That(svc.RamCadenceTimestampCount, Is.GreaterThan(0));
            svc.SetCadenceTimestampsEnabled(false);
            Assert.That(svc.RamCadenceTimestampCount, Is.EqualTo(0));
            svc.SetVocalProsodyEnabled(true);
            svc.SetCadenceTimestampsEnabled(true);

            // Fresh expressive F0 + steady cadence calibrates scalar baseline cleanly
            double tFresh = clock.UtcNowMs / 1000.0;
            float[] expressiveF0s = { 165f, 235f, 190f, 260f, 175f, 245f };
            for (int i = 0; i < expressiveF0s.Length; i++)
            {
                svc.RecordVocalScalarSample(expressiveF0s[i], 0.60f, true, epochSecOverride: tFresh - 5.0 + i * 0.4);
            }
            for (int i = 0; i < 8; i++)
            {
                svc.RecordInteractionTimestamp(tFresh - 4.0 + i * 0.25);
            }
            Assert.That(svc.CalibrateBaselineFromCurrentRam(nowEpochSecOverride: tFresh), Is.True);

            // Persisted file exists and holds ONLY preferences (zero telemetry/timestamps)
            string datPath = Path.Combine(_tempDir, DesktopStateRepository.GentleSenseFileName);
            Assert.That(File.Exists(datPath), Is.True);
            string storedRaw = File.ReadAllText(datPath);
            Assert.That(storedRaw, Does.Contain("masterOptIn"));
            Assert.That(storedRaw, Does.Not.Contain("vocalRing"));
            Assert.That(storedRaw, Does.Not.Contain("cadenceRing"));

            // Mood Weather kill switch immediately returns -1f sentinel and clears warmth
            svc.SetFeedMoodWeatherEnabled(false);
            Assert.That(svc.IsAvailable, Is.False);
            Assert.That(svc.TryGetRelaxationIndex01(), Is.EqualTo(-1f));
            Assert.That(warmthActive, Is.False);
            svc.SetFeedMoodWeatherEnabled(true);

            // PurgeRamBuffers wipes RAM ring buffers instantaneously
            svc.PurgeRamBuffers();
            Assert.That(svc.RamVocalSampleCount, Is.EqualTo(0));
            Assert.That(svc.RamCadenceTimestampCount, Is.EqualTo(0));
            Assert.That(svc.TryGetRelaxationIndex01(), Is.EqualTo(-1f));

            // Locked DTO counts untouched
            Assert.That(typeof(DesktopSettingsDto).GetFields(BindingFlags.Public | BindingFlags.Instance).Length, Is.EqualTo(82));
            Assert.That(typeof(CompanionSettingsDto).GetFields(BindingFlags.Public | BindingFlags.Instance).Length, Is.EqualTo(24));
        }
    }
}
