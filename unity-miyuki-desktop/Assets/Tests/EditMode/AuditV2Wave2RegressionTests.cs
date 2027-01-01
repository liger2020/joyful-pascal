using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Networking;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    /// <summary>
    /// Regression tests for Phase 2 Wave 2 (Desktop C#, Shared Core &amp; Mobile contracts):
    /// SEC-03, SEC-05, SEC-06, SEC-07, SEC-08, SEC-09, SEC-10, BP-13, BP-14, BP-15, BP-16, BP-22, BP-25.
    /// </summary>
    [TestFixture]
    public sealed class AuditV2Wave2RegressionTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1766200000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 21, 15, 0, 0);
            public float RealtimeSinceStartup { get; set; } = 30f;
        }

        private sealed class Fake48kCapture : IFullDuplexAudioCapture
        {
            private readonly float[] _chunk;
            private int _emitted;
            public Fake48kCapture(int sampleRate, int totalSamples)
            {
                SampleRate = sampleRate;
                _chunk = new float[totalSamples];
                for (int i = 0; i < totalSamples; i++)
                {
                    _chunk[i] = 0.02f * Mathf.Sin(2f * Mathf.PI * 440f * i / sampleRate);
                }
            }
            public bool IsCapturing { get; private set; }
            public int SampleRate { get; }
            public int Channels => 1;
            public string ActiveDeviceName => "Fake48k";
            public IReadOnlyList<string> GetAvailableDevices() => new[] { "Fake48k" };
            public bool Start(string deviceName, int sampleRate = 16000, int ringBufferSeconds = 10)
            {
                IsCapturing = true;
                return true;
            }
            public void Stop() => IsCapturing = false;
            public int ReadNewSamples(float[] destination, int maxSamples)
            {
                if (!IsCapturing || _emitted >= _chunk.Length) return 0;
                int take = Math.Min(Math.Min(maxSamples, destination.Length), _chunk.Length - _emitted);
                Array.Copy(_chunk, _emitted, destination, 0, take);
                _emitted += take;
                return take;
            }
            public void Dispose() => Stop();
        }

        private string _tempDir;
        private readonly List<string> _junctionsToCleanup = new List<string>();
        private readonly List<UnityEngine.Object> _createdUnityObjects = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiAuditV2W2_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _createdUnityObjects.Count - 1; i >= 0; i--)
            {
                if (_createdUnityObjects[i] != null) UnityEngine.Object.DestroyImmediate(_createdUnityObjects[i]);
            }
            _createdUnityObjects.Clear();

            for (int i = _junctionsToCleanup.Count - 1; i >= 0; i--)
            {
                string j = _junctionsToCleanup[i];
                if (!string.IsNullOrEmpty(j) && Directory.Exists(j))
                {
                    try { Directory.Delete(j, recursive: false); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            _junctionsToCleanup.Clear();

            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private bool CreateJunction(string junctionPath, string targetPath)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add("mklink");
            psi.ArgumentList.Add("/J");
            psi.ArgumentList.Add(junctionPath);
            psi.ArgumentList.Add(targetPath);

            using Process proc = Process.Start(psi);
            if (proc == null) return false;
            proc.WaitForExit(5000);
            bool ok = proc.ExitCode == 0 && Directory.Exists(junctionPath);
            if (ok) _junctionsToCleanup.Add(junctionPath);
            return ok;
        }

        private static string SendRawHttp(int port, string rawRequest)
        {
            using var client = new TcpClient();
            client.Connect(IPAddress.Loopback, port);
            client.ReceiveTimeout = 3000;
            client.SendTimeout = 3000;
            using NetworkStream stream = client.GetStream();
            byte[] reqBytes = Encoding.ASCII.GetBytes(rawRequest);
            stream.Write(reqBytes, 0, reqBytes.Length);
            stream.Flush();
            using var ms = new MemoryStream();
            byte[] buf = new byte[4096];
            int read;
            while ((read = stream.Read(buf, 0, buf.Length)) > 0)
            {
                ms.Write(buf, 0, read);
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        private static byte[] BuildGlbWithJson(string json)
        {
            byte[] jsonBytes = Encoding.UTF8.GetBytes(json);
            int paddedLen = (jsonBytes.Length + 3) & ~3;
            byte[] padded = new byte[paddedLen];
            Buffer.BlockCopy(jsonBytes, 0, padded, 0, jsonBytes.Length);
            for (int i = jsonBytes.Length; i < paddedLen; i++) padded[i] = 0x20;
            int total = 20 + paddedLen;
            byte[] glb = new byte[total];
            BitConverter.GetBytes(0x46546C67u).CopyTo(glb, 0);
            BitConverter.GetBytes(2u).CopyTo(glb, 4);
            BitConverter.GetBytes((uint)total).CopyTo(glb, 8);
            BitConverter.GetBytes((uint)paddedLen).CopyTo(glb, 12);
            BitConverter.GetBytes(0x4E4F534Au).CopyTo(glb, 16);
            Buffer.BlockCopy(padded, 0, glb, 20, paddedLen);
            return glb;
        }

        // ---------------------------------------------------------------------
        // SEC-03: Kokoro session token generation & Bearer auth header helper
        // ---------------------------------------------------------------------
        [Test]
        public void SEC03_KokoroSidecarToken_AndBearerAuthHeaderContract()
        {
            string tokA = LocalVoiceSidecarManager.GenerateSessionTokenHex();
            string tokB = LocalVoiceSidecarManager.GenerateSessionTokenHex();
            Assert.That(tokA.Length, Is.EqualTo(32));
            Assert.That(tokB.Length, Is.EqualTo(32));
            Assert.That(tokA, Is.Not.EqualTo(tokB));

            using var req = new UnityWebRequest("http://127.0.0.1:5002/v1/audio/speech", UnityWebRequest.kHttpVerbPOST);
            DesktopVoiceManager.ApplyKokoroAuthHeader(req, tokA);
            Assert.That(req.GetRequestHeader("Authorization"), Is.EqualTo("Bearer " + tokA));

            using var noAuthReq = new UnityWebRequest("http://127.0.0.1:5002/v1/audio/speech", UnityWebRequest.kHttpVerbPOST);
            DesktopVoiceManager.ApplyKokoroAuthHeader(noAuthReq, string.Empty);
            Assert.That(noAuthReq.GetRequestHeader("Authorization"), Is.Null);
        }

        // ---------------------------------------------------------------------
        // SEC-06: Per-IP pre-auth connection cap + short pre-auth handshake timeout
        // ---------------------------------------------------------------------
        [Test]
        public async Task SEC06_LanMeshAndQrSync_IsolateSingleIpPreAuthFlood_AndEnforceShortPreAuthTimeout()
        {
            var clock = new FakeClock();
            string srvDir = Path.Combine(_tempDir, "sec06_srv");
            string cliDir = Path.Combine(_tempDir, "sec06_cli");
            Directory.CreateDirectory(srvDir);
            Directory.CreateDirectory(cliDir);

            var srvRepo = new DesktopStateRepository(srvDir, clock: clock);
            var cliRepo = new DesktopStateRepository(cliDir, clock: clock);
            using var server = new LanContinuousMeshSyncService(srvRepo, clock: clock)
            {
                ClientIoTimeoutMsOverride = 15000,
                PreAuthHandshakeTimeoutMsOverride = 300,
                MaxClientsPerIpOverride = 2
            };
            using var client = new LanContinuousMeshSyncService(cliRepo, clock: clock);

            byte[] ltk = LanSyncCrypto.GenerateRandomBytes(32);
            server.EnrollPeer("sec06_peer", "Pixel 10", ltk, "127.0.0.1", 0);
            Assert.That(server.StartMeshListener(IPAddress.Loopback, 0), Is.True);

            var flooded = new List<TcpClient>();
            try
            {
                // Flood 4 silent pre-auth sockets from 127.0.0.1 (only 2 occupy pre-auth slots; 2 dropped by per-IP cap)
                for (int i = 0; i < 4; i++)
                {
                    var tcp = new TcpClient(new IPEndPoint(IPAddress.Loopback, 0));
                    await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
                    flooded.Add(tcp);
                }

                // A distinct IP (127.0.0.2) completes a full authenticated MESH_HELLO immediately despite 127.0.0.1 flood!
                using (var otherIpTcp = new TcpClient(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 0)))
                {
                    await otherIpTcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
                    using NetworkStream ns = otherIpTcp.GetStream();
                    string nonce = LanMeshProtocol.GenerateRandomNonceHex(16);
                    long ts = clock.UtcNowMs;
                    string mac = LanMeshProtocol.ComputeHelloMacHex(ltk, "sec06_peer", nonce, ts);
                    var hello = new Dictionary<string, object>
                    {
                        { "v", LanMeshCaps.MeshProtocolVersion },
                        { "kind", LanMeshProtocol.WireKindHello },
                        { "peerId", "sec06_peer" },
                        { "clientNonceHex", nonce },
                        { "timestampMs", ts },
                        { "helloMacHex", mac }
                    };
                    await LanSyncCrypto.WriteFramedUtf8Async(ns, MiniJson.Serialize(hello, false), CancellationToken.None);
                    string ackRaw = await LanSyncCrypto.ReadFramedUtf8Async(ns, CancellationToken.None);
                    Assert.That(ackRaw, Does.Contain(LanMeshProtocol.WireKindHelloAck));
                }

                // Wait 650ms (> 300ms pre-auth timeout, far less than 15,000ms IO timeout): 127.0.0.1 recovers!
                await Task.Delay(650);
                var syncRes = await client.SyncCrdtDeltaAsClientAsync("sec06_peer", ltk, "127.0.0.1", server.BoundPort);
                Assert.That(syncRes.Ok, Is.True, $"127.0.0.1 should recover quickly after pre-auth timeout: {syncRes.Error}");
            }
            finally
            {
                for (int i = 0; i < flooded.Count; i++) flooded[i].Dispose();
            }

            // Also verify LanQrSyncService honors short pre-auth timeout (< ClientIoTimeoutMsOverride)
            var bus = new CompanionEventBus();
            var qrCtx = new CompanionContext(clock, bus);
            qrCtx.RegisterService<ICompanionStorage>(srvRepo);
            using var qrSvc = new LanQrSyncService
            {
                ClientIoTimeoutMsOverride = 10000,
                PreAuthHandshakeTimeoutMsOverride = 250,
                MaxClientsPerIpOverride = 2
            };
            qrSvc.Initialize(qrCtx);
            LanSyncSession session = qrSvc.StartPairingSession(300, IPAddress.Loopback, "127.0.0.1");
            Assert.That(LanSyncPairingUri.TryParse(session.PairingUri, clock.UtcNowMs, out LanSyncPairingUri uri, out _), Is.True);

            var qrFlood = new List<TcpClient>();
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    var tcp = new TcpClient();
                    await tcp.ConnectAsync(IPAddress.Loopback, uri.Port);
                    qrFlood.Add(tcp);
                }
                await Task.Delay(600);
                LanSyncEnvelope env = LanSyncCrypto.EncryptEnvelope(
                    uri.MasterKey, uri.SessionId, LanSyncCrypto.DirectionClientToDesktop, clock.UtcNowMs,
                    CompanionBackupSerializer.ExportJson(new CompanionBackupBundleDto { exportedAtMs = clock.UtcNowMs }, false));
                using var validTcp = new TcpClient();
                await validTcp.ConnectAsync(IPAddress.Loopback, uri.Port);
                using NetworkStream s = validTcp.GetStream();
                await LanSyncCrypto.WriteFramedUtf8Async(s, env.ToJson(), CancellationToken.None);
                string reply = await LanSyncCrypto.ReadFramedUtf8Async(s, CancellationToken.None);
                Assert.That(
                    LanSyncCrypto.TryDecryptEnvelope(uri.MasterKey, uri.SessionId, LanSyncCrypto.DirectionDesktopToClient, reply, clock.UtcNowMs, out _, out string err),
                    Is.True, err);
            }
            finally
            {
                for (int i = 0; i < qrFlood.Count; i++) qrFlood[i].Dispose();
            }

            // Verify IPv4-mapped IPv6 addresses collapse to IPv4 keys so ::ffff: cannot double per-IP caps
            IPAddress v4MappedLan = IPAddress.Parse("::ffff:192.168.1.50");
            IPAddress v4Lan = IPAddress.Parse("192.168.1.50");
            IPAddress v4MappedLoopback = IPAddress.Parse("::ffff:127.0.0.1");
            Assert.That(LanContinuousMeshSyncService.NormalizeRemoteIpKey(v4MappedLan), Is.EqualTo("192.168.1.50"));
            Assert.That(LanContinuousMeshSyncService.NormalizeRemoteIpKey(v4Lan), Is.EqualTo("192.168.1.50"));
            Assert.That(LanContinuousMeshSyncService.NormalizeRemoteIpKey(v4MappedLoopback), Is.EqualTo("127.0.0.1"));
            Assert.That(LanQrSyncService.NormalizeRemoteIpKey(v4MappedLan), Is.EqualTo("192.168.1.50"));
            Assert.That(LanQrSyncService.NormalizeRemoteIpKey(v4MappedLoopback), Is.EqualTo("127.0.0.1"));
        }

        // ---------------------------------------------------------------------
        // SEC-07: LocalVoiceSidecarManager extension allowlist & reparse-point rejection
        // ---------------------------------------------------------------------
        [Test]
        public void SEC07_LocalVoiceSidecarManager_RejectsBadExtensionsAndReparsePoints()
        {
            string enginesRoot = Path.Combine(_tempDir, "voice_engines");
            string kokoroDir = Path.Combine(enginesRoot, "kokoro");
            string vvDir = Path.Combine(enginesRoot, "voicevox");
            Directory.CreateDirectory(kokoroDir);
            Directory.CreateDirectory(vvDir);

            string badBat = Path.Combine(kokoroDir, "evil.bat");
            string badExeScript = Path.Combine(kokoroDir, "server.exe");
            string goodPyExe = Path.Combine(kokoroDir, "python.exe");
            string goodServerPy = Path.Combine(kokoroDir, "miyuki_kokoro_server.py");
            string badVvPs1 = Path.Combine(vvDir, "run.ps1");
            string goodVvExe = Path.Combine(vvDir, "run.exe");

            File.WriteAllText(badBat, "@echo off", Encoding.UTF8);
            File.WriteAllText(badExeScript, "stub", Encoding.UTF8);
            File.WriteAllText(goodPyExe, "stub", Encoding.UTF8);
            File.WriteAllText(goodServerPy, "# ok", Encoding.UTF8);
            File.WriteAllText(badVvPs1, "Write-Host bad", Encoding.UTF8);
            File.WriteAllText(goodVvExe, "stub", Encoding.UTF8);

            // 1. Non-.exe kokoroPythonExe rejected
            File.WriteAllText(
                Path.Combine(enginesRoot, "engine_manifest.json"),
                "{\"kokoroPythonExe\":\"kokoro/evil.bat\",\"kokoroServerScript\":\"kokoro/miyuki_kokoro_server.py\",\"kokoroModelsDir\":\"kokoro\"}",
                Encoding.UTF8);
            Assert.That(
                LocalVoiceSidecarManager.TryResolveSidecarLaunchSpec(enginesRoot, VoiceLanguage.English, "127.0.0.1", 5002, out _, out _, out _, out string extErr1),
                Is.False);
            Assert.That(extErr1, Does.Contain(".exe"));

            // 2. Non-.py kokoroServerScript rejected
            File.WriteAllText(
                Path.Combine(enginesRoot, "engine_manifest.json"),
                "{\"kokoroPythonExe\":\"kokoro/python.exe\",\"kokoroServerScript\":\"kokoro/server.exe\",\"kokoroModelsDir\":\"kokoro\"}",
                Encoding.UTF8);
            Assert.That(
                LocalVoiceSidecarManager.TryResolveSidecarLaunchSpec(enginesRoot, VoiceLanguage.English, "127.0.0.1", 5002, out _, out _, out _, out string extErr2),
                Is.False);
            Assert.That(extErr2, Does.Contain(".py"));

            // 3. Non-.exe voiceVoxExe rejected
            File.WriteAllText(
                Path.Combine(enginesRoot, "engine_manifest.json"),
                "{\"voiceVoxExe\":\"voicevox/run.ps1\"}",
                Encoding.UTF8);
            Assert.That(
                LocalVoiceSidecarManager.TryResolveSidecarLaunchSpec(enginesRoot, VoiceLanguage.Japanese, "127.0.0.1", 50021, out _, out _, out _, out string extErr3),
                Is.False);
            Assert.That(extErr3, Does.Contain(".exe"));

            // 4. Valid .exe + .py succeeds
            File.WriteAllText(
                Path.Combine(enginesRoot, "engine_manifest.json"),
                "{\"kokoroPythonExe\":\"kokoro/python.exe\",\"kokoroServerScript\":\"kokoro/miyuki_kokoro_server.py\",\"kokoroModelsDir\":\"kokoro\",\"voiceVoxExe\":\"voicevox/run.exe\"}",
                Encoding.UTF8);
            Assert.That(
                LocalVoiceSidecarManager.TryResolveSidecarLaunchSpec(enginesRoot, VoiceLanguage.English, "127.0.0.1", 5002, out _, out _, out _, out string okErr),
                Is.True, okErr);

            // 5. NTFS junction inside voice_engines rejected
            string outsideDir = Path.Combine(_tempDir, "outside_engine");
            Directory.CreateDirectory(outsideDir);
            File.WriteAllText(Path.Combine(outsideDir, "python.exe"), "stub", Encoding.UTF8);
            string junctionSub = Path.Combine(enginesRoot, "junc_kokoro");
            Assert.That(CreateJunction(junctionSub, outsideDir), Is.True);
            Assert.That(
                LocalVoiceSidecarManager.TryValidateContainedSidecarPath(
                    enginesRoot, Path.Combine("junc_kokoro", "python.exe"), expectDirectory: false, requiredExtension: ".exe", out _, out string jErr),
                Is.False);
            Assert.That(jErr, Does.Contain("junction").IgnoreCase.Or.Contain("link").IgnoreCase);

            // 6. NTFS ADS colons, trailing dots, drive/root-relative paths, and oversized engine_manifest.json rejected
            Assert.That(
                LocalVoiceSidecarManager.TryValidateContainedSidecarPath(
                    enginesRoot, "kokoro/python.exe:$DATA", expectDirectory: false, requiredExtension: ".exe", out _, out _),
                Is.False);
            Assert.That(
                LocalVoiceSidecarManager.TryValidateContainedSidecarPath(
                    enginesRoot, goodPyExe + ":$DATA", expectDirectory: false, requiredExtension: ".exe", out _, out _),
                Is.False);
            Assert.That(
                LocalVoiceSidecarManager.TryValidateContainedSidecarPath(
                    enginesRoot, "kokoro/python.exe.", expectDirectory: false, requiredExtension: ".exe", out _, out _),
                Is.False);
            Assert.That(
                LocalVoiceSidecarManager.TryValidateContainedSidecarPath(
                    enginesRoot, goodPyExe + ".", expectDirectory: false, requiredExtension: ".exe", out _, out _),
                Is.False);
            string drivePrefix = Path.GetPathRoot(enginesRoot)?.Substring(0, 2) ?? "C:";
            Assert.That(
                LocalVoiceSidecarManager.TryValidateContainedSidecarPath(
                    enginesRoot, drivePrefix + "python.exe", expectDirectory: false, requiredExtension: ".exe", out _, out _),
                Is.False);
            Assert.That(
                LocalVoiceSidecarManager.TryValidateContainedSidecarPath(
                    enginesRoot, @"\python.exe", expectDirectory: false, requiredExtension: ".exe", out _, out _),
                Is.False);

            // Oversized (> 64 KB) manifest pointing to valid files is ignored (falls back cleanly instead of reading unbounded JSON)
            string oversizedPad = new string(' ', 70 * 1024);
            File.WriteAllText(
                Path.Combine(enginesRoot, "engine_manifest.json"),
                "{\"kokoroPythonExe\":\"kokoro/python.exe\",\"kokoroServerScript\":\"kokoro/miyuki_kokoro_server.py\",\"kokoroModelsDir\":\"kokoro\",\"pad\":\"" + oversizedPad + "\"}",
                Encoding.UTF8);
            Assert.That(
                LocalVoiceSidecarManager.TryResolveSidecarLaunchSpec(enginesRoot, VoiceLanguage.English, "127.0.0.1", 5002, out _, out _, out _, out _),
                Is.False,
                "Oversized (>64KB) engine_manifest.json must be ignored.");
        }

        // ---------------------------------------------------------------------
        // BP-13: VirtualCam obs.html single-poll, immutable config, zero per-frame RGB alloc & concurrent Stop/PushFrame
        // ---------------------------------------------------------------------
        [Test]
        public void BP13_VirtualCameraSinks_SinglePollObsHtml_ZeroPerFrameRgbRealloc_AndConcurrentStopPush()
        {
            var cfg = new VirtualCameraConfig
            {
                Port = 0,
                BackgroundMode = CleanCaptureBackgroundMode.TransparentAlpha,
                TargetFps = 20
            };
            using (var loopback = new LoopbackMjpegVirtualCameraSink())
            {
                Assert.That(loopback.Start(cfg), Is.True);
                // Mutate caller's config after Start -> sink must stay immune via immutable snapshot
                cfg.BackgroundMode = CleanCaptureBackgroundMode.ChromaGreen;
                cfg.TargetFps = 5;

                string obsResp = SendRawHttp(
                    loopback.BoundPort,
                    $"GET /obs.html?token={loopback.AuthToken} HTTP/1.1\r\nHost: 127.0.0.1:{loopback.BoundPort}\r\nConnection: close\r\n\r\n");
                Assert.That(obsResp, Does.StartWith("HTTP/1.1 200 OK"));
                Assert.That(obsResp, Does.Contain("background:transparent"), "Sink must retain immutable config snapshot.");
                Assert.That(obsResp, Does.Contain("clearTimeout(timerId)"));
                Assert.That(obsResp, Does.Not.Contain("img.onerror=next;next();"));
                loopback.Stop();
            }

            using (var pySink = new PythonDeviceBridgeVirtualCameraSink())
            {
                const int w = 64;
                const int h = 36;
                pySink.PrepareRgbDoubleBuffer(w, h);
                Assert.That(pySink.BufferAllocationCount, Is.EqualTo(1));

                byte[] rgba = new byte[w * h * 4];
                for (int i = 0; i < w * h; i++)
                {
                    rgba[i * 4] = 0x11;
                    rgba[i * 4 + 1] = 0x22;
                    rgba[i * 4 + 2] = 0x33;
                    rgba[i * 4 + 3] = 0xFF;
                }

                byte[] firstSlot = null;
                for (int f = 0; f < 10; f++)
                {
                    Assert.That(pySink.TryCopyIntoPreallocatedRgbSlot(rgba, w, h, out byte[] slot), Is.True);
                    if (firstSlot == null) firstSlot = slot;
                    Assert.That(slot, Is.SameAs(firstSlot), "Repeated PushFrame must reuse preallocated RGB slot.");
                    Assert.That(slot[0], Is.EqualTo(0x11));
                    Assert.That(slot[1], Is.EqualTo(0x22));
                    Assert.That(slot[2], Is.EqualTo(0x33));
                }
                Assert.That(pySink.BufferAllocationCount, Is.EqualTo(1), "Zero per-frame RGB buffer reallocations allowed.");

                // Concurrent PushFrame + Stop + Dispose must not throw ObjectDisposedException
                Exception concurrentEx = null;
                Task pusher = Task.Run(() =>
                {
                    try
                    {
                        for (int i = 0; i < 100; i++)
                        {
                            pySink.PushFrame(rgba, null, null, w, h, CleanCaptureBackgroundMode.TransparentAlpha);
                        }
                    }
                    catch (Exception ex) { concurrentEx = ex; }
                });
                pySink.Stop();
                pySink.Dispose();
                pusher.Wait(2000);
                Assert.That(concurrentEx, Is.Null);
            }
        }

        // ---------------------------------------------------------------------
        // BP-14: UdpWebcamPoseProvider stale stderr does not clobber active session LastError
        // ---------------------------------------------------------------------
        [Test]
        public void BP14_UdpWebcamPoseProvider_IgnoresStaleStderrFromNonActiveProcess()
        {
            using var provider = new UdpWebcamPoseProvider();
            Assert.That(provider.StartLoopbackListenerOnly(), Is.True);
            Assert.That(provider.LastError, Is.EqualTo(string.Empty));

            using var staleProc = new Process();
            Assert.That(provider.RecordProcessStderrIfActive(staleProc, "stale crash from old process"), Is.False);
            Assert.That(provider.LastError, Is.EqualTo(string.Empty),
                "BP-14: Stale stderr from a non-active process must not overwrite current LastError.");
        }

        // ---------------------------------------------------------------------
        // BP-15: MiyukiEnvironmentDirector guards warmth tint before init & cleans deskLamp cookie on OnDestroy
        // ---------------------------------------------------------------------
        [Test]
        public void BP15_MiyukiEnvironmentDirector_GuardsPreInitWarmthTint_AndCleansCookieOnDestroy()
        {
            var hostGo = new GameObject("BP15_EnvHost");
            hostGo.SetActive(false); // Prevent OnEnable until after pre-init SetGentleWarmthTint
            _createdUnityObjects.Add(hostGo);

            var keyGo = new GameObject("BP15_KeyLight");
            _createdUnityObjects.Add(keyGo);
            Light key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.25f;

            var lampGo = new GameObject("BP15_DeskLamp");
            _createdUnityObjects.Add(lampGo);
            Light lamp = lampGo.AddComponent<Light>();
            lamp.type = LightType.Spot;

            var director = hostGo.AddComponent<MiyukiEnvironmentDirector>();
            // Call SetGentleWarmthTint BEFORE OnEnable (_hasInitializedState == false)
            director.SetGentleWarmthTint(1.06f, 0.96f, 0.88f, active: true);
            Assert.That(key.intensity, Is.EqualTo(1.25f).Within(1e-4f),
                "BP-15: SetGentleWarmthTint before initialization must NOT apply default all-zero black lighting.");

            hostGo.SetActive(true);
            director.ConfigureReferences(null, null, key, null, null, lamp, null, null, null);
            Assert.That(lamp.cookie, Is.Not.Null, "Desk lamp cookie should be assigned after initialization.");

            UnityEngine.Object.DestroyImmediate(director);
            Assert.That(lamp.cookie, Is.Null, "BP-15: OnDestroy must clear deskLampLight.cookie before destroying texture.");
        }

        // ---------------------------------------------------------------------
        // SEC-08: LocalIcsCalendarAdapter.TryAppendEvent rejects ADS colon paths
        // ---------------------------------------------------------------------
        [Test]
        public void SEC08_LocalIcsCalendarAdapter_TryAppendEvent_BlocksAdsColonPaths()
        {
            string adsPath = Path.Combine(_tempDir, "schedule.ics:hidden.ics");
            bool ok = LocalIcsCalendarAdapter.TryAppendEvent(
                adsPath, "Study Session", DateTime.Now.AddHours(1), 30, "Desk", DateTime.UtcNow, out _, out string err);
            Assert.That(ok, Is.False);
            Assert.That(err, Does.Contain("colon").IgnoreCase.Or.Contain("stream").IgnoreCase);
        }

        // ---------------------------------------------------------------------
        // SEC-09: Ahead-of-clock MESH_HELLO nonce remains in replay cache past single skew window
        // ---------------------------------------------------------------------
        [Test]
        public async Task SEC09_LanContinuousMeshSyncService_RetainsAheadOfClockHelloNoncePastSingleSkewWindow()
        {
            var clock = new FakeClock { UtcNowMs = 1_766_200_000_000L };
            string srvDir = Path.Combine(_tempDir, "sec09_srv");
            Directory.CreateDirectory(srvDir);
            var srvRepo = new DesktopStateRepository(srvDir, clock: clock);
            using var server = new LanContinuousMeshSyncService(srvRepo, clock: clock);

            byte[] ltk = LanSyncCrypto.GenerateRandomBytes(32);
            server.EnrollPeer("sec09_peer", "Pixel 10", ltk, "127.0.0.1", 0);
            Assert.That(server.StartMeshListener(IPAddress.Loopback, 0), Is.True);

            // Client clock is ahead by 4m50s (valid within 5m HandshakeSkewMs = 300_000ms)
            string nonce = LanMeshProtocol.GenerateRandomNonceHex(16);
            long aheadClientTs = clock.UtcNowMs + 290_000L;
            string helloMac = LanMeshProtocol.ComputeHelloMacHex(ltk, "sec09_peer", nonce, aheadClientTs);
            string helloPayload = MiniJson.Serialize(new Dictionary<string, object>
            {
                { "v", LanMeshCaps.MeshProtocolVersion },
                { "kind", LanMeshProtocol.WireKindHello },
                { "peerId", "sec09_peer" },
                { "clientNonceHex", nonce },
                { "timestampMs", aheadClientTs },
                { "helloMacHex", helloMac }
            }, false);

            // 1. Initial handshake at T succeeds
            using (var tcp1 = new TcpClient())
            {
                await tcp1.ConnectAsync(IPAddress.Loopback, server.BoundPort);
                using NetworkStream ns1 = tcp1.GetStream();
                await LanSyncCrypto.WriteFramedUtf8Async(ns1, helloPayload, CancellationToken.None);
                string ack1 = await LanSyncCrypto.ReadFramedUtf8Async(ns1, CancellationToken.None);
                Assert.That(ack1, Does.Contain(LanMeshProtocol.WireKindHelloAck));
            }

            // 2. Advance server clock by 5m20s (320_000ms > 300_000ms single skew window),
            //    yet aheadClientTs is STILL within +/-300_000ms of server clock! Replay MUST still be rejected!
            clock.UtcNowMs += 320_000L;
            using (var tcp2 = new TcpClient())
            {
                await tcp2.ConnectAsync(IPAddress.Loopback, server.BoundPort);
                using NetworkStream ns2 = tcp2.GetStream();
                await LanSyncCrypto.WriteFramedUtf8Async(ns2, helloPayload, CancellationToken.None);
                string ack2 = await LanSyncCrypto.ReadFramedUtf8Async(ns2, CancellationToken.None);
                Assert.That(ack2, Does.Contain(LanMeshProtocol.WireKindMeshError));
                Assert.That(ack2, Does.Contain("Replay").IgnoreCase);
            }
        }

        // ---------------------------------------------------------------------
        // SEC-10: VrmRuntimeAvatarLoader validates slots.json filenames against traversal & reparse
        // ---------------------------------------------------------------------
        [Test]
        public void SEC10_VrmRuntimeAvatarLoader_ValidatesSlotsJsonPathsAgainstTraversalAndReparse()
        {
            string slotsDir = Path.Combine(_tempDir, "wardrobe_slots");
            Directory.CreateDirectory(slotsDir);
            string preciousOutside = Path.Combine(_tempDir, "precious.vrm");
            File.WriteAllText(preciousOutside, "DO_NOT_DELETE", Encoding.UTF8);

            // 1. Direct helper checks
            Assert.That(VrmRuntimeAvatarLoader.TryResolveSafeWardrobeSlotFilePath(slotsDir, "../precious.vrm", ".vrm", out _), Is.False);
            Assert.That(VrmRuntimeAvatarLoader.TryResolveSafeWardrobeSlotFilePath(slotsDir, preciousOutside, ".vrm", out _), Is.False);
            Assert.That(VrmRuntimeAvatarLoader.TryResolveSafeWardrobeSlotFilePath(slotsDir, @"sub\slot.vrm", ".vrm", out _), Is.False);
            Assert.That(VrmRuntimeAvatarLoader.TryResolveSafeWardrobeSlotFilePath(slotsDir, "slot.vrm:ads", ".vrm", out _), Is.False);
            Assert.That(VrmRuntimeAvatarLoader.TryResolveSafeWardrobeSlotFilePath(slotsDir, "slot.txt", ".vrm", out _), Is.False);
            Assert.That(VrmRuntimeAvatarLoader.TryResolveSafeWardrobeSlotFilePath(slotsDir, "slot_ok.vrm", ".vrm", out string okVrm), Is.True);
            Assert.That(okVrm, Is.EqualTo(Path.Combine(slotsDir, "slot_ok.vrm")));
            Assert.That(VrmRuntimeAvatarLoader.TryResolveSafeWardrobeSlotFilePath(slotsDir, "slot_ok.png", ".png", out _), Is.True);

            // 2. Poisoned slots.json attempting traversal load/delete cannot touch outside file
            File.WriteAllText(
                Path.Combine(slotsDir, "slots.json"),
                "{\"slots\":[{\"slotId\":\"evil1\",\"displayName\":\"Evil\",\"vrmFileName\":\"../precious.vrm\",\"thumbnailFileName\":\"../precious.vrm\"}]}",
                Encoding.UTF8);
            var bridgeGo = new GameObject("SEC10_BridgeHost");
            _createdUnityObjects.Add(bridgeGo);
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            var loader = new VrmRuntimeAvatarLoader(
                bridge: bridge,
                eventBus: null,
                customStorageDirectory: Path.Combine(_tempDir, "custom_models"));
            Assert.That(loader.WardrobeSlots.Count, Is.EqualTo(0), "Traversal entry in slots.json must be rejected on load.");
            Assert.That(File.Exists(preciousOutside), Is.True);
        }

        // ---------------------------------------------------------------------
        // BP-22, BP-25, SEC-05 & BP-16: SPZ v3 quat parity, FullDuplex ring window, atomic export, Mobile guards
        // ---------------------------------------------------------------------
        [Test]
        public void BP22_BP25_SEC05_BP16_HotPathBuffers_AtomicBackup_AndMobileGlbGuards()
        {
            // 1. BP-22: SPZ v3 quaternion unpack (zero new float[4] per splat) parses valid SPZ v3 cleanly
            byte[] spzV3Raw = new byte[16 + 9 + 1 + 3 + 3 + 4]; // 1 point, version 3, shDegree 0
            BitConverter.GetBytes(GaussianSplatParser.SpzMagicNgsp).CopyTo(spzV3Raw, 0);
            BitConverter.GetBytes(3u).CopyTo(spzV3Raw, 4);
            BitConverter.GetBytes(1u).CopyTo(spzV3Raw, 8);
            spzV3Raw[12] = 0; // shDegree
            spzV3Raw[13] = 12; // fracBits
            BitConverter.GetBytes(3u << 30).CopyTo(spzV3Raw, 16 + 9 + 1 + 3 + 3); // identity quat (w largest, xyz=0)
            byte[] gzSpz;
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, CompressionMode.Compress, leaveOpen: true))
                {
                    gz.Write(spzV3Raw, 0, spzV3Raw.Length);
                }
                gzSpz = ms.ToArray();
            }
            string spzPath = Path.Combine(_tempDir, "bp22_v3.spz");
            File.WriteAllBytes(spzPath, gzSpz);
            Assert.That(GaussianSplatParser.TryLoadFromFile(spzPath, out GaussianSplatAsset spzAsset, out string spzErr), Is.True, spzErr);
            Assert.That(spzAsset.Count, Is.EqualTo(1));
            Vector4 q = spzAsset.Splats[0].Rotation;
            Assert.That(Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w), Is.EqualTo(1f).Within(1e-3f));

            // 2. BP-22: FullDuplexVoiceService ring buffer handles 48 kHz windows cleanly
            using (var cap48 = new Fake48kCapture(48000, 4800)) // 100 ms -> 5 x 960-sample windows
            using (var fd = new FullDuplexVoiceService(null, null, null, null, null, null, audioCaptureOverride: cap48))
            {
                Assert.That(fd.SetEnabled(true), Is.True);
                Assert.DoesNotThrow(() => fd.Tick(0.02f));
                fd.SetEnabled(false);
            }

            // 3. BP-25: SettingsAiTabSection backup export uses AtomicFileHelper.WriteAllBytesAtomic
            string settingsAiSrc = File.ReadAllText(Path.Combine(
                Application.dataPath, "Scripts", "UI", "Controllers", "SettingsAiTabSection.cs"));
            Assert.That(settingsAiSrc, Does.Contain("AtomicFileHelper.WriteAllBytesAtomic"));
            Assert.That(settingsAiSrc, Does.Not.Contain("File.WriteAllText(path, json"));

            // 4. SEC-05 & BP-16: ModularGlbValidator rejects deep nesting (> 64) & external URI; Mobile scripts have guards
            string deepJson = new string('[', 70) + new string(']', 70);
            Assert.That(ModularGlbValidator.ValidateBytes(BuildGlbWithJson(deepJson), 100 * 1024 * 1024, "VRM").IsValid, Is.False);
            Assert.That(ModularGlbValidator.ValidateBytes(BuildGlbWithJson("{\"asset\":{\"version\":\"2.0\"},\"buffers\":[{\"uri\":\"file:///etc/passwd\"}]}"), 100 * 1024 * 1024, "VRM").IsValid, Is.False);
            Assert.That(ModularGlbValidator.ValidateBytes(BuildGlbWithJson("{\"asset\":{\"version\":\"2.0\"}}"), 100 * 1024 * 1024, "VRM").IsValid, Is.True);

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string mobileBootSrc = File.ReadAllText(Path.Combine(repoRoot, "unity-miyuki-mobile", "Assets", "Scripts", "MiyukiMobileBootstrap.cs"));
            string mobileVrmaSrc = File.ReadAllText(Path.Combine(repoRoot, "unity-miyuki-mobile", "Assets", "Scripts", "Subsystems", "MobileLivePoseAndVrmaSubsystem.cs"));
            string mobileCamSrc = File.ReadAllText(Path.Combine(repoRoot, "unity-miyuki-mobile", "Assets", "Scripts", "Subsystems", "MobileCameraAndCinemaSubsystem.cs"));

            Assert.That(mobileBootSrc, Does.Contain("ModularGlbValidator.ValidateBytes"));
            Assert.That(mobileBootSrc, Does.Contain("MaxVrmFileBytes"));
            Assert.That(mobileBootSrc, Does.Contain("HasReparsePointInPath"));
            Assert.That(mobileBootSrc, Does.Contain("localCts.Dispose();"));
            Assert.That(mobileVrmaSrc, Does.Contain("localCts.Dispose();"));
            Assert.That(mobileCamSrc, Does.Contain("_isCapturingSnapshot"));
            Assert.That(mobileCamSrc, Does.Contain("globalVolume.sharedProfile"));
        }
    }
}
