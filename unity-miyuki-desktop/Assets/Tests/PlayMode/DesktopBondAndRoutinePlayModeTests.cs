using System;
using System.Collections;
using System.IO;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public sealed class DesktopBondAndRoutinePlayModeTests
    {
        private const string SceneName = "DesktopCompanion";

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public WindowRect Rect { get; private set; } = new WindowRect(80, 80, 1280, 720);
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
            public System.Collections.Generic.IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1") };
            public MonitorWorkArea GetPrimaryWorkArea() => new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1");
            public MonitorWorkArea GetCurrentMonitorWorkArea() => new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1");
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

        private sealed class FakePlayVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; set; }
            public string ActiveVoiceName => "FakePlayVoice";
            public void Speak(string text, float rate = 1f, float volume = 1f) => IsSpeaking = false;
            public void Stop() => IsSpeaking = false;
            public void Dispose() { }
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiBondPlayMode_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakePlayVoiceProvider();
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [UnityTest]
        public IEnumerator Phase2A_MorningRoutineHudLateNightAsmrAndBondEpisodeUnlock_CaptureAll3Renders1280x720()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Camera mainCam = Camera.main;
            Assert.That(app, Is.Not.Null);
            Assert.That(app.IsInitialized, Is.True);
            Assert.That(app.BondAndRoutineService, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(mainCam, Is.Not.Null);

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string interactiveDir = Path.Combine(repoRoot, "renders", "interactive");
            Directory.CreateDirectory(interactiveDir);

            // Configure Studio Companion Mode at Cozy Study Desk
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            app.CompanionUi.SetWorkspaceMode(DesktopWorkspaceMode.Companion);
            app.StoryController.DismissStory();
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.SetCameraPreset("Front Seated");
            yield return new WaitForSeconds(0.25f);

            // -----------------------------------------------------------------
            // 1. CP-2A Render 1: Morning Routine Active + Bright Posture + Clean Bond HUD Badge
            // -----------------------------------------------------------------
            DateTime morningTime = new DateTime(2026, 12, 22, 8, 30, 0, DateTimeKind.Local);
            app.BondAndRoutineService.SetClockProvider(() => morningTime);
            app.BondAndRoutineService.SetRoutineOverride(CircadianRoutineOverride.Morning);
            app.BondAndRoutineService.GrantTrustXp(15, CompanionMoodKind.Joyful, persistImmediately: true);
            bridge.SetWorkPeriod("Morning", immediate: true);
            bridge.SetActivity("SeatedIdle", syncCamera: false);
            bridge.SetExpression("happy");
            bridge.SetCameraPreset("Front Seated");
            Assert.That(bridge.BeginPropHandOff(InteractivePropKind.TeaCup), Is.True);
            app.CompanionUi.SetCinemaHudPinned(true);
            float teaDeadline = Time.realtimeSinceStartup + 2.0f;
            while (!bridge.IsHoldingInteractiveProp && Time.realtimeSinceStartup < teaDeadline) yield return null;
            yield return new WaitForSeconds(0.25f);

            DesktopUiView view = app.CompanionUi.View;
            Assert.That(view.BondHudView, Is.Not.Null);
            Assert.That(view.BondHudView.Root.activeInHierarchy, Is.True, "Bond HUD badge must be visible in Morning Studio Companion mode.");
            Assert.That(view.BondHudView.SummaryText.text, Does.Contain("Morning"));
            Assert.That(view.BondHudView.SummaryText.text, Does.Contain("Joyful"),
                "Morning tea PropHandOff must keep Miyuki Joyful/Cozy and NEVER misclassify as Shy.");
            Assert.That(view.BondHudView.SummaryText.text, Does.Not.Contain("Shy"));
            Assert.That(bridge.CurrentPostureEnergyMultiplier, Is.InRange(0.75f, 1.15f));

            string morningPath = Path.Combine(interactiveDir, "cp2a_morning_routine_hud.png");
            yield return CaptureCameraWithUiOverlay(mainCam, view.UiOverlayCamera, 1280, 720, morningPath);
            Assert.That(File.Exists(morningPath), Is.True);
            Assert.That(new FileInfo(morningPath).Length, Is.GreaterThan(40000));
            bridge.ReleaseInteractiveProp(immediate: true);

            // -----------------------------------------------------------------
            // 2. CP-2A Render 2: Late-Night Sleepy Routine -> Option 1 Visible-Hands ASMR
            //    (HoloKeyboard hidden, hands on desk pillow, HUD/Bond badge hidden, unobstructed subtitles)
            // -----------------------------------------------------------------
            DateTime lateNightTime = new DateTime(2026, 12, 22, 23, 15, 0, DateTimeKind.Local);
            app.BondAndRoutineService.SetClockProvider(() => lateNightTime);
            app.BondAndRoutineService.SetRoutineOverride(CircadianRoutineOverride.Auto);
            app.BondAndRoutineService.AdvanceDecay(60f);
            Assert.That(app.BondAndRoutineService.CurrentRoutineSlot, Is.EqualTo(CircadianRoutineSlot.LateNightSleepy));
            Assert.That(bridge.CurrentBlinkCadenceMultiplier, Is.GreaterThan(1.30f));

            bridge.SetWorkPeriod("Night", immediate: true);
            app.CompanionUi.SetCinemaHudPinned(false);
            bool triggeredLateNight = app.AutonomyController.TriggerCircadianRoutineActionNow(allowAsmrInvitation: true);
            Assert.That(triggeredLateNight, Is.True);
            app.StoryController.StartEpisode("late_night_asmr_rest");
            yield return new WaitForSeconds(0.55f);
            app.CompanionUi.CompleteStoryTypewriterImmediate();
            yield return new WaitForSeconds(0.20f);

            Assert.That(bridge.IsAsmrHeadRestActive, Is.True, "Late-night transition must enter Option 1 AsmrHeadRest.");
            GameObject holoKb = FindDescendantGo(bridge.BackdropController != null ? bridge.BackdropController.transform : null, "HoloKeyboard");
            Assert.That(holoKb == null || !holoKb.activeInHierarchy, Is.True, "HoloKeyboard MUST stay hidden during Option 1 Visible-Hands ASMR.");
            Assert.That(view.BondHudView.Root.activeInHierarchy, Is.False, "Bond HUD badge MUST hide cleanly during Option 1 ASMR.");
            Assert.That(view.SpeechBubbleRoot == null || !view.SpeechBubbleRoot.activeInHierarchy, Is.True, "Ambient speech bubble must hide cleanly when Story Cinema subtitle bar is active.");
            Assert.That(view.StoryBarRoot.activeInHierarchy, Is.True, "ASMR EN/JP subtitles must remain unobstructed.");

            string lateNightAsmrPath = Path.Combine(interactiveDir, "cp2a_latenight_sleepy_asmr.png");
            yield return CaptureCameraWithUiOverlay(mainCam, view.UiOverlayCamera, 1280, 720, lateNightAsmrPath);
            Assert.That(File.Exists(lateNightAsmrPath), Is.True);
            Assert.That(new FileInfo(lateNightAsmrPath).Length, Is.GreaterThan(40000));

            // -----------------------------------------------------------------
            // 3. CP-2A Render 3: Unlocked Bond Story Episode (Lv.4 Starlit Balcony Confessions)
            //    with crisp story modal/subtitle bar + Bond Lv.4 badge + HeartBow pose
            // -----------------------------------------------------------------
            app.StoryController.DismissStory();
            bridge.SetActivity("SeatedIdle", syncCamera: false);
            bridge.SetWorkPeriod("Evening", immediate: true);
            bridge.SetCameraPreset("Front Seated");
            app.BondAndRoutineService.SetRoutineOverride(CircadianRoutineOverride.EveningChill);
            app.BondAndRoutineService.GrantTrustXp(380, CompanionMoodKind.Joyful, persistImmediately: true);
            Assert.That(app.BondAndRoutineService.CurrentBondLevel, Is.GreaterThanOrEqualTo(4));
            Assert.That(app.BondAndRoutineService.HasUnlockedReward(CircadianRoutineSchedule.RewardBondHeartBowGesture), Is.True);

            CompanionBondStateDto lv4Snap = app.BondAndRoutineService.CurrentStateSnapshot;
            bool startedBondEp = app.StoryController.TryStartEpisodeWithBondCheck(CircadianRoutineSchedule.BondEpisode2Id, lv4Snap);
            Assert.That(startedBondEp, Is.True, "Bond Episode 2 must unlock & start cleanly at Lv.4.");
            yield return new WaitForSeconds(0.55f);
            app.CompanionUi.CompleteStoryTypewriterImmediate();
            yield return new WaitForSeconds(0.20f);

            Assert.That(view.StoryBarRoot.activeInHierarchy, Is.True);
            Assert.That(view.StoryEpisodeTitleText.text, Does.Contain("Starlit Balcony Confessions"));
            Assert.That(view.BondHudView.Root.activeInHierarchy, Is.True, "Bond HUD badge should remain crisp at top-center during non-ASMR Bond Story episode.");
            Assert.That(view.BondHudView.SummaryText.text, Does.Contain("Lv.4"));

            string bondEpPath = Path.Combine(interactiveDir, "cp2a_bond_episode_unlock.png");
            yield return CaptureCameraWithUiOverlay(mainCam, view.UiOverlayCamera, 1280, 720, bondEpPath);
            Assert.That(File.Exists(bondEpPath), Is.True);
            Assert.That(new FileInfo(bondEpPath).Length, Is.GreaterThan(40000));

            app.StoryController.DismissStory();
        }

        private static GameObject FindDescendantGo(Transform root, string targetName)
        {
            if (root == null) return null;
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && string.Equals(all[i].name, targetName, StringComparison.OrdinalIgnoreCase))
                {
                    return all[i].gameObject;
                }
            }
            return null;
        }

        private static IEnumerator CaptureCameraWithUiOverlay(Camera cam, Camera uiCam, int width, int height, string outPath)
        {
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            rt.Create();
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            UniversalAdditionalCameraData baseData = cam.GetUniversalAdditionalCameraData();

            if (uiCam == null || !uiCam.isActiveAndEnabled)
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
                    Color outLin = new Color(
                        uLin.r + sLin.r * (1f - uA),
                        uLin.g + sLin.g * (1f - uA),
                        uLin.b + sLin.b * (1f - uA),
                        1f);
                    sPx[i] = outLin.gamma;
                }
                texScene.SetPixels(sPx);
                texScene.Apply(false, false);

                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(texScene));
                UnityEngine.Object.Destroy(texUi);
                UnityEngine.Object.Destroy(texScene);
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
            yield return null;
        }
    }
}
