using System;
using JoyfulPascal.Companion;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UniVRM10;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    public class Phase34StudioTests
    {
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";

        [SetUp]
        public void OpenScene()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        [Test]
        public void WorkPeriod_AndWeatherEmitters_WorkAndStayOutsideCozyDeskRoot()
        {
            var env = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(env, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);

            bridge.SetBackdropPreset("Cozy Study Desk");
            GameObject cozyRoot = GameObject.Find("CozyStudyDeskRoot");
            Assert.That(cozyRoot, Is.Not.Null);

            env.SetWorkPeriod(WorkPeriod.Auto, immediate: true);
            env.SetClockOverrideForTests(() => new DateTime(2026, 5, 1, 8, 15, 0));
            Assert.That(env.ResolvedWorkPeriod, Is.EqualTo(WorkPeriod.Morning));
            env.SetClockOverrideForTests(() => new DateTime(2026, 5, 1, 21, 15, 0));
            Assert.That(env.ResolvedWorkPeriod, Is.EqualTo(WorkPeriod.Night));

            foreach (WeatherPreset preset in Enum.GetValues(typeof(WeatherPreset)))
            {
                env.SetWeatherPreset(preset, immediate: true);
                env.SimulateWeatherForPreview(1.4f);
                foreach (WeatherPreset emitterKind in new[]
                {
                    WeatherPreset.LightRain,
                    WeatherPreset.Snowflakes,
                    WeatherPreset.CherryBlossoms,
                    WeatherPreset.ShootingStars,
                    WeatherPreset.Fireworks
                })
                {
                    ParticleSystem ps = env.GetEmitter(emitterKind);
                    Assert.That(ps, Is.Not.Null);
                    Assert.That(ps.transform.IsChildOf(cozyRoot.transform), Is.False);
                    Assert.That(ps.gameObject.activeSelf, Is.EqualTo(emitterKind == preset));
                }
            }
        }

        [Test]
        public void BridgeDispatchCommand_RoutesPhase3AndPhase4Commands_AndDrivesSipTea()
        {
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var env = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            var camDir = UnityEngine.Object.FindAnyObjectByType<MiyukiCameraDirector>();
            var activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            var vol = UnityEngine.Object.FindAnyObjectByType<Volume>();

            Assert.That(bridge, Is.Not.Null);
            Assert.That(env, Is.Not.Null);
            Assert.That(camDir, Is.Not.Null);
            Assert.That(activity, Is.Not.Null);

            bridge.DispatchCommand("{\"method\":\"setWorkPeriod\",\"args\":{\"period\":\"Sunset\"}}");
            Assert.That(env.CurrentWorkPeriod, Is.EqualTo(WorkPeriod.Sunset));

            bridge.DispatchCommand("{\"method\":\"setWeatherPreset\",\"args\":{\"preset\":\"Light Rain\"}}");
            Assert.That(env.CurrentWeatherPreset, Is.EqualTo(WeatherPreset.LightRain));

            bridge.DispatchCommand("{\"method\":\"setCameraView\",\"args\":{\"preset\":\"Desk Head-Rest ASMR Close-Up\"}}");
            Assert.That(camDir.CurrentView, Is.EqualTo(CameraViewAngle.DeskHeadRestAsmr));
            Assert.That(Camera.main.fieldOfView, Is.EqualTo(26f).Within(0.05f));
            Assert.That(vol.sharedProfile.TryGet<DepthOfField>(out var dof) && dof.active, Is.True);

            bridge.DispatchCommand("{\"method\":\"setCameraView\",\"args\":{\"preset\":\"Front Seated\"}}");
            Assert.That(Camera.main.fieldOfView, Is.EqualTo(28f).Within(0.05f));
            Assert.That(dof.active, Is.False);

            // Verify SipTea teacup grip drift < 2mm and clean saucer return
            activity.PreviewActivityAtTime(MiyukiActivityState.SippingTea, 2.25f);
            Assert.That(activity.IsHoldingTeacup, Is.True);
            Assert.That(activity.MeasureTeacupGripDriftMeters(), Is.LessThan(0.002f));

            activity.PreviewActivityAtTime(MiyukiActivityState.SippingTea, 4.45f);
            Assert.That(activity.IsHoldingTeacup, Is.False);
            Assert.That(activity.MeasureTeacupSaucerOffsetMeters(), Is.LessThan(0.002f));
        }

        [Test]
        public void AsmrHeadRest_Option1Hands_EmergeCleanlyOntoSleeveAndDeskMatWithNaturalWrists()
        {
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(activity, Is.Not.Null);

            bridge.ResolveReferences();
            activity.PreviewActivityAtTime(MiyukiActivityState.AsmrHeadRest, 1.5f);

            var anim = bridge.GetComponentInChildren<Animator>(true);
            Assert.That(anim, Is.Not.Null);

            Transform lLo = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform lMid1 = anim.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
            Transform lIdx3 = anim.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
            Transform rLo = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            Transform rMid1 = anim.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            Transform rIdx3 = anim.GetBoneTransform(HumanBodyBones.RightIndexDistal);
            Transform rTh3 = anim.GetBoneTransform(HumanBodyBones.RightThumbDistal);

            Assert.That(lLo, Is.Not.Null);
            Assert.That(lHand, Is.Not.Null);
            Assert.That(lMid1, Is.Not.Null);
            Assert.That(lIdx3, Is.Not.Null);
            Assert.That(rLo, Is.Not.Null);
            Assert.That(rHand, Is.Not.Null);
            Assert.That(rMid1, Is.Not.Null);
            Assert.That(rIdx3, Is.Not.Null);
            Assert.That(rTh3, Is.Not.Null);

            SkinnedMeshRenderer sheerSmr = null;
            foreach (var smr in bridge.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.name.IndexOf("Sheer", StringComparison.OrdinalIgnoreCase) >= 0) { sheerSmr = smr; break; }
            }
            Assert.That(sheerSmr, Is.Not.Null);
            int leanIdx = sheerSmr.sharedMesh.GetBlendShapeIndex("Lean_Desk_Drape");
            Assert.That(leanIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(sheerSmr.GetBlendShapeWeight(leanIdx), Is.GreaterThanOrEqualTo(80f));

            Assert.That(lHand.position.x, Is.GreaterThan(0.03f));
            Assert.That(lHand.position.y, Is.InRange(0.76f, 0.81f));
            Assert.That(lIdx3.position.x, Is.GreaterThan(lHand.position.x + 0.06f));
            Assert.That(lIdx3.position.z, Is.GreaterThan(lHand.position.z));
            Assert.That(lIdx3.position.y, Is.GreaterThanOrEqualTo(0.715f));

            GameObject holoKbd = GameObject.Find("HoloKeyboard");
            Assert.That(holoKbd == null || !holoKbd.activeInHierarchy, Is.True, "HoloKeyboard must be hidden during AsmrHeadRest.");

            Assert.That(rHand.position.x, Is.LessThan(-0.02f));
            Assert.That(rHand.position.y, Is.InRange(0.73f, 0.77f));
            Assert.That(rIdx3.position.z, Is.GreaterThan(rHand.position.z + 0.02f));
            Assert.That(rIdx3.position.y, Is.InRange(0.714f, 0.748f));
            Assert.That(rTh3.position.y, Is.GreaterThanOrEqualTo(0.714f));

            float leftWristDeg = Vector3.Angle(lHand.position - lLo.position, lMid1.position - lHand.position);
            float rightWristDeg = Vector3.Angle(rHand.position - rLo.position, rMid1.position - rHand.position);
            Assert.That(leftWristDeg, Is.LessThan(40f), $"Left wrist kink too sharp: {leftWristDeg:F1} deg");
            Assert.That(rightWristDeg, Is.LessThan(35f), $"Right wrist kink too sharp: {rightWristDeg:F1} deg");

            activity.PreviewActivityAtTime(MiyukiActivityState.SeatedIdle, 0.5f);
            if (holoKbd != null)
            {
                Assert.That(holoKbd.activeSelf, Is.True, "HoloKeyboard must restore when leaving AsmrHeadRest.");
            }
        }

        [Test]
        public void Phase34_RuntimeArmIk_BezierClearance_GazeBlink_AndGoldCordColliders()
        {
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var ik = UnityEngine.Object.FindAnyObjectByType<MiyukiIkController>();
            var activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(ik, Is.Not.Null);
            Assert.That(activity, Is.Not.Null);

            bridge.ResolveReferences();
            bridge.EvaluateClipPoseImmediate("Seated_Typing_CAD", 0.5f);

            var anim = bridge.GetComponentInChildren<Animator>(true);
            Transform chest = anim.GetBoneTransform(HumanBodyBones.Chest);
            Transform uArmL = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform lArmL = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform handL = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform uArmR = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform lArmR = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform handR = anim.GetBoneTransform(HumanBodyBones.RightHand);

            Vector3 pinL = handL.position;
            Vector3 pinR = handR.position;
            Vector3 poleL = lArmL.position;
            Vector3 poleR = lArmR.position;
            Quaternion rotL = handL.rotation;
            Quaternion rotR = handR.rotation;

            ik.ConfigureArmIk(uArmL, lArmL, handL, uArmR, lArmR, handR);
            chest.localRotation *= Quaternion.Euler(4.5f, 1.8f, -1.2f);
            for (int f = 0; f < 30; f++)
            {
                ik.StepArmIk(0.016f, pinL, pinR, poleL, poleR, rotL, rotR, 1f, 1f, 0.728f);
            }
            Assert.That(Vector3.Distance(handL.position, pinL), Is.LessThan(0.004f));
            Assert.That(Vector3.Distance(handR.position, pinR), Is.LessThan(0.004f));

            Vector3 goalL = pinL + new Vector3(0.04f, 0f, 0.02f);
            Vector3 goalR = pinR + new Vector3(-0.04f, 0f, 0.02f);
            ik.TriggerWristClearanceTransition(pinL, pinR, true, true, 0.34f, 0.05f);
            for (int f = 0; f < 10; f++)
            {
                ik.StepArmIk(0.017f, goalL, goalR, poleL, poleR, rotL, rotR, 1f, 1f, 0.728f);
            }
            Assert.That(handL.position.y, Is.GreaterThan(Mathf.Lerp(pinL.y, goalL.y, 0.5f) + 0.035f));

            int beforeCount = ik.SaccadeBlinkCount;
            ik.SetLookAtTarget(0f, 0f, true);
            ik.StepSaccades(0.35f);
            ik.SetLookAtTarget(0.85f, 0f, true);
            Assert.That(ik.SaccadeBlinkCount, Is.GreaterThan(beforeCount));

            var vrm = bridge.GetComponentInChildren<Vrm10Instance>(true);
            Assert.That(vrm, Is.Not.Null);
            bool checkedGoldCord = false;
            foreach (var sp in vrm.SpringBone.Springs)
            {
                if (sp?.Joints == null || sp.ColliderGroups == null) continue;
                bool isCord = sp.Name != null && sp.Name.IndexOf("GoldCord", StringComparison.OrdinalIgnoreCase) >= 0;
                foreach (var j in sp.Joints)
                {
                    if (j != null && j.name.IndexOf("J_Sec_Cord", StringComparison.OrdinalIgnoreCase) >= 0) isCord = true;
                }
                if (isCord)
                {
                    checkedGoldCord = true;
                    bool hasPlane = false;
                    foreach (var g in sp.ColliderGroups)
                    {
                        if (g != null && g.Name == "CG_StageDeskTopPlane") hasPlane = true;
                    }
                    Assert.That(hasPlane, Is.True);
                }
            }
            Assert.That(checkedGoldCord, Is.True);

            activity.PreviewActivityAtTime(MiyukiActivityState.SippingTea, 2.25f);
            SkinnedMeshRenderer faceSmr = null;
            foreach (var smr in bridge.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.name.IndexOf("Face", StringComparison.OrdinalIgnoreCase) >= 0) { faceSmr = smr; break; }
            }
            int halfLidIdx = faceSmr.sharedMesh.GetBlendShapeIndex("sleepyHalfLid");
            Assert.That(faceSmr.GetBlendShapeWeight(halfLidIdx), Is.GreaterThanOrEqualTo(50f));
        }

        [Test]
        public void Phase56_Studio_Round3Props_GiLightmaps_SpotLamp_AndSdfWeatherAtlas_AreSynced()
        {
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var env = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(env, Is.Not.Null);

            bridge.SetBackdropPreset("Cozy Study Desk");
            GameObject cozy = GameObject.Find("CozyStudyDeskRoot");
            Assert.That(cozy, Is.Not.Null);

            foreach (string giObj in new[] { "Room_Architecture", "Window_FrameAndCurtains", "Desk_Chair", "Desk_Body", "Room_FloorAndRug" })
            {
                var mf = GameObject.Find(giObj)?.GetComponent<MeshFilter>();
                var mr = GameObject.Find(giObj)?.GetComponent<MeshRenderer>();
                Assert.That(mf, Is.Not.Null);
                Assert.That(mr, Is.Not.Null);
                Assert.That(mf.sharedMesh.uv2.Length, Is.EqualTo(mf.sharedMesh.vertexCount));
                Assert.That(mr.sharedMaterial.GetFloat("_UseGiLightmap"), Is.EqualTo(1f));
            }

            foreach (string statName in new[] { "Prop_Notebook", "Prop_FountainPen", "Prop_Coaster" })
            {
                var mr = GameObject.Find(statName)?.GetComponent<MeshRenderer>();
                Assert.That(mr, Is.Not.Null);
                Assert.That(mr.bounds.min.x >= 0.239f || mr.bounds.max.x <= -0.239f, Is.True);
            }

            env.SetWorkPeriod(WorkPeriod.Night, immediate: true);
            var lampLight = GameObject.Find("DeskLampLight")?.GetComponent<Light>();
            Assert.That(lampLight, Is.Not.Null);
            Assert.That(lampLight.type, Is.EqualTo(LightType.Spot));
            Assert.That(lampLight.shadows, Is.Not.EqualTo(LightShadows.None));
            Assert.That(lampLight.cookie, Is.Not.Null);

            var sakuraPs = env.GetEmitter(WeatherPreset.CherryBlossoms);
            Assert.That(sakuraPs, Is.Not.Null);
            Assert.That(sakuraPs.textureSheetAnimation.enabled, Is.True);
            Assert.That(sakuraPs.GetComponent<ParticleSystemRenderer>().sharedMaterial.mainTexture.width, Is.EqualTo(512));

            var glassMr = GameObject.Find("Window_Glass")?.GetComponent<MeshRenderer>();
            Assert.That(glassMr, Is.Not.Null);
            Assert.That(glassMr.sharedMaterial.GetFloat("_GlassMode"), Is.EqualTo(1f));
            Assert.That(glassMr.sharedMaterial.GetTexture("_BaseMap"), Is.Null);
        }
    }
}
