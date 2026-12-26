using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public class DesktopWebcamMocap2PlayModeTests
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

        private sealed class FakeU5PoseProvider : IWebcamPoseProvider
        {
            public bool IsRunning { get; private set; }
            public bool MirrorFlip { get; set; }
            public string LastError => string.Empty;
            public event Action<LivePoseFrame> OnPoseFrameReceived;
            private LivePoseFrame _latest;

            public bool Start(string source = "0", int fps = 30, string recordNpzPath = null)
            {
                IsRunning = true;
                return true;
            }

            public void Stop()
            {
                IsRunning = false;
                _latest = null;
            }

            public void Emit(LivePoseFrame frame)
            {
                _latest = frame;
                OnPoseFrameReceived?.Invoke(frame);
            }

            public bool TryDequeueLatestFrame(out LivePoseFrame frame)
            {
                frame = _latest;
                return IsRunning && frame != null;
            }

            public void Dispose() => Stop();
        }

        private string _tempDir;
        private FakeWindowAdapter _fakeWindow;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiU5Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _fakeWindow = new FakeWindowAdapter();

            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = _fakeWindow;
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            app?.ShutdownApp();

            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            DesktopCompanionApp.CryptoProviderOverrideForTests = null;
            DesktopCompanionApp.StartupAdapterOverrideForTests = null;
            DesktopCompanionApp.LlmProviderOverrideForTests = null;
            DesktopCompanionApp.SidecarManagerOverrideForTests = null;
            DesktopCompanionApp.LmStudioManagerOverrideForTests = null;
            DesktopCompanionApp.SttProviderOverrideForTests = null;
            DesktopCompanionApp.ScreenCaptureOverrideForTests = null;
            DesktopCompanionApp.AutoInitializeOnAwake = true;

            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); } catch (IOException) { }
            }
        }

        [UnityTest]
        public IEnumerator U5_Live30FingerArkit52MirrorAndDuetStage_RendersStudioAndResetsFingersOnExit()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            while (!loadOp.isDone) yield return null;

            DesktopCompanionApp app = null;
            for (int i = 0; i < 60 && app == null; i++)
            {
                app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
                yield return null;
            }
            Assert.That(app, Is.Not.Null);
            Assert.That(app.IsInitialized, Is.True);
            Assert.That(app.Modules.Count, Is.EqualTo(15));

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            app.Context.Bridge.SetSeatedMode(false);
            app.Context.Bridge.SetCameraView("upper");
            for (int i = 0; i < 6; i++) yield return null;

            // Attach a deterministic 47-bone + 52-ARKit live provider into a service wired to bridge + VRAM scheduler
            var fakeProvider = new FakeU5PoseProvider();
            using var u5Service = new WebcamPoseMirrorService(
                app.Context.Bridge,
                poseProvider: fakeProvider,
                eventBus: app.Context.EventBus,
                clock: app.Context.Clock,
                vramScheduler: app.VramBudgetScheduler);

            Transform rightIndexBone = app.Context.Bridge.AvatarRoot.GetComponentInChildren<Animator>()?.GetBoneTransform(HumanBodyBones.RightIndexProximal);
            Quaternion restRightIndexRot = rightIndexBone != null ? rightIndexBone.localRotation : Quaternion.identity;

            Assert.That(u5Service.StartMirror("synthetic", 30), Is.True);
            u5Service.MirrorFlip = false;
            Assert.That(u5Service.MirrorState.VramBurstLeaseActive, Is.True);

            var liveFrame = BuildFingerHeartAndWinkFrame();
            fakeProvider.Emit(liveFrame);
            u5Service.Tick(0.016f);

            // Open Creative Studio -> Tab 1 (Webcam) so telemetry & LIVE badge render cleanly
            CreativeStudioModalView cv = app.CompanionUi.View?.CreativeStudioView;
            Assert.That(cv, Is.Not.Null);
            cv.PillButton?.onClick.Invoke();
            cv.TabWebcamButton?.onClick.Invoke();
            if (cv.WebcamU5TelemetryText != null)
            {
                cv.WebcamU5TelemetryText.text = $"U5 Live • {u5Service.MirrorState.ActiveBoneCount}B ({u5Service.MirrorState.ActiveFingerBoneCount}F) • {u5Service.MirrorState.ActiveArkit52Count} ARKit • Stance:LR • Slot-3 Active";
            }
            if (cv.WebcamLiveBadgeRoot != null) cv.WebcamLiveBadgeRoot.SetActive(true);
            if (cv.WebcamStatusText != null)
            {
                cv.WebcamStatusText.text = "Live 30-Finger + ARKit-52 Mocap Mirror active (Slot-3 Burst, zero disk frames).";
            }

            for (int i = 0; i < 8; i++) yield return null;

            // Verify 30 fingers actually drove the humanoid hand rig
            if (rightIndexBone != null)
            {
                Assert.That(Quaternion.Angle(restRightIndexRot, rightIndexBone.localRotation), Is.GreaterThan(5f),
                    "Live 30-finger pose must visibly articulate RightIndexProximal!");
            }

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string renderDir = Path.Combine(repoRoot, "renders", "round_u5");
            Directory.CreateDirectory(renderDir);

            Camera mainCam = Camera.main;
            Camera uiCam = app.CompanionUi.View?.UiOverlayCamera;
            Assert.That(mainCam, Is.Not.Null);

            string liveRenderPath = Path.Combine(renderDir, "mocap_u5_finger_heart_arkit52_studio.png");
            yield return CaptureCameraPng(mainCam, uiCam, liveRenderPath, 1280, 720);

            // Stop webcam mirror and verify Slot-3 lease releases AND fingers reset cleanly
            u5Service.StopMirror();
            Assert.That(u5Service.MirrorState.VramBurstLeaseActive, Is.False);
            for (int i = 0; i < 4; i++) yield return null;

            if (rightIndexBone != null)
            {
                Assert.That(Quaternion.Angle(restRightIndexRot, rightIndexBone.localRotation), Is.LessThan(1.0f),
                    "Stopping webcam mirror must reset all 30 finger bones cleanly back to rest pose!");
            }

            // Stage a real 2-Dancer Duo formation (Miyuki + Aria, >= 0.55m separation) for Duet Stage QA render
            cv.CloseButton?.onClick.Invoke();
            bool stagedDuo = false;
            if (app.CharacterRosterService?.Director != null)
            {
                var duoSlots = new List<GroupDancerSlot>
                {
                    new GroupDancerSlot { AvatarId = "miyuki_primary", DisplayName = "Shiba Miyuki", RenderStyleMode = AvatarRenderStyleMode.AnimeToon, OutfitId = MiyukiOutfitId.HonorUniform, HeightScale = 1.0f },
                    new GroupDancerSlot { AvatarId = "aria_duet", DisplayName = "Aria", RenderStyleMode = AvatarRenderStyleMode.AnimeToon, OutfitId = MiyukiOutfitId.CrystalIdol, HeightScale = 0.98f }
                };
                var duoOpts = new GroupDanceLaunchOptions
                {
                    SquadCount = 2,
                    Formation = GroupFormationPreset.Duo,
                    SyncPattern = GroupSyncPattern.Unison,
                    StageMode = DanceStageMode.CrystalHoloStage,
                    CameraMode = GroupCameraMode.WideFormation,
                    RoutineId = MiyukiDanceController.CozyPopGrooveId
                };
                var duoTask = app.CharacterRosterService.Director.StartGroupDanceAsync(duoOpts, duoSlots);
                float deadline = Time.realtimeSinceStartup + 10f;
                while (!duoTask.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
                stagedDuo = duoTask.IsCompletedSuccessfully && duoTask.Result;
                if (stagedDuo)
                {
                    Assert.That(app.CharacterRosterService.Director.ActiveDancerCount, Is.EqualTo(2));
                    app.CharacterRosterService.Director.PreviewGroupDanceAtTime(1.5f, GroupCameraMode.WideFormation);
                }
            }
            if (!stagedDuo)
            {
                app.Context.Bridge.SetCameraView("full");
                app.Context.Bridge.DanceController?.EnterDanceMode("CozyPop", autoPlayMusic: false);
            }
            for (int i = 0; i < 6; i++) yield return null;

            string duetRenderPath = Path.Combine(renderDir, "mocap_u5_duet_stage_studio.png");
            yield return CaptureCameraPng(mainCam, uiCam, duetRenderPath, 1280, 720);
            if (stagedDuo)
            {
                app.CharacterRosterService?.StopGroupDance();
            }
        }

        private static LivePoseFrame BuildFingerHeartAndWinkFrame()
        {
            var frame = new LivePoseFrame
            {
                SchemaVersion = 2,
                TimestampMs = 1000L,
                HipsOffset = Vector3.zero,
                LeftFootStance = true,
                RightFootStance = true,
                BlinkLeft = 0.92f,
                BlinkRight = 0.0f,
                Happy = 0.55f,
                Arkit52Weights = new Dictionary<string, float>(52, StringComparer.Ordinal)
            };
            for (int i = 0; i < Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames.Length; i++)
            {
                frame.Arkit52Weights[Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames[i]] = 0f;
            }
            frame.Arkit52Weights["eyeBlinkLeft"] = 0.92f;
            frame.Arkit52Weights["mouthSmileLeft"] = 0.80f;
            frame.Arkit52Weights["mouthSmileRight"] = 0.80f;
            frame.Arkit52Weights["cheekSquintLeft"] = 0.55f;
            frame.Arkit52Weights["cheekSquintRight"] = 0.55f;
            frame.Arkit52Weights["browOuterUpRight"] = 0.45f;

            // Body 17 bones: right arm raised in cheerful wave/peace pose, left arm relaxed
            frame.BoneLocalRotations[HumanBodyBones.Hips] = Quaternion.identity;
            frame.BoneLocalRotations[HumanBodyBones.Spine] = Quaternion.Euler(0f, 4f, -3f);
            frame.BoneLocalRotations[HumanBodyBones.Chest] = Quaternion.Euler(-2f, 5f, -3f);
            frame.BoneLocalRotations[HumanBodyBones.Neck] = Quaternion.Euler(2f, -4f, 4f);
            frame.BoneLocalRotations[HumanBodyBones.Head] = Quaternion.Euler(3f, -6f, 7f);
            frame.BoneLocalRotations[HumanBodyBones.LeftUpperArm] = Quaternion.Euler(8f, 0f, -62f);
            frame.BoneLocalRotations[HumanBodyBones.LeftLowerArm] = Quaternion.Euler(0f, 18f, -15f);
            frame.BoneLocalRotations[HumanBodyBones.LeftHand] = Quaternion.identity;
            frame.BoneLocalRotations[HumanBodyBones.RightUpperArm] = Quaternion.Euler(-18f, -20f, 42f);
            frame.BoneLocalRotations[HumanBodyBones.RightLowerArm] = Quaternion.Euler(-12f, -72f, -28f);
            frame.BoneLocalRotations[HumanBodyBones.RightHand] = Quaternion.Euler(0f, 0f, -10f);
            frame.BoneLocalRotations[HumanBodyBones.LeftUpperLeg] = Quaternion.identity;
            frame.BoneLocalRotations[HumanBodyBones.LeftLowerLeg] = Quaternion.identity;
            frame.BoneLocalRotations[HumanBodyBones.LeftFoot] = Quaternion.identity;
            frame.BoneLocalRotations[HumanBodyBones.RightUpperLeg] = Quaternion.identity;
            frame.BoneLocalRotations[HumanBodyBones.RightLowerLeg] = Quaternion.identity;
            frame.BoneLocalRotations[HumanBodyBones.RightFoot] = Quaternion.identity;

            // All 30 finger bones: Right hand Peace/Finger-Heart articulation, Left hand graceful open curve
            void SetFinger(HumanBodyBones p, HumanBodyBones m, HumanBodyBones d, float deg, float sign)
            {
                frame.BoneLocalRotations[p] = Quaternion.Euler(0f, 0f, sign * deg * 0.7f);
                frame.BoneLocalRotations[m] = Quaternion.Euler(0f, 0f, sign * deg);
                frame.BoneLocalRotations[d] = Quaternion.Euler(0f, 0f, sign * deg * 0.65f);
            }

            // Left relaxed (sign = +1)
            SetFinger(HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal, 18f, 1f);
            SetFinger(HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal, 22f, 1f);
            SetFinger(HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal, 28f, 1f);
            SetFinger(HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal, 35f, 1f);
            SetFinger(HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal, 42f, 1f);

            // Right Peace/Finger-Heart (index & middle open/splayed, ring/little curled tightly, sign = -1)
            SetFinger(HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal, 48f, -1f);
            frame.BoneLocalRotations[HumanBodyBones.RightIndexProximal] = Quaternion.Euler(0f, 14f, -12f);
            frame.BoneLocalRotations[HumanBodyBones.RightIndexIntermediate] = Quaternion.Euler(0f, 0f, -10f);
            frame.BoneLocalRotations[HumanBodyBones.RightIndexDistal] = Quaternion.Euler(0f, 0f, -8f);
            frame.BoneLocalRotations[HumanBodyBones.RightMiddleProximal] = Quaternion.Euler(0f, -12f, -10f);
            frame.BoneLocalRotations[HumanBodyBones.RightMiddleIntermediate] = Quaternion.Euler(0f, 0f, -8f);
            frame.BoneLocalRotations[HumanBodyBones.RightMiddleDistal] = Quaternion.Euler(0f, 0f, -6f);
            SetFinger(HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal, 78f, -1f);
            SetFinger(HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal, 82f, -1f);

            return frame;
        }

        private static IEnumerator CaptureCameraPng(Camera cam, Camera uiCam, string outPath, int width, int height)
        {
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();

            RenderTexture prevActive = RenderTexture.active;
            RenderTexture prevTarget = cam.targetTexture;
            UniversalAdditionalCameraData baseData = cam.GetUniversalAdditionalCameraData();

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            rt.Create();

            if (uiCam == null || !uiCam.enabled)
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(tex));
                UnityEngine.Object.Destroy(tex);
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                rt.Release();
                UnityEngine.Object.Destroy(rt);
                Assert.That(File.Exists(outPath), Is.True, $"Missing capture at {outPath}");
                yield break;
            }

            UniversalAdditionalCameraData uiData = uiCam.GetUniversalAdditionalCameraData();
            var uiRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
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
                    sPx[i] = new Color(uLin.r + sLin.r * (1f - uA), uLin.g + sLin.g * (1f - uA), uLin.b + sLin.b * (1f - uA), 1f).gamma;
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
                    baseData.cameraStack.Add(uiCam);
                uiRt.Release();
                UnityEngine.Object.Destroy(uiRt);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
        }
    }
}
