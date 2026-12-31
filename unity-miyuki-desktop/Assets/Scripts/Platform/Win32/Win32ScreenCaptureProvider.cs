using System;
using System.Collections.Generic;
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
    public sealed class Win32ScreenCaptureProvider : IScreenCaptureProvider, IForegroundWindowMetadataProvider, IAmbientScreenColorProbe
    {
        public delegate ScreenCaptureFrame ScreenCaptureOverrideDelegate(
            ScreenCaptureMode mode,
            int maxWidth,
            int maxHeight,
            int jpegQuality);

        public readonly struct WindowCandidate
        {
            public readonly uint ProcessId;
            public readonly string Title;
            public readonly string ClassName;
            public readonly string ProcessName;
            public readonly bool IsVisible;
            public readonly bool IsMinimized;
            public readonly bool IsProtectedProcess;
            public readonly int Width;
            public readonly int Height;

            public WindowCandidate(
                uint processId,
                string title,
                string className,
                string processName,
                bool isVisible,
                bool isMinimized,
                bool isProtectedProcess,
                int width,
                int height)
            {
                ProcessId = processId;
                Title = title ?? string.Empty;
                ClassName = className ?? string.Empty;
                ProcessName = processName ?? string.Empty;
                IsVisible = isVisible;
                IsMinimized = isMinimized;
                IsProtectedProcess = isProtectedProcess;
                Width = width;
                Height = height;
            }
        }

        public const string NoBackgroundWindowReason = "Open another window behind Miyuki to ask about it.";

        internal static bool IsShellOrIgnoredWindowClass(string className)
        {
            if (string.IsNullOrWhiteSpace(className)) return false;
            return string.Equals(className, "Progman", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(className, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(className, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(className, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(className, "DV2ControlHost", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(className, "TopLevelWindowForOverflowXamlIsland", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Walks top-to-bottom Z-order candidates behind a self-process foreground window and selects
        /// the topmost real, visible, non-minimized non-self window, applying Watch-Along privacy checks
        /// before any pixel capture.
        /// </summary>
        public static bool TrySelectNonSelfForegroundCandidate(
            IReadOnlyList<WindowCandidate> zOrderWindows,
            uint selfPid,
            out WindowCandidate selected,
            out bool blockedByPrivacy,
            out string reason)
        {
            selected = default;
            blockedByPrivacy = false;
            reason = NoBackgroundWindowReason;

            if (zOrderWindows == null || zOrderWindows.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < zOrderWindows.Count; i++)
            {
                WindowCandidate w = zOrderWindows[i];
                if (!w.IsVisible || w.IsMinimized) continue;
                if (w.ProcessId == 0 || w.ProcessId == selfPid) continue;
                if (w.Width < 48 || w.Height < 48) continue;
                if (IsShellOrIgnoredWindowClass(w.ClassName)) continue;
                if (string.IsNullOrWhiteSpace(w.Title) &&
                    (string.Equals(w.ClassName, "Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(w.ClassName, "ApplicationFrameWindow", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (WatchAlongPrivacyFilter.TryEvaluateWindowPrivacy(w.Title, w.ProcessName, w.IsProtectedProcess, out string privacyReason))
                {
                    selected = w;
                    blockedByPrivacy = true;
                    reason = privacyReason;
                    return false;
                }

                selected = w;
                reason = string.Empty;
                return true;
            }

            return false;
        }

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
        private const int ErrorAccessDenied = 5;
        private const int ErrorInsufficientBuffer = 122;
        public const int InitialProcessPathBufferChars = 4096;
        private const int MaxProcessPathBufferChars = 32768;
        private const uint GwHwndNext = 2u;

        public bool IsSupported => !_disposed;

        public string GetForegroundWindowTitle()
        {
            if (_disposed) return string.Empty;
            IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
            if (fgHwnd == IntPtr.Zero) return string.Empty;

            uint fgPid = 0;
            NativeMethods.GetWindowThreadProcessId(fgHwnd, out fgPid);
            uint selfPid = NativeMethods.GetCurrentProcessId();
            if (fgPid == selfPid &&
                TryFindTopmostNonSelfWindowBehind(fgHwnd, selfPid, out IntPtr behindHwnd, out _, out string behindTitle))
            {
                return behindHwnd != IntPtr.Zero ? behindTitle : string.Empty;
            }

            return ReadWindowTitle(fgHwnd);
        }

        /// <summary>
        /// Feature #14 (C2): Metadata-only foreground window probe reusing existing Win32 handles.
        /// Performs ZERO GDI/BitBlt pixel reads and returns elevated/protected status for fail-closed filtering.
        /// </summary>
        public bool TryGetForegroundWindowMetadata(out string title, out string processName, out bool isProtectedProcess)
        {
            title = string.Empty;
            processName = string.Empty;
            isProtectedProcess = false;
            if (_disposed) return false;

            IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
            if (fgHwnd == IntPtr.Zero || !NativeMethods.IsWindow(fgHwnd) || !NativeMethods.IsWindowVisible(fgHwnd) || NativeMethods.IsIconic(fgHwnd))
            {
                return false;
            }

            uint fgPid = 0;
            NativeMethods.GetWindowThreadProcessId(fgHwnd, out fgPid);
            uint selfPid = NativeMethods.GetCurrentProcessId();
            if (fgPid == selfPid)
            {
                if (!TryFindTopmostNonSelfWindowBehind(fgHwnd, selfPid, out IntPtr behindHwnd, out uint behindPid, out string behindTitle))
                {
                    return false;
                }
                fgHwnd = behindHwnd;
                fgPid = behindPid;
                title = behindTitle ?? string.Empty;
            }
            else
            {
                title = ReadWindowTitle(fgHwnd) ?? string.Empty;
            }

            processName = ReadProcessName(fgPid, out bool accessDenied) ?? string.Empty;
            isProtectedProcess = fgPid != 0 && fgPid != selfPid && accessDenied;
            return true;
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
                    if (!TryFindTopmostNonSelfWindowBehind(fgHwnd, selfPid, out IntPtr behindHwnd, out uint behindPid, out string behindTitle))
                    {
                        return new ScreenCaptureFrame
                        {
                            Success = false,
                            BlockedByPrivacy = false,
                            WindowTitle = fgTitle,
                            Reason = NoBackgroundWindowReason
                        };
                    }

                    fgHwnd = behindHwnd;
                    fgPid = behindPid;
                    fgTitle = behindTitle;
                }
            }

            // Skip pixel reads BEFORE touching GDI when foreground title, process, or elevated/protected status triggers privacy filter
            string processName = ReadProcessName(fgPid, out bool fgAccessDenied);
            bool fgProtected = fgPid != 0 && fgPid != selfPid && fgAccessDenied;
            if (WatchAlongPrivacyFilter.TryEvaluateWindowPrivacy(fgTitle, processName, fgProtected, out string fgPrivacyReason))
            {
                return new ScreenCaptureFrame
                {
                    Success = false,
                    BlockedByPrivacy = true,
                    WindowTitle = fgTitle,
                    ProcessName = processName,
                    Reason = fgPrivacyReason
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

            // In monitor capture modes, enumerate every visible top-level window intersecting the monitor
            // and block BEFORE touching GDI if ANY visible window matches the privacy filter.
            if (mode == ScreenCaptureMode.PrimaryMonitor || mode == ScreenCaptureMode.ActiveMonitor)
            {
                if (TryFindSensitiveVisibleWindowInRect(srcRect, selfPid, out string monitorPrivacyReason))
                {
                    return new ScreenCaptureFrame
                    {
                        Success = false,
                        BlockedByPrivacy = true,
                        WindowTitle = fgTitle,
                        ProcessName = processName,
                        Reason = monitorPrivacyReason
                    };
                }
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

        /// <summary>
        /// Feature #16 (C5): RAM-only 16x9 border average RGB probe for Wave 3.1 Chameleon Light.
        /// Strictly privacy-filtered before touching GDI; encodes zero JPEGs and writes zero pixels to disk.
        /// </summary>
        public bool TrySampleMonitorAmbientRgb(out float r01, out float g01, out float b01, out float lux01, out string reason)
        {
            r01 = 1f;
            g01 = 1f;
            b01 = 1f;
            lux01 = 0.5f;
            reason = string.Empty;

            if (_disposed)
            {
                reason = "Screen capture provider is disposed.";
                return false;
            }

            uint selfPid = NativeMethods.GetCurrentProcessId();
            if (!TryResolveSourceRect(ScreenCaptureMode.PrimaryMonitor, IntPtr.Zero, out RECT srcRect, out string rectErr))
            {
                reason = rectErr;
                return false;
            }

            if (TryFindSensitiveVisibleWindowInRect(srcRect, selfPid, out string privacyReason))
            {
                reason = privacyReason;
                return false;
            }

            int srcW = srcRect.Right - srcRect.Left;
            int srcH = srcRect.Bottom - srcRect.Top;
            if (srcW < 16 || srcH < 16)
            {
                reason = "Monitor rect too small.";
                return false;
            }

            const int sampleW = 16;
            const int sampleH = 9;
            IntPtr screenDc = IntPtr.Zero;
            IntPtr memDc = IntPtr.Zero;
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr prevObj = IntPtr.Zero;
            bool hasSelectedObj = false;

            try
            {
                screenDc = NativeMethods.GetDC(IntPtr.Zero);
                if (screenDc == IntPtr.Zero) { reason = "GetDC returned null."; return false; }
                memDc = NativeMethods.CreateCompatibleDC(screenDc);
                if (memDc == IntPtr.Zero) { reason = "CreateCompatibleDC returned null."; return false; }
                hBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, sampleW, sampleH);
                if (hBitmap == IntPtr.Zero) { reason = "CreateCompatibleBitmap returned null."; return false; }
                prevObj = NativeMethods.SelectObject(memDc, hBitmap);
                if (prevObj == IntPtr.Zero) { reason = "SelectObject failed."; return false; }
                hasSelectedObj = true;

                NativeMethods.SetStretchBltMode(memDc, HalftoneStretchMode);
                if (!NativeMethods.StretchBlt(memDc, 0, 0, sampleW, sampleH, screenDc, srcRect.Left, srcRect.Top, srcW, srcH, SrcCopy))
                {
                    reason = "StretchBlt failed.";
                    return false;
                }

                NativeMethods.SelectObject(memDc, prevObj);
                hasSelectedObj = false;

                var bmi = new BITMAPINFO
                {
                    bmiHeader = new BITMAPINFOHEADER
                    {
                        biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                        biWidth = sampleW,
                        biHeight = sampleH,
                        biPlanes = 1,
                        biBitCount = 32,
                        biCompression = BiRgb,
                        biSizeImage = (uint)(sampleW * sampleH * 4)
                    },
                    bmiColors = 0u
                };

                byte[] bgra = new byte[sampleW * sampleH * 4];
                if (NativeMethods.GetDIBits(screenDc, hBitmap, 0u, (uint)sampleH, bgra, ref bmi, DibRgbColors) <= 0)
                {
                    reason = "GetDIBits failed.";
                    return false;
                }

                double sumR = 0.0, sumG = 0.0, sumB = 0.0;
                int count = 0;
                for (int y = 0; y < sampleH; y++)
                {
                    for (int x = 0; x < sampleW; x++)
                    {
                        if (x == 0 || x == sampleW - 1 || y == 0 || y == sampleH - 1)
                        {
                            int idx = (y * sampleW + x) * 4;
                            sumB += bgra[idx] / 255.0;
                            sumG += bgra[idx + 1] / 255.0;
                            sumR += bgra[idx + 2] / 255.0;
                            count++;
                        }
                    }
                }
                Array.Clear(bgra, 0, bgra.Length);

                if (count <= 0) { reason = "Empty border sample."; return false; }
                r01 = Mathf.Clamp01((float)(sumR / count));
                g01 = Mathf.Clamp01((float)(sumG / count));
                b01 = Mathf.Clamp01((float)(sumB / count));
                lux01 = Mathf.Clamp01(0.2126f * r01 + 0.7152f * g01 + 0.0722f * b01);
                return true;
            }
            finally
            {
                if (hasSelectedObj && memDc != IntPtr.Zero && prevObj != IntPtr.Zero) NativeMethods.SelectObject(memDc, prevObj);
                if (hBitmap != IntPtr.Zero) NativeMethods.DeleteObject(hBitmap);
                if (memDc != IntPtr.Zero) NativeMethods.DeleteDC(memDc);
                if (screenDc != IntPtr.Zero) NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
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

        private static string ReadProcessName(uint pid, out bool accessDenied)
        {
            accessDenied = false;
            if (pid == 0) return string.Empty;
            IntPtr hProc = IntPtr.Zero;
            try
            {
                hProc = NativeMethods.OpenProcess(ProcessQueryLimitedInformation, false, pid);
                if (hProc == IntPtr.Zero)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err == ErrorAccessDenied)
                    {
                        accessDenied = true;
                    }
                    return string.Empty;
                }

                int capacity = InitialProcessPathBufferChars;
                while (capacity <= MaxProcessPathBufferChars)
                {
                    var sb = new StringBuilder(capacity);
                    uint size = (uint)sb.Capacity;
                    if (NativeMethods.QueryFullProcessImageNameW(hProc, 0u, sb, ref size) && size > 0)
                    {
                        string fullPath = sb.ToString();
                        int lastSlash = fullPath.LastIndexOf('\\');
                        return lastSlash >= 0 && lastSlash + 1 < fullPath.Length
                            ? fullPath.Substring(lastSlash + 1)
                            : fullPath;
                    }
                    int winErr = Marshal.GetLastWin32Error();
                    if (winErr == ErrorInsufficientBuffer && capacity < MaxProcessPathBufferChars)
                    {
                        capacity = Math.Min(MaxProcessPathBufferChars, capacity * 2);
                        continue;
                    }
                    return string.Empty;
                }
                return string.Empty;
            }
            finally
            {
                if (hProc != IntPtr.Zero)
                {
                    NativeMethods.CloseHandle(hProc);
                }
            }
        }

        private static bool TryFindSensitiveVisibleWindowInRect(RECT targetRect, uint selfPid, out string blockReason)
        {
            blockReason = string.Empty;
            string foundReason = string.Empty;
            NativeMethods.EnumWindowsProc callback = (hWnd, _) =>
            {
                if (hWnd == IntPtr.Zero ||
                    !NativeMethods.IsWindowVisible(hWnd) ||
                    NativeMethods.IsIconic(hWnd))
                {
                    return true;
                }

                NativeMethods.GetWindowThreadProcessId(hWnd, out uint winPid);
                if (winPid == selfPid) return true;

                if (!NativeMethods.GetWindowRect(hWnd, out RECT winRect)) return true;
                int w = winRect.Right - winRect.Left;
                int h = winRect.Bottom - winRect.Top;
                if (w < 8 || h < 8) return true;

                bool intersects =
                    winRect.Left < targetRect.Right &&
                    winRect.Right > targetRect.Left &&
                    winRect.Top < targetRect.Bottom &&
                    winRect.Bottom > targetRect.Top;
                if (!intersects) return true;

                string title = ReadWindowTitle(hWnd);
                string proc = ReadProcessName(winPid, out bool denied);
                bool isProtected = winPid != 0 && denied;
                if (WatchAlongPrivacyFilter.TryEvaluateWindowPrivacy(title, proc, isProtected, out string reason))
                {
                    foundReason = reason;
                    return false;
                }
                return true;
            };

            NativeMethods.EnumWindows(callback, IntPtr.Zero);
            GC.KeepAlive(callback);
            if (!string.IsNullOrEmpty(foundReason))
            {
                blockReason = foundReason;
                return true;
            }
            return false;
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

        private static bool TryFindTopmostNonSelfWindowBehind(
            IntPtr startHwnd,
            uint selfPid,
            out IntPtr candidateHwnd,
            out uint candidatePid,
            out string candidateTitle)
        {
            candidateHwnd = IntPtr.Zero;
            candidatePid = 0;
            candidateTitle = string.Empty;

            if (startHwnd == IntPtr.Zero) return false;

            IntPtr cur = NativeMethods.GetWindow(startHwnd, GwHwndNext);
            for (int guard = 0; cur != IntPtr.Zero && guard < 512; guard++, cur = NativeMethods.GetWindow(cur, GwHwndNext))
            {
                if (!NativeMethods.IsWindow(cur) || !NativeMethods.IsWindowVisible(cur) || NativeMethods.IsIconic(cur))
                {
                    continue;
                }

                uint pid = 0;
                NativeMethods.GetWindowThreadProcessId(cur, out pid);
                if (pid == 0 || pid == selfPid) continue;

                if (!NativeMethods.GetWindowRect(cur, out RECT rect)) continue;
                int w = rect.Right - rect.Left;
                int h = rect.Bottom - rect.Top;
                if (w < 48 || h < 48) continue;

                string cls = ReadWindowClassName(cur);
                if (IsShellOrIgnoredWindowClass(cls)) continue;

                string title = ReadWindowTitle(cur);
                if (string.IsNullOrWhiteSpace(title) &&
                    (string.Equals(cls, "Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(cls, "ApplicationFrameWindow", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                candidateHwnd = cur;
                candidatePid = pid;
                candidateTitle = title;
                return true;
            }

            return false;
        }

        private static string ReadWindowClassName(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return string.Empty;
            var sb = new StringBuilder(256);
            int len = NativeMethods.GetClassNameW(hWnd, sb, sb.Capacity);
            return len > 0 ? sb.ToString() : string.Empty;
        }

        private static class NativeMethods
        {
            public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            public static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll")]
            public static extern uint GetCurrentProcessId();

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool CloseHandle(IntPtr hObject);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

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
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            public static extern int GetWindowTextLengthW(IntPtr hWnd);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            public static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern int GetSystemMetrics(int nIndex);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern IntPtr GetDC(IntPtr hWnd);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("user32.dll")]
            public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("gdi32.dll")]
            public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("gdi32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool DeleteDC(IntPtr hdc);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("gdi32.dll")]
            public static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int cx, int cy);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("gdi32.dll")]
            public static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("gdi32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool DeleteObject(IntPtr ho);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("gdi32.dll")]
            public static extern int SetStretchBltMode(IntPtr hdc, int mode);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("gdi32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool StretchBlt(
                IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
                IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, uint rop);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("gdi32.dll")]
            public static extern int GetDIBits(
                IntPtr hdc, IntPtr hbm, uint start, uint cLines,
                [Out] byte[] lpvBits, ref BITMAPINFO lpbmi, uint usage);
        }
#else
        private readonly ScreenCaptureOverrideDelegate _captureOverride;
        private readonly Func<string> _foregroundTitleOverride;
        private readonly Func<ScreenCaptureMode, IReadOnlyList<(string Title, string ProcessName, bool IsProtectedProcess)>> _visibleWindowsOverride;
        private readonly Func<(bool Ok, float R, float G, float B, float Lux, string Reason)> _ambientRgbOverride;

        public Win32ScreenCaptureProvider()
        {
        }

        public Win32ScreenCaptureProvider(
            ScreenCaptureOverrideDelegate captureOverride,
            Func<string> foregroundTitleOverride = null,
            Func<ScreenCaptureMode, IReadOnlyList<(string Title, string ProcessName, bool IsProtectedProcess)>> visibleWindowsOverride = null,
            Func<(bool Ok, float R, float G, float B, float Lux, string Reason)> ambientRgbOverride = null)
        {
            _captureOverride = captureOverride;
            _foregroundTitleOverride = foregroundTitleOverride;
            _visibleWindowsOverride = visibleWindowsOverride;
            _ambientRgbOverride = ambientRgbOverride;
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

            if ((mode == ScreenCaptureMode.PrimaryMonitor || mode == ScreenCaptureMode.ActiveMonitor) &&
                _visibleWindowsOverride != null)
            {
                var visible = _visibleWindowsOverride(mode);
                if (WatchAlongPrivacyFilter.TryEvaluateMonitorPrivacy(visible, out string monitorReason))
                {
                    return new ScreenCaptureFrame
                    {
                        Success = false,
                        BlockedByPrivacy = true,
                        WindowTitle = fgTitle,
                        Reason = monitorReason
                    };
                }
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
            if (WatchAlongPrivacyFilter.TryEvaluateWindowPrivacy(effectiveTitle, frame.ProcessName, isProtectedOrElevatedProcess: false, out string frameReason))
            {
                return new ScreenCaptureFrame
                {
                    Success = false,
                    BlockedByPrivacy = true,
                    WindowTitle = effectiveTitle,
                    ProcessName = frame.ProcessName,
                    Reason = frameReason
                };
            }

            return frame;
        }

        public bool TryGetForegroundWindowMetadata(out string title, out string processName, out bool isProtectedProcess)
        {
            title = string.Empty;
            processName = string.Empty;
            isProtectedProcess = false;
            if (_disposed) return false;
            if (_visibleWindowsOverride != null)
            {
                var wins = _visibleWindowsOverride(ScreenCaptureMode.ForegroundWindow);
                if (wins != null)
                {
                    foreach (var w in wins)
                    {
                        title = w.Title ?? string.Empty;
                        processName = w.ProcessName ?? string.Empty;
                        isProtectedProcess = w.IsProtectedProcess;
                        return true;
                    }
                }
            }
            string fgTitle = GetForegroundWindowTitle();
            if (string.IsNullOrEmpty(fgTitle)) return false;
            title = fgTitle;
            return true;
        }

        public bool TrySampleMonitorAmbientRgb(out float r01, out float g01, out float b01, out float lux01, out string reason)
        {
            r01 = 1f;
            g01 = 1f;
            b01 = 1f;
            lux01 = 0.5f;
            reason = string.Empty;
            if (_disposed)
            {
                reason = "Screen capture provider is disposed.";
                return false;
            }
            string fgTitle = GetForegroundWindowTitle();
            if (WatchAlongPrivacyFilter.TryMatchSensitiveToken(fgTitle, out string token))
            {
                reason = $"Blocked sensitive window title ({token}).";
                return false;
            }
            if (_visibleWindowsOverride != null)
            {
                var visible = _visibleWindowsOverride(ScreenCaptureMode.PrimaryMonitor);
                if (WatchAlongPrivacyFilter.TryEvaluateMonitorPrivacy(visible, out string monitorReason))
                {
                    reason = monitorReason;
                    return false;
                }
            }
            if (_ambientRgbOverride != null)
            {
                var res = _ambientRgbOverride();
                r01 = res.R;
                g01 = res.G;
                b01 = res.B;
                lux01 = res.Lux;
                reason = res.Reason ?? string.Empty;
                return res.Ok;
            }
            reason = "Win32 ambient border RGB probe is only active in Windows standalone builds.";
            return false;
        }

        public void Dispose()
        {
            _disposed = true;
        }
#endif
    }
}
