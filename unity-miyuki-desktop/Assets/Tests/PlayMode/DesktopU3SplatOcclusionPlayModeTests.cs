using System;
using System.Collections;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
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
    public sealed class DesktopU3SplatOcclusionPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;
        private GameObject _occluderGo;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiU3Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
        }

        [TearDown]
        public void TearDown()
        {
            if (_occluderGo != null)
            {
                UnityEngine.Object.Destroy(_occluderGo);
                _occluderGo = null;
            }
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [UnityTest]
        public IEnumerator U3_GaussianSplatSh3ReflectionsAndForegroundDepthOcclusion_VerifyLiveGpuAndCaptureRenders()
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

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_u3"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            yield return null;
            yield return null;

            // 1. Switch to Gaussian Splat Room and load a rich SH3 view-dependent iridescent room
            bridge.SetBackdropPreset("Gaussian Splat Room");
            bridge.SetCameraPreset("Standing");
            bridge.SetExpression("happy");
            yield return null;
            yield return null;

            GaussianSplatRenderer renderer = bridge.BackdropController.ActiveGaussianSplatRenderer;
            Assert.That(renderer, Is.Not.Null);

            GaussianSplatAsset sh3Room = BuildSh3ReflectionShowcaseAsset();
            Assert.That(renderer.LoadSplats(sh3Room), Is.True);
            Assert.That(renderer.HasGpuBuffers, Is.True);
            Assert.That(renderer.HasShL3, Is.True);
            Assert.That(renderer.ShDegree, Is.EqualTo(3));
            Assert.That(renderer.DepthOcclusionEnabled, Is.True);

            bridge.SetSplatRoomExposure(1.12f);
            bridge.SetSplatRoomScale(1.05f);
            app.CompanionUi.OpenEnvironmentModal();
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 5; i++) yield return null;

            // M3: Verify live GPU SH3 reflection delta at a FIXED camera pose (zero parallax confound):
            // compare identical uniform-DC wall rendered with ShDegree=3 vs ShDegree=0.
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "splat_u3_sh3_reflections_studio.png"));

            GaussianSplatAsset sh3Wall = BuildUniformDcSh3VerificationWall(enableSh3: true);
            Assert.That(renderer.LoadSplats(sh3Wall), Is.True);
            Assert.That(renderer.ShDegree, Is.EqualTo(3));
            yield return null;
            Color sampleSh3On = SampleBackdropPixelColor(cam, 0.20f, 0.60f);

            GaussianSplatAsset sh0Wall = BuildUniformDcSh3VerificationWall(enableSh3: false);
            Assert.That(renderer.LoadSplats(sh0Wall), Is.True);
            Assert.That(renderer.ShDegree, Is.EqualTo(0));
            yield return null;
            Color sampleSh3Off = SampleBackdropPixelColor(cam, 0.20f, 0.60f);

            float sh3Delta = Mathf.Abs(sampleSh3On.r - sampleSh3Off.r) +
                             Mathf.Abs(sampleSh3On.g - sampleSh3Off.g) +
                             Mathf.Abs(sampleSh3On.b - sampleSh3Off.b);
            Assert.That(sh3Delta, Is.GreaterThan(0.08f),
                $"Expected live GPU SH3 pixel delta > 0.08 at fixed camera pose (SH3={sampleSh3On}, SH0={sampleSh3Off}).");

            // 2. Foreground Mesh Depth Occlusion Verification
            // Place a real opaque slate-teal foreground pillar on the left-side of the frame in front of rear warm splats,
            // with bright golden lantern splats floating in front of the pillar.
            app.CompanionUi.CloseAllDrawers();
            GaussianSplatAsset occAsset = BuildDepthOcclusionShowcaseAsset();
            Assert.That(renderer.LoadSplats(occAsset), Is.True);
            renderer.SetDepthOcclusion(true, 0.05f);

            _occluderGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _occluderGo.name = "U3ForegroundOpaquePillar";
            _occluderGo.transform.position = new Vector3(-0.72f, 0.92f, -0.45f);
            _occluderGo.transform.localScale = new Vector3(0.46f, 1.35f, 0.22f);
            var meshRenderer = _occluderGo.GetComponent<MeshRenderer>();
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var pillarMat = new Material(litShader);
            pillarMat.color = new Color(0.06f, 0.26f, 0.28f, 1f);
            if (pillarMat.HasProperty("_BaseColor")) pillarMat.SetColor("_BaseColor", new Color(0.06f, 0.26f, 0.28f, 1f));
            meshRenderer.sharedMaterial = pillarMat;

            for (int i = 0; i < 4; i++) yield return null;

            // Project exact screen points on the opaque pillar (occluding rear magenta splats) vs clear sky magenta wall
            Vector3 pillarCenterVP = cam.WorldToViewportPoint(new Vector3(-0.72f, 0.65f, -0.45f));
            Vector3 frontGoldVP = cam.WorldToViewportPoint(new Vector3(-0.72f, 1.25f, -0.15f));
            Vector3 unoccludedBgVP = cam.WorldToViewportPoint(new Vector3(0.95f, 1.35f, -1.75f));

            Color pxPillar = SampleBackdropPixelColor(cam, pillarCenterVP.x, pillarCenterVP.y);
            Color pxFrontSplat = SampleBackdropPixelColor(cam, frontGoldVP.x, frontGoldVP.y);
            Color pxRearSplat = SampleBackdropPixelColor(cam, unoccludedBgVP.x, unoccludedBgVP.y);

            // Behind-pillar rear magenta splat MUST NOT bleed through the opaque teal pillar (red stays low vs green/blue)
            Assert.That(pxPillar.r, Is.LessThan(0.45f),
                $"Opaque foreground mesh should cleanly occlude bright magenta rear splats (got {pxPillar}).");
            // Front bright golden splat in front of pillar MUST render brightly (high red+green)
            Assert.That(pxFrontSplat.r + pxFrontSplat.g, Is.GreaterThan(0.90f),
                $"Foreground splat in front of opaque mesh should remain visible (got {pxFrontSplat}).");
            // Unoccluded rear magenta splat outside pillar silhouette MUST render vividly
            Assert.That(pxRearSplat.r + pxRearSplat.b, Is.GreaterThan(0.75f),
                $"Unoccluded background splats must not be falsely clipped by empty sky depth (got {pxRearSplat}).");

            // H3: Verify SetDepthOcclusion(false) genuinely disables Z-test/depth occlusion, then restore true before PNG capture
            renderer.SetDepthOcclusion(false, 0.05f);
            Color pxPillarNoOcc = SampleBackdropPixelColor(cam, pillarCenterVP.x, pillarCenterVP.y);
            Assert.That(pxPillarNoOcc.r, Is.GreaterThan(pxPillar.r + 0.15f),
                $"SetDepthOcclusion(false) should allow rear magenta splats over pillar (occ={pxPillar}, noOcc={pxPillarNoOcc}).");
            renderer.SetDepthOcclusion(true, 0.05f);
            yield return null;

            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "splat_u3_depth_occlusion_studio.png"));

            UnityEngine.Object.Destroy(pillarMat);
        }

        private static GaussianSplatAsset BuildUniformDcSh3VerificationWall(bool enableSh3)
        {
            var splats = new SplatGpuData[64];
            var shL1 = new SplatShL1Packed[64];
            var shL3 = new SplatShL3Packed[64];
            float[] coeffs = new float[45];
            if (enableSh3)
            {
                // Strong L1 (z-axis) + L2 (2z^2-x^2-y^2) + L3 (z*(2z^2-3x^2-3y^2)) pushing red up and blue down
                coeffs[3] = -0.80f; coeffs[4] = 0.10f; coeffs[5] = 0.85f;
                coeffs[15] = 0.90f; coeffs[16] = -0.45f; coeffs[17] = -0.80f;
                coeffs[33] = -0.85f; coeffs[34] = 0.20f; coeffs[35] = 0.70f;
            }
            SplatShL3Packed packedL3 = SplatShL3Packed.Pack(coeffs);
            SplatShL1Packed packedL1 = SplatShL1Packed.Pack(
                coeffs[0], coeffs[3], coeffs[6],
                coeffs[1], coeffs[4], coeffs[7],
                coeffs[2], coeffs[5], coeffs[8]);

            int idx = 0;
            for (int r = 0; r < 8; r++)
            {
                for (int c = 0; c < 8; c++)
                {
                    splats[idx] = new SplatGpuData
                    {
                        Position = new Vector3(Mathf.Lerp(-2.2f, 2.2f, c / 7f), Mathf.Lerp(0.1f, 2.4f, r / 7f), -1.8f),
                        Opacity = 0.98f,
                        Scale = new Vector3(0.45f, 0.45f, 0.12f),
                        Rotation = new Vector4(0f, 0f, 0f, 1f),
                        Color = new Vector4(0.45f, 0.45f, 0.45f, 0.98f)
                    };
                    shL3[idx] = packedL3;
                    shL1[idx] = packedL1;
                    idx++;
                }
            }
            return new GaussianSplatAsset
            {
                SourceName = enableSh3 ? "U3_UniformWall_SH3" : "U3_UniformWall_SH0",
                Splats = splats,
                ShL1 = enableSh3 ? shL1 : Array.Empty<SplatShL1Packed>(),
                ShL3 = enableSh3 ? shL3 : Array.Empty<SplatShL3Packed>(),
                ShDegree = enableSh3 ? 3 : 0,
                OriginalSplatCount = 64,
                Bounds = new Bounds(new Vector3(0f, 1.25f, -1.8f), new Vector3(5f, 3f, 1f))
            };
        }

        private static GaussianSplatAsset BuildSh3ReflectionShowcaseAsset()
        {
            GaussianSplatAsset baseAlcove = GaussianSplatParser.GenerateCozyAlcoveFallbackSplats(1800);
            int n = baseAlcove.Count;
            var shL1 = new SplatShL1Packed[n];
            var shL3 = new SplatShL3Packed[n];
            float[] coeffs = new float[45];

            for (int i = 0; i < n; i++)
            {
                Array.Clear(coeffs, 0, 45);
                Vector3 p = baseAlcove.Splats[i].Position;
                bool isWallOrArch = p.y > 0.25f && p.z < -1.2f;
                if (isWallOrArch)
                {
                    // Strong L1+L2+L3 iridescent view-dependent highlight
                    coeffs[0] = 0.30f; coeffs[1] = -0.15f; coeffs[2] = 0.35f;
                    coeffs[3] = -0.25f; coeffs[4] = 0.20f; coeffs[5] = 0.40f;
                    coeffs[6] = 0.45f; coeffs[7] = -0.10f; coeffs[8] = -0.35f;
                    // L2 (indices 3..7)
                    coeffs[9] = 0.55f; coeffs[10] = -0.25f; coeffs[11] = 0.40f;
                    coeffs[15] = 0.35f; coeffs[16] = 0.20f; coeffs[17] = -0.30f;
                    coeffs[21] = 0.40f; coeffs[22] = -0.30f; coeffs[23] = 0.45f;
                    // L3 (indices 8..14)
                    coeffs[27] = -0.35f; coeffs[28] = 0.30f; coeffs[29] = 0.50f;
                    coeffs[39] = 0.45f; coeffs[40] = 0.15f; coeffs[41] = -0.35f;
                }
                shL3[i] = SplatShL3Packed.Pack(coeffs);
                shL1[i] = SplatShL1Packed.Pack(
                    coeffs[0], coeffs[3], coeffs[6],
                    coeffs[1], coeffs[4], coeffs[7],
                    coeffs[2], coeffs[5], coeffs[8]);
            }

            baseAlcove.ShL1 = shL1;
            baseAlcove.ShL3 = shL3;
            baseAlcove.ShDegree = 3;
            baseAlcove.IsProceduralFallback = false;
            baseAlcove.SourceName = "U3_Sh3IridescentAlcove";
            return baseAlcove;
        }

        private static GaussianSplatAsset BuildDepthOcclusionShowcaseAsset()
        {
            GaussianSplatAsset baseAlcove = BuildSh3ReflectionShowcaseAsset();
            int orig = baseAlcove.Count;
            int extraRear = 40;
            int extraFront = 18;
            var splats = new SplatGpuData[orig + extraRear + extraFront];
            var shL1 = new SplatShL1Packed[splats.Length];
            var shL3 = new SplatShL3Packed[splats.Length];
            Array.Copy(baseAlcove.Splats, splats, orig);
            Array.Copy(baseAlcove.ShL1, shL1, orig);
            Array.Copy(baseAlcove.ShL3, shL3, orig);

            int idx = orig;
            // Bright magenta rear wall splats directly behind pillar (x in [-1.1..1.2], z = -1.75)
            for (int r = 0; r < extraRear; r++)
            {
                float x = Mathf.Lerp(-1.15f, 1.25f, (r % 10) / 9f);
                float y = Mathf.Lerp(0.45f, 1.65f, (r / 10) / 3f);
                splats[idx++] = new SplatGpuData
                {
                    Position = new Vector3(x, y, -1.75f),
                    Opacity = 0.96f,
                    Scale = new Vector3(0.24f, 0.24f, 0.10f),
                    Rotation = new Vector4(0f, 0f, 0f, 1f),
                    Color = new Vector4(0.98f, 0.24f, 0.86f, 0.96f)
                };
            }
            // Bright warm golden lantern cluster strictly IN FRONT of the pillar (z = -0.15)
            for (int f = 0; f < extraFront; f++)
            {
                float angle = (f / (float)extraFront) * Mathf.PI * 2f;
                float rad = (f % 3) * 0.03f;
                splats[idx++] = new SplatGpuData
                {
                    Position = new Vector3(-0.72f + Mathf.Cos(angle) * rad, 1.25f + Mathf.Sin(angle) * rad, -0.15f),
                    Opacity = 0.96f,
                    Scale = new Vector3(0.09f, 0.09f, 0.06f),
                    Rotation = new Vector4(0f, 0f, 0f, 1f),
                    Color = new Vector4(1.0f, 0.88f, 0.22f, 0.96f)
                };
            }

            baseAlcove.Splats = splats;
            baseAlcove.ShL1 = shL1;
            baseAlcove.ShL3 = shL3;
            baseAlcove.OriginalSplatCount = splats.Length;
            baseAlcove.SourceName = "U3_DepthOcclusionShowcase";
            return baseAlcove;
        }

        private static Color SampleBackdropPixelColor(Camera cam, float viewportX, float viewportY)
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
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false, linear: false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply(false, false);
                int px = Mathf.Clamp(Mathf.RoundToInt(viewportX * (w - 1)), 2, w - 3);
                int py = Mathf.Clamp(Mathf.RoundToInt(viewportY * (h - 1)), 2, h - 3);
                Color avg = Color.black;
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        avg += tex.GetPixel(px + dx, py + dy);
                    }
                }
                UnityEngine.Object.Destroy(tex);
                return avg / 9f;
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
