using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioU3SplatParityTests
    {
        [Serializable]
        private sealed class U3GoldenDoc
        {
            public U3Fixtures fixtures;
        }

        [Serializable]
        private sealed class U3Fixtures
        {
            public string spzV3Sh3AntialiasBase64;
            public string khrGsplatRawSh3GlbBase64;
            public string khrGsplatSpz2GlbBase64;
            public string maliciousExternalUriGlbBase64;
        }

        private GameObject _hostGo;

        [TearDown]
        public void TearDown()
        {
            if (_hostGo != null)
            {
                UnityEngine.Object.DestroyImmediate(_hostGo);
                _hostGo = null;
            }
        }

        [Test]
        public void StudioCore_ParsesU3SpzSh3AndKhrGlb_UploadsShL3_AndPreserves11BaselineConstants()
        {
            // Verify all 11 Studio URP Baseline* constants remain untouched
            Assert.That(MiyukiUrpSetup.BaselineTonemappingMode, Is.EqualTo(TonemappingMode.Neutral));
            Assert.That(MiyukiUrpSetup.BaselineBloomThreshold, Is.EqualTo(0.88f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineBloomIntensity, Is.EqualTo(0.65f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineBloomScatter, Is.EqualTo(0.65f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineVignetteIntensity, Is.EqualTo(0.24f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineDofMode, Is.EqualTo(DepthOfFieldMode.Gaussian));
            Assert.That(MiyukiUrpSetup.BaselineDofGaussianStart, Is.EqualTo(1.8f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineDofGaussianEnd, Is.EqualTo(4.5f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineKeyIntensity, Is.EqualTo(1.45f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineFillIntensity, Is.EqualTo(0.75f).Within(1e-5f));
            Assert.That(MiyukiUrpSetup.BaselineRimIntensity, Is.EqualTo(0.85f).Within(1e-5f));

            Assert.That(Marshal.SizeOf<SplatShL3Packed>(), Is.EqualTo(48));

            string goldenPath = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "..", "tests", "golden", "u3_gsplat_sh3_spz_glb_vectors.json"));
            Assert.That(File.Exists(goldenPath), Is.True);
            var golden = JsonUtility.FromJson<U3GoldenDoc>(File.ReadAllText(goldenPath, Encoding.UTF8));

            byte[] spz = Convert.FromBase64String(golden.fixtures.spzV3Sh3AntialiasBase64);
            Assert.That(GaussianSplatParser.TryParseSpzBytes(spz, out GaussianSplatAsset spzAsset, out string spzErr), Is.True, spzErr);
            Assert.That(spzAsset.ShDegree, Is.EqualTo(3));
            Assert.That(spzAsset.Antialiased, Is.True);
            Assert.That(spzAsset.HasShL3, Is.True);

            byte[] glb = Convert.FromBase64String(golden.fixtures.khrGsplatRawSh3GlbBase64);
            Assert.That(GaussianSplatGltfParser.TryParseGlbBytes(glb, out GaussianSplatAsset glbAsset, out string glbErr), Is.True, glbErr);
            Assert.That(glbAsset.ShDegree, Is.EqualTo(3));
            Assert.That(glbAsset.HasShL3, Is.True);

            byte[] spz2 = Convert.FromBase64String(golden.fixtures.khrGsplatSpz2GlbBase64);
            Assert.That(GaussianSplatGltfParser.TryParseGlbBytes(spz2, out GaussianSplatAsset spz2Asset, out string spz2Err), Is.True, spz2Err);
            Assert.That(spz2Asset.ShDegree, Is.EqualTo(3));

            byte[] evil = Convert.FromBase64String(golden.fixtures.maliciousExternalUriGlbBase64);
            Assert.That(GaussianSplatGltfParser.TryParseGlbBytes(evil, out _, out _), Is.False);

            Shader splatShader = Shader.Find(GaussianSplatRenderer.ShaderName);
            Assert.That(splatShader, Is.Not.Null);
            Assert.That(splatShader.renderQueue, Is.EqualTo(2950));

            _hostGo = new GameObject("StudioU3SplatHost");
            var renderer = _hostGo.AddComponent<GaussianSplatRenderer>();
            Assert.That(renderer.LoadSplats(glbAsset), Is.True);
            Assert.That(renderer.ShDegree, Is.EqualTo(3));
            Assert.That(renderer.HasShL3, Is.True);
            Assert.That(renderer.DepthOcclusionEnabled, Is.True);
        }
    }
}
