using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using Is = NUnit.Framework.Is;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    public class Phase1314StudioDanceTests
    {
        private const string StudioScenePath = "Assets/Scenes/SampleScene.unity";
        private string _tempDir;

        private sealed class FakeStudioDanceAudioSource : IMiyukiDanceAudioSource
        {
            public bool IsMusicPlaying { get; set; } = true;
            public float EstimatedBpm { get; set; } = 132f;
            public float DanceTempoScale => Mathf.Clamp(EstimatedBpm / 120f, 0.75f, 1.35f);
            public float BeatPulse01 { get; set; } = 0.85f;
            public float VocalBandEnergy01 { get; set; } = 0.40f;
            public int BeatCount { get; set; } = 4;
            public IReadOnlyList<float> EqBands01 { get; set; } = new[] { 0.8f, 0.7f, 0.6f, 0.5f, 0.4f, 0.5f, 0.6f, 0.7f };
            public float MusicPlaybackTimeSeconds { get; set; }
            public void EnsureDanceIdolTrackInPlaylist() { }
            public bool SelectDanceIdolTrack(bool autoPlay, float startSeconds) => true;
            public bool PlayExternalDanceAudio(string audioPath, bool loop = true) => true;
            public void SeekMusicSeconds(float seconds) => MusicPlaybackTimeSeconds = seconds;
        }

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiStudioPhase1314Edit_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [Test]
        public void StudioSampleScene_HasAll3BuiltInDances_CrystalHoloStage_AndControllerParity()
        {
            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);
            Assert.That(backdrop, Is.Not.Null);
            Assert.That(bridge.DanceController, Is.EqualTo(dance));

            var clipMeta = new Dictionary<string, (bool loop, bool lowerBody)>(StringComparer.OrdinalIgnoreCase);
            var bridgeSo = new SerializedObject(bridge);
            SerializedProperty clipsProp = bridgeSo.FindProperty("gestureClips");
            Assert.That(clipsProp, Is.Not.Null);
            for (int i = 0; i < clipsProp.arraySize; i++)
            {
                SerializedProperty el = clipsProp.GetArrayElementAtIndex(i);
                string cName = el.FindPropertyRelative("name").stringValue;
                if (string.IsNullOrEmpty(cName)) continue;
                clipMeta[cName] = (
                    el.FindPropertyRelative("loop").boolValue,
                    el.FindPropertyRelative("includesLowerBodyPose").boolValue);
            }

            foreach (string id in MiyukiDanceController.BuiltInRoutineIds)
            {
                Assert.That(clipMeta.ContainsKey(id), Is.True, $"Studio missing built-in dance '{id}'.");
                Assert.That(clipMeta[id].loop, Is.True);
                Assert.That(clipMeta[id].lowerBody, Is.True);
            }

            Shader floorShader = Shader.Find("JoyfulPascal/CrystalHoloStageFloor");
            Shader bgShader = Shader.Find("JoyfulPascal/AnimeStudioBackdrop");
            Assert.That(floorShader, Is.Not.Null);
            Assert.That(floorShader.isSupported, Is.True);
            Assert.That(bgShader, Is.Not.Null);
            Assert.That(bgShader.isSupported, Is.True);

            GameObject holoStage = backdrop.EnsureCrystalHoloStageBuilt();
            Assert.That(holoStage, Is.Not.Null);
            Assert.That(holoStage.transform.Find("CrystalHoloFloor").GetComponent<MeshRenderer>().sharedMaterial.shader.name,
                Is.EqualTo("JoyfulPascal/CrystalHoloStageFloor"));
            Assert.That(holoStage.transform.Find("CrystalHoloBackdrop").GetComponent<MeshRenderer>().sharedMaterial.shader.name,
                Is.EqualTo("JoyfulPascal/AnimeStudioBackdrop"));
        }

        [Test]
        public void StudioVmdParser_AndDualStages_SeatedGroove_MvCamera_WorkCleanly()
        {
            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = bridge.DanceController;
            var camDir = bridge.CameraDirector;
            var wardrobe = bridge.WardrobeController;
            var activity = bridge.ActivityController;

            // Verify Studio VmdMotionParser UTF-8 Japanese bone/morph decoding & leg-height normalization
            byte[] vmdBytes = BuildSampleVmdBytes();
            VmdMotionData data = VmdMotionParser.Parse(vmdBytes);
            Assert.That(data.BoneTracks.ContainsKey("センター"), Is.True);
            Assert.That(data.BoneTracks.ContainsKey("下半身"), Is.True);
            Assert.That(data.HasMorphTrack, Is.True);
            Assert.That(data.HasCameraTrack, Is.True);

            var poseStd = new VmdEvaluatedPose(true);
            VmdMotionParser.EvaluateAtTime(data, 0.5f, 0.80f, ref poseStd);
            Assert.That(poseStd.HipsOffsetUnity.y, Is.GreaterThan(0.10f));
            Assert.That(poseStd.VrmExpressionWeights["happy"], Is.GreaterThan(0.4f));

            Assert.That(VmdMotionParser.TryEvaluateCamera(data, 0.0f, out VmdEvaluatedCamera camStart), Is.True);
            Assert.That(VmdMotionParser.TryEvaluateCamera(data, data.DurationSeconds, out VmdEvaluatedCamera camEnd), Is.True);
            Assert.That(VmdMotionParser.TryEvaluateCamera(data, data.DurationSeconds + 0.001f, out VmdEvaluatedCamera camWrap), Is.True);
            Assert.That(Vector3.Distance(camStart.Position, camWrap.Position), Is.LessThan(0.25f));

            // Seated groove bounds
            var fakeAudio = new FakeStudioDanceAudioSource();
            dance.BindAudioSource(fakeAudio);
            activity.SetActivity(MiyukiActivityState.SeatedIdle, syncCamera: false);
            bridge.SetSeatedMode(true);
            for (int i = 0; i < 12; i++) dance.ApplySeatedMusicGrooveOverlay(0.033f);
            Assert.That(dance.SeatedGrooveWeight, Is.GreaterThan(0.4f));

            // Dual stage desk hide + restore + Smart Auto-Attire + Camera view restore
            camDir.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
            var deskBody = GameObject.Find("Desk_Body");
            Assert.That(deskBody, Is.Not.Null);
            wardrobe.SetSmartAutoAttireEnabled(true, evaluateNow: false);
            dance.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            Assert.That(deskBody.activeSelf, Is.False);
            Assert.That(camDir.GoalTarget.y, Is.LessThanOrEqualTo(0.70f));

            dance.SetStageMode(DanceStageMode.CrystalHoloStage);
            Assert.That(wardrobe.CurrentOutfit, Is.EqualTo(MiyukiOutfitId.CrystalIdol));
            Assert.That(camDir.DynamicMvCameraEnabled, Is.True);
            camDir.ToggleDynamicMvCamera();
            Assert.That(camDir.DynamicMvCameraEnabled, Is.False);

            dance.ExitDanceMode();
            Assert.That(deskBody.activeSelf, Is.True);
            Assert.That(camDir.CurrentView, Is.EqualTo(CameraViewAngle.FrontSeated));
            wardrobe.SetSmartAutoAttireEnabled(false, evaluateNow: false);
            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
        }

        [Test]
        public async Task StudioVrmaLoader_LoadsValidVrmaGltf_AndEvaluatesPose()
        {
            string vrmaPath = Path.Combine(_tempDir, "studio_test_dance.vrma");
            File.WriteAllBytes(vrmaPath, BuildMinimalValidVrmaGlbBytes());

            using VrmaMotionClip clip = await VrmaMotionLoader.LoadAsync(vrmaPath);
            Assert.That(clip, Is.Not.Null);
            Assert.That(clip.HasExpressions, Is.True);

            var rots = new Dictionary<HumanBodyBones, Quaternion>();
            var exprs = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            clip.EvaluateAtTime(0.5f, 0.85f, out Vector3 hipsOffset, rots, exprs);
            Assert.That(rots.Count, Is.GreaterThan(0));
            Assert.That(hipsOffset.y, Is.GreaterThan(0.01f));
            Assert.That(exprs["happy"], Is.GreaterThan(0.3f));
        }

        [Test]
        public async Task StudioVrmaLoader_BlenderExportedMocapVrma_EvaluatesBonesHipsFloorClampAndParity()
        {
            string fixturesDir = Path.Combine(Application.dataPath, "Tests", "Fixtures~");
            string smokeVrmaPath = Path.Combine(fixturesDir, "smoke_dance_mocap.vrma");
            string smokeWavPath = Path.Combine(fixturesDir, "smoke_dance_mocap.wav");
            Assert.That(File.Exists(smokeVrmaPath), Is.True, $"Missing Blender-exported smoke VRMA at {smokeVrmaPath}");

            using (VrmaMotionClip clip = await VrmaMotionLoader.LoadAsync(smokeVrmaPath))
            {
                Assert.That(clip, Is.Not.Null);
                Assert.That(clip.DurationSeconds, Is.InRange(2.80f, 3.15f));
                Assert.That(clip.HasExpressions, Is.True, "Mocap VRMA must export native VRM1 facial expressions.");

                var rotsT0 = new Dictionary<HumanBodyBones, Quaternion>();
                var rotsT18 = new Dictionary<HumanBodyBones, Quaternion>();
                var rotsHalf = new Dictionary<HumanBodyBones, Quaternion>();
                var exprs = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

                clip.EvaluateAtTime(0.0f, 0.944f, out Vector3 hipsT0, rotsT0, exprs);
                clip.EvaluateAtTime(1.80f, 0.944f, out Vector3 hipsT18, rotsT18, exprs);
                Assert.That(exprs.ContainsKey("blinkLeft"), Is.True, "Mocap VRMA missing blinkLeft expression channel.");
                Assert.That(exprs.ContainsKey("blinkRight"), Is.True, "Mocap VRMA missing blinkRight expression channel.");
                Assert.That(exprs.ContainsKey("aa"), Is.True, "Mocap VRMA missing aa mouth expression channel.");
                clip.EvaluateAtTime(1.80f, 0.472f, out Vector3 hipsHalf, rotsHalf, exprs);

                Assert.That(rotsT18.Count, Is.GreaterThanOrEqualTo(40));
                Assert.That(rotsT18.ContainsKey(HumanBodyBones.RightUpperArm), Is.True);
                Assert.That(rotsT18.ContainsKey(HumanBodyBones.RightIndexProximal), Is.True);
                Assert.That(Quaternion.Angle(rotsT0[HumanBodyBones.RightUpperArm], rotsT18[HumanBodyBones.RightUpperArm]), Is.GreaterThan(15f));
                Assert.That(Vector3.Distance(hipsT0, hipsT18), Is.GreaterThan(0.002f));
                Assert.That(hipsHalf.magnitude, Is.EqualTo(hipsT18.magnitude * 0.5f).Within(0.005f));
            }

            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = bridge.DanceController;
            bridge.ResolveReferences();

            string stagingDir = Path.Combine(_tempDir, "studio_dances_stage");
            Directory.CreateDirectory(stagingDir);
            string stagedVrma = Path.Combine(stagingDir, "smoke_dance_mocap.vrma");
            File.Copy(smokeVrmaPath, stagedVrma, overwrite: true);
            if (File.Exists(smokeWavPath))
            {
                File.Copy(smokeWavPath, Path.Combine(stagingDir, "smoke_dance_mocap.wav"), overwrite: true);
            }

            dance.SetDancesFolderOverride(stagingDir);
            Assert.That(dance.DiscoveredExternalDances.Count, Is.EqualTo(1));
            Assert.That(dance.DiscoveredExternalDances[0].Kind, Is.EqualTo(DanceRoutineKind.ExternalVrma));

            dance.BindAudioSource(new FakeStudioDanceAudioSource());
            bool loadedOk = await dance.LoadExternalDanceFileAsync(stagedVrma, enterDanceIfInactive: false);
            Assert.That(loadedOk, Is.True);
            Assert.That(dance.ActiveKind, Is.EqualTo(DanceRoutineKind.ExternalVrma));

            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            Transform lHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightHand);
            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);

            Vector3 rootPos = bridge.transform.position;
            float[] sampleTimes = { 0.0f, 0.6f, 1.2f, 1.8f, 2.4f, 2.86f };
            for (int i = 0; i < sampleTimes.Length; i++)
            {
                dance.PreviewDanceAtTime(null, sampleTimes[i], DanceStageMode.CozyRoomOpenFloor);
                Assert.That(Mathf.Min(lFoot.position.y, rFoot.position.y) - rootPos.y, Is.GreaterThanOrEqualTo(0.125f));
            }

            dance.PreviewDanceAtTime(null, 1.80f, DanceStageMode.CozyRoomOpenFloor);
            Assert.That(rHand.position.y - rootPos.y, Is.GreaterThan(1.38f));
            Assert.That(lHand.position.y - rootPos.y, Is.LessThan(1.15f));

            dance.SetForceOverlayRootClampForTesting(true);
            dance.PreviewDanceAtTime(null, 1.20f, DanceStageMode.CozyRoomOpenFloor);
            Vector3 relHips = hips.position - rootPos;
            Assert.That(Mathf.Abs(relHips.x), Is.LessThanOrEqualTo(MiyukiDanceController.OverlayMaxRootDisplacementMeters + 0.015f));
            dance.SetForceOverlayRootClampForTesting(false);

            dance.ExitDanceMode();
            Assert.That(dance.IsDanceActive, Is.False);
        }

        [Test]
        public void Animation20_StudioParity_QuinticCrossFade_SpinContinuity_AndGestureUpgrade()
        {
            Assert.That(MiyukiUnityBridge.EvaluateQuinticEase01(0.2f), Is.LessThan(0.10f));
            Assert.That(MiyukiUnityBridge.EvaluateQuinticEase01(0.8f), Is.GreaterThan(0.90f));
            Assert.That(MiyukiDanceController.DanceCrossFadeSeconds, Is.EqualTo(0.22f).Within(1e-4f));

            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = bridge.DanceController;
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);
            bridge.ResolveReferences();

            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);
            Quaternion prevQ = Quaternion.identity;
            Quaternion firstQ = Quaternion.identity;
            float maxStepDeg = 0f;
            for (int k = 0; k <= 480; k++)
            {
                bridge.EvaluateBuiltInDanceClipAtTime(MiyukiDanceController.CrystalIdolStepId, 16.0f * k / 480f, false, 0.06f);
                Quaternion curQ = hips.localRotation;
                if (k == 0) firstQ = curQ;
                else maxStepDeg = Mathf.Max(maxStepDeg, Quaternion.Angle(prevQ, curQ));
                prevQ = curQ;
            }
            Assert.That(maxStepDeg, Is.LessThan(12f));
            Assert.That(Quaternion.Angle(firstQ, prevQ), Is.LessThan(2.5f));
            bridge.EvaluateBuiltInDanceClipAtTime(MiyukiDanceController.CrystalIdolStepId, 5.45f, false, 0.06f);
            Assert.That(Quaternion.Angle(firstQ, hips.localRotation), Is.GreaterThan(140f));

            Transform rShoulder = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightShoulder);
            Transform lLowerArm = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform rLowerArm = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightLowerArm);
            Transform lHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightHand);
            bridge.SetSeatedMode(false);
            bridge.RestoreRestPosesPublic();
            bridge.EvaluateClipPoseImmediate("Idle", 0f);
            Quaternion idleRSh = rShoulder.localRotation;
            Quaternion idleLLo = lLowerArm.localRotation;
            bridge.EvaluateClipPoseImmediate("Wave", 1.2f);
            Assert.That(Quaternion.Angle(idleRSh, rShoulder.localRotation), Is.GreaterThan(2.5f));
            Assert.That(Quaternion.Angle(idleLLo, lLowerArm.localRotation), Is.GreaterThan(8.0f));

            (string gName, float ts)[] standingAnatChecks =
            {
                ("Idle", 0.5f),
                ("Wave", 1.2f),
                ("Peace", 1.15f),
                ("Nod", 0.61f),
                ("Think", 1.3f),
                ("Bow", 1.25f),
                ("Headpat_React", 1.1f),
            };
            foreach (var chk in standingAnatChecks)
            {
                bridge.RestoreRestPosesPublic();
                bridge.EvaluateClipPoseImmediate(chk.gName, chk.ts);
                Assert.That(lHand.position.z, Is.GreaterThan(lLowerArm.position.z),
                    $"Studio standing '{chk.gName}' left elbow hyperextended backward.");
                Assert.That(rHand.position.z, Is.GreaterThan(rLowerArm.position.z),
                    $"Studio standing '{chk.gName}' right elbow hyperextended backward.");
            }

            // Phase 2B.1: Idle contrapposto knee bend 6-10 deg on relaxed right leg vs straight supporting left leg
            Transform lUpperLeg = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform lLowerLeg = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rUpperLeg = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightUpperLeg);
            Transform rLowerLeg = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightLowerLeg);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            Transform chestTf = bridge.GetHumanoidBoneTransform(HumanBodyBones.Chest);
            Transform headTf = bridge.GetHumanoidBoneTransform(HumanBodyBones.Head);

            bridge.RestoreRestPosesPublic();
            bridge.EvaluateClipPoseImmediate("Idle", 0f);
            float lKneeDeg = Vector3.Angle((lLowerLeg.position - lUpperLeg.position).normalized, (lFoot.position - lLowerLeg.position).normalized);
            float rKneeDeg = Vector3.Angle((rLowerLeg.position - rUpperLeg.position).normalized, (rFoot.position - rLowerLeg.position).normalized);
            Assert.That(rKneeDeg, Is.InRange(6.0f, 10.0f),
                $"Studio standing Idle contrapposto right knee bend must be 6-10 deg (got {rKneeDeg:F2} deg).");
            Assert.That(rKneeDeg, Is.GreaterThan(lKneeDeg + 2.0f),
                $"Studio standing Idle contrapposto must shift weight onto supporting left leg (L={lKneeDeg:F2}, R={rKneeDeg:F2}).");

            Quaternion idleHeadRot = headTf.rotation;
            Vector3 idleChestDir = (headTf.position - chestTf.position).normalized;

            // Phase 2B.2: Bow sends bend into Spine/Chest while counter-lifting Head so eyes stay visible to camera at peak
            // Derived threshold: upper-lash/bang occlusion blocks eyes above ~32 deg downward pitch; Standing_Gestures cam is at (0.16, 1.18, 2.52).
            bridge.RestoreRestPosesPublic();
            bridge.EvaluateClipPoseImmediate("Bow", 1.25f);
            Vector3 bowChestDir = (headTf.position - chestTf.position).normalized;
            float chestBendDeg = Vector3.Angle(idleChestDir, bowChestDir);
            Vector3 bowHeadForward = (headTf.rotation * Quaternion.Inverse(idleHeadRot)) * Vector3.forward;
            Vector3 toGestureCam = (new Vector3(0.16f, 1.18f, 2.52f) - headTf.position).normalized;
            float headToCamAngleDeg = Vector3.Angle(bowHeadForward, toGestureCam);
            Assert.That(chestBendDeg, Is.GreaterThan(22.0f),
                $"Studio Bow torso/spine bend must remain deep at peak (got {chestBendDeg:F2} deg).");
            Assert.That(headToCamAngleDeg, Is.LessThan(30.0f),
                $"Studio Bow eye visibility threshold exceeded at peak: head-forward vs camera angle={headToCamAngleDeg:F2} deg (must be < 30 deg).");

            // Phase 2B.4: Wave & Peace readable camera-facing palm normal
            Transform rIdx1 = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightIndexProximal);
            Transform rLit1 = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightLittleProximal);
            Transform lIdx1 = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftIndexProximal);
            Transform lLit1 = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftLittleProximal);
            foreach (var pChk in new[] { ("Wave", 1.2f), ("Peace", 1.15f) })
            {
                bridge.RestoreRestPosesPublic();
                bridge.EvaluateClipPoseImmediate(pChk.Item1, pChk.Item2);
                Vector3 palmNormal = Vector3.Cross(rLit1.position - rHand.position, rIdx1.position - rHand.position).normalized;
                Assert.That(palmNormal.z, Is.GreaterThan(0.75f),
                    $"Studio standing '{pChk.Item1}' right palm must face camera (+Z), got palmNormal={palmNormal}.");
            }

            // Phase 2B.3: Nod & Headpat_React relaxed arms with palms facing thighs (not turned out)
            foreach (var nChk in new[] { ("Nod", 0.62f), ("Headpat_React", 1.10f) })
            {
                bridge.RestoreRestPosesPublic();
                bridge.EvaluateClipPoseImmediate(nChk.Item1, nChk.Item2);
                Vector3 rPalmNormal = Vector3.Cross(rLit1.position - rHand.position, rIdx1.position - rHand.position).normalized;
                Vector3 lPalmNormal = Vector3.Cross(lIdx1.position - lHand.position, lLit1.position - lHand.position).normalized;
                Assert.That(rPalmNormal.x, Is.LessThan(-0.55f),
                    $"Studio standing '{nChk.Item1}' right palm must face thigh (-X), got rPalmNormal={rPalmNormal}.");
                Assert.That(lPalmNormal.x, Is.GreaterThan(0.55f),
                    $"Studio standing '{nChk.Item1}' left palm must face thigh (+X), got lPalmNormal={lPalmNormal}.");
            }

            // Phase 2B.2: Dance pre-roll & post-dance exit use the same standing contrapposto ready stance
            bridge.SetBackdropPreset("Anime Room");
            bridge.SetSeatedMode(false);
            dance.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            dance.ExitDanceMode();
            float postExitLKnee = Vector3.Angle((lLowerLeg.position - lUpperLeg.position).normalized, (lFoot.position - lLowerLeg.position).normalized);
            float postExitRKnee = Vector3.Angle((rLowerLeg.position - rUpperLeg.position).normalized, (rFoot.position - rLowerLeg.position).normalized);
            Assert.That(postExitRKnee, Is.InRange(6.0f, 10.0f),
                $"Studio post-dance standing exit must restore contrapposto right knee bend 6-10 deg (got {postExitRKnee:F2} deg).");
            Assert.That(postExitRKnee, Is.GreaterThan(postExitLKnee + 2.0f),
                $"Studio post-dance standing exit must keep weight on supporting left leg (L={postExitLKnee:F2}, R={postExitRKnee:F2}).");
        }

        [Test]
        public void Studio_Upgrade3_KpopMvCamera_SixShots_Styles_SpinGuard_AndRollReset_Parity()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity", OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var camDir = bridge != null ? bridge.CameraDirector : null;
            Assert.That(camDir, Is.Not.Null);

            Assert.That(MiyukiCameraDirector.BuiltInMvShotCount, Is.EqualTo(6));
            for (int shot = 0; shot < MiyukiCameraDirector.BuiltInMvShotCount; shot++)
            {
                MiyukiCameraDirector.ComputeBuiltInMvShot(
                    shot, 0.5f, Vector3.zero, 0f,
                    out Vector3 pos, out Vector3 tgt, out float fov, 0f, out float roll, beatPulse01: 0.8f);
                Assert.That(float.IsFinite(pos.x) && float.IsFinite(pos.y) && float.IsFinite(pos.z), Is.True);
                Assert.That(float.IsFinite(tgt.x) && float.IsFinite(tgt.y) && float.IsFinite(tgt.z), Is.True);
                Assert.That(fov, Is.InRange(18f, 45f));
                Assert.That(Mathf.Abs(roll), Is.LessThanOrEqualTo(5f));
            }

            Assert.That(camDir.CycleMvCameraStyle(), Is.EqualTo(DanceMvCameraStyle.StudioChoomOneTake));
            Assert.That(camDir.CycleMvCameraStyle(), Is.EqualTo(DanceMvCameraStyle.FixedFullStage));
            Assert.That(camDir.CycleMvCameraStyle(), Is.EqualTo(DanceMvCameraStyle.KpopChoreoBroadcast));

            camDir.SetDanceMode(true, immediate: true);
            camDir.SetDynamicMvCamera(true);
            camDir.PreviewMvShot(2, 0.5f, Vector3.zero);
            for (int i = 0; i < 45; i++)
            {
                camDir.StepDanceCamera(0.1f, i * 0.1f, 0.1f, Vector3.zero, null, new Vector3(0f, 0f, -1f));
            }
            Assert.That(camDir.CurrentMvShotIndex, Is.EqualTo(4), "Studio spin-safe close-up guard must advance to Shot 4 Diagonal Crane.");

            camDir.SetDanceMode(false, immediate: true);
            Assert.That(camDir.CurrentRollDeg, Is.EqualTo(0f).Within(1e-4f));

            // Verify StudioChoomOneTake glides monotonically across audio loop wraps (20.0s -> 0.0s)
            camDir.SetDanceMode(true, immediate: true);
            camDir.SetDynamicMvCamera(true);
            camDir.SetMvCameraStyle(DanceMvCameraStyle.StudioChoomOneTake);
            Camera studioCam = bridge.MainCamera;
            Vector3 prevPos = Vector3.zero;
            for (int f = 0; f < 25; f++)
            {
                float wrapped = f < 15 ? (19.5f + f * 0.05f) : ((f - 15) * 0.05f);
                camDir.StepDanceCamera(0.05f, wrapped, 0.25f, Vector3.zero, null, Vector3.forward);
                if (f > 2 && studioCam != null)
                {
                    Assert.That(Vector3.Distance(prevPos, studioCam.transform.position), Is.LessThan(0.35f),
                        "Studio StudioChoomOneTake must not lurch when dance audio loops back to 0.");
                }
                if (studioCam != null) prevPos = studioCam.transform.position;
            }
            camDir.SetMvCameraStyle(DanceMvCameraStyle.KpopChoreoBroadcast);
            camDir.SetDanceMode(false, immediate: true);
        }

        private static byte[] BuildSampleVmdBytes()
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);

            WriteFixedAscii(bw, "Vocaloid Motion Data 0002", 30);
            WriteFixedAscii(bw, "StudioTest", 20);

            byte[] centerName = { 0x83, 0x5A, 0x83, 0x93, 0x83, 0x5E, 0x81, 0x5B };
            byte[] lowerName = { 0x89, 0xBA, 0x94, 0xBC, 0x90, 0x67 };
            byte[] interp = new byte[64];
            for (int i = 0; i < 64; i++) interp[i] = 64;

            bw.Write((uint)3);
            WriteBoneKf(bw, centerName, 0, 0f, 0f, 0f, Quaternion.identity, interp);
            WriteBoneKf(bw, centerName, 30, 0f, 5.0f, 0f, Quaternion.identity, interp);
            WriteBoneKf(bw, lowerName, 15, 0f, 0f, 0f, Quaternion.Euler(0f, 15f, 0f), interp);

            byte[] happyName = { 0x8F, 0xCE, 0x82, 0xA2 };
            bw.Write((uint)1);
            byte[] mBuf = new byte[15];
            Array.Copy(happyName, mBuf, happyName.Length);
            bw.Write(mBuf);
            bw.Write((uint)15);
            bw.Write(0.8f);

            bw.Write((uint)2);
            WriteCamKf(bw, 0, -25f, new Vector3(0f, 10f, 0f), Vector3.zero, 30);
            WriteCamKf(bw, 1, -20f, new Vector3(0f, 12f, 0f), new Vector3(0f, 0.2f, 0f), 26);
            return ms.ToArray();
        }

        private static void WriteFixedAscii(BinaryWriter bw, string text, int len)
        {
            byte[] buf = new byte[len];
            byte[] src = Encoding.ASCII.GetBytes(text);
            Array.Copy(src, buf, Math.Min(src.Length, len));
            bw.Write(buf);
        }

        private static void WriteBoneKf(BinaryWriter bw, byte[] name, uint frame, float px, float py, float pz, Quaternion q, byte[] interp64)
        {
            byte[] buf = new byte[15];
            Array.Copy(name, buf, Math.Min(name.Length, 15));
            bw.Write(buf);
            bw.Write(frame);
            bw.Write(px);
            bw.Write(py);
            bw.Write(pz);
            bw.Write(q.x);
            bw.Write(q.y);
            bw.Write(q.z);
            bw.Write(q.w);
            bw.Write(interp64);
        }

        private static void WriteCamKf(BinaryWriter bw, uint frame, float dist, Vector3 tgt, Vector3 eulerRad, uint fov)
        {
            bw.Write(frame);
            bw.Write(dist);
            bw.Write(tgt.x);
            bw.Write(tgt.y);
            bw.Write(tgt.z);
            bw.Write(eulerRad.x);
            bw.Write(eulerRad.y);
            bw.Write(eulerRad.z);
            bw.Write(new byte[24]);
            bw.Write(fov);
            bw.Write((byte)0);
        }

        [Test]
        public async Task StudioVrmaMotionLoader_ExtensionValidation_PerCategoryFlags_AndZeroGc_WorkCleanly()
        {
            string badExtPath = Path.Combine(_tempDir, "invalid_motion.glb");
            File.WriteAllBytes(badExtPath, BuildMinimalValidVrmaGlbBytes());
            bool rejected = false;
            try
            {
                await VrmaMotionLoader.LoadAsync(badExtPath);
            }
            catch (ArgumentException)
            {
                rejected = true;
            }
            Assert.That(rejected, Is.True);

            string smokeVrmaPath = Path.Combine(Application.dataPath, "Tests", "Fixtures~", "smoke_dance_mocap.vrma");
            using VrmaMotionClip clip = await VrmaMotionLoader.LoadAsync(smokeVrmaPath);
            Assert.That(clip.HasEmotionExpressions, Is.False);
            Assert.That(clip.HasBlinkExpressions, Is.True);
            Assert.That(clip.HasVisemeExpressions, Is.True);
            Assert.That(clip.HasExpressions, Is.True);

            var rots = new Dictionary<HumanBodyBones, Quaternion>(64);
            var exprs = new Dictionary<string, float>(32, StringComparer.OrdinalIgnoreCase);
            for (int w = 0; w < 3; w++)
            {
                clip.EvaluateAtTime(0.5f, 0.944f, out _, rots, exprs);
                clip.EvaluateAtTime(clip.DurationSeconds - 0.05f, 0.944f, out _, rots, exprs);
            }

            Assert.That(() =>
            {
                clip.EvaluateAtTime(0.8f, 0.944f, out _, rots, exprs);
                clip.EvaluateAtTime(clip.DurationSeconds - 0.05f, 0.944f, out _, rots, exprs);
            }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory());
        }

        [Test]
        public async Task StudioVrmaLoopSeam_ContactShadow_AndFootPlanting_WorkCleanly()
        {
            string vrmaPath = Path.Combine(_tempDir, "studio_seam_test.vrma");
            File.WriteAllBytes(vrmaPath, BuildMinimalValidVrmaGlbBytes());
            using VrmaMotionClip clip = await VrmaMotionLoader.LoadAsync(vrmaPath);

            var rotsEnd = new Dictionary<HumanBodyBones, Quaternion>(64);
            var rotsStart = new Dictionary<HumanBodyBones, Quaternion>(64);
            var exprs = new Dictionary<string, float>(16, StringComparer.OrdinalIgnoreCase);
            clip.EvaluateAtTime(clip.DurationSeconds - 0.002f, 0.85f, out _, rotsEnd, exprs);
            clip.EvaluateAtTime(0.002f, 0.85f, out _, rotsStart, exprs);
            Assert.That(Quaternion.Angle(rotsEnd[HumanBodyBones.Head], rotsStart[HumanBodyBones.Head]), Is.LessThan(2.0f));

            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            bridge.ResolveReferences();
            bridge.SetDesktopOverlayMode(false);
            bridge.SetSeatedMode(false);
            bridge.ApplyEditorPreviewPosture();

            Assert.That(bridge.ContactShadow, Is.Not.Null);
            Assert.That(bridge.ContactShadow.AreShadowsVisible, Is.True);

            Shader contactShader = Shader.Find("JoyfulPascal/ContactShadow");
            Assert.That(contactShader, Is.Not.Null, "Core package JoyfulPascal/ContactShadow shader must resolve.");
            var gsSo = new SerializedObject(UnityEngine.Rendering.GraphicsSettings.GetGraphicsSettings());
            SerializedProperty alwaysProp = gsSo.FindProperty("m_AlwaysIncludedShaders");
            bool inAlwaysIncluded = false;
            for (int i = 0; alwaysProp != null && i < alwaysProp.arraySize; i++)
            {
                if (alwaysProp.GetArrayElementAtIndex(i).objectReferenceValue == contactShader)
                {
                    inAlwaysIncluded = true;
                    break;
                }
            }
            Assert.That(inAlwaysIncluded, Is.True, "JoyfulPascal/ContactShadow must be in AlwaysIncludedShaders.");

            bridge.SetDesktopOverlayMode(true);
            bridge.ApplyEditorPreviewPosture();
            Assert.That(bridge.ContactShadow.AreShadowsVisible, Is.False);

            bridge.SetDesktopOverlayMode(false);
            bridge.SetSeatedMode(false);
            bridge.RestoreRestPosesPublic();
            bridge.ResetOverlayFootPlantState();
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Vector3 initFoot = lFoot.position;
            bridge.ApplyOverlayFootPlanting(0.016f);
            bridge.ApplyOverlayFootPlanting(0.016f);
            bridge.ApplyDanceHipsOffset(new Vector3(0.04f, 0f, 0f));
            bridge.ApplyOverlayFootPlanting(0.016f);
            float footDriftXZ = Vector2.Distance(new Vector2(lFoot.position.x, lFoot.position.z), new Vector2(initFoot.x, initFoot.z));
            Assert.That(footDriftXZ, Is.LessThan(0.015f));
        }

        [Test]
        public async Task StudioUpgrade1_MmdFootIk_FootGrounding_60FpsInterpolation_AndTurnSafeColliders_WorkCleanly()
        {
            // 1. Monotone Hermite zero-overshoot & Squad hemisphere safety
            float dt30 = 1f / 30f;
            float val = MotionSplineMath.EvaluateMonotoneHermite(0f, 0f, 0f, 0.2f, 0f, dt30, 2f * dt30, 3f * dt30, 0.5f);
            Assert.That(val, Is.GreaterThanOrEqualTo(-1e-6f));
            Quaternion q1 = Quaternion.Euler(0f, 15f, 0f);
            Quaternion q2 = Quaternion.Euler(0f, 45f, 0f);
            Quaternion q2Neg = new Quaternion(-q2.x, -q2.y, -q2.z, -q2.w);
            Quaternion qMid = MotionSplineMath.EvaluateCubicSquad(
                Quaternion.identity, q1, q2Neg, Quaternion.Euler(0f, 80f, 0f),
                0f, dt30, 2f * dt30, 3f * dt30, 0.5f);
            Assert.That(Quaternion.Angle(q1, qMid), Is.InRange(10f, 20f));

            // 1b. Studio VRMA 60 fps smooth spline track extraction parity
            string smokeVrmaPath = Path.Combine(Application.dataPath, "Tests", "Fixtures~", "smoke_dance_mocap.vrma");
            using (VrmaMotionClip vrmaClip = await VrmaMotionLoader.LoadAsync(smokeVrmaPath))
            {
                Assert.That(vrmaClip.SmoothSplineTrackCount, Is.GreaterThanOrEqualTo(20));
            }

            // 2. MMD Foot IK + Toe IK + Section 6 IK Toggle on real SampleScene Miyuki rig
            byte[] vmdBytes = BuildStudioFootIkVmdBytes();
            VmdMotionData data = VmdMotionParser.Parse(vmdBytes);
            Assert.That(data.HasFootIkTracks, Is.True);
            Assert.That(VmdMotionParser.IsIkEnabledAtTime(data, "左足ＩＫ", "左足IK", 1.0f), Is.True);
            Assert.That(VmdMotionParser.IsIkEnabledAtTime(data, "左足ＩＫ", "左足IK", 1.6f), Is.False);

            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = bridge.DanceController;
            bridge.ResolveReferences();
            MiyukiAvatarPoseCompositor comp = bridge.AvatarContext.PoseCompositor;
            Assert.That(comp, Is.Not.Null);

            // Turn-Safe Hair & Shoulder Colliders parity check
            Assert.That(comp.TurnSafeColliderGroupCount, Is.EqualTo(6));
            UniVRM10.Vrm10Instance vrm = bridge.ActiveVrmInstance;
            Assert.That(vrm, Is.Not.Null);
            foreach (var sp in vrm.SpringBone.Springs)
            {
                if (sp == null || string.IsNullOrEmpty(sp.Name)) continue;
                if (sp.Name.IndexOf("HairSide", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sp.Name.IndexOf("HairBack", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    bool hasLeftCap = false, hasNeck = false, hasUpperBack = false;
                    foreach (var g in sp.ColliderGroups)
                    {
                        if (g == null) continue;
                        if (g.Name == "CG_TurnSafeLeftShoulderCap") hasLeftCap = true;
                        if (g.Name == "CG_TurnSafeNeckCollar") hasNeck = true;
                        if (g.Name == "CG_TurnSafeUpperBack") hasUpperBack = true;
                    }
                    Assert.That(hasLeftCap && hasNeck && hasUpperBack, Is.True, $"Studio '{sp.Name}' missing Turn-Safe colliders.");
                }
            }

            Transform lUpper = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform lLower = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            bridge.SetSeatedMode(false);
            bridge.RestoreRestPosesPublic();
            Vector3 restLFoot = lFoot.position;
            Vector3 restRFoot = rFoot.position;

            Assert.That(dance.LoadExternalVmdFromBytes("StudioUpgrade1Ik", vmdBytes, autoPlay: false), Is.True);
            dance.PreviewDanceAtTime(null, 1.0f, DanceStageMode.CozyRoomOpenFloor);
            Assert.That(comp.LastAppliedVmdLeftFootIkActive, Is.True);
            Assert.That(comp.LastAppliedVmdLeftToeIkActive, Is.True);
            Assert.That(lFoot.position.y - restLFoot.y, Is.GreaterThan(0.18f));
            Assert.That(Vector3.Distance(rFoot.position, restRFoot), Is.LessThan(0.02f));

            dance.PreviewDanceAtTime(null, 1.6f, DanceStageMode.CozyRoomOpenFloor);
            Assert.That(comp.LastAppliedVmdLeftFootIkActive, Is.False);

            dance.PreviewDanceAtTime(null, 2.0f, DanceStageMode.CozyRoomOpenFloor);
            float midZ = 0.5f * (lUpper.position.z + lFoot.position.z);
            Assert.That(lLower.position.z, Is.LessThan(midZ - 0.015f), "Studio 180-deg VMD spin knees must bend forward (-Z).");
            dance.ExitDanceMode();

            // 3. Studio Mode non-overlay foot grounding locks stance foot & releases smoothly
            bridge.SetSeatedMode(false);
            bridge.RestoreRestPosesPublic();
            bridge.ResetOverlayFootPlantState();
            Vector3 startL = lFoot.position;
            bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false);
            bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false);
            Assert.That(comp.IsLeftFootPlanted, Is.True);
            bridge.ApplyDanceHipsOffset(new Vector3(0.05f, 0f, 0f));
            bridge.ApplyDanceFootGrounding(0.016f, isOverlayClamped: false);
            float drift = Vector2.Distance(new Vector2(lFoot.position.x, lFoot.position.z), new Vector2(startL.x, startL.z));
            Assert.That(drift, Is.LessThan(0.012f));

            // 4. Studio Turn-Safe collider zero rest-pose penetration & sleeve clearance parity
            bridge.RestoreRestPosesPublic();
            float worstRestPen = 0f;
            Transform cordTip = null;
            foreach (var sp in vrm.SpringBone.Springs)
            {
                if (sp?.Joints == null || sp.Joints.Count < 2 || sp.ColliderGroups == null) continue;
                string sName = sp.Name ?? string.Empty;
                if (cordTip == null && sName.IndexOf("GoldCord", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    cordTip = sp.Joints[sp.Joints.Count - 1]?.transform;
                }
                if (sName.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) < 0 &&
                    sName.IndexOf("GoldCord", StringComparison.OrdinalIgnoreCase) < 0) continue;

                for (int j = 0; j < sp.Joints.Count - 1; j++)
                {
                    var jnt = sp.Joints[j];
                    var nxt = sp.Joints[j + 1];
                    if (jnt == null || nxt == null) continue;
                    Vector3 tipPos = nxt.transform.position;
                    float jRad = jnt.m_jointRadius;
                    foreach (var grp in sp.ColliderGroups)
                    {
                        if (grp == null || grp.Name == null || !grp.Name.StartsWith("CG_TurnSafe", StringComparison.Ordinal)) continue;
                        foreach (var col in grp.Colliders)
                        {
                            if (col == null) continue;
                            float minDist = col.Radius + jRad;
                            float dist;
                            if (col.ColliderType == UniVRM10.VRM10SpringBoneColliderTypes.Sphere)
                            {
                                dist = Vector3.Distance(tipPos, col.transform.TransformPoint(col.Offset));
                            }
                            else if (col.ColliderType == UniVRM10.VRM10SpringBoneColliderTypes.Capsule)
                            {
                                Vector3 a = col.transform.TransformPoint(col.Offset);
                                Vector3 b = col.transform.TransformPoint(col.Tail);
                                Vector3 ab = b - a;
                                float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(tipPos - a, ab) / ab.sqrMagnitude) : 0f;
                                dist = Vector3.Distance(tipPos, a + ab * t);
                            }
                            else continue;
                            float pen = minDist - dist;
                            if (pen > worstRestPen) worstRestPen = pen;
                        }
                    }
                }
            }
            Assert.That(worstRestPen, Is.LessThanOrEqualTo(0.001f),
                $"Studio CG_TurnSafe* colliders penetrated rest hair/cord joints by {worstRestPen * 1000f:F1}mm.");
            Assert.That(cordTip, Is.Not.Null);
            Vector3 cordRestPos = cordTip.position;
            bridge.SettleSpringBonesForEditModePreview(steps: 48, dt: 1f / 60f);
            Assert.That(Vector3.Distance(cordTip.position, cordRestPos), Is.LessThan(0.050f),
                $"Studio Turn-Safe colliders over-splayed rest GoldCord by {Vector3.Distance(cordTip.position, cordRestPos) * 1000f:F1}mm.");
        }

        [Test]
        public void StudioEditMode_Upgrade2_AistMultiPhraseBuiltInDances_ParityDurationDiversityAndSeam_Verified()
        {
            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            bridge.ResolveReferences();

            var expectedMinDurs = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { MiyukiDanceController.CozyPopGrooveId, 23.9f },
                { MiyukiDanceController.CrystalIdolStepId, 31.9f },
                { MiyukiDanceController.MellowSwayId, 23.9f },
            };

            var bridgeSo = new SerializedObject(bridge);
            SerializedProperty clipsProp = bridgeSo.FindProperty("gestureClips");
            var foundDurs = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < clipsProp.arraySize; i++)
            {
                SerializedProperty el = clipsProp.GetArrayElementAtIndex(i);
                string cName = el.FindPropertyRelative("name").stringValue;
                if (!expectedMinDurs.ContainsKey(cName)) continue;
                float dur = el.FindPropertyRelative("duration").floatValue;
                SerializedProperty tracksProp = el.FindPropertyRelative("tracks");
                Assert.That(dur, Is.GreaterThanOrEqualTo(expectedMinDurs[cName]),
                    $"Studio Upgrade 2 AIST++ routine '{cName}' must be multi-phrase (got {dur:F2}s).");
                Assert.That(tracksProp.arraySize, Is.GreaterThanOrEqualTo(48));
                // Verify Desktop/Studio characterRotations parity on body track 0
                Assert.That(tracksProp.GetArrayElementAtIndex(0).FindPropertyRelative("characterRotations").arraySize,
                    Is.GreaterThan(100), $"Studio '{cName}' must populate characterRotations for parity.");
                foundDurs[cName] = dur;
            }
            Assert.That(foundDurs.Count, Is.EqualTo(3));

            HumanBodyBones[] diversityBones =
            {
                HumanBodyBones.Hips, HumanBodyBones.Chest,
                HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm,
                HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm,
                HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg
            };
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);
            Vector3 rootPos = bridge.transform.position;

            float[] checkTimes = { 1.5f, 3.0f, 5.0f, 7.0f, 9.5f, 12.0f };
            foreach (var kv in foundDurs)
            {
                string id = kv.Key;
                float dur = kv.Value;

                float sumDiff = 0f;
                int diffSamples = 0;
                var rotsA = new Quaternion[diversityBones.Length];
                for (int ti = 0; ti < checkTimes.Length; ti++)
                {
                    float tA = checkTimes[ti];
                    float tB = tA + 8.0f;
                    if (tB >= dur - 0.1f) continue;
                    bridge.EvaluateBuiltInDanceClipAtTime(id, tA, false, 0.06f);
                    for (int b = 0; b < diversityBones.Length; b++)
                    {
                        rotsA[b] = bridge.GetHumanoidBoneTransform(diversityBones[b]).localRotation;
                    }
                    bridge.EvaluateBuiltInDanceClipAtTime(id, tB, false, 0.06f);
                    for (int b = 0; b < diversityBones.Length; b++)
                    {
                        sumDiff += Quaternion.Angle(rotsA[b], bridge.GetHumanoidBoneTransform(diversityBones[b]).localRotation);
                        diffSamples++;
                    }
                }
                Assert.That(sumDiff / Mathf.Max(1, diffSamples), Is.GreaterThan(18.0f),
                    $"Studio Upgrade 2 '{id}' must exhibit genuine multi-phrase diversity.");

                float minFootY = float.MaxValue;
                float maxMinFootY = 0f;
                int groundedFrames = 0;
                float maxChestTiltDeg = 0f;
                float maxHeadDownDeg = -90f;
                Transform upperChest = bridge.GetHumanoidBoneTransform(HumanBodyBones.UpperChest)
                    ?? bridge.GetHumanoidBoneTransform(HumanBodyBones.Chest);
                Transform headTf = bridge.GetHumanoidBoneTransform(HumanBodyBones.Head);
                bridge.RestoreRestPosesPublic();
                Quaternion restChestInv = Quaternion.Inverse(upperChest.rotation);
                Quaternion restHeadInv = Quaternion.Inverse(headTf.rotation);

                int steps = Mathf.RoundToInt(dur * 10f);
                Quaternion firstHips = Quaternion.identity;
                Quaternion lastHips = Quaternion.identity;
                for (int k = 0; k <= steps; k++)
                {
                    bridge.EvaluateBuiltInDanceClipAtTime(id, dur * k / steps, false, 0.06f);
                    float lowY = Mathf.Min(lFoot.position.y - rootPos.y, rFoot.position.y - rootPos.y);
                    minFootY = Mathf.Min(minFootY, lowY);
                    maxMinFootY = Mathf.Max(maxMinFootY, lowY);
                    if (lowY <= 0.175f) groundedFrames++;

                    Vector3 chestUp = (upperChest.rotation * restChestInv) * Vector3.up;
                    maxChestTiltDeg = Mathf.Max(maxChestTiltDeg, Vector3.Angle(Vector3.up, chestUp));
                    Vector3 headFwd = (headTf.rotation * restHeadInv) * Vector3.forward;
                    maxHeadDownDeg = Mathf.Max(maxHeadDownDeg, Mathf.Asin(Mathf.Clamp(-headFwd.y, -1f, 1f)) * Mathf.Rad2Deg);

                    if (k == 0) firstHips = hips.localRotation;
                    lastHips = hips.localRotation;
                }
                Assert.That(minFootY, Is.GreaterThanOrEqualTo(0.125f));
                Assert.That(groundedFrames / (float)(steps + 1), Is.GreaterThanOrEqualTo(0.92f),
                    $"Studio Upgrade 2 '{id}' levitated off floor (maxMinY={maxMinFootY:F4}m).");
                Assert.That(maxMinFootY, Is.LessThanOrEqualTo(0.21f));
                Assert.That(maxChestTiltDeg, Is.LessThan(44.0f));
                Assert.That(maxHeadDownDeg, Is.LessThan(32.0f));
                Assert.That(Quaternion.Angle(firstHips, lastHips), Is.LessThan(1.5f));
            }
        }

        private static byte[] BuildStudioFootIkVmdBytes()
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            WriteFixedAscii(bw, "Vocaloid Motion Data 0002", 30);
            WriteFixedAscii(bw, "StudioIkTest", 20);

            byte[] rootName = { 0x91, 0x53, 0x82, 0xC4, 0x82, 0xCC, 0x90, 0x65 }; // 全ての親
            byte[] centerName = { 0x83, 0x5A, 0x83, 0x93, 0x83, 0x5E, 0x81, 0x5B }; // センター
            byte[] leftFootIk = { 0x8D, 0xB6, 0x91, 0xAB, 0x82, 0x68, 0x82, 0x6A }; // 左足ＩＫ
            byte[] rightFootIk = { 0x89, 0x45, 0x91, 0xAB, 0x82, 0x68, 0x82, 0x6A }; // 右足ＩＫ
            byte[] leftToeIk = { 0x8D, 0xB6, 0x82, 0xC2, 0x82, 0xDC, 0x90, 0xE6, 0x82, 0x68, 0x82, 0x6A }; // 左つま先ＩＫ

            byte[] lin = new byte[64];
            for (int a = 0; a < 4; a++) { lin[a] = 20; lin[4 + a] = 20; lin[8 + a] = 107; lin[12 + a] = 107; }

            bw.Write((uint)13);
            WriteBoneKf(bw, rootName, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteBoneKf(bw, rootName, 30, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteBoneKf(bw, rootName, 60, 0f, 0f, 0f, Quaternion.Euler(0f, 180f, 0f), lin);
            WriteBoneKf(bw, centerName, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteBoneKf(bw, centerName, 30, 0f, -0.25f, 0f, Quaternion.identity, lin);
            WriteBoneKf(bw, centerName, 60, 0f, -1.75f, 0f, Quaternion.identity, lin);
            WriteBoneKf(bw, leftFootIk, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteBoneKf(bw, leftFootIk, 30, 0f, 3.0f, -3.5f, Quaternion.identity, lin);
            WriteBoneKf(bw, leftFootIk, 60, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteBoneKf(bw, rightFootIk, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteBoneKf(bw, rightFootIk, 60, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteBoneKf(bw, leftToeIk, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteBoneKf(bw, leftToeIk, 30, 0f, 1.0f, 0f, Quaternion.identity, lin);

            bw.Write((uint)0); // morphs
            bw.Write((uint)0); // camera
            bw.Write((uint)0); // lights
            bw.Write((uint)0); // shadows
            bw.Write((uint)3); // Show/IK toggles
            void WriteToggle(uint frame, bool leftOn)
            {
                bw.Write(frame);
                bw.Write((byte)1);
                bw.Write((uint)2);
                byte[] bL = new byte[20]; Array.Copy(leftFootIk, bL, leftFootIk.Length); bw.Write(bL); bw.Write((byte)(leftOn ? 1 : 0));
                byte[] bR = new byte[20]; Array.Copy(rightFootIk, bR, rightFootIk.Length); bw.Write(bR); bw.Write((byte)1);
            }
            WriteToggle(0, true);
            WriteToggle(45, false);
            WriteToggle(55, true);
            return ms.ToArray();
        }

        private static byte[] BuildMinimalValidVrmaGlbBytes()
        {
            using var bin = new MemoryStream();
            using var bw = new BinaryWriter(bin);

            bw.Write(0.0f); bw.Write(1.0f);
            bw.Write(0f); bw.Write(0.85f); bw.Write(0f);
            bw.Write(0f); bw.Write(0.95f); bw.Write(0f);
            bw.Write(0f); bw.Write(0f); bw.Write(0f); bw.Write(1f);
            Quaternion qTilt = Quaternion.Euler(0f, 0f, 12f);
            bw.Write(qTilt.x); bw.Write(qTilt.y); bw.Write(qTilt.z); bw.Write(qTilt.w);
            bw.Write(0.0f); bw.Write(0f); bw.Write(0f);
            bw.Write(0.8f); bw.Write(0f); bw.Write(0f);
            while ((bin.Position % 4) != 0) bw.Write((byte)0);
            byte[] binBytes = bin.ToArray();

            string json = @"{
  ""asset"": { ""version"": ""2.0"" },
  ""extensionsUsed"": [ ""VRMC_vrm_animation"" ],
  ""extensions"": {
    ""VRMC_vrm_animation"": {
      ""specVersion"": ""1.0"",
      ""humanoid"": {
        ""humanBones"": {
          ""hips"": { ""node"": 0 },
          ""spine"": { ""node"": 1 },
          ""head"": { ""node"": 2 },
          ""leftUpperLeg"": { ""node"": 3 },
          ""leftLowerLeg"": { ""node"": 4 },
          ""leftFoot"": { ""node"": 5 },
          ""rightUpperLeg"": { ""node"": 6 },
          ""rightLowerLeg"": { ""node"": 7 },
          ""rightFoot"": { ""node"": 8 },
          ""leftUpperArm"": { ""node"": 9 },
          ""leftLowerArm"": { ""node"": 10 },
          ""leftHand"": { ""node"": 11 },
          ""rightUpperArm"": { ""node"": 12 },
          ""rightLowerArm"": { ""node"": 13 },
          ""rightHand"": { ""node"": 14 }
        }
      },
      ""expressions"": {
        ""preset"": {
          ""happy"": { ""node"": 15 }
        }
      }
    }
  },
  ""scenes"": [{ ""nodes"": [0, 15] }],
  ""nodes"": [
    { ""name"": ""hips"", ""translation"": [0, 0.85, 0], ""children"": [1, 3, 6] },
    { ""name"": ""spine"", ""translation"": [0, 0.15, 0], ""children"": [2, 9, 12] },
    { ""name"": ""head"", ""translation"": [0, 0.35, 0] },
    { ""name"": ""leftUpperLeg"", ""translation"": [0.1, 0, 0], ""children"": [4] },
    { ""name"": ""leftLowerLeg"", ""translation"": [0, -0.42, 0], ""children"": [5] },
    { ""name"": ""leftFoot"", ""translation"": [0, -0.42, 0] },
    { ""name"": ""rightUpperLeg"", ""translation"": [-0.1, 0, 0], ""children"": [7] },
    { ""name"": ""rightLowerLeg"", ""translation"": [0, -0.42, 0], ""children"": [8] },
    { ""name"": ""rightFoot"", ""translation"": [0, -0.42, 0] },
    { ""name"": ""leftUpperArm"", ""translation"": [0.16, 0.25, 0], ""children"": [10] },
    { ""name"": ""leftLowerArm"", ""translation"": [0.22, 0, 0], ""children"": [11] },
    { ""name"": ""leftHand"", ""translation"": [0.20, 0, 0] },
    { ""name"": ""rightUpperArm"", ""translation"": [-0.16, 0.25, 0], ""children"": [13] },
    { ""name"": ""rightLowerArm"", ""translation"": [-0.22, 0, 0], ""children"": [14] },
    { ""name"": ""rightHand"", ""translation"": [-0.20, 0, 0] },
    { ""name"": ""expr_happy"" }
  ],
  ""animations"": [{
    ""name"": ""StudioTestVrma"",
    ""samplers"": [
      { ""input"": 0, ""output"": 1, ""interpolation"": ""LINEAR"" },
      { ""input"": 0, ""output"": 2, ""interpolation"": ""LINEAR"" },
      { ""input"": 0, ""output"": 3, ""interpolation"": ""LINEAR"" }
    ],
    ""channels"": [
      { ""sampler"": 0, ""target"": { ""node"": 0, ""path"": ""translation"" } },
      { ""sampler"": 1, ""target"": { ""node"": 2, ""path"": ""rotation"" } },
      { ""sampler"": 2, ""target"": { ""node"": 15, ""path"": ""translation"" } }
    ]
  }],
  ""buffers"": [{ ""byteLength"": " + binBytes.Length + @" }],
  ""bufferViews"": [
    { ""buffer"": 0, ""byteOffset"": 0, ""byteLength"": 8 },
    { ""buffer"": 0, ""byteOffset"": 8, ""byteLength"": 24 },
    { ""buffer"": 0, ""byteOffset"": 32, ""byteLength"": 32 },
    { ""buffer"": 0, ""byteOffset"": 64, ""byteLength"": 24 }
  ],
  ""accessors"": [
    { ""bufferView"": 0, ""componentType"": 5126, ""count"": 2, ""type"": ""SCALAR"", ""min"": [0.0], ""max"": [1.0] },
    { ""bufferView"": 1, ""componentType"": 5126, ""count"": 2, ""type"": ""VEC3"" },
    { ""bufferView"": 2, ""componentType"": 5126, ""count"": 2, ""type"": ""VEC4"" },
    { ""bufferView"": 3, ""componentType"": 5126, ""count"": 2, ""type"": ""VEC3"" }
  ]
}";
            byte[] jsonRaw = Encoding.UTF8.GetBytes(json);
            int jsonPad = (4 - (jsonRaw.Length % 4)) % 4;
            int jsonChunkLen = jsonRaw.Length + jsonPad;

            using var glb = new MemoryStream();
            using var gw = new BinaryWriter(glb);
            gw.Write(0x46546C67u);
            gw.Write(2u);
            gw.Write((uint)(12 + 8 + jsonChunkLen + 8 + binBytes.Length));
            gw.Write((uint)jsonChunkLen);
            gw.Write(0x4E4F534Au);
            gw.Write(jsonRaw);
            for (int i = 0; i < jsonPad; i++) gw.Write((byte)0x20);
            gw.Write((uint)binBytes.Length);
            gw.Write(0x004E4942u);
            gw.Write(binBytes);
            return glb.ToArray();
        }
    }
}
