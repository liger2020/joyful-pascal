using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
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
    public class DesktopVramMcpPlayModeTests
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
            public MonitorWorkArea GetCurrentMonitorWorkArea() => new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1");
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

        private sealed class StubU14LlmProvider : ILlmProvider
        {
            public LlmConnectionState LastConnectionState => LlmConnectionState.Connected;
            public string ActiveBackendLabel => "Stub U14 LLM";
            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "google/gemma-4-e2b" });
            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "google/gemma-4-e2b" });
            public Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, CancellationToken ct = default)
                => Task.FromResult(true);
            public Task<LlmChatResponse> StreamChatAsync(LlmChatRequest request, Action<string> onPartialCleanText, CancellationToken ct = default)
            {
                const string text = "Ready on local VRAM budget.";
                onPartialCleanText?.Invoke(text);
                return Task.FromResult(new LlmChatResponse("[emotion:happy] " + text, text, "happy", "Nod", false, "OK", 42f, "google/gemma-4-e2b"));
            }
        }

        private string _tempDir;
        private FakeWindowAdapter _fakeWindow;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiU14Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _fakeWindow = new FakeWindowAdapter();

            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = _fakeWindow;
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();
            DesktopCompanionApp.LlmProviderOverrideForTests = new StubU14LlmProvider();
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp app = UnityEngine.Object.FindFirstObjectByType<DesktopCompanionApp>();
            app?.ShutdownApp();

            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            DesktopCompanionApp.CryptoProviderOverrideForTests = null;
            DesktopCompanionApp.StartupAdapterOverrideForTests = null;
            DesktopCompanionApp.LlmProviderOverrideForTests = null;
            DesktopCompanionApp.SidecarManagerOverrideForTests = null;
            DesktopCompanionApp.LmStudioManagerOverrideForTests = null;
            DesktopCompanionApp.SttProviderOverrideForTests = null;
            DesktopCompanionApp.ScreenCaptureOverrideForTests = null;
            DesktopCompanionApp.AutoInitializeOnAwake = true;

            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); } catch (IOException) { }
            }
        }

        [UnityTest]
        public IEnumerator U14_VramBudgetSchedulerAndMcp2TaintUndo_RendersStudioAndRollsBackCleanly()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            while (!loadOp.isDone) yield return null;

            DesktopCompanionApp app = null;
            for (int i = 0; i < 60 && app == null; i++)
            {
                app = UnityEngine.Object.FindFirstObjectByType<DesktopCompanionApp>();
                yield return null;
            }
            Assert.That(app, Is.Not.Null);
            Assert.That(app.IsInitialized, Is.True);
            Assert.That(app.Modules.Count, Is.EqualTo(15), "DesktopCompanionApp.Modules.Count must remain locked at 15!");
            Assert.That(app.VramBudgetScheduler, Is.Not.Null);
            Assert.That(app.McpUndoJournal, Is.Not.Null);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            for (int i = 0; i < 6; i++) yield return null;

            // 1. Open Settings -> AI & Memory tab and switch to 8 GB Laptop profile + hold a live Slot 2 lease
            app.CompanionUi.OpenSettingsDrawer(tabIndex: 1);
            U14InfraUiView u14 = app.CompanionUi.View?.U14InfraView;
            Assert.That(u14, Is.Not.Null);
            Assert.That(u14.VramCardRoot, Is.Not.Null);
            u14.VramProfileButtons[VramProfileKind.Laptop8Gb].onClick.Invoke();

            Task<IVramLease> leaseTask = app.VramBudgetScheduler.AcquireSlot2BrainAsync(
                "InteractiveChat",
                VramLeasePriority.Interactive,
                "google/gemma-4-e2b",
                "chat",
                "miyuki_persona_prefix_v1");
            while (!leaseTask.IsCompleted) yield return null;
            using (IVramLease activeLease = leaseTask.Result)
            {
                for (int i = 0; i < 6; i++) yield return null;
                Assert.That(u14.VramProfileSummaryText.text, Does.Contain("8 GB Laptop"));
                Assert.That(u14.VramSlot2Text.text, Does.Contain("ACTIVE"));

                string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string renderDir = Path.Combine(repoRoot, "renders", "round_u14");
                Directory.CreateDirectory(renderDir);

                yield return CaptureCameraPng(
                    app.Context.Bridge.MainCamera,
                    app.CompanionUi.View.UiOverlayCamera,
                    Path.Combine(renderDir, "vram_scheduler_settings_studio.png"),
                    1280,
                    720);
            }

            // 2. Prepare a study note, execute 1 completed reversible append so Undo Journal is populated,
            //    and trigger a second tainted append so Taint Firewall Banner + Dry-Run Diff are visible simultaneously!
            string notesDir = Path.Combine(_tempDir, "StudyNotes");
            Directory.CreateDirectory(notesDir);
            string noteFile = Path.Combine(notesDir, "u14_notes.md");
            string initialNote = "# U14 Notes\n";
            File.WriteAllText(noteFile, initialNote, new UTF8Encoding(false));

            DesktopSettingsDto ds = app.Storage.LoadDesktopSettings();
            ds.mcpStudyNotesDir = notesDir;
            app.Storage.SaveDesktopSettings(ds);
            app.CompanionUi.RefreshAllFromStorage();

            // Record one approved write first so Undo Journal has an active Undo button
            var firstArgs = new Dictionary<string, string> { { "file", "u14_notes.md" }, { "text", "Verified 3-slot VRAM scheduler" } };
            Task<McpToolExecutionResult> firstAppend = app.McpBridgeService.InvokeToolAsync(
                LocalStudyNotesAdapter.AppendNoteToolName, firstArgs, McpTaintContext.Clean);
            Assert.That(app.McpBridgeService.PendingConsents.Count, Is.EqualTo(1));
            app.McpBridgeService.ResolvePendingConsent(app.McpBridgeService.PendingConsents[0].RequestId, McpConsentResolution.ApproveOnce);
            while (!firstAppend.IsCompleted) yield return null;
            McpToolExecutionResult firstRes = firstAppend.Result;
            Assert.That(firstRes.Success, Is.True);
            Assert.That(firstRes.UndoEntryId, Is.Not.Empty);

            // Now enqueue a tainted append so the consent card renders Taint Banner + Dry-Run Diff + Undo Journal
            var taintedArgs = new Dictionary<string, string> { { "file", "u14_notes.md" }, { "text", "Export summary from study_notes.pdf" } };
            Task<McpToolExecutionResult> taintedAppend = app.McpBridgeService.InvokeToolAsync(
                LocalStudyNotesAdapter.AppendNoteToolName,
                taintedArgs,
                McpTaintContext.FromRag("study_notes.pdf §3"));

            app.CompanionUi.OpenMcpBridgeModal();
            for (int i = 0; i < 6; i++) yield return null;

            Assert.That(app.CompanionUi.View.McpConsentCardRoot.activeSelf, Is.True);
            Assert.That(u14.McpConsentTaintBannerRoot.activeSelf, Is.True);
            Assert.That(u14.McpConsentTaintBannerText.text, Does.Contain("RAG_STUDY_CONTEXT"));
            Assert.That(u14.McpConsentDryRunDiffText.text, Does.Contain("Dry-Run"));
            Assert.That(app.CompanionUi.View.McpAllowReadOnlyButton.gameObject.activeSelf, Is.False, "Tainted Write consent must hide Allow Read-Only");

            // Scroll McpScroll to bottom so Undo Journal & Audit Log appear right below the Taint Consent Card
            UnityEngine.UI.ScrollRect mcpScroll = app.CompanionUi.View.McpBridgeModalRoot?.GetComponentInChildren<UnityEngine.UI.ScrollRect>(true);
            if (mcpScroll != null)
            {
                Canvas.ForceUpdateCanvases();
                mcpScroll.verticalNormalizedPosition = 0f;
                yield return null;
            }

            string repoRoot2 = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string renderDir2 = Path.Combine(repoRoot2, "renders", "round_u14");
            yield return CaptureCameraPng(
                app.Context.Bridge.MainCamera,
                app.CompanionUi.View.UiOverlayCamera,
                Path.Combine(renderDir2, "mcp2_dryrun_taint_undo_studio.png"),
                1280,
                720);

            // Deny the tainted request cleanly and click Undo Last to restore u14_notes.md verbatim
            app.McpBridgeService.ResolvePendingConsent(app.McpBridgeService.PendingConsents[0].RequestId, McpConsentResolution.Deny);
            while (!taintedAppend.IsCompleted) yield return null;
            McpToolExecutionResult deniedRes = taintedAppend.Result;
            Assert.That(deniedRes.Success, Is.False);

            u14.McpUndoLastButton.onClick.Invoke();
            yield return null;
            Assert.That(File.ReadAllText(noteFile, Encoding.UTF8), Is.EqualTo(initialNote));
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

            if (uiCam == null || !uiCam.enabled)
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(tex));
                UnityEngine.Object.Destroy(tex);
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                rt.Release();
                UnityEngine.Object.Destroy(rt);
                Assert.That(File.Exists(outPath), Is.True, $"Missing capture at {outPath}");
                yield break;
            }

            UniversalAdditionalCameraData uiData = uiCam.GetUniversalAdditionalCameraData();
            var uiRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            uiRt.Create();

            bool wasStacked = baseData != null && baseData.cameraStack != null && baseData.cameraStack.Contains(uiCam);
            RenderTexture prevUiTarget = uiCam.targetTexture;
            CameraClearFlags prevUiClear = uiCam.clearFlags;
            Color prevUiBg = uiCam.backgroundColor;
            float prevUiFov = uiCam.fieldOfView;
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

                File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(texScene));
                UnityEngine.Object.Destroy(texUi);
                UnityEngine.Object.Destroy(texScene);
                Assert.That(File.Exists(outPath), Is.True, $"Missing capture at {outPath}");
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                uiCam.targetTexture = prevUiTarget;
                uiCam.clearFlags = prevUiClear;
                uiCam.backgroundColor = prevUiBg;
                uiCam.fieldOfView = prevUiFov;
                if (uiData != null)
                {
                    uiData.renderType = prevUiType;
                    uiData.renderPostProcessing = prevUiPost;
                    uiData.requiresColorOption = prevUiColorOpt;
                    uiData.requiresDepthOption = prevUiDepthOpt;
                }
                if (wasStacked && baseData != null && baseData.cameraStack != null && !baseData.cameraStack.Contains(uiCam))
                    baseData.cameraStack.Add(uiCam);
                uiRt.Release();
                UnityEngine.Object.Destroy(uiRt);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
        }
    }
}
