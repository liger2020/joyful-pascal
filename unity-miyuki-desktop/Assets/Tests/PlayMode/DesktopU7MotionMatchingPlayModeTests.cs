using System;
using System.Collections;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    [TestFixture]
    public sealed class DesktopU7MotionMatchingPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        private sealed class SyntheticSlopeSurfaceProvider : ISurfaceContactProvider
        {
            private readonly float _baseY;
            private readonly float _slopeRad;
            private readonly Vector3 _normal;

            public SyntheticSlopeSurfaceProvider(float baseY, float slopeDeg)
            {
                _baseY = baseY;
                _slopeRad = slopeDeg * Mathf.Deg2Rad;
                _normal = new Vector3(0f, Mathf.Cos(_slopeRad), Mathf.Sin(_slopeRad)).normalized;
            }

            public SurfaceContactSample SampleSurfaceAt(Vector3 worldPos, float fallbackFloorY)
            {
                // Left/right or forward/back subtle height variation (-0.05m .. +0.02m) on a 12 deg inclined deck
                float h = _baseY - 0.045f + Mathf.Clamp(worldPos.x * 0.05f, -0.025f, 0.025f);
                return new SurfaceContactSample(h, _normal, confidence01: 1f, isValid: true);
            }
        }

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiU7Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
        }

        [TearDown]
        public void TearDown()
        {
            MiyukiSh3ProbeGridController.ClearGlobalUniforms();
            MiyukiLumenMirrorRenderFeature.DisableRuntime();
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [UnityTest]
        public IEnumerator U7_CpuMotionMatching_SlopeContactIk_SettledTurn_AndAsmrYield_CaptureRenders()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(app.Modules.Count, Is.EqualTo(15));

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_u7"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetAvatarRenderStyle("AnimeToon");
            bridge.SetWorkPeriod("Noon", immediate: true);
            bridge.SetWeatherPreset("Clear", immediate: true);
            bridge.SetExpression("happy");
            yield return null;

            // 1. Start CPU Motion-Matched walk toward Window anchor and advance deterministically into mid-stride
            Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Window, immediate: false), Is.True);
            for (int i = 0; i < 60 && bridge.RoomNavigationController.State != RoomNavigationState.Walking; i++)
            {
                bridge.StepInteractivePlayForPreview(1f / 30f);
            }
            for (int i = 0; i < 16 && bridge.RoomNavigationController.State == RoomNavigationState.Walking; i++)
            {
                bridge.StepInteractivePlayForPreview(1f / 30f);
            }
            yield return null;

            MotionMatchingDiagnostics midDiag = bridge.CurrentMotionMatchingDiagnostics;
            Assert.That(midDiag.DatabaseFrameCount, Is.GreaterThanOrEqualTo(250));
            Assert.That(midDiag.EstimatedCpuBytes, Is.LessThan(6 * 1024 * 1024));
            Assert.That(bridge.RoomNavigationController.LastMinFootY, Is.GreaterThanOrEqualTo(bridge.RoomNavigationController.FloorY - 0.002f),
                "Feet must stay >= 0 mm above floor during CPU Motion Matching walk.");
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "u7_motion_match_midstride_studio.png"));

            // 2. Inject synthetic 12 deg sloped surface contact provider to verify pelvis drop & <= 22 deg ankle clamp
            bridge.SetLocomotionSurfaceContactProvider(new SyntheticSlopeSurfaceProvider(bridge.RoomNavigationController.FloorY, 12.0f));
            for (int i = 0; i < 12; i++)
            {
                bridge.StepInteractivePlayForPreview(1f / 30f);
            }
            yield return null;
            MotionMatchingDiagnostics slopeDiag = bridge.CurrentMotionMatchingDiagnostics;
            Assert.That(slopeDiag.PelvisDropMeters, Is.LessThan(-0.005f), "Pelvis must drop smoothly to reach downhill surface.");
            Assert.That(slopeDiag.LeftSlopeDeg, Is.InRange(1.0f, 22.05f));
            Assert.That(slopeDiag.RightSlopeDeg, Is.InRange(1.0f, 22.05f));
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "u7_slope_surface_contact_ik_studio.png"));

            // 3. Restore flat stage provider & finish settling cleanly at Window anchor
            bridge.SetLocomotionSurfaceContactProvider(null);
            for (int i = 0; i < 160 && bridge.RoomNavigationController.IsNavigating; i++)
            {
                bridge.StepInteractivePlayForPreview(1f / 30f);
            }
            yield return null;
            Assert.That(bridge.RoomNavigationController.State, Is.EqualTo(RoomNavigationState.IdleAtAnchor));
            Assert.That(bridge.RoomNavigationController.CurrentAnchor, Is.EqualTo(RoomAnchorKind.Window));
            Assert.That(bridge.RoomNavigationController.LastMinFootY, Is.GreaterThanOrEqualTo(bridge.RoomNavigationController.FloorY - 0.002f));
            for (int i = 0; i < 4; i++) yield return null;
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "u7_settled_window_turn_studio.png"));

            // 4. Hard Option 1 Visible-Hands ASMR lock immediately yields & returns Miyuki cleanly to desk home
            bridge.SetActivity("DeskHeadRestAsmr", syncCamera: false);
            bridge.StepInteractivePlayForPreview(1f / 30f);
            yield return null;
            Assert.That(bridge.RoomNavigationController.CurrentAnchor, Is.EqualTo(RoomAnchorKind.Desk));
            Assert.That(bridge.TryWalkToRoomAnchor(RoomAnchorKind.Sofa), Is.False, "Room navigation must be blocked during Option 1 ASMR.");
        }

        private static IEnumerator CaptureAndSaveWithUi(Camera cam, int width, int height, string outPath)
        {
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            var uiRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            rt.Create();
            uiRt.Create();

            Camera uiCam = null;
            var baseData = cam.GetUniversalAdditionalCameraData();
            if (baseData != null && baseData.cameraStack != null)
            {
                for (int i = 0; i < baseData.cameraStack.Count; i++)
                {
                    if (baseData.cameraStack[i] != null && baseData.cameraStack[i].name == "MiyukiUiOverlayCamera")
                    {
                        uiCam = baseData.cameraStack[i];
                        break;
                    }
                }
            }

            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                if (uiCam != null && baseData != null) baseData.cameraStack.Remove(uiCam);
                cam.targetTexture = rt;
                if (MiyukiLumenMirrorRenderFeature.RuntimeSsgiEnabled) cam.Render();
                cam.Render();
                RenderTexture.active = rt;
                var texScene = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                texScene.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texScene.Apply(false, false);

                if (uiCam != null)
                {
                    var uiData = uiCam.GetUniversalAdditionalCameraData();
                    RenderTexture prevUiTarget = uiCam.targetTexture;
                    CameraClearFlags prevUiClear = uiCam.clearFlags;
                    Color prevUiBg = uiCam.backgroundColor;
                    float prevUiFov = uiCam.fieldOfView;
                    CameraRenderType prevUiType = uiData != null ? uiData.renderType : CameraRenderType.Overlay;
                    bool prevUiPost = uiData != null && uiData.renderPostProcessing;
                    try
                    {
                        Shader.SetGlobalTexture("_CameraOpaqueTexture", rt);
                        if (uiData != null) { uiData.renderType = CameraRenderType.Base; uiData.renderPostProcessing = false; }
                        uiCam.fieldOfView = cam.fieldOfView;
                        uiCam.clearFlags = CameraClearFlags.SolidColor;
                        uiCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                        uiCam.targetTexture = uiRt;
                        Canvas.ForceUpdateCanvases();
                        uiCam.Render();
                        RenderTexture.active = uiRt;

                        var texUi = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                        texUi.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                        texUi.Apply(false, false);

                        Color[] sPx = texScene.GetPixels();
                        Color[] uPx = texUi.GetPixels();
                        for (int i = 0; i < sPx.Length; i++)
                        {
                            float uA = uPx[i].a;
                            if (uA <= 0.0005f) continue;
                            Color sLin = sPx[i].linear;
                            Color uLin = uPx[i].linear;
                            sPx[i] = new Color(uLin.r + sLin.r * (1f - uA), uLin.g + sLin.g * (1f - uA), uLin.b + sLin.b * (1f - uA), 1f).gamma;
                        }
                        texScene.SetPixels(sPx);
                        texScene.Apply(false, false);
                        UnityEngine.Object.Destroy(texUi);
                    }
                    finally
                    {
                        uiCam.targetTexture = prevUiTarget;
                        uiCam.clearFlags = prevUiClear;
                        uiCam.backgroundColor = prevUiBg;
                        uiCam.fieldOfView = prevUiFov;
                        if (uiData != null) { uiData.renderType = prevUiType; uiData.renderPostProcessing = prevUiPost; }
                        if (baseData != null && baseData.cameraStack != null && !baseData.cameraStack.Contains(uiCam)) baseData.cameraStack.Add(uiCam);
                    }
                }

                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(texScene));
                UnityEngine.Object.Destroy(texScene);
                Assert.That(File.Exists(outPath), Is.True);
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                rt.Release();
                uiRt.Release();
                UnityEngine.Object.Destroy(rt);
                UnityEngine.Object.Destroy(uiRt);
            }
        }
    }
}
