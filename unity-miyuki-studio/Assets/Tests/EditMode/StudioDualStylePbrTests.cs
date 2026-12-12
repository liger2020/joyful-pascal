using System;
using System.Collections.Generic;
using JoyfulPascal.Companion.Editor;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioDualStylePbrTests
    {
        private const string StudioScenePath = "Assets/Scenes/SampleScene.unity";

        private DefaultReflectionMode _prevReflectionMode;
        private Texture _prevReflectionTex;

        [SetUp]
        public void SetUp()
        {
            _prevReflectionMode = RenderSettings.defaultReflectionMode;
            _prevReflectionTex = RenderSettings.customReflectionTexture;
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            RenderSettings.defaultReflectionMode = _prevReflectionMode;
            RenderSettings.customReflectionTexture = _prevReflectionTex;
        }

        [Test]
        public void StudioPbrShaders_AreSupported_HaveZeroErrors_AndAreInAlwaysIncludedShaders()
        {
            MiyukiScenePopulator.EnsureCharacterShadersPreserved();

            string[] pbrShaderNames =
            {
                "JoyfulPascal/SemiRealisticSkinSSS",
                "JoyfulPascal/SemiRealisticHairAniso",
                "JoyfulPascal/SemiRealisticEyeCornea",
                "Universal Render Pipeline/Lit"
            };

            foreach (string sName in pbrShaderNames)
            {
                Shader shader = Shader.Find(sName);
                Assert.That(shader, Is.Not.Null, $"Studio missing shader: {sName}");
                Assert.That(shader.isSupported, Is.True, $"Studio shader unsupported: {sName}");
                Assert.That(ShaderUtil.ShaderHasError(shader), Is.False, $"Studio shader compilation error: {sName}");
            }

            UnityEngine.Object gsAsset = GraphicsSettings.GetGraphicsSettings();
            Assert.That(gsAsset, Is.Not.Null);
            var gsSo = new SerializedObject(gsAsset);
            SerializedProperty alwaysProp = gsSo.FindProperty("m_AlwaysIncludedShaders");
            Assert.That(alwaysProp, Is.Not.Null);

            var included = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < alwaysProp.arraySize; i++)
            {
                if (alwaysProp.GetArrayElementAtIndex(i).objectReferenceValue is Shader s)
                {
                    included.Add(s.name);
                }
            }

            foreach (string required in pbrShaderNames)
            {
                Assert.That(included.Contains(required), Is.True, $"Studio AlwaysIncludedShaders missing {required}");
            }
        }

        [Test]
        public void StudioUrpSetup_PreservesAll11BaselineConstants_AndTogglesNeutralAcesCleanly()
        {
            Assert.That(MiyukiUrpSetup.BaselineTonemappingMode, Is.EqualTo(TonemappingMode.Neutral));
            Assert.That(MiyukiUrpSetup.BaselineBloomThreshold, Is.EqualTo(0.88f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineBloomIntensity, Is.EqualTo(0.65f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineBloomScatter, Is.EqualTo(0.65f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineVignetteIntensity, Is.EqualTo(0.24f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineDofMode, Is.EqualTo(DepthOfFieldMode.Gaussian));
            Assert.That(MiyukiUrpSetup.BaselineDofGaussianStart, Is.EqualTo(1.8f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineDofGaussianEnd, Is.EqualTo(4.5f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineKeyIntensity, Is.EqualTo(1.45f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineFillIntensity, Is.EqualTo(0.75f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineRimIntensity, Is.EqualTo(0.85f).Within(0.001f));

            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var urpSetup = UnityEngine.Object.FindAnyObjectByType<MiyukiUrpSetup>();
            var volume = UnityEngine.Object.FindAnyObjectByType<Volume>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(urpSetup, Is.Not.Null);
            Assert.That(volume, Is.Not.Null);

            try
            {
                bridge.SetAvatarRenderStyle("Auto");
                Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.AnimeToon));
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);
                Assert.That(volume.sharedProfile.TryGet<Tonemapping>(out var tm), Is.True);
                Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.Neutral));

                bridge.SetAvatarRenderStyle("SemiRealisticPBR");
                Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.SemiRealisticPbr));
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.True);
                Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.ACES));
                Assert.That(bridge.IblProbeController, Is.Not.Null);
                Assert.That(bridge.IblProbeController.IsIblActive, Is.True);
                Assert.That(bridge.IblProbeController.ActiveCubemap.width, Is.EqualTo(64));

                bridge.SetWorkPeriod("Sunset");
                Assert.That(bridge.IblProbeController.LastWorkPeriod, Is.EqualTo(WorkPeriod.Sunset));

                bridge.SetAvatarRenderStyle("AnimeToon");
                Assert.That(bridge.ActiveRenderProfile, Is.EqualTo(ResolvedAvatarRenderProfile.AnimeToon));
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);
                Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.Neutral));
                Assert.That(bridge.IblProbeController.IsIblActive, Is.False);
            }
            finally
            {
                bridge.SetAvatarRenderStyle("Auto");
            }
        }
    }
}
