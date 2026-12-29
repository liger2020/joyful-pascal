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
    public sealed class DesktopF6LumenMirrorPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiF6Play_" + Guid.NewGuid().ToString("N"));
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
        public IEnumerator F6_LumenMirrorLight_AnimeCelBounce_PbrSsgi_AndSplatRelighting_VerifyLiveGpuAndCaptureRenders()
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

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_f6"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            MiyukiSh3ProbeGridController probeCtrl = bridge.Sh3ProbeGridController;
            Assert.That(probeCtrl, Is.Not.Null);

            // 1. AnimeToon 3-Band Cel Bounce (Sunset Cozy Study Desk + fixed-camera GPU delta Ultra12Gb vs EcoOff)
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Sunset", immediate: true);
            bridge.SetAvatarRenderStyle("AnimeToon");
            bridge.SetCameraPreset("upper");
            bridge.SetExpression("happy");
            app.LookDevShaderLabService.SetLumenMirrorTier("Ultra12Gb", persist: true);
            probeCtrl.StepProbeGrid(forceFullBurst: true);
            for (int i = 0; i < 4; i++) yield return null;

            Assert.That(probeCtrl.ActiveProbeCount, Is.EqualTo(256));
            Color[] animeUltra = SampleCenterGrid(cam);
            Assert.That(Shader.GetGlobalFloat(MiyukiLumenMirrorRenderFeature.ShaderIdSsgiWeight), Is.GreaterThan(0.1f),
                "Live URP RenderGraph SSGI-Lite pass must publish _MiyukiSsgiWeight > 0.1 in Ultra12Gb.");

            app.LookDevShaderLabService.SetLumenMirrorTier("EcoOff", persist: false);
            probeCtrl.StepProbeGrid(forceFullBurst: true);
            for (int i = 0; i < 2; i++) yield return null;
            Assert.That(probeCtrl.ActiveProbeCount, Is.EqualTo(0));
            Assert.That(Shader.GetGlobalFloat(MiyukiLumenMirrorRenderFeature.ShaderIdSsgiWeight), Is.EqualTo(0f).Within(1e-4f));
            Color[] animeOff = SampleCenterGrid(cam);

            float animeDelta = MaxSampleDelta(animeUltra, animeOff);
            Assert.That(animeDelta, Is.GreaterThan(0.015f),
                $"Expected live GPU Anime 3-band cel bounce delta > 0.015 (got {animeDelta:F4}).");

            // Restore Ultra12Gb and open Settings -> Avatar Shader Lab so Lumen Mirror tier UI is clearly visible
            app.LookDevShaderLabService.SetLumenMirrorTier("Ultra12Gb", persist: true);
            probeCtrl.StepProbeGrid(forceFullBurst: true);
            app.CompanionUi.OpenSettingsDrawer(0);
            app.CompanionUi.ResetPointerIdle();
            VisualLabUiView labView = app.CompanionUi.View?.VisualLabView;
            if (labView != null && labView.BodyRoot != null && !labView.BodyRoot.activeSelf)
            {
                labView.ToggleBodyButton?.onClick.Invoke();
            }
            yield return null;
            Canvas.ForceUpdateCanvases();
            // Scroll the Settings drawer to the bottom so the Lumen Mirror tier selector & live status are visible
            if (labView != null && labView.BodyRoot != null)
            {
                ScrollRect sr = labView.BodyRoot.GetComponentInParent<ScrollRect>();
                if (sr != null)
                {
                    sr.verticalNormalizedPosition = 0f;
                }
            }
            for (int i = 0; i < 4; i++) yield return null;
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "lumen_f6_anime_cel_bounce_studio.png"));

            // 2. SemiRealisticPBR SH3 + SSGI-Lite Contact Bounce (Modern Loft + PBR)
            app.CompanionUi.CloseAllDrawers();
            bridge.SetBackdropPreset("Modern Loft");
            bridge.SetCameraPreset("Standing");
            bridge.SetWorkPeriod("Sunset", immediate: true);
            bridge.SetAvatarRenderStyle("SemiRealisticPBR");
            probeCtrl.StepProbeGrid(forceFullBurst: true);
            for (int i = 0; i < 5; i++) yield return null;

            Color[] pbrUltra = SampleCenterGrid(cam);
            bridge.SetLumenMirrorTier("EcoOff");
            probeCtrl.StepProbeGrid(forceFullBurst: true);
            yield return null;
            Color[] pbrOff = SampleCenterGrid(cam);
            float pbrDelta = MaxSampleDelta(pbrUltra, pbrOff);
            Assert.That(pbrDelta, Is.GreaterThan(0.015f),
                $"Expected live GPU PBR SH3 + SSGI-Lite delta > 0.015 (got {pbrDelta:F4}).");

            bridge.SetLumenMirrorTier("Ultra12Gb");
            probeCtrl.StepProbeGrid(forceFullBurst: true);
            for (int i = 0; i < 4; i++) yield return null;
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "lumen_f6_pbr_ssgi_bounce_studio.png"));

            // 3. U3 SH3 Gaussian Splat Room Live Relighting + F8 ColdHibernated -> 0B Probe Shutdown
            bridge.SetBackdropPreset("Gaussian Splat Room");
            bridge.SetCameraPreset("Standing");
            bridge.SetAvatarRenderStyle("SemiRealisticPBR");
            yield return null;
            GaussianSplatRenderer splatRend = bridge.BackdropController.ActiveGaussianSplatRenderer;
            Assert.That(splatRend, Is.Not.Null);
            Assert.That(splatRend.LoadSplats(BuildWarmNeonSplatRoom()), Is.True);
            probeCtrl.MarkAllProbesDirty();
            probeCtrl.StepProbeGrid(forceFullBurst: true);
            for (int i = 0; i < 4; i++) yield return null;

            Color relitSample = probeCtrl.SampleProbeGridCpu(new Vector3(0f, 1.1f, 0f), new Vector3(0f, 0.2f, -1f));
            Assert.That(relitSample.r + relitSample.g + relitSample.b, Is.GreaterThan(0.15f),
                $"Expected SH3 splat room relighting irradiance > 0.15 (got {relitSample}).");

            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "lumen_f6_splat_relight_studio.png"));

            // Regression check: leaving Gaussian Splat Room stops hidden splat clusters from contaminating Cozy Study Desk
            bridge.SetBackdropPreset("Cozy Study Desk");
            probeCtrl.StepProbeGrid(forceFullBurst: true);
            yield return null;
            Color nonSplatSample = probeCtrl.SampleProbeGridCpu(new Vector3(0f, 1.1f, 0f), new Vector3(0f, 0.2f, -1f));
            Assert.That(Mathf.Abs(relitSample.r - nonSplatSample.r) + Mathf.Abs(relitSample.b - nonSplatSample.b),
                Is.GreaterThan(0.01f),
                "Switching away from Gaussian Splat Room must stop hidden splat cluster injection.");

            // Verify F8 ColdHibernated drops probes to 0 & disables SSGI cleanly, then restore Auto
            bridge.SetLumenMirrorTier("Auto");
            bridge.SetLumenMirrorBudgetHints("Desktop12Gb", "ColdHibernated");
            Assert.That(probeCtrl.ActiveProbeCount, Is.EqualTo(0));
            Assert.That(MiyukiLumenMirrorRenderFeature.RuntimeSsgiEnabled, Is.False);
            Assert.That(Shader.GetGlobalFloat(MiyukiLumenMirrorRenderFeature.ShaderIdSsgiWeight), Is.EqualTo(0f).Within(1e-4f));
            bridge.SetLumenMirrorBudgetHints("Desktop12Gb", "Performance");
            Assert.That(probeCtrl.ActiveProbeCount, Is.EqualTo(256));
        }

        private static GaussianSplatAsset BuildWarmNeonSplatRoom()
        {
            const int count = 720;
            var splats = new SplatGpuData[count];
            var shL1 = new SplatShL1Packed[count];
            var shL3 = new SplatShL3Packed[count];
            var coeffs = new float[45];
            coeffs[0] = 0.45f; coeffs[1] = 0.12f; coeffs[2] = 0.55f;
            SplatShL3Packed packed = SplatShL3Packed.Pack(coeffs);

            for (int i = 0; i < count; i++)
            {
                float t = (float)i / count;
                // Curved rear lantern alcove strictly behind Miyuki (z <= -1.35) so foreground silhouette stays crisp
                float ang = Mathf.Lerp(0.22f, Mathf.PI - 0.22f, (i % 60) / 59f);
                float radius = 1.55f + (i / 180) * 0.35f;
                float y = 0.20f + ((i / 60) % 12) * 0.23f;
                float x = Mathf.Cos(ang) * radius * 1.45f;
                float z = -1.35f - Mathf.Sin(ang) * radius * 0.85f;
                bool isWarm = (i % 2) == 0;
                splats[i] = new SplatGpuData
                {
                    Position = new Vector3(x, y, z),
                    Opacity = isWarm ? 0.88f : 0.86f,
                    Scale = new Vector3(0.085f, 0.085f, 0.085f),
                    Rotation = new Vector4(0f, 0f, 0f, 1f),
                    Color = isWarm
                        ? new Vector4(1.0f, 0.62f, 0.18f, 1.0f)
                        : new Vector4(0.85f, 0.30f, 0.92f, 1.0f)
                };
                shL3[i] = packed;
            }

            return new GaussianSplatAsset
            {
                SourceName = "F6_WarmNeon_SH3_Room.spz",
                Splats = splats,
                ShL1 = shL1,
                ShL3 = shL3,
                ShDegree = 3,
                Antialiased = true,
                Bounds = new Bounds(new Vector3(0f, 1.35f, -2.2f), new Vector3(5.5f, 3.2f, 3.0f)),
                AmbientTint = new Color(0.96f, 0.48f, 0.54f, 1f),
                KeyTint = new Color(1.0f, 0.68f, 0.34f, 1f)
            };
        }

        private static float MaxSampleDelta(Color[] a, Color[] b)
        {
            float best = 0f;
            for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
            {
                float d = Mathf.Abs(a[i].r - b[i].r) + Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b);
                if (d > best) best = d;
            }
            return best;
        }

        private static Color[] SampleCenterGrid(Camera cam)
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
                if (MiyukiLumenMirrorRenderFeature.RuntimeSsgiEnabled)
                {
                    // Warm up 1 frame at exact capture dimensions so post-opaque SSGI-Lite populates _MiyukiSsgiBounceTex
                    cam.Render();
                }
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply(false, false);

                var pts = new[]
                {
                    tex.GetPixel(w / 2, h / 2),
                    tex.GetPixel(w / 2 - 20, h / 2 - 12),
                    tex.GetPixel(w / 2 + 20, h / 2 - 12),
                    tex.GetPixel(w / 2, h / 2 - 24),
                    tex.GetPixel(w / 2 - 12, h / 2 + 12),
                    tex.GetPixel(w / 2 + 12, h / 2 + 12)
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
                if (MiyukiLumenMirrorRenderFeature.RuntimeSsgiEnabled)
                {
                    // Warm up 1 frame at exact 1280x720 capture resolution so SSGI-Lite history is valid on final render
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
