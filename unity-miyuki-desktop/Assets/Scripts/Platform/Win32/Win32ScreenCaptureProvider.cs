using System;
using JoyfulPascal.Desktop.AI;
using UnityEngine;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine.Experimental.Rendering;
#endif

namespace JoyfulPascal.Desktop.Desktop
{
    /// <summary>
    /// Zero-disk Windows GDI screen capture provider strictly isolated inside Platform/Win32.
    /// Excludes Miyuki's WsExLayered overlay automatically (SRCCOPY without CAPTUREBLT),
    /// blocks sensitive window titles and self-process windows before touching GDI,
    /// and encodes JPEG + 8x8 luma grid + 64-bit dHash strictly in RAM.
    /// </summary>
    public sealed class Win32ScreenCaptureProvider : IScreenCaptureProvider
    {
        public delegate ScreenCaptureFrame ScreenCaptureOverrideDelegate(
            ScreenCaptureMode mode,
            int maxWidth,
            int maxHeight,
            int jpegQuality);

        private bool _disposed;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private const int SmXVirtualScreen = 76;
        private const int SmYVirtualScreen = 77;
        private const int SmCxVirtualScreen = 78;
        private const int SmCyVirtualScreen = 79;
        private const int SmCxScreen = 0;
        private const int SmCyScreen = 1;

        private const uint MonitorDefaultToPrimary = 1u;
        private const uint MonitorDefaultToNearest = 2u;
        private const int HalftoneStretchMode = 4;
        private const uint SrcCopy = 0x00CC0020u; // Intentionally NO CAPTUREBLT (0x40000000u)
        private const uint BiRgb = 0u;
        private const uint DibRgbColors = 0u;
        private const uint ProcessQueryLimitedInformation = 0x1000u;

        public bool IsSupported => !_disposed;

        public string GetForegroundWindowTitle()
        {
            if (_disposed) return string.Empty;
            IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
            return ReadWindowTitle(fgHwnd);
        }

