using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopVoiceSttMultiLlmTests
    {
        private const string DesktopScenePath = "Assets/Scenes/DesktopCompanion.unity";

        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1765300000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 9, 22, 15, 0);
            public float RealtimeSinceStartup { get; set; } = 10f;

            public void AdvanceSeconds(float seconds)
            {
                RealtimeSinceStartup += seconds;
                UtcNowMs += (long)(seconds * 1000f);
                LocalNow = LocalNow.AddSeconds(seconds);
            }
        }

        private sealed class FakeVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; set; }
            public int StopCalls { get; private set; }
            public string ActiveVoiceName => "FakeSapiVoice";
            public void Speak(string text, float rate = 1f, float volume = 1f) => IsSpeaking = true;
            public void Stop()
            {
                StopCalls++;
                IsSpeaking = false;
            }
            public void Dispose() { }
        }

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public bool SummonRegistered { get; private set; }
            public bool PttRegistered { get; private set; }
            public event Action<TrayMenuCommand> OnTrayCommand { add { } remove { } }
            public event Action OnSummonHotkeyPressed { add { } remove { } }
            public event Action OnPushToTalkHotkeyPressed;
            public event Action OnDisplayChanged { add { } remove { } }

            public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough) { }
            public void SetClickThrough(bool clickThrough) { }
            public void ShowWindow(bool visible) { }
            public bool IsWindowVisible() => true;
            public bool IsWindowMinimized() => false;
            public WindowRect GetWindowRect() => new WindowRect(0, 0, 1280, 720);
            public void SetWindowRect(int x, int y, int width, int height) { }
            public Vector2Int GetCursorScreenPos() => Vector2Int.zero;
            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch)
            {
                cx = cy = cw = ch = 0;
                return false;
            }
            public bool IsFullscreenAppActive() => false;
            public IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { GetPrimaryWorkArea() };
            public MonitorWorkArea GetPrimaryWorkArea() => new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1");
            public MonitorWorkArea GetCurrentMonitorWorkArea() => GetPrimaryWorkArea();
            public void ShowTrayIcon(string tooltip) { }
            public void UpdateTrayMenuState(bool isVisible, DesktopWindowMode mode, bool clickThroughLocked, bool focusTimerRunning = false) { }
            public void HideTrayIcon() { }
            public bool RegisterSummonHotkey() { SummonRegistered = true; return true; }
            public void UnregisterSummonHotkey() => SummonRegistered = false;
            public bool RegisterPushToTalkHotkey() { PttRegistered = true; return true; }
            public void UnregisterPushToTalkHotkey() => PttRegistered = false;
            public string OpenFileDialog(string title, string filter, string defaultExt) => null;
            public string SaveFileDialog(string title, string filter, string defaultExt, string defaultFileName) => null;
            public void ProcessNativeMessages() { }
            public void Dispose()
            {
                SummonRegistered = false;
                PttRegistered = false;
            }

            public void SimulatePushToTalkHotkey() => OnPushToTalkHotkeyPressed?.Invoke();
        }

        private sealed class FakeCancellableLlmProvider : ILlmProvider
        {
            private int _callCount;
            public LlmConnectionState LastConnectionState => LlmConnectionState.Connected;
            public string ActiveBackendLabel => "MockStreaming";
            public bool WasCancelled { get; private set; }
            public LlmChatRequest LastRequest { get; private set; }
            public TaskCompletionSource<LlmChatResponse> PendingTcs { get; private set; }

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "mock-model" });

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "mock-model" });

            public Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, CancellationToken ct = default)
                => Task.FromResult(true);

            public Task<LlmChatResponse> StreamChatAsync(LlmChatRequest request, Action<string> onPartialCleanText, CancellationToken ct = default)
            {
                _callCount++;
                LastRequest = request;
                if (_callCount == 1)
                {
                    PendingTcs = new TaskCompletionSource<LlmChatResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
                    ct.Register(() =>
                    {
                        WasCancelled = true;
                        PendingTcs.TrySetCanceled(ct);
                    });
                    onPartialCleanText?.Invoke("Partial reply");
                    return PendingTcs.Task;
                }

                var resp = new LlmChatResponse(
                    "[emotion:happy][gesture:Nod] Checking your schedule now.",
                    "Checking your schedule now.",
                    "happy",
                    "Nod",
                    usedFallback: false,
                    statusNote: "Mock",
                    tokensPerSec: 30f,
                    modelUsed: "mock-model");
                onPartialCleanText?.Invoke(resp.CleanText);
                return Task.FromResult(resp);
            }
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "Miyuki23BTests_" + Guid.NewGuid().ToString("N"));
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
        public void WavPcmParser_EncodesMono16kHzWav_DownmixesStereo_AndRunsPureCSharpVad()
        {
            // 1. Stereo 48kHz sine wave -> downmix + resample -> 16kHz mono RIFF WAV
            int srcRate = 48000;
            int srcFrames = 4800; // 0.1s
            var stereo = new float[srcFrames * 2];
            for (int i = 0; i < srcFrames; i++)
            {
                float s = Mathf.Sin(2f * Mathf.PI * 440f * i / srcRate) * 0.5f;
                stereo[i * 2] = s;
                stereo[i * 2 + 1] = s;
            }

            byte[] wavBytes = WavPcmParser.EncodeWavPcm16(stereo, channels: 2, sampleRate: srcRate);
            Assert.That(WavPcmParser.TryParseWavPcm16(wavBytes, out float[] decoded, out int outCh, out int outSr, out string err), Is.True, err);
            Assert.That(outCh, Is.EqualTo(1));
            Assert.That(outSr, Is.EqualTo(16000));
            Assert.That(decoded.Length, Is.InRange(1580, 1620));

            // 2. Clamping and NaN/Infinity safety
            var wild = new[] { -3.5f, float.NaN, float.PositiveInfinity, 2.5f };
            byte[] clampedWav = WavPcmParser.EncodeWavPcm16(wild, channels: 1, sampleRate: 16000);
            Assert.That(WavPcmParser.TryParseWavPcm16(clampedWav, out float[] clampedDecoded, out _, out _, out _), Is.True);
            Assert.That(clampedDecoded[0], Is.EqualTo(-1f).Within(0.001f));
            Assert.That(clampedDecoded[1], Is.EqualTo(0f).Within(0.001f));
            Assert.That(clampedDecoded[2], Is.EqualTo(0f).Within(0.001f));
            Assert.That(clampedDecoded[3], Is.EqualTo(1f).Within(0.001f));

            // 3. RMS & VAD speech detection + silence trimming
            var paddedSpeech = new float[3200]; // 10 windows of 320 samples
            for (int i = 960; i < 1920; i++)
            {
                paddedSpeech[i] = Mathf.Sin(i * 0.25f) * 0.4f;
            }
            Assert.That(WavPcmParser.ComputeRms(paddedSpeech, 0, 320), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(WavPcmParser.ComputeRms(paddedSpeech, 960, 320), Is.GreaterThan(0.15f));
            Assert.That(WavPcmParser.HasSpeechActivity(paddedSpeech, rmsThreshold: 0.02f, minActiveWindows: 2), Is.True);
            Assert.That(WavPcmParser.HasSpeechActivity(new float[1280], rmsThreshold: 0.01f), Is.False);

            float[] trimmed = WavPcmParser.TrimSilence(paddedSpeech, channels: 1, rmsThreshold: 0.02f, windowFrames: 320, padWindows: 1);
            Assert.That(trimmed.Length, Is.GreaterThanOrEqualTo(960));
            Assert.That(trimmed.Length, Is.LessThan(paddedSpeech.Length));
            Assert.That(WavPcmParser.TrimSilence(new float[960]), Is.Empty);
        }

        [Test]
        public void LocalWhisperSttClient_EnforcesLoopback_AndParsesOpenAiAndWhisperCppResponses()
        {
            var bus = new CompanionEventBus();
            var statusHistory = new List<WhisperSttStatus>();
            bus.Subscribe<WhisperSttStatusChangedEvent>(e => statusHistory.Add(e.Status));

            var calledUrls = new List<string>();
            bool simulateWhisperCpp404 = false;

            var client = new LocalWhisperSttClient(bus, (method, url, bodyBytes, ct) =>
            {
                calledUrls.Add($"{method} {url}");
                if (method == "GET" && url.EndsWith("/health", StringComparison.Ordinal))
                {
                    return Task.FromResult((true, 200L, "{\"status\":\"ok\"}", string.Empty));
                }
                if (method == "POST" && url.EndsWith("/v1/audio/transcriptions", StringComparison.Ordinal))
                {
                    if (simulateWhisperCpp404)
                    {
                        return Task.FromResult((false, 404L, string.Empty, "HTTP 404"));
                    }
                    return Task.FromResult((true, 200L, "{\"text\":\"  Hello Miyuki from OpenAI Whisper!  \"}", string.Empty));
                }
                if (method == "POST" && url.EndsWith("/inference", StringComparison.Ordinal))
                {
                    return Task.FromResult((true, 200L, "{\"text\":\"  Fallback whisper.cpp transcript  \"}", string.Empty));
                }
                return Task.FromResult((false, 404L, string.Empty, "HTTP 404"));
            });

            // Non-loopback URLs blocked before HTTP call
            Assert.That(client.ProbeHealthAsync("https://evil.example.com:8178").GetAwaiter().GetResult(), Is.False);
            Assert.That(client.Status, Is.EqualTo(WhisperSttStatus.Unavailable));
            Assert.That(client.TranscribePcmAsync("http://169.254.169.254", new[] { 0.2f, -0.2f }, 1, 16000).GetAwaiter().GetResult(), Is.Empty);
            Assert.That(calledUrls, Is.Empty);

            // Health probe succeeds on loopback
            Assert.That(client.ProbeHealthAsync("http://127.0.0.1:8178").GetAwaiter().GetResult(), Is.True);
            Assert.That(client.Status, Is.EqualTo(WhisperSttStatus.Ready));
            Assert.That(statusHistory, Does.Contain(WhisperSttStatus.Probing));
            Assert.That(statusHistory, Does.Contain(WhisperSttStatus.Ready));

            // OpenAI /v1/audio/transcriptions JSON parse
            var pcm = new[] { 0.1f, -0.2f, 0.3f, -0.1f };
            string openAiText = client.TranscribePcmAsync("http://127.0.0.1:8178", pcm, 1, 16000, "en").GetAwaiter().GetResult();
            Assert.That(openAiText, Is.EqualTo("Hello Miyuki from OpenAI Whisper!"));

            // whisper.cpp /inference fallback on 404
            simulateWhisperCpp404 = true;
            string cppText = client.TranscribePcmAsync("http://127.0.0.1:8178", pcm, 1, 16000, "ja").GetAwaiter().GetResult();
            Assert.That(cppText, Is.EqualTo("Fallback whisper.cpp transcript"));
            Assert.That(calledUrls[calledUrls.Count - 1], Does.EndWith("/inference"));
        }

        [Test]
        public void LocalLlmClient_SupportsOllamaDiscoveryAndNdjson_FastDeepModels_And500msWarmupTimeout()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var requestedUrls = new List<string>();
            string lastOllamaBody = null;

            var client = new LocalLlmClient(clock, new LocalPersonaFallback(clock), bus, async (method, url, body, ct) =>
            {
                requestedUrls.Add($"{method} {url}");
                if (method == "GET" && url.EndsWith("/api/tags", StringComparison.Ordinal))
                {
                    return (true, 200L, "{\"models\":[{\"name\":\"gemma3:4b\"},{\"name\":\"qwen2.5:7b\"}]}", string.Empty);
                }
                if (method == "POST" && url.EndsWith("/v1/chat/completions", StringComparison.Ordinal))
                {
                    // Simulate Ollama without /v1/chat/completions
                    return (false, 404L, string.Empty, "HTTP 404");
                }
                if (method == "POST" && url.EndsWith("/api/chat", StringComparison.Ordinal))
                {
                    lastOllamaBody = body;
                    if (body.Contains("\"stream\":false", StringComparison.Ordinal))
                    {
                        // Simulate hung warmup to exercise 500ms CTS cancellation
                        await Task.Delay(2500, ct).ConfigureAwait(false);
                        return (true, 200L, "{}", string.Empty);
                    }
                    string ndjson =
                        "{\"message\":{\"role\":\"assistant\",\"content\":\"[emotion:happy][gesture:Wave] \"},\"done\":false}\n" +
                        "{\"message\":{\"role\":\"assistant\",\"content\":\"Ollama streaming works!\"},\"done\":false}\n" +
                        "{\"message\":{\"role\":\"assistant\",\"content\":\"\"},\"done\":true}\n";
                    return (true, 200L, ndjson, string.Empty);
                }
                return (false, 404L, string.Empty, "HTTP 404");
            });

            // 1. Ollama /api/tags discovery
            IReadOnlyList<string> tags = client.DiscoverModelsAsync("http://127.0.0.1:11434", LlmBackendKind.Ollama).GetAwaiter().GetResult();
            Assert.That(tags, Is.EqualTo(new[] { "gemma3:4b", "qwen2.5:7b" }));

            // 2. Ollama /api/chat NDJSON fallback parsing
            var req = new LlmChatRequest
            {
                BaseUrl = "http://127.0.0.1:11434",
                BackendKind = LlmBackendKind.Ollama,
                Model = "gemma3:4b",
                UserMessage = "Test Ollama",
                LlmEnabled = true
            };
            var partials = new List<string>();
            LlmChatResponse resp = client.StreamChatAsync(req, p => partials.Add(p)).GetAwaiter().GetResult();
            Assert.That(resp.UsedFallback, Is.False);
            Assert.That(resp.Emotion, Is.EqualTo("happy"));
            Assert.That(resp.Gesture, Is.EqualTo("Wave"));
            Assert.That(resp.CleanText, Is.EqualTo("Ollama streaming works!"));
            Assert.That(lastOllamaBody, Does.Contain("\"keep_alive\":\"5m\""));
            Assert.That(partials, Is.Not.Empty);

            // 3. WarmupAsync 500ms timeout returns false cleanly without throwing, and rejects non-loopback
            Assert.That(client.WarmupAsync("https://evil.example.com:11434", LlmBackendKind.Ollama, "gemma3:4b").GetAwaiter().GetResult(), Is.False);
            bool warmed = client.WarmupAsync("http://127.0.0.1:11434", LlmBackendKind.Ollama, "gemma3:4b").GetAwaiter().GetResult();
            Assert.That(warmed, Is.False);

            // 4. Fast/Deep model selection precedence
            var dto = new DesktopSettingsDto
            {
                useDeepModelMode = false,
                fastChatModel = "fast-3b",
                deepStudyModel = "deep-14b",
                selectedModel = "sel-7b",
                preferredLmStudioModel = "pref-4b"
            };
            Assert.That(dto.ResolveActiveChatModel(), Is.EqualTo("fast-3b"));
            dto.useDeepModelMode = true;
            Assert.That(dto.ResolveActiveChatModel(), Is.EqualTo("deep-14b"));
            dto.deepStudyModel = "";
            Assert.That(dto.ResolveActiveChatModel(), Is.EqualTo("fast-3b"));
            dto.fastChatModel = "";
            Assert.That(dto.ResolveActiveChatModel(), Is.EqualTo("sel-7b"));
            dto.selectedModel = "";
            Assert.That(dto.ResolveActiveChatModel(), Is.EqualTo("pref-4b"));
        }

        [Test]
        public void PushToTalkAndBargeIn_StopsTtsCancelsActiveChat_EntersChatListening_AndRoutesTranscript()
        {
            var camGo = new GameObject("TestCamPtt");
            var cam = camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var hostGo = new GameObject("MiyukiPttHost");
            var bridge = hostGo.AddComponent<MiyukiUnityBridge>();
            var activity = hostGo.AddComponent<MiyukiActivityController>();
            bridge.ResolveReferences();
            bridge.SetSeatedMode(true);

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var storage = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var winAdapter = new FakeWindowAdapter();
            var voiceProvider = new FakeVoiceProvider();
            var voiceMgr = new DesktopVoiceManager(voiceProvider, companionSettings: new CompanionSettingsDto(), desktopSettings: new DesktopSettingsDto());
            var llm = new FakeCancellableLlmProvider();
            var stt = new LocalWhisperSttClient(bus, (method, url, body, ct) =>
                Task.FromResult((true, 200L, "{\"text\":\"Check my focus schedule\"}", string.Empty)));

            var ctx = new CompanionContext(clock, bus, bridge, winAdapter);
            ctx.RegisterService<ICompanionStorage>(storage);
            ctx.RegisterService<ILlmProvider>(llm);
            ctx.RegisterService<ISttProvider>(stt);
            ctx.RegisterService(voiceMgr);

            var ui = new DesktopCompanionUi();
            var ptt = new DesktopPushToTalkController(
                startCaptureOverride: () => true,
                stopCaptureOverride: () => new DesktopPushToTalkController.CapturedAudioBuffer(
                    new float[640], 1, 16000));
            ctx.RegisterService(ui);
            ctx.RegisterService(ptt);

            var bargeIns = new List<BargeInRequestedEvent>();
            var transcripts = new List<SttTranscriptReadyEvent>();
            bus.Subscribe<BargeInRequestedEvent>(e => bargeIns.Add(e));
            bus.Subscribe<SttTranscriptReadyEvent>(e => transcripts.Add(e));

            try
            {
                voiceMgr.Initialize(ctx);
                ui.Initialize(ctx);
                ptt.Initialize(ctx);

                // Enable PTT -> registers Ctrl+Shift+Space hotkey
                var settings = storage.LoadDesktopSettings();
                settings.pushToTalkEnabled = true;
                storage.SaveDesktopSettings(settings);
                Assert.That(winAdapter.PttRegistered, Is.True);

                // Start active TTS + streaming chat
                voiceMgr.Speak("Long ongoing explanation...");
                Assert.That(voiceMgr.IsSpeaking, Is.True);
                Task<LlmChatResponse> pendingChat = ui.SendChatMessageAsync("Tell me something long");
                Assert.That(llm.PendingTcs, Is.Not.Null);

                // Trigger Push-to-Talk hotkey -> Barge-In cancels TTS & streaming chat, sets listening & ChatListening
                winAdapter.SimulatePushToTalkHotkey();
                Assert.That(ptt.IsRecording, Is.True);
                Assert.That(bargeIns.Count, Is.EqualTo(1));
                Assert.That(llm.WasCancelled, Is.True);
                Assert.That(voiceMgr.IsSpeaking, Is.False);
                Assert.That(bridge.IsListening, Is.True);
                Assert.That(activity.CurrentActivity, Is.EqualTo(MiyukiActivityState.ChatListening));

                // Stop recording with valid speech samples -> transcribes & routes into chat
                var speechSamples = new float[960];
                for (int i = 0; i < speechSamples.Length; i++) speechSamples[i] = Mathf.Sin(i * 0.3f) * 0.4f;
                string transcript = ptt.StopRecordingAndTranscribeAsync(speechSamples, 1, 16000).GetAwaiter().GetResult();
                Assert.That(transcript, Is.EqualTo("Check my focus schedule"));
                Assert.That(transcripts.Count, Is.EqualTo(1));
                Assert.That(llm.LastRequest, Is.Not.Null);
                Assert.That(llm.LastRequest.UserMessage, Is.EqualTo("Check my focus schedule"));
                Assert.That(bridge.IsListening, Is.False);

                // Guard check: ASMR mode is NOT overwritten by InterruptForBargeIn
                activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
                ptt.InterruptForBargeIn("test_asmr_guard");
                Assert.That(activity.CurrentActivity, Is.EqualTo(MiyukiActivityState.AsmrHeadRest));
            }
            finally
            {
                ptt.Shutdown();
                ui.Shutdown();
                voiceMgr.Shutdown();
                UnityEngine.Object.DestroyImmediate(hostGo);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        [Test]
        public void DesktopSettingsAndBackupSerializer_RoundTripNewFields_AndSanitizeLegacyEmptyStrings()
        {
            var dto = new DesktopSettingsDto
            {
                llmBackend = "Ollama",
                ollamaUrl = "http://localhost:11434",
                llamaCppUrl = "http://127.0.0.1:8081",
                useDeepModelMode = true,
                fastChatModel = "gemma-3-4b",
                deepStudyModel = "qwen-2.5-14b",
                whisperUrl = "http://127.0.0.1:8178",
                pushToTalkEnabled = true,
                quietCompanionReactionsEnabled = true,
                keepsakeSnowflakeUnlocked = true,
                activeOutfitId = "cozy_knit",
                accessoryGlassesEnabled = true,
                accessoryHeadphonesEnabled = true,
                smartAutoAttireEnabled = true
            };

            DesktopSettingsDto cloned = dto.Clone();
            Assert.That(cloned.llmBackend, Is.EqualTo("Ollama"));
            Assert.That(cloned.useDeepModelMode, Is.True);
            Assert.That(cloned.pushToTalkEnabled, Is.True);
            Assert.That(cloned.quietCompanionReactionsEnabled, Is.True);

            var bundle = new CompanionBackupBundleDto { desktopSettings = dto };
            string json = CompanionBackupSerializer.ExportJson(bundle, prettyPrint: false);
            Assert.That(CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto imported, out string err), Is.True, err);

            Assert.That(imported.desktopSettings.llmBackend, Is.EqualTo("Ollama"));
            Assert.That(imported.desktopSettings.ollamaUrl, Is.EqualTo("http://localhost:11434"));
            Assert.That(imported.desktopSettings.llamaCppUrl, Is.EqualTo("http://127.0.0.1:8081"));
            Assert.That(imported.desktopSettings.useDeepModelMode, Is.True);
            Assert.That(imported.desktopSettings.fastChatModel, Is.EqualTo("gemma-3-4b"));
            Assert.That(imported.desktopSettings.deepStudyModel, Is.EqualTo("qwen-2.5-14b"));
            Assert.That(imported.desktopSettings.whisperUrl, Is.EqualTo("http://127.0.0.1:8178"));
            Assert.That(imported.desktopSettings.pushToTalkEnabled, Is.True);
            Assert.That(imported.desktopSettings.quietCompanionReactionsEnabled, Is.True);
            Assert.That(imported.desktopSettings.activeOutfitId, Is.EqualTo("cozy_knit"));
            Assert.That(imported.desktopSettings.accessoryGlassesEnabled, Is.True);

            // Legacy JsonUtility empty-string / hostile URL / unsafe model ID sanitization
            var legacyEmpty = new DesktopSettingsDto
            {
                llmBackend = "",
                ollamaUrl = "",
                llamaCppUrl = "https://evil.example.com:8080",
                whisperUrl = "http://169.254.169.254",
                fastChatModel = "bad model ; rm -rf",
                deepStudyModel = "../escape"
            };
            DesktopSettingsDto sanitized = CompanionBackupSerializer.SanitizeDesktopSettings(legacyEmpty);
            Assert.That(sanitized.llmBackend, Is.EqualTo("LmStudio"));
            Assert.That(sanitized.ollamaUrl, Is.EqualTo(DesktopSettingsDto.DefaultOllamaUrl));
            Assert.That(sanitized.llamaCppUrl, Is.EqualTo(DesktopSettingsDto.DefaultLlamaCppUrl));
            Assert.That(sanitized.whisperUrl, Is.EqualTo(DesktopSettingsDto.DefaultWhisperUrl));
            Assert.That(sanitized.fastChatModel, Is.Empty);
            Assert.That(sanitized.deepStudyModel, Is.Empty);
        }

        [Test]
        public void SetupWizardUi_RespectsBoundsAndZeroDllImport_AndShiftsStudioCamera()
        {
            // Verify zero DllImport in UI/*.cs
            string uiDir = Path.Combine(Application.dataPath, "Scripts", "UI");
            foreach (string file in Directory.GetFiles(uiDir, "*.cs", SearchOption.AllDirectories))
            {
                Assert.That(File.ReadAllText(file), Does.Not.Contain("DllImport"), $"{Path.GetFileName(file)} must not contain DllImport.");
            }

            var camGo = new GameObject("TestCamWizard");
            var cam = camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var bridgeGo = new GameObject("TestBridgeWizard");
            var bridge = bridgeGo.AddComponent<MiyukiUnityBridge>();
            var camDir = bridgeGo.AddComponent<MiyukiCameraDirector>();
            bridge.ResolveReferences();

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var storage = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var ctx = new CompanionContext(clock, bus, bridge);
            ctx.RegisterService<ICompanionStorage>(storage);

            var ui = new DesktopCompanionUi();
            try
            {
                ui.Initialize(ctx);
                DesktopUiView view = ui.View;
                Assert.That(view.SetupWizardRoot, Is.Not.Null);
                Assert.That(view.SetupWizardRoot.activeSelf, Is.False);
                Assert.That(view.WizardBackendButtons.Count, Is.EqualTo(3));

                // Overlay bounds <= 412x444
                view.ApplyWindowLayout(DesktopWindowMode.Overlay);
                Assert.That(view.SetupWizardRect.sizeDelta.x, Is.LessThanOrEqualTo(412f));
                Assert.That(view.SetupWizardRect.sizeDelta.y, Is.LessThanOrEqualTo(444f));

                // Open via Settings button in Studio mode -> <= 404x456 + camera offset +0.16m
                view.ApplyWindowLayout(DesktopWindowMode.Studio);
                ui.OpenSettingsDrawer(1);
                view.OpenSetupWizardAiButton.onClick.Invoke();

                Assert.That(view.SetupWizardRoot.activeSelf, Is.True);
                Assert.That(view.SettingsDrawerRoot.activeSelf, Is.False);
                Assert.That(view.SetupWizardRect.sizeDelta.x, Is.LessThanOrEqualTo(404f));
                Assert.That(view.SetupWizardRect.sizeDelta.y, Is.LessThanOrEqualTo(456f));
                Assert.That(camDir.ScreenHorizontalOffset, Is.EqualTo(MiyukiCameraDirector.DefaultModalHorizontalOffsetMeters).Within(0.001f));

                // Zero fullscreen raycast blockers
                foreach (Graphic g in view.CanvasRoot.GetComponentsInChildren<Graphic>(includeInactive: false))
                {
                    if (!g.raycastTarget) continue;
                    RectTransform rt = g.rectTransform;
                    bool isFullscreen = rt.anchorMin == Vector2.zero && rt.anchorMax == Vector2.one &&
                                        rt.offsetMin == Vector2.zero && rt.offsetMax == Vector2.zero;
                    Assert.That(isFullscreen, Is.False, $"Active graphic '{g.name}' must not be fullscreen.");
                }

                // Toggle backend + model mode + quiet reactions in wizard persists cleanly
                view.WizardBackendButtons[LlmBackendKind.Ollama].onClick.Invoke();
                view.WizardModelModeButton.onClick.Invoke();
                view.WizardQuietReactionsToggle.isOn = true;
                DesktopSettingsDto saved = storage.LoadDesktopSettings();
                Assert.That(saved.llmBackend, Is.EqualTo("Ollama"));
                Assert.That(saved.useDeepModelMode, Is.True);
                Assert.That(saved.quietCompanionReactionsEnabled, Is.True);
            }
            finally
            {
                ui.Shutdown();
                UnityEngine.Object.DestroyImmediate(bridgeGo);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        [Test]
        public void QuietCompanionReactions_LateNightWarmth_AndDynamicStoryContext_WorkWithAllGuards()
        {
            // 1. Quiet Focus Stretch guards in IdleAutonomyController
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var hostGo = new GameObject("QuietReactionHost");
            var bridge = hostGo.AddComponent<MiyukiUnityBridge>();
            var activity = hostGo.AddComponent<MiyukiActivityController>();

            var speechEvents = new List<CompanionSpeechRequestedEvent>();
            bus.Subscribe<CompanionSpeechRequestedEvent>(e => speechEvents.Add(e));

            var ctx = new CompanionContext(clock, bus, bridge);
            var autonomy = new IdleAutonomyController(randomSeed: 12);

            try
            {
                autonomy.Initialize(ctx);
                autonomy.ConfigureQuietReactions(enabled: false, stretchIntervalSeconds: 10f);

                // Disabled -> never triggers
                bridge.SetSeatedMode(true);
                activity.SetActivity(MiyukiActivityState.WorkingFocus, syncCamera: false);
                bus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.FocusWork, 1500f, 0));
                clock.AdvanceSeconds(15f);
                autonomy.Tick(15f);
                Assert.That(activity.CurrentActivity, Is.EqualTo(MiyukiActivityState.WorkingFocus));

                // Enabled + DND -> suppressed
                autonomy.ConfigureQuietReactions(enabled: true, stretchIntervalSeconds: 10f);
                bus.Publish(new FullscreenDndChangedEvent(true));
                clock.AdvanceSeconds(12f);
                autonomy.Tick(12f);
                Assert.That(activity.CurrentActivity, Is.EqualTo(MiyukiActivityState.WorkingFocus));
                bus.Publish(new FullscreenDndChangedEvent(false));

                // Enabled + Standing Overlay (!IsSeatedMode) -> suppressed
                bridge.SetSeatedMode(false);
                clock.AdvanceSeconds(12f);
                autonomy.Tick(12f);
                Assert.That(activity.CurrentActivity, Is.EqualTo(MiyukiActivityState.WorkingFocus));

                // Enabled + ASMR guard -> suppressed
                bridge.SetSeatedMode(true);
                activity.SetActivity(MiyukiActivityState.AsmrHeadRest, syncCamera: false);
                clock.AdvanceSeconds(12f);
                autonomy.Tick(12f);
                Assert.That(activity.CurrentActivity, Is.EqualTo(MiyukiActivityState.AsmrHeadRest));

                // Enabled + Seated WorkingFocus + all clear -> triggers BreakStretch with zero speech
                activity.SetActivity(MiyukiActivityState.WorkingFocus, syncCamera: false);
                clock.AdvanceSeconds(12f);
                autonomy.Tick(12f);
                Assert.That(activity.CurrentActivity, Is.EqualTo(MiyukiActivityState.BreakStretch));
                Assert.That(speechEvents, Is.Empty);
            }
            finally
            {
                autonomy.Shutdown();
                UnityEngine.Object.DestroyImmediate(hostGo);
            }

            // 2. Late-Night Warmth Modifier in MiyukiEnvironmentDirector (palette untouched)
            try
            {
                EditorSceneManager.OpenScene(DesktopScenePath, OpenSceneMode.Single);
                var env = UnityEngine.Object.FindAnyObjectByType<MiyukiEnvironmentDirector>();
                Assert.That(env, Is.Not.Null);
                var nightPalette = MiyukiEnvironmentDirector.GetPaletteForPeriod(WorkPeriod.Night);

                env.QuietLateNightWarmthEnabled = false;
                env.SetWorkPeriod(WorkPeriod.Night, immediate: true);
                float baseNightLamp = env.LastAppliedLookState.deskLampIntensity;
                Assert.That(baseNightLamp, Is.EqualTo(nightPalette.deskLampIntensity).Within(0.001f));

                env.QuietLateNightWarmthEnabled = true;
                Assert.That(env.LastAppliedLookState.deskLampIntensity, Is.GreaterThan(baseNightLamp));
                // GetPaletteForPeriod remains 100% untouched
                Assert.That(MiyukiEnvironmentDirector.GetPaletteForPeriod(WorkPeriod.Night).deskLampIntensity, Is.EqualTo(nightPalette.deskLampIntensity).Within(0.001f));
                // Noon is untouched even when QuietLateNightWarmthEnabled is true
                env.SetWorkPeriod(WorkPeriod.Noon, immediate: true);
                Assert.That(env.LastAppliedLookState.deskLampIntensity, Is.EqualTo(MiyukiEnvironmentDirector.GetPaletteForPeriod(WorkPeriod.Noon).deskLampIntensity).Within(0.001f));
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            // 3. Dynamic Story Context in MiyukiStoryController
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            repo.SaveDesktopSettings(new DesktopSettingsDto
            {
                totalFocusSessions = 7,
                todayFocusMinutes = 75,
                lastFocusDateIso = clock.LocalNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
            });
            repo.SaveCompanionSettings(new CompanionSettingsDto
            {
                workPeriod = "Night",
                weatherPreset = "Light Rain"
            });
            repo.SavePinnedMemories(new[] { "Studying linear algebra", "Prefers green tea" });

            var storyCtx = new CompanionContext(clock, bus);
            storyCtx.RegisterService<ICompanionStorage>(repo);
            var story = new MiyukiStoryController();
            story.Initialize(storyCtx);

            StoryChatContinuationRequestedEvent? handoff = null;
            bus.Subscribe<StoryChatContinuationRequestedEvent>(e => handoff = e);
            try
            {
                Assert.That(story.StartEpisode("cozy_study_check_in"), Is.True);
                Assert.That(story.SelectChoice(2), Is.True); // "Open free chat with Miyuki"
                Assert.That(handoff.HasValue, Is.True);
                Assert.That(handoff.Value.ChoiceLabel, Is.EqualTo("Open free chat with Miyuki"));
                Assert.That(handoff.Value.PromptText, Does.Contain("TodayFocus=75m"));
                Assert.That(handoff.Value.PromptText, Does.Contain("TotalFocusSessions=7"));
                Assert.That(handoff.Value.PromptText, Does.Contain("WorkPeriod=Night"));
                Assert.That(handoff.Value.PromptText, Does.Contain("Weather=Light Rain"));
                Assert.That(handoff.Value.PromptText, Does.Contain("Studying linear algebra"));
            }
            finally
            {
                story.Shutdown();
            }
        }

        [Test]
        public async Task DesktopCompanionUi_AsyncCancelRace_DoesNotClobberNewerChatStream()
        {
            var camGo = new GameObject("TestCamRace");
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var hostGo = new GameObject("TestBridgeRace");
            var bridge = hostGo.AddComponent<MiyukiUnityBridge>();
            bridge.ResolveReferences();

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var storage = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var firstCtsTcs = new TaskCompletionSource<LlmChatResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondTcs = new TaskCompletionSource<LlmChatResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            int callIndex = 0;

            var llm = new RaceTestLlmProvider((req, onPartial, ct) =>
            {
                int idx = ++callIndex;
                if (idx == 1)
                {
                    ct.Register(() => Task.Run(async () =>
                    {
                        await Task.Delay(25).ConfigureAwait(false);
                        firstCtsTcs.TrySetCanceled(ct);
                    }));
                    return firstCtsTcs.Task;
                }

                return secondTcs.Task;
            });

            var ctx = new CompanionContext(clock, bus, bridge);
            ctx.RegisterService<ICompanionStorage>(storage);
            ctx.RegisterService<ILlmProvider>(llm);

            var ui = new DesktopCompanionUi();
            try
            {
                ui.Initialize(ctx);

                // Start chat 1 (will cancel asynchronously ~25ms after CancelActiveChat)
                Task<LlmChatResponse> task1 = ui.SendChatMessageAsync("First prompt");
                Assert.That(ui.IsStreamingChat, Is.True);

                // Immediately interrupt and start chat 2 before task 1 finishes cancelling
                ui.InterruptActiveSpeechAndChat();
                Task<LlmChatResponse> task2 = ui.SendChatMessageAsync("Second prompt");
                Assert.That(ui.IsStreamingChat, Is.True);
                Assert.That(bridge.IsThinking, Is.True);

                // Wait for task 1's async OperationCanceledException handler to finish
                LlmChatResponse r1 = await task1;
                Assert.That(r1, Is.Null);

                // Chat 2 must still be streaming and thinking!
                Assert.That(ui.IsStreamingChat, Is.True, "Cancelled older chat must not clobber newer chat stream.");
                Assert.That(bridge.IsThinking, Is.True, "Cancelled older chat must not clear newer chat thinking state.");

                // Finish chat 2 cleanly
                secondTcs.TrySetResult(new LlmChatResponse(
                    "[emotion:happy][gesture:Nod] Done!",
                    "Done!",
                    "happy",
                    "Nod",
                    usedFallback: false,
                    statusNote: "Mock",
                    tokensPerSec: 25f,
                    modelUsed: "mock"));
                LlmChatResponse r2 = await task2;
                Assert.That(r2, Is.Not.Null);
                Assert.That(ui.IsStreamingChat, Is.False);
                Assert.That(bridge.IsThinking, Is.False);
            }
            finally
            {
                ui.Shutdown();
                UnityEngine.Object.DestroyImmediate(hostGo);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        [Test]
        public void DesktopCompanionApp_RegistersSttAndPushToTalkExtensionModule_AndKeeps8CoreModules()
        {
            var camGo = new GameObject("TestCamApp");
            camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var appGo = new GameObject("TestDesktopApp");
            bool prevAuto = DesktopCompanionApp.AutoInitializeOnAwake;
            DesktopCompanionApp.AutoInitializeOnAwake = false;
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();
            DesktopCompanionApp.LlmProviderOverrideForTests = new FakeCancellableLlmProvider();

            var app = appGo.AddComponent<DesktopCompanionApp>();
            try
            {
                app.InitializeApp();
                Assert.That(app.IsInitialized, Is.True);
                Assert.That(app.Modules.Count, Is.EqualTo(15), "Unified module registry must contain all 15 modules.");
                Assert.That(app.GetModule<DesktopPushToTalkController>(), Is.SameAs(app.PushToTalkController));
                Assert.That(app.SttProvider, Is.Not.Null);
                Assert.That(app.PushToTalkController, Is.Not.Null);
                Assert.That(app.Context.TryGetService(out ISttProvider resolvedStt), Is.True);
                Assert.That(resolvedStt, Is.SameAs(app.SttProvider));
                Assert.That(app.Context.TryGetService(out DesktopPushToTalkController resolvedPtt), Is.True);
                Assert.That(resolvedPtt, Is.SameAs(app.PushToTalkController));
            }
            finally
            {
                app.ShutdownApp();
                UnityEngine.Object.DestroyImmediate(appGo);
                UnityEngine.Object.DestroyImmediate(camGo);
                DesktopCompanionApp.StorageRootOverrideForTests = null;
                DesktopCompanionApp.WindowAdapterOverrideForTests = null;
                DesktopCompanionApp.VoiceProviderOverrideForTests = null;
                DesktopCompanionApp.LlmProviderOverrideForTests = null;
                DesktopCompanionApp.SttProviderOverrideForTests = null;
                DesktopCompanionApp.AutoInitializeOnAwake = prevAuto;
            }
        }

        private sealed class RaceTestLlmProvider : ILlmProvider
        {
            private readonly Func<LlmChatRequest, Action<string>, CancellationToken, Task<LlmChatResponse>> _handler;

            public RaceTestLlmProvider(Func<LlmChatRequest, Action<string>, CancellationToken, Task<LlmChatResponse>> handler)
            {
                _handler = handler;
            }

            public LlmConnectionState LastConnectionState => LlmConnectionState.Connected;
            public string ActiveBackendLabel => "RaceMock";
            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "mock" });
            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, CancellationToken ct = default)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "mock" });
            public Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, CancellationToken ct = default)
                => Task.FromResult(true);
            public Task<LlmChatResponse> StreamChatAsync(LlmChatRequest request, Action<string> onPartialCleanText, CancellationToken ct = default)
                => _handler(request, onPartialCleanText, ct);
        }
    }
}
