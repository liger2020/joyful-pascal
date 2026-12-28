using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace JoyfulPascal.Desktop.Desktop
{
    /// <summary>
    /// Manages Overlay vs. Studio window modes, dynamic click-through hit testing,
    /// scale clamping, fullscreen Do-Not-Disturb auto-hide, and taskbar-safe multi-monitor snapping.
    /// </summary>
    public sealed class DesktopWindowController : ICompanionModule
    {
        public const float MinScale = 0.55f;
        public const float MaxScale = 1.60f;
        public const int BaseOverlayWidth = 460;
        public const int BaseOverlayHeight = 640;
        public const int DefaultStudioWidth = 1280;
        public const int DefaultStudioHeight = 720;
        public const float FullscreenPollIntervalSeconds = 0.5f;

        private readonly Func<bool> _pointerHoverDetector;
        private readonly Func<Vector2, bool> _clientPosHitDetector;
        private readonly List<RaycastResult> _uiRaycastResults = new List<RaycastResult>(8);
        private readonly RaycastHit[] _physicsHitsBuffer = new RaycastHit[16];
        private EventSystem _cachedEventSystem;
        private PointerEventData _cachedPointerEventData;

        private IWindowNativeAdapter _native;
        private ISystemClock _clock;
        private CompanionEventBus _eventBus;
        private MiyukiUnityBridge _bridge;

        private DesktopWindowMode _currentMode = DesktopWindowMode.Overlay;
        private bool _clickThroughLocked;
        private bool _userHidden;
        private bool _suppressedByFullscreenDnd;
        private bool _lastAppliedClickThrough;
        private bool _focusTimerRunning;
        private float _currentScale = 1.0f;
        private float _lastDndPollTime = float.NegativeInfinity;

        private WindowRect _savedOverlayRect;
        private WindowRect _savedStudioRect;
        private bool _initialized;
        private bool _isDragging;

        public string ModuleId => nameof(DesktopWindowController);
        public DesktopWindowMode CurrentMode => _currentMode;
        public bool ClickThroughLocked => _clickThroughLocked;
        public bool IsUserHidden => _userHidden;
        public bool IsSuppressedByFullscreenDnd => _suppressedByFullscreenDnd;
        public bool IsWindowVisible => !_userHidden && !_suppressedByFullscreenDnd;
        public float CurrentScale => _currentScale;
        public bool CurrentClickThrough => _lastAppliedClickThrough;
        public bool IsDragging => _isDragging;
        public bool FullscreenDndEnabled { get; private set; } = true;

        public DesktopWindowController(Func<bool> pointerHoverDetector = null)
        {
            _pointerHoverDetector = pointerHoverDetector;
        }

        public DesktopWindowController(Func<Vector2, bool> clientPosHitDetector)
        {
            _clientPosHitDetector = clientPosHitDetector;
        }

        public void Initialize(CompanionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));

            _native = context.GetService<IWindowNativeAdapter>();
            _clock = context.Clock;
            _eventBus = context.EventBus;
            _bridge = context.Bridge;

            _native.OnTrayCommand += HandleTrayCommand;
            _native.OnSummonHotkeyPressed += HandleSummonHotkey;
            _native.OnDisplayChanged += EnsureWindowOnVisibleMonitor;

            _currentMode = DesktopWindowMode.Overlay;
            _userHidden = false;
            _suppressedByFullscreenDnd = false;
            _lastDndPollTime = float.NegativeInfinity;

            _lastAppliedClickThrough = DetermineClickThrough();
            _native.SetWindowModeStyle(DesktopWindowMode.Overlay, _lastAppliedClickThrough);
            _bridge?.SetDesktopOverlayMode(true);

            _native.ShowTrayIcon("Shiba Miyuki Companion");
            _native.RegisterSummonHotkey();
            UpdateTrayMenu();

            EnsureWindowOnVisibleMonitor();
            _initialized = true;
        }

        public void Tick(float deltaTime)
        {
            if (!_initialized || _native == null) return;

            _native.ProcessNativeMessages();

            if (_clock.RealtimeSinceStartup - _lastDndPollTime >= FullscreenPollIntervalSeconds)
            {
                _lastDndPollTime = _clock.RealtimeSinceStartup;
                EvaluateFullscreenDnd();
            }

            bool nextClickThrough = DetermineClickThrough();
            if (nextClickThrough != _lastAppliedClickThrough)
            {
                _lastAppliedClickThrough = nextClickThrough;
                _native.SetClickThrough(nextClickThrough);
            }
        }

        public void Shutdown()
        {
            if (!_initialized) return;
            _initialized = false;
            _isDragging = false;

            if (_native != null)
            {
                _native.OnTrayCommand -= HandleTrayCommand;
                _native.OnSummonHotkeyPressed -= HandleSummonHotkey;
                _native.OnDisplayChanged -= EnsureWindowOnVisibleMonitor;
                _native.UnregisterSummonHotkey();
                _native.HideTrayIcon();
                _native.Dispose();
            }
        }

        /// <summary>
        /// Switches between transparent desktop Overlay Mode and framed Studio Mode while preserving per-mode bounds.
        /// </summary>
        public void SetMode(DesktopWindowMode mode)
        {
            if (_native == null) return;
            if (_currentMode == mode && _initialized) return;

            WindowRect currentRect = _native.GetWindowRect();
            if (IsValidNormalWindowRect(currentRect))
            {
                if (_currentMode == DesktopWindowMode.Overlay)
                {
                    _savedOverlayRect = currentRect;
                }
                else
                {
                    _savedStudioRect = currentRect;
                }
            }

            _currentMode = mode;
            _isDragging = false;
            if (mode == DesktopWindowMode.Studio && _suppressedByFullscreenDnd)
            {
                _suppressedByFullscreenDnd = false;
                _eventBus?.Publish(new FullscreenDndChangedEvent(false));
                _native.ShowWindow(!_userHidden);
            }

            bool wasMinimized = _native.IsWindowMinimized();
            if (mode == DesktopWindowMode.Overlay && wasMinimized && !_userHidden && !_suppressedByFullscreenDnd)
            {
                _native.ShowWindow(true);
            }

            _bridge?.SetDesktopOverlayMode(mode == DesktopWindowMode.Overlay);
            _lastAppliedClickThrough = DetermineClickThrough();
            _native.SetWindowModeStyle(mode, _lastAppliedClickThrough);

            if (!wasMinimized || mode == DesktopWindowMode.Overlay)
            {
                RestoreModeRect(mode);
                EnsureWindowOnVisibleMonitor();
            }
            UpdateTrayMenu();
            _eventBus?.Publish(new WindowModeChangedEvent(mode, _clickThroughLocked));
        }

        public void ToggleMode()
        {
            SetMode(_currentMode == DesktopWindowMode.Overlay ? DesktopWindowMode.Studio : DesktopWindowMode.Overlay);
        }

        /// <summary>
        /// Enables or disables click-through lock in Overlay Mode (when true, pointer clicks always pass through).
        /// </summary>
        public void SetClickThroughLocked(bool locked)
        {
            if (_clickThroughLocked == locked) return;
            _clickThroughLocked = locked;

            if (_native != null)
            {
                _lastAppliedClickThrough = DetermineClickThrough();
                _native.SetClickThrough(_lastAppliedClickThrough);
                UpdateTrayMenu();
            }

            _eventBus?.Publish(new WindowModeChangedEvent(_currentMode, _clickThroughLocked));
        }

        /// <summary>
        /// Clamps scale to [0.55, 1.60] and resizes Overlay window while preserving bottom-center alignment.
        /// </summary>
        public float SetScale(float requestedScale)
        {
            float safeScale = (!float.IsNaN(requestedScale) && !float.IsInfinity(requestedScale))
                ? Mathf.Clamp(requestedScale, MinScale, MaxScale)
                : 1.0f;

            _currentScale = safeScale;

            if (_native != null && _currentMode == DesktopWindowMode.Overlay && !_native.IsWindowMinimized())
            {
                WindowRect rect = _native.GetWindowRect();
                int newW = Mathf.RoundToInt(BaseOverlayWidth * _currentScale);
                int newH = Mathf.RoundToInt(BaseOverlayHeight * _currentScale);

                int centerX = IsValidNormalWindowRect(rect) ? rect.X + rect.Width / 2 : newW / 2;
                int bottomY = IsValidNormalWindowRect(rect) ? rect.Y + rect.Height : newH;
                _native.SetWindowRect(centerX - newW / 2, bottomY - newH, newW, newH);
                EnsureWindowOnVisibleMonitor();
            }

            return _currentScale;
        }

        /// <summary>
        /// Explicitly shows or hides the companion window at user request (independent of fullscreen DND).
        /// </summary>
        public void SetUserVisible(bool visible)
        {
            _userHidden = !visible;

            if (_native != null)
            {
                bool shouldShow = visible && !_suppressedByFullscreenDnd;
                _native.ShowWindow(shouldShow);
                UpdateTrayMenu();
            }
        }

        public void SetFocusTimerRunningState(bool running)
        {
            _focusTimerRunning = running;
            UpdateTrayMenu();
        }

        /// <summary>
        /// Enables or disables automatic fullscreen Do-Not-Disturb hiding in Overlay Mode.
        /// </summary>
        public void SetFullscreenDndEnabled(bool enabled)
        {
            if (FullscreenDndEnabled == enabled) return;
            FullscreenDndEnabled = enabled;

            if (!enabled && _suppressedByFullscreenDnd)
            {
                _suppressedByFullscreenDnd = false;
                if (_native != null && !_userHidden)
                {
                    _native.ShowWindow(true);
                }
                UpdateTrayMenu();
                _eventBus?.Publish(new FullscreenDndChangedEvent(false));
            }
        }

        /// <summary>
        /// Notifies the window controller whether an avatar drag gesture is active so
        /// dynamic click-through stays disabled throughout the drag.
        /// </summary>
        public void SetDragging(bool dragging)
        {
            if (_isDragging == dragging) return;
            _isDragging = dragging;

            if (_native != null && _initialized)
            {
                bool nextClickThrough = DetermineClickThrough();
                if (nextClickThrough != _lastAppliedClickThrough)
                {
                    _lastAppliedClickThrough = nextClickThrough;
                    _native.SetClickThrough(nextClickThrough);
                }
            }
        }

        /// <summary>
        /// Snaps the companion window into a taskbar-safe corner or center within the current monitor work area.
        /// </summary>
        public void SnapToAnchor(DesktopCornerAnchor anchor, int marginPx = 16)
        {
            if (_native == null || _native.IsWindowMinimized()) return;

            MonitorWorkArea work = _native.GetCurrentMonitorWorkArea();
            if (!work.IsValid)
            {
                work = _native.GetPrimaryWorkArea();
            }

            WindowRect rect = _native.GetWindowRect();
            int width = rect.IsValid ? Math.Min(rect.Width, work.Width) : BaseOverlayWidth;
            int height = rect.IsValid ? Math.Min(rect.Height, work.Height) : BaseOverlayHeight;
            int margin = Math.Max(0, marginPx);

            int x;
            int y;
            switch (anchor)
            {
                case DesktopCornerAnchor.BottomLeft:
                    x = work.Left + margin;
                    y = work.Bottom - height - margin;
                    break;
                case DesktopCornerAnchor.TopRight:
                    x = work.Right - width - margin;
                    y = work.Top + margin;
                    break;
                case DesktopCornerAnchor.TopLeft:
                    x = work.Left + margin;
                    y = work.Top + margin;
                    break;
                case DesktopCornerAnchor.Center:
                    x = work.Left + (work.Width - width) / 2;
                    y = work.Top + (work.Height - height) / 2;
                    break;
                case DesktopCornerAnchor.BottomRight:
                default:
                    x = work.Right - width - margin;
                    y = work.Bottom - height - margin;
                    break;
            }

            x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - width));
            y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - height));
            _native.SetWindowRect(x, y, width, height);
        }

        /// <summary>
        /// Moves the companion window to the next connected monitor while clamping to its taskbar-safe work area.
        /// </summary>
        public void CycleMonitor()
        {
            if (_native == null || _native.IsWindowMinimized()) return;

            IReadOnlyList<MonitorWorkArea> monitors = _native.GetMonitorWorkAreas();
            if (monitors == null || monitors.Count <= 1)
            {
                EnsureWindowOnVisibleMonitor();
                return;
            }

            WindowRect rect = _native.GetWindowRect();
            int curIndex = FindBestMonitorIndex(monitors, rect);
            if (curIndex < 0) curIndex = 0;

            MonitorWorkArea curMon = monitors[curIndex];
            MonitorWorkArea nextMon = monitors[(curIndex + 1) % monitors.Count];

            int width = Math.Min(rect.IsValid ? rect.Width : BaseOverlayWidth, nextMon.Width);
            int height = Math.Min(rect.IsValid ? rect.Height : BaseOverlayHeight, nextMon.Height);

            float relX = curMon.Width > width ? Mathf.Clamp01((float)(rect.X - curMon.Left) / (curMon.Width - width)) : 0f;
            float relY = curMon.Height > height ? Mathf.Clamp01((float)(rect.Y - curMon.Top) / (curMon.Height - height)) : 0f;

            int newX = nextMon.Left + Mathf.RoundToInt(relX * Math.Max(0, nextMon.Width - width));
            int newY = nextMon.Top + Mathf.RoundToInt(relY * Math.Max(0, nextMon.Height - height));
            newX = Math.Clamp(newX, nextMon.Left, Math.Max(nextMon.Left, nextMon.Right - width));
            newY = Math.Clamp(newY, nextMon.Top, Math.Max(nextMon.Top, nextMon.Bottom - height));

            _native.SetWindowRect(newX, newY, width, height);
        }

        /// <summary>
        /// Ensures the window sits safely inside an active monitor work area (recovering unplugged or off-screen positions).
        /// </summary>
        public void EnsureWindowOnVisibleMonitor()
        {
            if (_native == null || _native.IsWindowMinimized()) return;

            IReadOnlyList<MonitorWorkArea> monitors = _native.GetMonitorWorkAreas();
            WindowRect rect = _native.GetWindowRect();
            if (!IsValidNormalWindowRect(rect)) return;

            int bestIndex = FindBestMonitorIndex(monitors, rect);
            MonitorWorkArea target = (bestIndex >= 0 && monitors != null && bestIndex < monitors.Count)
                ? monitors[bestIndex]
                : _native.GetPrimaryWorkArea();

            if (!target.IsValid) return;

            int clampedW = Math.Min(rect.Width, target.Width);
            int clampedH = Math.Min(rect.Height, target.Height);
            int clampedX = Math.Clamp(rect.X, target.Left, Math.Max(target.Left, target.Right - clampedW));
            int clampedY = Math.Clamp(rect.Y, target.Top, Math.Max(target.Top, target.Bottom - clampedH));

            if (clampedX != rect.X || clampedY != rect.Y || clampedW != rect.Width || clampedH != rect.Height)
            {
                _native.SetWindowRect(clampedX, clampedY, clampedW, clampedH);
            }
        }

        private void RestoreModeRect(DesktopWindowMode targetMode)
        {
            if (targetMode == DesktopWindowMode.Overlay)
            {
                if (_savedOverlayRect.IsValid)
                {
                    _native.SetWindowRect(_savedOverlayRect.X, _savedOverlayRect.Y, _savedOverlayRect.Width, _savedOverlayRect.Height);
                }
                else
                {
                    int w = Mathf.RoundToInt(BaseOverlayWidth * _currentScale);
                    int h = Mathf.RoundToInt(BaseOverlayHeight * _currentScale);
                    _native.SetWindowRect(0, 0, w, h);
                    SnapToAnchor(DesktopCornerAnchor.BottomRight);
                }
                return;
            }

            if (_savedStudioRect.IsValid)
            {
                _native.SetWindowRect(_savedStudioRect.X, _savedStudioRect.Y, _savedStudioRect.Width, _savedStudioRect.Height);
                return;
            }

            MonitorWorkArea work = _native.GetCurrentMonitorWorkArea();
            if (!work.IsValid) work = _native.GetPrimaryWorkArea();
            int studioW = Math.Min(DefaultStudioWidth, work.Width);
            int studioH = Math.Min(DefaultStudioHeight, work.Height);
            int studioX = work.Left + (work.Width - studioW) / 2;
            int studioY = work.Top + (work.Height - studioH) / 2;
            _native.SetWindowRect(studioX, studioY, studioW, studioH);
        }

        private static int FindBestMonitorIndex(IReadOnlyList<MonitorWorkArea> monitors, WindowRect rect)
        {
            if (monitors == null || monitors.Count == 0) return -1;

            int bestIndex = -1;
            long bestArea = 0;

            for (int i = 0; i < monitors.Count; i++)
            {
                long area = monitors[i].IntersectionArea(rect);
                if (area > bestArea)
                {
                    bestArea = area;
                    bestIndex = i;
                }
            }

            if (bestIndex >= 0) return bestIndex;

            for (int i = 0; i < monitors.Count; i++)
            {
                if (monitors[i].IsPrimary) return i;
            }
            return 0;
        }

        private void EvaluateFullscreenDnd()
        {
            if (_currentMode != DesktopWindowMode.Overlay || !FullscreenDndEnabled)
            {
                if (_suppressedByFullscreenDnd)
                {
                    _suppressedByFullscreenDnd = false;
                    if (_native != null && !_userHidden && FullscreenDndEnabled == false)
                    {
                        _native.ShowWindow(true);
                    }
                    UpdateTrayMenu();
                    _eventBus?.Publish(new FullscreenDndChangedEvent(false));
                }
                return;
            }

            bool fullscreenActive = _native.IsFullscreenAppActive();
            if (fullscreenActive && !_suppressedByFullscreenDnd)
            {
                _suppressedByFullscreenDnd = true;
                if (!_userHidden)
                {
                    _native.ShowWindow(false);
                }
                UpdateTrayMenu();
                _eventBus?.Publish(new FullscreenDndChangedEvent(true));
            }
            else if (!fullscreenActive && _suppressedByFullscreenDnd)
            {
                _suppressedByFullscreenDnd = false;
                if (!_userHidden)
                {
                    _native.ShowWindow(true);
                }
                UpdateTrayMenu();
                _eventBus?.Publish(new FullscreenDndChangedEvent(false));
            }
        }

        private bool DetermineClickThrough()
        {
            if (_currentMode == DesktopWindowMode.Studio) return false;
            if (_clickThroughLocked) return true;
            if (_isDragging) return false;

            bool isHovering = _pointerHoverDetector != null
                ? _pointerHoverDetector()
                : DetectUnityPointerOverCompanion();

            return !isHovering;
        }

        private bool DetectUnityPointerOverCompanion()
        {
            if (_native == null || !_native.TryGetCursorClientPoint(out int clientX, out int clientY, out int clientWidth, out int clientHeight))
            {
                return false;
            }

            if (clientWidth <= 0 || clientHeight <= 0 ||
                clientX < 0 || clientX >= clientWidth ||
                clientY < 0 || clientY >= clientHeight)
            {
                return false;
            }

            var unityClientPos = new Vector2(clientX, clientHeight - 1 - clientY);
            if (_clientPosHitDetector != null)
            {
                return _clientPosHitDetector(unityClientPos);
            }

            EventSystem es = EventSystem.current;
            if (es != null)
            {
                if (_cachedPointerEventData == null || _cachedEventSystem != es)
                {
                    _cachedEventSystem = es;
                    _cachedPointerEventData = new PointerEventData(es);
                }
                _cachedPointerEventData.position = unityClientPos;
                _uiRaycastResults.Clear();
                es.RaycastAll(_cachedPointerEventData, _uiRaycastResults);
                for (int i = 0; i < _uiRaycastResults.Count; i++)
                {
                    if (_uiRaycastResults[i].isValid) return true;
                }
            }

            Camera cam = _bridge != null && _bridge.MainCamera != null ? _bridge.MainCamera : Camera.main;
            if (cam == null) return false;

            Vector2 camPixelPos = unityClientPos;
            if (cam.pixelWidth > 0 && cam.pixelHeight > 0 && (cam.pixelWidth != clientWidth || cam.pixelHeight != clientHeight))
            {
                camPixelPos = new Vector2(
                    unityClientPos.x * (cam.pixelWidth / (float)clientWidth),
                    unityClientPos.y * (cam.pixelHeight / (float)clientHeight));
            }

            Ray ray = cam.ScreenPointToRay(camPixelPos);
            int hitCount = Physics.RaycastNonAlloc(ray, _physicsHitsBuffer, 50f);
            if (hitCount > 0)
            {
                Transform avatarTf = _bridge != null && _bridge.AvatarRoot != null ? _bridge.AvatarRoot.transform : null;
                for (int i = 0; i < hitCount; i++)
                {
                    Collider col = _physicsHitsBuffer[i].collider;
                    if (col == null) continue;
                    if (col.GetComponent<MiyukiRoomInteractableMarker>() != null ||
                        col.GetComponentInParent<MiyukiRoomInteractableMarker>() != null) continue;
                    if (avatarTf != null && _physicsHitsBuffer[i].transform != null && _physicsHitsBuffer[i].transform.IsChildOf(avatarTf))
                    {
                        return true;
                    }
                    string hitName = col.name;
                    if (string.Equals(hitName, "HeadHitCollider", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(hitName, "BodyHitCollider", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return _bridge != null && _bridge.TryResolveBoneProximityTouch(ray, out _, out _);
        }

        private bool IsValidNormalWindowRect(WindowRect rect)
        {
            return !_native.IsWindowMinimized() && rect.IsValid && rect.X > -30000 && rect.Y > -30000;
        }

        private void HandleTrayCommand(TrayMenuCommand command)
        {
            switch (command)
            {
                case TrayMenuCommand.ShowHide:
                    SetUserVisible(_userHidden);
                    break;
                case TrayMenuCommand.ToggleMode:
                    ToggleMode();
                    break;
                case TrayMenuCommand.ToggleClickThroughLock:
                    SetClickThroughLocked(!_clickThroughLocked);
                    break;
                case TrayMenuCommand.FocusTimer:
                    _eventBus?.Publish(new TrayFocusTimerRequestedEvent());
                    break;
                case TrayMenuCommand.SnapBottomRight:
                    SnapToAnchor(DesktopCornerAnchor.BottomRight);
                    break;
                case TrayMenuCommand.SyncLanNow:
                case TrayMenuCommand.QuickDueCard:
                case TrayMenuCommand.ToggleHibernate:
                case TrayMenuCommand.ToggleMiniWidget:
                    _eventBus?.Publish(new TrayQuickActionRequestedEvent(command));
                    break;
                case TrayMenuCommand.Quit:
                    _eventBus?.Publish(new CompanionQuitRequestedEvent());
                    break;
            }
        }

        private void HandleSummonHotkey()
        {
            SetUserVisible(_userHidden);
        }

        private void UpdateTrayMenu()
        {
            _native?.UpdateTrayMenuState(IsWindowVisible, _currentMode, _clickThroughLocked, _focusTimerRunning);
        }
    }
}
