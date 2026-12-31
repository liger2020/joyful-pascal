using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using UnityEngine;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Runtime.InteropServices;
using System.Text;
#else
using UnityEngine.InputSystem;
#endif

namespace JoyfulPascal.Desktop.Desktop
{
    /// <summary>
    /// Windows Win32 implementation of <see cref="IWindowNativeAdapter"/> using pure P/Invoke
    /// (user32, dwmapi, shell32, comdlg32) in standalone builds and a safe in-memory stub in Editor/tests.
    /// </summary>
    public sealed class Win32WindowNativeAdapter : IWindowNativeAdapter, IWin32LongevityProbe, IWin32TrayNotificationHost, IWin32StereoDisplayProbe
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        public event Action<TrayMenuCommand> OnTrayCommand;
        public event Action OnSummonHotkeyPressed;
        public event Action OnPushToTalkHotkeyPressed;
        public event Action OnDisplayChanged;

        private const int GwlStyle = -16;
        private const int GwlExStyle = -20;
        private const int GwlpWndProc = -4;
        private const int GclpHIconSm = -34;
        private const int GclpHIcon = -14;

        private const uint WsPopup = 0x80000000u;
        private const uint WsVisible = 0x10000000u;
        private const uint WsCaption = 0x00C00000u;
        private const uint WsThickFrame = 0x00040000u;
        private const uint WsMinimizeBox = 0x00020000u;
        private const uint WsMaximizeBox = 0x00010000u;
        private const uint WsSysMenu = 0x00080000u;
        private const uint WsOverlappedWindow = 0x00CF0000u;

        private const uint WsExTopMost = 0x00000008u;
        private const uint WsExTransparent = 0x00000020u;
        private const uint WsExToolWindow = 0x00000080u;
        private const uint WsExAppWindow = 0x00040000u;
        private const uint WsExLayered = 0x00080000u;

        private const uint SwpNoSize = 0x0001u;
        private const uint SwpNoMove = 0x0002u;
        private const uint SwpNoZOrder = 0x0004u;
        private const uint SwpNoActivate = 0x0010u;
        private const uint SwpFrameChanged = 0x0020u;

        private const int SwHide = 0;
        private const int SwShowNoActivate = 4;
        private const int SwRestore = 9;

        private const uint WmNull = 0x0000u;
        private const uint WmDestroy = 0x0002u;
        private const uint WmDisplayChange = 0x007Eu;
        private const uint WmGetIcon = 0x007Fu;
        private const uint WmHotKey = 0x0312u;
        private const uint WmLButtonUp = 0x0202u;
        private const uint WmLButtonDblClk = 0x0203u;
        private const uint WmRButtonUp = 0x0205u;
        private const uint WmContextMenu = 0x007Bu;
        private const uint WmTrayIcon = 0x8064u; // WM_APP + 100

        private const uint NimAdd = 0x00000000u;
        private const uint NimModify = 0x00000001u;
        private const uint NimDelete = 0x00000002u;
        private const uint NifMessage = 0x00000001u;
        private const uint NifIcon = 0x00000002u;
        private const uint NifTip = 0x00000004u;
        private const uint NifInfo = 0x00000010u;
        private const uint NiifInfo = 0x00000001u;
        private const uint NiifWarning = 0x00000002u;

        private const uint MfString = 0x00000000u;
        private const uint MfChecked = 0x00000008u;
        private const uint MfUnchecked = 0x00000000u;
        private const uint MfSeparator = 0x00000800u;

        private const uint TpmRightButton = 0x0002u;
        private const uint TpmReturnCmd = 0x0100u;
        private const uint TpmNonotify = 0x0080u;

        private const uint ModControl = 0x0002u;
        private const uint ModShift = 0x0004u;
        private const uint ModNoRepeat = 0x4000u;
        private const uint VkM = 0x4Du;
        private const uint VkSpace = 0x20u;
        private const int SummonHotkeyId = 0x4D4B;
        private const int PushToTalkHotkeyId = 0x4D50;
        private const uint TrayIconId = 1u;

        private const uint MonitorDefaultToNearest = 2u;
        private const uint MonitorInfoFPrimary = 1u;

        private const int OfnOverwritePrompt = 0x00000002;
        private const int OfnNoChangeDir = 0x00000008;
        private const int OfnPathMustExist = 0x00000800;
        private const int OfnFileMustExist = 0x00001000;
        private const int OfnExplorer = 0x00080000;

        private const int CmdShowHide = 1001;
        private const int CmdToggleMode = 1002;
        private const int CmdClickThroughLock = 1003;
        private const int CmdFocusTimer = 1004;
        private const int CmdSnapBottomRight = 1005;
        private const int CmdQuit = 1006;
        private const int CmdSyncLanNow = 1007;
        private const int CmdQuickDueCard = 1008;
        private const int CmdToggleHibernate = 1009;
        private const int CmdToggleMiniWidget = 1010;

        private static readonly IntPtr HwndTopMost = new IntPtr(-1);
        private static readonly IntPtr HwndNoTopMost = new IntPtr(-2);
        private static readonly IntPtr IdiApplication = new IntPtr(32512);

        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        private delegate bool EnumMonitorsProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

        private IntPtr _hwnd;
        private IntPtr _prevWndProc;
        private WndProcDelegate _wndProcDelegate;
        private EnumMonitorsProc _enumMonitorsDelegate;
        private EnumWindowsProc _enumThreadWindowsDelegate;

        private bool _hasCapturedOriginalStyles;
        private ulong _originalStyle;
        private ulong _originalExStyle;

        private bool _trayCreated;
        private string _trayTooltip = "Shiba Miyuki Companion";
        private bool _trayVisible = true;
        private DesktopWindowMode _trayMode = DesktopWindowMode.Overlay;
        private bool _trayClickThroughLocked;
        private bool _trayFocusTimerRunning;
        private bool _hotkeyRegistered;
        private bool _pttHotkeyRegistered;
        private bool _disposed;

