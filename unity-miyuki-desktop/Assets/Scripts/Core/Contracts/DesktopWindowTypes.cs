using System;

namespace JoyfulPascal.Desktop.Desktop
{
    /// <summary>
    /// Presentation mode for the desktop companion window.
    /// </summary>
    public enum DesktopWindowMode
    {
        Overlay = 0,
        Studio = 1
    }

    /// <summary>
    /// Screen-edge snapping anchors within a monitor's taskbar-safe work area.
    /// </summary>
    public enum DesktopCornerAnchor
    {
        BottomRight = 0,
        BottomLeft = 1,
        TopRight = 2,
        TopLeft = 3,
        Center = 4
    }

    /// <summary>
    /// Commands dispatched from the Windows system tray context menu.
    /// </summary>
    public enum TrayMenuCommand
    {
        ShowHide = 0,
        ToggleMode = 1,
        ToggleClickThroughLock = 2,
        FocusTimer = 3,
        SnapBottomRight = 4,
        Quit = 5,
        SyncLanNow = 6,
        QuickDueCard = 7,
        ToggleHibernate = 8,
        ToggleMiniWidget = 9
    }

    /// <summary>
    /// Published when a U18 tray quick-action (LAN sync, quick due card, hibernation, or live mini-widget) is clicked.
    /// </summary>
    public readonly struct TrayQuickActionRequestedEvent
    {
        public readonly TrayMenuCommand Command;

        public TrayQuickActionRequestedEvent(TrayMenuCommand command)
        {
            Command = command;
        }
    }

    /// <summary>
    /// Monitor taskbar-safe work area rectangle in virtual desktop screen coordinates.
    /// </summary>
    [Serializable]
    public readonly struct MonitorWorkArea : IEquatable<MonitorWorkArea>
    {
        public readonly int Left;
        public readonly int Top;
        public readonly int Right;
        public readonly int Bottom;
        public readonly bool IsPrimary;
        public readonly string DeviceName;

        public int Width => Right - Left;
        public int Height => Bottom - Top;
        public bool IsValid => Width > 0 && Height > 0;

        public MonitorWorkArea(int left, int top, int right, int bottom, bool isPrimary = false, string deviceName = null)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
            IsPrimary = isPrimary;
            DeviceName = deviceName ?? string.Empty;
        }

        public bool ContainsPoint(int x, int y)
        {
            return x >= Left && x < Right && y >= Top && y < Bottom;
        }

        public long IntersectionArea(WindowRect rect)
        {
            int ix1 = Math.Max(Left, rect.X);
            int iy1 = Math.Max(Top, rect.Y);
            int ix2 = Math.Min(Right, rect.Right);
            int iy2 = Math.Min(Bottom, rect.Bottom);
            if (ix2 <= ix1 || iy2 <= iy1) return 0L;
            return (long)(ix2 - ix1) * (iy2 - iy1);
        }

        public bool Equals(MonitorWorkArea other)
        {
            return Left == other.Left && Top == other.Top && Right == other.Right &&
                   Bottom == other.Bottom && IsPrimary == other.IsPrimary &&
                   string.Equals(DeviceName, other.DeviceName, StringComparison.Ordinal);
        }

        public override bool Equals(object obj) => obj is MonitorWorkArea other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Left, Top, Right, Bottom, IsPrimary, DeviceName);
    }

    /// <summary>
    /// Window rectangle in virtual desktop screen coordinates (top-left origin).
    /// </summary>
    [Serializable]
    public readonly struct WindowRect : IEquatable<WindowRect>
    {
        public readonly int X;
        public readonly int Y;
        public readonly int Width;
        public readonly int Height;

        public int Right => X + Width;
        public int Bottom => Y + Height;
        public bool IsValid => Width > 0 && Height > 0;

        public WindowRect(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public bool Equals(WindowRect other)
        {
            return X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;
        }

        public override bool Equals(object obj) => obj is WindowRect other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y, Width, Height);
    }

    /// <summary>
    /// Published when the companion switches between Overlay and Studio mode or toggles click-through lock.
    /// </summary>
    public readonly struct WindowModeChangedEvent
    {
        public readonly DesktopWindowMode Mode;
        public readonly bool ClickThroughLocked;

        public WindowModeChangedEvent(DesktopWindowMode mode, bool clickThroughLocked)
        {
            Mode = mode;
            ClickThroughLocked = clickThroughLocked;
        }
    }

    /// <summary>
    /// Published when fullscreen Do-Not-Disturb auto-hides or restores the overlay window.
    /// </summary>
    public readonly struct FullscreenDndChangedEvent
    {
        public readonly bool IsSuppressed;

        public FullscreenDndChangedEvent(bool isSuppressed)
        {
            IsSuppressed = isSuppressed;
        }
    }

    /// <summary>
    /// Published when the active VRM avatar is hot-swapped or reset to Shiba Miyuki.
    /// </summary>
    public readonly struct AvatarChangedEvent
    {
        public readonly bool IsCustomAvatar;
        public readonly string ModelPath;
        public readonly string DisplayName;

        public AvatarChangedEvent(bool isCustomAvatar, string modelPath, string displayName)
        {
            IsCustomAvatar = isCustomAvatar;
            ModelPath = modelPath ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
        }
    }

    /// <summary>
    /// Published when the tray Focus Timer command is triggered.
    /// </summary>
    public readonly struct TrayFocusTimerRequestedEvent
    {
    }

    /// <summary>
    /// Published when the user clicks Quit in the system tray context menu.
    /// </summary>
    public readonly struct CompanionQuitRequestedEvent
    {
    }
}
