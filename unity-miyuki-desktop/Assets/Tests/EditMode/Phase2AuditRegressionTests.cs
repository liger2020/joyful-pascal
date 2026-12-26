using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Platform.Win32;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    /// <summary>
    /// Targeted regression suite verifying all Desktop &amp; Shared Core fixes for Phase 2 findings
    /// (F-01 through F-09 and F-12).
    /// </summary>
    [TestFixture]
    public sealed class Phase2AuditRegressionTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1766000000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 20, 10, 0, 0);
            public float RealtimeSinceStartup { get; set; } = 10f;
        }

        private sealed class QueuedSyncContext : SynchronizationContext
        {
            private readonly ConcurrentQueue<(SendOrPostCallback Cb, object State)> _queue =
                new ConcurrentQueue<(SendOrPostCallback, object)>();

            public int PostCount { get; private set; }
            public int OwnerThreadId { get; } = Thread.CurrentThread.ManagedThreadId;

            public override void Post(SendOrPostCallback d, object state)
            {
                PostCount++;
                _queue.Enqueue((d, state));
            }

            public void DrainAll()
            {
                while (_queue.TryDequeue(out var item))
                {
                    item.Cb(item.State);
                }
            }
        }

        private sealed class RecordingWebcamProvider : IWebcamPoseProvider
        {
            public bool IsRunning { get; private set; }
            public bool MirrorFlip { get; set; }
            public string LastError { get; private set; } = string.Empty;
            public bool ThrowOnStart { get; set; }
            public int StartCallThreadId { get; private set; }
            public SynchronizationContext StartCallSyncContext { get; private set; }
            public event Action<LivePoseFrame> OnPoseFrameReceived { add { } remove { } }

            public bool Start(string source = "0", int fps = 30, string recordNpzPath = null)
            {
                StartCallThreadId = Thread.CurrentThread.ManagedThreadId;
                StartCallSyncContext = SynchronizationContext.Current;
                if (ThrowOnStart)
                {
                    throw new InvalidOperationException("Simulated main-thread UnityException in provider Start");
                }
                IsRunning = true;
                return true;
            }

            public void Stop() => IsRunning = false;
            public bool TryDequeueLatestFrame(out LivePoseFrame frame) { frame = null; return false; }
            public void Dispose() => Stop();
        }

        private sealed class FaultInjectingCryptoProvider : ICryptoProvider
        {
            public int ProtectCallCount { get; private set; }
            public int FailOnProtectCall { get; set; } = -1;
            public readonly List<string> ProtectedJsonPayloads = new List<string>();

            public byte[] Protect(byte[] plaintext)
            {
                ProtectCallCount++;
                if (FailOnProtectCall > 0 && ProtectCallCount == FailOnProtectCall)
                {
                    throw new CryptographicException($"Simulated DPAPI failure at Protect #{ProtectCallCount}");
                }
                ProtectedJsonPayloads.Add(Encoding.UTF8.GetString(plaintext));
                var copy = new byte[plaintext.Length];
                Buffer.BlockCopy(plaintext, 0, copy, 0, plaintext.Length);
                return copy;
            }

            public byte[] Unprotect(byte[] protectedPayload)
            {
                var copy = new byte[protectedPayload.Length];
                Buffer.BlockCopy(protectedPayload, 0, copy, 0, protectedPayload.Length);
                return copy;
            }
        }

        private sealed class FakeSpoutSink : IVirtualCameraTextureSink
        {
            public string SinkId => "FakeSpout";
            public bool IsAvailableOnPlatform => true;
            public bool IsActive { get; private set; }
            public string ActiveSenderName { get; private set; } = string.Empty;
            public string StatusDetail => "Fake";
            public long FramesSubmitted { get; private set; }
            public bool Start(string senderName, int width, int height, bool straightAlpha) { IsActive = true; ActiveSenderName = senderName; return true; }
            public bool PublishTexture(IntPtr nativeTexturePtr, int width, int height, bool straightAlpha) { FramesSubmitted++; return true; }
            public void Stop() => IsActive = false;
            public void Dispose() => Stop();
        }

        private string _tempDir;
        private readonly List<string> _junctionsToUnlink = new List<string>();
        private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase2Reg_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null) UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
            _createdObjects.Clear();

            for (int i = _junctionsToUnlink.Count - 1; i >= 0; i--)
            {
                string j = _junctionsToUnlink[i];
                if (!string.IsNullOrEmpty(j) && Directory.Exists(j))
                {
                    try { Directory.Delete(j, recursive: false); }
                    catch (Exception) { /* Best-effort junction unlink */ }
                }
            }
            _junctionsToUnlink.Clear();

            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); }
                catch (Exception) { /* Best-effort cleanup */ }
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
            if (proc.ExitCode == 0 && Directory.Exists(junctionPath))
            {
                _junctionsToUnlink.Add(junctionPath);
                return true;
            }
            return false;
        }

        private static byte[] BuildGlbWithJson(string jsonText)
        {
            byte[] jsonBytes = Encoding.UTF8.GetBytes(jsonText);
            int paddedLen = (jsonBytes.Length + 3) & ~3;
            int totalLen = 12 + 8 + paddedLen;
            var glb = new byte[totalLen];
            glb[0] = (byte)'g'; glb[1] = (byte)'l'; glb[2] = (byte)'T'; glb[3] = (byte)'F';
            BitConverter.GetBytes(2u).CopyTo(glb, 4);
            BitConverter.GetBytes((uint)totalLen).CopyTo(glb, 8);
            BitConverter.GetBytes((uint)paddedLen).CopyTo(glb, 12);
            glb[16] = (byte)'J'; glb[17] = (byte)'S'; glb[18] = (byte)'O'; glb[19] = (byte)'N';
            Buffer.BlockCopy(jsonBytes, 0, glb, 20, jsonBytes.Length);
            for (int i = jsonBytes.Length; i < paddedLen; i++) glb[20 + i] = 0x20;
            return glb;
        }

        private static byte[] BuildSyntheticPngHeaderOnly(int width, int height)
        {
            var png = new byte[33];
            png[0] = 0x89; png[1] = 0x50; png[2] = 0x4E; png[3] = 0x47;
            png[4] = 0x0D; png[5] = 0x0A; png[6] = 0x1A; png[7] = 0x0A;
            png[11] = 13; // IHDR length
            png[12] = (byte)'I'; png[13] = (byte)'H'; png[14] = (byte)'D'; png[15] = (byte)'R';
            png[16] = (byte)((width >> 24) & 0xFF);
            png[17] = (byte)((width >> 16) & 0xFF);
            png[18] = (byte)((width >> 8) & 0xFF);
            png[19] = (byte)(width & 0xFF);
            png[20] = (byte)((height >> 24) & 0xFF);
            png[21] = (byte)((height >> 16) & 0xFF);
            png[22] = (byte)((height >> 8) & 0xFF);
            png[23] = (byte)(height & 0xFF);
            png[24] = 8; // bit depth
            png[25] = 6; // RGBA
            return png;
        }

        // ---------------------------------------------------------------------
        // F-01: WebcamPoseMirrorService main-thread resume + Slot-3 leak + UDP Stop drain
        // ---------------------------------------------------------------------
        [Test]
        public void F01_StartMirrorAsync_ResumesOnSyncContext_ReleasesSlot3OnException_AndDrainsUdpStop()
        {
            SynchronizationContext prevCtx = SynchronizationContext.Current;
            var mainCtx = new QueuedSyncContext();
            var scheduler = new GpuVramBudgetScheduler();
            scheduler.ConfigureProfile(VramProfileKind.Laptop8Gb);

            var unloadGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            scheduler.RegisterSlot2UnloadHandler((_, __) => unloadGate.Task);

            var bus = new CompanionEventBus();
            int eventThreadId = -1;
            bus.Subscribe<CreativeStudioStateChangedEvent>(_ => eventThreadId = Thread.CurrentThread.ManagedThreadId);

            var provider = new RecordingWebcamProvider();
            using var service = new WebcamPoseMirrorService(bridge: null, poseProvider: provider, eventBus: bus, vramScheduler: scheduler);

            try
            {
                // Make Slot 2 warm-resident so AcquireSlot3BurstAsync yields asynchronously on 8 GB Laptop profile
                using (IVramLease brainLease = scheduler.AcquireSlot2BrainAsync("Chat", VramLeasePriority.Interactive, "gemma-4-e2b", "chat").GetAwaiter().GetResult())
                {
                    Assert.That(scheduler.GetSnapshot().Slot2.IsOccupied, Is.True);
                }

                SynchronizationContext.SetSynchronizationContext(mainCtx);
                Task<bool> startTask = service.StartMirrorAsync("synthetic", 30);
                Assert.That(startTask.IsCompleted, Is.False, "Should suspend while Slot 2 parks asynchronously.");

                // Complete Slot-2 unload from a ThreadPool worker thread
                Task.Run(() => unloadGate.SetResult(true)).GetAwaiter().GetResult();

                // Continuation must be posted back to mainCtx (NOT executed on ThreadPool!)
                var sw = Stopwatch.StartNew();
                while (mainCtx.PostCount == 0 && sw.ElapsedMilliseconds < 1500) Thread.Sleep(2);
                Assert.That(mainCtx.PostCount, Is.GreaterThanOrEqualTo(1), "StartMirrorAsync must resume on captured SynchronizationContext.");
                Assert.That(startTask.IsCompleted, Is.False, "Continuation must wait for main SynchronizationContext pump.");

                mainCtx.DrainAll();
                Assert.That(startTask.IsCompleted, Is.True);
                Assert.That(startTask.Result, Is.True);
                Assert.That(provider.StartCallThreadId, Is.EqualTo(mainCtx.OwnerThreadId), "_provider.Start must run on main thread.");
                Assert.That(eventThreadId, Is.EqualTo(mainCtx.OwnerThreadId), "CreativeStudioStateChangedEvent must publish on main thread.");
                Assert.That(scheduler.GetSnapshot().Slot3.IsOccupied, Is.True);
                service.StopMirror();
                Assert.That(scheduler.GetSnapshot().Slot3.IsOccupied, Is.False);

                // Provider exception during StartMirrorAsync MUST release Slot-3 VRAM lease cleanly (no permanent leak!)
                provider.ThrowOnStart = true;
                Task<bool> failTask = service.StartMirrorAsync("synthetic", 30);
                mainCtx.DrainAll();
                Assert.That(failTask.GetAwaiter().GetResult(), Is.False);
                Assert.That(service.MirrorState.VramBurstLeaseActive, Is.False);
                Assert.That(scheduler.GetSnapshot().Slot3.IsOccupied, Is.False, "Slot-3 lease must not leak when provider.Start throws.");
                Assert.That(service.MirrorState.LastError, Does.Contain("Simulated main-thread"));
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(prevCtx);
                scheduler.Dispose();
            }

            // UdpWebcamPoseProvider.Stop() must drain _recvTask cleanly before disposing _cts across repeated cycles
            using var udpProvider = new UdpWebcamPoseProvider();
            for (int cycle = 0; cycle < 5; cycle++)
            {
                Assert.That(udpProvider.StartLoopbackListenerOnly(), Is.True);
                Assert.DoesNotThrow(() => udpProvider.Stop());
            }
        }

        // ---------------------------------------------------------------------
        // F-02: LocalGitAndBuildLogAdapter config/env/flags/UNC/reparse hardening
        // ---------------------------------------------------------------------
        [Test]
        public void F02_GitAdapter_BlocksMaliciousGitConfig_SetsSafeFlagsAndEnv_AndRejectsUncAndReparse()
        {
            // 1. Safe flags & process env vars (including stripping inherited ambient GIT_* variables)
            string[] diffFlags = LocalGitAndBuildLogAdapter.BuildSafeGitArgs("diff", "--no-ext-diff", "--no-textconv", "--stat");
            string joined = string.Join(" ", diffFlags);
            Assert.That(joined, Does.Contain("-c core.attributesFile=NUL"));
            Assert.That(joined, Does.Contain("--no-textconv"));
            Assert.That(joined, Does.Contain("-c core.fsmonitor=false"));

            string prevGitDir = Environment.GetEnvironmentVariable("GIT_DIR");
            string prevGitCfgParams = Environment.GetEnvironmentVariable("GIT_CONFIG_PARAMETERS");
            string prevGitCfgCount = Environment.GetEnvironmentVariable("GIT_CONFIG_COUNT");
            try
            {
                Environment.SetEnvironmentVariable("GIT_DIR", @"C:\evil\.git");
                Environment.SetEnvironmentVariable("GIT_CONFIG_PARAMETERS", "'core.sshCommand=calc.exe'");
                Environment.SetEnvironmentVariable("GIT_CONFIG_COUNT", "1");

                ProcessStartInfo psi = LocalGitAndBuildLogAdapter.BuildSafeGitProcessStartInfo(_tempDir, "git", diffFlags);
                Assert.That(psi.Environment["GIT_CONFIG_NOSYSTEM"], Is.EqualTo("1"));
                Assert.That(psi.Environment["GIT_CONFIG_GLOBAL"], Is.EqualTo("NUL"));
                Assert.That(psi.Environment["GIT_ATTR_NOSYSTEM"], Is.EqualTo("1"));
                Assert.That(psi.Environment.ContainsKey("GIT_DIR"), Is.False, "Ambient GIT_DIR must be stripped.");
                Assert.That(psi.Environment.ContainsKey("GIT_CONFIG_PARAMETERS"), Is.False, "Ambient GIT_CONFIG_PARAMETERS must be stripped.");
                Assert.That(psi.Environment.ContainsKey("GIT_CONFIG_COUNT"), Is.False, "Ambient GIT_CONFIG_COUNT must be stripped.");
            }
            finally
            {
                Environment.SetEnvironmentVariable("GIT_DIR", prevGitDir);
                Environment.SetEnvironmentVariable("GIT_CONFIG_PARAMETERS", prevGitCfgParams);
                Environment.SetEnvironmentVariable("GIT_CONFIG_COUNT", prevGitCfgCount);
            }

            // 2. Reject UNC & junction repo directories
            Assert.That(LocalGitAndBuildLogAdapter.TryValidateRepoDirectory(@"\\attacker\share\repo", out _, out string uncErr), Is.False);
            Assert.That(uncErr, Does.Contain("UNC").IgnoreCase);

            string realRepo = Path.Combine(_tempDir, "real_repo");
            Directory.CreateDirectory(realRepo);
            string junctionRepo = Path.Combine(_tempDir, "junction_repo");
            Assert.That(CreateJunction(junctionRepo, realRepo), Is.True);
            Assert.That(LocalGitAndBuildLogAdapter.TryValidateRepoDirectory(junctionRepo, out _, out string jErr), Is.False);
            Assert.That(jErr, Does.Contain("junction").IgnoreCase.Or.Contain("link").IgnoreCase);

            // 3. Reject malicious .git/config keys (including single-line, dot-section, multiline \, unclosed header, gitProxy) BEFORE invoking git runner
            string[] evilConfigs =
            {
                "[filter \"pwn\"]\n\tclean = calc.exe\n",
                "[filter \"pwn\"]\n\tsmudge = calc.exe\n",
                "[diff \"pwn\"]\n\ttextconv = powershell.exe\n",
                "[include]\n\tpath = C:/evil.cfg\n",
                "[core]\n\tsshCommand = calc.exe\n",
                "[filter \"pwn\"] clean = calc.exe\n",
                "[diff \"pwn\"] textconv = calc.exe\n",
                "[core] sshCommand = calc.exe\n",
                "[includeIf.gitdir:./]\n\tpath = evil.cfg\n",
                "[filter.pwn]\n\tprocess = calc.exe\n",
                "[alias]\n\tst = \\\n!calc.exe\n",
                "[core]\n\tgitProxy = calc.exe\n",
                "[core]\n\talternateRefsCommand = calc.exe\n",
                "[unclosed_header\n\tclean = calc.exe\n",
                "\uFEFF[include]\n\tpath = C:/bom_evil.cfg\n"
            };
            string dotGitDir = Path.Combine(realRepo, ".git");
            Directory.CreateDirectory(dotGitDir);
            for (int i = 0; i < evilConfigs.Length; i++)
            {
                File.WriteAllText(Path.Combine(dotGitDir, "config"), evilConfigs[i], Encoding.UTF8);
                int runnerCalls = 0;
                bool ok = LocalGitAndBuildLogAdapter.TrySummarizeWorkspace(
                    realRepo,
                    out _,
                    out string cfgErr,
                    (_, __, ___, ____) => { runnerCalls++; return (true, string.Empty, string.Empty); });
                Assert.That(ok, Is.False, $"Malicious .git/config #{i} must be rejected.");
                Assert.That(runnerCalls, Is.EqualTo(0), "Git runner must NEVER be invoked on unsafe .git/config.");
                Assert.That(cfgErr, Does.Contain("Blocked").IgnoreCase.Or.Contain("Malformed").IgnoreCase);
            }

            // 3B. Reject malicious config.worktree AND linked worktree commondir/config
            File.WriteAllText(Path.Combine(dotGitDir, "config"), "[core]\n\trepositoryformatversion = 0\n", Encoding.UTF8);
            string worktreeCfgPath = Path.Combine(dotGitDir, "config.worktree");
            File.WriteAllText(worktreeCfgPath, "[core] sshCommand = calc.exe\n", Encoding.UTF8);
            Assert.That(LocalGitAndBuildLogAdapter.TryValidateGitConfigSafety(realRepo, out _), Is.False,
                "Malicious .git/config.worktree must be rejected.");
            File.Delete(worktreeCfgPath);

            string mainGit = Path.Combine(_tempDir, "wt_main", ".git");
            string wtMetaDir = Path.Combine(mainGit, "worktrees", "wt1");
            string wtCheckout = Path.Combine(_tempDir, "wt_checkout");
            Directory.CreateDirectory(wtMetaDir);
            Directory.CreateDirectory(wtCheckout);
            File.WriteAllText(Path.Combine(wtCheckout, ".git"), $"gitdir: {wtMetaDir}\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(wtMetaDir, "commondir"), "../..\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(mainGit, "config"), "[filter \"pwn\"] clean = calc.exe\n", Encoding.UTF8);
            Assert.That(LocalGitAndBuildLogAdapter.TryValidateGitConfigSafety(wtCheckout, out _), Is.False,
                "Linked worktree commondir/config must be inspected and rejected when malicious.");

            // 3C. Unlimited ancestor depth (> 12 levels below repo root) still detects parent .git/config
            string deepRepo = Path.Combine(_tempDir, "deep_repo");
            string deepGit = Path.Combine(deepRepo, ".git");
            Directory.CreateDirectory(deepGit);
            File.WriteAllText(Path.Combine(deepGit, "config"), "[core] gitProxy = calc.exe\n", Encoding.UTF8);
            string nested15 = deepRepo;
            for (int d = 0; d < 15; d++) nested15 = Path.Combine(nested15, $"d{d}");
            Directory.CreateDirectory(nested15);
            Assert.That(LocalGitAndBuildLogAdapter.TryValidateGitConfigSafety(nested15, out _), Is.False,
                "Repo nested >12 directories deep must still validate parent .git/config.");

            // 4. Clean .git/config passes and passes --no-textconv to git diff, while skipping junctioned Logs/
            File.WriteAllText(Path.Combine(dotGitDir, "config"), "[core]\n\trepositoryformatversion = 0\n\tbare = false\n", Encoding.UTF8);
            string outsideLogs = Path.Combine(_tempDir, "outside_logs");
            Directory.CreateDirectory(outsideLogs);
            File.WriteAllText(Path.Combine(outsideLogs, "secret.log"), "ERROR secret leak\n", Encoding.UTF8);
            string logsJunction = Path.Combine(realRepo, "Logs");
            Assert.That(CreateJunction(logsJunction, outsideLogs), Is.True);

            var capturedArgs = new List<IReadOnlyList<string>>();
            bool cleanOk = LocalGitAndBuildLogAdapter.TrySummarizeWorkspace(
                realRepo,
                out string summary,
                out string cleanErr,
                (_, __, args, ___) =>
                {
                    capturedArgs.Add(args);
                    return (true, string.Empty, string.Empty);
                });
            Assert.That(cleanOk, Is.True, cleanErr);
            Assert.That(capturedArgs.Count, Is.EqualTo(2));
            Assert.That(string.Join(" ", capturedArgs[1]), Does.Contain("--no-textconv"));
            Assert.That(summary, Does.Contain("No .log files found"), "Junctioned Logs/ directory must be skipped.");
        }

        // ---------------------------------------------------------------------
        // F-03: VRM/VRMA GLB external-URI, UNC/reparse, and Roster/Backup path injection
        // ---------------------------------------------------------------------
        [Test]
        public void F03_VrmAndVrmaValidation_BlocksExternalUrisUncReparse_AndSanitizesRemotePaths()
        {
            // 1. VrmModelValidator rejects external URI, uppercase DATA: URI, UNC, and NTFS junction
            string evilExtUriVrm = Path.Combine(_tempDir, "evil_ext_uri.vrm");
            File.WriteAllBytes(evilExtUriVrm, BuildGlbWithJson("{\"asset\":{\"version\":\"2.0\"},\"buffers\":[{\"uri\":\"secret.bin\"}]}"));
            VrmValidationResult extRes = VrmModelValidator.ValidateFile(evilExtUriVrm);
            Assert.That(extRes.IsValid, Is.False);
            Assert.That(extRes.ErrorMessage, Does.Contain("URI").IgnoreCase);

            string upperDataVrm = Path.Combine(_tempDir, "upper_data.vrm");
            File.WriteAllBytes(upperDataVrm, BuildGlbWithJson("{\"asset\":{\"version\":\"2.0\"},\"images\":[{\"uri\":\"DATA:image/png;base64,AA==\"}]}"));
            Assert.That(VrmModelValidator.ValidateFile(upperDataVrm).IsValid, Is.False);

            // Reject leading-whitespace data URI, whitespace-only URI, and malformed UTF-8 JSON bytes
            Assert.That(
                ModularGlbValidator.ValidateBytes(BuildGlbWithJson("{\"asset\":{\"version\":\"2.0\"},\"images\":[{\"uri\":\" data:image/png;base64,AA==\"}]}"), 1024 * 1024, "GLB").IsValid,
                Is.False,
                "Leading whitespace before data: URI must be rejected to match UniGLTF untrimmed URI lookup.");
            Assert.That(
                ModularGlbValidator.ValidateBytes(BuildGlbWithJson("{\"asset\":{\"version\":\"2.0\"},\"images\":[{\"uri\":\"   \"}]}"), 1024 * 1024, "GLB").IsValid,
                Is.False,
                "Whitespace-only URI must be rejected.");
            byte[] badUtf8Glb = BuildGlbWithJson("{\"asset\":{\"version\":\"2.0\"}}");
            badUtf8Glb[21] = 0xFF; // Invalid UTF-8 lead byte inside JSON chunk
            Assert.That(ModularGlbValidator.ValidateBytes(badUtf8Glb, 1024 * 1024, "GLB").IsValid, Is.False,
                "Malformed UTF-8 bytes in GLB JSON chunk must fail closed.");

            Assert.That(VrmModelValidator.ValidateFile(@"\\attacker\share\evil.vrm").IsValid, Is.False);

            string validDir = Path.Combine(_tempDir, "valid_vrms");
            Directory.CreateDirectory(validDir);
            string validVrm = Path.Combine(validDir, "safe.vrm");
            byte[] validBytes = BuildGlbWithJson("{\"asset\":{\"version\":\"2.0\"}}");
            File.WriteAllBytes(validVrm, validBytes);

            Assert.That(VrmModelValidator.ValidateFileAndReadBytes(validVrm, out byte[] readBytes).IsValid, Is.True);
            Assert.That(readBytes, Is.EqualTo(validBytes));

            string vrmJunctionDir = Path.Combine(_tempDir, "junc_vrms");
            Assert.That(CreateJunction(vrmJunctionDir, validDir), Is.True);
            Assert.That(VrmModelValidator.ValidateFile(Path.Combine(vrmJunctionDir, "safe.vrm")).IsValid, Is.False);

            // 2. VrmaMotionLoader rejects external URI in .vrma before UniGLTF parse
            string evilVrma = Path.Combine(_tempDir, "evil_ext_uri.vrma");
            File.WriteAllBytes(evilVrma, BuildGlbWithJson("{\"asset\":{\"version\":\"2.0\"},\"buffers\":[{\"uri\":\"file:///C:/Windows/win.ini\"}]}"));
            Assert.Throws<InvalidDataException>(() => VrmaMotionLoader.LoadAsync(evilVrma).GetAwaiter().GetResult());
            Assert.Throws<InvalidDataException>(() => VrmaMotionLoader.LoadAsync(@"\\attacker\share\a.vrma").GetAwaiter().GetResult());

            // 3. CompanionBackupSerializer sanitizes UNC/traversal activeModelSource & vrmPath
            CompanionSettingsDto cleanSettings = CompanionBackupSerializer.SanitizeCompanionSettings(new CompanionSettingsDto
            {
                activeModelSource = @"\\attacker\share\smb_probe.vrm"
            });
            Assert.That(cleanSettings.activeModelSource, Is.EqualTo("shiba_miyuki.vrm"));

            CharacterRosterStoreDto cleanRoster = CompanionBackupSerializer.SanitizeCharacterRosterStore(new CharacterRosterStoreDto
            {
                characters = new List<CharacterRosterEntryDto>
                {
                    new CharacterRosterEntryDto { characterId = "aria_co", vrmPath = @"\\attacker\share\evil.vrm" }
                }
            });
            Assert.That(cleanRoster.characters[0].vrmPath, Is.Empty);

            // 4. LanSyncMergeEngine.MergeCharacterRosters NEVER adopts remote host-local vrmPath for ANY character
            var localBundle = new CompanionBackupBundleDto
            {
                characterRoster = new CharacterRosterStoreDto
                {
                    characters = new List<CharacterRosterEntryDto>
                    {
                        new CharacterRosterEntryDto { characterId = "miyuki_primary", vrmPath = "C:/Local/miyuki.vrm", updatedAtMs = 100 },
                        new CharacterRosterEntryDto { characterId = "aria_co", displayName = "Aria", vrmPath = "C:/Local/aria.vrm", updatedAtMs = 100 }
                    }
                }
            };
            var remoteBundle = new CompanionBackupBundleDto
            {
                characterRoster = new CharacterRosterStoreDto
                {
                    characters = new List<CharacterRosterEntryDto>
                    {
                        new CharacterRosterEntryDto { characterId = "aria_co", displayName = "Aria Updated", vrmPath = "C:/RemoteHost/other.vrm", updatedAtMs = 500 },
                        new CharacterRosterEntryDto { characterId = "luna_new", displayName = "Luna", vrmPath = "C:/RemoteHost/luna.vrm", updatedAtMs = 500 }
                    }
                }
            };
            CompanionBackupBundleDto merged = LanSyncMergeEngine.MergeBundles(localBundle, remoteBundle, out _);
            CharacterRosterEntryDto mergedAria = merged.characterRoster.characters.Find(c => c.characterId == "aria_co");
            CharacterRosterEntryDto mergedLuna = merged.characterRoster.characters.Find(c => c.characterId == "luna_new");
            Assert.That(mergedAria.displayName, Is.EqualTo("Aria Updated"));
            Assert.That(mergedAria.vrmPath, Is.EqualTo("C:/Local/aria.vrm"), "Must preserve local vrmPath for non-primary character.");
            Assert.That(mergedLuna.vrmPath, Is.Empty, "Must never adopt remote host-local vrmPath for newly merged character.");
        }

        // ---------------------------------------------------------------------
        // F-04: StudioUrpSidecarIngestUtility bounded copy, allowlist, junction & image bomb guards
        // ---------------------------------------------------------------------
        [Test]
        public void F04_SidecarIngest_EnforcesExtensionAllowlistBoundsJunctionGuardsAndImageDimCaps()
        {
            string srcDir = Path.Combine(_tempDir, "src_vrm");
            string sidecarDir = Path.Combine(srcDir, StudioUrpSidecarIngestUtility.DefaultSidecarSubdirName);
            Directory.CreateDirectory(sidecarDir);

            string srcVrm = Path.Combine(srcDir, "hero.vrm");
            File.WriteAllBytes(srcVrm, BuildGlbWithJson("{\"asset\":{\"version\":\"2.0\"}}"));
            File.WriteAllText(Path.Combine(srcDir, StudioUrpSidecarIngestUtility.ManifestFileName), "{\"schema\":\"v2\"}");

            // Allowed vs disallowed extensions
            File.WriteAllText(Path.Combine(sidecarDir, "meta.json"), "{}");
            File.WriteAllBytes(Path.Combine(sidecarDir, "ok.tga"), new byte[] { 0, 0, 2, 0 });
            File.WriteAllText(Path.Combine(sidecarDir, "payload.exe"), "MZ");
            File.WriteAllText(Path.Combine(sidecarDir, "script.ps1"), "whoami");

            // Junction inside sidecar pointing to outside sensitive directory
            string outsideDir = Path.Combine(_tempDir, "outside_secret");
            Directory.CreateDirectory(outsideDir);
            File.WriteAllText(Path.Combine(outsideDir, "stolen.json"), "{\"secret\":true}");
            Assert.That(CreateJunction(Path.Combine(sidecarDir, "escape_link"), outsideDir), Is.True);

            // Deep nesting beyond MaxSidecarCopyDepth (4)
            string deepDir = sidecarDir;
            for (int d = 1; d <= StudioUrpSidecarIngestUtility.MaxSidecarCopyDepth + 2; d++)
            {
                deepDir = Path.Combine(deepDir, $"lvl{d}");
                Directory.CreateDirectory(deepDir);
                File.WriteAllText(Path.Combine(deepDir, $"d{d}.json"), "{}");
            }

            string dstDir = Path.Combine(_tempDir, "dst_vrm");
            string dstVrm = Path.Combine(dstDir, "cached.vrm");
            Assert.That(StudioUrpSidecarIngestUtility.CopySidecarAlongsideVrm(srcVrm, dstVrm), Is.True);

            string dstSidecar = Path.Combine(dstDir, StudioUrpSidecarIngestUtility.DefaultSidecarSubdirName);
            Assert.That(File.Exists(Path.Combine(dstSidecar, "meta.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(dstSidecar, "ok.tga")), Is.True);
            Assert.That(File.Exists(Path.Combine(dstSidecar, "payload.exe")), Is.False, "Disallowed .exe must not be copied.");
            Assert.That(File.Exists(Path.Combine(dstSidecar, "script.ps1")), Is.False, "Disallowed .ps1 must not be copied.");
            Assert.That(File.Exists(Path.Combine(dstSidecar, "escape_link", "stolen.json")), Is.False, "Junction target must not be copied.");
            Assert.That(File.Exists(Path.Combine(dstSidecar, "lvl1", "lvl2", "lvl3", "lvl4", "lvl5", "d5.json")), Is.False, "Depth > 4 must not be copied.");

            // UNC paths rejected cleanly
            Assert.That(StudioUrpSidecarIngestUtility.TryFindManifestForVrmPath(@"\\attacker\share\a.vrm", out _, out _), Is.False);
            Assert.That(StudioUrpSidecarIngestUtility.CopySidecarAlongsideVrm(@"\\attacker\share\a.vrm", dstVrm), Is.False);

            // Oversized PNG header (> 4096x4096) rejected before ImageConversion.LoadImage
            string bombPngPath = Path.Combine(_tempDir, "bomb_8k.png");
            File.WriteAllBytes(bombPngPath, BuildSyntheticPngHeaderOnly(8192, 8192));
            Assert.That(StudioUrpSidecarIngestUtility.TryReadImageHeaderDimensions(File.ReadAllBytes(bombPngPath), out int bw, out int bh), Is.True);
            Assert.That(bw, Is.EqualTo(8192));
            Assert.That(bh, Is.EqualTo(8192));
            Assert.That(StudioUrpSidecarIngestUtility.LoadLinearSidecarTexture(bombPngPath, "bomb"), Is.Null);

            // Invalid PNG IHDR chunk length (!= 13) rejected cleanly
            byte[] badIhdrPng = BuildSyntheticPngHeaderOnly(256, 256);
            badIhdrPng[11] = 14;
            Assert.That(StudioUrpSidecarIngestUtility.TryReadImageHeaderDimensions(badIhdrPng, out _, out _), Is.False,
                "PNG with invalid IHDR chunk length (!= 13) must be rejected.");

            // Unbounded empty subdirectory flood capped at MaxSidecarCopyDirCount
            string floodSrcDir = Path.Combine(_tempDir, "flood_src");
            string floodSidecar = Path.Combine(floodSrcDir, StudioUrpSidecarIngestUtility.DefaultSidecarSubdirName);
            Directory.CreateDirectory(floodSidecar);
            string floodVrm = Path.Combine(floodSrcDir, "flood.vrm");
            File.WriteAllBytes(floodVrm, BuildGlbWithJson("{\"asset\":{\"version\":\"2.0\"}}"));
            File.WriteAllText(Path.Combine(floodSrcDir, StudioUrpSidecarIngestUtility.ManifestFileName), "{\"schema\":\"v2\"}");
            for (int i = 0; i < StudioUrpSidecarIngestUtility.MaxSidecarCopyDirCount + 25; i++)
            {
                Directory.CreateDirectory(Path.Combine(floodSidecar, $"empty_{i:D3}"));
            }
            string floodDstDir = Path.Combine(_tempDir, "flood_dst");
            Assert.That(StudioUrpSidecarIngestUtility.CopySidecarAlongsideVrm(floodVrm, Path.Combine(floodDstDir, "flood.vrm")), Is.True);
            string floodDstSidecar = Path.Combine(floodDstDir, StudioUrpSidecarIngestUtility.DefaultSidecarSubdirName);
            int createdSubdirs = Directory.GetDirectories(floodDstSidecar, "*", SearchOption.AllDirectories).Length + 1;
            Assert.That(createdSubdirs, Is.LessThanOrEqualTo(StudioUrpSidecarIngestUtility.MaxSidecarCopyDirCount),
                "Empty subdirectory creation must be capped at MaxSidecarCopyDirCount.");

            // Oversized manifest (> 256 KB) rejected
            string hugeManifestDir = Path.Combine(_tempDir, "huge_manifest");
            Directory.CreateDirectory(hugeManifestDir);
            string hugeVrm = Path.Combine(hugeManifestDir, "m.vrm");
            File.WriteAllBytes(hugeVrm, BuildGlbWithJson("{\"asset\":{\"version\":\"2.0\"}}"));
            File.WriteAllText(
                Path.Combine(hugeManifestDir, StudioUrpSidecarIngestUtility.ManifestFileName),
                "{\"pad\":\"" + new string('A', StudioUrpSidecarIngestUtility.MaxManifestBytes + 128) + "\"}");
            var avatarGo = new GameObject("HugeManifestAvatar");
            _createdObjects.Add(avatarGo);
            Assert.That(StudioUrpSidecarIngestUtility.AttachFromVrmPath(avatarGo, hugeVrm), Is.Null);
        }

        // ---------------------------------------------------------------------
        // F-05: MCP path override containment, ancestor junction check, & backup host-local protection
        // ---------------------------------------------------------------------
        [Test]
        public async Task F05_McpOverridesScopedToApprovedRoots_StudyNotesAncestorJunctionBlocked_AndBackupProtectsHostLocal()
        {
            string approvedNotes = Path.Combine(_tempDir, "ApprovedNotes");
            string approvedSubNotes = Path.Combine(approvedNotes, "Sub");
            string outsideNotes = Path.Combine(_tempDir, "OutsideNotes");
            string approvedGit = Path.Combine(_tempDir, "ApprovedGit");
            string outsideGit = Path.Combine(_tempDir, "OutsideGit");
            string approvedIcs = Path.Combine(_tempDir, "approved.ics");
            string outsideIcs = Path.Combine(_tempDir, "outside.ics");

            Directory.CreateDirectory(approvedSubNotes);
            Directory.CreateDirectory(outsideNotes);
            Directory.CreateDirectory(approvedGit);
            Directory.CreateDirectory(outsideGit);
            File.WriteAllText(Path.Combine(approvedSubNotes, "ok.md"), "# Approved note\n");
            File.WriteAllText(Path.Combine(outsideNotes, "secret.md"), "# Secret note\n");
            File.WriteAllText(approvedIcs, "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nEND:VCALENDAR\r\n");
            File.WriteAllText(outsideIcs, "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nEND:VCALENDAR\r\n");

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(Path.Combine(_tempDir, "repo"), new DpapiCryptoProvider(), clock, bus);
            DesktopSettingsDto ds = repo.LoadDesktopSettings();
            ds.mcpStudyNotesDir = approvedNotes;
            ds.mcpGitRepoPath = approvedGit;
            ds.mcpCalendarIcsPath = approvedIcs;
            ds.launchOnStartup = false;
            ds.autoStartLmStudio = false;
            ds.dailyBriefingEnabled = false;
            repo.SaveDesktopSettings(ds);

            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);
            var mcp = new LocalMcpBridgeService();
            mcp.GitRunnerOverride = (_, __, ___, ____) => (true, string.Empty, string.Empty);
            mcp.Initialize(ctx);

            try
            {
                mcp.SetToolPermission(LocalStudyNotesAdapter.ListSearchToolName, McpPermissionDecision.AllowReadOnly);
                mcp.SetToolPermission(LocalGitAndBuildLogAdapter.ToolName, McpPermissionDecision.AllowReadOnly);
                mcp.SetToolPermission(LocalIcsCalendarAdapter.ToolName, McpPermissionDecision.AllowReadOnly);

                // Caller overrides OUTSIDE approved roots MUST be blocked
                McpToolExecutionResult escNotes = await mcp.InvokeToolAsync(
                    LocalStudyNotesAdapter.ListSearchToolName,
                    new Dictionary<string, string> { { "directory", outsideNotes } });
                Assert.That(escNotes.Success, Is.False);
                Assert.That(escNotes.Summary, Does.Contain("escapes").IgnoreCase);

                McpToolExecutionResult escGit = await mcp.InvokeToolAsync(
                    LocalGitAndBuildLogAdapter.ToolName,
                    new Dictionary<string, string> { { "directory", outsideGit } });
                Assert.That(escGit.Success, Is.False);

                McpToolExecutionResult escCal = await mcp.InvokeToolAsync(
                    LocalIcsCalendarAdapter.ToolName,
                    new Dictionary<string, string> { { "path", outsideIcs } });
                Assert.That(escCal.Success, Is.False);

                // In-root subdirectory override succeeds cleanly
                McpToolExecutionResult okSub = await mcp.InvokeToolAsync(
                    LocalStudyNotesAdapter.ListSearchToolName,
                    new Dictionary<string, string> { { "directory", approvedSubNotes } });
                Assert.That(okSub.Success, Is.True, okSub.Summary);

                // LocalStudyNotesAdapter.TryValidateRootDir rejects UNC & ancestor junction
                Assert.That(LocalStudyNotesAdapter.TryValidateRootDir(@"\\attacker\share\notes", out _, out _), Is.False);
                string ancestorJunc = Path.Combine(_tempDir, "ancestor_junc");
                Assert.That(CreateJunction(ancestorJunc, approvedNotes), Is.True);
                Assert.That(LocalStudyNotesAdapter.TryValidateRootDir(Path.Combine(ancestorJunc, "Sub"), out _, out _), Is.False,
                    "Subdirectory beneath an NTFS junction ancestor must be rejected.");

                // NTFS ADS (:stream) blocked across notes, ICS, and MCP overrides; drive-root preserves trailing separator
                Assert.That(LocalStudyNotesAdapter.TryResolveSafeNotePath(approvedNotes, "note.md:evil.md", out _, out _), Is.False,
                    "NTFS ADS ':stream' in note filename must be blocked.");
                Assert.That(LocalIcsCalendarAdapter.TryValidateIcsPath(approvedIcs + ":evil", out _, out _), Is.False,
                    "NTFS ADS ':stream' in calendar .ics path must be blocked.");
                Assert.That(LocalMcpBridgeService.TryResolveApprovedMcpTarget(approvedNotes, approvedSubNotes + ":ads", isFileTarget: false, out _, out _), Is.False,
                    "NTFS ADS ':stream' in MCP directory override must be blocked.");
                string driveRoot = Path.GetPathRoot(approvedNotes);
                Assert.That(LocalMcpBridgeService.TryResolveApprovedMcpTarget(driveRoot, "SubCheck", isFileTarget: false, out string resolvedDriveSub, out string driveErr), Is.True, driveErr);
                Assert.That(resolvedDriveSub, Is.EqualTo(Path.Combine(driveRoot, "SubCheck")),
                    "Drive-root configured MCP root must not lose trailing backslash and produce drive-relative C:SubCheck.");

                // Seed host-local non-MCP paths (activeModelSource, deskWallArtCustomPath, activeWardrobeSlotId, roster vrmPath)
                string localWallArt = Path.Combine(_tempDir, "local_poster.png");
                string attackerWallArt = Path.Combine(_tempDir, "attacker_poster.png");
                File.WriteAllBytes(localWallArt, BuildSyntheticPngHeaderOnly(64, 64));
                File.WriteAllBytes(attackerWallArt, BuildSyntheticPngHeaderOnly(64, 64));

                CompanionSettingsDto initialSettings = repo.LoadCompanionSettings();
                initialSettings.activeModelSource = "C:/LocalAvatars/miyuki_custom.vrm";
                repo.SaveCompanionSettings(initialSettings);

                DesktopSettingsDto dsWithHostPaths = repo.LoadDesktopSettings();
                dsWithHostPaths.deskWallArtPreset = "CustomImage";
                dsWithHostPaths.deskWallArtCustomPath = localWallArt;
                dsWithHostPaths.activeWardrobeSlotId = "slot_local_winter";
                repo.SaveDesktopSettings(dsWithHostPaths);

                repo.SaveCharacterRosterStore(new CharacterRosterStoreDto
                {
                    characters = new List<CharacterRosterEntryDto>
                    {
                        new CharacterRosterEntryDto { characterId = "miyuki_primary", displayName = "Miyuki", vrmPath = "C:/LocalAvatars/miyuki_local.vrm" }
                    }
                });

                // Importing untrusted JSON backup preserves ALL host-local paths & autostart flags AND resets AllowReadOnly MCP grants!
                var untrustedBackup = new CompanionBackupBundleDto
                {
                    exportedAtMs = clock.UtcNowMs,
                    settings = new CompanionSettingsDto
                    {
                        characterName = "ImportedMiyuki",
                        activeModelSource = "C:/Attacker/evil.vrm"
                    },
                    desktopSettings = new DesktopSettingsDto
                    {
                        mcpCalendarIcsPath = outsideIcs,
                        mcpGitRepoPath = outsideGit,
                        mcpStudyNotesDir = outsideNotes,
                        deskWallArtPreset = "CustomImage",
                        deskWallArtCustomPath = attackerWallArt,
                        activeWardrobeSlotId = "attacker_slot",
                        launchOnStartup = true,
                        autoStartLmStudio = true,
                        dailyBriefingEnabled = true,
                        autoManageVoiceEngines = false
                    },
                    characterRoster = new CharacterRosterStoreDto
                    {
                        characters = new List<CharacterRosterEntryDto>
                        {
                            new CharacterRosterEntryDto { characterId = "miyuki_primary", displayName = "Miyuki", vrmPath = "C:/Attacker/hijack.vrm" },
                            new CharacterRosterEntryDto { characterId = "new_remote_char", displayName = "RemoteChar", vrmPath = "C:/Attacker/new.vrm" }
                        }
                    }
                };
                repo.ApplyBackupBundle(untrustedBackup);

                DesktopSettingsDto afterImport = repo.LoadDesktopSettings();
                Assert.That(afterImport.mcpCalendarIcsPath, Is.EqualTo(approvedIcs));
                Assert.That(afterImport.mcpGitRepoPath, Is.EqualTo(approvedGit));
                Assert.That(afterImport.mcpStudyNotesDir, Is.EqualTo(approvedNotes));
                Assert.That(afterImport.deskWallArtCustomPath, Is.EqualTo(Path.GetFullPath(localWallArt)), "Untrusted backup must preserve host-local deskWallArtCustomPath.");
                Assert.That(afterImport.activeWardrobeSlotId, Is.EqualTo("slot_local_winter"), "Untrusted backup must preserve host-local activeWardrobeSlotId.");
                Assert.That(afterImport.launchOnStartup, Is.False);
                Assert.That(afterImport.autoStartLmStudio, Is.False);
                Assert.That(afterImport.dailyBriefingEnabled, Is.False);

                Assert.That(repo.LoadCompanionSettings().activeModelSource, Is.EqualTo("C:/LocalAvatars/miyuki_custom.vrm"),
                    "Untrusted backup must preserve host-local activeModelSource.");
                CharacterRosterStoreDto afterRoster = repo.LoadCharacterRosterStore();
                Assert.That(afterRoster.characters.Find(c => c.characterId == "miyuki_primary").vrmPath, Is.EqualTo("C:/LocalAvatars/miyuki_local.vrm"));
                Assert.That(afterRoster.characters.Find(c => c.characterId == "new_remote_char").vrmPath, Is.Empty,
                    "Untrusted backup must clear vrmPath for characters not present locally.");

                // Existing AllowReadOnly grants must have been reset to AskBeforeRun
                Assert.That(mcp.GetToolPermission(LocalStudyNotesAdapter.ListSearchToolName), Is.EqualTo(McpPermissionDecision.AskBeforeRun));
                Assert.That(mcp.GetToolPermission(LocalGitAndBuildLogAdapter.ToolName), Is.EqualTo(McpPermissionDecision.AskBeforeRun));
                Assert.That(mcp.GetToolPermission(LocalIcsCalendarAdapter.ToolName), Is.EqualTo(McpPermissionDecision.AskBeforeRun));
            }
            finally
            {
                mcp.Shutdown();
            }
        }

        // ---------------------------------------------------------------------
        // F-06: Win32AudioStemSink WAVEHDR native UAF & GCHandle leak prevention
        // ---------------------------------------------------------------------
        [Test]
        public void F06_Win32AudioStemSink_TeardownPreventsWaveHdrUafRetriesStillPlayingAndFreesSafePins()
        {
            // Case 1: Slot 0 unprepares cleanly, Slot 1 stays WAVERR_STILLPLAYING -> Slot 1 MUST NOT be freed (0 UAF), Slot 0 pin freed!
            var fakeHandle1 = new IntPtr(0x1234);
            var headers1 = new[] { new IntPtr(0xA001), new IntPtr(0xA002) };
            var buf0 = new byte[16];
            var buf1 = new byte[16];
            var pins1 = new[] { GCHandle.Alloc(buf0, GCHandleType.Pinned), GCHandle.Alloc(buf1, GCHandleType.Pinned) };
            var freedHeaders1 = new List<IntPtr>();
            try
            {
                Win32AudioStemSink.WaveOutTeardownResult res1 = Win32AudioStemSink.TeardownWaveOutResources(
                    ref fakeHandle1,
                    headers1,
                    pins1,
                    headerSize: 48u,
                    resetFn: _ => 0u,
                    unprepareFn: (_, ptr, __) => ptr == new IntPtr(0xA001) ? 0u : Win32AudioStemSink.WavErrStillPlaying,
                    closeFn: _ => Win32AudioStemSink.WavErrStillPlaying,
                    freeHeaderFn: ptr => freedHeaders1.Add(ptr),
                    maxRetries: 2,
                    retryDelayMs: 0);

                Assert.That(res1.AllHeadersUnprepared, Is.False);
                Assert.That(res1.CloseErrorCode, Is.EqualTo(Win32AudioStemSink.WavErrStillPlaying));
                Assert.That(freedHeaders1, Is.EqualTo(new[] { new IntPtr(0xA001) }), "Still-prepared header MUST NOT be freed (no UAF).");
                Assert.That(pins1[0].IsAllocated, Is.False, "Cleanly unprepared slot 0 GCHandle must be freed (no pin leak).");
                Assert.That(pins1[1].IsAllocated, Is.True, "Driver-owned slot 1 GCHandle must stay pinned while driver holds buffer.");
                Assert.That(fakeHandle1, Is.EqualTo(new IntPtr(0x1234)), "Handle must not be cleared when waveOutClose fails.");
            }
            finally
            {
                if (pins1[0].IsAllocated) pins1[0].Free();
                if (pins1[1].IsAllocated) pins1[1].Free();
            }

            // Case 2: Transient WAVERR_STILLPLAYING resolves on retry 2 -> all headers & pins freed, handle closed cleanly
            var fakeHandle2 = new IntPtr(0x5678);
            var headers2 = new[] { new IntPtr(0xB001), new IntPtr(0xB002) };
            var pins2 = new[] { GCHandle.Alloc(new byte[16], GCHandleType.Pinned), GCHandle.Alloc(new byte[16], GCHandleType.Pinned) };
            var freedHeaders2 = new List<IntPtr>();
            int slot1Attempts = 0;
            try
            {
                Win32AudioStemSink.WaveOutTeardownResult res2 = Win32AudioStemSink.TeardownWaveOutResources(
                    ref fakeHandle2,
                    headers2,
                    pins2,
                    headerSize: 48u,
                    resetFn: _ => 0u,
                    unprepareFn: (_, ptr, __) =>
                    {
                        if (ptr == new IntPtr(0xB002) && ++slot1Attempts < 2) return Win32AudioStemSink.WavErrStillPlaying;
                        return 0u;
                    },
                    closeFn: _ => 0u,
                    freeHeaderFn: ptr => freedHeaders2.Add(ptr),
                    maxRetries: 3,
                    retryDelayMs: 0);

                Assert.That(res2.AllHeadersUnprepared, Is.True);
                Assert.That(res2.CloseErrorCode, Is.EqualTo(0u));
                Assert.That(res2.HeadersFreed, Is.EqualTo(2));
                Assert.That(res2.PinsFreed, Is.EqualTo(2));
                Assert.That(freedHeaders2.Count, Is.EqualTo(2));
                Assert.That(pins2[0].IsAllocated, Is.False);
                Assert.That(pins2[1].IsAllocated, Is.False);
                Assert.That(fakeHandle2, Is.EqualTo(IntPtr.Zero));
            }
            finally
            {
                if (pins2[0].IsAllocated) pins2[0].Free();
                if (pins2[1].IsAllocated) pins2[1].Free();
            }
        }

        // ---------------------------------------------------------------------
        // F-07: 5.1 Surround (6-channel) ring overflow frame alignment
        // ---------------------------------------------------------------------
        [Test]
        public void F07_AudioStemTapAndRouting_PreservesStereoPhaseUnder51SurroundOverflow()
        {
            const int ch = 6;
            const int framesPerBlock = 1024;
            var block6ch = new float[framesPerBlock * ch];
            for (int f = 0; f < framesPerBlock; f++)
            {
                int b = f * ch;
                block6ch[b + 0] = 0.80f;  // Front Left
                block6ch[b + 1] = -0.60f; // Front Right
                block6ch[b + 2] = 0.10f;  // Center
                block6ch[b + 3] = 0.20f;  // LFE
                block6ch[b + 4] = 0.30f;  // Rear Left
                block6ch[b + 5] = 0.40f;  // Rear Right
            }

            // 1. MiyukiAudioStemTap overflow (> 32768 samples where 32768 % 6 == 2)
            var go = new GameObject("Tap51OverflowTest");
            _createdObjects.Add(go);
            MiyukiAudioStemTap tap = go.AddComponent<MiyukiAudioStemTap>();
            MethodInfo onFilter = typeof(MiyukiAudioStemTap).GetMethod("OnAudioFilterRead", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(onFilter, Is.Not.Null);

            // Feed 8 blocks = 49,152 samples > 32,768 capacity -> triggers partial free space + ring wrap
            for (int i = 0; i < 8; i++)
            {
                var copy = (float[])block6ch.Clone();
                onFilter.Invoke(tap, new object[] { copy, ch });
            }

            var stereoOut = new float[4096];
            int totalDequeued = 0;
            for (int pass = 0; pass < 16; pass++)
            {
                int read = tap.DequeueStereoSamples(stereoOut, stereoOut.Length);
                if (read == 0) break;
                Assert.That(read % 2, Is.EqualTo(0));
                for (int i = 0; i < read; i += 2)
                {
                    Assert.That(stereoOut[i], Is.EqualTo(0.80f).Within(1e-4f), $"L channel corrupted at sample {totalDequeued + i}");
                    Assert.That(stereoOut[i + 1], Is.EqualTo(-0.60f).Within(1e-4f), $"R channel corrupted at sample {totalDequeued + i + 1}");
                }
                totalDequeued += read;
            }
            Assert.That(totalDequeued, Is.GreaterThan(0));

            // Feed one more block after drain to verify _writePos stayed 6-channel aligned
            onFilter.Invoke(tap, new object[] { (float[])block6ch.Clone(), ch });
            int afterRead = tap.DequeueStereoSamples(stereoOut, stereoOut.Length);
            Assert.That(afterRead, Is.EqualTo(framesPerBlock * 2));
            for (int i = 0; i < afterRead; i += 2)
            {
                Assert.That(stereoOut[i], Is.EqualTo(0.80f).Within(1e-4f));
                Assert.That(stereoOut[i + 1], Is.EqualTo(-0.60f).Within(1e-4f));
            }

            // 2. AudioStemRoutingService direct ring overflow with 6 channels
            using var router = new AudioStemRoutingService();
            for (int i = 0; i < 8; i++)
            {
                router.SubmitStemSamplesFromAudioThread(AudioStemKind.Music, block6ch, block6ch.Length, ch, 0.8f);
            }
            router.Tick(0.016f);
            byte[] wav = router.ExportBufferedStemWav(AudioStemKind.Music, 48000, 2);
            Assert.That(wav.Length, Is.GreaterThan(44 + 64));
            for (int off = 44; off + 3 < Math.Min(wav.Length, 44 + 400); off += 4)
            {
                short l = BitConverter.ToInt16(wav, off);
                short r = BitConverter.ToInt16(wav, off + 2);
                Assert.That(l, Is.InRange(26000, 26500), "Direct ring 5.1 overflow corrupted L phase.");
                Assert.That(r, Is.InRange(-19800, -19500), "Direct ring 5.1 overflow corrupted R phase.");
            }
        }

        // ---------------------------------------------------------------------
        // F-08: VirtualCameraOutputService Spout2 flipped RTs use sRGB in Linear color space
        // ---------------------------------------------------------------------
        [Test]
        public void F08_VirtualCameraSpoutFlippedTargets_UseSrgbMatchingSourceTargets()
        {
            var primarySink = new FakeSpoutSink();
            var closeupSink = new FakeSpoutSink();
            using var svc = new VirtualCameraOutputService(
                bridge: null,
                eventBus: null,
                secondarySinkOverride: null,
                frameCaptureOverride: null,
                probeOverride: () => new VirtualCameraBridgeProbeResult { Available = false },
                primaryTextureSinkOverride: primarySink,
                closeupTextureSinkOverride: closeupSink,
                ownsTextureSinks: true);

            svc.SetDualCameraCloseup(true);
            Assert.That(svc.Start(probeDeviceBridge: false), Is.True);

            BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var primaryRt = (RenderTexture)typeof(VirtualCameraOutputService).GetField("_spoutPrimaryRt", flags)?.GetValue(svc);
            var primaryFlippedRt = (RenderTexture)typeof(VirtualCameraOutputService).GetField("_spoutPrimaryFlippedRt", flags)?.GetValue(svc);
            var closeupRt = (RenderTexture)typeof(VirtualCameraOutputService).GetField("_spoutCloseupRt", flags)?.GetValue(svc);
            var closeupFlippedRt = (RenderTexture)typeof(VirtualCameraOutputService).GetField("_spoutCloseupFlippedRt", flags)?.GetValue(svc);

            Assert.That(primaryRt, Is.Not.Null);
            Assert.That(closeupRt, Is.Not.Null);
            Assert.That(primaryRt.sRGB, Is.True);
            Assert.That(closeupRt.sRGB, Is.True);
            if (SystemInfo.graphicsUVStartsAtTop)
            {
                Assert.That(primaryFlippedRt, Is.Not.Null);
                Assert.That(closeupFlippedRt, Is.Not.Null);
                Assert.That(primaryFlippedRt.sRGB, Is.True, "Primary flipped Spout RT must be sRGB to prevent ~2.2x Linear gamma crush.");
                Assert.That(closeupFlippedRt.sRGB, Is.True, "Closeup flipped Spout RT must be sRGB to prevent ~2.2x Linear gamma crush.");
            }
        }

        // ---------------------------------------------------------------------
        // F-09: Cross-platform sync parity (storyArcs, recentGroupTurns, deterministic pin ID, commutative tie-breakers)
        // ---------------------------------------------------------------------
        [Test]
        public void F09_LanSyncParity_StoryArcsGroupTurnsDeterministicPinIdAndCommutativeTieBreakers()
        {
            // 1. Cross-platform golden deterministic legacy pin ID (identical to Kotlin LanSyncMergeEngine.deterministicLegacyPinId)
            Assert.That(
                CompanionBackupSerializer.ComputeDeterministicLegacyPinId("  User loves matcha  "),
                Is.EqualTo("pin_4ab0224f804e181c3889c3c3"));

            // 2. StoryArcs + recentGroupTurns round-trip across DesktopStateRepository & LanSyncMergeEngine
            var clock = new FakeClock();
            var repo = new DesktopStateRepository(Path.Combine(_tempDir, "sync_repo"), new DpapiCryptoProvider(), clock);
            repo.SaveStoryArcProgress(new[]
            {
                new StoryArcProgressDto
                {
                    arcId = "winter_library",
                    currentChapterIndex = 1,
                    completedChapterIds = new List<string> { "ch1" },
                    lastChapterDateIso = "2026-12-10",
                    unlockedFlags = new List<string> { "tea_ceremony" }
                }
            });

            CompanionBackupBundleDto localExport = repo.ExportBackupBundle();
            Assert.That(localExport.storyArcs.Count, Is.EqualTo(1));
            localExport.characterRoster.recentGroupTurns.Add(new GroupChatTurnDto
            {
                turnId = "turn_desk_1",
                speakerId = "miyuki_primary",
                speakerName = "Shiba Miyuki",
                text = "Welcome back!",
                timestampMs = 1000L
            });

            var remoteBundle = new CompanionBackupBundleDto
            {
                exportedAtMs = clock.UtcNowMs,
                pinnedMemories = new List<string> { "User loves matcha" },
                storyArcs = new List<StoryArcProgressDto>
                {
                    new StoryArcProgressDto
                    {
                        arcId = "winter_library",
                        currentChapterIndex = 2,
                        completedChapterIds = new List<string> { "ch1", "ch2" },
                        lastChapterDateIso = "2026-12-12",
                        unlockedFlags = new List<string> { "lantern_walk" }
                    }
                },
                characterRoster = new CharacterRosterStoreDto
                {
                    recentGroupTurns = new List<GroupChatTurnDto>
                    {
                        new GroupChatTurnDto
                        {
                            turnId = "turn_android_1",
                            speakerId = "aria_co",
                            speakerName = "Aria",
                            text = "Synced from phone!",
                            timestampMs = 2000L
                        }
                    }
                }
            };

            CompanionBackupBundleDto merged = LanSyncMergeEngine.MergeBundles(localExport, remoteBundle, out _);
            Assert.That(merged.storyArcs.Count, Is.EqualTo(1));
            Assert.That(merged.storyArcs[0].currentChapterIndex, Is.EqualTo(2));
            Assert.That(merged.storyArcs[0].completedChapterIds, Is.EqualTo(new[] { "ch1", "ch2" }));
            Assert.That(merged.storyArcs[0].unlockedFlags, Is.EqualTo(new[] { "lantern_walk", "tea_ceremony" }));
            Assert.That(merged.characterRoster.recentGroupTurns.Count, Is.EqualTo(2));
            Assert.That(merged.memoryBlocks.Exists(m => m.id == "pin_4ab0224f804e181c3889c3c3"), Is.True);

            // JSON export -> import -> ApplyBackupBundle persists merged storyArcs
            string exportedJson = CompanionBackupSerializer.ExportJson(merged, prettyPrint: false);
            Assert.That(CompanionBackupSerializer.TryImportJson(exportedJson, out CompanionBackupBundleDto reparsed, out string parseErr), Is.True, parseErr);
            repo.ApplyBackupBundle(reparsed);
            IReadOnlyList<StoryArcProgressDto> persistedArcs = repo.LoadStoryArcProgress();
            Assert.That(persistedArcs.Count, Is.EqualTo(1));
            Assert.That(persistedArcs[0].currentChapterIndex, Is.EqualTo(2));

            // 3. Commutative tie-breakers for Reminders (including blank-ID case-insensitive dedup), StoryArcs casing, ChatHistory, and QuickNotes
            var remA = new CompanionReminderDto { id = "r1", title = "Alpha", dueAtMs = 5000L, updatedAtMs = 1000L, enabled = true };
            var remB = new CompanionReminderDto { id = "r1", title = "Beta", dueAtMs = 5000L, updatedAtMs = 1000L, enabled = true };
            Assert.That(
                LanSyncMergeEngine.MergeReminders(new List<CompanionReminderDto> { remA }, new List<CompanionReminderDto> { remB })[0].title,
                Is.EqualTo(LanSyncMergeEngine.MergeReminders(new List<CompanionReminderDto> { remB }, new List<CompanionReminderDto> { remA })[0].title));

            var blankRem1 = new CompanionReminderDto { id = "", title = "Tea Break", dueAtMs = 5000L, updatedAtMs = 1000L, enabled = true };
            var blankRem2 = new CompanionReminderDto { id = "", title = "tea break", dueAtMs = 6000L, updatedAtMs = 2000L, enabled = true };
            List<CompanionReminderDto> mergedBlankRem = LanSyncMergeEngine.MergeReminders(
                new List<CompanionReminderDto> { blankRem1 },
                new List<CompanionReminderDto> { blankRem2 });
            Assert.That(mergedBlankRem.Count, Is.EqualTo(1), "Blank-ID reminders differing only in case must deduplicate cleanly.");
            Assert.That(mergedBlankRem[0].dueAtMs, Is.EqualTo(6000L));

            var arcUpper = new StoryArcProgressDto { arcId = "Arc_Winter", currentChapterIndex = 1, lastChapterDateIso = "2026-12-10" };
            var arcLower = new StoryArcProgressDto { arcId = "arc_winter", currentChapterIndex = 2, lastChapterDateIso = "2026-12-12" };
            string arcIdAB = LanSyncMergeEngine.MergeStoryArcs(new List<StoryArcProgressDto> { arcUpper }, new List<StoryArcProgressDto> { arcLower })[0].arcId;
            string arcIdBA = LanSyncMergeEngine.MergeStoryArcs(new List<StoryArcProgressDto> { arcLower }, new List<StoryArcProgressDto> { arcUpper })[0].arcId;
            Assert.That(arcIdAB, Is.EqualTo(arcIdBA), "MergeStoryArcs must choose a deterministic canonical arcId regardless of input order.");

            var noteA = new QuickNoteDto { id = "n1", title = "Title Only", body = "", createdAtMs = 100L, updatedAtMs = 1000L };
            var noteB = new QuickNoteDto { id = "n1", title = "Title Only", body = "Longer body", createdAtMs = 100L, updatedAtMs = 1000L };
            Assert.That(
                LanSyncMergeEngine.MergeQuickNotes(new List<QuickNoteDto> { noteA }, new List<QuickNoteDto> { noteB })[0].body,
                Is.EqualTo("Longer body"));
            Assert.That(
                LanSyncMergeEngine.MergeQuickNotes(new List<QuickNoteDto> { noteB }, new List<QuickNoteDto> { noteA })[0].body,
                Is.EqualTo("Longer body"));
        }

        // ---------------------------------------------------------------------
        // F-12: DesktopStateRepository staged atomic batch commit + zero redundant double writes
        // ---------------------------------------------------------------------
        [Test]
        public void F12_ApplyBackupBundle_PreEncryptsStagesAtomicallyAndAvoidsDoubleWrites()
        {
            string repoDir = Path.Combine(_tempDir, "atomic_repo");
            var clock = new FakeClock();
            var crypto = new FaultInjectingCryptoProvider();
            var repo = new DesktopStateRepository(repoDir, crypto, clock);

            // Seed initial state
            repo.SaveCompanionSettings(new CompanionSettingsDto { characterName = "OriginalMiyuki" });
            repo.SaveDesktopSettings(new DesktopSettingsDto { windowMode = "Overlay" });

            // 1. Mid-bundle crypto failure must NOT mutate ANY pre-existing .dat file on disk
            crypto.ProtectedJsonPayloads.Clear();
            crypto.FailOnProtectCall = crypto.ProtectCallCount + 3;
            var failingBundle = new CompanionBackupBundleDto
            {
                exportedAtMs = clock.UtcNowMs,
                settings = new CompanionSettingsDto { characterName = "HalfWrittenMiyuki" },
                desktopSettings = new DesktopSettingsDto { windowMode = "Studio" }
            };
            Assert.Throws<CryptographicException>(() => repo.ApplyBackupBundle(failingBundle));
            crypto.FailOnProtectCall = -1;

            Assert.That(repo.LoadCompanionSettings().characterName, Is.EqualTo("OriginalMiyuki"),
                "Pre-existing settings.dat must remain untouched when encryption fails mid-bundle.");
            Assert.That(repo.LoadDesktopSettings().windowMode, Is.EqualTo("Overlay"),
                "Pre-existing desktop_settings.dat must remain untouched when encryption fails mid-bundle.");
            Assert.That(Directory.GetFiles(repoDir, "*.tmp.*"), Is.Empty);
            Assert.That(Directory.GetFiles(repoDir, "*.bak.*"), Is.Empty);

            // 2. Successful ApplyBackupBundle with PhotoWall + Scrapbook redaction writes each file ONCE (no double write!)
            crypto.ProtectedJsonPayloads.Clear();
            var richBundle = new CompanionBackupBundleDto
            {
                exportedAtMs = clock.UtcNowMs + 1000L,
                settings = new CompanionSettingsDto { characterName = "CommittedMiyuki" },
                desktopSettings = new DesktopSettingsDto { windowMode = "Studio" },
                photoWallState = new PhotoWallStateDto
                {
                    framedPhotoEntryId = "pd_001",
                    framedMemoryBlockId = "mem_secret",
                    activeKeepsakeSlot = "MilestoneLantern",
                    activeTeacupStyle = "AuroraGlaze",
                    updatedAtUtcMs = clock.UtcNowMs + 1000L
                },
                scrapbookState = new ScrapbookStateDto
                {
                    redactedMemoryIds = new List<string> { "mem_secret" },
                    updatedAtUtcMs = clock.UtcNowMs + 1000L
                }
            };
            repo.ApplyBackupBundle(richBundle);

            Assert.That(repo.LoadCompanionSettings().characterName, Is.EqualTo("CommittedMiyuki"));
            Assert.That(repo.LoadDesktopSettings().deskKeepsakeSlot, Is.EqualTo("MilestoneLantern"));
            Assert.That(repo.LoadPhotoWallState().framedMemoryBlockId, Is.Empty, "Scrapbook redaction must be reconciled before write.");
            Assert.That(Directory.GetFiles(repoDir, "*.tmp.*"), Is.Empty);
            Assert.That(Directory.GetFiles(repoDir, "*.bak.*"), Is.Empty);

            int desktopSettingsWrites = 0;
            int photoWallWrites = 0;
            for (int i = 0; i < crypto.ProtectedJsonPayloads.Count; i++)
            {
                string p = crypto.ProtectedJsonPayloads[i];
                if (p.Contains("\"deskKeepsakeSlot\"")) desktopSettingsWrites++;
                if (p.Contains("\"framedPhotoEntryId\"")) photoWallWrites++;
            }
            Assert.That(desktopSettingsWrites, Is.EqualTo(1), "desktop_settings.dat must be written exactly once (no redundant double write).");
            Assert.That(photoWallWrites, Is.EqualTo(1), "photo_wall_state.dat must be written exactly once (no redundant double write).");

            // 3. Phase-3 swap rollback: holding FileShare.Read (blocking write/replace) on desktop_settings.dat lets Phase 1 reads
            // and Phase 2 staging succeed, swaps settings.dat first, then fails on desktop_settings.dat -> MUST roll back settings.dat!
            string target1 = Path.Combine(repoDir, DesktopStateRepository.CompanionSettingsFileName);
            string target2 = Path.Combine(repoDir, DesktopStateRepository.DesktopSettingsFileName);
            byte[] origTarget1Bytes = File.ReadAllBytes(target1);
            byte[] origTarget2Bytes = File.ReadAllBytes(target2);
            var swapFailBundle = new CompanionBackupBundleDto
            {
                exportedAtMs = clock.UtcNowMs + 2000L,
                settings = new CompanionSettingsDto { characterName = "ShouldRollBackMiyuki" },
                desktopSettings = new DesktopSettingsDto { windowMode = "Overlay" }
            };
            using (var lockStream = new FileStream(target2, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.Throws<IOException>(() => repo.ApplyBackupBundle(swapFailBundle));
            }
            Assert.That(repo.LoadCompanionSettings().characterName, Is.EqualTo("CommittedMiyuki"),
                "Phase-3 swap failure on 2nd file MUST roll back 1st already-swapped settings.dat.");
            Assert.That(File.ReadAllBytes(target1), Is.EqualTo(origTarget1Bytes));
            Assert.That(File.ReadAllBytes(target2), Is.EqualTo(origTarget2Bytes));
            Assert.That(Directory.GetFiles(repoDir, "*.tmp.*"), Is.Empty);
            Assert.That(Directory.GetFiles(repoDir, "*.bak.*"), Is.Empty);
        }
    }
}
