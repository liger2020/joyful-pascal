using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    /// <summary>
    /// GPU PlayMode verification for Round 1 (#37 / F8 — Miyuki Longevity Engine):
    /// Verifies Settings AI Longevity UI card, Eco dynamic render scale, Zero-VRAM Cold Hibernation,
    /// deterministic wake &amp; URP renderScale restoration, and captures 1280x720 renders under renders/round_f8/.
    /// </summary>
    public sealed class DesktopLongevityPlayModeTests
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
        private float _urpScaleBefore;
        private bool _hasUrpAsset;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiF8Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                _urpScaleBefore = urp.renderScale;
                _hasUrpAsset = true;
            }

            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp app = UnityEngine.Object.FindFirstObjectByType<DesktopCompanionApp>();
            app?.ShutdownApp();

            if (_hasUrpAsset && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.renderScale = _urpScaleBefore;
            }
            OnDemandRendering.renderFrameInterval = 1;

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
        public IEnumerator F8_LongevityEngine_EcoScalingColdHibernateAndRestore_RendersCleanly()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            while (!loadOp.isDone) yield return null;

            DesktopCompanionApp app = null;
            for (int i = 0; i < 60 && app == null; i++)
            {
                app = UnityEngine.Object.FindFirstObjectByType<DesktopCompanionApp>();
                yield return null;
            }
            Assert.That(app, Is.Not.Null);
            Assert.That(app.IsInitialized, Is.True);
            Assert.That(app.Modules.Count, Is.EqualTo(15));
            Assert.That(app.LongevityService, Is.Not.Null);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            for (int i = 0; i < 6; i++) yield return null;

            app.CompanionUi.OpenSettingsDrawer(tabIndex: 1);
            U14InfraUiView u14 = app.CompanionUi.View?.U14InfraView;
            Assert.That(u14, Is.Not.Null);
            Assert.That(u14.LongevityCardRoot, Is.Not.Null);

            // Enable F8 Longevity Engine, pick EcoBattery + Q4_0 KV quant
            u14.LongevityEnabledToggle.isOn = true;
            u14.LongevityTierButtons[LongevityPowerTier.EcoBattery].onClick.Invoke();
            u14.LongevityKvButtons[KvCacheQuantMode.Q4_0].onClick.Invoke();
            for (int i = 0; i < 4; i++) yield return null;

            LongevityStatusSnapshot ecoSnap = app.LongevityService.GetSnapshot();
            Assert.That(ecoSnap.LongevityModeEnabled, Is.True);
            Assert.That(ecoSnap.ActiveTier, Is.EqualTo(LongevityPowerTier.EcoBattery));
            Assert.That(ecoSnap.EffectiveRenderScale, Is.EqualTo(0.85f).Within(0.001f));
            Assert.That(u14.LongevityStatusText.text, Does.Contain("EcoBattery"));

            // Scroll Settings AI tab slightly so the F8 Longevity card is squarely in view
            UnityEngine.UI.ScrollRect settingsScroll = app.CompanionUi.View.SettingsDrawerRoot?.GetComponentInChildren<UnityEngine.UI.ScrollRect>(true);
            if (settingsScroll != null)
            {
                Canvas.ForceUpdateCanvases();
                settingsScroll.verticalNormalizedPosition = 0.72f;
                yield return null;
            }

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string renderDir = Path.Combine(repoRoot, "renders", "round_f8");
            Directory.CreateDirectory(renderDir);

            yield return CaptureCameraPng(
                app.Context.Bridge.MainCamera,
                app.CompanionUi.View.UiOverlayCamera,
                Path.Combine(renderDir, "longevity_f8_settings_hud_studio.png"),
                1280,
                720);

            // Trigger manual Zero-VRAM Cold Hibernation and verify runtime state + UI button flip
            Task<bool> hibTask = app.LongevityService.EnterColdHibernationAsync(ColdHibernationReason.Manual);
            while (!hibTask.IsCompleted) yield return null;
            Assert.That(hibTask.Result, Is.True);
            yield return null;
            // Tick once while hibernated (note renderFrameInterval = 10 -> restore to 1 temporarily for crisp capture)
            Assert.That(app.LongevityService.IsColdHibernated, Is.True);
            Assert.That(OnDemandRendering.renderFrameInterval, Is.EqualTo(10));
            Assert.That(u14.LongevityHibernateLabel.text, Is.EqualTo("Wake Now"));
            Assert.That(u14.LongevityStatusText.text, Does.Contain("COLD HIBERNATED"));

            OnDemandRendering.renderFrameInterval = 1;
            yield return CaptureCameraPng(
                app.Context.Bridge.MainCamera,
                app.CompanionUi.View.UiOverlayCamera,
                Path.Combine(renderDir, "longevity_f8_eco_renderscale_studio.png"),
                1280,
                720);

            // Wake and verify clean restoration
            u14.LongevityHibernateButton.onClick.Invoke();
            for (int i = 0; i < 4; i++) yield return null;
            Assert.That(app.LongevityService.IsColdHibernated, Is.False);
            Assert.That(OnDemandRendering.renderFrameInterval, Is.EqualTo(1));
            Assert.That(u14.LongevityHibernateLabel.text, Is.EqualTo("Hibernate"));

            // Shutdown must restore original URP renderScale cleanly
            app.ShutdownApp();
            if (_hasUrpAsset && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urpAfter)
            {
                Assert.That(urpAfter.renderScale, Is.EqualTo(_urpScaleBefore).Within(0.001f));
            }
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
