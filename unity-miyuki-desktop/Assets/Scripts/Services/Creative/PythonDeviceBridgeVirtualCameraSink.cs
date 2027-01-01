using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Creative
{
    /// <summary>
    /// Optional pyvirtualcam / OBS VirtualCam device bridge sink wrapping tools/vcam/virtual_cam_bridge.py.
    /// Zero Win32 DllImports; degrades gracefully when kernel virtual cam drivers are absent.
    /// </summary>
    public sealed class PythonDeviceBridgeVirtualCameraSink : IVirtualCameraSink
    {
        private readonly object _frameGate = new object();
        private readonly object _signalGate = new object();
        private readonly AutoResetEvent _frameSignal = new AutoResetEvent(false);

        private Process _process;
        private CancellationTokenSource _cts;
        private Task _writerTask;
        private byte[] _rgbSlotA;
        private byte[] _rgbSlotB;
        private byte[] _pendingRgb24;
        private byte[] _inFlightWriterRgb24;
        private int _expectedRgbBytes;
        private int _bufferAllocCount;
        private volatile bool _isActive;
        private volatile bool _disposed;
        private bool _signalDisposed;
        private string _statusDetail = "Not probed";

        public string SinkId => "PyVirtualCamDeviceBridge";
        public bool IsActive => _isActive;
        public string StatusDetail => _statusDetail;
        public int BufferAllocationCount { get { lock (_frameGate) return _bufferAllocCount; } }

        public static string FindBridgeScriptPath()
        {
            return FindBridgeScriptPath(trustedRootsOverride: null);
        }

        public static string FindBridgeScriptPath(IEnumerable<string> trustedRootsOverride)
        {
            return MixamoFbxImportService.FindTrustedToolScriptPath(
                trustedRootsOverride,
                "tools",
                "vcam",
                "virtual_cam_bridge.py");
        }

        public static VirtualCameraBridgeProbeResult ProbeBridge()
        {
            string pythonExe = PyAvMvVideoEncoder.FindMocapPythonExecutable();
            string scriptPath = FindBridgeScriptPath();
            if (string.IsNullOrEmpty(pythonExe) || string.IsNullOrEmpty(scriptPath))
            {
                return new VirtualCameraBridgeProbeResult
                {
                    PyVirtualCamInstalled = false,
                    Available = false,
                    Detail = "Python vcam bridge script or runtime not found."
                };
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = pythonExe,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                psi.ArgumentList.Add(scriptPath);
                psi.ArgumentList.Add("--probe");

                using Process proc = Process.Start(psi);
                if (proc == null)
                {
                    return new VirtualCameraBridgeProbeResult { Detail = "Failed to start virtual_cam_bridge.py --probe." };
                }

                proc.ErrorDataReceived += (_, __) => { };
                proc.BeginErrorReadLine();
                Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
                if (!proc.WaitForExit(4000))
                {
                    SafeExecution.TryBestEffort(() => proc.Kill());
                    return new VirtualCameraBridgeProbeResult { Detail = "virtual_cam_bridge.py --probe timed out." };
                }
                string stdout = stdoutTask.Wait(1000) ? stdoutTask.Result : string.Empty;

                if (MiniJson.TryDeserialize(stdout, out object rootObj, out _) && rootObj is Dictionary<string, object> dict)
                {
                    var result = new VirtualCameraBridgeProbeResult
                    {
                        PyVirtualCamInstalled = dict.TryGetValue("pyvirtualcamInstalled", out object instObj) && instObj is bool ib && ib,
                        Available = dict.TryGetValue("available", out object availObj) && availObj is bool ab && ab,
                        Detail = dict.TryGetValue("detail", out object detObj) && detObj != null ? detObj.ToString() : string.Empty
                    };
                    if (dict.TryGetValue("backends", out object bkObj) && bkObj is List<object> bkList)
                    {
                        for (int i = 0; i < bkList.Count; i++)
                        {
                            if (bkList[i] != null) result.Backends.Add(bkList[i].ToString());
                        }
                    }
                    return result;
                }

                return new VirtualCameraBridgeProbeResult { Detail = "Unparseable probe output." };
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                return new VirtualCameraBridgeProbeResult { Detail = $"Probe failed: {ex.Message}" };
            }
        }

        public bool Start(VirtualCameraConfig config)
        {
            Stop();
            if (_disposed || config == null || !config.EnableDeviceBridge)
            {
                _statusDetail = "Device bridge disabled";
                return false;
            }

            VirtualCameraBridgeProbeResult probe = ProbeBridge();
            if (!probe.Available)
            {
                _statusDetail = string.IsNullOrWhiteSpace(probe.Detail)
                    ? "pyvirtualcam / OBS VirtualCam unavailable"
                    : probe.Detail;
                return false;
            }

            string pythonExe = PyAvMvVideoEncoder.FindMocapPythonExecutable();
            string scriptPath = FindBridgeScriptPath();
            if (string.IsNullOrEmpty(pythonExe) || string.IsNullOrEmpty(scriptPath))
            {
                _statusDetail = "Missing Python bridge environment";
                return false;
            }

            try
            {
                int w = Math.Clamp(config.Width, 16, 3840);
                int h = Math.Clamp(config.Height, 16, 2160);
                int fps = Math.Clamp(config.TargetFps, 5, 60);
                ConfigureRgbSlots(w * h * 3);

                var psi = new ProcessStartInfo
                {
                    FileName = pythonExe,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                psi.ArgumentList.Add(scriptPath);
                psi.ArgumentList.Add("--stdin-rgb24");
                psi.ArgumentList.Add("--width");
                psi.ArgumentList.Add(w.ToString(CultureInfo.InvariantCulture));
                psi.ArgumentList.Add("--height");
                psi.ArgumentList.Add(h.ToString(CultureInfo.InvariantCulture));
                psi.ArgumentList.Add("--fps");
                psi.ArgumentList.Add(fps.ToString(CultureInfo.InvariantCulture));
                if (!string.IsNullOrWhiteSpace(config.DeviceBridgeBackend))
                {
                    psi.ArgumentList.Add("--backend");
                    psi.ArgumentList.Add(config.DeviceBridgeBackend.Trim());
                }

                _process = Process.Start(psi);
                if (_process == null)
                {
                    _statusDetail = "Failed to spawn device bridge process";
                    return false;
                }
                _process.OutputDataReceived += (_, __) => { };
                _process.ErrorDataReceived += (_, __) => { };
                _process.BeginOutputReadLine();
                _process.BeginErrorReadLine();

                _cts = new CancellationTokenSource();
                _isActive = true;
                _statusDetail = $"Streaming to {string.Join("/", probe.Backends)}";
                _writerTask = Task.Run(() => StdinWriterLoop(_process, _cts.Token));
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                _statusDetail = $"Device bridge error: {ex.Message}";
                Stop();
                return false;
            }
        }

        /// <summary>
        /// BP-13: Preallocates the 2-slot RGB24 ring buffers once per resolution change so PushFrame
        /// performs zero per-frame LOH allocations (eliminating 6.2 MB/frame RGBA-&gt;RGB24 churn).
        /// </summary>
        public void PrepareRgbDoubleBuffer(int width, int height)
        {
            ConfigureRgbSlots(Math.Clamp(width, 16, 3840) * Math.Clamp(height, 16, 2160) * 3);
        }

        public bool TryCopyIntoPreallocatedRgbSlot(byte[] rawPixels, int width, int height, out byte[] targetSlot)
        {
            targetSlot = null;
            if (rawPixels == null || width <= 0 || height <= 0) return false;
            int expected = width * height * 3;

            lock (_frameGate)
            {
                if (_expectedRgbBytes <= 0 || expected != _expectedRgbBytes) return false;
                if (rawPixels.Length != expected && rawPixels.Length != width * height * 4) return false;

                EnsureRgbSlotsLocked(expected);
                byte[] slot = ReferenceEquals(_inFlightWriterRgb24, _rgbSlotA) ? _rgbSlotB : _rgbSlotA;

                if (rawPixels.Length == expected)
                {
                    Buffer.BlockCopy(rawPixels, 0, slot, 0, expected);
                }
                else
                {
                    int pixels = width * height;
                    for (int i = 0; i < pixels; i++)
                    {
                        slot[i * 3] = rawPixels[i * 4];
                        slot[i * 3 + 1] = rawPixels[i * 4 + 1];
                        slot[i * 3 + 2] = rawPixels[i * 4 + 2];
                    }
                }

                _pendingRgb24 = slot;
                targetSlot = slot;
                return true;
            }
        }

        public void PushFrame(byte[] rawPixels, byte[] jpegBytes, byte[] pngBytes, int width, int height, CleanCaptureBackgroundMode bgMode)
        {
            if (!_isActive || _disposed || rawPixels == null) return;
            if (!TryCopyIntoPreallocatedRgbSlot(rawPixels, width, height, out _)) return;
            SignalFrameSafe();
        }

        private void ConfigureRgbSlots(int expectedRgbBytes)
        {
            lock (_frameGate)
            {
                _expectedRgbBytes = expectedRgbBytes;
                EnsureRgbSlotsLocked(expectedRgbBytes);
                _pendingRgb24 = null;
                _inFlightWriterRgb24 = null;
            }
        }

        private void EnsureRgbSlotsLocked(int expectedRgbBytes)
        {
            if (expectedRgbBytes <= 0) return;
            if (_rgbSlotA == null || _rgbSlotA.Length != expectedRgbBytes)
            {
                _rgbSlotA = new byte[expectedRgbBytes];
                _rgbSlotB = new byte[expectedRgbBytes];
                _bufferAllocCount++;
            }
        }

        private void SignalFrameSafe()
        {
            lock (_signalGate)
            {
                if (_signalDisposed || _disposed) return;
                try { _frameSignal.Set(); }
                catch (ObjectDisposedException) { /* Concurrent teardown */ }
            }
        }

        public void Stop()
        {
            _isActive = false;
            if (_cts != null)
            {
                SafeExecution.TryBestEffort(() => _cts.Cancel());
                SignalFrameSafe();
            }
            if (_process != null)
            {
                SafeExecution.TryBestEffort(() => _process.StandardInput.Close());
                SafeExecution.TryBestEffort(() => { if (!_process.HasExited) _process.Kill(); });
            }
            if (_writerTask != null)
            {
                try { _writerTask.Wait(750); }
                catch (AggregateException) { /* Expected cancellation */ }
                _writerTask = null;
            }
            if (_process != null)
            {
                SafeExecution.TryBestEffort(() => _process.Dispose());
                _process = null;
            }
            if (_cts != null)
            {
                SafeExecution.TryBestEffort(() => _cts.Dispose());
                _cts = null;
            }
            lock (_frameGate)
            {
                _pendingRgb24 = null;
                _inFlightWriterRgb24 = null;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
            lock (_signalGate)
            {
                if (!_signalDisposed)
                {
                    _signalDisposed = true;
                    SafeExecution.TryBestEffort(() => _frameSignal.Dispose());
                }
            }
        }

        private void StdinWriterLoop(Process proc, CancellationToken ct)
        {
            try
            {
                Stream stdin = proc.StandardInput.BaseStream;
                while (!ct.IsCancellationRequested && !proc.HasExited)
                {
                    try { _frameSignal.WaitOne(100); }
                    catch (ObjectDisposedException) { break; }
                    if (ct.IsCancellationRequested || proc.HasExited) break;

                    byte[] frame;
                    int expected;
                    lock (_frameGate)
                    {
                        frame = _pendingRgb24;
                        _pendingRgb24 = null;
                        _inFlightWriterRgb24 = frame;
                        expected = _expectedRgbBytes;
                    }
                    if (frame != null && frame.Length == expected)
                    {
                        try
                        {
                            stdin.Write(frame, 0, frame.Length);
                            stdin.Flush();
                        }
                        finally
                        {
                            lock (_frameGate)
                            {
                                if (ReferenceEquals(_inFlightWriterRgb24, frame))
                                {
                                    _inFlightWriterRgb24 = null;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is ObjectDisposedException)
            {
                _isActive = false;
                _statusDetail = "Device bridge pipe closed";
            }
            finally
            {
                lock (_frameGate) { _inFlightWriterRgb24 = null; }
            }
        }
    }
}
