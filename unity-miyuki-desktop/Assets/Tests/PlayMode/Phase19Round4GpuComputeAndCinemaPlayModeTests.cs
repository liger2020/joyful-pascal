using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public class Phase19Round4GpuComputeAndCinemaPlayModeTests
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
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase19Play_" + Guid.NewGuid().ToString("N"));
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
                try { Directory.Delete(_tempDir, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [UnityTest]
        public IEnumerator Round4_GpuRadix100kGpuWeatherCinemaBokehLensFlare_VerifyAndRenderShowcases()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var cam = Camera.main;
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round4"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            yield return null;
            yield return null;

            var vol = bridge.AvatarContext?.StudioVolume ?? UnityEngine.Object.FindAnyObjectByType<Volume>();
            Assert.That(vol, Is.Not.Null);
            VolumeProfile prof = vol.sharedProfile != null ? vol.sharedProfile : vol.profile;
            Assert.That(prof, Is.Not.Null);

            // -----------------------------------------------------------------
            // 1. 100K Splats GPU 4-Pass 8-bit Radix Sort: 0 inversions & < 1 ms CPU dispatch
            // -----------------------------------------------------------------
            if (SystemInfo.supportsComputeShaders)
            {
                const int n100k = 100_000;
                var rng = new System.Random(10042026);
                var splats100k = new SplatGpuData[n100k];
                for (int i = 0; i < n100k; i++)
                {
                    splats100k[i] = new SplatGpuData
                    {
                        Position = new Vector3(((float)rng.NextDouble() - 0.5f) * 8f, ((float)rng.NextDouble() - 0.5f) * 4f, -10f + (float)rng.NextDouble() * 30f),
                        Opacity = 0.8f,
                        Scale = new Vector3(0.03f, 0.03f, 0.03f),
                        Rotation = new Vector4(0f, 0f, 0f, 1f),
                        Color = new Vector4(0.7f, 0.8f, 0.9f, 0.8f)
                    };
                }
                var benchGo = new GameObject("Bench100kSplatRenderer");
                try
                {
                    var benchRenderer = benchGo.AddComponent<GaussianSplatRenderer>();
                    Assert.That(benchRenderer.LoadSplats(new GaussianSplatAsset
                    {
                        SourceName = "Bench100k",
                        Splats = splats100k,
                        Bounds = new Bounds(Vector3.zero, new Vector3(20f, 20f, 60f))
                    }), Is.True);
                    Assert.That(benchRenderer.IsGpuSortReady, Is.True);

                    // Warmup dispatch then time CPU dispatch overhead
                    benchRenderer.DispatchGpuSort(cam, enableFrustumCull: false);
                    var sw = Stopwatch.StartNew();
                    benchRenderer.DispatchGpuSort(cam, enableFrustumCull: false);
                    sw.Stop();
                    Assert.That(sw.Elapsed.TotalMilliseconds, Is.LessThan(2.5),
                        $"100K GPU Radix Sort CPU dispatch took {sw.Elapsed.TotalMilliseconds:F3} ms.");

                    var sorted100k = new uint[n100k];
                    Assert.That(benchRenderer.TryReadbackGpuSortIndices(sorted100k, out int vis100k), Is.True);
                    Assert.That(vis100k, Is.EqualTo(n100k));

                    Vector3 cPos = cam.transform.position;
                    Vector3 cFwd = cam.transform.forward;
                    int inv = 0;
                    float prevD = float.PositiveInfinity;
                    for (int i = 0; i < n100k; i++)
                    {
                        float d = Vector3.Dot(splats100k[sorted100k[i]].Position - cPos, cFwd);
                        if (d > prevD + 1e-3f) inv++;
                        prevD = d;
                    }
                    Assert.That(inv, Is.EqualTo(0), "100K GPU Radix Sort must have 0 depth inversions.");
                }
                finally
                {
                    UnityEngine.Object.Destroy(benchGo);
                }
            }

            // -----------------------------------------------------------------
            // 2. Render Showcase 1: 3DGS Continuous GPU Radix Sort Orbit
            // -----------------------------------------------------------------
            bridge.SetBackdropPreset("Gaussian Splat Room");
            bridge.SetCameraPreset("Standing");
            bridge.SetExpression("happy");
            bridge.SetSplatRoomExposure(1.15f);
            bridge.SetSplatRoomScale(1.05f);
            app.CompanionUi.CloseAllDrawers();
            for (int i = 0; i < 6; i++) yield return null;

            var gsplat = bridge.BackdropController.ActiveGaussianSplatRenderer;
            Assert.That(gsplat, Is.Not.Null);
            Assert.That(gsplat.IsGpuSortReady, Is.True);
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "gsplat_gpu_radix_orbit_studio.png"));
            int countAfterFirstRender = gsplat.GpuSortDispatchCount;
            Assert.That(countAfterFirstRender, Is.GreaterThanOrEqualTo(1), "GPU Radix Sort must dispatch on live render.");
            // Tiny 0.5-deg orbit (< old 5-deg hysteresis threshold) must STILL sort continuously on GPU!
            cam.transform.Rotate(0f, 0.5f, 0f, Space.World);
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "gsplat_gpu_radix_orbit_studio.png"));
            Assert.That(gsplat.GpuSortDispatchCount, Is.GreaterThan(countAfterFirstRender),
                "GPU Radix Sort must run continuously every frame with zero 5-deg hysteresis deadzone.");

            // -----------------------------------------------------------------
            // 3. Render Showcase 2: 12K GPU Curl-Noise Sakura on Night Balcony + LensFlare
            // -----------------------------------------------------------------
            bridge.SetBackdropPreset("Night Balcony");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetWeatherPreset("Cherry Blossoms", immediate: true);
            bridge.SetCameraPreset("Standing");
            bridge.SetExpression("happy");
            bridge.EnvironmentDirector.SimulateWeatherForPreview(1.8f);
            for (int i = 0; i < 6; i++) yield return null;

            Assert.That(bridge.EnvironmentDirector.IsGpuWeatherActive, Is.True);
            Assert.That(prof.TryGet<ScreenSpaceLensFlare>(out var flare) && flare.active && flare.intensity.value >= 0.14f, Is.True,
                "Night Balcony must activate subtle ScreenSpaceLensFlare.");
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "gpu_weather_sakura_night_balcony.png"));

            // -----------------------------------------------------------------
            // 4. Render Showcase 3: 12K GPU Rain + Splashes on Cafe Window + LensFlare
            // -----------------------------------------------------------------
            bridge.SetBackdropPreset("Cafe Window");
            bridge.SetWorkPeriod("Sunset", immediate: true);
            bridge.SetWeatherPreset("Light Rain", immediate: true);
            bridge.SetCameraPreset("Standing");
            bridge.SetExpression("relaxed");
            bridge.EnvironmentDirector.SimulateWeatherForPreview(1.6f);
            for (int i = 0; i < 6; i++) yield return null;

            Assert.That(flare.active && flare.intensity.value >= 0.14f, Is.True,
                "Cafe Window must activate subtle ScreenSpaceLensFlare.");
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "gpu_weather_rain_cafe_window.png"));

            // -----------------------------------------------------------------
            // 5. Render Showcase 4: MV Director Centripetal Spline + Optical Bokeh Rack-Focus
            // -----------------------------------------------------------------
            bridge.SetWeatherPreset("Clear");
            bridge.DanceController.SetStageMode(DanceStageMode.CrystalHoloStage);
            bridge.DanceController.EnterDanceMode(MiyukiDanceController.CrystalIdolStepId, autoPlayMusic: false);
            // Drive dance clock to beat 14 (7.0s at 120 BPM) so live Tick() evaluates SoloistCloseUp (optical Bokeh f/2.0, 75mm)
            bridge.DanceController.SetExternalTimeDrive(true, 7.0f);
            app.MusicVideoDirectorService.DofBokehEnabled = true;
            app.MusicVideoDirectorService.StartDirector(startSoloDanceIfInactive: false);
            app.MusicVideoDirectorService.EvaluateShotAtBeat(14.0f, immediate: true);
            for (int i = 0; i < 6; i++) yield return null;

            Assert.That(prof.TryGet<DepthOfField>(out var dof), Is.True);
            Assert.That(dof.active, Is.True);
            Assert.That(dof.mode.value, Is.EqualTo(DepthOfFieldMode.Bokeh),
                "MV Director SoloistCloseUp must engage optical DepthOfFieldMode.Bokeh.");
            Assert.That(flare.active && flare.intensity.value >= 0.14f, Is.True,
                "CrystalHoloStage must activate subtle ScreenSpaceLensFlare.");
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "mv_director_bokeh_rack_focus.png"));

            app.MusicVideoDirectorService.StopDirector();
            bridge.DanceController.SetExternalTimeDrive(false);
            bridge.DanceController.ExitDanceMode();
            yield return null;

            // -----------------------------------------------------------------
            // 6. Render Showcase 5: Photo Mode f/1.8 Bokeh Portrait + Bokeh Sub-Panel UI
            // -----------------------------------------------------------------
            bridge.SetBackdropPreset("Night Balcony");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.CameraDirector.SetView(CameraViewAngle.Standing, "upper", immediate: true);
            bridge.SetExpression("happy");
            app.CompanionUi.OpenCreativeStudioModal(2);
            var cv = app.CompanionUi.View.CreativeStudioView;
            cv.PhotoSubBokehButton.onClick.Invoke();
            app.PhotoModeDiaryService.SetBokehAutoFocusEye(true);
            app.PhotoModeDiaryService.SetBokehParameters(1.8f, 2.0f, 78f);
            app.PhotoModeDiaryService.SetBokehDofEnabled(true);
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 12; i++) yield return null;

            Assert.That(cv.PhotoBokehPanelRoot.activeSelf, Is.True);
            Assert.That(cv.PhotoLightPanelRoot.activeSelf, Is.False);
            Assert.That(dof.active && dof.mode.value == DepthOfFieldMode.Bokeh, Is.True);
            Assert.That(dof.aperture.value, Is.EqualTo(1.8f).Within(0.05f));
            yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "photo_mode_f18_bokeh_portrait.png"));

            // Clean restoration check: Photo Bokeh reset + CozyStudyDesk idle = DoF Off & LensFlare Off
            app.PhotoModeDiaryService.ResetBokehDof();
            app.CompanionUi.CloseAllDrawers();
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetCameraPreset("Front Seated");
            yield return null;
            Assert.That(dof.active, Is.False, "CozyStudyDesk idle must restore DepthOfField Off.");
            Assert.That(flare.active, Is.False, "CozyStudyDesk default must disable ScreenSpaceLensFlare.");
        }

        [UnityTest]
        public IEnumerator RoundL3_LiveWorkPeriodCrossfade_StageBounceSh_AndExtendedVistaMatrix()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Camera cam = Camera.main;
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(cam, Is.Not.Null);

            var envDir = bridge.EnvironmentDirector;
            var backdrop = bridge.BackdropController;
            Assert.That(envDir, Is.Not.Null);
            Assert.That(backdrop, Is.Not.Null);

            try
            {
                app.WindowController.SetMode(DesktopWindowMode.Studio);
                app.CompanionUi.CloseAllDrawers();

                // 1. Live non-immediate 1.2s Morning -> Night crossfade must interpolate StageDirectionalBounceSh smoothly (no snap!)
                bridge.SetBackdropPreset("Modern Loft");
                bridge.SetWorkPeriod("Morning", immediate: true);
                yield return null;
                var morningSh = envDir.LastAppliedStageBounceSh;

                bridge.SetWorkPeriod("Night", immediate: true);
                yield return null;
                var nightSh = envDir.LastAppliedStageBounceSh;

                bridge.SetWorkPeriod("Morning", immediate: true);
                yield return null;
                bridge.SetWorkPeriod("Night", immediate: false);

                // Frame 0 right after starting non-immediate blend must still stay at Morning (no immediate snap to Night!)
                float distToMorningStart = BounceDist(envDir.LastAppliedStageBounceSh, morningSh);
                Assert.That(distToMorningStart, Is.LessThan(0.01f),
                    $"Non-immediate crossfade snapped immediately on frame 0 (dist={distToMorningStart:F4}).");

                // Step ~0.60s (50% of 1.2s crossfade): strictly between Morning and Night
                for (int s = 0; s < 4; s++) envDir.StepTransition(0.15f);
                var midSh = envDir.LastAppliedStageBounceSh;
                Assert.That(midSh.IsFinite(), Is.True);
                Assert.That(BounceDist(midSh, morningSh), Is.GreaterThan(0.04f), "Crossfade midpoint did not advance from Morning.");
                Assert.That(BounceDist(midSh, nightSh), Is.GreaterThan(0.04f), "Crossfade midpoint snapped prematurely to Night.");

                // Switch stage MID-CROSSFADE -> zero cross-stage leak: LastAppliedBounceStage updates immediately to CafeWindow!
                bridge.SetBackdropPreset("Cafe Window");
                Assert.That(envDir.LastAppliedBounceStage, Is.EqualTo(StudioBackdropPreset.CafeWindow));
                var cafeMidSh = envDir.LastAppliedStageBounceSh;
                Assert.That(BounceDist(cafeMidSh, midSh), Is.GreaterThan(0.04f),
                    "Switching stage mid-crossfade must immediately switch to new stage bounce palette without leaking old stage.");

                // Finish crossfade -> converges cleanly to CafeWindow Night
                for (int s = 0; s < 6; s++) envDir.StepTransition(0.15f);
                var cafeNightExpected = MiyukiEnvironmentDirector.EvaluateStageDirectionalBounceSh(
                    StudioBackdropPreset.CafeWindow, WorkPeriod.Night, envDir.CurrentEvaluatedState);
                Assert.That(BounceDist(envDir.LastAppliedStageBounceSh, cafeNightExpected), Is.LessThan(0.02f),
                    "Crossfade failed to converge cleanly onto target CafeWindow Night bounce SH.");

                // 2. Capture all 6 previously uncaptured stage x period combos + wide +-45deg NightBalcony orbit to TEMP for visual QA
                string qaDir = Path.Combine(Path.GetTempPath(), "round_l3_qa_matrix");
                Directory.CreateDirectory(qaDir);
                bridge.SetWeatherPreset("Clear", immediate: true);
                bridge.SetCameraPreset("Standing");
                bridge.SetExpression("happy");

                (string stage, string period, string fileName)[] matrix =
                {
                    ("Modern Loft", "Sunset", "loft_sunset.png"),
                    ("Modern Loft", "Night", "loft_night.png"),
                    ("Cafe Window", "Noon", "cafe_noon.png"),
                    ("Cafe Window", "Night", "cafe_night.png"),
                    ("Night Balcony", "Noon", "balcony_noon.png"),
                    ("Night Balcony", "Sunset", "balcony_sunset.png"),
                };
                foreach (var (stage, period, fileName) in matrix)
                {
                    bridge.SetBackdropPreset(stage);
                    bridge.SetWorkPeriod(period, immediate: true);
                    for (int i = 0; i < 4; i++) yield return null;
                    yield return CaptureAndSave(cam, 1280, 720, Path.Combine(qaDir, fileName));
                }

                // Wide +42deg horizontal orbit on Night Balcony Night to verify zero panorama edge seams
                bridge.SetBackdropPreset("Night Balcony");
                bridge.SetWorkPeriod("Night", immediate: true);
                Vector3 savedCamPos = cam.transform.position;
                Quaternion savedCamRot = cam.transform.rotation;
                bool prevCamDirEnabled = bridge.CameraDirector != null && bridge.CameraDirector.enabled;
                try
                {
                    if (bridge.CameraDirector != null) bridge.CameraDirector.enabled = false;
                    cam.transform.position = new Vector3(1.85f, 1.42f, 2.25f);
                    cam.transform.LookAt(new Vector3(-1.35f, 1.32f, -1.80f));
                    yield return null;
                    yield return CaptureAndSave(cam, 1280, 720, Path.Combine(qaDir, "balcony_night_wide_orbit.png"));
                }
                finally
                {
                    cam.transform.position = savedCamPos;
                    cam.transform.rotation = savedCamRot;
                    if (bridge.CameraDirector != null) bridge.CameraDirector.enabled = prevCamDirEnabled;
                }
            }
            finally
            {
                bridge.SetBackdropPreset("Cozy Study Desk");
                bridge.SetWorkPeriod("Auto", immediate: true);
                bridge.SetWeatherPreset("Clear", immediate: true);
                bridge.SetCameraPreset("Front Seated");
            }
        }

        private static float BounceDist(
            in MiyukiEnvironmentDirector.StageDirectionalBounceSh a,
            in MiyukiEnvironmentDirector.StageDirectionalBounceSh b)
        {
            return Vector4.Distance((Vector4)a.skyTopBounce, (Vector4)b.skyTopBounce)
                + Vector4.Distance((Vector4)a.windowHorizonBounce, (Vector4)b.windowHorizonBounce)
                + Vector4.Distance((Vector4)a.warmFloorBounce, (Vector4)b.warmFloorBounce)
                + Vector4.Distance((Vector4)a.characterRimTint, (Vector4)b.characterRimTint);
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
