using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion.Tests.PlayMode
{
    public sealed class StudioPresetPlayModeTests
    {
        private Keyboard _testKeyboard;

        [TearDown]
        public void TearDown()
        {
            if (_testKeyboard != null)
            {
                InputSystem.RemoveDevice(_testKeyboard);
                _testKeyboard = null;
            }
        }

        [UnityTest]
        public IEnumerator SampleScene_PresetSwitcherHud_HotkeyB_And_25DParallax_OperateCleanly()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("Assets/Scenes/SampleScene.unity", LoadSceneMode.Single);
            while (!loadOp.isDone)
            {
                yield return null;
            }
            yield return null;
            yield return null;

            var bridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var backdrop = Object.FindAnyObjectByType<MiyukiBackdropController>();
            var switcher = Object.FindAnyObjectByType<MiyukiStudioPresetSwitcher>();
            var urpSetup = Object.FindAnyObjectByType<MiyukiUrpSetup>();

            Assert.That(bridge, Is.Not.Null);
            Assert.That(backdrop, Is.Not.Null);
            Assert.That(switcher, Is.Not.Null);
            Assert.That(urpSetup, Is.Not.Null);

            // Verify URP DoF disabled & Neutral tonemapping in Play Mode
            var volume = urpSetup.GetComponent<Volume>();
            Assert.That(volume != null && volume.sharedProfile != null, Is.True);
            Assert.That(volume.sharedProfile.TryGet<DepthOfField>(out var dof) && !dof.active, Is.True);
            Assert.That(volume.sharedProfile.TryGet<Tonemapping>(out var tone) && tone.mode.value == TonemappingMode.Neutral, Is.True);

            // Verify HUD buttons exist and start synced with Cozy Study Desk (new default)
            GameObject hudCanvas = GameObject.Find("MiyukiPresetSwitcherCanvas");
            Assert.That(hudCanvas, Is.Not.Null);
            Button cozyBtn = hudCanvas.transform.Find("PresetPillBar/Cozy Study Desk")?.GetComponent<Button>();
            Button roomBtn = hudCanvas.transform.Find("PresetPillBar/2.5D Anime Room")?.GetComponent<Button>();
            Button stageBtn = hudCanvas.transform.Find("PresetPillBar/Studio Stage")?.GetComponent<Button>();
            Button moodBtn = hudCanvas.transform.Find("PresetPillBar/Mood: Studio Dark")?.GetComponent<Button>();
            Button camBtn = hudCanvas.transform.Find("PresetPillBar/Cam: upper")?.GetComponent<Button>();
            Assert.That(cozyBtn, Is.Not.Null);
            Assert.That(roomBtn, Is.Not.Null);
            Assert.That(stageBtn, Is.Not.Null);
            Assert.That(moodBtn, Is.Not.Null);
            Assert.That(camBtn, Is.Not.Null);

            Transform cozyRoot = backdrop.transform.Find("CozyStudyDeskRoot");
            Transform animeRoot = backdrop.transform.Find("AnimeRoomRoot");
            Transform stageRoot = backdrop.transform.Find("StudioStageRoot");
            Transform farBackdrop = backdrop.transform.Find("AnimeRoomRoot/FarRoomBackdrop");
            Transform shafts = backdrop.transform.Find("AnimeRoomRoot/WindowLightShafts");
            Transform fgGroup = backdrop.transform.Find("AnimeRoomRoot/ForegroundParallax");
            Transform contactShadow = backdrop.transform.Find("AnimeRoomRoot/RoomFloorAnchor/RoomContactShadow");

            Assert.That(cozyRoot != null && cozyRoot.gameObject.activeSelf, Is.True);
            Assert.That(animeRoot != null && !animeRoot.gameObject.activeSelf, Is.True);
            Assert.That(stageRoot != null && !stageRoot.gameObject.activeSelf, Is.True);
            Assert.That(bridge.IsSeatedMode, Is.True);
            Assert.That(farBackdrop != null && farBackdrop.forward.z < -0.99f && farBackdrop.right.x < -0.99f, Is.True, "FarRoomBackdrop quad front normal (-forward) must face +Z (un-mirrored).");
            Assert.That(contactShadow, Is.Not.Null);

            // Exercise HUD Studio Stage -> Anime Room -> Cozy Study Desk clicks
            stageBtn.onClick.Invoke();
            yield return null;
            Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.StudioStage));
            Assert.That(bridge.CurrentBackdropPreset, Is.EqualTo("Studio Stage"));
            Assert.That(stageRoot.gameObject.activeSelf, Is.True);
            Assert.That(animeRoot.gameObject.activeSelf, Is.False);
            Assert.That(cozyRoot.gameObject.activeSelf, Is.False);
            Assert.That(bridge.IsSeatedMode, Is.False);

            roomBtn.onClick.Invoke();
            yield return null;
            Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.AnimeRoom));
            Assert.That(animeRoot.gameObject.activeSelf, Is.True);
            Assert.That(stageRoot.gameObject.activeSelf, Is.False);
            Assert.That(cozyRoot.gameObject.activeSelf, Is.False);

            cozyBtn.onClick.Invoke();
            yield return null;
            Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));
            Assert.That(cozyRoot.gameObject.activeSelf, Is.True);
            Assert.That(animeRoot.gameObject.activeSelf, Is.False);
            Assert.That(stageRoot.gameObject.activeSelf, Is.False);
            Assert.That(bridge.IsSeatedMode, Is.True);

            // Exercise B hotkey via InputSystem (configure IgnoreFocus for headless/batchmode PlayMode test)
            InputSettings.UpdateMode prevUpdateMode = InputSystem.settings.updateMode;
            InputSettings.BackgroundBehavior prevBgBehavior = InputSystem.settings.backgroundBehavior;
