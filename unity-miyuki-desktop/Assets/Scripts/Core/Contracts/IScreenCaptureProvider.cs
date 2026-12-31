using System;

namespace JoyfulPascal.Desktop.Desktop
{
    /// <summary>
    /// Supported screen capture regions for opt-in Watch-Along vision observation.
    /// </summary>
    public enum ScreenCaptureMode
    {
        ForegroundWindow = 0,
        PrimaryMonitor = 1,
        ActiveMonitor = 2
    }

    /// <summary>
    /// In-memory captured frame containing JPEG base64 payload, 8x8 luma grid, and 64-bit dHash
    /// with zero intermediate disk writes.
    /// </summary>
    public sealed class ScreenCaptureFrame
    {
        public bool Success { get; set; }
        public bool BlockedByPrivacy { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string WindowTitle { get; set; } = string.Empty;
        public string ProcessName { get; set; } = string.Empty;
        public int Width { get; set; }
        public int Height { get; set; }
        public string ImageBase64Jpeg { get; set; } = string.Empty;
        public float[] LumaGrid8x8 { get; set; }
        public ulong PerceptualHash64 { get; set; }
    }

    /// <summary>
    /// Platform-abstracted zero-disk screen capture provider.
    /// </summary>
    public interface IScreenCaptureProvider : IDisposable
    {
        bool IsSupported { get; }
        string GetForegroundWindowTitle();
        ScreenCaptureFrame CaptureFrame(
            ScreenCaptureMode mode = ScreenCaptureMode.ForegroundWindow,
            int maxWidth = 640,
            int maxHeight = 360,
            int jpegQuality = 72);
    }

    /// <summary>
    /// Feature #14 (C2) secondary interface implemented directly inside Win32ScreenCaptureProvider
    /// to read ONLY foreground window metadata (title, basename process, protected flag) with
    /// zero GDI pixel capture and zero new Win32 P/Invoke files.
    /// </summary>
    public interface IForegroundWindowMetadataProvider
    {
        bool TryGetForegroundWindowMetadata(out string title, out string processName, out bool isProtectedProcess);
    }

    /// <summary>
    /// Feature #16 (C5) secondary interface implemented directly inside Win32ScreenCaptureProvider
    /// to sample ONLY RAM-only scalar monitor border RGB + normalized luminance (zero JPEG/disk frames,
    /// zero new Win32 P/Invoke files, strictly privacy-filtered via WatchAlongPrivacyFilter).
    /// </summary>
    public interface IAmbientScreenColorProbe
    {
        bool TrySampleMonitorAmbientRgb(out float r01, out float g01, out float b01, out float lux01, out string reason);
    }

    /// <summary>
    /// Pure managed helper computing 8x8 normalized luma grid and 64-bit perceptual difference hash (dHash)
    /// directly from an in-memory RGB24 pixel buffer.
    /// </summary>
    public static class ScreenFrameMetrics
    {
        public static void ComputeLumaAndDHash(
            byte[] rgb24Bytes,
            int width,
            int height,
            out float[] lumaGrid8x8,
            out ulong perceptualHash64)
        {
            lumaGrid8x8 = new float[64];
            perceptualHash64 = 0UL;

            if (rgb24Bytes == null || width <= 0 || height <= 0)
            {
                return;
            }

            int expectedLen = width * height * 3;
            if (rgb24Bytes.Length < expectedLen)
            {
                return;
            }

            // 8x8 luma grid
            for (int gy = 0; gy < 8; gy++)
            {
                int py = Math.Clamp((int)(((gy + 0.5f) / 8f) * height), 0, height - 1);
                for (int gx = 0; gx < 8; gx++)
                {
                    int px = Math.Clamp((int)(((gx + 0.5f) / 8f) * width), 0, width - 1);
                    int idx = (py * width + px) * 3;
                    float luma = (0.2126f * rgb24Bytes[idx] + 0.7152f * rgb24Bytes[idx + 1] + 0.0722f * rgb24Bytes[idx + 2]) / 255f;
                    lumaGrid8x8[gy * 8 + gx] = luma;
                }
            }

            // 9x8 dHash (8 horizontal gradient comparisons per row x 8 rows = 64 bits)
            float[] grid9x8 = new float[9 * 8];
            for (int gy = 0; gy < 8; gy++)
            {
                int py = Math.Clamp((int)(((gy + 0.5f) / 8f) * height), 0, height - 1);
                for (int gx = 0; gx < 9; gx++)
                {
                    int px = Math.Clamp((int)(((gx + 0.5f) / 9f) * width), 0, width - 1);
                    int idx = (py * width + px) * 3;
                    grid9x8[gy * 9 + gx] = (0.2126f * rgb24Bytes[idx] + 0.7152f * rgb24Bytes[idx + 1] + 0.0722f * rgb24Bytes[idx + 2]) / 255f;
                }
            }

            ulong hash = 0UL;
            int bit = 0;
            for (int gy = 0; gy < 8; gy++)
            {
                int rowOffset = gy * 9;
                for (int gx = 0; gx < 8; gx++)
                {
                    if (grid9x8[rowOffset + gx] > grid9x8[rowOffset + gx + 1])
                    {
                        hash |= 1UL << bit;
                    }
                    bit++;
                }
            }

            perceptualHash64 = hash;
        }
    }
}