        public ScreenCaptureFrame CaptureFrame(
            ScreenCaptureMode mode = ScreenCaptureMode.ForegroundWindow,
            int maxWidth = 640,
            int maxHeight = 360,
            int jpegQuality = 72)
        {
            if (_disposed)
            {
                return new ScreenCaptureFrame { Success = false, Reason = "Screen capture provider is disposed." };
            }

            int safeMaxW = Math.Clamp(maxWidth, 64, 1920);
            int safeMaxH = Math.Clamp(maxHeight, 64, 1080);
            int safeQuality = Math.Clamp(jpegQuality, 25, 95);

            IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
            string fgTitle = ReadWindowTitle(fgHwnd);
            uint fgPid = 0;
            if (fgHwnd != IntPtr.Zero)
            {
                NativeMethods.GetWindowThreadProcessId(fgHwnd, out fgPid);
            }

            uint selfPid = NativeMethods.GetCurrentProcessId();
            if (mode == ScreenCaptureMode.ForegroundWindow)
            {
                if (fgHwnd == IntPtr.Zero ||
                    !NativeMethods.IsWindow(fgHwnd) ||
                    !NativeMethods.IsWindowVisible(fgHwnd) ||
                    NativeMethods.IsIconic(fgHwnd))
                {
                    return new ScreenCaptureFrame
                    {
                        Success = false,
                        WindowTitle = fgTitle,
                        Reason = "No visible foreground window."
                    };
                }

                if (fgPid == selfPid)
                {
                    return new ScreenCaptureFrame
                    {
                        Success = false,
                        BlockedByPrivacy = true,
                        WindowTitle = fgTitle,
                        Reason = "Self-process foreground window excluded."
                    };
                }
            }

            // Skip pixel reads BEFORE touching GDI when foreground title or process matches sensitive tokens
            if (WatchAlongPrivacyFilter.TryMatchSensitiveToken(fgTitle, out string titleToken))
            {
                return new ScreenCaptureFrame
                {
                    Success = false,
                    BlockedByPrivacy = true,
                    WindowTitle = fgTitle,
                    Reason = $"Blocked sensitive window title ({titleToken})."
                };
            }

            string processName = ReadProcessName(fgPid);
            if (WatchAlongPrivacyFilter.TryMatchSensitiveToken(processName, out string procToken))
            {
                return new ScreenCaptureFrame
                {
                    Success = false,
                    BlockedByPrivacy = true,
                    WindowTitle = fgTitle,
                    ProcessName = processName,
                    Reason = $"Blocked sensitive process ({procToken})."
                };
            }

            if (!TryResolveSourceRect(mode, fgHwnd, out RECT srcRect, out string rectErr))
            {
                return new ScreenCaptureFrame
                {
                    Success = false,
                    WindowTitle = fgTitle,
                    ProcessName = processName,
                    Reason = rectErr
                };
            }

            int srcW = srcRect.Right - srcRect.Left;
            int srcH = srcRect.Bottom - srcRect.Top;
            if (srcW < 8 || srcH < 8)
            {
                return new ScreenCaptureFrame
                {
                    Success = false,
                    WindowTitle = fgTitle,
                    ProcessName = processName,
                    Reason = "Capture region is empty or too small."
                };
            }

            double scale = Math.Min((double)safeMaxW / srcW, (double)safeMaxH / srcH);
            if (scale > 1.0) scale = 1.0;
            int dstW = Math.Max(16, ((int)Math.Round(srcW * scale)) & ~1);
            int dstH = Math.Max(16, ((int)Math.Round(srcH * scale)) & ~1);

            IntPtr screenDc = IntPtr.Zero;
            IntPtr memDc = IntPtr.Zero;
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr prevObj = IntPtr.Zero;
            bool hasSelectedObj = false;

            try
            {
                screenDc = NativeMethods.GetDC(IntPtr.Zero);
                if (screenDc == IntPtr.Zero)
                {
                    return FailFrame(fgTitle, processName, "GetDC returned null.");
                }

                memDc = NativeMethods.CreateCompatibleDC(screenDc);
                if (memDc == IntPtr.Zero)
                {
                    return FailFrame(fgTitle, processName, "CreateCompatibleDC returned null.");
                }

                hBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, dstW, dstH);
                if (hBitmap == IntPtr.Zero)
                {
                    return FailFrame(fgTitle, processName, "CreateCompatibleBitmap returned null.");
                }

                prevObj = NativeMethods.SelectObject(memDc, hBitmap);
                if (prevObj == IntPtr.Zero)
                {
                    return FailFrame(fgTitle, processName, "SelectObject failed.");
                }
                hasSelectedObj = true;

                NativeMethods.SetStretchBltMode(memDc, HalftoneStretchMode);
                bool bltOk = NativeMethods.StretchBlt(
                    memDc, 0, 0, dstW, dstH,
                    screenDc, srcRect.Left, srcRect.Top, srcW, srcH,
                    SrcCopy);
                if (!bltOk)
                {
                    return FailFrame(fgTitle, processName, "StretchBlt failed.");
                }

                // MSDN requirement: deselect hBitmap before calling GetDIBits
                NativeMethods.SelectObject(memDc, prevObj);
                hasSelectedObj = false;

                var bmi = new BITMAPINFO
                {
                    bmiHeader = new BITMAPINFOHEADER
                    {
                        biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                        biWidth = dstW,
                        biHeight = dstH,
                        biPlanes = 1,
                        biBitCount = 32,
                        biCompression = BiRgb,
                        biSizeImage = (uint)(dstW * dstH * 4)
                    },
                    bmiColors = 0u
                };

                byte[] bgra = new byte[dstW * dstH * 4];
                int lines = NativeMethods.GetDIBits(screenDc, hBitmap, 0u, (uint)dstH, bgra, ref bmi, DibRgbColors);
                if (lines <= 0)
                {
                    return FailFrame(fgTitle, processName, "GetDIBits failed.");
                }

                byte[] rgb24 = new byte[dstW * dstH * 3];
                int pixelCount = dstW * dstH;
                for (int i = 0; i < pixelCount; i++)
                {
                    int s = i * 4;
                    int d = i * 3;
                    rgb24[d] = bgra[s + 2];
                    rgb24[d + 1] = bgra[s + 1];
                    rgb24[d + 2] = bgra[s];
                }

                ScreenFrameMetrics.ComputeLumaAndDHash(rgb24, dstW, dstH, out float[] lumaGrid, out ulong dHash);
                byte[] jpegBytes = ImageConversion.EncodeArrayToJPG(
                    rgb24,
                    GraphicsFormat.R8G8B8_SRGB,
                    (uint)dstW,
                    (uint)dstH,
                    (uint)(dstW * 3),
                    safeQuality);

                if (jpegBytes == null || jpegBytes.Length == 0)
                {
                    return FailFrame(fgTitle, processName, "JPEG encoding produced empty buffer.");
                }

                return new ScreenCaptureFrame
                {
                    Success = true,
                    WindowTitle = fgTitle,
                    ProcessName = processName,
                    Width = dstW,
                    Height = dstH,
                    ImageBase64Jpeg = Convert.ToBase64String(jpegBytes),
                    LumaGrid8x8 = lumaGrid,
                    PerceptualHash64 = dHash
                };
            }
            finally
            {
                if (hasSelectedObj && memDc != IntPtr.Zero && prevObj != IntPtr.Zero)
                {
                    NativeMethods.SelectObject(memDc, prevObj);
                }
                if (hBitmap != IntPtr.Zero)
                {
                    NativeMethods.DeleteObject(hBitmap);
                }
                if (memDc != IntPtr.Zero)
                {
                    NativeMethods.DeleteDC(memDc);
                }
                if (screenDc != IntPtr.Zero)
                {
                    NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
        }

        private static bool TryResolveSourceRect(ScreenCaptureMode mode, IntPtr fgHwnd, out RECT clamped, out string error)
        {
            clamped = default;
            error = string.Empty;

            int vx = NativeMethods.GetSystemMetrics(SmXVirtualScreen);
            int vy = NativeMethods.GetSystemMetrics(SmYVirtualScreen);
            int vw = NativeMethods.GetSystemMetrics(SmCxVirtualScreen);
            int vh = NativeMethods.GetSystemMetrics(SmCyVirtualScreen);
            if (vw <= 0 || vh <= 0)
            {
                vx = 0;
                vy = 0;
                vw = Math.Max(800, NativeMethods.GetSystemMetrics(SmCxScreen));
                vh = Math.Max(600, NativeMethods.GetSystemMetrics(SmCyScreen));
            }
            int vRight = vx + vw;
            int vBottom = vy + vh;

            RECT raw = new RECT { Left = vx, Top = vy, Right = vRight, Bottom = vBottom };
            if (mode == ScreenCaptureMode.ForegroundWindow)
            {
                if (!NativeMethods.GetWindowRect(fgHwnd, out raw))
                {
                    error = "GetWindowRect failed.";
                    return false;
                }
            }
            else
            {
                IntPtr hMon = mode == ScreenCaptureMode.ActiveMonitor && fgHwnd != IntPtr.Zero
                    ? NativeMethods.MonitorFromWindow(fgHwnd, MonitorDefaultToNearest)
                    : NativeMethods.MonitorFromWindow(IntPtr.Zero, MonitorDefaultToPrimary);
                if (hMon != IntPtr.Zero)
                {
                    var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
                    if (NativeMethods.GetMonitorInfoW(hMon, ref info))
                    {
                        raw = info.rcMonitor;
                    }
                }
            }

            clamped = new RECT
            {
                Left = Math.Max(vx, raw.Left),
                Top = Math.Max(vy, raw.Top),
                Right = Math.Min(vRight, raw.Right),
                Bottom = Math.Min(vBottom, raw.Bottom)
            };
            return true;
        }

        private static string ReadWindowTitle(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero || !NativeMethods.IsWindow(hWnd)) return string.Empty;
            int len = NativeMethods.GetWindowTextLengthW(hWnd);
            if (len <= 0) return string.Empty;
            var sb = new StringBuilder(Math.Min(len + 2, 512));
            int copied = NativeMethods.GetWindowTextW(hWnd, sb, sb.Capacity);
            return copied > 0 ? sb.ToString() : string.Empty;
        }

