using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopU16CinemaMvPhoto2Tests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiU16Edit_" + Guid.NewGuid().ToString("N"));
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

        private sealed class FakeVramLease : IVramLease
        {
            public string LeaseId { get; } = Guid.NewGuid().ToString("N");
            public VramSlotKind SlotKind => VramSlotKind.TransientBurst;
            public string OwnerTag { get; }
            public string ModelId => string.Empty;
            public float EstimatedGb { get; }
            public VramLeasePriority Priority { get; }
            public bool WasPrefixCacheHit => false;
            public bool WasReloadedFromHostRam => false;
            public bool IsReleased { get; private set; }
            public bool WasDisposed { get; private set; }

            public FakeVramLease(string ownerTag, float gb, VramLeasePriority priority)
            {
                OwnerTag = ownerTag;
                EstimatedGb = gb;
                Priority = priority;
            }

            public void Release()
            {
                IsReleased = true;
            }

            public void Dispose()
            {
                IsReleased = true;
                WasDisposed = true;
            }
        }

        private sealed class RecordingVramScheduler : IGpuVramBudgetScheduler
        {
            public int AcquireCount { get; private set; }
            public string LastPurpose { get; private set; }
            public FakeVramLease LastLease { get; private set; }

            public VramProfileKind ConfiguredProfile => VramProfileKind.Desktop12Gb;
            public VramProfileSpec ActiveProfile => VramProfileCatalog.Desktop12Gb;
            public bool PromptPrefixCacheEnabled { get; set; }

            public void ConfigureProfile(VramProfileKind profile, int detectedSystemVramMb = 0) { }

            public Task<IVramLease> AcquireSlot2BrainAsync(
                string ownerTag,
                VramLeasePriority priority,
                string modelId = null,
                string personaCacheSlotId = "chat",
                string stablePrefixKey = null,
                float estimatedGb = 0f,
                CancellationToken ct = default)
            {
                return Task.FromResult<IVramLease>(new FakeVramLease(ownerTag, estimatedGb, priority));
            }

            public Task<IVramLease> AcquireSlot3BurstAsync(
                string ownerTag,
                float estimatedGb = 0f,
                VramLeasePriority priority = VramLeasePriority.High,
                CancellationToken ct = default)
            {
                AcquireCount++;
                LastPurpose = ownerTag;
                LastLease = new FakeVramLease(ownerTag, estimatedGb, priority);
                return Task.FromResult<IVramLease>(LastLease);
            }

            public Task<bool> UnloadSlot2BrainAsync(string reason = "Manual unload", CancellationToken ct = default) => Task.FromResult(true);
            public void RegisterSlot2UnloadHandler(Func<string, CancellationToken, Task<bool>> unloadHandler) { }

            public VramBudgetSnapshot GetSnapshot() => new VramBudgetSnapshot(
                VramProfileKind.Desktop12Gb,
                VramProfileCatalog.Desktop12Gb,
                new VramSlotOccupancy(VramSlotKind.RenderReserve, true, "URP", "", 2.4f),
                new VramSlotOccupancy(VramSlotKind.UnifiedBrain, false, "", "", 0f),
                new VramSlotOccupancy(VramSlotKind.TransientBurst, false, "", "", 0f),
                0, 0, false, 0, 0, 0, 0, "ok");

            public void Dispose() { }
        }

        private sealed class RecordingHdrEncoder : IHdrMvVideoEncoder
        {
            public bool HdrMethodCalled { get; private set; }
            public MvExportOptions LastOptions { get; private set; }
            public int EncodedFrames { get; private set; }
            public int LastFrameBytes { get; private set; }
            public bool ShouldSucceed { get; set; } = true;

            public Task<bool> EncodeRgb24StreamAsync(
                string outputMp4Path, int width, int height, float fps, string audioWavPath,
                Func<int, CancellationToken, byte[]> frameProvider, int totalFrames,
                Action<int, int> onFrameEncoded, CancellationToken ct)
            {
                return EncodeStreamWithOptionsAsync(
                    outputMp4Path,
                    new MvExportOptions { width = width, height = height, fps = fps, codec = MvCodecChoice.H264, hdr10Pq = false },
                    audioWavPath, frameProvider, totalFrames, onFrameEncoded, ct);
            }

            public Task<bool> EncodeStreamWithOptionsAsync(
                string outputMp4Path, MvExportOptions options, string audioWavPath,
                Func<int, CancellationToken, byte[]> frameProvider, int totalFrames,
                Action<int, int> onFrameEncoded, CancellationToken ct)
            {
                HdrMethodCalled = true;
                LastOptions = options;
                EncodedFrames = 0;
                for (int i = 0; i < totalFrames; i++)
                {
                    byte[] frame = frameProvider(i, ct);
                    LastFrameBytes = frame != null ? frame.Length : 0;
                    EncodedFrames++;
                    onFrameEncoded?.Invoke(i + 1, totalFrames);
                }
                if (ShouldSucceed) File.WriteAllBytes(outputMp4Path, new byte[] { 0x00, 0x00, 0x00, 0x18, 0x66, 0x74, 0x79, 0x70 });
                return Task.FromResult(ShouldSucceed);
            }

            public void CancelActiveProcess() { }
            public void Dispose() { }
        }

        [Test]
        public void TimelineEvaluator_HardCutSpline_ActiveCues_PqRgb48Le_Mertens_AndAspectCrops_MatchGoldenVectors()
        {
            // 1. Centripetal Catmull-Rom + hard-cut split at beat 8.0
            var kfs = new List<CinemaCameraKeyframe>
            {
                new CinemaCameraKeyframe { keyframeId = "kf0", beat = 0f, position = new Vector3(0f, 1.35f, 3.2f), target = new Vector3(0f, 0.95f, 0f), fov = 34f, rollDeg = 0f, aperture = 4.0f, focusDistance = 3.2f, focalLength = 50f, bokehEnabled = false, autoFocusEye = true, hardCut = false },
                new CinemaCameraKeyframe { keyframeId = "kf1", beat = 4f, position = new Vector3(1.8f, 1.55f, 2.4f), target = new Vector3(0f, 1.02f, 0f), fov = 30f, rollDeg = 3.5f, aperture = 2.8f, focusDistance = 2.5f, focalLength = 55f, bokehEnabled = true, autoFocusEye = true, hardCut = false },
                new CinemaCameraKeyframe { keyframeId = "kf2", beat = 8f, position = new Vector3(-1.2f, 1.45f, 2.2f), target = new Vector3(0f, 1.05f, 0f), fov = 26f, rollDeg = -2.5f, aperture = 2.2f, focusDistance = 2.2f, focalLength = 65f, bokehEnabled = true, autoFocusEye = true, hardCut = false },
                new CinemaCameraKeyframe { keyframeId = "kf3", beat = 8f, position = new Vector3(0.15f, 1.28f, 1.05f), target = new Vector3(0f, 1.24f, 0f), fov = 22f, rollDeg = 1.5f, aperture = 1.8f, focusDistance = 1.05f, focalLength = 85f, bokehEnabled = true, autoFocusEye = true, hardCut = true },
                new CinemaCameraKeyframe { keyframeId = "kf4", beat = 12f, position = new Vector3(-0.25f, 1.32f, 1.35f), target = new Vector3(0f, 1.22f, 0f), fov = 25f, rollDeg = -1.0f, aperture = 2.4f, focusDistance = 1.35f, focalLength = 75f, bokehEnabled = true, autoFocusEye = true, hardCut = false }
            };

            CinemaCameraSample s0 = MiyukiCinemaTimelineEvaluator.EvaluateCamera(kfs, 0f);
            Assert.That(s0.Position.z, Is.EqualTo(3.2f).Within(1e-4f));
            Assert.That(s0.ShotChainIndex, Is.EqualTo(0));

            CinemaCameraSample sBefore = MiyukiCinemaTimelineEvaluator.EvaluateCamera(kfs, 7.95f);
            CinemaCameraSample sAtCut = MiyukiCinemaTimelineEvaluator.EvaluateCamera(kfs, 8.0f);
            CinemaCameraSample sAfter = MiyukiCinemaTimelineEvaluator.EvaluateCamera(kfs, 10.0f);

            Assert.That(sBefore.ShotChainIndex, Is.EqualTo(0));
            Assert.That(sBefore.Position.x, Is.LessThan(-1.0f));
            Assert.That(sAtCut.ShotChainIndex, Is.EqualTo(1));
            Assert.That(sAtCut.IsHardCutEntry, Is.True);
            Assert.That(sAtCut.Position.x, Is.EqualTo(0.15f).Within(1e-4f));
            Assert.That(sAtCut.Fov, Is.EqualTo(22f).Within(1e-4f));
            Assert.That(sAfter.ShotChainIndex, Is.EqualTo(1));
            Assert.That(sAfter.Position.x, Is.EqualTo(-0.05f).Within(1e-4f));
            Assert.That(sAfter.Fov, Is.EqualTo(23.5f).Within(1e-4f));

            // 2. Active mid-song cues (persistent + finite duration expiry)
            var cues = new List<CinemaCueEvent>
            {
                new CinemaCueEvent { cueId = "c1", beat = 0f, durationBeats = 0f, kind = CinemaCueKind.Stage, payload = "Neon Idol Stage" },
                new CinemaCueEvent { cueId = "c2", beat = 4f, durationBeats = 0f, kind = CinemaCueKind.Wardrobe, payload = "CyberIdol" },
                new CinemaCueEvent { cueId = "c3", beat = 4f, durationBeats = 2f, kind = CinemaCueKind.SparkleBurst, payload = "burst" },
                new CinemaCueEvent { cueId = "c4", beat = 8f, durationBeats = 4f, kind = CinemaCueKind.Expression, payload = "wink" }
            };
            var active5 = MiyukiCinemaTimelineEvaluator.EvaluateActiveCues(cues, 5f);
            Assert.That(active5.ContainsKey(CinemaCueKind.SparkleBurst), Is.True);
            Assert.That(active5[CinemaCueKind.Wardrobe].payload, Is.EqualTo("CyberIdol"));
            var active65 = MiyukiCinemaTimelineEvaluator.EvaluateActiveCues(cues, 6.5f);
            Assert.That(active65.ContainsKey(CinemaCueKind.SparkleBurst), Is.False);
            var active9 = MiyukiCinemaTimelineEvaluator.EvaluateActiveCues(cues, 9f);
            Assert.That(active9[CinemaCueKind.Expression].payload, Is.EqualTo("wink"));
            var active125 = MiyukiCinemaTimelineEvaluator.EvaluateActiveCues(cues, 12.5f);
            Assert.That(active125.ContainsKey(CinemaCueKind.Expression), Is.False);

            // 3. Rec.709 linear -> Rec.2020 linear -> ST.2084 PQ (203 nits diffuse white & 10000 nits ceiling)
            BridgeCleanCaptureHelper.LinearRec709ToPq16(Color.black, 203f, out ushort r0, out ushort g0, out ushort b0);
            Assert.That(r0 == 0 && g0 == 0 && b0 == 0, Is.True);

            BridgeCleanCaptureHelper.LinearRec709ToPq16(Color.white, 203f, out ushort rw, out ushort gw, out ushort bw);
            Assert.That(rw, Is.InRange(37950, 38150));
            Assert.That(gw, Is.EqualTo(rw).Within(1));
            Assert.That(bw, Is.EqualTo(rw).Within(1));

            BridgeCleanCaptureHelper.LinearRec709ToPq16(new Color(49.261084f, 49.261084f, 49.261084f, 1f), 203f, out ushort rMax, out ushort gMax, out ushort bMax);
            Assert.That(rMax, Is.EqualTo(65535));
            Assert.That(gMax, Is.EqualTo(65535));
            Assert.That(bMax, Is.EqualTo(65535));

            byte[] rgb48 = BridgeCleanCaptureHelper.EncodeLinearHdrToPqRgb48Le(new[] { Color.black, Color.white }, 2, 1, 203f);
            Assert.That(rgb48.Length, Is.EqualTo(12));
            Assert.That(rgb48[6] | (rgb48[7] << 8), Is.EqualTo(rw));

            // 4. Mertens 3-EV exposure bracket fusion lifts dark shadow & recovers blown highlight
            var evNeg = new[] { new Color(0.03f, 0.03f, 0.04f), new Color(0.18f, 0.18f, 0.18f), new Color(0.58f, 0.56f, 0.52f), new Color(0.35f, 0.08f, 0.30f) };
            var evZero = new[] { new Color(0.12f, 0.13f, 0.15f), new Color(0.50f, 0.50f, 0.50f), new Color(0.96f, 0.94f, 0.90f), new Color(0.75f, 0.20f, 0.65f) };
            var evPos = new[] { new Color(0.44f, 0.46f, 0.50f), new Color(0.88f, 0.88f, 0.88f), new Color(1.00f, 1.00f, 1.00f), new Color(1.00f, 0.52f, 0.95f) };
            Color[] fused = BridgeCleanCaptureHelper.FuseExposureBracketsMertens(new[] { evNeg, evZero, evPos }, 2, 2);
            Assert.That(fused.Length, Is.EqualTo(4));
            Assert.That(fused[0].r, Is.GreaterThan(evZero[0].r + 0.15f), "Shadow pixel must be lifted above EV0.");
            Assert.That(fused[2].r, Is.LessThan(evZero[2].r - 0.15f), "Highlight pixel must be recovered below EV0.");

            // 5. Aspect ratio center crops (16:9, 9:16, 1:1, 2.39:1) produce even centered dimensions
            RectInt r169 = MiyukiCinemaTimelineEvaluator.ComputeAspectCropRect(1920, 1080, PhotoAspectPreset.Ratio16x9);
            RectInt r916 = MiyukiCinemaTimelineEvaluator.ComputeAspectCropRect(1920, 1080, PhotoAspectPreset.Ratio9x16);
            RectInt r11 = MiyukiCinemaTimelineEvaluator.ComputeAspectCropRect(1920, 1080, PhotoAspectPreset.Ratio1x1);
            RectInt r239 = MiyukiCinemaTimelineEvaluator.ComputeAspectCropRect(1920, 1080, PhotoAspectPreset.Ratio239x1);
            Assert.That(r169.width == 1920 && r169.height == 1080, Is.True);
            Assert.That(r916.height == 1080 && (r916.width & 1) == 0 && r916.width < 620, Is.True);
            Assert.That(r11.width == 1080 && r11.height == 1080, Is.True);
            Assert.That(r239.width == 1920 && (r239.height & 1) == 0 && r239.height < 820, Is.True);
        }

        [Test]
        public void MusicVideoDirector_SidecarPersistence_Slot3VramLease_Hdr10Options_AndDtoLocks_Pass()
        {
            var vram = new RecordingVramScheduler();
            var enc = new RecordingHdrEncoder();
            using var svc = new MusicVideoDirectorService(
                bridge: null,
                soundscapeMixer: null,
                eventBus: null,
                videoEncoder: enc,
                vramScheduler: vram,
                storageRoot: _tempDir);

            // Convert preset -> editable timeline & persist to sidecar mv_cinema_timelines.json
            CinemaTimelineDocument tl = svc.ConvertActivePresetToTimeline(16f);
            Assert.That(tl.keyframes.Count, Is.GreaterThanOrEqualTo(4));
            svc.AddCueAtBeat(4f, CinemaCueKind.Wardrobe, "CyberIdol");
            Assert.That(File.Exists(Path.Combine(_tempDir, "mv_cinema_timelines.json")), Is.True);

            // Reload in fresh instance verifies sidecar persistence round-trip
            using var svc2 = new MusicVideoDirectorService(null, null, null, enc, vram, _tempDir);
            Assert.That(svc2.ActiveTimeline.cues.Any(c => c.kind == CinemaCueKind.Wardrobe && c.payload == "CyberIdol"), Is.True);

            // Export with 4K60 HDR10 options acquires & releases Slot-3 VRAM lease and streams rgb48le (w*h*6)
            int prevCapRate = Time.captureFramerate;
            string outMp4 = Path.Combine(_tempDir, "hdr10_test.mp4");
            var opts = new MvExportOptions
            {
                width = 320,
                height = 180,
                fps = 60f,
                codec = MvCodecChoice.Av1,
                hdr10Pq = true,
                durationOverrideSec = 0.2f,
                useCustomTimeline = true
            };
            MvExportProgress prog = svc2.ExportMusicVideoWithOptionsAsync(outMp4, opts).GetAwaiter().GetResult();
            Assert.That(prog.Succeeded, Is.True);
            Assert.That(enc.HdrMethodCalled, Is.True);
            Assert.That(enc.LastOptions.hdr10Pq, Is.True);
            Assert.That(enc.LastOptions.codec, Is.EqualTo(MvCodecChoice.Av1));
            Assert.That(enc.LastFrameBytes, Is.EqualTo(320 * 180 * 6));
            Assert.That(vram.AcquireCount, Is.EqualTo(1));
            Assert.That(vram.LastPurpose, Is.EqualTo("MusicVideoExport"));
            Assert.That(vram.LastLease.WasDisposed, Is.True, "Slot-3 VRAM lease MUST be disposed in finally.");
            Assert.That(Time.captureFramerate, Is.EqualTo(prevCapRate), "Time.captureFramerate MUST be restored in finally.");

            // Protected DTO instance-field-count locks intact
            const BindingFlags InstanceFields = BindingFlags.Public | BindingFlags.Instance;
            Assert.That(typeof(DesktopSettingsDto).GetFields(InstanceFields).Length, Is.EqualTo(82));
            Assert.That(typeof(PhotoDiaryEntrySummaryDto).GetFields(InstanceFields).Length, Is.EqualTo(10));
            Assert.That(typeof(PhotoWallStateDto).GetFields(InstanceFields).Length, Is.EqualTo(11));
        }
    }
}
