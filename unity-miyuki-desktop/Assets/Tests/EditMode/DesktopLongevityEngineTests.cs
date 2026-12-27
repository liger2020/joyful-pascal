using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;
using Is = NUnit.Framework.Is;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    public class DesktopLongevityEngineTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1_760_000_000_000L;
            public float RealtimeSinceStartup { get; set; } = 100f;
            public DateTime UtcNow => DateTimeOffset.FromUnixTimeMilliseconds(UtcNowMs).UtcDateTime;
            public DateTime LocalNow => UtcNow.ToLocalTime();
        }

        private sealed class FakeLongevityWindowAdapter : IWindowNativeAdapter, IWin32LongevityProbe
        {
            public bool FullscreenActive { get; set; }
            public bool HasSystemIdle { get; set; } = true;
            public double SystemIdleSeconds { get; set; }
            public bool OnAcPower { get; set; } = true;
            public int BatteryPercent { get; set; } = 100;
            public float RamLoadPercent { get; set; } = 42f;
            public ulong AvailableRamMb { get; set; } = 16384UL;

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
            public Vector2Int GetCursorScreenPos() => Vector2Int.zero;
            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) { cx = cy = cw = ch = 0; return false; }
            public bool IsFullscreenAppActive() => FullscreenActive;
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

            public bool TryGetSystemIdleSeconds(out double idleSeconds)
            {
                idleSeconds = SystemIdleSeconds;
                return HasSystemIdle;
            }

            public bool TryGetPowerStatus(out bool onAcPower, out int batteryPercent)
            {
                onAcPower = OnAcPower;
                batteryPercent = BatteryPercent;
                return true;
            }

            public bool TryGetMemoryStatus(out float memoryLoadPercent, out ulong availablePhysicalMb)
            {
                memoryLoadPercent = RamLoadPercent;
                availablePhysicalMb = AvailableRamMb;
                return true;
            }
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiF8Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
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
        public void GoldenVectors_KvQuantPowerTiersAndHibernationRules_MatchSpecExactly()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string goldenPath = Path.Combine(repoRoot, "tests", "golden", "f8_longevity_engine_vectors.json");
            Assert.That(File.Exists(goldenPath), Is.True, $"Missing golden vector file: {goldenPath}");

            string rawJson = File.ReadAllText(goldenPath);
            Assert.That(MiniJson.TryDeserialize(rawJson, out object parsed, out _), Is.True);
            var root = parsed as Dictionary<string, object>;
            Assert.That(root, Is.Not.Null);

            var kvList = root["kvQuantProfiles"] as List<object>;
            Assert.That(kvList.Count, Is.EqualTo(5));
            for (int i = 0; i < kvList.Count; i++)
            {
                var row = (Dictionary<string, object>)kvList[i];
                KvCacheQuantMode mode = LongevityProfileCatalog.ParseKvQuantMode((string)row["mode"]);
                KvQuantProfileSpec spec = LongevityProfileCatalog.GetKvQuantSpec(mode);
                Assert.That(spec.KvQuantToken, Is.EqualTo((string)row["kvQuant"]));
                Assert.That(spec.ContextScale, Is.EqualTo(Convert.ToSingle(row["contextScale"])).Within(0.001f));
                Assert.That(spec.KeepAliveSeconds, Is.EqualTo(Convert.ToInt32(row["keepAliveSeconds"])));
                Assert.That(spec.FlashAttention, Is.EqualTo(Convert.ToBoolean(row["flashAttention"])));
                Assert.That(spec.MaxTokensCap, Is.EqualTo(Convert.ToInt32(row["maxTokensCap"])));
                Assert.That(spec.PreferBitNet158, Is.EqualTo(Convert.ToBoolean(row["preferBitNet158"])));
            }

            var tierList = root["desktopPowerTiers"] as List<object>;
            Assert.That(tierList.Count, Is.EqualTo(5));
            for (int i = 0; i < tierList.Count; i++)
            {
                var row = (Dictionary<string, object>)tierList[i];
                LongevityPowerTier tier = LongevityProfileCatalog.ParsePowerTier((string)row["tier"]);
                LongevityPowerTierSpec spec = LongevityProfileCatalog.GetPowerTierSpec(tier);
                Assert.That(spec.RenderScale, Is.EqualTo(Convert.ToSingle(row["renderScale"])).Within(0.001f));
                Assert.That(spec.SplatDensityScale, Is.EqualTo(Convert.ToSingle(row["splatDensityScale"])).Within(0.001f));
                Assert.That(spec.SpringBoneTickInterval, Is.EqualTo(Convert.ToInt32(row["springBoneTickInterval"])));
                Assert.That(spec.TargetFps, Is.EqualTo(Convert.ToInt32(row["targetFps"])));
                Assert.That(spec.RenderFrameInterval, Is.EqualTo(Convert.ToInt32(row["renderFrameInterval"])));
                Assert.That(spec.SplatsPaused, Is.EqualTo(Convert.ToBoolean(row["splatsPaused"])));
            }

            var hibList = root["coldHibernationVectors"] as List<object>;
            Assert.That(hibList.Count, Is.EqualTo(4));
            for (int i = 0; i < hibList.Count; i++)
            {
                var row = (Dictionary<string, object>)hibList[i];
                var (shouldHib, reason) = LongevityProfileCatalog.EvaluateColdHibernationTrigger(
                    Convert.ToBoolean(row["longevityEnabled"]),
                    Convert.ToBoolean(row["hibernateOnFullscreenGame"]),
                    Convert.ToBoolean(row["fullscreenAppActive"]),
                    Convert.ToDouble(row["idleMinutes"]),
                    Convert.ToInt32(row["idleThresholdMinutes"]),
                    Convert.ToBoolean(row["isInteractiveBusy"]));
                Assert.That(shouldHib, Is.EqualTo(Convert.ToBoolean(row["expectHibernate"])), (string)row["id"]);
                Assert.That(reason.ToString(), Is.EqualTo((string)row["expectReason"]), (string)row["id"]);
            }
        }

        [Test]
        public void LongevityService_FullscreenGameTriggersZeroVramHibernate_AndRestoresCleanlyOnExitAndDispose()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var window = new FakeLongevityWindowAdapter();
            var repo = new DesktopStateRepository(_tempDir, clock: clock, eventBus: bus);
            var scheduler = new GpuVramBudgetScheduler(bus, clock, VramProfileKind.Desktop12Gb, 12288);
            int unloadCalls = 0;
            scheduler.RegisterSlot2UnloadHandler((modelId, ct) =>
            {
                unloadCalls++;
                return Task.FromResult(true);
            });

            // Warm Slot 2 so we verify unload is genuinely triggered
            using (IVramLease lease = scheduler.AcquireSlot2BrainAsync("Chat", VramLeasePriority.Interactive, "gemma-4-e2b", "chat", "pfx").GetAwaiter().GetResult())
            {
                Assert.That(lease, Is.Not.Null);
            }

            float lastRenderScale = 1.0f;
            float lastSplatDensity = 1.0f;
            bool lastSplatsPaused = false;
            int lastSpringInterval = 1;
            int lastFps = 60;
            int lastFrameInterval = 1;
            bool restoredOnDispose = false;
            bool isBusy = false;

            var svc = new MiyukiLongevityService(scheduler, window, repo, llmProvider: null, bus, clock);
            svc.BindRuntimeHooks(
                isInteractiveBusy: () => isBusy,
                applyRenderScale: s => lastRenderScale = s,
                applySplatGovernor: (d, p) => { lastSplatDensity = d; lastSplatsPaused = p; },
                applySpringBoneTickInterval: iv => lastSpringInterval = iv,
                applyFramePacing: (fps, fi) => { lastFps = fps; lastFrameInterval = fi; },
                restoreRenderScaleOnDispose: () => { restoredOnDispose = true; lastRenderScale = 1.0f; });

            var ds = new DesktopSettingsDto
            {
                longevityModeEnabled = true,
                longevityPowerTier = "Balanced",
                coldHibernateOnFullscreenGame = true,
                coldHibernateIdleMinutes = 15,
                survivalKvQuantMode = "Q4_0",
                dynamicRenderScaleEnabled = true,
                springBoneThrottleEnabled = true,
                storageWriteCoalesceMs = 2500
            };
            svc.ApplySettings(ds);
            Assert.That(lastRenderScale, Is.EqualTo(0.90f).Within(0.001f));
            Assert.That(lastSplatDensity, Is.EqualTo(0.80f).Within(0.001f));
            Assert.That(lastSplatsPaused, Is.False);

            // Busy interaction must prevent fullscreen auto-hibernation
            isBusy = true;
            window.FullscreenActive = true;
            svc.PollHardwareAndEvaluateLifecycle();
            Assert.That(svc.IsColdHibernated, Is.False);
            Assert.That(unloadCalls, Is.EqualTo(0));

            // Clear busy -> fullscreen triggers Zero-VRAM Cold Hibernation
            isBusy = false;
            svc.PollHardwareAndEvaluateLifecycle();
            Assert.That(svc.IsColdHibernated, Is.True);
            Assert.That(svc.HibernationReason, Is.EqualTo(ColdHibernationReason.FullscreenGame));
            Assert.That(unloadCalls, Is.EqualTo(1));
            Assert.That(lastSplatsPaused, Is.True);
            Assert.That(lastFrameInterval, Is.EqualTo(10));
            Assert.That(lastSpringInterval, Is.EqualTo(4));

            // Exit fullscreen -> automatic wake restores Balanced tier
            window.FullscreenActive = false;
            svc.PollHardwareAndEvaluateLifecycle();
            Assert.That(svc.IsColdHibernated, Is.False);
            Assert.That(lastSplatsPaused, Is.False);
            Assert.That(lastFrameInterval, Is.EqualTo(1));
            Assert.That(lastRenderScale, Is.EqualTo(0.90f).Within(0.001f));

            // Battery power automatically steps down Balanced -> EcoBattery (45 FPS, 30Hz SpringBone)
            window.OnAcPower = false;
            window.BatteryPercent = 54;
            svc.PollHardwareAndEvaluateLifecycle();
            Assert.That(svc.ActiveTier, Is.EqualTo(LongevityPowerTier.EcoBattery));
            Assert.That(lastFps, Is.EqualTo(45));
            Assert.That(lastSpringInterval, Is.EqualTo(2));

            // Dispose MUST restore original URP render scale and reset coalescing
            svc.Dispose();
            Assert.That(restoredOnDispose, Is.True);
            Assert.That(lastRenderScale, Is.EqualTo(1.0f).Within(0.001f));
            Assert.That(lastFrameInterval, Is.EqualTo(1));
            Assert.That(repo.WriteCoalesceWindowMs, Is.EqualTo(0));
            scheduler.Dispose();
        }

        [Test]
        public void SurvivalKvQuant_CliArgsAndLlmPayloads_AreSafeAndBackwardCompatible()
        {
            // Auto/default preserves exact legacy LM Studio args and Ollama "5m" keep_alive
            string[] defaultArgs = LmStudioProcessManager.BuildLoadCliArguments(
                "google/gemma-4-e2b",
                new VramLoadOptions { ContextLength = 8192 });
            Assert.That(defaultArgs, Is.EqualTo(new[] { "load", "google/gemma-4-e2b", "-y", "--context-length", "8192" }));

            string[] ternaryArgs = LmStudioProcessManager.BuildLoadCliArguments(
                "google/gemma-4-e2b",
                new VramLoadOptions { ContextLength = 8192, KvQuantMode = KvCacheQuantMode.Ternary158, KeepAliveSeconds = 120 });
            Assert.That(ternaryArgs, Is.EqualTo(new[] { "load", "google/gemma-4-e2b", "-y", "--context-length", "4096", "--ttl", "120" }));

            string[] llamaArgs = LmStudioProcessManager.BuildLlamaCppSurvivalArgs(
                new VramLoadOptions { ContextLength = 4096, KvQuantMode = KvCacheQuantMode.Q4_0 });
            Assert.That(llamaArgs, Is.EqualTo(new[] { "-c", "3072", "--cache-type-k", "q4_0", "--cache-type-v", "q4_0", "-fa" }));

            var req = new LlmChatRequest { UserMessage = "Hello", MaxTokens = 1024, TargetContextLength = 4096 };
            string ollamaDefault = LocalLlmClient.BuildOllamaChatPayloadJson(req, "llama3.2", targetContextLengthOverride: null);
            Assert.That(ollamaDefault, Does.Contain("\"keep_alive\":\"5m\""));
            Assert.That(ollamaDefault, Does.Contain("\"num_predict\":1024"));

            string ollamaTernary = LocalLlmClient.BuildOllamaChatPayloadJson(req, "llama3.2", targetContextLengthOverride: null, KvCacheQuantMode.Ternary158, keepAliveSecondsOverride: 120);
            Assert.That(ollamaTernary, Does.Contain("\"keep_alive\":\"120s\""));
            Assert.That(ollamaTernary, Does.Contain("\"num_predict\":512"));
            Assert.That(ollamaTernary, Does.Contain("\"num_ctx\":2048"));

            string openAiTernary = LocalLlmClient.BuildChatCompletionsPayloadJson(req, "gemma", null, KvCacheQuantMode.Ternary158);
            Assert.That(openAiTernary, Does.Contain("\"max_tokens\":512"));
        }

        [Test]
        public void DesktopStateRepository_WriteCoalescing_DeduplicatesDiskWritesReadsFreshAndNeverOverwritesBackup()
        {
            var clock = new FakeClock { UtcNowMs = 1_760_000_000_000L };
            var repo = new DesktopStateRepository(_tempDir, clock: clock);
            repo.WriteCoalesceWindowMs = 2500;

            // Rapidly mutate DesktopSettings 4 times inside 1 window
            for (int i = 1; i <= 4; i++)
            {
                DesktopSettingsDto ds = repo.LoadDesktopSettings();
                ds.pomodoroWorkMinutes = 20 + i;
                repo.SaveDesktopSettings(ds);
                clock.UtcNowMs += 100;
            }

            Assert.That(repo.PendingWriteCount, Is.EqualTo(1));
            Assert.That(repo.TotalWritesAvoided, Is.EqualTo(3));
            // Reads MUST see latest un-flushed value immediately
            Assert.That(repo.LoadDesktopSettings().pomodoroWorkMinutes, Is.EqualTo(24));
            // File not flushed to disk yet until window elapses
            string settingsPath = Path.Combine(_tempDir, DesktopStateRepository.DesktopSettingsFileName);
            Assert.That(File.Exists(settingsPath), Is.False);

            // Advance past coalesce window -> non-forced flush commits atomically
            clock.UtcNowMs += 3000;
            int flushed = repo.FlushPendingWrites(forceAll: false);
            Assert.That(flushed, Is.EqualTo(1));
            Assert.That(repo.PendingWriteCount, Is.EqualTo(0));
            Assert.That(repo.TotalCoalescedFlushes, Is.EqualTo(1));
            Assert.That(File.Exists(settingsPath), Is.True);

            // Queue another dirty write, then apply a backup bundle -> pending stale write MUST be cleared
            DesktopSettingsDto stale = repo.LoadDesktopSettings();
            stale.pomodoroWorkMinutes = 55;
            repo.SaveDesktopSettings(stale);
            Assert.That(repo.PendingWriteCount, Is.EqualTo(1));

            var incomingBundle = new CompanionBackupBundleDto
            {
                schemaVersion = 2,
                desktopSettings = new DesktopSettingsDto { pomodoroWorkMinutes = 30 }
            };
            repo.ApplyBackupBundle(incomingBundle, publishEvents: false, resetMcpReadOnlyGrants: true);
            Assert.That(repo.PendingWriteCount, Is.EqualTo(0));
            Assert.That(repo.LoadDesktopSettings().pomodoroWorkMinutes, Is.EqualTo(30));

            // Critical MCP store MUST bypass coalescing and write to disk immediately
            repo.SaveMcpStore(new McpBridgeStoreDto());
            Assert.That(File.Exists(Path.Combine(_tempDir, DesktopStateRepository.McpBridgeFileName)), Is.True);
        }

        [Test]
        public void DesktopSettings_LongevityFields_SanitizeAndRoundTripSafely()
        {
            var dirty = new DesktopSettingsDto
            {
                longevityModeEnabled = true,
                longevityPowerTier = "ColdHibernated", // must never persist ColdHibernated as preferred tier
                coldHibernateIdleMinutes = 9999,
                survivalKvQuantMode = "1.58bit",
                storageWriteCoalesceMs = 999_999
            };
            DesktopSettingsDto clean = CompanionBackupSerializer.SanitizeDesktopSettings(dirty);
            Assert.That(clean.longevityPowerTier, Is.EqualTo("Balanced"));
            Assert.That(clean.coldHibernateIdleMinutes, Is.EqualTo(LongevityProfileCatalog.MaxIdleHibernateMinutes));
            Assert.That(clean.survivalKvQuantMode, Is.EqualTo("Ternary158"));
            Assert.That(clean.storageWriteCoalesceMs, Is.EqualTo(LongevityProfileCatalog.MaxCoalesceWindowMs));
            Assert.That(clean.Clone().survivalKvQuantMode, Is.EqualTo("Ternary158"));

            // Full JSON backup export/import round-trip MUST preserve all 8 F8 settings
            var repo = new DesktopStateRepository(_tempDir);
            DesktopSettingsDto saved = new DesktopSettingsDto
            {
                longevityModeEnabled = true,
                longevityPowerTier = "EcoBattery",
                coldHibernateOnFullscreenGame = false,
                coldHibernateIdleMinutes = 42,
                survivalKvQuantMode = "Ternary158",
                dynamicRenderScaleEnabled = false,
                springBoneThrottleEnabled = false,
                storageWriteCoalesceMs = 4500
            };
            repo.SaveDesktopSettings(saved);
            string json = CompanionBackupSerializer.ExportJson(repo.ExportBackupBundle());
            Assert.That(CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto parsed, out string importErr), Is.True, importErr);
            Assert.That(parsed.desktopSettings.longevityModeEnabled, Is.True);
            Assert.That(parsed.desktopSettings.longevityPowerTier, Is.EqualTo("EcoBattery"));
            Assert.That(parsed.desktopSettings.coldHibernateOnFullscreenGame, Is.False);
            Assert.That(parsed.desktopSettings.coldHibernateIdleMinutes, Is.EqualTo(42));
            Assert.That(parsed.desktopSettings.survivalKvQuantMode, Is.EqualTo("Ternary158"));
            Assert.That(parsed.desktopSettings.dynamicRenderScaleEnabled, Is.False);
            Assert.That(parsed.desktopSettings.springBoneThrottleEnabled, Is.False);
            Assert.That(parsed.desktopSettings.storageWriteCoalesceMs, Is.EqualTo(4500));
        }

        [Test]
        public void CriticFixes_NoDoubleContextScaling_VramProfileEvent_AndNonStarvingCoalesce()
        {
            var clock = new FakeClock { UtcNowMs = 1_760_000_000_000L };
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, clock: clock);
            var window = new FakeLongevityWindowAdapter();
            var scheduler = new GpuVramBudgetScheduler(bus, clock, VramProfileKind.Desktop12Gb, detectedSystemVramMb: 12288);
            var svc = new MiyukiLongevityService(scheduler, window, repo, null, bus, clock);

            svc.ApplySettings(new DesktopSettingsDto
            {
                longevityModeEnabled = true,
                longevityPowerTier = "Balanced",
                survivalKvQuantMode = "Ternary158"
            });

            // Finding #1: BuildActiveVramLoadOptions keeps base context unscaled so CLI scales once (8192 * 0.5 = 4096, NOT 2048)
            VramLoadOptions opts = svc.BuildActiveVramLoadOptions();
            Assert.That(opts.ContextLength, Is.EqualTo(8192));
            string[] cliArgs = LmStudioProcessManager.BuildLoadCliArguments("google/gemma-4-e2b", opts);
            Assert.That(cliArgs, Is.EqualTo(new[] { "load", "google/gemma-4-e2b", "-y", "--context-length", "4096", "--ttl", "120" }));

            // Finding #2: Switching VRAM profile to 6GB_Longevity via scheduler event immediately enforces Survival6Gb
            Assert.That(svc.ActiveTier, Is.EqualTo(LongevityPowerTier.Balanced));
            scheduler.ConfigureProfile(VramProfileKind.Longevity6Gb);
            Assert.That(svc.ActiveTier, Is.EqualTo(LongevityPowerTier.Survival6Gb));

            // Finding #6: Continuous writes within coalesce window MUST NOT starve flush (uses FirstEnqueuedAtMs)
            repo.WriteCoalesceWindowMs = 2000;
            for (int i = 0; i < 5; i++)
            {
                DesktopSettingsDto ds = repo.LoadDesktopSettings();
                ds.pomodoroWorkMinutes = 25 + i;
                repo.SaveDesktopSettings(ds);
                clock.UtcNowMs += 500;
            }
            // Total elapsed since first enqueue is 2500ms (>= 2000ms) even though last write was 500ms ago
            Assert.That(repo.FlushPendingWrites(forceAll: false), Is.EqualTo(1));

            // Backward wall-clock skew MUST still flush safely rather than stalling indefinitely
            DesktopSettingsDto skew = repo.LoadDesktopSettings();
            skew.pomodoroWorkMinutes = 33;
            repo.SaveDesktopSettings(skew);
            clock.UtcNowMs -= 60_000;
            Assert.That(repo.FlushPendingWrites(forceAll: false), Is.EqualTo(1));

            svc.Dispose();
            scheduler.Dispose();
        }

        [Test]
        public void CriticFixes_WakeCancelsInFlightUnload_AndSlot2BusyAbortsAutoHibernation()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, clock: clock);
            var window = new FakeLongevityWindowAdapter();

            // Case A: Slot-2 lease active -> UnloadSlot2BrainAsync returns false -> auto-hibernation aborts cleanly
            var busyScheduler = new GpuVramBudgetScheduler(bus, clock, VramProfileKind.Desktop12Gb, detectedSystemVramMb: 12288);
            IVramLease activeLease = busyScheduler.AcquireSlot2BrainAsync("Chat", VramLeasePriority.Interactive, "gemma-4-e2b", "chat", "pfx").GetAwaiter().GetResult();
            var busySvc = new MiyukiLongevityService(busyScheduler, window, repo, null, bus, clock);
            busySvc.ApplySettings(new DesktopSettingsDto { longevityModeEnabled = true });

            bool autoResult = busySvc.EnterColdHibernationAsync(ColdHibernationReason.IdleTimeout).GetAwaiter().GetResult();
            Assert.That(autoResult, Is.False);
            Assert.That(busySvc.IsColdHibernated, Is.False);
            Assert.That(busySvc.ActiveTier, Is.Not.EqualTo(LongevityPowerTier.ColdHibernated));
            activeLease.Dispose();
            busySvc.Dispose();
            busyScheduler.Dispose();

            // Case B: Wake mid-unload cancels the unload token and allows immediate subsequent re-hibernation
            var unloadStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool unloadCancelled = false;
            var slowScheduler = new GpuVramBudgetScheduler(bus, clock, VramProfileKind.Desktop12Gb, detectedSystemVramMb: 12288);
            slowScheduler.RegisterSlot2UnloadHandler(async (_, ct) =>
            {
                unloadStarted.TrySetResult(true);
                try
                {
                    await Task.Delay(5000, ct).ConfigureAwait(false);
                    return true;
                }
                catch (OperationCanceledException)
                {
                    unloadCancelled = true;
                    throw;
                }
            });
            using (IVramLease warmLease = slowScheduler.AcquireSlot2BrainAsync("Chat", VramLeasePriority.Interactive, "gemma-4-e2b", "chat", "pfx").GetAwaiter().GetResult())
            {
                Assert.That(warmLease, Is.Not.Null);
            }
            var svc = new MiyukiLongevityService(slowScheduler, window, repo, null, bus, clock);
            svc.ApplySettings(new DesktopSettingsDto { longevityModeEnabled = true });

            // Invoke on thread pool so awaiting inside EnterColdHibernationAsync does not deadlock Unity's main-thread SyncContext during .Wait()
            Task<bool> hibTask = Task.Run(() => svc.EnterColdHibernationAsync(ColdHibernationReason.Manual));
            Assert.That(unloadStarted.Task.Wait(1500), Is.True);
            svc.WakeFromColdHibernation("Mid-unload user wake");
            Assert.That(svc.IsColdHibernated, Is.False);
            Assert.That(hibTask.Wait(1500), Is.True);
            Assert.That(hibTask.Result, Is.False);
            Assert.That(unloadCancelled, Is.True);

            svc.Dispose();
            slowScheduler.Dispose();
        }
    }
}
