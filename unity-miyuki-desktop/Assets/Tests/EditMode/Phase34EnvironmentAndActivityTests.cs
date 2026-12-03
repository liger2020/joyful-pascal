using System;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Storage;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UniVRM10;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    public class Phase34EnvironmentAndActivityTests
    {
        private const string ScenePath = "Assets/Scenes/DesktopCompanion.unity";

        [SetUp]
        public void OpenScene()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        [Test]
        public void WorkPeriod_AllFiveModes_AndAutoHourMapping_WorkDeterministically()
        {
            var env = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            Assert.That(env, Is.Not.Null);

            env.SetWorkPeriod(WorkPeriod.Morning, immediate: true);
            Color morningSky = env.CurrentEvaluatedState.skyTopColor;
            float morningLamp = env.CurrentEvaluatedState.deskLampIntensity;

            env.SetWorkPeriod(WorkPeriod.Noon, immediate: true);
            Color noonSky = env.CurrentEvaluatedState.skyTopColor;
            float noonLamp = env.CurrentEvaluatedState.deskLampIntensity;

            env.SetWorkPeriod(WorkPeriod.Sunset, immediate: true);
            Color sunsetHorizon = env.CurrentEvaluatedState.skyHorizonColor;
            float sunsetLamp = env.CurrentEvaluatedState.deskLampIntensity;

            env.SetWorkPeriod(WorkPeriod.Night, immediate: true);
            Color nightSky = env.CurrentEvaluatedState.skyTopColor;
            float nightLamp = env.CurrentEvaluatedState.deskLampIntensity;

            Assert.That(Vector4.Distance((Vector4)morningSky, (Vector4)nightSky), Is.GreaterThan(0.25f));
            Assert.That(Vector4.Distance((Vector4)noonSky, (Vector4)sunsetHorizon), Is.GreaterThan(0.25f));
            Assert.That(noonLamp, Is.LessThan(morningLamp));
            Assert.That(sunsetLamp, Is.GreaterThan(morningLamp));
            Assert.That(nightLamp, Is.GreaterThan(sunsetLamp));

            env.SetWorkPeriod(WorkPeriod.Auto, immediate: true);
            env.SetClockOverrideForTests(() => new DateTime(2026, 5, 1, 7, 30, 0));
            Assert.That(env.ResolvedWorkPeriod, Is.EqualTo(WorkPeriod.Morning));

            env.SetClockOverrideForTests(() => new DateTime(2026, 5, 1, 13, 0, 0));
            Assert.That(env.ResolvedWorkPeriod, Is.EqualTo(WorkPeriod.Noon));

            env.SetClockOverrideForTests(() => new DateTime(2026, 5, 1, 18, 15, 0));
            Assert.That(env.ResolvedWorkPeriod, Is.EqualTo(WorkPeriod.Sunset));

            env.SetClockOverrideForTests(() => new DateTime(2026, 5, 1, 22, 30, 0));
            Assert.That(env.ResolvedWorkPeriod, Is.EqualTo(WorkPeriod.Night));
        }

        [Test]
        public void WeatherPreset_AllSixPresets_ToggleEmittersAndRainGlassShader()
        {
            var env = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(env, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);

            bridge.SetBackdropPreset("Cozy Study Desk");

            GameObject cozyRoot = GameObject.Find("CozyStudyDeskRoot");
            Assert.That(cozyRoot, Is.Not.Null);

            WeatherPreset[] presets =
            {
                WeatherPreset.Clear,
                WeatherPreset.LightRain,
                WeatherPreset.Snowflakes,
                WeatherPreset.CherryBlossoms,
                WeatherPreset.ShootingStars,
                WeatherPreset.Fireworks
            };

            foreach (WeatherPreset p in presets)
            {
                env.SetWeatherPreset(p, immediate: true);
                env.SimulateWeatherForPreview(1.4f);
                foreach (WeatherPreset other in new[]
                {
                    WeatherPreset.LightRain,
                    WeatherPreset.Snowflakes,
                    WeatherPreset.CherryBlossoms,
                    WeatherPreset.ShootingStars,
                    WeatherPreset.Fireworks
                })
                {
                    ParticleSystem ps = env.GetEmitter(other);
                    Assert.That(ps, Is.Not.Null, $"Missing emitter for {other}");
                    Assert.That(ps.transform.IsChildOf(cozyRoot.transform), Is.False, "Weather VFX must sit outside CozyStudyDeskRoot");
                    Assert.That(ps.gameObject.activeSelf, Is.EqualTo(other == p), $"Unexpected active state for {other} when {p} is selected");
                }
            }

            // Verify LightRain turns on window-glass rain shader, and Clear turns it off
            MeshRenderer glassMr = GameObject.Find("Window_Glass")?.GetComponent<MeshRenderer>();
            Assert.That(glassMr, Is.Not.Null);
            Material glassMat = glassMr.sharedMaterial;
            Assert.That(glassMat, Is.Not.Null);

            env.SetWeatherPreset(WeatherPreset.LightRain, immediate: true);
            env.SimulateWeatherForPreview(1.6f);
            Assert.That(glassMat.GetFloat("_RainGlassIntensity"), Is.GreaterThan(0.8f));

            env.SetWeatherPreset(WeatherPreset.Fireworks, immediate: true);
            env.SimulateWeatherForPreview(1.6f);
            Assert.That(glassMat.GetFloat("_WeatherGlowIntensity"), Is.GreaterThan(0.05f));

            env.SetWeatherPreset(WeatherPreset.Clear, immediate: true);
            env.SimulateWeatherForPreview(0.5f);
            Assert.That(glassMat.GetFloat("_RainGlassIntensity"), Is.LessThan(0.01f));
        }

        [Test]
        public void SettingsPersistence_RoundTripsWorkPeriodAndWeatherPreset_AndSanitizesCorruptValues()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase34SettingsTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var repo = new DesktopStateRepository(tempDir);
                CompanionSettingsDto dto = repo.LoadCompanionSettings();
                dto.workPeriod = "Sunset";
                dto.weatherPreset = "Cherry Blossoms";
                repo.SaveCompanionSettings(dto);

                var repo2 = new DesktopStateRepository(tempDir);
                CompanionSettingsDto loaded = repo2.LoadCompanionSettings();
                Assert.That(loaded.workPeriod, Is.EqualTo("Sunset"));
                Assert.That(loaded.weatherPreset, Is.EqualTo("Cherry Blossoms"));

                string json = CompanionBackupSerializer.ExportJson(repo2.ExportBackupBundle());
                Assert.That(json, Does.Contain("Sunset"));
                Assert.That(json, Does.Contain("Cherry Blossoms"));
                Assert.That(CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto imported, out _), Is.True);
                Assert.That(imported.settings.workPeriod, Is.EqualTo("Sunset"));
                Assert.That(imported.settings.weatherPreset, Is.EqualTo("Cherry Blossoms"));

                Assert.That(CompanionBackupSerializer.NormalizeWorkPeriod("bogus-time"), Is.EqualTo("Auto"));
                Assert.That(CompanionBackupSerializer.NormalizeWeatherPreset("hurricane"), Is.EqualTo("Clear"));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        }

        [Test]
        public void SeatedTypingCad_MultiTimestampBoneAndFingerMotion_IsNonAliased_WithPropClearance()
        {
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(activity, Is.Not.Null);

            bridge.ResolveReferences();
            var anim = bridge.AvatarRoot.GetComponentInChildren<Animator>(true);
            Transform rIdx3 = anim.GetBoneTransform(HumanBodyBones.RightIndexDistal);
            Transform lIdx3 = anim.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
            Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform plushie = GameObject.Find("Prop_Plushie")?.transform;
            Transform teacup = GameObject.Find("Prop_Teacup")?.transform;
            Assert.That(rIdx3, Is.Not.Null);
            Assert.That(lIdx3, Is.Not.Null);
            Assert.That(plushie, Is.Not.Null);
            Assert.That(teacup, Is.Not.Null);

            float[] stamps = { 0.05f, 0.37f, 0.91f, 1.83f };
            var rPositions = new Vector3[stamps.Length];
            var lPositions = new Vector3[stamps.Length];
            for (int i = 0; i < stamps.Length; i++)
            {
                activity.PreviewActivityAtTime(MiyukiActivityState.WorkingFocus, stamps[i]);
                rPositions[i] = rIdx3.position;
                lPositions[i] = lIdx3.position;

                // Palms down above keyboard & clear of plushie/teacup
                Assert.That(rHand.position.y, Is.InRange(0.73f, 0.84f));
                Assert.That(lHand.position.y, Is.InRange(0.73f, 0.84f));
                Assert.That(Vector3.Distance(lHand.position, plushie.position), Is.GreaterThan(0.10f));
                Assert.That(Vector3.Distance(rHand.position, teacup.position), Is.GreaterThan(0.08f));
            }

            float maxDeltaR = 0f;
            float maxDeltaL = 0f;
            for (int i = 1; i < stamps.Length; i++)
            {
                maxDeltaR = Mathf.Max(maxDeltaR, Vector3.Distance(rPositions[i], rPositions[i - 1]));
                maxDeltaL = Mathf.Max(maxDeltaL, Vector3.Distance(lPositions[i], lPositions[i - 1]));
            }
            Assert.That(maxDeltaR, Is.GreaterThan(0.004f), "Right finger tips must move across timestamps");
            Assert.That(maxDeltaL, Is.GreaterThan(0.004f), "Left finger tips must move across timestamps");
        }

        [Test]
        public void SeatedSipTea_TeacupGripDriftUnderTwoMillimeters_AndCleanSaucerReturn()
        {
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(activity, Is.Not.Null);

            bridge.ResolveReferences();
            activity.PreviewActivityAtTime(MiyukiActivityState.SippingTea, 0.0f);
            Vector3 restPos = activity.TeacupTransform.position;
            Assert.That(activity.IsHoldingTeacup, Is.False);

            // Sip peak (t = 2.25s of 4.5s)
            activity.PreviewActivityAtTime(MiyukiActivityState.SippingTea, 2.25f);
            Assert.That(activity.IsHoldingTeacup, Is.True);
            Assert.That(activity.MeasureTeacupGripDriftMeters(), Is.LessThan(0.002f));
            Assert.That(Vector3.Distance(activity.TeacupTransform.position, restPos), Is.GreaterThan(0.15f));

            // Return to saucer (t = 4.45s of 4.5s)
            activity.PreviewActivityAtTime(MiyukiActivityState.SippingTea, 4.45f);
            Assert.That(activity.IsHoldingTeacup, Is.False);
            Assert.That(activity.MeasureTeacupSaucerOffsetMeters(), Is.LessThan(0.002f));
        }

        [Test]
        public void SeatedStretchYawn_DrivesYawnOpenAndSleepyHalfLid()
        {
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(activity, Is.Not.Null);

            bridge.ResolveReferences();
            activity.PreviewActivityAtTime(MiyukiActivityState.BreakStretch, 2.1f);

            SkinnedMeshRenderer faceSmr = null;
            foreach (var smr in bridge.AvatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.name.IndexOf("Face", StringComparison.OrdinalIgnoreCase) >= 0) { faceSmr = smr; break; }
            }
            Assert.That(faceSmr, Is.Not.Null);

            int idxYawn = faceSmr.sharedMesh.GetBlendShapeIndex("yawnOpen");
            int idxOh = faceSmr.sharedMesh.GetBlendShapeIndex("Face.M_F00_000_00_Fcl_MTH_O");
            int idxSleep = faceSmr.sharedMesh.GetBlendShapeIndex("sleepyHalfLid");
            Assert.That(idxYawn >= 0 || idxOh >= 0, Is.True);
            Assert.That(idxSleep, Is.GreaterThanOrEqualTo(0));

            float mouthWeight = Mathf.Max(
                idxYawn >= 0 ? faceSmr.GetBlendShapeWeight(idxYawn) : 0f,
                idxOh >= 0 ? faceSmr.GetBlendShapeWeight(idxOh) : 0f);
            Assert.That(mouthWeight, Is.GreaterThan(15f));
            Assert.That(faceSmr.GetBlendShapeWeight(idxSleep), Is.GreaterThan(15f));
        }

        [Test]
        public void CameraDirector_AllFourViews_HaveExpectedFovAndBackgroundOnlyBokeh()
        {
            var camDir = UnityEngine.Object.FindAnyObjectByType<MiyukiCameraDirector>();
            var vol = UnityEngine.Object.FindAnyObjectByType<Volume>();
            Camera cam = Camera.main;
            Assert.That(camDir, Is.Not.Null);
            Assert.That(vol, Is.Not.Null);
            Assert.That(cam, Is.Not.Null);
            Assert.That(vol.sharedProfile.TryGet<DepthOfField>(out var dof), Is.True);

            camDir.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
            Assert.That(cam.fieldOfView, Is.EqualTo(28f).Within(0.05f));
            Assert.That(camDir.IsBackgroundBokehEnabled, Is.False);
            Assert.That(dof.active, Is.False);

            camDir.SetView(CameraViewAngle.ThreeQuarterWork, "upper", immediate: true);
            Assert.That(cam.fieldOfView, Is.EqualTo(28f).Within(0.05f));
            Assert.That(cam.transform.position.x, Is.LessThan(-0.4f));
            Assert.That(dof.active, Is.False);

            camDir.SetView(CameraViewAngle.DeskHeadRestAsmr, "face", immediate: true);
            Assert.That(cam.fieldOfView, Is.EqualTo(26f).Within(0.05f));
            Assert.That(camDir.IsBackgroundBokehEnabled, Is.True);
            Assert.That(dof.active, Is.True);
            Assert.That(dof.mode.value, Is.EqualTo(DepthOfFieldMode.Gaussian));
            Assert.That(dof.gaussianStart.value, Is.GreaterThan(1.5f), "Miyuki (~0.71m away) must remain inside crisp foreground");

            camDir.SetView(CameraViewAngle.Standing, "full", immediate: true);
            Assert.That(cam.fieldOfView, Is.EqualTo(28f).Within(0.05f));
            Assert.That(dof.active, Is.False);

            // Restore FrontSeated default
            camDir.SetView(CameraViewAngle.FrontSeated, "upper", immediate: true);
        }

        [Test]
        public void CozyStudyDesk_RoomWallsFaceInward_AndWeatherEmittersStayBehindWindowOpening()
        {
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var env = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(env, Is.Not.Null);
            bridge.SetBackdropPreset("Cozy Study Desk");

            MeshFilter archMf = GameObject.Find("Room_Architecture")?.GetComponent<MeshFilter>();
            Assert.That(archMf, Is.Not.Null);
            Assert.That(archMf.sharedMesh, Is.Not.Null);
            Vector3[] normals = archMf.sharedMesh.normals;
            bool hasInwardBackWallNormal = false;
            for (int i = 0; i < normals.Length; i++)
            {
                if (normals[i].z > 0.9f)
                {
                    hasInwardBackWallNormal = true;
                    break;
                }
            }
            Assert.That(hasInwardBackWallNormal, Is.True, "Room_Architecture back wall must face inward (+Z) to occlude outdoor weather.");

            foreach (WeatherPreset p in new[]
            {
                WeatherPreset.LightRain,
                WeatherPreset.Snowflakes,
                WeatherPreset.CherryBlossoms,
                WeatherPreset.ShootingStars,
                WeatherPreset.Fireworks
            })
            {
                ParticleSystem ps = env.GetEmitter(p);
                Assert.That(ps, Is.Not.Null);
                Assert.That(ps.transform.localPosition.z, Is.LessThan(-2.22f), $"{p} emitter must stay behind back wall z=-2.20");
                Assert.That(Mathf.Abs(ps.transform.localPosition.x), Is.LessThan(1.10f), $"{p} emitter X must sit inside window");
            }

            // Template clips must preserve localPositions & includesLowerBodyPose
            bool foundMellowWithHipsPos = false;
            foreach (var clip in bridge.GestureClipTemplates)
            {
                if (clip != null && string.Equals(clip.name, "Seated_Idle_Breathe", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.That(clip.includesLowerBodyPose, Is.True);
                    foreach (var tr in clip.tracks)
                    {
                        if (string.Equals(tr.humanoidBone, "hips", StringComparison.OrdinalIgnoreCase) &&
                            tr.localPositions != null && tr.localPositions.Length > 0)
                        {
                            foundMellowWithHipsPos = true;
                        }
                    }
                }
            }
            Assert.That(foundMellowWithHipsPos, Is.True, "GestureClipTemplates must preserve hips localPositions and includesLowerBodyPose.");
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

            var anim = bridge.AvatarRoot.GetComponentInChildren<Animator>(true);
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

            // Lean_Desk_Drape must engage on Miyuki_Sheer to pull lace cuffs back along wrists
            SkinnedMeshRenderer sheerSmr = null;
            foreach (var smr in bridge.AvatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.name.IndexOf("Sheer", StringComparison.OrdinalIgnoreCase) >= 0) { sheerSmr = smr; break; }
            }
            Assert.That(sheerSmr, Is.Not.Null);
            int leanIdx = sheerSmr.sharedMesh.GetBlendShapeIndex("Lean_Desk_Drape");
            Assert.That(leanIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(sheerSmr.GetBlendShapeWeight(leanIdx), Is.GreaterThanOrEqualTo(80f));

            // Top (left) hand emerges past cuff & drapes forward-outward over opposite right green sleeve
            Assert.That(lHand.position.x, Is.GreaterThan(0.03f));
            Assert.That(lHand.position.y, Is.InRange(0.76f, 0.81f));
            Assert.That(lIdx3.position.x, Is.GreaterThan(lHand.position.x + 0.06f));
            Assert.That(lIdx3.position.z, Is.GreaterThan(lHand.position.z));
            Assert.That(lIdx3.position.y, Is.GreaterThanOrEqualTo(0.715f));

            // HoloKeyboard must hide during AsmrHeadRest so forearms/right hand rest cleanly on desk mat, and restore in SeatedIdle
            GameObject holoKbd = GameObject.Find("HoloKeyboard");
            Assert.That(holoKbd == null || !holoKbd.activeInHierarchy, Is.True, "HoloKeyboard must be hidden during AsmrHeadRest.");

            // Lower (right) hand rests forward on camera-facing side of desk mat palm-down lightly touching mat
            Assert.That(rHand.position.x, Is.LessThan(-0.02f));
            Assert.That(rHand.position.y, Is.InRange(0.73f, 0.77f));
            Assert.That(rIdx3.position.z, Is.GreaterThan(rHand.position.z + 0.02f));
            Assert.That(rIdx3.position.y, Is.InRange(0.714f, 0.748f));
            Assert.That(rTh3.position.y, Is.GreaterThanOrEqualTo(0.714f));

            // Natural wrist alignment (no sharp backward kink)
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
        public void Phase3_RuntimeArmIk_BezierClearance_AndGazeSaccadeMicroBlink()
        {
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var ik = UnityEngine.Object.FindAnyObjectByType<MiyukiIkController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(ik, Is.Not.Null);

            bridge.ResolveReferences();
            bridge.EvaluateClipPoseImmediate("Seated_Typing_CAD", 0.5f);

            var anim = bridge.AvatarRoot.GetComponentInChildren<Animator>(true);
            Transform chest = anim.GetBoneTransform(HumanBodyBones.Chest);
            Transform uArmL = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform lArmL = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform handL = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform uArmR = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform lArmR = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform handR = anim.GetBoneTransform(HumanBodyBones.RightHand);
            Assert.That(chest, Is.Not.Null);
            Assert.That(handL, Is.Not.Null);
            Assert.That(handR, Is.Not.Null);

            Vector3 pinL = handL.position;
            Vector3 pinR = handR.position;
            Vector3 poleL = lArmL.position;
            Vector3 poleR = lArmR.position;
            Quaternion rotL = handL.rotation;
            Quaternion rotR = handR.rotation;

            // Simulate OrganicLayerEvaluator chest breathing tilt, verify analytic two-bone IK locks wrists cleanly
            ik.ConfigureArmIk(uArmL, lArmL, handL, uArmR, lArmR, handR);
            chest.localRotation *= Quaternion.Euler(4.5f, 1.8f, -1.2f);
            for (int f = 0; f < 30; f++)
            {
                ik.StepArmIk(0.016f, pinL, pinR, poleL, poleR, rotL, rotR, 1f, 1f, 0.728f);
            }
            Assert.That(Vector3.Distance(handL.position, pinL), Is.LessThan(0.004f), "Left wrist drifted under spine breathing.");
            Assert.That(Vector3.Distance(handR.position, pinR), Is.LessThan(0.004f), "Right wrist drifted under spine breathing.");

            // Verify +5cm Bezier wrist clearance arc across SeatedIdle -> AsmrHeadRest -> SippingTea -> WorkingFocus
            Vector3 halfTargetL = pinL + new Vector3(0.06f, 0.04f, 0f);
            float distBeforeHalf = Vector3.Distance(handL.position, halfTargetL);
            MiyukiIkController.SolveTwoBoneArmIkWorld(uArmL, lArmL, handL, halfTargetL, poleL, rotL, 0.5f);
            float distAfterHalf = Vector3.Distance(handL.position, halfTargetL);
            Assert.That(distAfterHalf, Is.EqualTo(distBeforeHalf * 0.5f).Within(0.004f), "Partial IK weight=0.5 must reach 50% linearly without double-attenuation.");
            MiyukiIkController.SolveTwoBoneArmIkWorld(uArmL, lArmL, handL, pinL, poleL, rotL, 1f);

            Vector3 goalL = pinL + new Vector3(0.04f, 0f, 0.02f);
            Vector3 goalR = pinR + new Vector3(-0.04f, 0f, 0.02f);
            ik.TriggerWristClearanceTransition(pinL, pinR, true, true, 0.34f, 0.05f);
            for (int f = 0; f < 10; f++)
            {
                ik.StepArmIk(0.017f, goalL, goalR, poleL, poleR, rotL, rotR, 1f, 1f, 0.728f);
            }
            float baseMidY = Mathf.Lerp(pinL.y, goalL.y, 0.5f);
            Assert.That(handL.position.y, Is.GreaterThan(baseMidY + 0.035f), "Wrist transition must lift along +5cm Bezier clearance arc.");

            // Verify >8 deg gaze shift triggers micro-blink
            int beforeCount = ik.SaccadeBlinkCount;
            ik.SetLookAtTarget(0f, 0f, true);
            ik.StepSaccades(0.35f);
            ik.SetLookAtTarget(0.85f, 0f, true);
            Assert.That(ik.SaccadeBlinkCount, Is.GreaterThan(beforeCount), "Gaze shift > 8 deg must trigger micro-blink.");
            Assert.That(ik.CurrentSaccadeMicroBlinkWeight, Is.GreaterThan(0.05f));
        }

        [Test]
        public void Phase3_SpringBoneCapsuleColliders_AndDeskPlane_RegisteredOnHairAndGoldCords()
        {
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            bridge.ResolveReferences();

            var vrm = bridge.AvatarRoot.GetComponentInChildren<Vrm10Instance>(true);
            Assert.That(vrm, Is.Not.Null);
            Assert.That(vrm.SpringBone, Is.Not.Null);

            bool checkedSide = false;
            bool checkedWisp = false;
            bool checkedBack = false;
            bool checkedGoldCord = false;

            foreach (var sp in vrm.SpringBone.Springs)
            {
                if (sp == null || sp.ColliderGroups == null) continue;
                bool hasLowerArm = false;
                bool hasDeskPlane = false;
                bool hasChestChain = false;
                foreach (var g in sp.ColliderGroups)
                {
                    if (g == null) continue;
                    if (g.Name == "CG_BodyLeftLowerArm" || g.Name == "CG_BodyRightLowerArm") hasLowerArm = true;
                    if (g.Name == "CG_BodyChestChain") hasChestChain = true;
                    if (g.Name == "CG_StageDeskTopPlane" && g.Colliders != null && g.Colliders.Count > 0 &&
                        g.Colliders[0].ColliderType == VRM10SpringBoneColliderTypes.Plane)
                    {
                        hasDeskPlane = true;
                    }
                }

                bool isCord = sp.Name != null && sp.Name.IndexOf("GoldCord", StringComparison.OrdinalIgnoreCase) >= 0;
                if (sp.Joints != null)
                {
                    foreach (var j in sp.Joints)
                    {
                        if (j != null && j.name.IndexOf("J_Sec_Cord", StringComparison.OrdinalIgnoreCase) >= 0) isCord = true;
                    }
                }

                if (sp.Name != null && sp.Name.IndexOf("HairSide", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    checkedSide = true;
                    Assert.That(hasLowerArm && hasDeskPlane && hasChestChain, Is.True, $"{sp.Name} missing forearm/chest/desk plane colliders.");
                }
                else if (sp.Name != null && sp.Name.IndexOf("HairWisp", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    checkedWisp = true;
                    Assert.That(hasLowerArm && hasDeskPlane && hasChestChain, Is.True, $"{sp.Name} missing forearm/chest/desk plane colliders.");
                }
                else if (sp.Name != null && sp.Name.IndexOf("HairBack", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    checkedBack = true;
                    Assert.That(hasLowerArm && hasDeskPlane && hasChestChain, Is.True, $"{sp.Name} missing forearm/chest/desk plane colliders.");
                }
                if (isCord)
                {
                    checkedGoldCord = true;
                    Assert.That(hasLowerArm && hasDeskPlane && hasChestChain, Is.True, $"GoldCord {sp.Name} missing body/desk plane colliders.");
                }
            }

            Assert.That(checkedSide, Is.True, "Missing HairSide springs.");
            Assert.That(checkedWisp, Is.True, "Missing HairWisp springs.");
            Assert.That(checkedBack, Is.True, "Missing HairBack springs.");
            Assert.That(checkedGoldCord, Is.True, "Missing GoldCord (J_Sec_Cord*) springs.");
        }

        [Test]
        public void Phase4_SipTeaAndStretchYawn_DriveSoftEyeSquints()
        {
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(activity, Is.Not.Null);

            bridge.ResolveReferences();
            SkinnedMeshRenderer faceSmr = null;
            foreach (var smr in bridge.AvatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.name.IndexOf("Face", StringComparison.OrdinalIgnoreCase) >= 0) { faceSmr = smr; break; }
            }
            Assert.That(faceSmr, Is.Not.Null);
            int halfLidIdx = faceSmr.sharedMesh.GetBlendShapeIndex("sleepyHalfLid");
            Assert.That(halfLidIdx, Is.GreaterThanOrEqualTo(0));

            activity.PreviewActivityAtTime(MiyukiActivityState.SippingTea, 2.25f);
            Assert.That(faceSmr.GetBlendShapeWeight(halfLidIdx), Is.GreaterThanOrEqualTo(50f), "SippingTea sip peak must engage 0.65 soft eye squint.");

            activity.PreviewActivityAtTime(MiyukiActivityState.BreakStretch, 2.0f);
            Assert.That(faceSmr.GetBlendShapeWeight(halfLidIdx), Is.GreaterThanOrEqualTo(50f), "BreakStretch yawn peak must engage 0.68 soft eye squint.");
        }

        [Test]
        public void Phase56_Round3Props_GiLightmaps_WindowKey_SpotLamp_AndSdfWeatherAtlas_AreActive()
        {
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var env = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            var activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(env, Is.Not.Null);
            Assert.That(activity, Is.Not.Null);

            bridge.SetBackdropPreset("Cozy Study Desk");
            GameObject cozy = GameObject.Find("CozyStudyDeskRoot");
            Assert.That(cozy, Is.Not.Null);

            string[] round3Objects =
            {
                "Bookshelf_BooksAndKeepsakes",
                "Window_HeaderFairyLights",
                "WindowLightShafts_Desk",
                "Prop_Notebook",
                "Prop_FountainPen",
                "Prop_Coaster",
                "TeacupSteamParticles",
                "ForearmShadow_L",
                "ForearmShadow_R"
            };
            foreach (string objName in round3Objects)
            {
                Transform tf = null;
                foreach (Transform t in cozy.GetComponentsInChildren<Transform>(true))
                {
                    if (string.Equals(t.name, objName, StringComparison.OrdinalIgnoreCase)) { tf = t; break; }
                }
                Assert.That(tf, Is.Not.Null, $"Missing Round 3 CozyStudyDesk object '{objName}'.");
            }

            // Stationery strictly outside |x| < 0.24m
            foreach (string statName in new[] { "Prop_Notebook", "Prop_FountainPen", "Prop_Coaster" })
            {
                var mr = GameObject.Find(statName)?.GetComponent<MeshRenderer>();
                Assert.That(mr, Is.Not.Null);
                Assert.That(mr.bounds.min.x >= 0.239f || mr.bounds.max.x <= -0.239f, Is.True,
                    $"{statName} bounds [{mr.bounds.min.x:F3}, {mr.bounds.max.x:F3}] must stay strictly outside |x| < 0.24m.");
            }

            // Prop_DeskPlant clear of HoloMonitor_Main
            var plantMr = GameObject.Find("Prop_DeskPlant")?.GetComponent<MeshRenderer>();
            var mainMonMr = GameObject.Find("HoloMonitor_Main")?.GetComponent<MeshRenderer>();
            Assert.That(plantMr, Is.Not.Null);
            Assert.That(mainMonMr, Is.Not.Null);
            Assert.That(plantMr.bounds.Intersects(mainMonMr.bounds), Is.False, "Prop_DeskPlant must not clip HoloMonitor_Main.");

            // Prop_Plushie vertex-color outline weights & HoloMonitor_Sub distinct texture + spin
            var plushMf = GameObject.Find("Prop_Plushie")?.GetComponent<MeshFilter>();
            Assert.That(plushMf, Is.Not.Null);
            Assert.That(plushMf.sharedMesh.colors.Length, Is.GreaterThan(100), "Prop_Plushie must carry COLOR_0 outline suppression weights.");

            var subMonMr = GameObject.Find("HoloMonitor_Sub")?.GetComponent<MeshRenderer>();
            Assert.That(subMonMr, Is.Not.Null);
            bool hasSubSpin = false;
            bool hasSubTelemetry = false;
            foreach (var m in subMonMr.sharedMaterials)
            {
                if (m == null) continue;
                if (m.HasProperty("_HoloSpinSpeed") && m.GetFloat("_HoloSpinSpeed") > 0.1f) hasSubSpin = true;
                if (m.mainTexture != null && m.mainTexture.name.IndexOf("SubTelemetry", StringComparison.OrdinalIgnoreCase) >= 0) hasSubTelemetry = true;
            }
            Assert.That(hasSubTelemetry, Is.True, "HoloMonitor_Sub must use distinct Holo_SubTelemetryAlpha texture.");
            Assert.That(hasSubSpin, Is.True, "HoloMonitor_Sub must have rotating UV ring (_HoloSpinSpeed > 0.1).");

            // Full-Room UV2 GI Lightmaps on all 5 room architecture objects
            foreach (string giObj in new[] { "Room_Architecture", "Window_FrameAndCurtains", "Desk_Chair", "Desk_Body", "Room_FloorAndRug" })
            {
                var mf = GameObject.Find(giObj)?.GetComponent<MeshFilter>();
                var mr = GameObject.Find(giObj)?.GetComponent<MeshRenderer>();
                Assert.That(mf, Is.Not.Null);
                Assert.That(mr, Is.Not.Null);
                Assert.That(mf.sharedMesh.uv2.Length, Is.EqualTo(mf.sharedMesh.vertexCount), $"{giObj} must export UV2 lightmap coordinates.");
                Assert.That(mr.sharedMaterial.GetFloat("_UseGiLightmap"), Is.EqualTo(1f), $"{giObj} material must enable _UseGiLightmap.");
                Assert.That(mr.sharedMaterial.GetTexture("_GiDayMap"), Is.Not.Null);
                Assert.That(mr.sharedMaterial.GetTexture("_GiSunsetMap"), Is.Not.Null);
                Assert.That(mr.sharedMaterial.GetTexture("_GiNightMap"), Is.Not.Null);
            }

            // Physically motivated window key + shadowed Night Spot DeskLamp + 4-quadrant SDF weather atlas
            var keyLight = GameObject.Find("KeyLight")?.GetComponent<Light>();
            var lampLight = GameObject.Find("DeskLampLight")?.GetComponent<Light>();
            Assert.That(keyLight, Is.Not.Null);
            Assert.That(lampLight, Is.Not.Null);

            env.SetWorkPeriod(WorkPeriod.Morning, immediate: true);
            Assert.That(keyLight.transform.position.z, Is.LessThan(-1.5f), "Morning KeyLight must originate from the window side.");

            env.SetWorkPeriod(WorkPeriod.Night, immediate: true);
            Assert.That(lampLight.type, Is.EqualTo(LightType.Spot), "Night DeskLampLight must be a Spot light.");
            Assert.That(lampLight.shadows, Is.Not.EqualTo(LightShadows.None), "Night DeskLampLight must cast shadows.");
            Assert.That(lampLight.cookie, Is.Not.Null, "Night DeskLampLight must use soft radial Spot cookie.");

            var sakuraPs = env.GetEmitter(WeatherPreset.CherryBlossoms);
            Assert.That(sakuraPs, Is.Not.Null);
            Assert.That(sakuraPs.textureSheetAnimation.enabled, Is.True);
            Assert.That(sakuraPs.textureSheetAnimation.numTilesX, Is.EqualTo(2));
            Assert.That(sakuraPs.textureSheetAnimation.numTilesY, Is.EqualTo(2));
            var sakuraPsr = sakuraPs.GetComponent<ParticleSystemRenderer>();
            Assert.That(sakuraPsr.sharedMaterial.mainTexture.width, Is.EqualTo(512));

            // Dynamic forearm contact shadow decals active when seated (SeatedIdle & WorkingFocus), hidden when standing
            activity.PreviewActivityAtTime(MiyukiActivityState.SeatedIdle, 0.5f);
            Assert.That(GameObject.Find("ForearmShadow_L").activeSelf, Is.True);
            activity.PreviewActivityAtTime(MiyukiActivityState.WorkingFocus, 1.0f);
            Assert.That(GameObject.Find("ForearmShadow_L").activeSelf, Is.True);
            activity.PreviewActivityAtTime(MiyukiActivityState.GreetingWave, 2.5f);
            Transform fsl = null;
            foreach (Transform t in cozy.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "ForearmShadow_L") { fsl = t; break; }
            }
            Assert.That(fsl, Is.Not.Null);
            Assert.That(fsl.gameObject.activeSelf, Is.False, "ForearmShadow_L must fade out when standing in GreetingWave.");

            // Verify Window_Glass clear-glass separation (no _BaseMap skyline bleed) & Prop_Coaster/Teacup open-rim integrity
            var glassMr = GameObject.Find("Window_Glass")?.GetComponent<MeshRenderer>();
            Assert.That(glassMr, Is.Not.Null);
            Assert.That(glassMr.sharedMaterial.GetFloat("_GlassMode"), Is.EqualTo(1f));
            Assert.That(glassMr.sharedMaterial.GetTexture("_BaseMap"), Is.Null, "Clear Window_Glass must not bind skyline onto _BaseMap.");

            var coasterMr = GameObject.Find("Prop_Coaster")?.GetComponent<MeshRenderer>();
            Assert.That(coasterMr, Is.Not.Null);
            Assert.That(coasterMr.sharedMaterials[0].mainTexture, Is.Not.Null, "Prop_Coaster cork surface must carry coaster_atlas texture.");
        }
    }
}
