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
    public sealed class DesktopF1DeskWindow3DPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiF1Play_" + Guid.NewGuid().ToString("N"));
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
        public IEnumerator F1_DeskWindow3D_OffAxisParallaxStereoAndAsmrYield_RenderCleanly()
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
            Assert.That(app.DeskWindow3DService, Is.Not.Null);

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_f1"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Morning", immediate: true);
            bridge.SetAvatarRenderStyle("AnimeToon");

            // 1. Activate F1 3D Desk Window in Off-Axis 2D Window mode with visible viewer head shift
            app.DeskWindow3DService.SetEnabled(true);
            app.DeskWindow3DService.SetMode(DeskWindow3DMode.OffAxis2DWindow);
            app.DeskWindow3DService.SetDepthStrength(0.85f);
            app.DeskWindow3DService.InjectViewerHeadPose(new ViewerHeadPose
            {
                X = 0.18f,
                Y = 0.06f,
                Z = 0.50f,
                Confidence01 = 1f,
                IsValid = true
            }, snapImmediate: true);

            for (int i = 0; i < 6; i++) yield return null;

            Assert.That(app.DeskWindow3DService.CurrentState.IsActive, Is.True);
            Assert.That(bridge.IsDeskWindow3DActive, Is.True);
            Assert.That(DeskWindow3DSolver.IsProjectionMatrixFinite(cam.projectionMatrix), Is.True);

            // Render #1: Off-Axis 3D Desk Window parallax showcase (1280x720)
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "f1_desk_window_offaxis_parallax.png"));

            // 2. Open Settings -> Avatar tab and expand F1 3D Desk Window card for UI QA
            app.CompanionUi.OpenSettingsDrawer(0);
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 3; i++) yield return null;

            DeskWindow3DUiView f1Ui = app.CompanionUi.View?.VisualLabView?.DeskWindow3DView;
            Assert.That(f1Ui, Is.Not.Null);
            Assert.That(f1Ui.CardRoot, Is.Not.Null);
            f1Ui.ToggleBodyButton?.onClick.Invoke();

            ScrollRect settingsScroll = app.CompanionUi.View.SettingsDrawerRoot.GetComponentInChildren<ScrollRect>(includeInactive: true);
            if (settingsScroll != null)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(settingsScroll.content);
                Canvas.ForceUpdateCanvases();
                RectTransform content = settingsScroll.content;
                RectTransform vp = settingsScroll.viewport != null ? settingsScroll.viewport : (RectTransform)settingsScroll.transform;
                RectTransform cardRt = f1Ui.CardRoot.GetComponent<RectTransform>();
                float overflow = content != null && vp != null ? (content.rect.height - vp.rect.height) : 0f;
                if (overflow > 1f && cardRt != null)
                {
                    Bounds b = RectTransformUtility.CalculateRelativeRectTransformBounds(content, cardRt);
                    float cardTopFromTop = content.rect.yMax - b.max.y;
                    float desiredFromTop = Mathf.Clamp(cardTopFromTop - 6f, 0f, overflow);
                    settingsScroll.verticalNormalizedPosition = 1f - (desiredFromTop / overflow);
                }
            }
            for (int i = 0; i < 6; i++) yield return null;

            Assert.That(f1Ui.BodyRoot.activeSelf, Is.True);
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "f1_desk_window_settings_controls.png"));

            // 3. Verify SideBySideStereo off-axis pair computes cleanly and renders preview without errors
            app.DeskWindow3DService.SetMode(DeskWindow3DMode.SideBySideStereo);
            app.DeskWindow3DService.SetComfortIpdMm(52f);
            app.DeskWindow3DService.Tick(0.05f);
            yield return null;
            Assert.That(bridge.DeskWindowProjectionController.HasLastStereoPair, Is.True);
            Assert.That(bridge.DeskWindowProjectionController.LastStereoPair.DisparityScreenFraction, Is.LessThanOrEqualTo(DeskWindow3DSolver.MaxScreenDisparityFraction + 1e-4f));
            Assert.That(bridge.DeskWindowProjectionController.RenderStereoPreviewFrame(640, 360), Is.True);

            // 4. Option 1 ASMR verification: DeskHeadRestAsmr hard-yields F1 & resets projection matrix cleanly
            app.CompanionUi.CloseAllDrawers();
            bridge.SetActivity("DeskHeadRestAsmr", syncCamera: true);
            for (int i = 0; i < 4; i++) yield return null;
            app.DeskWindow3DService.Tick(0.05f);
            Assert.That(bridge.IsDeskWindow3DActive, Is.False);
            Assert.That(bridge.DeskWindowProjectionController.IsCurrentlyYielded, Is.True);

            // Cleanup back to neutral
            app.DeskWindow3DService.SetEnabled(false);
            Assert.That(bridge.IsDeskWindow3DActive, Is.False);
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
