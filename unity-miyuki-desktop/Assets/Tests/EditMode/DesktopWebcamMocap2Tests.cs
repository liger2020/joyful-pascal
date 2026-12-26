using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    public class DesktopWebcamMocap2Tests
    {
        private sealed class FakePoseProvider : IWebcamPoseProvider
        {
            public bool IsRunning { get; private set; }
            public bool MirrorFlip { get; set; }
            public string LastError { get; set; } = string.Empty;
            public bool ShouldFailStart { get; set; }
            public event Action<LivePoseFrame> OnPoseFrameReceived;
            private LivePoseFrame _queued;

            public bool Start(string source = "0", int fps = 30, string recordNpzPath = null)
            {
                if (ShouldFailStart)
                {
                    LastError = "Simulated camera failure";
                    return false;
                }
                IsRunning = true;
                return true;
            }

            public void Stop()
            {
                IsRunning = false;
                _queued = null;
            }

            public void Push(LivePoseFrame frame)
            {
                _queued = frame;
                OnPoseFrameReceived?.Invoke(frame);
            }

            public bool TryDequeueLatestFrame(out LivePoseFrame frame)
            {
                frame = _queued;
                _queued = null;
                return frame != null;
            }

            public void Dispose() => Stop();
        }

        [Test]
        public void U5_GoldenVectors_MatchCanonicalArkit52AndMirrorPairs()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string goldenPath = Path.Combine(repoRoot, "tests", "golden", "u5_mocap_mirror_vectors.json");
            Assert.That(File.Exists(goldenPath), Is.True, $"Missing golden vector file: {goldenPath}");

            string raw = File.ReadAllText(goldenPath, Encoding.UTF8);
            Assert.That(MiniJson.TryDeserialize(raw, out object rootObj, out _, allowNonFiniteLiterals: false), Is.True);
            var root = rootObj as Dictionary<string, object>;
            Assert.That(root, Is.Not.Null);

            var arkitList = root["canonicalArkit52"] as List<object>;
            Assert.That(arkitList, Is.Not.Null);
            Assert.That(arkitList.Count, Is.EqualTo(52));
            Assert.That(Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames.Length, Is.EqualTo(52));
            for (int i = 0; i < 52; i++)
            {
                Assert.That(Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames[i], Is.EqualTo(arkitList[i] as string));
            }

            var mirrorPairs = root["arkit52MirrorPairs"] as List<object>;
            Assert.That(mirrorPairs, Is.Not.Null);
            Assert.That(Arkit52BlendShapeRemapper.Arkit52MirrorPairs.Length, Is.EqualTo(mirrorPairs.Count));
            for (int i = 0; i < mirrorPairs.Count; i++)
            {
                var pair = mirrorPairs[i] as List<object>;
                string l = pair[0] as string;
                string r = pair[1] as string;
                Assert.That(Arkit52BlendShapeRemapper.TryGetMirroredArkit52Key(l, out string ml), Is.True);
                Assert.That(ml, Is.EqualTo(r));
                Assert.That(Arkit52BlendShapeRemapper.TryGetMirroredArkit52Key(r, out string mr), Is.True);
                Assert.That(mr, Is.EqualTo(l));
            }
        }

        [Test]
        public void U5_UdpJsonParser_Parses47BonesAnd52Arkit_EnforcesTokenAndCeiling()
        {
            var sb = new StringBuilder();
            sb.Append("{\"type\":\"live_pose\",\"schemaVersion\":2,\"timestampMs\":123456,\"sessionToken\":\"secret_u5_token\",");
            sb.Append("\"hipsOffset\":[0.05,-0.02,0.01],\"stanceFeet\":{\"left\":true,\"right\":false},\"bones\":{");
            HumanBodyBones[] bones =
            {
                HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Neck, HumanBodyBones.Head,
                HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
                HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
                HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
                HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
                HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
                HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
                HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
                HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
                HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal,
                HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal,
                HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
                HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
                HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
                HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal
            };
            for (int i = 0; i < bones.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('"').Append(bones[i]).Append("\":[0,0,0.2588,0.9659]");
            }
            sb.Append("},\"expressions\":{\"blinkLeft\":0.8,\"blinkRight\":0.1,\"aa\":0.6,\"oh\":0.2},\"arkit52\":{");
            for (int i = 0; i < Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames.Length; i++)
            {
                if (i > 0) sb.Append(',');
                string name = Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames[i];
                string val = name == "eyeBlinkLeft" ? "0.9" : (name == "mouthSmileRight" ? "0.75" : "0.0");
                sb.Append('"').Append(name).Append("\":").Append(val);
            }
            sb.Append("}}");
            string payload = sb.ToString();

            Assert.That(Encoding.UTF8.GetByteCount(payload), Is.LessThan(UdpWebcamPoseProvider.MaxUdpPacketBytes));
            Assert.That(UdpWebcamPoseProvider.TryParseLivePoseJson(payload, out _, "wrong_token"), Is.False);
            Assert.That(UdpWebcamPoseProvider.TryParseLivePoseJson(payload, out LivePoseFrame frame, "secret_u5_token"), Is.True);
            Assert.That(frame, Is.Not.Null);
            Assert.That(frame.SchemaVersion, Is.EqualTo(2));
            Assert.That(frame.BoneLocalRotations.Count, Is.EqualTo(47));
            Assert.That(frame.FingerBoneCount, Is.EqualTo(30));
            Assert.That(frame.HasFingerBones, Is.True);
            Assert.That(frame.HasArkit52Weights, Is.True);
            Assert.That(frame.Arkit52Weights.Count, Is.EqualTo(52));
            Assert.That(frame.Arkit52Weights["eyeBlinkLeft"], Is.EqualTo(0.9f).Within(1e-3f));
            Assert.That(frame.Arkit52Weights["mouthSmileRight"], Is.EqualTo(0.75f).Within(1e-3f));
            Assert.That(frame.LeftFootStance, Is.True);
            Assert.That(frame.RightFootStance, Is.False);

            // Oversized > 16 KB packet rejected
            string oversized = new string(' ', UdpWebcamPoseProvider.MaxUdpPacketBytes + 16);
            Assert.That(UdpWebcamPoseProvider.TryParseLivePoseJson(oversized, out _, "secret_u5_token"), Is.False);

            // Non-finite literal rejected
            string nanPayload = "{\"sessionToken\":\"secret_u5_token\",\"hipsOffset\":[NaN,0,0]}";
            Assert.That(UdpWebcamPoseProvider.TryParseLivePoseJson(nanPayload, out _, "secret_u5_token"), Is.False);
        }

        [Test]
        public void U5_SagittalMirror_SwapsAll15FingerPairsAnd20ArkitPairs()
        {
            var src = new LivePoseFrame
            {
                HipsOffset = new Vector3(0.12f, -0.04f, 0.03f),
                LeftFootStance = true,
                RightFootStance = false,
                Arkit52Weights = new Dictionary<string, float>(StringComparer.Ordinal)
                {
                    ["eyeBlinkLeft"] = 0.92f,
                    ["eyeBlinkRight"] = 0.05f,
                    ["mouthSmileLeft"] = 0.10f,
                    ["mouthSmileRight"] = 0.84f,
                    ["browOuterUpLeft"] = 0.66f,
                    ["browOuterUpRight"] = 0.12f,
                    ["jawOpen"] = 0.45f
                }
            };
            Quaternion qRightIndex = Quaternion.Normalize(new Quaternion(0.10f, 0.20f, -0.35f, 0.91f));
            Quaternion qLeftThumb = Quaternion.Normalize(new Quaternion(0.15f, -0.18f, 0.25f, 0.94f));
            src.BoneLocalRotations[HumanBodyBones.RightIndexProximal] = qRightIndex;
            src.BoneLocalRotations[HumanBodyBones.LeftThumbProximal] = qLeftThumb;

            var dst = new LivePoseFrame();
            WebcamPoseMirrorService.ApplySagittalMirror(src, dst);

            Assert.That(dst.HipsOffset.x, Is.EqualTo(-0.12f).Within(1e-5f));
            Assert.That(dst.LeftFootStance, Is.False);
            Assert.That(dst.RightFootStance, Is.True);

            Quaternion expectedLeftIndex = WebcamPoseMirrorService.MirrorSagittalQuaternion(qRightIndex);
            Quaternion expectedRightThumb = WebcamPoseMirrorService.MirrorSagittalQuaternion(qLeftThumb);
            Assert.That(Mathf.Abs(Quaternion.Dot(dst.BoneLocalRotations[HumanBodyBones.LeftIndexProximal], expectedLeftIndex)), Is.GreaterThan(0.9999f));
            Assert.That(Mathf.Abs(Quaternion.Dot(dst.BoneLocalRotations[HumanBodyBones.RightThumbProximal], expectedRightThumb)), Is.GreaterThan(0.9999f));

            Assert.That(dst.Arkit52Weights["eyeBlinkLeft"], Is.EqualTo(0.05f).Within(1e-4f));
            Assert.That(dst.Arkit52Weights["eyeBlinkRight"], Is.EqualTo(0.92f).Within(1e-4f));
            Assert.That(dst.Arkit52Weights["mouthSmileLeft"], Is.EqualTo(0.84f).Within(1e-4f));
            Assert.That(dst.Arkit52Weights["mouthSmileRight"], Is.EqualTo(0.10f).Within(1e-4f));
            Assert.That(dst.Arkit52Weights["browOuterUpRight"], Is.EqualTo(0.66f).Within(1e-4f));
            Assert.That(dst.Arkit52Weights["jawOpen"], Is.EqualTo(0.45f).Within(1e-4f));
        }

        [Test]
        public async Task U5_WebcamMirror_AcquiresU14Slot3BurstLease_ParksSlot2On8Gb_AndReleasesOnStopOrFail()
        {
            var scheduler = new GpuVramBudgetScheduler();
            scheduler.ConfigureProfile(VramProfileKind.Laptop8Gb);
            bool slot2Parked = false;
            scheduler.RegisterSlot2UnloadHandler((_, __) =>
            {
                slot2Parked = true;
                return Task.FromResult(true);
            });

            var fakeProvider = new FakePoseProvider();
            using var service = new WebcamPoseMirrorService(bridge: null, poseProvider: fakeProvider, vramScheduler: scheduler);

            // Hold Slot 2 briefly and release so it is warm-resident on 8GB Laptop
            using (IVramLease brainLease = await scheduler.AcquireSlot2BrainAsync("Chat", VramLeasePriority.Interactive, "gemma-4-e2b", "chat"))
            {
                Assert.That(scheduler.GetSnapshot().Slot2.IsOccupied, Is.True);
            }

            // Start webcam mirror asynchronously: acquires Slot 3 and parks Slot 2 on 8 GB Laptop
            bool started = await service.StartMirrorAsync("synthetic", 30);
            Assert.That(started, Is.True);
            Assert.That(slot2Parked, Is.True);
            Assert.That(service.MirrorState.VramBurstLeaseActive, Is.True);
            Assert.That(scheduler.GetSnapshot().Slot3.IsOccupied, Is.True);
            Assert.That(scheduler.GetSnapshot().Slot3.OwnerTag, Is.EqualTo("WebcamMocap2"));

            service.StopMirror();
            Assert.That(service.MirrorState.VramBurstLeaseActive, Is.False);
            Assert.That(scheduler.GetSnapshot().Slot3.IsOccupied, Is.False);

            // Start failure must also immediately release Slot 3 lease (zero leaks!)
            fakeProvider.ShouldFailStart = true;
            bool failedStart = await service.StartMirrorAsync("0", 30);
            Assert.That(failedStart, Is.False);
            Assert.That(service.MirrorState.VramBurstLeaseActive, Is.False);
            Assert.That(scheduler.GetSnapshot().Slot3.IsOccupied, Is.False);
            scheduler.Dispose();
        }

        [Test]
        public void U5_FacialBlendArbiter_SpeechOwnsLowerFaceArkit52_WebcamKeepsEyesIntact()
        {
            var arbiter = new FacialBlendArbiter();
            var webcamArkit = new Dictionary<string, float>(StringComparer.Ordinal)
            {
                ["eyeBlinkLeft"] = 0.88f,
                ["eyeBlinkRight"] = 0.12f,
                ["eyeLookUpLeft"] = 0.55f,
                ["jawOpen"] = 0.10f,
                ["mouthPucker"] = 0.70f,
                ["mouthSmileLeft"] = 0.65f,
                ["browInnerUp"] = 0.20f
            };
            SpeechArticulationFrame speechAa = SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.VowelAa, 0.95f);
            speechAa.BrowInnerUp = 0.60f;
            var blended = new Dictionary<string, float>(64, StringComparer.Ordinal);

            // Step past 120 ms cross-fade window
            for (int i = 0; i < 8; i++)
            {
                arbiter.ArbitrateArkit52WebcamWithSpeech(webcamArkit, in speechAa, 0.02f, isSpeechActive: true, blended);
            }

            Assert.That(arbiter.SpeechDominance01, Is.EqualTo(1f).Within(1e-3f));
            // Webcam eye channels untouched
            Assert.That(blended["eyeBlinkLeft"], Is.EqualTo(0.88f).Within(1e-4f));
            Assert.That(blended["eyeBlinkRight"], Is.EqualTo(0.12f).Within(1e-4f));
            Assert.That(blended["eyeLookUpLeft"], Is.EqualTo(0.55f).Within(1e-4f));
            // Lower-face driven by speech (VowelAa opens jaw, clears webcam pucker)
            Assert.That(blended["jawOpen"], Is.EqualTo(speechAa.JawOpen).Within(1e-3f));
            Assert.That(blended["mouthPucker"], Is.EqualTo(speechAa.MouthPucker).Within(1e-3f));
            // Upper-face prosody max-blended
            Assert.That(blended["browInnerUp"], Is.EqualTo(0.60f).Within(1e-3f));
        }

        [Test]
        public void U5_Tier3VrmSynthesis_AndDuetManifestValidation()
        {
            var arkit = new Dictionary<string, float>(StringComparer.Ordinal)
            {
                ["eyeBlinkLeft"] = 0.95f,
                ["eyeBlinkRight"] = 0.05f,
                ["mouthSmileLeft"] = 0.85f,
                ["mouthSmileRight"] = 0.85f,
                ["jawOpen"] = 0.72f,
                ["eyeLookUpLeft"] = 0.60f,
                ["eyeLookUpRight"] = 0.60f
            };
            var vrmOut = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            Arkit52BlendShapeRemapper.SynthesizeVrmPresetsFromArkit52(arkit, vrmOut);

            Assert.That(vrmOut["blinkLeft"], Is.GreaterThan(0.9f));
            Assert.That(vrmOut["aa"], Is.GreaterThan(0.6f));
            Assert.That(vrmOut["happy"], Is.GreaterThan(0.5f));
            Assert.That(vrmOut["softCatSmile"], Is.GreaterThan(0.6f));
            Assert.That(vrmOut["lookUp"], Is.EqualTo(0.60f).Within(1e-3f));

            // Duet manifest validation + path traversal guard
            string tempDir = Path.Combine(Path.GetTempPath(), "MiyukiDuetTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string vrmaA = Path.Combine(tempDir, "song_dancerA.vrma");
                string vrmaB = Path.Combine(tempDir, "song_dancerB.vrma");
                File.WriteAllBytes(vrmaA, new byte[] { 0x67, 0x6C, 0x54, 0x46 });
                File.WriteAllBytes(vrmaB, new byte[] { 0x67, 0x6C, 0x54, 0x46 });

                string manifestPath = Path.Combine(tempDir, "song_duet_manifest.json");
                File.WriteAllText(manifestPath,
                    "{\"schemaVersion\":2,\"title\":\"Starlight Duet\",\"formation\":\"Duo\",\"minSeparationMeters\":0.55,\"bpm\":128.0," +
                    "\"dancers\":[{\"slot\":0,\"fileName\":\"song_dancerA.vrma\"},{\"slot\":1,\"fileName\":\"song_dancerB.vrma\"}]}");

                Assert.That(WebcamPoseMirrorService.TryLoadDuetManifest(manifestPath, out DuetStageManifest manifest, out string err), Is.True, err);
                Assert.That(manifest.Formation, Is.EqualTo("Duo"));
                Assert.That(manifest.MinSeparationMeters, Is.GreaterThanOrEqualTo(0.55f));
                Assert.That(manifest.Bpm, Is.EqualTo(128f).Within(0.01f));
                Assert.That(manifest.DancerAVrmaPath, Is.EqualTo(Path.GetFullPath(vrmaA)));
                Assert.That(manifest.DancerBVrmaPath, Is.EqualTo(Path.GetFullPath(vrmaB)));

                // Reject traversal paths, UNC shares, out-of-scope absolute paths, and non-.vrma extensions
                Assert.That(WebcamPoseMirrorService.TryLoadDuetManifest(Path.Combine(tempDir, "..", "evil.json"), out _, out _), Is.False);

                string badExtFile = Path.Combine(tempDir, "notes.txt");
                File.WriteAllText(badExtFile, "not a vrma");
                string badManifest = Path.Combine(tempDir, "bad_manifest.json");
                File.WriteAllText(badManifest,
                    "{\"schemaVersion\":2,\"title\":\"Bad\",\"formation\":\"Duo\"," +
                    "\"dancers\":[{\"slot\":0,\"fileName\":\"notes.txt\"},{\"slot\":1,\"fileName\":\"song_dancerB.vrma\"}]}");
                Assert.That(WebcamPoseMirrorService.TryLoadDuetManifest(badManifest, out _, out _), Is.False);

                string uncManifest = Path.Combine(tempDir, "unc_manifest.json");
                File.WriteAllText(uncManifest,
                    "{\"schemaVersion\":2,\"title\":\"Unc\",\"formation\":\"Duo\"," +
                    "\"dancers\":[{\"slot\":0,\"vrmaPath\":\"\\\\\\\\attacker\\\\share\\\\a.vrma\"},{\"slot\":1,\"fileName\":\"song_dancerB.vrma\"}]}");
                Assert.That(WebcamPoseMirrorService.TryLoadDuetManifest(uncManifest, out _, out _), Is.False);

                string siblingDir = Path.Combine(Path.GetTempPath(), "MiyukiOutside_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(siblingDir);
                try
                {
                    string outsideVrma = Path.Combine(siblingDir, "outside.vrma");
                    File.WriteAllBytes(outsideVrma, new byte[] { 0x67, 0x6C, 0x54, 0x46 });
                    string escapeManifest = Path.Combine(tempDir, "escape_manifest.json");
                    File.WriteAllText(escapeManifest,
                        "{\"schemaVersion\":2,\"title\":\"Escape\",\"formation\":\"Duo\"," +
                        "\"dancers\":[{\"slot\":0,\"vrmaPath\":\"" + outsideVrma.Replace("\\", "\\\\") + "\"},{\"slot\":1,\"fileName\":\"song_dancerB.vrma\"}]}");
                    Assert.That(WebcamPoseMirrorService.TryLoadDuetManifest(escapeManifest, out _, out _), Is.False);
                }
                finally
                {
                    if (Directory.Exists(siblingDir)) Directory.Delete(siblingDir, recursive: true);
                }
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        }

        [Test]
        public void SmoothPoseFrame_EvictsOmittedFingersEvenWhenBoneCountMatches()
        {
            var provider = new FakePoseProvider();
            using var service = new WebcamPoseMirrorService(bridge: null, poseProvider: provider);
            service.MirrorFlip = false;
            Assert.That(service.StartMirror("synthetic", 30), Is.True);

            // Frame 1: Hips + LeftIndexProximal (count = 2)
            var f1 = new LivePoseFrame
            {
                TimestampMs = 100,
                Arkit52Weights = new Dictionary<string, float>(StringComparer.Ordinal) { ["jawOpen"] = 0.7f }
            };
            f1.BoneLocalRotations[HumanBodyBones.Hips] = Quaternion.identity;
            f1.BoneLocalRotations[HumanBodyBones.LeftIndexProximal] = Quaternion.Euler(0f, 0f, 35f);
            provider.Push(f1);
            Assert.That(service.TrySampleLivePose(out LivePoseFrame s1), Is.True);
            Assert.That(s1.BoneLocalRotations.ContainsKey(HumanBodyBones.LeftIndexProximal), Is.True);
            Assert.That(s1.Arkit52Weights.ContainsKey("jawOpen"), Is.True);

            // Frame 2: Hips + RightIndexProximal (SAME count = 2, but LeftIndexProximal & jawOpen omitted!)
            var f2 = new LivePoseFrame
            {
                TimestampMs = 133,
                Arkit52Weights = new Dictionary<string, float>(StringComparer.Ordinal) { ["eyeBlinkLeft"] = 0.8f }
            };
            f2.BoneLocalRotations[HumanBodyBones.Hips] = Quaternion.identity;
            f2.BoneLocalRotations[HumanBodyBones.RightIndexProximal] = Quaternion.Euler(0f, 0f, -35f);
            provider.Push(f2);
            Assert.That(service.TrySampleLivePose(out LivePoseFrame s2), Is.True);
            Assert.That(s2.BoneLocalRotations.ContainsKey(HumanBodyBones.LeftIndexProximal), Is.False,
                "Omitted finger must be evicted even when total bone count matches!");
            Assert.That(s2.BoneLocalRotations.ContainsKey(HumanBodyBones.RightIndexProximal), Is.True);
            Assert.That(s2.Arkit52Weights.ContainsKey("jawOpen"), Is.False,
                "Omitted ARKit-52 weight must be evicted!");
            Assert.That(s2.Arkit52Weights.ContainsKey("eyeBlinkLeft"), Is.True);
        }
    }
}
