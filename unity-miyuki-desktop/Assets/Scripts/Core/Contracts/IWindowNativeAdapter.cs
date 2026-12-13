using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Desktop.Desktop
{
    /// <summary>
    /// Abstracts platform-specific Win32 window styling, tray icon, global hotkey,
    /// multi-monitor geometry, fullscreen detection, and OS file dialogs.
    /// </summary>
    public interface IWindowNativeAdapter : IDisposable
    {
        void SetWindowModeStyle(DesktopWindowMode mode, bool clickThrough);
        void SetClickThrough(bool clickThrough);
        void ShowWindow(bool visible);
        bool IsWindowVisible();
        bool IsWindowMinimized();
        WindowRect GetWindowRect();
        void SetWindowRect(int x, int y, int width, int height);
        Vector2Int GetCursorScreenPos();
        bool TryGetCursorClientPoint(out int clientX, out int clientY, out int clientWidth, out int clientHeight);
        bool IsFullscreenAppActive();
        IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas();
        MonitorWorkArea GetPrimaryWorkArea();
        MonitorWorkArea GetCurrentMonitorWorkArea();
        void ShowTrayIcon(string tooltip);
        void UpdateTrayMenuState(bool isVisible, DesktopWindowMode mode, bool clickThroughLocked, bool focusTimerRunning = false);
        void HideTrayIcon();
        bool RegisterSummonHotkey();
        void UnregisterSummonHotkey();
        bool RegisterPushToTalkHotkey();
        void UnregisterPushToTalkHotkey();
        string OpenFileDialog(string title, string filter, string defaultExt);
        string SaveFileDialog(string title, string filter, string defaultExt, string defaultFileName);
        void ProcessNativeMessages();

        event Action<TrayMenuCommand> OnTrayCommand;
        event Action OnSummonHotkeyPressed;
        event Action OnPushToTalkHotkeyPressed;
        event Action OnDisplayChanged;
    }
}
