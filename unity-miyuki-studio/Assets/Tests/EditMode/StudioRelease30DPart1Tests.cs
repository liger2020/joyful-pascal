using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioRelease30DPart1Tests
    {
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();
        private string _tempDir;
        private DefaultReflectionMode _prevReflectionMode;
        private Texture _prevReflectionTex;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiStudioR30DTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _prevReflectionMode = RenderSettings.defaultReflectionMode;
            _prevReflectionTex = RenderSettings.customReflectionTexture;
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", 0f);
            RenderSettings.defaultReflectionMode = _prevReflectionMode;
            RenderSettings.customReflectionTexture = _prevReflectionTex;

            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();

            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            _created.Add(obj);
            return obj;
        }

        private static byte[] BuildSingleSplat(Vector3 pos, Vector3 scale, Color32 rgba)
        {
            using var ms = new MemoryStream(32);
            using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
            bw.Write(pos.x);
            bw.Write(pos.y);
            bw.Write(pos.z);
            bw.Write(scale.x);
            bw.Write(scale.y);
            bw.Write(scale.z);
            bw.Write(rgba.r);
            bw.Write(rgba.g);
            bw.Write(rgba.b);
            bw.Write(rgba.a);
            bw.Write((byte)255);
            bw.Write((byte)128);
            bw.Write((byte)128);
            bw.Write((byte)128);
            bw.Flush();
            return ms.ToArray();
        }

        [Test]
        public void StudioBridge_GaussianSplatRoomShaderCleanCaptureAndArkitMicroParity_PassAllContracts()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            Assert.That(Marshal.SizeOf<SplatGpuData>(), Is.EqualTo(64));
            Assert.That(MiyukiBackdropController.ParsePreset("Gaussian Splat Room"), Is.EqualTo(StudioBackdropPreset.GaussianSplatRoom));
            Assert.That(MiyukiBackdropController.NormalizePresetName("splat_stage"), Is.EqualTo("Gaussian Splat Room"));
            Assert.That(MiyukiBridgeSharedHelpers.ValidBackdropPresets.Count, Is.EqualTo(3));

            Shader splatShader = Shader.Find(GaussianSplatRenderer.ShaderName);
            Assert.That(splatShader, Is.Not.Null, "Studio project must resolve Miyuki/GaussianSplat shader.");
            Assert.That(splatShader.renderQueue, Is.EqualTo(2950));

            GaussianSplatAsset fallback = GaussianSplatParser.GenerateCozyAlcoveFallbackSplats(1600);
            Assert.That(fallback.Count, Is.EqualTo(1600));
            Assert.That(fallback.Bounds.min.y, Is.EqualTo(0f).Within(1e-4f));

            var mainCamGo = Track(new GameObject("StudioMainCam_R30D"));
            var mainCam = mainCamGo.AddComponent<Camera>();
            mainCam.cullingMask = -1;
            mainCam.clearFlags = CameraClearFlags.SolidColor;
            mainCam.backgroundColor = new Color(0.02f, 0.02f, 0.04f, 1f);
            mainCam.fieldOfView = 34f;
            mainCamGo.transform.position = new Vector3(0f, 1.30f, 2.80f);
            mainCamGo.transform.LookAt(new Vector3(0f, 1.20f, -1.70f));
            mainCamGo.tag = "MainCamera";
            var urpMain = mainCamGo.AddComponent<UniversalAdditionalCameraData>();
            urpMain.renderPostProcessing = true;

            var uiCamGo = Track(new GameObject("MiyukiUiOverlayCamera"));
            var uiCam = uiCamGo.AddComponent<Camera>();
            var urpUi = uiCamGo.AddComponent<UniversalAdditionalCameraData>();
            urpUi.renderType = CameraRenderType.Overlay;
            uiCam.enabled = true;
            urpMain.cameraStack.Add(uiCam);

            var keyLightGo = Track(new GameObject("StudioKeyLight_R30D"));
            var keyLight = keyLightGo.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            keyLight.intensity = 1.0f;

            var backdropGo = Track(new GameObject("StudioBackdrop_R30D"));
            var backdrop = backdropGo.AddComponent<MiyukiBackdropController>();

            var bridgeGo = Track(new GameObject("StudioBridge_R30D"));
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            typeof(MiyukiUnityBridge).GetField("mainCamera", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, mainCam);
            typeof(MiyukiUnityBridge).GetField("keyLight", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, keyLight);
            typeof(MiyukiUnityBridge).GetField("backdropController", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, backdrop);
            typeof(MiyukiUnityBridge).GetField("studioBackdrop", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, backdropGo);

            bridge.SetBackdropPreset("Gaussian Splat Room");
            Assert.That(bridge.CurrentBackdropPreset, Is.EqualTo("Gaussian Splat Room"));
            Assert.That(bridge.HasSplatLightingOverride, Is.True);
            Assert.That(backdrop.GaussianSplatRoomRoot, Is.Not.Null);
            Assert.That(backdrop.GaussianSplatRoomRoot.activeSelf, Is.True);

            // Live GPU render check on Studio URP
            byte[] studioRgb = bridge.CaptureCleanFrameBytes(128, 72, CleanCaptureBackgroundMode.Studio, encodePng: false);
            int nonBgPixels = 0;
            for (int i = 0; i < studioRgb.Length; i += 3)
            {
                if (studioRgb[i] > 25 || studioRgb[i + 1] > 25 || studioRgb[i + 2] > 35) nonBgPixels++;
            }
            Assert.That(nonBgPixels, Is.GreaterThan(128 * 72 / 5), $"Studio Gaussian splat room should visibly render on GPU (nonBgPixels={nonBgPixels}).");

            // ChromaGreen, ChromaBlue & TransparentAlpha parity checks
            byte[] green = bridge.CaptureCleanFrameBytes(64, 36, CleanCaptureBackgroundMode.ChromaGreen, encodePng: false);
            Assert.That(green[0], Is.LessThan(8));
            Assert.That(green[1], Is.GreaterThan(245));
            Assert.That(green[2], Is.LessThan(8));

            byte[] blue = bridge.CaptureCleanFrameBytes(64, 36, CleanCaptureBackgroundMode.ChromaBlue, encodePng: false);
            Assert.That(blue[0], Is.LessThan(8));
            Assert.That(blue[1], Is.LessThan(8));
            Assert.That(blue[2], Is.GreaterThan(245));

            byte[] rgba = bridge.CaptureCleanFrameBytes(64, 36, CleanCaptureBackgroundMode.TransparentAlpha, encodePng: false);
            Assert.That(rgba.Length, Is.EqualTo(64 * 36 * 4));
            Assert.That(rgba[3], Is.EqualTo(0));
            Assert.That(urpMain.renderPostProcessing, Is.True);
            Assert.That(uiCam.enabled, Is.True);
            Assert.That(backdrop.GaussianSplatRoomRoot.activeSelf, Is.True);

            // External .splat file load + exposure/scale + strict 3-preset TogglePreset lock
            string customSplat = Path.Combine(_tempDir, "studio_custom.splat");
            File.WriteAllBytes(customSplat, BuildSingleSplat(new Vector3(0f, 1.5f, -2.0f), new Vector3(0.2f, 0.2f, 0.2f), new Color32(240, 180, 90, 255)));
            Assert.That(bridge.LoadGaussianSplatRoom(customSplat), Is.True);
            Assert.That(backdrop.ActiveGaussianSplatRenderer.SplatCount, Is.EqualTo(1));
            bridge.SetSplatRoomExposure(1.35f);
            bridge.SetSplatRoomScale(1.15f);
            Assert.That(backdrop.SplatExposure, Is.EqualTo(1.35f).Within(1e-3f));
            Assert.That(backdrop.SplatScale, Is.EqualTo(1.15f).Within(1e-3f));

            backdrop.SetPreset("Cozy Study Desk");
            backdrop.TogglePreset();
            Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.AnimeRoom));
            backdrop.TogglePreset();
            Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.StudioStage));
            backdrop.TogglePreset();
            Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));

            // Hybrid VRM1/native + ARKit52 micro-expression parity check
            var mesh = Track(new Mesh { name = "StudioHybridArkitMesh" });
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2 };
            Vector3[] dv = new Vector3[3];
            mesh.AddBlendShapeFrame("happy", 100f, dv, null, null);
            mesh.AddBlendShapeFrame("aa", 100f, dv, null, null);
            mesh.AddBlendShapeFrame("blink", 100f, dv, null, null);
            for (int i = 0; i < Arkit52BlendShapeRemapper.MicroExpressionArkit52ShapeNames.Length; i++)
            {
                mesh.AddBlendShapeFrame(Arkit52BlendShapeRemapper.MicroExpressionArkit52ShapeNames[i], 100f, dv, null, null);
            }
            var smrGo = Track(new GameObject("StudioArkitSmr"));
            var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;

            var exprCtrl = new MiyukiFacialExpressionController();
            exprCtrl.InitializeEmotionWeights("neutral");
            exprCtrl.SetMicroExpression("sleepyHalfLid", 1.0f, null, smr, new[] { smr });
            Assert.That(exprCtrl.HasArkit52Fallback, Is.False);
            Assert.That(exprCtrl.DetectedArkit52Count, Is.EqualTo(12));
            Assert.That(smr.GetBlendShapeWeight(mesh.GetBlendShapeIndex("eyeBlinkLeft")), Is.GreaterThan(40f));
            Assert.That(smr.GetBlendShapeWeight(mesh.GetBlendShapeIndex("eyeSquintRight")), Is.GreaterThan(30f));
            exprCtrl.ClearMicroExpressions(null, smr, new[] { smr }, null, null);
            Assert.That(smr.GetBlendShapeWeight(mesh.GetBlendShapeIndex("eyeBlinkLeft")), Is.EqualTo(0f).Within(0.01f));
        }

        [Test]
        public void StudioSampleScene_GaussianSplatLinearColorCleanCapturesAndLightingProtection_Pass()
        {
            // 1. Linear color space fidelity & alpha-preservation check
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camGo = Track(new GameObject("StudioColorCam_R30D"));
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 1f);
            cam.allowHDR = false;
            cam.fieldOfView = 40f;
            camGo.transform.position = new Vector3(0f, 0f, 2.0f);
            camGo.transform.LookAt(Vector3.zero);
            var urp = camGo.AddComponent<UniversalAdditionalCameraData>();
            urp.renderPostProcessing = false;

            var rendGo = Track(new GameObject("StudioColorSplat_R30D"));
            var splatRend = rendGo.AddComponent<GaussianSplatRenderer>();
            Assert.That(GaussianSplatParser.TryParseSplatBytes(
                BuildSingleSplat(Vector3.zero, new Vector3(1.5f, 1.5f, 1.5f), new Color32(128, 128, 128, 255)),
                out GaussianSplatAsset grayAsset, out _), Is.True);
            splatRend.LoadSplats(grayAsset);

            var rt = new RenderTexture(64, 64, 24, RenderTextureFormat.ARGB32);
            rt.Create();
            try
            {
                cam.targetTexture = rt;
                RenderTexture.active = rt;
                cam.Render();
                var tex = Track(new Texture2D(64, 64, TextureFormat.RGBA32, false));
                tex.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
                tex.Apply();
                Color32 px = tex.GetPixel(32, 32);
                Assert.That(px.r, Is.InRange(122, 134));
                Assert.That(px.a, Is.EqualTo(255));
            }
            finally
            {
                cam.targetTexture = null;
                RenderTexture.active = null;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }

            // 2. Real Studio SampleScene clean capture weather/contact-shadow suppression & lighting guard
            EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity", OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var env = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            var camDir = UnityEngine.Object.FindAnyObjectByType<MiyukiCameraDirector>();
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(env, Is.Not.Null);
            Assert.That(backdrop, Is.Not.Null);

            bridge.ResolveReferences();
            backdrop.SetArHidden(false);
            bridge.SetBackdropPreset("Gaussian Splat Room");
            camDir?.SetView(CameraViewAngle.Standing, "full", immediate: true);
            bridge.SetEnvironmentPreset("Sunset Warm");
            bridge.SetPhotoLightingOverride(2.0f, 30f, 20f, 0.5f, Color.cyan, 0.5f);
            bridge.ClearPhotoLightingOverride();
            Assert.That(bridge.HasSplatLightingOverride, Is.True);
            Assert.That(bridge.IblProbeController.IsCustomCubemapActive, Is.True);

            bridge.SetBackdropPreset("Night Balcony");
            env.SetWeatherPreset(WeatherPreset.LightRain, immediate: true);
            env.SimulateWeatherForPreview(2.0f);
            camDir?.SetView(CameraViewAngle.Standing, "full", immediate: true);
            bridge.UpdateContactShadowsPublic();

            byte[] greenRgb = bridge.CaptureCleanFrameBytes(320, 180, CleanCaptureBackgroundMode.ChromaGreen, encodePng: false);
            int leaked = 0;
            for (int y = 4; y < 70; y++)
            {
                for (int x = 40; x < 110; x++)
                {
                    int off = (y * 320 + x) * 3;
                    if (greenRgb[off] > 8 || greenRgb[off + 1] < 245 || greenRgb[off + 2] > 8) leaked++;
                }
            }
            Assert.That(leaked, Is.EqualTo(0), "Studio ChromaGreen capture must suppress weather VFX cleanly.");
            Assert.That(env.IsWeatherCaptureHidden, Is.False);

            byte[] alphaPng = bridge.CaptureCleanFrameBytes(320, 180, CleanCaptureBackgroundMode.TransparentAlpha, encodePng: true);
            var alphaTex = Track(new Texture2D(2, 2, TextureFormat.RGBA32, false));
            Assert.That(alphaTex.LoadImage(alphaPng), Is.True);
            Color32[] pxAll = alphaTex.GetPixels32();
            int opaqueFg = 0;
            int transparentBg = 0;
            for (int i = 0; i < pxAll.Length; i++)
            {
                if (pxAll[i].a >= 250) opaqueFg++;
                else if (pxAll[i].a <= 2) transparentBg++;
            }
            Assert.That(opaqueFg, Is.GreaterThan(2500));
            Assert.That(transparentBg, Is.GreaterThan(40000));
        }

        [Test]
        public void Studio_Round4ComputeShadersAndStageLensFlareScoping_Verify()
        {
            Assert.That(Resources.Load<ComputeShader>(GaussianSplatRenderer.SortComputeResourcePath), Is.Not.Null);
            Assert.That(Resources.Load<ComputeShader>(MiyukiGpuWeatherController.ComputeResourcePath), Is.Not.Null);
            Assert.That(Shader.Find(MiyukiGpuWeatherController.ShaderName), Is.Not.Null);

            EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity", OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            var vol = UnityEngine.Object.FindAnyObjectByType<Volume>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(backdrop, Is.Not.Null);
            Assert.That(vol, Is.Not.Null);

            bridge.ResolveReferences();
            VolumeProfile prof = vol.sharedProfile != null ? vol.sharedProfile : vol.profile;
            Assert.That(prof, Is.Not.Null);

            // CozyStudyDesk default: ScreenSpaceLensFlare strictly OFF
            backdrop.SetArHidden(false);
            bridge.SetBackdropPreset("Cozy Study Desk");
            Assert.That(prof.TryGet<ScreenSpaceLensFlare>(out var flare), Is.True);
            Assert.That(flare.active, Is.False);
            Assert.That(flare.intensity.value, Is.EqualTo(0f).Within(1e-4f));

            // Night Balcony & Cafe Window: subtle ScreenSpaceLensFlare active in [0.14, 0.20]
            bridge.SetBackdropPreset("Night Balcony");
            Assert.That(flare.active, Is.True);
            Assert.That(flare.intensity.value, Is.InRange(0.14f, 0.20f));

            bridge.SetBackdropPreset("Cafe Window");
            Assert.That(flare.active, Is.True);
            Assert.That(flare.intensity.value, Is.InRange(0.14f, 0.20f));

            // Overlay / AR passthrough: ScreenSpaceLensFlare strictly OFF
            backdrop.SetArHidden(true);
            Assert.That(flare.active, Is.False);
            Assert.That(flare.intensity.value, Is.EqualTo(0f).Within(1e-4f));

            // Restore clean Studio Cozy Study Desk state
            backdrop.SetArHidden(false);
            bridge.SetBackdropPreset("Cozy Study Desk");
            Assert.That(flare.active, Is.False);
        }
    }
}
