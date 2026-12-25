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
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public class Phase16WatchAlongRagPlayModeTests
    {
        private const string SceneName = "DesktopCompanion";

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public string NextOpenFilePath { get; set; }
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
            public string OpenFileDialog(string title, string filter, string defaultExt) => NextOpenFilePath;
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

        private sealed class FakeInMemoryScreenCaptureProvider : IScreenCaptureProvider
        {
            public bool IsSupported => true;
            public string ForegroundTitle { get; set; } = "Episode 12 - Starlight Academy [1080p]";
            public int FrameSeed { get; set; } = 1;

            public string GetForegroundWindowTitle() => ForegroundTitle;

            public ScreenCaptureFrame CaptureFrame(
                ScreenCaptureMode mode = ScreenCaptureMode.ForegroundWindow,
                int maxWidth = 640,
                int maxHeight = 360,
                int jpegQuality = 72)
            {
                const int w = 64;
                const int h = 36;
                byte[] rgb24 = new byte[w * h * 3];
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int idx = (y * w + x) * 3;
                        bool flip = FrameSeed % 2 == 0;
                        rgb24[idx] = (byte)(flip ? 40 + x * 3 : 220 - x * 2);
                        rgb24[idx + 1] = (byte)(60 + y * 4);
                        rgb24[idx + 2] = (byte)(flip ? 220 - y * 3 : 80 + x * 2);
                    }
                }

                ScreenFrameMetrics.ComputeLumaAndDHash(rgb24, w, h, out float[] lumaGrid, out ulong dHash);
                byte[] jpg = ImageConversion.EncodeArrayToJPG(rgb24, GraphicsFormat.R8G8B8_SRGB, w, h, w * 3u, jpegQuality);

                return new ScreenCaptureFrame
                {
                    Success = true,
                    BlockedByPrivacy = false,
                    WindowTitle = ForegroundTitle,
                    ProcessName = "media_player.exe",
                    Width = w,
                    Height = h,
                    ImageBase64Jpeg = Convert.ToBase64String(jpg),
                    LumaGrid8x8 = lumaGrid,
                    PerceptualHash64 = dHash ^ (ulong)FrameSeed
                };
            }

            public void Dispose() { }
        }

        private sealed class StubShowcaseLlmProvider : ILlmProvider
        {
            public LlmChatRequest LastRequest { get; private set; }
            public LlmConnectionState LastConnectionState => LlmConnectionState.Connected;
            public string ActiveBackendLabel => "Stub Showcase VLM";

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "stub-showcase-vlm" });

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "stub-showcase-vlm" });

            public Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, CancellationToken ct = default)
                => Task.FromResult(true);

            public Task<LlmChatResponse> StreamChatAsync(LlmChatRequest request, Action<string> onPartialCleanText, CancellationToken ct = default)
            {
                ct.ThrowIfCancellationRequested();
                LastRequest = request;

                string raw;
                if (request != null && !string.IsNullOrEmpty(request.ImageBase64Jpeg))
                {
                    raw = "[emotion:surprised][gesture:Wave] Ooh, huge plot twist on screen!";
                }
                else if (request?.RagContextChunks != null && request.RagContextChunks.Count > 0)
                {
                    raw = "[emotion:happy][gesture:Nod] Dual-Kawase blur runs 4 downsample passes before frosted glass compositing [shader_notes.md §Frosted Glass].";
                }
                else if (request?.SystemPrompt != null && request.SystemPrompt.IndexOf("reacting to the user", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    raw = "[emotion:happy][gesture:Peace] Right?! I didn't expect that reveal at all—let's keep watching together!";
                }
                else
                {
                    raw = "[emotion:surprised][gesture:Wave] Ooh, huge plot twist on screen! Did you see that scene?";
                }

                ParsedCompanionReply parsed = EmotionGestureParser.Parse(raw);
                onPartialCleanText?.Invoke(parsed.CleanText);
                return Task.FromResult(new LlmChatResponse(
                    raw,
                    parsed.CleanText,
                    parsed.Emotion,
                    parsed.Gesture,
                    usedFallback: false,
                    statusNote: "Stub Showcase VLM",
                    tokensPerSec: 32f,
                    modelUsed: "stub-showcase-vlm",
                    spokenJapaneseText: parsed.SpokenJapaneseText));
            }
        }

        private string _tempDir;
        private FakeWindowAdapter _fakeWindow;
        private FakeInMemoryScreenCaptureProvider _fakeCapture;
        private StubShowcaseLlmProvider _stubLlm;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiPhase16Play_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _fakeWindow = new FakeWindowAdapter();
            _fakeCapture = new FakeInMemoryScreenCaptureProvider();
            _stubLlm = new StubShowcaseLlmProvider();

            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = _fakeWindow;
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();
            DesktopCompanionApp.ScreenCaptureOverrideForTests = _fakeCapture;
            DesktopCompanionApp.LlmProviderOverrideForTests = _stubLlm;
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            DesktopCompanionApp.ScreenCaptureOverrideForTests = null;
            DesktopCompanionApp.LlmProviderOverrideForTests = null;
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }

        [UnityTest]
        public IEnumerator Release30B_WatchAlongAndRagCoachUi_CaptureShowcaseRenders()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            var app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            var bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(app.WatchAlongService, Is.Not.Null);
            Assert.That(app.RagStudyService, Is.Not.Null);
            Assert.That(app.Modules.Count, Is.EqualTo(15));

            Camera cam = Camera.main;
            Assert.That(cam, Is.Not.Null);

            string rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders", "round30b"));
            Directory.CreateDirectory(rendersDir);

            app.WindowController.SetMode(DesktopWindowMode.Studio);
            yield return null;
            yield return null;

            WatchAlongVlmService watch = app.WatchAlongService;
            LocalRagStudyService rag = app.RagStudyService;
            CharacterRosterService roster = app.CharacterRosterService;

            try
            {
                // 1. Watch-Along live + "LIVE • Watching" badge + modal + reaction speech bubble
                app.CompanionUi.OpenWatchAlongAndRagModal(0);
                app.CompanionUi.ResetPointerIdle();
                watch.StartWatching(WatchAlongMode.AnimeMovie, 8, groupBanter: false);
                _fakeCapture.FrameSeed = 1;
                watch.Tick(8.1f);

                float dl = Time.realtimeSinceStartup + 10f;
                while (watch.LastObservationTask != null && !watch.LastObservationTask.IsCompleted && Time.realtimeSinceStartup < dl)
                    yield return null;

                yield return new WaitForSeconds(0.35f);
                for (int f = 0; f < 4; f++) yield return null;

                DesktopUiView view = app.CompanionUi.View;
                Assert.That(view.WatchAlongRagModalRoot.activeSelf, Is.True);
                Assert.That(view.WatchAlongLiveBadgeRoot.activeSelf, Is.True);
                Assert.That(view.SpeechBubbleRoot.activeSelf, Is.True);
                Assert.That(view.SpeechBodyText.text, Does.Contain("Ooh, huge plot twist on screen!"));
                Assert.That(view.WatchAlongRagView.WatchReactionText.text, Does.Contain("Ooh, huge plot twist on screen!"));
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "watch_along_live_studio.png"));

                // 2. 2-companion Shared-Room Co-Presence reacting to Watch-Along observation with speaker-tagged banter in Chat
                app.CompanionUi.CloseAllDrawers();
                app.CompanionUi.HideSpeechBubble();
                roster.AddMixedStyleClone("Aria", "SemiRealisticPBR");
                GroupDanceConfigDto cfg2 = roster.GroupConfig.Clone();
                cfg2.squadCount = 2;
                cfg2.formation = "Duo";
                cfg2.groupBanterEnabled = true;
                roster.UpdateGroupConfig(cfg2);

                Task<bool> roomTask = roster.StartSharedRoomAsync();
                dl = Time.realtimeSinceStartup + 10f;
                while (!roomTask.IsCompleted && Time.realtimeSinceStartup < dl) yield return null;
                Assert.That(roomTask.Result, Is.True);

                watch.StartWatching(WatchAlongMode.AnimeMovie, 5, groupBanter: true);
                _fakeCapture.FrameSeed = 2;
                watch.Tick(5.1f);

                dl = Time.realtimeSinceStartup + 10f;
                while (watch.LastObservationTask != null && !watch.LastObservationTask.IsCompleted && Time.realtimeSinceStartup < dl)
                    yield return null;

                Assert.That(app.GroupChatDirectorService.LastBanterTurnCount, Is.EqualTo(1));
                app.CompanionUi.OpenChatDrawer();
                app.CompanionUi.HideSpeechBubble();
                for (int i = 0; i < 6; i++)
                {
                    roster.Director.StepSharedRoomHangout(0.08f);
                    yield return null;
                }
                yield return new WaitForSeconds(0.25f);
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "watch_along_group_banter_studio.png"));

                watch.StopWatching();
                roster.StopSharedRoom();
                app.CompanionUi.CloseAllDrawers();
                yield return null;

                // 3. Study RAG Coach modal: indexed docs + grounded Q&A answer with [shader_notes.md §Frosted Glass] citation
                RagDocumentRecordDto doc1 = rag.IngestText(
                    "shader_notes.md",
                    "# Frosted Glass\nDual-Kawase blur runs 4 downsample passes before frosted glass compositing over UI panels.",
                    "md",
                    out string err1);
                Assert.That(doc1, Is.Not.Null, err1);

                RagDocumentRecordDto doc2 = rag.IngestText(
                    "lecture_slides.pdf",
                    "# URP Render Passes\nOpaque scene color is copied to _CameraOpaqueTexture before UI overlay rendering.",
                    "pdf",
                    out string err2);
                Assert.That(doc2, Is.Not.Null, err2);

                app.CompanionUi.OpenWatchAlongAndRagModal(1);
                app.CompanionUi.ResetPointerIdle();
                view.WatchAlongRagView.RagQuestionInput.text = "How does Dual-Kawase blur work?";
                view.WatchAlongRagView.RagAskButton.onClick.Invoke();

                dl = Time.realtimeSinceStartup + 10f;
                while (Time.realtimeSinceStartup < dl &&
                       !view.WatchAlongRagView.RagAnswerText.text.Contains("[shader_notes.md"))
                {
                    yield return null;
                }

                yield return new WaitForSeconds(0.35f);
                for (int f = 0; f < 4; f++) yield return null;
                Assert.That(view.WatchAlongRagView.TabRagBody.activeSelf, Is.True);
                Assert.That(view.WatchAlongRagView.RagAnswerText.text, Does.Contain("[shader_notes.md"));
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "rag_study_coach_modal_studio.png"));

                // 4. Interactive Pomodoro Study Quiz flashcard + Reveal + FSRS Rating Bar + Due Today badge
                Assert.That(view.WatchAlongRagView.QuizDueBadgeText, Is.Not.Null);
                Assert.That(view.WatchAlongRagView.QuizDueBadgeText.text, Does.StartWith("Due Today: "));
                Assert.That(view.WatchAlongRagView.QuizRateAgainButton, Is.Not.Null);
                Assert.That(view.WatchAlongRagView.QuizRateHardButton, Is.Not.Null);
                Assert.That(view.WatchAlongRagView.QuizRateGoodButton, Is.Not.Null);
                Assert.That(view.WatchAlongRagView.QuizRateEasyButton, Is.Not.Null);
                view.WatchAlongRagView.QuizMeButton.onClick.Invoke();
                yield return null;
                view.WatchAlongRagView.QuizRevealButton.onClick.Invoke();
                yield return null;
                Assert.That(view.WatchAlongRagView.QuizAnswerText.text, Does.StartWith("Answer: "));
                view.WatchAlongRagView.QuizGotItButton.onClick.Invoke();
                yield return null;
                Assert.That(view.WatchAlongRagView.QuizQuestionText.text, Is.Not.Empty);
                Assert.That(view.WatchAlongRagView.QuizScoreText.text, Is.EqualTo("Score: 1 / 1"));
                Assert.That(view.WatchAlongRagView.QuizAnswerText.text, Does.StartWith("Good (next: "));
                yield return CaptureAndSave(cam, 1280, 720, Path.Combine(rendersDir, "rag_quiz_flashcard_studio.png"));

                // 5. Verify per-doc Sum / Quiz / x buttons, Mode/Stepper/Banter/AskScreen/Privacy UI, Stop badge, + Add Doc, Chat RAG, Settings shortcut, & Overlay 460x640
                var sumBtn = view.WatchAlongRagView.DocsListContent.GetChild(0).Find("SumBtn")?.GetComponent<UnityEngine.UI.Button>();
                var quizRowBtn = view.WatchAlongRagView.DocsListContent.GetChild(0).Find("QuizBtn")?.GetComponent<UnityEngine.UI.Button>();
                Assert.That(sumBtn, Is.Not.Null);
                Assert.That(quizRowBtn, Is.Not.Null);
                view.WatchAlongRagView.RagAnswerText.text = string.Empty;
                sumBtn.onClick.Invoke();
                dl = Time.realtimeSinceStartup + 10f;
                while (Time.realtimeSinceStartup < dl &&
                       (string.IsNullOrEmpty(view.WatchAlongRagView.RagAnswerText.text) ||
                        view.WatchAlongRagView.RagAnswerText.text.StartsWith("Summarizing", StringComparison.Ordinal)))
                {
                    yield return null;
                }
                Assert.That(view.WatchAlongRagView.RagAnswerText.text, Is.Not.Empty);
                quizRowBtn.onClick.Invoke();
                yield return null;
                Assert.That(view.WatchAlongRagView.QuizQuestionText.text, Does.Contain("shader_notes.md"));

                app.CompanionUi.OpenWatchAlongAndRagModal(0);
                view.WatchAlongRagView.ModeButtons["Gaming"].onClick.Invoke();
                yield return null;
                Assert.That(watch.Mode, Is.EqualTo(WatchAlongMode.Gaming));
                view.WatchAlongRagView.IntervalPlusButton.onClick.Invoke();
                yield return null;
                Assert.That(watch.IntervalSeconds, Is.EqualTo(6));
                Assert.That(view.WatchAlongRagView.IntervalValueText.text, Is.EqualTo("6s"));
                view.WatchAlongRagView.IntervalMinusButton.onClick.Invoke();
                yield return null;
                Assert.That(watch.IntervalSeconds, Is.EqualTo(5));
                view.WatchAlongRagView.GroupBanterButton.onClick.Invoke();
                yield return null;
                Assert.That(view.WatchAlongRagView.GroupBanterLabel.text, Is.EqualTo("Group Watch Banter: Off"));
                view.WatchAlongRagView.GroupBanterButton.onClick.Invoke();
                yield return null;
                Assert.That(view.WatchAlongRagView.GroupBanterLabel.text, Is.EqualTo("Group Watch Banter: On"));
                view.WatchAlongRagView.GroupBanterButton.onClick.Invoke();

                watch.StartWatching(WatchAlongMode.Gaming, 8, false);
                yield return null;
                Assert.That(view.WatchAlongLiveBadgeRoot.activeSelf, Is.True);
                Assert.That(view.WatchAlongLiveLabelText.text, Is.EqualTo("LIVE • Watching (Gaming)"));
                view.WatchAlongLiveStopButton.onClick.Invoke();
                yield return null;
                Assert.That(watch.IsWatching, Is.False);
                Assert.That(view.WatchAlongLiveBadgeRoot.activeSelf, Is.False);

                // Privacy block & Ask Screen UI flow
                _fakeCapture.ForegroundTitle = "Bitwarden - Vault";
                view.WatchAlongRagView.ScreenQuestionInput.text = "What is on screen?";
                view.WatchAlongRagView.AskScreenButton.onClick.Invoke();
                yield return null;
                Assert.That(view.WatchAlongRagView.WatchReactionText.text, Does.Contain("Privacy Protected"));
                _fakeCapture.ForegroundTitle = "Episode 12 - Starlight Academy [1080p]";

                app.CompanionUi.OpenWatchAlongAndRagModal(1);
                string studyFile = Path.Combine(_tempDir, "urp_study.md");
                File.WriteAllText(studyFile, "# URP DepthNormals\nDepthNormals pass enables screen-space outlines and frosted blur.");
                _fakeWindow.NextOpenFilePath = studyFile;
                view.WatchAlongRagView.AddDocButton.onClick.Invoke();
                yield return null;
                Assert.That(rag.GetDocumentSummaries().Count, Is.EqualTo(3));

                var delBtn = view.WatchAlongRagView.DocsListContent.GetChild(2).Find("DelBtn")?.GetComponent<UnityEngine.UI.Button>();
                Assert.That(delBtn, Is.Not.Null);
                delBtn.onClick.Invoke();
                yield return null;
                Assert.That(rag.GetDocumentSummaries().Count, Is.EqualTo(2));

                rag.SetRagChatContextEnabled(true);
                Task<LlmChatResponse> ragChatTask = app.CompanionUi.SendChatMessageAsync("What does Frosted Glass blur do?");
                dl = Time.realtimeSinceStartup + 10f;
                while (!ragChatTask.IsCompleted && Time.realtimeSinceStartup < dl) yield return null;
                Assert.That(_stubLlm.LastRequest?.RagContextChunks, Is.Not.Null);
                Assert.That(_stubLlm.LastRequest.RagContextChunks.Count, Is.GreaterThan(0));

                view.WatchAlongRagView.RagChatToggleButton.onClick.Invoke();
                Assert.That(rag.IsRagChatContextEnabled, Is.False);
                app.CompanionUi.CloseAllDrawers();
                view.SettingsWatchRagButton.onClick.Invoke();
                yield return null;
                Assert.That(view.WatchAlongRagModalRoot.activeSelf, Is.True);

                // Overlay 460x640 mode modal positioning
                app.WindowController.SetMode(DesktopWindowMode.Overlay);
                yield return null;
                Assert.That(view.WatchAlongRagModalRect.sizeDelta.x, Is.EqualTo(412f).Within(0.5f));
                Assert.That(view.WatchAlongRagModalRect.sizeDelta.y, Is.EqualTo(444f).Within(0.5f));
                app.WindowController.SetMode(DesktopWindowMode.Studio);
                yield return null;

                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                watch.StopWatching();
                roster.StopSharedRoom();
                app.CompanionUi.CloseAllDrawers();
                app.CompanionUi.HideSpeechBubble();
                bridge.SetBackdropPreset("Cozy Study Desk");
                bridge.SetWorkPeriod("Auto", immediate: true);
                bridge.SetRoomRealismBlend(0f);
                bridge.SetExpression("Neutral");
            }

            Assert.That(app.Modules.Count, Is.EqualTo(15));
            yield return null;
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
