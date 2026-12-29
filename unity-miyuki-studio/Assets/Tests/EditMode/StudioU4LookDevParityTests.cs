using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioU4LookDevParityTests
    {
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown()
        {
            Shader.SetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdFaceMicroDetailWeights, Vector4.zero);
            Shader.SetGlobalVector(MiyukiLookDevShaderLabApplier.ShaderIdFaceMicroDetailScale, new Vector4(0.45f, 0.35f, 0.25f, 0f));
            Shader.SetGlobalFloat(MiyukiLookDevShaderLabApplier.ShaderIdLookDevRimScale, 1f);

            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
        }

        [Test]
        public void StudioCore_U4SdfMicroDetailAndShaderLab_PreserveAll11BaselineConstantsAndMultiAvatarIsolation()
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

            // Shared core FaceMicroDetailEvaluator parity
            var happy = FaceMicroDetailEvaluator.Evaluate(
                new Dictionary<string, float>
                {
                    { "mouthSmileLeft", 0.80f }, { "mouthSmileRight", 0.80f },
                    { "cheekSquintLeft", 0.60f }, { "cheekSquintRight", 0.60f },
                    { "eyeSquintLeft", 0.30f }, { "eyeSquintRight", 0.30f }
                },
                new Dictionary<string, float> { { "happy", 0.90f } },
                new Dictionary<string, float> { { "softCatSmile", 0.40f }, { "cheekBlush", 0.20f } });
            Assert.That(happy.SmileDimple, Is.EqualTo(1.0f).Within(1e-4f));
            Assert.That(happy.CheekBlush, Is.EqualTo(0.548f).Within(1e-4f));
            Assert.That(happy.TearMeniscus, Is.EqualTo(0.183f).Within(1e-4f));

            // Shared core RuntimeFaceSdfBaker parity
            Color32[] pixels = RuntimeFaceSdfBaker.BakeSyntheticHemisphere(64, 36);
            Assert.That(pixels.Length, Is.EqualTo(64 * 64));
            Color32 rCheek = pixels[(int)(0.42f * 64) * 64 + (int)(0.72f * 64)];
            Color32 lCheek = pixels[(int)(0.42f * 64) * 64 + (int)(0.28f * 64)];
            Assert.That(rCheek.r, Is.GreaterThan(lCheek.r));

            // Shared core LookDevShaderLabApplier non-destructive apply/reset + secondary avatar isolation
            var go = new GameObject("StudioU4Avatar");
            _created.Add(go);
            var primaryCtx = new MiyukiAvatarContext { IsPrimaryAvatar = true, AvatarRoot = go };

            var preset = LookDevShaderLabPresetCatalog.CreatePreset(LookDevShaderLabPresetCatalog.PresetWarmGolden);
            MiyukiLookDevShaderLabApplier.ApplyProfile(go, preset, primaryCtx, useSharedMaterials: true);
            Assert.That(Shader.GetGlobalFloat(MiyukiLookDevShaderLabApplier.ShaderIdLookDevRimScale), Is.EqualTo(preset.rimIntensityScale).Within(1e-4f));

            var secGo = new GameObject("StudioU4Secondary");
            _created.Add(secGo);
            var secCtx = new MiyukiAvatarContext { IsPrimaryAvatar = false, AvatarRoot = secGo };
            var neon = LookDevShaderLabPresetCatalog.CreatePreset(LookDevShaderLabPresetCatalog.PresetMidnightNeon);
            MiyukiLookDevShaderLabApplier.ApplyProfile(secGo, neon, secCtx, useSharedMaterials: true);
            Assert.That(Shader.GetGlobalFloat(MiyukiLookDevShaderLabApplier.ShaderIdLookDevRimScale), Is.EqualTo(preset.rimIntensityScale).Within(1e-4f));

            MiyukiLookDevShaderLabApplier.ResetToCalibrated(go, primaryCtx);
            Assert.That(Shader.GetGlobalVector(MiyukiLookDevShaderLabApplier.ShaderIdFaceMicroDetailScale).w, Is.EqualTo(0f).Within(1e-5f));
        }
    }
}
