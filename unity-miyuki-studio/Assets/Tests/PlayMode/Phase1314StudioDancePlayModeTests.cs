using System;
using System.Collections;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using UniVRM10;
using Is = NUnit.Framework.Is;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion.Tests.PlayMode
{
    public class Phase1314StudioDancePlayModeTests
    {
        [UnityTest]
        public IEnumerator StudioDanceMode_All3Routines_CrystalHoloStage_AndDeskRestore_WorkInPlayMode()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            var wardrobe = UnityEngine.Object.FindAnyObjectByType<MiyukiWardrobeController>();
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);
            Assert.That(wardrobe, Is.Not.Null);
            Assert.That(backdrop, Is.Not.Null);

            var deskBody = GameObject.Find("Desk_Body");
            Assert.That(deskBody, Is.Not.Null);
            Assert.That(deskBody.activeSelf, Is.True);

            wardrobe.SetSmartAutoAttireEnabled(true, evaluateNow: false);
            dance.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            yield return new WaitForSeconds(0.15f);
            Assert.That(dance.IsDanceActive, Is.True);
            Assert.That(deskBody.activeSelf, Is.False);

            dance.SetStageMode(DanceStageMode.CrystalHoloStage);
            dance.SelectBuiltInRoutine(MiyukiDanceController.CrystalIdolStepId, autoPlayMusic: false);
            float[] bands = { 0.85f, 0.72f, 0.65f, 0.60f, 0.70f, 0.80f, 0.90f, 0.76f };
            backdrop.SetDanceAudioVisuals(0.90f, bands);
            yield return new WaitForSeconds(0.15f);

            Assert.That(backdrop.CrystalHoloStageRoot.activeSelf, Is.True);
            Assert.That(wardrobe.CurrentOutfit, Is.EqualTo(MiyukiOutfitId.CrystalIdol));

            dance.SelectBuiltInRoutine(MiyukiDanceController.MellowSwayId, autoPlayMusic: false);
            yield return new WaitForSeconds(0.10f);

            dance.ExitDanceMode();
            yield return null;
            Assert.That(dance.IsDanceActive, Is.False);
            Assert.That(deskBody.activeSelf, Is.True);

            wardrobe.SetSmartAutoAttireEnabled(false, evaluateNow: false);
            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
        }

        [UnityTest]
        public IEnumerator StudioAnimation20_LiveDanceCrossFade_AndPreviewBypass_WorkCleanly()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);

            dance.SetForceOverlayRootClampForTesting(true);
            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);
            dance.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            Assert.That(dance.IsDanceCrossFading, Is.True);

            // Wait until 0.22s live cross-fade completes (frame-rate independent) while verifying overlay XZ clamp mid-blend
            float wait = 0f;
            float deadline = Time.realtimeSinceStartup + 2.0f;
            while (dance.IsDanceCrossFading && wait < 0.6f && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                wait += Mathf.Clamp(Time.deltaTime, 0f, 0.1f);
                if (hips != null)
                {
                    Vector3 relHips = hips.position - bridge.transform.position;
                    Assert.That(Mathf.Abs(relHips.x), Is.LessThanOrEqualTo(0.08f));
                    Assert.That(Mathf.Abs(relHips.z), Is.LessThanOrEqualTo(0.08f));
                }
            }
            dance.SetForceOverlayRootClampForTesting(false);
            Assert.That(dance.IsDanceCrossFading, Is.False);

            dance.SelectBuiltInRoutine(MiyukiDanceController.CrystalIdolStepId, autoPlayMusic: false);
            Assert.That(dance.IsDanceCrossFading, Is.True);

            dance.PreviewDanceAtTime(MiyukiDanceController.MellowSwayId, 1.5f, DanceStageMode.CozyRoomOpenFloor);
            Assert.That(dance.IsDanceCrossFading, Is.False);

            dance.ExitDanceMode();
            yield return null;
        }

        [UnityTest]
        public IEnumerator StudioMocapVrma_LivePlayModePlayback_CrossFade_FloorGuard_AndParity_WorkCleanly()
        {
            string smokeVrmaPath = Path.Combine(Application.dataPath, "Tests", "Fixtures~", "smoke_dance_mocap.vrma");
            Assert.That(File.Exists(smokeVrmaPath), Is.True, $"Missing Blender-exported smoke VRMA at {smokeVrmaPath}");

            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);

            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            Transform rUpperArm = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightUpperArm);
            Assert.That(hips, Is.Not.Null);
            Assert.That(lFoot, Is.Not.Null);
            Assert.That(rFoot, Is.Not.Null);
            Assert.That(rUpperArm, Is.Not.Null);

            dance.SetForceOverlayRootClampForTesting(true);
            Task<bool> loadTask = dance.LoadExternalDanceFileAsync(smokeVrmaPath, enterDanceIfInactive: true);
            float loadDeadline = Time.realtimeSinceStartup + 10f;
            while (!loadTask.IsCompleted && Time.realtimeSinceStartup < loadDeadline)
            {
                yield return null;
            }
            Assert.That(loadTask.IsCompleted, Is.True);
            Assert.That(loadTask.Result, Is.True);
            Assert.That(dance.IsDanceActive, Is.True);
            Assert.That(dance.ActiveKind, Is.EqualTo(DanceRoutineKind.ExternalVrma));
            Assert.That(dance.IsDanceCrossFading, Is.True);

            Quaternion startArmRot = rUpperArm.localRotation;
            float maxArmDelta = 0f;
            float elapsed = 0f;
            float deadline = Time.realtimeSinceStartup + 3.0f;
            while (elapsed < 0.45f && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                elapsed += Mathf.Clamp(Time.deltaTime, 0f, 0.1f);
                maxArmDelta = Mathf.Max(maxArmDelta, Quaternion.Angle(startArmRot, rUpperArm.localRotation));
                Vector3 rootPos = bridge.transform.position;
                Vector3 relHips = hips.position - rootPos;
                Assert.That(Mathf.Abs(relHips.x), Is.LessThanOrEqualTo(0.085f));
                Assert.That(Mathf.Abs(relHips.z), Is.LessThanOrEqualTo(0.085f));
                Assert.That(Mathf.Min(lFoot.position.y, rFoot.position.y) - rootPos.y, Is.GreaterThanOrEqualTo(0.11f));
            }
            dance.SetForceOverlayRootClampForTesting(false);
            Assert.That(dance.IsDanceCrossFading, Is.False);
            Assert.That(maxArmDelta, Is.GreaterThan(2.0f));

            dance.ExitDanceMode();
            yield return null;
            Assert.That(dance.IsDanceActive, Is.False);
        }

        [UnityTest]
        public IEnumerator StudioPlayMode_DanceZeroGc_AndCrossFadeUnderSixDegrees()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);

            dance.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            for (int i = 0; i < 18; i++) yield return null;

            Assert.That(() =>
            {
                dance.StepDancePose(1f / 60f);
            }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory());

            string smokeVrmaPath = Path.Combine(Application.dataPath, "Tests", "Fixtures~", "smoke_dance_mocap.vrma");
            Task<bool> loadTask = dance.LoadExternalDanceFileAsync(smokeVrmaPath, enterDanceIfInactive: true);
            float loadDeadline = Time.realtimeSinceStartup + 10f;
            while (!loadTask.IsCompleted && Time.realtimeSinceStartup < loadDeadline) yield return null;
            Assert.That(loadTask.IsCompleted && loadTask.Result, Is.True);

            HumanBodyBones[] trackedBones =
            {
                HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.UpperChest, HumanBodyBones.Head,
                HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm,
                HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg
            };
            var boneTfs = new Transform[trackedBones.Length];
            var prevRots = new Quaternion[trackedBones.Length];
            for (int b = 0; b < trackedBones.Length; b++)
            {
                boneTfs[b] = bridge.GetHumanoidBoneTransform(trackedBones[b]);
                if (boneTfs[b] != null) prevRots[b] = boneTfs[b].localRotation;
            }

            float maxPerFrameDeg = 0f;
            for (int f = 0; f < 16; f++)
            {
                dance.StepDancePose(1f / 60f);
                for (int b = 0; b < trackedBones.Length; b++)
                {
                    if (boneTfs[b] == null) continue;
                    float deg = Quaternion.Angle(prevRots[b], boneTfs[b].localRotation);
                    maxPerFrameDeg = Mathf.Max(maxPerFrameDeg, deg);
                    prevRots[b] = boneTfs[b].localRotation;
                }
            }
            Assert.That(maxPerFrameDeg, Is.LessThan(6.0f));

            for (int i = 0; i < 5; i++) dance.StepDancePose(1f / 60f);
            Assert.That(() =>
            {
                dance.StepDancePose(1f / 60f);
            }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory());

            dance.ExitDanceMode();
            yield return null;
        }

        [UnityTest]
        public IEnumerator StudioPlayMode_VrmaExpressions_ReachVrmRuntime_AndConcurrentDestroyClean()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            var vrm = bridge != null ? bridge.GetComponentInChildren<Vrm10Instance>(true) : null;
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);
            Assert.That(vrm, Is.Not.Null);

            string smokeVrmaPath = Path.Combine(Application.dataPath, "Tests", "Fixtures~", "smoke_dance_mocap.vrma");
            string tempDir = Path.Combine(Path.GetTempPath(), "StudioConcurrentVrma_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string vrmaA = Path.Combine(tempDir, "first_req.vrma");
            string vrmaB = Path.Combine(tempDir, "second_req.vrma");
            File.Copy(smokeVrmaPath, vrmaA, true);
            File.Copy(smokeVrmaPath, vrmaB, true);

            try
            {
                Task<bool> firstTask = dance.LoadExternalDanceFileAsync(vrmaA, enterDanceIfInactive: true);
                Task<bool> secondTask = dance.LoadExternalDanceFileAsync(vrmaB, enterDanceIfInactive: true);
                float deadline = Time.realtimeSinceStartup + 10f;
                while ((!firstTask.IsCompleted || !secondTask.IsCompleted) && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.That(firstTask.Result, Is.False);
                Assert.That(secondTask.Result, Is.True);
                Assert.That(dance.ActiveRoutineId, Is.EqualTo(vrmaB));

                ExpressionKey happyKey = ExpressionKey.CreateFromPreset(ExpressionPreset.happy);
                ExpressionKey blinkLKey = ExpressionKey.CreateFromPreset(ExpressionPreset.blinkLeft);
                ExpressionKey blinkRKey = ExpressionKey.CreateFromPreset(ExpressionPreset.blinkRight);
                ExpressionKey aaKey = ExpressionKey.CreateFromPreset(ExpressionPreset.aa);
                ExpressionKey ohKey = ExpressionKey.CreateFromPreset(ExpressionPreset.oh);
                ExpressionKey eeKey = ExpressionKey.CreateFromPreset(ExpressionPreset.ee);

                float maxHappy = 0f, maxBlink = 0f, maxMouth = 0f;
                for (int step = 0; step < 50; step++)
                {
                    dance.StepDancePose(0.055f);
                    yield return null;
                    var weights = vrm.Runtime.Expression.ActualWeights;
                    if (weights.TryGetValue(happyKey, out float h)) maxHappy = Mathf.Max(maxHappy, h);
                    if (weights.TryGetValue(blinkLKey, out float bl)) maxBlink = Mathf.Max(maxBlink, bl);
                    if (weights.TryGetValue(blinkRKey, out float br)) maxBlink = Mathf.Max(maxBlink, br);
                    if (weights.TryGetValue(aaKey, out float aa)) maxMouth = Mathf.Max(maxMouth, aa);
                    if (weights.TryGetValue(ohKey, out float oh)) maxMouth = Mathf.Max(maxMouth, oh);
                }
                Assert.That(maxHappy, Is.GreaterThan(0.10f));
                Assert.That(maxBlink, Is.GreaterThan(0.15f));
                Assert.That(maxMouth, Is.GreaterThan(0.05f));

                bridge.SetSpeaking(true);
                bridge.SetCoarticulatedVisemeTarget("ee", 0.95f);
                float maxEe = 0f;
                for (int step = 0; step < 8; step++)
                {
                    dance.StepDancePose(0.025f);
                    yield return null;
                    if (vrm.Runtime.Expression.ActualWeights.TryGetValue(eeKey, out float ee)) maxEe = Mathf.Max(maxEe, ee);
                }
                Assert.That(maxEe, Is.GreaterThan(0.35f));

                bridge.SetSpeaking(false);
                dance.ExitDanceMode();
                yield return null;

                // Destroy mid-load leaks nothing
                int beforeCount = Resources.FindObjectsOfTypeAll<Vrm10AnimationInstance>().Length;
                var tempHost = new GameObject("StudioTempDestroyHost");
                var tempDance = tempHost.AddComponent<MiyukiDanceController>();
                Task<bool> orphanTask = tempDance.LoadExternalDanceFileAsync(vrmaA, enterDanceIfInactive: false);
                UnityEngine.Object.Destroy(tempHost);
                float orphanDeadline = Time.realtimeSinceStartup + 10f;
                while (!orphanTask.IsCompleted && Time.realtimeSinceStartup < orphanDeadline) yield return null;
                yield return null;
                yield return null;
                int afterCount = Resources.FindObjectsOfTypeAll<Vrm10AnimationInstance>().Length;
                Assert.That(afterCount, Is.LessThanOrEqualTo(beforeCount));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [UnityTest]
        public IEnumerator StudioPlayMode_Upgrade1_VmdFootIk_60FpsSmooth_TurnSafeDamping_AndZeroGc_WorkCleanly()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);

            MiyukiAvatarPoseCompositor comp = bridge.AvatarContext.PoseCompositor;
            Assert.That(comp, Is.Not.Null);
            Assert.That(comp.TurnSafeColliderGroupCount, Is.EqualTo(6));

            byte[] vmdBytes = BuildStudioPlayModeIkSpinVmd();
            Assert.That(dance.LoadExternalVmdFromBytes("StudioPlayIkSpin", vmdBytes, autoPlay: false), Is.True);
            dance.EnterDanceMode(null, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            for (int i = 0; i < 18; i++)
            {
                dance.StepDancePose(1f / 60f);
                yield return null;
            }
            Assert.That(dance.IsDanceCrossFading, Is.False);

            dance.StepDancePose(1f / 60f);
            comp.StepTurnSafeSpringBoneDamping(1f / 60f, bridge.AvatarRoot.transform, bridge.ActiveVrmInstance, isVrmRuntimeReady: true, isDancing: true);

            Assert.That(() =>
            {
                dance.StepDancePose(1f / 60f);
                comp.StepTurnSafeSpringBoneDamping(1f / 60f, bridge.AvatarRoot.transform, bridge.ActiveVrmInstance, isVrmRuntimeReady: true, isDancing: true);
            }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory());

            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            float minFootY = float.MaxValue;
            float maxLeftY = float.MinValue;
            float peakTurnDamp = 0f;

            dance.SeekBoundAudioSeconds(0f);
            for (int f = 0; f < 144; f++)
            {
                dance.StepDancePose(1f / 60f);
                comp.StepTurnSafeSpringBoneDamping(1f / 60f, bridge.AvatarRoot.transform, bridge.ActiveVrmInstance, isVrmRuntimeReady: true, isDancing: true);
                float ly = lFoot.position.y - bridge.AvatarRoot.transform.position.y;
                float ry = rFoot.position.y - bridge.AvatarRoot.transform.position.y;
                minFootY = Mathf.Min(minFootY, Mathf.Min(ly, ry));
                maxLeftY = Mathf.Max(maxLeftY, ly);
                peakTurnDamp = Mathf.Max(peakTurnDamp, comp.CurrentHairTurnDamping01);
            }

            Assert.That(minFootY, Is.GreaterThanOrEqualTo(0.125f));
            Assert.That(maxLeftY - minFootY, Is.GreaterThan(0.14f));
            Assert.That(peakTurnDamp, Is.GreaterThan(0.25f));

            dance.ExitDanceMode();
            yield return null;
        }

        [UnityTest]
        public IEnumerator StudioPlayMode_Upgrade2_AistMultiPhrasePlayback_ZeroGc_PhraseSeamsAndFloorGuard_WorkCleanly()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);

            Transform rootTf = bridge.AvatarRoot.transform;
            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            Assert.That(hips, Is.Not.Null);
            Assert.That(lFoot, Is.Not.Null);
            Assert.That(rFoot, Is.Not.Null);

            (string id, float seamCenterSec)[] checks =
            {
                (MiyukiDanceController.CozyPopGrooveId, 8.0f),
                (MiyukiDanceController.CrystalIdolStepId, 16.0f),
                (MiyukiDanceController.MellowSwayId, 8.0f),
            };
            foreach (var chk in checks)
            {
                dance.EnterDanceMode(chk.id, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
                for (int i = 0; i < 26 && dance.IsDanceCrossFading; i++)
                {
                    dance.StepDancePose(1f / 60f);
                    yield return null;
                }
                Assert.That(dance.IsDanceCrossFading, Is.False);

                dance.StepDancePose(1f / 60f);
                Assert.That(() =>
                {
                    dance.StepDancePose(1f / 60f);
                }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory());

                dance.PreviewDanceAtTime(chk.id, chk.seamCenterSec - 0.30f, DanceStageMode.CozyRoomOpenFloor, dynamicMvCam: false);
                dance.SetExternalTimeDrive(true, chk.seamCenterSec - 0.30f);
                Quaternion prevHips = hips.localRotation;
                float maxHipsStepDeg = 0f;
                float minFootY = float.MaxValue;
                for (int f = 1; f <= 36; f++)
                {
                    dance.SetExternalTimeDrive(true, chk.seamCenterSec - 0.30f + (f / 60f));
                    dance.StepDancePose(1f / 60f);
                    maxHipsStepDeg = Mathf.Max(maxHipsStepDeg, Quaternion.Angle(prevHips, hips.localRotation));
                    prevHips = hips.localRotation;
                    minFootY = Mathf.Min(minFootY, Mathf.Min(lFoot.position.y, rFoot.position.y) - rootTf.position.y);
                }
                dance.SetExternalTimeDrive(false);
                Assert.That(maxHipsStepDeg, Is.LessThan(8.0f));
                Assert.That(minFootY, Is.GreaterThanOrEqualTo(0.125f));
            }

            // Rapid mid-spin restart & mid-crossfade switching parity stress test
            dance.PreviewDanceAtTime(MiyukiDanceController.CrystalIdolStepId, 5.45f, DanceStageMode.CozyRoomOpenFloor, dynamicMvCam: false);
            Quaternion prevStressHips = hips.localRotation;
            dance.SelectBuiltInRoutine(MiyukiDanceController.CrystalIdolStepId, autoPlayMusic: false);
            Assert.That(dance.IsDanceCrossFading, Is.True);
            float maxStressStepDeg = 0f;
            for (int f = 0; f < 5; f++)
            {
                dance.StepDancePose(1f / 60f);
                maxStressStepDeg = Mathf.Max(maxStressStepDeg, Quaternion.Angle(prevStressHips, hips.localRotation));
                prevStressHips = hips.localRotation;
            }
            dance.SelectBuiltInRoutine(MiyukiDanceController.MellowSwayId, autoPlayMusic: false);
            Assert.That(dance.IsDanceCrossFading, Is.True);
            for (int f = 0; f < 28 && dance.IsDanceCrossFading; f++)
            {
                dance.StepDancePose(1f / 60f);
                maxStressStepDeg = Mathf.Max(maxStressStepDeg, Quaternion.Angle(prevStressHips, hips.localRotation));
                prevStressHips = hips.localRotation;
            }
            Assert.That(dance.IsDanceCrossFading, Is.False);
            Assert.That(maxStressStepDeg, Is.LessThan(12.0f));

            dance.ExitDanceMode();
            yield return null;
        }

        [UnityTest]
        public IEnumerator StudioPlayMode_Upgrade3_KpopMvCamera_ZeroGc_AndBroadcastStyles_WorkCleanly()
        {
            SceneManager.LoadScene("SampleScene", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            var camDir = bridge != null ? bridge.CameraDirector : null;
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);
            Assert.That(camDir, Is.Not.Null);

            dance.EnterDanceMode(MiyukiDanceController.CrystalIdolStepId, DanceStageMode.CrystalHoloStage, autoPlayMusic: false);
            camDir.SetDynamicMvCamera(true);
            camDir.SetMvCameraStyle(DanceMvCameraStyle.KpopChoreoBroadcast);
            for (int i = 0; i < 26 && dance.IsDanceCrossFading; i++)
            {
                dance.StepDancePose(1f / 60f);
                yield return null;
            }
            Assert.That(dance.IsDanceCrossFading, Is.False);
            dance.StepDancePose(1f / 60f);
            Assert.That(() =>
            {
                dance.StepDancePose(1f / 60f);
            }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory(),
                "Studio Upgrade 3 KpopChoreoBroadcast step must allocate ZERO GC memory.");

            camDir.SetMvCameraStyle(DanceMvCameraStyle.StudioChoomOneTake);
            for (int i = 0; i < 6; i++)
            {
                dance.StepDancePose(1f / 60f);
                yield return null;
            }
            Assert.That(() =>
            {
                dance.StepDancePose(1f / 60f);
            }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory(),
                "Studio Upgrade 3 StudioChoomOneTake step must allocate ZERO GC memory.");

            for (int shot = 0; shot < MiyukiCameraDirector.BuiltInMvShotCount; shot++)
            {
                camDir.PreviewMvShot(shot, 0.5f, bridge.GetHipsWorldPosition());
                yield return null;
            }

            camDir.SetMvCameraStyle(DanceMvCameraStyle.KpopChoreoBroadcast);
            dance.ExitDanceMode();
            yield return null;
            Assert.That(camDir.CurrentRollDeg, Is.EqualTo(0f).Within(1e-4f));
        }

        private static byte[] BuildStudioPlayModeIkSpinVmd()
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);

            void WriteAscii(string s, int len)
            {
                byte[] b = new byte[len];
                byte[] src = System.Text.Encoding.ASCII.GetBytes(s);
                Array.Copy(src, b, Math.Min(src.Length, len));
                bw.Write(b);
            }
            void WriteKf(byte[] name, uint frame, float px, float py, float pz, Quaternion q, byte[] interp)
            {
                byte[] b = new byte[15];
                Array.Copy(name, b, Math.Min(name.Length, 15));
                bw.Write(b);
                bw.Write(frame);
                bw.Write(px); bw.Write(py); bw.Write(pz);
                bw.Write(q.x); bw.Write(q.y); bw.Write(q.z); bw.Write(q.w);
                bw.Write(interp);
            }

            WriteAscii("Vocaloid Motion Data 0002", 30);
            WriteAscii("StudioPlayIkSpin", 20);

            byte[] rootName = { 0x91, 0x53, 0x82, 0xC4, 0x82, 0xCC, 0x90, 0x65 };
            byte[] centerName = { 0x83, 0x5A, 0x83, 0x93, 0x83, 0x5E, 0x81, 0x5B };
            byte[] leftFootIk = { 0x8D, 0xB6, 0x91, 0xAB, 0x82, 0x68, 0x82, 0x6A };
            byte[] rightFootIk = { 0x89, 0x45, 0x91, 0xAB, 0x82, 0x68, 0x82, 0x6A };
            byte[] leftToeIk = { 0x8D, 0xB6, 0x82, 0xC2, 0x82, 0xDC, 0x90, 0xE6, 0x82, 0x68, 0x82, 0x6A };

            byte[] lin = new byte[64];
            for (int a = 0; a < 4; a++) { lin[a] = 20; lin[4 + a] = 20; lin[8 + a] = 107; lin[12 + a] = 107; }

            bw.Write((uint)19);
            WriteKf(rootName, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(rootName, 30, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(rootName, 38, 0f, 0f, 0f, Quaternion.Euler(0f, 90f, 0f), lin);
            WriteKf(rootName, 45, 0f, 0f, 0f, Quaternion.Euler(0f, 180f, 0f), lin);
            WriteKf(rootName, 53, 0f, 0f, 0f, Quaternion.Euler(0f, 270f, 0f), lin);
            WriteKf(rootName, 60, 0f, 0f, 0f, Quaternion.Euler(0f, 359f, 0f), lin);
            WriteKf(rootName, 72, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(centerName, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(centerName, 15, 0f, -0.35f, 0f, Quaternion.identity, lin);
            WriteKf(centerName, 45, 0f, -1.6f, 0f, Quaternion.identity, lin);
            WriteKf(centerName, 72, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(leftFootIk, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(leftFootIk, 15, -0.8f, 2.8f, -3.0f, Quaternion.Euler(18f, 0f, 0f), lin);
            WriteKf(leftFootIk, 30, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(leftFootIk, 72, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(rightFootIk, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(rightFootIk, 72, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(leftToeIk, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(leftToeIk, 15, 0f, 0.8f, 0f, Quaternion.identity, lin);

            bw.Write((uint)0);
            bw.Write((uint)0);
            return ms.ToArray();
        }
    }
}
