using System;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioPresetAndQualityTests
    {
        [Test]
        public void ParsePreset_NormalizesBothOptionsAndRejectsGarbageToDefault()
        {
            Assert.That(MiyukiBackdropController.ParsePreset("Cozy Study Desk"), Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));
            Assert.That(MiyukiBackdropController.ParsePreset("cozy_study_desk"), Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));
            Assert.That(MiyukiBackdropController.ParsePreset("Anime Room"), Is.EqualTo(StudioBackdropPreset.AnimeRoom));
            Assert.That(MiyukiBackdropController.ParsePreset("anime-room"), Is.EqualTo(StudioBackdropPreset.AnimeRoom));
            Assert.That(MiyukiBackdropController.ParsePreset("option a"), Is.EqualTo(StudioBackdropPreset.AnimeRoom));
            Assert.That(MiyukiBackdropController.ParsePreset("Studio Stage"), Is.EqualTo(StudioBackdropPreset.StudioStage));
            Assert.That(MiyukiBackdropController.ParsePreset("minimalist webgl"), Is.EqualTo(StudioBackdropPreset.StudioStage));
            Assert.That(MiyukiBackdropController.ParsePreset("option b"), Is.EqualTo(StudioBackdropPreset.StudioStage));
            Assert.That(MiyukiBackdropController.ParsePreset(null), Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));
            Assert.That(MiyukiBackdropController.ParsePreset("   "), Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));
            Assert.That(MiyukiBackdropController.ParsePreset("unknown_xyz"), Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));
        }

        [Test]
        public void BackdropController_SwitchesPresetsMoodsAndArVisibilityCleanly()
        {
            var host = new GameObject("TestBackdropHost");
            var cozyRoot = new GameObject("CozyStudyDeskRoot");
            var roomRoot = new GameObject("AnimeRoomRoot");
            var stageRoot = new GameObject("StudioStageRoot");
            cozyRoot.transform.SetParent(host.transform);
            roomRoot.transform.SetParent(host.transform);
            stageRoot.transform.SetParent(host.transform);

            var roomMat = new Material(Shader.Find("JoyfulPascal/AnimeRoomBackdrop"));
            var shaftMat = new Material(Shader.Find("JoyfulPascal/SoftRadialQuad"));
            var floorGlowMat = new Material(Shader.Find("JoyfulPascal/SoftRadialQuad"));
            var stageBgMat = new Material(Shader.Find("JoyfulPascal/AnimeStudioBackdrop"));
            var stageFloorMat = new Material(Shader.Find("JoyfulPascal/AnimeStudioStageFloor"));

            try
            {
                var ctrl = host.AddComponent<MiyukiBackdropController>();
                ctrl.ConfigureCozyDeskReferences(cozyRoot, null, null, null, null);
                ctrl.ConfigureReferences(
                    roomRoot, null, null, null,
                    roomMat, shaftMat, floorGlowMat, null,
                    stageRoot, stageBgMat, stageFloorMat, null, null);

                Assert.That(ctrl.ActivePreset, Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));
                Assert.That(cozyRoot.activeSelf, Is.True);
                Assert.That(roomRoot.activeSelf, Is.False);
                Assert.That(stageRoot.activeSelf, Is.False);

                ctrl.SetPreset("Studio Stage");
                Assert.That(ctrl.ActivePreset, Is.EqualTo(StudioBackdropPreset.StudioStage));
                Assert.That(cozyRoot.activeSelf, Is.False);
                Assert.That(roomRoot.activeSelf, Is.False);
                Assert.That(stageRoot.activeSelf, Is.True);

                ctrl.SetMoodPreset("Sunset Warmth");
                Assert.That(stageBgMat.GetColor("_CenterColor").r, Is.GreaterThan(0.3f));
                Assert.That(roomMat.GetColor("_TintColor").r, Is.GreaterThan(1.0f));

                ctrl.SetArHidden(true);
                Assert.That(cozyRoot.activeSelf, Is.False);
                Assert.That(roomRoot.activeSelf, Is.False);
                Assert.That(stageRoot.activeSelf, Is.False);

                ctrl.SetArHidden(false);
                Assert.That(cozyRoot.activeSelf, Is.False);
                Assert.That(roomRoot.activeSelf, Is.False);
                Assert.That(stageRoot.activeSelf, Is.True);

                ctrl.TogglePreset();
                Assert.That(ctrl.ActivePreset, Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));
                Assert.That(cozyRoot.activeSelf, Is.True);
                Assert.That(roomRoot.activeSelf, Is.False);
                Assert.That(stageRoot.activeSelf, Is.False);

                ctrl.TogglePreset();
                Assert.That(ctrl.ActivePreset, Is.EqualTo(StudioBackdropPreset.AnimeRoom));
                Assert.That(cozyRoot.activeSelf, Is.False);
                Assert.That(roomRoot.activeSelf, Is.True);
                Assert.That(stageRoot.activeSelf, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(roomMat);
                UnityEngine.Object.DestroyImmediate(shaftMat);
                UnityEngine.Object.DestroyImmediate(floorGlowMat);
                UnityEngine.Object.DestroyImmediate(stageBgMat);
                UnityEngine.Object.DestroyImmediate(stageFloorMat);
            }
        }

        [Test]
        public void Bridge_SetBackdropPresetAndDispatchCommand_TogglePresetsAndArMode()
        {
            var host = new GameObject("BridgeHost");
            var backdropGo = new GameObject("MiyukiStudioBackdrop");
            var cozyRoot = new GameObject("CozyStudyDeskRoot");
            var roomRoot = new GameObject("AnimeRoomRoot");
            var stageRoot = new GameObject("StudioStageRoot");
            var shadowPlane = new GameObject("ShadowCatcherPlane");
            cozyRoot.transform.SetParent(backdropGo.transform);
            roomRoot.transform.SetParent(backdropGo.transform);
            stageRoot.transform.SetParent(backdropGo.transform);

            try
            {
                var ctrl = backdropGo.AddComponent<MiyukiBackdropController>();
                ctrl.ConfigureCozyDeskReferences(cozyRoot, null, null, null, null);
                ctrl.ConfigureReferences(roomRoot, null, null, null, null, null, null, null, stageRoot, null, null, null, null);

                var bridge = host.AddComponent<MiyukiUnityBridge>();
                var so = new SerializedObject(bridge);
                so.FindProperty("backdropController").objectReferenceValue = ctrl;
                so.FindProperty("studioBackdrop").objectReferenceValue = backdropGo;
                so.FindProperty("shadowCatcherPlane").objectReferenceValue = shadowPlane;
                so.ApplyModifiedPropertiesWithoutUndo();

                bridge.DispatchCommand("{\"method\":\"setBackdropPreset\",\"args\":{\"preset\":\"Studio Stage\"}}");
                Assert.That(bridge.CurrentBackdropPreset, Is.EqualTo("Studio Stage"));
                Assert.That(stageRoot.activeSelf, Is.True);
                Assert.That(roomRoot.activeSelf, Is.False);

                bridge.SetEnvironmentPreset("AR Desk Mode");
                Assert.That(bridge.IsArPassthrough, Is.True);
                Assert.That(backdropGo.activeSelf, Is.False);
                Assert.That(shadowPlane.activeSelf, Is.True);

                bridge.SetEnvironmentPreset("Studio Dark");
                Assert.That(bridge.IsArPassthrough, Is.False);
                Assert.That(backdropGo.activeSelf, Is.True);
                Assert.That(shadowPlane.activeSelf, Is.False);
                Assert.That(stageRoot.activeSelf, Is.True);

                bridge.CycleBackdropPreset();
                Assert.That(bridge.CurrentBackdropPreset, Is.EqualTo("Cozy Study Desk"));
                Assert.That(cozyRoot.activeSelf, Is.True);
                Assert.That(roomRoot.activeSelf, Is.False);
                Assert.That(stageRoot.activeSelf, Is.False);

                bridge.CycleBackdropPreset();
                Assert.That(bridge.CurrentBackdropPreset, Is.EqualTo("Anime Room"));
                Assert.That(roomRoot.activeSelf, Is.True);
                Assert.That(cozyRoot.activeSelf, Is.False);
                Assert.That(stageRoot.activeSelf, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(backdropGo);
                UnityEngine.Object.DestroyImmediate(shadowPlane);
            }
        }

        [Test]
        public void UrpSetupAndPersistedVolumeProfile_AreNonBlownOutAndDoFDisabled()
        {
            var go = new GameObject("TestUrpSetup");
            var tempProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            var keyGo = new GameObject("TempKey");
            var keyLight = keyGo.AddComponent<Light>();
            try
            {
                var urp = go.AddComponent<MiyukiUrpSetup>();
                Assert.That(urp.useCalibratedStudioLook, Is.True);
                Assert.That(urp.dofMode, Is.EqualTo(DepthOfFieldMode.Off));
                Assert.That(urp.bloomThreshold, Is.GreaterThanOrEqualTo(1.05f));
                Assert.That(urp.bloomIntensity, Is.LessThanOrEqualTo(0.30f));
                Assert.That(urp.keyIntensity, Is.LessThanOrEqualTo(1.0f));
                Assert.That(urp.ambientSkyIntensity, Is.LessThanOrEqualTo(0.70f));

                var urpSo = new SerializedObject(urp);
                urpSo.FindProperty("profile").objectReferenceValue = tempProfile;
                urpSo.FindProperty("keyLight").objectReferenceValue = keyLight;
                urpSo.ApplyModifiedPropertiesWithoutUndo();

                urp.ApplyStudioSetup();
                Assert.That(tempProfile.TryGet<DepthOfField>(out var calDof), Is.True);
                Assert.That(calDof.active, Is.False);
                Assert.That(tempProfile.TryGet<Bloom>(out var calBloom), Is.True);
                Assert.That(calBloom.threshold.value, Is.GreaterThanOrEqualTo(1.05f));
                Assert.That(keyLight.intensity, Is.LessThanOrEqualTo(1.0f));

                urp.useCalibratedStudioLook = false;
                urp.ApplyStudioSetup();
                Assert.That(calDof.active, Is.True);
                Assert.That(calDof.mode.value, Is.EqualTo(DepthOfFieldMode.Gaussian));
                Assert.That(calBloom.threshold.value, Is.EqualTo(MiyukiUrpSetup.BaselineBloomThreshold).Within(0.001f));
                Assert.That(keyLight.intensity, Is.EqualTo(MiyukiUrpSetup.BaselineKeyIntensity).Within(0.001f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(keyGo);
                UnityEngine.Object.DestroyImmediate(tempProfile);
            }

            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Models/Generated/MiyukiStudioProfile.asset");
            Assert.That(profile, Is.Not.Null);
            Assert.That(profile.components.Count, Is.GreaterThanOrEqualTo(4));
            foreach (var comp in profile.components)
            {
                Assert.That(comp, Is.Not.Null, "MiyukiStudioProfile.asset must not contain null component slots.");
            }
            Assert.That(profile.TryGet<DepthOfField>(out var dof), Is.True);
            Assert.That(dof.active, Is.False);
            Assert.That(profile.TryGet<Tonemapping>(out var tone), Is.True);
            Assert.That(tone.mode.value, Is.EqualTo(TonemappingMode.Neutral));
        }

        [Test]
        public void SampleScene_HasSwitchablePresets_CurledFingerIdle_AndBackdropTexture()
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity", OpenSceneMode.Single);
            Assert.That(scene.IsValid(), Is.True);

            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            Assert.That(backdrop, Is.Not.Null);
            Assert.That(backdrop.transform.Find("CozyStudyDeskRoot"), Is.Not.Null);
            Assert.That(backdrop.transform.Find("AnimeRoomRoot"), Is.Not.Null);
            Assert.That(backdrop.transform.Find("StudioStageRoot"), Is.Not.Null);
            Assert.That(backdrop.transform.Find("ShadowCatcherPlane"), Is.Not.Null);

            var farBackdrop = backdrop.transform.Find("AnimeRoomRoot/FarRoomBackdrop");
            Assert.That(farBackdrop, Is.Not.Null);
            Assert.That(farBackdrop.forward.z, Is.LessThan(-0.99f), "FarRoomBackdrop quad front normal (-forward) must face +Z so illustration is un-mirrored.");
            Assert.That(farBackdrop.right.x, Is.LessThan(-0.99f), "FarRoomBackdrop +U must run screen-left (+X) to screen-right (-X).");
            var mr = farBackdrop.GetComponent<MeshRenderer>();
            Assert.That(mr != null && mr.sharedMaterial != null && mr.sharedMaterial.mainTexture != null, Is.True);
            Assert.That(mr.sharedMaterial.mainTexture.width, Is.GreaterThanOrEqualTo(2048), "AnimeRoom backdrop texture must be 2K+.");

            var contactShadow = backdrop.transform.Find("AnimeRoomRoot/RoomFloorAnchor/RoomContactShadow");
            Assert.That(contactShadow, Is.Not.Null, "RoomContactShadow must be anchored under stationary RoomFloorAnchor.");
            Assert.That(contactShadow.position.y, Is.EqualTo(0.002f).Within(0.0005f));

            var idleClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Models/Generated/Animations/Idle.anim");
            Assert.That(idleClip, Is.Not.Null);
            var bindings = AnimationUtility.GetCurveBindings(idleClip);
            bool hasLeftFinger = false;
            bool hasRightFinger = false;
            foreach (var b in bindings)
            {
                if (b.path.Contains("L_Index1")) hasLeftFinger = true;
                if (b.path.Contains("R_Index1")) hasRightFinger = true;
            }
            Assert.That(hasLeftFinger, Is.True, "Idle.anim must include left-hand finger curl curves.");
            Assert.That(hasRightFinger, Is.True, "Idle.anim must include right-hand finger curl curves.");
        }
    }
}
