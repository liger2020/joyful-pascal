using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Miyuki.Core;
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

        private static byte[] BuildMinimalValidGlbVrm(string tag)
        {
            byte[] jsonBytes = System.Text.Encoding.UTF8.GetBytes($"{{\"asset\":{{\"version\":\"2.0\",\"generator\":\"{tag}\"}}}}");
            int paddedJsonLen = (jsonBytes.Length + 3) & ~3;
            int totalLen = 12 + 8 + paddedJsonLen;
            var glb = new byte[totalLen];
            glb[0] = (byte)'g'; glb[1] = (byte)'l'; glb[2] = (byte)'T'; glb[3] = (byte)'F';
            BitConverter.GetBytes(2u).CopyTo(glb, 4);
            BitConverter.GetBytes((uint)totalLen).CopyTo(glb, 8);
            BitConverter.GetBytes((uint)paddedJsonLen).CopyTo(glb, 12);
            glb[16] = (byte)'J'; glb[17] = (byte)'S'; glb[18] = (byte)'O'; glb[19] = (byte)'N';
            Buffer.BlockCopy(jsonBytes, 0, glb, 20, jsonBytes.Length);
            for (int i = jsonBytes.Length; i < paddedJsonLen; i++) glb[20 + i] = 0x20;
            return glb;
        }

        [Test]
        public void LoadCustomVrmAsync_FailedImport_PreservesExistingCachedModelAndCleansStaging()
        {
            string storageDir = Path.Combine(_tempDir, "custom_models");
            Directory.CreateDirectory(storageDir);
            string existingCachePath = Path.Combine(storageDir, VrmRuntimeAvatarLoader.CachedModelFileName);
            byte[] originalCacheBytes = BuildMinimalValidGlbVrm("orig_cache_1");
            File.WriteAllBytes(existingCachePath, originalCacheBytes);

            string badIncomingPath = Path.Combine(_tempDir, "broken_avatar.vrm");
            File.WriteAllBytes(badIncomingPath, BuildMinimalValidGlbVrm("bad_incoming"));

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
            byte[] originalCacheBytes = BuildMinimalValidGlbVrm("orig_cache_2");
            File.WriteAllBytes(existingCachePath, originalCacheBytes);

            string incomingPath = Path.Combine(_tempDir, "non_humanoid.vrm");
            File.WriteAllBytes(incomingPath, BuildMinimalValidGlbVrm("non_humanoid"));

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

        [Test]
        public void RetargetGestureClips_PreservesLowerBodyFlag_ScaledHipsPositions_AndNonCumulativeRotations()
        {
            var rigRoot = new GameObject("CustomSeatedRig");
            var hips = new GameObject("hips");
            hips.transform.SetParent(rigRoot.transform, false);
            hips.transform.localPosition = new Vector3(0f, 1.00f, 0f); // taller than 0.80m template
            var lowerArm = new GameObject("rightLowerArm");
            lowerArm.transform.SetParent(hips.transform, false);
            lowerArm.transform.localRotation = Quaternion.identity;

            try
            {
                Quaternion expectedLocalRot = Quaternion.Euler(30f, 0f, 0f);
                Quaternion cumulativeWorldRot = Quaternion.Euler(90f, 0f, 0f); // different from local!
                var templates = new List<MiyukiUnityBridge.GestureClipData>
                {
                    new MiyukiUnityBridge.GestureClipData
                    {
                        name = "Seated_Idle_Breathe",
                        duration = 1f,
                        loop = true,
                        includesLowerBodyPose = true,
                        tracks = new List<MiyukiUnityBridge.BonePoseTrack>
                        {
                            new MiyukiUnityBridge.BonePoseTrack
                            {
                                humanoidBone = "hips",
                                times = new[] { 0f, 1f },
                                rotations = new[] { Quaternion.identity, Quaternion.identity },
                                characterRotations = new[] { Quaternion.identity, Quaternion.identity },
                                localPositions = new[] { new Vector3(0f, 0.40f, -0.10f), new Vector3(0f, 0.42f, -0.10f) }
                            },
                            new MiyukiUnityBridge.BonePoseTrack
                            {
                                humanoidBone = "rightLowerArm",
                                times = new[] { 0f, 1f },
                                rotations = new[] { expectedLocalRot, expectedLocalRot },
                                characterRotations = new[] { cumulativeWorldRot, cumulativeWorldRot }
                            }
                        }
                    }
                };

                var retargeted = VrmRuntimeAvatarLoader.RetargetGestureClips(
                    templates,
                    rigRoot.transform,
                    animator: null,
                    vrm: null,
                    retargetFromCharacterSpace: true,
                    sourceRestHipsLocalPos: new Vector3(0f, 0.80f, 0f));

                Assert.That(retargeted.Count, Is.EqualTo(1));
                Assert.That(retargeted[0].includesLowerBodyPose, Is.True, "Seated lower-body flag must be preserved.");
                MiyukiUnityBridge.BonePoseTrack hipsTrack = retargeted[0].tracks[0];
                Assert.That(hipsTrack.localPositions, Is.Not.Null);
                Assert.That(hipsTrack.localPositions.Length, Is.EqualTo(2));
                // Source delta = (0.40 - 0.80) = -0.40; scale = 1.00/0.80 = 1.25 -> target = 1.00 - 0.50 = 0.50
                Assert.That(hipsTrack.localPositions[0].y, Is.EqualTo(0.50f).Within(0.002f));
                Assert.That(hipsTrack.localPositions[0].z, Is.EqualTo(-0.125f).Within(0.002f));

                // Lower-body GLB clip must use bone-local rotations, NOT cumulative characterRotations
                MiyukiUnityBridge.BonePoseTrack armTrack = retargeted[0].tracks[1];
                Assert.That(Quaternion.Angle(armTrack.rotations[0], expectedLocalRot), Is.LessThan(0.5f));
                Assert.That(Quaternion.Angle(armTrack.rotations[0], cumulativeWorldRot), Is.GreaterThan(45f));

                // Default reset path (retargetFromCharacterSpace: false) must clone localPositions & lower-body flag verbatim
                var defaultClips = VrmRuntimeAvatarLoader.RetargetGestureClips(
                    templates, rigRoot.transform, null, null, retargetFromCharacterSpace: false);
                Assert.That(defaultClips[0].includesLowerBodyPose, Is.True);
                Assert.That(defaultClips[0].tracks[0].localPositions[0].y, Is.EqualTo(0.40f).Within(0.001f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rigRoot);
            }
        }

        [Test]
        public void RebindAvatarRoot_UpdatesActivityControllerHandBones_AndResetsSipGripOffset()
        {
            var hostObj = new GameObject("RebindActivityHost");
            var oldAvatar = new GameObject("OldAvatar");
            oldAvatar.transform.SetParent(hostObj.transform, false);
            var oldHandR = new GameObject("J_Bip_R_Hand");
            oldHandR.transform.SetParent(oldAvatar.transform, false);

            var newAvatar = new GameObject("NewCustomAvatar");
            newAvatar.transform.SetParent(hostObj.transform, false);
            var newHips = new GameObject("J_Bip_C_Hips");
            newHips.transform.SetParent(newAvatar.transform, false);
            var newHandR = new GameObject("RightHand");
            newHandR.transform.SetParent(newHips.transform, false);

            try
            {
                var bridge = hostObj.AddComponent<MiyukiUnityBridge>();
                var activity = hostObj.AddComponent<MiyukiActivityController>();
                SetPrivateField(bridge, "avatarRoot", oldAvatar);
                SetPrivateField(bridge, "activityController", activity);
                bridge.RebindAvatarRoot(oldAvatar, null, new List<MiyukiUnityBridge.GestureClipData>());
                Assert.That(activity.RightHandBone, Is.EqualTo(oldHandR.transform));

                SetPrivateField(activity, "_hasSipGripOffset", true);
                Assert.That(activity.HasSipGripOffset, Is.True);

                bridge.RebindAvatarRoot(newAvatar, null, new List<MiyukiUnityBridge.GestureClipData>());
                Assert.That(bridge.AvatarRoot, Is.EqualTo(newAvatar));
                Assert.That(activity.RightHandBone, Is.EqualTo(newHandR.transform),
                    "RebindAvatarRoot must rebind MiyukiActivityController hand bones to the active avatar.");
                Assert.That(activity.HasSipGripOffset, Is.False,
                    "RebindAvatarRoot must invalidate stale teacup grip offset from the previous avatar.");
            }
            finally
            {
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
