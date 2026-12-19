using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopRelease30DPart1Tests
    {
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();
        private string _tempDir;
        private DefaultReflectionMode _prevReflectionMode;
        private Texture _prevReflectionTex;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiR30DTests_" + Guid.NewGuid().ToString("N"));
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

        private static byte[] BuildSyntheticSplatBytes(
            (Vector3 pos, Vector3 scale, Color32 rgba, byte rw, byte rx, byte ry, byte rz)[] records)
        {
            using var ms = new MemoryStream(records.Length * 32);
            using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
            for (int i = 0; i < records.Length; i++)
            {
                var r = records[i];
                bw.Write(r.pos.x);
                bw.Write(r.pos.y);
                bw.Write(r.pos.z);
                bw.Write(r.scale.x);
                bw.Write(r.scale.y);
                bw.Write(r.scale.z);
                bw.Write(r.rgba.r);
                bw.Write(r.rgba.g);
                bw.Write(r.rgba.b);
                bw.Write(r.rgba.a);
                bw.Write(r.rw);
                bw.Write(r.rx);
                bw.Write(r.ry);
                bw.Write(r.rz);
            }
            bw.Flush();
            return ms.ToArray();
        }

        private static byte[] BuildSyntheticPlyBytes(
            (Vector3 pos, Vector3 dc, float rawOpacity, Vector3 logScale, Quaternion rotWxyz)[] records)
        {
            var sb = new StringBuilder();
            sb.Append("ply\n");
            sb.Append("format binary_little_endian 1.0\n");
            sb.Append($"element vertex {records.Length}\n");
            sb.Append("property float x\n");
            sb.Append("property float y\n");
            sb.Append("property float z\n");
            sb.Append("property float f_dc_0\n");
            sb.Append("property float f_dc_1\n");
            sb.Append("property float f_dc_2\n");
            sb.Append("property float opacity\n");
            sb.Append("property float scale_0\n");
            sb.Append("property float scale_1\n");
            sb.Append("property float scale_2\n");
            sb.Append("property float rot_0\n");
            sb.Append("property float rot_1\n");
            sb.Append("property float rot_2\n");
            sb.Append("property float rot_3\n");
            sb.Append("end_header\n");

            byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
            using var ms = new MemoryStream(headerBytes.Length + records.Length * 56);
            ms.Write(headerBytes, 0, headerBytes.Length);
            using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
            for (int i = 0; i < records.Length; i++)
            {
                var r = records[i];
                bw.Write(r.pos.x);
                bw.Write(r.pos.y);
                bw.Write(r.pos.z);
                bw.Write(r.dc.x);
                bw.Write(r.dc.y);
                bw.Write(r.dc.z);
                bw.Write(r.rawOpacity);
                bw.Write(r.logScale.x);
                bw.Write(r.logScale.y);
                bw.Write(r.logScale.z);
                bw.Write(r.rotWxyz.w);
                bw.Write(r.rotWxyz.x);
                bw.Write(r.rotWxyz.y);
                bw.Write(r.rotWxyz.z);
            }
            bw.Flush();
            return ms.ToArray();
        }

        [Test]
        public void GaussianSplatParser_ParsesSplatPlyProceduralFallback_AndRejectsMalformedOrOversizedInputs()
        {
            Assert.That(Marshal.SizeOf<SplatGpuData>(), Is.EqualTo(SplatGpuData.StrideBytes));
            Assert.That(SplatGpuData.StrideBytes, Is.EqualTo(64));

            // 1. Standard Antimatter15 binary .splat (32 bytes/splat) with floor alignment + NaN scrubbing
            byte[] splatBytes = BuildSyntheticSplatBytes(new[]
            {
                (new Vector3(-1.0f, 2.0f, -2.0f), new Vector3(0.20f, 0.05f, 0.20f), new Color32(255, 60, 40, 240), (byte)255, (byte)128, (byte)128, (byte)128),
                (new Vector3(1.5f, 3.5f, -3.0f), new Vector3(0.15f, 0.30f, 0.15f), new Color32(40, 80, 255, 25), (byte)192, (byte)192, (byte)128, (byte)128),
                (new Vector3(float.NaN, 1.0f, -2.0f), new Vector3(0.1f, 0.1f, 0.1f), new Color32(255, 255, 255, 255), (byte)255, (byte)128, (byte)128, (byte)128)
            });
            string splatPath = Path.Combine(_tempDir, "test_room.splat");
            File.WriteAllBytes(splatPath, splatBytes);

            Assert.That(GaussianSplatParser.TryLoadFromFile(splatPath, out GaussianSplatAsset splatAsset, out string splatErr), Is.True, splatErr);
            Assert.That(splatAsset.Count, Is.EqualTo(2), "NaN splat must be scrubbed.");
            Assert.That(splatAsset.Bounds.min.y, Is.EqualTo(0f).Within(1e-4f), "Floor Y must be aligned to 0.");
            Assert.That(splatAsset.FloorShiftY, Is.EqualTo(-2.0f).Within(1e-4f));
            Assert.That(splatAsset.FloorMaxX, Is.GreaterThanOrEqualTo(splatAsset.FloorMinX));
            Assert.That(splatAsset.AmbientTint.r, Is.GreaterThan(splatAsset.AmbientTint.b + 0.4f), "High-opacity red splat must dominate opacity-weighted AmbientTint.");
            Assert.That(splatAsset.Splats[1].Rotation.magnitude, Is.EqualTo(1.0f).Within(1e-4f));

            // 2. Binary little-endian 3DGS .ply (exp scale, normalized rot, SH-DC color, sigmoid opacity)
            byte[] plyBytes = BuildSyntheticPlyBytes(new[]
            {
                (new Vector3(0f, 1.25f, -2.2f), new Vector3(1.5f, 0.6f, -0.8f), 2.5f, new Vector3(Mathf.Log(0.18f), Mathf.Log(0.22f), Mathf.Log(0.12f)), new Quaternion(0f, 0f, 0f, 1f)),
                (new Vector3(0.8f, 2.75f, -2.8f), new Vector3(-1.2f, -0.6f, 1.4f), -2.2f, new Vector3(Mathf.Log(0.25f), Mathf.Log(0.04f), Mathf.Log(0.25f)), new Quaternion(0f, 0.7071f, 0f, 0.7071f))
            });
            string plyPath = Path.Combine(_tempDir, "test_room.ply");
            File.WriteAllBytes(plyPath, plyBytes);

            Assert.That(GaussianSplatParser.TryLoadFromFile(plyPath, out GaussianSplatAsset plyAsset, out string plyErr), Is.True, plyErr);
            Assert.That(plyAsset.Count, Is.EqualTo(2));
            Assert.That(plyAsset.Bounds.min.y, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(plyAsset.Splats[0].Scale.x, Is.EqualTo(0.18f).Within(1e-3f));
            Assert.That(plyAsset.Splats[0].Scale.y, Is.EqualTo(0.22f).Within(1e-3f));
            Assert.That(plyAsset.Splats[0].Opacity, Is.EqualTo(1f / (1f + Mathf.Exp(-2.5f))).Within(1e-4f));
            float expectedR = Mathf.Clamp01(0.5f + GaussianSplatParser.ShC0 * 1.5f);
            Assert.That(plyAsset.Splats[0].Color.x, Is.EqualTo(expectedR).Within(1e-4f));
            Assert.That(plyAsset.Splats[1].Rotation.magnitude, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(plyAsset.AmbientTint.r, Is.GreaterThan(plyAsset.AmbientTint.b + 0.35f));

            // 3. Procedural Cozy Alcove fallback (deterministic, floor aligned, vertical alcove z <= -1.2)
            GaussianSplatAsset fbA = GaussianSplatParser.GenerateCozyAlcoveFallbackSplats(1600);
            GaussianSplatAsset fbB = GaussianSplatParser.GenerateCozyAlcoveFallbackSplats(1600);
            Assert.That(fbA.IsProceduralFallback, Is.True);
            Assert.That(fbA.Count, Is.EqualTo(1600));
            Assert.That(fbA.Bounds.min.y, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(fbA.Splats[0].Position, Is.EqualTo(fbB.Splats[0].Position));
            for (int i = 0; i < fbA.Count; i++)
            {
                SplatGpuData s = fbA.Splats[i];
                Assert.That(float.IsFinite(s.Position.x) && float.IsFinite(s.Position.y) && float.IsFinite(s.Position.z), Is.True);
                if (s.Position.y > 0.05f)
                {
                    Assert.That(s.Position.z, Is.LessThanOrEqualTo(-1.2f), $"Alcove backdrop splat {i} must remain behind z <= -1.2");
                }
            }

            // 4. Stride-decimation safety when > MaxSplatCount (250,000)
            int oversizedCount = GaussianSplatParser.MaxSplatCount + 128;
            byte[] hugeSplat = new byte[oversizedCount * 32];
            byte[] singleRec = BuildSyntheticSplatBytes(new[]
            {
                (new Vector3(0f, 0.5f, -2f), new Vector3(0.1f, 0.1f, 0.1f), new Color32(200, 180, 160, 255), (byte)255, (byte)128, (byte)128, (byte)128)
            });
            for (int i = 0; i < oversizedCount; i++)
            {
                Buffer.BlockCopy(singleRec, 0, hugeSplat, i * 32, 32);
            }
            Assert.That(GaussianSplatParser.TryParseSplatBytes(hugeSplat, out GaussianSplatAsset decimated, out string decErr), Is.True, decErr);
            Assert.That(decimated.DecimationStride, Is.EqualTo(2));
            Assert.That(decimated.Count, Is.LessThanOrEqualTo(GaussianSplatParser.MaxSplatCount));

            // 5. Malformed & unsupported inputs rejected cleanly
            Assert.That(GaussianSplatParser.TryParseSplatBytes(Array.Empty<byte>(), out _, out _), Is.False);
            Assert.That(GaussianSplatParser.TryParseSplatBytes(new byte[31], out _, out _), Is.False);
            Assert.That(GaussianSplatParser.TryParsePlyBytes(Encoding.ASCII.GetBytes("ply\nformat ascii 1.0\nelement vertex 1\nproperty float x\nend_header\n0\n"), out _, out _), Is.False);
            Assert.That(GaussianSplatParser.TryParsePlyBytes(Encoding.ASCII.GetBytes("ply\nformat binary_little_endian 1.0\nelement vertex 5\nproperty float x\nproperty float y\nproperty float z\nend_header\n"), out _, out _), Is.False);
            Assert.That(GaussianSplatParser.TryLoadFromFile(Path.Combine(_tempDir, "missing.splat"), out _, out _), Is.False);
        }

        [Test]
        public void GaussianSplatRoom_StageSwitchShaderRendererIblGuardAndThreePresetToggle_WorkEndToEnd()
        {
            // ParsePreset precedence: splat/gaussian BEFORE stage/room; NormalizePresetName exact string
            Assert.That(MiyukiBackdropController.ParsePreset("Gaussian Splat Room"), Is.EqualTo(StudioBackdropPreset.GaussianSplatRoom));
            Assert.That(MiyukiBackdropController.ParsePreset("gaussian_splat"), Is.EqualTo(StudioBackdropPreset.GaussianSplatRoom));
            Assert.That(MiyukiBackdropController.ParsePreset("splat_stage"), Is.EqualTo(StudioBackdropPreset.GaussianSplatRoom));
            Assert.That(MiyukiBackdropController.NormalizePresetName("gaussian_splat_room"), Is.EqualTo("Gaussian Splat Room"));
            Assert.That(MiyukiBridgeSharedHelpers.IsEnvironmentDirectorBackdrop("Gaussian Splat Room"), Is.True);
            Assert.That(MiyukiBridgeSharedHelpers.ValidBackdropPresets.Count, Is.EqualTo(3));

            // Shader resolution & render queue ordering (2950 < 2990 MiyukiContactShadow)
            Shader splatShader = Shader.Find(GaussianSplatRenderer.ShaderName);
            Shader contactShader = Shader.Find("JoyfulPascal/ContactShadow");
            Assert.That(splatShader, Is.Not.Null, "Miyuki/GaussianSplat shader must resolve via Shader.Find.");
            Assert.That(splatShader.renderQueue, Is.EqualTo(2950));
            if (contactShader != null)
            {
                Assert.That(splatShader.renderQueue, Is.LessThan(contactShader.renderQueue));
            }

            // Stage build, fallback splats, TogglePreset 3-preset lock, DanceStageMode & AR/Overlay hiding
            var backdropGo = Track(new GameObject("BackdropHost_R30D"));
            var backdrop = backdropGo.AddComponent<MiyukiBackdropController>();
            backdrop.SetPreset("Gaussian Splat Room");

            Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.GaussianSplatRoom));
            Assert.That(backdrop.ActivePresetId, Is.EqualTo("Gaussian Splat Room"));
            Assert.That(backdrop.GaussianSplatRoomRoot, Is.Not.Null);
            Assert.That(backdrop.GaussianSplatRoomRoot.activeSelf, Is.True);

            GaussianSplatRenderer renderer = backdrop.ActiveGaussianSplatRenderer;
            Assert.That(renderer, Is.Not.Null);
            Assert.That(renderer.SplatCount, Is.EqualTo(1600));
            Assert.That(renderer.HasGpuBuffers, Is.True);
            Assert.That(renderer.RuntimeMaterial, Is.Not.Null);

            // Exposure & scale + camera sort threshold check
            backdrop.SetSplatExposure(1.45f);
            backdrop.SetSplatScale(1.25f);
            Assert.That(renderer.Exposure, Is.EqualTo(1.45f).Within(1e-3f));
            Assert.That(renderer.SplatScale, Is.EqualTo(1.25f).Within(1e-3f));

            var sortCamGo = Track(new GameObject("SortTestCam"));
            var sortCam = sortCamGo.AddComponent<Camera>();
            sortCamGo.transform.position = new Vector3(0f, 1.3f, 2.8f);
            sortCamGo.transform.LookAt(new Vector3(0f, 1.2f, -1.6f));
            Assert.That(renderer.SortIfCameraMoved(sortCam), Is.True, "First sort should execute.");
            int countAfterFirst = renderer.SortExecutionCount;
            Assert.That(renderer.SortIfCameraMoved(sortCam), Is.False, "Stationary camera must skip re-sort.");
            Assert.That(renderer.SortExecutionCount, Is.EqualTo(countAfterFirst));
            sortCamGo.transform.position = new Vector3(0.5f, 1.3f, 2.4f);
            Assert.That(renderer.SortIfCameraMoved(sortCam), Is.True, "Moved camera past threshold must re-sort.");

            // AR / Overlay hide hides GaussianSplatRoomRoot cleanly
            backdrop.SetArHidden(true);
            Assert.That(backdrop.GaussianSplatRoomRoot.activeSelf, Is.False);
            backdrop.SetArHidden(false);
            Assert.That(backdrop.GaussianSplatRoomRoot.activeSelf, Is.True);

            // Strict 3-preset TogglePreset lock
            backdrop.SetPreset("Cozy Study Desk");
            Assert.That(backdrop.GaussianSplatRoomRoot.activeSelf, Is.False);
            backdrop.TogglePreset();
            Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.AnimeRoom));
            backdrop.TogglePreset();
            Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.StudioStage));
            backdrop.TogglePreset();
            Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.CozyStudyDesk));

            // DanceStageMode.GaussianSplatRoom + GroupFormationLibrary bounds
            backdrop.SetDanceStage(true, DanceStageMode.GaussianSplatRoom);
            Assert.That(backdrop.GaussianSplatRoomRoot.activeSelf, Is.True);
            backdrop.SetDanceStage(false, DanceStageMode.CozyRoomOpenFloor);
            Assert.That(backdrop.GaussianSplatRoomRoot.activeSelf, Is.False);

            GroupStageBounds bounds = GroupFormationLibrary.GetStageBounds(GroupStageBoundsPreset.GaussianSplatRoom);
            Assert.That(bounds.Width, Is.GreaterThanOrEqualTo(3.5f));
            Assert.That(bounds.Depth, Is.GreaterThanOrEqualTo(2.0f));
            Assert.That(GroupFormationLibrary.GetStageBounds(DanceStageMode.GaussianSplatRoom).MinZ, Is.EqualTo(bounds.MinZ));
            Assert.That(GroupFormationLibrary.GetStageBounds(StudioBackdropPreset.GaussianSplatRoom).MaxX, Is.EqualTo(bounds.MaxX));

            // EnvironmentDirector hides window weather particles on Gaussian Splat Room
            var envGo = Track(new GameObject("EnvDir_R30D"));
            var env = envGo.AddComponent<MiyukiEnvironmentDirector>();
            env.ConfigureReferences(null, backdrop, null, null, null, null, null, null, null);
            env.SetWeatherPreset("Light Rain", immediate: true);
            ParticleSystem rainPs = env.GetEmitter(WeatherPreset.LightRain);
            Assert.That(rainPs, Is.Not.Null);
            backdrop.SetPreset("Gaussian Splat Room");
            env.ApplyImmediate();
            Assert.That(rainPs.gameObject.activeSelf, Is.False, "Window weather particles must stay hidden on Gaussian Splat Room.");

            // IBL custom cubemap lock protects splat room cubemap from EnsureForWorkPeriod clobber
            var iblGo = Track(new GameObject("IblProbe_R30D"));
            var ibl = iblGo.AddComponent<MiyukiIblProbeController>();
            ibl.SetPbrIblActive(true, WorkPeriod.Night, "Studio Dark");
            ibl.ApplySplatRoomCubemap(new Color(0.95f, 0.25f, 0.15f, 1f), new Color(1.0f, 0.80f, 0.20f, 1f));
            Assert.That(ibl.IsCustomCubemapActive, Is.True);
            Color splatPixel = ibl.ActiveCubemap.GetPixel(CubemapFace.PositiveZ, 32, 32);
            ibl.EnsureForWorkPeriod(WorkPeriod.Noon, "Daylight Sun");
            Color afterWorkPeriodPixel = ibl.ActiveCubemap.GetPixel(CubemapFace.PositiveZ, 32, 32);
            Assert.That(afterWorkPeriodPixel, Is.EqualTo(splatPixel), "EnsureForWorkPeriod must NOT clobber active splat room cubemap.");
            ibl.ClearSplatRoomCubemap();
            Assert.That(ibl.IsCustomCubemapActive, Is.False);
            ibl.EnsureForWorkPeriod(WorkPeriod.Noon, "Daylight Sun");
            Color restoredNoonPixel = ibl.ActiveCubemap.GetPixel(CubemapFace.PositiveZ, 32, 32);
            Assert.That(restoredNoonPixel, Is.Not.EqualTo(splatPixel));
        }

        [Test]
        public void UnityBridge_GaussianSplatRenderChromaAndTransparentCleanCapture_RestoreAllCameraAndBackdropState()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var mainCamGo = Track(new GameObject("CleanCaptureMainCam_R30D"));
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

            var keyLightGo = Track(new GameObject("BridgeKeyLight_R30D"));
            var keyLight = keyLightGo.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            keyLight.intensity = 1.0f;

            var backdropGo = Track(new GameObject("BridgeBackdrop_R30D"));
            var backdrop = backdropGo.AddComponent<MiyukiBackdropController>();

            var bridgeGo = Track(new GameObject("BridgeHost_R30D"));
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            typeof(MiyukiUnityBridge).GetField("mainCamera", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, mainCam);
            typeof(MiyukiUnityBridge).GetField("keyLight", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, keyLight);
            typeof(MiyukiUnityBridge).GetField("backdropController", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, backdrop);
            typeof(MiyukiUnityBridge).GetField("studioBackdrop", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, backdropGo);

            bridge.SetBackdropPreset("Gaussian Splat Room");
            Assert.That(bridge.CurrentBackdropPreset, Is.EqualTo("Gaussian Splat Room"));
            Assert.That(bridge.HasSplatLightingOverride, Is.True);
            Assert.That(backdrop.GaussianSplatRoomRoot.activeSelf, Is.True);

            // 1. Live GPU render of procedural Cozy Alcove splats in Studio mode
            byte[] splatRgb = bridge.CaptureCleanFrameBytes(128, 72, CleanCaptureBackgroundMode.Studio, encodePng: false);
            Assert.That(splatRgb.Length, Is.EqualTo(128 * 72 * 3));
            int nonBgPixels = 0;
            int maxChannel = 0;
            for (int i = 0; i < splatRgb.Length; i += 3)
            {
                int r = splatRgb[i];
                int g = splatRgb[i + 1];
                int b = splatRgb[i + 2];
                if (r > maxChannel) maxChannel = r;
                if (g > maxChannel) maxChannel = g;
                if (b > maxChannel) maxChannel = b;
                if (r > 25 || g > 25 || b > 35) nonBgPixels++;
            }
            Assert.That(nonBgPixels, Is.GreaterThan(128 * 72 / 5), $"Gaussian splat room should visibly render on GPU (nonBgPixels={nonBgPixels}, maxChannel={maxChannel}).");

            // 2. ChromaGreen clean capture hides backdrop & disables post-processing/vignette
            byte[] greenRgb = bridge.CaptureCleanFrameBytes(64, 36, CleanCaptureBackgroundMode.ChromaGreen, encodePng: false);
            Assert.That(greenRgb.Length, Is.EqualTo(64 * 36 * 3));
            Assert.That(greenRgb[0], Is.LessThan(8), "ChromaGreen corner R must be ~0.");
            Assert.That(greenRgb[1], Is.GreaterThan(245), "ChromaGreen corner G must be ~255 without vignette darkening.");
            Assert.That(greenRgb[2], Is.LessThan(8), "ChromaGreen corner B must be ~0.");
            Assert.That(backdrop.IsArHidden, Is.False);
            Assert.That(backdrop.GaussianSplatRoomRoot.activeSelf, Is.True);

            // 3. ChromaBlue clean capture
            byte[] blueRgb = bridge.CaptureCleanFrameBytes(64, 36, CleanCaptureBackgroundMode.ChromaBlue, encodePng: false);
            Assert.That(blueRgb.Length, Is.EqualTo(64 * 36 * 3));
            Assert.That(blueRgb[0], Is.LessThan(8));
            Assert.That(blueRgb[1], Is.LessThan(8));
            Assert.That(blueRgb[2], Is.GreaterThan(245));

            // 4. TransparentAlpha clean capture (raw RGBA32 + PNG alpha preservation)
            byte[] rgba = bridge.CaptureCleanFrameBytes(64, 36, CleanCaptureBackgroundMode.TransparentAlpha, encodePng: false);
            Assert.That(rgba.Length, Is.EqualTo(64 * 36 * 4));
            Assert.That(rgba[3], Is.EqualTo(0), "TransparentAlpha empty background pixel alpha must be 0.");

            byte[] transparentPng = bridge.CaptureCleanFrameBytes(64, 36, CleanCaptureBackgroundMode.TransparentAlpha, encodePng: true);
            Assert.That(transparentPng.Length, Is.GreaterThan(32));
            Assert.That(transparentPng[0], Is.EqualTo(0x89));
            Assert.That(transparentPng[1], Is.EqualTo(0x50));
            var decoded = Track(new Texture2D(2, 2, TextureFormat.RGBA32, false));
            Assert.That(decoded.LoadImage(transparentPng), Is.True);
            Assert.That(decoded.GetPixel(0, 0).a, Is.LessThan(0.02f), "Encoded TransparentAlpha PNG must preserve alpha=0.");

            // Unconditional restoration checks
            Assert.That(mainCam.clearFlags, Is.EqualTo(CameraClearFlags.SolidColor));
            Assert.That(mainCam.backgroundColor.r, Is.EqualTo(0.02f).Within(1e-3f));
            Assert.That(urpMain.renderPostProcessing, Is.True);
            Assert.That((mainCam.cullingMask & (1 << 5)) != 0, Is.True);
            Assert.That(uiCam.enabled, Is.True);
            Assert.That(backdrop.GaussianSplatRoomRoot.activeSelf, Is.True);

            // 5. Bridge LoadGaussianSplatRoom from external .splat file + exposure/scale
            string tempSplat = Path.Combine(_tempDir, "bridge_custom.splat");
            File.WriteAllBytes(tempSplat, BuildSyntheticSplatBytes(new[]
            {
                (new Vector3(0f, 1.0f, -2.0f), new Vector3(0.25f, 0.25f, 0.25f), new Color32(120, 240, 180, 255), (byte)255, (byte)128, (byte)128, (byte)128)
            }));
            Assert.That(bridge.LoadGaussianSplatRoom(tempSplat), Is.True);
            Assert.That(backdrop.ActiveGaussianSplatRenderer.SplatCount, Is.EqualTo(1));
            bridge.SetSplatRoomExposure(1.6f);
            bridge.SetSplatRoomScale(0.9f);
            Assert.That(backdrop.SplatExposure, Is.EqualTo(1.6f).Within(1e-3f));
            Assert.That(backdrop.SplatScale, Is.EqualTo(0.9f).Within(1e-3f));

            // Switching away clears splat lighting override cleanly
            bridge.SetBackdropPreset("Studio Stage");
            Assert.That(bridge.HasSplatLightingOverride, Is.False);
            Assert.That(bridge.IblProbeController.IsCustomCubemapActive, Is.False);
        }

        [Test]
        public void Arkit52MicroExpressions_MapAcrossPureArkitAndHybridVrm1SemiRealisticAvatars()
        {
            // 1. Direct remapper evaluation for all 4 micro-expressions
            var weights = new Dictionary<string, float>(64, StringComparer.Ordinal);
            var micro = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "softCatSmile", 1.0f }
            };
            Arkit52BlendShapeRemapper.EvaluateCompositeArkit52Weights(null, null, 0f, 0f, 0f, 0f, 0f, 0f, 0f, micro, weights);
            Assert.That(weights["mouthSmileLeft"], Is.GreaterThan(0.35f));
            Assert.That(weights["mouthSmileRight"], Is.GreaterThan(0.35f));
            Assert.That(weights["cheekSquintLeft"], Is.GreaterThan(0.20f));
            Assert.That(weights["cheekSquintRight"], Is.GreaterThan(0.20f));

            micro.Clear();
            micro["sleepyHalfLid"] = 1.0f;
            Arkit52BlendShapeRemapper.EvaluateCompositeArkit52Weights(null, null, 0f, 0f, 0f, 0f, 0f, 0f, 0f, micro, weights);
            Assert.That(weights["eyeBlinkLeft"], Is.GreaterThan(0.40f));
            Assert.That(weights["eyeBlinkRight"], Is.GreaterThan(0.40f));
            Assert.That(weights["eyeSquintLeft"], Is.GreaterThan(0.30f));
            Assert.That(weights["eyeSquintRight"], Is.GreaterThan(0.30f));

            micro.Clear();
            micro["curiousPout"] = 1.0f;
            Arkit52BlendShapeRemapper.EvaluateCompositeArkit52Weights(null, null, 0f, 0f, 0f, 0f, 0f, 0f, 0f, micro, weights);
            Assert.That(weights["mouthPucker"], Is.GreaterThan(0.60f));
            Assert.That(weights["mouthFunnel"], Is.GreaterThan(0.20f));
            Assert.That(weights["browInnerUp"], Is.GreaterThan(0.30f));

            micro.Clear();
            micro["yawnOpen"] = 1.0f;
            Arkit52BlendShapeRemapper.EvaluateCompositeArkit52Weights(null, null, 0f, 0f, 0f, 0f, 0f, 0f, 0f, micro, weights);
            Assert.That(weights["jawOpen"], Is.GreaterThan(0.75f));
            Assert.That(weights["mouthFunnel"], Is.GreaterThan(0.35f));
            Assert.That(weights["eyeBlinkLeft"], Is.GreaterThan(0.40f));
            Assert.That(weights["eyeBlinkRight"], Is.GreaterThan(0.40f));

            // 2. Pure-ARKit52 avatar controller flow (SetMicroExpression, StepMicroAndDrapeExpressions, ApplyDanceFacialWeights)
            Mesh pureMesh = BuildArkitTestMesh("PureArkitMicroMesh", includeNativeBasicShapes: false);
            var pureGo = Track(new GameObject("PureArkitHost"));
            var pureSmr = pureGo.AddComponent<SkinnedMeshRenderer>();
            pureSmr.sharedMesh = pureMesh;

            var pureCtrl = new MiyukiFacialExpressionController();
            pureCtrl.InitializeEmotionWeights("neutral");
            pureCtrl.SetMicroExpression("curiousPout", 0.9f, null, pureSmr, new[] { pureSmr });
            Assert.That(pureCtrl.HasArkit52Fallback, Is.True);
            Assert.That(pureSmr.GetBlendShapeWeight(pureMesh.GetBlendShapeIndex("mouthPucker")), Is.GreaterThan(55f));
            Assert.That(pureSmr.GetBlendShapeWeight(pureMesh.GetBlendShapeIndex("browInnerUp")), Is.GreaterThan(30f));

            pureCtrl.StepMicroAndDrapeExpressions(false, headpatDynamicsWeight: 0.9f, null, pureSmr, new[] { pureSmr });
            Assert.That(pureSmr.GetBlendShapeWeight(pureMesh.GetBlendShapeIndex("eyeBlinkLeft")), Is.GreaterThan(15f));
            Assert.That(pureSmr.GetBlendShapeWeight(pureMesh.GetBlendShapeIndex("eyeSquintLeft")), Is.GreaterThan(10f));

            pureCtrl.ApplyDanceFacialWeights(
                new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "softCatSmile", 0.8f }, { "yawnOpen", 0.7f } },
                null, pureSmr, new[] { pureSmr });
            Assert.That(pureSmr.GetBlendShapeWeight(pureMesh.GetBlendShapeIndex("mouthSmileLeft")), Is.GreaterThan(25f));
            Assert.That(pureSmr.GetBlendShapeWeight(pureMesh.GetBlendShapeIndex("jawOpen")), Is.GreaterThan(50f));

            // 3. Hybrid VRM1/native + ARKit52 SemiRealisticPBR avatar (has native happy/aa/blink, lacks Miyuki custom shapes)
            Mesh hybridMesh = BuildArkitTestMesh("HybridVrmArkitMesh", includeNativeBasicShapes: true);
            var hybridGo = Track(new GameObject("HybridArkitHost"));
            var hybridSmr = hybridGo.AddComponent<SkinnedMeshRenderer>();
            hybridSmr.sharedMesh = hybridMesh;

            var hybridCtrl = new MiyukiFacialExpressionController();
            hybridCtrl.InitializeEmotionWeights("neutral");
            hybridCtrl.SetMicroExpression("softCatSmile", 1.0f, null, hybridSmr, new[] { hybridSmr });
            Assert.That(hybridCtrl.HasArkit52Fallback, Is.False, "Hybrid avatar with native happy/aa/blink must NOT enter full ARKit fallback.");
            Assert.That(hybridCtrl.DetectedArkit52Count, Is.EqualTo(12));
            Assert.That(hybridSmr.GetBlendShapeWeight(hybridMesh.GetBlendShapeIndex("mouthSmileLeft")), Is.GreaterThan(35f));
            Assert.That(hybridSmr.GetBlendShapeWeight(hybridMesh.GetBlendShapeIndex("cheekSquintRight")), Is.GreaterThan(20f));

            hybridCtrl.SetMicroExpression("yawnOpen", 0.8f, null, hybridSmr, new[] { hybridSmr });
            Assert.That(hybridSmr.GetBlendShapeWeight(hybridMesh.GetBlendShapeIndex("jawOpen")), Is.GreaterThan(60f));

            hybridCtrl.ClearMicroExpressions(null, hybridSmr, new[] { hybridSmr }, null, null);
            Assert.That(hybridSmr.GetBlendShapeWeight(hybridMesh.GetBlendShapeIndex("mouthSmileLeft")), Is.EqualTo(0f).Within(0.01f));
            Assert.That(hybridSmr.GetBlendShapeWeight(hybridMesh.GetBlendShapeIndex("jawOpen")), Is.EqualTo(0f).Within(0.01f));

            // Dance facial weights on hybrid avatar also drive missing custom micro-expressions via ARKit52
            hybridCtrl.ApplyDanceFacialWeights(
                new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "curiousPout", 0.85f } },
                null, hybridSmr, new[] { hybridSmr });
            Assert.That(hybridSmr.GetBlendShapeWeight(hybridMesh.GetBlendShapeIndex("mouthPucker")), Is.GreaterThan(50f));
        }

        private Mesh BuildArkitTestMesh(string meshName, bool includeNativeBasicShapes)
        {
            var mesh = Track(new Mesh { name = meshName });
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2 };
            Vector3[] dv = new Vector3[3];
            if (includeNativeBasicShapes)
            {
                mesh.AddBlendShapeFrame("happy", 100f, dv, null, null);
                mesh.AddBlendShapeFrame("aa", 100f, dv, null, null);
                mesh.AddBlendShapeFrame("blink", 100f, dv, null, null);
            }
            for (int i = 0; i < Arkit52BlendShapeRemapper.MicroExpressionArkit52ShapeNames.Length; i++)
            {
                mesh.AddBlendShapeFrame(Arkit52BlendShapeRemapper.MicroExpressionArkit52ShapeNames[i], 100f, dv, null, null);
            }
            return mesh;
        }

        [Test]
        public void GaussianSplatShaderAndParser_LinearColorAccuracyAlphaPreservationAndPlyEdgeCases_Pass()
        {
            // 1. Linear color space fidelity: sRGB (128,128,128,255) splat renders at ~128 (NOT washed-out ~188)
            //    and preserves opaque framebuffer alpha (no alpha holes from Blend SrcAlpha OneMinusSrcAlpha)
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camGo = Track(new GameObject("ColorAccuracyCam_R30D"));
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 1f);
            cam.allowHDR = false;
            cam.fieldOfView = 40f;
            camGo.transform.position = new Vector3(0f, 0f, 2.0f);
            camGo.transform.LookAt(Vector3.zero);
            var urp = camGo.AddComponent<UniversalAdditionalCameraData>();
            urp.renderPostProcessing = false;

            var rendGo = Track(new GameObject("ColorAccuracySplat_R30D"));
            var splatRend = rendGo.AddComponent<GaussianSplatRenderer>();
            byte[] grayBytes = BuildSyntheticSplatBytes(new[]
            {
                (new Vector3(0f, 0f, 0f), new Vector3(1.5f, 1.5f, 1.5f), new Color32(128, 128, 128, 255), (byte)255, (byte)128, (byte)128, (byte)128),
                (new Vector3(0f, 0f, 0.1f), new Vector3(1.5f, 1.5f, 1.5f), new Color32(128, 128, 128, 128), (byte)255, (byte)128, (byte)128, (byte)128)
            });
            Assert.That(GaussianSplatParser.TryParseSplatBytes(grayBytes, out GaussianSplatAsset grayAsset, out _), Is.True);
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
                Color32 centerPx = tex.GetPixel(32, 32);
                Assert.That(centerPx.r, Is.InRange(122, 134), $"Mid-gray sRGB splat must not wash out in Linear space (got {centerPx.r}).");
                Assert.That(centerPx.g, Is.InRange(122, 134));
                Assert.That(centerPx.b, Is.InRange(122, 134));
                Assert.That(centerPx.a, Is.EqualTo(255), "Semi-transparent splat over opaque target must preserve framebuffer alpha=255.");
            }
            finally
            {
                cam.targetTexture = null;
                RenderTexture.active = null;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }

            // 2. .ply with comment containing "end_header" parses cleanly
            string plyWithComment =
                "ply\n" +
                "format binary_little_endian 1.0\n" +
                "comment note about end_header handling\n" +
                "element vertex 1\n" +
                "property float x\nproperty float y\nproperty float z\n" +
                "end_header\n";
            using (var ms = new MemoryStream())
            {
                byte[] hdr = Encoding.ASCII.GetBytes(plyWithComment);
                ms.Write(hdr, 0, hdr.Length);
                using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
                {
                    bw.Write(0f); bw.Write(1.2f); bw.Write(-2f);
                }
                Assert.That(GaussianSplatParser.TryParsePlyBytes(ms.ToArray(), out GaussianSplatAsset commentAsset, out string err), Is.True, err);
                Assert.That(commentAsset.Count, Is.EqualTo(1));
            }

            // 3. .ply with ushort RGB scales by 65535 (not 255)
            string plyUshortRgb =
                "ply\nformat binary_little_endian 1.0\nelement vertex 1\n" +
                "property float x\nproperty float y\nproperty float z\n" +
                "property ushort red\nproperty ushort green\nproperty ushort blue\n" +
                "end_header\n";
            using (var ms = new MemoryStream())
            {
                byte[] hdr = Encoding.ASCII.GetBytes(plyUshortRgb);
                ms.Write(hdr, 0, hdr.Length);
                using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
                {
                    bw.Write(0f); bw.Write(1f); bw.Write(-2f);
                    bw.Write((ushort)32768); bw.Write((ushort)16384); bw.Write((ushort)0);
                }
                Assert.That(GaussianSplatParser.TryParsePlyBytes(ms.ToArray(), out GaussianSplatAsset ushortAsset, out string err), Is.True, err);
                Assert.That(ushortAsset.Splats[0].Color.x, Is.EqualTo(32768f / 65535f).Within(1e-3f));
                Assert.That(ushortAsset.Splats[0].Color.y, Is.EqualTo(16384f / 65535f).Within(1e-3f));
                Assert.That(ushortAsset.Splats[0].Color.z, Is.EqualTo(0f).Within(1e-3f));
            }

            // 4. .ply with preceding non-vertex element skips preceding bytes accurately + handles f_rest extra props & non-standard order
            var sb = new StringBuilder();
            sb.Append("ply\nformat binary_little_endian 1.0\n");
            sb.Append("element camera 1\nproperty float fov\nproperty int width\n");
            sb.Append("element vertex 2\n");
            sb.Append("property float z\nproperty float y\nproperty float x\n");
            sb.Append("property float f_rest_0\nproperty float f_rest_1\n");
            sb.Append("property float opacity\n");
            sb.Append("property float f_dc_2\nproperty float f_dc_1\nproperty float f_dc_0\n");
            sb.Append("end_header\n");
            using (var ms = new MemoryStream())
            {
                byte[] hdr = Encoding.ASCII.GetBytes(sb.ToString());
                ms.Write(hdr, 0, hdr.Length);
                using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
                {
                    // Preceding camera element (8 bytes)
                    bw.Write(45.0f); bw.Write(1920);
                    // Vertex 0: z=-2.5, y=1.0, x=-0.5
                    bw.Write(-2.5f); bw.Write(1.0f); bw.Write(-0.5f);
                    bw.Write(0.1f); bw.Write(-0.2f);
                    bw.Write(2.0f);
                    bw.Write(-0.5f); bw.Write(0.2f); bw.Write(1.2f);
                    // Vertex 1: z=-3.0, y=2.5, x=0.75
                    bw.Write(-3.0f); bw.Write(2.5f); bw.Write(0.75f);
                    bw.Write(0.0f); bw.Write(0.0f);
                    bw.Write(1.5f);
                    bw.Write(0.8f); bw.Write(0.0f); bw.Write(-0.4f);
                }
                Assert.That(GaussianSplatParser.TryParsePlyBytes(ms.ToArray(), out GaussianSplatAsset multiElAsset, out string err), Is.True, err);
                Assert.That(multiElAsset.Count, Is.EqualTo(2));
                Assert.That(multiElAsset.Splats[0].Position.x, Is.EqualTo(-0.5f).Within(1e-4f));
                Assert.That(multiElAsset.Splats[0].Position.z, Is.EqualTo(-2.5f).Within(1e-4f));
                Assert.That(multiElAsset.Splats[1].Position.x, Is.EqualTo(0.75f).Within(1e-4f));
                Assert.That(multiElAsset.Splats[1].Position.y, Is.EqualTo(1.5f).Within(1e-4f));
            }

            // 5. Case-insensitive micro-expression dictionary lookup in ARKit 52 remapper
            var caseSensitiveDict = new Dictionary<string, float>(StringComparer.Ordinal)
            {
                { "SoftCatSmile", 0.8f },
                { "YAWNOPEN", 0.6f }
            };
            var outW = new Dictionary<string, float>(16, StringComparer.Ordinal);
            Arkit52BlendShapeRemapper.EvaluateMicroExpressionArkit52Weights(caseSensitiveDict, outW);
            Assert.That(outW["mouthSmileLeft"], Is.GreaterThan(0.30f));
            Assert.That(outW["jawOpen"], Is.GreaterThan(0.45f));

            // 6. NaN sanitization in MiyukiIblProbeController.ApplySplatRoomCubemap
            var iblGo = Track(new GameObject("IblNanGuard_R30D"));
            var ibl = iblGo.AddComponent<MiyukiIblProbeController>();
            ibl.ApplySplatRoomCubemap(new Color(float.NaN, float.PositiveInfinity, 0.5f, 1f), new Color(1f, float.NaN, 0.2f, 1f));
            Color px = ibl.ActiveCubemap.GetPixel(CubemapFace.PositiveZ, 32, 32);
            Assert.That(float.IsFinite(px.r) && float.IsFinite(px.g) && float.IsFinite(px.b), Is.True);
        }

        [Test]
        public void DesktopCompanionScene_GaussianSplatRoomCleanCapturesSuppressWeatherAndContactShadows_AndGuardLighting()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/DesktopCompanion.unity", OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var env = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
            var camDir = UnityEngine.Object.FindAnyObjectByType<MiyukiCameraDirector>();
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            var activity = UnityEngine.Object.FindAnyObjectByType<MiyukiActivityController>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(env, Is.Not.Null);
            Assert.That(backdrop, Is.Not.Null);

            bridge.ResolveReferences();
            backdrop.SetArHidden(false);
            activity.PreviewActivityAtTime(MiyukiActivityState.GreetingWave, 2.5f);

            // 1. Gaussian Splat Room render + lighting protection across EnvironmentPreset & PhotoLightingOverride clear
            bridge.SetBackdropPreset("Gaussian Splat Room");
            camDir.SetView(CameraViewAngle.Standing, "full", immediate: true);
            bridge.UpdateContactShadowsPublic();

            Assert.That(bridge.HasSplatLightingOverride, Is.True);
            Assert.That(bridge.IblProbeController.IsCustomCubemapActive, Is.True);
            bridge.SetEnvironmentPreset("Sunset Warm");
            Assert.That(bridge.IblProbeController.IsCustomCubemapActive, Is.True);
            bridge.SetPhotoLightingOverride(2.0f, 30f, 20f, 0.5f, Color.cyan, 0.5f);
            bridge.ClearPhotoLightingOverride();
            Assert.That(bridge.HasSplatLightingOverride, Is.True);
            Assert.That(bridge.IblProbeController.IsCustomCubemapActive, Is.True);

            byte[] splatStudioPng = bridge.CaptureCleanFrameBytes(320, 180, CleanCaptureBackgroundMode.Studio, encodePng: true);
            var splatTex = Track(new Texture2D(2, 2, TextureFormat.RGBA32, false));
            Assert.That(splatTex.LoadImage(splatStudioPng), Is.True);
            Assert.That(splatTex.GetPixel(20, 160).a, Is.GreaterThan(0.98f), "Studio splat room PNG must not have alpha holes.");

            // 2. ChromaGreen & TransparentAlpha with active LightRain + active ContactShadows must suppress BOTH cleanly
            bridge.SetBackdropPreset("Night Balcony");
            env.SetWeatherPreset(WeatherPreset.LightRain, immediate: true);
            env.SimulateWeatherForPreview(2.0f);
            camDir.SetView(CameraViewAngle.Standing, "full", immediate: true);
            bridge.UpdateContactShadowsPublic();

            var csField = typeof(MiyukiUnityBridge).GetField("contactShadow", BindingFlags.Instance | BindingFlags.NonPublic);
            var cs = csField?.GetValue(bridge) as MiyukiContactShadow;
            Assert.That(cs, Is.Not.Null);
            Assert.That(cs.AreShadowsVisible, Is.True);
            Assert.That(env.GetEmitter(WeatherPreset.LightRain).gameObject.activeSelf, Is.True);

            // ChromaGreen: upper-left/upper-right corners & floor under feet gap must be pure (0,255,0) with zero rain streaks or foot shadow blobs
            byte[] greenRgb = bridge.CaptureCleanFrameBytes(320, 180, CleanCaptureBackgroundMode.ChromaGreen, encodePng: false);
            int leakedRainPixels = 0;
            // Sample upper sky bands left (x: 40..110) and right (x: 210..280) of Miyuki's raised hand/head where rain falls
            for (int y = 4; y < 70; y++)
            {
                for (int x = 40; x < 110; x++)
                {
                    int off = (y * 320 + x) * 3;
                    if (greenRgb[off] > 8 || greenRgb[off + 1] < 245 || greenRgb[off + 2] > 8) leakedRainPixels++;
                }
                for (int x = 210; x < 280; x++)
                {
                    int off = (y * 320 + x) * 3;
                    if (greenRgb[off] > 8 || greenRgb[off + 1] < 245 || greenRgb[off + 2] > 8) leakedRainPixels++;
                }
            }
            Assert.That(leakedRainPixels, Is.EqualTo(0), "Weather particles must not leak into ChromaGreen clean capture.");

            // TransparentAlpha with real opaque Miyuki in-frame: foreground opaque pixels (alpha==255), pure empty bg (alpha==0), zero rain leak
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
            Assert.That(opaqueFg, Is.GreaterThan(2500), "Opaque Miyuki foreground must preserve alpha=255 in TransparentAlpha capture.");
            Assert.That(transparentBg, Is.GreaterThan(40000), "Background must have alpha=0 in TransparentAlpha capture.");
            // Verify zero rain alpha leaks in upper side bands (note Texture2D y=0 is bottom, so top is y=110..176)
            int leakedAlphaRain = 0;
            for (int y = 110; y < 176; y++)
            {
                for (int x = 40; x < 110; x++)
                {
                    if (alphaTex.GetPixel(x, y).a > 0.01f) leakedAlphaRain++;
                }
                for (int x = 210; x < 280; x++)
                {
                    if (alphaTex.GetPixel(x, y).a > 0.01f) leakedAlphaRain++;
                }
            }
            Assert.That(leakedAlphaRain, Is.EqualTo(0), "Weather particles must not leak alpha into TransparentAlpha capture.");

            // State unconditionally restored after capture
            Assert.That(cs.IsCaptureHidden, Is.False);
            Assert.That(cs.AreShadowsVisible, Is.True);
            Assert.That(env.IsWeatherCaptureHidden, Is.False);
            Assert.That(env.GetEmitter(WeatherPreset.LightRain).gameObject.activeSelf, Is.True);
            Assert.That(env.GetEmitter(WeatherPreset.LightRain).GetComponent<ParticleSystemRenderer>().enabled, Is.True);
        }

        [Test]
        public void GaussianSplat_Round4GpuRadixSortZeroInversionsFrustumCullAndFp16ShL1_Verify()
        {
            Assert.That(Marshal.SizeOf<SplatGpuData>(), Is.EqualTo(SplatGpuData.StrideBytes));
            Assert.That(Marshal.SizeOf<SplatShL1Packed>(), Is.EqualTo(SplatShL1Packed.StrideBytes));
            Assert.That(Resources.Load<ComputeShader>(GaussianSplatRenderer.SortComputeResourcePath), Is.Not.Null,
                "MiyukiGaussianSplatSort.compute must load via Resources.Load.");

            // 1. Parse synthetic 3DGS .ply with L1 (9 f_rest) AND L3 (45 f_rest) channel-major layouts
            foreach (int restCount in new[] { 9, 45 })
            {
                int chStride = restCount / 3;
                var headerSb = new StringBuilder();
                headerSb.Append("ply\nformat binary_little_endian 1.0\nelement vertex 2\n");
                headerSb.Append("property float x\nproperty float y\nproperty float z\n");
                headerSb.Append("property float f_dc_0\nproperty float f_dc_1\nproperty float f_dc_2\n");
                for (int k = 0; k < restCount; k++) headerSb.Append($"property float f_rest_{k}\n");
                headerSb.Append("property float opacity\n");
                headerSb.Append("property float scale_0\nproperty float scale_1\nproperty float scale_2\n");
                headerSb.Append("property float rot_0\nproperty float rot_1\nproperty float rot_2\nproperty float rot_3\n");
                headerSb.Append("end_header\n");

                using var ms = new MemoryStream();
                byte[] hdrBytes = Encoding.ASCII.GetBytes(headerSb.ToString());
                ms.Write(hdrBytes, 0, hdrBytes.Length);
                using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
                {
                    for (int v = 0; v < 2; v++)
                    {
                        bw.Write(v == 0 ? 0.0f : 1.0f); bw.Write(0.5f); bw.Write(-2.0f);
                        bw.Write(0.1f); bw.Write(0.2f); bw.Write(0.3f);
                        for (int k = 0; k < restCount; k++)
                        {
                            float val = 0f;
                            if (k == 0) val = 0.25f;
                            else if (k == 1) val = -0.35f;
                            else if (k == 2) val = 0.45f;
                            else if (k == chStride + 0) val = -0.15f;
                            else if (k == chStride + 1) val = 0.55f;
                            else if (k == chStride + 2) val = -0.25f;
                            else if (k == 2 * chStride + 0) val = 0.30f;
                            else if (k == 2 * chStride + 1) val = -0.40f;
                            else if (k == 2 * chStride + 2) val = 0.60f;
                            bw.Write(val);
                        }
                        bw.Write(2.0f); // opacity logit
                        bw.Write(-2.5f); bw.Write(-2.5f); bw.Write(-2.5f);
                        bw.Write(1f); bw.Write(0f); bw.Write(0f); bw.Write(0f);
                    }
                }

                Assert.That(GaussianSplatParser.TryParsePlyBytes(ms.ToArray(), out GaussianSplatAsset parsed, out string err, $"sh_l1_{restCount}"), Is.True, err);
                Assert.That(parsed.HasShL1, Is.True, $"Expected HasShL1=true for restCount={restCount}.");
                parsed.ShL1[0].Unpack(out float r0, out float r1, out float r2, out float g0, out float g1, out float g2, out float b0, out float b1, out float b2);
                Assert.That(r0, Is.EqualTo(0.25f).Within(0.01f));
                Assert.That(r1, Is.EqualTo(-0.35f).Within(0.01f));
                Assert.That(r2, Is.EqualTo(0.45f).Within(0.01f));
                Assert.That(g0, Is.EqualTo(-0.15f).Within(0.01f));
                Assert.That(g1, Is.EqualTo(0.55f).Within(0.01f));
                Assert.That(g2, Is.EqualTo(-0.25f).Within(0.01f));
                Assert.That(b0, Is.EqualTo(0.30f).Within(0.01f));
                Assert.That(b1, Is.EqualTo(-0.40f).Within(0.01f));
                Assert.That(b2, Is.EqualTo(0.60f).Within(0.01f));
            }

            // 2. GPU 4-pass 8-bit Device Radix Sort on 10,000 splats: 0 inversions vs depth + frustum culling
            if (!SystemInfo.supportsComputeShaders) return;
            const int n = 10_000;
            var rng = new System.Random(4042026);
            var splats = new SplatGpuData[n];
            for (int i = 0; i < n; i++)
            {
                // Place half in front of camera (z in [1..18]) and half behind (z in [-15..-1])
                float z = (i % 2 == 0) ? (1.0f + (float)rng.NextDouble() * 17.0f) : (-1.0f - (float)rng.NextDouble() * 14.0f);
                splats[i] = new SplatGpuData
                {
                    Position = new Vector3(((float)rng.NextDouble() - 0.5f) * 3.0f, ((float)rng.NextDouble() - 0.5f) * 2.0f, z),
                    Opacity = 0.85f,
                    Scale = new Vector3(0.04f, 0.04f, 0.04f),
                    Rotation = new Vector4(0f, 0f, 0f, 1f),
                    Color = new Vector4(0.8f, 0.7f, 0.9f, 0.85f)
                };
            }
            var asset = new GaussianSplatAsset
            {
                SourceName = "RadixTest10k",
                Splats = splats,
                Bounds = new Bounds(Vector3.zero, new Vector3(10f, 10f, 40f))
            };

            var hostGo = Track(new GameObject("RadixSortRendererHost"));
            var renderer = hostGo.AddComponent<GaussianSplatRenderer>();
            Assert.That(renderer.LoadSplats(asset), Is.True);
            Assert.That(renderer.IsGpuSortReady, Is.True);

            var camGo = Track(new GameObject("RadixSortCam"));
            var cam = camGo.AddComponent<Camera>();
            cam.transform.position = Vector3.zero;
            cam.transform.rotation = Quaternion.identity; // forward = +Z
            cam.nearClipPlane = 0.2f;
            cam.farClipPlane = 40f;
            cam.fieldOfView = 60f;

            // Unculled sort of all 10,000 splats (including positive AND negative depths)
            Assert.That(renderer.DispatchGpuSort(cam, enableFrustumCull: false), Is.True);
            var gpuIndices = new uint[n];
            Assert.That(renderer.TryReadbackGpuSortIndices(gpuIndices, out int visibleAll), Is.True);
            Assert.That(visibleAll, Is.EqualTo(n));

            int inversions = 0;
            float prevDepth = float.PositiveInfinity;
            var seen = new bool[n];
            for (int i = 0; i < n; i++)
            {
                uint idx = gpuIndices[i];
                Assert.That(idx, Is.LessThan((uint)n));
                Assert.That(seen[idx], Is.False, $"Duplicate index {idx} at sorted position {i}.");
                seen[idx] = true;
                float depth = splats[idx].Position.z;
                if (depth > prevDepth + 1e-4f) inversions++;
                prevDepth = depth;
            }
            Assert.That(inversions, Is.EqualTo(0), "GPU 4-pass Radix Sort must produce zero depth inversions on 10K splats.");

            // Frustum-culled sort must cull splats behind the camera
            Assert.That(renderer.DispatchGpuSort(cam, enableFrustumCull: true), Is.True);
            Assert.That(renderer.TryReadbackGpuSortIndices(gpuIndices, out int visibleCulled), Is.True);
            Assert.That(visibleCulled, Is.GreaterThan(100).And.LessThan(n / 2 + 200),
                $"Expected off-frustum/behind-camera splats to be culled (visible={visibleCulled} / {n}).");
        }

        [Test]
        public void GpuWeather_Round4ComputeDeterministicStepAndBounds_Verify()
        {
            Assert.That(Resources.Load<ComputeShader>(MiyukiGpuWeatherController.ComputeResourcePath), Is.Not.Null,
                "MiyukiGpuWeather.compute must load via Resources.Load.");
            Assert.That(Shader.Find(MiyukiGpuWeatherController.ShaderName), Is.Not.Null,
                "Miyuki/GpuWeatherParticle shader must be discoverable via Shader.Find.");

            if (!SystemInfo.supportsComputeShaders) return;

            var hostGo = Track(new GameObject("GpuWeatherTestHost"));
            var ctrl = hostGo.AddComponent<MiyukiGpuWeatherController>();
            var atlas = Track(new Texture2D(16, 16, TextureFormat.RGBA32, false));
            Assert.That(ctrl.Initialize(atlas, hostGo.transform, MiyukiGpuWeatherController.BalancedParticleCapacity), Is.True);
            Assert.That(ctrl.IsReady, Is.True);
            Assert.That(ctrl.ParticleCapacity, Is.EqualTo(MiyukiGpuWeatherController.BalancedParticleCapacity));

            ctrl.ApplyState(
                WeatherPreset.CherryBlossoms,
                backdropVisible: true,
                captureHidden: false,
                restrictBehindWindow: true,
                volumeCenter: new Vector3(0f, 1.85f, -2.55f),
                volumeExtents: new Vector3(1.35f, 0.72f, 0.28f),
                floorY: 0.85f,
                windowBackWallZ: -2.26f,
                ambientTint: Color.white);

            ctrl.SimulateToTime(1.4f);
            var runA = new MiyukiGpuWeatherController.GpuWeatherParticleData[64];
            Assert.That(ctrl.TryReadbackParticles(runA, 64), Is.True);

            ctrl.SimulateToTime(1.4f);
            var runB = new MiyukiGpuWeatherController.GpuWeatherParticleData[64];
            Assert.That(ctrl.TryReadbackParticles(runB, 64), Is.True);

            for (int i = 0; i < 64; i++)
            {
                Assert.That(runA[i].Position, Is.EqualTo(runB[i].Position), $"Particle {i} must be bit-deterministic across SimulateToTime runs.");
                Assert.That(runA[i].Position.z, Is.LessThanOrEqualTo(-2.259f), "Behind-window particles must stay strictly behind CozyStudyDesk glass.");
            }
        }
    }
}
