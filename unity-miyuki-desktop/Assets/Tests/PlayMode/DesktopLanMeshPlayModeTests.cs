using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    /// <summary>
    /// GPU PlayMode verification for Round 4 (#12 / U18 — Continuous Encrypted LAN CRDT Mesh Sync &amp;
    /// Interactive Windows Live Mini-Widget HUD):
    /// Captures 1280x720 Studio PNG renders under renders/round_u18/ and verifies modal/widget bounds
    /// plus Modules.Count == 15 without regressing existing QR pairing UI.
    /// </summary>
    public sealed class DesktopLanMeshPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public WindowRect Rect { get; private set; } = new WindowRect(100, 100, 1280, 720);
            public event Action<TrayMenuCommand> OnTrayCommand { add { } remove { } }
            public event Action OnSummonHotkeyPressed { add { } remove { } }
            public event Action OnPushToTalkHotkeyPressed { add { } remove { } }
            public event Action OnDisplayChanged { add { } remove { } }
            public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough) { }
            public void SetClickThrough(bool clickThrough) { }
            public void ShowWindow(bool visible) { }
            public bool IsWindowVisible() => true;
            public bool IsWindowMinimized() => false;
            public WindowRect GetWindowRect() => Rect;
            public void SetWindowRect(int x, int y, int width, int height) => Rect = new WindowRect(x, y, width, height);
            public Vector2Int GetCursorScreenPos() => Vector2Int.zero;
            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) { cx = cy = cw = ch = 0; return false; }
            public bool IsFullscreenAppActive() => false;
            public IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1") };
            public MonitorWorkArea GetPrimaryWorkArea() => new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1");
            public MonitorWorkArea GetCurrentMonitorWorkArea() => GetPrimaryWorkArea();
            public void ShowTrayIcon(string tooltip) { }
            public void UpdateTrayMenuState(bool isVisible, DesktopWindowMode mode, bool clickThroughLocked, bool focusTimerRunning = false) { }
            public void HideTrayIcon() { }
            public bool RegisterSummonHotkey() => true;
            public void UnregisterSummonHotkey() { }
            public bool RegisterPushToTalkHotkey() => true;
            public void UnregisterPushToTalkHotkey() { }
            public string OpenFileDialog(string title, string filter, string defaultExt) => null;
            public string SaveFileDialog(string title, string filter, string defaultExt, string defaultFileName) => null;
            public void ProcessNativeMessages() { }
            public void Dispose() { }
        }

        private sealed class FakeVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; set; }
            public string ActiveVoiceName => "FakeVoice";
            public void Speak(string text, float rate = 1f, float volume = 1f) => IsSpeaking = true;
            public void Stop() => IsSpeaking = false;
            public void Dispose() { }
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiU18Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            app?.ShutdownApp();
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            DesktopCompanionApp.AutoInitializeOnAwake = true;
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); } catch (IOException) { }
            }
        }

        [UnityTest]
        public IEnumerator U18_LanMeshPeersModal_AndWindowsLiveMiniWidget_Capture1280x720Renders()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            while (!loadOp.isDone) yield return null;

            DesktopCompanionApp app = null;
            for (int i = 0; i < 60 && app == null; i++)
            {
                app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
                yield return null;
            }
            Assert.That(app, Is.Not.Null);
            Assert.That(app.IsInitialized, Is.True);
            Assert.That(app.Modules.Count, Is.EqualTo(15));

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            for (int i = 0; i < 4; i++) yield return null;

            // Enroll a paired Pixel 10 Pro XL peer and start loopback mesh listener
            byte[] ltk = LanSyncCrypto.GenerateRandomBytes(32);
            app.LanMeshSyncService.EnrollPeer("pixel10_xl_demo", "Pixel 10 Pro XL", ltk, "127.0.0.1", 0, binarySyncEnabled: true);
            Assert.That(app.LanMeshSyncService.StartMeshListener(IPAddress.Loopback, 0), Is.True);

            // Seed a due study flashcard & refresh non-sensitive Windows Widget Summary
            app.RagStudyService.IngestText("u18_notes.md", "# Eigenvalues\nEigenvalues measure invariant scaling directions of linear transforms.", "md", out _);
            app.WindowsWidgetSummaryService.RefreshAndPersist(
                "Miyuki", "Joyful", "Cozy Study Desk",
                focusMinutes: 45, focusRemainingSec: 1350, dueCardCount: 3,
                rawFlashcardPrompt: "What do Eigenvalues measure in linear transformations?",
                soundscapePlaying: true, lanMeshStatus: "Mesh (1)", pairedPeerCount: 1);

            // Open LAN Sync modal and switch to Mesh Peers & Widget sub-tab
            app.CompanionUi.OpenLanSyncModal();
            DesktopUiView view = app.CompanionUi.View;
            Assert.That(view, Is.Not.Null);
            Assert.That(view.LanSyncModalRect.sizeDelta.x, Is.LessThanOrEqualTo(412f));
            Assert.That(view.LanSyncModalRect.sizeDelta.y, Is.LessThanOrEqualTo(456f));

            LanMeshSyncUiView meshView = view.U14InfraView?.LanMeshView;
            Assert.That(meshView, Is.Not.Null);
            meshView.TabMeshButton.onClick.Invoke();
            for (int i = 0; i < 4; i++) yield return null;

            Assert.That(meshView.MeshSubBody.activeSelf, Is.True);
            Assert.That(meshView.QrSubBody.activeSelf, Is.False);

            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_u18"));
            Directory.CreateDirectory(outDir);
            Camera baseCam = view.BaseWorldCamera != null ? view.BaseWorldCamera : Camera.main;

            // 1. Capture Mesh Peers & Widget modal render
            string meshModalPng = Path.Combine(outDir, "lan_u18_mesh_peers_modal_studio.png");
            yield return CaptureCameraPng(baseCam, view.UiOverlayCamera, meshModalPng, 1280, 720);

            // 2. Toggle on the Windows Live Mini-Widget HUD card & close modal for unobstructed live widget showcase
            app.CompanionUi.CloseAllDrawers();
            app.WindowsWidgetSummaryService.SetMiniWidgetVisible(true);
            for (int i = 0; i < 4; i++) yield return null;

            Assert.That(meshView.MiniWidgetRoot.activeSelf, Is.True);
            Assert.That(meshView.MiniWidgetDueText.text, Does.Contain("3"));

            string miniWidgetPng = Path.Combine(outDir, "widget_u18_windows_mini_hud_studio.png");
            yield return CaptureCameraPng(baseCam, view.UiOverlayCamera, miniWidgetPng, 1280, 720);

            app.LanMeshSyncService.StopMeshListener();
        }

        private static IEnumerator CaptureCameraPng(Camera cam, Camera uiCam, string outPath, int width, int height)
        {
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();

            RenderTexture prevActive = RenderTexture.active;
            RenderTexture prevTarget = cam.targetTexture;
            UniversalAdditionalCameraData baseData = cam.GetUniversalAdditionalCameraData();

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            rt.Create();
            UniversalAdditionalCameraData uiData = uiCam != null ? uiCam.GetUniversalAdditionalCameraData() : null;
            var uiRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            uiRt.Create();

            bool wasStacked = baseData != null && baseData.cameraStack != null && uiCam != null && baseData.cameraStack.Contains(uiCam);
            RenderTexture prevUiTarget = uiCam != null ? uiCam.targetTexture : null;
            CameraClearFlags prevUiClear = uiCam != null ? uiCam.clearFlags : CameraClearFlags.Depth;
            Color prevUiBg = uiCam != null ? uiCam.backgroundColor : Color.clear;
            float prevUiFov = uiCam != null ? uiCam.fieldOfView : cam.fieldOfView;
            CameraRenderType prevUiType = uiData != null ? uiData.renderType : CameraRenderType.Overlay;
            bool prevUiPost = uiData != null && uiData.renderPostProcessing;
            CameraOverrideOption prevUiColorOpt = uiData != null ? uiData.requiresColorOption : CameraOverrideOption.UsePipelineSettings;
            CameraOverrideOption prevUiDepthOpt = uiData != null ? uiData.requiresDepthOption : CameraOverrideOption.UsePipelineSettings;

            try
            {
                if (wasStacked) baseData.cameraStack.Remove(uiCam);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;

                var texScene = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                texScene.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texScene.Apply(updateMipmaps: false, makeNoLongerReadable: false);

                if (uiCam != null && uiCam.enabled)
                {
                    Shader.SetGlobalTexture("_CameraOpaqueTexture", rt);
                    if (uiData != null)
                    {
                        uiData.renderType = CameraRenderType.Base;
                        uiData.renderPostProcessing = false;
                        uiData.requiresColorOption = CameraOverrideOption.Off;
                        uiData.requiresDepthOption = CameraOverrideOption.Off;
                    }
                    uiCam.fieldOfView = cam.fieldOfView;
                    uiCam.clearFlags = CameraClearFlags.SolidColor;
                    uiCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                    uiCam.targetTexture = uiRt;
                    Canvas.ForceUpdateCanvases();
                    uiCam.Render();
                    RenderTexture.active = uiRt;

                    var texUi = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                    texUi.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    texUi.Apply(updateMipmaps: false, makeNoLongerReadable: false);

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
                    texScene.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                    UnityEngine.Object.Destroy(texUi);
                }

                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(texScene));
                UnityEngine.Object.Destroy(texScene);
                Assert.That(File.Exists(outPath), Is.True, $"Missing capture at {outPath}");
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                if (uiCam != null)
                {
                    uiCam.targetTexture = prevUiTarget;
                    uiCam.clearFlags = prevUiClear;
                    uiCam.backgroundColor = prevUiBg;
                    uiCam.fieldOfView = prevUiFov;
                }
                if (uiData != null)
                {
                    uiData.renderType = prevUiType;
                    uiData.renderPostProcessing = prevUiPost;
                    uiData.requiresColorOption = prevUiColorOpt;
                    uiData.requiresDepthOption = prevUiDepthOpt;
                }
                if (wasStacked && baseData != null && baseData.cameraStack != null && !baseData.cameraStack.Contains(uiCam))
                {
                    baseData.cameraStack.Add(uiCam);
                }
                rt.Release();
                uiRt.Release();
                UnityEngine.Object.Destroy(rt);
                UnityEngine.Object.Destroy(uiRt);
            }
        }
    }
}
