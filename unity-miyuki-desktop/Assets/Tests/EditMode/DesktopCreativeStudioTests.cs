using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopCreativeStudioTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1765700000000L;
            public DateTime LocalNow => new DateTime(2026, 12, 14, 21, 30, 0);
            public float RealtimeSinceStartup => 1f;
        }

        private sealed class MockWebcamPoseProvider : IWebcamPoseProvider
        {
            private readonly Queue<LivePoseFrame> _queue = new Queue<LivePoseFrame>();
            public bool IsRunning { get; private set; }
            public bool MirrorFlip { get; set; }
            public string LastError { get; private set; } = string.Empty;
            public event Action<LivePoseFrame> OnPoseFrameReceived;

            public bool Start(string source = "0", int fps = 30, string recordNpzPath = null)
            {
                IsRunning = true;
                return true;
            }

            public void Stop()
            {
                IsRunning = false;
                _queue.Clear();
            }

            public void PushFrame(LivePoseFrame frame)
            {
                _queue.Enqueue(frame);
                OnPoseFrameReceived?.Invoke(frame);
            }

            public bool TryDequeueLatestFrame(out LivePoseFrame frame)
            {
                if (_queue.Count == 0)
                {
                    frame = null;
                    return false;
                }
                while (_queue.Count > 1) _queue.Dequeue();
                frame = _queue.Dequeue();
                return true;
            }

            public void Dispose() => Stop();
        }

        private sealed class MockMvVideoEncoder : IMvVideoEncoder
        {
            public int EncodedFramesCount { get; private set; }
            public int LastWidth { get; private set; }
            public int LastHeight { get; private set; }
            public float LastFps { get; private set; }
            public string LastOutputPath { get; private set; }
            public bool CancelRequested { get; private set; }
            public int CancelAfterFrame { get; set; } = -1;

            public Task<bool> EncodeRgb24StreamAsync(
                string outputMp4Path,
                int width,
                int height,
                float fps,
                string audioWavPath,
                Func<int, CancellationToken, byte[]> frameProvider,
                int totalFrames,
                Action<int, int> onFrameEncoded,
                CancellationToken ct)
            {
                LastOutputPath = outputMp4Path;
                LastWidth = width;
                LastHeight = height;
                LastFps = fps;
                EncodedFramesCount = 0;

                for (int i = 0; i < totalFrames; i++)
                {
                    if (ct.IsCancellationRequested || (CancelAfterFrame >= 0 && i >= CancelAfterFrame))
                    {
                        return Task.FromResult(false);
                    }
                    byte[] frame = frameProvider(i, ct);
                    Assert.That(frame, Is.Not.Null);
                    Assert.That(frame.Length, Is.EqualTo(width * height * 3));
                    EncodedFramesCount++;
                    onFrameEncoded?.Invoke(i + 1, totalFrames);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(outputMp4Path));
                File.WriteAllBytes(outputMp4Path, new byte[] { 0x00, 0x00, 0x00, 0x18 });
                return Task.FromResult(true);
            }

            public void CancelActiveProcess() => CancelRequested = true;
            public void Dispose() { }
        }

        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiCreativeTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", 0f);
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            _created.Add(obj);
            return obj;
        }

        private MiyukiUnityBridge CreateBridgeWithDirectors(out MiyukiCameraDirector camDir, out MiyukiDanceController danceCtrl, out MiyukiBackdropController backdropCtrl)
        {
            var camGo = Track(new GameObject("CreativeTestCam"));
            var cam = camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var keyGo = Track(new GameObject("CreativeKeyLight"));
            var keyLight = keyGo.AddComponent<Light>();
            keyLight.type = LightType.Directional;

            var hostGo = Track(new GameObject("CreativeBridgeHost"));
            backdropCtrl = hostGo.AddComponent<MiyukiBackdropController>();
            camDir = hostGo.AddComponent<MiyukiCameraDirector>();
            camDir.ConfigureReferences(cam, null);
            danceCtrl = hostGo.AddComponent<MiyukiDanceController>();
            var bridge = hostGo.AddComponent<MiyukiUnityBridge>();

            typeof(MiyukiUnityBridge).GetField("mainCamera", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, cam);
            typeof(MiyukiUnityBridge).GetField("keyLight", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, keyLight);
            typeof(MiyukiUnityBridge).GetField("backdropController", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, backdropCtrl);
            typeof(MiyukiUnityBridge).GetField("cameraDirector", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, camDir);
            typeof(MiyukiUnityBridge).GetField("danceController", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, danceCtrl);
            danceCtrl.ConfigureReferences(bridge, backdropCtrl, camDir, null, null);
            bridge.ResolveReferences();
            return bridge;
        }

        [Test]
        public async Task MusicVideoDirectorService_BeatShotDeterminismAndExport_WorksOnNightBalcony()
        {
            MiyukiUnityBridge bridge = CreateBridgeWithDirectors(out MiyukiCameraDirector camDir, out MiyukiDanceController danceCtrl, out MiyukiBackdropController backdrop);
            var bus = new CompanionEventBus();
            var mixer = new MiyukiSoundscapeMixer(Path.Combine(_tempDir, "music"));
            mixer.Initialize(new CompanionContext(new FakeClock(), bus, bridge));
            var encoder = new MockMvVideoEncoder();
            var mv = new MusicVideoDirectorService(bridge, mixer, bus, encoder);

            try
            {
                mv.SelectPreset("IdolShowcase");
                mv.BeatCutInterval = 4;
                MusicVideoDirectorService.ComputeShotForBeat(0, 0.5f, mv.ActivePreset, 4, out MvShotStyle s0, out _, out float p0);
                MusicVideoDirectorService.ComputeShotForBeat(4, 5.0f, mv.ActivePreset, 4, out MvShotStyle s4, out _, out float p4);
                MusicVideoDirectorService.ComputeShotForBeat(8, 8.0f, mv.ActivePreset, 4, out MvShotStyle s8, out _, out _);

                Assert.That(s0, Is.EqualTo(MvShotStyle.WideFormation));
                Assert.That(p0, Is.EqualTo(0.125f).Within(1e-3f));
                Assert.That(s4, Is.EqualTo(MvShotStyle.LowHeroPushIn));
                Assert.That(p4, Is.EqualTo(0.25f).Within(1e-3f));
                Assert.That(s8, Is.EqualTo(MvShotStyle.CraneOrbit));

                // 8-beat interval check
                mv.BeatCutInterval = 8;
                MusicVideoDirectorService.ComputeShotForBeat(6, 6.0f, mv.ActivePreset, 8, out MvShotStyle s6, out _, out _);
                Assert.That(s6, Is.EqualTo(MvShotStyle.WideFormation));

                // NightBalcony stage + external camera override
                danceCtrl.SetStageMode(DanceStageMode.NightBalcony);
                Assert.That(danceCtrl.ActiveStageMode, Is.EqualTo(DanceStageMode.NightBalcony));
                mv.StartDirector("BalconyBallad", startSoloDanceIfInactive: true);
                Assert.That(mv.IsDirectorActive, Is.True);
                Assert.That(camDir.HasExternalCameraOverride, Is.True);
                Assert.That(backdrop.NightBalconyRoot.activeSelf, Is.True);

                // Export MP4 determinism + soundscape unpaused afterwards
                string outMp4 = Path.Combine(_tempDir, "mv_test.mp4");
                MvExportProgress res = await mv.ExportMusicVideoAsync(
                    outMp4, 320, 180, 15f, 0.4f,
                    customFrameCapture: (w, h) => new byte[w * h * 3]);

                Assert.That(res.Succeeded, Is.True);
                Assert.That(encoder.EncodedFramesCount, Is.EqualTo(6));
                Assert.That(encoder.LastWidth, Is.EqualTo(320));
                Assert.That(encoder.LastHeight, Is.EqualTo(180));
                Assert.That(File.Exists(outMp4), Is.True);
                Assert.That(mixer.IsExternallyPaused, Is.False);

                // Cancellation test
                using var cts = new CancellationTokenSource();
                cts.Cancel();
                MvExportProgress cancelled = await mv.ExportMusicVideoAsync(
                    Path.Combine(_tempDir, "mv_cancel.mp4"), 320, 180, 15f, 0.4f,
                    customFrameCapture: (w, h) => new byte[w * h * 3], ct: cts.Token);
                Assert.That(cancelled.Succeeded, Is.False);

                // Exiting dance mode must automatically stop MV Director and release external camera override
                Assert.That(mv.IsDirectorActive, Is.True);
                Assert.That(camDir.HasExternalCameraOverride, Is.True);
                danceCtrl.ExitDanceMode();
                Assert.That(mv.IsDirectorActive, Is.False, "MV Director must auto-stop when dance exits.");
                Assert.That(camDir.HasExternalCameraOverride, Is.False, "Camera override must be cleared on dance exit.");

                // SoloistCloseUp DoF must start past camera-to-soloist distance (~1.84m) and respect eyeLevelOffset
                MusicVideoDirectorService.ComputeShotCameraPose(
                    MvShotStyle.SoloistCloseUp, 0.5f, Vector3.zero, 4.35f, new Vector3(0f, 0.92f, 0f), 3f, true,
                    out Vector3 pos0, out Vector3 tgt0, out _, out _, out float? dofStart, out _, out _, eyeLevelOffsetMeters: 0f);
                MusicVideoDirectorService.ComputeShotCameraPose(
                    MvShotStyle.SoloistCloseUp, 0.5f, Vector3.zero, 4.35f, new Vector3(0f, 0.92f, 0f), 3f, true,
                    out Vector3 pos1, out Vector3 tgt1, out _, out _, out _, out _, out _, eyeLevelOffsetMeters: 0.14f);
                Assert.That(dofStart.HasValue && dofStart.Value > 1.95f, Is.True,
                    $"SoloistCloseUp dofStart ({dofStart}) must be past ~1.84m subject distance.");
                Assert.That(pos1.y - pos0.y, Is.EqualTo(0.14f).Within(0.0001f));
                Assert.That(tgt1.y - tgt0.y, Is.EqualTo(0.14f).Within(0.0001f));
            }
            finally
            {
                mv.Dispose();
                mixer.Dispose();
            }
        }

        [Test]
        public void WebcamPoseMirrorService_UdpJsonParseMirrorFlipCountInAndAbLoop()
        {
            MiyukiUnityBridge bridge = CreateBridgeWithDirectors(out _, out MiyukiDanceController danceCtrl, out _);
            var provider = new MockWebcamPoseProvider();
            var bus = new CompanionEventBus();
            var clock = new FakeClock();
            var service = new WebcamPoseMirrorService(bridge, provider, bus, clock);

            try
            {
                Assert.That(bridge.LivePoseOverrideProvider, Is.SameAs(service));
                Assert.That(service.IsLivePoseOverrideActive, Is.False);

                // Parse UDP JSON frame produced by webcam_pose_streamer.py
                const string sampleJson =
                    "{\"type\":\"live_pose\",\"timestampMs\":1765700000123,\"frameIndex\":1,\"mirror\":false," +
                    "\"hipsOffset\":[0.12,-0.04,0.02]," +
                    "\"bones\":{\"Hips\":[0,0,0,1],\"RightUpperArm\":[0.1,0.2,0.3,0.9]}," +
                    "\"expressions\":{\"blinkLeft\":0.15,\"blinkRight\":0.85,\"aa\":0.42,\"oh\":0.10}}";
                Assert.That(UdpWebcamPoseProvider.TryParseLivePoseJson(sampleJson, out LivePoseFrame parsed), Is.True);
                Assert.That(parsed.HipsOffset.x, Is.EqualTo(0.12f).Within(1e-4f));
                Assert.That(parsed.BoneLocalRotations.ContainsKey(HumanBodyBones.RightUpperArm), Is.True);

                Assert.That(service.StartMirror("synthetic", 30), Is.True);
                service.MirrorFlip = true;
                provider.PushFrame(parsed);

                Assert.That(service.IsLivePoseOverrideActive, Is.True);
                Assert.That(service.TrySampleLivePose(out LivePoseFrame sampled), Is.True);
                Assert.That(sampled.HipsOffset.x, Is.EqualTo(-0.12f).Within(1e-4f));
                Assert.That(sampled.BlinkLeft, Is.EqualTo(0.85f).Within(1e-4f));
                Assert.That(sampled.BlinkRight, Is.EqualTo(0.15f).Within(1e-4f));
                Assert.That(sampled.BoneLocalRotations.ContainsKey(HumanBodyBones.LeftUpperArm), Is.True);

                // Unmirrored preserves RightUpperArm & original sign
                service.MirrorFlip = false;
                Assert.That(service.TrySampleLivePose(out LivePoseFrame unmirrored), Is.True);
                Assert.That(unmirrored.HipsOffset.x, Is.EqualTo(0.12f).Within(1e-4f));
                Assert.That(unmirrored.BoneLocalRotations.ContainsKey(HumanBodyBones.RightUpperArm), Is.True);

                // Practice Mode: tempo clamping 0.5x..1.25x + 4-beat count-in + A-B loop wrap
                service.SetPracticeTempo(0.2f);
                Assert.That(service.PracticeState.TempoScale, Is.EqualTo(0.5f).Within(1e-4f));
                service.SetPracticeTempo(2.0f);
                Assert.That(service.PracticeState.TempoScale, Is.EqualTo(1.25f).Within(1e-4f));

                service.StartPractice(MiyukiDanceController.CrystalIdolStepId, tempoScale: 1.0f, loopStartSec: 1.0f, loopEndSec: 2.0f);
                Assert.That(service.PracticeState.IsActive, Is.True);
                Assert.That(service.PracticeState.IsCountIn, Is.True);
                Assert.That(service.PracticeState.CountInLabel, Is.EqualTo("4"));

                // Advance 1 beat -> "3"
                int safety = 0;
                while (service.PracticeState.CountInLabel == "4" && safety++ < 20) service.Tick(0.09f);
                Assert.That(service.PracticeState.CountInLabel, Is.EqualTo("3"));

                // Advance remaining 3 beats -> exact transition to "GO!" at LoopStartSec (1.0f)
                while (service.PracticeState.IsCountIn && safety++ < 60) service.Tick(0.09f);
                Assert.That(service.PracticeState.IsCountIn, Is.False);
                Assert.That(service.PracticeState.CountInLabel, Is.EqualTo("GO!"));
                Assert.That(service.PracticeState.CurrentTimeSec, Is.EqualTo(1.0f).Within(0.01f));

                // Advance > 1.0s so A-B loop [1.0, 2.0] wraps cleanly back >= 1.0 and < 2.0
                for (int i = 0; i < 12; i++) service.Tick(0.09f);
                Assert.That(service.PracticeState.CurrentTimeSec, Is.GreaterThanOrEqualTo(1.0f));
                Assert.That(service.PracticeState.CurrentTimeSec, Is.LessThan(2.0f));
                Assert.That(danceCtrl.TrackElapsedSeconds, Is.LessThan(2.0f));
            }
            finally
            {
                service.Dispose();
            }
        }

        [Test]
        public async Task PhotoDiary_DpapiBlobsPathTraversalMergeAndSerializationContract()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);

            // Path traversal rejection
            Assert.That(DesktopStateRepository.IsValidPhotoDiaryEntryId("../evil"), Is.False);
            Assert.That(DesktopStateRepository.IsValidPhotoDiaryEntryId("sub/dir"), Is.False);
            Assert.That(DesktopStateRepository.IsValidPhotoDiaryEntryId(string.Empty), Is.False);
            Assert.That(DesktopStateRepository.IsValidPhotoDiaryEntryId(new string('a', 65)), Is.False);
            Assert.That(await repo.SavePhotoDiaryBlobsAsync("../evil", new byte[] { 1, 2 }, new byte[] { 3, 4 }), Is.False);
            Assert.That(await repo.LoadPhotoDiaryImageBytesAsync("../evil"), Is.Empty);

            // DPAPI round-trip
            byte[] fullPng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 };
            byte[] thumbJpg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 5, 6 };
            Assert.That(await repo.SavePhotoDiaryBlobsAsync("photo_001", fullPng, thumbJpg), Is.True);
            Assert.That(await repo.LoadPhotoDiaryImageBytesAsync("photo_001", thumbnail: false), Is.EqualTo(fullPng));
            Assert.That(await repo.LoadPhotoDiaryImageBytesAsync("photo_001", thumbnail: true), Is.EqualTo(thumbJpg));

            // PhotoModeDiaryService capture & delete
            MiyukiUnityBridge bridge = CreateBridgeWithDirectors(out _, out _, out _);
            bridge.SetBackdropPreset("Night Balcony");
            var diarySvc = new PhotoModeDiaryService(bridge, repo, null, bus, clock);
            try
            {
                diarySvc.ApplyLightingPreset("GoldenBalcony");
                Assert.That(diarySvc.HasLightingOverride, Is.True);
                diarySvc.SetPoseFrozen(true);
                Assert.That(diarySvc.IsPoseFrozen, Is.True);

                PhotoDiaryEntrySummaryDto created = await diarySvc.CaptureAndSavePhotoAsync(
                    "Balcony Shot", "Under stars", overridePngBytes: fullPng);
                Assert.That(created, Is.Not.Null);
                Assert.That(created.stagePreset, Is.EqualTo("Night Balcony"));
                Assert.That(repo.LoadPhotoDiaryEntries().Count, Is.EqualTo(1));
                Assert.That(await repo.LoadPhotoDiaryImageBytesAsync(created.entryId), Is.EqualTo(fullPng));

                // Serialization round-trip + exact 10 fields check
                CompanionBackupBundleDto exportedBundle = repo.ExportBackupBundle();
                Assert.That(exportedBundle.photoDiaryEntries.Count, Is.EqualTo(1));
                string json = CompanionBackupSerializer.ExportJson(exportedBundle, prettyPrint: false);
                Assert.That(CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto imported, out string err), Is.True, err);
                Assert.That(imported.photoDiaryEntries.Count, Is.EqualTo(1));
                Assert.That(imported.photoDiaryEntries[0].entryId, Is.EqualTo(created.entryId));
                Assert.That(imported.photoDiaryEntries[0].stagePreset, Is.EqualTo("Night Balcony"));

                List<object> serializedList = CompanionBackupSerializer.SerializePhotoDiaryEntries(exportedBundle.photoDiaryEntries);
                var dict = serializedList[0] as Dictionary<string, object>;
                Assert.That(dict, Is.Not.Null);
                Assert.That(dict.Keys, Is.EquivalentTo(new[]
                {
                    "entryId", "title", "caption", "mood", "stagePreset",
                    "weather", "characterNames", "contentHash", "capturedAtMs", "sourceDevice"
                }));

                // Sanitization rejects path traversal entryId & enforces 32 cap
                var overCap = new List<PhotoDiaryEntrySummaryDto>
                {
                    new PhotoDiaryEntrySummaryDto { entryId = "../bad_entry", title = "Nope", capturedAtMs = 999999 }
                };
                for (int i = 0; i < 40; i++)
                {
                    overCap.Add(new PhotoDiaryEntrySummaryDto { entryId = $"p_{i:00}", title = $"T{i}", capturedAtMs = 1000 + i });
                }
                List<PhotoDiaryEntrySummaryDto> sanitized = CompanionBackupSerializer.SanitizePhotoDiaryEntries(overCap);
                Assert.That(sanitized.Count, Is.EqualTo(CompanionBackupSerializer.MaxPhotoDiaryEntries));
                Assert.That(sanitized.Exists(x => x.entryId.Contains("bad")), Is.False);

                // LAN merge: dedup by entryId + fallback contentHash, newer capturedAtMs wins, sort desc ts then asc id, cap 32, local blobs intact
                var local = new List<PhotoDiaryEntrySummaryDto>
                {
                    new PhotoDiaryEntrySummaryDto { entryId = created.entryId, title = "Old Title", contentHash = "hashA", capturedAtMs = 100 },
                    new PhotoDiaryEntrySummaryDto { entryId = "local_only", title = "Local", contentHash = "hashB", capturedAtMs = 200 }
                };
                var remote = new List<PhotoDiaryEntrySummaryDto>
                {
                    new PhotoDiaryEntrySummaryDto { entryId = "remote_dup_hash", title = "Newer By Hash", contentHash = "HASHA", capturedAtMs = 500 },
                    new PhotoDiaryEntrySummaryDto { entryId = "local_only", title = "Older Remote", contentHash = "hashB", capturedAtMs = 150 },
                    new PhotoDiaryEntrySummaryDto { entryId = "remote_new", title = "Remote New", contentHash = "hashC", capturedAtMs = 200 }
                };
                List<PhotoDiaryEntrySummaryDto> merged = LanSyncMergeEngine.MergePhotoDiaryEntries(local, remote);
                Assert.That(merged.Count, Is.EqualTo(3));
                Assert.That(merged[0].title, Is.EqualTo("Newer By Hash"));
                Assert.That(merged[1].entryId, Is.EqualTo("local_only")); // tie-break 200ms asc id: local_only < remote_new
                Assert.That(merged[2].entryId, Is.EqualTo("remote_new"));
                Assert.That(await repo.LoadPhotoDiaryImageBytesAsync(created.entryId), Is.EqualTo(fullPng));

                Assert.That(diarySvc.DeleteEntry(created.entryId), Is.True);
                Assert.That(repo.LoadPhotoDiaryEntries(), Is.Empty);
                Assert.That(await repo.LoadPhotoDiaryImageBytesAsync(created.entryId), Is.Empty);

                diarySvc.ClearLightingOverride();
                diarySvc.SetPoseFrozen(false);
                Assert.That(diarySvc.HasLightingOverride, Is.False);
                Assert.That(diarySvc.IsPoseFrozen, Is.False);

                // ApplyBackupBundle publishes PhotoDiaryUpdatedEvent
                int diaryEvents = 0;
                void OnDiaryUpdated(PhotoDiaryUpdatedEvent _) => diaryEvents++;
                bus.Subscribe<PhotoDiaryUpdatedEvent>(OnDiaryUpdated);
                try
                {
                    repo.ApplyBackupBundle(exportedBundle, publishEvents: true);
                    Assert.That(diaryEvents, Is.EqualTo(1));
                }
                finally
                {
                    bus.Unsubscribe<PhotoDiaryUpdatedEvent>(OnDiaryUpdated);
                }
            }
            finally
            {
                diarySvc.Dispose();
            }
        }

        [Test]
        public async Task RealSubprocesses_PyAvEncoderAndUdpWebcamSynthetic_RoundTrip()
        {
            string pyExe = PyAvMvVideoEncoder.FindMocapPythonExecutable();
            string encScript = PyAvMvVideoEncoder.FindEncoderScriptPath();
            string camScript = UdpWebcamPoseProvider.FindMocapScriptPath("webcam_pose_streamer.py");
            if (string.IsNullOrEmpty(pyExe) || string.IsNullOrEmpty(encScript) || string.IsNullOrEmpty(camScript))
            {
                Assert.Inconclusive("Mocap Python environment not present.");
            }

            // 1. Real PyAvMvVideoEncoder -> encode_mv_mp4.py producing an actual MP4 file
            string outMp4 = Path.Combine(_tempDir, "real_subproc_mv.mp4");
            using (var realEncoder = new PyAvMvVideoEncoder())
            {
                bool ok = await realEncoder.EncodeRgb24StreamAsync(
                    outMp4, 160, 120, 15f, null,
                    (idx, _) =>
                    {
                        var buf = new byte[160 * 120 * 3];
                        byte v = (byte)((idx * 25) % 255);
                        for (int k = 0; k < buf.Length; k += 3) { buf[k] = v; buf[k + 1] = 80; buf[k + 2] = 180; }
                        return buf;
                    },
                    6, null, CancellationToken.None);
                Assert.That(ok, Is.True, "Real PyAvMvVideoEncoder failed to produce MP4.");
                Assert.That(File.Exists(outMp4), Is.True);
                Assert.That(new FileInfo(outMp4).Length, Is.GreaterThan(500));
            }

            // 2. Real UdpWebcamPoseProvider -> webcam_pose_streamer.py --source synthetic
            MiyukiUnityBridge bridge = CreateBridgeWithDirectors(out _, out _, out _);
            using (var realWebcam = new UdpWebcamPoseProvider())
            using (var svc = new WebcamPoseMirrorService(bridge, realWebcam))
            {
                svc.MirrorFlip = true;
                Assert.That(svc.StartMirror("synthetic", 30), Is.True, realWebcam.LastError);

                var deadline = DateTime.UtcNow.AddSeconds(18);
                while (svc.MirrorState.FramesReceived < 3 && DateTime.UtcNow < deadline)
                {
                    await Task.Delay(50);
                }
                Assert.That(svc.MirrorState.FramesReceived, Is.GreaterThanOrEqualTo(3), $"Expected UDP pose frames, err={realWebcam.LastError}");
                Assert.That(svc.IsLivePoseOverrideActive, Is.True);
                Assert.That(svc.TrySampleLivePose(out LivePoseFrame live), Is.True);
                Assert.That(live.BoneLocalRotations.ContainsKey(HumanBodyBones.LeftUpperArm), Is.True);
                svc.StopMirror();
                Assert.That(svc.IsMirrorEnabled, Is.False);
            }
        }

        [Test]
        public void NightBalcony_StageToggleAndThreePresetToggleInvariant()
        {
            CreateBridgeWithDirectors(out _, out MiyukiDanceController danceCtrl, out MiyukiBackdropController backdrop);

            backdrop.SetPreset("Cozy Study Desk");
            backdrop.TogglePreset();
            Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.AnimeRoom));
            backdrop.TogglePreset();
            Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.StudioStage));
            backdrop.TogglePreset();
            Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));

            danceCtrl.SetStageMode(DanceStageMode.NightBalcony);
            danceCtrl.EnterDanceMode(autoPlayMusic: false);
            Assert.That(backdrop.NightBalconyRoot.activeSelf, Is.True);
            danceCtrl.ExitDanceMode();
            Assert.That(backdrop.NightBalconyRoot.activeSelf, Is.False);
        }

        [Test]
        public void WebcamPoseMirrorService_Round3PreservesExternalRoutineSmoothsPoseAndLoopWraps()
        {
            MiyukiUnityBridge bridge = CreateBridgeWithDirectors(out _, out MiyukiDanceController danceCtrl, out _);
            var provider = new MockWebcamPoseProvider();
            var bus = new CompanionEventBus();
            var clock = new FakeClock();
            var service = new WebcamPoseMirrorService(bridge, provider, bus, clock);

            try
            {
                // 1. IsBuiltInRoutineId distinguishes built-in vs external custom choreography
                Assert.That(MiyukiDanceController.IsBuiltInRoutineId(MiyukiDanceController.CrystalIdolStepId), Is.True);
                Assert.That(MiyukiDanceController.IsBuiltInRoutineId("custom_external_vrma"), Is.False);

                // Discover and select a custom .choreo.json external routine
                string dancesDir = Path.Combine(_tempDir, "dances");
                Directory.CreateDirectory(dancesDir);
                string choreoPath = Path.Combine(dancesDir, "idol_custom.choreo.json");
                File.WriteAllText(choreoPath,
                    "{\"id\":\"idol_custom_r3\",\"name\":\"Idol Custom\",\"bpm\":120,\"beats\":[{\"beat\":0,\"move\":\"WaveRight\"},{\"beat\":4,\"move\":\"IdolPose\"}]}");
                danceCtrl.SetDancesFolderOverride(dancesDir);
                var discovered = danceCtrl.DiscoveredExternalDances;
                Assert.That(discovered.Count, Is.EqualTo(1));

                danceCtrl.EnterDanceMode(discovered[0].Id, autoPlayMusic: false);
                string activeExternalId = danceCtrl.ActiveRoutineId;
                Assert.That(MiyukiDanceController.IsBuiltInRoutineId(activeExternalId), Is.False,
                    $"Expected external routine id, got '{activeExternalId}'.");

                // StartPractice with null routineId MUST preserve the active external routine instead of reverting to Crystal Idol
                service.StartPractice(routineId: null, tempoScale: 0.75f, loopStartSec: 1.0f, loopEndSec: 2.0f);
                Assert.That(danceCtrl.ActiveRoutineId, Is.EqualTo(activeExternalId));

                // Advance through count-in and verify A-B loop wraps smoothly inside [1.0, 2.0)
                int guard = 0;
                while (service.PracticeState.IsCountIn && guard++ < 80) service.Tick(0.09f);
                Assert.That(service.PracticeState.IsCountIn, Is.False);
                for (int i = 0; i < 20; i++) service.Tick(0.09f);
                Assert.That(service.PracticeState.CurrentTimeSec, Is.GreaterThanOrEqualTo(1.0f));
                Assert.That(service.PracticeState.CurrentTimeSec, Is.LessThan(2.0f));
                Assert.That(danceCtrl.TrackElapsedSeconds, Is.GreaterThanOrEqualTo(1.0f).And.LessThan(2.0f));

                // 2. Velocity-adaptive One-Euro/SLERP temporal smoothing snaps frame 1, smooths frame 2, and resets on MirrorFlip
                Assert.That(service.StartMirror("synthetic", 30), Is.True);
                service.MirrorFlip = false;

                var frame1 = new LivePoseFrame
                {
                    TimestampMs = 1000,
                    HipsOffset = new Vector3(0.02f, 0f, 0f)
                };
                Quaternion q20 = Quaternion.Euler(20f, 0f, 0f);
                frame1.BoneLocalRotations[HumanBodyBones.LeftUpperArm] = q20;
                provider.PushFrame(frame1);
                Assert.That(service.TrySampleLivePose(out LivePoseFrame sampled1), Is.True);
                Assert.That(Quaternion.Angle(sampled1.BoneLocalRotations[HumanBodyBones.LeftUpperArm], q20), Is.LessThan(0.5f));

                var frame2 = new LivePoseFrame
                {
                    TimestampMs = 1033,
                    HipsOffset = new Vector3(0.10f, 0f, 0f)
                };
                Quaternion q80 = Quaternion.Euler(80f, 0f, 0f);
                frame2.BoneLocalRotations[HumanBodyBones.LeftUpperArm] = q80;
                provider.PushFrame(frame2);
                Assert.That(service.TrySampleLivePose(out LivePoseFrame sampled2), Is.True);
                float angleFromQ20 = Quaternion.Angle(sampled2.BoneLocalRotations[HumanBodyBones.LeftUpperArm], q20);
                float angleFromQ80 = Quaternion.Angle(sampled2.BoneLocalRotations[HumanBodyBones.LeftUpperArm], q80);
                Assert.That(angleFromQ20, Is.GreaterThan(2f), "Smoothed pose must move toward new target.");
                Assert.That(angleFromQ80, Is.GreaterThan(2f), "Smoothed pose must damp single-frame jitter instead of snapping.");

                // Toggling MirrorFlip resets smoothing state cleanly so limbs swap without smear
                service.MirrorFlip = true;
                Assert.That(service.TrySampleLivePose(out LivePoseFrame mirrored), Is.True);
                Assert.That(mirrored.BoneLocalRotations.ContainsKey(HumanBodyBones.RightUpperArm), Is.True);
            }
            finally
            {
                service.Dispose();
            }
        }

        [Test]
        public void Round4Cinema_CatmullRomContinuityBokehSaveRestoreAsmrLockAndPhotoUi_Verify()
        {
            // 1. Centripetal Catmull-Rom spline C1 continuity, exact endpoints, arc-length uniform speed, coincident safety
            var pts = new[]
            {
                new Vector3(-1.5f, 1.2f, 2.4f),
                new Vector3(-0.5f, 1.5f, 2.0f),
                new Vector3( 0.6f, 1.3f, 2.1f),
                new Vector3( 1.6f, 1.6f, 2.5f)
            };
            Vector3 pStart = MiyukiCameraSplineEvaluator.EvaluateArcLength(pts, 0f);
            Vector3 pEnd = MiyukiCameraSplineEvaluator.EvaluateArcLength(pts, 1f);
            Assert.That(Vector3.Distance(pStart, pts[0]), Is.LessThan(1e-3f));
            Assert.That(Vector3.Distance(pEnd, pts[pts.Length - 1]), Is.LessThan(1e-3f));

            // C1 continuity across interior segment boundary
            var sBefore = MiyukiCameraSplineEvaluator.EvaluateArcLengthWithTangent(pts, 0.332f);
            var sAfter = MiyukiCameraSplineEvaluator.EvaluateArcLengthWithTangent(pts, 0.335f);
            Assert.That(Vector3.Dot(sBefore.Tangent, sAfter.Tangent), Is.GreaterThan(0.995f),
                "Centripetal Catmull-Rom spline must maintain C1 tangent continuity across interior knots.");

            // Constant speed via arc-length parameterization
            float minStep = float.MaxValue;
            float maxStep = 0f;
            Vector3 prevP = MiyukiCameraSplineEvaluator.EvaluateArcLength(pts, 0f, samplesPerSegment: 32);
            for (int i = 1; i <= 20; i++)
            {
                Vector3 curP = MiyukiCameraSplineEvaluator.EvaluateArcLength(pts, i / 20f, samplesPerSegment: 32);
                float d = Vector3.Distance(prevP, curP);
                if (d < minStep) minStep = d;
                if (d > maxStep) maxStep = d;
                prevP = curP;
            }
            Assert.That(maxStep / Mathf.Max(1e-5f, minStep), Is.LessThan(1.15f),
                "Arc-length parameterization must maintain nearly constant camera speed.");

            // Coincident control points produce finite values (no NaN)
            Vector3 deg = MiyukiCameraSplineEvaluator.EvaluateArcLength4(Vector3.one, Vector3.one, Vector3.one, Vector3.one, 0.5f);
            Assert.That(float.IsFinite(deg.x) && float.IsFinite(deg.y) && float.IsFinite(deg.z), Is.True);

            // 2. Optical Bokeh DoF save/restore + critically-damped eye autofocus + ASMR Gaussian lock
            MiyukiUnityBridge bridge = CreateBridgeWithDirectors(out MiyukiCameraDirector camDir, out _, out _);
            var volGo = new GameObject("Round4BokehVol");
            _created.Add(volGo);
            var vol = volGo.AddComponent<UnityEngine.Rendering.Volume>();
            var profile = ScriptableObject.CreateInstance<UnityEngine.Rendering.VolumeProfile>();
            _created.Add(profile);
            var dof = profile.Add<UnityEngine.Rendering.Universal.DepthOfField>(overrides: true);
            dof.active = false;
            dof.mode.Override(UnityEngine.Rendering.Universal.DepthOfFieldMode.Off);
            dof.gaussianStart.Override(4.2f);
            dof.gaussianEnd.Override(11.5f);
            dof.focusDistance.Override(5.0f);
            dof.aperture.Override(5.6f);
            dof.focalLength.Override(50f);
            vol.sharedProfile = profile;
            camDir.ConfigureReferences(camDir.GetComponent<Camera>() ?? Camera.main, vol, null);

            // Start from CozyStudyDesk FrontSeated (Off) -> enable Optical Bokeh f/1.8 75mm -> restore Off
            camDir.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
            Assert.That(dof.active, Is.False);

            camDir.SetBokehDofOverride(autoFocusEye: true, manualFocusDistanceMeters: 2.0f, apertureFStop: 1.8f, focalLengthMm: 75f, immediate: true);
            Assert.That(camDir.IsOpticalBokehActive, Is.True);
            Assert.That(dof.active, Is.True);
            Assert.That(dof.mode.value, Is.EqualTo(UnityEngine.Rendering.Universal.DepthOfFieldMode.Bokeh));
            Assert.That(dof.aperture.value, Is.EqualTo(1.8f).Within(1e-3f));
            Assert.That(dof.focalLength.value, Is.EqualTo(75f).Within(1e-3f));

            // Stepping a stationary camera still updates critically-damped focus distance smoothly
            camDir.SetBokehDofOverride(autoFocusEye: false, manualFocusDistanceMeters: 4.5f, apertureFStop: 2.2f, focalLengthMm: 65f, immediate: false);
            float beforeStep = camDir.CurrentBokehFocusDistance;
            for (int i = 0; i < 8; i++) camDir.Step(0.05f);
            Assert.That(camDir.CurrentBokehFocusDistance, Is.GreaterThan(beforeStep + 0.5f));

            // Clear restores ALL saved DoF fields (including prior Off mode & original Bokeh defaults)
            camDir.ClearBokehDofOverride();
            Assert.That(camDir.IsOpticalBokehActive, Is.False);
            Assert.That(dof.active, Is.False);
            Assert.That(dof.mode.value, Is.EqualTo(UnityEngine.Rendering.Universal.DepthOfFieldMode.Off));
            Assert.That(dof.aperture.value, Is.EqualTo(5.6f).Within(1e-3f));
            Assert.That(dof.focalLength.value, Is.EqualTo(50f).Within(1e-3f));

            // Option 1 ASMR Head-Rest preserves Gaussian DoF and blocks Bokeh override
            camDir.SetView(CameraViewAngle.DeskHeadRestAsmr, "upper", immediate: true);
            Assert.That(dof.active, Is.True);
            Assert.That(dof.mode.value, Is.EqualTo(UnityEngine.Rendering.Universal.DepthOfFieldMode.Gaussian));
            camDir.SetBokehDofOverride(autoFocusEye: true, manualFocusDistanceMeters: 1.0f, apertureFStop: 1.8f, focalLengthMm: 85f, immediate: true);
            Assert.That(dof.mode.value, Is.EqualTo(UnityEngine.Rendering.Universal.DepthOfFieldMode.Gaussian),
                "DeskHeadRestAsmr must keep Gaussian DoF and never be hijacked by Bokeh.");

            // 3. PhotoModeDiaryService Bokeh controls + Photo UI sub-panel switch
            camDir.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            using var photoSvc = new PhotoModeDiaryService(bridge, repo, null, bus, clock);
            photoSvc.SetBokehDofEnabled(true);
            photoSvc.SetBokehParameters(1.8f, 2.2f, 80f);
            Assert.That(photoSvc.IsBokehDofEnabled, Is.True);
            Assert.That(dof.mode.value, Is.EqualTo(UnityEngine.Rendering.Universal.DepthOfFieldMode.Bokeh));
            Assert.That(dof.aperture.value, Is.EqualTo(1.8f).Within(1e-3f));
            photoSvc.ResetBokehDof();
            Assert.That(photoSvc.IsBokehDofEnabled, Is.False);
            Assert.That(dof.active, Is.False);
        }

        [Test]
        public void Upgrade3_KpopMvCameraSystem_PresetsHardCutsOneTakeSpinGuardAndBokeh_WorkCleanly()
        {
            // 1. Shared 6-shot curved spline MV camera, constant-radius orbit, Z-clearance guard, beat FOV punch & roll reset
            Assert.That(MiyukiCameraDirector.BuiltInMvShotCount, Is.EqualTo(6));
            for (int shot = 0; shot < MiyukiCameraDirector.BuiltInMvShotCount; shot++)
            {
                MiyukiCameraDirector.ComputeBuiltInMvShot(
                    shot, 0.5f, Vector3.zero, 0f,
                    out Vector3 pos, out Vector3 tgt, out float fov, 0f, out float roll, beatPulse01: 0f);
                Assert.That(float.IsFinite(pos.x) && float.IsFinite(pos.y) && float.IsFinite(pos.z), Is.True, $"Shot {shot} pos NaN.");
                Assert.That(float.IsFinite(tgt.x) && float.IsFinite(tgt.y) && float.IsFinite(tgt.z), Is.True, $"Shot {shot} tgt NaN.");
                Assert.That(fov, Is.InRange(18f, 45f));
                Assert.That(Mathf.Abs(roll), Is.LessThanOrEqualTo(5f));
            }

            // Shot 2 constant-radius sweeping orbit maintains nearly uniform radial distance across phase 0 -> 0.5 -> 1
            MiyukiCameraDirector.ComputeBuiltInMvShot(2, 0.0f, Vector3.zero, 0f, out Vector3 orb0, out _, out _);
            MiyukiCameraDirector.ComputeBuiltInMvShot(2, 0.5f, Vector3.zero, 0f, out Vector3 orb5, out _, out _);
            MiyukiCameraDirector.ComputeBuiltInMvShot(2, 1.0f, Vector3.zero, 0f, out Vector3 orb1, out _, out _);
            float r0 = new Vector2(orb0.x, orb0.z).magnitude;
            float r5 = new Vector2(orb5.x, orb5.z).magnitude;
            float r1 = new Vector2(orb1.x, orb1.z).magnitude;
            Assert.That(Mathf.Abs(r5 - r0), Is.LessThan(0.15f), "Shot 2 orbit must follow curved arc, not flat chord.");
            Assert.That(Mathf.Abs(r1 - r0), Is.LessThan(0.15f));

            // Shot 3 Z-clearance guard prevents forward dance steps from clipping into close-up lens
            MiyukiCameraDirector.ComputeBuiltInMvShot(3, 0.5f, new Vector3(0f, 0.9f, 0.55f), 0f, out Vector3 closePos, out _, out _);
            Assert.That(closePos.z - 0.55f, Is.GreaterThanOrEqualTo(1.80f), "Close-up lens must maintain safe Z clearance.");

            // Beat-pulse focal punch narrows FOV cleanly on strong downbeat
            MiyukiCameraDirector.ComputeBuiltInMvShot(1, 0.5f, Vector3.zero, 0f, out _, out _, out float fovIdle, 0f, out _, beatPulse01: 0f);
            MiyukiCameraDirector.ComputeBuiltInMvShot(1, 0.5f, Vector3.zero, 0f, out _, out _, out float fovHit, 0f, out _, beatPulse01: 1f);
            Assert.That(fovIdle - fovHit, Is.InRange(0.75f, 1.50f));

            // 2. Spin-safe close-up guard, style cycling & clean Dutch roll reset on MiyukiCameraDirector
            MiyukiUnityBridge bridge = CreateBridgeWithDirectors(out MiyukiCameraDirector camDir, out MiyukiDanceController danceCtrl, out _);
            var volGo = new GameObject("Upgrade3BokehVol");
            _created.Add(volGo);
            var vol = volGo.AddComponent<UnityEngine.Rendering.Volume>();
            var profile = ScriptableObject.CreateInstance<UnityEngine.Rendering.VolumeProfile>();
            _created.Add(profile);
            var dof = profile.Add<UnityEngine.Rendering.Universal.DepthOfField>(overrides: true);
            dof.active = false;
            dof.mode.Override(UnityEngine.Rendering.Universal.DepthOfFieldMode.Off);
            vol.sharedProfile = profile;
            Camera cam = bridge.MainCamera;
            camDir.ConfigureReferences(cam, vol, null);

            Assert.That(camDir.MvCameraStyle, Is.EqualTo(DanceMvCameraStyle.KpopChoreoBroadcast));
            Assert.That(camDir.CycleMvCameraStyle(), Is.EqualTo(DanceMvCameraStyle.StudioChoomOneTake));
            Assert.That(camDir.CycleMvCameraStyle(), Is.EqualTo(DanceMvCameraStyle.FixedFullStage));
            Assert.That(camDir.CycleMvCameraStyle(), Is.EqualTo(DanceMvCameraStyle.KpopChoreoBroadcast));

            camDir.SetDanceMode(true, immediate: true);
            camDir.SetDynamicMvCamera(true);
            camDir.PreviewMvShot(2, 0.5f, Vector3.zero);
            Assert.That(camDir.CurrentMvShotIndex, Is.EqualTo(2));
            // Advance 4.05s while Miyuki's back is turned (focusForward.z = -1) -> must skip Shot 3 close-up to Shot 4 crane
            for (int i = 0; i < 45; i++)
            {
                camDir.StepDanceCamera(0.1f, i * 0.1f, 0.1f, Vector3.zero, null, new Vector3(0f, 0f, -1f));
            }
            Assert.That(camDir.CurrentMvShotIndex, Is.EqualTo(4), "Spin-safe guard must skip back-of-head close-up to Diagonal Crane.");

            // Disabling MV cam or exiting dance resets Dutch roll back to 0 deg
            camDir.PreviewMvShot(1, 0.25f, Vector3.zero);
            Assert.That(Mathf.Abs(camDir.GoalRollDeg), Is.GreaterThan(0.5f));
            camDir.SetDynamicMvCamera(false);
            Assert.That(camDir.GoalRollDeg, Is.EqualTo(0f).Within(1e-4f));
            camDir.SetDanceMode(false, immediate: true);
            Assert.That(camDir.CurrentRollDeg, Is.EqualTo(0f).Within(1e-4f));

            // 3. StudioChoomOneTake continuous glide produces finite, smooth camera motion without teleport cuts (even across audio loop wraps!)
            camDir.SetDanceMode(true, immediate: true);
            camDir.SetDynamicMvCamera(true);
            camDir.SetMvCameraStyle(DanceMvCameraStyle.StudioChoomOneTake);
            Vector3 prevOneTake = Vector3.zero;
            for (int f = 0; f < 30; f++)
            {
                float wrappedClock = f < 20 ? (19.0f + f * 0.05f) : ((f - 20) * 0.05f);
                camDir.StepDanceCamera(0.05f, wrappedClock, 0.3f, Vector3.zero, null, Vector3.forward);
                if (f > 2)
                {
                    float jump = Vector3.Distance(prevOneTake, cam.transform.position);
                    Assert.That(jump, Is.LessThan(0.35f), $"One-Take Steadicam should glide continuously across loop wraps without hard cuts (jump={jump:F3}m at f={f}).");
                }
                prevOneTake = cam.transform.position;
            }
            camDir.SetDanceMode(false, immediate: true);

            // 4. MusicVideoDirectorService: 5 presets (including KpopChoreo & StudioChoom), live hard-cut vs continuous glide, Bokeh & DoF restore
            var bus = new CompanionEventBus();
            var mixer = new MiyukiSoundscapeMixer(Path.Combine(_tempDir, "music_u3"));
            mixer.Initialize(new CompanionContext(new FakeClock(), bus, bridge));
            var mv = new MusicVideoDirectorService(bridge, mixer, bus, new MockMvVideoEncoder());
            try
            {
                Assert.That(mv.Presets.Count, Is.EqualTo(5));
                mv.StartDirector("KpopChoreo", startSoloDanceIfInactive: true);
                Assert.That(mv.ActivePreset.PresetId, Is.EqualTo("KpopChoreo"));
                Assert.That(mv.ActivePreset.ContinuousGlide, Is.False);
                Assert.That(mv.ActivePreset.BeatPunchFovDeg, Is.GreaterThan(0.5f));

                // Beat 0 = WideFormation, Beat 4 = FootworkGlide (live hard cut must snap camera immediately, not lag at WideFormation!)
                mv.EvaluateShotAtBeat(0.5f, immediate: true);
                Vector3 widePos = cam.transform.position;
                mv.EvaluateShotAtBeat(4.1f, immediate: false);
                Assert.That(mv.CurrentShot, Is.EqualTo(MvShotStyle.FootworkGlide));
                Assert.That(Vector3.Distance(cam.transform.position, widePos), Is.GreaterThan(0.5f),
                    "Live K-Pop Choreo beat cut must snap camera cleanly on the beat instead of gliding slowly from WideFormation.");
                Assert.That(camDir.IsOpticalBokehActive, Is.True, "FootworkGlide should engage Optical Bokeh Eye-AF.");

                // Beat 12 = FormationDiagonal
                mv.EvaluateShotAtBeat(12.2f, immediate: false);
                Assert.That(mv.CurrentShot, Is.EqualTo(MvShotStyle.FormationDiagonal));

                // StudioChoom One-Take preset uses ContinuousGlide = true and C-infinity continuous trajectory across EVERY beat boundary (even immediate=true for offline MP4 export!)
                mv.SelectPreset("StudioChoom");
                Assert.That(mv.ActivePreset.ContinuousGlide, Is.True);
                mv.EvaluateShotAtBeat(1.0f, immediate: true);
                Assert.That(mv.CurrentShot, Is.EqualTo(MvShotStyle.OneTakeSteadicam));
                Assert.That(camDir.IsOpticalBokehActive, Is.True);

                float[] boundaryPairs = { 7.95f, 8.05f, 15.95f, 16.05f, 23.95f, 24.05f };
                for (int k = 0; k < boundaryPairs.Length; k += 2)
                {
                    mv.EvaluateShotAtBeat(boundaryPairs[k], immediate: true);
                    Vector3 pBefore = cam.transform.position;
                    mv.EvaluateShotAtBeat(boundaryPairs[k + 1], immediate: true);
                    Vector3 pAfter = cam.transform.position;
                    float boundaryJump = Vector3.Distance(pBefore, pAfter);
                    Assert.That(boundaryJump, Is.LessThan(0.25f),
                        $"StudioChoom One-Take must never teleport across beat {boundaryPairs[k]:F2}->{boundaryPairs[k + 1]:F2} (jump={boundaryJump:F3}m).");
                    Assert.That(mv.CurrentShot, Is.EqualTo(MvShotStyle.OneTakeSteadicam));
                    Assert.That(camDir.IsOpticalBokehActive, Is.True, "StudioChoom One-Take must keep Optical Bokeh continuously active.");
                }

                mv.StopDirector();
                Assert.That(camDir.IsOpticalBokehActive, Is.False);
                Assert.That(dof.active, Is.False, "Stopping MV Director must cleanly restore prior Off DoF state.");
            }
            finally
            {
                mv.Dispose();
                mixer.Dispose();
            }
        }
    }
}
