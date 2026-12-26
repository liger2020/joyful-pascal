using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Desktop.UI;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build.Player;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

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
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            Shader.SetGlobalFloat("_MiyukiRoomRealismBlend", 0f);
            DesktopCompanionApp.AutoInitializeOnAwake = true;
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            DesktopCompanionApp.CryptoProviderOverrideForTests = null;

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

        [Test]
        public void MiyukiAvatarContext_TwoIndependentAvatars_IsolateControllersAndGuardGlobals()
        {
            var rootA = new GameObject("AvatarA");
            _created.Add(rootA);
            var bridgeA = rootA.AddComponent<MiyukiUnityBridge>();
            var wardrobeA = rootA.AddComponent<MiyukiWardrobeController>();
            var activityA = rootA.AddComponent<MiyukiActivityController>();
            var danceA = rootA.AddComponent<MiyukiDanceController>();
            var ikA = rootA.AddComponent<MiyukiIkController>();

            var rootB = new GameObject("AvatarB");
            _created.Add(rootB);
            var bridgeB = rootB.AddComponent<MiyukiUnityBridge>();
            var wardrobeB = rootB.AddComponent<MiyukiWardrobeController>();
            var activityB = rootB.AddComponent<MiyukiActivityController>();
            var danceB = rootB.AddComponent<MiyukiDanceController>();
            var ikB = rootB.AddComponent<MiyukiIkController>();

            var ctxA = new MiyukiAvatarContext
            {
                AvatarId = "AvatarA",
                IsPrimaryAvatar = true,
                AvatarRoot = rootA
            };
            var ctxB = new MiyukiAvatarContext
            {
                AvatarId = "AvatarB",
                IsPrimaryAvatar = false,
                AvatarRoot = rootB
            };

            bridgeA.BindContext(ctxA);
            bridgeB.BindContext(ctxB);

            Assert.That(ctxA.PoseCompositor, Is.Not.Null);
            Assert.That(ctxB.PoseCompositor, Is.Not.Null);
            Assert.That(ctxA.PoseCompositor, Is.Not.SameAs(ctxB.PoseCompositor));
            Assert.That(ctxA.ExpressionController, Is.Not.Null);
            Assert.That(ctxB.ExpressionController, Is.Not.Null);
            Assert.That(ctxA.ExpressionController, Is.Not.SameAs(ctxB.ExpressionController));
            Assert.That(ctxA.WardrobeController, Is.SameAs(wardrobeA));
            Assert.That(ctxB.WardrobeController, Is.SameAs(wardrobeB));
            Assert.That(ctxA.WardrobeController, Is.Not.SameAs(ctxB.WardrobeController));
            Assert.That(ctxA.ActivityController, Is.SameAs(activityA));
            Assert.That(ctxB.ActivityController, Is.SameAs(activityB));
            Assert.That(ctxA.ActivityController, Is.Not.SameAs(ctxB.ActivityController));
            Assert.That(ctxA.DanceController, Is.SameAs(danceA));
            Assert.That(ctxB.DanceController, Is.SameAs(danceB));
            Assert.That(ctxA.DanceController, Is.Not.SameAs(ctxB.DanceController));
            Assert.That(ctxA.IkController, Is.SameAs(ikA));
            Assert.That(ctxB.IkController, Is.SameAs(ikB));

            // Mutate Avatar A state and verify Avatar B context & state remain untouched
            bridgeA.SetExpression("happy");
            bridgeA.SetSpeaking(true);
            ctxA.WardrobeController.SetOutfit(MiyukiOutfitId.CozyKnit, playShimmerFx: false);
            ctxA.ActivityController.SetActivity(MiyukiActivityState.WorkingFocus);
            bridgeA.SetRoomRealismBlend(0.6f);

            Assert.That(ctxB.IsPrimaryAvatar, Is.False);
            Assert.That(ctxB.AvatarRoot, Is.SameAs(rootB));
            Assert.That(bridgeB.CurrentEmotion, Is.EqualTo("neutral"));
            Assert.That(bridgeB.IsSpeaking, Is.False);
            Assert.That(ctxB.WardrobeController.CurrentOutfit, Is.EqualTo(MiyukiOutfitId.HonorUniform));
            Assert.That(ctxB.ActivityController.CurrentActivity, Is.EqualTo(MiyukiActivityState.SeatedIdle));
            Assert.That(Shader.GetGlobalFloat("_MiyukiRoomRealismBlend"), Is.EqualTo(0.6f).Within(1e-4f));

            // Secondary avatar must NOT overwrite global shader / outline suppression state
            MiyukiOutlineRenderFeature.SuppressOutlines = false;
            bridgeB.SetRoomRealismBlend(0.95f);
            bridgeB.SetAvatarRenderStyle("SemiRealisticPBR");
            Assert.That(Shader.GetGlobalFloat("_MiyukiRoomRealismBlend"), Is.EqualTo(0.6f).Within(1e-4f));
            Assert.That(MiyukiOutlineRenderFeature.SuppressOutlines, Is.False);
        }

        [Test]
        public void SharedCoreRuntime_ZeroSceneFindCallsInsideUpdateOrLateUpdate()
        {
            string runtimeDir = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "..", "packages-shared", "com.joyfulpascal.miyuki.core", "Runtime"));
            Assert.That(Directory.Exists(runtimeDir), Is.True, $"Missing core Runtime dir: {runtimeDir}");

            string[] csFiles = Directory.GetFiles(runtimeDir, "*.cs", SearchOption.AllDirectories);
            Assert.That(csFiles.Length, Is.GreaterThan(0));

            var methodRegex = new Regex(@"\b(?:private|protected|public|internal)?\s*void\s+(Update|LateUpdate)\s*\(\s*\)\s*\{", RegexOptions.Compiled);
            foreach (string file in csFiles)
            {
                string text = File.ReadAllText(file);
                MatchCollection matches = methodRegex.Matches(text);
                foreach (Match match in matches)
                {
                    int openBrace = text.IndexOf('{', match.Index);
                    Assert.That(openBrace, Is.GreaterThanOrEqualTo(0));
                    int depth = 0;
                    int closeBrace = openBrace;
                    for (int pos = openBrace; pos < text.Length; pos++)
                    {
                        if (text[pos] == '{') depth++;
                        else if (text[pos] == '}')
                        {
                            depth--;
                            if (depth == 0)
                            {
                                closeBrace = pos;
                                break;
                            }
                        }
                    }

                    string body = text.Substring(openBrace, closeBrace - openBrace + 1);
                    Assert.That(body, Does.Not.Contain("FindAnyObjectByType"), $"Forbidden FindAnyObjectByType inside {match.Groups[1].Value} of {file}");
                    Assert.That(body, Does.Not.Contain("FindObjectsByType"), $"Forbidden FindObjectsByType inside {match.Groups[1].Value} of {file}");
                    Assert.That(body, Does.Not.Contain("GameObject.Find"), $"Forbidden GameObject.Find inside {match.Groups[1].Value} of {file}");
                }
            }
        }

        [Test]
        public void DesktopUi_AllScriptsUnder700LinesExceptTheme_AndControllersDisposeCleanly()
        {
            string uiDir = Path.Combine(Application.dataPath, "Scripts", "UI");
            Assert.That(Directory.Exists(uiDir), Is.True, $"Missing UI scripts directory: {uiDir}");

            string[] csFiles = Directory.GetFiles(uiDir, "*.cs", SearchOption.AllDirectories);
            Assert.That(csFiles.Length, Is.GreaterThanOrEqualTo(20));

            var asyncVoidRegex = new Regex(@"\basync\s+void\b", RegexOptions.Compiled);
            var bareCatchRegex = new Regex(@"\bcatch\s*\{", RegexOptions.Compiled);

            foreach (string file in csFiles)
            {
                string fileName = Path.GetFileName(file);
                string content = File.ReadAllText(file);
                Assert.That(content, Does.Not.Contain("DllImport"), $"Forbidden DllImport in {file}");
                Assert.That(asyncVoidRegex.IsMatch(content), Is.False, $"Forbidden async void in {file}");
                Assert.That(bareCatchRegex.IsMatch(content), Is.False, $"Forbidden bare catch in {file}");

                if (!string.Equals(fileName, "DesktopUiTheme.cs", StringComparison.Ordinal))
                {
                    int lineCount = File.ReadAllLines(file).Length;
                    Assert.That(lineCount, Is.LessThan(700), $"{fileName} has {lineCount} lines (must be < 700).");
                    if (file.IndexOf($"{Path.DirectorySeparatorChar}Controllers{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        string.Equals(fileName, "DesktopCompanionUi.cs", StringComparison.Ordinal))
                    {
                        Assert.That(lineCount, Is.LessThan(650), $"{fileName} has {lineCount} lines (must be < 650).");
                    }
                }
            }

            var camGo = new GameObject("TestUiCamera_H2");
            _created.Add(camGo);
            var cam = camGo.AddComponent<Camera>();
            camGo.tag = "MainCamera";

            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var repo = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var ctx = new CompanionContext(clock, bus);
            ctx.RegisterService<ICompanionStorage>(repo);

            var ui = new DesktopCompanionUi();
            ui.Initialize(ctx);

            try
            {
                FieldInfo viewField = typeof(DesktopCompanionUi).GetField("_view", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(viewField, Is.Not.Null);
                Assert.That(viewField.GetValue(ui) as DesktopUiView, Is.SameAs(ui.View));

                FieldInfo controllersField = typeof(DesktopCompanionUi).GetField("_controllers", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(controllersField, Is.Not.Null);
                var controllers = controllersField.GetValue(ui) as IList;
                Assert.That(controllers, Is.Not.Null);
                Assert.That(controllers.Count, Is.EqualTo(15));

                ui.OpenChatDrawer();
                ui.OpenSettingsDrawer(1);
                ui.OpenEnvironmentModal();
                ui.OpenPlaylistModal();
                ui.OpenSetupWizard();
                ui.OpenDanceStudioModal();
                ui.OpenImportCalibrationModal();
                ui.OpenRosterAndGroupModal();
                ui.OpenWatchAlongAndRagModal();
                ui.OpenCreativeStudioModal(0);
                ui.OpenCreativeStudioModal(1);
                ui.OpenCreativeStudioModal(2);

                // Verify Studio Pomodoro inline steppers sync across Studio & Settings views
                ui.View.StudioPomoLoopPlusButton.onClick.Invoke();
                Assert.That(ui.View.StudioPomoLoopValueText.text, Is.EqualTo("5"));
                ui.View.StudioPomoWorkPlusButton.onClick.Invoke();
                Assert.That(ui.View.StudioPomoWorkValueText.text, Is.EqualTo("26"));
                Assert.That(ui.View.PomoWorkValueText.text, Is.EqualTo("26"));

                ui.SetZenMode(true);
                Assert.That(ui.IsZenMode, Is.True);
                ui.Tick(0.016f);
                ui.CloseAllDrawers();
            }
            finally
            {
                ui.Shutdown();
            }

            FieldInfo viewAfterField = typeof(DesktopCompanionUi).GetField("_view", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo controllersAfterField = typeof(DesktopCompanionUi).GetField("_controllers", BindingFlags.Instance | BindingFlags.NonPublic);
            var controllersAfter = controllersAfterField.GetValue(ui) as IList;

            Assert.That(ui.View, Is.Null);
            Assert.That(viewAfterField.GetValue(ui), Is.Null);
            Assert.That(controllersAfter, Is.Not.Null);
            Assert.That(controllersAfter.Count, Is.EqualTo(0));
            Assert.That(ui.IsZenMode, Is.False);
            Assert.That(ui.IsSpeechBubbleVisible, Is.False);
            Assert.That(ui.IsStreamingChat, Is.False);
            Assert.That(ui.CurrentHudCornerAlpha, Is.EqualTo(1f));
            Assert.DoesNotThrow(() => ui.Shutdown());
        }

        [Serializable]
        private sealed class AsmdefJsonProbe
        {
            public string name;
            public string[] references;
        }

        [Test]
        public void AssemblyBoundaries_EnforceAcyclicLayering_AndIsolateDllImportInPlatformWin32()
        {
            string scriptsRoot = Path.Combine(Application.dataPath, "Scripts");

            AsmdefJsonProbe ReadAsmdef(string relativePath)
            {
                string fullPath = Path.Combine(scriptsRoot, relativePath);
                Assert.That(File.Exists(fullPath), Is.True, $"Missing asmdef: {fullPath}");
                var probe = JsonUtility.FromJson<AsmdefJsonProbe>(File.ReadAllText(fullPath));
                Assert.That(probe, Is.Not.Null, $"Failed to parse asmdef: {fullPath}");
                probe.references ??= Array.Empty<string>();
                return probe;
            }

            AsmdefJsonProbe avatarAsm = ReadAsmdef(Path.Combine("Avatar", "JoyfulPascal.Desktop.Avatar.asmdef"));
            AsmdefJsonProbe coreAsm = ReadAsmdef(Path.Combine("Core", "JoyfulPascal.Desktop.Core.asmdef"));
            AsmdefJsonProbe servicesAsm = ReadAsmdef(Path.Combine("Services", "JoyfulPascal.Desktop.Services.asmdef"));
            AsmdefJsonProbe win32Asm = ReadAsmdef(Path.Combine("Platform", "Win32", "JoyfulPascal.Desktop.Platform.Win32.asmdef"));
            AsmdefJsonProbe uiAsm = ReadAsmdef(Path.Combine("UI", "JoyfulPascal.Desktop.UI.asmdef"));
            AsmdefJsonProbe rootAsm = ReadAsmdef("JoyfulPascal.Desktop.asmdef");

            Assert.That(avatarAsm.references, Does.Not.Contain("JoyfulPascal.Desktop"));
            Assert.That(avatarAsm.references, Does.Not.Contain("JoyfulPascal.Desktop.Core"));
            Assert.That(avatarAsm.references, Does.Not.Contain("JoyfulPascal.Desktop.Services"));
            Assert.That(avatarAsm.references, Does.Not.Contain("JoyfulPascal.Desktop.Platform.Win32"));
            Assert.That(avatarAsm.references, Does.Not.Contain("JoyfulPascal.Desktop.UI"));

            Assert.That(coreAsm.references, Does.Not.Contain("JoyfulPascal.Desktop"));
            Assert.That(coreAsm.references, Does.Not.Contain("JoyfulPascal.Desktop.Services"));
            Assert.That(coreAsm.references, Does.Not.Contain("JoyfulPascal.Desktop.Platform.Win32"));
            Assert.That(coreAsm.references, Does.Not.Contain("JoyfulPascal.Desktop.UI"));

            Assert.That(servicesAsm.references, Does.Not.Contain("JoyfulPascal.Desktop"));
            Assert.That(servicesAsm.references, Does.Not.Contain("JoyfulPascal.Desktop.Platform.Win32"));
            Assert.That(servicesAsm.references, Does.Not.Contain("JoyfulPascal.Desktop.UI"));

            Assert.That(win32Asm.references, Does.Not.Contain("JoyfulPascal.Desktop"));
            Assert.That(win32Asm.references, Does.Not.Contain("JoyfulPascal.Desktop.Services"));
            Assert.That(win32Asm.references, Does.Not.Contain("JoyfulPascal.Desktop.UI"));

            Assert.That(uiAsm.references, Does.Not.Contain("JoyfulPascal.Desktop"));
            Assert.That(uiAsm.references, Does.Not.Contain("JoyfulPascal.Desktop.Platform.Win32"));

            string[] rootCsFiles = Directory.GetFiles(scriptsRoot, "*.cs", SearchOption.TopDirectoryOnly);
            Assert.That(rootCsFiles.Length, Is.EqualTo(1));
            Assert.That(Path.GetFileName(rootCsFiles[0]), Is.EqualTo("DesktopCompanionApp.cs"));

            string[] avatarCsFiles = Directory.GetFiles(Path.Combine(scriptsRoot, "Avatar"), "*.cs", SearchOption.AllDirectories);
            Assert.That(avatarCsFiles.Length, Is.EqualTo(2));
            Assert.That(Array.ConvertAll(avatarCsFiles, Path.GetFileName), Is.EquivalentTo(new[] { "MiyukiUnityBridge.cs", "MiyukiUrpSetup.cs" }));

            Assert.That(rootAsm.references, Does.Contain("JoyfulPascal.Desktop.Core"));
            Assert.That(rootAsm.references, Does.Contain("JoyfulPascal.Desktop.Avatar"));
            Assert.That(rootAsm.references, Does.Contain("JoyfulPascal.Desktop.Services"));
            Assert.That(rootAsm.references, Does.Contain("JoyfulPascal.Desktop.Platform.Win32"));
            Assert.That(rootAsm.references, Does.Contain("JoyfulPascal.Desktop.UI"));

            // All DllImport occurrences under Assets/Scripts must reside strictly inside Assets/Scripts/Platform/Win32/
            string win32Dir = Path.GetFullPath(Path.Combine(scriptsRoot, "Platform", "Win32"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string[] allScriptFiles = Directory.GetFiles(scriptsRoot, "*.cs", SearchOption.AllDirectories);
            int win32DllImportFiles = 0;
            foreach (string file in allScriptFiles)
            {
                string src = File.ReadAllText(file);
                if (src.Contains("[DllImport") || src.Contains("DllImport("))
                {
                    string fullFile = Path.GetFullPath(file);
                    Assert.That(
                        fullFile.StartsWith(win32Dir, StringComparison.OrdinalIgnoreCase),
                        Is.True,
                        $"DllImport found outside Assets/Scripts/Platform/Win32/: {fullFile}");
                    win32DllImportFiles++;
                }
            }
            Assert.That(win32DllImportFiles, Is.EqualTo(8), "Expected all 8 Win32 P/Invoke files in Assets/Scripts/Platform/Win32/ (including Win32SpoutDx11TextureSink and Win32AudioStemSink).");
        }

        [Test]
        public void DesktopCompanionScene_HasZeroMissingScriptsAcrossAllGameObjects()
        {
            const string sceneAssetPath = "Assets/Scenes/DesktopCompanion.unity";
            Assert.That(File.Exists(Path.Combine(Application.dataPath, "Scenes", "DesktopCompanion.unity")), Is.True);

            Scene existing = SceneManager.GetSceneByPath(sceneAssetPath);
            bool openedByTest = !existing.isLoaded;
            Scene scene = existing.isLoaded
                ? existing
                : EditorSceneManager.OpenScene(sceneAssetPath, OpenSceneMode.Additive);

            try
            {
                Assert.That(scene.IsValid() && scene.isLoaded, Is.True, $"Failed to load {sceneAssetPath}");
                GameObject[] roots = scene.GetRootGameObjects();
                Assert.That(roots.Length, Is.GreaterThan(0), "DesktopCompanion.unity should have root GameObjects.");

                int missingCount = 0;
                int inspectedObjects = 0;
                foreach (GameObject root in roots)
                {
                    if (root == null) continue;
                    Transform[] transforms = root.GetComponentsInChildren<Transform>(includeInactive: true);
                    foreach (Transform tf in transforms)
                    {
                        if (tf == null) continue;
                        inspectedObjects++;
                        int count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(tf.gameObject);
                        if (count > 0)
                        {
                            missingCount += count;
                            Debug.LogError($"Missing script ({count}) on GameObject '{tf.gameObject.name}' in {sceneAssetPath}");
                        }
                    }
                }

                Assert.That(inspectedObjects, Is.GreaterThan(0));
                Assert.That(missingCount, Is.EqualTo(0), $"Detected {missingCount} missing script(s) in {sceneAssetPath}.");
            }
            finally
            {
                if (openedByTest && scene.IsValid() && scene.isLoaded)
                {
                    EditorSceneManager.CloseScene(scene, removeScene: true);
                }
            }
        }

        [Test]
        public void StandaloneWindows64PlayerScripts_CompileWithZeroErrors()
        {
            string outDir = Path.Combine(Path.GetTempPath(), "MiyukiPlayerCompile_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outDir);
            try
            {
                var settings = new ScriptCompilationSettings
                {
                    target = BuildTarget.StandaloneWindows64,
                    group = BuildTargetGroup.Standalone,
                    options = ScriptCompilationOptions.None
                };

                ScriptCompilationResult result = PlayerBuildInterface.CompilePlayerScripts(settings, outDir);
                Assert.That(result.assemblies, Is.Not.Null, "StandaloneWindows64 player script compilation failed.");
                Assert.That(result.assemblies, Has.Member("JoyfulPascal.Desktop.dll"));
                Assert.That(result.assemblies, Has.Member("JoyfulPascal.Desktop.Core.dll"));
                Assert.That(result.assemblies, Has.Member("JoyfulPascal.Desktop.Avatar.dll"));
                Assert.That(result.assemblies, Has.Member("JoyfulPascal.Desktop.Services.dll"));
                Assert.That(result.assemblies, Has.Member("JoyfulPascal.Desktop.Platform.Win32.dll"));
                Assert.That(result.assemblies, Has.Member("JoyfulPascal.Desktop.UI.dll"));
            }
            finally
            {
                if (Directory.Exists(outDir))
                {
                    try { Directory.Delete(outDir, recursive: true); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }
    }
}
