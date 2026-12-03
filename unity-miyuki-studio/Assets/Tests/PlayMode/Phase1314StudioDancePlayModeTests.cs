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
    }
}
