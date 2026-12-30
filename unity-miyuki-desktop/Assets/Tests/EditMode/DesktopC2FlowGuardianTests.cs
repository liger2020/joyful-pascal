using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopC2FlowGuardianTests
    {
        private string _tempDir;

        private sealed class FixedClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1_767_200_000_000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 30, 15, 0, 0, DateTimeKind.Local);
            public DateTime UtcNow => DateTimeOffset.FromUnixTimeMilliseconds(UtcNowMs).UtcDateTime;
            public float RealtimeSinceStartup { get; set; } = 10f;
        }

        private sealed class StubWindowMetadata : IForegroundWindowMetadataProvider
        {
            public string Title { get; set; } = "Program.cs - Visual Studio Code";
            public string ProcessName { get; set; } = "code.exe";
            public bool IsProtected { get; set; }

            public bool TryGetForegroundWindowMetadata(out string title, out string processName, out bool isProtectedProcess)
            {
                title = Title;
                processName = ProcessName;
                isProtectedProcess = IsProtected;
                return true;
            }
        }

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiC2Edit_" + Guid.NewGuid().ToString("N"));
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
            return Path.Combine(repoRoot, "tests", "golden", "c2_flow_guardian_vectors.json");
        }

        [Test]
        public void GoldenVectors_AllowlistAndOverloadHysteresis_Match1To1()
        {
            string path = ResolveGoldenPath();
            Assert.That(File.Exists(path), Is.True, $"Missing golden file at {path}");
            Assert.That(MiniJson.TryDeserialize(File.ReadAllText(path), out object rawObj, out string err), Is.True, err);
            var doc = (Dictionary<string, object>)rawObj;

            // 1. Fail-closed allowlist vectors
            var aVecs = (List<object>)doc["allowlistVectors"];
            Assert.That(aVecs.Count, Is.GreaterThanOrEqualTo(5));
            foreach (object item in aVecs)
            {
                var d = (Dictionary<string, object>)item;
                string id = Convert.ToString(d["id"]);
                var rawAllow = (List<object>)d["allowedProcesses"];
                var allow = new List<string>(rawAllow.Count);
                for (int i = 0; i < rawAllow.Count; i++) allow.Add(Convert.ToString(rawAllow[i]));

                FlowAppFilterResult res = FlowAppAllowlistFilter.Evaluate(
                    Convert.ToString(d["windowTitle"]),
                    Convert.ToString(d["processName"]),
                    Convert.ToBoolean(d["isProtectedProcess"]),
                    allow);

                Assert.That(res.IsAllowed, Is.EqualTo(Convert.ToBoolean(d["expectedAllowed"])), id);
                Assert.That(res.IsBlockedSensitive, Is.EqualTo(Convert.ToBoolean(d["expectedBlockedSensitive"])), id);
                Assert.That(res.Category.ToString(), Is.EqualTo(Convert.ToString(d["expectedCategory"])), id);
            }

            // 2. Cognitive overload hysteresis vectors
            var eVecs = (List<object>)doc["evaluationVectors"];
            Assert.That(eVecs.Count, Is.GreaterThanOrEqualTo(6));
            foreach (object item in eVecs)
            {
                var d = (Dictionary<string, object>)item;
                string id = Convert.ToString(d["id"]);
                var pDict = (Dictionary<string, object>)d["preferences"];
                var prefs = new FlowGuardianPreferences
                {
                    useGitBuildLogsConsent = Convert.ToBoolean(pDict["useGitBuildLogsConsent"]),
                    useCalendarConsent = Convert.ToBoolean(pDict["useCalendarConsent"]),
                    useGentleSenseFatigue = Convert.ToBoolean(pDict["useGentleSenseFatigue"]),
                    autoSipTeaOnRecovery = Convert.ToBoolean(pDict["autoSipTeaOnRecovery"]),
                    autoSoftenSoundscape = Convert.ToBoolean(pDict["autoSoftenSoundscape"])
                };

                var inDict = (Dictionary<string, object>)d["input"];
                var sig = new FlowGuardianSignalInput
                {
                    IsArmed = Convert.ToBoolean(inDict["isArmed"]),
                    ManualOverride = Enum.TryParse(Convert.ToString(inDict["manualOverride"]), true, out FlowManualOverride mo)
                        ? mo : FlowManualOverride.None,
                    WindowSwitchesPerMinute = Convert.ToSingle(inDict["windowSwitchesPerMinute"]),
                    BuildErrorCount = Convert.ToInt32(inDict["buildErrorCount"]),
                    BuildWarningCount = Convert.ToInt32(inDict["buildWarningCount"]),
                    UpcomingCalendarBlocksNext2h = Convert.ToInt32(inDict["upcomingCalendarBlocksNext2h"]),
                    GentleSenseFatigue01 = Convert.ToSingle(inDict["gentleSenseFatigue01"]),
                    PomodoroFocusMinutes = Convert.ToSingle(inDict["pomodoroFocusMinutes"]),
                    IsAsmrActive = Convert.ToBoolean(inDict["isAsmrActive"]),
                    IsFullscreenDndActive = Convert.ToBoolean(inDict["isFullscreenDndActive"]),
                    IsDanceOrSpeechActive = Convert.ToBoolean(inDict["isDanceOrSpeechActive"]),
                    IsColdHibernated = Convert.ToBoolean(inDict["isColdHibernated"])
                };

                FlowGuardianState initState = Enum.TryParse(Convert.ToString(d["initialState"]), true, out FlowGuardianState st)
                    ? st : FlowGuardianState.Disarmed;
                var hyst = new FlowGuardianHysteresisState
                {
                    ActiveState = initState,
                    PendingState = initState,
                    PendingDwellSec = 0f,
                    StateEnteredEpochSec = 1000.0
                };

                FlowGuardianEvaluation eval = FlowGuardianSolver.Evaluate(
                    prefs,
                    in sig,
                    ref hyst,
                    Convert.ToSingle(d["dtSeconds"]),
                    1030.0);

                Assert.That(FlowGuardianSolver.ToStateString(eval.State), Is.EqualTo(Convert.ToString(d["expectedState"])), id);
                Assert.That(eval.RecommendSippingTea, Is.EqualTo(Convert.ToBoolean(d["expectedRecommendSipTea"])), id);
                Assert.That(eval.WarmthTintR, Is.InRange(0.82f, 1.18f), id);
                Assert.That(eval.WarmthTintG, Is.InRange(0.82f, 1.18f), id);
                Assert.That(eval.WarmthTintB, Is.InRange(0.82f, 1.18f), id);

                if (d.TryGetValue("expectedDrumStrip01", out object expDrum))
                {
                    Assert.That(eval.DrumStrip01, Is.EqualTo(Convert.ToSingle(expDrum)).Within(1e-4f), id);
                }
                if (d.TryGetValue("expectedDrumStripMin", out object minDrum))
                {
                    Assert.That(eval.DrumStrip01, Is.GreaterThanOrEqualTo(Convert.ToSingle(minDrum)), id);
                }
                if (d.TryGetValue("expectedOverloadMin", out object minLoad))
                {
                    Assert.That(eval.OverloadScore01, Is.GreaterThanOrEqualTo(Convert.ToSingle(minLoad)), id);
                }
                if (d.TryGetValue("expectedOverloadMax", out object maxLoad))
                {
                    Assert.That(eval.OverloadScore01, Is.LessThanOrEqualTo(Convert.ToSingle(maxLoad)), id);
                }
            }
        }

        [Test]
        public void Service_DisarmedOnBoot_FailClosedAllowlist_AmbientHearthRateCap_WidgetAndMeshSync()
        {
            var clock = new FixedClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, clock: clock, eventBus: bus);
            var winMeta = new StubWindowMetadata();
            var widget = new WindowsWidgetSummaryService(repo, bus, clock, storageDirOverride: _tempDir);
            int hearthSentCount = 0;
            string lastHearthUrl = string.Empty;
            var hearth = new LocalAmbientHearthClient((url, json, pin) =>
            {
                hearthSentCount++;
                lastHearthUrl = url;
                return true;
            });

            // 1. Verify Ambient Hearth rejects hostnames, public IPs & malformed TLS pins (fail-closed), enforces <= 10 Hz cap even at epoch 0.0
            Assert.That(LocalAmbientHearthClient.TryBuildValidatedHttpsUrl("bulb.example.com", 443, out _, out _), Is.False);
            Assert.That(LocalAmbientHearthClient.TryBuildValidatedHttpsUrl("8.8.8.8", 443, out _, out _), Is.False);
            Assert.That(LocalAmbientHearthClient.TryBuildValidatedHttpsUrl("169.254.169.254", 443, out _, out _), Is.False);
            Assert.That(LocalAmbientHearthClient.TryBuildValidatedHttpsUrl("192.168.1.50", 443, out string validUrl, out _), Is.True);
            Assert.That(validUrl, Is.EqualTo("https://192.168.1.50:443/api/v1/ambient_hearth"));
            Assert.That(hearth.TrySendWarmth(true, "192.168.1.50", 443, "NOT_A_VALID_SHA256_PIN", 3200, 0.7f, 0.00, out _), Is.False, "Malformed TLS pin must fail closed.");

            Assert.That(hearth.TrySendWarmth(true, "192.168.1.50", 443, "", 3200, 0.7f, 0.00, out _), Is.True);
            Assert.That(hearth.TrySendWarmth(true, "192.168.1.50", 443, "", 3100, 0.65f, 0.05, out _), Is.False, "<= 10 Hz rate cap must block 50 ms repeat even at epoch 0.0");
            Assert.That(hearth.TrySendWarmth(true, "192.168.1.50", 443, "", 3000, 0.6f, 0.12, out _), Is.True);
            Assert.That(hearthSentCount, Is.EqualTo(2));

            // 2. Verify service ALWAYS boots disarmed & ignores window probes while disarmed
            using (var svc = new DeepWorkFlowGuardianService(
                repo,
                windowMetadata: winMeta,
                widgetService: widget,
                ambientHearth: hearth,
                eventBus: bus,
                clock: clock))
            {
                Assert.That(svc.IsArmed, Is.False, "C2 Flow Guardian must strictly boot disarmed.");
                Assert.That(svc.CurrentState, Is.EqualTo(FlowGuardianState.Disarmed));
                Assert.That(svc.GetWidgetSnapshot().updatedAtUtcMs, Is.EqualTo(0L), "Fresh disarmed boot must not stamp newer timestamp than remote peer.");
                Assert.That(svc.ConfigureAmbientHearth(true, "bulb.evil.com", 443), Is.False);
                Assert.That(svc.ConfigureAmbientHearth(true, "192.168.1.50", 443, "bad-pin"), Is.False);
                Assert.That(svc.ConfigureAmbientHearth(true, "192.168.1.50", 443), Is.True);

                // Sensitive process or sensitive parent path cannot be added to allowlist
                Assert.That(svc.AddAllowlistedProcess("1Password.exe"), Is.False);
                Assert.That(svc.AddAllowlistedProcess(@"C:\Program Files\1Password\helper.exe"), Is.False);
                Assert.That(svc.AddAllowlistedProcess("blender.exe"), Is.True);

                // Arm session -> test fail-closed + Unicode obfuscation sensitive override + switch churn
                svc.SetArmed(true);
                Assert.That(svc.ObserveForegroundWindowSample("My Secret Bank Login", "code.exe", false).IsBlockedSensitive, Is.True);
                Assert.That(svc.ObserveForegroundWindowSample("Sign\u00A0in - \uFF30\uFF41\uFF53\uFF53\uFF57\uFF4F\uFF52\uFF44", "code.exe", false).IsBlockedSensitive, Is.True);
                Assert.That(svc.ObserveForegroundWindowSample("1\u200BPassword Vault", "code.exe", false).IsBlockedSensitive, Is.True);
                Assert.That(svc.ObserveForegroundWindowSample("Random Website", "firefox.exe", false).IsAllowed, Is.False);
                Assert.That(svc.ObserveForegroundWindowSample("App.cs - VS Code", "code.exe", false, 1000.0).IsAllowed, Is.True);
                Assert.That(svc.ObserveForegroundWindowSample("Scene - Unity", "unity.exe", false, 1002.0).IsAllowed, Is.True);
                Assert.That(svc.RecordedSwitchCount, Is.EqualTo(1));

                // Trigger FlowShielded via high overload + dwell -> verifies widget summary & Ambient Hearth
                svc.SetUseGitBuildLogsConsent(true);
                svc.SetUseCalendarConsent(true);
                svc.SetConsentedWorkspaceMetricsForTest(buildErrors: 5, buildWarnings: 8, upcomingCalendarBlocksNext2h: 3);
                FlowGuardianEvaluation eval = svc.EvaluateNow(
                    dtSeconds: 22f,
                    nowEpochSecOverride: 1020.0,
                    switchesPerMinuteOverride: 12f,
                    gentleFatigueOverride: 0.85f,
                    pomodoroMinutesOverride: 80f);
                Assert.That(eval.State, Is.EqualTo(FlowGuardianState.CalmRecovery));
                Assert.That(eval.RecommendSippingTea, Is.True);
                Assert.That(lastHearthUrl, Is.EqualTo("https://192.168.1.50:443/api/v1/ambient_hearth"));

                // Widget sidecar updated strictly free of window titles/PII, and unrelated refresh preserves active Flow Shield
                WindowsWidgetSummaryDto wSnap = widget.GetLatestSummarySnapshot();
                Assert.That(wSnap.flowShieldActive, Is.True);
                Assert.That(wSnap.flowShieldLabel, Is.EqualTo("Calm Tea Recovery"));
                WindowsWidgetSummaryDto afterOtherRefresh = widget.RefreshAndPersist(
                    "Miyuki", "Cozy", "Cozy Study Desk", 25, 0, 2, "", false, "Idle", 1);
                Assert.That(afterOtherRefresh.flowShieldActive, Is.True, "Unrelated widget refresh must not clobber active Flow Shield.");
                Assert.That(afterOtherRefresh.flowShieldLabel, Is.EqualTo("Calm Tea Recovery"));
                WindowsWidgetSummaryDto scrubbed = widget.RefreshAndPersist(
                    "Miyuki", "Cozy", "Cozy Study Desk", 25, 0, 2, "", false, "Idle", 1,
                    flowShieldActive: true, flowShieldMinutes: 5, flowShieldLabel: "LEAKED_BANK_TITLE");
                Assert.That(scrubbed.flowShieldLabel, Is.EqualTo("Disarmed"), "Non-enum widget labels must be scrubbed.");
                string widgetJson = File.ReadAllText(widget.SummaryFilePath);
                Assert.That(widgetJson, Does.Not.Contain("Secret Bank"));
                Assert.That(widgetJson, Does.Not.Contain("App.cs"));
                Assert.That(widgetJson, Does.Not.Contain("LEAKED_BANK_TITLE"));

                // LAN Mesh PII-free Flow Shield merge
                string remoteJson = JsonUtility.ToJson(FlowGuardianSolver.BuildSafeWidgetSnapshot(FlowGuardianState.FlowShielded, 42, clock.UtcNowMs + 5000L));
                string mergedJson = svc.MergeRemoteFlowShieldJson(remoteJson);
                Assert.That(mergedJson, Does.Contain("\"protectedStreakMinutes\":42"));
            }

            // 3. Reloading service on "next boot" MUST still start DISARMED even though previous session armed!
            using (var rebooted = new DeepWorkFlowGuardianService(repo, eventBus: bus, clock: clock))
            {
                Assert.That(rebooted.IsArmed, Is.False, "C2 Flow Guardian must NEVER persist armed=true across restarts.");
                Assert.That(rebooted.GetPreferencesSnapshot().allowedProcesses, Does.Contain("blender.exe"));
            }

            // 4. LocalGitAndBuildLogAdapter.TryInspectWorkspaceMetrics parses real .log file safely
            string repoDir = Path.Combine(_tempDir, "fake_repo");
            Directory.CreateDirectory(repoDir);
            File.WriteAllText(Path.Combine(repoDir, "build.log"), "ok\nwarning CS0168\nerror CS0246\nException thrown\n");
            Assert.That(
                LocalGitAndBuildLogAdapter.TryInspectWorkspaceMetrics(
                    repoDir,
                    out int changed,
                    out int errs,
                    out int warns,
                    out string mErr,
                    runnerOverride: (dir, exe, args, ms) => (true, " M a.cs\n M b.cs\n", string.Empty)),
                Is.True,
                mErr);
            Assert.That(changed, Is.EqualTo(2));
            Assert.That(errs, Is.EqualTo(2));
            Assert.That(warns, Is.EqualTo(1));

            // Locked DTO counts untouched
            Assert.That(typeof(DesktopSettingsDto).GetFields(BindingFlags.Public | BindingFlags.Instance).Length, Is.EqualTo(82));
            Assert.That(typeof(CompanionSettingsDto).GetFields(BindingFlags.Public | BindingFlags.Instance).Length, Is.EqualTo(24));
        }
    }
}
