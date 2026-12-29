using System.Collections.Generic;
using System.Runtime.InteropServices;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioF6LumenMirrorParityTests
    {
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
        public void StudioCore_F6LumenMirror_Preserves11BaselineConstants_BypassesInBaselineMode_AndLoadsSsgiCompute()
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

            Assert.That(Marshal.SizeOf<Sh3ProbeGpuData>(), Is.EqualTo(144));

            // Verify Studio URP renderers register active MiyukiLumenMirrorRenderFeature
            foreach (string path in new[] { "Assets/Settings/PC_Renderer.asset", "Assets/Settings/Mobile_Renderer.asset" })
            {
                var rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                Assert.That(rendererData, Is.Not.Null, $"Expected Studio renderer asset at {path}.");
                bool hasLumen = false;
                if (rendererData.rendererFeatures != null)
                {
                    foreach (var f in rendererData.rendererFeatures)
                    {
                        if (f is MiyukiLumenMirrorRenderFeature && f.isActive)
                        {
                            hasLumen = true;
                            break;
                        }
                    }
                }
                Assert.That(hasLumen, Is.True, $"Studio {path} must register active MiyukiLumenMirrorRenderFeature.");
            }

            ComputeShader cs = Resources.Load<ComputeShader>(MiyukiLumenMirrorRenderFeature.ComputeShaderResourcePath);
            Assert.That(cs, Is.Not.Null);
            Assert.That(cs.HasKernel("CS_SsgiRaymarch"), Is.True);
            Assert.That(cs.HasKernel("CS_SsgiBilateralTemporal"), Is.True);

            // Studio Baseline Volume (ColorAdjustments.active == false) MUST bypass Lumen Mirror Light cleanly
            var volGo = new GameObject("StudioBaselineVolume");
            _created.Add(volGo);
            var vol = volGo.AddComponent<Volume>();
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            _created.Add(profile);
            var ca = profile.Add<ColorAdjustments>(true);
            ca.active = false;
            vol.sharedProfile = profile;

            var hostGo = new GameObject("StudioF6Host");
            _created.Add(hostGo);
            var ctrl = hostGo.AddComponent<MiyukiSh3ProbeGridController>();
            ctrl.BindContext(new MiyukiAvatarContext { IsPrimaryAvatar = true, AvatarRoot = hostGo, StudioVolume = vol });
            ctrl.SetConfiguredTier(LumenMirrorQualityTier.Ultra12Gb);
            ctrl.StepProbeGrid(forceFullBurst: true);

            Assert.That(ctrl.IsActive, Is.False, "Studio Baseline mode (ColorAdjustments.active=false) must bypass Lumen Mirror Light.");
            Assert.That(Shader.GetGlobalVector(MiyukiSh3ProbeGridController.ShaderIdLumenMirrorConfig).x, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(MiyukiLumenMirrorRenderFeature.RuntimeSsgiEnabled, Is.False);

            // Re-enabling calibrated look activates Lumen Mirror Light cleanly
            ca.active = true;
            ctrl.StepProbeGrid(forceFullBurst: true);
            Assert.That(ctrl.IsActive, Is.True);
            Assert.That(ctrl.ActiveProbeCount, Is.EqualTo(256));
            Assert.That(Shader.GetGlobalVector(MiyukiSh3ProbeGridController.ShaderIdLumenMirrorConfig).x, Is.EqualTo(1f).Within(1e-4f));
        }
    }
}