        private readonly object _queueGate = new object();
        private readonly Queue<TrayMenuCommand> _pendingTrayCommands = new Queue<TrayMenuCommand>();
        private bool _pendingShowContextMenu;
        private int _pendingHotkeyCount;
        private int _pendingPttHotkeyCount;
        private bool _pendingDisplayChange;
        private readonly List<MonitorWorkArea> _monitorScratch = new List<MonitorWorkArea>();

        public Win32WindowNativeAdapter()
        {
            _wndProcDelegate = WindowProc;
            _enumMonitorsDelegate = OnMonitorEnumerated;
            _enumThreadWindowsDelegate = OnThreadWindowEnumerated;
        }

        private bool EnsureWindowAndHook()
        {
            if (_disposed) return false;

            if (_hwnd == IntPtr.Zero || !NativeMethods.IsWindow(_hwnd))
            {
                _hwnd = ResolveUnityWindowHandle();
                _prevWndProc = IntPtr.Zero;
            }

            if (_hwnd == IntPtr.Zero) return false;

            if (!_hasCapturedOriginalStyles)
            {
                _originalStyle = (ulong)GetWindowLongPtrCompat(_hwnd, GwlStyle).ToInt64();
                _originalExStyle = (ulong)GetWindowLongPtrCompat(_hwnd, GwlExStyle).ToInt64();
                _hasCapturedOriginalStyles = true;
            }

            if (_prevWndProc == IntPtr.Zero)
            {
                IntPtr procPtr = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate);
                _prevWndProc = SetWindowLongPtrCompat(_hwnd, GwlpWndProc, procPtr);
            }

