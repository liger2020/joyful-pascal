using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopVramSchedulerAndMcp2Tests
    {
        private sealed class FakeClock : ISystemClock
        {
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 26, 14, 30, 0, DateTimeKind.Local);
            public long UtcNowMs { get; set; } = 1798295400000L;
            public float RealtimeSinceStartup { get; set; } = 10f;
        }

        private sealed class PassthroughCrypto : ICryptoProvider
        {
            public byte[] Protect(byte[] plaintext) => plaintext ?? Array.Empty<byte>();
            public byte[] Unprotect(byte[] ciphertext) => ciphertext ?? Array.Empty<byte>();
        }

        private string _tempDir;
        private DesktopStateRepository _storage;
        private CompanionEventBus _eventBus;
        private FakeClock _clock;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "miyuki_u14_tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _clock = new FakeClock();
            _eventBus = new CompanionEventBus();
            _storage = new DesktopStateRepository(_tempDir, new PassthroughCrypto(), _clock, _eventBus);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); } catch (IOException) { }
            }
        }

        [Test]
        public void GoldenVectors_VramProfilesAndMcpTaintMatrix_MatchCodeContract()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string goldenPath = Path.Combine(repoRoot, "tests", "golden", "u14_vram_mcp_taint_vectors.json");
            Assert.That(File.Exists(goldenPath), Is.True, $"Missing golden vector file: {goldenPath}");

            string rawJson = File.ReadAllText(goldenPath, Encoding.UTF8);
            Assert.That(MiniJson.TryDeserialize(rawJson, out object parsed, out string err), Is.True, err);
            var root = parsed as Dictionary<string, object>;
            Assert.That(root, Is.Not.Null);

            var profiles = root["vramProfiles"] as List<object>;
            Assert.That(profiles, Is.Not.Null);
            Assert.That(profiles.Count, Is.EqualTo(3));

            for (int i = 0; i < profiles.Count; i++)
            {
                var p = (Dictionary<string, object>)profiles[i];
                string key = (string)p["configKey"];
                VramProfileKind kind = VramProfileCatalog.ParseConfigString(key);
                VramProfileSpec spec = VramProfileCatalog.ResolveSpec(kind);

                Assert.That(spec.ConfigKey, Is.EqualTo(key));
                Assert.That(spec.TotalVramGb, Is.EqualTo(Convert.ToSingle(p["totalVramGb"])).Within(0.01f));
                Assert.That(spec.Slot1RenderReserveGb, Is.EqualTo(Convert.ToSingle(p["slot1RenderReserveGb"])).Within(0.01f));
                Assert.That(spec.Slot2BrainBudgetGb, Is.EqualTo(Convert.ToSingle(p["slot2BrainBudgetGb"])).Within(0.01f));
                Assert.That(spec.Slot3BurstBudgetGb, Is.EqualTo(Convert.ToSingle(p["slot3BurstBudgetGb"])).Within(0.01f));
                Assert.That(spec.ParkSlot2OnBurst, Is.EqualTo((bool)p["parkSlot2OnBurst"]));
                Assert.That(spec.DefaultContextLength, Is.EqualTo(Convert.ToInt32(p["defaultContextLength"])));
                Assert.That(spec.PinnedRamKvCacheBudgetMb, Is.EqualTo(Convert.ToInt32(p["pinnedRamKvCacheBudgetMb"])));
            }

            var slotList = root["personaPrefixCacheSlots"] as List<object>;
            Assert.That(slotList.Count, Is.EqualTo(6));
            for (int i = 0; i < slotList.Count; i++)
            {
                var s = (Dictionary<string, object>)slotList[i];
                Assert.That(
                    VramProfileCatalog.ResolvePersonaLlamaCppSlotId((string)s["slotKey"]),
                    Is.EqualTo(Convert.ToInt32(s["llamaCppSlotId"])));
            }

            var matrix = root["mcpTaintPolicyMatrix"] as List<object>;
            Assert.That(matrix.Count, Is.EqualTo(11));
            for (int i = 0; i < matrix.Count; i++)
            {
                var row = (Dictionary<string, object>)matrix[i];
                McpAccessScope scope = string.Equals((string)row["scope"], "ReadWrite", StringComparison.OrdinalIgnoreCase)
                    ? McpAccessScope.ReadWrite
                    : McpAccessScope.ReadOnly;
                McpPermissionDecision stored = (string)row["storedDecision"] switch
                {
                    "AllowReadOnly" => McpPermissionDecision.AllowReadOnly,
                    "Deny" => McpPermissionDecision.Deny,
                    _ => McpPermissionDecision.AskBeforeRun
                };
                string taintName = (string)row["taintLevel"];
                McpTaintContext taint = taintName switch
                {
                    "UntrustedRagChunk" => McpTaintContext.FromRag(),
                    "WatchAlongScreen" => McpTaintContext.FromWatchAlong(),
                    "ExternalMcpOutput" => McpTaintContext.FromExternalMcp(),
                    "ClipboardInput" => McpTaintContext.FromClipboard(),
                    _ => McpTaintContext.Clean
                };

                McpPolicyOutcome actual = LocalMcpBridgeService.EvaluatePolicy(scope, stored, taint, out bool downgraded);
                Assert.That(actual.ToString(), Is.EqualTo((string)row["expectedOutcome"]), $"Row {i} outcome mismatch");
                Assert.That(downgraded, Is.EqualTo((bool)row["taintDowngraded"]), $"Row {i} downgrade flag mismatch");
            }
        }

        [Test]
        public async Task VramScheduler_SingleFlightAndPriorityOrder_InteractivePreemptsQueuedBackground()
        {
            using var scheduler = new GpuVramBudgetScheduler(_eventBus, _clock, VramProfileKind.Desktop12Gb);

            IVramLease first = await scheduler.AcquireSlot2BrainAsync("InitialTurn", VramLeasePriority.Normal, "gemma-4-e2b", "chat", "prefix_chat");
            Assert.That(first.WasPrefixCacheHit, Is.False);
            Assert.That(scheduler.GetSnapshot().Slot2.IsOccupied, Is.True);

            var completionOrder = new List<string>();
            Task<IVramLease> bgTask = scheduler.AcquireSlot2BrainAsync("MemoryDistill", VramLeasePriority.Background, "gemma-4-e2b", "memory", "prefix_mem");
            Task<IVramLease> lowTask = scheduler.AcquireSlot2BrainAsync("WatchAlong", VramLeasePriority.Low, "gemma-4-e2b", "watch_along", "prefix_wa");
            Task<IVramLease> interactiveTask = scheduler.AcquireSlot2BrainAsync("InteractiveChat", VramLeasePriority.Interactive, "gemma-4-e2b", "chat", "prefix_chat");

            Assert.That(scheduler.GetSnapshot().QueuedBrainWaiters, Is.EqualTo(3));

            first.Release();

            IVramLease granted1 = await interactiveTask;
            completionOrder.Add(granted1.OwnerTag);
            Assert.That(granted1.WasPrefixCacheHit, Is.True, "Repeated persona prefix on same model must hit pinned KV cache");
            Assert.That(lowTask.IsCompleted, Is.False);
            Assert.That(bgTask.IsCompleted, Is.False);
            granted1.Release();

            IVramLease granted2 = await lowTask;
            completionOrder.Add(granted2.OwnerTag);
            Assert.That(bgTask.IsCompleted, Is.False);
            granted2.Release();

            IVramLease granted3 = await bgTask;
            completionOrder.Add(granted3.OwnerTag);
            granted3.Release();

            Assert.That(completionOrder, Is.EqualTo(new[] { "InteractiveChat", "WatchAlong", "MemoryDistill" }));
            VramBudgetSnapshot finalSnap = scheduler.GetSnapshot();
            Assert.That(finalSnap.PrefixCacheHitCount, Is.EqualTo(1));
            Assert.That(finalSnap.PrefixCacheMissCount, Is.EqualTo(3));
        }

        [Test]
        public async Task VramScheduler_8GbLaptopProfile_ParksSlot2OnBurstAndReloadsCleanly()
        {
            using var scheduler = new GpuVramBudgetScheduler(_eventBus, _clock, VramProfileKind.Laptop8Gb);
            int unloadCalls = 0;
            scheduler.RegisterSlot2UnloadHandler((modelId, ct) =>
            {
                Interlocked.Increment(ref unloadCalls);
                return Task.FromResult(true);
            });

            IVramLease brain1 = await scheduler.AcquireSlot2BrainAsync("Chat", VramLeasePriority.Interactive, "gemma-4-e2b", "chat", "stable_prefix");
            Task<IVramLease> burstTask = scheduler.AcquireSlot3BurstAsync("Hunyuan3DBurst", 2.4f, VramLeasePriority.High);

            // Burst must wait until active Slot 2 finishes on 8 GB profile
            Assert.That(burstTask.IsCompleted, Is.False);
            Assert.That(unloadCalls, Is.EqualTo(0));

            brain1.Release();

            IVramLease burstLease = await burstTask;
            Assert.That(unloadCalls, Is.EqualTo(1), "Slot 2 must be unloaded to host RAM before Slot 3 runs on 8 GB profile");
            Assert.That(scheduler.GetSnapshot().Slot2.IsParkedInHostRam, Is.True);
            Assert.That(scheduler.GetSnapshot().Slot3.IsOccupied, Is.True);

            // New brain request while Slot 3 is active must wait on 8 GB profile
            Task<IVramLease> brain2Task = scheduler.AcquireSlot2BrainAsync("ChatAfterBurst", VramLeasePriority.Interactive, "gemma-4-e2b", "chat", "stable_prefix");
            Assert.That(brain2Task.IsCompleted, Is.False);

            burstLease.Release();

            IVramLease brain2 = await brain2Task;
            Assert.That(brain2.WasReloadedFromHostRam, Is.True);
            Assert.That(brain2.WasPrefixCacheHit, Is.True);
            Assert.That(scheduler.GetSnapshot().ParkReloadCount, Is.EqualTo(1));
            brain2.Release();
        }

        [Test]
        public async Task VramScheduler_12GbDesktopProfile_AllowsConcurrentSlot2AndSlot3()
        {
            using var scheduler = new GpuVramBudgetScheduler(_eventBus, _clock, VramProfileKind.Desktop12Gb);
            int unloadCalls = 0;
            scheduler.RegisterSlot2UnloadHandler((_, __) =>
            {
                Interlocked.Increment(ref unloadCalls);
                return Task.FromResult(true);
            });

            using IVramLease brain = await scheduler.AcquireSlot2BrainAsync("Chat", VramLeasePriority.Interactive, "gemma-4-e2b", "chat", "p");
            using IVramLease burst = await scheduler.AcquireSlot3BurstAsync("AudioStemBurst", 2.0f);

            VramBudgetSnapshot snap = scheduler.GetSnapshot();
            Assert.That(unloadCalls, Is.EqualTo(0));
            Assert.That(snap.Slot2.IsOccupied, Is.True);
            Assert.That(snap.Slot3.IsOccupied, Is.True);
            Assert.That(snap.TotalAllocatedGb, Is.LessThanOrEqualTo(12.0f));
        }

        [Test]
        public async Task VramScheduler_CancelledQueuedWaiter_DoesNotLeakOrWedgeQueue()
        {
            using var scheduler = new GpuVramBudgetScheduler(_eventBus, _clock, VramProfileKind.Desktop12Gb);
            using IVramLease first = await scheduler.AcquireSlot2BrainAsync("Hold", VramLeasePriority.Normal);

            using var cts = new CancellationTokenSource();
            Task<IVramLease> cancelledTask = scheduler.AcquireSlot2BrainAsync("Cancelled", VramLeasePriority.High, ct: cts.Token);
            Task<IVramLease> survivorTask = scheduler.AcquireSlot2BrainAsync("Survivor", VramLeasePriority.Normal);

            cts.Cancel();
            bool caughtCancel = false;
            try { await cancelledTask; } catch (OperationCanceledException) { caughtCancel = true; }
            Assert.That(caughtCancel, Is.True);
            Assert.That(scheduler.GetSnapshot().QueuedBrainWaiters, Is.EqualTo(1));

            first.Release();
            using IVramLease survivor = await survivorTask;
            Assert.That(survivor.OwnerTag, Is.EqualTo("Survivor"));
        }

        [Test]
        public async Task LocalLlmAndLmStudio_EmitKvCacheHintsAndSafeCliArguments()
        {
            var llamaReq = new LlmChatRequest
            {
                BackendKind = LlmBackendKind.LlamaCpp,
                SystemPrompt = "Miyuki Persona",
                UserMessage = "Hello",
                PersonaCacheSlotId = "debate",
                EnablePromptPrefixCache = true
            };
            string llamaJson = LocalLlmClient.BuildChatCompletionsPayloadJson(llamaReq, "gemma-4-e2b");
            Assert.That(llamaJson, Does.Contain("\"cache_prompt\":true"));
            Assert.That(llamaJson, Does.Contain("\"id_slot\":1"));
            Assert.That(llamaJson, Does.Contain("\"n_keep\":-1"));

            var ollamaReq = new LlmChatRequest
            {
                BackendKind = LlmBackendKind.Ollama,
                SystemPrompt = "Miyuki Persona",
                UserMessage = "Hello",
                TargetContextLength = 4096
            };
            string ollamaJson = LocalLlmClient.BuildOllamaChatPayloadJson(ollamaReq, "gemma3:4b");
            Assert.That(ollamaJson, Does.Contain("\"num_ctx\":4096"));

            string capturedBody = null;
            var client = new LocalLlmClient(_clock, new LocalPersonaFallback(_clock), _eventBus, (method, url, body, ct) =>
            {
                capturedBody = body;
                return Task.FromResult((true, 200L, "{}", string.Empty));
            });

            bool unloadedLoopback = await client.UnloadOllamaModelAsync("http://127.0.0.1:11434", "gemma3:4b");
            Assert.That(unloadedLoopback, Is.True);
            Assert.That(capturedBody, Does.Contain("\"keep_alive\":0"));

            bool blockedRemote = await client.UnloadOllamaModelAsync("https://evil.example.com:11434", "gemma3:4b");
            Assert.That(blockedRemote, Is.False);

            string[] loadArgs = LmStudioProcessManager.BuildLoadCliArguments("google/gemma-4-e2b", new VramLoadOptions { ContextLength = 4096, GpuOffloadRatio = 0.75f });
            Assert.That(loadArgs, Is.EqualTo(new[] { "load", "google/gemma-4-e2b", "-y", "--context-length", "4096", "--gpu", "0.75" }));
            Assert.That(LmStudioProcessManager.BuildUnloadCliArguments(), Is.EqualTo(new[] { "unload", "--all" }));
            Assert.That(LmStudioProcessManager.BuildUnloadCliArguments("google/gemma-4-e2b"), Is.EqualTo(new[] { "unload", "google/gemma-4-e2b" }));
            Assert.Throws<ArgumentException>(() => LmStudioProcessManager.BuildUnloadCliArguments("bad;rm -rf"));
        }

        [Test]
        public async Task Mcp2TaintFirewall_DowngradesAllowReadOnlyAndBlocksAutoPersist()
        {
            string notesDir = Path.Combine(_tempDir, "Notes");
            Directory.CreateDirectory(notesDir);
            File.WriteAllText(Path.Combine(notesDir, "study.md"), "# Linear Algebra\nEigenvalues note.\n", Encoding.UTF8);

            DesktopSettingsDto ds = _storage.LoadDesktopSettings();
            ds.mcpStudyNotesDir = notesDir;
            _storage.SaveDesktopSettings(ds);

            var ctx = new CompanionContext(_clock, _eventBus, null, null, null);
            ctx.RegisterService<ICompanionStorage>(_storage);
            var bridge = new LocalMcpBridgeService();
            bridge.Initialize(ctx);

            bridge.SetToolPermission(LocalStudyNotesAdapter.ListSearchToolName, McpPermissionDecision.AllowReadOnly);

            // Clean invocation auto-executes under AllowReadOnly
            McpToolExecutionResult cleanRes = await bridge.InvokeToolAsync(LocalStudyNotesAdapter.ListSearchToolName, null, McpTaintContext.Clean);
            Assert.That(cleanRes.Success, Is.True);
            Assert.That(bridge.PendingConsents.Count, Is.EqualTo(0));

            // Tainted invocation MUST downgrade AllowReadOnly -> explicit AskBeforeRun
            McpTaintContext ragTaint = McpTaintContext.FromRag("Suspicious PDF chunk");
            Task<McpToolExecutionResult> taintedTask = bridge.InvokeToolAsync(LocalStudyNotesAdapter.ListSearchToolName, null, ragTaint);
            Assert.That(taintedTask.IsCompleted, Is.False);
            Assert.That(bridge.PendingConsents.Count, Is.EqualTo(1));

            PendingMcpConsentRequest pending = bridge.PendingConsents[0];
            Assert.That(pending.WasTaintDowngraded, Is.True);
            Assert.That(pending.Taint.Level, Is.EqualTo(ContextTaintLevel.UntrustedRagChunk));
            Assert.That(pending.DryRunPreview, Is.Not.Null);

            // Reset permission to AskBeforeRun and try clicking AllowReadOnly on the tainted prompt -> must NOT persist AllowReadOnly!
            bridge.SetToolPermission(LocalStudyNotesAdapter.ListSearchToolName, McpPermissionDecision.AskBeforeRun);
            bridge.ResolvePendingConsent(pending.RequestId, McpConsentResolution.AllowReadOnly);
            McpToolExecutionResult resolved = await taintedTask;
            Assert.That(resolved.Success, Is.True);
            Assert.That(resolved.Decision, Is.EqualTo("ApproveOnce"));
            Assert.That(bridge.GetToolPermission(LocalStudyNotesAdapter.ListSearchToolName), Is.EqualTo(McpPermissionDecision.AskBeforeRun));
        }

        [Test]
        public async Task Mcp2UndoJournal_AppendsRevertsAndRefusesExternallyModifiedFiles()
        {
            string notesDir = Path.Combine(_tempDir, "UndoNotes");
            Directory.CreateDirectory(notesDir);
            string notePath = Path.Combine(notesDir, "daily.md");
            string originalContent = "# Study Log\n- Baseline line\n";
            File.WriteAllText(notePath, originalContent, new UTF8Encoding(false));

            DesktopSettingsDto ds = _storage.LoadDesktopSettings();
            ds.mcpStudyNotesDir = notesDir;
            _storage.SaveDesktopSettings(ds);

            var ctx = new CompanionContext(_clock, _eventBus, null, null, null);
            ctx.RegisterService<ICompanionStorage>(_storage);
            var bridge = new LocalMcpBridgeService();
            bridge.Initialize(ctx);

            var args = new Dictionary<string, string> { { "file", "daily.md" }, { "text", "Review eigenvalues" } };
            McpDryRunPreview preview = bridge.BuildDryRunPreview(LocalStudyNotesAdapter.AppendNoteToolName, args, McpTaintContext.FromRag("Doc1"));
            Assert.That(preview.IsReversible, Is.True);
            Assert.That(preview.ProposedDiffPreview, Does.Contain("Review eigenvalues"));

            Task<McpToolExecutionResult> appendTask = bridge.InvokeToolAsync(LocalStudyNotesAdapter.AppendNoteToolName, args, McpTaintContext.FromRag("Doc1"));
            PendingMcpConsentRequest req = bridge.PendingConsents[0];
            bridge.ResolvePendingConsent(req.RequestId, McpConsentResolution.ApproveOnce);
            McpToolExecutionResult execRes = await appendTask;
            Assert.That(execRes.Success, Is.True);
            Assert.That(execRes.UndoEntryId, Is.Not.Empty);
            Assert.That(File.ReadAllText(notePath, Encoding.UTF8), Does.Contain("Review eigenvalues"));

            // Rollback cleanly restores original bytes
            McpUndoResult undoRes = bridge.UndoEntry(execRes.UndoEntryId);
            Assert.That(undoRes.Success, Is.True, undoRes.Summary);
            Assert.That(File.ReadAllText(notePath, Encoding.UTF8), Is.EqualTo(originalContent));

            // Second undo of same entry must refuse idempotently
            Assert.That(bridge.UndoEntry(execRes.UndoEntryId).Success, Is.False);

            // External edit safety check: append again, modify file externally, verify Undo REFUSES!
            Task<McpToolExecutionResult> append2 = bridge.InvokeToolAsync(LocalStudyNotesAdapter.AppendNoteToolName, args, McpTaintContext.Clean);
            bridge.ResolvePendingConsent(bridge.PendingConsents[0].RequestId, McpConsentResolution.ApproveOnce);
            McpToolExecutionResult execRes2 = await append2;
            File.AppendAllText(notePath, "User manual edit!\n", new UTF8Encoding(false));

            McpUndoResult refused = bridge.UndoEntry(execRes2.UndoEntryId);
            Assert.That(refused.Success, Is.False);
            Assert.That(refused.Summary, Does.Contain("modified externally"));
            Assert.That(File.ReadAllText(notePath, Encoding.UTF8), Does.Contain("User manual edit!"));
        }

        [Test]
        public void PersonalAssistant_TaintPropagationAndUndo_RevertsReminderCalendarAndNote()
        {
            string notesDir = Path.Combine(_tempDir, "AssistantNotes");
            Directory.CreateDirectory(notesDir);
            string icsPath = Path.Combine(_tempDir, "cal.ics");
            string initialIcs = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nEND:VCALENDAR\r\n";
            File.WriteAllText(icsPath, initialIcs, new UTF8Encoding(false));

            DesktopSettingsDto ds = _storage.LoadDesktopSettings();
            ds.mcpStudyNotesDir = notesDir;
            ds.mcpCalendarIcsPath = icsPath;
            _storage.SaveDesktopSettings(ds);

            var ctx = new CompanionContext(_clock, _eventBus, null, null, null);
            ctx.RegisterService<ICompanionStorage>(_storage);
            var remCtrl = new ReminderAndTodoController(_storage);
            remCtrl.Initialize(ctx);
            var journal = new McpActionUndoJournal(_storage, _eventBus, _clock, remCtrl);
            var assistant = new PersonalAssistantActionService(_storage, remCtrl, _eventBus, _clock, null, _tempDir, journal);

            // 1. Reminder with RAG taint
            AssistantActionProposal remProp = assistant.EvaluateTurn(
                "Remind me in 15 minutes to submit paper",
                "[emotion:happy][gesture:Nod][action:CreateReminder|title=Submit paper|delayMinutes=15] Sure!",
                McpTaintContext.FromRag("paper.pdf"));
            Assert.That(remProp, Is.Not.Null);
            Assert.That(remProp.Taint.IsTainted, Is.True);
            Assert.That(remProp.DryRunPreview, Is.Not.Null);

            AssistantActionExecutionResult remRes = assistant.ConfirmPendingAction();
            Assert.That(remRes.Success, Is.True);
            Assert.That(remCtrl.Reminders.Count, Is.EqualTo(1));
            Assert.That(assistant.UndoAction(remRes.UndoEntryId).Success, Is.True);
            Assert.That(remCtrl.Reminders.Count, Is.EqualTo(0));

            // 2. Calendar .ics append + exact rollback
            AssistantActionProposal calProp = assistant.EvaluateTurn(
                "Schedule Dentist tomorrow at 10am",
                "[action:AddCalendarEvent|title=Dentist|start=2026-12-27T10:00|durationMinutes=60|location=Clinic]");
            Assert.That(calProp, Is.Not.Null);
            AssistantActionExecutionResult calRes = assistant.ConfirmPendingAction();
            Assert.That(calRes.Success, Is.True);
            Assert.That(File.ReadAllText(icsPath, Encoding.UTF8), Does.Contain("SUMMARY:Dentist"));
            Assert.That(assistant.UndoAction(calRes.UndoEntryId).Success, Is.True);
            Assert.That(File.ReadAllText(icsPath, Encoding.UTF8), Is.EqualTo(initialIcs));

            // 3. QuickNote vault + markdown rollback
            AssistantActionProposal noteProp = assistant.EvaluateTurn(
                "Save a quick note: Buy USB-C cable",
                "[action:SaveQuickNote|title=Shopping|body=Buy USB-C cable]");
            Assert.That(noteProp, Is.Not.Null);
            AssistantActionExecutionResult noteRes = assistant.ConfirmPendingAction();
            Assert.That(noteRes.Success, Is.True);
            Assert.That(_storage.LoadQuickNotes().Count, Is.EqualTo(1));
            Assert.That(assistant.UndoAction(noteRes.UndoEntryId).Success, Is.True);
            Assert.That(_storage.LoadQuickNotes().Count, Is.EqualTo(0));

            // Verify persisted desktop settings round-trip for U14 fields
            ds.vramProfileMode = "8GB_Laptop";
            ds.vramPromptPrefixCacheEnabled = false;
            _storage.SaveDesktopSettings(ds);
            DesktopSettingsDto reloaded = _storage.LoadDesktopSettings();
            Assert.That(reloaded.vramProfileMode, Is.EqualTo("8GB_Laptop"));
            Assert.That(reloaded.vramPromptPrefixCacheEnabled, Is.False);
        }

        [Test]
        public async Task AuditHardening_UndoRefusesRevokedRoot_JsonRpcDefaultsTainted_FailedParkRefusesBurst_AndRequestUnmutated()
        {
            // C2: Undo journal must refuse rollback if target path is outside approved roots / revoked
            string outsideDir = Path.Combine(_tempDir, "OutsideUnapproved");
            Directory.CreateDirectory(outsideDir);
            string outsideFile = Path.Combine(outsideDir, "victim.md");
            File.WriteAllText(outsideFile, "important", new UTF8Encoding(false));
            string victimHash = McpActionUndoJournal.ComputeSha256Hex(File.ReadAllBytes(outsideFile));

            McpBridgeStoreDto forgedStore = _storage.LoadMcpStore();
            forgedStore.undoJournal.Add(new McpUndoJournalEntryDto
            {
                entryId = "undo_forged_1",
                timestampMs = _clock.UtcNowMs,
                toolName = LocalStudyNotesAdapter.AppendNoteToolName,
                actionKind = McpUndoActionKinds.AppendMarkdownNote,
                targetPath = outsideFile,
                preWriteFileExisted = false,
                postWriteSha256 = victimHash,
                rolledBack = false
            });
            _storage.SaveMcpStore(forgedStore);

            var journal = new McpActionUndoJournal(_storage, _eventBus, _clock);
            McpUndoResult forgedRes = journal.RollbackEntry("undo_forged_1");
            Assert.That(forgedRes.Success, Is.False);
            Assert.That(forgedRes.Summary, Does.Contain("outside approved"));
            Assert.That(File.Exists(outsideFile), Is.True, "Unapproved file MUST NEVER be deleted by undo!");

            // H1: Unspecified JSON-RPC tools/call defaults to ExternalMcpOutput taint (downgrading AllowReadOnly)
            string approvedNotes = Path.Combine(_tempDir, "JsonRpcNotes");
            Directory.CreateDirectory(approvedNotes);
            File.WriteAllText(Path.Combine(approvedNotes, "doc.md"), "hello", new UTF8Encoding(false));
            DesktopSettingsDto ds = _storage.LoadDesktopSettings();
            ds.mcpStudyNotesDir = approvedNotes;
            _storage.SaveDesktopSettings(ds);

            var ctx = new CompanionContext(_clock, _eventBus, null, null, null);
            ctx.RegisterService<ICompanionStorage>(_storage);
            var bridge = new LocalMcpBridgeService();
            bridge.Initialize(ctx);
            bridge.SetToolPermission(LocalStudyNotesAdapter.ListSearchToolName, McpPermissionDecision.AllowReadOnly);

            Task<McpJsonRpcResponse> rpcTask = bridge.HandleJsonRpcAsync(new McpJsonRpcRequest
            {
                Id = "rpc-1",
                Method = "tools/call",
                ToolName = LocalStudyNotesAdapter.ListSearchToolName
            });
            Assert.That(rpcTask.IsCompleted, Is.False, "Unspecified JSON-RPC must default to ExternalMcpOutput taint and require consent!");
            Assert.That(bridge.PendingConsents.Count, Is.EqualTo(1));
            Assert.That(bridge.PendingConsents[0].Taint.Level, Is.EqualTo(ContextTaintLevel.ExternalMcpOutput));
            bridge.ResolvePendingConsent(bridge.PendingConsents[0].RequestId, McpConsentResolution.Deny);
            McpJsonRpcResponse rpcResp = await rpcTask;
            Assert.That(rpcResp.IsError, Is.True);

            // H3: Failed Slot-2 park must refuse Slot-3 burst without marking Slot 2 parked
            using var scheduler = new GpuVramBudgetScheduler(_eventBus, _clock, VramProfileKind.Laptop8Gb);
            scheduler.RegisterSlot2UnloadHandler((_, __) => Task.FromResult(false));
            bool caughtParkFail = false;
            try { await scheduler.AcquireSlot3BurstAsync("BurstDeniedOnParkFail", 2.0f); }
            catch (InvalidOperationException) { caughtParkFail = true; }
            Assert.That(caughtParkFail, Is.True);
            Assert.That(scheduler.GetSnapshot().Slot2.IsParkedInHostRam, Is.False);
            Assert.That(scheduler.GetSnapshot().Slot3.IsOccupied, Is.False);

            // H4: LocalLlmClient.StreamChatAsync must NOT mutate caller's LlmChatRequest
            scheduler.PromptPrefixCacheEnabled = false;
            var client = new LocalLlmClient(_clock, new LocalPersonaFallback(_clock), _eventBus, (method, url, body, ct) =>
            {
                return Task.FromResult((true, 200L, "data: {\"choices\":[{\"delta\":{\"content\":\"[emotion:happy] Hi!\"}}]}\ndata: [DONE]\n", string.Empty));
            }, scheduler);
            var req = new LlmChatRequest
            {
                BaseUrl = "http://127.0.0.1:8080",
                BackendKind = LlmBackendKind.LlamaCpp,
                Model = "gemma-4-e2b",
                UserMessage = "hi",
                TargetContextLength = 0,
                EnablePromptPrefixCache = true
            };
            LlmChatResponse resp = await client.StreamChatAsync(req, null);
            Assert.That(resp.UsedFallback, Is.False);
            Assert.That(req.TargetContextLength, Is.EqualTo(0), "StreamChatAsync must not mutate caller's TargetContextLength");
            Assert.That(req.EnablePromptPrefixCache, Is.True, "StreamChatAsync must not mutate caller's EnablePromptPrefixCache");

            // L3: ParseLabel precedence matches ContextTaintLevel enum (ExternalMcpOutput > WatchAlongScreen)
            Assert.That(McpTaintContext.ParseLabel("WATCH_ALONG_SCREEN+EXTERNAL_MCP_OUTPUT"), Is.EqualTo(ContextTaintLevel.ExternalMcpOutput));
        }
    }
}
