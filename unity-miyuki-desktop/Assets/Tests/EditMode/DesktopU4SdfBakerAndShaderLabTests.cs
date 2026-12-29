using System;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopU4SdfBakerAndShaderLabTests
    {
        private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiU4Edit_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            // Reset global shader uniforms cleanly
            Shader.SetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdFaceMicroDetailWeights, Vector4.zero);
            Shader.SetGlobalVector(MiyukiLookDevShaderLabApplier.ShaderIdFaceMicroDetailScale, new Vector4(0.45f, 0.35f, 0.25f, 0f));
            Shader.SetGlobalFloat(MiyukiLookDevShaderLabApplier.ShaderIdLookDevRimScale, 1f);

            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                }
            }
            _createdObjects.Clear();

            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            if (obj != null) _createdObjects.Add(obj);
            return obj;
        }

        [Test]
        public void U4_FaceMicroDetailEvaluator_MatchesGoldenVectorsAndRejectsNaN()
        {
            // 1. Neutral -> exact zero
            var neutral = FaceMicroDetailEvaluator.Evaluate(
                new Dictionary<string, float>(),
                new Dictionary<string, float> { { "neutral", 1f } },
                new Dictionary<string, float>());
            AssertVec4Near(neutral.ToVector4(), new Vector4(0f, 0f, 0f, 0f), 1e-4f);

            // 2. Angry furrow
            var angry = FaceMicroDetailEvaluator.Evaluate(
                new Dictionary<string, float>
                {
                    { "browDownLeft", 0.85f }, { "browDownRight", 0.75f },
                    { "noseSneerLeft", 0.40f }, { "noseSneerRight", 0.40f }
                },
                new Dictionary<string, float> { { "angry", 0.80f } },
                new Dictionary<string, float>());
            AssertVec4Near(angry.ToVector4(), new Vector4(1.0f, 0.0f, 0.12f, 0.0f), 1e-4f);

            // 3. Happy dimple
            var happy = FaceMicroDetailEvaluator.Evaluate(
                new Dictionary<string, float>
                {
                    { "mouthSmileLeft", 0.80f }, { "mouthSmileRight", 0.80f },
                    { "cheekSquintLeft", 0.60f }, { "cheekSquintRight", 0.60f },
                    { "eyeSquintLeft", 0.30f }, { "eyeSquintRight", 0.30f }
                },
                new Dictionary<string, float> { { "happy", 0.90f } },
                new Dictionary<string, float> { { "softCatSmile", 0.40f }, { "cheekBlush", 0.20f } });
            AssertVec4Near(happy.ToVector4(), new Vector4(0.0f, 1.0f, 0.548f, 0.183f), 1e-4f);

            // 4. Sad teary
            var sad = FaceMicroDetailEvaluator.Evaluate(
                new Dictionary<string, float>
                {
                    { "browInnerUp", 0.80f },
                    { "browDownLeft", 0.20f }, { "browDownRight", 0.20f },
                    { "eyeSquintLeft", 0.50f }, { "eyeSquintRight", 0.50f }
                },
                new Dictionary<string, float> { { "sad", 0.90f } },
                new Dictionary<string, float>());
            AssertVec4Near(sad.ToVector4(), new Vector4(0.365f, 0.0f, 0.0f, 0.9f), 1e-4f);

            // 5. Shy blush
            var shy = FaceMicroDetailEvaluator.Evaluate(
                new Dictionary<string, float>
                {
                    { "mouthSmileLeft", 0.30f }, { "mouthSmileRight", 0.30f },
                    { "cheekSquintLeft", 0.25f }, { "cheekSquintRight", 0.25f },
                    { "cheekPuff", 0.15f }
                },
                new Dictionary<string, float> { { "happy", 0.35f } },
                new Dictionary<string, float> { { "cheekBlush", 0.90f }, { "softCatSmile", 0.30f } });
            AssertVec4Near(shy.ToVector4(), new Vector4(0.0f, 0.53f, 0.947f, 0.0175f), 1e-4f);

            // 6. Surprised glisten
            var surprised = FaceMicroDetailEvaluator.Evaluate(
                new Dictionary<string, float>
                {
                    { "browInnerUp", 0.45f },
                    { "eyeWideLeft", 0.85f }, { "eyeWideRight", 0.85f }
                },
                new Dictionary<string, float> { { "surprised", 0.90f } },
                new Dictionary<string, float>());
            AssertVec4Near(surprised.ToVector4(), new Vector4(0.0f, 0.0f, 0.0f, 0.2952f), 1e-4f);

            // 7. NaN / Infinity safety
            var bad = FaceMicroDetailEvaluator.EvaluateRaw(
                float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0f, 0f, 0f, 0f, 0f,
                float.NaN, float.PositiveInfinity, 0f, 0f, 0f, 0f);
            AssertVec4Near(bad.ToVector4(), Vector4.zero, 1e-5f);
        }

        [Test]
        public void U4_RuntimeFaceSdfBaker_SyntheticAndMeshBake_RespectInvariantsCacheAndSecurity()
        {
            const int res = 64;
            Color32[] pixels = RuntimeFaceSdfBaker.BakeSyntheticHemisphere(res, 36);
            Assert.That(pixels.Length, Is.EqualTo(res * res));

            Func<float, float, Color> sample = (u, v) =>
            {
                int px = Mathf.Clamp((int)(u * res), 0, res - 1);
                int py = Mathf.Clamp((int)(v * res), 0, res - 1);
                Color32 c = pixels[py * res + px];
                return new Color(c.r / 255f, c.g / 255f, c.b / 255f, 1f);
            };

            Color rightCheek = sample(0.72f, 0.42f);
            Color noseBridge = sample(0.50f, 0.48f);
            Color leftCheek = sample(0.28f, 0.42f);
            Color forehead = sample(0.50f, 0.78f);
            Color chin = sample(0.50f, 0.18f);

            Assert.That(rightCheek.r, Is.GreaterThan(noseBridge.r));
            Assert.That(noseBridge.r, Is.GreaterThan(leftCheek.r));
            Assert.That(rightCheek.g, Is.GreaterThan(0.35f));
            Assert.That(forehead.b, Is.GreaterThan(0.45f));
            Assert.That(chin.b, Is.LessThan(0.15f));
            Assert.That(Mathf.Abs((rightCheek.r + leftCheek.r) - 1.02f), Is.LessThanOrEqualTo(0.08f));

            // Path traversal & UNC rejections on cache resolver
            Assert.That(RuntimeFaceSdfBaker.TryResolveSafeCachePngPath(_tempDir, "../escape"), Is.Null);
            Assert.That(RuntimeFaceSdfBaker.TryResolveSafeCachePngPath(_tempDir, "abc/def"), Is.Null);
            Assert.That(RuntimeFaceSdfBaker.TryResolveSafeCachePngPath(@"\\evilserver\share", "0123456789abcdef"), Is.Null);

            // Real procedural face mesh bake + disk cache hit + leak-free cleanup
            GameObject avatarRoot = CreateSyntheticFaceAvatar(out _);
            Assert.That(RuntimeFaceSdfBaker.TryBakeFaceSdfForAvatar(
                avatarRoot, "custom_test_vrm_v1", _tempDir, out RuntimeBakedFaceSdfBinding binding, out string msg1, 64, forceRebake: false), Is.True, msg1);
            Assert.That(binding, Is.Not.Null);
            Assert.That(binding.HasBakedSdf, Is.True);
            Assert.That(binding.LoadedFromDiskCache, Is.False);
            Assert.That(binding.BakeMilliseconds, Is.LessThan(2000.0));
            Assert.That(File.Exists(binding.CachedPngPath), Is.True);

            // Second call loads immediately from disk cache
            Assert.That(RuntimeFaceSdfBaker.TryBakeFaceSdfForAvatar(
                avatarRoot, "custom_test_vrm_v1", _tempDir, out RuntimeBakedFaceSdfBinding binding2, out string msg2, 64, forceRebake: false), Is.True, msg2);
            Assert.That(binding2.LoadedFromDiskCache, Is.True);
            Assert.That(binding2.BakedSdfTexture, Is.Not.Null);

            Texture2D ownedTex = binding2.BakedSdfTexture;
            UnityEngine.Object.DestroyImmediate(avatarRoot);
            Assert.That(ownedTex == null, Is.True, "RuntimeBakedFaceSdfBinding must destroy its owned Texture2D in OnDestroy.");
        }

        [Test]
        public void U4_SdfPriority_SidecarBeatsEmbeddedBeatsAutoBakedBeatsDefault()
        {
            GameObject avatarRoot = CreateSyntheticFaceAvatar(out Material faceMat);

            // 1. Default
            Assert.That(RuntimeFaceSdfBaker.ResolveActiveFaceSdfSource(avatarRoot, out string labelDefault), Is.EqualTo(FaceSdfSourceKind.Default));
            Assert.That(labelDefault, Is.EqualTo("Default"));

            // 2. Auto-Baked beats Default
            Assert.That(RuntimeFaceSdfBaker.TryBakeFaceSdfForAvatar(
                avatarRoot, "priority_test_vrm", _tempDir, out RuntimeBakedFaceSdfBinding bakedBinding, out _, 64, forceRebake: true), Is.True);
            MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(avatarRoot, useSharedMaterials: true);
            Assert.That(RuntimeFaceSdfBaker.ResolveActiveFaceSdfSource(avatarRoot, out string labelAuto), Is.EqualTo(FaceSdfSourceKind.AutoBaked));
            Assert.That(labelAuto, Does.Contain("Auto-Baked"));
            Assert.That(faceMat.GetTexture("_FaceSdfMap"), Is.EqualTo(bakedBinding.BakedSdfTexture));

            // 3. Embedded beats Auto-Baked
            var embeddedTex = Track(new Texture2D(16, 16, TextureFormat.RGBA32, false, true) { name = "custom_face_sdf" });
            faceMat.SetTexture("_FaceSdfMap", embeddedTex);
            MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(avatarRoot, useSharedMaterials: true);
            Assert.That(RuntimeFaceSdfBaker.ResolveActiveFaceSdfSource(avatarRoot, out string labelEmb), Is.EqualTo(FaceSdfSourceKind.Embedded));
            Assert.That(labelEmb, Is.EqualTo("Embedded"));
            Assert.That(faceMat.GetTexture("_FaceSdfMap"), Is.EqualTo(embeddedTex));

            // 4. Sidecar beats Embedded
            var sidecarTex = Track(new Texture2D(16, 16, TextureFormat.RGBA32, false, true) { name = "sidecar_face_sdf_16bit" });
            var sidecarBinding = avatarRoot.AddComponent<StudioUrpSidecarBinding>();
            var cfgMethod = typeof(StudioUrpSidecarBinding).GetMethod(
                "Configure",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.That(cfgMethod, Is.Not.Null);
            cfgMethod.Invoke(sidecarBinding, new object[]
            {
                "dummy.json", _tempDir, new StudioUrpSidecarManifest(), sidecarTex, "sdf.png", true, null, string.Empty
            });
            MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(avatarRoot, useSharedMaterials: true);
            Assert.That(RuntimeFaceSdfBaker.ResolveActiveFaceSdfSource(avatarRoot, out string labelSidecar), Is.EqualTo(FaceSdfSourceKind.Sidecar));
            Assert.That(labelSidecar, Does.Contain("Sidecar"));
            Assert.That(faceMat.GetTexture("_FaceSdfMap"), Is.EqualTo(sidecarTex));
        }

        [Test]
        public void U4_LookDevShaderLab_NonDestructiveApplyReset_Persistence_AndSecondaryAvatarIsolation()
        {
            // Sanitizer rejects NaN / Infinity / out-of-range
            var wild = LookDevShaderLabPresetCatalog.Sanitize(new LookDevShaderLabProfile
            {
                presetId = "invalid_preset",
                sdfSoftness = float.NaN,
                coralSssStrength = 99f,
                pbrSkinSssStrength = -5f,
                rimIntensityScale = float.PositiveInfinity,
                outlineWidthScale = 8f,
                hairAnisoStrength = -1f,
                microCreaseStrength = 9f,
                tearMeniscusBoost = float.NegativeInfinity,
                blushBoost = 4f
            });
            Assert.That(wild.presetId, Is.EqualTo(LookDevShaderLabPresetCatalog.PresetMiyukiCalibrated));
            Assert.That(wild.sdfSoftness, Is.InRange(LookDevShaderLabPresetCatalog.MinSdfSoftness, LookDevShaderLabPresetCatalog.MaxSdfSoftness));
            Assert.That(wild.coralSssStrength, Is.EqualTo(1.0f).Within(1e-5f));
            Assert.That(wild.pbrSkinSssStrength, Is.EqualTo(0.0f).Within(1e-5f));
            Assert.That(wild.rimIntensityScale, Is.EqualTo(1.0f).Within(1e-5f));
            Assert.That(wild.outlineWidthScale, Is.EqualTo(2.0f).Within(1e-5f));
            Assert.That(wild.microCreaseStrength, Is.EqualTo(1.5f).Within(1e-5f));

            // Non-destructive apply + exact reset on Anime face material
            GameObject avatarRoot = CreateSyntheticFaceAvatar(out Material faceMat);
            MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(avatarRoot, useSharedMaterials: true);
            float origSdfSoft = faceMat.GetFloat("_SdfSoftness");
            float origCoralSss = faceMat.GetFloat("_CoralSssStrength");
            float origOutline = faceMat.GetFloat("_OutlineWidth");

            var primaryCtx = new MiyukiAvatarContext { IsPrimaryAvatar = true, AvatarRoot = avatarRoot };

            var neon = LookDevShaderLabPresetCatalog.CreatePreset(LookDevShaderLabPresetCatalog.PresetMidnightNeon);
            MiyukiLookDevShaderLabApplier.ApplyProfile(avatarRoot, neon, primaryCtx, useSharedMaterials: true);
            Assert.That(faceMat.GetFloat("_SdfSoftness"), Is.EqualTo(neon.sdfSoftness).Within(1e-4f));
            Assert.That(faceMat.GetFloat("_CoralSssStrength"), Is.EqualTo(neon.coralSssStrength).Within(1e-4f));
            Assert.That(faceMat.GetFloat("_OutlineWidth"), Is.EqualTo(origOutline * neon.outlineWidthScale).Within(1e-5f));
            Assert.That(Shader.GetGlobalFloat(MiyukiLookDevShaderLabApplier.ShaderIdLookDevRimScale), Is.EqualTo(neon.rimIntensityScale).Within(1e-4f));

            // C4 regression: AnimeToon -> SemiRealisticPBR -> AnimeToon toggle must not compound or corrupt baselines
            Shader pbrSkinShader = Shader.Find("JoyfulPascal/SemiRealisticSkinSSS");
            Shader animeFaceShader = faceMat.shader;
            if (pbrSkinShader != null)
            {
                avatarRoot.GetComponent<LookDevMaterialBaselineSnapshot>()?.RestoreAll();
                faceMat.shader = pbrSkinShader;
                MiyukiLookDevShaderLabApplier.ApplyProfile(avatarRoot, neon, primaryCtx, useSharedMaterials: true);
                Assert.That(faceMat.GetFloat("_SssStrength"), Is.EqualTo(neon.pbrSkinSssStrength).Within(1e-4f));
                avatarRoot.GetComponent<LookDevMaterialBaselineSnapshot>()?.RestoreAll();
                faceMat.shader = animeFaceShader;
                MiyukiLookDevShaderLabApplier.ApplyProfile(avatarRoot, neon, primaryCtx, useSharedMaterials: true);
                Assert.That(faceMat.GetFloat("_OutlineWidth"), Is.EqualTo(origOutline * neon.outlineWidthScale).Within(1e-5f),
                    "Toggling AnimeToon -> PBR -> AnimeToon must never compound _OutlineWidth.");
            }

            // H1 regression: JoyfulPascal/MToon10Bangs and JoyfulPascal/SemiRealisticHairAniso respond cleanly & restore
            Shader bangsShader = Shader.Find("JoyfulPascal/MToon10Bangs");
            Shader pbrHairShader = Shader.Find("JoyfulPascal/SemiRealisticHairAniso");
            if (bangsShader != null && pbrHairShader != null)
            {
                var hairGo = new GameObject("HairChild");
                hairGo.transform.SetParent(avatarRoot.transform, false);
                var hairMr = hairGo.AddComponent<MeshRenderer>();
                var bangsMat = Track(new Material(bangsShader) { name = "Hair_Bangs" });
                var pbrHairMat = Track(new Material(pbrHairShader) { name = "Hair_Main" });
                hairMr.sharedMaterials = new[] { bangsMat, pbrHairMat };
                float origBangsOutline = bangsMat.GetFloat("_OutlineWidth");
                float origTrans = pbrHairMat.GetFloat("_TransmissionStrength");
                Color origSpecCol = pbrHairMat.GetColor("_PrimarySpecColor");

                MiyukiLookDevShaderLabApplier.ApplyProfile(avatarRoot, neon, primaryCtx, useSharedMaterials: true);
                Assert.That(bangsMat.GetFloat("_OutlineWidth"), Is.EqualTo(origBangsOutline * neon.outlineWidthScale).Within(1e-5f));
                Assert.That(pbrHairMat.GetFloat("_TransmissionStrength"), Is.GreaterThan(origTrans));
                Assert.That(pbrHairMat.GetColor("_PrimarySpecColor").r, Is.GreaterThan(origSpecCol.r));

                MiyukiLookDevShaderLabApplier.ResetToCalibrated(avatarRoot, primaryCtx);
                Assert.That(bangsMat.GetFloat("_OutlineWidth"), Is.EqualTo(origBangsOutline).Within(1e-5f));
                Assert.That(pbrHairMat.GetFloat("_TransmissionStrength"), Is.EqualTo(origTrans).Within(1e-5f));
                Assert.That(pbrHairMat.GetColor("_PrimarySpecColor").r, Is.EqualTo(origSpecCol.r).Within(1e-5f));
                MiyukiLookDevShaderLabApplier.ApplyProfile(avatarRoot, neon, primaryCtx, useSharedMaterials: true);
            }

            // Secondary avatar MUST NOT overwrite global uniforms
            var secondaryGo = Track(new GameObject("SecondaryAvatar"));
            var secondaryCtx = new MiyukiAvatarContext { IsPrimaryAvatar = false, AvatarRoot = secondaryGo };
            var warm = LookDevShaderLabPresetCatalog.CreatePreset(LookDevShaderLabPresetCatalog.PresetWarmGolden);
            MiyukiLookDevShaderLabApplier.ApplyProfile(secondaryGo, warm, secondaryCtx, useSharedMaterials: true);
            Assert.That(Shader.GetGlobalFloat(MiyukiLookDevShaderLabApplier.ShaderIdLookDevRimScale), Is.EqualTo(neon.rimIntensityScale).Within(1e-4f),
                "Secondary avatar must not overwrite _MiyukiLookDevRimScale.");

            var secGlobals = new MiyukiCharacterShaderGlobals();
            secGlobals.BindContext(secondaryCtx);
            Shader.SetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdFaceMicroDetailWeights, new Vector4(0.11f, 0.22f, 0.33f, 0.44f));
            secGlobals.UpdateMicroDetailGlobals(0f, new FaceMicroDetailWeights(0.99f, 0.99f, 0.99f, 0.99f));
            AssertVec4Near(
                Shader.GetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdFaceMicroDetailWeights),
                new Vector4(0.11f, 0.22f, 0.33f, 0.44f),
                1e-4f);

            // Reset restores exact pre-Lab calibrated floats
            MiyukiLookDevShaderLabApplier.ResetToCalibrated(avatarRoot, primaryCtx);
            Assert.That(faceMat.GetFloat("_SdfSoftness"), Is.EqualTo(origSdfSoft).Within(1e-5f));
            Assert.That(faceMat.GetFloat("_CoralSssStrength"), Is.EqualTo(origCoralSss).Within(1e-5f));
            Assert.That(faceMat.GetFloat("_OutlineWidth"), Is.EqualTo(origOutline).Within(1e-5f));
            Assert.That(Shader.GetGlobalVector(MiyukiLookDevShaderLabApplier.ShaderIdFaceMicroDetailScale).w, Is.EqualTo(0f).Within(1e-5f));

            // Sidecar JSON persistence round-trip (H5: including trailing-slash storage root)
            string trailingSlashDir = _tempDir + Path.DirectorySeparatorChar;
            var svc1 = new LookDevShaderLabService(null, trailingSlashDir);
            svc1.ApplyPreset(LookDevShaderLabPresetCatalog.PresetPorcelainEditorial, persist: true);
            Assert.That(File.Exists(svc1.ProfileFilePath), Is.True);

            var svc2 = new LookDevShaderLabService(null, trailingSlashDir);
            Assert.That(svc2.CurrentProfile.presetId, Is.EqualTo(LookDevShaderLabPresetCatalog.PresetPorcelainEditorial));
            Assert.That(svc2.CurrentProfile.pbrSkinSssStrength, Is.EqualTo(0.62f).Within(1e-4f));
        }

        private GameObject CreateSyntheticFaceAvatar(out Material faceMat)
        {
            var root = Track(new GameObject("SyntheticFaceAvatar"));
            var head = new GameObject("Head");
            head.transform.SetParent(root.transform, false);

            var meshGo = new GameObject("FaceMesh");
            meshGo.transform.SetParent(head.transform, false);
            var mf = meshGo.AddComponent<MeshFilter>();
            var mr = meshGo.AddComponent<MeshRenderer>();

            var mesh = Track(BuildHemisphereFaceMesh(12));
            mf.sharedMesh = mesh;

            Shader faceShader = Shader.Find("JoyfulPascal/AAAAnimeFace") ?? Shader.Find("Universal Render Pipeline/Lit");
            faceMat = Track(new Material(faceShader) { name = "Mat_Face_Skin" });
            mr.sharedMaterial = faceMat;
            return root;
        }

        private static Mesh BuildHemisphereFaceMesh(int segs)
        {
            int stride = segs + 1;
            var verts = new Vector3[stride * stride];
            var norms = new Vector3[stride * stride];
            var uvs = new Vector2[stride * stride];
            var tris = new List<int>(segs * segs * 6);

            for (int y = 0; y <= segs; y++)
            {
                float v = (float)y / segs;
                float phi = (v - 0.5f) * 0.85f * Mathf.PI;
                for (int x = 0; x <= segs; x++)
                {
                    float u = (float)x / segs;
                    float theta = (u - 0.5f) * Mathf.PI;
                    var dir = new Vector3(
                        Mathf.Sin(theta) * Mathf.Cos(phi),
                        Mathf.Sin(phi),
                        Mathf.Cos(theta) * Mathf.Cos(phi));
                    int idx = y * stride + x;
                    verts[idx] = dir * 0.12f;
                    norms[idx] = dir.normalized;
                    uvs[idx] = new Vector2(u, v);
                }
            }

            for (int y = 0; y < segs; y++)
            {
                for (int x = 0; x < segs; x++)
                {
                    int i0 = y * stride + x;
                    int i1 = i0 + 1;
                    int i2 = i0 + stride;
                    int i3 = i2 + 1;
                    tris.Add(i0); tris.Add(i2); tris.Add(i1);
                    tris.Add(i1); tris.Add(i2); tris.Add(i3);
                }
            }

            var mesh = new Mesh { name = "SyntheticFaceHemisphere" };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = tris.ToArray();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AssertVec4Near(Vector4 actual, Vector4 expected, float tol)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(tol), $"X mismatch: {actual} vs {expected}");
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(tol), $"Y mismatch: {actual} vs {expected}");
            Assert.That(actual.z, Is.EqualTo(expected.z).Within(tol), $"Z mismatch: {actual} vs {expected}");
            Assert.That(actual.w, Is.EqualTo(expected.w).Within(tol), $"W mismatch: {actual} vs {expected}");
        }
    }
}
