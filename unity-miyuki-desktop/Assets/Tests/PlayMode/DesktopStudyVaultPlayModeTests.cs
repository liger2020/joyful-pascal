using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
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
    /// GPU PlayMode verification for Round 3 (#10 / U11 — Multimodal Dense-Vector + Concept Knowledge-Graph
    /// Study Vault &amp; Offline PDF Diagram/Math OCR):
    /// Verifies sharded vault capacity readout (1,000 docs / 25,000 chunks), Concept Knowledge-Graph weakness
    /// clusters, 1-click weak-concept Drill launcher, and captures 1280x720 Studio PNG render under renders/round_u11/.
    /// </summary>
    public sealed class DesktopStudyVaultPlayModeTests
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
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiU11Play_" + Guid.NewGuid().ToString("N"));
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
        public IEnumerator U11_StudyVaultConceptGraphModal_DisplaysShardedStatsWeakConceptsAndCapturesRender()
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

            // Index rich study materials including an OCR diagram section
            Assert.That(app.RagStudyService.IngestText("calculus_notes.md",
                "# Fourier Transform\nFourier Transform decomposes periodic signals into complex exponential harmonics.\n\n# Diagram OCR p.1\nEquation: F(w) = Integral f(t) exp(-iwt) dt for Signal Processing.",
                "md", out string e1), Is.Not.Null, e1);
            Assert.That(app.RagStudyService.IngestText("deep_learning.md",
                "# Gradient Descent\nGradient Descent minimizes loss functions with Backpropagation chain rule updates.\n\n# Attention Mechanism\nScaled Dot-Product Attention weighs query-key alignment across Transformer layers.",
                "md", out string e2), Is.Not.Null, e2);

            // Review one card strongly so mastery colors span Weak (rose) -> Strong (emerald)
            var card = app.RagStudyService.GenerateQuizCard();
            if (card != null)
            {
                app.RagStudyService.ReviewQuizCard(card, FsrsRating.Easy);
                app.RagStudyService.ReviewQuizCard(card, FsrsRating.Easy);
            }

            WatchAlongRagModalView wv = app.CompanionUi.View?.WatchAlongRagView;
            Assert.That(wv, Is.Not.Null);
            Assert.That(wv.VaultGraphView, Is.Not.Null);

            app.CompanionUi.View.StudioWatchRagPillButton.onClick.Invoke();
            wv.TabRagButton.onClick.Invoke();
            wv.VaultGraphView.ModeVaultGraphButton.onClick.Invoke();
            for (int i = 0; i < 6; i++) yield return null;

            Assert.That(wv.VaultGraphView.VaultGraphSubBodyRoot.activeSelf, Is.True);
            Assert.That(wv.VaultGraphView.VaultCapacityText.text, Does.Contain("1,000 docs"));
            Assert.That(wv.VaultGraphView.VaultCapacityText.text, Does.Contain("25,000 chunks"));
            Assert.That(wv.VaultGraphView.VectorBackendBadgeText.text, Does.Contain("1 OCR diagrams"));
            Assert.That(wv.VaultGraphView.ConceptListContent.childCount, Is.GreaterThanOrEqualTo(3));

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string renderDir = Path.Combine(repoRoot, "renders", "round_u11");
            Directory.CreateDirectory(renderDir);

            yield return CaptureCameraPng(
                app.Context.Bridge.MainCamera,
                app.CompanionUi.View.UiOverlayCamera,
                Path.Combine(renderDir, "study_u11_vault_graph_modal_studio.png"),
                1280,
                720);

            // Verify 1-click weak-concept Drill switches cleanly back to Docs & Quiz with targeted card
            UnityEngine.UI.Button drillBtn = wv.VaultGraphView.ConceptListContent.GetComponentInChildren<UnityEngine.UI.Button>();
            Assert.That(drillBtn, Is.Not.Null);
            drillBtn.onClick.Invoke();
            for (int i = 0; i < 3; i++) yield return null;

            Assert.That(wv.VaultGraphView.DocsQuizSubBodyRoot.activeSelf, Is.True);
            Assert.That(wv.QuizAnswerText.text, Does.Contain("Concept:"));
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
