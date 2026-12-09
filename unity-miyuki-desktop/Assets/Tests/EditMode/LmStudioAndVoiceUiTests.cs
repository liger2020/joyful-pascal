using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class LmStudioAndVoiceUiTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1763600000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 11, 20, 9, 30, 0);
            public float RealtimeSinceStartup { get; set; } = 5f;
        }

        private sealed class MockLlmProvider : ILlmProvider
        {
            public LlmConnectionState LastConnectionState { get; set; } = LlmConnectionState.FallbackOffline;
            public string ActiveBackendLabel { get; set; } = "Offline Persona";
            public LlmChatRequest LastRequest { get; private set; }
            public Func<LlmChatRequest, LlmChatResponse> Responder { get; set; }
            public IReadOnlyList<string> ModelsToDiscover { get; set; } = Array.Empty<string>();

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default)
            {
                return Task.FromResult(ModelsToDiscover);
            }

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(
                string baseUrl,
                LlmBackendKind backend,
                CancellationToken ct = default)
            {
                return Task.FromResult(ModelsToDiscover);
            }

            public Task<bool> WarmupAsync(
                string baseUrl,
                LlmBackendKind backend = LlmBackendKind.LmStudio,
                string model = null,
                CancellationToken ct = default)
            {
                return Task.FromResult(true);
            }

            public Task<LlmChatResponse> StreamChatAsync(
                LlmChatRequest request,
                Action<string> onPartialCleanText,
                CancellationToken ct = default)
            {
                LastRequest = request;
                LlmChatResponse response = Responder != null
                    ? Responder(request)
                    : new LlmChatResponse(
                        "[emotion:happy][gesture:Wave][jp:おはようございます。] Good morning!",
                        "Good morning!",
                        "happy",
                        "Wave",
                        usedFallback: false,
                        statusNote: "Mock LLM",
                        tokensPerSec: 25f,
                        modelUsed: "google/gemma-4-e2b",
                        spokenJapaneseText: "おはようございます。");
                onPartialCleanText?.Invoke(response.CleanText);
                return Task.FromResult(response);
            }
        }

        private sealed class MockLmStudioManager : ILmStudioProcessManager
        {
            public bool IsCliAvailable { get; set; } = true;
            public bool IsBusy { get; private set; }
            public string ActiveCliPath => @"C:\Mock\lms.exe";
            public IReadOnlyList<string> DownloadedModels { get; set; } = new[]
            {
                "google/gemma-4-e2b",
                "nvidia/nemotron-3-nano-4b"
            };
            public string LastRequestedPreferredModel { get; private set; }
            public int StartCallCount { get; private set; }
            public LmStudioConnectResult NextResult { get; set; }

            public Task<IReadOnlyList<string>> ListDownloadedModelsAsync(CancellationToken ct = default)
            {
                return Task.FromResult(DownloadedModels);
            }

            public Task<LmStudioConnectResult> StartServerAndLoadModelAsync(string preferredModelId, CancellationToken ct = default)
            {
                IsBusy = true;
                try
                {
                    StartCallCount++;
                    LastRequestedPreferredModel = preferredModelId;
                    string loaded = string.IsNullOrWhiteSpace(preferredModelId)
                        ? "google/gemma-4-e2b"
                        : preferredModelId;
                    return Task.FromResult(NextResult ?? new LmStudioConnectResult(
                        success: true,
                        loadedModelId: loaded,
                        message: $"LM Studio ready ({loaded}).",
                        discoveredModels: DownloadedModels));
                }
                finally
                {
                    IsBusy = false;
                }
            }
        }

        private sealed class MockVoiceSidecarManager : IVoiceSidecarManager
        {
            public VoiceEngineStatus ActiveStatus { get; set; } = VoiceEngineStatus.Stopped;
            public VoiceLanguage ActiveLanguage { get; private set; } = VoiceLanguage.English;
            public string ActiveStatusDetail { get; set; } = string.Empty;
            public bool AutoManageEnabled { get; private set; } = true;
            public string LastKokoroUrl { get; private set; }
            public string LastVoiceVoxUrl { get; private set; }
            public int ConfigureCalls { get; private set; }

            public void Configure(
                VoiceLanguage language,
                bool autoManage,
                string kokoroUrl,
                string voiceVoxUrl,
                string voiceEnginesRoot = null)
            {
                ConfigureCalls++;
                ActiveLanguage = language;
                AutoManageEnabled = autoManage;
                LastKokoroUrl = kokoroUrl;
                LastVoiceVoxUrl = voiceVoxUrl;
            }

            public void EnsureActiveEngineRunning() { }
            public void ShutdownEngines() { ActiveStatus = VoiceEngineStatus.Stopped; }
            public void Dispose() { }
        }

        private string _tempDir;
        private GameObject _camGo;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiBEditTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _camGo = new GameObject("TestCam");
            _camGo.AddComponent<Camera>();
            _camGo.tag = "MainCamera";
        }

        [TearDown]
        public void TearDown()
        {
            if (_camGo != null)
            {
                UnityEngine.Object.DestroyImmediate(_camGo);
                _camGo = null;
            }

            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [Test]
        public void LmStudioProcessManager_ParsesLmsLsJson_FiltersEmbeddings_AndEnforcesSafeModelIdAllowlist()
        {
            const string sampleLmsOutput =
                "Starting local model service...\n" +
                "[" +
                "{\"type\":\"embedding\",\"modelKey\":\"text-embedding-nomic-embed-text-v1.5\",\"format\":\"gguf\"}," +
                "{\"type\":\"llm\",\"modelKey\":\"nvidia/nemotron-3-nano-4b\",\"format\":\"gguf\"}," +
                "{\"type\":\"llm\",\"modelKey\":\"alpha/other-model@q4_k_m\",\"format\":\"gguf\"}," +
                "{\"type\":\"llm\",\"modelKey\":\"google/gemma-4-e2b\",\"format\":\"gguf\"}" +
                "]";

            IReadOnlyList<string> parsed = LmStudioProcessManager.ParseLmsLsJson(sampleLmsOutput);
            Assert.That(parsed.Count, Is.EqualTo(3));
            Assert.That(parsed[0], Is.EqualTo("google/gemma-4-e2b"));
            Assert.That(parsed[1], Is.EqualTo("nvidia/nemotron-3-nano-4b"));
            Assert.That(parsed[2], Is.EqualTo("alpha/other-model@q4_k_m"));

            // Malformed/empty JSON returns empty cleanly
            Assert.That(LmStudioProcessManager.ParseLmsLsJson("not json"), Is.Empty);
            Assert.That(LmStudioProcessManager.ParseLmsLsJson(string.Empty), Is.Empty);

            // Safe identifier allowlist
            Assert.That(LmStudioProcessManager.IsSafeModelIdentifier("google/gemma-4-e2b"), Is.True);
            Assert.That(LmStudioProcessManager.IsSafeModelIdentifier("nvidia/nemotron-3-nano-4b@q4_k_m"), Is.True);
            Assert.That(LmStudioProcessManager.IsSafeModelIdentifier("local/model_v1.0:latest"), Is.True);

            // Reject command injection, path traversal, quotes, whitespace, CLI flag prefix, control chars
            string[] unsafeIds =
            {
                null,
                "",
                "   ",
                "model ; rm -rf /",
                "model & calc.exe",
                "model | whoami",
                "model > out.txt",
                "model < in.txt",
                "model $(evil)",
                "model`id`",
                "\"google/gemma-4-e2b\"",
                "'google/gemma-4-e2b'",
                "../secret/model",
                "google/gemma-4-e2b --flag",
                "-y",
                "model\nline2",
                new string('a', 161)
            };

            foreach (string unsafeId in unsafeIds)
            {
                Assert.That(
                    LmStudioProcessManager.IsSafeModelIdentifier(unsafeId),
                    Is.False,
                    $"Expected unsafe model ID '{unsafeId ?? "<null>"}' to be rejected.");
            }

            // Editor stub never spawns real lms.exe
            var editorMgr = new LmStudioProcessManager();
            Assert.That(editorMgr.IsCliAvailable, Is.False);
            Assert.That(editorMgr.ActiveCliPath, Is.Empty);
            Assert.That(editorMgr.ListDownloadedModelsAsync().GetAwaiter().GetResult(), Is.Empty);
            LmStudioConnectResult stubRes = editorMgr.StartServerAndLoadModelAsync("google/gemma-4-e2b").GetAwaiter().GetResult();
            Assert.That(stubRes.Success, Is.False);
        }

        [Test]
        public void DesktopCompanionUi_BilingualFlowVoiceSettingsAndLmStudioControls_OperateCleanly()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var storage = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var llm = new MockLlmProvider();
            var lmMgr = new MockLmStudioManager();
            var sidecar = new MockVoiceSidecarManager();

            var context = new CompanionContext(clock, bus);
            context.RegisterService<ICompanionStorage>(storage);
            context.RegisterService<ILlmProvider>(llm);
            context.RegisterService<ILmStudioProcessManager>(lmMgr);
            context.RegisterService<IVoiceSidecarManager>(sidecar);

            var speechEvents = new List<CompanionSpeechRequestedEvent>();
            bus.Subscribe<CompanionSpeechRequestedEvent>(e => speechEvents.Add(e));

            var ui = new DesktopCompanionUi();
            try
            {
                ui.Initialize(context);

                // Opt-in default invariant
                Assert.That(storage.LoadDesktopSettings().autoStartLmStudio, Is.False);
                Assert.That(ui.View.AutoStartLmStudioToggle.isOn, Is.False);
                Assert.That(ui.View.DockLangLabel.text, Is.EqualTo("EN"));
                Assert.That(ui.View.ChatConnectLlmButton.gameObject.activeSelf, Is.True);

                // Hover Dock width & active raycastable graphic check
                Assert.That(ui.View.HoverDockRect.sizeDelta.x, Is.LessThanOrEqualTo(448f));
                Graphic[] activeGraphics = ui.View.CanvasRoot.GetComponentsInChildren<Graphic>(includeInactive: false);
                foreach (Graphic g in activeGraphics)
                {
                    if (!g.raycastTarget) continue;
                    RectTransform rt = g.rectTransform;
                    bool isFullscreen = rt.anchorMin == Vector2.zero && rt.anchorMax == Vector2.one &&
                                        rt.offsetMin == Vector2.zero && rt.offsetMax == Vector2.zero;
                    Assert.That(isFullscreen, Is.False, $"Active graphic '{g.name}' must not be fullscreen.");
                }

                // Cycle EN presets via Settings button
                Assert.That(ui.View.VoicePresetLabel.text, Does.Contain("Miyuki Graceful"));
                ui.View.VoicePresetButton.onClick.Invoke();
                Assert.That(storage.LoadDesktopSettings().englishVoicePreset, Is.EqualTo("miyuki_warm"));
                ui.View.VoicePresetButton.onClick.Invoke();
                Assert.That(storage.LoadDesktopSettings().englishVoicePreset, Is.EqualTo("miyuki_cool"));

                // Toggle EN -> JP from Hover Dock button
                ui.View.DockLangButton.onClick.Invoke();
                DesktopSettingsDto afterToggle = storage.LoadDesktopSettings();
                Assert.That(afterToggle.voiceLanguage, Is.EqualTo("ja"));
                Assert.That(ui.View.DockLangLabel.text, Is.EqualTo("JP"));
                Assert.That(ui.View.VoiceLanguageLabel.text, Does.Contain("Japanese"));
                Assert.That(ui.View.VoicePresetLabel.text, Does.Contain("WhiteCUL"));
                Assert.That(sidecar.ActiveLanguage, Is.EqualTo(VoiceLanguage.Japanese));

                // Cycle JA presets
                ui.View.VoicePresetButton.onClick.Invoke();
                Assert.That(storage.LoadDesktopSettings().japaneseVoicePreset, Is.EqualTo("kyushu_sora"));
                ui.View.VoicePresetButton.onClick.Invoke();
                Assert.That(storage.LoadDesktopSettings().japaneseVoicePreset, Is.EqualTo("shikoku_metan"));
                ui.View.VoicePresetButton.onClick.Invoke();
                Assert.That(storage.LoadDesktopSettings().japaneseVoicePreset, Is.EqualTo("whitecul"));

                // VoiceEngineStatusChangedEvent updates readout dynamically
                bus.Publish(new VoiceEngineStatusChangedEvent(VoiceLanguage.Japanese, VoiceEngineStatus.Starting, "Starting VOICEVOX"));
                Assert.That(ui.View.VoiceEngineStatusText.text, Does.Contain("VOICEVOX Starting"));

                bus.Publish(new VoiceEngineStatusChangedEvent(VoiceLanguage.Japanese, VoiceEngineStatus.Ready, "Ready"));
                Assert.That(ui.View.VoiceEngineStatusText.text, Is.EqualTo("VOICEVOX Ready (WhiteCUL)"));

                bus.Publish(new VoiceEngineStatusChangedEvent(VoiceLanguage.Japanese, VoiceEngineStatus.FallbackSapi, "Timeout"));
                Assert.That(ui.View.VoiceEngineStatusText.text, Does.Contain("SAPI Fallback"));

                // Bilingual chat request sets PreferBilingualJapanese=true, displays English CleanText, speaks Japanese
                LlmChatResponse reply = ui.SendChatMessageAsync("Hello Miyuki").GetAwaiter().GetResult();
                Assert.That(reply, Is.Not.Null);
                Assert.That(llm.LastRequest.PreferBilingualJapanese, Is.True);
                Assert.That(ui.View.SpeechBodyText.text, Is.EqualTo("Good morning!"));
                Assert.That(speechEvents.Count, Is.EqualTo(1));
                Assert.That(speechEvents[0].Text, Is.EqualTo("Good morning!"));
                Assert.That(speechEvents[0].SpokenJapaneseText, Is.EqualTo("おはようございます。"));

                // VOICEVOX URL loopback validation rejects external URL and preserves valid loopback URL
                ui.OpenSettingsDrawer(2);
                ui.View.VoiceVoxUrlInput.text = "https://evil.example.com:50021";
                ui.View.VoiceVoxUrlInput.onValueChanged.Invoke(ui.View.VoiceVoxUrlInput.text);
                ui.View.VoiceVoxUrlInput.onEndEdit.Invoke(ui.View.VoiceVoxUrlInput.text);
                Assert.That(ui.View.VoiceVoxUrlStatusText.color, Is.EqualTo(DesktopUiTheme.AccentDanger));
                Assert.That(storage.LoadDesktopSettings().voiceVoxUrl, Is.EqualTo(DesktopSettingsDto.DefaultVoiceVoxUrl));

                ui.View.VoiceVoxUrlInput.text = "http://localhost:50021";
                ui.View.VoiceVoxUrlInput.onValueChanged.Invoke(ui.View.VoiceVoxUrlInput.text);
                ui.View.VoiceVoxUrlInput.onEndEdit.Invoke(ui.View.VoiceVoxUrlInput.text);
                Assert.That(ui.View.VoiceVoxUrlStatusText.color, Is.EqualTo(DesktopUiTheme.AccentEmerald));
                Assert.That(storage.LoadDesktopSettings().voiceVoxUrl, Is.EqualTo("http://localhost:50021"));

                // Connect / Load LM Studio updates status badge, selectedModel, and hides ChatConnectLlmButton
                ui.OpenSettingsDrawer(1);
                ui.View.CyclePreferredModelButton.onClick.Invoke();
                Assert.That(storage.LoadDesktopSettings().preferredLmStudioModel, Is.EqualTo("nvidia/nemotron-3-nano-4b"));

                LmStudioConnectResult connectRes = ui.ConnectAndLoadLmStudioAsync().GetAwaiter().GetResult();
                Assert.That(connectRes.Success, Is.True);
                Assert.That(lmMgr.StartCallCount, Is.EqualTo(1));
                Assert.That(lmMgr.LastRequestedPreferredModel, Is.EqualTo("nvidia/nemotron-3-nano-4b"));
                Assert.That(storage.LoadDesktopSettings().selectedModel, Is.EqualTo("nvidia/nemotron-3-nano-4b"));
                Assert.That(ui.View.ChatStatusBadgeText.text, Is.EqualTo("LM Studio (nvidia/nemotron-3-nano-4b)"));
                Assert.That(ui.View.AiTabLlmStatusText.text, Does.Contain("LM Studio (nvidia/nemotron-3-nano-4b)"));
                Assert.That(ui.View.ChatConnectLlmButton.gameObject.activeSelf, Is.False);
            }
            finally
            {
                ui.Shutdown();
            }
        }
    }
}
