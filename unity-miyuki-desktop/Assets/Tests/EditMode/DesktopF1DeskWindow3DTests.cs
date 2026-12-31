using System;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    public sealed class DesktopF1DeskWindow3DTests
    {
        private sealed class FakeHeadTrackWebcamProvider : IWebcamPoseProvider, IWebcamHeadTrackDeviceProvider
        {
            public bool IsRunning { get; private set; }
            public bool MirrorFlip { get; set; }
            public string LastError => string.Empty;
            public bool FailStarts;
            public string LastDeviceRequested { get; private set; } = string.Empty;
            public int StartCount { get; private set; }
            public int StopCount { get; private set; }
            public event Action<LivePoseFrame> OnPoseFrameReceived;

            private LivePoseFrame _queued;

            public bool Start(string source = "0", int fps = 30, string recordNpzPath = null)
            {
                return StartWithDevice(source, fps, "cuda", recordNpzPath);
            }

            public bool StartWithDevice(string source = "0", int fps = 30, string device = "cuda", string recordNpzPath = null)
            {
                LastDeviceRequested = device;
                StartCount++;
                if (FailStarts)
                {
                    IsRunning = false;
                    return false;
                }
                IsRunning = true;
                return true;
            }

            public void Stop()
            {
                if (IsRunning) StopCount++;
                IsRunning = false;
                _queued = null;
            }

            public void PushFrame(LivePoseFrame frame)
            {
                _queued = frame;
                OnPoseFrameReceived?.Invoke(frame);
            }

            public bool TryDequeueLatestFrame(out LivePoseFrame frame)
            {
                frame = _queued;
                _queued = null;
                return frame != null;
            }

            public void Dispose() => Stop();
        }

        private sealed class FakeStereoDisplayProbe : IWin32StereoDisplayProbe
        {
            public Win32DisplayStereoInfo Info = Win32DisplayStereoInfo.Standard2D();
            public Win32DisplayStereoInfo ProbeActiveDisplayStereoInfo() => Info;
        }

        private sealed class InMemoryDeskWindow3DStorage : IDeskWindow3DStorage
        {
            public DeskWindow3DPreferences Saved = new DeskWindow3DPreferences();
            public int SaveCount;
            public DeskWindow3DPreferences LoadDeskWindow3DPreferences() => Saved.Clone();
            public void SaveDeskWindow3DPreferences(DeskWindow3DPreferences prefs)
            {
                Saved = DeskWindow3DPreferences.Sanitize(prefs);
                SaveCount++;
            }
        }

        private static string FindGoldenPath()
        {
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            return Path.Combine(dir, "tests", "golden", "f1_desk_window_3d_vectors.json");
        }

        [Test]
        public void GoldenVectors_MatchKooimaOffAxisAndComfortStereoExactParity()
        {
            string path = FindGoldenPath();
            Assert.IsTrue(File.Exists(path), $"Missing golden vector file at {path}");
            string json = File.ReadAllText(path);
            Assert.IsTrue(MiniJson.TryDeserialize(json, out object rootObj, out _));
            var root = rootObj as Dictionary<string, object>;
            Assert.IsNotNull(root);

            var frustumCases = root["frustumCases"] as List<object>;
            Assert.IsNotNull(frustumCases);
            Assert.GreaterOrEqual(frustumCases.Count, 5);

            foreach (object obj in frustumCases)
            {
                var c = obj as Dictionary<string, object>;
                string name = c["name"].ToString();
                var inp = c["input"] as Dictionary<string, object>;
                var exp = c["expected"] as Dictionary<string, object>;

                KooimaFrustumResult got = DeskWindow3DSolver.SolveOffAxisFrustum(
                    Convert.ToSingle(inp["dx"]),
                    Convert.ToSingle(inp["dy"]),
                    Convert.ToSingle(inp["dz"]),
                    Convert.ToSingle(inp["fovDeg"]),
                    Convert.ToSingle(inp["aspect"]),
                    Convert.ToSingle(inp["near"]),
                    Convert.ToSingle(inp["far"]),
                    Convert.ToSingle(inp["convDist"]));

                Assert.IsTrue(got.IsActive, name);
                Assert.IsTrue(DeskWindow3DSolver.IsProjectionMatrixFinite(got.ProjectionMatrix), name);
                Assert.Less(got.Left, got.Right, name);
                Assert.Less(got.Bottom, got.Top, name);
                Assert.AreEqual(Convert.ToSingle(exp["left"]), got.Left, 1e-4f, $"{name}.left");
                Assert.AreEqual(Convert.ToSingle(exp["right"]), got.Right, 1e-4f, $"{name}.right");
                Assert.AreEqual(Convert.ToSingle(exp["bottom"]), got.Bottom, 1e-4f, $"{name}.bottom");
                Assert.AreEqual(Convert.ToSingle(exp["top"]), got.Top, 1e-4f, $"{name}.top");
                Assert.AreEqual(Convert.ToSingle(exp["eyeOffsetX"]), got.EyeOffsetLocal.x, 1e-4f, $"{name}.eyeOffsetX");
                Assert.AreEqual(Convert.ToSingle(exp["eyeOffsetY"]), got.EyeOffsetLocal.y, 1e-4f, $"{name}.eyeOffsetY");
                Assert.AreEqual(Convert.ToSingle(exp["eyeOffsetZ"]), got.EyeOffsetLocal.z, 1e-4f, $"{name}.eyeOffsetZ");

                if (name == "neutral_symmetric_identity")
                {
                    Matrix4x4 symmetric = Matrix4x4.Perspective(
                        Convert.ToSingle(inp["fovDeg"]),
                        Convert.ToSingle(inp["aspect"]),
                        Convert.ToSingle(inp["near"]),
                        Convert.ToSingle(inp["far"]));
                    for (int r = 0; r < 4; r++)
                    {
                        for (int col = 0; col < 4; col++)
                        {
                            Assert.AreEqual(symmetric[r, col], got.ProjectionMatrix[r, col], 1e-4f, $"Symmetric identity [{r},{col}]");
                        }
                    }
                }
            }

            var stereoCases = root["stereoCases"] as List<object>;
            Assert.IsNotNull(stereoCases);
            foreach (object obj in stereoCases)
            {
                var c = obj as Dictionary<string, object>;
                string name = c["name"].ToString();
                var inp = c["input"] as Dictionary<string, object>;
                var exp = c["expected"] as Dictionary<string, object>;

                StereoKooimaPairResult pair = DeskWindow3DSolver.SolveStereoPair(
                    Convert.ToSingle(inp["dx"]),
                    Convert.ToSingle(inp["dy"]),
                    Convert.ToSingle(inp["dz"]),
                    Convert.ToSingle(inp["requestedIpdMeters"]),
                    Convert.ToSingle(inp["fovDeg"]),
                    Convert.ToSingle(inp["aspect"]),
                    Convert.ToSingle(inp["near"]),
                    Convert.ToSingle(inp["far"]),
                    Convert.ToSingle(inp["convDist"]));

                Assert.GreaterOrEqual(pair.ClampedPhysicalIpdMeters, DeskWindow3DSolver.MinIpdMeters - 1e-5f, name);
                Assert.LessOrEqual(pair.ClampedPhysicalIpdMeters, DeskWindow3DSolver.MaxIpdMeters + 1e-5f, name);
                Assert.LessOrEqual(pair.DisparityScreenFraction, DeskWindow3DSolver.MaxScreenDisparityFraction + 1e-5f, name);
                Assert.AreEqual(Convert.ToSingle(exp["clampedPhysicalIpdMeters"]), pair.ClampedPhysicalIpdMeters, 1e-4f, $"{name}.ipd");
                Assert.AreEqual(Convert.ToSingle(exp["disparityScreenFraction"]), pair.DisparityScreenFraction, 1e-4f, $"{name}.disp");
                Assert.AreEqual(Convert.ToBoolean(exp["isDisparityClamped"]), pair.IsDisparityClamped, $"{name}.clamped");
            }
        }

        [Test]
        public void Solver_HandlesNaNAndInfinityGracefullyWithFiniteProjection()
        {
            KooimaFrustumResult res = DeskWindow3DSolver.SolveOffAxisFrustum(
                float.NaN, float.PositiveInfinity, float.NegativeInfinity,
                float.NaN, 0f, -5f, float.NaN, float.NaN);

            Assert.IsTrue(res.IsActive);
            Assert.IsTrue(DeskWindow3DSolver.IsProjectionMatrixFinite(res.ProjectionMatrix));
            Assert.Less(res.Left, res.Right);
            Assert.Less(res.Bottom, res.Top);
        }

        [Test]
        public void ProjectionController_ZeroDriftAcross30Steps_AndHardYieldsOnPriorityModes()
        {
            var go = new GameObject("F1ProjTestCam");
            try
            {
                Camera cam = go.AddComponent<Camera>();
                cam.fieldOfView = 28f;
                cam.aspect = 16f / 9f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 100f;
                Vector3 basePos = new Vector3(0f, 1.12f, 1.88f);
                cam.transform.position = basePos;
                cam.transform.LookAt(new Vector3(0f, 0.90f, 0.06f));

                var ctrl = go.AddComponent<MiyukiDeskWindowProjectionController>();
                ctrl.ConfigureCamera(cam);

                var state = new DeskWindow3DEffectiveState
                {
                    IsActive = true,
                    RequestedMode = DeskWindow3DMode.OffAxis2DWindow,
                    EffectiveMode = DeskWindow3DMode.OffAxis2DWindow,
                    FilteredHeadPose = new ViewerHeadPose { X = 0.16f, Y = 0.05f, Z = 0.52f, IsValid = true },
                    DepthStrength01 = 0.8f,
                    ComfortIpdMeters = 0.050f,
                    LateralScale01 = 1f
                };
                ctrl.SetDesiredState(in state);

                for (int i = 0; i < 30; i++)
                {
                    ctrl.RestoreBaseCameraPoseBeforeStep();
                    Assert.Less(Vector3.Distance(basePos, cam.transform.position), 1e-4f, $"Drift detected before frame {i}");
                    bool applied = ctrl.ApplyPostCameraStep(
                        cam,
                        new Vector3(0f, 0.90f, 0.06f),
                        isStudioBaselineLocked: false,
                        isAsmrHeadRest: false,
                        isOverlayFraming: false,
                        hasExternalCameraOverride: false,
                        isDanceOrGroupDance: false,
                        isHoloChalkVisible: false);
                    Assert.IsTrue(applied);
                    Assert.Greater(Vector3.Distance(basePos, cam.transform.position), 0.05f);
                }

                // HoloChalk reduces lateral shift to 50%
                float fullOffsetX = Mathf.Abs(ctrl.LastCenterFrustum.EyeOffsetLocal.x);
                ctrl.ApplyPostCameraStep(cam, new Vector3(0f, 0.90f, 0.06f), false, false, false, false, false, isHoloChalkVisible: true);
                float chalkOffsetX = Mathf.Abs(ctrl.LastCenterFrustum.EyeOffsetLocal.x);
                Assert.AreEqual(fullOffsetX * 0.5f, chalkOffsetX, 1e-3f);

                // Clean capture suspension temporarily restores basePos + symmetric projection and resumes cleanly
                var token = MiyukiDeskWindowProjectionController.SuspendForCleanCapture(cam);
                Assert.Less(Vector3.Distance(basePos, cam.transform.position), 1e-4f);
                Assert.IsFalse(ctrl.IsProjectionApplied);
                MiyukiDeskWindowProjectionController.ResumeAfterCleanCapture(in token);
                Assert.IsTrue(ctrl.IsProjectionApplied);

                // Mandatory yield matrix
                bool yieldedAsmr = ctrl.ApplyPostCameraStep(cam, new Vector3(0f, 0.90f, 0.06f), false, isAsmrHeadRest: true, false, false, false, false);
                Assert.IsFalse(yieldedAsmr);
                Assert.AreEqual("AsmrHeadRest", ctrl.LastYieldReason);
                Assert.Less(Vector3.Distance(basePos, cam.transform.position), 1e-4f);

                bool yieldedBaseline = ctrl.ApplyPostCameraStep(cam, new Vector3(0f, 0.90f, 0.06f), isStudioBaselineLocked: true, false, false, false, false, false);
                Assert.IsFalse(yieldedBaseline);
                Assert.AreEqual("StudioBaseline", ctrl.LastYieldReason);

                bool yieldedOverlay = ctrl.ApplyPostCameraStep(cam, new Vector3(0f, 0.90f, 0.06f), false, false, isOverlayFraming: true, false, false, false);
                Assert.IsFalse(yieldedOverlay);
                Assert.AreEqual("OverlayMode", ctrl.LastYieldReason);

                bool yieldedExt = ctrl.ApplyPostCameraStep(cam, new Vector3(0f, 0.90f, 0.06f), false, false, false, hasExternalCameraOverride: true, false, false);
                Assert.IsFalse(yieldedExt);
                Assert.AreEqual("ExternalCamera", ctrl.LastYieldReason);

                bool yieldedDance = ctrl.ApplyPostCameraStep(cam, new Vector3(0f, 0.90f, 0.06f), false, false, false, false, isDanceOrGroupDance: true, false);
                Assert.IsFalse(yieldedDance);
                Assert.AreEqual("DanceMode", ctrl.LastYieldReason);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void WebcamHeadOnlyConsumerLease_StreamsViewerHeadWithoutHijackingFullBody()
        {
            var provider = new FakeHeadTrackWebcamProvider();
            using var service = new WebcamPoseMirrorService(bridge: null, poseProvider: provider);

            Assert.IsTrue(service.AcquireHeadOnlyConsumer(DeskWindow3DService.WebcamHeadOnlyConsumerId, preferCpuDevice: true));
            Assert.AreEqual("cpu", provider.LastDeviceRequested);
            Assert.IsTrue(service.IsHeadOnlyStreamActive);
            Assert.IsFalse(service.IsMirrorEnabled);

            var frame = new LivePoseFrame
            {
                SchemaVersion = 2,
                HasViewerHeadPose = true,
                ViewerHeadPosMeters = new Vector3(0.12f, -0.03f, 0.55f),
                ViewerHeadEulerDeg = new Vector3(2f, -8f, 1f),
                ViewerHeadConfidence = 0.92f,
                TimestampMs = 1000L
            };
            provider.PushFrame(frame);

            // CRITICAL: Full-body override MUST remain false so Miyuki's animations are never hijacked!
            Assert.IsFalse(service.IsLivePoseOverrideActive);
            Assert.IsFalse(service.TrySampleLivePose(out _));

            Assert.IsTrue(service.TryPeekLatestViewerHead(out ViewerHeadPose pose));
            Assert.IsTrue(pose.IsValid);
            Assert.AreEqual(0.12f, pose.X, 1e-4f);
            Assert.AreEqual(-0.03f, pose.Y, 1e-4f);
            Assert.AreEqual(0.55f, pose.Z, 1e-4f);

            // Stopping full mirror keeps passive head-only consumer alive
            service.StopMirror();
            Assert.IsTrue(provider.IsRunning);

            // Releasing the last passive consumer stops the provider cleanly
            service.ReleaseHeadOnlyConsumer(DeskWindow3DService.WebcamHeadOnlyConsumerId);
            Assert.IsFalse(provider.IsRunning);
            Assert.AreEqual(1, provider.StopCount);
        }

        [Test]
        public void UdpWebcamPoseProvider_ParsesAndClampsViewerHeadJson()
        {
            const string json =
                "{\"schemaVersion\":2,\"timestampMs\":4242,\"hipsOffset\":[0,0,0]," +
                "\"viewerHead\":{\"x\":0.99,\"y\":-0.88,\"z\":0.05,\"yawDeg\":120,\"pitchDeg\":-90,\"rollDeg\":75,\"confidence\":0.91}}";

            Assert.IsTrue(UdpWebcamPoseProvider.TryParseLivePoseJson(json, out LivePoseFrame parsed));
            Assert.IsNotNull(parsed);
            Assert.IsTrue(parsed.HasViewerHeadPose);
            Assert.AreEqual(DeskWindow3DSolver.MaxHeadOffsetXMeters, parsed.ViewerHeadPosMeters.x, 1e-4f);
            Assert.AreEqual(-DeskWindow3DSolver.MaxHeadOffsetYMeters, parsed.ViewerHeadPosMeters.y, 1e-4f);
            Assert.AreEqual(DeskWindow3DSolver.MinEyeDistanceMeters, parsed.ViewerHeadPosMeters.z, 1e-4f);
            Assert.AreEqual(0.91f, parsed.ViewerHeadConfidence, 1e-3f);
        }

        [Test]
        public void DeskWindow3DService_PersistsDpapiPrefs_AutoDegradesLightField_AndReleasesLeaseOnPause()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"miyuki_f1_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                var repo = new DesktopStateRepository(tempDir);
                var provider = new FakeHeadTrackWebcamProvider();
                using var webcam = new WebcamPoseMirrorService(bridge: null, poseProvider: provider);
                var probe = new FakeStereoDisplayProbe();

                using (var svc = new DeskWindow3DService(repo, bridge: null, displayProbe: probe, webcamService: webcam))
                {
                    Assert.IsFalse(svc.CurrentState.IsActive);

                    svc.SetEnabled(true);
                    svc.SetMode(DeskWindow3DMode.AutoLightField);
                    // Standard 2D display degrades AutoLightField -> OffAxis2DWindow
                    Assert.AreEqual(DeskWindow3DMode.OffAxis2DWindow, svc.CurrentState.EffectiveMode);

                    // Light-field display upgrades AutoLightField -> SideBySideStereo
                    probe.Info = new Win32DisplayStereoInfo("Looking Glass Portrait", isLightField: true, isSideBySide3D: false);
                    svc.RefreshDisplayCapability();
                    Assert.AreEqual(DeskWindow3DMode.SideBySideStereo, svc.CurrentState.EffectiveMode);

                    svc.SetInputSource(DeskWindowInputSource.WebcamHeadTrack);
                    Assert.IsTrue(svc.HoldsWebcamHeadLease);
                    Assert.IsTrue(provider.IsRunning);

                    svc.InjectViewerHeadPose(new ViewerHeadPose { X = 0.14f, Y = 0.04f, Z = 0.55f, IsValid = true });
                    svc.RecenterNeutral();
                    Assert.AreEqual(0f, svc.CurrentState.FilteredHeadPose.X, 1e-4f);

                    svc.OnHostPaused();
                    Assert.IsFalse(svc.HoldsWebcamHeadLease);
                    Assert.IsFalse(provider.IsRunning);
                    Assert.AreEqual("Paused", svc.CurrentState.YieldReason);
                }

                // Reload from encrypted store verifies persistence
                DeskWindow3DPreferences reloaded = repo.LoadDeskWindow3DPreferences();
                Assert.IsTrue(reloaded.enabled);
                Assert.AreEqual(DeskWindow3DMode.AutoLightField, reloaded.ModeEnum);
                Assert.AreEqual(0.14f, reloaded.neutralHeadX, 1e-4f);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        }

        [Test]
        public void CriticRegressions_BackoffOnWebcamFailure_AndCudaDowngradeToCpuOnStopMirror()
        {
            var provider = new FakeHeadTrackWebcamProvider { FailStarts = true };
            using var webcam = new WebcamPoseMirrorService(bridge: null, poseProvider: provider);
            var storage = new InMemoryDeskWindow3DStorage();

            using (var svc = new DeskWindow3DService(storage, bridge: null, webcamService: webcam))
            {
                svc.SetEnabled(true);
                svc.SetInputSource(DeskWindowInputSource.WebcamHeadTrack);
                int attemptsAfterEnable = provider.StartCount;
                Assert.AreEqual(1, attemptsAfterEnable);

                // Ticking 60 times immediately must NOT storm webcam spawn attempts (backoff active!)
                for (int i = 0; i < 60; i++) svc.Tick(0.016f);
                Assert.AreEqual(1, provider.StartCount, "Failed webcam acquire must apply exponential backoff.");
            }

            // Stopping full CUDA mirror while passive head-only lease is held downgrades cleanly back to CPU (0-VRAM)
            provider.FailStarts = false;
            Assert.IsTrue(webcam.AcquireHeadOnlyConsumer(DeskWindow3DService.WebcamHeadOnlyConsumerId, preferCpuDevice: true));
            Assert.AreEqual("cpu", provider.LastDeviceRequested);
            Assert.IsTrue(webcam.StartMirror("synthetic", 30));
            Assert.AreEqual("cuda", provider.LastDeviceRequested);
            webcam.StopMirror();
            Assert.IsTrue(provider.IsRunning);
            Assert.AreEqual("cpu", provider.LastDeviceRequested, "StopMirror must downgrade CUDA -> CPU when passive consumer remains.");
            webcam.ReleaseHeadOnlyConsumer(DeskWindow3DService.WebcamHeadOnlyConsumerId);
            Assert.IsFalse(provider.IsRunning);
        }
    }
}
