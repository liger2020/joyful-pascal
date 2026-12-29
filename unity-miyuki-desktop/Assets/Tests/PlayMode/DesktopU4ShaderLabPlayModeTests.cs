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

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    [TestFixture]
    public sealed class DesktopU4ShaderLabPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiU4Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
        }

        [TearDown]
        public void TearDown()
        {
            Shader.SetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdFaceMicroDetailWeights, Vector4.zero);
            Shader.SetGlobalVector(MiyukiLookDevShaderLabApplier.ShaderIdFaceMicroDetailScale, new Vector4(0.45f, 0.35f, 0.25f, 0f));
            Shader.SetGlobalFloat(MiyukiLookDevShaderLabApplier.ShaderIdLookDevRimScale, 1f);
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [UnityTest]
        public IEnumerator U4_DualStyleShaderLab_MicroCreaseAndRuntimeSdfBaker_VerifyLiveGpuAndCaptureRenders()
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
            Assert.That(app.LookDevShaderLabService, Is.Not.Null);

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_u4"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Morning", immediate: true);
            bridge.SetCameraPreset("upper");
            bridge.SetExpression("happy");
            yield return null;
            yield return null;

            // 1. AnimeToon Live Shader Lab Showcase (WarmGolden preset + expanded Settings -> Avatar Shader Lab card)
            bridge.SetAvatarRenderStyle("AnimeToon");
            app.LookDevShaderLabService.ApplyPreset(LookDevShaderLabPresetCatalog.PresetWarmGolden, persist: true);
            Assert.That(app.LookDevShaderLabService.CurrentProfile.presetId, Is.EqualTo(LookDevShaderLabPresetCatalog.PresetWarmGolden));
            Assert.That(Shader.GetGlobalFloat(MiyukiLookDevShaderLabApplier.ShaderIdLookDevRimScale), Is.EqualTo(1.28f).Within(1e-3f));

            app.CompanionUi.OpenSettingsDrawer(0);
            app.CompanionUi.ResetPointerIdle();
            VisualLabUiView labView = app.CompanionUi.View?.VisualLabView;
            Assert.That(labView, Is.Not.Null);
            labView.ToggleBodyButton?.onClick.Invoke();
            Assert.That(labView.BodyRoot != null && labView.BodyRoot.activeSelf, Is.True);
            for (int i = 0; i < 4; i++) yield return null;

            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "lookdev_u4_shader_lab_anime_studio.png"));

            // 2. SemiRealisticPBR Live Shader Lab Showcase (PorcelainEditorial preset)
            bridge.SetAvatarRenderStyle("SemiRealisticPBR");
            app.LookDevShaderLabService.ApplyPreset(LookDevShaderLabPresetCatalog.PresetPorcelainEditorial, persist: true);
            Assert.That(app.LookDevShaderLabService.CurrentProfile.pbrSkinSssStrength, Is.EqualTo(0.62f).Within(1e-3f));
            for (int i = 0; i < 4; i++) yield return null;

            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "lookdev_u4_shader_lab_pbr_studio.png"));

            // 3. ARKit-52 Micro-Crease / Blush / Tear-Line Meniscus Close-Up Verification (Fixed camera GPU delta)
            app.CompanionUi.CloseAllDrawers();
            bridge.SetAvatarRenderStyle("AnimeToon");
            bridge.SetCameraPreset("face");
            bridge.SetExpression("neutral");
            app.LookDevShaderLabService.ApplyProfile(new LookDevShaderLabProfile
            {
                presetId = LookDevShaderLabPresetCatalog.PresetCustom,
                sdfSoftness = 0.032f,
                coralSssStrength = 0.48f,
                pbrSkinSssStrength = 0.50f,
                rimIntensityScale = 1.15f,
                outlineWidthScale = 1.0f,
                hairAnisoStrength = 1.15f,
                microCreaseStrength = 1.10f,
                tearMeniscusBoost = 1.15f,
                blushBoost = 1.10f
            }, persist: false);
            for (int i = 0; i < 6; i++) yield return null;

            Shader.SetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdFaceMicroDetailWeights, Vector4.zero);
            Color[] neutralFaceSamples = SampleFaceRegion(cam);

            bridge.SetExpression("happy");
            for (int i = 0; i < 4; i++) yield return null;
            // Drive peak ARKit-52 micro-detail weights directly before GPU readback so damping doesn't dilute check
            Shader.SetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdFaceMicroDetailWeights, new Vector4(0.25f, 0.95f, 0.95f, 0.90f));
            Color[] expressiveFaceSamples = SampleFaceRegion(cam);

            float maxDelta = 0f;
            for (int i = 0; i < neutralFaceSamples.Length; i++)
            {
                float d = Mathf.Abs(expressiveFaceSamples[i].r - neutralFaceSamples[i].r) +
                          Mathf.Abs(expressiveFaceSamples[i].g - neutralFaceSamples[i].g) +
                          Mathf.Abs(expressiveFaceSamples[i].b - neutralFaceSamples[i].b);
                if (d > maxDelta) maxDelta = d;
            }
            Assert.That(maxDelta, Is.GreaterThan(0.015f),
                $"Expected live GPU micro-detail/blush/meniscus pixel delta on face close-up > 0.015 (got {maxDelta:F4}).");

            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "lookdev_u4_microcrease_closeup_studio.png"));

            // 4. 1-Click Runtime Face SDF Re-Bake + Bind Verification (C3) + Reset-to-Calibrated
            bool rebakeOk = app.LookDevShaderLabService.RebakeActiveFaceSdf("playmode_u4_miyuki", out string rebakeMsg, forceRebake: true);
            Assert.That(rebakeOk, Is.True, rebakeMsg);
            string badge = app.LookDevShaderLabService.GetActiveFaceSdfBadge();
            Assert.That(badge, Does.Contain("Auto-Baked"), $"Expected Auto-Baked SDF badge after rebake, got '{badge}'.");
            var bakedBinding = bridge.AvatarRoot != null ? bridge.AvatarRoot.GetComponent<RuntimeBakedFaceSdfBinding>() : null;
            Assert.That(bakedBinding, Is.Not.Null);
            Assert.That(bakedBinding.BakedSdfTexture, Is.Not.Null);
            bool foundBoundBakedSdf = false;
            foreach (Renderer rend in bridge.AvatarRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (rend == null || rend.sharedMaterials == null) continue;
                foreach (Material m in rend.sharedMaterials)
                {
                    if (m != null && m.HasProperty("_FaceSdfMap") && m.GetTexture("_FaceSdfMap") == bakedBinding.BakedSdfTexture)
                    {
                        foundBoundBakedSdf = true;
                        break;
                    }
                }
                if (foundBoundBakedSdf) break;
            }
            Assert.That(foundBoundBakedSdf, Is.True, "RebakeActiveFaceSdf must actively bind BakedSdfTexture to the face material _FaceSdfMap.");

            app.LookDevShaderLabService.ResetToCalibrated(persist: true);
            Assert.That(Shader.GetGlobalVector(MiyukiLookDevShaderLabApplier.ShaderIdFaceMicroDetailScale).w, Is.EqualTo(0f).Within(1e-4f));
        }

        private static Color[] SampleFaceRegion(Camera cam)
        {
            const int w = 256;
            const int h = 144;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            rt.Create();
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply(false, false);

                var pts = new[]
                {
                    tex.GetPixel(w / 2, h / 2),
                    tex.GetPixel(w / 2 - 18, h / 2),
                    tex.GetPixel(w / 2 + 18, h / 2),
                    tex.GetPixel(w / 2 - 14, h / 2 + 12),
                    tex.GetPixel(w / 2 + 14, h / 2 + 12),
                    tex.GetPixel(w / 2, h / 2 - 10)
                };
                UnityEngine.Object.Destroy(tex);
                return pts;
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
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
