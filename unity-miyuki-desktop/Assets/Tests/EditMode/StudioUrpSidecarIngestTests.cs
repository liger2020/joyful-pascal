using System;
using System.IO;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Tests.EditMode
{
    public class StudioUrpSidecarIngestTests
    {
        private readonly System.Collections.Generic.List<UnityEngine.Object> _tracked =
            new System.Collections.Generic.List<UnityEngine.Object>();
        private string _tempDir;

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            if (obj != null) _tracked.Add(obj);
            return obj;
        }

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "jp_sidecar_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _tracked.Count - 1; i >= 0; i--)
            {
                if (_tracked[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_tracked[i]);
                }
            }
            _tracked.Clear();

            try
            {
                if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
                {
                    Directory.Delete(_tempDir, recursive: true);
                }
            }
            catch (Exception)
            {
                // Ignore temp cleanup race on Windows
            }
        }

        private static byte[] CreateGradientPngBytes(int width, int height, bool horizontalRamp)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: true);
            try
            {
                var px = new Color[width * height];
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        float r = horizontalRamp ? (0.12f + 0.76f * (x / (float)Math.Max(1, width - 1))) : (y > height / 2 ? 0.35f : 1.0f);
                        float g = 0.25f;
                        float b = y > height / 2 ? 0.90f : 0.0f;
                        px[y * width + x] = new Color(r, g, b, 1f);
                    }
                }
                tex.SetPixels(px);
                tex.Apply(false, false);
                return tex.EncodeToPNG();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private GameObject BuildSyntheticAvatar(
            out Material faceMat,
            out Material hairMat,
            out Material browMat,
            bool fullFaceUv = false)
        {
            Shader mtoonShader = Shader.Find("VRM10/Universal Render Pipeline/MToon10") ?? Shader.Find("JoyfulPascal/AAAAnimeToon");
            Assert.That(mtoonShader, Is.Not.Null, "Expected MToon10 or AAAAnimeToon shader in project.");

            var root = Track(new GameObject("SidecarTestAvatarRoot"));

            var faceGo = Track(new GameObject("Face"));
            faceGo.transform.SetParent(root.transform, false);
            Mesh faceMesh = Track(new Mesh());
            faceMesh.vertices = new[] { Vector3.zero, Vector3.up, Vector3.right };
            faceMesh.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward };
            faceMesh.uv = fullFaceUv
                ? new[] { new Vector2(0.05f, 0.05f), new Vector2(0.50f, 0.95f), new Vector2(0.95f, 0.05f) }
                : new[] { new Vector2(0.05f, 0.55f), new Vector2(0.25f, 0.95f), new Vector2(0.45f, 0.55f) };
            faceMesh.triangles = new[] { 0, 1, 2 };
            faceGo.AddComponent<MeshFilter>().sharedMesh = faceMesh;
            faceMat = Track(new Material(mtoonShader) { name = "studio.face_skin" });
            faceGo.AddComponent<MeshRenderer>().sharedMaterial = faceMat;

            var hairGo = Track(new GameObject("Hair_PrimaryLocks"));
            hairGo.transform.SetParent(root.transform, false);
            hairMat = Track(new Material(mtoonShader) { name = "v8_hair_primary" });
            hairGo.AddComponent<MeshRenderer>().sharedMaterial = hairMat;

            var browGo = Track(new GameObject("Face_Brows"));
            browGo.transform.SetParent(root.transform, false);
            browMat = Track(new Material(mtoonShader) { name = "studio.face_brow_lash" });
            browGo.AddComponent<MeshRenderer>().sharedMaterial = browMat;

            return root;
        }

        [Test]
        public void CoLocatedSidecarManifest_LoadsLinearFaceSdfBangShadowAndStencilBrowOverBang()
        {
            string sidecarDir = Path.Combine(_tempDir, "unity_urp_sidecar");
            string sdfDir = Path.Combine(sidecarDir, "face_sdf");
            Directory.CreateDirectory(sdfDir);

            string vrmPath = Path.Combine(_tempDir, "hero_unity_hybrid_pbr.vrm");
            File.WriteAllBytes(vrmPath, new byte[] { 0x67, 0x6C, 0x54, 0x46 });

            string sdf16Path = Path.Combine(sdfDir, "face_sdf_map_16bit.png");
            string sdf8Path = Path.Combine(sdfDir, "face_sdf_map.png");
            string bangPath = Path.Combine(sdfDir, "face_bang_shadow_2k.png");
            File.WriteAllBytes(sdf16Path, CreateGradientPngBytes(32, 32, horizontalRamp: true));
            File.WriteAllBytes(sdf8Path, CreateGradientPngBytes(16, 16, horizontalRamp: true));
            File.WriteAllBytes(bangPath, CreateGradientPngBytes(32, 32, horizontalRamp: false));

            string manifestPath = Path.Combine(_tempDir, StudioUrpSidecarIngestUtility.ManifestFileName);
            string json = @"{
  ""schema"": ""local_3d_studio_v8_unity6_urp_sidecar_v2"",
  ""character_name"": ""synthetic_v8_hero"",
  ""bloom_threshold"": 1.0,
  ""face_uv_mode_shader_param"": 1,
  ""sidecar_relative_dir"": ""unity_urp_sidecar"",
  ""stencil_brow_over_bang"": {
    ""enabled"": true,
    ""stencil_ref"": 1,
    ""bang_over_brow_alpha"": 0.72
  },
  ""face_sdf"": {
    ""face_sdf_uv_mode"": ""full_uv"",
    ""left_sdf_mean"": 0.20,
    ""right_sdf_mean"": 0.78,
    ""face_sdf_map_16bit"": """ + sdf16Path.Replace("\\", "\\\\") + @""",
    ""face_sdf_map_8bit"": """ + sdf8Path.Replace("\\", "\\\\") + @""",
    ""face_bang_shadow_2k"": """ + bangPath.Replace("\\", "\\\\") + @"""
  }
}";
            File.WriteAllText(manifestPath, json);

            GameObject root = BuildSyntheticAvatar(out Material faceMat, out Material hairMat, out Material browMat, fullFaceUv: false);

            StudioUrpSidecarBinding binding = StudioUrpSidecarIngestUtility.AttachFromVrmPath(root, vrmPath);
            Assert.That(binding, Is.Not.Null, "Expected co-located unity_urp_sidecar_manifest.json to be discovered.");
            Assert.That(binding.HasFaceSdf, Is.True);
            Assert.That(binding.Used16BitFaceSdf, Is.True, "Should prefer 16-bit Face SDF when present.");
            Assert.That(binding.FaceSdfTexture.isDataSRGB, Is.False, "Face SDF must be loaded linearly (sRGB=false).");
            Assert.That(binding.FaceSdfTexture.mipmapCount, Is.EqualTo(1), "Face SDF must have mipmaps disabled.");
            Assert.That(binding.FaceSdfTexture.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));
            Assert.That(binding.HasBangShadow, Is.True);
            Assert.That(binding.FaceBangShadowTexture.isDataSRGB, Is.False);
            Assert.That(binding.StencilBrowOverBangEnabled, Is.True);
            Assert.That(binding.ResolvedThroughBangsAlpha, Is.EqualTo(0.28f).Within(1e-3f));

            MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(root, useSharedMaterials: true);

            Assert.That(faceMat.shader.name, Is.EqualTo("JoyfulPascal/AAAAnimeFace"));
            Assert.That(faceMat.GetTexture("_FaceSdfMap"), Is.SameAs(binding.FaceSdfTexture),
                "External sidecar Face SDF must override default MiyukiFaceSdfMap.");
            Assert.That(faceMat.GetVector("_FaceUvScaleOffset"), Is.EqualTo(MiyukiMToonPolishUtility.FullUvFaceScaleOffset),
                "Manifest face_uv_mode_shader_param=1 must configure Full UV scale/offset.");
            Assert.That(faceMat.GetTexture("_FaceBangShadowMap"), Is.SameAs(binding.FaceBangShadowTexture),
                "External 2K forehead bang shadow must bind to _FaceBangShadowMap.");
            Assert.That(faceMat.GetFloat("_UseBakedBangShadow"), Is.EqualTo(1f).Within(1e-4f));

            Assert.That(hairMat.shader.name, Is.EqualTo("JoyfulPascal/MToon10Bangs"),
                "When stencil_brow_over_bang is enabled, hair must use stencil-writing JoyfulPascal/MToon10Bangs.");
            Assert.That(browMat.shader.name, Is.EqualTo("JoyfulPascal/MToon10BrowThroughBangs"));
            Assert.That(browMat.GetFloat("_ThroughBangsAlpha"), Is.EqualTo(0.28f).Within(1e-3f));

            V7CraftDetectionReport craft = MiyukiMToonPolishUtility.DetectV7Craft(root);
            Assert.That(craft.HasEmbeddedFaceSdf, Is.True, "External sidecar Face SDF must surface in v7/v8 craft report.");
            Assert.That(craft.UsesFullFaceUv, Is.True);
        }

        [Test]
        public void SidecarIngest_BlocksPathTraversalAndSupportsPortableRelocation()
        {
            // 1. Path traversal outside sidecar dir MUST be rejected
            string outsideSecret = Path.Combine(Path.GetTempPath(), "outside_secret_" + Guid.NewGuid().ToString("N") + ".png");
            File.WriteAllBytes(outsideSecret, CreateGradientPngBytes(8, 8, horizontalRamp: true));
            try
            {
                string sidecarDir = Path.Combine(_tempDir, "unity_urp_sidecar");
                Directory.CreateDirectory(Path.Combine(sidecarDir, "face_sdf"));
                bool resolvedTraversal = StudioUrpSidecarIngestUtility.TryResolveSafeAssetPath(
                    "../../" + Path.GetFileName(outsideSecret),
                    _tempDir,
                    sidecarDir,
                    "face_sdf",
                    null,
                    out string badHit);
                Assert.That(resolvedTraversal, Is.False, "Parent-directory traversal '..' must be blocked.");
                Assert.That(badHit, Is.Null);

                // 2. Portable relocation: stale absolute path from another directory falls back safely to local sidecar/face_sdf/
                string localSdf = Path.Combine(sidecarDir, "face_sdf", "face_sdf_map_16bit.png");
                File.WriteAllBytes(localSdf, CreateGradientPngBytes(16, 16, horizontalRamp: true));
                bool resolvedPortable = StudioUrpSidecarIngestUtility.TryResolveSafeAssetPath(
                    @"C:\NonExistentBuildMachine\old_export\face_sdf\face_sdf_map_16bit.png",
                    _tempDir,
                    sidecarDir,
                    "face_sdf",
                    "face_sdf_map_16bit.png",
                    out string goodHit);
                Assert.That(resolvedPortable, Is.True);
                Assert.That(Path.GetFullPath(goodHit), Is.EqualTo(Path.GetFullPath(localSdf)));

                // 3. CopySidecarAlongsideVrm preserves manifest + folder when moving VRM to wardrobe slot
                string srcVrm = Path.Combine(_tempDir, "source.vrm");
                File.WriteAllBytes(srcVrm, new byte[] { 1, 2, 3, 4 });
                File.WriteAllText(Path.Combine(_tempDir, StudioUrpSidecarIngestUtility.ManifestFileName), "{\"schema\":\"v2\"}");

                string dstSlotDir = Path.Combine(_tempDir, "wardrobe_slot_copy");
                string dstVrm = Path.Combine(dstSlotDir, "slot_001.vrm");
                Assert.That(StudioUrpSidecarIngestUtility.CopySidecarAlongsideVrm(srcVrm, dstVrm), Is.True);
                Assert.That(File.Exists(Path.Combine(dstSlotDir, StudioUrpSidecarIngestUtility.ManifestFileName)), Is.True);
                Assert.That(File.Exists(Path.Combine(dstSlotDir, "unity_urp_sidecar", "face_sdf", "face_sdf_map_16bit.png")), Is.True);
            }
            finally
            {
                if (File.Exists(outsideSecret)) File.Delete(outsideSecret);
            }
        }

        [Test]
        public void RealLocal3DStudioV8ArchetypeASidecar_IngestsCleanlyWhenPresentOnHost()
        {
            string realVrm = @"C:\Users\super\Documents\Antigravity\local-3d-studio\output\v8_round2_qa\archetype_a_anime_pilot\archetype_a_r2_unity_hybrid_pbr.vrm";
            if (!File.Exists(realVrm))
            {
                Assert.Ignore("Optional host local-3d-studio Round 2 VRM output not present.");
            }

            GameObject root = BuildSyntheticAvatar(out Material faceMat, out Material hairMat, out Material browMat);
            StudioUrpSidecarBinding binding = StudioUrpSidecarIngestUtility.AttachFromVrmPath(root, realVrm);
            Assert.That(binding, Is.Not.Null);
            Assert.That(binding.HasFaceSdf, Is.True);
            Assert.That(binding.Used16BitFaceSdf, Is.True);
            Assert.That(binding.HasBangShadow, Is.True);
            Assert.That(binding.StencilBrowOverBangEnabled, Is.True);
            Assert.That(binding.ResolveUsesFullFaceUv(true), Is.False, "Archetype A uses VRoid top-left quadrant UV mode (0).");

            MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(root, useSharedMaterials: true);
            Assert.That(faceMat.GetTexture("_FaceSdfMap"), Is.SameAs(binding.FaceSdfTexture));
            Assert.That(faceMat.GetTexture("_FaceBangShadowMap"), Is.SameAs(binding.FaceBangShadowTexture));
            Assert.That(faceMat.GetVector("_FaceUvScaleOffset"), Is.EqualTo(MiyukiMToonPolishUtility.VroidTopLeftFaceUvScaleOffset));
            Assert.That(hairMat.shader.name, Is.EqualTo("JoyfulPascal/MToon10Bangs"));
            Assert.That(browMat.shader.name, Is.EqualTo("JoyfulPascal/MToon10BrowThroughBangs"));
        }
    }
}
