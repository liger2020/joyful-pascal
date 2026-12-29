using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopU3SplatSh3AndOcclusionTests
    {
        [Serializable]
        private sealed class U3GoldenDoc
        {
            public U3Caps caps;
            public U3Sh3PackingVector sh3PackingVector;
            public U3Fixtures fixtures;
        }

        [Serializable]
        private sealed class U3Caps
        {
            public int maxSpzFileBytes;
            public int maxLanAndMobileSpzPoints;
            public int splatGpuDataStrideBytes;
            public int splatShL1PackedStrideBytes;
            public int splatShL3PackedStrideBytes;
            public int splatRenderQueue;
            public float maxPackedQuantizationError;
        }

        [Serializable]
        private sealed class U3Sh3PackingVector
        {
            public float[] dcRgb;
            public uint[] expectedPackedWords12;
            public int[] expectedScaleBytes;
            public U3EvalDir[] evalDirections;
        }

        [Serializable]
        private sealed class U3EvalDir
        {
            public float[] viewDir;
            public float[] rgbDegree1Exact;
            public float[] rgbDegree2Exact;
            public float[] rgbDegree3Exact;
            public float[] rgbDegree3Packed48B;
        }

        [Serializable]
        private sealed class U3Fixtures
        {
            public string spzV3Sh3AntialiasBase64;
            public int spzV3ExpectedPoints;
            public int spzV3ExpectedShDegree;
            public bool spzV3ExpectedAntialiased;
            public float[] spzV3ExpectedPt1QuatXYZW;
            public string khrGsplatRawSh3GlbBase64;
            public string khrGsplatSpz2GlbBase64;
            public string maliciousExternalUriGlbBase64;
            public string nonSplatMeshGlbBase64;
        }

        private string _tempDir;
        private GameObject _hostGo;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiU3Splat_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (_hostGo != null)
            {
                UnityEngine.Object.DestroyImmediate(_hostGo);
                _hostGo = null;
            }
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static U3GoldenDoc LoadGolden()
        {
            string path = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "..", "tests", "golden", "u3_gsplat_sh3_spz_glb_vectors.json"));
            Assert.That(File.Exists(path), Is.True, $"Missing U3 golden vector: {path}");
            var doc = JsonUtility.FromJson<U3GoldenDoc>(File.ReadAllText(path, Encoding.UTF8));
            Assert.That(doc, Is.Not.Null);
            Assert.That(doc.fixtures, Is.Not.Null);
            Assert.That(doc.sh3PackingVector, Is.Not.Null);
            return doc;
        }

        [Test]
        public void SplatShL3Packed_MatchesGolden48ByteLayoutAndEvaluationAcrossViewDirections()
        {
            U3GoldenDoc golden = LoadGolden();

            Assert.That(Marshal.SizeOf<SplatGpuData>(), Is.EqualTo(golden.caps.splatGpuDataStrideBytes));
            Assert.That(Marshal.SizeOf<SplatShL1Packed>(), Is.EqualTo(golden.caps.splatShL1PackedStrideBytes));
            Assert.That(Marshal.SizeOf<SplatShL3Packed>(), Is.EqualTo(golden.caps.splatShL3PackedStrideBytes));

            // Parse the raw SH3 GLB fixture whose point 0 carries exact coeffs15x3
            byte[] rawGlb = Convert.FromBase64String(golden.fixtures.khrGsplatRawSh3GlbBase64);
            Assert.That(GaussianSplatGltfParser.TryParseGlbBytes(rawGlb, out GaussianSplatAsset asset, out string err, "golden_raw_sh3"), Is.True, err);
            Assert.That(asset.Count, Is.EqualTo(2));
            Assert.That(asset.ShDegree, Is.EqualTo(3));
            Assert.That(asset.HasShL3, Is.True);
            Assert.That(asset.HasShL1, Is.True);

            SplatShL3Packed p0 = asset.ShL3[0];
            uint[] actualWords =
            {
                p0.W0, p0.W1, p0.W2, p0.W3, p0.W4, p0.W5,
                p0.W6, p0.W7, p0.W8, p0.W9, p0.W10, p0.W11
            };
            Assert.That(actualWords, Is.EqualTo(golden.sh3PackingVector.expectedPackedWords12));
            Assert.That(p0.GetByte(45), Is.EqualTo((byte)golden.sh3PackingVector.expectedScaleBytes[0]));
            Assert.That(p0.GetByte(46), Is.EqualTo((byte)golden.sh3PackingVector.expectedScaleBytes[1]));
            Assert.That(p0.GetByte(47), Is.EqualTo((byte)golden.sh3PackingVector.expectedScaleBytes[2]));

            Vector3 dc = new Vector3(
                golden.sh3PackingVector.dcRgb[0],
                golden.sh3PackingVector.dcRgb[1],
                golden.sh3PackingVector.dcRgb[2]);

            foreach (U3EvalDir dir in golden.sh3PackingVector.evalDirections)
            {
                Vector3 vd = new Vector3(dir.viewDir[0], dir.viewDir[1], dir.viewDir[2]);
                Vector3 got = SplatShL3Packed.EvaluateShRgb(dc, in p0, vd, shDegree: 3);
                Assert.That(got.x, Is.EqualTo(dir.rgbDegree3Packed48B[0]).Within(1e-3f));
                Assert.That(got.y, Is.EqualTo(dir.rgbDegree3Packed48B[1]).Within(1e-3f));
                Assert.That(got.z, Is.EqualTo(dir.rgbDegree3Packed48B[2]).Within(1e-3f));
                Assert.That(Mathf.Abs(got.x - dir.rgbDegree3Exact[0]), Is.LessThanOrEqualTo(golden.caps.maxPackedQuantizationError));
                Assert.That(Mathf.Abs(got.y - dir.rgbDegree3Exact[1]), Is.LessThanOrEqualTo(golden.caps.maxPackedQuantizationError));
                Assert.That(Mathf.Abs(got.z - dir.rgbDegree3Exact[2]), Is.LessThanOrEqualTo(golden.caps.maxPackedQuantizationError));
            }
        }

        [Test]
        public void SpzV3Sh3AndKhrSpz2Glb_DecodeFullSh3AntialiasAndQuaternions_AndRejectMaliciousGlb()
        {
            U3GoldenDoc golden = LoadGolden();

            // 1. SPZ v3 SH3 + antialias flag + descending smallest-three quaternion
            byte[] spzBytes = Convert.FromBase64String(golden.fixtures.spzV3Sh3AntialiasBase64);
            Assert.That(GaussianSplatParser.TryParseSpzBytes(spzBytes, out GaussianSplatAsset spzAsset, out string spzErr, "golden_spz_v3"), Is.True, spzErr);
            Assert.That(spzAsset.Count, Is.EqualTo(golden.fixtures.spzV3ExpectedPoints));
            Assert.That(spzAsset.ShDegree, Is.EqualTo(golden.fixtures.spzV3ExpectedShDegree));
            Assert.That(spzAsset.Antialiased, Is.EqualTo(golden.fixtures.spzV3ExpectedAntialiased));
            Assert.That(spzAsset.HasShL3, Is.True);
            Assert.That(spzAsset.HasShL1, Is.True);

            Vector4 q1 = spzAsset.Splats[1].Rotation;
            Assert.That(q1.x, Is.EqualTo(golden.fixtures.spzV3ExpectedPt1QuatXYZW[0]).Within(0.01f));
            Assert.That(q1.y, Is.EqualTo(golden.fixtures.spzV3ExpectedPt1QuatXYZW[1]).Within(0.01f));
            Assert.That(q1.z, Is.EqualTo(golden.fixtures.spzV3ExpectedPt1QuatXYZW[2]).Within(0.01f));
            Assert.That(q1.w, Is.EqualTo(golden.fixtures.spzV3ExpectedPt1QuatXYZW[3]).Within(0.01f));

            // 2. KHR_gaussian_splatting_compression_spz_2 embedded SPZ GLB
            byte[] spz2Glb = Convert.FromBase64String(golden.fixtures.khrGsplatSpz2GlbBase64);
            Assert.That(GaussianSplatGltfParser.TryParseGlbBytes(spz2Glb, out GaussianSplatAsset spz2Asset, out string spz2Err, "golden_spz2_glb"), Is.True, spz2Err);
            Assert.That(spz2Asset.Count, Is.EqualTo(2));
            Assert.That(spz2Asset.ShDegree, Is.EqualTo(3));
            Assert.That(spz2Asset.Antialiased, Is.True);
            Assert.That(spz2Asset.ShL3[0].W0, Is.EqualTo(spzAsset.ShL3[0].W0));
            Assert.That(spz2Asset.ShL3[0].W11, Is.EqualTo(spzAsset.ShL3[0].W11));

            // 3. Security rejections: external URI SSRF & non-splat triangle mesh
            byte[] malGlb = Convert.FromBase64String(golden.fixtures.maliciousExternalUriGlbBase64);
            Assert.That(GaussianSplatGltfParser.TryParseGlbBytes(malGlb, out _, out string malErr), Is.False);
            Assert.That(malErr, Does.Contain("URI").IgnoreCase.Or.Contain("forbidden").IgnoreCase);

            byte[] nonSplatGlb = Convert.FromBase64String(golden.fixtures.nonSplatMeshGlbBase64);
            Assert.That(GaussianSplatGltfParser.TryParseGlbBytes(nonSplatGlb, out _, out string nonSplatErr), Is.False);
            Assert.That(nonSplatErr, Does.Contain("KHR_gaussian_splatting").IgnoreCase);
        }

        [Test]
        public void PlyFull45RestSh3_DecodesShDegree3AndUploadsToGpuRendererWithDepthOcclusion()
        {
            byte[] plyBytes = BuildSyntheticSh3Ply(4);
            Assert.That(GaussianSplatParser.TryParsePlyBytes(plyBytes, out GaussianSplatAsset plyAsset, out string plyErr, "sh3_ply"), Is.True, plyErr);
            Assert.That(plyAsset.Count, Is.EqualTo(4));
            Assert.That(plyAsset.ShDegree, Is.EqualTo(3));
            Assert.That(plyAsset.HasShL3, Is.True);
            Assert.That(plyAsset.HasShL1, Is.True);

            // Verify shader queue invariant (2950 < 2990 MiyukiContactShadow)
            Shader splatShader = Shader.Find(GaussianSplatRenderer.ShaderName);
            Assert.That(splatShader, Is.Not.Null);
            Assert.That(splatShader.renderQueue, Is.EqualTo(2950));

            _hostGo = new GameObject("U3SplatRendererHost");
            var renderer = _hostGo.AddComponent<GaussianSplatRenderer>();
            Assert.That(renderer.LoadSplats(plyAsset), Is.True);
            Assert.That(renderer.ShDegree, Is.EqualTo(3));
            Assert.That(renderer.HasShL3, Is.True);
            Assert.That(renderer.HasShL1, Is.True);
            Assert.That(renderer.DepthOcclusionEnabled, Is.True);

            renderer.SetDepthOcclusion(false, 0.14f);
            Assert.That(renderer.DepthOcclusionEnabled, Is.False);
            Assert.That(renderer.DepthOcclusionSoftness, Is.EqualTo(0.14f).Within(1e-4f));

            renderer.SetDepthOcclusion(true, float.NaN);
            Assert.That(renderer.DepthOcclusionEnabled, Is.True);
            Assert.That(renderer.DepthOcclusionSoftness, Is.EqualTo(0.06f).Within(1e-4f));
        }

        [Test]
        public void CreatorModPackAndLanMesh_AcceptKhrGaussianSplattingGlbAndRejectExternalUriGlb()
        {
            U3GoldenDoc golden = LoadGolden();

            // LAN Mesh allowlist + staged .part validation
            Assert.That(LanMeshProtocol.IsSafeAssetFileName("balcony_sh3.glb", LanMeshCaps.AssetKindSplatRoom), Is.True);
            Assert.That(LanMeshProtocol.IsSafeAssetFileName("balcony_sh3.gltf", LanMeshCaps.AssetKindSplatRoom), Is.True);
            Assert.That(LanMeshProtocol.IsSafeAssetFileName("../evil.glb", LanMeshCaps.AssetKindSplatRoom), Is.False);

            string stagedValid = Path.Combine(_tempDir, "staged_room.part");
            File.WriteAllBytes(stagedValid, Convert.FromBase64String(golden.fixtures.khrGsplatSpz2GlbBase64));
            Assert.That(LanContinuousMeshSyncService.ValidateCompletedBinaryAsset(stagedValid, LanMeshCaps.AssetKindSplatRoom, "room_sh3.glb", out string valErr), Is.True, valErr);

            string stagedMalicious = Path.Combine(_tempDir, "staged_evil.part");
            File.WriteAllBytes(stagedMalicious, Convert.FromBase64String(golden.fixtures.maliciousExternalUriGlbBase64));
            Assert.That(LanContinuousMeshSyncService.ValidateCompletedBinaryAsset(stagedMalicious, LanMeshCaps.AssetKindSplatRoom, "evil.glb", out _), Is.False);

            // CreatorModPackService zip import with valid KHR_gaussian_splatting .glb
            string modRoot = Path.Combine(_tempDir, "mods");
            using var modSvc = new CreatorModPackService(storage: null, modPacksRootOverride: modRoot);

            string validZip = Path.Combine(_tempDir, "khr_room.miyukipack");
            CreateModPackZip(validZip, "room_sh3.glb", Convert.FromBase64String(golden.fixtures.khrGsplatRawSh3GlbBase64));
            Assert.That(modSvc.ImportPack(validZip, out ModPackSummaryDto summary, out string impErr, autoApplySplatRoom: false), Is.True, impErr);
            Assert.That(summary.kind, Is.EqualTo("SplatRoom"));

            // CreatorModPackService rejects non-splat mesh .glb masquerading inside pack
            string badZip = Path.Combine(_tempDir, "fake_mesh.miyukipack");
            CreateModPackZip(badZip, "fake.glb", Convert.FromBase64String(golden.fixtures.nonSplatMeshGlbBase64));
            Assert.That(modSvc.ImportPack(badZip, out _, out string badErr, autoApplySplatRoom: false), Is.False);
            Assert.That(badErr, Does.Contain("KHR_gaussian_splatting").IgnoreCase);
        }

        [Test]
        public void CriticRegressions_DeepJsonNesting_SpzDecimation_NegativeByteStride_AndShaderFloatDegree()
        {
            U3GoldenDoc golden = LoadGolden();

            // C3: Deeply nested JSON (>64 levels, 10,000 brackets) rejected cleanly without StackOverflowException
            string deepJson = "{\"a\":" + new string('[', 10000) + new string(']', 10000) + "}";
            Assert.That(ModularGlbValidator.ValidateJsonDepthAndStructuralCap(deepJson, out string depthErr), Is.False);
            Assert.That(depthErr, Does.Contain("depth").IgnoreCase);
            Assert.That(GaussianSplatGltfParser.TryParseGltfJsonBytes(Encoding.UTF8.GetBytes(deepJson), out _, out string gltfDepthErr), Is.False);
            Assert.That(gltfDepthErr, Does.Contain("depth").IgnoreCase);

            // H2: SPZ stride decimation runs cleanly when maxSplatCount < numPoints
            byte[] spzBytes = Convert.FromBase64String(golden.fixtures.spzV3Sh3AntialiasBase64);
            Assert.That(GaussianSplatParser.TryParseSpzBytes(spzBytes, out GaussianSplatAsset decimated, out string decErr, "dec", maxSplatCount: 1), Is.True, decErr);
            Assert.That(decimated.Count, Is.EqualTo(1));
            Assert.That(decimated.DecimationStride, Is.EqualTo(2));

            // M4: Explicit negative byteStride must be rejected
            string negStrideGltf = "{\"asset\":{\"version\":\"2.0\"},\"extensionsUsed\":[\"KHR_gaussian_splatting\"]," +
                "\"buffers\":[{\"byteLength\":12,\"uri\":\"data:application/octet-stream;base64,AAAAAAAAAAAAAAAA\"}]," +
                "\"bufferViews\":[{\"buffer\":0,\"byteOffset\":0,\"byteLength\":12,\"byteStride\":-4}]," +
                "\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":1,\"type\":\"VEC3\"}]," +
                "\"meshes\":[{\"primitives\":[{\"mode\":0,\"attributes\":{\"POSITION\":0},\"extensions\":{\"KHR_gaussian_splatting\":{}}}]}]}";
            Assert.That(GaussianSplatGltfParser.TryParseGltfJsonBytes(Encoding.UTF8.GetBytes(negStrideGltf), out _, out string strideErr), Is.False);
            Assert.That(strideErr, Does.Contain("byteStride").IgnoreCase);

            // C1 & H3: Verify MiyukiGaussianSplat.shader uses float _ShDegree (not int) and _ZTestMode
            string shaderPath = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "..", "packages-shared", "com.joyfulpascal.miyuki.core", "Shaders", "MiyukiGaussianSplat.shader"));
            string shaderSrc = File.ReadAllText(shaderPath, Encoding.UTF8);
            Assert.That(shaderSrc, Does.Contain("float _ShDegree;"));
            Assert.That(shaderSrc, Does.Not.Contain("int _ShDegree;"));
            Assert.That(shaderSrc, Does.Contain("ZTest [_ZTestMode]"));
        }

        private static void CreateModPackZip(string zipPath, string glbEntryName, byte[] glbBytes)
        {
            using var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write);
            using var archive = new ZipArchive(fs, ZipArchiveMode.Create);
            var manifestEntry = archive.CreateEntry("pack.json");
            using (var sw = new StreamWriter(manifestEntry.Open(), Encoding.UTF8))
            {
                sw.Write("{\"packId\":\"u3_khr_room\",\"name\":\"U3 KHR Room\",\"author\":\"Test\",\"version\":\"1.0.0\",\"splatRoomFile\":\"" + glbEntryName + "\"}");
            }
            var assetEntry = archive.CreateEntry(glbEntryName);
            using (var s = assetEntry.Open())
            {
                s.Write(glbBytes, 0, glbBytes.Length);
            }
        }

        private static byte[] BuildSyntheticSh3Ply(int count)
        {
            var sb = new StringBuilder();
            sb.Append("ply\nformat binary_little_endian 1.0\n");
            sb.Append($"element vertex {count}\n");
            sb.Append("property float x\nproperty float y\nproperty float z\n");
            sb.Append("property float scale_0\nproperty float scale_1\nproperty float scale_2\n");
            sb.Append("property float rot_0\nproperty float rot_1\nproperty float rot_2\nproperty float rot_3\n");
            sb.Append("property float f_dc_0\nproperty float f_dc_1\nproperty float f_dc_2\n");
            sb.Append("property float opacity\n");
            for (int i = 0; i < 45; i++)
            {
                sb.Append($"property float f_rest_{i}\n");
            }
            sb.Append("end_header\n");

            using var ms = new MemoryStream();
            byte[] header = Encoding.ASCII.GetBytes(sb.ToString());
            ms.Write(header, 0, header.Length);
            using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
            for (int v = 0; v < count; v++)
            {
                bw.Write((float)v * 0.2f);
                bw.Write(0.5f + v * 0.1f);
                bw.Write(-1.5f);
                bw.Write(-2.0f); bw.Write(-2.0f); bw.Write(-2.0f);
                bw.Write(1f); bw.Write(0f); bw.Write(0f); bw.Write(0f);
                bw.Write(0.2f); bw.Write(0.1f); bw.Write(0.3f);
                bw.Write(2.0f);
                for (int i = 0; i < 45; i++)
                {
                    bw.Write(((i % 7) - 3) * 0.08f);
                }
            }
            bw.Flush();
            return ms.ToArray();
        }
    }
}
