using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    /// <summary>
    /// Regression tests for Phase 2 Wave 1 (Desktop C# &amp; Python):
    /// BP-01, BP-02, SEC-01, SEC-02, and BP-12.
    /// </summary>
    [TestFixture]
    public sealed class AuditV2Wave1RegressionTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1766100000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 20, 14, 0, 0);
            public float RealtimeSinceStartup { get; set; } = 25f;
        }

        private sealed class SpyWebcamPoseProvider : IWebcamPoseProvider, IWebcamHeadTrackDeviceProvider
        {
            public bool IsRunning { get; private set; }
            public bool MirrorFlip { get; set; }
            public string LastError { get; private set; } = string.Empty;
            public int StartCount { get; private set; }
            public int StopCount { get; private set; }
            public string LastRecordNpzPath { get; private set; }
            public event Action<LivePoseFrame> OnPoseFrameReceived;

            public bool Start(string source = "0", int fps = 30, string recordNpzPath = null)
            {
                return StartWithDevice(source, fps, "cuda", recordNpzPath);
            }

            public bool StartWithDevice(string source = "0", int fps = 30, string device = "cuda", string recordNpzPath = null)
            {
                StartCount++;
                LastRecordNpzPath = recordNpzPath;
                IsRunning = true;
                return true;
            }

            public void Stop()
            {
                StopCount++;
                IsRunning = false;
            }

            public bool TryDequeueLatestFrame(out LivePoseFrame frame)
            {
                frame = null;
                return false;
            }

            public void EmitFrame(LivePoseFrame frame) => OnPoseFrameReceived?.Invoke(frame);
            public void Dispose() => Stop();
        }

        private string _tempDir;
        private readonly List<string> _junctionsToCleanup = new List<string>();
        private readonly List<UnityEngine.Object> _createdUnityObjects = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiAuditV2W1_" + Guid.NewGuid().ToString("N"));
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
                    catch (IOException) { /* Best-effort junction unlink */ }
                    catch (UnauthorizedAccessException) { /* Best-effort junction unlink */ }
                }
            }
            _junctionsToCleanup.Clear();

            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); }
                catch (IOException) { /* Best-effort temp cleanup */ }
                catch (UnauthorizedAccessException) { /* Best-effort temp cleanup */ }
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

        private static byte[] BuildMinimalValidVrmaGlb(string tag)
        {
            string json = "{\"asset\":{\"version\":\"2.0\",\"generator\":\"" + tag + "\"},\"extensionsUsed\":[\"VRMC_vrm_animation\"],\"buffers\":[{\"byteLength\":0}]}";
            byte[] jsonBytes = Encoding.UTF8.GetBytes(json);
            int paddedLen = (jsonBytes.Length + 3) & ~3;
            byte[] paddedJson = new byte[paddedLen];
            Buffer.BlockCopy(jsonBytes, 0, paddedJson, 0, jsonBytes.Length);
            for (int i = jsonBytes.Length; i < paddedLen; i++) paddedJson[i] = 0x20;

            int totalLen = 20 + paddedLen;
            byte[] glb = new byte[totalLen];
            BitConverter.GetBytes(0x46546C67u).CopyTo(glb, 0);
            BitConverter.GetBytes(2u).CopyTo(glb, 4);
            BitConverter.GetBytes((uint)totalLen).CopyTo(glb, 8);
            BitConverter.GetBytes((uint)paddedLen).CopyTo(glb, 12);
            BitConverter.GetBytes(0x4E4F534Au).CopyTo(glb, 16);
            Buffer.BlockCopy(paddedJson, 0, glb, 20, paddedLen);
            return glb;
        }

        // ---------------------------------------------------------------------
        // BP-01: OnPairingSyncSucceeded marshaled to Unity main thread via Tick()
        // ---------------------------------------------------------------------
        [Test]
        public async Task BP01_LanQrSync_DefersOnPairingSyncSucceededToMainThreadTick_AndStartsMeshListener()
        {
            int mainThreadId = Thread.CurrentThread.ManagedThreadId;
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            string repoDir = Path.Combine(_tempDir, "bp01_repo");
            Directory.CreateDirectory(repoDir);
            var repo = new DesktopStateRepository(repoDir, new DpapiCryptoProvider(), clock, bus);

            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);

            using var qrSvc = new LanQrSyncService();
            using var meshSvc = new LanContinuousMeshSyncService(repo, bus, clock);
            qrSvc.Initialize(ctx);

            var uiContainer = new GameObject("BP01_UiContainer");
            _createdUnityObjects.Add(uiContainer);

            int callbackCount = 0;
            int callbackThreadId = -1;
            var meshEventThreadIds = new List<int>();
            Exception subscriberException = null;

            Action<LanMeshStateChangedEvent> onMeshChanged = _ =>
            {
                meshEventThreadIds.Add(Thread.CurrentThread.ManagedThreadId);
                try
                {
                    // Mutate Unity scene object just like LanSyncController.RebuildPeersList()
                    var row = new GameObject("PeerRow_BP01");
                    row.transform.SetParent(uiContainer.transform, false);
                    _createdUnityObjects.Add(row);
                }
                catch (Exception ex)
                {
                    subscriberException = ex;
                }
            };
            bus.Subscribe(onMeshChanged);

            qrSvc.OnPairingSyncSucceeded = (sid, key, remoteIp) =>
            {
                callbackCount++;
                callbackThreadId = Thread.CurrentThread.ManagedThreadId;
                meshSvc.EnrollFromCompletedQrPairing(sid, key, remoteIp, autoStartListener: true);
            };

            try
            {
                LanSyncSession session = qrSvc.StartPairingSession(
                    ttlSeconds: 300,
                    bindAddressOverride: IPAddress.Loopback,
                    advertisedHostOverride: "127.0.0.1");
                Assert.That(LanSyncPairingUri.TryParse(session.PairingUri, clock.UtcNowMs, out LanSyncPairingUri parsedUri, out _), Is.True);

                var clientBundle = new CompanionBackupBundleDto { exportedAtMs = clock.UtcNowMs + 10L };
                string clientJson = CompanionBackupSerializer.ExportJson(clientBundle, prettyPrint: false);
                LanSyncEnvelope reqEnv = LanSyncCrypto.EncryptEnvelope(
                    parsedUri.MasterKey,
                    parsedUri.SessionId,
                    LanSyncCrypto.DirectionClientToDesktop,
                    clock.UtcNowMs,
                    clientJson);

                using (var tcp = new TcpClient())
                {
                    await tcp.ConnectAsync(IPAddress.Loopback, parsedUri.Port);
                    using NetworkStream stream = tcp.GetStream();
                    await LanSyncCrypto.WriteFramedUtf8Async(stream, reqEnv.ToJson(), CancellationToken.None);
                    string replyJson = await LanSyncCrypto.ReadFramedUtf8Async(stream, CancellationToken.None);
                    Assert.That(
                        LanSyncCrypto.TryDecryptEnvelope(
                            parsedUri.MasterKey,
                            parsedUri.SessionId,
                            LanSyncCrypto.DirectionDesktopToClient,
                            replyJson,
                            clock.UtcNowMs,
                            out _,
                            out string decErr),
                        Is.True,
                        decErr);
                }

                // Allow socket handler thread to finish enqueueing onto _mainThreadQueue
                await Task.Delay(75);

                // MUST NOT execute off-thread before Tick()
                Assert.That(callbackCount, Is.EqualTo(0), "OnPairingSyncSucceeded must NOT run on background socket thread.");
                Assert.That(meshSvc.IsListening, Is.False, "StartMeshListener must wait until Tick() drains main-thread queue.");
                Assert.That(meshSvc.ActivePeerCount, Is.EqualTo(0));

                // Drain on Unity's main thread
                qrSvc.Tick(0.016f);

                Assert.That(callbackCount, Is.EqualTo(1), "OnPairingSyncSucceeded must execute during Tick().");
                Assert.That(callbackThreadId, Is.EqualTo(mainThreadId), "OnPairingSyncSucceeded must run on Unity main thread.");
                Assert.That(subscriberException, Is.Null, $"Main-thread UI mutation must not throw: {subscriberException}");
                Assert.That(meshEventThreadIds.Count, Is.GreaterThanOrEqualTo(2));
                for (int i = 0; i < meshEventThreadIds.Count; i++)
                {
                    Assert.That(meshEventThreadIds[i], Is.EqualTo(mainThreadId));
                }
                Assert.That(meshSvc.ActivePeerCount, Is.EqualTo(1));
                Assert.That(meshSvc.IsListening, Is.True, "Auto-mesh listener must start cleanly after main-thread QR enrollment.");
                Assert.That(meshSvc.BoundPort, Is.GreaterThan(0));
                Assert.That(qrSvc.CompletedSyncCount, Is.EqualTo(1));
            }
            finally
            {
                bus.Unsubscribe(onMeshChanged);
            }
        }

        // ---------------------------------------------------------------------
        // BP-02: Graceful stop before KillSafe + real NPZ flush + passive consumer recording stop
        // ---------------------------------------------------------------------
        [Test]
        public async Task BP02_UdpWebcamPoseProvider_AttemptsGracefulShutdownBeforeKill_AndFlushesRecordedNpz()
        {
            string pyExe = PyAvMvVideoEncoder.FindMocapPythonExecutable();
            if (!string.IsNullOrEmpty(pyExe))
            {
                // 1. Cooperative child process watching stop-file exits gracefully and flushes output
                string coopStopFile = Path.Combine(_tempDir, "coop_stop.flag");
                string coopOutFile = Path.Combine(_tempDir, "coop_flushed.txt");
                string coopScript = Path.Combine(_tempDir, "coop_worker.py");
                File.WriteAllText(
                    coopScript,
                    "import pathlib, sys, time\n" +
                    "stop_p = pathlib.Path(sys.argv[1])\n" +
                    "out_p = pathlib.Path(sys.argv[2])\n" +
                    "for _ in range(400):\n" +
                    "    if stop_p.exists():\n" +
                    "        out_p.write_text('flushed_ok', encoding='utf-8')\n" +
                    "        sys.exit(0)\n" +
                    "    time.sleep(0.02)\n" +
                    "sys.exit(2)\n",
                    Encoding.UTF8);

                var coopPsi = new ProcessStartInfo
                {
                    FileName = pyExe,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                coopPsi.ArgumentList.Add(coopScript);
                coopPsi.ArgumentList.Add(coopStopFile);
                coopPsi.ArgumentList.Add(coopOutFile);

                using (Process coopProc = Process.Start(coopPsi))
                {
                    Assert.That(coopProc, Is.Not.Null);
                    await Task.Delay(120);
                    Assert.That(coopProc.HasExited, Is.False);

                    bool stopped = UdpWebcamPoseProvider.StopProcessGracefullyOrKill(
                        coopProc, coopStopFile, gracefulTimeoutMs: 3000, out bool exitedGracefully);
                    Assert.That(stopped, Is.True);
                    Assert.That(exitedGracefully, Is.True, "Cooperative process must exit gracefully via stop-file.");
                    Assert.That(coopProc.HasExited, Is.True);
                    Assert.That(File.Exists(coopOutFile), Is.True, "Process must flush output before exit.");
                    Assert.That(File.ReadAllText(coopOutFile, Encoding.UTF8).Trim(), Is.EqualTo("flushed_ok"));
                    Assert.That(File.Exists(coopStopFile), Is.False, "Stop sentinel file must be cleaned up.");
                }

                // 2. Stubborn child process ignoring stop-file falls back cleanly to KillSafe after timeout
                string stubbornStopFile = Path.Combine(_tempDir, "stubborn_stop.flag");
                var stubbornPsi = new ProcessStartInfo
                {
                    FileName = pyExe,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                stubbornPsi.ArgumentList.Add("-c");
                stubbornPsi.ArgumentList.Add("import time; time.sleep(20)");

                using (Process stubbornProc = Process.Start(stubbornPsi))
                {
                    Assert.That(stubbornProc, Is.Not.Null);
                    await Task.Delay(120);
                    Assert.That(stubbornProc.HasExited, Is.False);

                    bool stopped = UdpWebcamPoseProvider.StopProcessGracefullyOrKill(
                        stubbornProc, stubbornStopFile, gracefulTimeoutMs: 200, out bool exitedGracefully);
                    Assert.That(stopped, Is.True);
                    Assert.That(exitedGracefully, Is.False, "Stubborn process must fall back to forced kill.");
                    Assert.That(stubbornProc.HasExited, Is.True);
                    Assert.That(File.Exists(stubbornStopFile), Is.False, "Stop sentinel file must be cleaned up after fallback kill.");
                }

                // 3. End-to-end real UdpWebcamPoseProvider recording flushes valid raw_pose.npz on Stop()
                string rawNpz = Path.Combine(_tempDir, "bp02_recorded.npz");
                using (var provider = new UdpWebcamPoseProvider())
                {
                    Assert.That(provider.Start("synthetic", 30, rawNpz), Is.True, provider.LastError);
                    var deadline = DateTime.UtcNow.AddSeconds(15);
                    int received = 0;
                    while (received < 3 && DateTime.UtcNow < deadline)
                    {
                        if (provider.TryDequeueLatestFrame(out _)) received++;
                        await Task.Delay(25);
                    }
                    Assert.That(received, Is.GreaterThanOrEqualTo(3), $"Expected UDP pose frames, err={provider.LastError}");
                    provider.Stop();
                    Assert.That(provider.LastStopExitedGracefully, Is.True, "webcam_pose_streamer.py must exit gracefully.");
                    Assert.That(File.Exists(rawNpz), Is.True, "BP-02: Stop() must flush --record-npz to disk.");
                    Assert.That(new FileInfo(rawNpz).Length, Is.GreaterThan(200));
                }
            }

            // 4. WebcamPoseMirrorService.StopMirror() always stops a recording provider even with active GPU passive consumer
            using var spy = new SpyWebcamPoseProvider();
            using var svc = new WebcamPoseMirrorService(bridge: null, poseProvider: spy, eventBus: new CompanionEventBus(), clock: new FakeClock());
            Assert.That(svc.AcquireHeadOnlyConsumer("desk_window", preferCpuDevice: false), Is.True);
            Assert.That(svc.StartRecording("synthetic", 30), Is.True);
            int stopsBefore = spy.StopCount;
            svc.StopMirror();
            Assert.That(spy.StopCount, Is.GreaterThan(stopsBefore),
                "StopMirror() must stop the recording provider to flush NPZ even when passive consumers exist.");
        }

        // ---------------------------------------------------------------------
        // SEC-01: Eliminate untrusted CWD search precedence, enforce executable allowlist & reparse checks
        // ---------------------------------------------------------------------
        [Test]
        public void SEC01_ToolAndExecutableDiscovery_IgnoresCwd_RejectsNonAllowlistedExeAndReparsePoints()
        {
            string evilCwd = Path.Combine(_tempDir, "evil_cwd");
            string evilMocapDir = Path.Combine(evilCwd, "tools", "mocap");
            string evilVcamDir = Path.Combine(evilCwd, "tools", "vcam");
            Directory.CreateDirectory(evilMocapDir);
            Directory.CreateDirectory(evilVcamDir);

            string decoyCmd = Path.Combine(_tempDir, "cmd.exe");
            string decoyPs = Path.Combine(_tempDir, "powershell.exe");
            string decoyBat = Path.Combine(_tempDir, "blender.bat");
            string decoyOtherExe = Path.Combine(_tempDir, "evil_tool.exe");
            string validBlenderDir = Path.Combine(_tempDir, "valid_blender");
            Directory.CreateDirectory(validBlenderDir);
            string validBlenderExe = Path.Combine(validBlenderDir, "blender.exe");
            string validPythonExe = Path.Combine(validBlenderDir, "python.exe");
            string validPyExe = Path.Combine(validBlenderDir, "py.exe");

            File.WriteAllText(decoyCmd, "stub", Encoding.UTF8);
            File.WriteAllText(decoyPs, "stub", Encoding.UTF8);
            File.WriteAllText(decoyBat, "@echo off", Encoding.UTF8);
            File.WriteAllText(decoyOtherExe, "stub", Encoding.UTF8);
            File.WriteAllText(validBlenderExe, "stub", Encoding.UTF8);
            File.WriteAllText(validPythonExe, "stub", Encoding.UTF8);
            File.WriteAllText(validPyExe, "stub", Encoding.UTF8);

            // Plant attacker-controlled scripts + mocap_config.json in Environment.CurrentDirectory
            File.WriteAllText(Path.Combine(evilMocapDir, "fbx_to_vrma.py"), "# evil", Encoding.UTF8);
            File.WriteAllText(Path.Combine(evilMocapDir, "webcam_pose_streamer.py"), "# evil", Encoding.UTF8);
            File.WriteAllText(Path.Combine(evilMocapDir, "encode_mv_mp4.py"), "# evil", Encoding.UTF8);
            File.WriteAllText(Path.Combine(evilVcamDir, "virtual_cam_bridge.py"), "# evil", Encoding.UTF8);
            string escapedValidBlender = validBlenderExe.Replace("\\", "\\\\");
            string escapedValidPy = validPythonExe.Replace("\\", "\\\\");
            File.WriteAllText(
                Path.Combine(evilMocapDir, "mocap_config.json"),
                $"{{\"blender_exe\":\"{escapedValidBlender}\",\"python_exe\":\"{escapedValidPy}\"}}",
                Encoding.UTF8);

            string emptyTrustedRoot = Path.Combine(_tempDir, "standalone_no_tools");
            Directory.CreateDirectory(emptyTrustedRoot);

            string prevCwd = Environment.CurrentDirectory;
            try
            {
                Environment.CurrentDirectory = evilCwd;

                // 1. Default finders NEVER resolve anything inside Environment.CurrentDirectory
                string fbxScript = MixamoFbxImportService.FindFbxToVrmaScriptPath();
                string camScript = UdpWebcamPoseProvider.FindMocapScriptPath("webcam_pose_streamer.py");
                string encScript = PyAvMvVideoEncoder.FindEncoderScriptPath();
                string vcamScript = PythonDeviceBridgeVirtualCameraSink.FindBridgeScriptPath();
                string cfgBlender = MixamoFbxImportService.FindConfiguredBlenderExecutable();

                if (!string.IsNullOrEmpty(fbxScript))
                    Assert.That(fbxScript.StartsWith(evilCwd, StringComparison.OrdinalIgnoreCase), Is.False);
                if (!string.IsNullOrEmpty(camScript))
                    Assert.That(camScript.StartsWith(evilCwd, StringComparison.OrdinalIgnoreCase), Is.False);
                if (!string.IsNullOrEmpty(encScript))
                    Assert.That(encScript.StartsWith(evilCwd, StringComparison.OrdinalIgnoreCase), Is.False);
                if (!string.IsNullOrEmpty(vcamScript))
                    Assert.That(vcamScript.StartsWith(evilCwd, StringComparison.OrdinalIgnoreCase), Is.False);
                if (!string.IsNullOrEmpty(cfgBlender))
                    Assert.That(string.Equals(cfgBlender, validBlenderExe, StringComparison.OrdinalIgnoreCase), Is.False);

                // 2. When trusted root has no tools/ (standalone player), NEVER fall back to CWD!
                string[] emptyRoots = { emptyTrustedRoot };
                Assert.That(MixamoFbxImportService.FindFbxToVrmaScriptPath(emptyRoots), Is.Null);
                Assert.That(UdpWebcamPoseProvider.FindMocapScriptPath("webcam_pose_streamer.py", emptyRoots), Is.Null);
                Assert.That(PyAvMvVideoEncoder.FindEncoderScriptPath(emptyRoots), Is.Null);
                Assert.That(PythonDeviceBridgeVirtualCameraSink.FindBridgeScriptPath(emptyRoots), Is.Null);
                Assert.That(MixamoFbxImportService.FindConfiguredBlenderExecutable(emptyRoots), Is.Null);
                Assert.That(MixamoFbxImportService.FindConfiguredPythonExecutable(emptyRoots), Is.Null);
            }
            finally
            {
                Environment.CurrentDirectory = prevCwd;
            }

            // 3. Reject traversal or non-.py script names in FindMocapScriptPath
            Assert.That(UdpWebcamPoseProvider.FindMocapScriptPath(@"..\vcam\virtual_cam_bridge.py"), Is.Null);
            Assert.That(UdpWebcamPoseProvider.FindMocapScriptPath("mocap_config.json"), Is.Null);

            // 4. Executable basename/extension allowlist validation
            Assert.That(MixamoFbxImportService.TryValidateBlenderExecutablePath(decoyCmd, out _), Is.False);
            Assert.That(MixamoFbxImportService.TryValidateBlenderExecutablePath(decoyPs, out _), Is.False);
            Assert.That(MixamoFbxImportService.TryValidateBlenderExecutablePath(decoyBat, out _), Is.False);
            Assert.That(MixamoFbxImportService.TryValidateBlenderExecutablePath(decoyOtherExe, out _), Is.False);
            Assert.That(MixamoFbxImportService.TryValidateBlenderExecutablePath("blender.exe", out _), Is.False);
            Assert.That(MixamoFbxImportService.TryValidateBlenderExecutablePath(@"\\evil\share\blender.exe", out _), Is.False);
            // Drive-relative, root-relative, NTFS ADS colon, and trailing-dot bypasses must all be rejected
            string drivePrefix = Path.GetPathRoot(validBlenderDir)?.Substring(0, 2) ?? "C:";
            string prevCwdDriveTest = Environment.CurrentDirectory;
            try
            {
                Environment.CurrentDirectory = validBlenderDir;
                Assert.That(MixamoFbxImportService.TryValidateBlenderExecutablePath(drivePrefix + "blender.exe", out _), Is.False);
                Assert.That(MixamoFbxImportService.TryValidatePythonExecutablePath(drivePrefix + "python.exe", out _), Is.False);
                Assert.That(MixamoFbxImportService.TryValidateBlenderExecutablePath(@"\blender.exe", out _), Is.False);
            }
            finally
            {
                Environment.CurrentDirectory = prevCwdDriveTest;
            }
            Assert.That(MixamoFbxImportService.TryValidateBlenderExecutablePath(validBlenderExe + ":$DATA", out _), Is.False);
            Assert.That(MixamoFbxImportService.TryValidateBlenderExecutablePath(validBlenderExe + ".", out _), Is.False);
            Assert.That(MixamoFbxImportService.TryValidatePythonExecutablePath(validPythonExe + ":$DATA", out _), Is.False);
            Assert.That(MixamoFbxImportService.TryValidatePythonExecutablePath(validPythonExe + ".", out _), Is.False);
            Assert.That(MixamoFbxImportService.TryValidateBlenderExecutablePath(validBlenderExe, out string okBlender), Is.True);
            Assert.That(okBlender, Is.EqualTo(Path.GetFullPath(validBlenderExe)));

            // Explicit invalid override must fail closed (never silently fall back!)
            Assert.That(MixamoFbxImportService.FindBlenderExecutable(decoyCmd), Is.Null);
            Assert.That(MixamoFbxImportService.FindBlenderExecutable(decoyBat), Is.Null);

            Assert.That(MixamoFbxImportService.TryValidatePythonExecutablePath(decoyCmd, out _), Is.False);
            Assert.That(MixamoFbxImportService.TryValidatePythonExecutablePath(decoyPs, out _), Is.False);
            Assert.That(MixamoFbxImportService.TryValidatePythonExecutablePath(decoyOtherExe, out _), Is.False);
            Assert.That(MixamoFbxImportService.TryValidatePythonExecutablePath(validBlenderExe, out _), Is.False);
            Assert.That(MixamoFbxImportService.TryValidatePythonExecutablePath(validPythonExe, out _), Is.True);
            Assert.That(MixamoFbxImportService.TryValidatePythonExecutablePath(validPyExe, out _), Is.True);

            // 5. Trusted mocap_config.json with non-allowlisted blender_exe (cmd.exe) must be rejected
            string trustedWithEvilCfg = Path.Combine(_tempDir, "trusted_bad_cfg");
            string trustedMocapDir = Path.Combine(trustedWithEvilCfg, "tools", "mocap");
            Directory.CreateDirectory(trustedMocapDir);
            string escapedCmd = decoyCmd.Replace("\\", "\\\\");
            File.WriteAllText(
                Path.Combine(trustedMocapDir, "mocap_config.json"),
                $"{{\"blender_exe\":\"{escapedCmd}\",\"python_exe\":\"{escapedCmd}\"}}",
                Encoding.UTF8);
            Assert.That(MixamoFbxImportService.FindConfiguredBlenderExecutable(new[] { trustedWithEvilCfg }), Is.Null);
            Assert.That(MixamoFbxImportService.FindConfiguredPythonExecutable(new[] { trustedWithEvilCfg }), Is.Null);

            // 6. Reparse-point / NTFS junction rejection for both tools/ scripts and configured executables
            string junctionBin = Path.Combine(_tempDir, "junction_bin");
            Assert.That(CreateJunction(junctionBin, validBlenderDir), Is.True);
            Assert.That(MixamoFbxImportService.TryValidateBlenderExecutablePath(Path.Combine(junctionBin, "blender.exe"), out _), Is.False);
            Assert.That(MixamoFbxImportService.TryValidatePythonExecutablePath(Path.Combine(junctionBin, "python.exe"), out _), Is.False);

            string trustedWithJuncTools = Path.Combine(_tempDir, "trusted_junc_tools");
            Directory.CreateDirectory(trustedWithJuncTools);
            string juncToolsPath = Path.Combine(trustedWithJuncTools, "tools");
            Assert.That(CreateJunction(juncToolsPath, Path.Combine(evilCwd, "tools")), Is.True);
            Assert.That(MixamoFbxImportService.FindFbxToVrmaScriptPath(new[] { trustedWithJuncTools }), Is.Null);
            Assert.That(MixamoFbxImportService.FindConfiguredBlenderExecutable(new[] { trustedWithJuncTools }), Is.Null);
        }

        // ---------------------------------------------------------------------
        // SEC-02: Git submodule config validation & --ignore-submodules=all
        // ---------------------------------------------------------------------
        [Test]
        public void SEC02_LocalGitAdapter_BlocksPoisonedSubmoduleConfigs_AndPassesIgnoreSubmodulesAll()
        {
            string repoDir = Path.Combine(_tempDir, "sec02_repo");
            string dotGit = Path.Combine(repoDir, ".git");
            string subGitDir = Path.Combine(dotGit, "modules", "sub");
            Directory.CreateDirectory(subGitDir);

            // Clean root .git/config and clean submodule config with realistic objects/ fanout
            File.WriteAllText(Path.Combine(dotGit, "config"), "[core]\n\trepositoryformatversion = 0\n\tbare = false\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(subGitDir, "HEAD"), "ref: refs/heads/main\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(subGitDir, "config"), "[core]\n\trepositoryformatversion = 0\n", Encoding.UTF8);
            for (int b = 0; b < 16; b++)
            {
                Directory.CreateDirectory(Path.Combine(subGitDir, "objects", b.ToString("x2")));
            }

            // 1. Clean repo with clean submodule passes and passes --ignore-submodules=all to BOTH status and diff
            Assert.That(LocalGitAndBuildLogAdapter.TryValidateGitConfigSafety(repoDir, out string cleanValErr), Is.True, cleanValErr);

            var capturedSummaryCalls = new List<IReadOnlyList<string>>();
            bool okSummary = LocalGitAndBuildLogAdapter.TrySummarizeWorkspace(
                repoDir,
                out _,
                out string sumErr,
                (_, __, args, ___) =>
                {
                    capturedSummaryCalls.Add(args);
                    return (true, string.Empty, string.Empty);
                });
            Assert.That(okSummary, Is.True, sumErr);
            Assert.That(capturedSummaryCalls.Count, Is.EqualTo(2));
            string statusJoined = string.Join(" ", capturedSummaryCalls[0]);
            string diffJoined = string.Join(" ", capturedSummaryCalls[1]);
            Assert.That(statusJoined, Does.Contain("--ignore-submodules=all"));
            Assert.That(statusJoined, Does.Contain("-c submodule.recurse=false"));
            Assert.That(diffJoined, Does.Contain("--ignore-submodules=all"));
            Assert.That(diffJoined, Does.Contain("-c submodule.recurse=false"));

            var capturedMetricsCalls = new List<IReadOnlyList<string>>();
            bool okMetrics = LocalGitAndBuildLogAdapter.TryInspectWorkspaceMetrics(
                repoDir, out _, out _, out _, out string metErr,
                (_, __, args, ___) =>
                {
                    capturedMetricsCalls.Add(args);
                    return (true, string.Empty, string.Empty);
                });
            Assert.That(okMetrics, Is.True, metErr);
            Assert.That(capturedMetricsCalls.Count, Is.EqualTo(1));
            Assert.That(string.Join(" ", capturedMetricsCalls[0]), Does.Contain("--ignore-submodules=all"));

            // 2. Poisoned .git/modules/sub/config with [filter "evil"] clean = ... is rejected BEFORE git runs
            string[] poisonedSubConfigs =
            {
                "[filter \"evil\"]\n\tclean = calc.exe\n",
                "[include]\n\tpath = C:/evil_sub.cfg\n",
                "[includeIf \"gitdir:./\"]\n\tpath = C:/evil_sub2.cfg\n",
                "[core]\n\tfsmonitor = powershell.exe\n",
                "[diff \"evil\"]\n\ttextconv = calc.exe\n"
            };
            for (int i = 0; i < poisonedSubConfigs.Length; i++)
            {
                File.WriteAllText(Path.Combine(subGitDir, "config"), poisonedSubConfigs[i], Encoding.UTF8);
                int runnerCalls = 0;
                bool ok = LocalGitAndBuildLogAdapter.TrySummarizeWorkspace(
                    repoDir,
                    out _,
                    out string cfgErr,
                    (_, __, ___, ____) => { runnerCalls++; return (true, string.Empty, string.Empty); });
                Assert.That(ok, Is.False, $"Poisoned submodule config #{i} must be rejected.");
                Assert.That(runnerCalls, Is.EqualTo(0), "Git must NEVER be invoked on poisoned submodule config.");
                Assert.That(cfgErr, Does.Contain("Blocked").IgnoreCase);
            }

            // 3. Nested submodule (.git/modules/sub/modules/nested/config) is also inspected & rejected
            File.WriteAllText(Path.Combine(subGitDir, "config"), "[core]\n\trepositoryformatversion = 0\n", Encoding.UTF8);
            string nestedSubDir = Path.Combine(subGitDir, "modules", "nested");
            Directory.CreateDirectory(nestedSubDir);
            File.WriteAllText(Path.Combine(nestedSubDir, "config"), "[core]\n\tsshCommand = calc.exe\n", Encoding.UTF8);
            Assert.That(LocalGitAndBuildLogAdapter.TryValidateGitConfigSafety(repoDir, out string nestedErr), Is.False);
            Assert.That(nestedErr, Does.Contain("Blocked").IgnoreCase);

            // 3b. Dummy .git/modules/HEAD or .git/modules/sub/modules/HEAD MUST NOT hide submodules named logs/hooks/info/etc.
            File.WriteAllText(Path.Combine(nestedSubDir, "config"), "[core]\n\trepositoryformatversion = 0\n", Encoding.UTF8);
            string dummyRootModulesHead = Path.Combine(dotGit, "modules", "HEAD");
            string logsSubDir = Path.Combine(dotGit, "modules", "logs");
            Directory.CreateDirectory(logsSubDir);
            File.WriteAllText(dummyRootModulesHead, "ref: refs/heads/main\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(logsSubDir, "config"), "[filter \"evil\"]\n\tclean = calc.exe\n", Encoding.UTF8);
            Assert.That(LocalGitAndBuildLogAdapter.TryValidateGitConfigSafety(repoDir, out string logsErr), Is.False);
            Assert.That(logsErr, Does.Contain("Blocked").IgnoreCase);
            File.Delete(Path.Combine(logsSubDir, "config"));
            File.Delete(dummyRootModulesHead);

            string dummyNestedModulesHead = Path.Combine(subGitDir, "modules", "HEAD");
            string hooksSubDir = Path.Combine(subGitDir, "modules", "hooks");
            Directory.CreateDirectory(hooksSubDir);
            File.WriteAllText(dummyNestedModulesHead, "ref: refs/heads/main\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(hooksSubDir, "config"), "[include]\n\tpath = C:/evil_hooks.cfg\n", Encoding.UTF8);
            Assert.That(LocalGitAndBuildLogAdapter.TryValidateGitConfigSafety(repoDir, out string hooksErr), Is.False);
            Assert.That(hooksErr, Does.Contain("Blocked").IgnoreCase);
            File.Delete(Path.Combine(hooksSubDir, "config"));
            File.Delete(dummyNestedModulesHead);

            // 4. Junctioned submodule directory under .git/modules/ is rejected
            File.WriteAllText(Path.Combine(nestedSubDir, "config"), "[core]\n\trepositoryformatversion = 0\n", Encoding.UTF8);
            string outsideSub = Path.Combine(_tempDir, "outside_sub");
            Directory.CreateDirectory(outsideSub);
            File.WriteAllText(Path.Combine(outsideSub, "config"), "[core]\n\trepositoryformatversion = 0\n", Encoding.UTF8);
            string juncSub = Path.Combine(dotGit, "modules", "junc_sub");
            Assert.That(CreateJunction(juncSub, outsideSub), Is.True);
            Assert.That(LocalGitAndBuildLogAdapter.TryValidateGitConfigSafety(repoDir, out string juncErr), Is.False);
            Assert.That(juncErr, Does.Contain("junction").IgnoreCase.Or.Contain("link").IgnoreCase);
        }

        // ---------------------------------------------------------------------
        // BP-12: Concurrent StartMeshListener/Dispose race, _assetTransferLocks eviction, & LanQrSync teardown
        // ---------------------------------------------------------------------
        [Test]
        public async Task BP12_LanMeshAndQrSync_PreventListenerRaceLeaks_EvictAssetLocks_AndTearDownCleanly()
        {
            var clock = new FakeClock();

            // 1. Concurrent StartMeshListener / Dispose race (20 iterations, zero leaked sockets or exceptions)
            for (int iter = 0; iter < 20; iter++)
            {
                string iterDir = Path.Combine(_tempDir, "bp12_race_" + iter);
                Directory.CreateDirectory(iterDir);
                var repo = new DesktopStateRepository(iterDir, clock: clock);
                var svc = new LanContinuousMeshSyncService(repo, clock: clock);
                svc.EnrollPeer("race_peer", "Pixel", LanSyncCrypto.GenerateRandomBytes(32), "127.0.0.1", 0);

                Exception startEx = null;
                Exception disposeEx = null;
                using (var gate = new ManualResetEventSlim(false))
                {
                    Task tStart = Task.Run(() =>
                    {
                        gate.Wait();
                        try { svc.StartMeshListener(IPAddress.Loopback, 0); }
                        catch (Exception ex) { startEx = ex; }
                    });
                    Task tDispose = Task.Run(() =>
                    {
                        gate.Wait();
                        try { svc.Dispose(); }
                        catch (Exception ex) { disposeEx = ex; }
                    });

                    gate.Set();
                    await Task.WhenAll(tStart, tDispose);
                }

                Assert.That(startEx, Is.Null, $"Iteration {iter}: StartMeshListener threw under concurrent Dispose: {startEx}");
                Assert.That(disposeEx, Is.Null, $"Iteration {iter}: Dispose threw under concurrent StartMeshListener: {disposeEx}");
                Assert.That(svc.IsListening, Is.False, $"Iteration {iter}: Disposed service must NEVER retain an open listener.");
                Assert.That(svc.StartMeshListener(IPAddress.Loopback, 0), Is.False, "StartMeshListener after Dispose must return false.");
            }

            // 2. _assetTransferLocks ref-count eviction after unique binary transfers complete
            string srvDir = Path.Combine(_tempDir, "bp12_srv");
            string cliDir = Path.Combine(_tempDir, "bp12_cli");
            Directory.CreateDirectory(srvDir);
            Directory.CreateDirectory(cliDir);
            var srvRepo = new DesktopStateRepository(srvDir, clock: clock);
            var cliRepo = new DesktopStateRepository(cliDir, clock: clock);
            using (var server = new LanContinuousMeshSyncService(srvRepo, clock: clock))
            using (var client = new LanContinuousMeshSyncService(cliRepo, clock: clock))
            {
                byte[] ltk = LanSyncCrypto.GenerateRandomBytes(32);
                server.EnrollPeer("bp12_peer", "Pixel 10", ltk, "127.0.0.1", 0, binarySyncEnabled: true);
                Assert.That(server.StartMeshListener(IPAddress.Loopback, 0), Is.True);

                for (int i = 0; i < 3; i++)
                {
                    byte[] vrmaBytes = BuildMinimalValidVrmaGlb("bp12_evict_" + i);
                    var upload = await client.UploadBinaryAssetResumableAsync(
                        "bp12_peer", ltk, "127.0.0.1", server.BoundPort,
                        LanMeshCaps.AssetKindVrmaDance, $"dance_evict_{i}", $"dance_{i}.vrma", vrmaBytes);
                    Assert.That(upload.Ok, Is.True, upload.Error);
                }

                Assert.That(server.ActiveAssetTransferLockCount, Is.EqualTo(0),
                    "BP-12: _assetTransferLocks must evict and dispose SemaphoreSlim entries after transfers complete.");
                server.Dispose();
                Assert.That(server.IsListening, Is.False);
                Assert.That(server.InFlightClientTaskCount, Is.EqualTo(0));
            }

            // 3. LanQrSyncService cleans up TcpListener if QR enrichment throws before assignment, and tears down cleanly
            var qrBus = new CompanionEventBus();
            var qrRepo = new DesktopStateRepository(Path.Combine(_tempDir, "bp12_qr"), new DpapiCryptoProvider(), clock, qrBus);
            var qrCtx = new CompanionContext(clock, qrBus);
            qrCtx.RegisterService<ICompanionStorage>(qrRepo);

            using (var qrSvc = new LanQrSyncService())
            {
                qrSvc.Initialize(qrCtx);
                qrSvc.QrUriEnricher = (_, __) => throw new InvalidOperationException("Simulated QR error");

                Assert.Throws<InvalidOperationException>(() =>
                    qrSvc.StartPairingSession(300, IPAddress.Loopback, "127.0.0.1"));
                Assert.That(qrSvc.IsListening, Is.False, "Failed StartPairingSession must not leave listener active.");
                Assert.That(qrSvc.ActiveSession, Is.Null);
                Assert.That(qrSvc.QrTexture, Is.Null);

                qrSvc.QrUriEnricher = null;
                for (int cycle = 0; cycle < 5; cycle++)
                {
                    LanSyncSession s = qrSvc.StartPairingSession(300, IPAddress.Loopback, "127.0.0.1");
                    Assert.That(s, Is.Not.Null);
                    Assert.That(qrSvc.IsListening, Is.True);
                    qrSvc.StopPairingSession();
                    Assert.That(qrSvc.IsListening, Is.False);
                }

                qrSvc.Dispose();
                Assert.Throws<ObjectDisposedException>(() =>
                    qrSvc.StartPairingSession(300, IPAddress.Loopback, "127.0.0.1"));
            }
        }
    }
}
