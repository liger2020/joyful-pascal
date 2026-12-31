using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioF1DeskWindow3DParityTests
    {
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
        }

        [Test]
        public void StudioBridge_F1DeskWindow3D_Preserves11BaselineConstants_AppliesOffAxis_AndHardYieldsInBaseline()
        {
            // All 11 Studio URP Baseline* constants untouched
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

            var camGo = new GameObject("StudioF1ParityCam");
            _created.Add(camGo);
            Camera cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 28f;
            cam.aspect = 16f / 9f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 100f;
            cam.transform.position = new Vector3(0f, 1.12f, 1.88f);
            cam.transform.LookAt(new Vector3(0f, 0.90f, 0.06f));

            var root = new GameObject("StudioF1ParityRoot");
            _created.Add(root);
            var bridge = root.AddComponent<MiyukiUnityBridge>();
            var field = typeof(MiyukiUnityBridge).GetField("mainCamera", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            field?.SetValue(bridge, cam);

            var activeState = new DeskWindow3DEffectiveState
            {
                IsActive = true,
                RequestedMode = DeskWindow3DMode.OffAxis2DWindow,
                EffectiveMode = DeskWindow3DMode.OffAxis2DWindow,
                FilteredHeadPose = new ViewerHeadPose { X = 0.14f, Y = 0.04f, Z = 0.55f, IsValid = true },
                DepthStrength01 = 0.8f,
                ComfortIpdMeters = 0.050f,
                LateralScale01 = 1f
            };

            bridge.ApplyDeskWindow3D(in activeState);
            Assert.That(bridge.IsDeskWindow3DActive, Is.True);
            Assert.That(bridge.DeskWindowProjectionController, Is.Not.Null);
            Assert.That(DeskWindow3DSolver.IsProjectionMatrixFinite(cam.projectionMatrix), Is.True);

            // Hard-yield in Studio Baseline mode restores clean symmetric projection
            bool appliedInBaseline = bridge.DeskWindowProjectionController.ApplyPostCameraStep(
                cam,
                new Vector3(0f, 0.90f, 0.06f),
                isStudioBaselineLocked: true,
                isAsmrHeadRest: false,
                isOverlayFraming: false,
                hasExternalCameraOverride: false,
                isDanceOrGroupDance: false,
                isHoloChalkVisible: false);
            Assert.That(appliedInBaseline, Is.False);
            Assert.That(bridge.DeskWindowProjectionController.LastYieldReason, Is.EqualTo("StudioBaseline"));

            bridge.ClearDeskWindow3D();
            Assert.That(bridge.IsDeskWindow3DActive, Is.False);
        }
    }
}
