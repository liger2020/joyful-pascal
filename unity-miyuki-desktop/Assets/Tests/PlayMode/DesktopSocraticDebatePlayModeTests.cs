using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public class DesktopSocraticDebatePlayModeTests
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

        private sealed class StubDebateLlmProvider : ILlmProvider
        {
            public LlmConnectionState LastConnectionState => LlmConnectionState.Connected;
            public string ActiveBackendLabel => "Stub Socratic LLM";

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "stub-socratic" });

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "stub-socratic" });

            public Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, CancellationToken ct = default)
                => Task.FromResult(true);

            public Task<LlmChatResponse> StreamChatAsync(LlmChatRequest request, Action<string> onPartialCleanText, CancellationToken ct = default)
            {
                ct.ThrowIfCancellationRequested();
                bool isPro = request.SystemPrompt != null && request.SystemPrompt.Contains("PRO thesis");
                string raw = isPro
                    ? "[emotion:happy] Spaced retrieval right before forgetting multiplies long-term mastery [study_vault.md §FSRS]."
                    : "[emotion:curious] Intensive concept-mapping sessions still build faster initial intuition before spacing [study_vault.md §FSRS].";
                ParsedCompanionReply parsed = EmotionGestureParser.Parse(raw);
                onPartialCleanText?.Invoke(parsed.CleanText);
                return Task.FromResult(new LlmChatResponse(
                    raw, parsed.CleanText, parsed.Emotion, parsed.Gesture,
                    usedFallback: false, statusNote: "OK", tokensPerSec: 38f, modelUsed: "stub-socratic"));
            }
        }

        private string _tempDir;
        private FakeWindowAdapter _fakeWindow;
        private StubDebateLlmProvider _stubLlm;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiDebatePlay_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _fakeWindow = new FakeWindowAdapter();
            _stubLlm = new StubDebateLlmProvider();

            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = _fakeWindow;
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();
            DesktopCompanionApp.LlmProviderOverrideForTests = _stubLlm;
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            DesktopCompanionApp.LlmProviderOverrideForTests = null;
            DesktopCompanionApp.AutoInitializeOnAwake = true;
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [UnityTest]
        public IEnumerator RoundC1_SocraticDebate_SeatedBoard_ModalCards_DuoStage_AndAsmrAutoHide_Captures1280x720()
        {
            SceneManager.LoadScene(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;

            DesktopCompanionApp app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            Assert.That(app, Is.Not.Null);
            Assert.That(app.IsInitialized, Is.True);
            Assert.That(app.Modules.Count, Is.EqualTo(15), "Modules.Count contract must remain 15.");
            Assert.That(app.SocraticDebateService, Is.Not.Null);

            // Ensure Studio Cozy Study Desk mode (not Overlay)
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            MiyukiUnityBridge bridge = app.Context.Bridge;
            Assert.That(bridge, Is.Not.Null);
            bridge.SetDesktopOverlayMode(false);
            bridge.SetBackdropPreset("Cozy Study Desk");
            bridge.SetEnvironmentPreset("Daylight Sun");
            bridge.SetSeatedMode(true);
            yield return null;
            yield return null;

            // Ingest a sample study doc so citations are live RAG-backed [File §Section]
            RagDocumentRecordDto doc = app.RagStudyService.IngestText(
                "study_vault.md",
                "# FSRS\nFree Spaced Repetition Scheduler adapts stability and difficulty after each review rating to optimize retention.",
                "md",
                out string ingestErr);
            Assert.That(doc, Is.Not.Null, ingestErr);

            // 1. Start Seated Desk Debate (no modal open yet -> clean Seated 3D board + pointing pose!)
            Task<SocraticDebateSessionSnapshot> startTask = app.SocraticDebateService.StartDebateAsync(
                "FSRS Spaced Repetition vs Cramming",
                doc.docId,
                SocraticDebateStateDto.PartnerAnimeClassmate,
                enableDuoStage: false);
            while (!startTask.IsCompleted) yield return null;
            Assert.That(startTask.IsFaulted, Is.False, startTask.Exception?.ToString());
            Assert.That(startTask.Result.IsActive, Is.True);
            Assert.That(bridge.IsHoloChalkBoardVisible, Is.True);

            // Hold clean pointing pose toward PRO bullet for deterministic visual capture
            bridge.PointAtHoloChalk(HoloChalkHighlightSide.Pro, 0, holdSeconds: 5.0f, immediate: true);
            for (int f = 0; f < 6; f++) yield return null;

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round_c1"));
            Directory.CreateDirectory(rendersDir);
            Camera cam = bridge.MainCamera != null ? bridge.MainCamera : Camera.main;
            Assert.That(cam, Is.Not.Null);

            string seatedPath = Path.Combine(rendersDir, "debate_c1_seated_chalkboard_studio.png");
            yield return CaptureAndSave(cam, 1280, 720, seatedPath);

            // 2. Open WatchAlongAndRagModal -> Tab 2 ("Debate") -> triggers drawer shift & shows full interactive cards
            app.CompanionUi.OpenWatchAlongAndRagModal(2);
            yield return null;
            WatchAlongRagModalView ragView = app.CompanionUi.View?.WatchAlongRagView;
            Assert.That(ragView?.TabDebateButton, Is.Not.Null);
            app.SocraticDebateService.AskProof();
            app.SocraticDebateService.VoteWinner(SocraticVoteChoice.Pro);
            FsrsCardStateDto fsrs = app.SocraticDebateService.ExportToFsrs(FsrsRating.Hard);
            Assert.That(fsrs, Is.Not.Null);
            app.SocraticDebateService.SaveTakeaway();
            for (int f = 0; f < 6; f++) yield return null;

            Assert.That(bridge.GetHoloChalkBoardDiagnostics().IsDrawerShifted, Is.True);
            string modalPath = Path.Combine(rendersDir, "debate_c1_modal_cards_studio.png");
            yield return CaptureAndSave(cam, 1280, 720, modalPath);

            // 3. Switch to Co-Present Duo Stage (close right modal so Duo + elevated 1.12x0.62 board are showcased clearly)
            app.CompanionUi.CloseAllDrawers();
            yield return null;
            Task<bool> duoTask = app.SocraticDebateService.SetDuoStageEnabledAsync(true);
            while (!duoTask.IsCompleted) yield return null;
            Assert.That(duoTask.IsFaulted, Is.False, duoTask.Exception?.ToString());
            Assert.That(duoTask.Result, Is.True, "Co-Present Duo Stage must activate cleanly.");
            Assert.That(bridge.GetHoloChalkBoardDiagnostics().IsDuoLayout, Is.True);
            for (int f = 0; f < 10; f++) yield return null;

            string duoPath = Path.Combine(rendersDir, "debate_c1_duo_stage_studio.png");
            yield return CaptureAndSave(cam, 1280, 720, duoPath);

            // 4. Verify Option 1 ASMR auto-hides board, then CloseDebate cleans up and restores HoloMonitor_Sub!
            Task<bool> duoOffTask = app.SocraticDebateService.SetDuoStageEnabledAsync(false);
            while (!duoOffTask.IsCompleted) yield return null;
            bridge.SetActivity("AsmrHeadRest", syncCamera: false);
            yield return null;
            yield return null;
            Assert.That(bridge.IsHoloChalkBoardVisible, Is.False, "Holo-Chalk Board MUST auto-hide during Option 1 ASMR.");

            bridge.SetActivity("SeatedIdle", syncCamera: false);
            app.SocraticDebateService.CloseDebate();
            yield return null;
            Assert.That(bridge.IsHoloChalkBoardVisible, Is.False);
            Transform cozyDesk = bridge.BackdropController != null && bridge.BackdropController.CozyStudyDeskRoot != null
                ? bridge.BackdropController.CozyStudyDeskRoot.transform
                : null;
            if (cozyDesk != null)
            {
                Transform monitorSub = cozyDesk.Find("HoloMonitor_Sub");
                if (monitorSub != null)
                {
                    Assert.That(monitorSub.gameObject.activeSelf, Is.True, "HoloMonitor_Sub must be restored active after Duo exit + CloseDebate.");
                }
            }
        }

        private static IEnumerator CaptureAndSave(Camera cam, int width, int height, string outPath)
        {
            Canvas.ForceUpdateCanvases();
            yield return null;
            Canvas.ForceUpdateCanvases();

            Transform uiTf = cam.transform.Find("MiyukiUiOverlayCamera");
            Camera uiCam = uiTf != null ? uiTf.GetComponent<Camera>() : null;
            UniversalAdditionalCameraData baseData = cam.GetUniversalAdditionalCameraData();
            bool renderUiOverlay = uiCam != null && uiCam.enabled && uiCam.gameObject.activeInHierarchy;

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            rt.Create();

            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;
            if (!renderUiOverlay)
            {
                try
                {
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                    File.WriteAllBytes(outPath, ImageConversion.EncodeToPNG(tex));
                    UnityEngine.Object.Destroy(tex);
                    Assert.That(File.Exists(outPath), Is.True, $"Missing capture at {outPath}");
                }
                finally
                {
                    RenderTexture.active = prevActive;
                    cam.targetTexture = prevTarget;
                    rt.Release();
                    UnityEngine.Object.Destroy(rt);
                }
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
