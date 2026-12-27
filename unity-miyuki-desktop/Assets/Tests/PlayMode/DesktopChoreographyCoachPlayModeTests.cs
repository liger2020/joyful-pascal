using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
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
    /// <summary>
    /// GPU PlayMode verification for Round 2 (#18 / C7 — Live Webcam Choreography Coach &amp; Rhythm Showdown):
    /// Verifies Creative Studio Tab 1 Showdown Coach panel, floating Showdown HUD, live pose scoring against
    /// Miyuki's active reference dance routine, combo sparkle VFX burst + idol wink feedback, personal best
    /// persistence, and captures 1280x720 PNG renders under renders/round_c7/.
    /// </summary>
    public sealed class DesktopChoreographyCoachPlayModeTests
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
            public MonitorWorkArea GetCurrentMonitorWorkArea() => GetPrimaryWorkArea();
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
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiC7Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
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
            DesktopCompanionApp.AutoInitializeOnAwake = true;
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); } catch (IOException) { }
            }
        }

        [UnityTest]
        public IEnumerator C7_ChoreographyCoachShowdown_ScoresReferencePoseAndCapturesRenders()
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
            Assert.That(app.ChoreographyCoachService, Is.Not.Null);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            for (int i = 0; i < 6; i++) yield return null;

            // Open Creative Studio -> Tab 1 -> Showdown Coach mode via the Dance Bar / Context delegate
            CreativeStudioModalView cv = app.CompanionUi.View?.CreativeStudioView;
            Assert.That(cv, Is.Not.Null);
            Assert.That(cv.CoachView, Is.Not.Null);

            cv.PillButton.onClick.Invoke();
            cv.TabWebcamButton.onClick.Invoke();
            cv.CoachView.ModeShowdownCoachButton.onClick.Invoke();
            for (int i = 0; i < 4; i++) yield return null;
            Assert.That(cv.CoachView.ShowdownCoachSubBodyRoot.activeSelf, Is.True);

            // Start Showdown Coach without spawning a real USB camera (deterministic PlayMode GPU verification)
            Assert.That(app.ChoreographyCoachService.StartShowdown(
                MiyukiDanceController.CrystalIdolStepId,
                durationSeconds: 60f,
                startWebcamIfIdle: false), Is.True);
            app.ChoreographyCoachService.SetLatencyOffsetMs(-25);
            for (int i = 0; i < 6; i++) yield return null;

            Assert.That(app.Context.Bridge.DanceController.IsDanceActive, Is.True);

            // Sample live reference upper-body rotations straight from Miyuki's dancing rig
            var refPose = new Dictionary<HumanBodyBones, Quaternion>(12);
            Assert.That(app.Context.Bridge.DanceController.TryCopyReferenceNormalizedRotations(refPose), Is.True);
            Assert.That(refPose.Count, Is.GreaterThanOrEqualTo(7));

            // Score 10 consecutive Perfect beats to hit Combo Tier 2 (idol wink + stage sparkle VFX burst)
            for (int beat = 1; beat <= 10; beat++)
            {
                ChoreographyCoachBeatResult br = app.ChoreographyCoachService.EvaluateBeatPose(beat, beat, refPose, refPose);
                Assert.That(br.PoseScore.Judgment, Is.EqualTo(ChoreographyCoachJudgment.Perfect));
                Assert.That(br.CurrentCombo, Is.EqualTo(beat));
            }
            for (int i = 0; i < 4; i++) yield return null;

            Assert.That(cv.CoachView.ShowdownHudRoot.activeSelf, Is.True);
            RectTransform hudRt = cv.CoachView.ShowdownHudRoot.GetComponent<RectTransform>();
            Assert.That(hudRt, Is.Not.Null);
            Assert.That(hudRt.anchoredPosition.y, Is.LessThanOrEqualTo(-156f),
                "ChoreographyShowdownHud must sit cleanly below top-left Pomodoro + quick pills.");
            Assert.That(hudRt.anchoredPosition.x + hudRt.sizeDelta.x, Is.LessThanOrEqualTo(380f),
                "ChoreographyShowdownHud must stay in the left margin so Miyuki's face and top-center badges stay 100% unobstructed.");
            Assert.That(cv.CoachView.ShowdownHudJudgmentText.text, Does.Contain("PERFECT"));
            Assert.That(cv.CoachView.ShowdownHudJudgmentText.text, Does.Contain("x10"));
            Assert.That(app.Context.Bridge.RhythmCheerController.HasActiveFeedback, Is.True);

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string renderDir = Path.Combine(repoRoot, "renders", "round_c7");
            Directory.CreateDirectory(renderDir);

            // Capture 1: Showdown Coach panel + floating HUD active in Studio
            yield return CaptureCameraPng(
                app.Context.Bridge.MainCamera,
                app.CompanionUi.View.UiOverlayCamera,
                Path.Combine(renderDir, "coach_c7_showdown_hud_studio.png"),
                1280,
                720);

            // Close modal so full Crystal Holo Stage + Miyuki combo sparkle burst + floating Showdown HUD is showcase-clear
            cv.CloseButton.onClick.Invoke();
            app.Context.Bridge.DanceController.SetStageMode(DanceStageMode.CrystalHoloStage);
            app.ChoreographyCoachService.EvaluateBeatPose(20, 20f, refPose, refPose);
            for (int i = 0; i < 4; i++) yield return null;

            yield return CaptureCameraPng(
                app.Context.Bridge.MainCamera,
                app.CompanionUi.View.UiOverlayCamera,
                Path.Combine(renderDir, "coach_c7_combo_sparkle_studio.png"),
                1280,
                720);

            // Stop Showdown and verify encrypted personal best persisted & HUD dismissed
            ChoreographyCoachSessionSummary summary = app.ChoreographyCoachService.StopShowdown(emitSummary: true);
            for (int i = 0; i < 3; i++) yield return null;
            Assert.That(summary.TotalScore, Is.GreaterThan(1000));
            Assert.That(summary.IsNewPersonalBest, Is.True);
            Assert.That(cv.CoachView.ShowdownHudRoot.activeSelf, Is.False);
            Assert.That(app.Storage.LoadChoreographyCoachState().records.Count, Is.EqualTo(1));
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

            UniversalAdditionalCameraData uiData = uiCam != null ? uiCam.GetUniversalAdditionalCameraData() : null;
            var uiRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            uiRt.Create();

            bool wasStacked = baseData != null && baseData.cameraStack != null && uiCam != null && baseData.cameraStack.Contains(uiCam);
            RenderTexture prevUiTarget = uiCam != null ? uiCam.targetTexture : null;
            CameraClearFlags prevUiClear = uiCam != null ? uiCam.clearFlags : CameraClearFlags.Depth;
            Color prevUiBg = uiCam != null ? uiCam.backgroundColor : Color.clear;
            float prevUiFov = uiCam != null ? uiCam.fieldOfView : cam.fieldOfView;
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

                if (uiCam != null && uiCam.enabled)
                {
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
                    UnityEngine.Object.Destroy(texUi);
                }

                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(texScene));
                UnityEngine.Object.Destroy(texScene);
                Assert.That(File.Exists(outPath), Is.True, $"Missing capture at {outPath}");
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                if (uiCam != null)
                {
                    uiCam.targetTexture = prevUiTarget;
                    uiCam.clearFlags = prevUiClear;
                    uiCam.backgroundColor = prevUiBg;
                    uiCam.fieldOfView = prevUiFov;
                }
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
                rt.Release();
                uiRt.Release();
                UnityEngine.Object.Destroy(rt);
                UnityEngine.Object.Destroy(uiRt);
            }
        }
    }
}
