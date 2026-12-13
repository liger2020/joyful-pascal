using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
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
using NUnit.Framework;
using UniVRM10;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.PlayMode
{
    public sealed class DesktopCompanionPlayModeTests
    {
        private sealed class MockVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; set; }
            public string ActiveVoiceName => "Mock PlayMode SAPI";
            public int SpeakCallCount { get; private set; }
            public string LastSpokenText { get; private set; }
            public bool Disposed { get; private set; }

            public void Speak(string text, float rate, float volume)
            {
                SpeakCallCount++;
                LastSpokenText = text;
                IsSpeaking = true;
            }

            public void Stop() => IsSpeaking = false;
            public void Dispose()
            {
                IsSpeaking = false;
                Disposed = true;
            }
        }

        private sealed class MockStartupAdapter : IStartupRegistryAdapter
        {
            public string Value { get; private set; }
            public int SetCalls { get; private set; }

            public bool TryGetRunValue(string valueName, out string value)
            {
                value = Value;
                return !string.IsNullOrEmpty(Value);
            }

            public bool SetRunValue(string valueName, string value)
            {
                SetCalls++;
                Value = value;
                return true;
            }

            public bool DeleteRunValue(string valueName)
            {
                Value = null;
                return true;
            }
        }

        private sealed class MockNativeAdapter : IWindowNativeAdapter
        {
            public bool Visible { get; private set; } = true;
            public WindowRect Rect { get; set; } = new WindowRect(200, 200, 460, 640);
            public int CursorClientX { get; set; } = 230;
            public int CursorClientY { get; set; } = 200;
            public int ClientWidth { get; set; } = 460;
            public int ClientHeight { get; set; } = 640;
            public bool UseCustomScreenCursor { get; set; }
            public Vector2Int CustomScreenCursor { get; set; }
            public bool HasCursorClientPoint { get; set; } = true;
            public int EnsureOrSetRectCalls { get; private set; }
            public bool Disposed { get; private set; }

            public event Action<TrayMenuCommand> OnTrayCommand { add { } remove { } }
            public event Action OnSummonHotkeyPressed { add { } remove { } }
            public event Action OnPushToTalkHotkeyPressed { add { } remove { } }
            public event Action OnDisplayChanged { add { } remove { } }

            public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough) { }
            public void SetClickThrough(bool clickThrough) { }
            public void ShowWindow(bool visible) => Visible = visible;
            public bool IsWindowVisible() => Visible;
            public bool IsWindowMinimized() => false;
            public WindowRect GetWindowRect() => Rect;

            public void SetWindowRect(int x, int y, int width, int height)
            {
                EnsureOrSetRectCalls++;
                Rect = new WindowRect(x, y, width, height);
            }

            public Vector2Int GetCursorScreenPos()
            {
                return UseCustomScreenCursor
                    ? CustomScreenCursor
                    : new Vector2Int(Rect.X + CursorClientX, Rect.Y + CursorClientY);
            }

            public bool TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch)
            {
                cx = CursorClientX;
                cy = CursorClientY;
                cw = ClientWidth;
                ch = ClientHeight;
                return HasCursorClientPoint;
            }

            public bool IsFullscreenAppActive() => false;
            public IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => new[] { GetPrimaryWorkArea() };
            public MonitorWorkArea GetPrimaryWorkArea() => new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1");
            public MonitorWorkArea GetCurrentMonitorWorkArea() => GetPrimaryWorkArea();
            public void ShowTrayIcon(string tooltip) { }
            public void UpdateTrayMenuState(bool v, DesktopWindowMode m, bool c, bool f = false) { }
            public void HideTrayIcon() { }
            public bool RegisterSummonHotkey() => true;
            public void UnregisterSummonHotkey() { }
            public bool RegisterPushToTalkHotkey() => true;
            public void UnregisterPushToTalkHotkey() { }
            public string OpenFileDialog(string t, string f, string e) => null;
            public string SaveFileDialog(string t, string f, string e, string n) => null;
            public void ProcessNativeMessages() { }
            public void Dispose() => Disposed = true;
        }

        private sealed class MockSidecarModule : ICompanionModule, IVoiceSidecarManager
        {
            private CompanionEventBus _eventBus;

            public string ModuleId => nameof(MockSidecarModule);
            public VoiceEngineStatus ActiveStatus { get; set; } = VoiceEngineStatus.Stopped;
            public VoiceLanguage ActiveLanguage { get; set; } = VoiceLanguage.English;
            public string ActiveStatusDetail { get; set; } = "Mock sidecar";
            public bool AutoManageEnabled { get; private set; } = true;
            public int ConfigureCalls { get; private set; }
            public int ShutdownEnginesCalls { get; private set; }
            public bool Disposed { get; private set; }
            public VoiceEngineStatus StatusOnConfigure { get; set; } = VoiceEngineStatus.Ready;

            public void Initialize(CompanionContext context)
            {
                _eventBus = context.EventBus;
                EnsureActiveEngineRunning();
            }

            public void Tick(float deltaTime) { }

            public void Shutdown()
            {
                ShutdownEngines();
            }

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
                ActiveStatus = autoManage ? StatusOnConfigure : VoiceEngineStatus.Stopped;
                ActiveStatusDetail = $"Configured {language}";
                _eventBus?.Publish(new VoiceEngineStatusChangedEvent(ActiveLanguage, ActiveStatus, ActiveStatusDetail));
            }

            public void EnsureActiveEngineRunning()
            {
                if (!AutoManageEnabled) return;
                ActiveStatus = StatusOnConfigure;
                ActiveStatusDetail = $"Running {ActiveLanguage}";
                _eventBus?.Publish(new VoiceEngineStatusChangedEvent(ActiveLanguage, ActiveStatus, ActiveStatusDetail));
            }

            public void ShutdownEngines()
            {
                ShutdownEnginesCalls++;
                ActiveStatus = VoiceEngineStatus.Stopped;
            }

            public void Dispose()
            {
                Disposed = true;
                ShutdownEngines();
            }
        }

        private sealed class MockLmStudioManager : ILmStudioProcessManager
        {
            private readonly Action _onConnectStarted;

            public MockLmStudioManager(Action onConnectStarted = null)
            {
                _onConnectStarted = onConnectStarted;
            }

            public bool IsCliAvailable => true;
            public bool IsBusy { get; private set; }
            public string ActiveCliPath => @"C:\Mock\lms.exe";
            public int StartServerCalls { get; private set; }
            public string LastPreferredModel { get; private set; }

            public Task<IReadOnlyList<string>> ListDownloadedModelsAsync(CancellationToken ct = default)
            {
                return Task.FromResult<IReadOnlyList<string>>(new[]
                {
                    "google/gemma-4-e2b",
                    "nvidia/nemotron-3-nano-4b"
                });
            }

            public Task<LmStudioConnectResult> StartServerAndLoadModelAsync(string preferredModelId, CancellationToken ct = default)
            {
                IsBusy = true;
                try
                {
                    StartServerCalls++;
                    LastPreferredModel = preferredModelId;
                    _onConnectStarted?.Invoke();
                    string model = string.IsNullOrWhiteSpace(preferredModelId) ? "google/gemma-4-e2b" : preferredModelId;
                    return Task.FromResult(new LmStudioConnectResult(
                        success: true,
                        loadedModelId: model,
                        message: $"LM Studio ready ({model}).",
                        discoveredModels: new[] { model }));
                }
                finally
                {
                    IsBusy = false;
                }
            }
        }

        private string _tempStorageDir;

        [SetUp]
        public void SetUp()
        {
            DesktopCompanionApp.AutoInitializeOnAwake = false;
            ClearStaticTestOverrides();
        }

        [TearDown]
        public void TearDown()
        {
            DesktopCompanionApp[] apps = UnityEngine.Object.FindObjectsByType<DesktopCompanionApp>();
            for (int i = 0; i < apps.Length; i++)
            {
                if (apps[i] == null) continue;
                apps[i].ShutdownApp();
                UnityEngine.Object.DestroyImmediate(apps[i].gameObject);
            }

            DesktopCompanionApp.AutoInitializeOnAwake = true;
            ClearStaticTestOverrides();

            if (!string.IsNullOrEmpty(_tempStorageDir) && Directory.Exists(_tempStorageDir))
            {
                try
                {
                    Directory.Delete(_tempStorageDir, recursive: true);
                }
                catch
                {
                    // Best-effort cleanup
                }
            }
            _tempStorageDir = null;
        }

        private static void ClearStaticTestOverrides()
        {
            DesktopCompanionApp.StorageRootOverrideForTests = null;
            DesktopCompanionApp.WindowAdapterOverrideForTests = null;
            DesktopCompanionApp.VoiceProviderOverrideForTests = null;
            DesktopCompanionApp.CryptoProviderOverrideForTests = null;
            DesktopCompanionApp.StartupAdapterOverrideForTests = null;
            DesktopCompanionApp.LlmProviderOverrideForTests = null;
            DesktopCompanionApp.SidecarManagerOverrideForTests = null;
            DesktopCompanionApp.LmStudioManagerOverrideForTests = null;
            ClipboardAssistantService.ClipboardReaderOverrideForTests = null;
        }

        private static void StopAndDisposeHttpListener(HttpListener listener, CancellationTokenSource cts, Thread serverThread)
        {
            try { cts?.Cancel(); } catch { }
            try { listener?.Stop(); } catch { }
            if (serverThread != null && serverThread.IsAlive)
            {
                serverThread.Join(500);
            }
            try { listener?.Close(); } catch { }
        }

        [UnityTest]
        public IEnumerator DesktopCompanionScene_VrmAvatarBridgeRenderingAndModules_OperateCleanly()
        {
            yield return LoadCompanionSceneAndWait();

            MiyukiUnityBridge bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null, "MiyukiUnityBridge must exist in DesktopCompanion.unity.");

            Vrm10Instance vrm = bridge.ActiveVrmInstance;
            Assert.That(vrm, Is.Not.Null);
            Assert.That(vrm.enabled, Is.True);
            Assert.That(vrm.Vrm, Is.Not.Null);

            Animator animator = bridge.AvatarRoot.GetComponentInChildren<Animator>(true);
            Assert.That(animator, Is.Not.Null);
            Assert.That(animator.isHuman, Is.True);

            // Invariant #9: Rest-pose preservation keeps hips from sinking in Play Mode
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Assert.That(hips, Is.Not.Null);
            for (int f = 0; f < 5; f++)
            {
                yield return null;
                Assert.That(hips.position.y, Is.InRange(0.80f, 1.10f), "Hips sunk outside [0.80, 1.10] in Play Mode.");
            }

            // Expressions & blink suppression on happy vs neutral
            bridge.SetExpression("neutral");
            bridge.SetBlinkWeight(1f);
            yield return null;
            float neutralBlink = vrm.Runtime.Expression.GetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blink));
            Assert.That(neutralBlink, Is.GreaterThan(0.9f), "Neutral blink weight should apply to VRM runtime expression.");

            bridge.SetExpression("happy");
            bridge.SetBlinkWeight(1f);
            yield return null;
            float happyWeight = vrm.Runtime.Expression.GetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.happy));
            float happyBlink = vrm.Runtime.Expression.GetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blink));
            Assert.That(happyWeight, Is.GreaterThan(0.9f));
            Assert.That(happyBlink, Is.EqualTo(0f).Within(0.01f), "Blink must be suppressed while happy is active.");

            // Gesture, viseme, and body proportions
            bridge.SetGesture("Wave", 2.0f);
            Assert.That(bridge.CurrentGesture, Is.EqualTo("Wave"));

            bridge.SetViseme("aa", 0.85f);
            yield return null;
            float aaWeight = vrm.Runtime.Expression.GetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.aa));
            Assert.That(aaWeight, Is.EqualTo(0.85f).Within(0.01f));

            bridge.SetBodyProportions(0.2f, 0.1f, 0.1f, 0.1f);
            yield return null;

            // Invariant #3: Overlay vs Studio rendering mode checks
            Camera mainCam = bridge.MainCamera;
            Assert.That(mainCam, Is.Not.Null);
            UniversalAdditionalCameraData urpCam = mainCam.GetComponent<UniversalAdditionalCameraData>();
            Assert.That(urpCam, Is.Not.Null);
            GameObject room = GameObject.Find("MiyukiStudioRoom");
            Assert.That(room, Is.Not.Null);

            bridge.SetDesktopOverlayMode(true);
            yield return null;
            Assert.That(mainCam.allowHDR, Is.False);
            Assert.That(urpCam.renderPostProcessing, Is.False);
            Assert.That(room.activeSelf, Is.False);
            Assert.That(mainCam.backgroundColor.a, Is.EqualTo(0f).Within(0.001f));

            bridge.SetDesktopOverlayMode(false);
            yield return null;
            Assert.That(mainCam.allowHDR, Is.True);
            Assert.That(urpCam.renderPostProcessing, Is.True);
            Assert.That(room.activeSelf, Is.True);
            Assert.That(mainCam.backgroundColor.a, Is.EqualTo(1f).Within(0.001f));

            // Physics colliders & raycast check
            Collider headCollider = GameObject.Find("HeadHitCollider")?.GetComponent<Collider>();
            Collider bodyCollider = GameObject.Find("BodyHitCollider")?.GetComponent<Collider>();
            Assert.That(headCollider, Is.Not.Null, "HeadHitCollider must exist in scene.");
            Assert.That(bodyCollider, Is.Not.Null, "BodyHitCollider must exist in scene.");
            Assert.That(headCollider.transform.IsChildOf(bridge.HeadBone), Is.True);

            Vector3 headScreen = mainCam.WorldToScreenPoint(headCollider.bounds.center);
            Ray headRay = mainCam.ScreenPointToRay(headScreen);
            Assert.That(Physics.Raycast(headRay, out RaycastHit hit, 50f), Is.True, "Camera raycast must hit avatar collider.");
            Assert.That(hit.collider, Is.Not.Null);

            // Module lifecycle smoke
            var native = new MockNativeAdapter();
            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var context = new CompanionContext(clock, bus, bridge, native);

            var winController = new DesktopWindowController(() => true);
            context.RegisterService(winController);
            var cursorController = new DesktopCursorAndTouchController(winController);
            var autonomy = new IdleAutonomyController(randomSeed: 99);
            var pomodoro = new PomodoroFocusController(winController);
            var mockVoice = new MockVoiceProvider();
            var voiceManager = new DesktopVoiceManager(mockVoice);

            winController.Initialize(context);
            cursorController.Initialize(context);
            autonomy.Initialize(context);
            pomodoro.Initialize(context);
            voiceManager.Initialize(context);

            voiceManager.Speak("PlayMode check complete!", isAmbient: false);
            Assert.That(voiceManager.IsSpeaking, Is.True);

            for (int f = 0; f < 5; f++)
            {
                float dt = Time.deltaTime;
                winController.Tick(dt);
                cursorController.Tick(dt);
                autonomy.Tick(dt);
                pomodoro.Tick(dt);
                voiceManager.Tick(dt);
                yield return null;
            }

            voiceManager.Stop();
            voiceManager.Tick(Time.deltaTime);
            Assert.That(voiceManager.IsSpeaking, Is.False);
            Assert.That(bridge.IsSpeaking, Is.False);

            voiceManager.Shutdown();
            pomodoro.Shutdown();
            autonomy.Shutdown();
            cursorController.Shutdown();
            winController.Shutdown();

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DesktopCursorAndTouchController_LookAtSignTapDragScrollUiFilterAndMidDragCancel_WorkEndToEnd()
        {
            yield return LoadCompanionSceneAndWait();

            MiyukiUnityBridge bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            MiyukiIkController ik = bridge.GetComponentInChildren<MiyukiIkController>(true);
            Camera mainCam = bridge.MainCamera;
            Assert.That(bridge, Is.Not.Null);
            Assert.That(ik, Is.Not.Null);
            Assert.That(mainCam, Is.Not.Null);

            Collider headCollider = GameObject.Find("HeadHitCollider")?.GetComponent<Collider>();
            Collider bodyCollider = GameObject.Find("BodyHitCollider")?.GetComponent<Collider>();
            Assert.That(headCollider, Is.Not.Null);
            Assert.That(bodyCollider, Is.Not.Null);

            int cw = Mathf.Max(1, mainCam.pixelWidth);
            int ch = Mathf.Max(1, mainCam.pixelHeight);
            var native = new MockNativeAdapter
            {
                ClientWidth = cw,
                ClientHeight = ch,
                Rect = new WindowRect(200, 150, cw, ch)
            };

            bool simulatedFocus = false;
            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var context = new CompanionContext(clock, bus, bridge, native);

            var interactions = new List<AvatarInteractionEvent>();
            var speeches = new List<CompanionSpeechRequestedEvent>();
            bus.Subscribe<AvatarInteractionEvent>(e => interactions.Add(e));
            bus.Subscribe<CompanionSpeechRequestedEvent>(e => speeches.Add(e));

            var winController = new DesktopWindowController();
            context.RegisterService(winController);
            var cursorController = new DesktopCursorAndTouchController(winController, () => simulatedFocus);

            winController.Initialize(context);
            cursorController.Initialize(context);

            InputSettings.UpdateMode prevUpdateMode = InputSystem.settings.updateMode;
            InputSettings.BackgroundBehavior prevBgBehavior = InputSystem.settings.backgroundBehavior;
#if UNITY_EDITOR
            InputSettings.EditorInputBehaviorInPlayMode prevEditorBehavior = InputSystem.settings.editorInputBehaviorInPlayMode;
#endif
            Mouse testMouse = InputSystem.AddDevice<Mouse>();
            GameObject testCanvasGo = null;

            try
            {
                InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
                InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
                InputSystem.EnableDevice(testMouse);
                testMouse.MakeCurrent();
                InputSystem.QueueStateEvent(testMouse, new MouseState { buttons = 0 });
                InputSystem.Update();

                // -----------------------------------------------------------------
                // (a) Look-At sign verification (screen-right is -X for +Z avatar)
                // -----------------------------------------------------------------
                native.CursorClientX = Mathf.RoundToInt(cw * 0.90f); // cursor on RIGHT
                native.CursorClientY = Mathf.RoundToInt(ch * 0.38f);
                float rightDeadline = Time.realtimeSinceStartup + 0.45f;
                while (Time.realtimeSinceStartup < rightDeadline)
                {
                    cursorController.Tick(Time.deltaTime);
                    yield return null;
                }
                Assert.That(ik.targetPosition.x, Is.LessThan(0f), "Cursor on screen-right must place Look-At target in -X (screen-right).");
                Assert.That(bridge.HeadBone.forward.x, Is.LessThan(-0.02f), "Head forward must turn toward screen-right (-X).");

                native.CursorClientX = Mathf.RoundToInt(cw * 0.10f); // cursor on LEFT
                float leftDeadline = Time.realtimeSinceStartup + 0.45f;
                while (Time.realtimeSinceStartup < leftDeadline)
                {
                    cursorController.Tick(Time.deltaTime);
                    yield return null;
                }
                Assert.That(ik.targetPosition.x, Is.GreaterThan(0f), "Cursor on screen-left must place Look-At target in +X (screen-left).");
                Assert.That(bridge.HeadBone.forward.x, Is.GreaterThan(0.02f), "Head forward must turn toward screen-left (+X).");

                native.CursorClientX = Mathf.RoundToInt(cw * 0.50f);
                native.CursorClientY = Mathf.RoundToInt(ch * 0.05f); // UP
                cursorController.Tick(0.02f);
                float targetYUp = ik.targetPosition.y;

                native.CursorClientY = Mathf.RoundToInt(ch * 0.85f); // DOWN
                cursorController.Tick(0.02f);
                float targetYDown = ik.targetPosition.y;
                Assert.That(targetYUp, Is.GreaterThan(targetYDown), "Cursor up vs down must shift Look-At target Y upward vs downward.");

                // -----------------------------------------------------------------
                // (b) Click (<6px) on HeadHitCollider & BodyHitCollider
                // -----------------------------------------------------------------
                Vector2Int headClient = ScreenToClientPoint(mainCam, headCollider.bounds.center, cw, ch);
                SetMouseCursorInsideWindow(native, headClient);
                winController.Tick(0.02f);
                Assert.That(winController.CurrentClickThrough, Is.False, "Hovering HeadHitCollider should disable click-through.");

                yield return SimulateMouseClick(testMouse, cursorController, () =>
                {
                    native.UseCustomScreenCursor = true;
                    native.CustomScreenCursor = new Vector2Int(native.Rect.X + headClient.x + 2, native.Rect.Y + headClient.y + 2);
                });
                native.UseCustomScreenCursor = false;

                Assert.That(bridge.CurrentEmotion, Is.EqualTo("happy"));
                Assert.That(bridge.CurrentGesture, Is.EqualTo("Headpat_React"));
                Assert.That(interactions.Count, Is.EqualTo(1));
                Assert.That(interactions[0].InteractionKind, Is.EqualTo(AvatarInteractionKind.Headpat));
                Assert.That(speeches.Count, Is.EqualTo(1));
                Assert.That(speeches[0].Emotion, Is.EqualTo("happy"));
                Assert.That(speeches[0].Gesture, Is.EqualTo("Headpat_React"));

                // Click BodyHitCollider
                Vector2Int bodyClient = ScreenToClientPoint(mainCam, bodyCollider.bounds.center, cw, ch);
                SetMouseCursorInsideWindow(native, bodyClient);
                winController.Tick(0.02f);

                yield return SimulateMouseClick(testMouse, cursorController);
                Assert.That(bridge.CurrentGesture, Is.EqualTo("Wave"));
                Assert.That(interactions.Count, Is.EqualTo(2));
                Assert.That(interactions[1].InteractionKind, Is.EqualTo(AvatarInteractionKind.BodyTap));

                // -----------------------------------------------------------------
                // (c) Interactive uGUI Selectable blocks avatar click & drag
                // -----------------------------------------------------------------
                testCanvasGo = CreateBlockingUiButton(out Vector2 buttonScreenPos, cw, ch, mainCam.WorldToScreenPoint(headCollider.bounds.center));
                yield return null;

                SetMouseCursorInsideWindow(native, headClient);
                winController.Tick(0.02f);
                int countBeforeUiClick = interactions.Count;
                yield return SimulateMouseClick(testMouse, cursorController, () =>
                {
                    native.UseCustomScreenCursor = true;
                    native.CustomScreenCursor = new Vector2Int(native.Rect.X + headClient.x + 20, native.Rect.Y + headClient.y + 20);
                    Assert.That(cursorController.IsDragging, Is.False);
                });
                native.UseCustomScreenCursor = false;
                Assert.That(interactions.Count, Is.EqualTo(countBeforeUiClick), "Clicking over uGUI Selectable must NOT trigger avatar tap or drag.");

                UnityEngine.Object.Destroy(testCanvasGo);
                testCanvasGo = null;
                yield return null;

                // -----------------------------------------------------------------
                // (d) Dragging (>6px) moves Overlay window & emits Dragged on release
                // -----------------------------------------------------------------
                SetMouseCursorInsideWindow(native, bodyClient);
                winController.Tick(0.02f);
                WindowRect startRect = native.GetWindowRect();

                InputSystem.QueueStateEvent(testMouse, new MouseState { buttons = 1 });
                InputSystem.Update();
                cursorController.Tick(0.016f);

                // Move +40, +25
                native.UseCustomScreenCursor = true;
                native.CustomScreenCursor = new Vector2Int(startRect.X + bodyClient.x + 40, startRect.Y + bodyClient.y + 25);
                InputSystem.QueueStateEvent(testMouse, new MouseState { buttons = 1 });
                InputSystem.Update();
                cursorController.Tick(0.016f);
                winController.Tick(0.016f);

                Assert.That(cursorController.IsDragging, Is.True);
                Assert.That(winController.IsDragging, Is.True);
                Assert.That(winController.CurrentClickThrough, Is.False, "Click-through must stay disabled while dragging.");
                Assert.That(native.GetWindowRect().X, Is.EqualTo(startRect.X + 40));
                Assert.That(native.GetWindowRect().Y, Is.EqualTo(startRect.Y + 25));

                // Drag way off-screen right before release -> EnsureWindowOnVisibleMonitor clamps on release
                native.CustomScreenCursor = new Vector2Int(startRect.X + bodyClient.x + 3000, startRect.Y + bodyClient.y + 25);
                cursorController.Tick(0.016f);

                InputSystem.QueueStateEvent(testMouse, new MouseState { buttons = 0 });
                InputSystem.Update();
                cursorController.Tick(0.016f);
                native.UseCustomScreenCursor = false;

                Assert.That(cursorController.IsDragging, Is.False);
                Assert.That(winController.IsDragging, Is.False);
                Assert.That(native.GetWindowRect().Right, Is.LessThanOrEqualTo(1920), "Release must clamp window onto visible monitor.");
                Assert.That(interactions[interactions.Count - 1].InteractionKind, Is.EqualTo(AvatarInteractionKind.Dragged));

                // -----------------------------------------------------------------
                // (e) Scroll wheel zoom in Overlay mode clamps [0.55, 1.60]
                // -----------------------------------------------------------------
                native.Rect = new WindowRect(200, 150, cw, ch);
                SetMouseCursorInsideWindow(native, bodyClient);
                winController.Tick(0.02f);

                InputSystem.QueueStateEvent(testMouse, new MouseState { scroll = new Vector2(0f, 120f) });
                InputSystem.Update();
                cursorController.Tick(0.016f);
                Assert.That(winController.CurrentScale, Is.GreaterThan(1.0f));

                for (int s = 0; s < 15; s++)
                {
                    InputSystem.QueueStateEvent(testMouse, new MouseState { scroll = new Vector2(0f, 120f) });
                    InputSystem.Update();
                    cursorController.Tick(0.016f);
                }
                Assert.That(winController.CurrentScale, Is.EqualTo(DesktopWindowController.MaxScale).Within(0.001f));

                for (int s = 0; s < 25; s++)
                {
                    InputSystem.QueueStateEvent(testMouse, new MouseState { scroll = new Vector2(0f, -120f) });
                    InputSystem.Update();
                    cursorController.Tick(0.016f);
                }
                Assert.That(winController.CurrentScale, Is.EqualTo(DesktopWindowController.MinScale).Within(0.001f));

                InputSystem.QueueStateEvent(testMouse, new MouseState { scroll = Vector2.zero });
                InputSystem.Update();

                // -----------------------------------------------------------------
                // (f) Mid-drag cancellation: ClickThroughLocked, Studio switch, Focus loss
                // -----------------------------------------------------------------
                // 1) ClickThroughLocked = true mid-drag
                yield return BeginDragPastThreshold(testMouse, native, cursorController, winController, bodyClient);
                int countPreCancel = interactions.Count;
                winController.SetClickThroughLocked(true);
                cursorController.Tick(0.016f);
                Assert.That(cursorController.IsDragging, Is.False);
                Assert.That(winController.IsDragging, Is.False);
                ReleaseMouseButton(testMouse, cursorController);
                Assert.That(interactions.Count, Is.EqualTo(countPreCancel), "Cancelled drag must not emit Dragged event.");
                winController.SetClickThroughLocked(false);

                // 2) Mode switch to Studio mid-drag
                yield return BeginDragPastThreshold(testMouse, native, cursorController, winController, bodyClient);
                winController.SetMode(DesktopWindowMode.Studio);
                cursorController.Tick(0.016f);
                Assert.That(cursorController.IsDragging, Is.False);
                Assert.That(winController.IsDragging, Is.False);
                ReleaseMouseButton(testMouse, cursorController);
                Assert.That(interactions.Count, Is.EqualTo(countPreCancel));
                winController.SetMode(DesktopWindowMode.Overlay);

                // 3) Focus loss after being focused during drag
                simulatedFocus = true;
                yield return BeginDragPastThreshold(testMouse, native, cursorController, winController, bodyClient);
                simulatedFocus = false;
                cursorController.Tick(0.016f);
                Assert.That(cursorController.IsDragging, Is.False);
                Assert.That(winController.IsDragging, Is.False);
                ReleaseMouseButton(testMouse, cursorController);
                Assert.That(interactions.Count, Is.EqualTo(countPreCancel));
            }
            finally
            {
                native.UseCustomScreenCursor = false;
                if (testCanvasGo != null) UnityEngine.Object.Destroy(testCanvasGo);
                if (testMouse != null) InputSystem.RemoveDevice(testMouse);
                InputSystem.settings.updateMode = prevUpdateMode;
                InputSystem.settings.backgroundBehavior = prevBgBehavior;
#if UNITY_EDITOR
                InputSystem.settings.editorInputBehaviorInPlayMode = prevEditorBehavior;
#endif

                cursorController.Shutdown();
                winController.Shutdown();
            }

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DesktopVoiceManager_LoopbackNeuralTts_PlaysWavClips_Refuses302Redirect_AndRejectsExternalUrls()
        {
            yield return LoadCompanionSceneAndWait();

            MiyukiUnityBridge bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);

            int port = GetFreeLoopbackPort();
            string basePrefix = $"http://127.0.0.1:{port}/";
            byte[] wavPayload = BuildSinePcm16Wav(sampleRate: 16000, durationSeconds: 0.16f);
            int redirectTargetHits = 0;

            var listener = new HttpListener();
            listener.Prefixes.Add(basePrefix);
            listener.Start();

            using var cts = new CancellationTokenSource();
            Thread serverThread = new Thread(() =>
            {
                while (!cts.IsCancellationRequested)
                {
                    HttpListenerContext httpCtx;
                    try
                    {
                        httpCtx = listener.GetContext();
                    }
                    catch
                    {
                        break;
                    }

                    string path = httpCtx.Request.Url.AbsolutePath;
                    if (string.Equals(path, "/v1/audio/speech", StringComparison.OrdinalIgnoreCase))
                    {
                        httpCtx.Response.StatusCode = 200;
                        httpCtx.Response.ContentType = "audio/wav";
                        httpCtx.Response.ContentLength64 = wavPayload.Length;
                        httpCtx.Response.OutputStream.Write(wavPayload, 0, wavPayload.Length);
                    }
                    else if (string.Equals(path, "/redirect", StringComparison.OrdinalIgnoreCase))
                    {
                        httpCtx.Response.StatusCode = 302;
                        httpCtx.Response.RedirectLocation = $"{basePrefix}redirected-target";
                    }
                    else if (string.Equals(path, "/redirected-target", StringComparison.OrdinalIgnoreCase))
                    {
                        Interlocked.Increment(ref redirectTargetHits);
                        httpCtx.Response.StatusCode = 200;
                    }
                    else
                    {
                        httpCtx.Response.StatusCode = 404;
                    }

                    httpCtx.Response.OutputStream.Close();
                }
            })
            { IsBackground = true };
            serverThread.Start();

            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var context = new CompanionContext(clock, bus, bridge);
            var mockVoice = new MockVoiceProvider();
            var voiceManager = new DesktopVoiceManager(
                mockVoice,
                companionSettings: new CompanionSettingsDto { ttsEnabled = true },
                desktopSettings: new DesktopSettingsDto
                {
                    neuralTtsEnabled = true,
                    neuralTtsUrl = $"{basePrefix}v1/audio/speech"
                });
            voiceManager.Initialize(context);

            try
            {
                // (i) Valid loopback 16-bit PCM WAV synthesis
                voiceManager.Speak("Testing neural loopback audio!", isAmbient: false);
                Assert.That(voiceManager.IsSpeaking, Is.True);

                float waitDeadline = Time.realtimeSinceStartup + 3.0f;
                while (voiceManager.ActiveAudioClip == null && Time.realtimeSinceStartup < waitDeadline)
                {
                    voiceManager.Tick(Time.deltaTime);
                    yield return null;
                }

                AudioClip createdClip = voiceManager.ActiveAudioClip;
                Assert.That(createdClip, Is.Not.Null, "Valid WAV response should create and play a transient AudioClip.");
                Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(0), "Valid neural WAV should NOT fall back to SAPI.");
                Assert.That(bridge.IsSpeaking, Is.True);

                // Wait for playback completion (or force-stop check if headless audio device finishes/stalls)
                float playDeadline = Time.realtimeSinceStartup + 1.5f;
                while (voiceManager.IsSpeaking && Time.realtimeSinceStartup < playDeadline)
                {
                    voiceManager.Tick(Time.deltaTime);
                    yield return null;
                }

                if (voiceManager.IsSpeaking)
                {
                    voiceManager.Stop();
                    voiceManager.Tick(Time.deltaTime);
                }

                yield return null;
                Assert.That(voiceManager.ActiveAudioClip, Is.Null);
                Assert.That(createdClip == null, Is.True, "Transient AudioClip must be destroyed after completion/stop.");
                Assert.That(bridge.IsSpeaking, Is.False);

                // (ii) 302 redirect refusal (redirectLimit = 0) falls back to IVoiceProvider without hitting target
                voiceManager.UpdateSettings(
                    new CompanionSettingsDto { ttsEnabled = true },
                    new DesktopSettingsDto
                    {
                        neuralTtsEnabled = true,
                        neuralTtsUrl = $"{basePrefix}redirect"
                    });

                LogAssert.Expect(LogType.Warning, new Regex("Neural TTS request failed"));
                voiceManager.Speak("Redirect test");

                float redirDeadline = Time.realtimeSinceStartup + 3.0f;
                while (mockVoice.SpeakCallCount < 1 && Time.realtimeSinceStartup < redirDeadline)
                {
                    voiceManager.Tick(Time.deltaTime);
                    yield return null;
                }

                Assert.That(redirectTargetHits, Is.EqualTo(0), "redirectLimit = 0 must refuse HTTP 302 redirect target.");
                Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(1), "302 refusal must cleanly fall back to IVoiceProvider.");
                voiceManager.Stop();

                // (iii) Non-loopback neuralTtsUrl rejects external request and falls back to IVoiceProvider
                voiceManager.UpdateSettings(
                    new CompanionSettingsDto { ttsEnabled = true },
                    new DesktopSettingsDto
                    {
                        neuralTtsEnabled = true,
                        neuralTtsUrl = "http://203.0.113.10:5002/v1/audio/speech"
                    });

                LogAssert.Expect(LogType.Warning, new Regex("Rejected non-loopback neural TTS URL"));
                voiceManager.Speak("External rejection test");
                Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(2));
            }
            finally
            {
                voiceManager.Shutdown();
                StopAndDisposeHttpListener(listener, cts, serverThread);
            }

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DesktopVoiceManager_VoiceVoxPipeline_SynthesizesJapanese_DrivesPhonemeLipSync_AndRefuses302()
        {
            yield return LoadCompanionSceneAndWait();

            MiyukiUnityBridge bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);
            Vrm10Instance vrm = bridge.ActiveVrmInstance;
            Assert.That(vrm, Is.Not.Null);

            int port = GetFreeLoopbackPort();
            string basePrefix = $"http://127.0.0.1:{port}/";
            byte[] wavPayload = BuildSinePcm16Wav(sampleRate: 24000, durationSeconds: 0.45f);
            int redirectTargetHits = 0;
            int speakersCalls = 0;
            int audioQueryCalls = 0;
            int synthesisCalls = 0;
            string observedSpeakerParam = string.Empty;

            const string speakersJson =
                "[{\"name\":\"WhiteCUL\",\"speaker_uuid\":\"wc\",\"styles\":[{\"name\":\"ノーマル\",\"id\":23},{\"name\":\"たのしい\",\"id\":24}]}," +
                "{\"name\":\"九州そら\",\"speaker_uuid\":\"ks\",\"styles\":[{\"name\":\"ノーマル\",\"id\":16}]}," +
                "{\"name\":\"四国めたん\",\"speaker_uuid\":\"sm\",\"styles\":[{\"name\":\"ノーマル\",\"id\":2}]}]";

            const string audioQueryJson =
                "{" +
                "\"accent_phrases\":[{" +
                "\"moras\":[" +
                "{\"text\":\"オ\",\"consonant\":null,\"consonant_length\":null,\"vowel\":\"o\",\"vowel_length\":0.10}," +
                "{\"text\":\"ハ\",\"consonant\":\"h\",\"consonant_length\":0.03,\"vowel\":\"a\",\"vowel_length\":0.12}," +
                "{\"text\":\"ヨ\",\"consonant\":\"y\",\"consonant_length\":0.02,\"vowel\":\"o\",\"vowel_length\":0.12}" +
                "],\"pause_mora\":null}]," +
                "\"speedScale\":1.0,\"pitchScale\":0.0,\"intonationScale\":1.0,\"volumeScale\":1.0,\"prePhonemeLength\":0.02,\"postPhonemeLength\":0.04" +
                "}";

            var listener = new HttpListener();
            listener.Prefixes.Add(basePrefix);
            listener.Start();

            using var cts = new CancellationTokenSource();
            Thread serverThread = new Thread(() =>
            {
                while (!cts.IsCancellationRequested)
                {
                    HttpListenerContext httpCtx;
                    try
                    {
                        httpCtx = listener.GetContext();
                    }
                    catch
                    {
                        break;
                    }

                    string path = httpCtx.Request.Url.AbsolutePath;
                    if (string.Equals(path, "/speakers", StringComparison.OrdinalIgnoreCase))
                    {
                        Interlocked.Increment(ref speakersCalls);
                        byte[] bytes = Encoding.UTF8.GetBytes(speakersJson);
                        httpCtx.Response.StatusCode = 200;
                        httpCtx.Response.ContentType = "application/json; charset=utf-8";
                        httpCtx.Response.ContentLength64 = bytes.Length;
                        httpCtx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    }
                    else if (string.Equals(path, "/audio_query", StringComparison.OrdinalIgnoreCase))
                    {
                        Interlocked.Increment(ref audioQueryCalls);
                        observedSpeakerParam = httpCtx.Request.QueryString["speaker"] ?? string.Empty;
                        byte[] bytes = Encoding.UTF8.GetBytes(audioQueryJson);
                        httpCtx.Response.StatusCode = 200;
                        httpCtx.Response.ContentType = "application/json; charset=utf-8";
                        httpCtx.Response.ContentLength64 = bytes.Length;
                        httpCtx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    }
                    else if (string.Equals(path, "/synthesis", StringComparison.OrdinalIgnoreCase))
                    {
                        Interlocked.Increment(ref synthesisCalls);
                        httpCtx.Response.StatusCode = 200;
                        httpCtx.Response.ContentType = "audio/wav";
                        httpCtx.Response.ContentLength64 = wavPayload.Length;
                        httpCtx.Response.OutputStream.Write(wavPayload, 0, wavPayload.Length);
                    }
                    else if (string.Equals(path, "/redirect/speakers", StringComparison.OrdinalIgnoreCase))
                    {
                        httpCtx.Response.StatusCode = 302;
                        httpCtx.Response.RedirectLocation = $"{basePrefix}redirected-target";
                    }
                    else if (string.Equals(path, "/redirected-target", StringComparison.OrdinalIgnoreCase))
                    {
                        Interlocked.Increment(ref redirectTargetHits);
                        httpCtx.Response.StatusCode = 200;
                    }
                    else
                    {
                        httpCtx.Response.StatusCode = 404;
                    }

                    httpCtx.Response.OutputStream.Close();
                }
            })
            { IsBackground = true };
            serverThread.Start();

            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var context = new CompanionContext(clock, bus, bridge);
            var mockVoice = new MockVoiceProvider();
            var voiceManager = new DesktopVoiceManager(
                mockVoice,
                companionSettings: new CompanionSettingsDto { ttsEnabled = true },
                desktopSettings: new DesktopSettingsDto
                {
                    voiceLanguage = "ja",
                    japaneseVoicePreset = "whitecul",
                    emotionProsodyEnabled = true,
                    autoManageVoiceEngines = false,
                    neuralTtsEnabled = true,
                    voiceVoxUrl = basePrefix.TrimEnd('/')
                });
            voiceManager.Initialize(context);

            try
            {
                // 1) Publish bilingual speech event -> triggers VOICEVOX /speakers -> /audio_query -> /synthesis
                bus.Publish(new CompanionSpeechRequestedEvent(
                    "Good morning!",
                    emotion: "happy",
                    gesture: "Wave",
                    speakVoice: true,
                    isAmbient: false,
                    spokenJapaneseText: "おはようございます。"));

                float waitDeadline = Time.realtimeSinceStartup + 4.0f;
                while (voiceManager.ActiveAudioClip == null && Time.realtimeSinceStartup < waitDeadline)
                {
                    voiceManager.Tick(Time.deltaTime);
                    yield return null;
                }

                Assert.That(speakersCalls, Is.EqualTo(1));
                Assert.That(audioQueryCalls, Is.EqualTo(1));
                Assert.That(synthesisCalls, Is.EqualTo(1));
                Assert.That(observedSpeakerParam, Is.EqualTo("24"), "WhiteCUL happy emotion must select style ID 24 (たのしい).");
                Assert.That(voiceManager.ActiveAudioClip, Is.Not.Null);
                Assert.That(voiceManager.ActivePhonemeTimeline, Is.Not.Null);
                Assert.That(voiceManager.ActivePhonemeTimeline.Count, Is.GreaterThan(0));
                Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(0));
                Assert.That(bridge.IsSpeaking, Is.True);

                // Tick during playback and verify phoneme visemes drive VRM Runtime Expression
                float maxVisemeWeight = 0f;
                float sampleEnd = Time.realtimeSinceStartup + 0.35f;
                while (voiceManager.IsSpeaking && Time.realtimeSinceStartup < sampleEnd)
                {
                    voiceManager.Tick(Time.deltaTime);
                    yield return null;
                    float wOh = vrm.Runtime.Expression.GetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.oh));
                    float wAa = vrm.Runtime.Expression.GetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.aa));
                    maxVisemeWeight = Mathf.Max(maxVisemeWeight, Mathf.Max(wOh, wAa));
                }
                Assert.That(maxVisemeWeight, Is.GreaterThan(0.3f), "Phoneme timeline must drive VRM oh/aa mouth visemes.");

                voiceManager.Stop();
                voiceManager.Tick(Time.deltaTime);
                yield return null;
                Assert.That(voiceManager.ActiveAudioClip, Is.Null);
                Assert.That(voiceManager.ActivePhonemeTimeline, Is.Null);
                Assert.That(bridge.IsSpeaking, Is.False);

                // 2) 302 redirect on /redirect/speakers refused cleanly (redirectLimit = 0) and falls back to SAPI
                voiceManager.UpdateSettings(
                    new CompanionSettingsDto { ttsEnabled = true },
                    new DesktopSettingsDto
                    {
                        voiceLanguage = "ja",
                        autoManageVoiceEngines = false,
                        neuralTtsEnabled = true,
                        voiceVoxUrl = $"{basePrefix}redirect"
                    });

                LogAssert.Expect(LogType.Warning, new Regex("Neural TTS request failed"));
                voiceManager.Speak("Good morning!", isAmbient: false, emotion: "neutral", spokenJapaneseText: "おはようございます。");

                float redirDeadline = Time.realtimeSinceStartup + 3.0f;
                while (mockVoice.SpeakCallCount < 1 && Time.realtimeSinceStartup < redirDeadline)
                {
                    voiceManager.Tick(Time.deltaTime);
                    yield return null;
                }

                Assert.That(redirectTargetHits, Is.EqualTo(0), "redirectLimit = 0 must refuse HTTP 302 redirect target.");
                Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(1));
                Assert.That(mockVoice.LastSpokenText, Is.EqualTo("Good morning!"));
            }
            finally
            {
                voiceManager.Shutdown();
                StopAndDisposeHttpListener(listener, cts, serverThread);
            }

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DesktopVoiceManager_UpdateSettings_CancelsInFlightNeuralPipeline_AndSendsSingleProsodyKokoroJson()
        {
            yield return LoadCompanionSceneAndWait();

            MiyukiUnityBridge bridge = UnityEngine.Object.FindAnyObjectByType<MiyukiUnityBridge>();
            Assert.That(bridge, Is.Not.Null);

            int port = GetFreeLoopbackPort();
            string basePrefix = $"http://127.0.0.1:{port}/";
            byte[] wavPayload = BuildSinePcm16Wav(sampleRate: 24000, durationSeconds: 0.25f);
            string capturedKokoroBody = null;
            int audioQueryCalls = 0;
            int synthesisCalls = 0;

            var listener = new HttpListener();
            listener.Prefixes.Add(basePrefix);
            listener.Start();

            using var cts = new CancellationTokenSource();
            Task serverTask = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    HttpListenerContext httpCtx;
                    try
                    {
                        httpCtx = await listener.GetContextAsync();
                    }
                    catch
                    {
                        break;
                    }

                    string path = httpCtx.Request.Url.AbsolutePath;
                    try
                    {
                        if (string.Equals(path, "/v1/audio/speech", StringComparison.OrdinalIgnoreCase))
                        {
                            using (var reader = new StreamReader(httpCtx.Request.InputStream, Encoding.UTF8))
                            {
                                capturedKokoroBody = await reader.ReadToEndAsync();
                            }

                            if (httpCtx.Request.Headers["X-Delay"] == null && capturedKokoroBody.Contains("DELAY_TEST"))
                            {
                                await Task.Delay(250, cts.Token);
                            }

                            httpCtx.Response.StatusCode = 200;
                            httpCtx.Response.ContentType = "audio/wav";
                            httpCtx.Response.ContentLength64 = wavPayload.Length;
                            await httpCtx.Response.OutputStream.WriteAsync(wavPayload, 0, wavPayload.Length, cts.Token);
                        }
                        else if (string.Equals(path, "/speakers", StringComparison.OrdinalIgnoreCase))
                        {
                            await Task.Delay(220, cts.Token);
                            byte[] bytes = Encoding.UTF8.GetBytes("[{\"name\":\"WhiteCUL\",\"speaker_uuid\":\"wc\",\"styles\":[{\"name\":\"ノーマル\",\"id\":23}]}]");
                            httpCtx.Response.StatusCode = 200;
                            httpCtx.Response.ContentType = "application/json; charset=utf-8";
                            httpCtx.Response.ContentLength64 = bytes.Length;
                            await httpCtx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length, cts.Token);
                        }
                        else if (string.Equals(path, "/audio_query", StringComparison.OrdinalIgnoreCase))
                        {
                            Interlocked.Increment(ref audioQueryCalls);
                            httpCtx.Response.StatusCode = 200;
                            byte[] okBytes = Encoding.UTF8.GetBytes("{}");
                            await httpCtx.Response.OutputStream.WriteAsync(okBytes, 0, okBytes.Length, cts.Token);
                        }
                        else if (string.Equals(path, "/synthesis", StringComparison.OrdinalIgnoreCase))
                        {
                            Interlocked.Increment(ref synthesisCalls);
                            httpCtx.Response.StatusCode = 200;
                            await httpCtx.Response.OutputStream.WriteAsync(wavPayload, 0, wavPayload.Length, cts.Token);
                        }
                        else
                        {
                            httpCtx.Response.StatusCode = 404;
                        }

                        httpCtx.Response.OutputStream.Close();
                    }
                    catch
                    {
                        // Client aborted request mid-flight as expected during cancellation test
                    }
                }
            });

            var clock = new SystemClock();
            var bus = new CompanionEventBus();
            var context = new CompanionContext(clock, bus, bridge);
            var mockVoice = new MockVoiceProvider();
            var voiceManager = new DesktopVoiceManager(
                mockVoice,
                companionSettings: new CompanionSettingsDto { ttsEnabled = true, speechRate = 1.0f },
                desktopSettings: new DesktopSettingsDto
                {
                    voiceLanguage = "en",
                    englishVoicePreset = "miyuki_warm",
                    emotionProsodyEnabled = false,
                    autoManageVoiceEngines = false,
                    neuralTtsEnabled = true,
                    neuralTtsUrl = $"{basePrefix}v1/audio/speech",
                    voiceVoxUrl = basePrefix.TrimEnd('/')
                });
            voiceManager.Initialize(context);

            try
            {
                // 1) Verify live Kokoro payload sends apply_emotion_prosody=false and neutral speed when emotionProsodyEnabled=false
                voiceManager.Speak("Prosody check", isAmbient: false, emotion: "happy");
                float deadline = Time.realtimeSinceStartup + 3.0f;
                while (voiceManager.ActiveAudioClip == null && Time.realtimeSinceStartup < deadline)
                {
                    voiceManager.Tick(Time.deltaTime);
                    yield return null;
                }
                Assert.That(voiceManager.ActiveAudioClip, Is.Not.Null);
                Assert.That(capturedKokoroBody, Is.Not.Null);
                Assert.That(MiniJson.TryDeserialize(capturedKokoroBody, out object rawKokoro, out _), Is.True);
                var kokoroDict = (Dictionary<string, object>)rawKokoro;
                Assert.That(kokoroDict["apply_emotion_prosody"], Is.EqualTo(false));
                Assert.That(kokoroDict["emotion"], Is.EqualTo("neutral"));
                Assert.That(Convert.ToDouble(kokoroDict["speed"]), Is.EqualTo(1.0).Within(0.001));
                voiceManager.Stop();
                voiceManager.Tick(Time.deltaTime);

                // 2) Cancel in-flight Kokoro request via UpdateSettings(ttsEnabled = false)
                voiceManager.Speak("DELAY_TEST cancel me", isAmbient: false, emotion: "neutral");
                Assert.That(voiceManager.IsSpeaking, Is.True);
                yield return null;

                voiceManager.UpdateSettings(
                    new CompanionSettingsDto { ttsEnabled = false, speechRate = 1.0f },
                    new DesktopSettingsDto
                    {
                        voiceLanguage = "en",
                        autoManageVoiceEngines = false,
                        neuralTtsEnabled = true,
                        neuralTtsUrl = $"{basePrefix}v1/audio/speech",
                        voiceVoxUrl = basePrefix.TrimEnd('/')
                    });
                Assert.That(voiceManager.IsSpeaking, Is.False);

                float waitEnd = Time.realtimeSinceStartup + 0.35f;
                while (Time.realtimeSinceStartup < waitEnd)
                {
                    voiceManager.Tick(Time.deltaTime);
                    yield return null;
                }
                Assert.That(voiceManager.IsSpeaking, Is.False);
                Assert.That(voiceManager.ActiveAudioClip, Is.Null);
                Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(0), "Cancelled request must not fall back to SAPI or play.");

                // 3) Cancel in-flight VOICEVOX /speakers stage mid-flight by switching ja -> en
                voiceManager.UpdateSettings(
                    new CompanionSettingsDto { ttsEnabled = true, speechRate = 1.0f },
                    new DesktopSettingsDto
                    {
                        voiceLanguage = "ja",
                        autoManageVoiceEngines = false,
                        neuralTtsEnabled = true,
                        neuralTtsUrl = $"{basePrefix}v1/audio/speech",
                        voiceVoxUrl = basePrefix.TrimEnd('/')
                    });
                voiceManager.Speak("Good morning", isAmbient: false, emotion: "happy", spokenJapaneseText: "おはようございます。");
                Assert.That(voiceManager.IsSpeaking, Is.True);
                yield return null;

                voiceManager.UpdateSettings(
                    new CompanionSettingsDto { ttsEnabled = true, speechRate = 1.0f },
                    new DesktopSettingsDto
                    {
                        voiceLanguage = "en",
                        autoManageVoiceEngines = false,
                        neuralTtsEnabled = true,
                        neuralTtsUrl = $"{basePrefix}v1/audio/speech",
                        voiceVoxUrl = basePrefix.TrimEnd('/')
                    });
                Assert.That(voiceManager.IsSpeaking, Is.False);

                float jaWaitEnd = Time.realtimeSinceStartup + 0.35f;
                while (Time.realtimeSinceStartup < jaWaitEnd)
                {
                    voiceManager.Tick(Time.deltaTime);
                    yield return null;
                }
                Assert.That(audioQueryCalls, Is.EqualTo(0), "Stale VOICEVOX /speakers response must not trigger /audio_query after language switch.");
                Assert.That(synthesisCalls, Is.EqualTo(0));
                Assert.That(voiceManager.ActiveAudioClip, Is.Null);
                Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(0));
            }
            finally
            {
                voiceManager.Shutdown();
                StopAndDisposeHttpListener(listener, cts, null);
                try { serverTask.Wait(500); } catch { }
            }

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DesktopCompanionApp_EndToEndBaseV1_BootsInitializesChatClipboardTasksAndModeSwitch()
        {
            var mockNative = new MockNativeAdapter();
            var mockVoice = new MockVoiceProvider();
            var mockStartup = new MockStartupAdapter();

            _tempStorageDir = Path.Combine(Path.GetTempPath(), "MiyukiM4E2E_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempStorageDir);

            DesktopCompanionApp.StorageRootOverrideForTests = _tempStorageDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = mockNative;
            DesktopCompanionApp.VoiceProviderOverrideForTests = mockVoice;
            DesktopCompanionApp.StartupAdapterOverrideForTests = mockStartup;
            DesktopCompanionApp.AutoInitializeOnAwake = true;

            string prevClipboard = GUIUtility.systemCopyBuffer;
            try
            {
                yield return LoadCompanionSceneAndWait();

                DesktopCompanionApp app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
                Assert.That(app, Is.Not.Null, "MiyukiDesktopRoot with DesktopCompanionApp must exist in DesktopCompanion.unity.");
                Assert.That(app.IsInitialized, Is.True);
                Assert.That(app.Modules.Count, Is.EqualTo(15));
                Assert.That(app.StartupManager.IsStartupEnabled(), Is.False);
                Assert.That(mockStartup.SetCalls, Is.EqualTo(0), "Startup registry must stay untouched by default.");

                // Point LLM to a closed loopback port for deterministic offline fallback verification
                int closedPort = GetFreeLoopbackPort();
                DesktopSettingsDto desk = app.Storage.LoadDesktopSettings();
                desk.lmStudioUrl = $"http://127.0.0.1:{closedPort}";
                app.Storage.SaveDesktopSettings(desk);
                app.CompanionUi.RefreshAllFromStorage();

                Assert.That(File.Exists(Path.Combine(_tempStorageDir, DesktopStateRepository.ChatHistoryFileName)), Is.True);
                int initialCount = app.CompanionUi.GetChatMessageCount();

                // 1) Chat + offline persona fallback + voice + expression/gesture
                app.CompanionUi.OpenChatDrawer();
                var chatTask = app.CompanionUi.SendChatMessageAsync("Hello Miyuki!");
                float deadline = Time.realtimeSinceStartup + 8f;
                while (!chatTask.IsCompleted && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                Assert.That(chatTask.IsCompletedSuccessfully, Is.True, "Chat task should complete cleanly.");
                LlmChatResponse reply = chatTask.Result;
                Assert.That(reply, Is.Not.Null);
                Assert.That(reply.UsedFallback, Is.True);
                Assert.That(reply.CleanText, Is.Not.Empty);
                Assert.That(app.CompanionUi.GetChatMessageCount(), Is.EqualTo(initialCount + 2));
                Assert.That(app.CompanionUi.IsSpeechBubbleVisible, Is.True);
                Assert.That(mockVoice.SpeakCallCount, Is.GreaterThanOrEqualTo(1));
                Assert.That(app.Context.Bridge.CurrentEmotion, Is.EqualTo(reply.Emotion));
                Assert.That(app.Context.Bridge.CurrentGesture, Is.EqualTo(reply.Gesture));

                // 2) #4 On-Click Clipboard Assist
                const string sampleClipboard = "public int Add(int a, int b) => a + b;";
                GUIUtility.systemCopyBuffer = sampleClipboard;
                if (!string.Equals(GUIUtility.systemCopyBuffer, sampleClipboard, StringComparison.Ordinal))
                {
                    ClipboardAssistantService.ClipboardReaderOverrideForTests = () => sampleClipboard;
                }
                var clipTask = app.CompanionUi.TriggerClipboardActionAsync(ClipboardActionMode.ExplainCode);
                deadline = Time.realtimeSinceStartup + 8f;
                while (!clipTask.IsCompleted && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                ClipboardAssistantService.ClipboardReaderOverrideForTests = null;
                Assert.That(clipTask.IsCompletedSuccessfully, Is.True);
                Assert.That(clipTask.Result, Is.True);
                Assert.That(app.CompanionUi.GetChatMessageCount(), Is.EqualTo(initialCount + 4));

                // 3) #3 Tasks & Reminders persistence
                app.CompanionUi.OpenTasksPopover();
                TodoItemDto todo = app.ReminderController.AddTodo("Verify Milestone 4 build");
                CompanionReminderDto rem = app.ReminderController.AddOneOffReminder("Take stretch break", 15);
                Assert.That(todo, Is.Not.Null);
                Assert.That(rem, Is.Not.Null);
                Assert.That(app.ReminderController.Todos.Count, Is.EqualTo(1));
                Assert.That(app.ReminderController.Reminders.Count, Is.EqualTo(1));
                Assert.That(File.Exists(Path.Combine(_tempStorageDir, DesktopStateRepository.TasksAndRemindersFileName)), Is.True);

                // 4) Overlay <-> Studio mode switch
                MiyukiUnityBridge bridge = app.Context.Bridge;
                GameObject room = FindSceneObjectByName("MiyukiStudioRoom");
                Assert.That(room, Is.Not.Null);

                app.WindowController.SetMode(DesktopWindowMode.Studio);
                yield return null;
                Assert.That(app.WindowController.CurrentMode, Is.EqualTo(DesktopWindowMode.Studio));
                Assert.That(bridge.IsOverlayMode, Is.False);
                Assert.That(bridge.MainCamera.allowHDR, Is.True);
                Assert.That(room.activeSelf, Is.True);

                app.WindowController.SetMode(DesktopWindowMode.Overlay);
                yield return null;
                Assert.That(app.WindowController.CurrentMode, Is.EqualTo(DesktopWindowMode.Overlay));
                Assert.That(bridge.IsOverlayMode, Is.True);
                Assert.That(bridge.MainCamera.allowHDR, Is.False);
                Assert.That(bridge.MainCamera.backgroundColor.a, Is.EqualTo(0f).Within(0.001f));
                Assert.That(room.activeSelf, Is.False);

                // 5) Deterministic shutdown & disposal
                app.ShutdownApp();
                yield return null;
                Assert.That(app.IsInitialized, Is.False);
                Assert.That(mockNative.Disposed, Is.True);
                Assert.That(mockVoice.Disposed, Is.True);
            }
            finally
            {
                GUIUtility.systemCopyBuffer = prevClipboard;
            }

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DesktopCompanionApp_MilestoneB_BilingualVoiceSidecarAndLmStudioUi_WorkEndToEnd()
        {
            int port = GetFreeLoopbackPort();
            string basePrefix = $"http://127.0.0.1:{port}/";
            string baseUrl = basePrefix.TrimEnd('/');
            byte[] wavPayload = BuildSinePcm16Wav(sampleRate: 24000, durationSeconds: 0.80f);
            bool lmServerOnline = false;
            int speakersHits = 0;
            int audioQueryHits = 0;
            int synthesisHits = 0;

            const string speakersJson =
                "[{\"name\":\"WhiteCUL\",\"speaker_uuid\":\"wc\",\"styles\":[{\"name\":\"ノーマル\",\"id\":23},{\"name\":\"たのしい\",\"id\":24}]}]";
            const string audioQueryJson =
                "{\"accent_phrases\":[{\"moras\":[{\"text\":\"オ\",\"consonant\":null,\"consonant_length\":null,\"vowel\":\"o\",\"vowel_length\":0.10},{\"text\":\"ハ\",\"consonant\":\"h\",\"consonant_length\":0.03,\"vowel\":\"a\",\"vowel_length\":0.12}],\"pause_mora\":null}],\"speedScale\":1.0,\"pitchScale\":0.0,\"intonationScale\":1.0,\"volumeScale\":1.0,\"prePhonemeLength\":0.02,\"postPhonemeLength\":0.04}";

            var listener = new HttpListener();
            listener.Prefixes.Add(basePrefix);
            listener.Start();

            using var cts = new CancellationTokenSource();
            Thread serverThread = new Thread(() =>
            {
                while (!cts.IsCancellationRequested)
                {
                    HttpListenerContext httpCtx;
                    try
                    {
                        httpCtx = listener.GetContext();
                    }
                    catch
                    {
                        break;
                    }

                    string path = httpCtx.Request.Url.AbsolutePath;
                    try
                    {
                        if (string.Equals(path, "/v1/models", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!lmServerOnline)
                            {
                                httpCtx.Response.StatusCode = 503;
                            }
                            else
                            {
                                byte[] bytes = Encoding.UTF8.GetBytes("{\"data\":[{\"id\":\"google/gemma-4-e2b\"}]}");
                                httpCtx.Response.StatusCode = 200;
                                httpCtx.Response.ContentType = "application/json";
                                httpCtx.Response.ContentLength64 = bytes.Length;
                                httpCtx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                            }
                        }
                        else if (string.Equals(path, "/v1/chat/completions", StringComparison.OrdinalIgnoreCase))
                        {
                            string ssePayload =
                                "data: {\"choices\":[{\"delta\":{\"content\":\"[emotion:happy][gesture:Wave][jp:おはようございます。深雪です。] Good morning! \"}}]}\n\n" +
                                "data: {\"choices\":[{\"delta\":{\"content\":\"Ready to focus together.\"}}]}\n\n" +
                                "data: [DONE]\n\n";
                            byte[] bytes = Encoding.UTF8.GetBytes(ssePayload);
                            httpCtx.Response.StatusCode = 200;
                            httpCtx.Response.ContentType = "text/event-stream; charset=utf-8";
                            httpCtx.Response.ContentLength64 = bytes.Length;
                            httpCtx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                        }
                        else if (string.Equals(path, "/speakers", StringComparison.OrdinalIgnoreCase))
                        {
                            Interlocked.Increment(ref speakersHits);
                            byte[] bytes = Encoding.UTF8.GetBytes(speakersJson);
                            httpCtx.Response.StatusCode = 200;
                            httpCtx.Response.ContentType = "application/json; charset=utf-8";
                            httpCtx.Response.ContentLength64 = bytes.Length;
                            httpCtx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                        }
                        else if (string.Equals(path, "/audio_query", StringComparison.OrdinalIgnoreCase))
                        {
                            Interlocked.Increment(ref audioQueryHits);
                            byte[] bytes = Encoding.UTF8.GetBytes(audioQueryJson);
                            httpCtx.Response.StatusCode = 200;
                            httpCtx.Response.ContentType = "application/json; charset=utf-8";
                            httpCtx.Response.ContentLength64 = bytes.Length;
                            httpCtx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                        }
                        else if (string.Equals(path, "/synthesis", StringComparison.OrdinalIgnoreCase))
                        {
                            Interlocked.Increment(ref synthesisHits);
                            httpCtx.Response.StatusCode = 200;
                            httpCtx.Response.ContentType = "audio/wav";
                            httpCtx.Response.ContentLength64 = wavPayload.Length;
                            httpCtx.Response.OutputStream.Write(wavPayload, 0, wavPayload.Length);
                        }
                        else
                        {
                            httpCtx.Response.StatusCode = 404;
                        }

                        httpCtx.Response.OutputStream.Close();
                    }
                    catch
                    {
                        // Ignore aborted test sockets
                    }
                }
            })
            { IsBackground = true };
            serverThread.Start();

            _tempStorageDir = Path.Combine(Path.GetTempPath(), "MiyukiBE2E_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempStorageDir);

            // Seed loopback ports before app initialization so boot stays strictly on test listener
            var seedRepo = new DesktopStateRepository(_tempStorageDir, new DpapiCryptoProvider());
            seedRepo.SaveDesktopSettings(new DesktopSettingsDto
            {
                lmStudioUrl = baseUrl,
                voiceVoxUrl = baseUrl,
                neuralTtsUrl = $"{baseUrl}/v1/audio/speech",
                autoStartLmStudio = false,
                autoManageVoiceEngines = true,
                voiceLanguage = "en"
            });

            var mockNative = new MockNativeAdapter();
            var mockVoice = new MockVoiceProvider();
            var mockStartup = new MockStartupAdapter();
            var mockSidecar = new MockSidecarModule();
            var mockLmMgr = new MockLmStudioManager(() => lmServerOnline = true);

            DesktopCompanionApp.StorageRootOverrideForTests = _tempStorageDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = mockNative;
            DesktopCompanionApp.VoiceProviderOverrideForTests = mockVoice;
            DesktopCompanionApp.StartupAdapterOverrideForTests = mockStartup;
            DesktopCompanionApp.SidecarManagerOverrideForTests = mockSidecar;
            DesktopCompanionApp.LmStudioManagerOverrideForTests = mockLmMgr;
            DesktopCompanionApp.AutoInitializeOnAwake = true;

            try
            {
                yield return LoadCompanionSceneAndWait();

                DesktopCompanionApp app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
                Assert.That(app, Is.Not.Null);
                Assert.That(app.IsInitialized, Is.True);
                Assert.That(app.Modules.Count, Is.EqualTo(15));
                Assert.That(app.VoiceSidecarManager, Is.SameAs(mockSidecar));
                Assert.That(app.LmStudioManager, Is.SameAs(mockLmMgr));
                Assert.That(app.Storage.LoadDesktopSettings().autoStartLmStudio, Is.False);
                Assert.That(mockLmMgr.StartServerCalls, Is.EqualTo(0), "autoStartLmStudio=false must not launch LM Studio on boot.");

                // Connect LM Studio via UI action
                app.CompanionUi.OpenChatDrawer();
                Assert.That(app.CompanionUi.View.ChatConnectLlmButton.gameObject.activeSelf, Is.True);

                var connectTask = app.CompanionUi.ConnectAndLoadLmStudioAsync();
                float connectDeadline = Time.realtimeSinceStartup + 5f;
                while (!connectTask.IsCompleted && Time.realtimeSinceStartup < connectDeadline)
                {
                    yield return null;
                }
                Assert.That(connectTask.IsCompletedSuccessfully, Is.True);
                Assert.That(connectTask.Result.Success, Is.True);
                Assert.That(mockLmMgr.StartServerCalls, Is.EqualTo(1));
                Assert.That(app.CompanionUi.View.ChatStatusBadgeText.text, Is.EqualTo("LM Studio (google/gemma-4-e2b)"));
                Assert.That(app.CompanionUi.View.ChatConnectLlmButton.gameObject.activeSelf, Is.False);

                // Toggle EN -> JP from Hover Dock -> configures sidecar to Japanese and updates readout
                app.CompanionUi.View.DockLangButton.onClick.Invoke();
                Assert.That(app.Storage.LoadDesktopSettings().voiceLanguage, Is.EqualTo("ja"));
                Assert.That(app.CompanionUi.View.DockLangLabel.text, Is.EqualTo("JP"));
                Assert.That(mockSidecar.ActiveLanguage, Is.EqualTo(VoiceLanguage.Japanese));
                Assert.That(mockSidecar.ActiveStatus, Is.EqualTo(VoiceEngineStatus.Ready));
                Assert.That(app.CompanionUi.View.VoiceEngineStatusText.text, Is.EqualTo("VOICEVOX Ready (WhiteCUL)"));

                // Send chat -> SSE returns [jp:...] + English subtitle; UI shows English while VOICEVOX speaks Japanese
                var chatTask = app.CompanionUi.SendChatMessageAsync("Good morning!");
                float chatDeadline = Time.realtimeSinceStartup + 6f;
                while (!chatTask.IsCompleted && Time.realtimeSinceStartup < chatDeadline)
                {
                    yield return null;
                }
                Assert.That(chatTask.IsCompletedSuccessfully, Is.True);
                LlmChatResponse reply = chatTask.Result;
                Assert.That(reply, Is.Not.Null);
                Assert.That(reply.UsedFallback, Is.False);
                Assert.That(reply.CleanText, Is.EqualTo("Good morning! Ready to focus together."));
                Assert.That(reply.SpokenJapaneseText, Is.EqualTo("おはようございます。深雪です。"));
                Assert.That(app.CompanionUi.View.SpeechBodyText.text, Is.EqualTo("Good morning! Ready to focus together."));

                float voiceDeadline = Time.realtimeSinceStartup + 5f;
                while (app.VoiceManager.ActiveAudioClip == null && Time.realtimeSinceStartup < voiceDeadline)
                {
                    yield return null;
                }

                Assert.That(speakersHits, Is.EqualTo(1));
                Assert.That(audioQueryHits, Is.EqualTo(1));
                Assert.That(synthesisHits, Is.EqualTo(1));
                Assert.That(app.VoiceManager.ActiveAudioClip, Is.Not.Null);
                Assert.That(app.VoiceManager.ActivePhonemeTimeline, Is.Not.Null);
                Assert.That(app.VoiceManager.ActivePhonemeTimeline.Count, Is.GreaterThan(0));
                Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(0), "Ready VOICEVOX sidecar must handle speech without SAPI fallback.");

                app.ShutdownApp();
                yield return null;
                Assert.That(app.IsInitialized, Is.False);
                Assert.That(mockSidecar.ShutdownEnginesCalls, Is.GreaterThanOrEqualTo(1));
                Assert.That(mockSidecar.Disposed, Is.True);
            }
            finally
            {
                StopAndDisposeHttpListener(listener, cts, serverThread);
            }

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DesktopCompanionApp_VisualVerification_CapturesOverlayAndStudioPreviews()
        {
            string rendersDir = Environment.GetEnvironmentVariable("MIYUKI_RENDER_OUT_DIR");
            if (string.IsNullOrWhiteSpace(rendersDir))
            {
                rendersDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "renders"));
            }
            string overlayOutPath = Path.Combine(rendersDir, "desktop_overlay_preview.png");
            string studioOutPath = Path.Combine(rendersDir, "desktop_studio_preview.png");

            var mockNative = new MockNativeAdapter();
            var mockVoice = new MockVoiceProvider();
            var mockStartup = new MockStartupAdapter();

            _tempStorageDir = Path.Combine(Path.GetTempPath(), "MiyukiM4Visual_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempStorageDir);

            DesktopCompanionApp.StorageRootOverrideForTests = _tempStorageDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = mockNative;
            DesktopCompanionApp.VoiceProviderOverrideForTests = mockVoice;
            DesktopCompanionApp.StartupAdapterOverrideForTests = mockStartup;
            DesktopCompanionApp.AutoInitializeOnAwake = true;

            yield return LoadCompanionSceneAndWait();

            DesktopCompanionApp app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            Assert.That(app, Is.Not.Null);
            Assert.That(app.IsInitialized, Is.True);

            int closedPort = GetFreeLoopbackPort();
            DesktopSettingsDto desk = app.Storage.LoadDesktopSettings();
            desk.lmStudioUrl = $"http://127.0.0.1:{closedPort}";
            app.Storage.SaveDesktopSettings(desk);
            app.CompanionUi.RefreshAllFromStorage();

            MiyukiUnityBridge bridge = app.Context.Bridge;
            Camera mainCam = bridge.MainCamera;
            Assert.That(mainCam, Is.Not.Null);

            // -----------------------------------------------------------------
            // 1) Overlay Mode Preview (460x640, transparent RGBA background)
            // -----------------------------------------------------------------
            app.WindowController.SetMode(DesktopWindowMode.Overlay);
            app.CompanionUi.CloseAllDrawers();
            app.CompanionUi.SetHoverDockPinned(true);
            bridge.SetExpression("happy");
            bridge.SetGesture("Wave", 8.0f);
            app.CompanionUi.ShowSpeechBubble(
                "Good day! Local desktop companion mode is active and ready whenever you need me.",
                "happy",
                "Wave",
                autoHide: false);

            float waveWaitEnd = Time.realtimeSinceStartup + 0.85f;
            while (Time.realtimeSinceStartup < waveWaitEnd)
            {
                yield return null;
            }

            Texture2D overlayTex = null;
            yield return CaptureCameraToTextureCoroutine(mainCam, 460, 640, tex => overlayTex = tex);
            Assert.That(overlayTex, Is.Not.Null);

            try
            {
                // Assert corner and outer-margin background pixels have alpha == 0
                Assert.That(overlayTex.GetPixel(2, 2).a, Is.LessThanOrEqualTo(0.01f), "Bottom-left corner must be transparent in Overlay Mode.");
                Assert.That(overlayTex.GetPixel(457, 2).a, Is.LessThanOrEqualTo(0.01f), "Bottom-right corner must be transparent in Overlay Mode.");
                Assert.That(overlayTex.GetPixel(2, 637).a, Is.LessThanOrEqualTo(0.01f), "Top-left corner must be transparent in Overlay Mode.");
                Assert.That(overlayTex.GetPixel(457, 637).a, Is.LessThanOrEqualTo(0.01f), "Top-right corner must be transparent in Overlay Mode.");
                Assert.That(overlayTex.GetPixel(8, 320).a, Is.LessThanOrEqualTo(0.01f), "Left margin outside avatar must be transparent.");
                Assert.That(overlayTex.GetPixel(451, 320).a, Is.LessThanOrEqualTo(0.01f), "Right margin outside avatar must be transparent.");

                // Assert opaque avatar pixels and HUD pixels exist
                int avatarOpaque = CountOpaquePixels(overlayTex, 150, 140, 310, 500, 0.5f);
                int dockOpaque = CountOpaquePixels(overlayTex, 40, 10, 420, 54, 0.5f);
                int bubbleOpaque = CountOpaquePixels(overlayTex, 40, 540, 420, 632, 0.5f);
                Assert.That(avatarOpaque, Is.GreaterThan(1000), "Overlay capture must contain opaque avatar pixels.");
                Assert.That(dockOpaque, Is.GreaterThan(500), "Overlay capture must contain opaque Hover Action Dock pixels.");
                Assert.That(bubbleOpaque, Is.GreaterThan(500), "Overlay capture must contain opaque Speech Bubble pixels.");

                SaveTexturePng(overlayTex, overlayOutPath);
                Assert.That(File.Exists(overlayOutPath), Is.True);
            }
            finally
            {
                UnityEngine.Object.Destroy(overlayTex);
            }

            // -----------------------------------------------------------------
            // 2) Studio Mode Preview (960x640, Studio room + URP post + Chat Drawer)
            // -----------------------------------------------------------------
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            app.CompanionUi.OpenChatDrawer();
            var chatTask = app.CompanionUi.SendChatMessageAsync("Hello Miyuki! Let's start a focus session.");
            float deadline = Time.realtimeSinceStartup + 8f;
            while (!chatTask.IsCompleted && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(chatTask.IsCompletedSuccessfully, Is.True);
            app.VoiceManager.Stop();

            bridge.SetExpression("happy");
            bridge.SetGesture("Peace", 8.0f);
            app.CompanionUi.ShowSpeechBubble(
                "Studio Mode active! Post-processing and chat drawer are ready alongside me.",
                "happy",
                "Peace",
                autoHide: false);

            float peaceWaitEnd = Time.realtimeSinceStartup + 0.85f;
            while (Time.realtimeSinceStartup < peaceWaitEnd)
            {
                yield return null;
            }

            Texture2D studioTex = null;
            yield return CaptureCameraToTextureCoroutine(mainCam, 960, 640, tex => studioTex = tex, antiAliasing: 4);
            Assert.That(studioTex, Is.Not.Null);

            try
            {
                Assert.That(studioTex.GetPixel(24, 320).a, Is.GreaterThan(0.95f), "Studio Mode background must be opaque.");
                Assert.That(studioTex.GetPixel(936, 320).a, Is.GreaterThan(0.95f), "Studio Mode right side must be opaque.");
                SaveTexturePng(studioTex, studioOutPath);
                Assert.That(File.Exists(studioOutPath), Is.True);
            }
            finally
            {
                UnityEngine.Object.Destroy(studioTex);
            }

            // -----------------------------------------------------------------
            // 3) High-Res (1440x900, 4x MSAA) Open-Eye Showcase Captures
            // -----------------------------------------------------------------
            string showcaseDir = rendersDir;
            desk.idleAutonomyEnabled = false;
            app.Storage.SaveDesktopSettings(desk);
            app.CompanionUi.RefreshAllFromStorage();
            app.CompanionUi.CloseAllDrawers();
            app.CompanionUi.HideSpeechBubble();
            bridge.SetExpression("neutral");
            bridge.SetBlinkWeight(0f);
            bridge.SetGesture("Idle", 0f);
            bridge.SetCameraPreset("upper");
            bridge.SetEnvironmentPreset("Studio Dark");
            float waitUpper = Time.realtimeSinceStartup + 1.5f;
            while (Time.realtimeSinceStartup < waitUpper) yield return null;

            Texture2D showcaseUpperTex = null;
            yield return CaptureCameraToTextureCoroutine(mainCam, 1440, 900, tex => showcaseUpperTex = tex, antiAliasing: 4);
            try { SaveTexturePng(showcaseUpperTex, Path.Combine(showcaseDir, "unity_upgraded_studio_upper.png")); }
            finally { UnityEngine.Object.Destroy(showcaseUpperTex); }

            bridge.SetCameraPreset("face");
            bridge.SetExpression("neutral");
            bridge.SetBlinkWeight(0f);
            float waitFace = Time.realtimeSinceStartup + 1.6f;
            while (Time.realtimeSinceStartup < waitFace) yield return null;

            Texture2D showcaseFaceTex = null;
            yield return CaptureCameraToTextureCoroutine(mainCam, 1440, 900, tex => showcaseFaceTex = tex, antiAliasing: 4);
            try { SaveTexturePng(showcaseFaceTex, Path.Combine(showcaseDir, "unity_upgraded_studio_face.png")); }
            finally { UnityEngine.Object.Destroy(showcaseFaceTex); }

            bridge.SetCameraPreset("upper");
            bridge.SetEnvironmentPreset("Sunset Warmth");
            bridge.SetGesture("Peace", 5.0f);
            float waitSunset = Time.realtimeSinceStartup + 1.5f;
            while (Time.realtimeSinceStartup < waitSunset) yield return null;

            Texture2D showcaseSunsetTex = null;
            yield return CaptureCameraToTextureCoroutine(mainCam, 1440, 900, tex => showcaseSunsetTex = tex, antiAliasing: 4);
            try { SaveTexturePng(showcaseSunsetTex, Path.Combine(showcaseDir, "unity_upgraded_studio_sunset.png")); }
            finally { UnityEngine.Object.Destroy(showcaseSunsetTex); }

            LogAssert.NoUnexpectedReceived();
        }

        private static IEnumerator CaptureCameraToTextureCoroutine(
            Camera cam,
            int width,
            int height,
            Action<Texture2D> onCaptured,
            int antiAliasing = 1)
        {
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = Math.Max(1, antiAliasing)
            };
            rt.Create();

            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            try
            {
                cam.targetTexture = rt;
                Canvas.ForceUpdateCanvases();
                yield return null;
                Canvas.ForceUpdateCanvases();
                cam.Render();
                RenderTexture.active = rt;

                var tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                onCaptured?.Invoke(tex);
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
        }

        private static int CountOpaquePixels(Texture2D tex, int xMin, int yMin, int xMax, int yMax, float alphaThreshold)
        {
            int count = 0;
            int minX = Mathf.Clamp(xMin, 0, tex.width - 1);
            int maxX = Mathf.Clamp(xMax, 0, tex.width - 1);
            int minY = Mathf.Clamp(yMin, 0, tex.height - 1);
            int maxY = Mathf.Clamp(yMax, 0, tex.height - 1);

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    if (tex.GetPixel(x, y).a > alphaThreshold) count++;
                }
            }

            return count;
        }

        private static void SaveTexturePng(Texture2D tex, string fullPath)
        {
            string dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            byte[] pngBytes = ImageConversion.EncodeToPNG(tex);
            File.WriteAllBytes(fullPath, pngBytes);
        }

        private static GameObject FindSceneObjectByName(string name)
        {
            GameObject[] roots = SceneManager.GetActiveScene().GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (string.Equals(roots[i].name, name, StringComparison.Ordinal))
                {
                    return roots[i];
                }
            }
            return null;
        }

        private static IEnumerator LoadCompanionSceneAndWait()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("Assets/Scenes/DesktopCompanion.unity", LoadSceneMode.Single);
            Assert.That(loadOp, Is.Not.Null);
            while (!loadOp.isDone)
            {
                yield return null;
            }

            for (int i = 0; i < 6; i++)
            {
                yield return null;
            }
        }

        private static Vector2Int ScreenToClientPoint(Camera cam, Vector3 worldPos, int clientW, int clientH)
        {
            Vector3 sp = cam.WorldToScreenPoint(worldPos);
            int cx = Mathf.RoundToInt(sp.x * (clientW / (float)Mathf.Max(1, cam.pixelWidth)));
            int cy = Mathf.RoundToInt((clientH - 1f) - sp.y * (clientH / (float)Mathf.Max(1, cam.pixelHeight)));
            return new Vector2Int(cx, cy);
        }

        private static void SetMouseCursorInsideWindow(MockNativeAdapter native, Vector2Int clientPos)
        {
            native.UseCustomScreenCursor = false;
            native.CursorClientX = clientPos.x;
            native.CursorClientY = clientPos.y;
        }

        private static IEnumerator SimulateMouseClick(Mouse mouse, DesktopCursorAndTouchController controller, Action whileHeld = null)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { buttons = 1 });
            InputSystem.Update();
            controller.Tick(0.016f);
            yield return null;

            whileHeld?.Invoke();
            controller.Tick(0.016f);

            InputSystem.QueueStateEvent(mouse, new MouseState { buttons = 0 });
            InputSystem.Update();
            controller.Tick(0.016f);
        }

        private static IEnumerator BeginDragPastThreshold(
            Mouse mouse,
            MockNativeAdapter native,
            DesktopCursorAndTouchController controller,
            DesktopWindowController winController,
            Vector2Int startClient)
        {
            SetMouseCursorInsideWindow(native, startClient);
            winController.Tick(0.016f);

            InputSystem.QueueStateEvent(mouse, new MouseState { buttons = 1 });
            InputSystem.Update();
            controller.Tick(0.016f);
            yield return null;

            WindowRect r = native.GetWindowRect();
            native.UseCustomScreenCursor = true;
            native.CustomScreenCursor = new Vector2Int(r.X + startClient.x + 20, r.Y + startClient.y + 20);
            InputSystem.QueueStateEvent(mouse, new MouseState { buttons = 1 });
            InputSystem.Update();
            controller.Tick(0.016f);
            Assert.That(controller.IsDragging, Is.True);
        }

        private static void ReleaseMouseButton(Mouse mouse, DesktopCursorAndTouchController controller)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { buttons = 0 });
            InputSystem.Update();
            controller.Tick(0.016f);
        }

        private static GameObject CreateBlockingUiButton(out Vector2 screenPos, int canvasW, int canvasH, Vector3 desiredScreenPos)
        {
            var canvasGo = new GameObject("TestUiBlockerCanvas");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasGo.AddComponent<GraphicRaycaster>();

            var btnGo = new GameObject("TestBlockingButton");
            btnGo.transform.SetParent(canvasGo.transform, false);
            var img = btnGo.AddComponent<Image>();
            img.raycastTarget = true;
            var btn = btnGo.AddComponent<Button>();
            btn.interactable = true;

            RectTransform rt = btnGo.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            screenPos = new Vector2(desiredScreenPos.x, desiredScreenPos.y);
            return canvasGo;
        }

        private static int GetFreeLoopbackPort()
        {
            var tcp = new TcpListener(IPAddress.Loopback, 0);
            tcp.Start();
            int port = ((IPEndPoint)tcp.LocalEndpoint).Port;
            tcp.Stop();
            return port;
        }

        private static byte[] BuildSinePcm16Wav(int sampleRate, float durationSeconds)
        {
            int sampleCount = Mathf.Max(160, Mathf.RoundToInt(sampleRate * durationSeconds));
            using var ms = new MemoryStream(44 + sampleCount * 2);
            using var bw = new BinaryWriter(ms, Encoding.ASCII);

            int dataSize = sampleCount * 2;
            bw.Write(Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + dataSize);
            bw.Write(Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((ushort)1);
            bw.Write((ushort)1);
            bw.Write(sampleRate);
            bw.Write(sampleRate * 2);
            bw.Write((ushort)2);
            bw.Write((ushort)16);
            bw.Write(Encoding.ASCII.GetBytes("data"));
            bw.Write(dataSize);

            for (int i = 0; i < sampleCount; i++)
            {
                double t = i / (double)sampleRate;
                short sample = (short)(Math.Sin(2.0 * Math.PI * 440.0 * t) * 16000.0);
                bw.Write(sample);
            }

            bw.Flush();
            return ms.ToArray();
        }

        [UnityTest]
        public IEnumerator SmoothInteraction_BridgeLivelinessTransitionsSpringColliderAndUi_WorkEndToEnd()
        {
            var mockNative = new MockNativeAdapter();
            var mockVoice = new MockVoiceProvider();
            var mockStartup = new MockStartupAdapter();

            _tempStorageDir = Path.Combine(Path.GetTempPath(), "MiyukiSmoothPlay_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempStorageDir);

            DesktopCompanionApp.StorageRootOverrideForTests = _tempStorageDir;
            DesktopCompanionApp.WindowAdapterOverrideForTests = mockNative;
            DesktopCompanionApp.VoiceProviderOverrideForTests = mockVoice;
            DesktopCompanionApp.StartupAdapterOverrideForTests = mockStartup;
            DesktopCompanionApp.AutoInitializeOnAwake = true;

            yield return LoadCompanionSceneAndWait();

            DesktopCompanionApp app = UnityEngine.Object.FindAnyObjectByType<DesktopCompanionApp>();
            MiyukiUnityBridge bridge = app != null ? app.Context?.Bridge : null;
            Vrm10Instance vrm = bridge != null ? bridge.ActiveVrmInstance : null;
            Assert.That(app, Is.Not.Null);
            Assert.That(bridge, Is.Not.Null);
            Assert.That(vrm, Is.Not.Null);

            // 1. Touch VRM10SpringBoneCollider exists and updates without throwing
            VRM10SpringBoneCollider[] touchColliders = bridge.GetComponentsInChildren<VRM10SpringBoneCollider>(true);
            bool foundTouchCollider = false;
            foreach (var col in touchColliders)
            {
                if (col != null && col.name.IndexOf("MiyukiTouchSpringCollider", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    foundTouchCollider = true;
                    break;
                }
            }
            Assert.That(foundTouchCollider, Is.True, "MiyukiTouchSpringCollider must be registered for hair/skirt touch physics.");
            bridge.SetTouchSpringWorldPoint(bridge.HeadBone != null ? bridge.HeadBone.position : Vector3.up * 1.45f, true);
            yield return null;
            bridge.SetTouchSpringWorldPoint(Vector3.zero, false);

            // 2. TransitionExpression converges smoothly (not instant-snap after 1 frame, reaches ~1 after 0.6s)
            bridge.SetExpression("neutral");
            yield return null;
            bridge.TransitionExpression("happy", 0.16f);
            yield return null;
            float earlyHappy = vrm.Runtime.Expression.GetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.happy));
            Assert.That(earlyHappy, Is.LessThan(0.95f), "TransitionExpression should ease smoothly rather than hard-cut.");

            float deadline = Time.realtimeSinceStartup + 0.85f;
            while (Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            float convergedHappy = vrm.Runtime.Expression.GetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.happy));
            Assert.That(convergedHappy, Is.GreaterThan(0.85f), "TransitionExpression should converge to target weight.");

            // 3. Coarticulated viseme blending + attention/headpat hooks run smoothly
            bridge.SetCoarticulatedVisemeTarget("aa", 0.9f);
            bridge.SetListening(true, 0.6f);
            bridge.SetThinking(true);
            bridge.SetHeadpatStrokeState(true, new Vector2(0.12f, -0.04f));
            bridge.SetWindowDragVelocity(new Vector2(240f, 0f));
            yield return null;
            yield return null;
            float coartAa = vrm.Runtime.Expression.GetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.aa));
            Assert.That(coartAa, Is.GreaterThan(0.05f));

            bridge.SetHeadpatStrokeState(false, Vector2.zero);
            bridge.SetWindowDragVelocity(Vector2.zero);
            bridge.SetListening(false, 0f);
            bridge.SetThinking(false);
            bridge.SetViseme(null, 0f);

            // 4. Interaction Liveliness UI buttons update settings, save, and preserve drawer dimensions
            DesktopUiView view = app.CompanionUi.View;
            Assert.That(view.SettingsDrawerRect.sizeDelta.x, Is.LessThanOrEqualTo(420.5f));
            Assert.That(view.SettingsDrawerRect.sizeDelta.y, Is.LessThanOrEqualTo(460.5f));
            Assert.That(view.LivelinessPresetButtons.ContainsKey("calm"), Is.True);
            Assert.That(view.LivelinessPresetButtons.ContainsKey("natural"), Is.True);
            Assert.That(view.LivelinessPresetButtons.ContainsKey("expressive"), Is.True);

            view.LivelinessPresetButtons["expressive"].onClick.Invoke();
            yield return null;
            Assert.That(app.Storage.LoadCompanionSettings().interactionLiveliness, Is.EqualTo("expressive"));

            view.LivelinessPresetButtons["calm"].onClick.Invoke();
            yield return null;
            Assert.That(app.Storage.LoadCompanionSettings().interactionLiveliness, Is.EqualTo("calm"));

            // 5. Studio Mode switchable backdrop presets ("2.5D Anime Room" <-> "Studio Stage") & grounded shadow
            app.WindowController.SetMode(DesktopWindowMode.Studio);
            yield return null;
            GameObject studioRoom = GameObject.Find("MiyukiStudioRoom");
            Assert.That(studioRoom != null && studioRoom.activeSelf, Is.True);
            Transform animeRoot = studioRoom.transform.Find("AnimeRoomRoot");
            Transform stageRoot = studioRoom.transform.Find("StudioStageRoot");
            Transform farBackdrop = studioRoom.transform.Find("AnimeRoomRoot/FarRoomBackdrop");
            Transform contactShadow = studioRoom.transform.Find("AnimeRoomRoot/RoomFloorAnchor/RoomContactShadow");
            Assert.That(animeRoot, Is.Not.Null);
            Assert.That(stageRoot, Is.Not.Null);
            Assert.That(farBackdrop != null && farBackdrop.forward.z < -0.99f && farBackdrop.right.x < -0.99f, Is.True, "Desktop FarRoomBackdrop quad front normal (-forward) must face +Z (un-mirrored).");
            Assert.That(contactShadow, Is.Not.Null);

            view.BackdropPresetButtons["Studio Stage"].onClick.Invoke();
            yield return null;
            Assert.That(bridge.CurrentBackdropPreset, Is.EqualTo("Studio Stage"));
            Assert.That(stageRoot.gameObject.activeSelf, Is.True);
            Assert.That(animeRoot.gameObject.activeSelf, Is.False);
            Assert.That(app.Storage.LoadCompanionSettings().backdropPreset, Is.EqualTo("Studio Stage"));

            view.BackdropPresetButtons["Anime Room"].onClick.Invoke();
            yield return null;
            Assert.That(bridge.CurrentBackdropPreset, Is.EqualTo("Anime Room"));
            Assert.That(animeRoot.gameObject.activeSelf, Is.True);
            Assert.That(stageRoot.gameObject.activeSelf, Is.False);
            Assert.That(contactShadow.position.y, Is.EqualTo(0.002f).Within(0.0005f));

            app.ShutdownApp();
            yield return null;
            LogAssert.NoUnexpectedReceived();
        }
    }
}
