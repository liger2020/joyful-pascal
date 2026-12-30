using System;
using System.Collections;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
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
    public sealed class DesktopC2FlowGuardianPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiC2Play_" + Guid.NewGuid().ToString("N"));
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
        public IEnumerator C2_FlowGuardian_DisarmedOnBoot_ShieldAndSipTea_LiveScore_AsmrPriority_AndRenders()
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
            Assert.That(app.FlowGuardianService, Is.Not.Null);
            Assert.That(app.FlowGuardianService.IsArmed, Is.False, "C2 must boot strictly disarmed.");

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_c2"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Night", immediate: true);
            bridge.SetAvatarRenderStyle("AnimeToon");
            bridge.SetCameraPreset("upper");
            bridge.SetExpression("relaxed");

            // 1. Open Environment & Soundscape modal, verify C2 card, arm & trigger Calm Tea Recovery
            app.CompanionUi.OpenEnvironmentModal();
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 3; i++) yield return null;

            FlowGuardianUiView ui = app.CompanionUi.View?.VisualLabView?.FlowGuardianView;
            Assert.That(ui, Is.Not.Null);
            Assert.That(ui.CardRoot, Is.Not.Null);

            ui.SipTeaButton.onClick.Invoke();
            for (int i = 0; i < 16; i++) app.SoundscapeMixer.Tick(0.25f);
            for (int i = 0; i < 3; i++) yield return null;

            Assert.That(app.FlowGuardianService.IsArmed, Is.True);
            Assert.That(app.FlowGuardianService.CurrentState, Is.EqualTo(FlowGuardianState.CalmRecovery));
            Assert.That(app.SoundscapeMixer.CurrentFlowDrumStrip01, Is.GreaterThan(0.5f), "Live Score drum strip must engage.");
            Assert.That(bridge.EnvironmentDirector.IsGentleWarmthActive, Is.True, "Cel-safe desk warmth tint must engage.");
            Color warmthTint = bridge.EnvironmentDirector.GentleWarmthTint;
            Assert.That(warmthTint.r, Is.InRange(1.01f, 1.18f));
            Assert.That(warmthTint.b, Is.InRange(0.82f, 0.99f));
            Assert.That(bridge.ActivityController.CurrentActivity, Is.EqualTo(MiyukiActivityState.SippingTea));
            Assert.That(app.WindowsWidgetSummaryService.GetLatestSummarySnapshot().flowShieldActive, Is.True);

            // Frame the C2 Flow Guardian card cleanly inside the Environment modal viewport
            ScrollRect envScroll = app.CompanionUi.View.EnvironmentModalRoot.GetComponentInChildren<ScrollRect>(includeInactive: true);
            if (envScroll != null)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(envScroll.content);
                Canvas.ForceUpdateCanvases();
                RectTransform content = envScroll.content;
                RectTransform vp = envScroll.viewport != null ? envScroll.viewport : (RectTransform)envScroll.transform;
                RectTransform cardRt = ui.CardRoot.GetComponent<RectTransform>();
                float overflow = content != null && vp != null ? (content.rect.height - vp.rect.height) : 0f;
                if (overflow > 1f && cardRt != null)
                {
                    Bounds b = RectTransformUtility.CalculateRelativeRectTransformBounds(content, cardRt);
                    float cardTopFromTop = content.rect.yMax - b.max.y;
                    float desiredFromTop = Mathf.Clamp(cardTopFromTop - 6f, 0f, overflow);
                    envScroll.verticalNormalizedPosition = 1f - (desiredFromTop / overflow);
                }
            }
            for (int i = 0; i < 4; i++) yield return null;
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "c2_flow_guardian_drawer.png"));

            // 2. Close drawers and capture Miyuki sipping tea in warm Flow Shielded desk glow
            app.CompanionUi.CloseAllDrawers();
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 6; i++) yield return null;
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "c2_flow_shield_sipping_tea.png"));

            // 3. Option 1 Visible-Hands ASMR always takes priority over C2 SippingTea / audio / warmth
            bridge.SetActivity("DeskHeadRestAsmr", syncCamera: false);
            yield return null;
            FlowGuardianEvaluation asmrEval = app.FlowGuardianService.EvaluateNow(0f);
            for (int i = 0; i < 16; i++) app.SoundscapeMixer.Tick(0.25f);
            Assert.That(asmrEval.RecommendSippingTea, Is.False);
            Assert.That(asmrEval.DrumStrip01, Is.EqualTo(0f));
            Assert.That(app.SoundscapeMixer.CurrentFlowDrumStrip01, Is.LessThanOrEqualTo(0.01f));
            Assert.That(bridge.EnvironmentDirector.IsGentleWarmthActive, Is.False);
            Assert.That(bridge.ActivityController.CurrentActivity, Is.EqualTo(MiyukiActivityState.AsmrHeadRest));

            // 4. Release button disarms cleanly and updates widget summary
            ui.ReleaseShieldButton.onClick.Invoke();
            yield return null;
            Assert.That(app.FlowGuardianService.IsArmed, Is.False);
            Assert.That(app.FlowGuardianService.CurrentState, Is.EqualTo(FlowGuardianState.Disarmed));
            Assert.That(app.WindowsWidgetSummaryService.GetLatestSummarySnapshot().flowShieldActive, Is.False);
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

                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(texScene));
                UnityEngine.Object.Destroy(texScene);
                Assert.That(File.Exists(outPath), Is.True);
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
