using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace JoyfulPascal.Desktop.Creative
{
    /// <summary>
    /// Probe report parsed from tools/vcam/virtual_cam_bridge.py --probe.
    /// </summary>
    public sealed class VirtualCameraBridgeProbeResult
    {
        public bool PyVirtualCamInstalled { get; set; }
        public bool Available { get; set; }
        public List<string> Backends { get; set; } = new List<string>();
        public string Detail { get; set; } = string.Empty;
    }

    /// <summary>
    /// Default zero-driver loopback HTTP / OBS Browser Source / MJPEG virtual camera sink
    /// bound strictly to 127.0.0.1 with per-session random auth token protection.
    /// </summary>
    public sealed class LoopbackMjpegVirtualCameraSink : IVirtualCameraSink
    {
        private const string MjpegBoundary = "miyukiframe";
        private const int MaxConcurrentClients = 16;
        private const int HeaderReadTimeoutMs = 3000;
        private const int MaxHeaderBytes = 4096;
        private static readonly byte[] CrlfBytes = Encoding.ASCII.GetBytes("\r\n");

        private readonly object _stateGate = new object();
        private readonly object _clientsGate = new object();
        private readonly List<TcpClient> _activeClients = new List<TcpClient>(8);
        private readonly Func<string> _healthJsonProvider;

        private TcpListener _listener;
        private CancellationTokenSource _cts;
        private Task _acceptTask;
        private VirtualCameraConfig _config = new VirtualCameraConfig();
        private string _authToken = string.Empty;
        private int _boundPort;
        private byte[] _latestJpeg;
        private byte[] _latestPng;
        private long _frameSequence;
        private long _lastLoopbackRequestUtcTicks;
        private bool _isActive;
        private bool _disposed;

        public LoopbackMjpegVirtualCameraSink(Func<string> healthJsonProvider = null)
        {
            _healthJsonProvider = healthJsonProvider;
        }

        public string SinkId => "LoopbackObsBrowserMjpeg";
        public bool IsActive => _isActive;
        public string StatusDetail => _isActive ? $"OBS Browser Source active on 127.0.0.1:{_boundPort}" : "Stopped";
        public int BoundPort => _boundPort;
        public string AuthToken => _authToken;
        public string HealthUrl => _boundPort > 0 ? $"http://127.0.0.1:{_boundPort}/health" : string.Empty;
        public string ObsBrowserSourceUrl => _boundPort > 0 ? $"http://127.0.0.1:{_boundPort}/obs.html?token={_authToken}" : string.Empty;
        public string MjpegStreamUrl => _boundPort > 0 ? $"http://127.0.0.1:{_boundPort}/stream.mjpg?token={_authToken}" : string.Empty;
        public bool HasConnectedClients
        {
            get
            {
                lock (_clientsGate) { return _activeClients.Count > 0; }
            }
        }

        /// <summary>
        /// True while any persistent MJPEG client is connected OR a short-lived HTTP polling client
        /// (/obs.html or /frame.png in TransparentAlpha mode) requested a frame within <paramref name="window"/>.
        /// </summary>
        public bool HasRecentLoopbackActivity(TimeSpan window)
        {
            if (HasConnectedClients) return true;
            long lastTicks = Interlocked.Read(ref _lastLoopbackRequestUtcTicks);
            if (lastTicks <= 0L) return false;
            return (DateTime.UtcNow.Ticks - lastTicks) <= window.Ticks;
        }

        public bool Start(VirtualCameraConfig config)
        {
            Stop();
            if (_disposed) return false;

            _config = config ?? new VirtualCameraConfig();
            try
            {
                int desiredPort = _config.Port > 0 ? Math.Clamp(_config.Port, 1024, 65535) : 0;
                var listener = new TcpListener(IPAddress.Loopback, desiredPort);
                listener.Start();
                int actualPort = ((IPEndPoint)listener.LocalEndpoint).Port;

                byte[] tokenBytes = new byte[16];
                using (var rng = RandomNumberGenerator.Create())
                {
                    rng.GetBytes(tokenBytes);
                }
                string token = BytesToLowerHex(tokenBytes);

                var cts = new CancellationTokenSource();
                lock (_stateGate)
                {
                    _listener = listener;
                    _cts = cts;
                    _boundPort = actualPort;
                    _authToken = token;
                    _latestJpeg = null;
                    _latestPng = null;
                    _frameSequence = 0;
                    _isActive = true;
                }

                _acceptTask = Task.Run(() => AcceptLoopAsync(listener, cts.Token));
                return true;
            }
            catch (Exception ex) when (ex is SocketException || ex is IOException || ex is InvalidOperationException)
            {
                Debug.LogWarning($"[LoopbackMjpegVirtualCameraSink] Could not bind loopback HTTP server: {ex.Message}");
                Stop();
                return false;
            }
        }

        public void PushFrame(byte[] rawPixels, byte[] jpegBytes, byte[] pngBytes, int width, int height, CleanCaptureBackgroundMode bgMode)
        {
            if (!_isActive || _disposed) return;
            if (jpegBytes == null || jpegBytes.Length == 0) return;

            lock (_stateGate)
            {
                _latestJpeg = jpegBytes;
                _latestPng = pngBytes;
                _frameSequence++;
            }
        }

        public void Stop()
        {
            TcpListener listenerToStop;
            CancellationTokenSource ctsToCancel;
            Task acceptTask;

            lock (_stateGate)
            {
                _isActive = false;
                listenerToStop = _listener;
                ctsToCancel = _cts;
                acceptTask = _acceptTask;
                _listener = null;
                _cts = null;
                _acceptTask = null;
                _boundPort = 0;
                _authToken = string.Empty;
                _latestJpeg = null;
                _latestPng = null;
            }

            if (ctsToCancel != null)
            {
                SafeExecution.TryBestEffort(() => ctsToCancel.Cancel());
            }
            if (listenerToStop != null)
            {
                SafeExecution.TryBestEffort(() => listenerToStop.Stop());
            }

            CloseAllActiveClients();

            if (acceptTask != null)
            {
                try { acceptTask.Wait(750); }
                catch (AggregateException) { /* Expected cancellation */ }
                catch (ObjectDisposedException) { /* Already disposed */ }
            }

            if (ctsToCancel != null)
            {
                SafeExecution.TryBestEffort(() => ctsToCancel.Dispose());
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }

        private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client = null;
                try
                {
                    client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    if (ct.IsCancellationRequested)
                    {
                        SafeCloseClient(client);
                        break;
                    }

                    if (!TryRegisterClient(client))
                    {
                        SafeCloseClient(client);
                        continue;
                    }
                    TcpClient accepted = client;
                    _ = Task.Run(() => HandleClientAsync(accepted, ct));
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (ct.IsCancellationRequested) break;
                }
                catch (InvalidOperationException)
                {
                    break;
                }
            }
        }

        private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
        {
            try
            {
                client.ReceiveTimeout = 3000;
                client.SendTimeout = 5000;
                using NetworkStream stream = client.GetStream();

                string requestLine;
                string hostHeader;
                using (var headerTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    headerTimeoutCts.CancelAfter(HeaderReadTimeoutMs);
                    (requestLine, hostHeader) = await ReadHttpRequestAsync(stream, headerTimeoutCts.Token).ConfigureAwait(false);
                }
                if (string.IsNullOrWhiteSpace(requestLine)) return;

                int expectedPort;
                lock (_stateGate) { expectedPort = _boundPort; }
                if (!IsAllowedLoopbackHostHeader(hostHeader, expectedPort))
                {
                    await WriteSimpleResponseAsync(stream, "403 Forbidden", "text/plain; charset=utf-8", "Forbidden: disallowed Host header.", ct).ConfigureAwait(false);
                    return;
                }

                string[] parts = requestLine.Split(' ');
                if (parts.Length < 2)
                {
                    await WriteSimpleResponseAsync(stream, "400 Bad Request", "text/plain; charset=utf-8", "Bad Request", ct).ConfigureAwait(false);
                    return;
                }

                string method = parts[0];
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteSimpleResponseAsync(stream, "405 Method Not Allowed", "text/plain; charset=utf-8", "Method Not Allowed", ct).ConfigureAwait(false);
                    return;
                }

                string rawTarget = parts[1];
                string path = rawTarget;
                string query = string.Empty;
                int qIdx = rawTarget.IndexOf('?');
                if (qIdx >= 0)
                {
                    path = rawTarget.Substring(0, qIdx);
                    query = rawTarget.Substring(qIdx + 1);
                }

                if (string.Equals(path, "/health", StringComparison.OrdinalIgnoreCase))
                {
                    string json = _healthJsonProvider != null
                        ? _healthJsonProvider()
                        : "{\"ok\":true,\"running\":true}";
                    await WriteSimpleResponseAsync(stream, "200 OK", "application/json; charset=utf-8", json, ct).ConfigureAwait(false);
                    return;
                }

                string providedToken = ExtractQueryParam(query, "token");
                string expectedToken;
                lock (_stateGate) { expectedToken = _authToken; }

                if (string.IsNullOrEmpty(expectedToken) || !ConstantTimeEquals(providedToken, expectedToken))
                {
                    await WriteSimpleResponseAsync(stream, "403 Forbidden", "text/plain; charset=utf-8", "Forbidden: invalid or missing token.", ct).ConfigureAwait(false);
                    return;
                }

                Interlocked.Exchange(ref _lastLoopbackRequestUtcTicks, DateTime.UtcNow.Ticks);

                if (string.Equals(path, "/obs.html", StringComparison.OrdinalIgnoreCase))
                {
                    string scriptNonce = GenerateRandomHexToken(16);
                    string html = BuildObsBrowserHtml(expectedToken, _config.BackgroundMode, _config.TargetFps, scriptNonce);
                    string csp = $"default-src 'none'; img-src 'self' data:; style-src 'unsafe-inline'; script-src 'nonce-{scriptNonce}'; frame-ancestors 'none'";
                    await WriteSimpleResponseAsync(stream, "200 OK", "text/html; charset=utf-8", html, ct, cspHeader: csp).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/frame.png", StringComparison.OrdinalIgnoreCase))
                {
                    byte[] png;
                    byte[] jpg;
                    lock (_stateGate)
                    {
                        png = _latestPng;
                        jpg = _latestJpeg;
                    }
                    if (png != null && png.Length > 0)
                    {
                        await WriteBinaryResponseAsync(stream, "200 OK", "image/png", png, ct).ConfigureAwait(false);
                    }
                    else if (jpg != null && jpg.Length > 0)
                    {
                        await WriteBinaryResponseAsync(stream, "200 OK", "image/jpeg", jpg, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        await WriteSimpleResponseAsync(stream, "503 Service Unavailable", "text/plain; charset=utf-8", "No frame ready yet.", ct).ConfigureAwait(false);
                    }
                    return;
                }

                if (string.Equals(path, "/stream.mjpg", StringComparison.OrdinalIgnoreCase))
                {
                    bool once = string.Equals(ExtractQueryParam(query, "once"), "1", StringComparison.Ordinal);
                    await StreamMjpegAsync(stream, once, ct).ConfigureAwait(false);
                    return;
                }

                await WriteSimpleResponseAsync(stream, "404 Not Found", "text/plain; charset=utf-8", "Not Found", ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Clean shutdown
            }
            catch (Exception ex) when (ex is IOException || ex is SocketException || ex is ObjectDisposedException)
            {
                // Client disconnected
            }
            finally
            {
                UnregisterAndCloseClient(client);
            }
        }

        private async Task StreamMjpegAsync(NetworkStream stream, bool once, CancellationToken ct)
        {
            string headers =
                "HTTP/1.1 200 OK\r\n" +
                "Cache-Control: no-cache, no-store, must-revalidate\r\n" +
                "Pragma: no-cache\r\n" +
                "X-Content-Type-Options: nosniff\r\n" +
                "Referrer-Policy: no-referrer\r\n" +
                "Connection: close\r\n" +
                $"Content-Type: multipart/x-mixed-replace; boundary={MjpegBoundary}\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
            await stream.WriteAsync(headerBytes, 0, headerBytes.Length, ct).ConfigureAwait(false);

            long lastSentSeq = -1;
            int waitMs = Math.Clamp(1000 / Math.Max(5, _config.TargetFps), 16, 200);

            while (!ct.IsCancellationRequested && _isActive)
            {
                byte[] frame = null;
                long seq = 0;
                lock (_stateGate)
                {
                    frame = _latestJpeg;
                    seq = _frameSequence;
                }

                if (frame != null && frame.Length > 0 && (lastSentSeq < 0 || seq != lastSentSeq))
                {
                    string partHeader =
                        $"--{MjpegBoundary}\r\n" +
                        "Content-Type: image/jpeg\r\n" +
                        $"Content-Length: {frame.Length}\r\n\r\n";
                    byte[] partHeaderBytes = Encoding.ASCII.GetBytes(partHeader);
                    await stream.WriteAsync(partHeaderBytes, 0, partHeaderBytes.Length, ct).ConfigureAwait(false);
                    await stream.WriteAsync(frame, 0, frame.Length, ct).ConfigureAwait(false);
                    await stream.WriteAsync(CrlfBytes, 0, CrlfBytes.Length, ct).ConfigureAwait(false);
                    await stream.FlushAsync(ct).ConfigureAwait(false);
                    lastSentSeq = seq;

                    if (once) break;
                }

                await Task.Delay(waitMs, ct).ConfigureAwait(false);
            }
        }

        private static string BuildObsBrowserHtml(string token, CleanCaptureBackgroundMode bgMode, int targetFps, string scriptNonce)
        {
            string bgCss = bgMode switch
            {
                CleanCaptureBackgroundMode.ChromaGreen => "#00ff00",
                CleanCaptureBackgroundMode.ChromaBlue => "#0000ff",
                _ => "transparent"
            };
            int intervalMs = Math.Clamp(1000 / Math.Max(5, targetFps), 33, 200);
            bool useAlphaPng = bgMode == CleanCaptureBackgroundMode.TransparentAlpha;
            string bodyTag = useAlphaPng
                ? $"<img id=\"vcam\" alt=\"Miyuki Virtual Camera\" src=\"/frame.png?token={token}\" />" +
                  $"<script nonce=\"{scriptNonce}\">const img=document.getElementById('vcam');function next(){{setTimeout(()=>{{img.src='/frame.png?token={token}&t='+Date.now();}},{intervalMs});}}img.onload=next;img.onerror=next;next();</script>"
                : $"<img id=\"vcam\" alt=\"Miyuki Virtual Camera\" src=\"/stream.mjpg?token={token}\" />";

            return
                "<!doctype html><html><head><meta charset=\"utf-8\"/><title>Miyuki OBS Virtual Camera</title>" +
                $"<style>html,body{{margin:0;padding:0;width:100%;height:100%;overflow:hidden;background:{bgCss};}}" +
                "img{display:block;width:100%;height:100%;object-fit:contain;}</style></head>" +
                $"<body>{bodyTag}</body></html>";
        }

        public static bool IsAllowedLoopbackHostHeader(string hostHeader, int boundPort)
        {
            if (string.IsNullOrWhiteSpace(hostHeader) || boundPort <= 0) return false;
            string trimmed = hostHeader.Trim();
            string portStr = boundPort.ToString(CultureInfo.InvariantCulture);
            return string.Equals(trimmed, $"127.0.0.1:{portStr}", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, $"localhost:{portStr}", StringComparison.OrdinalIgnoreCase);
        }

        private static string GenerateRandomHexToken(int byteCount)
        {
            byte[] bytes = new byte[byteCount];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            return BytesToLowerHex(bytes);
        }

        private static async Task<(string RequestLine, string HostHeader)> ReadHttpRequestAsync(NetworkStream stream, CancellationToken ct)
        {
            var buf = new byte[MaxHeaderBytes];
            int total = 0;
            while (total < buf.Length)
            {
                int read = await stream.ReadAsync(buf, total, buf.Length - total, ct).ConfigureAwait(false);
                if (read <= 0) break;
                total += read;
                string soFar = Encoding.ASCII.GetString(buf, 0, total);
                int eol = soFar.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (eol >= 0 || soFar.Contains("\n\n", StringComparison.Ordinal))
                {
                    return ParseRequestHeaders(soFar);
                }
            }
            if (total == 0) return (string.Empty, string.Empty);
            return ParseRequestHeaders(Encoding.ASCII.GetString(buf, 0, total));
        }

        private static (string RequestLine, string HostHeader) ParseRequestHeaders(string rawHeaders)
        {
            if (string.IsNullOrEmpty(rawHeaders)) return (string.Empty, string.Empty);
            string[] lines = rawHeaders.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            string requestLine = lines.Length > 0 ? lines[0].Trim() : string.Empty;
            string hostHeader = string.Empty;
            bool seenHost = false;
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0) break;
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                string name = line.Substring(0, colon).Trim();
                if (string.Equals(name, "Host", StringComparison.OrdinalIgnoreCase))
                {
                    if (seenHost)
                    {
                        // Reject duplicate Host headers (request smuggling / ambiguity defense)
                        return (requestLine, string.Empty);
                    }
                    seenHost = true;
                    hostHeader = line.Substring(colon + 1).Trim();
                }
            }
            return (requestLine, hostHeader);
        }

        private static async Task WriteSimpleResponseAsync(
            NetworkStream stream,
            string status,
            string contentType,
            string body,
            CancellationToken ct,
            string cspHeader = null)
        {
            byte[] payload = Encoding.UTF8.GetBytes(body ?? string.Empty);
            await WriteBinaryResponseAsync(stream, status, contentType, payload, ct, cspHeader).ConfigureAwait(false);
        }

        private static async Task WriteBinaryResponseAsync(
            NetworkStream stream,
            string status,
            string contentType,
            byte[] payload,
            CancellationToken ct,
            string cspHeader = null)
        {
            var sb = new StringBuilder(256);
            sb.Append("HTTP/1.1 ").Append(status).Append("\r\n");
            sb.Append("Content-Type: ").Append(contentType).Append("\r\n");
            sb.Append("Content-Length: ").Append(payload.Length).Append("\r\n");
            sb.Append("Cache-Control: no-store\r\n");
            sb.Append("X-Content-Type-Options: nosniff\r\n");
            sb.Append("Referrer-Policy: no-referrer\r\n");
            if (!string.IsNullOrEmpty(cspHeader))
            {
                sb.Append("Content-Security-Policy: ").Append(cspHeader).Append("\r\n");
            }
            sb.Append("Connection: close\r\n\r\n");
            byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
            await stream.WriteAsync(headerBytes, 0, headerBytes.Length, ct).ConfigureAwait(false);
            if (payload.Length > 0)
            {
                await stream.WriteAsync(payload, 0, payload.Length, ct).ConfigureAwait(false);
            }
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }

        private static string ExtractQueryParam(string query, string key)
        {
            if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(key)) return string.Empty;
            string[] pairs = query.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                int eq = pairs[i].IndexOf('=');
                if (eq <= 0) continue;
                string k = pairs[i].Substring(0, eq);
                if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        return Uri.UnescapeDataString(pairs[i].Substring(eq + 1));
                    }
                    catch (UriFormatException)
                    {
                        return string.Empty;
                    }
                }
            }
            return string.Empty;
        }

        private static bool ConstantTimeEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
            {
                diff |= a[i] ^ b[i];
            }
            return diff == 0;
        }

        private static string BytesToLowerHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++) sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        private bool TryRegisterClient(TcpClient client)
        {
            lock (_clientsGate)
            {
                if (_activeClients.Count >= MaxConcurrentClients) return false;
                _activeClients.Add(client);
                return true;
            }
        }

        private void UnregisterAndCloseClient(TcpClient client)
        {
            lock (_clientsGate) { _activeClients.Remove(client); }
            SafeCloseClient(client);
        }

        private void CloseAllActiveClients()
        {
            List<TcpClient> snapshot;
            lock (_clientsGate)
            {
                snapshot = new List<TcpClient>(_activeClients);
                _activeClients.Clear();
            }
            for (int i = 0; i < snapshot.Count; i++)
            {
                SafeCloseClient(snapshot[i]);
            }
        }

        private static void SafeCloseClient(TcpClient client)
        {
            if (client == null) return;
            SafeExecution.TryBestEffort(() => client.Close());
            SafeExecution.TryBestEffort(() => client.Dispose());
        }
    }

    /// <summary>
    /// Optional pyvirtualcam / OBS VirtualCam device bridge sink wrapping tools/vcam/virtual_cam_bridge.py.
    /// Zero Win32 DllImports; degrades gracefully when kernel virtual cam drivers are absent.
    /// </summary>
    public sealed class PythonDeviceBridgeVirtualCameraSink : IVirtualCameraSink
    {
        private readonly object _frameGate = new object();
        private readonly AutoResetEvent _frameSignal = new AutoResetEvent(false);

        private Process _process;
        private CancellationTokenSource _cts;
        private Task _writerTask;
        private byte[] _pendingRgb24;
        private int _expectedRgbBytes;
        private bool _isActive;
        private bool _disposed;
        private string _statusDetail = "Not probed";

        public string SinkId => "PyVirtualCamDeviceBridge";
        public bool IsActive => _isActive;
        public string StatusDetail => _statusDetail;

        public static string FindBridgeScriptPath()
        {
            string[] roots = { Application.dataPath, Directory.GetCurrentDirectory(), AppDomain.CurrentDomain.BaseDirectory };
            for (int r = 0; r < roots.Length; r++)
            {
                if (string.IsNullOrEmpty(roots[r])) continue;
                var dir = new DirectoryInfo(roots[r]);
                for (int d = 0; d < 6 && dir != null; d++)
                {
                    string candidate = Path.Combine(dir.FullName, "tools", "vcam", "virtual_cam_bridge.py");
                    if (File.Exists(candidate)) return Path.GetFullPath(candidate);
                    dir = dir.Parent;
                }
            }
            return null;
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
                _expectedRgbBytes = w * h * 3;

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

        public void PushFrame(byte[] rawPixels, byte[] jpegBytes, byte[] pngBytes, int width, int height, CleanCaptureBackgroundMode bgMode)
        {
            if (!_isActive || _disposed || rawPixels == null || _expectedRgbBytes <= 0) return;

            byte[] rgb24;
            if (rawPixels.Length == _expectedRgbBytes)
            {
                rgb24 = rawPixels;
            }
            else if (rawPixels.Length == width * height * 4 && width * height * 3 == _expectedRgbBytes)
            {
                rgb24 = new byte[_expectedRgbBytes];
                int pixels = width * height;
                for (int i = 0; i < pixels; i++)
                {
                    rgb24[i * 3] = rawPixels[i * 4];
                    rgb24[i * 3 + 1] = rawPixels[i * 4 + 1];
                    rgb24[i * 3 + 2] = rawPixels[i * 4 + 2];
                }
            }
            else
            {
                return;
            }

            lock (_frameGate)
            {
                _pendingRgb24 = rgb24;
            }
            _frameSignal.Set();
        }

        public void Stop()
        {
            _isActive = false;
            if (_cts != null)
            {
                SafeExecution.TryBestEffort(() => _cts.Cancel());
                _frameSignal.Set();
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
            lock (_frameGate) { _pendingRgb24 = null; }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
            _frameSignal.Dispose();
        }

        private void StdinWriterLoop(Process proc, CancellationToken ct)
        {
            try
            {
                Stream stdin = proc.StandardInput.BaseStream;
                while (!ct.IsCancellationRequested && !proc.HasExited)
                {
                    _frameSignal.WaitOne(100);
                    if (ct.IsCancellationRequested || proc.HasExited) break;

                    byte[] frame;
                    lock (_frameGate)
                    {
                        frame = _pendingRgb24;
                        _pendingRgb24 = null;
                    }
                    if (frame != null && frame.Length == _expectedRgbBytes)
                    {
                        stdin.Write(frame, 0, frame.Length);
                        stdin.Flush();
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is ObjectDisposedException)
            {
                _isActive = false;
                _statusDetail = "Device bridge pipe closed";
            }
        }
    }

    /// <summary>
    /// OBS Virtual Camera Output service coordinating zero-driver Loopback OBS Browser Source / MJPEG
    /// streaming and optional pyvirtualcam device bridge with zero Win32 DllImports.
    /// Captures clean UI-free frames on the Unity main thread via MiyukiUnityBridge.CaptureCleanFrameBytes.
    /// </summary>
    public sealed class VirtualCameraOutputService : IDisposable
    {
        private readonly MiyukiUnityBridge _bridge;
        private readonly CompanionEventBus _eventBus;
        private readonly LoopbackMjpegVirtualCameraSink _loopbackSink;
        private readonly IVirtualCameraSink _secondarySink;
        private readonly bool _ownsSecondarySink;
        private readonly IVirtualCameraTextureSink _primaryTextureSink;
        private readonly IVirtualCameraTextureSink _closeupTextureSink;
        private readonly bool _ownsTextureSinks;
        private readonly Func<int, int, CleanCaptureBackgroundMode, byte[]> _frameCaptureOverride;
        private readonly Func<VirtualCameraBridgeProbeResult> _probeOverride;

        private readonly object _telemetryGate = new object();
        private readonly VirtualCameraConfig _config = new VirtualCameraConfig();
        private readonly VirtualCameraStatus _status = new VirtualCameraStatus();

        private RenderTexture _spoutPrimaryRt;
        private RenderTexture _spoutPrimaryFlippedRt;
        private int _spoutPrimaryW;
        private int _spoutPrimaryH;
        private RenderTexture _spoutCloseupRt;
        private RenderTexture _spoutCloseupFlippedRt;
        private const int CloseupWidth = 1280;
        private const int CloseupHeight = 720;
        private static readonly TimeSpan LoopbackPollingActivityWindow = TimeSpan.FromSeconds(2.5);

        private const int AsyncRingSlotCount = 2;

        private sealed class AsyncReadbackSlot
        {
            public RenderTexture RenderTarget;
            public AsyncGPUReadbackRequest Request;
            public bool InFlight;
            public int Width;
            public int Height;
            public CleanCaptureBackgroundMode BgMode;
            public int Generation;
        }

        private readonly AsyncReadbackSlot[] _readbackRing = new AsyncReadbackSlot[AsyncRingSlotCount];
        private int _nextRingSlot;
        private int _ringWidth;
        private int _ringHeight;
        private int _readbackGeneration;
        private byte[] _readbackScratch = Array.Empty<byte>();
        private byte[] _readbackTopDownScratch = Array.Empty<byte>();

        private Texture2D _encodeTexture;
        private byte[] _flipScratch = Array.Empty<byte>();
        private int _encodeTexW;
        private int _encodeTexH;
        private TextureFormat _encodeTexFormat;
        private float _frameTimer;
        private bool _disposed;

        public int PersistentRenderTextureAllocations { get; private set; }
        public int AsyncReadbackFramesPublished { get; private set; }
        public int ZeroCopySpoutFramesPublished { get; private set; }
        public int ActiveRingSlotCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _readbackRing.Length; i++)
                {
                    if (_readbackRing[i] != null && _readbackRing[i].RenderTarget != null) count++;
                }
                return count;
            }
        }

        public VirtualCameraOutputService(
            MiyukiUnityBridge bridge,
            CompanionEventBus eventBus = null,
            IVirtualCameraSink secondarySinkOverride = null,
            Func<int, int, CleanCaptureBackgroundMode, byte[]> frameCaptureOverride = null,
            Func<VirtualCameraBridgeProbeResult> probeOverride = null,
            IVirtualCameraTextureSink primaryTextureSinkOverride = null,
            IVirtualCameraTextureSink closeupTextureSinkOverride = null,
            bool ownsTextureSinks = false)
        {
            _bridge = bridge;
            _eventBus = eventBus;
            _frameCaptureOverride = frameCaptureOverride;
            _probeOverride = probeOverride;
            _loopbackSink = new LoopbackMjpegVirtualCameraSink(BuildHealthJson);
            _secondarySink = secondarySinkOverride ?? new PythonDeviceBridgeVirtualCameraSink();
            _ownsSecondarySink = secondarySinkOverride == null;
            _primaryTextureSink = primaryTextureSinkOverride;
            _closeupTextureSink = closeupTextureSinkOverride;
            _ownsTextureSinks = ownsTextureSinks;
            _status.ZeroCopySpoutAvailable = _primaryTextureSink != null && _primaryTextureSink.IsAvailableOnPlatform;
            _status.ZeroCopyBackendDetail = _status.ZeroCopySpoutAvailable
                ? "Spout2 DX11 Ready (Zero-Copy Straight-Alpha)"
                : "Loopback MJPEG / Alpha PNG Fallback";
        }

        public VirtualCameraConfig Config => _config;
        public VirtualCameraStatus Status => _status;
        public bool IsRunning => _status.IsRunning;

        public VirtualCameraBridgeProbeResult ProbeDeviceBridge()
        {
            VirtualCameraBridgeProbeResult result = _probeOverride != null
                ? _probeOverride()
                : PythonDeviceBridgeVirtualCameraSink.ProbeBridge();
            result ??= new VirtualCameraBridgeProbeResult { Detail = "Probe unavailable." };

            lock (_telemetryGate)
            {
                _status.DeviceBridgeAvailable = result.Available;
                _status.DeviceBridgeDetail = result.Available
                    ? $"pyvirtualcam Ready ({string.Join(", ", result.Backends)})"
                    : (string.IsNullOrWhiteSpace(result.Detail) ? "OBS Browser Source Only" : result.Detail);
            }
            PublishStateChanged();
            return result;
        }

        public void SetBackgroundMode(CleanCaptureBackgroundMode mode)
        {
            lock (_telemetryGate)
            {
                _config.BackgroundMode = mode;
                _status.BackgroundMode = mode;
            }
            if (_status.IsRunning)
            {
                if (_status.ZeroCopySpoutActive) PublishZeroCopySpoutFrame();
                if (!_status.ZeroCopySpoutActive || _loopbackSink.HasRecentLoopbackActivity(LoopbackPollingActivityWindow))
                {
                    CaptureAndPublishSingleFrame();
                }
            }
            PublishStateChanged();
        }

        public void SetResolutionPreset(string presetId)
        {
            VirtualCameraResolutionPreset preset = VirtualCameraResolutionPreset.Resolve(presetId);
            bool restartSecondary;
            lock (_telemetryGate)
            {
                _config.ResolutionPresetId = preset.Id;
                _config.Width = preset.Width;
                _config.Height = preset.Height;
                _config.TargetFps = preset.TargetFps;
                _status.Width = preset.Width;
                _status.Height = preset.Height;
                _status.TargetFps = preset.TargetFps;
                restartSecondary = _status.IsRunning && _status.DeviceBridgeActive && _secondarySink != null;
            }
            if (_status.IsRunning && _status.ZeroCopySpoutActive)
            {
                ReleasePrimarySpoutTarget();
                PublishZeroCopySpoutFrame();
            }
            if (restartSecondary)
            {
                _secondarySink.Stop();
                bool ok = _secondarySink.Start(_config);
                lock (_telemetryGate) { _status.DeviceBridgeActive = ok; }
            }
            PublishStateChanged();
        }

        public void SetPreferZeroCopySpout(bool enabled)
        {
            bool isRunning;
            CleanCaptureBackgroundMode bg;
            int w, h, fps;
            bool wantDual;
            lock (_telemetryGate)
            {
                _config.PreferZeroCopySpout = enabled;
                isRunning = _status.IsRunning;
                bg = _config.BackgroundMode;
                w = _config.Width;
                h = _config.Height;
                fps = _config.TargetFps;
                wantDual = _config.EnableDualCameraCloseup;
            }
            if (!isRunning)
            {
                PublishStateChanged();
                return;
            }

            // Toggle Spout2 sinks in-place without rebinding _loopbackSink (preserving OBS Browser Source URL & token)
            if (enabled && _primaryTextureSink != null && _primaryTextureSink.IsAvailableOnPlatform && _frameCaptureOverride == null)
            {
                bool straightAlpha = bg == CleanCaptureBackgroundMode.TransparentAlpha;
                bool spoutStarted = _primaryTextureSink.Start(_config.PrimarySenderName, w, h, straightAlpha);
                bool dualStarted = spoutStarted && wantDual && _closeupTextureSink != null && _closeupTextureSink.IsAvailableOnPlatform &&
                                   _closeupTextureSink.Start(_config.CloseupSenderName, CloseupWidth, CloseupHeight, straightAlpha);
                lock (_telemetryGate)
                {
                    _status.ZeroCopySpoutActive = spoutStarted;
                    _status.ZeroCopySenderName = spoutStarted ? _primaryTextureSink.ActiveSenderName : string.Empty;
                    _status.DualCameraActive = dualStarted;
                    _status.CloseupSenderName = dualStarted ? _closeupTextureSink.ActiveSenderName : string.Empty;
                    _status.ZeroCopyBackendDetail = spoutStarted ? _primaryTextureSink.StatusDetail : "Spout2 Unavailable (Loopback Active)";
                    _status.StatusMessage = spoutStarted
                        ? (dualStarted ? $"Spout2 DX11 Dual-Cam Active ({w}x{h}@{fps})" : $"Spout2 DX11 Zero-Copy Active ({w}x{h}@{fps})")
                        : $"OBS Browser Source Active (:{_status.Port})";
                }
                if (spoutStarted) PublishZeroCopySpoutFrame();
            }
            else
            {
                _primaryTextureSink?.Stop();
                _closeupTextureSink?.Stop();
                ReleaseSpoutRenderTargets();
                lock (_telemetryGate)
                {
                    _status.ZeroCopySpoutActive = false;
                    _status.ZeroCopySenderName = string.Empty;
                    _status.DualCameraActive = false;
                    _status.CloseupSenderName = string.Empty;
                    _status.ZeroCopyBackendDetail = "Spout2 Disabled (Loopback Fallback)";
                    _status.StatusMessage = $"OBS Browser Source Active (:{_status.Port})";
                }
                CaptureAndPublishSingleFrame();
            }
            PublishStateChanged();
        }

        public void SetDualCameraCloseup(bool enabled)
        {
            lock (_telemetryGate)
            {
                _config.EnableDualCameraCloseup = enabled;
            }
            if (_status.IsRunning)
            {
                if (enabled && _status.ZeroCopySpoutActive && _closeupTextureSink != null && _closeupTextureSink.IsAvailableOnPlatform)
                {
                    bool ok = _closeupTextureSink.Start(
                        _config.CloseupSenderName,
                        CloseupWidth,
                        CloseupHeight,
                        straightAlpha: _config.BackgroundMode == CleanCaptureBackgroundMode.TransparentAlpha);
                    lock (_telemetryGate)
                    {
                        _status.DualCameraActive = ok;
                        _status.CloseupSenderName = ok ? _closeupTextureSink.ActiveSenderName : string.Empty;
                    }
                    if (ok) PublishZeroCopySpoutFrame();
                }
                else
                {
                    _closeupTextureSink?.Stop();
                    ReleaseCloseupSpoutTarget();
                    lock (_telemetryGate)
                    {
                        _status.DualCameraActive = false;
                        _status.CloseupSenderName = string.Empty;
                    }
                }
            }
            PublishStateChanged();
        }

        public bool Start(VirtualCameraConfig configOverride = null, bool probeDeviceBridge = true)
        {
            if (_disposed) return false;
            _secondarySink?.Stop();
            _primaryTextureSink?.Stop();
            _closeupTextureSink?.Stop();
            ReleaseSpoutRenderTargets();

            if (configOverride != null)
            {
                lock (_telemetryGate)
                {
                    _config.Width = Math.Clamp(configOverride.Width, 16, 3840);
                    _config.Height = Math.Clamp(configOverride.Height, 16, 2160);
                    _config.TargetFps = Math.Clamp(configOverride.TargetFps, 5, 60);
                    _config.JpegQuality = Math.Clamp(configOverride.JpegQuality, 30, 100);
                    _config.BackgroundMode = configOverride.BackgroundMode;
                    _config.EnableDeviceBridge = configOverride.EnableDeviceBridge;
                    _config.DeviceBridgeBackend = configOverride.DeviceBridgeBackend;
                    _config.Port = configOverride.Port;
                    _config.PreferZeroCopySpout = configOverride.PreferZeroCopySpout;
                    _config.EnableDualCameraCloseup = configOverride.EnableDualCameraCloseup;
                    if (!string.IsNullOrWhiteSpace(configOverride.PrimarySenderName))
                        _config.PrimarySenderName = configOverride.PrimarySenderName;
                    if (!string.IsNullOrWhiteSpace(configOverride.CloseupSenderName))
                        _config.CloseupSenderName = configOverride.CloseupSenderName;
                    if (!string.IsNullOrWhiteSpace(configOverride.ResolutionPresetId))
                        _config.ResolutionPresetId = configOverride.ResolutionPresetId;
                }
            }

            if (probeDeviceBridge)
            {
                ProbeDeviceBridge();
            }

            if (!_loopbackSink.Start(_config))
            {
                _status.IsRunning = false;
                _status.StatusMessage = "Failed to bind loopback Virtual Camera server";
                PublishStateChanged();
                return false;
            }

            bool deviceBridgeStarted = false;
            if (_config.EnableDeviceBridge && _secondarySink != null)
            {
                deviceBridgeStarted = _secondarySink.Start(_config);
                if (!deviceBridgeStarted && !string.IsNullOrEmpty(_secondarySink.StatusDetail))
                {
                    _status.DeviceBridgeDetail = _secondarySink.StatusDetail;
                }
            }

            bool spoutAvailable = _primaryTextureSink != null && _primaryTextureSink.IsAvailableOnPlatform;
            bool spoutStarted = false;
            bool dualCamStarted = false;
            bool straightAlpha = _config.BackgroundMode == CleanCaptureBackgroundMode.TransparentAlpha;
            if (_config.PreferZeroCopySpout && spoutAvailable && _frameCaptureOverride == null)
            {
                spoutStarted = _primaryTextureSink.Start(_config.PrimarySenderName, _config.Width, _config.Height, straightAlpha);
                if (spoutStarted && _config.EnableDualCameraCloseup &&
                    _closeupTextureSink != null && _closeupTextureSink.IsAvailableOnPlatform)
                {
                    dualCamStarted = _closeupTextureSink.Start(_config.CloseupSenderName, CloseupWidth, CloseupHeight, straightAlpha);
                }
            }

            lock (_telemetryGate)
            {
                _status.IsRunning = true;
                _status.Host = "127.0.0.1";
                _status.Port = _loopbackSink.BoundPort;
                _status.AuthToken = _loopbackSink.AuthToken;
                _status.ObsBrowserSourceUrl = _loopbackSink.ObsBrowserSourceUrl;
                _status.MjpegStreamUrl = _loopbackSink.MjpegStreamUrl;
                _status.HealthUrl = _loopbackSink.HealthUrl;
                _status.BackgroundMode = _config.BackgroundMode;
                _status.Width = _config.Width;
                _status.Height = _config.Height;
                _status.TargetFps = _config.TargetFps;
                _status.DeviceBridgeActive = deviceBridgeStarted;
                _status.ZeroCopySpoutAvailable = spoutAvailable;
                _status.ZeroCopySpoutActive = spoutStarted;
                _status.ZeroCopySenderName = spoutStarted ? _primaryTextureSink.ActiveSenderName : string.Empty;
                _status.ZeroCopyBackendDetail = spoutStarted
                    ? _primaryTextureSink.StatusDetail
                    : (spoutAvailable ? "Spout2 Disabled (Loopback Fallback)" : "Loopback MJPEG / Alpha PNG Fallback");
                _status.DualCameraActive = dualCamStarted;
                _status.CloseupSenderName = dualCamStarted ? _closeupTextureSink.ActiveSenderName : string.Empty;
                _status.ZeroCopyFramesPublished = 0;
                _status.FramesPublished = 0;
                _status.StatusMessage = spoutStarted
                    ? (dualCamStarted
                        ? $"Spout2 DX11 Dual-Cam Active ({_config.Width}x{_config.Height}@{_config.TargetFps})"
                        : $"Spout2 DX11 Zero-Copy Active ({_config.Width}x{_config.Height}@{_config.TargetFps})")
                    : (deviceBridgeStarted
                        ? $"OBS Browser + VirtualCam Active (:{_status.Port})"
                        : $"OBS Browser Source Active (:{_status.Port})");
            }
            _frameTimer = 0f;
            AsyncReadbackFramesPublished = 0;
            ZeroCopySpoutFramesPublished = 0;

            if (spoutStarted)
            {
                PublishZeroCopySpoutFrame();
            }
            else
            {
                // Publish an immediate initial frame so OBS or tests connecting immediately get a valid JPEG
                CaptureAndPublishSingleFrame();
            }
            PublishStateChanged();
            return true;
        }

        public void Stop()
        {
            _readbackGeneration++;
            _primaryTextureSink?.Stop();
            _closeupTextureSink?.Stop();
            _loopbackSink.Stop();
            _secondarySink?.Stop();
            ReleaseSpoutRenderTargets();
            ReleaseReadbackRing();
            ReleaseEncodeTexture();

            lock (_telemetryGate)
            {
                _status.IsRunning = false;
                _status.Port = 0;
                _status.AuthToken = string.Empty;
                _status.ObsBrowserSourceUrl = string.Empty;
                _status.MjpegStreamUrl = string.Empty;
                _status.HealthUrl = string.Empty;
                _status.DeviceBridgeActive = false;
                _status.ZeroCopySpoutActive = false;
                _status.ZeroCopySenderName = string.Empty;
                _status.DualCameraActive = false;
                _status.CloseupSenderName = string.Empty;
                _status.StatusMessage = "Virtual Camera Off";
            }
            if (!_disposed) PublishStateChanged();
        }

        public void Tick(float deltaTime)
        {
            if (_disposed || !_status.IsRunning) return;

            bool spoutActive = _status.ZeroCopySpoutActive;
            bool loopbackDemand = _loopbackSink.HasRecentLoopbackActivity(LoopbackPollingActivityWindow) ||
                                  (_secondarySink != null && _secondarySink.IsActive);
            if (!spoutActive || loopbackDemand)
            {
                PollCompletedReadbacks();
            }

            float interval = 1f / Math.Clamp(_config.TargetFps, 5, 60);
            _frameTimer += Mathf.Clamp(deltaTime, 0f, 0.25f);
            if (_frameTimer < interval) return;
            _frameTimer %= interval;

            if (spoutActive)
            {
                if (PublishZeroCopySpoutFrame())
                {
                    // Skip CPU GPU-readback & JPEG/PNG re-encoding unless a loopback browser/device client is active
                    if (!loopbackDemand) return;
                }
                else
                {
                    // Seamless runtime fallback to Loopback MJPEG + clean Spout2 sink/RT teardown
                    _primaryTextureSink?.Stop();
                    _closeupTextureSink?.Stop();
                    ReleaseSpoutRenderTargets();
                    lock (_telemetryGate)
                    {
                        _status.ZeroCopySpoutActive = false;
                        _status.ZeroCopySenderName = string.Empty;
                        _status.DualCameraActive = false;
                        _status.CloseupSenderName = string.Empty;
                        _status.ZeroCopyBackendDetail = _primaryTextureSink != null
                            ? $"Fallback ({_primaryTextureSink.StatusDetail})"
                            : "Loopback MJPEG Fallback";
                        _status.StatusMessage = $"OBS Browser Fallback (:{_status.Port})";
                    }
                    PublishStateChanged();
                }
            }

            if (ShouldUseAsyncReadbackPath())
            {
                EnqueueAsyncReadbackFrame();
            }
            else
            {
                CaptureAndPublishSingleFrame();
            }
        }

        /// <summary>
        /// Renders clean primary (and optional close-up) frames directly into persistent GPU RenderTextures
        /// and publishes their native texture pointers to Spout2/DX11 with zero CPU readback.
        /// </summary>
        public bool PublishZeroCopySpoutFrame()
        {
            if (_disposed || !_status.IsRunning || !_status.ZeroCopySpoutActive || _primaryTextureSink == null)
            {
                return false;
            }

            int w = Math.Clamp(_config.Width, 16, 3840);
            int h = Math.Clamp(_config.Height, 16, 2160);
            CleanCaptureBackgroundMode bg = _config.BackgroundMode;
            bool straightAlpha = bg == CleanCaptureBackgroundMode.TransparentAlpha;

            EnsureSpoutPrimaryTarget(w, h);
            if (_spoutPrimaryRt == null) return false;

            if (_bridge != null && !_bridge.RenderCleanFrameToTarget(_spoutPrimaryRt, bg))
            {
                return false;
            }

            RenderTexture publishPrimary = ResolveSpoutPublishTexture(_spoutPrimaryRt, _spoutPrimaryFlippedRt);
            IntPtr nativePtr = publishPrimary.GetNativeTexturePtr();
            bool ok = _primaryTextureSink.PublishTexture(nativePtr, w, h, straightAlpha);
            if (!ok) return false;

            if (_status.DualCameraActive && _closeupTextureSink != null && _closeupTextureSink.IsActive)
            {
                EnsureSpoutCloseupTarget();
                if (_spoutCloseupRt != null)
                {
                    BridgeCleanCaptureHelper.CleanCaptureCameraOverride? closeupCam = _bridge != null
                        ? _bridge.BuildCloseupFaceCameraOverride()
                        : null;
                    bool renderedCloseup = _bridge == null || _bridge.RenderCleanFrameToTarget(_spoutCloseupRt, bg, closeupCam);
                    if (renderedCloseup)
                    {
                        RenderTexture publishCloseup = ResolveSpoutPublishTexture(_spoutCloseupRt, _spoutCloseupFlippedRt);
                        _closeupTextureSink.PublishTexture(publishCloseup.GetNativeTexturePtr(), CloseupWidth, CloseupHeight, straightAlpha);
                    }
                }
            }

            ZeroCopySpoutFramesPublished++;
            lock (_telemetryGate)
            {
                _status.ZeroCopyFramesPublished = ZeroCopySpoutFramesPublished;
                _status.FramesPublished++;
                _status.ZeroCopyBackendDetail = _primaryTextureSink.StatusDetail;
            }
            return true;
        }

        private static RenderTexture ResolveSpoutPublishTexture(RenderTexture srcRt, RenderTexture flippedRt)
        {
            if (flippedRt == null || !SystemInfo.graphicsUVStartsAtTop)
            {
                return srcRt;
            }
            // Zero-copy GPU vertical flip so DX11 Camera.Render() textures arrive right-side-up in OBS Spout2
            RenderTexture prevActive = RenderTexture.active;
            Graphics.Blit(srcRt, flippedRt, new Vector2(1f, -1f), new Vector2(0f, 1f));
            RenderTexture.active = prevActive;
            return flippedRt;
        }

        private void EnsureSpoutPrimaryTarget(int w, int h)
        {
            if (_spoutPrimaryRt != null && _spoutPrimaryW == w && _spoutPrimaryH == h && _spoutPrimaryRt.IsCreated())
            {
                return;
            }
            ReleasePrimarySpoutTarget();
            _spoutPrimaryRt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 1,
                name = "MiyukiSpoutPrimaryRT"
            };
            _spoutPrimaryRt.Create();
            PersistentRenderTextureAllocations++;
            if (SystemInfo.graphicsUVStartsAtTop)
            {
                _spoutPrimaryFlippedRt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                {
                    antiAliasing = 1,
                    name = "MiyukiSpoutPrimaryFlippedRT"
                };
                _spoutPrimaryFlippedRt.Create();
                PersistentRenderTextureAllocations++;
            }
            _spoutPrimaryW = w;
            _spoutPrimaryH = h;
        }

        private void EnsureSpoutCloseupTarget()
        {
            if (_spoutCloseupRt != null && _spoutCloseupRt.IsCreated()) return;
            ReleaseCloseupSpoutTarget();
            _spoutCloseupRt = new RenderTexture(CloseupWidth, CloseupHeight, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 1,
                name = "MiyukiSpoutCloseupRT"
            };
            _spoutCloseupRt.Create();
            PersistentRenderTextureAllocations++;
            if (SystemInfo.graphicsUVStartsAtTop)
            {
                _spoutCloseupFlippedRt = new RenderTexture(CloseupWidth, CloseupHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                {
                    antiAliasing = 1,
                    name = "MiyukiSpoutCloseupFlippedRT"
                };
                _spoutCloseupFlippedRt.Create();
                PersistentRenderTextureAllocations++;
            }
        }

        private void ReleasePrimarySpoutTarget()
        {
            ReleaseSingleRenderTarget(ref _spoutPrimaryRt);
            ReleaseSingleRenderTarget(ref _spoutPrimaryFlippedRt);
            _spoutPrimaryW = 0;
            _spoutPrimaryH = 0;
        }

        private void ReleaseCloseupSpoutTarget()
        {
            ReleaseSingleRenderTarget(ref _spoutCloseupRt);
            ReleaseSingleRenderTarget(ref _spoutCloseupFlippedRt);
        }

        private static void ReleaseSingleRenderTarget(ref RenderTexture rt)
        {
            if (rt == null) return;
            rt.Release();
            if (Application.isPlaying) UnityEngine.Object.Destroy(rt);
            else UnityEngine.Object.DestroyImmediate(rt);
            rt = null;
        }

        private void ReleaseSpoutRenderTargets()
        {
            ReleasePrimarySpoutTarget();
            ReleaseCloseupSpoutTarget();
        }

        private bool ShouldUseAsyncReadbackPath()
        {
            return _frameCaptureOverride == null &&
                   _bridge != null &&
                   Application.isPlaying &&
                   SystemInfo.supportsAsyncGPUReadback;
        }

        private void EnsureReadbackRing(int w, int h)
        {
            if (_ringWidth == w && _ringHeight == h && _readbackRing[0] != null && _readbackRing[0].RenderTarget != null)
            {
                return;
            }
            ReleaseReadbackRing();
            _ringWidth = w;
            _ringHeight = h;
            _nextRingSlot = 0;
            for (int i = 0; i < AsyncRingSlotCount; i++)
            {
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32)
                {
                    antiAliasing = 1,
                    name = $"MiyukiVirtualCamSlot_{i}"
                };
                rt.Create();
                PersistentRenderTextureAllocations++;
                _readbackRing[i] = new AsyncReadbackSlot
                {
                    RenderTarget = rt,
                    Width = w,
                    Height = h,
                    InFlight = false,
                    Generation = _readbackGeneration
                };
            }
        }

        private void ReleaseReadbackRing()
        {
            for (int i = 0; i < _readbackRing.Length; i++)
            {
                AsyncReadbackSlot slot = _readbackRing[i];
                if (slot == null) continue;
                slot.InFlight = false;
                if (slot.RenderTarget != null)
                {
                    slot.RenderTarget.Release();
                    if (Application.isPlaying) UnityEngine.Object.Destroy(slot.RenderTarget);
                    else UnityEngine.Object.DestroyImmediate(slot.RenderTarget);
                    slot.RenderTarget = null;
                }
                _readbackRing[i] = null;
            }
            _ringWidth = 0;
            _ringHeight = 0;
        }

        public bool EnqueueAsyncReadbackFrame()
        {
            if (_disposed || !_status.IsRunning || !ShouldUseAsyncReadbackPath()) return false;

            int w = Math.Clamp(_config.Width, 16, 3840);
            int h = Math.Clamp(_config.Height, 16, 2160);
            CleanCaptureBackgroundMode bg = _config.BackgroundMode;
            EnsureReadbackRing(w, h);

            AsyncReadbackSlot chosen = null;
            for (int attempt = 0; attempt < AsyncRingSlotCount; attempt++)
            {
                int idx = (_nextRingSlot + attempt) % AsyncRingSlotCount;
                AsyncReadbackSlot candidate = _readbackRing[idx];
                if (candidate != null && candidate.RenderTarget != null && !candidate.InFlight)
                {
                    chosen = candidate;
                    _nextRingSlot = (idx + 1) % AsyncRingSlotCount;
                    break;
                }
            }
            if (chosen == null)
            {
                // All ring slots are still reading back on GPU; apply backpressure without stalling
                return false;
            }

            if (!_bridge.RenderCleanFrameToTarget(chosen.RenderTarget, bg))
            {
                return false;
            }

            chosen.Width = w;
            chosen.Height = h;
            chosen.BgMode = bg;
            chosen.Generation = _readbackGeneration;
            chosen.Request = AsyncGPUReadback.Request(chosen.RenderTarget, 0, TextureFormat.RGBA32);
            chosen.InFlight = true;
            return true;
        }

        public int PollCompletedReadbacks()
        {
            int published = 0;
            for (int i = 0; i < _readbackRing.Length; i++)
            {
                AsyncReadbackSlot slot = _readbackRing[i];
                if (slot == null || !slot.InFlight) continue;
                if (!slot.Request.done) continue;

                slot.InFlight = false;
                if (_disposed || !_status.IsRunning || slot.Generation != _readbackGeneration || slot.Request.hasError)
                {
                    continue;
                }

                var nativeData = slot.Request.GetData<byte>();
                int expectedLen = slot.Width * slot.Height * 4;
                if (!nativeData.IsCreated || nativeData.Length != expectedLen)
                {
                    continue;
                }

                if (_readbackScratch.Length != expectedLen)
                {
                    _readbackScratch = new byte[expectedLen];
                }
                nativeData.CopyTo(_readbackScratch);

                byte[] topDownRgba;
                if (SystemInfo.graphicsUVStartsAtTop)
                {
                    topDownRgba = _readbackScratch;
                }
                else
                {
                    if (_readbackTopDownScratch.Length != expectedLen)
                    {
                        _readbackTopDownScratch = new byte[expectedLen];
                    }
                    int stride = slot.Width * 4;
                    for (int y = 0; y < slot.Height; y++)
                    {
                        Buffer.BlockCopy(_readbackScratch, y * stride, _readbackTopDownScratch, (slot.Height - 1 - y) * stride, stride);
                    }
                    topDownRgba = _readbackTopDownScratch;
                }

                if (PublishRawTopDownFrame(topDownRgba, slot.Width, slot.Height, slot.BgMode))
                {
                    AsyncReadbackFramesPublished++;
                    published++;
                }
            }
            return published;
        }

        public bool CaptureAndPublishSingleFrame()
        {
            if (_disposed || !_status.IsRunning) return false;

            int w = Math.Clamp(_config.Width, 16, 3840);
            int h = Math.Clamp(_config.Height, 16, 2160);
            CleanCaptureBackgroundMode bg = _config.BackgroundMode;

            byte[] rawPixels;
            if (_frameCaptureOverride != null)
            {
                rawPixels = _frameCaptureOverride(w, h, bg);
            }
            else if (_bridge != null)
            {
                rawPixels = _bridge.CaptureCleanFrameBytes(w, h, bg, encodePng: false);
            }
            else
            {
                rawPixels = BuildSyntheticPlaceholderFrame(w, h, bg);
            }

            if (rawPixels == null || rawPixels.Length == 0)
            {
                return false;
            }

            return PublishRawTopDownFrame(rawPixels, w, h, bg);
        }

        private bool PublishRawTopDownFrame(byte[] rawPixels, int w, int h, CleanCaptureBackgroundMode bg)
        {
            EncodeFrameBuffers(rawPixels, w, h, bg, _config.JpegQuality, out byte[] jpegBytes, out byte[] pngBytes);
            if (jpegBytes == null || jpegBytes.Length == 0)
            {
                return false;
            }

            _loopbackSink.PushFrame(rawPixels, jpegBytes, pngBytes, w, h, bg);
            if (_secondarySink != null && _secondarySink.IsActive)
            {
                _secondarySink.PushFrame(rawPixels, jpegBytes, pngBytes, w, h, bg);
            }

            lock (_telemetryGate)
            {
                _status.FramesPublished++;
            }
            return true;
        }

        private void EncodeFrameBuffers(
            byte[] rawTopDown,
            int w,
            int h,
            CleanCaptureBackgroundMode bgMode,
            int jpegQuality,
            out byte[] jpegBytes,
            out byte[] pngBytes)
        {
            jpegBytes = null;
            pngBytes = null;

            bool isRgba = rawTopDown.Length == w * h * 4;
            bool isRgb = rawTopDown.Length == w * h * 3;
            if (!isRgba && !isRgb) return;

            int bpp = isRgba ? 4 : 3;
            TextureFormat fmt = isRgba ? TextureFormat.RGBA32 : TextureFormat.RGB24;
            EnsureEncodeTexture(w, h, fmt);

            // Flip top-down raw pixels back to Unity bottom-up orientation using a reusable scratch buffer
            int stride = w * bpp;
            if (_flipScratch.Length != rawTopDown.Length)
            {
                _flipScratch = new byte[rawTopDown.Length];
            }
            for (int y = 0; y < h; y++)
            {
                Buffer.BlockCopy(rawTopDown, y * stride, _flipScratch, (h - 1 - y) * stride, stride);
            }

            _encodeTexture.LoadRawTextureData(_flipScratch);
            _encodeTexture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            jpegBytes = _encodeTexture.EncodeToJPG(Math.Clamp(jpegQuality, 30, 100));
            if (bgMode == CleanCaptureBackgroundMode.TransparentAlpha && isRgba)
            {
                pngBytes = _encodeTexture.EncodeToPNG();
            }
        }

        private void EnsureEncodeTexture(int w, int h, TextureFormat fmt)
        {
            if (_encodeTexture != null && _encodeTexW == w && _encodeTexH == h && _encodeTexFormat == fmt)
            {
                return;
            }
            ReleaseEncodeTexture();
            _encodeTexture = new Texture2D(w, h, fmt, mipChain: false);
            _encodeTexW = w;
            _encodeTexH = h;
            _encodeTexFormat = fmt;
        }

        private void ReleaseEncodeTexture()
        {
            if (_encodeTexture == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(_encodeTexture);
            else UnityEngine.Object.DestroyImmediate(_encodeTexture);
            _encodeTexture = null;
            _encodeTexW = 0;
            _encodeTexH = 0;
        }

        private static byte[] BuildSyntheticPlaceholderFrame(int w, int h, CleanCaptureBackgroundMode bgMode)
        {
            bool rgba = bgMode == CleanCaptureBackgroundMode.TransparentAlpha;
            int bpp = rgba ? 4 : 3;
            var buf = new byte[w * h * bpp];
            byte r = 24, g = 34, b = 54, a = 255;
            if (bgMode == CleanCaptureBackgroundMode.ChromaGreen) { r = 0; g = 255; b = 0; }
            else if (bgMode == CleanCaptureBackgroundMode.ChromaBlue) { r = 0; g = 0; b = 255; }
            else if (bgMode == CleanCaptureBackgroundMode.TransparentAlpha) { r = 0; g = 0; b = 0; a = 0; }

            for (int i = 0; i < w * h; i++)
            {
                int o = i * bpp;
                buf[o] = r;
                buf[o + 1] = g;
                buf[o + 2] = b;
                if (rgba) buf[o + 3] = a;
            }
            return buf;
        }

        private string BuildHealthJson()
        {
            Dictionary<string, object> snapshot;
            lock (_telemetryGate)
            {
                snapshot = new Dictionary<string, object>
                {
                    { "ok", true },
                    { "running", _status.IsRunning },
                    { "host", "127.0.0.1" },
                    { "port", _status.Port },
                    { "width", _config.Width },
                    { "height", _config.Height },
                    { "fps", _config.TargetFps },
                    { "backgroundMode", _config.BackgroundMode.ToString() },
                    { "framesPublished", _status.FramesPublished },
                    { "zeroCopySpoutAvailable", _status.ZeroCopySpoutAvailable },
                    { "zeroCopySpoutActive", _status.ZeroCopySpoutActive },
                    { "zeroCopySenderName", _status.ZeroCopySenderName },
                    { "dualCameraActive", _status.DualCameraActive },
                    { "zeroCopyFramesPublished", _status.ZeroCopyFramesPublished },
                    { "deviceBridgeAvailable", _status.DeviceBridgeAvailable },
                    { "deviceBridgeActive", _status.DeviceBridgeActive }
                };
            }
            return MiniJson.Serialize(snapshot, prettyPrint: false);
        }

        private void PublishStateChanged()
        {
            _eventBus?.Publish(new VirtualCameraStateChangedEvent(
                _status.IsRunning,
                _status.ObsBrowserSourceUrl,
                _status.StatusMessage));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
            _loopbackSink.Dispose();
            if (_ownsSecondarySink)
            {
                _secondarySink?.Dispose();
            }
            if (_ownsTextureSinks)
            {
                _primaryTextureSink?.Dispose();
                _closeupTextureSink?.Dispose();
            }
        }
    }
}
