using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Creative
{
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
        private readonly ConcurrentDictionary<Task, byte> _activeClientTasks = new ConcurrentDictionary<Task, byte>();
        private readonly Func<string> _healthJsonProvider;

        private TcpListener _listener;
        private CancellationTokenSource _cts;
        private Task _acceptTask;
        private VirtualCameraConfig _configSnapshot = new VirtualCameraConfig();
        private string _authToken = string.Empty;
        private int _boundPort;
        private byte[] _latestJpeg;
        private byte[] _latestPng;
        private long _frameSequence;
        private long _lastLoopbackRequestUtcTicks;
        private volatile bool _isActive;
        private volatile bool _disposed;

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

            // BP-13: Snapshot config immutably so caller mutations cannot race with HTTP worker threads.
            var snapshot = new VirtualCameraConfig
            {
                Width = config != null ? config.Width : 1280,
                Height = config != null ? config.Height : 720,
                TargetFps = config != null ? config.TargetFps : 30,
                Port = config != null ? config.Port : 0,
                BackgroundMode = config != null ? config.BackgroundMode : CleanCaptureBackgroundMode.TransparentAlpha,
                EnableDeviceBridge = config != null && config.EnableDeviceBridge,
                DeviceBridgeBackend = config != null ? config.DeviceBridgeBackend : string.Empty
            };
            try
            {
                int desiredPort = snapshot.Port > 0 ? Math.Clamp(snapshot.Port, 1024, 65535) : 0;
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
                CancellationToken acceptToken;
                lock (_stateGate)
                {
                    _configSnapshot = snapshot;
                    _listener = listener;
                    _cts = cts;
                    _boundPort = actualPort;
                    _authToken = token;
                    _latestJpeg = null;
                    _latestPng = null;
                    _frameSequence = 0;
                    _isActive = true;
                    acceptToken = cts.Token;
                }

                _acceptTask = Task.Run(() => AcceptLoopAsync(listener, snapshot, acceptToken));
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

            // BP-13: Drain tracked client handler tasks before disposing _cts.
            var pendingClients = new List<Task>();
            foreach (var kvp in _activeClientTasks)
            {
                if (kvp.Key != null && !kvp.Key.IsCompleted) pendingClients.Add(kvp.Key);
            }
            if (pendingClients.Count > 0)
            {
                try { Task.WaitAll(pendingClients.ToArray(), 750); }
                catch (AggregateException) { /* Expected cancellation */ }
                catch (OperationCanceledException) { /* Expected cancellation */ }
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

        private async Task AcceptLoopAsync(TcpListener listener, VirtualCameraConfig configSnapshot, CancellationToken ct)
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
                    Task clientTask = Task.Run(() => HandleClientAsync(accepted, configSnapshot, ct));
                    _activeClientTasks.TryAdd(clientTask, 0);
                    _ = clientTask.ContinueWith(
                        t => _activeClientTasks.TryRemove(t, out _),
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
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

        private async Task HandleClientAsync(TcpClient client, VirtualCameraConfig configSnapshot, CancellationToken ct)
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
                    string html = BuildObsBrowserHtml(expectedToken, configSnapshot.BackgroundMode, configSnapshot.TargetFps, scriptNonce);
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
                    await StreamMjpegAsync(stream, configSnapshot.TargetFps, once, ct).ConfigureAwait(false);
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

        private async Task StreamMjpegAsync(NetworkStream stream, int targetFps, bool once, CancellationToken ct)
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
            int waitMs = Math.Clamp(1000 / Math.Max(5, targetFps), 16, 200);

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
            // BP-13: Single serialized timer driven solely by img onload/onerror (no duplicate immediate next() loop).
            string bodyTag = useAlphaPng
                ? $"<img id=\"vcam\" alt=\"Miyuki Virtual Camera\" src=\"/frame.png?token={token}\" />" +
                  $"<script nonce=\"{scriptNonce}\">const img=document.getElementById('vcam');let timerId=0;function next(){{clearTimeout(timerId);timerId=setTimeout(()=>{{img.src='/frame.png?token={token}&t='+Date.now();}},{intervalMs});}}img.onload=next;img.onerror=next;if(img.complete){{next();}}</script>"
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
}