        private static string ReadProcessName(uint pid)
        {
            if (pid == 0) return string.Empty;
            IntPtr hProc = IntPtr.Zero;
            try
            {
                hProc = NativeMethods.OpenProcess(ProcessQueryLimitedInformation, false, pid);
                if (hProc == IntPtr.Zero) return string.Empty;
                var sb = new StringBuilder(260);
                uint size = (uint)sb.Capacity;
                if (!NativeMethods.QueryFullProcessImageNameW(hProc, 0u, sb, ref size) || size == 0)
                {
                    return string.Empty;
                }
                string fullPath = sb.ToString();
                int lastSlash = fullPath.LastIndexOf('\\');
                return lastSlash >= 0 && lastSlash + 1 < fullPath.Length
                    ? fullPath.Substring(lastSlash + 1)
                    : fullPath;
            }
            finally
            {
                if (hProc != IntPtr.Zero)
                {
                    NativeMethods.CloseHandle(hProc);
                }
            }
        }

        private static ScreenCaptureFrame FailFrame(string title, string processName, string reason)
        {
            return new ScreenCaptureFrame
            {
                Success = false,
                WindowTitle = title ?? string.Empty,
                ProcessName = processName ?? string.Empty,
                Reason = reason ?? string.Empty
            };
        }

        public void Dispose()
        {
            _disposed = true;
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
        private struct MONITORINFO
        {
            public uint cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        private static class NativeMethods
        {
            [DllImport("kernel32.dll")]
            public static extern uint GetCurrentProcessId();

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool CloseHandle(IntPtr hObject);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

            [DllImport("user32.dll")]
            public static extern IntPtr GetForegroundWindow();

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool IsWindow(IntPtr hWnd);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool IsWindowVisible(IntPtr hWnd);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool IsIconic(IntPtr hWnd);

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            public static extern int GetWindowTextLengthW(IntPtr hWnd);

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            public static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

            [DllImport("user32.dll")]
            public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

            [DllImport("user32.dll")]
            public static extern int GetSystemMetrics(int nIndex);

            [DllImport("user32.dll")]
            public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

            [DllImport("user32.dll")]
            public static extern IntPtr GetDC(IntPtr hWnd);

            [DllImport("user32.dll")]
            public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

            [DllImport("gdi32.dll")]
            public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

            [DllImport("gdi32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool DeleteDC(IntPtr hdc);

            [DllImport("gdi32.dll")]
            public static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int cx, int cy);

            [DllImport("gdi32.dll")]
            public static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

            [DllImport("gdi32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool DeleteObject(IntPtr ho);

            [DllImport("gdi32.dll")]
            public static extern int SetStretchBltMode(IntPtr hdc, int mode);

            [DllImport("gdi32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool StretchBlt(
                IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
                IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, uint rop);

            [DllImport("gdi32.dll")]
            public static extern int GetDIBits(
                IntPtr hdc, IntPtr hbm, uint start, uint cLines,
                [Out] byte[] lpvBits, ref BITMAPINFO lpbmi, uint usage);
        }
#else
        private readonly ScreenCaptureOverrideDelegate _captureOverride;
        private readonly Func<string> _foregroundTitleOverride;

        public Win32ScreenCaptureProvider()
        {
        }

        public Win32ScreenCaptureProvider(
            ScreenCaptureOverrideDelegate captureOverride,
            Func<string> foregroundTitleOverride = null)
        {
            _captureOverride = captureOverride;
            _foregroundTitleOverride = foregroundTitleOverride;
        }

        public bool IsSupported => !_disposed && _captureOverride != null;

        public string GetForegroundWindowTitle()
        {
            return _disposed ? string.Empty : (_foregroundTitleOverride?.Invoke() ?? string.Empty);
        }

        public ScreenCaptureFrame CaptureFrame(
            ScreenCaptureMode mode = ScreenCaptureMode.ForegroundWindow,
            int maxWidth = 640,
            int maxHeight = 360,
            int jpegQuality = 72)
        {
            if (_disposed)
            {
                return new ScreenCaptureFrame { Success = false, Reason = "Screen capture provider is disposed." };
            }

            string fgTitle = GetForegroundWindowTitle();
            if (WatchAlongPrivacyFilter.TryMatchSensitiveToken(fgTitle, out string token))
            {
                return new ScreenCaptureFrame
                {
                    Success = false,
                    BlockedByPrivacy = true,
                    WindowTitle = fgTitle,
                    Reason = $"Blocked sensitive window title ({token})."
                };
            }

            if (_captureOverride == null)
            {
                return new ScreenCaptureFrame
                {
                    Success = false,
                    WindowTitle = fgTitle,
                    Reason = "Win32 GDI screen capture is only active in Windows standalone builds."
                };
            }

            ScreenCaptureFrame frame = _captureOverride(mode, maxWidth, maxHeight, jpegQuality);
            if (frame == null)
            {
                return new ScreenCaptureFrame { Success = false, WindowTitle = fgTitle, Reason = "No frame captured." };
            }

            string effectiveTitle = !string.IsNullOrWhiteSpace(frame.WindowTitle) ? frame.WindowTitle : fgTitle;
            if (WatchAlongPrivacyFilter.TryMatchSensitiveToken(effectiveTitle, out string frameToken))
            {
                return new ScreenCaptureFrame
                {
                    Success = false,
                    BlockedByPrivacy = true,
                    WindowTitle = effectiveTitle,
                    Reason = $"Blocked sensitive window title ({frameToken})."
                };
            }

            return frame;
        }

        public void Dispose()
        {
            _disposed = true;
        }
#endif
    }
}
