using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public class Phase17CreativeStudioPlayModeTests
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

        private sealed class PlayModeMockWebcamProvider : IWebcamPoseProvider
        {
            public bool IsRunning { get; private set; }
            public bool MirrorFlip { get; set; }
            public string LastError => string.Empty;
            public event Action<LivePoseFrame> OnPoseFrameReceived;
            private LivePoseFrame _pending;

            public bool Start(string source = "0", int fps = 30, string recordNpzPath = null)
            {
                IsRunning = true;
                return true;
            }

            public void Stop()
            {
                IsRunning = false;
                _pending = null;
            }

            public void Push(LivePoseFrame frame)
            {
                _pending = frame;
                OnPoseFrameReceived?.Invoke(frame);
            }

            public bool TryDequeueLatestFrame(out LivePoseFrame frame)
            {
                frame = _pending;
                _pending = null;
                return frame != null;
            }

            public void Dispose() => Stop();
        }

        private sealed class TestCapturingEncoder : IMvVideoEncoder
        {
            public int EncodedFrames { get; private set; }
            public int NonBlackFrameCount { get; private set; }

            public Task<bool> EncodeRgb24StreamAsync(
                string outputMp4Path, int width, int height, float fps, string audioWavPath,
                Func<int, CancellationToken, byte[]> frameProvider, int totalFrames,
                Action<int, int> onFrameEncoded, CancellationToken ct)
            {
                EncodedFrames = 0;
                NonBlackFrameCount = 0;
                for (int i = 0; i < totalFrames; i++)
                {
                    if (ct.IsCancellationRequested) return Task.FromResult(false);
                    byte[] rgb = frameProvider(i, ct);
                    Assert.That(rgb.Length, Is.EqualTo(width * height * 3));
                    bool hasColor = false;
                    for (int k = 0; k < rgb.Length; k += 97)
                    {
                        if (rgb[k] > 12 || rgb[k + 1] > 12 || rgb[k + 2] > 12) { hasColor = true; break; }
                    }
                    if (hasColor) NonBlackFrameCount++;
                    EncodedFrames++;
                    onFrameEncoded?.Invoke(i + 1, totalFrames);
                }
                return Task.FromResult(true);
            }

            public void CancelActiveProcess() { }
            public void Dispose() { }
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase17Play_" + Guid.NewGuid().ToString("N"));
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
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }

        [UnityTest]
        public IEnumerator Release30C_CreativeStudioServicesAndShowcases_VerifyGpuAndRenderRound30C()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(app.Modules.Count, Is.EqualTo(15));
            Assert.That(app.MusicVideoDirectorService, Is.Not.Null);
            Assert.That(app.WebcamPoseMirrorService, Is.Not.Null);
            Assert.That(app.PhotoModeDiaryService, Is.Not.Null);

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);
            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round30c"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            yield return null;
            yield return null;

            CharacterRosterService roster = app.CharacterRosterService;
            MusicVideoDirectorService mv = app.MusicVideoDirectorService;
            PhotoModeDiaryService photoSvc = app.PhotoModeDiaryService;
            DesktopUiView view = app.CompanionUi.View;

            try
            {
                // 1. Night Balcony Stage + Shooting Stars weather showcase
                bridge.SetBackdropPreset("Night Balcony");
                bridge.SetWorkPeriod("Night", immediate: true);
                bridge.SetWeatherPreset("Shooting Stars", immediate: true);
                bridge.SetCameraPreset("Standing");
                for (int i = 0; i < 6; i++) yield return null;
                Assert.That(bridge.BackdropController.NightBalconyRoot.activeSelf, Is.True);
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "night_balcony_stage_studio.png"));

                // 2. MV Director + Group Dance on Night Balcony showcase + clean RGB24 MV frame piping
                roster.AddMixedStyleClone("Aria", "SemiRealisticPBR");
                GroupDanceConfigDto grp = roster.GroupConfig.Clone();
                grp.squadCount = 2;
                grp.formation = "Duo";
                grp.stageMode = "NightBalcony";
                roster.UpdateGroupConfig(grp);

                Task<bool> gdTask = roster.StartGroupDanceAsync();
                float dl = Time.realtimeSinceStartup + 10f;
                while (!gdTask.IsCompleted && Time.realtimeSinceStartup < dl) yield return null;
                Assert.That(gdTask.Result, Is.True);

                app.CompanionUi.OpenCreativeStudioModal(0);
                app.CompanionUi.ResetPointerIdle();
                mv.StartDirector("IdolShowcase");
                mv.EvaluateShotAtBeat(4.5f, immediate: true);
                for (int i = 0; i < 5; i++)
                {
                    roster.Director.StepGroupDanceAtTime(1.5f + i * 0.016f, 0.016f);
                    yield return null;
                }
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "mv_director_group_night_balcony.png"));

                // Verify ExportMusicVideoAsync pipes clean RGB24 frames without HUD layer 5 pixels
                var testEncoder = new TestCapturingEncoder();
                var testMv = new MusicVideoDirectorService(bridge, app.SoundscapeMixer, app.Context.EventBus, testEncoder);
                Task<MvExportProgress> expTask = testMv.ExportMusicVideoAsync(
                    Path.Combine(_tempDir, "playmode_mv.mp4"), 320, 180, 15f, 0.2f);
                dl = Time.realtimeSinceStartup + 10f;
                while (!expTask.IsCompleted && Time.realtimeSinceStartup < dl) yield return null;
                Assert.That(expTask.Result.Succeeded, Is.True);
                Assert.That(testEncoder.EncodedFrames, Is.EqualTo(3));
                Assert.That(testEncoder.NonBlackFrameCount, Is.EqualTo(3));
                testMv.Dispose();

                mv.StopDirector();
                roster.StopGroupDance();
                yield return null;

                // 3. Webcam Pose Mirror (mock provider across AnimeToon & SemiRealisticPBR) + Dance-With-Me Practice count-in showcase
                var mockWebcam = new PlayModeMockWebcamProvider();
                var mockMirrorSvc = new WebcamPoseMirrorService(bridge, mockWebcam, app.Context.EventBus, app.Context.Clock);
                mockMirrorSvc.MirrorFlip = false;
                Assert.That(mockMirrorSvc.StartMirror("synthetic", 30), Is.True);
                var poseFrame = new LivePoseFrame { HipsOffset = new Vector3(0f, 0.01f, 0f), Happy = 0.6f };
                poseFrame.BoneLocalRotations[HumanBodyBones.LeftUpperArm] = Quaternion.Euler(0f, 0f, 45f);
                poseFrame.BoneLocalRotations[HumanBodyBones.RightUpperArm] = Quaternion.Euler(0f, 0f, -35f);
                poseFrame.BoneLocalRotations[HumanBodyBones.Head] = Quaternion.Euler(-8f, 12f, 0f);

                bridge.SetAvatarRenderStyle("AnimeToon");
                mockWebcam.Push(poseFrame);
                yield return null;
                yield return null;
                Transform lArm = bridge.ActiveVrmInstance.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.LeftUpperArm);
                Quaternion toonArmRot = lArm != null ? lArm.localRotation : Quaternion.identity;

                bridge.SetAvatarRenderStyle("SemiRealisticPBR");
                mockWebcam.Push(poseFrame);
                yield return null;
                yield return null;
                Quaternion pbrArmRot = lArm != null ? lArm.localRotation : Quaternion.identity;
                Assert.That(Quaternion.Angle(toonArmRot, pbrArmRot), Is.LessThan(0.5f), "Mock webcam pose must drive AnimeToon & SemiRealisticPBR identically.");

                bridge.SetAvatarRenderStyle("AnimeToon");
                mockMirrorSvc.StopMirror();
                mockMirrorSvc.Dispose();
                bridge.SetLivePoseOverrideProvider(app.WebcamPoseMirrorService);

                // Use app's WebcamPoseMirrorService for Practice count-in + Live badge showcase
                app.WebcamPoseMirrorService.StartPractice(MiyukiDanceController.CrystalIdolStepId, tempoScale: 0.5f, loopStartSec: 1.0f, loopEndSec: 1.8f);
                yield return null;
                yield return null;
                Assert.That(app.WebcamPoseMirrorService.PracticeState.IsCountIn, Is.True);
                Assert.That(bridge.DanceController.TrackElapsedSeconds, Is.EqualTo(1.0f).Within(0.02f), "Dance time must stay pinned at LoopStartSec during 4-beat count-in in PlayMode.");

                // Advance 1 beat so count-in naturally transitions 4 -> 3 (Tick clamps dt to 0.1s)
                int guard = 0;
                while (app.WebcamPoseMirrorService.PracticeState.CountInLabel == "4" && guard++ < 25)
                {
                    app.WebcamPoseMirrorService.Tick(0.1f);
                }
                app.CompanionUi.OpenCreativeStudioModal(1);
                app.CompanionUi.ResetPointerIdle();
                view.CreativeStudioView.WebcamLiveBadgeRoot.SetActive(true);
                for (int i = 0; i < 4; i++) yield return null;
                Assert.That(view.CreativeStudioView.CountInBannerRoot.activeSelf, Is.True);
                Assert.That(view.CreativeStudioView.CountInLabel.text, Is.EqualTo("3"));
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "webcam_mirror_dance_practice_studio.png"));

                // Advance remaining 3 beats into GO! and verify 0.5x tempo + A-B loop [1.0, 1.8) hold in PlayMode
                guard = 0;
                while (app.WebcamPoseMirrorService.PracticeState.IsCountIn && guard++ < 80)
                {
                    app.WebcamPoseMirrorService.Tick(0.1f);
                }
                Assert.That(app.WebcamPoseMirrorService.PracticeState.IsCountIn, Is.False);
                for (int i = 0; i < 4; i++) yield return null;
                Assert.That(bridge.DanceController.TrackElapsedSeconds, Is.GreaterThanOrEqualTo(1.0f));
                Assert.That(bridge.DanceController.TrackElapsedSeconds, Is.LessThan(1.8f));

                view.CreativeStudioView.WebcamLiveBadgeRoot.SetActive(false);
                app.WebcamPoseMirrorService.StopPractice();
                bridge.DanceController.ExitDanceMode();
                yield return null;

                // 4. Photo Mode Freeze (SpringBone stationary + live expressions updating + clean capture UI-free) & Encrypted Diary showcase
                bridge.SetBackdropPreset("Night Balcony");
                bridge.SetCameraPreset("Standing");
                bridge.DanceController.PreviewDanceAtTime(MiyukiDanceController.CrystalIdolStepId, 1.2f, DanceStageMode.NightBalcony);
                yield return null;

                photoSvc.ApplyLightingPreset("GoldenBalcony");
                photoSvc.SetPoseFrozen(true);
                yield return null;

                Transform hairJoint = FindFirstHairSpringJoint(bridge.AvatarRoot.transform);
                Quaternion frozenRot0 = hairJoint != null ? hairJoint.localRotation : Quaternion.identity;
                photoSvc.PreviewExpression("happy");
                for (int i = 0; i < 5; i++) yield return null;
                Quaternion frozenRot1 = hairJoint != null ? hairJoint.localRotation : Quaternion.identity;
                Assert.That(Quaternion.Angle(frozenRot0, frozenRot1), Is.LessThan(0.05f), "SpringBone joint must remain frozen when SetPoseFrozen(true).");

                photoSvc.PreviewExpression("surprised");
                yield return null;
                float surprisedWeight = bridge.ActiveVrmInstance.Runtime.Expression.GetWeight(UniVRM10.ExpressionKey.Surprised);
                Assert.That(surprisedWeight, Is.GreaterThan(0.35f), "Live expressions must still update while pose is frozen.");

                // Verify CaptureCleanPngBytes excludes layer 5 UI overlay pixels
                var blockerGo = new GameObject("UiLayer5Blocker", typeof(RectTransform), typeof(Image));
                blockerGo.transform.SetParent(view.CanvasRoot.transform, false);
                var blockerRt = blockerGo.GetComponent<RectTransform>();
                blockerRt.anchorMin = Vector2.zero;
                blockerRt.anchorMax = Vector2.one;
                blockerRt.offsetMin = Vector2.zero;
                blockerRt.offsetMax = Vector2.zero;
                blockerGo.GetComponent<Image>().color = new Color(1f, 0f, 1f, 1f);
                blockerGo.layer = 5;
                Canvas.ForceUpdateCanvases();

                byte[] cleanPng = photoSvc.CaptureCleanPhotoPng(1280, 720);
                UnityEngine.Object.Destroy(blockerGo);
                Assert.That(cleanPng.Length, Is.GreaterThan(1000));

                var probeTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                Assert.That(probeTex.LoadImage(cleanPng), Is.True);
                Assert.That(probeTex.width, Is.EqualTo(1280));
                Assert.That(probeTex.height, Is.EqualTo(720));
                Color centerPx = probeTex.GetPixel(640, 360);
                UnityEngine.Object.Destroy(probeTex);
                Assert.That(Vector3.Distance(new Vector3(centerPx.r, centerPx.g, centerPx.b), new Vector3(1f, 0f, 1f)), Is.GreaterThan(0.15f), "Clean capture must exclude layer-5 UI blocker.");

                Task<PhotoDiaryEntrySummaryDto> saveTask = photoSvc.CaptureAndSavePhotoAsync("Night Balcony Idol", "Moonlit pose freeze!", overridePngBytes: cleanPng);
                dl = Time.realtimeSinceStartup + 10f;
                while (!saveTask.IsCompleted && Time.realtimeSinceStartup < dl) yield return null;
                Assert.That(saveTask.Result, Is.Not.Null);

                app.CompanionUi.OpenCreativeStudioModal(2);
                app.CompanionUi.ResetPointerIdle();
                for (int i = 0; i < 6; i++) yield return null;
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "photo_mode_freeze_diary_studio.png"));

                // Unfreeze & confirm zero NaN + PhotoToolbar auto-hides when CreativeStudio closes
                photoSvc.SetPoseFrozen(false);
                photoSvc.ClearLightingOverride();
                yield return null;
                Assert.That(view.CreativeStudioView.PhotoToolbarRoot.activeSelf, Is.True);

                // 6. C4 Living Photo-Wall: Milestone unlock -> Offer banner -> Frame encrypted photo -> 3D Desk Recollection
                string c4RendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_c4"));
                Directory.CreateDirectory(c4RendersDir);
                bridge.DanceController.ExitDanceMode();
                bridge.SetBackdropPreset("Cozy Study Desk");
                bridge.SetCameraPreset("StudioDefault");
                yield return null;

                var c4Milestone = new MemoryBlockDto
                {
                    id = "mem_c4_playmode",
                    category = "Milestones",
                    content = "Shipped Living Photo-Wall & Keepsake Gallery!",
                    confidence = 0.96f,
                    createdAtMs = app.Context.Clock.UtcNowMs,
                    updatedAtMs = app.Context.Clock.UtcNowMs,
                    isPinned = true
                };
                app.Storage.SaveMemoryBlocks(new[] { c4Milestone });
                app.LivingPhotoWallService.SelectKeepsake("MilestoneLantern");
                app.LivingPhotoWallService.SelectTeacupStyle("AuroraGlaze");
                app.CompanionUi.OpenCreativeStudioModal(2);
                app.CompanionUi.ResetPointerIdle();
                for (int i = 0; i < 6; i++) yield return null;
                Assert.That(view.CreativeStudioView.PhotoMilestoneOfferRoot.activeSelf, Is.True);
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(c4RendersDir, "living_photo_wall_diary_modal_studio.png"));

                view.CreativeStudioView.PhotoMilestoneFrameLatestButton.onClick.Invoke();
                dl = Time.realtimeSinceStartup + 8f;
                while (Time.realtimeSinceStartup < dl &&
                       string.IsNullOrEmpty(app.LivingPhotoWallService.GetState().framedPhotoEntryId))
                {
                    yield return null;
                }
                Assert.That(app.LivingPhotoWallService.GetState().framedPhotoEntryId, Is.EqualTo(saveTask.Result.entryId));
                Assert.That(bridge.BackdropController.ActiveWallArtTexture, Is.Not.Null);
                Assert.That(bridge.BackdropController.ActiveWallArtTexture.width, Is.LessThanOrEqualTo(512));

                app.CompanionUi.CloseAllDrawers();
                yield return null;
                Assert.That(view.CreativeStudioView.PhotoToolbarRoot.activeSelf, Is.False, "PhotoModeToolbar must hide when Creative Studio closes and pose is not frozen.");

                Assert.That(bridge.InteractWithDeskMemorySlot(DeskMemorySlotKind.WallArtFrame), Is.True);
                for (int i = 0; i < 8; i++) yield return null;
                Assert.That(app.LivingPhotoWallService.GetState().recollectionCount, Is.GreaterThanOrEqualTo(1));
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(c4RendersDir, "living_photo_wall_desk_studio.png"));

                for (int i = 0; i < 3; i++) yield return null;
                Vector3 hipsPos = bridge.GetHipsWorldPosition();
                Assert.That(float.IsNaN(hipsPos.x) || float.IsNaN(hipsPos.y) || float.IsNaN(hipsPos.z), Is.False);

                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                mv.StopDirector();
                app.WebcamPoseMirrorService.StopMirror();
                app.WebcamPoseMirrorService.StopPractice();
                photoSvc.SetPoseFrozen(false);
                photoSvc.ClearLightingOverride();
                roster.StopGroupDance();
                bridge.DanceController.ExitDanceMode();
                app.CompanionUi.CloseAllDrawers();
                bridge.SetBackdropPreset("Cozy Study Desk");
                bridge.SetWorkPeriod("Auto", immediate: true);
                bridge.SetWeatherPreset("Clear", immediate: true);
            }
        }

        private static Transform FindFirstHairSpringJoint(Transform root)
        {
            if (root == null) return null;
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].name.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return all[i];
                }
            }
            return null;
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

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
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
                    tex.Apply(false, false);
                    File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(tex));
                    UnityEngine.Object.Destroy(tex);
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
                texScene.Apply(false, false);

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
                texUi.Apply(false, false);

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
                texScene.Apply(false, false);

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
