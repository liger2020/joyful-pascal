using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopMemoryMcpStoryDeskTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1765200000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 9, 8, 30, 0);
            public float RealtimeSinceStartup { get; set; } = 1.0f;
        }

        private sealed class StubLlmProvider : ILlmProvider
        {
            public string CannedResponse { get; set; } = "[Identity] User name is Sora\n[Preferences] Prefers dark mode IDE";
            public bool SimulateOfflineFallback { get; set; }
            public int CallCount { get; private set; }
            public string ActiveBackendLabel => "Stub LLM";
            public LlmConnectionState LastConnectionState => SimulateOfflineFallback ? LlmConnectionState.FallbackOffline : LlmConnectionState.Connected;

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, CancellationToken ct = default) =>
                Task.FromResult<IReadOnlyList<string>>(new[] { "stub-model" });

            public Task<IReadOnlyList<string>> DiscoverModelsAsync(string baseUrl, LlmBackendKind backend, CancellationToken ct = default) =>
                Task.FromResult<IReadOnlyList<string>>(new[] { "stub-model" });

            public Task<bool> WarmupAsync(string baseUrl, LlmBackendKind backend = LlmBackendKind.LmStudio, string model = null, CancellationToken ct = default) =>
                Task.FromResult(!SimulateOfflineFallback);

            public Task<LlmChatResponse> StreamChatAsync(
                LlmChatRequest request,
                Action<string> onPartialCleanText,
                CancellationToken ct = default)
            {
                CallCount++;
                ParsedCompanionReply parsed = EmotionGestureParser.Parse(CannedResponse);
                onPartialCleanText?.Invoke(parsed.CleanText);
                return Task.FromResult(new LlmChatResponse(
                    CannedResponse,
                    parsed.CleanText,
                    parsed.Emotion,
                    parsed.Gesture,
                    usedFallback: SimulateOfflineFallback,
                    statusNote: SimulateOfflineFallback ? "Offline" : "Stub",
                    tokensPerSec: SimulateOfflineFallback ? 0f : 25f,
                    modelUsed: SimulateOfflineFallback ? "offline" : "stub-model",
                    spokenJapaneseText: parsed.SpokenJapaneseText));
            }
        }

        private sealed class FakeWindowAdapter : IWindowNativeAdapter
        {
            public event Action<TrayMenuCommand> OnTrayCommand { add { } remove { } }
            public event Action OnSummonHotkeyPressed { add { } remove { } }
            public event Action OnPushToTalkHotkeyPressed { add { } remove { } }
            public event Action OnDisplayChanged { add { } remove { } }
            public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough) { }
            public void SetClickThrough(bool clickThrough) { }
            public void ShowWindow(bool visible) { }
            public bool IsWindowVisible() => true;
            public bool IsWindowMinimized() => false;
            public WindowRect GetWindowRect() => new WindowRect(0, 0, 1280, 720);
            public void SetWindowRect(int x, int y, int width, int height) { }
            public Vector2Int GetCursorScreenPos() => new Vector2Int(640, 360);
            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) { cx = 640; cy = 360; cw = 1280; ch = 720; return true; }
            public bool IsFullscreenAppActive() => false;
            public IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1") };
            public MonitorWorkArea GetPrimaryWorkArea() => new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1");
            public MonitorWorkArea GetCurrentMonitorWorkArea() => new MonitorWorkArea(0, 0, 1920, 1080, true, "DISPLAY1");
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
            public bool IsSpeaking => false;
            public string ActiveVoiceName => "StubVoice";
            public void Speak(string text, float rate, float volume) { }
            public void Stop() { }
            public void Dispose() { }
        }

        private string _tempDir;
        private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiRound24A_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            DesktopCompanionApp.LlmProviderOverrideForTests = null;

            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                }
            }
            _createdObjects.Clear();

            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            _createdObjects.Add(obj);
            return obj;
        }

        [Test]
        public void DtoV1ToV2Migration_AndBackupRoundTrip_CoalescesDefaultsAndSyncsMemories()
        {
            Assert.That(CompanionBackupBundleDto.CurrentSchemaVersion, Is.EqualTo(2));

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);

            // Legacy v1 pinned memories should migrate losslessly to categorized MemoryBlockDtos
            repo.SavePinnedMemories(new[]
            {
                "User prefers dark mode IDE",
                "Working on joyful-pascal desktop companion",
                "My name is Alex"
            });

            IReadOnlyList<MemoryBlockDto> migrated = repo.LoadMemoryBlocks();
            Assert.That(migrated.Count, Is.EqualTo(3));
            Assert.That(migrated.All(m => m.isPinned), Is.True);
            Assert.That(migrated.Any(m => m.category == "Preferences"), Is.True);
            Assert.That(migrated.Any(m => m.category == "Projects"), Is.True);
            Assert.That(migrated.Any(m => m.category == "Identity"), Is.True);

            // Simulate legacy desktop settings with missing/null new fields via JsonUtility deserialization
            string legacySettingsJson = "{\"windowMode\":\"Studio\",\"totalFocusSessions\":3}";
            DesktopSettingsDto legacyParsed = JsonUtility.FromJson<DesktopSettingsDto>(legacySettingsJson);
            DesktopSettingsDto sanitizedLegacy = CompanionBackupSerializer.SanitizeDesktopSettings(legacyParsed);
            Assert.That(sanitizedLegacy.deskKeepsakeSlot, Is.EqualTo("CrystalSnowflake"));
            Assert.That(sanitizedLegacy.deskTeacupStyle, Is.EqualTo("PorcelainSnowflake"));
            Assert.That(sanitizedLegacy.deskWallArtPreset, Is.EqualTo("AcademyCrestArt"));
            Assert.That(sanitizedLegacy.dailyFocusHistory, Is.Not.Null);
            Assert.That(sanitizedLegacy.dailyBriefingMorningHour, Is.EqualTo(8));
            Assert.That(sanitizedLegacy.dailyBriefingEveningHour, Is.EqualTo(20));

            // Import v1 backup JSON seamlessly
            string v1BackupJson =
                "{\"schemaVersion\":1,\"exportedAtIso\":\"2026-12-01T00:00:00Z\",\"pinnedMemories\":[\"Shipped milestone v1\"],\"desktopSettings\":{\"windowMode\":\"Overlay\"}}";
            Assert.That(CompanionBackupSerializer.TryImportJson(v1BackupJson, out CompanionBackupBundleDto importedV1, out string errV1), Is.True, errV1);
            Assert.That(importedV1.memoryBlocks.Count, Is.EqualTo(1));
            Assert.That(importedV1.memoryBlocks[0].category, Is.EqualTo("Milestones"));
            Assert.That(importedV1.desktopSettings.deskKeepsakeSlot, Is.EqualTo("CrystalSnowflake"));

            // Full v2 export/import round-trip
            DesktopSettingsDto ds = repo.LoadDesktopSettings();
            ds.deskKeepsakeSlot = "StarlightOrrery";
            ds.deskTeacupStyle = "SakuraBlush";
            ds.deskWallArtPreset = "StarlightChartArt";
            ds.dailyBriefingEnabled = true;
            FocusAnalyticsUtility.RecordFocusSession(ds.dailyFocusHistory, "2026-12-08", 50, 2);
            repo.SaveDesktopSettings(ds);

            string v2Json = CompanionBackupSerializer.ExportJson(repo.ExportBackupBundle());
            Assert.That(CompanionBackupSerializer.TryImportJson(v2Json, out CompanionBackupBundleDto roundTrip, out string errV2), Is.True, errV2);
            Assert.That(roundTrip.schemaVersion, Is.EqualTo(2));
            Assert.That(roundTrip.desktopSettings.deskKeepsakeSlot, Is.EqualTo("StarlightOrrery"));
            Assert.That(roundTrip.desktopSettings.deskTeacupStyle, Is.EqualTo("SakuraBlush"));
            Assert.That(roundTrip.desktopSettings.dailyFocusHistory.Count, Is.EqualTo(1));
            Assert.That(roundTrip.memoryBlocks.Count, Is.EqualTo(3));
        }

        [Test]
        public async Task MemoryDistillationService_OfflineAndLlmAndDeduplication_AndAppModuleCountRemains8()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            // Clear defaults so counts are deterministic
            repo.SaveMemoryBlocks(Array.Empty<MemoryBlockDto>());

            var desktop = repo.LoadDesktopSettings();
            desktop.memoryDistillationEnabled = true;
            desktop.lmStudioUrl = "http://invalid-non-loopback.example"; // Force offline rule-based path
            repo.SaveDesktopSettings(desktop);

            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);

            var svc = new MemoryDistillationService();
            svc.IdleDistillationDelaySeconds = 1.0f;
            svc.Initialize(ctx);

            var chatMessages = new List<ChatMessageDto>
            {
                new ChatMessageDto { role = "USER", text = "My name is Ren. I prefer concise bullet points. I am working on Joyful Pascal shaders. We shipped the URP pass yesterday!" }
            };
            IReadOnlyList<MemoryBlockDto> offlineExtracted = await svc.DistillMessagesAsync(chatMessages, "s1");
            Assert.That(offlineExtracted.Any(b => b.category == "Identity" && b.content.Contains("Ren")), Is.True);
            Assert.That(offlineExtracted.Any(b => b.category == "Preferences"), Is.True);
            Assert.That(offlineExtracted.Any(b => b.category == "Projects"), Is.True);
            Assert.That(offlineExtracted.Any(b => b.category == "Milestones"), Is.True);

            int afterFirstCount = offlineExtracted.Count;
            // Re-running with duplicate turns should NOT create duplicate blocks
            IReadOnlyList<MemoryBlockDto> deduped = await svc.DistillMessagesAsync(chatMessages, "s2");
            Assert.That(deduped.Count, Is.EqualTo(afterFirstCount));

            // Online mock LLM distillation path
            var stubLlm = new StubLlmProvider();
            desktop.lmStudioUrl = "http://127.0.0.1:1234";
            repo.SaveDesktopSettings(desktop);
            var ctxWithLlm = new CompanionContext(clock, bus);
            ctxWithLlm.RegisterService<ICompanionStorage>(repo);
            ctxWithLlm.RegisterService<ILlmProvider>(stubLlm);

            var svc2 = new MemoryDistillationService();
            svc2.IdleDistillationDelaySeconds = 1.0f;
            svc2.Initialize(ctxWithLlm);

            IReadOnlyList<MemoryBlockDto> llmExtracted = await svc2.DistillMessagesAsync(new[]
            {
                new ChatMessageDto { role = "USER", text = "Hello Miyuki!" }
            }, "s3");
            Assert.That(llmExtracted.Any(b => b.content.Contains("User name is Sora")), Is.True);

            // Idle sleep-time tick triggers automatically once idle window passes after ChatMessageAddedEvent
            stubLlm.CannedResponse = "[Preferences] Prefers matcha tea during winter";
            repo.AppendChatMessage(new ChatMessageDto { role = "USER", text = "I prefer matcha tea during winter." });
            Assert.That(svc2.HasPendingTurns, Is.True);
            svc2.Tick(1.2f);
            await Task.Delay(50);
            Assert.That(svc2.HasPendingTurns, Is.False);
            Assert.That(repo.LoadMemoryBlocks().Any(b => b.content.Contains("matcha")), Is.True);

            // Prompt payload composition injects prioritized categorized memories cleanly
            string payloadJson = LocalLlmClient.BuildChatCompletionsPayloadJson(
                new LlmChatRequest
                {
                    BaseUrl = "http://127.0.0.1:1234",
                    SystemPrompt = CompanionSettingsDto.DefaultSystemPrompt,
                    UserMessage = "Hi",
                    PinnedMemories = new[] { "Pinned legacy" },
                    MemoryBlocks = new[]
                    {
                        new MemoryBlockDto
                        {
                            id = "m1",
                            category = "Identity",
                            content = "User name is Sora",
                            confidence = 0.95f,
                            isPinned = true
                        }
                    }
                },
                "stub-model");
            Assert.That(payloadJson, Does.Contain("Memory Mind Map"));
            Assert.That(payloadJson, Does.Contain("[Identity] User name is Sora"));

            // Verify DesktopCompanionApp registers all 15 modules in unified app.Modules
            DesktopCompanionApp.AutoInitializeOnAwake = false;
            DesktopCompanionApp.StorageRootOverrideForTests = Path.Combine(_tempDir, "AppRoot");
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();
            DesktopCompanionApp.LlmProviderOverrideForTests = stubLlm;

            var appGo = Track(new GameObject("TestApp"));
            var app = appGo.AddComponent<DesktopCompanionApp>();
            app.InitializeApp();
            Assert.That(app.Modules.Count, Is.EqualTo(15));
            Assert.That(app.GetModule<MemoryDistillationService>(), Is.SameAs(app.MemoryDistillationService));
            Assert.That(app.GetModule<LocalMcpBridgeService>(), Is.SameAs(app.McpBridgeService));
            Assert.That(app.MemoryDistillationService, Is.Not.Null);
            Assert.That(app.McpBridgeService, Is.Not.Null);
            app.ShutdownApp();
            svc2.Shutdown();
            svc.Shutdown();
        }

        [Test]
        public async Task LocalMcpBridgeService_ConsentGatingAdaptersAuditAndBriefings_EnforceSecurityContracts()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);

            string icsPath = Path.Combine(_tempDir, "schedule.ics");
            File.WriteAllText(icsPath,
                "BEGIN:VCALENDAR\r\n" +
                "BEGIN:VEVENT\r\n" +
                "DTSTART:20261209T093000\r\n" +
                "DTEND:20261209T103000\r\n" +
                "SUMMARY:Shader Review \r\n" +
                " Writing\r\n" +
                "LOCATION:Room 204\r\n" +
                "END:VEVENT\r\n" +
                "END:VCALENDAR\r\n");

            string notesDir = Path.Combine(_tempDir, "Notes");
            Directory.CreateDirectory(notesDir);
            File.WriteAllText(Path.Combine(notesDir, "shader_notes.md"), "# URP Notes\nDual Kawase blur optimization.");

            string gitDir = Path.Combine(_tempDir, "Repo");
            Directory.CreateDirectory(gitDir);
            File.WriteAllText(Path.Combine(gitDir, "build.log"), "INFO Starting\nWARNING minor shadow bias\nERROR shader missing\n");

            DesktopSettingsDto settings = repo.LoadDesktopSettings();
            settings.mcpCalendarIcsPath = icsPath;
            settings.mcpStudyNotesDir = notesDir;
            settings.mcpGitRepoPath = gitDir;
            settings.dailyBriefingEnabled = true;
            repo.SaveDesktopSettings(settings);

            var bridge = new LocalMcpBridgeService();
            bridge.GitRunnerOverride = (dir, exe, args, timeout) =>
            {
                if (args.Contains("status")) return (true, " M Assets/Shader.shader\n", string.Empty);
                return (true, " 1 file changed, 12 insertions(+)\n", string.Empty);
            };
            bridge.Initialize(ctx);

            // Default permission MUST be AskBeforeRun
            Assert.That(bridge.GetToolPermission(LocalIcsCalendarAdapter.ToolName), Is.EqualTo(McpPermissionDecision.AskBeforeRun));

            // Calling calendar without approval blocks silently and publishes McpConsentRequestedEvent
            McpConsentRequestedEvent? capturedConsent = null;
            bus.Subscribe<McpConsentRequestedEvent>(e => capturedConsent = e);

            Task<McpToolExecutionResult> pendingCalTask = bridge.InvokeToolAsync(LocalIcsCalendarAdapter.ToolName);
            Assert.That(pendingCalTask.IsCompleted, Is.False);
            Assert.That(capturedConsent.HasValue, Is.True);
            Assert.That(bridge.PendingConsents.Count, Is.EqualTo(1));

            // ApproveOnce executes RFC5545 folded line summary without changing persistent policy to AllowReadOnly
            Assert.That(bridge.ResolvePendingConsent(capturedConsent.Value.Request.RequestId, McpConsentResolution.ApproveOnce), Is.True);
            McpToolExecutionResult calResult = await pendingCalTask;
            Assert.That(calResult.Success, Is.True);
            Assert.That(calResult.Summary, Does.Contain("Shader Review Writing"));
            Assert.That(bridge.GetToolPermission(LocalIcsCalendarAdapter.ToolName), Is.EqualTo(McpPermissionDecision.AskBeforeRun));

            // AllowReadOnly allows future read-only calls automatically
            Task<McpToolExecutionResult> pendingGitTask = bridge.InvokeToolAsync(LocalGitAndBuildLogAdapter.ToolName);
            string gitReqId = bridge.PendingConsents[0].RequestId;
            bridge.ResolvePendingConsent(gitReqId, McpConsentResolution.AllowReadOnly);
            McpToolExecutionResult gitResult = await pendingGitTask;
            Assert.That(gitResult.Success, Is.True);
            Assert.That(gitResult.Summary, Does.Contain("1 modified/untracked"));
            Assert.That(gitResult.Summary, Does.Contain("1 error(s), 1 warning(s)"));

            // Deny blocks subsequent calls immediately
            bridge.SetToolPermission(LocalStudyNotesAdapter.ListSearchToolName, McpPermissionDecision.Deny);
            McpToolExecutionResult deniedRes = await bridge.InvokeToolAsync(LocalStudyNotesAdapter.ListSearchToolName);
            Assert.That(deniedRes.Success, Is.False);
            Assert.That(deniedRes.Decision, Is.EqualTo("Deny"));

            // Path traversal rejection in adapters
            Assert.That(LocalIcsCalendarAdapter.TryListUpcoming(Path.Combine(_tempDir, "..\\evil.ics"), clock.LocalNow, 7, out _, out _, out string icsErr), Is.False);
            Assert.That(icsErr, Does.Contain(".."));
            Assert.That(LocalStudyNotesAdapter.TryResolveSafeNotePath(notesDir, "..\\outside.md", out _, out string noteErr), Is.False);
            Assert.That(noteErr, Does.Contain(".."));

            // Non-loopback endpoint MUST be rejected
            (bool ok, _, _, string netErr) = await bridge.CallLoopbackMcpEndpointAsync("https://example.com/mcp", "{}");
            Assert.That(ok, Is.False);
            Assert.That(netErr, Does.Contain("non-loopback"));

            // ReadWrite tool (notes.append_note) rejects AllowReadOnly and requires explicit ApproveOnce
            Task<McpToolExecutionResult> blockedWriteTask = bridge.InvokeToolAsync(
                LocalStudyNotesAdapter.AppendNoteToolName,
                new Dictionary<string, string> { { "file", "shader_notes.md" }, { "text", "Verified parity." } });
            string blockedWriteReqId = bridge.PendingConsents[0].RequestId;
            bridge.ResolvePendingConsent(blockedWriteReqId, McpConsentResolution.AllowReadOnly);
            McpToolExecutionResult blockedWriteRes = await blockedWriteTask;
            Assert.That(blockedWriteRes.Success, Is.False);
            Assert.That(blockedWriteRes.Decision, Is.EqualTo("Deny"));

            Task<McpToolExecutionResult> writeTask = bridge.InvokeToolAsync(
                LocalStudyNotesAdapter.AppendNoteToolName,
                new Dictionary<string, string> { { "file", "shader_notes.md" }, { "text", "Verified parity." } });
            string writeReqId = bridge.PendingConsents[0].RequestId;
            bridge.ResolvePendingConsent(writeReqId, McpConsentResolution.ApproveOnce);
            McpToolExecutionResult writeRes = await writeTask;
            Assert.That(writeRes.Success, Is.True);
            Assert.That(File.ReadAllText(Path.Combine(notesDir, "shader_notes.md")), Does.Contain("Verified parity."));
            Assert.That(bridge.GetToolPermission(LocalStudyNotesAdapter.AppendNoteToolName), Is.EqualTo(McpPermissionDecision.AskBeforeRun));

            // Scheduled Daily Briefing respects once-per-day gate and publishes speech
            CompanionSpeechRequestedEvent? lastSpeech = null;
            bus.Subscribe<CompanionSpeechRequestedEvent>(e => lastSpeech = e);
            Assert.That(bridge.CheckAndTriggerScheduledBriefing(), Is.True);
            await Task.Delay(50);
            Assert.That(lastSpeech.HasValue, Is.True);
            Assert.That(lastSpeech.Value.Text, Does.Contain("Good morning"));
            // Calling again same day does not fire duplicate briefing
            Assert.That(bridge.CheckAndTriggerScheduledBriefing(), Is.False);

            // Audit log recorded operations
            Assert.That(bridge.GetRecentAuditEntries(20).Count, Is.GreaterThanOrEqualTo(4));
            bridge.Shutdown();
        }

        [Test]
        public void MiyukiStoryController_ThreeDayArcPersistenceAndUserStoryPackSafety()
        {
            var clock = new FakeClock { LocalNow = new DateTime(2026, 12, 9, 9, 0, 0) };
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);

            var story = new MiyukiStoryController();
            story.Initialize(ctx);

            // Start 3-day arc on Day 1, pick choice unlocking flag, complete Day 1
            Assert.That(story.StartOrResumeStoryArc(MiyukiStoryController.ResearchWeekArcId), Is.True);
            Assert.That(story.ActiveEpisode.EpisodeId, Is.EqualTo("arc_research_day1"));
            Assert.That(story.SelectChoice(0), Is.True); // unlocks flag_outline_ready -> beat 1
            Assert.That(story.SelectChoice(0), Is.True); // completes Day 1

            StoryArcProgressDto day1Prog = story.GetArcProgress();
            Assert.That(day1Prog.unlockedFlags, Contains.Item("flag_outline_ready"));
            Assert.That(day1Prog.completedChapterIds, Contains.Item("arc_research_day1"));

            // Simulate next calendar day -> resumes Day 2 automatically
            clock.LocalNow = clock.LocalNow.AddDays(1);
            Assert.That(story.StartOrResumeStoryArc(MiyukiStoryController.ResearchWeekArcId), Is.True);
            Assert.That(story.ActiveEpisode.EpisodeId, Is.EqualTo("arc_research_day2"));
            // Simulate Day 2 choice unlocking flag_prototype_tested -> Day 3 uses Day 2 flag
            Assert.That(story.SelectChoice(0), Is.True); // unlocks flag_prototype_tested -> beat 1
            Assert.That(story.SelectChoice(0), Is.True); // completes Day 2
            clock.LocalNow = clock.LocalNow.AddDays(1);
            Assert.That(story.StartOrResumeStoryArc(MiyukiStoryController.ResearchWeekArcId), Is.True);
            Assert.That(story.ActiveEpisode.EpisodeId, Is.EqualTo("arc_research_day3"));
            Assert.That(story.GetDisplayEnglishLine(story.ActiveEpisode.Beats[0]), Does.Contain("Day 2"));

            // Replaying Day 1 beat 0 must NOT prepend Day 2/3 carryover suffix
            Assert.That(story.StartEpisode("arc_research_day1"), Is.True);
            Assert.That(story.GetDisplayEnglishLine(story.ActiveEpisode.Beats[0]), Does.Not.Contain("Day 1's outline"));

            // Test user JSON story packs: valid pack loads + sanitizes unknown emotions, malformed/oversized rejected cleanly
            string packsDir = Path.Combine(_tempDir, "StoryPacks");
            Directory.CreateDirectory(packsDir);

            File.WriteAllText(Path.Combine(packsDir, "valid_pack.json"), @"{
                ""packTitle"": ""Winter Lab"",
                ""episodes"": [{
                    ""episodeId"": ""user_winter_lab"",
                    ""title"": ""Midnight Lab Check"",
                    ""periodTag"": ""Night"",
                    ""beats"": [{
                        ""englishLine"": ""Warm tea ready for late review."",
                        ""japaneseLine"": ""お茶をどうぞ。"",
                        ""emotion"": ""invalid_hax_emotion"",
                        ""gesture"": ""BadGesture"",
                        ""cameraAngle"": ""BadCam"",
                        ""activity"": ""Typing"",
                        ""choices"": [{ ""label"": ""Thank you"", ""nextBeatIndex"": -1, ""continueIntoLlmChat"": false }]
                    }]
                }]
            }");

            File.WriteAllText(Path.Combine(packsDir, "malformed.json"), "{ this is not valid json ");

            // > 512 KB oversized file
            string bigPath = Path.Combine(packsDir, "oversized.json");
            File.WriteAllText(bigPath, new string(' ', MiyukiStoryController.MaxStoryPackBytes + 128));

            IReadOnlyList<StoryPackLoadDiagnostic> diags = story.LoadUserStoryPacks(packsDir);
            Assert.That(diags.Count, Is.EqualTo(3));
            Assert.That(diags.Any(d => d.FileName == "valid_pack.json" && d.Success && d.EpisodesLoaded == 1), Is.True);
            Assert.That(diags.Any(d => d.FileName == "malformed.json" && !d.Success), Is.True);
            Assert.That(diags.Any(d => d.FileName == "oversized.json" && !d.Success), Is.True);

            StoryEpisode customEp = story.Episodes.FirstOrDefault(e => e.EpisodeId == "user_winter_lab");
            Assert.That(customEp, Is.Not.Null);
            Assert.That(customEp.Beats[0].Emotion, Is.EqualTo("neutral"));
            Assert.That(customEp.Beats[0].Gesture, Is.EqualTo("Idle"));
            Assert.That(customEp.Beats[0].CameraAngle, Is.Null);

            story.Shutdown();
        }

        [Test]
        public void MiyukiBackdropController_ModularDeskSlots_TeacupTransformAndDanceOpenFloorParity()
        {
            var deskRoot = Track(new GameObject("CozyStudyDesk"));
            var keepsakeOrig = Track(new GameObject("Keepsake_SnowflakePaperweight"));
            keepsakeOrig.transform.SetParent(deskRoot.transform, false);
            keepsakeOrig.transform.localPosition = new Vector3(-0.270f, 0.716f, 0.445f);

            var teacup = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Track(teacup);
            teacup.name = "Prop_Teacup";
            teacup.transform.SetParent(deskRoot.transform, false);
            teacup.transform.localPosition = new Vector3(0.31f, 0.72f, 0.41f);
            teacup.transform.localRotation = Quaternion.Euler(3f, 18f, -2f);
            teacup.transform.localScale = new Vector3(0.08f, 0.06f, 0.08f);

            var saucer = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Track(saucer);
            saucer.name = "Prop_Saucer";
            saucer.transform.SetParent(deskRoot.transform, false);

            var ctrlGo = Track(new GameObject("BackdropController"));
            var ctrl = ctrlGo.AddComponent<MiyukiBackdropController>();
            typeof(MiyukiBackdropController)
                .GetField("cozyStudyDeskRoot", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(ctrl, deskRoot);

            // Slot 1: Keepsakes switch cleanly while respecting CrystalSnowflake unlock
            ctrl.SetDeskKeepsake("CrystalSnowflake", totalFocusSessions: 1);
            Assert.That(keepsakeOrig.activeSelf, Is.True);
            ctrl.SetDeskKeepsake("StarlightOrrery", totalFocusSessions: 1);
            Assert.That(keepsakeOrig.activeSelf, Is.False);
            Assert.That(ctrl.ActiveKeepsakeRoot, Is.Not.Null);
            Assert.That(ctrl.ActiveKeepsakeRoot.activeSelf, Is.True);
            Transform ringA = ctrl.ActiveKeepsakeRoot.transform.Find("OrbitRingA");
            Assert.That(ringA, Is.Not.Null);
            var ringFilter = ringA.GetComponent<MeshFilter>();
            Assert.That(ringFilter != null && ringFilter.sharedMesh != null && ringFilter.sharedMesh.vertexCount > 64, Is.True);

            // Slot 2: Teacup styling changes material properties ONLY without altering Prop_Teacup transform
            Vector3 expectedPos = teacup.transform.localPosition;
            Quaternion expectedRot = teacup.transform.localRotation;
            Vector3 expectedScale = teacup.transform.localScale;
            Transform expectedParent = teacup.transform.parent;

            ctrl.SetDeskTeacupStyle("SakuraBlush");
            ctrl.SetDeskTeacupStyle("MidnightGold");
            Assert.That(teacup.transform.localPosition, Is.EqualTo(expectedPos));
            Assert.That(teacup.transform.localRotation, Is.EqualTo(expectedRot));
            Assert.That(teacup.transform.localScale, Is.EqualTo(expectedScale));
            Assert.That(teacup.transform.parent, Is.EqualTo(expectedParent));
            Assert.That(teacup.GetComponent<MeshRenderer>().sharedMaterial.name, Does.Contain("TeacupRuntime"));

            // Slot 3: Framed wall art preset + valid PNG load + invalid file rejection
            Assert.That(ctrl.SetDeskWallArt("StarlightChartArt"), Is.True);
            Assert.That(ctrl.WallArtRoot, Is.Not.Null);
            Assert.That(ctrl.WallArtRoot.activeSelf, Is.True);

            string validPng = Path.Combine(_tempDir, "wall_custom.png");
            var sampleTex = Track(new Texture2D(16, 16, TextureFormat.RGBA32, false));
            File.WriteAllBytes(validPng, sampleTex.EncodeToPNG());
            Assert.That(ctrl.SetDeskWallArt("CustomImage", validPng), Is.True);

            // Invalid path safely falls back cleanly returning false
            Assert.That(ctrl.SetDeskWallArt("CustomImage", Path.Combine(_tempDir, "..\\missing.png")), Is.False);

            // Dance OpenFloor stage hides BOTH WallArtRoot and ActiveKeepsakeRoot, then restores on exit
            ctrl.SetDanceStage(true, DanceStageMode.CozyRoomOpenFloor);
            Assert.That(ctrl.WallArtRoot.activeSelf, Is.False);
            Assert.That(ctrl.ActiveKeepsakeRoot.activeSelf, Is.False);

            ctrl.SetDanceStage(false, DanceStageMode.CozyRoomOpenFloor);
            Assert.That(ctrl.WallArtRoot.activeSelf, Is.True);
            Assert.That(ctrl.ActiveKeepsakeRoot.activeSelf, Is.True);
        }

        [Test]
        public void FocusAnalyticsUtility_AndRound24AUiBoundsAndZeroDllImport()
        {
            Assert.That(FocusAnalyticsUtility.ComputeIntensityTier(0), Is.EqualTo(0));
            Assert.That(FocusAnalyticsUtility.ComputeIntensityTier(15), Is.EqualTo(1));
            Assert.That(FocusAnalyticsUtility.ComputeIntensityTier(25), Is.EqualTo(2));
            Assert.That(FocusAnalyticsUtility.ComputeIntensityTier(60), Is.EqualTo(3));
            Assert.That(FocusAnalyticsUtility.ComputeIntensityTier(95), Is.EqualTo(4));

            var history = new List<DailyFocusBucketDto>();
            DateTime today = new DateTime(2026, 12, 9);
            // Insert 32 days to verify 28-day rolling cap
            for (int d = 31; d >= 0; d--)
            {
                string iso = today.AddDays(-d).ToString("yyyy-MM-dd");
                int mins = d <= 2 ? 30 : (d == 5 ? 95 : 0);
                FocusAnalyticsUtility.RecordFocusSession(history, iso, mins, mins > 0 ? 1 : 0);
            }
            Assert.That(history.Count, Is.EqualTo(FocusAnalyticsUtility.MaxRetainedDays));

            WeeklyFocusHeatmapSummary summary = FocusAnalyticsUtility.BuildWeeklyHeatmap(history, today);
            Assert.That(summary.Days.Count, Is.EqualTo(7));
            Assert.That(summary.CurrentStreakDays, Is.EqualTo(3));
            Assert.That(summary.WeeklyTotalMinutes, Is.EqualTo(30 * 3 + 95));
            Assert.That(summary.WeeklyTotalSessions, Is.EqualTo(4));

            // Unsanitized duplicate dateIso entries must sum rather than overwrite
            var dupHistory = new List<DailyFocusBucketDto>
            {
                new DailyFocusBucketDto { dateIso = "2026-12-09", focusMinutes = 25, sessions = 1 },
                new DailyFocusBucketDto { dateIso = "2026-12-09", focusMinutes = 30, sessions = 1 }
            };
            WeeklyFocusHeatmapSummary dupSum = FocusAnalyticsUtility.BuildWeeklyHeatmap(dupHistory, today);
            Assert.That(dupSum.WeeklyTotalMinutes, Is.EqualTo(55));
            Assert.That(dupSum.WeeklyTotalSessions, Is.EqualTo(2));

            // Verify ZERO DllImport across UI/*.cs
            string uiDir = Path.Combine(Application.dataPath, "Scripts", "UI");
            foreach (string csFile in Directory.GetFiles(uiDir, "*.cs", SearchOption.AllDirectories))
            {
                string code = File.ReadAllText(csFile);
                Assert.That(code, Does.Not.Contain("DllImport"), $"DllImport forbidden in UI file: {csFile}");
            }

            // Build live UI view in EditMode and assert Round 2.4-A drawer sizes & Studio non-overlap
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);
            ctx.RegisterService<IWindowNativeAdapter>(new FakeWindowAdapter());
            var windowCtrl = new DesktopWindowController();
            windowCtrl.Initialize(ctx);
            ctx.RegisterService(windowCtrl);
            var pomo = new PomodoroFocusController();
            pomo.Initialize(ctx);
            ctx.RegisterService(pomo);
            var rem = new ReminderAndTodoController();
            rem.Initialize(ctx);
            ctx.RegisterService(rem);

            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);

            DesktopUiView view = typeof(DesktopCompanionUi)
                .GetField("_view", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(ui) as DesktopUiView;

            Assert.That(view, Is.Not.Null);
            Assert.That(view.MemoryMindMapModalRect.sizeDelta.x, Is.LessThanOrEqualTo(412f));
            Assert.That(view.MemoryMindMapModalRect.sizeDelta.y, Is.LessThanOrEqualTo(444f));
            Assert.That(view.McpBridgeModalRect.sizeDelta.x, Is.LessThanOrEqualTo(412f));
            Assert.That(view.McpBridgeModalRect.sizeDelta.y, Is.LessThanOrEqualTo(444f));
            Assert.That(view.HoverDockRect.sizeDelta.x, Is.LessThanOrEqualTo(440f));

            windowCtrl.SetMode(DesktopWindowMode.Studio);
            ui.OpenMemoryMindMapModal();
            Assert.That(view.MemoryMindMapModalRect.sizeDelta.x, Is.LessThanOrEqualTo(404f));
            Assert.That(view.MemoryMindMapModalRect.sizeDelta.y, Is.LessThanOrEqualTo(456f));
            ui.OpenMcpBridgeModal();
            Assert.That(view.McpBridgeModalRect.sizeDelta.x, Is.LessThanOrEqualTo(404f));
            Assert.That(view.McpBridgeModalRect.sizeDelta.y, Is.LessThanOrEqualTo(456f));
            Assert.That(view.ScheduleHeatmapDayBgs.Count, Is.EqualTo(7));

            // Interactive UI verification: Environment desk slots cycle & persist
            ui.OpenEnvironmentModal();
            view.EnvKeepsakeButton.onClick.Invoke();
            view.EnvTeacupButton.onClick.Invoke();
            view.EnvWallArtButton.onClick.Invoke();
            DesktopSettingsDto afterEnv = repo.LoadDesktopSettings();
            Assert.That(afterEnv.deskKeepsakeSlot, Is.EqualTo("SakuraPrism"));
            Assert.That(afterEnv.deskTeacupStyle, Is.EqualTo("SakuraBlush"));
            Assert.That(afterEnv.deskWallArtPreset, Is.EqualTo("WinterGardenArt"));

            // Interactive UI verification: MemoryMindMap add & filter callbacks
            var memSvc = new MemoryDistillationService();
            memSvc.Initialize(ctx);
            ctx.RegisterService(memSvc);
            var mcpSvc = new LocalMcpBridgeService();
            mcpSvc.Initialize(ctx);
            ctx.RegisterService(mcpSvc);
            ui.Shutdown();
            ui.Initialize(ctx);
            view = ui.View;
            windowCtrl.SetMode(DesktopWindowMode.Studio);

            ui.OpenMemoryMindMapModal();
            view.MemoryMapInputField.text = "Prefers warm study lighting";
            view.MemoryMapAddButton.onClick.Invoke();
            Assert.That(repo.LoadMemoryBlocks().Any(b => b.content.Contains("warm study lighting")), Is.True);

            // Interactive UI verification: McpBridgeModal consent card flow
            string icsPath = Path.Combine(_tempDir, "ui_test.ics");
            File.WriteAllText(icsPath,
                "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nDTSTART:20261209T100000\r\nDTEND:20261209T110000\r\nSUMMARY:UI Consent Test\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
            ui.OpenMcpBridgeModal();
            view.McpIcsPathInput.text = icsPath;
            view.McpIcsTestButton.onClick.Invoke();
            Assert.That(view.McpConsentCardRoot.activeSelf, Is.True);
            view.McpApproveOnceButton.onClick.Invoke();
            Assert.That(view.McpConsentCardRoot.activeSelf, Is.False);
            Assert.That(repo.LoadMcpStore().auditLog.Count, Is.GreaterThanOrEqualTo(2));

            mcpSvc.Shutdown();
            memSvc.Shutdown();
            ui.Shutdown();
            rem.Shutdown();
            pomo.Shutdown();
            windowCtrl.Shutdown();
        }

        [Test]
        public async Task LocalMcpBridgeService_ConcurrentConsentCancellation_AndStudyNotesReparsePointRejection()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);

            string notesRoot = Path.Combine(_tempDir, "StudyNotesRoot");
            string safeDir = Path.Combine(notesRoot, "notes");
            Directory.CreateDirectory(safeDir);
            File.WriteAllText(Path.Combine(safeDir, "safe.md"), "# Safe\nAlgebra practice");

            DesktopSettingsDto settings = repo.LoadDesktopSettings();
            settings.mcpStudyNotesDir = notesRoot;
            repo.SaveDesktopSettings(settings);

            string outsideDir = Path.Combine(Path.GetTempPath(), "MiyukiOutsideNotes_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outsideDir);
            File.WriteAllText(Path.Combine(outsideDir, "secret.md"), "# Secret\nOutside root");

            string junctionDir = Path.Combine(notesRoot, "junction_notes");
            bool junctionCreated = false;

            try
            {
                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = $"/c mklink /J \"{junctionDir}\" \"{outsideDir}\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using var p = System.Diagnostics.Process.Start(psi);
                    p?.WaitForExit(3000);
                    junctionCreated = p != null && p.ExitCode == 0 && Directory.Exists(junctionDir);
                }
                catch (Exception)
                {
                    junctionCreated = false;
                }

                if (junctionCreated)
                {
                    Assert.That(
                        LocalStudyNotesAdapter.TryListAndSearch(notesRoot, "Outside", out List<string> snippets, out _, out string err),
                        Is.True,
                        err);
                    Assert.That(snippets, Is.Empty);

                    Assert.That(
                        LocalStudyNotesAdapter.TryResolveSafeNotePath(notesRoot, Path.Combine("junction_notes", "secret.md"), out _, out string noteErr),
                        Is.False);
                    Assert.That(noteErr, Does.Contain("Symbolic links and junctions"));
                }

                var svc = new LocalMcpBridgeService();
                svc.Initialize(ctx);

                using var cts = new CancellationTokenSource();
                var reqTasks = new List<Task<McpToolExecutionResult>>();
                for (int i = 0; i < 6; i++)
                {
                    reqTasks.Add(svc.InvokeToolAsync(
                        LocalStudyNotesAdapter.ListSearchToolName,
                        new Dictionary<string, string> { ["query"] = "Algebra" },
                        cts.Token));
                }

                Assert.That(svc.PendingConsents.Count, Is.EqualTo(6));
                string firstId = svc.PendingConsents[0].RequestId;
                Assert.That(svc.ResolvePendingConsent(firstId, McpConsentResolution.ApproveOnce), Is.True);
                cts.Cancel();

                McpToolExecutionResult firstResult = await reqTasks[0];
                Assert.That(firstResult.Success, Is.True);
                Assert.That(firstResult.Summary, Does.Contain("Found 1 note match"));
                Assert.That((firstResult.Data as IEnumerable<string>)?.Any(s => s.Contains("safe.md")), Is.True);

                for (int i = 1; i < reqTasks.Count; i++)
                {
                    try
                    {
                        await reqTasks[i];
                        Assert.Fail("Expected cancelled MCP consent request to throw TaskCanceledException.");
                    }
                    catch (OperationCanceledException)
                    {
                        // Expected
                    }
                }

                Assert.That(svc.PendingConsents.Count, Is.EqualTo(0));
                svc.Shutdown();
            }
            finally
            {
                if (junctionCreated && Directory.Exists(junctionDir))
                {
                    Directory.Delete(junctionDir, false);
                }
                if (Directory.Exists(outsideDir))
                {
                    Directory.Delete(outsideDir, true);
                }
            }
        }

        [Test]
        public async Task MemoryDistillationService_Round3IdleSkipLiveNoFactGuardAndPinnedCap()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var llm = new StubLlmProvider { CannedResponse = "NONE", SimulateOfflineFallback = false };
            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);
            ctx.RegisterService<ILlmProvider>(llm);

            var memSvc = new MemoryDistillationService { IdleDistillationDelaySeconds = 2f };
            memSvc.Initialize(ctx);

            // 1. Live LLM returning NONE (llmFoundNoFacts) must NOT fall back to offline regex extraction
            int initialCount = repo.LoadMemoryBlocks().Count;
            repo.AppendChatMessage(new ChatMessageDto { id = "u1", role = "USER", text = "I love drinking jasmine tea every afternoon.", timestampMs = 1000 });
            IReadOnlyList<MemoryBlockDto> afterNoFact = await memSvc.DistillNowAsync();
            Assert.That(afterNoFact.Count, Is.EqualTo(initialCount));
            Assert.That(llm.CallCount, Is.EqualTo(1));
            Assert.That(repo.LoadMemoryBlocks().Count, Is.EqualTo(initialCount));

            // 2. Idle tick with no new messages since last distillation skips redundant LLM call
            memSvc.Tick(5f);
            await Task.Delay(30);
            Assert.That(llm.CallCount, Is.EqualTo(1), "Idle distillation must skip when history count has not advanced.");

            // 3. Offline heuristic skips questions and requires explicit first-person phrasing
            llm.SimulateOfflineFallback = true;
            var questionOnly = new[]
            {
                new ChatMessageDto { id = "u2", role = "USER", text = "Do I like jazz music?", timestampMs = 2000 },
                new ChatMessageDto { id = "u3", role = "USER", text = "Miyuki likes warm jasmine tea.", timestampMs = 2100 }
            };
            IReadOnlyList<MemoryBlockDto> afterQuestion = await memSvc.DistillMessagesAsync(questionOnly, sessionId: "offline-q");
            Assert.That(afterQuestion.Count, Is.EqualTo(initialCount), "Questions and non-first-person lines must not be distilled as user preferences.");

            // 4. Strict MaxMemoryBlocks (80) cap enforced even when all 80 existing blocks are pinned
            var fullPinned = new List<MemoryBlockDto>(CompanionBackupSerializer.MaxMemoryBlocks);
            for (int i = 0; i < CompanionBackupSerializer.MaxMemoryBlocks; i++)
            {
                fullPinned.Add(new MemoryBlockDto
                {
                    id = $"pin_{i:00}",
                    category = "Preferences",
                    content = $"Pinned memory preference item number {i}",
                    confidence = 1.0f,
                    createdAtMs = 1000 + i,
                    updatedAtMs = 1000 + i,
                    sourceSessionId = "manual",
                    isPinned = true
                });
            }
            repo.SaveMemoryBlocks(fullPinned);
            Assert.That(repo.LoadMemoryBlocks().Count, Is.EqualTo(CompanionBackupSerializer.MaxMemoryBlocks));

            MemoryBlockDto overflow = memSvc.AddBlock(MemoryCategory.Projects, "Brand new unmergeable block beyond cap", isPinned: true);
            Assert.That(overflow, Is.Null, "Adding beyond 80 all-pinned blocks must respect strict MaxMemoryBlocks cap.");
            Assert.That(repo.LoadMemoryBlocks().Count, Is.EqualTo(CompanionBackupSerializer.MaxMemoryBlocks));

            memSvc.Shutdown();
        }

        [Test]
        public void LocalMcpBridgeService_Round3PermissionCycleResetWriteApprovalInvariantAndUiBrowse()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);
            ctx.RegisterService<IWindowNativeAdapter>(new FakeWindowAdapter());
            var windowCtrl = new DesktopWindowController();
            windowCtrl.Initialize(ctx);
            ctx.RegisterService(windowCtrl);

            var mcpSvc = new LocalMcpBridgeService();
            mcpSvc.Initialize(ctx);
            ctx.RegisterService(mcpSvc);

            // 1. Read-only tool cycles AskBeforeRun -> AllowReadOnly -> Deny -> AskBeforeRun
            Assert.That(mcpSvc.GetToolPermission(LocalIcsCalendarAdapter.ToolName), Is.EqualTo(McpPermissionDecision.AskBeforeRun));
            Assert.That(mcpSvc.CycleToolPermission(LocalIcsCalendarAdapter.ToolName), Is.EqualTo(McpPermissionDecision.AllowReadOnly));
            Assert.That(mcpSvc.CycleToolPermission(LocalIcsCalendarAdapter.ToolName), Is.EqualTo(McpPermissionDecision.Deny));
            Assert.That(mcpSvc.CycleToolPermission(LocalIcsCalendarAdapter.ToolName), Is.EqualTo(McpPermissionDecision.AskBeforeRun));

            // 2. Write tool (notes.append_note) strictly rejects AllowReadOnly and cycles AskBeforeRun <-> Deny only
            mcpSvc.SetToolPermission(LocalStudyNotesAdapter.AppendNoteToolName, McpPermissionDecision.AllowReadOnly);
            Assert.That(mcpSvc.GetToolPermission(LocalStudyNotesAdapter.AppendNoteToolName), Is.EqualTo(McpPermissionDecision.AskBeforeRun),
                "Write tools must never persist AllowReadOnly.");
            Assert.That(mcpSvc.CycleToolPermission(LocalStudyNotesAdapter.AppendNoteToolName), Is.EqualTo(McpPermissionDecision.Deny));
            Assert.That(mcpSvc.CycleToolPermission(LocalStudyNotesAdapter.AppendNoteToolName), Is.EqualTo(McpPermissionDecision.AskBeforeRun));

            // 3. Per-tool Reset & ResetAllToolPermissions
            mcpSvc.SetToolPermission(LocalIcsCalendarAdapter.ToolName, McpPermissionDecision.Deny);
            mcpSvc.SetToolPermission(LocalStudyNotesAdapter.ListSearchToolName, McpPermissionDecision.AllowReadOnly);
            mcpSvc.ResetToolPermission(LocalIcsCalendarAdapter.ToolName);
            Assert.That(mcpSvc.GetToolPermission(LocalIcsCalendarAdapter.ToolName), Is.EqualTo(McpPermissionDecision.AskBeforeRun));
            Assert.That(mcpSvc.GetToolPermission(LocalStudyNotesAdapter.ListSearchToolName), Is.EqualTo(McpPermissionDecision.AllowReadOnly));
            mcpSvc.ResetAllToolPermissions();
            Assert.That(mcpSvc.GetToolPermission(LocalStudyNotesAdapter.ListSearchToolName), Is.EqualTo(McpPermissionDecision.AskBeforeRun));

            // 4. UI modal wires .ics Browse button + Tool Permissions list + Reset All button
            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);
            try
            {
                windowCtrl.SetMode(DesktopWindowMode.Studio);
                ui.OpenMcpBridgeModal();
                DesktopUiView view = ui.View;
                Assert.That(view.McpIcsBrowseButton, Is.Not.Null);
                Assert.That(view.McpResetAllPermissionsButton, Is.Not.Null);
                Assert.That(view.McpPermissionsListContent, Is.Not.Null);
                Assert.That(view.McpPermissionsListContent.childCount, Is.GreaterThanOrEqualTo(3));
            }
            finally
            {
                ui.Shutdown();
                mcpSvc.Shutdown();
                windowCtrl.Shutdown();
            }
        }
    }
}
