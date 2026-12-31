using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopF2QuietPulseTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public DateTime Now { get; set; } = new DateTime(2027, 1, 1, 9, 0, 0, DateTimeKind.Local);
            public DateTime LocalNow => Now;
            public DateTime UtcNow { get; set; } = new DateTime(2027, 1, 1, 1, 0, 0, DateTimeKind.Utc);
            public long UtcNowMs { get; set; } = 1798765200000L;
            public float RealtimeSinceStartup { get; set; }
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiF2Edit_" + Guid.NewGuid().ToString("N"));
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
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "tests", "golden", "f2_quiet_pulse_vectors.json"));
            Assert.That(File.Exists(path), Is.True, $"Missing golden vector file at {path}");
            return path;
        }

        [Test]
        public void GoldenVectors_30FingerInverse_StateMachine_AndStrictWireParser_MatchExact()
        {
            string raw = File.ReadAllText(ResolveGoldenPath());
            Assert.That(MiniJson.TryDeserialize(raw, out object rootObj, out string err), Is.True, err);
            var root = (Dictionary<string, object>)rootObj;

            // 1. 30-finger analytical inverse recovery + gesture scores
            var fingerVecs = (List<object>)root["fingerInverseVectors"];
            Assert.That(fingerVecs.Count, Is.EqualTo(4));
            foreach (object itemObj in fingerVecs)
            {
                var fv = (Dictionary<string, object>)itemObj;
                string name = (string)fv["name"];
                bool isLeft = (bool)fv["isLeft"];
                var curls = (List<object>)fv["inputCurls"];
                var splays = (List<object>)fv["inputSplays"];
                float expectedOpp = Convert.ToSingle(fv["inputThumbOpposition"]);

                var boneMap = new Dictionary<HumanBodyBones, Quaternion>();
                var qDict = (Dictionary<string, object>)fv["boneQuatsXYZW"];
                foreach (var kv in qDict)
                {
                    Assert.That(Enum.TryParse(kv.Key, out HumanBodyBones bone), Is.True, kv.Key);
                    var arr = (List<object>)kv.Value;
                    boneMap[bone] = new Quaternion(
                        Convert.ToSingle(arr[0]),
                        Convert.ToSingle(arr[1]),
                        Convert.ToSingle(arr[2]),
                        Convert.ToSingle(arr[3]));
                }

                HandFingerFeatures extracted = QuietPulseFingerExtractor.ExtractHand(boneMap, isLeft);
                Assert.That(extracted.HasValidBones, Is.True, name);
                Assert.That(extracted.ThumbCurl, Is.EqualTo(Convert.ToSingle(curls[0])).Within(1e-3f), name + ".ThumbCurl");
                Assert.That(extracted.IndexCurl, Is.EqualTo(Convert.ToSingle(curls[1])).Within(1e-3f), name + ".IndexCurl");
                Assert.That(extracted.MiddleCurl, Is.EqualTo(Convert.ToSingle(curls[2])).Within(1e-3f), name + ".MiddleCurl");
                Assert.That(extracted.RingCurl, Is.EqualTo(Convert.ToSingle(curls[3])).Within(1e-3f), name + ".RingCurl");
                Assert.That(extracted.LittleCurl, Is.EqualTo(Convert.ToSingle(curls[4])).Within(1e-3f), name + ".LittleCurl");
                Assert.That(extracted.ThumbOpposition, Is.EqualTo(expectedOpp).Within(1e-3f), name + ".ThumbOpp");
                Assert.That(extracted.IndexSplay, Is.EqualTo(Convert.ToSingle(splays[0])).Within(1e-3f), name + ".IndexSplay");
                Assert.That(extracted.MiddleSplay, Is.EqualTo(Convert.ToSingle(splays[1])).Within(1e-3f), name + ".MiddleSplay");

                Assert.That(extracted.AirPinchScore01, Is.EqualTo(Convert.ToSingle(fv["expectedAirPinchScore"])).Within(1e-3f), name + ".AirPinch");
                Assert.That(extracted.PeaceSignScore01, Is.EqualTo(Convert.ToSingle(fv["expectedPeaceSignScore"])).Within(1e-3f), name + ".PeaceSign");
                Assert.That(extracted.OpenPalmScore01, Is.EqualTo(Convert.ToSingle(fv["expectedOpenPalmScore"])).Within(1e-3f), name + ".OpenPalm");
            }

            // 2. Schmitt-trigger hysteresis state-machine sequences
            var seqs = (List<object>)root["stateMachineSequences"];
            Assert.That(seqs.Count, Is.EqualTo(3));
            foreach (object sObj in seqs)
            {
                var seq = (Dictionary<string, object>)sObj;
                string sName = (string)seq["name"];
                var sm = new QuietPulseGestureStateMachine();
                foreach (object stObj in (List<object>)seq["steps"])
                {
                    var st = (Dictionary<string, object>)stObj;
                    QuietPulseGestureKind actual = sm.Step(
                        Convert.ToSingle(st["pinch"]),
                        Convert.ToSingle(st["peace"]),
                        Convert.ToSingle(st["palm"]),
                        Convert.ToInt64(st["nowMs"]));
                    Assert.That((int)actual, Is.EqualTo(Convert.ToInt32(st["expectedGesture"])),
                        $"{sName} @ {st["nowMs"]}");
                }
            }

            // 3. Strict 8-key zero-PII wire vectors (accept valid, reject invalid)
            var wire = (Dictionary<string, object>)root["wireVectors"];
            foreach (object vObj in (List<object>)wire["valid"])
            {
                var v = (Dictionary<string, object>)vObj;
                string json = (string)v["json"];
                Assert.That(QuietPulseProtocol.TryParseSignalWireJson(json, out QuietPulseSignalPayload parsed), Is.True, (string)v["name"]);
                Assert.That(parsed.Direction, Is.EqualTo((string)v["expectedDirection"]));
                Assert.That((int)parsed.Pattern, Is.EqualTo(Convert.ToInt32(v["expectedPattern"])));
                Assert.That((int)parsed.Gesture, Is.EqualTo(Convert.ToInt32(v["expectedGesture"])));
                Assert.That((int)parsed.Action, Is.EqualTo(Convert.ToInt32(v["expectedAction"])));
                Assert.That(parsed.Intensity01, Is.EqualTo(Convert.ToSingle(v["expectedIntensity"])).Within(1e-3f));
                Assert.That(parsed.BreathHz, Is.EqualTo(Convert.ToSingle(v["expectedBreathHz"])).Within(1e-3f));
                Assert.That(parsed.TimestampMs, Is.EqualTo(Convert.ToInt64(v["expectedTsMs"])));
            }

            foreach (object invObj in (List<object>)wire["invalid"])
            {
                var inv = (Dictionary<string, object>)invObj;
                Assert.That(
                    QuietPulseProtocol.TryParseSignalWireJson((string)inv["json"], out _),
                    Is.False,
                    "Must reject invalid wire payload: " + (string)inv["name"]);
            }
        }

        [Test]
        public void QuietPulseService_PersistsPrefsOnly_EnforcesRamBoundsTtlBleAndEvents()
        {
            var repo = new DesktopStateRepository(_tempDir);
            var bus = new CompanionEventBus();
            var clock = new FakeClock();
            var ble = new ManagedQuietPulseBleAdapter();

            using var svc = new QuietPulseService(
                prefsStorage: repo,
                companionStorage: repo,
                bridge: null,
                webcamService: null,
                pomodoro: null,
                voiceManager: null,
                eventBus: bus,
                bleProvider: ble,
                hapticDriver: ble,
                clock: clock);

            // Opt-in default OFF
            Assert.That(svc.GetPreferencesSnapshot().enabled, Is.False);
            Assert.That(svc.EmitTestPulse(QuietPulsePatternKind.SoftHeartbeat), Is.False);
            Assert.That(ble.IsConnected, Is.False);

            // Enable + persist prefs via DPAPI
            svc.SetEnabled(true);
            svc.SetHapticIntensity(0.84f);
            svc.SetBleWearableEnabled(true);
            Assert.That(ble.IsConnected, Is.True);

            QuietPulsePreferences reloaded = repo.LoadQuietPulsePreferences();
            Assert.That(reloaded.enabled, Is.True);
            Assert.That(reloaded.bleWearableEnabled, Is.True);
            Assert.That(reloaded.hapticIntensity01, Is.EqualTo(0.84f).Within(1e-3f));

            // Pomodoro FocusWork & Break events enqueue outbound pulses
            bus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.FocusWork, 1500f, 0));
            bus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.ShortBreak, 300f, 1));
            Assert.That(svc.PendingOutboundPulseCount, Is.EqualTo(2));

            // ASMR spatial event enqueues soft-capped AsmrBreathPulse
            bus.Publish(new AsmrSpatialModeChangedEvent(true));
            Assert.That(svc.PendingOutboundPulseCount, Is.EqualTo(3));

            // Outbound pulse queue bounded <= 16 & RAM indicator ring bounded <= 64
            for (int i = 0; i < 80; i++)
            {
                svc.EmitTestPulse(QuietPulsePatternKind.GentleCheckIn);
            }
            Assert.That(svc.IndicatorCount, Is.EqualTo(QuietPulseProtocol.MaxRingBufferIndicators));
            Assert.That(svc.PendingOutboundPulseCount, Is.EqualTo(QuietPulseProtocol.MaxPendingOutboundPulses));

            // TTL > 30s expires stale outbound pulses cleanly
            clock.UtcNowMs += QuietPulseProtocol.OutboundPulseTtlMs + 500L;
            Assert.That(svc.PendingOutboundPulseCount, Is.EqualTo(0));

            // BLE pinch fires bound action (default TogglePomodoro) and records RAM indicator
            Assert.That(ble.SimulateWearableGesture(QuietPulseGestureKind.BlePinch, 0.96f), Is.True);
            svc.Tick(0.016f);
            Assert.That(svc.PendingOutboundPulseCount, Is.GreaterThanOrEqualTo(1));

            // Phone SaveQuietBookmark creates sanitized QuickNoteDto
            string bmWire = QuietPulseProtocol.SerializeSignalWireJson(new QuietPulseSignalPayload
            {
                Direction = QuietPulseProtocol.DirectionPhoneToDesktop,
                Pattern = QuietPulsePatternKind.QuietBookmarkAck,
                Gesture = QuietPulseGestureKind.VolumeDoubleTap,
                Action = QuietPulseActionKind.SaveQuietBookmark,
                Intensity01 = 0.75f,
                BreathHz = 0f,
                TimestampMs = clock.UtcNowMs
            });
            string res = svc.HandleIncomingLanSignalJson("pixel10", bmWire);
            Assert.That(res, Does.Contain("\"accepted\":true"));
            svc.Tick(0.016f);
            IReadOnlyList<QuickNoteDto> notes = repo.LoadQuickNotes();
            Assert.That(notes.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(notes[0].title, Does.StartWith("Quiet Bookmark"));

            // Host pause synchronously purges RAM ring and disarms BLE
            svc.OnHostPaused();
            Assert.That(svc.IndicatorCount, Is.EqualTo(0));
            Assert.That(svc.PendingOutboundPulseCount, Is.EqualTo(0));
            Assert.That(ble.IsConnected, Is.False);
        }

        [Test]
        public async Task LanMeshV3_QuietPulseSignalReqRes_ExchangesOutboundPulses_AndEnforcesRateLimit()
        {
            var repo = new DesktopStateRepository(_tempDir);
            var bus = new CompanionEventBus();
            var clock = new FakeClock();
            using var qp = new QuietPulseService(repo, repo, eventBus: bus, clock: clock);
            qp.SetEnabled(true);
            qp.EmitTestPulse(QuietPulsePatternKind.PomodoroBreakWave);
            Assert.That(qp.PendingOutboundPulseCount, Is.EqualTo(1));

            using var mesh = new LanContinuousMeshSyncService(repo, bus, clock);
            mesh.QuietPulseSignalReceiveHandler = (pid, json) => qp.HandleIncomingLanSignalJson(pid, json);

            string peerId = "pixel10_f2";
            byte[] ltk = LanSyncCrypto.GenerateRandomBytes(32);
            mesh.EnrollPeer(peerId, "Pixel 10 Pro XL", ltk, "127.0.0.1", 0);
            Assert.That(mesh.StartMeshListener(IPAddress.Loopback, portOverride: 0), Is.True);

            try
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync("127.0.0.1", mesh.BoundPort);
                using NetworkStream stream = tcp.GetStream();

                string cNonce = LanMeshProtocol.GenerateRandomNonceHex(16);
                string helloMac = LanMeshProtocol.ComputeHelloMacHex(ltk, peerId, cNonce, clock.UtcNowMs);
                string hello = MiniJson.Serialize(new Dictionary<string, object>
                {
                    { "v", LanMeshCaps.MeshProtocolVersion },
                    { "kind", LanMeshProtocol.WireKindHello },
                    { "peerId", peerId },
                    { "clientNonceHex", cNonce },
                    { "timestampMs", clock.UtcNowMs },
                    { "helloMacHex", helloMac }
                }, false);
                await LanSyncCrypto.WriteFramedUtf8Async(stream, hello, CancellationToken.None);

                string ackRaw = await LanSyncCrypto.ReadFramedUtf8Async(stream, CancellationToken.None);
                Assert.That(MiniJson.TryDeserialize(ackRaw, out object ackObj, out _), Is.True);
                var ack = (Dictionary<string, object>)ackObj;
                Assert.That((string)ack["kind"], Is.EqualTo(LanMeshProtocol.WireKindHelloAck));
                string sNonce = (string)ack["serverNonceHex"];

                LanMeshProtocol.DeriveV3SessionKeys(ltk, peerId, cNonce, sNonce, out _, out byte[] encKey, out byte[] macKey);
                var seen = new HashSet<string>(StringComparer.Ordinal);

                string pollWire = QuietPulseProtocol.SerializeSignalWireJson(new QuietPulseSignalPayload
                {
                    Direction = QuietPulseProtocol.DirectionPoll,
                    Pattern = QuietPulsePatternKind.None,
                    Gesture = QuietPulseGestureKind.None,
                    Action = QuietPulseActionKind.None,
                    Intensity01 = 0.75f,
                    BreathHz = 0f,
                    TimestampMs = clock.UtcNowMs
                });

                int accepted = 0;
                int rateLimited = 0;
                bool sawBreakWave = false;
                for (int i = 0; i < 7; i++)
                {
                    var reqFrame = LanMeshProtocol.EncryptV3Frame(
                        encKey, macKey, LanMeshProtocol.WireKindQuietPulseSignalReq, peerId, clock.UtcNowMs,
                        pollWire, LanMeshProtocol.MeshRoleClientToServer);
                    await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(reqFrame, false), CancellationToken.None);

                    string resRaw = await LanSyncCrypto.ReadFramedUtf8Async(stream, CancellationToken.None);
                    Assert.That(MiniJson.TryDeserialize(resRaw, out object resObj, out _), Is.True);
                    Assert.That(LanMeshProtocol.TryDecryptV3Frame(
                        (Dictionary<string, object>)resObj, encKey, macKey,
                        LanMeshProtocol.WireKindQuietPulseSignalRes, peerId, clock.UtcNowMs, seen,
                        out string plainRes, out _, expectedRole: LanMeshProtocol.MeshRoleServerToClient), Is.True);

                    if (plainRes.Contains("\"accepted\":true", StringComparison.Ordinal))
                    {
                        accepted++;
                        if (plainRes.Contains("\"pattern\":3", StringComparison.Ordinal)) sawBreakWave = true;
                    }
                    else if (plainRes.Contains("rate_limited", StringComparison.OrdinalIgnoreCase))
                    {
                        rateLimited++;
                    }
                }

                Assert.That(sawBreakWave, Is.True, "First poll must drain Desktop's queued PomodoroBreakWave pulse.");
                Assert.That(qp.PendingOutboundPulseCount, Is.EqualTo(0));
                Assert.That(accepted, Is.EqualTo(5), "Rate limiter allows exactly 5 signals/sec per peer.");
                Assert.That(rateLimited, Is.EqualTo(2), "6th and 7th burst signals must be cleanly rate-limited.");
            }
            finally
            {
                mesh.StopMeshListener();
            }
        }
    }
}
