using System;
using System.Collections;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    [TestFixture]
    public sealed class DesktopF2QuietPulsePlayModeTests
    {
        private const string SceneName = "DesktopCompanion";
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiF2Play_" + Guid.NewGuid().ToString("N"));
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
        public IEnumerator F2_QuietPulse_ControlsActiveFeedbackAndAsmrPreservation_RenderCleanly()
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
            Assert.That(app.QuietPulseService, Is.Not.Null);

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_f2"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetWorkPeriod("Morning", immediate: true);
            bridge.SetAvatarRenderStyle("AnimeToon");
            for (int i = 0; i < 4; i++) yield return null;

            // 1. Open LAN Sync modal -> Mesh Peers & Widget sub-tab -> expand F2 Quiet Pulse card
            app.CompanionUi.OpenLanSyncModal();
            app.CompanionUi.ResetPointerIdle();
            for (int i = 0; i < 2; i++) yield return null;

            LanMeshSyncUiView meshView = app.CompanionUi.View?.U14InfraView?.LanMeshView;
            QuietPulseUiView qpView = app.CompanionUi.View?.VisualLabView?.QuietPulseView;
            Assert.That(meshView, Is.Not.Null);
            Assert.That(qpView, Is.Not.Null);
            meshView.TabMeshButton?.onClick.Invoke();
            for (int i = 0; i < 2; i++) yield return null;

            qpView.ToggleBodyButton?.onClick.Invoke();
            ScrollQuietPulseIntoView(meshView.MeshSubBody, qpView.CardRoot);
            for (int i = 0; i < 6; i++) yield return null;

            Assert.That(qpView.BodyRoot.activeSelf, Is.True);
            // Render #1: F2 Quiet Pulse controls expanded inside LAN Mesh modal (1280x720)
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "f2_quiet_pulse_controls.png"));

            // 2. Enable Quiet Pulse, emit Test Heartbeat & simulate Phone Quiet Bookmark over LAN handler
            app.QuietPulseService.SetEnabled(true);
            app.QuietPulseService.EmitTestPulse(QuietPulsePatternKind.SoftHeartbeat);
            string phoneWire = QuietPulseProtocol.SerializeSignalWireJson(new QuietPulseSignalPayload
            {
                Direction = QuietPulseProtocol.DirectionPhoneToDesktop,
                Pattern = QuietPulsePatternKind.QuietBookmarkAck,
                Gesture = QuietPulseGestureKind.VolumeDoubleTap,
                Action = QuietPulseActionKind.SaveQuietBookmark,
                Intensity01 = 0.78f,
                BreathHz = 0f,
                TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            });
            string resJson = app.QuietPulseService.HandleIncomingLanSignalJson("pixel10_qa", phoneWire);
            Assert.That(resJson, Does.Contain("\"accepted\":true"));
            Assert.That(resJson, Does.Contain("\"pattern\":1")); // returned queued SoftHeartbeat
            for (int i = 0; i < 5; i++) yield return null;

            Assert.That(app.QuietPulseService.IndicatorCount, Is.GreaterThanOrEqualTo(2));
            ScrollQuietPulseIntoView(meshView.MeshSubBody, qpView.CardRoot);
            for (int i = 0; i < 4; i++) yield return null;

            // Render #2: Active F2 Quiet Pulse feedback & RAM indicator feed (1280x720)
            yield return CaptureAndSaveWithUi(cam, 1280, 720, Path.Combine(rendersDir, "f2_quiet_pulse_active_feedback.png"));

            // 3. Option 1 Visible-Hands ASMR preservation check:
            // Close drawers, enter DeskHeadRestAsmr, fire silent check-in + ASMR breath pulse ->
            // HoloKeyboard MUST stay hidden, activity MUST stay AsmrHeadRest, zero HUD modal pops.
            app.CompanionUi.CloseAllDrawers();
            bridge.SetActivity("DeskHeadRestAsmr", syncCamera: true);
            for (int i = 0; i < 4; i++) yield return null;

            Assert.That(bridge.IsAsmrHeadRestActive, Is.True);
            string asmrCheckIn = QuietPulseProtocol.SerializeSignalWireJson(new QuietPulseSignalPayload
            {
                Direction = QuietPulseProtocol.DirectionPhoneToDesktop,
                Pattern = QuietPulsePatternKind.GentleCheckIn,
                Gesture = QuietPulseGestureKind.VolumeDoubleTap,
                Action = QuietPulseActionKind.SilentCheckIn,
                Intensity01 = 0.50f,
                BreathHz = 0f,
                TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            });
            app.QuietPulseService.HandleIncomingLanSignalJson("pixel10_qa", asmrCheckIn);
            app.Context.EventBus.Publish(new AsmrSpatialModeChangedEvent(true));
            for (int i = 0; i < 4; i++) yield return null;

            Assert.That(bridge.IsAsmrHeadRestActive, Is.True);
            Assert.That(app.CompanionUi.View.LanSyncModalRoot.activeSelf, Is.False);
            Assert.That(app.QuietPulseService.PendingOutboundPulseCount, Is.GreaterThanOrEqualTo(1));

            GameObject holoKb = GameObject.Find("HoloKeyboard");
            if (holoKb != null)
            {
                Assert.That(holoKb.activeInHierarchy, Is.False, "Option 1 ASMR must keep HoloKeyboard hidden during Quiet Pulse.");
            }

            // Opt-out purges ephemeral RAM ring synchronously
            app.QuietPulseService.SetEnabled(false);
            Assert.That(app.QuietPulseService.IndicatorCount, Is.EqualTo(0));
            Assert.That(app.QuietPulseService.PendingOutboundPulseCount, Is.EqualTo(0));
        }

        private static void ScrollQuietPulseIntoView(GameObject meshSubBody, GameObject cardRoot)
        {
            if (meshSubBody == null || cardRoot == null) return;
            ScrollRect scroll = meshSubBody.GetComponent<ScrollRect>();
            if (scroll == null || scroll.content == null) return;
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
            Canvas.ForceUpdateCanvases();
            RectTransform content = scroll.content;
            RectTransform vp = scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
            RectTransform cardRt = cardRoot.GetComponent<RectTransform>();
            float overflow = content.rect.height - vp.rect.height;
            if (overflow > 1f && cardRt != null)
            {
                Bounds b = RectTransformUtility.CalculateRelativeRectTransformBounds(content, cardRt);
                float cardTopFromTop = content.rect.yMax - b.max.y;
                float desiredFromTop = Mathf.Clamp(cardTopFromTop - 6f, 0f, overflow);
                scroll.verticalNormalizedPosition = 1f - (desiredFromTop / overflow);
            }
        }

        private static IEnumerator CaptureAndSaveWithUi(Camera cam, int width, int height, string outPath)
        {
            yield return null;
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
                        if (uiData != null)
                        {
                            uiData.renderType = CameraRenderType.Base;
                            uiData.renderPostProcessing = false;
                        }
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
                        if (uiData != null)
                        {
                            uiData.renderType = prevUiType;
                            uiData.renderPostProcessing = prevUiPost;
                        }
                        if (baseData != null && baseData.cameraStack != null && !baseData.cameraStack.Contains(uiCam))
                        {
                            baseData.cameraStack.Add(uiCam);
                        }
                    }
                }

                byte[] png = ImageConversion.EncodeToPNG(texScene);
                Assert.That(png, Is.Not.Null.And.Length.GreaterThan(8192));
                File.WriteAllBytes(outPath, png);
                UnityEngine.Object.Destroy(texScene);
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                uiRt.Release();
                UnityEngine.Object.Destroy(rt);
                UnityEngine.Object.Destroy(uiRt);
            }
        }
    }
}
