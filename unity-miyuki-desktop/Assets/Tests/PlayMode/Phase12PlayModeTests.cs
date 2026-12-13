using System.Collections;
using System.Reflection;
using JoyfulPascal.Desktop.Avatar;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public sealed class Phase12PlayModeTests
    {
        [UnityTest]
        public IEnumerator DesktopScene_Phase12_SeatedPostureDrapesMicroExpressionsAndPresets_OperateCleanly()
        {
            DesktopCompanionApp.AutoInitializeOnAwake = false;
            try
            {
                SceneManager.LoadScene("DesktopCompanion", LoadSceneMode.Single);
                yield return null;
                yield return null;

                var bridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
                var backdrop = Object.FindAnyObjectByType<MiyukiBackdropController>();
                Assert.That(bridge, Is.Not.Null);
                Assert.That(backdrop, Is.Not.Null);

                Transform cozyRoot = backdrop.transform.Find("CozyStudyDeskRoot");
                Transform animeRoot = backdrop.transform.Find("AnimeRoomRoot");
                Transform stageRoot = backdrop.transform.Find("StudioStageRoot");
                Assert.That(cozyRoot, Is.Not.Null);
                Assert.That(animeRoot, Is.Not.Null);
                Assert.That(stageRoot, Is.Not.Null);

                // Enter Studio Cozy Study Desk preset
                bridge.SetDesktopOverlayMode(false);
                bridge.SetBackdropPreset("Cozy Study Desk");
                yield return null;
                yield return null;

                Assert.That(bridge.IsSeatedMode, Is.True);
                Assert.That(cozyRoot.gameObject.activeSelf, Is.True);
                Assert.That(animeRoot.gameObject.activeSelf, Is.False);
                Assert.That(stageRoot.gameObject.activeSelf, Is.False);

                float sitWeight = FindBlendShapeWeight(bridge, "Sit_Chair_Drape");
                Assert.That(sitWeight, Is.GreaterThanOrEqualTo(99f), "Sit_Chair_Drape must engage when seated.");

                Animator anim = bridge.GetComponentInChildren<Animator>(true);
                Transform hips = anim != null ? anim.GetBoneTransform(HumanBodyBones.Hips) : null;
                Transform leftHand = anim != null ? anim.GetBoneTransform(HumanBodyBones.LeftHand) : null;
                Transform leftFoot = anim != null ? anim.GetBoneTransform(HumanBodyBones.LeftFoot) : null;
                Assert.That(hips, Is.Not.Null);
                Assert.That(hips.position.y, Is.LessThan(0.65f), "Seated hips must drop onto 0.45m chair cushion (~0.57m).");
                Assert.That(leftHand, Is.Not.Null);
                Assert.That(leftHand.position.y, Is.GreaterThanOrEqualTo(0.72f), "Seated hands must clear above 0.71m desk surface.");
                Assert.That(leftFoot, Is.Not.Null);
                Assert.That(leftFoot.position.y, Is.LessThanOrEqualTo(0.16f), "Seated boots must rest on rug without floating.");

                // Verify micro-expressions drive mesh blendshapes and clear cleanly
                bridge.SetMicroExpression("cheekBlush", 0.8f);
                bridge.SetMicroExpression("softCatSmile", 0.6f);
                yield return null;
                Assert.That(FindBlendShapeWeight(bridge, "cheekBlush"), Is.EqualTo(80f).Within(1f));
                Assert.That(FindBlendShapeWeight(bridge, "softCatSmile"), Is.EqualTo(60f).Within(1f));

                bridge.ClearMicroExpressions();
                yield return null;
                Assert.That(FindBlendShapeWeight(bridge, "cheekBlush"), Is.EqualTo(0f).Within(0.1f));
                Assert.That(FindBlendShapeWeight(bridge, "softCatSmile"), Is.EqualTo(0f).Within(0.1f));

                // Switch to Studio Stage -> stands back up and hides CozyStudyDeskRoot
                bridge.SetBackdropPreset("Studio Stage");
                yield return null;
                Assert.That(bridge.IsSeatedMode, Is.False);
                Assert.That(cozyRoot.gameObject.activeSelf, Is.False);
                Assert.That(stageRoot.gameObject.activeSelf, Is.True);
                Assert.That(FindBlendShapeWeight(bridge, "Sit_Chair_Drape"), Is.EqualTo(0f).Within(0.1f));
                Assert.That(hips.position.y, Is.GreaterThan(0.80f), "Standing hips must return to standing height.");

                // Switch to Anime Room
                bridge.SetBackdropPreset("Anime Room");
                yield return null;
                Assert.That(animeRoot.gameObject.activeSelf, Is.True);
                Assert.That(stageRoot.gameObject.activeSelf, Is.False);
                Assert.That(bridge.IsSeatedMode, Is.False);

                // Switch to Transparent Overlay mode -> standing, transparent camera, backdrops hidden
                bridge.SetBackdropPreset("Cozy Study Desk");
                yield return null;
                bridge.SetDesktopOverlayMode(true);
                yield return null;
                Assert.That(bridge.IsSeatedMode, Is.False);
                Assert.That(cozyRoot.gameObject.activeSelf, Is.False);
                Assert.That(Camera.main != null && Camera.main.backgroundColor.a <= 0.01f, Is.True);

                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                DesktopCompanionApp.AutoInitializeOnAwake = true;
            }
        }

        [UnityTest]
        public IEnumerator DesktopScene_SecondaryAvatarSpawnedAtRuntime_DoesNotHijackPrimaryOrGlobals()
        {
            DesktopCompanionApp.AutoInitializeOnAwake = false;
            GameObject secondaryGo = null;
            try
            {
                SceneManager.LoadScene("DesktopCompanion", LoadSceneMode.Single);
                yield return null;
                yield return null;

                var primaryBridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
                var backdrop = Object.FindAnyObjectByType<MiyukiBackdropController>();
                var envDirector = Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
                Assert.That(primaryBridge, Is.Not.Null);
                Assert.That(backdrop, Is.Not.Null);
                Assert.That(envDirector, Is.Not.Null);

                primaryBridge.SetRoomRealismBlend(0.45f);
                MiyukiOutlineRenderFeature.SuppressOutlines = false;

                secondaryGo = new GameObject("SecondaryDesktopAvatarRuntime");
                var secondaryBridge = secondaryGo.AddComponent<MiyukiUnityBridge>();
                var secondaryWardrobe = secondaryGo.AddComponent<MiyukiWardrobeController>();
                var secondaryActivity = secondaryGo.AddComponent<MiyukiActivityController>();
                var secondaryDance = secondaryGo.AddComponent<MiyukiDanceController>();

                var secondaryCtx = new MiyukiAvatarContext
                {
                    AvatarId = "SecondaryDesktopAvatarRuntime",
                    IsPrimaryAvatar = false,
                    AvatarRoot = secondaryGo
                };
                secondaryBridge.BindContext(secondaryCtx);

                yield return null;

                Assert.That(backdrop.AvatarContext, Is.SameAs(primaryBridge.AvatarContext));
                Assert.That(envDirector.AvatarContext, Is.SameAs(primaryBridge.AvatarContext));
                Assert.That(envDirector.AvatarContext.IsPrimaryAvatar, Is.True);
                Assert.That(secondaryBridge.WardrobeController, Is.SameAs(secondaryWardrobe));
                Assert.That(secondaryBridge.WardrobeController, Is.Not.SameAs(primaryBridge.WardrobeController));
                Assert.That(secondaryBridge.ActivityController, Is.SameAs(secondaryActivity));
                Assert.That(secondaryBridge.ActivityController, Is.Not.SameAs(primaryBridge.ActivityController));
                Assert.That(secondaryBridge.DanceController, Is.SameAs(secondaryDance));
                Assert.That(secondaryBridge.DanceController, Is.Not.SameAs(primaryBridge.DanceController));

                const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
                Assert.That(typeof(MiyukiActivityController).GetField("cameraDirector", privateInstance)?.GetValue(secondaryActivity), Is.Null);
                Assert.That(typeof(MiyukiActivityController).GetField("teacupTransform", privateInstance)?.GetValue(secondaryActivity), Is.Null);
                Assert.That(typeof(MiyukiActivityController).GetField("saucerTransform", privateInstance)?.GetValue(secondaryActivity), Is.Null);
                Assert.That(typeof(MiyukiActivityController).GetField("deskChairTransform", privateInstance)?.GetValue(secondaryActivity), Is.Null);
                Assert.That(typeof(MiyukiActivityController).GetField("holoKeyboardTransform", privateInstance)?.GetValue(secondaryActivity), Is.Null);
                Assert.That(typeof(MiyukiActivityController).GetField("forearmShadowLeft", privateInstance)?.GetValue(secondaryActivity), Is.Null);
                Assert.That(typeof(MiyukiActivityController).GetField("forearmShadowRight", privateInstance)?.GetValue(secondaryActivity), Is.Null);
                Assert.That(typeof(MiyukiDanceController).GetField("backdropController", privateInstance)?.GetValue(secondaryDance), Is.Null);
                Assert.That(typeof(MiyukiDanceController).GetField("cameraDirector", privateInstance)?.GetValue(secondaryDance), Is.Null);

                Camera mainCam = Camera.main;
                Assert.That(mainCam, Is.Not.Null);
                Vector3 camPosBefore = mainCam.transform.position;
                Quaternion camRotBefore = mainCam.transform.rotation;
                float camFovBefore = mainCam.fieldOfView;
                Color camBgBefore = mainCam.backgroundColor;
                int camMaskBefore = mainCam.cullingMask;

                secondaryBridge.SetRoomRealismBlend(0.95f);
                secondaryBridge.SetAvatarRenderStyle("SemiRealisticPBR");
                secondaryBridge.SetCameraPreset("face");
                secondaryBridge.SetDesktopOverlayMode(true);
                secondaryBridge.SetArPassthrough(true);
                yield return null;

                Assert.That(Shader.GetGlobalFloat("_MiyukiRoomRealismBlend"), Is.EqualTo(0.45f).Within(1e-4f));
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);
                Assert.That(mainCam.transform.position, Is.EqualTo(camPosBefore));
                Assert.That(mainCam.transform.rotation, Is.EqualTo(camRotBefore));
                Assert.That(mainCam.fieldOfView, Is.EqualTo(camFovBefore).Within(1e-4f));
                Assert.That(mainCam.backgroundColor, Is.EqualTo(camBgBefore));
                Assert.That(mainCam.cullingMask, Is.EqualTo(camMaskBefore));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                if (secondaryGo != null) Object.Destroy(secondaryGo);
                Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", 0f);
                MiyukiOutlineRenderFeature.SuppressOutlines = false;
                DesktopCompanionApp.AutoInitializeOnAwake = true;
            }
        }

        private static float FindBlendShapeWeight(MiyukiUnityBridge bridge, string shapeName)
        {
            if (bridge == null) return -1f;
            var smrs = bridge.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var smr in smrs)
            {
                if (smr == null || smr.sharedMesh == null) continue;
                int idx = smr.sharedMesh.GetBlendShapeIndex(shapeName);
                if (idx >= 0)
                {
                    return smr.GetBlendShapeWeight(idx);
                }
            }
            return -1f;
        }
    }
}
