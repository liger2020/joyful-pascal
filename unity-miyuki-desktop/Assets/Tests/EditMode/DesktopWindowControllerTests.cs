using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopWindowControllerTests
    {
        private sealed class FakeSystemClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1700000000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 11, 19, 12, 0, 0);
            public float RealtimeSinceStartup { get; set; } = 1.0f;
        }

        private sealed class MockWindowNativeAdapter : IWindowNativeAdapter
        {
            public DesktopWindowMode LastModeStyle { get; private set; }
            public bool ClickThrough { get; private set; }
            public bool Visible { get; private set; } = true;
            public bool Minimized { get; set; }
            public WindowRect Rect { get; set; } = new WindowRect(100, 100, 460, 640);
            public bool FullscreenActive { get; set; }
            public bool HasCursorClientPoint { get; set; } = true;
            public int CursorClientX { get; set; } = 230;
            public int CursorClientY { get; set; } = 320;
            public int ClientWidth { get; set; } = 460;
            public int ClientHeight { get; set; } = 640;

            public List<MonitorWorkArea> Monitors { get; } = new List<MonitorWorkArea>
            {
                new MonitorWorkArea(0, 0, 1920, 1040, isPrimary: true, "DISPLAY1"),
                new MonitorWorkArea(1920, 0, 3840, 1040, isPrimary: false, "DISPLAY2")
            };

            public bool TrayShown { get; private set; }
            public bool HotkeyRegistered { get; private set; }
            public bool PushToTalkHotkeyRegistered { get; private set; }
            public bool Disposed { get; private set; }
            public int ShowWindowCallCount { get; private set; }

            public event Action<TrayMenuCommand> OnTrayCommand;
            public event Action OnSummonHotkeyPressed;
            public event Action OnPushToTalkHotkeyPressed;
            public event Action OnDisplayChanged;

            public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough)
            {
                LastModeStyle = mode;
                ClickThrough = clickThrough;
            }

            public void SetClickThrough(bool clickThrough) => ClickThrough = clickThrough;

            public void ShowWindow(bool visible)
            {
                Visible = visible;
                if (visible) Minimized = false;
                ShowWindowCallCount++;
            }

            public bool IsWindowVisible() => Visible;
            public bool IsWindowMinimized() => Minimized;
            public WindowRect GetWindowRect() => Rect;

            public void SetWindowRect(int x, int y, int width, int height)
            {
                Rect = new WindowRect(x, y, width, height);
            }

            public Vector2Int GetCursorScreenPos() => new Vector2Int(Rect.X + CursorClientX, Rect.Y + CursorClientY);

            public bool TryGetCursorClientPoint(out int clientX, out int clientY, out int clientWidth, out int clientHeight)
            {
                clientX = CursorClientX;
                clientY = CursorClientY;
                clientWidth = ClientWidth;
                clientHeight = ClientHeight;
                return HasCursorClientPoint;
            }
            public bool IsFullscreenAppActive() => FullscreenActive;
            public IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas() => Monitors;

            public MonitorWorkArea GetPrimaryWorkArea()
            {
                foreach (MonitorWorkArea m in Monitors)
                {
                    if (m.IsPrimary) return m;
                }
                return Monitors[0];
            }

            public MonitorWorkArea GetCurrentMonitorWorkArea()
            {
                foreach (MonitorWorkArea m in Monitors)
                {
                    if (m.IntersectionArea(Rect) > 0) return m;
                }
                return GetPrimaryWorkArea();
            }

            public void ShowTrayIcon(string tooltip) => TrayShown = true;
            public void UpdateTrayMenuState(bool isVisible, DesktopWindowMode mode, bool clickThroughLocked, bool focusTimerRunning = false) { }
            public void HideTrayIcon() => TrayShown = false;
            public bool RegisterSummonHotkey() { HotkeyRegistered = true; return true; }
            public void UnregisterSummonHotkey() => HotkeyRegistered = false;
            public bool RegisterPushToTalkHotkey() { PushToTalkHotkeyRegistered = true; return true; }
            public void UnregisterPushToTalkHotkey() => PushToTalkHotkeyRegistered = false;
            public string OpenFileDialog(string title, string filter, string defaultExt) => null;
            public string SaveFileDialog(string title, string filter, string defaultExt, string defaultFileName) => null;
            public void ProcessNativeMessages() { }
            public void Dispose() => Disposed = true;

            public void SimulateTray(TrayMenuCommand cmd) => OnTrayCommand?.Invoke(cmd);
            public void SimulateHotkey() => OnSummonHotkeyPressed?.Invoke();
            public void SimulatePushToTalkHotkey() => OnPushToTalkHotkeyPressed?.Invoke();
            public void SimulateDisplayChange() => OnDisplayChanged?.Invoke();
        }

        private MockWindowNativeAdapter _native;
        private FakeSystemClock _clock;
        private CompanionEventBus _bus;
        private bool _isHovering;
        private DesktopWindowController _controller;

        [SetUp]
        public void SetUp()
        {
            _native = new MockWindowNativeAdapter();
            _clock = new FakeSystemClock();
            _bus = new CompanionEventBus();
            _isHovering = false;
            var ctx = new CompanionContext(clock: _clock, eventBus: _bus, windowAdapter: _native);
            _controller = new DesktopWindowController(() => _isHovering);
            _controller.Initialize(ctx);
        }

        [TearDown]
        public void TearDown()
        {
            _controller.Shutdown();
        }

        [Test]
        public void Initialize_StartsInOverlayMode_WithTrayAndHotkey()
        {
            Assert.That(_controller.CurrentMode, Is.EqualTo(DesktopWindowMode.Overlay));
            Assert.That(_native.LastModeStyle, Is.EqualTo(DesktopWindowMode.Overlay));
            Assert.That(_native.TrayShown, Is.True);
            Assert.That(_native.HotkeyRegistered, Is.True);
            Assert.That(_native.ClickThrough, Is.True);
        }

        [Test]
        public void DynamicClickThrough_TracksPointerHover_AndRespectsLockAndStudioMode()
        {
            _isHovering = true;
            _controller.Tick(0.016f);
            Assert.That(_native.ClickThrough, Is.False);

            _isHovering = false;
            _controller.Tick(0.016f);
            Assert.That(_native.ClickThrough, Is.True);

            _isHovering = true;
            _controller.SetClickThroughLocked(true);
            _controller.Tick(0.016f);
            Assert.That(_native.ClickThrough, Is.True);

            _controller.SetMode(DesktopWindowMode.Studio);
            _controller.Tick(0.016f);
            Assert.That(_native.ClickThrough, Is.False);
        }

        [Test]
        public void SetMode_SavesAndRestoresPerModeWindowRects()
        {
            var modeEvents = new List<WindowModeChangedEvent>();
            _bus.Subscribe<WindowModeChangedEvent>(e => modeEvents.Add(e));

            var overlayRect = new WindowRect(1200, 320, 460, 640);
            _native.SetWindowRect(overlayRect.X, overlayRect.Y, overlayRect.Width, overlayRect.Height);

            _controller.SetMode(DesktopWindowMode.Studio);
            Assert.That(_controller.CurrentMode, Is.EqualTo(DesktopWindowMode.Studio));
            Assert.That(_native.Rect.Width, Is.EqualTo(DesktopWindowController.DefaultStudioWidth));

            var studioRect = new WindowRect(250, 140, 1024, 700);
            _native.SetWindowRect(studioRect.X, studioRect.Y, studioRect.Width, studioRect.Height);

            _controller.SetMode(DesktopWindowMode.Overlay);
            Assert.That(_native.Rect, Is.EqualTo(overlayRect));

            _controller.SetMode(DesktopWindowMode.Studio);
            Assert.That(_native.Rect, Is.EqualTo(studioRect));
            Assert.That(modeEvents.Count, Is.EqualTo(3));
        }

        [Test]
        public void SetScale_ClampsBetweenBounds_AndPreservesBottomCenter()
        {
            _native.SetWindowRect(1000, 300, 460, 640);
            int expectedBottom = 300 + 640;
            int expectedCenterX = 1000 + 230;

            float low = _controller.SetScale(0.10f);
            Assert.That(low, Is.EqualTo(DesktopWindowController.MinScale).Within(0.0001f));
            Assert.That(_native.Rect.Width, Is.EqualTo(Mathf.RoundToInt(460 * 0.55f)));
            Assert.That(_native.Rect.Bottom, Is.EqualTo(expectedBottom));
            Assert.That(_native.Rect.X + _native.Rect.Width / 2, Is.InRange(expectedCenterX - 1, expectedCenterX + 1));

            float high = _controller.SetScale(3.50f);
            Assert.That(high, Is.EqualTo(DesktopWindowController.MaxScale).Within(0.0001f));
            Assert.That(_native.Rect.Width, Is.EqualTo(Mathf.RoundToInt(460 * 1.60f)));
            Assert.That(_native.Rect.Height, Is.EqualTo(Mathf.RoundToInt(640 * 1.60f)));
        }

        [Test]
        public void FullscreenDnd_AutoHidesAndRestoresOnPollInterval()
        {
            var dndEvents = new List<FullscreenDndChangedEvent>();
            _bus.Subscribe<FullscreenDndChangedEvent>(e => dndEvents.Add(e));

            _native.FullscreenActive = true;
            _clock.RealtimeSinceStartup = 2.0f;
            _controller.Tick(0.016f);

            Assert.That(_controller.IsSuppressedByFullscreenDnd, Is.True);
            Assert.That(_native.Visible, Is.False);
            Assert.That(dndEvents.Count, Is.EqualTo(1));
            Assert.That(dndEvents[0].IsSuppressed, Is.True);

            _native.FullscreenActive = false;
            _clock.RealtimeSinceStartup = 2.2f; // Before 0.5s poll interval
            _controller.Tick(0.016f);
            Assert.That(_native.Visible, Is.False);

            _clock.RealtimeSinceStartup = 2.6f; // Past 0.5s poll interval
            _controller.Tick(0.016f);
            Assert.That(_controller.IsSuppressedByFullscreenDnd, Is.False);
            Assert.That(_native.Visible, Is.True);
            Assert.That(dndEvents.Count, Is.EqualTo(2));
            Assert.That(dndEvents[1].IsSuppressed, Is.False);
        }

        [Test]
        public void FullscreenDnd_DoesNotOverrideManualUserHide()
        {
            _controller.SetUserVisible(false);
            Assert.That(_native.Visible, Is.False);

            _native.FullscreenActive = true;
            _clock.RealtimeSinceStartup = 2.0f;
            _controller.Tick(0.016f);
            Assert.That(_native.Visible, Is.False);

            _native.FullscreenActive = false;
            _clock.RealtimeSinceStartup = 3.0f;
            _controller.Tick(0.016f);
            Assert.That(_controller.IsUserHidden, Is.True);
            Assert.That(_native.Visible, Is.False);
        }

        [Test]
        public void SnapToAnchor_RespectsTaskbarSafeWorkArea()
        {
            // Monitor 1 rcWork stops at Y=1040 (40px taskbar excluded)
            _native.SetWindowRect(100, 100, 460, 640);
            _controller.SnapToAnchor(DesktopCornerAnchor.BottomRight, marginPx: 16);

            Assert.That(_native.Rect.X, Is.EqualTo(1920 - 460 - 16));
            Assert.That(_native.Rect.Y, Is.EqualTo(1040 - 640 - 16));
            Assert.That(_native.Rect.Bottom, Is.LessThanOrEqualTo(1040));

            _controller.SnapToAnchor(DesktopCornerAnchor.TopLeft, marginPx: 12);
            Assert.That(_native.Rect.X, Is.EqualTo(12));
            Assert.That(_native.Rect.Y, Is.EqualTo(12));
        }

        [Test]
        public void CycleMonitor_MovesWindowToNextMonitorAndClampsToWorkArea()
        {
            _native.SetWindowRect(1444, 384, 460, 640);
            _controller.CycleMonitor();

            Assert.That(_native.Rect.X, Is.GreaterThanOrEqualTo(1920));
            Assert.That(_native.Rect.Right, Is.LessThanOrEqualTo(3840));
            Assert.That(_native.Rect.Bottom, Is.LessThanOrEqualTo(1040));

            _controller.CycleMonitor();
            Assert.That(_native.Rect.X, Is.GreaterThanOrEqualTo(0));
            Assert.That(_native.Rect.Right, Is.LessThanOrEqualTo(1920));
        }

        [Test]
        public void EnsureWindowOnVisibleMonitor_RecoversWhenSecondaryMonitorUnplugged()
        {
            _native.SetWindowRect(2500, 200, 460, 640);
            _native.Monitors.RemoveAt(1);

            _native.SimulateDisplayChange();
            _controller.Tick(0.016f);

            Assert.That(_native.Rect.X, Is.GreaterThanOrEqualTo(0));
            Assert.That(_native.Rect.Right, Is.LessThanOrEqualTo(1920));
            Assert.That(_native.Rect.Y, Is.GreaterThanOrEqualTo(0));
            Assert.That(_native.Rect.Bottom, Is.LessThanOrEqualTo(1040));
        }

        [Test]
        public void DynamicClickThrough_UsesClientCoordinatesAndBounds_AndRaycastsHitCollider()
        {
            var camObj = new GameObject("TestMainCam");
            var cam = camObj.AddComponent<Camera>();
            camObj.tag = "MainCamera";
            camObj.transform.position = new Vector3(0f, 1.24f, 1.58f);
            camObj.transform.LookAt(new Vector3(0f, 1.16f, 0f));
            cam.fieldOfView = 38f;
            cam.pixelRect = new Rect(0, 0, 460, 640);

            var colliderObj = new GameObject("HeadHitCollider");
            colliderObj.transform.position = new Vector3(0f, 1.16f, 0f);
            var sphere = colliderObj.AddComponent<SphereCollider>();
            sphere.radius = 0.25f;
            Physics.SyncTransforms();

            var localNative = new MockWindowNativeAdapter();
            var localClock = new FakeSystemClock();
            var localBus = new CompanionEventBus();
            var localCtx = new CompanionContext(clock: localClock, eventBus: localBus, windowAdapter: localNative);
            var localCtrl = new DesktopWindowController();

            try
            {
                localCtrl.Initialize(localCtx);

                // Cursor at center of 460x640 hits HeadHitCollider -> interactive (ClickThrough == false)
                localNative.HasCursorClientPoint = true;
                localNative.ClientWidth = 460;
                localNative.ClientHeight = 640;
                localNative.CursorClientX = 230;
                localNative.CursorClientY = 320;
                localCtrl.Tick(0.016f);
                Assert.That(localNative.ClickThrough, Is.False);

                // Cursor at top-left empty corner misses collider -> ClickThrough == true
                localNative.CursorClientX = 5;
                localNative.CursorClientY = 5;
                localCtrl.Tick(0.016f);
                Assert.That(localNative.ClickThrough, Is.True);

                // Cursor outside client bounds -> ClickThrough == true even near center X
                localNative.CursorClientX = -1;
                localNative.CursorClientY = 320;
                localCtrl.Tick(0.016f);
                Assert.That(localNative.ClickThrough, Is.True);

                localNative.CursorClientX = 230;
                localNative.CursorClientY = 640;
                localCtrl.Tick(0.016f);
                Assert.That(localNative.ClickThrough, Is.True);
            }
            finally
            {
                localCtrl.Shutdown();
                UnityEngine.Object.DestroyImmediate(colliderObj);
                UnityEngine.Object.DestroyImmediate(camObj);
            }
        }

        [Test]
        public void DynamicClickThrough_ConvertsTopLeftYToBottomLeftUnityY()
        {
            Vector2? observedUnityPos = null;
            var localNative = new MockWindowNativeAdapter
            {
                HasCursorClientPoint = true,
                ClientWidth = 460,
                ClientHeight = 640,
                CursorClientX = 123,
                CursorClientY = 100
            };
            var localClock = new FakeSystemClock();
            var localBus = new CompanionEventBus();
            var localCtx = new CompanionContext(clock: localClock, eventBus: localBus, windowAdapter: localNative);
            var localCtrl = new DesktopWindowController(pos =>
            {
                observedUnityPos = pos;
                return true;
            });

            try
            {
                localCtrl.Initialize(localCtx);
                Assert.That(observedUnityPos.HasValue, Is.True);
                Assert.That(observedUnityPos.Value.x, Is.EqualTo(123f).Within(0.01f));
                Assert.That(observedUnityPos.Value.y, Is.EqualTo(640f - 1f - 100f).Within(0.01f));
                Assert.That(localNative.ClickThrough, Is.False);
            }
            finally
            {
                localCtrl.Shutdown();
            }
        }

        [Test]
        public void MinimizedWindow_SkipsBoundsClampingAndDoesNotCorruptSavedModeRect()
        {
            var validStudioRect = new WindowRect(220, 120, 960, 640);
            _controller.SetMode(DesktopWindowMode.Studio);
            _native.SetWindowRect(validStudioRect.X, validStudioRect.Y, validStudioRect.Width, validStudioRect.Height);

            // Cycle through Overlay so validStudioRect is recorded as Studio mode's last normal rect, then return to Studio
            _controller.SetMode(DesktopWindowMode.Overlay);
            _controller.SetMode(DesktopWindowMode.Studio);
            Assert.That(_native.Rect, Is.EqualTo(validStudioRect));

            _native.Minimized = true;
            _native.SetWindowRect(-32000, -32000, 160, 28);

            _controller.EnsureWindowOnVisibleMonitor();
            Assert.That(_native.Rect.X, Is.EqualTo(-32000));

            _controller.SetMode(DesktopWindowMode.Overlay);
            Assert.That(_native.Minimized, Is.False);
            Assert.That(_native.Rect.X, Is.GreaterThanOrEqualTo(0));

            _controller.SetMode(DesktopWindowMode.Studio);
            Assert.That(_native.Rect, Is.EqualTo(validStudioRect));
        }
    }
}
