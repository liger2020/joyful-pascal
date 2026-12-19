using System.IO;
using JoyfulPascal.Companion;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    public class Phase78StudioSyncTests
    {
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";

        [SetUp]
        public void OpenScene()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        [Test]
        public void StudioProject_HasKawaseBlur_CameraModalOffset_Keepsake_AndIntactBaselines()
        {
            Shader kawase = Shader.Find("JoyfulPascal/MiyukiKawaseBlur");
            Assert.That(kawase, Is.Not.Null, "Studio project must have MiyukiKawaseBlur.shader synced.");
            Assert.That(kawase.isSupported, Is.True);

            string frostedSrc = File.ReadAllText(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "packages-shared", "com.joyfulpascal.miyuki.core", "Shaders", "MiyukiFrostedGlassUI.shader")));
            Assert.That(frostedSrc, Does.Contain("_MiyukiBlurredSceneTex"));

            foreach (string path in new[] { "Assets/Settings/PC_Renderer.asset", "Assets/Settings/Mobile_Renderer.asset" })
            {
                var rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                Assert.That(rendererData, Is.Not.Null);
                bool hasKawase = false;
                if (rendererData.rendererFeatures != null)
                {
                    foreach (var f in rendererData.rendererFeatures)
                    {
                        if (f is MiyukiKawaseBlurRenderFeature)
                        {
                            hasKawase = f.isActive;
                            break;
                        }
                    }
                }
                Assert.That(hasKawase, Is.True, $"Studio {path} must register active MiyukiKawaseBlurRenderFeature.");
            }

            var camDir = Object.FindAnyObjectByType<MiyukiCameraDirector>();
            Assert.That(camDir, Is.Not.Null);
            camDir.SetScreenHorizontalOffset(MiyukiCameraDirector.DefaultModalHorizontalOffsetMeters, immediate: true);
            Assert.That(camDir.ScreenHorizontalOffset, Is.EqualTo(0.16f).Within(0.001f));
            camDir.SetScreenHorizontalOffset(0f, immediate: true);

            var backdrop = Object.FindAnyObjectByType<MiyukiBackdropController>();
            Assert.That(backdrop, Is.Not.Null);
            backdrop.SetSnowflakeKeepsakeUnlocked(true);
            Assert.That(backdrop.IsSnowflakeKeepsakeUnlocked, Is.True);
            Assert.That(backdrop.SnowflakeKeepsakeRoot, Is.Not.Null);
            backdrop.SetSnowflakeKeepsakeUnlocked(false);

            // Preserve Baseline* constants in MiyukiUrpSetup
            Assert.That(MiyukiUrpSetup.BaselineTonemappingMode, Is.EqualTo(TonemappingMode.Neutral));
            Assert.That(MiyukiUrpSetup.BaselineBloomThreshold, Is.EqualTo(0.88f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineBloomIntensity, Is.EqualTo(0.65f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineVignetteIntensity, Is.EqualTo(0.24f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineDofMode, Is.EqualTo(DepthOfFieldMode.Gaussian));
            Assert.That(MiyukiUrpSetup.BaselineDofGaussianStart, Is.EqualTo(1.8f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineDofGaussianEnd, Is.EqualTo(4.5f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineKeyIntensity, Is.EqualTo(1.45f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineFillIntensity, Is.EqualTo(0.75f).Within(0.001f));
            Assert.That(MiyukiUrpSetup.BaselineRimIntensity, Is.EqualTo(0.85f).Within(0.001f));
        }
    }
}