#if UNITY_EDITOR
            InputSettings.EditorInputBehaviorInPlayMode prevEditorBehavior = InputSystem.settings.editorInputBehaviorInPlayMode;
#endif
            try
            {
                InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
                InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
                _testKeyboard = InputSystem.AddDevice<Keyboard>();
                InputSystem.EnableDevice(_testKeyboard);
                _testKeyboard.MakeCurrent();

                InputSystem.QueueStateEvent(_testKeyboard, new KeyboardState(Key.B));
                InputSystem.Update();
                yield return null;
                Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.AnimeRoom));

                InputSystem.QueueStateEvent(_testKeyboard, new KeyboardState());
                InputSystem.Update();
                yield return null;

                InputSystem.QueueStateEvent(_testKeyboard, new KeyboardState(Key.B));
                InputSystem.Update();
                yield return null;
                Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.StudioStage));

                InputSystem.QueueStateEvent(_testKeyboard, new KeyboardState());
                InputSystem.Update();
                yield return null;

                InputSystem.QueueStateEvent(_testKeyboard, new KeyboardState(Key.B));
                InputSystem.Update();
                yield return null;
                Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));
            }
            finally
            {
                InputSystem.settings.updateMode = prevUpdateMode;
                InputSystem.settings.backgroundBehavior = prevBgBehavior;
#if UNITY_EDITOR
                InputSystem.settings.editorInputBehaviorInPlayMode = prevEditorBehavior;
#endif
            }

            // Switch to Anime Room to verify 2.5D parallax while RoomContactShadow stays grounded at y=0.002
            roomBtn.onClick.Invoke();
            yield return null;
            moodBtn.onClick.Invoke();
            yield return null;
            Assert.That(bridge.CurrentEnvironmentPreset, Is.EqualTo("Daylight Sun"));
            Assert.That(moodBtn.GetComponentInChildren<Text>().text, Is.EqualTo("Mood: Daylight Sun"));

            Vector3 farBefore = farBackdrop.localPosition;
            Vector3 fgBefore = fgGroup.localPosition;

            camBtn.onClick.Invoke(); // switches upper -> full
            float deadline = Time.realtimeSinceStartup + 0.65f;
            while (Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(bridge.CurrentCameraPreset, Is.EqualTo("full"));
            Assert.That(camBtn.GetComponentInChildren<Text>().text, Is.EqualTo("Cam: full"));

            // Parallax planes must move smoothly with vertical/depth delta while grounded shadow NEVER lifts off y=0.002
            Assert.That(Mathf.Abs(fgGroup.localPosition.y - fgBefore.y), Is.GreaterThan(0.005f), "ForegroundParallax should respond to camera shift.");
            Assert.That(Mathf.Abs(fgGroup.localPosition.y - fgBefore.y), Is.GreaterThan(Mathf.Abs(farBackdrop.localPosition.y - farBefore.y)), "Foreground parallax must exceed far backdrop parallax.");
            Assert.That(contactShadow.position.y, Is.EqualTo(0.002f).Within(0.0005f), "RoomContactShadow must stay grounded on y=0.002.");
            Assert.That(contactShadow.position.x, Is.EqualTo(0f).Within(0.0005f));
            Assert.That(contactShadow.position.z, Is.EqualTo(0f).Within(0.0005f));

            // Exercise AR Desk Mode and return
            cozyBtn.onClick.Invoke();
            yield return null;
            bridge.SetEnvironmentPreset("AR Desk Mode");
            yield return null;
            Assert.That(bridge.IsArPassthrough, Is.True);
            Assert.That(cozyRoot.gameObject.activeSelf, Is.False);
            Assert.That(animeRoot.gameObject.activeSelf, Is.False);
            Assert.That(stageRoot.gameObject.activeSelf, Is.False);

            bridge.SetEnvironmentPreset("Studio Dark");
            yield return null;
            Assert.That(bridge.IsArPassthrough, Is.False);
            Assert.That(cozyRoot.gameObject.activeSelf, Is.True);

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator SampleScene_SecondaryAvatarSpawnedAtRuntime_DoesNotHijackPrimaryOrGlobals()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("Assets/Scenes/SampleScene.unity", LoadSceneMode.Single);
            while (!loadOp.isDone)
            {
                yield return null;
            }
            yield return null;
            yield return null;

            var primaryBridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var backdrop = Object.FindAnyObjectByType<MiyukiBackdropController>();
            var envDirector = Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            Assert.That(primaryBridge, Is.Not.Null);
            Assert.That(backdrop, Is.Not.Null);
            Assert.That(envDirector, Is.Not.Null);

            primaryBridge.SetRoomRealismBlend(0.35f);
            MiyukiOutlineRenderFeature.SuppressOutlines = false;

            GameObject secondaryGo = new GameObject("SecondaryAvatarRuntime");
            try
            {
                // Spawn active in PlayMode so Awake() fires before BindContext()
                var secondaryBridge = secondaryGo.AddComponent<MiyukiUnityBridge>();
                var secondaryWardrobe = secondaryGo.AddComponent<MiyukiWardrobeController>();
                var secondaryActivity = secondaryGo.AddComponent<MiyukiActivityController>();
                var secondaryDance = secondaryGo.AddComponent<MiyukiDanceController>();

                var secondaryCtx = new MiyukiAvatarContext
                {
                    AvatarId = "SecondaryAvatarRuntime",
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

                Assert.That(Shader.GetGlobalFloat("_MiyukiRoomRealismBlend"), Is.EqualTo(0.35f).Within(1e-4f));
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
            }
        }
    }
}
