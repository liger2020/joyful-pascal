using System;
using System.IO;
using System.Security.Cryptography;
using JoyfulPascal.Companion.Editor;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioDualStyleParityGateTests
    {
        private const string StudioScenePath = "Assets/Scenes/SampleScene.unity";

        private DefaultReflectionMode _prevReflectionMode;
        private Texture _prevReflectionTex;

        [SetUp]
        public void SetUp()
        {
            _prevReflectionMode = RenderSettings.defaultReflectionMode;
            _prevReflectionTex = RenderSettings.customReflectionTexture;
            Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", 0f);
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", 0f);
            RenderSettings.defaultReflectionMode = _prevReflectionMode;
            RenderSettings.customReflectionTexture = _prevReflectionTex;
        }

        [Test]
        public void StudioGate_ShaderParityAndRoomRealismAndStagesAndCalibrationAndDanceUnderPbr()
        {
            // Area 1: Consolidated shared shader single-source-of-truth + _MiyukiRoomRealismBlend
            string coreShaderPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "packages-shared", "com.joyfulpascal.miyuki.core", "Shaders", "MiyukiAnimeCelToon.shader"));
            string studioDupPath = Path.Combine(Application.dataPath, "Shaders", "MiyukiAnimeCelToon.shader");
            string desktopDupPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "unity-miyuki-desktop", "Assets", "Shaders", "MiyukiAnimeCelToon.shader"));
            Assert.That(File.Exists(coreShaderPath), Is.True, "Consolidated MiyukiAnimeCelToon.shader must live in packages-shared/com.joyfulpascal.miyuki.core/Shaders.");
            Assert.That(File.Exists(studioDupPath), Is.False, "Studio Assets/Shaders must not duplicate consolidated core shader.");
            Assert.That(File.Exists(desktopDupPath), Is.False, "Desktop Assets/Shaders must not duplicate consolidated core shader.");
            Shader celShader = Shader.Find("JoyfulPascal/AnimeCelToon");
            Assert.That(celShader, Is.Not.Null, "Consolidated JoyfulPascal/AnimeCelToon shader must resolve and compile.");
            Assert.That(celShader.isSupported, Is.True);

            EditorSceneManager.OpenScene(StudioScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            var backdrop = UnityEngine.Object.FindAnyObjectByType<MiyukiBackdropController>();
            var volume = UnityEngine.Object.FindAnyObjectByType<Volume>();
            Assert.That(bridge, Is.Not.Null);
            Assert.That(backdrop, Is.Not.Null);
            Assert.That(volume, Is.Not.Null);

            try
            {
                // Area 2: Stages + 4 Work Periods IBL
                bridge.SetBackdropPreset("Modern Loft");
                Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.ModernLoft));
                Assert.That(backdrop.ModernLoftRoot, Is.Not.Null);
                Assert.That(backdrop.ModernLoftRoot.activeSelf, Is.True);

                bridge.SetAvatarRenderStyle("SemiRealisticPBR");
                bridge.SetRoomRealismBlend(0.65f);
                Assert.That(Shader.GetGlobalFloat("_MiyukiRoomRealismBlend"), Is.EqualTo(0.65f).Within(0.001f));
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.True);
                Assert.That(volume.sharedProfile.TryGet<Tonemapping>(out var tm), Is.True);
                Assert.That(tm.mode.value, Is.EqualTo(TonemappingMode.ACES));

                bridge.SetWorkPeriod("Morning", immediate: true);
                Assert.That(bridge.IblProbeController.LastWorkPeriod, Is.EqualTo(WorkPeriod.Morning));
                bridge.SetWorkPeriod("Sunset", immediate: true);
                Assert.That(bridge.IblProbeController.LastWorkPeriod, Is.EqualTo(WorkPeriod.Sunset));

                bridge.SetBackdropPreset("Cafe Window");
                Assert.That(backdrop.ActivePreset, Is.EqualTo(StudioBackdropPreset.CafeWindow));
                Assert.That(backdrop.CafeWindowRoot, Is.Not.Null);
                Assert.That(backdrop.CafeWindowRoot.activeSelf, Is.True);

                // Area 3 & 4: Calibration + Teacup Grip drift < 0.002m
                bridge.SetBackdropPreset("Cozy Study Desk");
                AvatarCalibrationProfile auto = bridge.AutoCalibrateActiveAvatar();
                Assert.That(auto, Is.Not.Null);
                bridge.ApplyAvatarCalibration(new AvatarCalibrationProfile { teacupGripOffsetMeters = 0.05f });
                bridge.ActivityController.PreviewActivityAtTime(MiyukiActivityState.SippingTea, 2.0f);
                Assert.That(bridge.ActivityController.MeasureTeacupGripDriftMeters(), Is.LessThan(0.002f));

                // Area 5 & 6: Dance + Body Morphs + SpringBones under SemiRealisticPBR
                bridge.SetBodyProportions(0.75f, 0.50f, 0.65f, 0.45f);
                bridge.SettleSpringBonesForEditModePreview(steps: 10);
                bridge.DanceController.EnterDanceMode("idol");
                Assert.That(bridge.DanceController.IsDanceActive, Is.True);
                Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.True);
            }
            finally
            {
                bridge.DanceController?.ExitDanceMode();
                bridge.ApplyAvatarCalibration(new AvatarCalibrationProfile());
                bridge.SetBodyProportions(0f, 0f, 0f, 0f);
                bridge.SetBackdropPreset("Cozy Study Desk");
                bridge.SetAvatarRenderStyle("Auto");
                bridge.SetRoomRealismBlend(0f);
                bridge.SetWorkPeriod("Night", immediate: true);
            }
        }
    }
}
