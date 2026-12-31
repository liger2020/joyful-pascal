using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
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
    public sealed class DesktopC3LiveConcertTests
    {
        private string _tempDir;
        private readonly List<UnityEngine.Object> _tracked = new List<UnityEngine.Object>();

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            if (obj != null) _tracked.Add(obj);
            return obj;
        }

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiC3Test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _tracked.Count - 1; i >= 0; i--)
            {
                if (_tracked[i] != null) UnityEngine.Object.DestroyImmediate(_tracked[i]);
            }
            _tracked.Clear();
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private sealed class FakeClock : ISystemClock
        {
            public float RealtimeSinceStartup { get; set; } = 100f;
            public long UtcNowMs { get; set; } = 1_767_200_000_000L;
            public DateTime UtcNow => DateTimeOffset.FromUnixTimeMilliseconds(UtcNowMs).UtcDateTime;
            public DateTime LocalNow => UtcNow.ToLocalTime();
        }

        private sealed class FakeVramScheduler : IGpuVramBudgetScheduler
        {
            public VramProfileKind ConfiguredProfile { get; private set; } = VramProfileKind.Desktop12Gb;
            public VramProfileSpec ActiveProfile { get; private set; } = VramProfileCatalog.Desktop12Gb;
            public bool PromptPrefixCacheEnabled { get; set; } = true;
            public void ConfigureProfile(VramProfileKind profile, int detectedSystemVramMb = 0)
            {
                ConfiguredProfile = profile;
                ActiveProfile = VramProfileCatalog.ResolveSpec(profile, detectedSystemVramMb);
            }
            public Task<IVramLease> AcquireSlot2BrainAsync(string ownerTag, VramLeasePriority priority, string modelId = null, string personaCacheSlotId = "chat", string stablePrefixKey = null, float estimatedGb = 0f, CancellationToken ct = default) => Task.FromResult<IVramLease>(null);
            public Task<IVramLease> AcquireSlot3BurstAsync(string ownerTag, float estimatedGb = 0f, VramLeasePriority priority = VramLeasePriority.High, CancellationToken ct = default) => Task.FromResult<IVramLease>(null);
            public Task<bool> UnloadSlot2BrainAsync(string reason = "Manual unload", CancellationToken ct = default) => Task.FromResult(true);
            public void RegisterSlot2UnloadHandler(Func<string, CancellationToken, Task<bool>> unloadHandler) { }
            public VramBudgetSnapshot GetSnapshot() => null;
            public void Dispose() { }
        }

        private static string LocateGoldenPath()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            return Path.Combine(root, "tests", "golden", "c3_live_concert_vectors.json");
        }

        [Test]
        public void GoldenVectors_VramCapsFormationClampDmxGuardsAndRemoteAllowlist_Match1To1()
        {
            string path = LocateGoldenPath();
            Assert.That(File.Exists(path), Is.True, $"Missing golden file: {path}");
            Assert.That(MiniJson.TryDeserialize(File.ReadAllText(path), out object rootObj, out _), Is.True);
            var root = (Dictionary<string, object>)rootObj;

            var trackIds = (List<object>)root["setlistTrackIds"];
            Assert.That(LiveConcertCatalog.MainSetlist.Length, Is.EqualTo(trackIds.Count));
            for (int i = 0; i < trackIds.Count; i++)
            {
                Assert.That(LiveConcertCatalog.MainSetlist[i].TrackId, Is.EqualTo(trackIds[i].ToString()));
            }

            foreach (object obj in (List<object>)root["vramDancerCapCases"])
            {
                var c = (Dictionary<string, object>)obj;
                int cap = LiveConcertSolver.ResolveMaxDancersForVramProfile(
                    c["vramProfile"].ToString(),
                    c["longevityTier"].ToString());
                Assert.That(cap, Is.EqualTo(Convert.ToInt32(c["expectedMaxDancers"])));
                Assert.That(LiveConcertSolver.FormatVramCapBadge(cap), Is.EqualTo(c["expectedBadge"].ToString()));
            }

            foreach (object obj in (List<object>)root["formationClampCases"])
            {
                var c = (Dictionary<string, object>)obj;
                LiveConcertSolver.ClampFormationAndSquadCount(
                    c["requestedFormation"].ToString(),
                    Convert.ToInt32(c["requestedCount"]),
                    Convert.ToInt32(c["maxDancers"]),
                    out string clampedForm,
                    out int clampedCount);
                Assert.That(clampedForm, Is.EqualTo(c["expectedFormation"].ToString()));
                Assert.That(clampedCount, Is.EqualTo(Convert.ToInt32(c["expectedCount"])));
            }

            foreach (object obj in (List<object>)root["dmxRateLimitCases"])
            {
                var c = (Dictionary<string, object>)obj;
                double last = Convert.ToDouble(c["lastSentSec"]);
                double now = Convert.ToDouble(c["nowSec"]);
                bool allowed = LiveConcertSolver.CanSendDmxPulse(now, last);
                Assert.That(allowed, Is.EqualTo(Convert.ToBoolean(c["expectedAllowed"])));
            }

            foreach (object obj in (List<object>)root["dmxGlobalGuardCases"])
            {
                var c = (Dictionary<string, object>)obj;
                LiveConcertDmxFrame frame = LiveConcertSolver.ComputeBeatDmxFrame(
                    LiveConcertCatalog.MainSetlist[0],
                    beatFloat: 4.05f,
                    beatPulse01: 0.90f,
                    hypeBoost01: 0.60f,
                    isEncore: false,
                    canWriteGlobals: Convert.ToBoolean(c["canWriteGlobals"]),
                    isStudioBaselineLocked: Convert.ToBoolean(c["baselineLocked"]),
                    externalLightingOverrideActive: Convert.ToBoolean(c["extOverride"]));
                Assert.That(frame.AllowGlobalStageWrite, Is.EqualTo(Convert.ToBoolean(c["expectedAllowGlobalWrite"])), $"Case {c["id"]}");
                Assert.That(frame.Kelvin, Is.InRange(LiveConcertSolver.MinKelvin, LiveConcertSolver.MaxKelvin));
                Assert.That(frame.Brightness01, Is.InRange(LiveConcertSolver.MinDmxBrightness, LiveConcertSolver.MaxDmxBrightness));
                if (!frame.AllowGlobalStageWrite) Assert.That(frame.RimPulseBoost01, Is.EqualTo(0f));
            }

            foreach (object obj in (List<object>)root["dmxFrameParityCases"])
            {
                var c = (Dictionary<string, object>)obj;
                LiveConcertSetlistEntry entry = LiveConcertCatalog.GetSetlistEntry(
                    Convert.ToInt32(c["setlistIndex"]), Convert.ToBoolean(c["isEncore"]));
                LiveConcertDmxFrame frame = LiveConcertSolver.ComputeBeatDmxFrame(
                    entry,
                    Convert.ToSingle(c["beatFloat"]),
                    Convert.ToSingle(c["beatPulse01"]),
                    Convert.ToSingle(c["hypeBoost01"]),
                    Convert.ToBoolean(c["isEncore"]),
                    Convert.ToBoolean(c["canWriteGlobals"]),
                    Convert.ToBoolean(c["baselineLocked"]),
                    Convert.ToBoolean(c["extOverride"]));
                Assert.That(frame.AllowGlobalStageWrite, Is.EqualTo(Convert.ToBoolean(c["expectedAllowGlobalWrite"])), $"Parity {c["id"]}");
                Assert.That(frame.IsBassDrop, Is.EqualTo(Convert.ToBoolean(c["expectedIsBassDrop"])), $"Parity {c["id"]}");
                Assert.That(frame.Red255, Is.EqualTo(Convert.ToInt32(c["expectedRed255"])), $"Parity {c["id"]} R");
                Assert.That(frame.Green255, Is.EqualTo(Convert.ToInt32(c["expectedGreen255"])), $"Parity {c["id"]} G");
                Assert.That(frame.Blue255, Is.EqualTo(Convert.ToInt32(c["expectedBlue255"])), $"Parity {c["id"]} B");
                Assert.That(frame.Kelvin, Is.EqualTo(Convert.ToInt32(c["expectedKelvin"])), $"Parity {c["id"]} K");
                Assert.That(frame.Brightness01, Is.EqualTo(Convert.ToSingle(c["expectedBrightness01"])).Within(1e-3f), $"Parity {c["id"]} Bri");
                Assert.That(frame.RimPulseBoost01, Is.EqualTo(Convert.ToSingle(c["expectedRimPulseBoost01"])).Within(1e-3f), $"Parity {c["id"]} Rim");
            }

            foreach (object obj in (List<object>)root["remoteCommandCases"])
            {
                var c = (Dictionary<string, object>)obj;
                bool ok = LiveConcertSolver.TryValidateRemoteCommand(
                    c["verb"].ToString(),
                    c["arg"].ToString(),
                    Convert.ToInt32(c["bytes"]),
                    out ConcertRemoteCommand cmd,
                    out _);
                Assert.That(ok, Is.EqualTo(Convert.ToBoolean(c["expectedValid"])), $"Remote case {c["id"]}");
                if (ok) Assert.That(cmd.Arg, Is.EqualTo(c["expectedArg"].ToString()));
            }
        }

        [Test]
        public void LocalAmbientHearthClient_TrySendConcertDmxPulse_EnforcesHttpsPrivateIpPinningAnd10HzCap()
        {
            int sentCount = 0;
            string lastPayload = string.Empty;
            using var client = new LocalAmbientHearthClient((url, payload, pin) =>
            {
                sentCount++;
                lastPayload = payload;
                return true;
            });

            LiveConcertDmxFrame frame = LiveConcertSolver.ComputeBeatDmxFrame(
                LiveConcertCatalog.MainSetlist[0], 0.05f, 0.9f, 0.7f, false, true, false, false);

            Assert.That(client.TrySendConcertDmxPulse(true, "evil.example.com", 443, "", in frame, 1_767_200_000.0, out _), Is.False);
            Assert.That(client.TrySendConcertDmxPulse(true, "192.168.1.50", 443, "not-a-sha256", in frame, 1_767_200_000.0, out _), Is.False);
            Assert.That(client.TrySendConcertDmxPulse(true, "192.168.1.50", 443, "", in frame, 1_767_200_000.0, out _), Is.True);
            Assert.That(sentCount, Is.EqualTo(1));
            Assert.That(lastPayload, Does.Contain("\"mode\":\"concert_dmx\""));
            Assert.That(client.TrySendConcertDmxPulse(true, "192.168.1.50", 443, "", in frame, 1_767_200_000.05, out _), Is.False);
            Assert.That(client.TrySendWarmth(true, "192.168.1.50", 443, "", 3200, 0.7f, 1_767_200_000.08, out _), Is.False);
            Assert.That(client.TrySendConcertDmxPulse(true, "192.168.1.50", 443, "", in frame, 1_767_200_000.11, out _), Is.True);
            Assert.That(sentCount, Is.EqualTo(2));
        }

        [Test]
        public void LiveConcertDirectorService_SetlistVramReclampDmxOptInPauseEncoreAndYields_WorkDeterministically()
        {
            var bridgeGo = Track(new GameObject("C3Bridge"));
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            var activity = bridgeGo.AddComponent<MiyukiActivityController>();
            bridge.ResolveReferences();

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir);
            var roster = new CharacterRosterService(repo, bus, clock, _tempDir);
            var mixer = new MiyukiSoundscapeMixer(Path.Combine(_tempDir, "empty_music"), () => false);
            var ctx = new CompanionContext(clock, bus, bridge);
            mixer.Initialize(ctx);
            var vram = new FakeVramScheduler();
            bool fakeDnd = false;

            var sentPayloads = new List<string>();
            using var sharedHearth = new LocalAmbientHearthClient((url, payload, pin) =>
            {
                sentPayloads.Add(payload);
                return true;
            });
            var hearthPrefs = new FlowGuardianPreferences
            {
                ambientHearthEnabled = false,
                ambientHearthHost = "192.168.1.50",
                ambientHearthPort = 443
            };

            try
            {
                vram.ConfigureProfile(VramProfileKind.Desktop12Gb);
                using var concert = new LiveConcertDirectorService(
                    bridge, roster, mixer,
                    vramScheduler: vram,
                    ambientHearth: sharedHearth,
                    hearthConfigProvider: () => hearthPrefs,
                    eventBus: bus,
                    clock: clock,
                    isAsmrProbe: () => activity.CurrentActivity == MiyukiActivityState.AsmrHeadRest,
                    isDndProbe: () => fakeDnd);

                Assert.That(concert.MaxDancersForVram, Is.EqualTo(5));
                Assert.That(concert.StartConcert(0, skipCountdown: true), Is.True);
                Assert.That(concert.ActiveDancerCount, Is.EqualTo(5));

                // DMX opt-in gate: disabled ambientHearthEnabled must NEVER send external HTTP even if host is set!
                concert.SetDmxEnabled(true);
                concert.Tick(0.05f);
                Assert.That(sentPayloads.Count, Is.EqualTo(0));

                // Opting in sends DMX pulse on UTC clock, and Stop/Pause reverts cleanly to 3200K warm neutral!
                hearthPrefs.ambientHearthEnabled = true;
                clock.UtcNowMs += 200;
                concert.Tick(0.05f);
                Assert.That(sentPayloads.Count, Is.EqualTo(1));
                Assert.That(sentPayloads[0], Does.Contain("\"mode\":\"concert_dmx\""));

                // Mid-show VRAM cap downgrade 12GB (5D) -> 6GB (2D) MUST actually reclamp on Tick()!
                vram.ConfigureProfile(VramProfileKind.Longevity6Gb);
                bus.Publish(new VramBudgetChangedEvent(null));
                Assert.That(concert.MaxDancersForVram, Is.EqualTo(2));
                concert.Tick(0.05f);
                Assert.That(concert.ActiveDancerCount, Is.EqualTo(2));
                Assert.That(concert.ActiveFormation, Is.EqualTo("Duo"));

                // Authenticated remote Encore returns projected "phase":"Encore" IMMEDIATELY in ACK!
                string badAck = concert.HandleRemoteCommandJson("peer1", "{\"verb\":\"DropTable\",\"arg\":\"*\"}");
                Assert.That(badAck, Does.Contain("\"accepted\":false"));

                string encoreAck = concert.HandleRemoteCommandJson("peer1", "{\"verb\":\"Encore\",\"arg\":\"\"}");
                Assert.That(encoreAck, Does.Contain("\"accepted\":true"));
                Assert.That(encoreAck, Does.Contain("\"phase\":\"Encore\""));
                concert.Tick(0.05f);
                Assert.That(concert.Phase, Is.EqualTo(LiveConcertPhase.Encore));

                // Pause -> Resume during Encore preserves Encore phase and reverts DMX while paused!
                clock.UtcNowMs += 200;
                Assert.That(concert.PauseConcert(), Is.True);
                Assert.That(concert.Phase, Is.EqualTo(LiveConcertPhase.Paused));
                Assert.That(sentPayloads[sentPayloads.Count - 1], Does.Contain("\"kelvin\":3200"));
                Assert.That(concert.ResumeConcert(), Is.True);
                Assert.That(concert.Phase, Is.EqualTo(LiveConcertPhase.Encore));

                // Even while PAUSED, entering Option 1 ASMR Head-Rest yields cleanly!
                Assert.That(concert.PauseConcert(), Is.True);
                activity.SetActivity(MiyukiActivityState.AsmrHeadRest);
                concert.Tick(0.05f);
                Assert.That(concert.IsHoldingStageResources, Is.False);
                Assert.That(concert.Phase, Is.EqualTo(LiveConcertPhase.Yielded));
                activity.SetActivity(MiyukiActivityState.SeatedIdle);

                // Fullscreen DND yields concert immediately
                vram.ConfigureProfile(VramProfileKind.Laptop8Gb);
                Assert.That(concert.StartConcert(1, skipCountdown: true), Is.True);
                Assert.That(concert.ActiveDancerCount, Is.EqualTo(3));
                Assert.That(concert.SetLiveFormation("Duo"), Is.True);
                Assert.That(concert.ActiveDancerCount, Is.EqualTo(2));
                fakeDnd = true;
                bus.Publish(new FullscreenDndChangedEvent(true));
                Assert.That(concert.IsHoldingStageResources, Is.False);
                Assert.That(concert.Phase, Is.EqualTo(LiveConcertPhase.Yielded));
            }
            finally
            {
                mixer.Shutdown();
                mixer.Dispose();
                roster.Dispose();
            }
        }

        [Test]
        public async Task LanContinuousMeshSyncService_EncryptedConcertRemoteCommand_AndRateLimit_EnforcedOverLoopback()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir);
            using var mesh = new LanContinuousMeshSyncService(repo, bus, clock);

            int receivedCommands = 0;
            mesh.ConcertRemoteCommandHandler = (peerId, json) =>
            {
                receivedCommands++;
                return "{\"accepted\":true,\"phase\":\"Encore\",\"maxDancersForVram\":5}";
            };

            byte[] ltk = new byte[32];
            for (int i = 0; i < 32; i++) ltk[i] = (byte)(i + 11);
            const string peerId = "pixel10_c3_test";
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
                var ackDict = (Dictionary<string, object>)ackObj;
                Assert.That(ackDict["kind"].ToString(), Is.EqualTo(LanMeshProtocol.WireKindHelloAck));
                string sNonce = ackDict["serverNonceHex"].ToString();
                LanMeshProtocol.DeriveV3SessionKeys(ltk, peerId, cNonce, sNonce, out _, out byte[] encKey, out byte[] macKey);

                var seen = new HashSet<string>(StringComparer.Ordinal);
                int acceptedCount = 0;
                int rateLimitedCount = 0;

                // Send 7 commands inside the same 1-second window -> first 5 accepted, last 2 rate-limited!
                for (int i = 0; i < 7; i++)
                {
                    var reqFrame = LanMeshProtocol.EncryptV3Frame(
                        encKey, macKey, LanMeshProtocol.WireKindConcertRemoteCmdReq, peerId, clock.UtcNowMs,
                        "{\"verb\":\"HypePulse\",\"arg\":\"\"}", LanMeshProtocol.MeshRoleClientToServer);
                    await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(reqFrame, false), CancellationToken.None);

                    string resRaw = await LanSyncCrypto.ReadFramedUtf8Async(stream, CancellationToken.None);
                    Assert.That(MiniJson.TryDeserialize(resRaw, out object resObj, out _), Is.True);
                    Assert.That(LanMeshProtocol.TryDecryptV3Frame(
                        (Dictionary<string, object>)resObj, encKey, macKey,
                        LanMeshProtocol.WireKindConcertRemoteCmdRes, peerId, clock.UtcNowMs, seen,
                        out string plainAck, out _, expectedRole: LanMeshProtocol.MeshRoleServerToClient), Is.True);

                    if (plainAck.Contains("\"accepted\":true", StringComparison.Ordinal)) acceptedCount++;
                    else if (plainAck.Contains("Rate limit", StringComparison.OrdinalIgnoreCase)) rateLimitedCount++;
                }

                Assert.That(receivedCommands, Is.EqualTo(5));
                Assert.That(acceptedCount, Is.EqualTo(5));
                Assert.That(rateLimitedCount, Is.EqualTo(2), "Per-peer <= 5 cmds/sec rate limit must throttle burst > 5.");
            }
            finally
            {
                mesh.StopMeshListener();
            }
        }
    }
}
