using System;
using System.Collections;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Desktop;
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
    [TestFixture]
    public sealed class DesktopC14MoodWeatherPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiC14Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiSh3ProbeGridController.ClearGlobalUniforms();
            MiyukiLumenMirrorRenderFeature.DisableRuntime();
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [UnityTest]
        public IEnumerator C14_MoodWeatherEngine_IndigoRain_GoldenSakura_StageLockAndAsmrClamp_VerifyAndCaptureRenders()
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
            Assert.That(app.MoodWeatherService, Is.Not.Null);
            Assert.That(app.MoodWeatherService.AutoEnabled, Is.False, "C14 Auto Mood Weather must default to opt-in OFF.");

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_c14"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetAvatarRenderStyle("AnimeToon");
            bridge.SetCameraPreset("upper");
            bridge.SetExpression("relaxed");

            // Record baseline user manual rain slider (0.0) to verify non-destructive soundscape overlay
            float baseManualRain = app.SoundscapeMixer.GetAmbientLayerVolume(AmbientLayerKind.Rain);

            // 1. IndigoRainFocus (Night Cozy Study Desk + damped rain VFX + clamped cool SH3 tint + non-destructive rain audio)
            bridge.SetWorkPeriod("Night", immediate: true);
            app.MoodWeatherService.SetIntensityScale(0.90f, persist: false);
            app.MoodWeatherService.PreviewManualPreset(MoodAtmospherePreset.IndigoRainFocus, lockStage: true, persist: false);
            bridge.EnvironmentDirector.SimulateWeatherForPreview(1.6f);
            bridge.Sh3ProbeGridController?.StepProbeGrid(forceFullBurst: true);
            for (int i = 0; i < 24; i++) app.SoundscapeMixer.Tick(0.25f);
            for (int i = 0; i < 4; i++) yield return null;

            Assert.That(bridge.EnvironmentDirector.CurrentWeatherPreset, Is.EqualTo(WeatherPreset.LightRain));
            Assert.That(bridge.EnvironmentDirector.IsMoodAtmosphereActive, Is.True);
            Assert.That(app.SoundscapeMixer.GetAmbientLayerVolume(AmbientLayerKind.Rain), Is.EqualTo(baseManualRain).Within(1e-4f));
            Assert.That(app.SoundscapeMixer.GetEffectiveAmbientLayerVolume(AmbientLayerKind.Rain), Is.GreaterThan(baseManualRain + 0.20f));
            if (bridge.Sh3ProbeGridController != null)
            {
                Color ct = bridge.Sh3ProbeGridController.ClampedExternalTint;
                Assert.That(ct.r, Is.InRange(0.82f, 1.18f));
                Assert.That(ct.g, Is.InRange(0.82f, 1.18f));
                Assert.That(ct.b, Is.InRange(0.82f, 1.18f));
            }
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "c14_indigo_rain_focus_studio.png"));

            // 2. GoldenSakuraFinish (Sunset Cozy Study Desk + sakura petals + warm SH3 tint + chimes overlay)
            bridge.SetWorkPeriod("Sunset", immediate: true);
            bridge.SetExpression("happy");
            app.MoodWeatherService.PreviewManualPreset(MoodAtmospherePreset.GoldenSakuraFinish, lockStage: true, persist: false);
            bridge.EnvironmentDirector.SimulateWeatherForPreview(1.8f);
            bridge.Sh3ProbeGridController?.StepProbeGrid(forceFullBurst: true);
            for (int i = 0; i < 24; i++) app.SoundscapeMixer.Tick(0.25f);
            for (int i = 0; i < 4; i++) yield return null;

            Assert.That(bridge.EnvironmentDirector.CurrentWeatherPreset, Is.EqualTo(WeatherPreset.CherryBlossoms));
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "c14_golden_sakura_finish_studio.png"));

            // 3. Open Environment & Soundscape modal so C14 Mood Weather card & Stage Lock badge are visually verified
            app.CompanionUi.OpenEnvironmentModal();
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 4; i++) yield return null;
            MoodWeatherUiView mwView = app.CompanionUi.View?.VisualLabView?.MoodWeatherView;
            Assert.That(mwView?.CardRoot, Is.Not.Null);
            Assert.That(mwView.LockStageLabel.text, Does.Contain("LOCKED"));
            Assert.That(mwView.AtmosphereButtons.ContainsKey("IndigoRainFocus"), Is.True);
            Assert.That(mwView.AtmosphereButtons.ContainsKey("GoldenSakuraFinish"), Is.True);
            mwView.AtmosphereButtons["IndigoRainFocus"].onClick.Invoke();
            Assert.That(app.MoodWeatherService.ActivePreset, Is.EqualTo(MoodAtmospherePreset.IndigoRainFocus));
            mwView.AtmosphereButtons["GoldenSakuraFinish"].onClick.Invoke();
            Assert.That(app.MoodWeatherService.ActivePreset, Is.EqualTo(MoodAtmospherePreset.GoldenSakuraFinish));
            for (int i = 0; i < 2; i++) yield return null;
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "c14_stage_lock_modal_studio.png"));

            // 4. Option 1 Visible-Hands ASMR sanctuary guard suppresses rain/storm cleanly
            app.CompanionUi.CloseAllDrawers();
            bridge.SetActivity("DeskHeadRestAsmr", syncCamera: false);
            app.MoodWeatherService.SetManualStageLock(false, persist: false);
            app.MoodWeatherService.SetAutoEnabled(true, persist: false);
            app.MoodWeatherService.Tick(1.5f);
            Assert.That(app.MoodWeatherService.ActiveSpec.Weather, Is.EqualTo(WeatherPreset.Clear));
            Assert.That(app.MoodWeatherService.ActiveSpec.RainAudioOffset, Is.EqualTo(0f).Within(1e-5f));

            // Clean restore to manual off
            app.MoodWeatherService.SetAutoEnabled(false, persist: false);
            for (int i = 0; i < 24; i++) app.SoundscapeMixer.Tick(0.25f);
            Assert.That(app.SoundscapeMixer.GetEffectiveAmbientLayerVolume(AmbientLayerKind.Rain), Is.EqualTo(baseManualRain).Within(1e-4f));
        }

        private static IEnumerator CaptureAndSaveWithUi(Camera cam, int width, int height, string outPath)
        {
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            var uiRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            rt.Create();
            uiRt.Create();

            Camera uiCam = null;
            var baseData = cam.GetUniversalAdditionalCameraData();
            if (baseData != null && baseData.cameraStack != null)
            {
                for (int i = 0; i < baseData.cameraStack.Count; i++)
                {
                    if (baseData.cameraStack[i] != null && baseData.cameraStack[i].name == "MiyukiUiOverlayCamera")
                    {
                        uiCam = baseData.cameraStack[i];
                        break;
                    }
                }
            }

            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                if (uiCam != null && baseData != null) baseData.cameraStack.Remove(uiCam);
                cam.targetTexture = rt;
                if (MiyukiLumenMirrorRenderFeature.RuntimeSsgiEnabled)
                {
                    cam.Render();
                }
                cam.Render();
                RenderTexture.active = rt;
                var texScene = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                texScene.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texScene.Apply(false, false);

                if (uiCam != null)
                {
                    var uiData = uiCam.GetUniversalAdditionalCameraData();
                    RenderTexture prevUiTarget = uiCam.targetTexture;
                    CameraClearFlags prevUiClear = uiCam.clearFlags;
                    Color prevUiBg = uiCam.backgroundColor;
                    float prevUiFov = uiCam.fieldOfView;
                    CameraRenderType prevUiType = uiData != null ? uiData.renderType : CameraRenderType.Overlay;
                    bool prevUiPost = uiData != null && uiData.renderPostProcessing;
                    try
                    {
                        Shader.SetGlobalTexture("_CameraOpaqueTexture", rt);
                        if (uiData != null)
                        {
                            uiData.renderType = CameraRenderType.Base;
                            uiData.renderPostProcessing = false;
                        }
                        uiCam.fieldOfView = cam.fieldOfView;
                        uiCam.clearFlags = CameraClearFlags.SolidColor;
                        uiCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                        uiCam.targetTexture = uiRt;
                        Canvas.ForceUpdateCanvases();
                        uiCam.Render();
                        RenderTexture.active = uiRt;

                        var texUi = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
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
                        UnityEngine.Object.Destroy(texUi);
                    }
                    finally
                    {
                        uiCam.targetTexture = prevUiTarget;
                        uiCam.clearFlags = prevUiClear;
                        uiCam.backgroundColor = prevUiBg;
                        uiCam.fieldOfView = prevUiFov;
                        if (uiData != null)
                        {
                            uiData.renderType = prevUiType;
                            uiData.renderPostProcessing = prevUiPost;
                        }
                        if (baseData != null && baseData.cameraStack != null && !baseData.cameraStack.Contains(uiCam))
                        {
                            baseData.cameraStack.Add(uiCam);
                        }
                    }
                }

                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(texScene));
                UnityEngine.Object.Destroy(texScene);
                Assert.That(File.Exists(outPath), Is.True);
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                rt.Release();
                uiRt.Release();
                UnityEngine.Object.Destroy(rt);
                UnityEngine.Object.Destroy(uiRt);
            }
        }
    }
}