            return true;
        }

        private IntPtr ResolveUnityWindowHandle()
        {
            IntPtr active = NativeMethods.GetActiveWindow();
            if (IsCurrentProcessUnityWindow(active))
            {
                return active;
            }

            uint tid = NativeMethods.GetCurrentThreadId();
            _enumThreadWindowsFound = IntPtr.Zero;
            NativeMethods.EnumThreadWindows(tid, _enumThreadWindowsDelegate, IntPtr.Zero);
            return _enumThreadWindowsFound;
        }

        private IntPtr _enumThreadWindowsFound;

        private bool OnThreadWindowEnumerated(IntPtr hWnd, IntPtr lParam)
        {
            if (!IsCurrentProcessUnityWindow(hWnd)) return true;
            _enumThreadWindowsFound = hWnd;
            return false;
        }

        private static bool IsCurrentProcessUnityWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero || !NativeMethods.IsWindow(hWnd)) return false;

            var sb = new StringBuilder(64);
            int len = NativeMethods.GetClassNameW(hWnd, sb, sb.Capacity);
            if (len <= 0) return false;

            if (!string.Equals(sb.ToString(), "UnityWndClass", StringComparison.Ordinal))
            {
                return false;
            }

            NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
            return pid == NativeMethods.GetCurrentProcessId();
        }

        public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough)
        {
            if (!EnsureWindowAndHook()) return;

            bool currentlyVisible = IsWindowVisible();
            ulong baseStyle = _hasCapturedOriginalStyles ? _originalStyle : (ulong)GetWindowLongPtrCompat(_hwnd, GwlStyle).ToInt64();
            ulong baseExStyle = _hasCapturedOriginalStyles ? _originalExStyle : (ulong)GetWindowLongPtrCompat(_hwnd, GwlExStyle).ToInt64();

            if (mode == DesktopWindowMode.Overlay)
            {
                ulong style = (baseStyle & ~(WsCaption | WsThickFrame | WsMinimizeBox | WsMaximizeBox | WsSysMenu)) | WsPopup;
                if (currentlyVisible) style |= WsVisible;
                else style &= ~WsVisible;

                ulong exStyle = (baseExStyle & ~WsExAppWindow) | WsExLayered | WsExTopMost | WsExToolWindow;
                if (clickThrough) exStyle |= WsExTransparent;
                else exStyle &= ~WsExTransparent;

                SetWindowLongPtrCompat(_hwnd, GwlStyle, new IntPtr(unchecked((long)style)));
                SetWindowLongPtrCompat(_hwnd, GwlExStyle, new IntPtr(unchecked((long)exStyle)));

                var margins = new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
                NativeMethods.DwmExtendFrameIntoClientArea(_hwnd, ref margins);

                NativeMethods.SetWindowPos(_hwnd, HwndTopMost, 0, 0, 0, 0,
                    SwpNoMove | SwpNoSize | SwpNoActivate | SwpFrameChanged);
            }
            else
            {
                ulong style = (baseStyle | WsOverlappedWindow) & ~WsPopup;
                if (currentlyVisible) style |= WsVisible;
                else style &= ~WsVisible;

                ulong exStyle = baseExStyle & ~(WsExTransparent | WsExLayered | WsExTopMost | WsExToolWindow);
                exStyle |= WsExAppWindow;

                SetWindowLongPtrCompat(_hwnd, GwlStyle, new IntPtr(unchecked((long)style)));
                SetWindowLongPtrCompat(_hwnd, GwlExStyle, new IntPtr(unchecked((long)exStyle)));

                var margins = new MARGINS { cxLeftWidth = 0, cxRightWidth = 0, cyTopHeight = 0, cyBottomHeight = 0 };
                NativeMethods.DwmExtendFrameIntoClientArea(_hwnd, ref margins);

                uint studioFlags = SwpNoMove | SwpNoSize | SwpFrameChanged | (currentlyVisible ? 0u : SwpNoActivate);
                NativeMethods.SetWindowPos(_hwnd, HwndNoTopMost, 0, 0, 0, 0, studioFlags);
            }
        }

        public void SetClickThrough(bool clickThrough)
        {
            if (!EnsureWindowAndHook()) return;

            ulong exStyle = (ulong)GetWindowLongPtrCompat(_hwnd, GwlExStyle).ToInt64();
            if (clickThrough) exStyle |= WsExTransparent;
            else exStyle &= ~WsExTransparent;

            SetWindowLongPtrCompat(_hwnd, GwlExStyle, new IntPtr(unchecked((long)exStyle)));
            NativeMethods.SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        }

        public void ShowWindow(bool visible)
        {
            if (!EnsureWindowAndHook()) return;
            if (visible && NativeMethods.IsIconic(_hwnd))
            {
                NativeMethods.ShowWindow(_hwnd, SwRestore);
                return;
            }
            NativeMethods.ShowWindow(_hwnd, visible ? SwShowNoActivate : SwHide);
        }

        public bool IsWindowVisible()
        {
            if (!EnsureWindowAndHook()) return true;
            return NativeMethods.IsWindowVisible(_hwnd);
        }

        public bool IsWindowMinimized()
        {
            return EnsureWindowAndHook() && NativeMethods.IsIconic(_hwnd);
        }

        public WindowRect GetWindowRect()
        {
            if (!EnsureWindowAndHook())
            {
                return new WindowRect(0, 0, Screen.width, Screen.height);
            }

            if (NativeMethods.GetWindowRect(_hwnd, out RECT r))
            {
                return new WindowRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
            }

            return new WindowRect(0, 0, Screen.width, Screen.height);
        }

        public void SetWindowRect(int x, int y, int width, int height)
        {
            if (!EnsureWindowAndHook()) return;
            int safeW = Math.Max(120, width);
            int safeH = Math.Max(120, height);
            NativeMethods.SetWindowPos(_hwnd, IntPtr.Zero, x, y, safeW, safeH, SwpNoZOrder | SwpNoActivate);
        }

        public Vector2Int GetCursorScreenPos()
        {
            if (NativeMethods.GetCursorPos(out POINT pt))
            {
                return new Vector2Int(pt.X, pt.Y);
            }
            return Vector2Int.zero;
        }

        public bool TryGetCursorClientPoint(out int clientX, out int clientY, out int clientWidth, out int clientHeight)
        {
            clientX = 0;
            clientY = 0;
            clientWidth = 0;
            clientHeight = 0;

            if (!EnsureWindowAndHook()) return false;
            if (!NativeMethods.GetClientRect(_hwnd, out RECT clientRect)) return false;

            clientWidth = clientRect.Right - clientRect.Left;
            clientHeight = clientRect.Bottom - clientRect.Top;
            if (clientWidth <= 0 || clientHeight <= 0) return false;

            if (!NativeMethods.GetCursorPos(out POINT pt)) return false;
            if (!NativeMethods.ScreenToClient(_hwnd, ref pt)) return false;

            clientX = pt.X;
            clientY = pt.Y;
            return true;
        }

        public bool IsFullscreenAppActive()
        {
            if (NativeMethods.SHQueryUserNotificationState(out QueryUserNotificationState state) != 0)
            {
                return false;
            }

            bool isDndState = state == QueryUserNotificationState.QunsBusy ||
                              state == QueryUserNotificationState.QunsRunningD3DFullScreen ||
                              state == QueryUserNotificationState.QunsPresentationMode;

            if (!isDndState) return false;

            IntPtr fg = NativeMethods.GetForegroundWindow();
            return fg == IntPtr.Zero || fg != _hwnd;
        }

        public bool TryGetSystemIdleSeconds(out double idleSeconds)
        {
            idleSeconds = 0.0;
            var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
            if (!NativeMethods.GetLastInputInfo(ref info))
            {
                return false;
            }

            ulong nowTicks = NativeMethods.GetTickCount64();
            uint nowLow32 = unchecked((uint)nowTicks);
            int signedDeltaMs = unchecked((int)(nowLow32 - info.dwTime));
            uint elapsedMs = signedDeltaMs > 0 ? (uint)signedDeltaMs : 0u;
            idleSeconds = elapsedMs / 1000.0;
            return true;
        }

        public bool TryGetPowerStatus(out bool onAcPower, out int batteryPercent)
        {
            onAcPower = true;
            batteryPercent = 100;
            if (!NativeMethods.GetSystemPowerStatus(out SYSTEM_POWER_STATUS status))
            {
                return false;
            }

            // ACLineStatus: 0 = Offline (Battery), 1 = Online (AC), 255 = Unknown
            onAcPower = status.ACLineStatus != 0;
            batteryPercent = status.BatteryLifePercent <= 100 ? status.BatteryLifePercent : -1;
            return true;
        }

        public bool TryGetMemoryStatus(out float memoryLoadPercent, out ulong availablePhysicalMb)
        {
            memoryLoadPercent = 0f;
            availablePhysicalMb = 0UL;
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            if (!NativeMethods.GlobalMemoryStatusEx(ref mem))
            {
                return false;
            }

            memoryLoadPercent = Math.Clamp((float)mem.dwMemoryLoad, 0f, 100f);
            availablePhysicalMb = mem.ullAvailPhys / (1024UL * 1024UL);
            return true;
        }

        public IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas()
        {
            _monitorScratch.Clear();
            NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, _enumMonitorsDelegate, IntPtr.Zero);
            if (_monitorScratch.Count == 0)
            {
                _monitorScratch.Add(GetFallbackPrimaryWorkArea());
            }
            return _monitorScratch.ToArray();
        }

        private bool OnMonitorEnumerated(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData)
        {
            var info = new MONITORINFOEXW
            {
                cbSize = (uint)Marshal.SizeOf<MONITORINFOEXW>()
            };

            if (NativeMethods.GetMonitorInfoW(hMonitor, ref info))
            {
                _monitorScratch.Add(new MonitorWorkArea(
                    info.rcWork.Left,
                    info.rcWork.Top,
                    info.rcWork.Right,
                    info.rcWork.Bottom,
                    (info.dwFlags & MonitorInfoFPrimary) != 0,
                    info.szDevice));
            }
            return true;
        }

        public MonitorWorkArea GetPrimaryWorkArea()
        {
            IReadOnlyList<MonitorWorkArea> monitors = GetMonitorWorkAreas();
            for (int i = 0; i < monitors.Count; i++)
            {
                if (monitors[i].IsPrimary) return monitors[i];
            }
            return monitors.Count > 0 ? monitors[0] : GetFallbackPrimaryWorkArea();
        }

        public MonitorWorkArea GetCurrentMonitorWorkArea()
        {
            if (EnsureWindowAndHook())
            {
                IntPtr hMon = NativeMethods.MonitorFromWindow(_hwnd, MonitorDefaultToNearest);
                if (hMon != IntPtr.Zero)
                {
                    var info = new MONITORINFOEXW
                    {
                        cbSize = (uint)Marshal.SizeOf<MONITORINFOEXW>()
                    };
                    if (NativeMethods.GetMonitorInfoW(hMon, ref info))
                    {
                        return new MonitorWorkArea(
                            info.rcWork.Left,
                            info.rcWork.Top,
                            info.rcWork.Right,
                            info.rcWork.Bottom,
                            (info.dwFlags & MonitorInfoFPrimary) != 0,
                            info.szDevice);
                    }
                }
            }

            return GetPrimaryWorkArea();
        }

        public Win32DisplayStereoInfo ProbeActiveDisplayStereoInfo()
        {
            MonitorWorkArea current = GetCurrentMonitorWorkArea();
            if (!string.IsNullOrWhiteSpace(current.DeviceName))
            {
                try
                {
                    var dev = new DISPLAY_DEVICEW { cb = (uint)Marshal.SizeOf<DISPLAY_DEVICEW>() };
                    if (NativeMethods.EnumDisplayDevicesW(current.DeviceName, 0u, ref dev, 0u) &&
                        !string.IsNullOrWhiteSpace(dev.DeviceString))
                    {
                        string friendly = dev.DeviceString.Trim();
                        string upper = friendly.ToUpperInvariant();
                        bool isLightField =
                            upper.Contains("LOOKING GLASS", StringComparison.Ordinal) ||
                            upper.Contains("SPATIALLABS", StringComparison.Ordinal) ||
                            upper.Contains("SRDISPLAY", StringComparison.Ordinal) ||
                            upper.Contains("ELF-SR", StringComparison.Ordinal) ||
                            upper.Contains("LIGHT FIELD", StringComparison.Ordinal);
                        bool isSbs3D = !isLightField && (
                            upper.Contains("3D VISION", StringComparison.Ordinal) ||
                            upper.Contains("STEREO 3D", StringComparison.Ordinal) ||
                            upper.Contains("SBS 3D", StringComparison.Ordinal));
                        return new Win32DisplayStereoInfo(friendly, isLightField, isSbs3D);
                    }
                }
                catch (Exception)
                {
                    // Fall back cleanly to Standard 2D capability
                }
            }
            return Win32DisplayStereoInfo.Standard2D();
        }

        private static MonitorWorkArea GetFallbackPrimaryWorkArea()
        {
            int w = Math.Max(800, Display.main.systemWidth);
            int h = Math.Max(600, Display.main.systemHeight);
            return new MonitorWorkArea(0, 0, w, h, true, "DISPLAY1");
        }

        public void ShowTrayIcon(string tooltip)
        {
            if (!EnsureWindowAndHook()) return;
            if (!string.IsNullOrWhiteSpace(tooltip))
            {
                _trayTooltip = tooltip.Length > 127 ? tooltip.Substring(0, 127) : tooltip;
            }

            NOTIFYICONDATAW nid = CreateNotifyIconData();
            uint msg = _trayCreated ? NimModify : NimAdd;
            if (NativeMethods.Shell_NotifyIconW(msg, ref nid))
            {
                _trayCreated = true;
            }
        }

        public void UpdateTrayMenuState(bool isVisible, DesktopWindowMode mode, bool clickThroughLocked, bool focusTimerRunning = false)
        {
            _trayVisible = isVisible;
            _trayMode = mode;
            _trayClickThroughLocked = clickThroughLocked;
            _trayFocusTimerRunning = focusTimerRunning;

            if (_trayCreated && EnsureWindowAndHook())
            {
                NOTIFYICONDATAW nid = CreateNotifyIconData();
                NativeMethods.Shell_NotifyIconW(NimModify, ref nid);
            }
        }

        public void HideTrayIcon()
        {
            if (!_trayCreated || _hwnd == IntPtr.Zero) return;
            NOTIFYICONDATAW nid = CreateNotifyIconData();
            NativeMethods.Shell_NotifyIconW(NimDelete, ref nid);
            _trayCreated = false;
        }

        public bool ShowTrayBalloonToast(string title, string message, bool isWarning = false)
        {
            if (_disposed || !_trayCreated || !EnsureWindowAndHook()) return false;
            string safeTitle = string.IsNullOrWhiteSpace(title) ? "Shiba Miyuki" : title.Replace("\r", " ").Replace("\n", " ").Trim();
            if (safeTitle.Length > 63) safeTitle = safeTitle.Substring(0, 63);
            string safeMsg = string.IsNullOrWhiteSpace(message) ? "Ready." : message.Replace("\r", " ").Replace("\n", " ").Trim();
            if (safeMsg.Length > 255) safeMsg = safeMsg.Substring(0, 255);

            NOTIFYICONDATAW nid = CreateNotifyIconData();
            nid.uFlags = NifMessage | NifIcon | NifTip | NifInfo;
            nid.szInfoTitle = safeTitle;
            nid.szInfo = safeMsg;
            nid.dwInfoFlags = isWarning ? NiifWarning : NiifInfo;
            return NativeMethods.Shell_NotifyIconW(NimModify, ref nid);
        }

        private NOTIFYICONDATAW CreateNotifyIconData()
        {
            return new NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _hwnd,
                uID = TrayIconId,
                uFlags = NifMessage | NifIcon | NifTip,
                uCallbackMessage = WmTrayIcon,
                hIcon = ResolveTrayIconHandle(),
                szTip = _trayTooltip ?? "Shiba Miyuki Companion",
                szInfo = string.Empty,
                szInfoTitle = string.Empty
            };
        }

        private IntPtr ResolveTrayIconHandle()
        {
            if (_hwnd != IntPtr.Zero)
            {
                IntPtr icon = NativeMethods.SendMessageW(_hwnd, WmGetIcon, IntPtr.Zero, IntPtr.Zero);
                if (icon != IntPtr.Zero) return icon;

                icon = GetClassLongPtrCompat(_hwnd, GclpHIconSm);
                if (icon != IntPtr.Zero) return icon;

                icon = GetClassLongPtrCompat(_hwnd, GclpHIcon);
                if (icon != IntPtr.Zero) return icon;
            }

            return NativeMethods.LoadIconW(IntPtr.Zero, IdiApplication);
        }

        public bool RegisterSummonHotkey()
        {
            if (!EnsureWindowAndHook()) return false;
            if (_hotkeyRegistered) return true;

            _hotkeyRegistered = NativeMethods.RegisterHotKey(_hwnd, SummonHotkeyId, ModControl | ModShift | ModNoRepeat, VkM);
            return _hotkeyRegistered;
        }

        public void UnregisterSummonHotkey()
        {
            if (!_hotkeyRegistered || _hwnd == IntPtr.Zero) return;
            NativeMethods.UnregisterHotKey(_hwnd, SummonHotkeyId);
            _hotkeyRegistered = false;
        }

        public bool RegisterPushToTalkHotkey()
        {
            if (!EnsureWindowAndHook()) return false;
            if (_pttHotkeyRegistered) return true;

            _pttHotkeyRegistered = NativeMethods.RegisterHotKey(_hwnd, PushToTalkHotkeyId, ModControl | ModShift | ModNoRepeat, VkSpace);
            return _pttHotkeyRegistered;
        }

        public void UnregisterPushToTalkHotkey()
        {
            if (!_pttHotkeyRegistered || _hwnd == IntPtr.Zero) return;
            NativeMethods.UnregisterHotKey(_hwnd, PushToTalkHotkeyId);
            _pttHotkeyRegistered = false;
        }

        public string OpenFileDialog(string title, string filter, string defaultExt)
        {
            return RunFileDialog(isSave: false, title, filter, defaultExt, null);
        }

        public string SaveFileDialog(string title, string filter, string defaultExt, string defaultFileName)
        {
            return RunFileDialog(isSave: true, title, filter, defaultExt, defaultFileName);
        }

        private string RunFileDialog(bool isSave, string title, string filter, string defaultExt, string defaultFileName)
        {
            EnsureWindowAndHook();

            const int MaxFileChars = 1024;
            string savedCwd = null;
            try { savedCwd = Environment.CurrentDirectory; }
            catch (Exception) { /* Best-effort snapshot */ }

            IntPtr filterPtr = IntPtr.Zero;
            IntPtr filePtr = IntPtr.Zero;

            try
            {
                filterPtr = AllocFilterBuffer(filter);
                filePtr = Marshal.AllocHGlobal(MaxFileChars * 2);

                byte[] zero = new byte[MaxFileChars * 2];
                Marshal.Copy(zero, 0, filePtr, zero.Length);

                if (!string.IsNullOrEmpty(defaultFileName))
                {
                    char[] nameChars = defaultFileName.ToCharArray();
                    int copyLen = Math.Min(nameChars.Length, MaxFileChars - 1);
                    Marshal.Copy(nameChars, 0, filePtr, copyLen);
                }

                var ofn = new OPENFILENAMEW
                {
                    lStructSize = Marshal.SizeOf<OPENFILENAMEW>(),
                    hwndOwner = _hwnd,
                    lpstrFilter = filterPtr,
                    nFilterIndex = 1,
                    lpstrFile = filePtr,
                    nMaxFile = MaxFileChars,
                    lpstrTitle = title,
                    lpstrDefExt = defaultExt,
                    Flags = OfnNoChangeDir | OfnExplorer | OfnPathMustExist |
                            (isSave ? OfnOverwritePrompt : OfnFileMustExist)
                };

                bool ok = isSave
                    ? NativeMethods.GetSaveFileNameW(ref ofn)
                    : NativeMethods.GetOpenFileNameW(ref ofn);

                return ok ? Marshal.PtrToStringUni(filePtr) : null;
            }
            finally
            {
                if (!string.IsNullOrEmpty(savedCwd))
                {
                    try
                    {
                        if (!string.Equals(Environment.CurrentDirectory, savedCwd, StringComparison.OrdinalIgnoreCase) &&
                            System.IO.Directory.Exists(savedCwd))
                        {
                            Environment.CurrentDirectory = savedCwd;
                        }
                    }
                    catch (Exception)
                    {
                        // Best-effort CWD restore
                    }
                }
                if (filterPtr != IntPtr.Zero) Marshal.FreeHGlobal(filterPtr);
                if (filePtr != IntPtr.Zero) Marshal.FreeHGlobal(filePtr);
            }
        }

        private static IntPtr AllocFilterBuffer(string filter)
        {
            string normalized = string.IsNullOrEmpty(filter)
                ? "All Files (*.*)\0*.*\0\0"
                : filter.Replace('|', '\0');

            if (!normalized.EndsWith("\0\0", StringComparison.Ordinal))
            {
                normalized = normalized.EndsWith("\0", StringComparison.Ordinal)
                    ? normalized + "\0"
                    : normalized + "\0\0";
            }

            char[] chars = normalized.ToCharArray();
            IntPtr ptr = Marshal.AllocHGlobal(chars.Length * 2);
            Marshal.Copy(chars, 0, ptr, chars.Length);
            return ptr;
        }

        public void ProcessNativeMessages()
        {
            if (_disposed) return;

            bool showMenu;
            int hotkeyCount;
            int pttHotkeyCount;
            bool displayChanged;
            TrayMenuCommand[] commands = null;

            lock (_queueGate)
            {
                showMenu = _pendingShowContextMenu;
                _pendingShowContextMenu = false;

                hotkeyCount = _pendingHotkeyCount;
                _pendingHotkeyCount = 0;

                pttHotkeyCount = _pendingPttHotkeyCount;
                _pendingPttHotkeyCount = 0;

                displayChanged = _pendingDisplayChange;
                _pendingDisplayChange = false;

                if (_pendingTrayCommands.Count > 0)
                {
                    commands = _pendingTrayCommands.ToArray();
                    _pendingTrayCommands.Clear();
                }
            }

            if (showMenu)
            {
                ShowNativeTrayContextMenu();
                if (_disposed) return;
            }

            if (commands != null)
            {
                for (int i = 0; i < commands.Length; i++)
                {
                    if (_disposed) return;
                    OnTrayCommand?.Invoke(commands[i]);
                    if (_disposed) return;
                }
            }

            for (int i = 0; i < hotkeyCount; i++)
            {
                if (_disposed) return;
                OnSummonHotkeyPressed?.Invoke();
                if (_disposed) return;
            }

            for (int i = 0; i < pttHotkeyCount; i++)
            {
                if (_disposed) return;
                OnPushToTalkHotkeyPressed?.Invoke();
                if (_disposed) return;
            }

            if (displayChanged && !_disposed)
            {
                OnDisplayChanged?.Invoke();
            }
        }

        private void ShowNativeTrayContextMenu()
        {
            if (_disposed || _hwnd == IntPtr.Zero) return;

            IntPtr hMenu = NativeMethods.CreatePopupMenu();
            if (hMenu == IntPtr.Zero) return;

            IntPtr tempOwner = IntPtr.Zero;
            try
            {
                NativeMethods.AppendMenuW(hMenu, MfString, new UIntPtr(CmdShowHide), _trayVisible ? "Hide Companion" : "Show Companion");
                NativeMethods.AppendMenuW(hMenu, MfString, new UIntPtr(CmdToggleMode),
                    _trayMode == DesktopWindowMode.Overlay ? "Switch to Studio Mode" : "Switch to Overlay Mode");
                NativeMethods.AppendMenuW(hMenu, MfString | (_trayClickThroughLocked ? MfChecked : MfUnchecked),
                    new UIntPtr(CmdClickThroughLock), "Click-Through Lock");
                NativeMethods.AppendMenuW(hMenu, MfString | (_trayFocusTimerRunning ? MfChecked : MfUnchecked),
                    new UIntPtr(CmdFocusTimer), "Focus Timer");
                NativeMethods.AppendMenuW(hMenu, MfString, new UIntPtr(CmdQuickDueCard), "Quick Study Flashcard");
                NativeMethods.AppendMenuW(hMenu, MfString, new UIntPtr(CmdSyncLanNow), "Sync LAN Mesh Now");
                NativeMethods.AppendMenuW(hMenu, MfString, new UIntPtr(CmdToggleMiniWidget), "Toggle Live Mini-Widget");
                NativeMethods.AppendMenuW(hMenu, MfString, new UIntPtr(CmdToggleHibernate), "Toggle Cold Hibernation");
                NativeMethods.AppendMenuW(hMenu, MfString, new UIntPtr(CmdSnapBottomRight), "Snap Bottom-Right");
                NativeMethods.AppendMenuW(hMenu, MfSeparator, UIntPtr.Zero, null);
                NativeMethods.AppendMenuW(hMenu, MfString, new UIntPtr(CmdQuit), "Quit");

                NativeMethods.GetCursorPos(out POINT pt);

                IntPtr ownerHwnd = _hwnd;
                if (!NativeMethods.IsWindowVisible(_hwnd))
                {
                    tempOwner = NativeMethods.CreateWindowExW(
                        WsExToolWindow | WsExTopMost,
                        "STATIC",
                        string.Empty,
                        WsPopup,
                        pt.X,
                        pt.Y,
                        0,
                        0,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        IntPtr.Zero);
                    if (tempOwner != IntPtr.Zero)
                    {
                        NativeMethods.ShowWindow(tempOwner, SwShowNoActivate);
                        ownerHwnd = tempOwner;
                    }
                }

                NativeMethods.SetForegroundWindow(ownerHwnd);
                uint selected = NativeMethods.TrackPopupMenuEx(
                    hMenu,
                    TpmRightButton | TpmReturnCmd | TpmNonotify,
                    pt.X,
                    pt.Y,
                    ownerHwnd,
                    IntPtr.Zero);

                NativeMethods.PostMessageW(ownerHwnd, WmNull, IntPtr.Zero, IntPtr.Zero);

                if (_disposed) return;

                switch ((int)selected)
                {
                    case CmdShowHide:
                        OnTrayCommand?.Invoke(TrayMenuCommand.ShowHide);
                        break;
                    case CmdToggleMode:
                        OnTrayCommand?.Invoke(TrayMenuCommand.ToggleMode);
                        break;
                    case CmdClickThroughLock:
                        OnTrayCommand?.Invoke(TrayMenuCommand.ToggleClickThroughLock);
                        break;
                    case CmdFocusTimer:
                        OnTrayCommand?.Invoke(TrayMenuCommand.FocusTimer);
                        break;
                    case CmdSnapBottomRight:
                        OnTrayCommand?.Invoke(TrayMenuCommand.SnapBottomRight);
                        break;
                    case CmdSyncLanNow:
                        OnTrayCommand?.Invoke(TrayMenuCommand.SyncLanNow);
                        break;
                    case CmdQuickDueCard:
                        OnTrayCommand?.Invoke(TrayMenuCommand.QuickDueCard);
                        break;
                    case CmdToggleHibernate:
                        OnTrayCommand?.Invoke(TrayMenuCommand.ToggleHibernate);
                        break;
                    case CmdToggleMiniWidget:
                        OnTrayCommand?.Invoke(TrayMenuCommand.ToggleMiniWidget);
                        break;
                    case CmdQuit:
                        OnTrayCommand?.Invoke(TrayMenuCommand.Quit);
                        break;
                }
            }
            finally
            {
                if (tempOwner != IntPtr.Zero)
                {
                    NativeMethods.DestroyWindow(tempOwner);
                }
                NativeMethods.DestroyMenu(hMenu);
            }
        }

        private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == WmTrayIcon)
            {
                uint subMsg = (uint)(unchecked((int)lParam.ToInt64()) & 0xFFFF);
                if (subMsg == WmLButtonUp || subMsg == WmLButtonDblClk)
                {
                    lock (_queueGate)
                    {
                        _pendingTrayCommands.Enqueue(TrayMenuCommand.ShowHide);
                    }
                }
                else if (subMsg == WmRButtonUp || subMsg == WmContextMenu)
                {
                    lock (_queueGate)
                    {
                        _pendingShowContextMenu = true;
                    }
                }
                return IntPtr.Zero;
            }

            if (msg == WmHotKey)
            {
                long hotkeyId = wParam.ToInt64();
                if (hotkeyId == SummonHotkeyId)
                {
                    lock (_queueGate)
                    {
                        _pendingHotkeyCount++;
                    }
                    return IntPtr.Zero;
                }
                if (hotkeyId == PushToTalkHotkeyId)
                {
                    lock (_queueGate)
                    {
                        _pendingPttHotkeyCount++;
                    }
                    return IntPtr.Zero;
                }
            }

            if (msg == WmDisplayChange)
            {
                lock (_queueGate)
                {
                    _pendingDisplayChange = true;
                }
            }

            IntPtr prev = _prevWndProc;
            if (msg == WmDestroy)
            {
                RestoreWndProc();
            }

            return prev != IntPtr.Zero
                ? NativeMethods.CallWindowProcW(prev, hWnd, msg, wParam, lParam)
                : NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
        }

        private void RestoreWndProc()
        {
            if (_hwnd != IntPtr.Zero && _prevWndProc != IntPtr.Zero && NativeMethods.IsWindow(_hwnd))
            {
                SetWindowLongPtrCompat(_hwnd, GwlpWndProc, _prevWndProc);
            }
            _prevWndProc = IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            UnregisterSummonHotkey();
            UnregisterPushToTalkHotkey();
            HideTrayIcon();
            RestoreWndProc();
        }

        private static IntPtr GetWindowLongPtrCompat(IntPtr hWnd, int nIndex)
        {
            return IntPtr.Size == 8
                ? NativeMethods.GetWindowLongPtrW(hWnd, nIndex)
                : new IntPtr(NativeMethods.GetWindowLongW(hWnd, nIndex));
        }

        private static IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
        {
            return IntPtr.Size == 8
                ? NativeMethods.SetWindowLongPtrW(hWnd, nIndex, dwNewLong)
                : new IntPtr(NativeMethods.SetWindowLongW(hWnd, nIndex, dwNewLong.ToInt32()));
        }

        private static IntPtr GetClassLongPtrCompat(IntPtr hWnd, int nIndex)
        {
            return IntPtr.Size == 8
                ? NativeMethods.GetClassLongPtrW(hWnd, nIndex)
                : new IntPtr(unchecked((int)NativeMethods.GetClassLongW(hWnd, nIndex)));
        }

        private enum QueryUserNotificationState
        {
            QunsNotPresent = 1,
            QunsBusy = 2,
            QunsRunningD3DFullScreen = 3,
            QunsPresentationMode = 4,
            QunsAcceptsNotifications = 5,
            QunsQuietTime = 6,
            QunsApp = 7
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS
        {
            public int cxLeftWidth;
            public int cxRightWidth;
            public int cyTopHeight;
            public int cyBottomHeight;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEXW
        {
            public uint cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NOTIFYICONDATAW
        {
            public uint cbSize;
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szTip;
            public uint dwState;
            public uint dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string szInfo;
            public uint uTimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string szInfoTitle;
            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OPENFILENAMEW
        {
            public int lStructSize;
            public IntPtr hwndOwner;
            public IntPtr hInstance;
            public IntPtr lpstrFilter;
            public IntPtr lpstrCustomFilter;
            public int nMaxCustFilter;
            public int nFilterIndex;
            public IntPtr lpstrFile;
            public int nMaxFile;
            public IntPtr lpstrFileTitle;
            public int nMaxFileTitle;
            public IntPtr lpstrInitialDir;
            public string lpstrTitle;
            public int Flags;
            public short nFileOffset;
            public short nFileExtension;
            public string lpstrDefExt;
            public IntPtr lCustData;
            public IntPtr lpfnHook;
            public IntPtr lpTemplateName;
            public IntPtr pvReserved;
            public int dwReserved;
            public int FlagsEx;
        }

        private static class NativeMethods
        {
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll")]
            public static extern uint GetCurrentThreadId();

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll")]
            public static extern uint GetCurrentProcessId();

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern IntPtr GetActiveWindow();

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern IntPtr GetForegroundWindow();

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool IsWindow(IntPtr hWnd);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool IsWindowVisible(IntPtr hWnd);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool IsIconic(IntPtr hWnd);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern IntPtr CreateWindowExW(
                uint dwExStyle,
                string lpClassName,
                string lpWindowName,
                uint dwStyle,
                int x,
                int y,
                int nWidth,
                int nHeight,
                IntPtr hWndParent,
                IntPtr hMenu,
                IntPtr hInstance,
                IntPtr lpParam);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool DestroyWindow(IntPtr hWnd);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            public static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool EnumThreadWindows(uint dwThreadId, EnumWindowsProc lpfn, IntPtr lParam);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern int GetWindowLongW(IntPtr hWnd, int nIndex);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern int SetWindowLongW(IntPtr hWnd, int nIndex, int dwNewLong);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int nIndex);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern uint GetClassLongW(IntPtr hWnd, int nIndex);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern IntPtr GetClassLongPtrW(IntPtr hWnd, int nIndex);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetCursorPos(out POINT lpPoint);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool SetForegroundWindow(IntPtr hWnd);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            public static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            public static extern IntPtr CallWindowProcW(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            public static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            public static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, EnumMonitorsProc lpfnEnum, IntPtr dwData);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEXW lpmi);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool EnumDisplayDevicesW(string lpDevice, uint iDevNum, ref DISPLAY_DEVICEW lpDisplayDevice, uint dwFlags);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern IntPtr CreatePopupMenu();

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIdNewItem, string lpNewItem);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern uint TrackPopupMenuEx(IntPtr hmenu, uint fuFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool DestroyMenu(IntPtr hMenu);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("dwmapi.dll")]
            public static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("shell32.dll")]
            public static extern int SHQueryUserNotificationState(out QueryUserNotificationState pquns);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetOpenFileNameW(ref OPENFILENAMEW lpofn);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetSaveFileNameW(ref OPENFILENAMEW lpofn);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll")]
            public static extern ulong GetTickCount64();

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public uint BatteryLifeTime;
            public uint BatteryFullLifeTime;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAY_DEVICEW
        {
            public uint cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public uint StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }
#else
        public event Action<TrayMenuCommand> OnTrayCommand { add { } remove { } }
        public event Action OnSummonHotkeyPressed { add { } remove { } }
        public event Action OnPushToTalkHotkeyPressed { add { } remove { } }
        public event Action OnDisplayChanged { add { } remove { } }

        private DesktopWindowMode _mode = DesktopWindowMode.Overlay;
        private bool _clickThrough;
        private bool _visible = true;
        private WindowRect _rect = new WindowRect(100, 100, 460, 640);
        private bool _hotkeyRegistered;
        private bool _pttHotkeyRegistered;
        private bool _disposed;

        public void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough)
        {
            if (_disposed) return;
            _mode = mode;
            _clickThrough = clickThrough;
        }

        public void SetClickThrough(bool clickThrough)
        {
            if (!_disposed) _clickThrough = clickThrough;
        }

        public void ShowWindow(bool visible)
        {
            if (!_disposed) _visible = visible;
        }

        public bool IsWindowVisible() => !_disposed && _visible;
        public bool IsWindowMinimized() => false;
        public WindowRect GetWindowRect() => _rect;

        public void SetWindowRect(int x, int y, int width, int height)
        {
            if (_disposed) return;
            _rect = new WindowRect(x, y, Math.Max(120, width), Math.Max(120, height));
        }

        public Vector2Int GetCursorScreenPos() => Vector2Int.zero;

        public bool TryGetCursorClientPoint(out int clientX, out int clientY, out int clientWidth, out int clientHeight)
        {
            clientWidth = Math.Max(1, Screen.width);
            clientHeight = Math.Max(1, Screen.height);
            Mouse mouse = Mouse.current;
            if (_disposed || mouse == null)
            {
                clientX = -1;
                clientY = -1;
                return false;
            }

            Vector2 pos = mouse.position.ReadValue();
            clientX = Mathf.RoundToInt(pos.x);
            clientY = clientHeight - 1 - Mathf.RoundToInt(pos.y);
            return true;
        }
        public bool IsFullscreenAppActive() => false;

        public bool TryGetSystemIdleSeconds(out double idleSeconds)
        {
            idleSeconds = 0.0;
            return false;
        }

        public bool TryGetPowerStatus(out bool onAcPower, out int batteryPercent)
        {
            onAcPower = true;
            batteryPercent = 100;
            return true;
        }

        public bool TryGetMemoryStatus(out float memoryLoadPercent, out ulong availablePhysicalMb)
        {
            memoryLoadPercent = 0f;
            availablePhysicalMb = 0UL;
            return false;
        }

        public IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas()
        {
            return new[] { GetPrimaryWorkArea() };
        }

        public MonitorWorkArea GetPrimaryWorkArea() => new MonitorWorkArea(0, 0, 1920, 1040, true, "DISPLAY1");
        public MonitorWorkArea GetCurrentMonitorWorkArea() => GetPrimaryWorkArea();
        public Win32DisplayStereoInfo ProbeActiveDisplayStereoInfo() => Win32DisplayStereoInfo.Standard2D();
        public void ShowTrayIcon(string tooltip) { }
        public void UpdateTrayMenuState(bool isVisible, DesktopWindowMode mode, bool clickThroughLocked, bool focusTimerRunning = false) { }
        public void HideTrayIcon() { }

        public string LastToastTitle { get; private set; } = string.Empty;
        public string LastToastMessage { get; private set; } = string.Empty;

        public bool ShowTrayBalloonToast(string title, string message, bool isWarning = false)
        {
            if (_disposed) return false;
            LastToastTitle = title ?? string.Empty;
            LastToastMessage = message ?? string.Empty;
            return true;
        }
        public bool RegisterSummonHotkey() { if (_disposed) return false; _hotkeyRegistered = true; return _hotkeyRegistered; }
        public void UnregisterSummonHotkey() { _hotkeyRegistered = false; }
        public bool RegisterPushToTalkHotkey() { if (_disposed) return false; _pttHotkeyRegistered = true; return _pttHotkeyRegistered; }
        public void UnregisterPushToTalkHotkey() { _pttHotkeyRegistered = false; }
        public string OpenFileDialog(string title, string filter, string defaultExt) => null;
        public string SaveFileDialog(string title, string filter, string defaultExt, string defaultFileName) => null;
        public void ProcessNativeMessages() { }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _hotkeyRegistered = false;
            _pttHotkeyRegistered = false;
            _mode = DesktopWindowMode.Overlay;
            _clickThrough = false;
        }
#endif
    }
}
