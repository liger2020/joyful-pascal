using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopArchitectureHardeningTests
    {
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
            public string ActiveVoiceName => "Stub";
            public void Speak(string text, float rate, float volume) { }
            public void Stop() { }
            public void Dispose() { }
        }

        private sealed class UnregisteredStubModule : ICompanionModule
        {
            public string ModuleId => "UnregisteredStub";
            public void Initialize(CompanionContext context) { }
            public void Tick(float dt) { }
            public void Shutdown() { }
        }

        private string _tempDir;
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiHardening_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;

            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) UnityEngine.Object.DestroyImmediate(_created[i]);
            }
            _created.Clear();

            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        [Test]
        public void DesktopCompanionApp_UnifiedModuleRegistry_Contains15UniqueModulesWithUiLastAndGetModuleResolves()
        {
            DesktopCompanionApp.AutoInitializeOnAwake = false;
            DesktopCompanionApp.StorageRootOverrideForTests = _tempDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = new FakeWindowAdapter();
            DesktopCompanionApp.VoiceProviderOverrideForTests = new FakeVoiceProvider();

            var appGo = new GameObject("TestApp_H1");
            _created.Add(appGo);
            var app = appGo.AddComponent<DesktopCompanionApp>();
            app.InitializeApp();

            try
            {
                Assert.That(app.IsInitialized, Is.True);
                Assert.That(app.Modules.Count, Is.EqualTo(15));

                var seenIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < app.Modules.Count; i++)
                {
                    ICompanionModule mod = app.Modules[i];
                    Assert.That(mod, Is.Not.Null, $"Module at index {i} must not be null.");
                    Assert.That(string.IsNullOrWhiteSpace(mod.ModuleId), Is.False, $"Module at index {i} must have a non-empty ModuleId.");
                    Assert.That(seenIds.Add(mod.ModuleId), Is.True, $"Duplicate ModuleId '{mod.ModuleId}' detected.");
                }

                // CompanionUi must be registered LAST so it initializes after all services and shuts down first.
                Assert.That(app.Modules[app.Modules.Count - 1], Is.SameAs(app.CompanionUi));

                // GetModule<T>() must resolve core and former extension modules identically.
                Assert.That(app.GetModule<DesktopWindowController>(), Is.SameAs(app.WindowController));
                Assert.That(app.GetModule<DesktopVoiceManager>(), Is.SameAs(app.VoiceManager));
                Assert.That(app.GetModule<LocalVoiceSidecarManager>(), Is.SameAs(app.VoiceSidecarManager));
                Assert.That(app.GetModule<DesktopPushToTalkController>(), Is.SameAs(app.PushToTalkController));
                Assert.That(app.GetModule<MiyukiSoundscapeMixer>(), Is.SameAs(app.SoundscapeMixer));
                Assert.That(app.GetModule<DesktopCursorAndTouchController>(), Is.SameAs(app.CursorController));
                Assert.That(app.GetModule<IdleAutonomyController>(), Is.SameAs(app.AutonomyController));
                Assert.That(app.GetModule<PomodoroFocusController>(), Is.SameAs(app.PomodoroController));
                Assert.That(app.GetModule<ReminderAndTodoController>(), Is.SameAs(app.ReminderController));
                Assert.That(app.GetModule<MiyukiStoryController>(), Is.SameAs(app.StoryController));
                Assert.That(app.GetModule<MemoryDistillationService>(), Is.SameAs(app.MemoryDistillationService));
                Assert.That(app.GetModule<LocalMcpBridgeService>(), Is.SameAs(app.McpBridgeService));
                Assert.That(app.GetModule<LanQrSyncService>(), Is.SameAs(app.LanQrSyncService));
                Assert.That(app.GetModule<TextToDanceService>(), Is.SameAs(app.TextToDanceService));
                Assert.That(app.GetModule<DesktopCompanionUi>(), Is.SameAs(app.CompanionUi));
                Assert.That(app.GetModule<UnregisteredStubModule>(), Is.Null);
            }
            finally
            {
                app.ShutdownApp();
            }

            Assert.That(app.Modules.Count, Is.EqualTo(0));
            Assert.That(app.GetModule<DesktopCompanionUi>(), Is.Null);
        }

        private sealed class RecordingSyncContext : SynchronizationContext
        {
            private readonly System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback cb, object state)> _queue =
                new System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback cb, object state)>();

            public int PostCount { get; private set; }

            public override void Post(SendOrPostCallback d, object state)
            {
                PostCount++;
                _queue.Enqueue((d, state));
            }

            public void Drain()
            {
                while (_queue.TryDequeue(out var item))
                {
                    item.cb(item.state);
                }
            }
        }

        [Test]
        public void SafeFireAndForget_InvokesOnErrorOnFaultedTask_SwallowsCancellation_AndWorksWithoutSyncContext()
        {
            // 1. Null task is a safe no-op
            Task nullTask = null;
            Assert.DoesNotThrow(() => nullTask.SafeFireAndForget("NullOp"));

            // 2. Already-faulted task invokes onError synchronously with unwrapped exception
            Exception syncCaught = null;
            Task faultedSync = Task.FromException(new InvalidOperationException("sync boom"));
            faultedSync.SafeFireAndForget("SyncFault", ex => syncCaught = ex);
            Assert.That(syncCaught, Is.TypeOf<InvalidOperationException>());
            Assert.That(syncCaught.Message, Is.EqualTo("sync boom"));

            // 3. Canceled task (Task.FromCanceled & OperationCanceledException) does not invoke onError
            bool cancelInvoked = false;
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                Task.FromCanceled(cts.Token).SafeFireAndForget("CanceledToken", _ => cancelInvoked = true);
            }
            Task.FromException(new OperationCanceledException()).SafeFireAndForget("CanceledEx", _ => cancelInvoked = true);
            Assert.That(cancelInvoked, Is.False);

            // 4. Headless context (SynchronizationContext.Current == null -> TaskScheduler.Default)
            //    and captured SynchronizationContext dispatch when non-null.
            SynchronizationContext previousContext = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(null);

                var tcsFault = new TaskCompletionSource<bool>();
                Exception headlessCaught = null;
                tcsFault.Task.SafeFireAndForget("HeadlessFault", ex => headlessCaught = ex);
                tcsFault.SetException(new IOException("headless failure"));
                Assert.That(headlessCaught, Is.TypeOf<IOException>());
                Assert.That(headlessCaught.Message, Is.EqualTo("headless failure"));

                var tcsCancel = new TaskCompletionSource<bool>();
                bool headlessCancelInvoked = false;
                tcsCancel.Task.SafeFireAndForget("HeadlessCancel", _ => headlessCancelInvoked = true);
                tcsCancel.SetCanceled();
                Assert.That(headlessCancelInvoked, Is.False);

                var recordingCtx = new RecordingSyncContext();
                SynchronizationContext.SetSynchronizationContext(recordingCtx);
                var tcsCtxFault = new TaskCompletionSource<bool>();
                Exception ctxCaught = null;
                tcsCtxFault.Task.SafeFireAndForget("SyncContextFault", ex => ctxCaught = ex);
                Task.Run(() => tcsCtxFault.SetException(new InvalidOperationException("ctx failure"))).GetAwaiter().GetResult();
                Assert.That(recordingCtx.PostCount, Is.EqualTo(1));
                Assert.That(ctxCaught, Is.Null, "onError must wait for posted SynchronizationContext execution.");
                recordingCtx.Drain();
                Assert.That(ctxCaught, Is.TypeOf<InvalidOperationException>());
                Assert.That(ctxCaught.Message, Is.EqualTo("ctx failure"));
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previousContext);
            }
        }
    }
}
