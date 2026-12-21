using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using UniVRM10;
using Is = NUnit.Framework.Is;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public class Phase1314DancePlayModeTests
    {
        private const string SceneName = "DesktopCompanion";

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public WindowRect Rect { get; private set; } = new WindowRect(100, 100, 1280, 720);
            public event Action<TrayMenuCommand> OnTrayCommand { add { } remove { } }
            public event Action OnSummonHotkeyPressed { add { } remove { } }
            public event Action OnPushToTalkHotkeyPressed { add { } remove { } }
            public event Action OnDisplayChanged { add { } remove { } }
            public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough) { }
            public void SetClickThrough(bool clickThrough) { }
            public void ShowWindow(bool visible) { }
            public bool IsWindowVisible() => true;
            public bool IsWindowMinimized() => false;
            public WindowRect GetWindowRect() => Rect;
            public void SetWindowRect(int x, int y, int width, int height) => Rect = new WindowRect(x, y, width, height);
            public Vector2Int GetCursorScreenPos() => Vector2Int.zero;
            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) { cx = cy = cw = ch = 0; return false; }
            public bool IsFullscreenAppActive() => false;
            public IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1") };
            public MonitorWorkArea GetPrimaryWorkArea() => new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1");
            public MonitorWorkArea GetCurrentMonitorWorkArea() => new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1");
            public void ShowTrayIcon(string tooltip) { }
            public void UpdateTrayMenuState(bool isVisible, DesktopWindowMode mode, bool clickThroughLocked, bool focusTimerRunning = false) { }
            public void HideTrayIcon() { }
            public bool RegisterSummonHotkey() => true;
            public void UnregisterSummonHotkey() { }
            public bool RegisterPushToTalkHotkey() => true;
            public void UnregisterPushToTalkHotkey() { }
            public string OpenFileDialog(string title, string filter, string defaultExt) => null;
            public string SaveFileDialog(string title, string filter, string defaultExt, string defaultFileName) => null;
            public void ProcessNativeMessages() { }
            public void Dispose() { }
        }

        private sealed class FakeVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; set; }
            public string ActiveVoiceName => "FakeVoice";
            public void Speak(string text, float rate = 1f, float volume = 1f) => IsSpeaking = true;
            public void Stop() => IsSpeaking = false;
            public void Dispose() { }
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase1314Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator DanceMode_DualStages_MvCamera_OverlayClamp_AndDanceShowcaseCaptures_VerifyVisuals()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(bridge.DanceController, Is.Not.Null);

            MiyukiDanceController dance = bridge.DanceController;
            MiyukiWardrobeController wardrobe = bridge.WardrobeController;
            MiyukiCameraDirector camDir = bridge.CameraDirector;
            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders"));
            Directory.CreateDirectory(rendersDir);

            // Switch to 1280x720 Studio Mode
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            wardrobe.SetSmartAutoAttireEnabled(true, evaluateNow: false);
            yield return null;
            yield return null;

            // 1. Cozy Room Open-Floor Dance (desk cleared, room/window/rug preserved, Honor Uniform, Studio Dance Bar visible)
            var deskBody = GameObject.Find("Desk_Body");
            var chair = GameObject.Find("Desk_Chair");
            Assert.That(deskBody, Is.Not.Null);
            Assert.That(chair, Is.Not.Null);

            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
            wardrobe.SetAccessories(false, false);
            bridge.SetWorkPeriod("Sunset", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            dance.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            dance.PreviewDanceAtTime(MiyukiDanceController.CozyPopGrooveId, 1.8f, DanceStageMode.CozyRoomOpenFloor, dynamicMvCam: false);
            app.CompanionUi.UpdateDanceUiControls();

            Assert.That(deskBody.activeSelf, Is.False, "Cozy Open-Floor must hide foreground desk.");
            Assert.That(chair.activeSelf, Is.False, "Cozy Open-Floor must hide chair.");
            Assert.That(app.CompanionUi.View.StudioDanceBarRoot.activeSelf, Is.True);

            yield return new WaitForSeconds(0.25f);
            for (int f = 0; f < 4; f++) yield return null;
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "dance_bedroom_open_floor.png"));

            // 2. Crystal Holo-Stage Dance (Smart Auto-Attire -> Crystal Idol Stage Dress, beat-pulsed snowflake floor + 12 EQ pillars + spotlights)
            dance.SetStageMode(DanceStageMode.CrystalHoloStage);
            dance.PreviewDanceAtTime(MiyukiDanceController.CrystalIdolStepId, 2.4f, DanceStageMode.CrystalHoloStage, dynamicMvCam: true, mvShotIndex: 0);
            app.CompanionUi.UpdateDanceUiControls();
            Assert.That(wardrobe.CurrentOutfit, Is.EqualTo(MiyukiOutfitId.CrystalIdol), "Crystal Holo-Stage with Smart Auto-Attire must equip Crystal Idol Stage Dress.");
            Assert.That(bridge.BackdropController.CrystalHoloStageRoot.activeSelf, Is.True);

            // Simulate beat energy onto equalizer pillars and stage floor
            float[] bands = { 0.92f, 0.85f, 0.78f, 0.68f, 0.74f, 0.86f, 0.90f, 0.82f };
            bridge.BackdropController.SetDanceAudioVisuals(0.95f, bands);

            yield return new WaitForSeconds(0.25f);
            for (int f = 0; f < 4; f++) yield return null;
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "dance_crystal_holo_stage.png"));

            // 3. 460x640 Transparent Overlay Dance (clamped +/-0.06m root displacement, full-body framed, 2x SSAA HDR)
            app.WindowController.SetMode(DesktopWindowMode.Overlay);
            app.CompanionUi.SetHoverDockPinned(true);
            dance.PreviewDanceAtTime(MiyukiDanceController.MellowSwayId, 1.5f, DanceStageMode.CozyRoomOpenFloor, dynamicMvCam: false);
            app.CompanionUi.UpdateDanceUiControls();
            yield return null;
            yield return null;

            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);
            float simSec = 0f;
            int guard = 0;
            while (simSec < 0.35f && guard < 40)
            {
                yield return null;
                simSec += Mathf.Clamp(Time.deltaTime, 0f, 0.1f);
                guard++;
                if (hips != null)
                {
                    Vector3 relHips = hips.position - bridge.AvatarRoot.transform.position;
                    Assert.That(Mathf.Abs(relHips.x), Is.LessThanOrEqualTo(0.08f), "Overlay dance X displacement must stay clamped.");
                }
            }
            yield return CaptureAndSave(cam, 460, 640, Path.Combine(rendersDir, "dance_overlay_460x640.png"));

            // 4. Exit Dance Mode restores desk, seated posture, and pre-dance camera view cleanly
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            dance.ExitDanceMode();
            yield return null;
            Assert.That(dance.IsDanceActive, Is.False);
            Assert.That(deskBody.activeSelf, Is.True, "Exiting Dance Mode must restore Desk_Body.");
            Assert.That(chair.activeSelf, Is.True, "Exiting Dance Mode must restore Desk_Chair.");
            Assert.That(camDir.IsDanceMode, Is.False);
            Assert.That(camDir.CurrentView, Is.EqualTo(CameraViewAngle.FrontSeated), "Exiting Dance Mode must restore FrontSeated camera view.");

            wardrobe.SetSmartAutoAttireEnabled(false, evaluateNow: false);
            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
            wardrobe.SetAccessories(false, false);
            app.SoundscapeMixer.Pause();
        }

        [UnityTest]
        public IEnumerator Animation20_LiveDanceCrossFade_AndPreviewBypass_WorkCleanly()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            MiyukiDanceController dance = bridge.DanceController;
            Assert.That(dance, Is.Not.Null);

            // Live dance entry from seated posture in Overlay clamp mode triggers 0.22s quintic cross-fade AND clamps XZ + keeps feet grounded
            dance.SetForceOverlayRootClampForTesting(true);
            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            dance.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            Assert.That(dance.IsDanceCrossFading, Is.True, "Entering Dance Mode in PlayMode must start live 0.22s cross-fade.");

            // Wait until 0.22s cross-fade finishes (frame-rate independent) while verifying overlay XZ clamp & grounded feet mid-blend
            float wait = 0f;
            float deadline = Time.realtimeSinceStartup + 2.0f;
            while (dance.IsDanceCrossFading && wait < 0.6f && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                wait += Mathf.Clamp(Time.deltaTime, 0f, 0.1f);
                Vector3 rootPos = bridge.AvatarRoot != null ? bridge.AvatarRoot.transform.position : bridge.transform.position;
                if (hips != null)
                {
                    Vector3 relHips = hips.position - rootPos;
                    Assert.That(Mathf.Abs(relHips.x), Is.LessThanOrEqualTo(0.08f), "Overlay XZ clamp must hold during live dance cross-fade.");
                    Assert.That(Mathf.Abs(relHips.z), Is.LessThanOrEqualTo(0.08f), "Overlay XZ clamp must hold during live dance cross-fade.");
                }
                if (lFoot != null && rFoot != null)
                {
                    Assert.That(Mathf.Min(lFoot.position.y, rFoot.position.y) - rootPos.y, Is.GreaterThanOrEqualTo(0.11f), "Boots must stay above floor during seated-to-dance cross-fade.");
                }
            }
            dance.SetForceOverlayRootClampForTesting(false);
            Assert.That(dance.IsDanceCrossFading, Is.False, "Live dance cross-fade must complete cleanly.");

            // Live routine switch triggers a fresh 0.22s cross-fade
            dance.SelectBuiltInRoutine(MiyukiDanceController.CrystalIdolStepId, autoPlayMusic: false);
            Assert.That(dance.IsDanceCrossFading, Is.True, "Switching built-in dance routine live must trigger 0.22s cross-fade.");

            // Deterministic PreviewDanceAtTime must cancel/bypass cross-fade immediately
            dance.PreviewDanceAtTime(MiyukiDanceController.MellowSwayId, 1.5f, DanceStageMode.CozyRoomOpenFloor);
            Assert.That(dance.IsDanceCrossFading, Is.False, "PreviewDanceAtTime must bypass live dance cross-fade.");

            dance.ExitDanceMode();
            yield return null;
        }

        [UnityTest]
        public IEnumerator MocapVrma_LivePlayModePlayback_CrossFade_FloorGuard_AndOverlayClamp_WorkCleanly()
        {
            string smokeVrmaPath = Path.Combine(Application.dataPath, "Tests", "Fixtures~", "smoke_dance_mocap.vrma");
            Assert.That(File.Exists(smokeVrmaPath), Is.True, $"Missing Blender-exported smoke VRMA at {smokeVrmaPath}");

            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            MiyukiDanceController dance = bridge.DanceController;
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
            Assert.That(loadTask.IsCompleted, Is.True, "Timed out loading smoke VRMA in PlayMode.");
            Assert.That(loadTask.Result, Is.True, "LoadExternalDanceFileAsync failed for real Blender-exported VRMA.");
            Assert.That(dance.IsDanceActive, Is.True);
            Assert.That(dance.ActiveKind, Is.EqualTo(DanceRoutineKind.ExternalVrma));
            Assert.That(dance.IsDanceCrossFading, Is.True, "Entering external VRMA live in PlayMode must start 0.22s cross-fade.");

            Quaternion startArmRot = rUpperArm.localRotation;
            float maxArmDelta = 0f;
            float elapsed = 0f;
            float deadline = Time.realtimeSinceStartup + 3.0f;
            while (elapsed < 0.45f && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                elapsed += Mathf.Clamp(Time.deltaTime, 0f, 0.1f);
                maxArmDelta = Mathf.Max(maxArmDelta, Quaternion.Angle(startArmRot, rUpperArm.localRotation));
                Vector3 rootPos = bridge.AvatarRoot.transform.position;
                Vector3 relHips = hips.position - rootPos;
                Assert.That(Mathf.Abs(relHips.x), Is.LessThanOrEqualTo(0.085f), "Overlay X clamp must hold during live VRMA playback.");
                Assert.That(Mathf.Abs(relHips.z), Is.LessThanOrEqualTo(0.085f), "Overlay Z clamp must hold during live VRMA playback.");
                Assert.That(Mathf.Min(lFoot.position.y, rFoot.position.y) - rootPos.y, Is.GreaterThanOrEqualTo(0.11f), "Boots must stay above floor during live VRMA playback.");
            }
            dance.SetForceOverlayRootClampForTesting(false);
            Assert.That(dance.IsDanceCrossFading, Is.False, "Live VRMA cross-fade must complete cleanly.");
            Assert.That(maxArmDelta, Is.GreaterThan(2.0f), $"Live VRMA playback must animate bones (got {maxArmDelta:F2} deg).");

            dance.ExitDanceMode();
            yield return null;
            Assert.That(dance.IsDanceActive, Is.False);
        }

        [UnityTest]
        public IEnumerator PlayMode_DanceStep_ZeroGcAllocation_AndCrossFadeUnderSixDegrees()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);

            dance.EnterDanceMode(MiyukiDanceController.CozyPopGrooveId, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            for (int i = 0; i < 18; i++) yield return null; // finish 0.22s crossfade + warmup

            Assert.That(() =>
            {
                dance.StepDancePose(1f / 60f);
            }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory());

            string smokeVrmaPath = Path.Combine(Application.dataPath, "Tests", "Fixtures~", "smoke_dance_mocap.vrma");
            dance.BindAudioSource(null);
            Task<bool> loadTask = dance.LoadExternalDanceFileAsync(smokeVrmaPath, enterDanceIfInactive: true);
            float loadDeadline = Time.realtimeSinceStartup + 10f;
            while (!loadTask.IsCompleted && Time.realtimeSinceStartup < loadDeadline) yield return null;
            Assert.That(loadTask.IsCompleted && loadTask.Result, Is.True);

            // Track max per-frame bone rotation delta during 60Hz crossfade after VRMA switch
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
            Assert.That(maxPerFrameDeg, Is.LessThan(6.0f), $"Cross-fade per-frame bone delta must stay < 6 deg (got {maxPerFrameDeg:F2} deg).");

            for (int i = 0; i < 5; i++) dance.StepDancePose(1f / 60f);
            Assert.That(() =>
            {
                dance.StepDancePose(1f / 60f);
            }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory());

            dance.ExitDanceMode();
            yield return null;
        }

        [UnityTest]
        public IEnumerator PlayMode_VrmaExpressions_ReachVrmRuntime_AndTtsSpeechOverridesLipSync()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);
            Vrm10Instance vrm = bridge.ActiveVrmInstance;
            Assert.That(vrm, Is.Not.Null);

            string smokeVrmaPath = Path.Combine(Application.dataPath, "Tests", "Fixtures~", "smoke_dance_mocap.vrma");
            dance.BindAudioSource(null);
            Task<bool> loadTask = dance.LoadExternalDanceFileAsync(smokeVrmaPath, enterDanceIfInactive: true);
            float loadDeadline = Time.realtimeSinceStartup + 10f;
            while (!loadTask.IsCompleted && Time.realtimeSinceStartup < loadDeadline) yield return null;
            Assert.That(loadTask.IsCompleted && loadTask.Result, Is.True);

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

            Assert.That(maxHappy, Is.GreaterThan(0.10f), "Procedural joy smile must apply when VRMA lacks emotion presets.");
            Assert.That(maxBlink, Is.GreaterThan(0.15f), "VRMA blinkLeft/blinkRight must reach Vrm10Runtime.");
            Assert.That(maxMouth, Is.GreaterThan(0.05f), "VRMA aa/oh visemes must reach Vrm10Runtime.");

            // TTS speech visemes must override music/clip lip motion during dance
            bridge.SetSpeaking(true);
            bridge.SetCoarticulatedVisemeTarget("ee", 0.95f);
            float maxEe = 0f;
            for (int step = 0; step < 8; step++)
            {
                dance.StepDancePose(0.025f);
                yield return null;
                if (vrm.Runtime.Expression.ActualWeights.TryGetValue(eeKey, out float ee)) maxEe = Mathf.Max(maxEe, ee);
            }
            Assert.That(maxEe, Is.GreaterThan(0.35f), $"TTS 'ee' viseme must override dance lip-sync in Vrm10Runtime (got {maxEe:F2}).");

            bridge.SetSpeaking(false);
            dance.ExitDanceMode();
            yield return null;
        }

        [UnityTest]
        public IEnumerator PlayMode_VrmaConcurrentLoads_ApplyInOrder_AndDestroyMidLoadLeaksNothing()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = UnityEngine.Object.FindAnyObjectByType<MiyukiDanceController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);

            string smokeVrmaPath = Path.Combine(Application.dataPath, "Tests", "Fixtures~", "smoke_dance_mocap.vrma");
            string tempDir = Path.Combine(Path.GetTempPath(), "MiyukiConcurrentVrma_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string vrmaA = Path.Combine(tempDir, "first_request.vrma");
            string vrmaB = Path.Combine(tempDir, "second_winner.vrma");
            File.Copy(smokeVrmaPath, vrmaA, true);
            File.Copy(smokeVrmaPath, vrmaB, true);

            try
            {
                Task<bool> firstTask = dance.LoadExternalDanceFileAsync(vrmaA, enterDanceIfInactive: true);
                Task<bool> secondTask = dance.LoadExternalDanceFileAsync(vrmaB, enterDanceIfInactive: true);
                float deadline = Time.realtimeSinceStartup + 10f;
                while ((!firstTask.IsCompleted || !secondTask.IsCompleted) && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }

                Assert.That(firstTask.IsCompleted && secondTask.IsCompleted, Is.True);
                Assert.That(firstTask.Result, Is.False, "Superseded earlier concurrent load must not win.");
                Assert.That(secondTask.Result, Is.True, "Latest concurrent load request must win.");
                Assert.That(dance.ActiveRoutineId, Is.EqualTo(vrmaB));
                Assert.That(dance.IsLoadingExternal, Is.False);
                dance.ExitDanceMode();
                yield return null;

                // Destroy mid-load must leave zero leaked DontSave Vrm10AnimationInstance objects
                int beforeAnimInstances = Resources.FindObjectsOfTypeAll<Vrm10AnimationInstance>().Length;
                var tempHost = new GameObject("TempDanceDestroyHost");
                var tempDance = tempHost.AddComponent<MiyukiDanceController>();
                Task<bool> orphanTask = tempDance.LoadExternalDanceFileAsync(vrmaA, enterDanceIfInactive: false);
                UnityEngine.Object.Destroy(tempHost);
                float orphanDeadline = Time.realtimeSinceStartup + 10f;
                while (!orphanTask.IsCompleted && Time.realtimeSinceStartup < orphanDeadline) yield return null;
                yield return null;
                yield return null;

                int afterAnimInstances = Resources.FindObjectsOfTypeAll<Vrm10AnimationInstance>().Length;
                Assert.That(afterAnimInstances, Is.LessThanOrEqualTo(beforeAnimInstances), "Destroying controller mid-load must not leak Vrm10AnimationInstance.");
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [UnityTest]
        public IEnumerator PlayMode_TransparentOverlay_ColorAndLuminance_MatchOpaqueWithinTenPercent()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);

            Canvas rootCanvas = app.CompanionUi?.View?.StudioDanceBarRoot != null
                ? app.CompanionUi.View.StudioDanceBarRoot.GetComponentInParent<Canvas>()
                : UnityEngine.Object.FindAnyObjectByType<Canvas>();
            if (rootCanvas != null) rootCanvas.gameObject.SetActive(false);

            Camera cam = bridge.MainCamera != null ? bridge.MainCamera : Camera.main;
            bridge.SetBackdropPreset("Studio Stage");
            bridge.SetEnvironmentPreset("Studio Dark");
            // Toggle overlay once so Studio Dark lights snap immediately before opaque capture
            bridge.SetDesktopOverlayMode(true);
            bridge.SetDesktopOverlayMode(false);
            bridge.SetBackdropPreset("Studio Stage");
            bridge.SetSeatedMode(false);
            bridge.CameraDirector.SetView(CameraViewAngle.Standing, "upper", immediate: true);
            bridge.SetExpression("happy");
            for (int f = 0; f < 4; f++) yield return null;

            Vector3 matchedCamPos = cam.transform.position;
            Quaternion matchedCamRot = cam.transform.rotation;
            float matchedFov = cam.fieldOfView;

            Color opaqueAmbient = RenderSettings.ambientSkyColor;
            Texture2D texOpaque = CaptureCameraTextureSync(cam, 460, 640);
            Assert.That(bridge.ContactShadow.AreShadowsVisible, Is.True, "Opaque standing capture must render contact shadows.");

            bridge.SetDesktopOverlayMode(true);
            for (int f = 0; f < 4; f++) yield return null;
            // Compare exact same pose and camera framing against opaque capture
            cam.transform.SetPositionAndRotation(matchedCamPos, matchedCamRot);
            cam.fieldOfView = matchedFov;
            Color overlayAmbient = RenderSettings.ambientSkyColor;
            Debug.Log($"[4B.1] Lighting check: opaqueAmbient={opaqueAmbient}, overlayAmbient={overlayAmbient}");

            Texture2D texOverlay = CaptureCameraTextureSync(cam, 460, 640);
            Assert.That(bridge.ContactShadow.AreShadowsVisible, Is.False, "Transparent overlay mode must disable contact shadows.");

            try
            {
                Color[] opPx = texOpaque.GetPixels();
                Color[] ovPx = texOverlay.GetPixels();
                double sumSatOp = 0, sumLumOp = 0, sumSatOv = 0, sumLumOv = 0;
                int fgCount = 0;
                for (int i = 0; i < opPx.Length; i++)
                {
                    float a = ovPx[i].a;
                    if (a < 0.92f) continue;

                    Color cOp = opPx[i];
                    Color cOv = a < 0.999f
                        ? new Color(Mathf.Clamp01(ovPx[i].r / a), Mathf.Clamp01(ovPx[i].g / a), Mathf.Clamp01(ovPx[i].b / a), 1f)
                        : ovPx[i];

                    Color.RGBToHSV(cOp, out _, out float sOp, out _);
                    Color.RGBToHSV(cOv, out _, out float sOv, out _);
                    float lOp = 0.2126f * cOp.r + 0.7152f * cOp.g + 0.0722f * cOp.b;
                    float lOv = 0.2126f * cOv.r + 0.7152f * cOv.g + 0.0722f * cOv.b;

                    sumSatOp += sOp;
                    sumLumOp += lOp;
                    sumSatOv += sOv;
                    sumLumOv += lOv;
                    fgCount++;
                }

                Assert.That(fgCount, Is.GreaterThan(5000));
                float meanSatOp = (float)(sumSatOp / fgCount);
                float meanLumOp = (float)(sumLumOp / fgCount);
                float meanSatOv = (float)(sumSatOv / fgCount);
                float meanLumOv = (float)(sumLumOv / fgCount);
                float satRelDiff = Mathf.Abs(meanSatOv - meanSatOp) / Mathf.Max(0.01f, meanSatOp);
                float lumRelDiff = Mathf.Abs(meanLumOv - meanLumOp) / Mathf.Max(0.01f, meanLumOp);

                Debug.Log($"[4B.1] Overlay vs Opaque ({fgCount} fg px): opaque_sat={meanSatOp:F4}, overlay_sat={meanSatOv:F4} (diff={satRelDiff * 100f:F2}%), opaque_luma={meanLumOp:F4}, overlay_luma={meanLumOv:F4} (diff={lumRelDiff * 100f:F2}%)");
                Assert.That(satRelDiff, Is.LessThanOrEqualTo(0.10f), $"Overlay saturation delta {satRelDiff * 100f:F2}% exceeded 10%.");
                Assert.That(lumRelDiff, Is.LessThanOrEqualTo(0.10f), $"Overlay luminance delta {lumRelDiff * 100f:F2}% exceeded 10%.");
            }
            finally
            {
                UnityEngine.Object.Destroy(texOpaque);
                UnityEngine.Object.Destroy(texOverlay);
                bridge.SetDesktopOverlayMode(false);
                if (rootCanvas != null)
                {
                    rootCanvas.gameObject.SetActive(true);
                }
            }
        }

        [UnityTest]
        public IEnumerator PlayMode_CrystalHoloStage_BootsClearBottomHudBy24Px()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = bridge != null ? bridge.DanceController : null;
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);

            dance.EnterDanceMode(MiyukiDanceController.CrystalIdolStepId, DanceStageMode.CrystalHoloStage, autoPlayMusic: false);
            dance.PreviewDanceAtTime(MiyukiDanceController.CrystalIdolStepId, 2.4f, DanceStageMode.CrystalHoloStage, dynamicMvCam: true, mvShotIndex: 0);
            app.CompanionUi.UpdateDanceUiControls();
            Canvas.ForceUpdateCanvases();
            yield return null;
            yield return null;

            Camera cam = bridge.MainCamera != null ? bridge.MainCamera : Camera.main;
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            Transform lToes = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftToes);
            Transform rToes = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightToes);

            float minSoleYWorld = Mathf.Min(
                lFoot.position.y - 0.136f,
                rFoot.position.y - 0.136f);
            if (lToes != null) minSoleYWorld = Mathf.Min(minSoleYWorld, lToes.position.y - 0.035f);
            if (rToes != null) minSoleYWorld = Mathf.Min(minSoleYWorld, rToes.position.y - 0.035f);

            Vector3 footProbe = lFoot.position.y <= rFoot.position.y ? lFoot.position : rFoot.position;
            footProbe.y = minSoleYWorld;
            float bootScreen720Y = cam.WorldToViewportPoint(footProbe).y * 720f;

            var barRt = app.CompanionUi.View.StudioDanceBarRoot.GetComponent<RectTransform>();
            var canvasRt = app.CompanionUi.View.StudioDanceBarRoot.GetComponentInParent<Canvas>().GetComponent<RectTransform>();
            var corners = new Vector3[4];
            var canvasCorners = new Vector3[4];
            barRt.GetWorldCorners(corners);
            canvasRt.GetWorldCorners(canvasCorners);
            float canvasHeightWorld = Mathf.Max(1e-4f, canvasCorners[1].y - canvasCorners[0].y);
            float hudTop720Y = ((corners[1].y - canvasCorners[0].y) / canvasHeightWorld) * 720f;
            float clearancePx = bootScreen720Y - hudTop720Y;

            Debug.Log($"[4B.4] CrystalHoloStage at 1280x720: bootBottomY={bootScreen720Y:F1}px, hudTopY={hudTop720Y:F1}px, clearance={clearancePx:F1}px");
            Assert.That(clearancePx, Is.GreaterThanOrEqualTo(24.0f), $"CrystalHoloStage boots clearance ({clearancePx:F1}px) must be >= 24px above bottom HUD.");

            dance.ExitDanceMode();
            yield return null;
        }

        [UnityTest]
        public IEnumerator PlayMode_Upgrade1_VmdFootIk_60FpsSmooth_TurnSafeHairDamping_ZeroGc_AndShowcaseCapture()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = bridge != null ? bridge.DanceController : null;
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            yield return null;

            MiyukiAvatarPoseCompositor comp = bridge.AvatarContext.PoseCompositor;
            Assert.That(comp, Is.Not.Null);
            Assert.That(comp.TurnSafeColliderGroupCount, Is.EqualTo(6));

            byte[] vmdBytes = BuildPlayModeFootIkSpinVmdBytes();
            Assert.That(dance.LoadExternalVmdFromBytes("Upgrade1_LiveVmdIk", vmdBytes, autoPlay: false), Is.True);
            dance.EnterDanceMode(null, DanceStageMode.CozyRoomOpenFloor, autoPlayMusic: false);
            app.CompanionUi.UpdateDanceUiControls();

            // Wait for 0.22s live cross-fade to finish cleanly
            for (int i = 0; i < 18; i++)
            {
                dance.StepDancePose(1f / 60f);
                yield return null;
            }
            Assert.That(dance.IsDanceCrossFading, Is.False);

            // Warmup + verify ZERO GC allocation on live 60 fps VMD Foot IK + Toe IK + Foot Grounding + Turn-Safe SpringBone damping
            dance.StepDancePose(1f / 60f);
            comp.StepTurnSafeSpringBoneDamping(1f / 60f, bridge.AvatarRoot.transform, bridge.ActiveVrmInstance, isVrmRuntimeReady: true, isDancing: true);

            Assert.That(() =>
            {
                dance.StepDancePose(1f / 60f);
                comp.StepTurnSafeSpringBoneDamping(1f / 60f, bridge.AvatarRoot.transform, bridge.ActiveVrmInstance, isVrmRuntimeReady: true, isDancing: true);
            }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory());

            Transform rootTf = bridge.AvatarRoot.transform;
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            Transform lUpper = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform lLower = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftLowerLeg);

            float minFootY = float.MaxValue;
            float maxLeftFootY = float.MinValue;
            float peakTurnDamping = 0f;
            bool sawLeftIk = false;
            bool sawLeftToeIk = false;

            // Step through 2.4s at 60 fps across raised step + 360-deg spin
            dance.SeekBoundAudioSeconds(0f);
            for (int f = 0; f < 144; f++)
            {
                dance.StepDancePose(1f / 60f);
                comp.StepTurnSafeSpringBoneDamping(1f / 60f, rootTf, bridge.ActiveVrmInstance, isVrmRuntimeReady: true, isDancing: true);

                float ly = lFoot.position.y - rootTf.position.y;
                float ry = rFoot.position.y - rootTf.position.y;
                minFootY = Mathf.Min(minFootY, Mathf.Min(ly, ry));
                maxLeftFootY = Mathf.Max(maxLeftFootY, ly);
                peakTurnDamping = Mathf.Max(peakTurnDamping, comp.CurrentHairTurnDamping01);
                if (comp.LastAppliedVmdLeftFootIkActive) sawLeftIk = true;
                if (comp.LastAppliedVmdLeftToeIkActive) sawLeftToeIk = true;
            }

            Assert.That(sawLeftIk, Is.True, "Live PlayMode VMD playback must solve 左足ＩＫ.");
            Assert.That(sawLeftToeIk, Is.True, "Live PlayMode VMD playback must solve 左つま先ＩＫ.");
            Assert.That(minFootY, Is.GreaterThanOrEqualTo(0.125f), $"Feet penetrated floor during live VMD Foot IK spin (minY={minFootY:F4}m).");
            Assert.That(maxLeftFootY - minFootY, Is.GreaterThan(0.14f), $"左足ＩＫ must lift foot dynamically during live step (range={maxLeftFootY - minFootY:F3}m).");
            Assert.That(peakTurnDamping, Is.GreaterThan(0.25f), $"360-deg spin must trigger Turn-Safe hair damping (peak={peakTurnDamping:F3}).");

            // Capture 1280x720 visual QA showcase PNGs for Upgrade 1 (raised Foot IK + Toe IK pose & mid-spin turn-safe hair pose)
            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders"));
            Directory.CreateDirectory(rendersDir);
            Camera cam = bridge.MainCamera != null ? bridge.MainCamera : Camera.main;

            bridge.WardrobeController.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
            bridge.WardrobeController.SetAccessories(false, false);
            bridge.SetWorkPeriod("Sunset", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);

            dance.PreviewDanceAtTime(null, 0.50f, DanceStageMode.CozyRoomOpenFloor, dynamicMvCam: false);
            dance.SetExternalTimeDrive(true, 0.50f);
            for (int f = 0; f < 4; f++) yield return null;
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "upgrade1_vmd_foot_ik_showcase.png"));

            // Spin smoothly at 60 fps from t=1.00s (0 deg) -> t=1.50s (180 deg) across 30 real PlayMode frames
            // so Vrm10RuntimeSpringBone + Turn-Safe damping experience genuine 360 deg/s turn inertia (no teleport snap)
            dance.PreviewDanceAtTime(null, 1.00f, DanceStageMode.CozyRoomOpenFloor, dynamicMvCam: false);
            bridge.ActiveVrmInstance?.Runtime?.SpringBone?.RestoreInitialTransform();
            dance.SetExternalTimeDrive(true, 1.00f);
            for (int f = 1; f <= 30; f++)
            {
                dance.SetExternalTimeDrive(true, 1.00f + (0.50f * f / 30f));
                yield return null;
            }
            for (int f = 0; f < 3; f++) yield return null;
            // Verify knees bend anatomically in turned facing direction at t=1.50s (180-deg turn + crouch)
            float midZ = 0.5f * (lUpper.position.z + lFoot.position.z);
            Assert.That(lLower.position.z, Is.LessThan(midZ - 0.01f), "Mid-spin knee must bend anatomically forward (-Z).");
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "upgrade1_spin_hair_safe_showcase.png"));
            dance.SetExternalTimeDrive(false);

            dance.ExitDanceMode();
            yield return null;
        }

        [UnityTest]
        public IEnumerator PlayMode_Upgrade2_AistMultiPhrasePlayback_ZeroGc_Smooth60Fps_AndVisualShowcases()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            MiyukiDanceController dance = bridge.DanceController;
            MiyukiWardrobeController wardrobe = bridge.WardrobeController;
            Assert.That(dance, Is.Not.Null);
            Assert.That(wardrobe, Is.Not.Null);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            wardrobe.SetSmartAutoAttireEnabled(false, evaluateNow: false);
            yield return null;
            yield return null;

            Transform rootTf = bridge.AvatarRoot.transform;
            Transform hips = bridge.GetHumanoidBoneTransform(HumanBodyBones.Hips);
            Transform lFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            Assert.That(hips, Is.Not.Null);
            Assert.That(lFoot, Is.Not.Null);
            Assert.That(rFoot, Is.Not.Null);

            // 1. Verify ZERO GC allocation & smooth 60fps phrase transitions across all 3 AIST++ built-in routines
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

                // Warmup + Zero GC check on 60fps built-in AIST++ stepping
                dance.StepDancePose(1f / 60f);
                Assert.That(() =>
                {
                    dance.StepDancePose(1f / 60f);
                }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory());

                // Step smoothly across the phrase transition seam [seam-0.3s .. seam+0.3s] at 60 fps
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
                Assert.That(maxHipsStepDeg, Is.LessThan(8.0f),
                    $"AIST++ '{chk.id}' phrase seam at t={chk.seamCenterSec:F1}s jumped {maxHipsStepDeg:F2} deg in 1/60s.");
                Assert.That(minFootY, Is.GreaterThanOrEqualTo(0.125f),
                    $"AIST++ '{chk.id}' foot penetrated floor across phrase seam (minY={minFootY:F4}m).");
            }

            // 1b. Rapid routine-switching & mid-spin restart stress test (must cross-fade smoothly, never teleport 160+ deg!)
            dance.PreviewDanceAtTime(MiyukiDanceController.CrystalIdolStepId, 5.45f, DanceStageMode.CozyRoomOpenFloor, dynamicMvCam: false);
            Quaternion midSpinHips = hips.localRotation;
            dance.SelectBuiltInRoutine(MiyukiDanceController.CrystalIdolStepId, autoPlayMusic: false);
            Assert.That(dance.IsDanceCrossFading, Is.True,
                "Re-selecting the active routine mid-spin must trigger adaptive cross-fade instead of teleporting.");
            Quaternion prevStressHips = midSpinHips;
            float maxStressStepDeg = 0f;
            float minStressFootY = float.MaxValue;
            for (int f = 0; f < 6; f++)
            {
                dance.StepDancePose(1f / 60f);
                maxStressStepDeg = Mathf.Max(maxStressStepDeg, Quaternion.Angle(prevStressHips, hips.localRotation));
                prevStressHips = hips.localRotation;
                minStressFootY = Mathf.Min(minStressFootY, Mathf.Min(lFoot.position.y, rFoot.position.y) - rootTf.position.y);
            }
            // Spam-switch mid-crossfade -> MellowSway -> CozyPop -> finish crossfade
            dance.SelectBuiltInRoutine(MiyukiDanceController.MellowSwayId, autoPlayMusic: false);
            Assert.That(dance.IsDanceCrossFading, Is.True);
            for (int f = 0; f < 4; f++)
            {
                dance.StepDancePose(1f / 60f);
                maxStressStepDeg = Mathf.Max(maxStressStepDeg, Quaternion.Angle(prevStressHips, hips.localRotation));
                prevStressHips = hips.localRotation;
                minStressFootY = Mathf.Min(minStressFootY, Mathf.Min(lFoot.position.y, rFoot.position.y) - rootTf.position.y);
            }
            dance.SelectBuiltInRoutine(MiyukiDanceController.CozyPopGrooveId, autoPlayMusic: false);
            Assert.That(dance.IsDanceCrossFading, Is.True);
            for (int f = 0; f < 28 && dance.IsDanceCrossFading; f++)
            {
                dance.StepDancePose(1f / 60f);
                maxStressStepDeg = Mathf.Max(maxStressStepDeg, Quaternion.Angle(prevStressHips, hips.localRotation));
                prevStressHips = hips.localRotation;
                minStressFootY = Mathf.Min(minStressFootY, Mathf.Min(lFoot.position.y, rFoot.position.y) - rootTf.position.y);
            }
            Assert.That(dance.IsDanceCrossFading, Is.False);
            Assert.That(maxStressStepDeg, Is.LessThan(12.0f),
                $"Rapid mid-spin routine switching snapped hips {maxStressStepDeg:F2} deg in 1/60s.");
            Assert.That(minStressFootY, Is.GreaterThanOrEqualTo(0.120f),
                $"Rapid mid-spin routine switching dropped foot below floor ({minStressFootY:F4}m).");

            // 2. Capture 1280x720 GPU multi-phrase showcase PNGs for Upgrade 2 Visual QA
            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders"));
            Directory.CreateDirectory(rendersDir);
            Camera cam = bridge.MainCamera != null ? bridge.MainCamera : Camera.main;
            float[] bands = { 0.90f, 0.84f, 0.78f, 0.70f, 0.76f, 0.85f, 0.91f, 0.80f };

            // Showcase A: Cozy Pop Groove Phrase 2 (Pop Groove Chorus @ t=10.50s, Honor Uniform, Sunset Room)
            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
            wardrobe.SetAccessories(false, false);
            bridge.SetWorkPeriod("Sunset", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            dance.PreviewDanceAtTime(MiyukiDanceController.CozyPopGrooveId, 10.50f, DanceStageMode.CozyRoomOpenFloor, dynamicMvCam: false);
            dance.SetExternalTimeDrive(true, 10.50f);
            app.CompanionUi.UpdateDanceUiControls();
            yield return ResetAndSettleSpringBoneForStaticShowcase(bridge);
            yield return AssertGoldTasselsSettledDownward(bridge, "Showcase A (CozyPop Phrase 2)");
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "upgrade2_aist_cozy_pop_phrase2.png"));

            // Showcase B: Crystal Idol Step Real AIST++ 360-deg Waacking Runway Turn (t=4.95s -> t=5.45s stepped live so hair settles!)
            wardrobe.SetOutfit(MiyukiOutfitId.CrystalIdol, playShimmerFx: false);
            dance.SetStageMode(DanceStageMode.CrystalHoloStage);
            bridge.BackdropController.SetDanceAudioVisuals(0.95f, bands);
            dance.PreviewDanceAtTime(MiyukiDanceController.CrystalIdolStepId, 4.95f, DanceStageMode.CrystalHoloStage, dynamicMvCam: false);
            bridge.ActiveVrmInstance?.Runtime?.SpringBone?.RestoreInitialTransform();
            dance.SetExternalTimeDrive(true, 4.95f);
            for (int f = 1; f <= 30; f++)
            {
                dance.SetExternalTimeDrive(true, 4.95f + (0.50f * f / 30f));
                yield return null;
            }
            for (int f = 0; f < 3; f++) yield return null;
            app.CompanionUi.UpdateDanceUiControls();
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "upgrade2_aist_crystal_waack_spin.png"));

            // Showcase C: Crystal Idol Step Phrase 4 (Waack Dance Break @ t=19.00s)
            dance.PreviewDanceAtTime(MiyukiDanceController.CrystalIdolStepId, 19.00f, DanceStageMode.CrystalHoloStage, dynamicMvCam: false);
            dance.SetExternalTimeDrive(true, 19.00f);
            bridge.BackdropController.SetDanceAudioVisuals(0.92f, bands);
            yield return ResetAndSettleSpringBoneForStaticShowcase(bridge);
            yield return AssertGoldTasselsSettledDownward(bridge, "Showcase C (CrystalIdol Phrase 4)");
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "upgrade2_aist_crystal_phrase3_break.png"));

            // Showcase D: Mellow Sway Phrase 2 (Street-Jazz Ribbon @ t=11.20s, Honor Uniform, Night Room)
            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            dance.PreviewDanceAtTime(MiyukiDanceController.MellowSwayId, 11.20f, DanceStageMode.CozyRoomOpenFloor, dynamicMvCam: false);
            dance.SetExternalTimeDrive(true, 11.20f);
            app.CompanionUi.UpdateDanceUiControls();
            yield return ResetAndSettleSpringBoneForStaticShowcase(bridge);
            yield return AssertGoldTasselsSettledDownward(bridge, "Showcase D (MellowSway Phrase 2)");
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "upgrade2_aist_mellow_jazz_phrase2.png"));

            dance.SetExternalTimeDrive(false);
            dance.ExitDanceMode();
            app.SoundscapeMixer.Pause();
            yield return null;
        }

        [UnityTest]
        public IEnumerator PlayMode_Upgrade3_KpopMvCamera_ZeroGc_HardCuts_OneTake_AndVisualShowcases()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var dance = bridge != null ? bridge.DanceController : null;
            var camDir = bridge != null ? bridge.CameraDirector : null;
            var wardrobe = bridge != null ? bridge.WardrobeController : null;
            var mv = app != null ? app.MusicVideoDirectorService : null;
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(dance, Is.Not.Null);
            Assert.That(camDir, Is.Not.Null);
            Assert.That(wardrobe, Is.Not.Null);
            Assert.That(mv, Is.Not.Null);
            Assert.That(app.CompanionUi.View.CreativeStudioView.MvPresetButtons.Count, Is.EqualTo(5),
                "Creative Studio MV Director tab must expose all 5 presets including K-Pop Choreo and One-Take Glide.");

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            wardrobe.SetSmartAutoAttireEnabled(false, evaluateNow: false);
            yield return null;
            yield return null;

            Camera cam = bridge.MainCamera != null ? bridge.MainCamera : Camera.main;
            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders"));
            Directory.CreateDirectory(rendersDir);

            // 1. Verify ZERO GC allocation on 60Hz StepDancePose in BOTH KpopChoreoBroadcast & StudioChoomOneTake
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
                "Upgrade 3 KpopChoreoBroadcast dance camera step must allocate ZERO GC memory.");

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
                "Upgrade 3 StudioChoomOneTake dance camera step must allocate ZERO GC memory.");
            camDir.SetMvCameraStyle(DanceMvCameraStyle.KpopChoreoBroadcast);

            // Showcase 1: K-Pop Choreo FootworkGlide (t=14.75s = beat 29.5 at 120 BPM -> shotStep 7 % 6 = 1 = FootworkGlide)
            float[] bands = { 0.88f, 0.72f, 0.94f, 0.65f, 0.80f, 0.58f, 0.74f, 0.62f };
            wardrobe.SetOutfit(MiyukiOutfitId.CrystalIdol, playShimmerFx: false);
            wardrobe.SetAccessories(false, false);
            dance.PreviewDanceAtTime(MiyukiDanceController.CrystalIdolStepId, 14.75f, DanceStageMode.CrystalHoloStage, dynamicMvCam: true, mvShotIndex: 0);
            dance.SetExternalTimeDrive(true, 14.75f);
            bridge.BackdropController.SetDanceAudioVisuals(0.92f, bands);
            yield return ResetAndSettleSpringBoneForStaticShowcase(bridge);
            yield return AssertGoldTasselsSettledDownward(bridge, "Upgrade3 CrystalHolo Footwork");

            mv.StartDirector("KpopChoreo", startSoloDanceIfInactive: false);
            mv.EvaluateShotAtBeat(1.0f, immediate: true);
            Vector3 posBeforeCut = cam.transform.position;
            mv.EvaluateShotAtBeat(29.5f, immediate: false);
            Assert.That(mv.CurrentShot, Is.EqualTo(JoyfulPascal.Desktop.Creative.MvShotStyle.FootworkGlide));
            Assert.That(Vector3.Distance(cam.transform.position, posBeforeCut), Is.GreaterThan(0.5f),
                "Live PlayMode beat cut must snap cleanly into FootworkGlide.");
            Assert.That(camDir.IsOpticalBokehActive, Is.True);
            app.CompanionUi.UpdateDanceUiControls();
            yield return null;
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "upgrade3_kpop_mv_footwork_glide.png"));

            // Showcase 2: K-Pop Choreo FormationDiagonal (t=6.75s = beat 13.5 -> shotStep 3 % 6 = 3 = FormationDiagonal) + Creative Studio modal
            dance.PreviewDanceAtTime(MiyukiDanceController.CrystalIdolStepId, 6.75f, DanceStageMode.CrystalHoloStage, dynamicMvCam: true, mvShotIndex: 0);
            dance.SetExternalTimeDrive(true, 6.75f);
            bridge.BackdropController.SetDanceAudioVisuals(0.90f, bands);
            yield return ResetAndSettleSpringBoneForStaticShowcase(bridge);
            yield return AssertGoldTasselsSettledDownward(bridge, "Upgrade3 CrystalHolo Diagonal");
            mv.EvaluateShotAtBeat(13.5f, immediate: false);
            Assert.That(mv.CurrentShot, Is.EqualTo(JoyfulPascal.Desktop.Creative.MvShotStyle.FormationDiagonal));
            Transform lFootDiag = bridge.GetHumanoidBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFootDiag = bridge.GetHumanoidBoneTransform(HumanBodyBones.RightFoot);
            if (lFootDiag != null && rFootDiag != null)
            {
                float minBootVpY = Mathf.Min(cam.WorldToViewportPoint(lFootDiag.position).y, cam.WorldToViewportPoint(rFootDiag.position).y);
                Assert.That(minBootVpY, Is.GreaterThanOrEqualTo(0.14f),
                    $"FormationDiagonal boots must clear bottom Studio Dance HUD bar (minBootVpY={minBootVpY:F3}).");
            }
            app.CompanionUi.View.CreativeStudioView.PillButton.onClick.Invoke();
            for (int f = 0; f < 18; f++) yield return null;
            Assert.That(app.CompanionUi.View.CreativeStudioView.MvStatusText.text, Does.Contain("Formation Diagonal"));
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "upgrade3_kpop_mv_formation_diagonal.png"));
            app.CompanionUi.View.CreativeStudioView.CloseButton.onClick.Invoke();
            yield return null;

            // Showcase 3: Night Balcony + StudioChoom One-Take Steadicam Glide (t=17.60s = beat 35.2)
            wardrobe.SetOutfit(MiyukiOutfitId.HonorUniform, playShimmerFx: false);
            dance.PreviewDanceAtTime(MiyukiDanceController.CozyPopGrooveId, 17.60f, DanceStageMode.NightBalcony, dynamicMvCam: true, mvShotIndex: 0);
            dance.SetExternalTimeDrive(true, 17.60f);
            bridge.BackdropController.SetDanceAudioVisuals(0.84f, bands);
            yield return ResetAndSettleSpringBoneForStaticShowcase(bridge);
            yield return AssertGoldTasselsSettledDownward(bridge, "Upgrade3 NightBalcony OneTake");
            mv.SelectPreset("StudioChoom");
            mv.EvaluateShotAtBeat(35.2f, immediate: true);
            Assert.That(mv.CurrentShot, Is.EqualTo(JoyfulPascal.Desktop.Creative.MvShotStyle.OneTakeSteadicam));
            Assert.That(camDir.IsOpticalBokehActive, Is.True);
            app.CompanionUi.UpdateDanceUiControls();
            yield return null;
            Assert.That(app.CompanionUi.View.CreativeStudioView.MvIntervalToggleLabel.text, Is.EqualTo("Glide: Continuous"));
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "upgrade3_kpop_mv_one_take_bokeh.png"));

            // Verify live humanoid spin-safe close-up latch (verifies real VRM LeftUpperLeg/RightUpperLeg world forward sign & zero mid-shot oscillation)
            Transform avatarRoot = bridge.AvatarRoot != null ? bridge.AvatarRoot.transform : null;
            if (avatarRoot != null)
            {
                Quaternion savedRot = avatarRoot.rotation;
                try
                {
                    mv.SelectPreset("KpopChoreo");
                    mv.EvaluateShotAtBeat(12.0f, immediate: true);
                    avatarRoot.rotation = savedRot * Quaternion.Euler(0f, 180f, 0f);
                    mv.EvaluateShotAtBeat(16.1f, immediate: false);
                    Assert.That(mv.CurrentShot, Is.EqualTo(JoyfulPascal.Desktop.Creative.MvShotStyle.FormationDiagonal),
                        "KpopChoreo must skip SoloistCloseUp -> FormationDiagonal when live VRM avatar faces away on shot cut.");
                    // Turning back front mid-shot (beat 17.5, same shotStep) must NOT oscillate mid-phrase
                    avatarRoot.rotation = savedRot;
                    mv.EvaluateShotAtBeat(17.5f, immediate: false);
                    Assert.That(mv.CurrentShot, Is.EqualTo(JoyfulPascal.Desktop.Creative.MvShotStyle.FormationDiagonal),
                        "KpopChoreo must keep latched shot steady within the same 4-beat phrase instead of oscillating mid-shot.");

                    // Entering SoloistCloseUp facing front -> holds steady even if dancer turns away mid-phrase
                    mv.EvaluateShotAtBeat(12.0f, immediate: true);
                    mv.EvaluateShotAtBeat(16.1f, immediate: false);
                    Assert.That(mv.CurrentShot, Is.EqualTo(JoyfulPascal.Desktop.Creative.MvShotStyle.SoloistCloseUp));
                    avatarRoot.rotation = savedRot * Quaternion.Euler(0f, 180f, 0f);
                    mv.EvaluateShotAtBeat(17.5f, immediate: false);
                    Assert.That(mv.CurrentShot, Is.EqualTo(JoyfulPascal.Desktop.Creative.MvShotStyle.SoloistCloseUp));
                }
                finally
                {
                    avatarRoot.rotation = savedRot;
                }
            }

            mv.StopDirector();
            Assert.That(camDir.IsOpticalBokehActive, Is.False);
            Assert.That(app.CompanionUi.View.CreativeStudioView.MvStatusText.text, Does.Not.StartWith("Live •"),
                "Stopping AI MV Director must clear stale Live status text.");
            dance.SetExternalTimeDrive(false);
            dance.ExitDanceMode();
            app.SoundscapeMixer.Pause();
            yield return null;
        }

        private static IEnumerator ResetAndSettleSpringBoneForStaticShowcase(
            MiyukiUnityBridge bridge,
            float minSettleSec = 0.35f,
            int minFrames = 12,
            int maxFrames = 180)
        {
            bridge?.ActiveVrmInstance?.Runtime?.SpringBone?.RestoreInitialTransform();
            yield return null;
            // Re-zero Verlet tail history once after the first PlayMode LateUpdate commits the target pose and colliders,
            // then step static frames so hair and gold tassels drape naturally under gravity without teleport whip velocity.
            bridge?.ActiveVrmInstance?.Runtime?.SpringBone?.RestoreInitialTransform();
            float simSec = 0f;
            float deadline = Time.realtimeSinceStartup + 2.5f;
            for (int f = 0; f < maxFrames && (f < minFrames || simSec < minSettleSec) && Time.realtimeSinceStartup < deadline; f++)
            {
                yield return null;
                simSec += Mathf.Clamp(Time.deltaTime, 0f, 0.05f);
            }
        }

        private static IEnumerator AssertGoldTasselsSettledDownward(MiyukiUnityBridge bridge, string showcaseLabel)
        {
            Vrm10Instance vrm = bridge != null ? bridge.ActiveVrmInstance : null;
            Assert.That(vrm, Is.Not.Null, $"{showcaseLabel}: ActiveVrmInstance missing.");
            var springs = vrm.SpringBone != null ? vrm.SpringBone.Springs : null;
            Assert.That(springs, Is.Not.Null, $"{showcaseLabel}: VRM SpringBone.Springs missing.");

            var tasselSprings = new List<Vrm10InstanceSpringBone.Spring>(2);
            var prevTips = new List<Vector3>(2);
            for (int i = 0; i < springs.Count; i++)
            {
                var sp = springs[i];
                if (sp == null || sp.Joints == null || sp.Joints.Count < 2) continue;
                if (string.Equals(sp.Name, "GoldCord_L", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(sp.Name, "GoldCord_R", StringComparison.OrdinalIgnoreCase))
                {
                    tasselSprings.Add(sp);
                    prevTips.Add(sp.Joints[sp.Joints.Count - 1].transform.position);
                }
            }
            Assert.That(tasselSprings.Count, Is.EqualTo(2),
                $"{showcaseLabel}: Expected GoldCord_L and GoldCord_R SpringBone chains.");

            yield return null;

            for (int i = 0; i < tasselSprings.Count; i++)
            {
                var sp = tasselSprings[i];
                Vector3 rootPos = sp.Joints[0].transform.position;
                Vector3 tipPos = sp.Joints[sp.Joints.Count - 1].transform.position;
                Vector3 dir = (tipPos - rootPos).normalized;
                float stepDelta = Vector3.Distance(prevTips[i], tipPos);
                Debug.Log($"[Upgrade2 VisualQA] {showcaseLabel} {sp.Name}: dirY={dir.y:F3}, tipStep={stepDelta * 1000f:F2}mm");
                Assert.That(dir.y, Is.LessThanOrEqualTo(-0.60f),
                    $"{showcaseLabel}: {sp.Name} must hang downward (dir.y={dir.y:F3}), not whipped horizontally across face.");
                Assert.That(stepDelta, Is.LessThanOrEqualTo(0.008f),
                    $"{showcaseLabel}: {sp.Name} tip still whipping ({stepDelta * 1000f:F2}mm/frame).");
            }
        }

        private static byte[] BuildPlayModeFootIkSpinVmdBytes()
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
            WriteAscii("PlayModeIkSpin", 20);

            byte[] rootName = { 0x91, 0x53, 0x82, 0xC4, 0x82, 0xCC, 0x90, 0x65 }; // 全ての親
            byte[] centerName = { 0x83, 0x5A, 0x83, 0x93, 0x83, 0x5E, 0x81, 0x5B }; // センター
            byte[] leftFootIk = { 0x8D, 0xB6, 0x91, 0xAB, 0x82, 0x68, 0x82, 0x6A }; // 左足ＩＫ
            byte[] rightFootIk = { 0x89, 0x45, 0x91, 0xAB, 0x82, 0x68, 0x82, 0x6A }; // 右足ＩＫ
            byte[] leftToeIk = { 0x8D, 0xB6, 0x82, 0xC2, 0x82, 0xDC, 0x90, 0xE6, 0x82, 0x68, 0x82, 0x6A }; // 左つま先ＩＫ
            byte[] rightArm = { 0x89, 0x45, 0x98, 0x72 }; // 右腕
            byte[] leftArm = { 0x8D, 0xB6, 0x98, 0x72 }; // 左腕

            byte[] lin = new byte[64];
            for (int a = 0; a < 4; a++) { lin[a] = 20; lin[4 + a] = 20; lin[8 + a] = 107; lin[12 + a] = 107; }

            // 21 bone keyframes over 2.4s (72 frames @ 30fps)
            bw.Write((uint)21);
            // 全ての親: smooth 360-deg spin from frame 30 (1.0s) to frame 60 (2.0s) -> 360 deg/s!
            WriteKf(rootName, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(rootName, 30, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(rootName, 38, 0f, 0f, 0f, Quaternion.Euler(0f, 90f, 0f), lin);
            WriteKf(rootName, 45, 0f, 0f, 0f, Quaternion.Euler(0f, 180f, 0f), lin);
            WriteKf(rootName, 53, 0f, 0f, 0f, Quaternion.Euler(0f, 270f, 0f), lin);
            WriteKf(rootName, 60, 0f, 0f, 0f, Quaternion.Euler(0f, 359f, 0f), lin);
            WriteKf(rootName, 72, 0f, 0f, 0f, Quaternion.identity, lin);
            // センター: energetic bounce + spin crouch
            WriteKf(centerName, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(centerName, 15, 0f, -0.35f, 0f, Quaternion.identity, lin);
            WriteKf(centerName, 45, 0f, -1.6f, 0f, Quaternion.identity, lin);
            WriteKf(centerName, 72, 0f, 0f, 0f, Quaternion.identity, lin);
            // 左足ＩＫ: high idol step at frame 15 (t=0.5s), planted during spin
            WriteKf(leftFootIk, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(leftFootIk, 15, -0.8f, 2.8f, -3.0f, Quaternion.Euler(18f, 0f, 0f), lin);
            WriteKf(leftFootIk, 30, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(leftFootIk, 72, 0f, 0f, 0f, Quaternion.identity, lin);
            // 右足ＩＫ: planted throughout
            WriteKf(rightFootIk, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(rightFootIk, 72, 0f, 0f, 0f, Quaternion.identity, lin);
            // 左つま先ＩＫ: toe point at frame 15
            WriteKf(leftToeIk, 0, 0f, 0f, 0f, Quaternion.identity, lin);
            WriteKf(leftToeIk, 15, 0f, 0.8f, 0f, Quaternion.identity, lin);
            // Expressive K-pop arms
            WriteKf(rightArm, 15, 0f, 0f, 0f, Quaternion.Euler(0f, 0f, 45f), lin);
            WriteKf(leftArm, 15, 0f, 0f, 0f, Quaternion.Euler(0f, 0f, -25f), lin);

            bw.Write((uint)0); // morphs
            bw.Write((uint)0); // camera
            return ms.ToArray();
        }

        private static Texture2D CaptureCameraTextureSync(Camera cam, int width, int height)
        {
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 4
            };
            rt.Create();
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                return tex;
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
        }

        private static IEnumerator CaptureAndSave(Camera cam, int width, int height, string outPath)
        {
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();

            Transform uiTf = cam.transform.Find("MiyukiUiOverlayCamera");
            Camera uiCam = uiTf != null ? uiTf.GetComponent<Camera>() : null;
            UniversalAdditionalCameraData baseData = cam.GetUniversalAdditionalCameraData();
            bool renderUiOverlay = uiCam != null && uiCam.enabled && uiCam.gameObject.activeInHierarchy;

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 4
            };
            rt.Create();

            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            if (!renderUiOverlay)
            {
                try
                {
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;

                    var tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                    File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(tex));
                    UnityEngine.Object.Destroy(tex);
                    Assert.That(File.Exists(outPath), Is.True, $"Missing capture at {outPath}");
                }
                finally
                {
                    RenderTexture.active = prevActive;
                    cam.targetTexture = prevTarget;
                    rt.Release();
                    UnityEngine.Object.Destroy(rt);
                }
                yield break;
            }

            UniversalAdditionalCameraData uiData = uiCam.GetUniversalAdditionalCameraData();
            var uiRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 4
            };
            uiRt.Create();

            bool wasStacked = baseData != null && baseData.cameraStack != null && baseData.cameraStack.Contains(uiCam);
            RenderTexture prevUiTarget = uiCam.targetTexture;
            CameraClearFlags prevUiClear = uiCam.clearFlags;
            Color prevUiBg = uiCam.backgroundColor;
            float prevUiFov = uiCam.fieldOfView;
            CameraRenderType prevUiType = uiData != null ? uiData.renderType : CameraRenderType.Overlay;
            bool prevUiPost = uiData != null && uiData.renderPostProcessing;
            CameraOverrideOption prevUiColorOpt = uiData != null ? uiData.requiresColorOption : CameraOverrideOption.UsePipelineSettings;
            CameraOverrideOption prevUiDepthOpt = uiData != null ? uiData.requiresDepthOption : CameraOverrideOption.UsePipelineSettings;

            try
            {
                if (wasStacked) baseData.cameraStack.Remove(uiCam);

                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;

                var texScene = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                texScene.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texScene.Apply(updateMipmaps: false, makeNoLongerReadable: false);

                Shader.SetGlobalTexture("_CameraOpaqueTexture", rt);
                if (uiData != null)
                {
                    uiData.renderType = CameraRenderType.Base;
                    uiData.renderPostProcessing = false;
                    uiData.requiresColorOption = CameraOverrideOption.Off;
                    uiData.requiresDepthOption = CameraOverrideOption.Off;
                }
                uiCam.fieldOfView = cam.fieldOfView;
                uiCam.clearFlags = CameraClearFlags.SolidColor;
                uiCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                uiCam.targetTexture = uiRt;
                Canvas.ForceUpdateCanvases();
                uiCam.Render();
                RenderTexture.active = uiRt;

                var texUi = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                texUi.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texUi.Apply(updateMipmaps: false, makeNoLongerReadable: false);

                Color[] sPx = texScene.GetPixels();
                Color[] uPx = texUi.GetPixels();
                for (int i = 0; i < sPx.Length; i++)
                {
                    float uA = uPx[i].a;
                    if (uA <= 0.0005f) continue;
                    Color sLin = sPx[i].linear;
                    Color uLin = uPx[i].linear;
                    Color outLin = new Color(
                        uLin.r + sLin.r * (1f - uA),
                        uLin.g + sLin.g * (1f - uA),
                        uLin.b + sLin.b * (1f - uA),
                        1f);
                    sPx[i] = outLin.gamma;
                }
                texScene.SetPixels(sPx);
                texScene.Apply(updateMipmaps: false, makeNoLongerReadable: false);

                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(texScene));
                UnityEngine.Object.Destroy(texUi);
                UnityEngine.Object.Destroy(texScene);
                Assert.That(File.Exists(outPath), Is.True, $"Missing capture at {outPath}");
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                uiCam.targetTexture = prevUiTarget;
                uiCam.clearFlags = prevUiClear;
                uiCam.backgroundColor = prevUiBg;
                uiCam.fieldOfView = prevUiFov;
                if (uiData != null)
                {
                    uiData.renderType = prevUiType;
                    uiData.renderPostProcessing = prevUiPost;
                    uiData.requiresColorOption = prevUiColorOpt;
                    uiData.requiresDepthOption = prevUiDepthOpt;
                }
                if (wasStacked && baseData != null && baseData.cameraStack != null && !baseData.cameraStack.Contains(uiCam))
                {
                    baseData.cameraStack.Add(uiCam);
                }
                uiRt.Release();
                UnityEngine.Object.Destroy(uiRt);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
        }
    }
}
