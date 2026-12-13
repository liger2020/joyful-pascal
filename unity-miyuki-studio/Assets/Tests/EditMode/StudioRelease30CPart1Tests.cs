using System;
using System.Collections.Generic;
using System.Reflection;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Companion.Tests.EditMode
{
    [TestFixture]
    public sealed class StudioRelease30CPart1Tests
    {
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        private sealed class FakeLivePoseProvider : ILivePoseOverrideProvider
        {
            public bool IsLivePoseOverrideActive { get; set; }
            public LivePoseFrame NextFrame = new LivePoseFrame();

            public bool TrySampleLivePose(out LivePoseFrame frame)
            {
                frame = NextFrame;
                return IsLivePoseOverrideActive && frame != null;
            }
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", 0f);
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();
        }

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            _created.Add(obj);
            return obj;
        }

        [Test]
        public void StudioBridge_NightBalconyPhotoLightingFreezeLivePoseAndCleanCapture_ParityContract()
        {
            Assert.That(MiyukiBackdropController.ParsePreset("Night Balcony"), Is.EqualTo(StudioBackdropPreset.NightBalcony));
            Assert.That(MiyukiBackdropController.NormalizePresetName("night_balcony"), Is.EqualTo("Night Balcony"));
            Assert.That(GroupFormationLibrary.GetStageBounds(GroupStageBoundsPreset.NightBalcony).MinZ, Is.GreaterThanOrEqualTo(-1.8f));

            var mainCamGo = Track(new GameObject("StudioMainCam"));
            var mainCam = mainCamGo.AddComponent<Camera>();
            mainCam.cullingMask = -1;
            mainCam.clearFlags = CameraClearFlags.SolidColor;
            mainCam.backgroundColor = new Color(0.08f, 0.10f, 0.18f, 1f);
            mainCamGo.tag = "MainCamera";
            var urpMain = mainCamGo.AddComponent<UniversalAdditionalCameraData>();

            var uiCamGo = Track(new GameObject("MiyukiUiOverlayCamera"));
            var uiCam = uiCamGo.AddComponent<Camera>();
            var urpUi = uiCamGo.AddComponent<UniversalAdditionalCameraData>();
            urpUi.renderType = CameraRenderType.Overlay;
            uiCam.enabled = true;
            urpMain.cameraStack.Add(uiCam);

            var keyLightGo = Track(new GameObject("StudioKeyLight"));
            var keyLight = keyLightGo.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            keyLight.intensity = 1.0f;

            var bridgeGo = Track(new GameObject("StudioBridgeHost"));
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            typeof(MiyukiUnityBridge).GetField("mainCamera", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, mainCam);
            typeof(MiyukiUnityBridge).GetField("keyLight", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bridge, keyLight);

            bridge.SetBackdropPreset("Night Balcony");
            Assert.That(bridge.CurrentBackdropPreset, Is.EqualTo("Night Balcony"));

            bridge.SetPoseFrozen(true);
            Assert.That(bridge.IsPoseFrozen, Is.True);
            bridge.SetPoseFrozen(false);
            Assert.That(bridge.IsPoseFrozen, Is.False);

            bridge.SetPhotoLightingOverride(2.3f, 20f, 35f, 1.5f, new Color(0.9f, 0.8f, 1f), 0.75f);
            Assert.That(keyLight.intensity, Is.EqualTo(2.3f).Within(0.01f));
            bridge.ClearPhotoLightingOverride();

            var provider = new FakeLivePoseProvider
            {
                IsLivePoseOverrideActive = true,
                NextFrame = new LivePoseFrame { HipsOffset = new Vector3(0f, 0.01f, 0f), Happy = 0.6f }
            };
            bridge.SetLivePoseOverrideProvider(provider);
            Assert.That(provider.TrySampleLivePose(out LivePoseFrame f), Is.True);
            Assert.That(f.Happy, Is.EqualTo(0.6f).Within(1e-4f));
            bridge.SetLivePoseOverrideProvider(null);

            byte[] rgb = bridge.CaptureCleanRenderTextureRgb24(64, 36);
            Assert.That(rgb.Length, Is.EqualTo(64 * 36 * 3));
            Assert.That((mainCam.cullingMask & (1 << 5)) != 0, Is.True);
            Assert.That(uiCam.enabled, Is.True);

            byte[] png = bridge.CaptureCleanPngBytes(64, 36);
            Assert.That(png.Length, Is.GreaterThan(32));
            Assert.That(png[0], Is.EqualTo(0x89));
            Assert.That(png[1], Is.EqualTo(0x50));
            Assert.That((mainCam.cullingMask & (1 << 5)) != 0, Is.True);
            Assert.That(uiCam.enabled, Is.True);

            var groupGo = Track(new GameObject("StudioGroupDanceHost"));
            var groupDir = groupGo.AddComponent<GroupDanceDirector>();
            groupDir.SetPoseFrozen(true);
            Assert.That(groupDir.IsPoseFrozen, Is.True);
            groupDir.SetPoseFrozen(false);
            Assert.That(groupDir.IsPoseFrozen, Is.False);
        }
    }
}
