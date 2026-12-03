using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using NUnit.Framework;
using UniVRM10;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class OverlayAlphaAndVrmLoaderTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiM1VrmLoaderTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [Test]
        public void SetDesktopOverlayMode_DisablesHdrMsaaPostProcessing_AndRestoresStudio()
        {
            var camObj = new GameObject("OverlayTestCam");
            var cam = camObj.AddComponent<Camera>();
            var urpCam = camObj.AddComponent<UniversalAdditionalCameraData>();
            cam.allowHDR = true;
            cam.allowMSAA = true;
            urpCam.renderPostProcessing = true;

            var roomObj = new GameObject("StudioRoom");
            var shadowObj = new GameObject("ShadowPlane");
            var hostObj = new GameObject("BridgeHost");

            try
            {
                var bridge = hostObj.AddComponent<MiyukiUnityBridge>();
                SetPrivateField(bridge, "mainCamera", cam);
                SetPrivateField(bridge, "studioBackdrop", roomObj);
                SetPrivateField(bridge, "shadowCatcherPlane", shadowObj);

                bridge.SetDesktopOverlayMode(true);
                Assert.That(bridge.IsOverlayMode, Is.True);
                Assert.That(cam.allowHDR, Is.False);
                Assert.That(cam.allowMSAA, Is.False);
                Assert.That(urpCam.renderPostProcessing, Is.False);
                Assert.That(cam.clearFlags, Is.EqualTo(CameraClearFlags.SolidColor));
                Assert.That(cam.backgroundColor, Is.EqualTo(new Color(0f, 0f, 0f, 0f)));
                Assert.That(roomObj.activeSelf, Is.False);
                Assert.That(shadowObj.activeSelf, Is.False);

                bridge.SetDesktopOverlayMode(false);
                Assert.That(bridge.IsOverlayMode, Is.False);
                Assert.That(cam.allowHDR, Is.True);
                Assert.That(cam.allowMSAA, Is.True);
                Assert.That(urpCam.renderPostProcessing, Is.True);
                Assert.That(roomObj.activeSelf, Is.True);
                Assert.That(shadowObj.activeSelf, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(hostObj);
                UnityEngine.Object.DestroyImmediate(shadowObj);
                UnityEngine.Object.DestroyImmediate(roomObj);
                UnityEngine.Object.DestroyImmediate(camObj);
            }
        }

        [Test]
        public void ComputeRetargetedLocalRotation_PreservesCharacterSpaceRotationAcrossDifferentRestAxes()
        {
            Quaternion qChar = Quaternion.Normalize(Quaternion.Euler(22f, -35f, 48f));

            // Rig A: identity rest bone axes
            Quaternion rigALocal = Quaternion.identity;
            Quaternion rigAWorld = Quaternion.identity;
            Quaternion resultA = VrmRuntimeAvatarLoader.ComputeRetargetedLocalRotation(qChar, rigALocal, rigAWorld);

            // Rig B: rotated bone roll/local rest axes
            Quaternion rigBLocal = Quaternion.Normalize(Quaternion.Euler(15f, 90f, -45f));
            Quaternion rigBWorld = Quaternion.Normalize(Quaternion.Euler(-20f, 110f, 30f));
            Quaternion resultB = VrmRuntimeAvatarLoader.ComputeRetargetedLocalRotation(qChar, rigBLocal, rigBWorld);

            Quaternion deltaWorldA = rigAWorld * (Quaternion.Inverse(rigALocal) * resultA) * Quaternion.Inverse(rigAWorld);
            Quaternion deltaWorldB = rigBWorld * (Quaternion.Inverse(rigBLocal) * resultB) * Quaternion.Inverse(rigBWorld);

            Assert.That(Quaternion.Angle(qChar, deltaWorldA), Is.LessThan(0.05f));
            Assert.That(Quaternion.Angle(qChar, deltaWorldB), Is.LessThan(0.05f));
        }

        [Test]
        public void LoadCustomVrmAsync_FailedImport_PreservesExistingCachedModelAndCleansStaging()
        {
            string storageDir = Path.Combine(_tempDir, "custom_models");
            Directory.CreateDirectory(storageDir);
            string existingCachePath = Path.Combine(storageDir, VrmRuntimeAvatarLoader.CachedModelFileName);
            byte[] originalCacheBytes = { (byte)'g', (byte)'l', (byte)'T', (byte)'F', 2, 0, 0, 0, 42, 99 };
            File.WriteAllBytes(existingCachePath, originalCacheBytes);

            string badIncomingPath = Path.Combine(_tempDir, "broken_avatar.vrm");
            File.WriteAllBytes(badIncomingPath, new byte[] { (byte)'g', (byte)'l', (byte)'T', (byte)'F', 2, 0, 0, 0, 1, 2 });

            var hostObj = new GameObject("LoaderHost");
            var defaultAvatar = new GameObject("DefaultAvatar");
            try
            {
                var bridge = hostObj.AddComponent<MiyukiUnityBridge>();
                var bus = new CompanionEventBus();
                var loader = new VrmRuntimeAvatarLoader(
                    bridge,
                    bus,
                    customStorageDirectory: storageDir,
                    defaultAvatarRoot: defaultAvatar,
                    customVrmLoader: (_, _) => Task.FromException<Vrm10Instance>(new InvalidDataException("Simulated corrupt VRM")));

                AvatarLoadResult result = loader.LoadCustomVrmAsync(badIncomingPath, CancellationToken.None).GetAwaiter().GetResult();

                Assert.That(result.Success, Is.False);
                Assert.That(File.ReadAllBytes(existingCachePath), Is.EqualTo(originalCacheBytes));
                Assert.That(Directory.GetFiles(storageDir, "staging_*.vrm"), Is.Empty);
                Assert.That(defaultAvatar.activeSelf, Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(defaultAvatar);
                UnityEngine.Object.DestroyImmediate(hostObj);
            }
        }

        [Test]
        public void LoadCustomVrmAsync_NonHumanoidRig_RejectsWithoutOverwritingCacheAndDestroysPendingRoot()
        {
            string storageDir = Path.Combine(_tempDir, "custom_models");
            Directory.CreateDirectory(storageDir);
            string existingCachePath = Path.Combine(storageDir, VrmRuntimeAvatarLoader.CachedModelFileName);
            byte[] originalCacheBytes = { (byte)'g', (byte)'l', (byte)'T', (byte)'F', 2, 0, 0, 0, 77 };
            File.WriteAllBytes(existingCachePath, originalCacheBytes);

            string incomingPath = Path.Combine(_tempDir, "non_humanoid.vrm");
            File.WriteAllBytes(incomingPath, new byte[] { (byte)'g', (byte)'l', (byte)'T', (byte)'F', 2, 0, 0, 0, 9 });

            var hostObj = new GameObject("LoaderHost");
            var defaultAvatar = new GameObject("DefaultAvatar");
            GameObject spawnedInvalidObj = null;

            try
            {
                var bridge = hostObj.AddComponent<MiyukiUnityBridge>();
                var loader = new VrmRuntimeAvatarLoader(
                    bridge,
                    new CompanionEventBus(),
                    customStorageDirectory: storageDir,
                    defaultAvatarRoot: defaultAvatar,
                    customVrmLoader: (_, _) =>
                    {
                        spawnedInvalidObj = new GameObject("InvalidCustomVrm");
                        var vrm = spawnedInvalidObj.AddComponent<Vrm10Instance>();
                        return Task.FromResult(vrm);
                    });

                AvatarLoadResult result = loader.LoadCustomVrmAsync(incomingPath, CancellationToken.None).GetAwaiter().GetResult();

                Assert.That(result.Success, Is.False);
                Assert.That(result.ErrorMessage, Does.Contain("Humanoid").IgnoreCase);
                Assert.That(spawnedInvalidObj == null, Is.True);
                Assert.That(File.ReadAllBytes(existingCachePath), Is.EqualTo(originalCacheBytes));
                Assert.That(Directory.GetFiles(storageDir, "staging_*.vrm"), Is.Empty);
            }
            finally
            {
                if (spawnedInvalidObj != null) UnityEngine.Object.DestroyImmediate(spawnedInvalidObj);
                UnityEngine.Object.DestroyImmediate(defaultAvatar);
                UnityEngine.Object.DestroyImmediate(hostObj);
            }
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            var field = target.GetType().GetField(
                fieldName,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"Expected private field '{fieldName}' on {target.GetType().Name}");
            field.SetValue(target, value);
        }
    }
}
