using System;
using System.Collections;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    [TestFixture]
    public sealed class DesktopC5RealityLockPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiC5Play_" + Guid.NewGuid().ToString("N"));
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
        public IEnumerator C5_DigitalTwinRealityLock_ChameleonLightAcousticsAndAsmrGuard_RenderCleanly()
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
            Assert.That(app.RealityLockService, Is.Not.Null);

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_c5"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetWorkPeriod("Evening", immediate: true);
            bridge.SetAvatarRenderStyle("AnimeToon");

            // 1. Activate Gaussian Splat Room (Digital Twin procedural alcove) + C5 Reality Lock (Warm 3200K Chameleon Light + Splat Auto Acoustics)
            bridge.SetBackdropPreset("Gaussian Splat Room");
            app.RealityLockService.SetMasterEnabled(true);
            app.RealityLockService.SetLightSource(ChameleonLightSource.ManualKelvin);
            app.RealityLockService.SetManualKelvin(3200f);
            app.RealityLockService.SetChameleonStrength(0.90f);
            app.RealityLockService.SetAcousticPreset(RoomAcousticPreset.SplatAutoDerived);
            app.RealityLockService.SetAcousticsWetScale(0.80f);
            app.RealityLockService.Tick(0.1f);

            for (int i = 0; i < 6; i++) yield return null;

            RealityLockEffectiveState st = app.RealityLockService.CurrentState;
            Assert.That(st.IsActive, Is.True);
            Assert.That(st.ClampedTint.r, Is.InRange(0.82f, 1.18f));
            Assert.That(st.ClampedTint.b, Is.InRange(0.82f, 1.18f));
            Assert.That(bridge.EnvironmentDirector.IsRealityLockTintActive, Is.True);
            Assert.That(app.VoiceManager.RoomAcousticsFilter, Is.Not.Null);
            Assert.That(app.VoiceManager.RoomAcousticsFilter.FilterEnabled, Is.True);

            // Render #1: Digital Twin Reality Lock active on Gaussian Splat Room stage (clean unobstructed showcase)
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "c5_reality_lock_chameleon_spz.png"));

            // 2. Open Environment & Soundscape modal and expand C5 Reality Lock collapsible card for UI QA
            app.CompanionUi.OpenEnvironmentModal();
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 3; i++) yield return null;

            RealityLockUiView rlUi = app.CompanionUi.View?.VisualLabView?.RealityLockView;
            Assert.That(rlUi, Is.Not.Null);
            Assert.That(rlUi.CardRoot, Is.Not.Null);
            rlUi.ToggleBodyButton?.onClick.Invoke();

            // Scroll Environment modal cleanly to frame the expanded C5 Reality Lock card
            ScrollRect envScroll = app.CompanionUi.View.EnvironmentModalRoot.GetComponentInChildren<ScrollRect>(includeInactive: true);
            if (envScroll != null)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(envScroll.content);
                Canvas.ForceUpdateCanvases();
                RectTransform content = envScroll.content;
                RectTransform vp = envScroll.viewport != null ? envScroll.viewport : (RectTransform)envScroll.transform;
                RectTransform cardRt = rlUi.CardRoot.GetComponent<RectTransform>();
                float overflow = content != null && vp != null ? (content.rect.height - vp.rect.height) : 0f;
                if (overflow > 1f && cardRt != null)
                {
                    Bounds b = RectTransformUtility.CalculateRelativeRectTransformBounds(content, cardRt);
                    float cardTopFromTop = content.rect.yMax - b.max.y;
                    float desiredFromTop = Mathf.Clamp(cardTopFromTop - 6f, 0f, overflow);
                    envScroll.verticalNormalizedPosition = 1f - (desiredFromTop / overflow);
                }
            }
            for (int i = 0; i < 6; i++) yield return null;

            Assert.That(rlUi.BodyRoot.activeSelf, Is.True);
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "c5_reality_lock_controls.png"));

            // 3. Option 1 ASMR verification: acoustics clamp immediately & HoloKeyboard stays hidden
            app.CompanionUi.CloseAllDrawers();
            bridge.SetActivity("DeskHeadRestAsmr", syncCamera: true);
            for (int i = 0; i < 4; i++) yield return null;
            app.RealityLockService.Tick(0.1f);
            Assert.That(app.RealityLockService.CurrentState.IsAsmrSafeClamped, Is.True);
            Assert.That(app.VoiceManager.RoomAcousticsFilter.EffectiveWetMix01, Is.LessThanOrEqualTo(RealityLockSolver.AsmrMaxWetMix01 + 1e-4f));

            // Cleanup back to neutral
            app.RealityLockService.SetMasterEnabled(false);
            Assert.That(bridge.EnvironmentDirector.IsRealityLockTintActive, Is.False);
            Assert.That(app.VoiceManager.RoomAcousticsFilter.FilterEnabled, Is.False);
        }

        private static IEnumerator CaptureAndSaveWithUi(Camera cam, int width, int height, string outPath)
        {
            yield return null;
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
                if (MiyukiLumenMirrorRenderFeature.RuntimeSsgiEnabled) cam.Render();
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

                byte[] png = ImageConversion.EncodeToPNG(texScene);
                Assert.That(png, Is.Not.Null.And.Length.GreaterThan(8192));
                File.WriteAllBytes(outPath, png);
                UnityEngine.Object.Destroy(texScene);
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                uiRt.Release();
                UnityEngine.Object.Destroy(rt);
                UnityEngine.Object.Destroy(uiRt);
            }
        }
    }
}
