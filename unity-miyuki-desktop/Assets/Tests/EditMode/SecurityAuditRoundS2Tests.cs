using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class SecurityAuditRoundS2Tests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1765700000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 17, 10, 0, 0);
            public float RealtimeSinceStartup { get; set; } = 10f;
        }

        private sealed class LoopbackOnlyWebcamAdapter : IWebcamPoseProvider
        {
            public readonly UdpWebcamPoseProvider Inner = new UdpWebcamPoseProvider();
            public bool IsRunning => Inner.IsRunning;
            public bool MirrorFlip { get => Inner.MirrorFlip; set => Inner.MirrorFlip = value; }
            public string LastError => Inner.LastError;
            public event Action<LivePoseFrame> OnPoseFrameReceived
            {
                add => Inner.OnPoseFrameReceived += value;
                remove => Inner.OnPoseFrameReceived -= value;
            }
            public bool Start(string source = "0", int fps = 30, string recordNpzPath = null) =>
                Inner.StartLoopbackListenerOnly();
            public void Stop() => Inner.Stop();
            public bool TryDequeueLatestFrame(out LivePoseFrame frame) => Inner.TryDequeueLatestFrame(out frame);
            public void Dispose() => Inner.Dispose();
        }

        private static bool TryCreateDirectoryJunction(string junctionPath, string targetPath)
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
            return proc.ExitCode == 0 && Directory.Exists(junctionPath);
        }

        private static void CleanupTempDirWithJunction(string tempRoot, string junctionPath)
        {
            if (!string.IsNullOrEmpty(junctionPath) && Directory.Exists(junctionPath))
            {
                try { Directory.Delete(junctionPath, recursive: false); }
                catch (Exception) { /* Best-effort junction unlink */ }
            }
            if (!string.IsNullOrEmpty(tempRoot) && Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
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

        [Test]
        public void VirtualCameraServer_RejectsDisallowedHostHeaderAndSetsSecurityHeaders()
        {
            using var sink = new LoopbackMjpegVirtualCameraSink();
            Assert.That(sink.Start(new VirtualCameraConfig
            {
                Port = 0,
                BackgroundMode = CleanCaptureBackgroundMode.TransparentAlpha,
                TargetFps = 15
            }), Is.True);

            int port = sink.BoundPort;
            Assert.That(port, Is.GreaterThan(0));

            // 1. DNS rebinding / foreign Host header must receive 403 Forbidden
            string evilResp = SendRawHttp(port,
                "GET /health HTTP/1.1\r\nHost: attacker.com\r\nConnection: close\r\n\r\n");
            Assert.That(evilResp, Does.StartWith("HTTP/1.1 403 Forbidden"));

            // 2. Missing Host header must also receive 403 Forbidden
            string missingHostResp = SendRawHttp(port,
                "GET /health HTTP/1.1\r\nConnection: close\r\n\r\n");
            Assert.That(missingHostResp, Does.StartWith("HTTP/1.1 403 Forbidden"));

            // 3. Valid 127.0.0.1:<port> Host header returns 200 OK with required security headers
            string okHealth = SendRawHttp(port,
                $"GET /health HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nConnection: close\r\n\r\n");
            Assert.That(okHealth, Does.StartWith("HTTP/1.1 200 OK"));
            Assert.That(okHealth, Does.Contain("Cache-Control: no-store"));
            Assert.That(okHealth, Does.Contain("X-Content-Type-Options: nosniff"));
            Assert.That(okHealth, Does.Contain("Referrer-Policy: no-referrer"));

            // 4. Authenticated /obs.html with localhost:<port> sets strict nonce CSP
            string okObs = SendRawHttp(port,
                $"GET /obs.html?token={sink.AuthToken} HTTP/1.1\r\nHost: localhost:{port}\r\nConnection: close\r\n\r\n");
            Assert.That(okObs, Does.StartWith("HTTP/1.1 200 OK"));
            Assert.That(okObs, Does.Contain("Content-Security-Policy: default-src 'none'"));
            Assert.That(okObs, Does.Contain("script-src 'nonce-"));
        }

        [Test]
        public void UdpWebcamPoseProvider_DropsUntrustedTokenAndOversizedPackets_ThreadSafely()
        {
            using var adapter = new LoopbackOnlyWebcamAdapter();
            var bus = new CompanionEventBus();
            var clock = new FakeClock();
            using var service = new WebcamPoseMirrorService(bridge: null, poseProvider: adapter, eventBus: bus, clock: clock);

            Assert.That(service.StartMirror("synthetic", 30), Is.True);
            service.MirrorFlip = false;
            int port = adapter.Inner.BoundPort;
            string token = adapter.Inner.SessionToken;
            Assert.That(port, Is.GreaterThan(0));
            Assert.That(token.Length, Is.EqualTo(32));

            using var sender = new UdpClient();
            var endpoint = new IPEndPoint(IPAddress.Loopback, port);

            // 1. Packet missing sessionToken -> dropped
            byte[] noToken = Encoding.UTF8.GetBytes(
                "{\"type\":\"live_pose\",\"timestampMs\":1001,\"hipsOffset\":[0.1,0,0],\"bones\":{\"Hips\":[0,0,0,1]}}");
            sender.Send(noToken, noToken.Length, endpoint);

            // 2. Packet with wrong sessionToken -> dropped
            byte[] wrongToken = Encoding.UTF8.GetBytes(
                "{\"type\":\"live_pose\",\"sessionToken\":\"deadbeef\",\"timestampMs\":1002,\"hipsOffset\":[0.2,0,0],\"bones\":{\"Hips\":[0,0,0,1]}}");
            sender.Send(wrongToken, wrongToken.Length, endpoint);

            // 3. Oversized packet (> 16 KB) even with valid token -> dropped
            string bigPad = new string('x', UdpWebcamPoseProvider.MaxUdpPacketBytes + 256);
            byte[] oversized = Encoding.UTF8.GetBytes(
                $"{{\"type\":\"live_pose\",\"sessionToken\":\"{token}\",\"pad\":\"{bigPad}\",\"hipsOffset\":[0.3,0,0]}}");
            sender.Send(oversized, oversized.Length, endpoint);

            Thread.Sleep(120);
            Assert.That(service.MirrorState.FramesReceived, Is.EqualTo(0));
            Assert.That(service.TrySampleLivePose(out _), Is.False);

            // 4. Valid-token packets sent concurrently while main thread polls TrySampleLivePose & Tick
            Exception workerEx = null;
            Task sendTask = Task.Run(() =>
            {
                try
                {
                    for (int i = 0; i < 40; i++)
                    {
                        string validJson =
                            $"{{\"type\":\"live_pose\",\"sessionToken\":\"{token}\",\"timestampMs\":{2000 + i}," +
                            "\"hipsOffset\":[0.15,-0.02,0.01],\"bones\":{\"Hips\":[0,0,0,1],\"RightUpperArm\":[0.1,0.2,0.3,0.9]}," +
                            "\"expressions\":{\"blinkLeft\":0.2,\"blinkRight\":0.3,\"aa\":0.4,\"oh\":0.1}}";
                        byte[] bytes = Encoding.UTF8.GetBytes(validJson);
                        sender.Send(bytes, bytes.Length, endpoint);
                        Thread.Sleep(2);
                    }
                }
                catch (Exception ex)
                {
                    workerEx = ex;
                }
            });

            bool sampledValid = false;
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 2500 && (!sendTask.IsCompleted || !sampledValid))
            {
                service.Tick(0.016f);
                if (service.TrySampleLivePose(out LivePoseFrame sampled) && sampled != null)
                {
                    Assert.That(sampled.HipsOffset.x, Is.EqualTo(0.15f).Within(1e-4f));
                    sampledValid = true;
                }
                Thread.Sleep(2);
            }

            sendTask.Wait(2000);
            Assert.That(workerEx, Is.Null);
            Assert.That(sampledValid, Is.True, "Expected valid-token UDP packet to be received and sampled");
            Assert.That(service.MirrorState.FramesReceived, Is.GreaterThan(0));
        }

        [Test]
        public void LocalMcpAdapters_RejectsSymlinkIcsAndOversizedNoteAppend()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "miyuki_s2_mcp_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            string junctionDir = Path.Combine(tempRoot, "junction_cal");
            try
            {
                string realDir = Path.Combine(tempRoot, "real_cal");
                Directory.CreateDirectory(realDir);
                string realIcs = Path.Combine(realDir, "schedule.ics");
                File.WriteAllText(realIcs, "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nEND:VCALENDAR\r\n");

                Assert.That(LocalIcsCalendarAdapter.TryValidateIcsPath(realIcs, out _, out string okErr), Is.True, okErr);

                Assert.That(TryCreateDirectoryJunction(junctionDir, realDir), Is.True, "Failed creating NTFS junction");
                string junctionIcs = Path.Combine(junctionDir, "schedule.ics");
                Assert.That(
                    LocalIcsCalendarAdapter.TryValidateIcsPath(junctionIcs, out _, out string symErr),
                    Is.False,
                    "NTFS junction .ics must be rejected");
                Assert.That(symErr, Does.Contain("junction").IgnoreCase.Or.Contain("link").IgnoreCase);

                // Study notes: reject >4000 char line and >2 MB target note file
                string notesDir = Path.Combine(tempRoot, "notes");
                Directory.CreateDirectory(notesDir);

                string tooLongNote = new string('A', LocalStudyNotesAdapter.MaxNoteAppendChars + 10);
                Assert.That(
                    LocalStudyNotesAdapter.TryAppendNote(notesDir, "daily.md", tooLongNote, DateTime.Now, out _, out string lenErr),
                    Is.False);
                Assert.That(lenErr, Does.Contain("4000"));

                string bigNotePath = Path.Combine(notesDir, "huge.md");
                using (var fs = new FileStream(bigNotePath, FileMode.Create, FileAccess.Write))
                {
                    fs.SetLength(LocalStudyNotesAdapter.MaxNoteFileBytes + 1024L);
                }
                Assert.That(
                    LocalStudyNotesAdapter.TryAppendNote(notesDir, "huge.md", "small line", DateTime.Now, out _, out string sizeErr),
                    Is.False);
                Assert.That(sizeErr, Does.Contain("safety limit").IgnoreCase);
            }
            finally
            {
                CleanupTempDirWithJunction(tempRoot, junctionDir);
            }
        }

        [Test]
        public void WatchAlongPrivacyFilter_BlocksExpandedSensitiveAppsAndVisibleMonitorWindows()
        {
            string[] newSensitiveSamples =
            {
                "dashlane vault",
                "Proton Pass - Secrets",
                "LastPass Extension",
                "NordPass Manager",
                "Windows Credential Manager",
                "iCloud Keychain",
                "Firefox Private Window",
                "Tor Browser",
                "Enter 2FA code",
                "Verify OTP",
                "Account Login - Portal",
                "Secure Checkout",
                "MetaMask Wallet",
                "Ledger Live",
                "Signal Desktop"
            };
            for (int i = 0; i < newSensitiveSamples.Length; i++)
            {
                Assert.That(
                    WatchAlongPrivacyFilter.IsSensitiveWindowTitle(newSensitiveSamples[i]),
                    Is.True,
                    $"Expected '{newSensitiveSamples[i]}' to match expanded privacy filter");
            }

            // Monitor mode blocks if ANY visible non-foreground window on that monitor is sensitive
            bool gdiInvoked = false;
            using var provider = new Win32ScreenCaptureProvider(
                captureOverride: (_, _, _, _) =>
                {
                    gdiInvoked = true;
                    return new ScreenCaptureFrame { Success = true, WindowTitle = "Anime Player" };
                },
                foregroundTitleOverride: () => "Anime Player - Episode 1",
                visibleWindowsOverride: _ => new[]
                {
                    ("Anime Player - Episode 1", "vlc.exe", false),
                    ("Bitwarden Vault", "Bitwarden.exe", false)
                });

            ScreenCaptureFrame monitorFrame = provider.CaptureFrame(ScreenCaptureMode.PrimaryMonitor);
            Assert.That(monitorFrame.Success, Is.False);
            Assert.That(monitorFrame.BlockedByPrivacy, Is.True);
            Assert.That(gdiInvoked, Is.False, "Monitor capture must block BEFORE touching pixel capture");
        }

        [Test]
        public void Win32ScreenCaptureProvider_HandlesLongProcessPathsAndProtectedProcessesFailClosed()
        {
            Assert.That(
                WatchAlongPrivacyFilter.TryEvaluateWindowPrivacy(
                    "Normal Window",
                    string.Empty,
                    isProtectedOrElevatedProcess: true,
                    out string reason),
                Is.True);
            Assert.That(reason, Does.Contain("protected").IgnoreCase.Or.Contain("elevated").IgnoreCase);

            using var provider = new Win32ScreenCaptureProvider(
                captureOverride: (_, _, _, _) => new ScreenCaptureFrame { Success = true, WindowTitle = "Desktop" },
                foregroundTitleOverride: () => "Desktop",
                visibleWindowsOverride: _ => new[] { ("Elevated App", string.Empty, true) });

            ScreenCaptureFrame frame = provider.CaptureFrame(ScreenCaptureMode.ActiveMonitor);
            Assert.That(frame.Success, Is.False);
            Assert.That(frame.BlockedByPrivacy, Is.True);

            // Verify standalone Win32 implementation expands buffer to 4096 with retry & fail-closed AccessDenied
            string srcPath = Path.Combine(
                Application.dataPath, "Scripts", "Platform", "Win32", "Win32ScreenCaptureProvider.cs");
            string src = File.ReadAllText(srcPath);
            Assert.That(src, Does.Contain("InitialProcessPathBufferChars = 4096"));
            Assert.That(src, Does.Contain("ErrorInsufficientBuffer = 122"));
            Assert.That(src, Does.Contain("ErrorAccessDenied = 5"));
        }

        [Test]
        public void LocalVoiceSidecarManager_UsesArgumentListSafelyWithSpacesAndSpecialChars()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "miyuki s2 (sidecar) " + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                string kokoroDir = Path.Combine(tempRoot, "kokoro");
                string venvScripts = Path.Combine(kokoroDir, "venv", "Scripts");
                Directory.CreateDirectory(venvScripts);
                string pyExe = Path.Combine(venvScripts, "python.exe");
                string script = Path.Combine(kokoroDir, "miyuki_kokoro_server.py");
                File.WriteAllText(pyExe, "stub");
                File.WriteAllText(script, "# stub");

                Assert.That(
                    LocalVoiceSidecarManager.TryResolveSidecarLaunchSpec(
                        tempRoot,
                        VoiceLanguage.English,
                        "127.0.0.1",
                        5002,
                        out string exePath,
                        out IReadOnlyList<string> argList,
                        out string workDir,
                        out string err),
                    Is.True,
                    err);

                Assert.That(exePath, Is.EqualTo(Path.GetFullPath(pyExe)));
                Assert.That(workDir, Is.EqualTo(Path.GetFullPath(kokoroDir)));
                Assert.That(argList, Is.EqualTo(new[]
                {
                    Path.GetFullPath(script),
                    "--host",
                    "127.0.0.1",
                    "--port",
                    "5002",
                    "--models-dir",
                    Path.GetFullPath(kokoroDir)
                }));

                string sidecarSrc = File.ReadAllText(Path.Combine(
                    Application.dataPath, "Scripts", "Platform", "Win32", "LocalVoiceSidecarManager.cs"));
                Assert.That(sidecarSrc, Does.Contain("psi.ArgumentList.Add("));
                Assert.That(sidecarSrc, Does.Not.Contain("Arguments = arguments"));
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
        }

        [Test]
        public void CompanionBackupSerializer_RejectsUncPathsAndUnsafeModels()
        {
            var dirty = new DesktopSettingsDto
            {
                mcpGitRepoPath = @"\\evil-host\share\repo",
                mcpCalendarIcsPath = "//evil-host/share/cal.ics",
                mcpStudyNotesDir = @"\\?\UNC\evil-host\notes",
                deskWallArtPreset = "AcademyCrestArt",
                deskWallArtCustomPath = @"\\evil-host\share\wall.png",
                selectedModel = "--malicious-flag=1",
                preferredLmStudioModel = "bad model; rm -rf /"
            };

            DesktopSettingsDto clean = CompanionBackupSerializer.SanitizeDesktopSettings(dirty);
            Assert.That(clean.mcpGitRepoPath, Is.EqualTo(string.Empty));
            Assert.That(clean.mcpCalendarIcsPath, Is.EqualTo(string.Empty));
            Assert.That(clean.mcpStudyNotesDir, Is.EqualTo(string.Empty));
            Assert.That(clean.deskWallArtCustomPath, Is.EqualTo(string.Empty));
            Assert.That(clean.selectedModel, Is.EqualTo(string.Empty));
            Assert.That(clean.preferredLmStudioModel, Is.EqualTo(DesktopSettingsDto.DefaultPreferredLmStudioModel));

            // Also confirm non-UNC missing wall art path is cleared even when preset != CustomImage
            var missingWall = new DesktopSettingsDto
            {
                deskWallArtPreset = "AcademyCrestArt",
                deskWallArtCustomPath = @"C:\nonexistent_dir_xyz_999\art.png"
            };
            Assert.That(CompanionBackupSerializer.SanitizeDesktopSettings(missingWall).deskWallArtCustomPath, Is.EqualTo(string.Empty));
        }

        [Test]
        public void MiyukiSoundscapeMixer_RejectsOversizedWavUncAndSymlinkTracks()
        {
            Assert.That(
                MiyukiSoundscapeMixer.TryValidateLocalAudioFilePath(@"\\evil\share\track.wav", out _, out string uncErr),
                Is.False);
            Assert.That(uncErr, Does.Contain("UNC"));

            Assert.That(MiyukiSoundscapeMixer.TryBuildSafeLocalFileUri(@"\\evil\share\track.mp3", out _), Is.False);
            Assert.That(MiyukiSoundscapeMixer.TryBuildSafeLocalFileUri("http://127.0.0.1/track.mp3", out _), Is.False);

            string tempRoot = Path.Combine(Path.GetTempPath(), "miyuki_s2_audio_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            string junctionDir = Path.Combine(tempRoot, "junction");
            try
            {
                string realDir = Path.Combine(tempRoot, "real");
                Directory.CreateDirectory(realDir);
                string smallWav = Path.Combine(realDir, "ok.wav");
                File.WriteAllBytes(smallWav, new byte[128]);
                Assert.That(MiyukiSoundscapeMixer.TryValidateLocalAudioFilePath(smallWav, out string canon, out string okErr), Is.True, okErr);
                Assert.That(MiyukiSoundscapeMixer.TryBuildSafeLocalFileUri(canon, out Uri uri), Is.True);
                Assert.That(uri.IsFile && !uri.IsUnc && string.IsNullOrEmpty(uri.Host), Is.True);

                // > 25 MB .wav must fail BEFORE reading file bytes
                string oversizedWav = Path.Combine(realDir, "huge.wav");
                using (var fs = new FileStream(oversizedWav, FileMode.Create, FileAccess.Write))
                {
                    fs.SetLength(WavPcmParser.MaxWavBytes + 4096L);
                }
                Assert.That(
                    MiyukiSoundscapeMixer.TryValidateLocalAudioFilePath(oversizedWav, out _, out string sizeErr),
                    Is.False);
                Assert.That(sizeErr, Does.Contain("safety limit"));

                // Reparse point / NTFS junction .wav must be rejected
                Assert.That(TryCreateDirectoryJunction(junctionDir, realDir), Is.True);
                string junctionWav = Path.Combine(junctionDir, "ok.wav");
                Assert.That(
                    MiyukiSoundscapeMixer.TryValidateLocalAudioFilePath(junctionWav, out _, out string symErr),
                    Is.False);
                Assert.That(symErr, Does.Contain("junction").IgnoreCase.Or.Contain("link").IgnoreCase);
            }
            finally
            {
                CleanupTempDirWithJunction(tempRoot, junctionDir);
            }
        }

        [Test]
        public void VmdAndVrmaParsers_RejectOversizedSymlinkAndNaNKeyframes()
        {
            // 1. Build synthetic VMD containing NaN/Infinity position, quaternion, morph weight, and camera values
            byte[] vmdBytes;
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
            {
                byte[] header = new byte[30];
                Encoding.ASCII.GetBytes("Vocaloid Motion Data 0002").CopyTo(header, 0);
                bw.Write(header);
                bw.Write(new byte[20]); // model name

                // 1 bone keyframe with NaN/Inf
                bw.Write(1u);
                byte[] boneName = new byte[15];
                Encoding.ASCII.GetBytes("Hips").CopyTo(boneName, 0);
                bw.Write(boneName);
                bw.Write(0u); // frame
                bw.Write(float.NaN);
                bw.Write(float.PositiveInfinity);
                bw.Write(float.NegativeInfinity);
                bw.Write(float.NaN);
                bw.Write(0f);
                bw.Write(0f);
                bw.Write(float.NaN);
                bw.Write(new byte[64]); // interp

                // 1 morph keyframe with NaN weight
                bw.Write(1u);
                byte[] morphName = new byte[15];
                Encoding.ASCII.GetBytes("happy").CopyTo(morphName, 0);
                bw.Write(morphName);
                bw.Write(0u);
                bw.Write(float.NaN);

                // 1 camera keyframe with NaN/Inf
                bw.Write(1u);
                bw.Write(0u); // frame
                bw.Write(float.NaN); // distance
                bw.Write(float.PositiveInfinity);
                bw.Write(float.NaN);
                bw.Write(float.NegativeInfinity);
                bw.Write(float.NaN);
                bw.Write(float.PositiveInfinity);
                bw.Write(float.NaN);
                bw.Write(new byte[24]);
                bw.Write(45u);
                bw.Write((byte)0);

                vmdBytes = ms.ToArray();
            }

            VmdMotionData parsed = VmdMotionParser.ParseBytes(vmdBytes);
            VmdBoneKeyframe boneKf = parsed.BoneTracks["Hips"][0];
            Assert.That(float.IsFinite(boneKf.PositionUnity.x) && float.IsFinite(boneKf.PositionUnity.y) && float.IsFinite(boneKf.PositionUnity.z), Is.True);
            Assert.That(float.IsFinite(boneKf.RotationUnity.x) && float.IsFinite(boneKf.RotationUnity.w), Is.True);

            VmdMorphKeyframe morphKf = parsed.MorphTracks["happy"][0];
            Assert.That(float.IsFinite(morphKf.Weight), Is.True);
            Assert.That(morphKf.Weight, Is.EqualTo(0f));

            VmdCameraKeyframe camKf = parsed.CameraTrack[0];
            Assert.That(float.IsFinite(camKf.DistanceMeters), Is.True);
            Assert.That(float.IsFinite(camKf.TargetPositionUnity.x) && float.IsFinite(camKf.EulerDegreesUnity.x), Is.True);

            // 2. Reject UNC & NTFS junction paths on VMD, VRMA, and Splat loaders
            Assert.Throws<InvalidDataException>(() => VmdMotionParser.ParseFile(@"\\evil\share\dance.vmd"));
            Assert.That(GaussianSplatParser.TryLoadFromFile(@"\\evil\share\room.splat", out _, out _), Is.False);

            string tempRoot = Path.Combine(Path.GetTempPath(), "miyuki_s2_parsers_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            string junctionDir = Path.Combine(tempRoot, "junction");
            try
            {
                string realDir = Path.Combine(tempRoot, "real");
                Directory.CreateDirectory(realDir);
                File.WriteAllBytes(Path.Combine(realDir, "a.vmd"), vmdBytes);
                File.WriteAllBytes(Path.Combine(realDir, "a.vrma"), new byte[64]);
                File.WriteAllBytes(Path.Combine(realDir, "a.splat"), new byte[64]);

                Assert.That(TryCreateDirectoryJunction(junctionDir, realDir), Is.True);

                Assert.Throws<InvalidDataException>(() => VmdMotionParser.ParseFile(Path.Combine(junctionDir, "a.vmd")));
                Assert.That(GaussianSplatParser.TryLoadFromFile(Path.Combine(junctionDir, "a.splat"), out _, out _), Is.False);
                Assert.Throws<InvalidDataException>(() =>
                    VrmaMotionLoader.LoadAsync(Path.Combine(junctionDir, "a.vrma")).GetAwaiter().GetResult());
            }
            finally
            {
                CleanupTempDirWithJunction(tempRoot, junctionDir);
            }
        }

        [Test]
        public void Win32Interop_AllNativeAdaptersPinSystem32SearchPath()
        {
            // 1. Live reflection verification on DpapiCryptoProvider (compiled under UNITY_EDITOR_WIN)
            MethodInfo[] dpapiMethods = typeof(DpapiCryptoProvider).GetMethods(
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            int reflectedPInvokes = 0;
            for (int i = 0; i < dpapiMethods.Length; i++)
            {
                if (dpapiMethods[i].GetCustomAttribute<DllImportAttribute>() == null) continue;
                reflectedPInvokes++;
                var searchAttr = dpapiMethods[i].GetCustomAttribute<DefaultDllImportSearchPathsAttribute>();
                Assert.That(searchAttr, Is.Not.Null, $"Missing DefaultDllImportSearchPaths on {dpapiMethods[i].Name}");
                Assert.That(searchAttr.Paths, Is.EqualTo(DllImportSearchPath.System32));
            }
            Assert.That(reflectedPInvokes, Is.GreaterThanOrEqualTo(3));

            // 2. Verify all 6 Platform/Win32/*.cs files annotate EVERY [DllImport(...)] with System32 search path
            string win32Dir = Path.Combine(Application.dataPath, "Scripts", "Platform", "Win32");
            string[] files = Directory.GetFiles(win32Dir, "*.cs", SearchOption.TopDirectoryOnly);
            Assert.That(files.Length, Is.GreaterThanOrEqualTo(6));

            int totalDllImports = 0;
            for (int f = 0; f < files.Length; f++)
            {
                string[] lines = File.ReadAllLines(files[f]);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!lines[i].TrimStart().StartsWith("[DllImport(", StringComparison.Ordinal)) continue;
                    totalDllImports++;
                    string prev = i > 0 ? lines[i - 1].Trim() : string.Empty;
                    Assert.That(
                        prev,
                        Is.EqualTo("[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]"),
                        $"Unpinned DllImport at {Path.GetFileName(files[f])}:{i + 1}");
                }
            }
            Assert.That(totalDllImports, Is.GreaterThanOrEqualTo(80));

            // 3. Verify Win32WindowNativeAdapter.RunFileDialog saves & restores Environment.CurrentDirectory
            string windowSrc = File.ReadAllText(Path.Combine(win32Dir, "Win32WindowNativeAdapter.cs"));
            Assert.That(windowSrc, Does.Contain("savedCwd = Environment.CurrentDirectory"));
            Assert.That(windowSrc, Does.Contain("Environment.CurrentDirectory = savedCwd"));
        }

        [Test]
        public void WindowsSapiVoice_ConcurrentSpeakAndDisposeDoesNotThrow()
        {
            // Stress the shared VoiceSignalGate<int> (identical lock+AutoResetEvent gate used by standalone STA worker)
            for (int iter = 0; iter < 30; iter++)
            {
                var gate = new WindowsSapiVoice.VoiceSignalGate<int>();
                var worker = new Thread(() =>
                {
                    while (true)
                    {
                        if (gate.TryDequeue(out int cmd))
                        {
                            if (cmd == -1) return;
                        }
                        else
                        {
                            if (gate.IsDisposed) return;
                            gate.WaitOneSafe(10);
                        }
                    }
                }) { IsBackground = true };
                worker.Start();

                Exception caught = null;
                var threads = new Thread[4];
                for (int t = 0; t < threads.Length; t++)
                {
                    int tid = t;
                    threads[t] = new Thread(() =>
                    {
                        try
                        {
                            for (int k = 0; k < 25; k++)
                            {
                                gate.TryReplaceAndSignal(tid * 100 + k);
                            }
                        }
                        catch (Exception ex)
                        {
                            Interlocked.CompareExchange(ref caught, ex, null);
                        }
                    }) { IsBackground = true };
                    threads[t].Start();
                }

                Thread.Sleep(1);
                gate.BeginShutdown(-1);
                bool exited = worker.Join(1500);
                Assert.That(exited, Is.True);
                gate.DisposeSignalAfterWorkerExit(exited);

                for (int t = 0; t < threads.Length; t++) threads[t].Join(1000);
                Assert.That(caught, Is.Null, $"Concurrent Speak/Dispose threw: {caught}");
            }

            // Also stress WindowsSapiVoice public API directly
            using var voice = new WindowsSapiVoice();
            voice.Speak("Hello", 1.0f, 1.0f, 1.0f);
            voice.Stop();
            voice.Dispose();
            Assert.DoesNotThrow(() => voice.Speak("After dispose", 1.0f, 1.0f, 1.0f));
        }

        [Test]
        public void SseStreamAccumulator_CapsLineAndRawBuffersCleanly()
        {
            // 1. Giant single line (> 256 KB) without newline must not grow LineBuffer past cap, and recovers after \n
            var lineAcc = new SseStreamAccumulator();
            string hugeLine = new string('X', SseStreamAccumulator.MaxLineBufferChars + 40_000);
            lineAcc.FeedTextChunk(hugeLine, _ => { });
            Assert.That(lineAcc.LineBufferLength, Is.LessThanOrEqualTo(SseStreamAccumulator.MaxLineBufferChars));

            lineAcc.FeedTextChunk("\ndata: {\"choices\":[{\"delta\":{\"content\":\"[emotion:happy] Recovered!\"}}]}\ndata: [DONE]\n", _ => { });
            Assert.That(lineAcc.IsDone, Is.True);
            ParsedCompanionReply recovered = lineAcc.GetFinalParsed();
            Assert.That(recovered.Emotion, Is.EqualTo("happy"));
            Assert.That(recovered.CleanText, Is.EqualTo("Recovered!"));

            // 2. Streamed tokens exceeding 128 KB raw cap truncate cleanly and produce valid final parsed output
            var rawAcc = new SseStreamAccumulator();
            rawAcc.FeedTextChunk("data: {\"choices\":[{\"delta\":{\"content\":\"[emotion:relaxed][gesture:Nod] \"}}]}\n", _ => { });
            string chunkPayload = new string('a', 1024);
            string sseChunk = $"data: {{\"choices\":[{{\"delta\":{{\"content\":\"{chunkPayload}\"}}}}]}}\n";
            for (int i = 0; i < 160; i++)
            {
                rawAcc.FeedTextChunk(sseChunk, _ => { });
            }
            rawAcc.Complete(_ => { });

            Assert.That(rawAcc.WasTruncated, Is.True);
            Assert.That(rawAcc.IsDone, Is.True);
            Assert.That(rawAcc.RawText.Length, Is.LessThanOrEqualTo(SseStreamAccumulator.MaxRawTextChars));
            ParsedCompanionReply finalParsed = rawAcc.GetFinalParsed();
            Assert.That(finalParsed.Emotion, Is.EqualTo("relaxed"));
            Assert.That(finalParsed.Gesture, Is.EqualTo("Nod"));
            Assert.That(finalParsed.CleanText.Length, Is.GreaterThan(1000));
        }
    }
}
