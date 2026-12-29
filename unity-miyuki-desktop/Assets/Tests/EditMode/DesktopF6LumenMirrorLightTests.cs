using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopF6LumenMirrorLightTests
    {
        [Serializable] private sealed class GoldenVecLight { public float[] dir; public float[] color; }
        [Serializable] private sealed class GoldenEvalNormal { public string name; public float[] normal; public float[] expected; }
        [Serializable] private sealed class GoldenSh3Section { public float tolerance; public GoldenVecLight[] directional_lights; public GoldenEvalNormal[] eval_normals; }
        [Serializable] private sealed class GoldenCelCase { public string name; public float[] rgb; public float[] expected; }
        [Serializable] private sealed class GoldenCelSection { public float band_softness; public float tolerance; public GoldenCelCase[] cases; }
        [Serializable] private sealed class GoldenTintCase { public float[] input; public float[] expected; }
        [Serializable] private sealed class GoldenTintSection { public float max_deviation; public GoldenTintCase[] cases; }
        [Serializable] private sealed class GoldenF6Doc
        {
            public string feature_id;
            public GoldenSh3Section sh3_irradiance;
            public GoldenCelSection cel_quantizer_3band;
            public GoldenTintSection external_tint_clamp;
        }

        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown()
        {
            MiyukiSh3ProbeGridController.ClearGlobalUniforms();
            MiyukiLumenMirrorRenderFeature.DisableRuntime();
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
        }

        [Test]
        public void F6_Sh3StructLayout_IrradianceProjection_And3BandCelQuantizer_MatchGoldenVectors()
        {
            Assert.That(Marshal.SizeOf<Sh3ProbeGpuData>(), Is.EqualTo(144));

            string goldenPath = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "..", "tests", "golden", "f6_lumen_mirror_light_vectors.json"));
            Assert.That(File.Exists(goldenPath), Is.True);
            var doc = JsonUtility.FromJson<GoldenF6Doc>(File.ReadAllText(goldenPath, Encoding.UTF8));
            Assert.That(doc, Is.Not.Null);
            Assert.That(doc.feature_id, Is.EqualTo("F6"));

            // 1. Exact L2 SH3 directional irradiance golden vectors (all 5 eval_normals within tolerance)
            var basis = new float[9];
            var probe = default(Sh3ProbeGpuData);
            foreach (var l in doc.sh3_irradiance.directional_lights)
            {
                LumenMirrorLightMath.AddDirectionalLightToProbe(
                    ref probe,
                    new Vector3(l.dir[0], l.dir[1], l.dir[2]),
                    new Color(l.color[0], l.color[1], l.color[2]),
                    basis);
            }

            Assert.That(doc.sh3_irradiance.eval_normals.Length, Is.EqualTo(5));
            float shTol = doc.sh3_irradiance.tolerance;
            foreach (var item in doc.sh3_irradiance.eval_normals)
            {
                Color got = LumenMirrorLightMath.EvaluateProbeIrradiance(
                    in probe,
                    new Vector3(item.normal[0], item.normal[1], item.normal[2]),
                    basis);
                Assert.That(got.r, Is.EqualTo(item.expected[0]).Within(shTol), $"SH3 {item.name}.r");
                Assert.That(got.g, Is.EqualTo(item.expected[1]).Within(shTol), $"SH3 {item.name}.g");
                Assert.That(got.b, Is.EqualTo(item.expected[2]).Within(shTol), $"SH3 {item.name}.b");
            }

            // 2. Exact analytical 3-band Anime cel quantizer golden vectors (all 8 cases within tolerance)
            Assert.That(doc.cel_quantizer_3band.cases.Length, Is.EqualTo(8));
            float celTol = doc.cel_quantizer_3band.tolerance;
            float softness = doc.cel_quantizer_3band.band_softness;
            foreach (var c in doc.cel_quantizer_3band.cases)
            {
                Color got = LumenMirrorLightMath.QuantizeAnimeCelRadiance3Band(
                    new Color(c.rgb[0], c.rgb[1], c.rgb[2]),
                    softness);
                Assert.That(got.r, Is.EqualTo(c.expected[0]).Within(celTol), $"Cel3 {c.name}.r");
                Assert.That(got.g, Is.EqualTo(c.expected[1]).Within(celTol), $"Cel3 {c.name}.g");
                Assert.That(got.b, Is.EqualTo(c.expected[2]).Within(celTol), $"Cel3 {c.name}.b");
            }

            float prev = -1f;
            for (int i = 1; i <= 100; i++)
            {
                float v = i / 100f;
                Color q = LumenMirrorLightMath.QuantizeAnimeCelRadiance3Band(new Color(v, v, v), softness);
                Assert.That(q.r, Is.GreaterThanOrEqualTo(prev - 1e-5f));
                prev = q.r;
            }

            // 3. External ambient tint strict <= +/-18% clamping & NaN/Inf safety
            float maxDev = doc.external_tint_clamp.max_deviation;
            foreach (var tc in doc.external_tint_clamp.cases)
            {
                Color got = LumenMirrorLightMath.ClampExternalBounceTint(
                    new Color(tc.input[0], tc.input[1], tc.input[2]),
                    maxDev);
                Assert.That(got.r, Is.EqualTo(tc.expected[0]).Within(1e-4f));
                Assert.That(got.g, Is.EqualTo(tc.expected[1]).Within(1e-4f));
                Assert.That(got.b, Is.EqualTo(tc.expected[2]).Within(1e-4f));
            }

            Color clampedNan = LumenMirrorLightMath.ClampExternalBounceTint(new Color(2.5f, 0.2f, float.NaN));
            Assert.That(clampedNan.r, Is.EqualTo(1.18f).Within(1e-5f));
            Assert.That(clampedNan.g, Is.EqualTo(0.82f).Within(1e-5f));
            Assert.That(clampedNan.b, Is.EqualTo(1.00f).Within(1e-5f));

            // 4. Tier alias normalization parity
            Assert.That(LookDevShaderLabPresetCatalog.NormalizeLumenTier("Off"), Is.EqualTo("EcoOff"));
            Assert.That(LookDevShaderLabPresetCatalog.NormalizeLumenTier("Ultra"), Is.EqualTo("Ultra12Gb"));
            Assert.That(LookDevShaderLabPresetCatalog.NormalizeLumenTier("Balanced"), Is.EqualTo("Balanced8Gb"));
            Assert.That(LookDevShaderLabPresetCatalog.NormalizeLumenTier("Compact"), Is.EqualTo("Compact6Gb"));
        }

        [Test]
        public void F6_TierMatrix_RendererFeatureRegistration_ComputeShaderResource_AndProbeGridLifecycle()
        {
            // Verify MiyukiLumenMirrorRenderFeature is registered and active on Desktop URP renderers
            foreach (string path in new[] { "Assets/Settings/PC_Renderer.asset", "Assets/Settings/Mobile_Renderer.asset" })
            {
                var rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                Assert.That(rendererData, Is.Not.Null, $"Expected renderer asset at {path}.");
                bool found = false;
                if (rendererData.rendererFeatures != null)
                {
                    foreach (var f in rendererData.rendererFeatures)
                    {
                        if (f is MiyukiLumenMirrorRenderFeature && f.isActive)
                        {
                            found = true;
                            break;
                        }
                    }
                }
                Assert.That(found, Is.True, $"{path} must have an active MiyukiLumenMirrorRenderFeature.");
            }

            // Tier resolution matrix
            LumenMirrorTierSpec ultra = LumenMirrorLightMath.ResolveTierSpec(LumenMirrorQualityTier.Auto, "Desktop12Gb", "Performance", "nominal", true);
            Assert.That(ultra.EffectiveTier, Is.EqualTo(LumenMirrorQualityTier.Ultra12Gb));
            Assert.That(ultra.ProbeCount, Is.EqualTo(256));
            Assert.That(ultra.SsgiEnabled, Is.True);

            LumenMirrorTierSpec bal = LumenMirrorLightMath.ResolveTierSpec(LumenMirrorQualityTier.Auto, "Laptop8Gb", "Balanced", "nominal", true);
            Assert.That(bal.EffectiveTier, Is.EqualTo(LumenMirrorQualityTier.Balanced8Gb));
            Assert.That(bal.ProbeCount, Is.EqualTo(108));
            Assert.That(bal.SsgiRayCount, Is.EqualTo(4));

            LumenMirrorTierSpec comp = LumenMirrorLightMath.ResolveTierSpec(LumenMirrorQualityTier.Auto, "Longevity6Gb", "Survival6Gb", "nominal", true);
            Assert.That(comp.EffectiveTier, Is.EqualTo(LumenMirrorQualityTier.Compact6Gb));
            Assert.That(comp.ProbeCount, Is.EqualTo(48));
            Assert.That(comp.SsgiEnabled, Is.False);

            LumenMirrorTierSpec cold = LumenMirrorLightMath.ResolveTierSpec(LumenMirrorQualityTier.Auto, "Desktop12Gb", "ColdHibernated", "nominal", true);
            Assert.That(cold.EffectiveTier, Is.EqualTo(LumenMirrorQualityTier.EcoOff));
            Assert.That(cold.ProbeCount, Is.EqualTo(0));
            Assert.That(cold.SsgiEnabled, Is.False);

            // Compute shader resource presence & kernels
            ComputeShader cs = Resources.Load<ComputeShader>(MiyukiLumenMirrorRenderFeature.ComputeShaderResourcePath);
            Assert.That(cs, Is.Not.Null, "MiyukiSsgiLite.compute must load from Resources/Shaders/MiyukiSsgiLite.");
            Assert.That(cs.HasKernel("CS_SsgiRaymarch"), Is.True);
            Assert.That(cs.HasKernel("CS_SsgiBilateralTemporal"), Is.True);

            // Live controller allocation, external tint clamp, EcoOff 0B release, and secondary avatar isolation
            var go = new GameObject("F6ProbeHost");
            _created.Add(go);
            var ctrl = go.AddComponent<MiyukiSh3ProbeGridController>();
            var primaryCtx = new MiyukiAvatarContext { IsPrimaryAvatar = true, AvatarRoot = go };
            ctrl.BindContext(primaryCtx);
            ctrl.SetConfiguredTier(LumenMirrorQualityTier.Ultra12Gb);
            ctrl.StepProbeGrid(forceFullBurst: true);

            Assert.That(ctrl.ActiveProbeCount, Is.EqualTo(256));
            Assert.That(Shader.GetGlobalVector(MiyukiSh3ProbeGridController.ShaderIdLumenMirrorConfig).x, Is.EqualTo(1f).Within(1e-4f));

            Color warmBefore = ctrl.SampleProbeGridCpu(new Vector3(0f, 1.2f, 0f), Vector3.up);
            Assert.That(warmBefore.r + warmBefore.g + warmBefore.b, Is.GreaterThan(0.05f));

            // Secondary avatar MUST NOT overwrite global uniforms
            var secGo = new GameObject("F6SecondaryHost");
            _created.Add(secGo);
            var secCtrl = secGo.AddComponent<MiyukiSh3ProbeGridController>();
            secCtrl.BindContext(new MiyukiAvatarContext { IsPrimaryAvatar = false, AvatarRoot = secGo });
            secCtrl.SetConfiguredTier(LumenMirrorQualityTier.EcoOff);
            Assert.That(Shader.GetGlobalVector(MiyukiSh3ProbeGridController.ShaderIdLumenMirrorConfig).x, Is.EqualTo(1f).Within(1e-4f),
                "Secondary avatar disabling its grid must not clear primary avatar's global Lumen Mirror config.");

            // ColdHibernated drops primary grid cleanly to 0 probes & disables SSGI
            ctrl.SetConfiguredTier(LumenMirrorQualityTier.Auto);
            ctrl.SetHardwareBudgetHints("Desktop12Gb", "ColdHibernated");
            Assert.That(ctrl.ActiveProbeCount, Is.EqualTo(0));
            Assert.That(MiyukiLumenMirrorRenderFeature.RuntimeSsgiEnabled, Is.False);
            Assert.That(Shader.GetGlobalVector(MiyukiSh3ProbeGridController.ShaderIdLumenMirrorConfig).x, Is.EqualTo(0f).Within(1e-4f));
        }
    }
}
