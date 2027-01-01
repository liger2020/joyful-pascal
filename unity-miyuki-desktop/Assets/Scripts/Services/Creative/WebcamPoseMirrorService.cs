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
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace JoyfulPascal.Desktop.Creative
{
    /// <summary>
    /// Production IWebcamPoseProvider launching tools/mocap/webcam_pose_streamer.py
    /// over a loopback UDP socket with zero raw camera frames written to disk.
    /// </summary>
    public sealed class UdpWebcamPoseProvider : IWebcamPoseProvider, IWebcamHeadTrackDeviceProvider
    {
        public const int MaxUdpPacketBytes = 16 * 1024;
        public const int UdpReceiveBufferBytes = 256 * 1024;
        public const int DefaultGracefulShutdownTimeoutMs = 3000;
        public const string SessionTokenEnvVar = "MIYUKI_WEBCAM_TOKEN";

        private readonly object _frameGate = new object();
        private readonly object _lifecycleGate = new object();
        private UdpClient _udp;
        private Process _process;
        private string _stopFilePath;
        private CancellationTokenSource _cts;
        private Task _recvTask;
        private LivePoseFrame _latestFrame;
        private bool _hasNewFrame;
        private volatile bool _isRunning;
        private volatile bool _disposed;
        private string _lastError = string.Empty;
        private string _sessionToken = string.Empty;
        private int _boundPort;

        public bool IsRunning => _isRunning;
        public bool MirrorFlip { get; set; }
        public string LastError
        {
            get { lock (_lifecycleGate) return _lastError; }
            private set { lock (_lifecycleGate) _lastError = value ?? string.Empty; }
        }
        public string SessionToken { get { lock (_lifecycleGate) return _sessionToken; } }
        public int BoundPort { get { lock (_lifecycleGate) return _boundPort; } }
        public int GracefulShutdownTimeoutMsOverride { get; set; } = DefaultGracefulShutdownTimeoutMs;
        public bool LastStopExitedGracefully { get; private set; }
        public event Action<LivePoseFrame> OnPoseFrameReceived;

        /// <summary>
        /// BP-14: Records process stderr only when <paramref name="sourceProcess"/> is still the active
        /// child process, preventing stale stderr from a stopping session from clobbering a new session.
        /// </summary>
        public bool RecordProcessStderrIfActive(Process sourceProcess, string stderrLine)
        {
            if (sourceProcess == null || string.IsNullOrWhiteSpace(stderrLine)) return false;
            lock (_lifecycleGate)
            {
                if (!ReferenceEquals(_process, sourceProcess)) return false;
                _lastError = stderrLine.Trim();
                return true;
            }
        }

        /// <summary>
        /// Starts only the loopback UDP listener with an authenticated per-session token (without spawning Python),
        /// enabling deterministic integration and security tests over real loopback sockets.
        /// </summary>
        public bool StartLoopbackListenerOnly(string explicitSessionToken = null)
        {
            Stop();
            if (_disposed) return false;
            try
            {
                var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                udp.Client.ReceiveBufferSize = UdpReceiveBufferBytes;
                int boundPort = ((IPEndPoint)udp.Client.LocalEndPoint).Port;
                string tokenSnapshot = !string.IsNullOrWhiteSpace(explicitSessionToken)
                    ? explicitSessionToken.Trim()
                    : GenerateSessionTokenHex();
                var cts = new CancellationTokenSource();
                lock (_lifecycleGate)
                {
                    _udp = udp;
                    _boundPort = boundPort;
                    _sessionToken = tokenSnapshot;
                    _cts = cts;
                    _isRunning = true;
                    _lastError = string.Empty;
                    _recvTask = Task.Run(() => ReceiveLoopAsync(udp, tokenSnapshot, cts.Token), cts.Token);
                }
                return true;
            }
            catch (Exception ex) when (ex is SocketException || ex is IOException || ex is InvalidOperationException)
            {
                LastError = ex.Message;
                Stop();
                return false;
            }
        }

        public bool Start(string source = "0", int fps = 30, string recordNpzPath = null)
        {
            return StartWithDevice(source, fps, device: "cuda", recordNpzPath: recordNpzPath);
        }

        public bool StartWithDevice(string source = "0", int fps = 30, string device = "cuda", string recordNpzPath = null)
        {
            Stop();
            if (_disposed) return false;
            string safeDevice = string.Equals(device, "cpu", StringComparison.OrdinalIgnoreCase) ? "cpu" : "cuda";

            string pythonExe = PyAvMvVideoEncoder.FindMocapPythonExecutable();
            string scriptPath = FindMocapScriptPath("webcam_pose_streamer.py");
            if (string.IsNullOrEmpty(pythonExe) || string.IsNullOrEmpty(scriptPath))
            {
                LastError = "Could not locate mocap Python environment or webcam_pose_streamer.py.";
                return false;
            }
            if (!string.IsNullOrWhiteSpace(recordNpzPath) && recordNpzPath.Contains("..", StringComparison.Ordinal))
            {
                LastError = "Invalid recording path.";
                return false;
            }

            string trimmedSource = string.IsNullOrWhiteSpace(source) ? "0" : source.Trim();
            bool isWebcamIndex = int.TryParse(trimmedSource, NumberStyles.Integer, CultureInfo.InvariantCulture, out int camIdx) && camIdx >= 0;
            bool isSynthetic = string.Equals(trimmedSource, "synthetic", StringComparison.OrdinalIgnoreCase);
            if (!isWebcamIndex && !isSynthetic &&
                (trimmedSource.StartsWith("-", StringComparison.Ordinal) ||
                 trimmedSource.Contains("..", StringComparison.Ordinal)))
            {
                LastError = "Invalid webcam source argument.";
                return false;
            }

            try
            {
                var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                udp.Client.ReceiveBufferSize = UdpReceiveBufferBytes;
                int port = ((IPEndPoint)udp.Client.LocalEndPoint).Port;
                string tokenSnapshot = GenerateSessionTokenHex();
                string stopFilePath = Path.Combine(
                    Path.GetTempPath(),
                    $"miyuki_webcam_stop_{Guid.NewGuid():N}.flag");
                lock (_lifecycleGate)
                {
                    _udp = udp;
                    _boundPort = port;
                    _sessionToken = tokenSnapshot;
                    _stopFilePath = stopFilePath;
                }

                var psi = new ProcessStartInfo
                {
                    FileName = pythonExe,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                // Pass per-session secret strictly via child environment variable (never CLI argv).
                psi.Environment[SessionTokenEnvVar] = tokenSnapshot;
                psi.ArgumentList.Add(scriptPath);
                psi.ArgumentList.Add("--source");
                psi.ArgumentList.Add(trimmedSource);
                psi.ArgumentList.Add("--udp-host");
                psi.ArgumentList.Add("127.0.0.1");
                psi.ArgumentList.Add("--udp-port");
                psi.ArgumentList.Add(port.ToString(CultureInfo.InvariantCulture));
                psi.ArgumentList.Add("--fps");
                psi.ArgumentList.Add(Math.Clamp(fps, 10, 60).ToString(CultureInfo.InvariantCulture));
                psi.ArgumentList.Add("--device");
                psi.ArgumentList.Add(safeDevice);
                psi.ArgumentList.Add("--stop-file");
                psi.ArgumentList.Add(stopFilePath);
                if (!string.IsNullOrWhiteSpace(recordNpzPath))
                {
                    string fullRecordNpz = Path.GetFullPath(recordNpzPath);
                    if (PathSecurityHelper.IsUncOrDevicePath(fullRecordNpz) ||
                        PathSecurityHelper.HasReparsePointInPath(fullRecordNpz))
                    {
                        LastError = "Refused unsafe recording path.";
                        Stop();
                        return false;
                    }
                    string dir = Path.GetDirectoryName(fullRecordNpz);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    psi.ArgumentList.Add("--record-npz");
                    psi.ArgumentList.Add(fullRecordNpz);
                }

                Process startedProc = Process.Start(psi);
                if (startedProc == null)
                {
                    LastError = "Failed to launch webcam pose streamer process.";
                    Stop();
                    return false;
                }

                var cts = new CancellationTokenSource();
                lock (_lifecycleGate)
                {
                    _process = startedProc;
                    _cts = cts;
                    _isRunning = true;
                    _lastError = string.Empty;
                }

                startedProc.EnableRaisingEvents = true;
                startedProc.Exited += (_, __) =>
                {
                    lock (_lifecycleGate)
                    {
                        if (ReferenceEquals(_process, startedProc))
                        {
                            _isRunning = false;
                            if (string.IsNullOrEmpty(_lastError))
                            {
                                _lastError = "Webcam pose streamer exited unexpectedly.";
                            }
                        }
                    }
                };
                startedProc.OutputDataReceived += (_, __) => { };
                startedProc.ErrorDataReceived += (_, evt) =>
                {
                    RecordProcessStderrIfActive(startedProc, evt.Data);
                };
                startedProc.BeginOutputReadLine();
                startedProc.BeginErrorReadLine();

                Task recvTask = Task.Run(() => ReceiveLoopAsync(udp, tokenSnapshot, cts.Token), cts.Token);
                lock (_lifecycleGate)
                {
                    if (ReferenceEquals(_cts, cts))
                    {
                        _recvTask = recvTask;
                    }
                }
                return true;
            }
            catch (Exception ex) when (ex is SocketException || ex is IOException || ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
            {
                LastError = ex.Message;
                Stop();
                return false;
            }
        }

        public void Stop()
        {
            CancellationTokenSource cts;
            UdpClient udp;
            Task recvTask;
            Process proc;
            string stopFilePath;

            lock (_lifecycleGate)
            {
                _isRunning = false;
                _boundPort = 0;
                _sessionToken = string.Empty;
                cts = _cts;
                _cts = null;
                udp = _udp;
                _udp = null;
                recvTask = _recvTask;
                _recvTask = null;
                proc = _process;
                _process = null;
                stopFilePath = _stopFilePath;
                _stopFilePath = null;
            }

            // BP-02: Signal graceful stop sentinel BEFORE tearing down UDP so Python can exit its
            // capture loop and flush --record-npz inside its finally: block before any Kill fallback.
            if (proc != null && !string.IsNullOrWhiteSpace(stopFilePath))
            {
                TryWriteStopSentinelSafe(stopFilePath);
            }

            if (cts != null)
            {
                try { cts.Cancel(); }
                catch (ObjectDisposedException) { /* Already disposed */ }
            }
            if (udp != null)
            {
                SafeExecution.TryBestEffort(() => udp.Close());
                udp.Dispose();
            }
            if (recvTask != null)
            {
                try
                {
                    recvTask.Wait(TimeSpan.FromMilliseconds(500));
                }
                catch (AggregateException)
                {
                    // Expected on cancellation / socket close
                }
                catch (OperationCanceledException)
                {
                    // Expected on cancellation
                }
                catch (ObjectDisposedException)
                {
                    // Task or wait handle already torn down
                }
            }
            if (cts != null)
            {
                SafeExecution.TryBestEffort(() => cts.Dispose());
            }
            if (proc != null)
            {
                StopProcessGracefullyOrKill(proc, stopFilePath, GracefulShutdownTimeoutMsOverride, out bool exitedGracefully);
                LastStopExitedGracefully = exitedGracefully;
                SafeExecution.TryBestEffort(() => proc.Dispose());
            }
            else if (!string.IsNullOrWhiteSpace(stopFilePath))
            {
                TryDeleteStopSentinelSafe(stopFilePath);
            }
            lock (_frameGate)
            {
                _latestFrame = null;
                _hasNewFrame = false;
            }
        }

        /// <summary>
        /// BP-02: Requests graceful shutdown via sentinel file and waits up to <paramref name="gracefulTimeoutMs"/>
        /// for the child process to flush outputs and exit before falling back to <see cref="KillSafe"/>.
        /// </summary>
        public static bool StopProcessGracefullyOrKill(
            Process process,
            string stopFilePath,
            int gracefulTimeoutMs,
            out bool exitedGracefully)
        {
            exitedGracefully = false;
            if (process == null)
            {
                TryDeleteStopSentinelSafe(stopFilePath);
                return false;
            }

            try
            {
                bool alreadyExited = false;
                try { alreadyExited = process.HasExited; }
                catch (InvalidOperationException) { alreadyExited = true; }

                if (alreadyExited)
                {
                    exitedGracefully = true;
                    return true;
                }

                if (!string.IsNullOrWhiteSpace(stopFilePath))
                {
                    TryWriteStopSentinelSafe(stopFilePath);
                    int waitMs = Math.Clamp(gracefulTimeoutMs, 50, 15000);
                    try
                    {
                        if (process.WaitForExit(waitMs))
                        {
                            exitedGracefully = true;
                            return true;
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        exitedGracefully = true;
                        return true;
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        // Fall through to KillSafe
                    }
                }

                KillSafe(process);
                try { process.WaitForExit(500); }
                catch (InvalidOperationException) { /* Already exited */ }
                catch (System.ComponentModel.Win32Exception) { /* Exiting */ }
                return true;
            }
            finally
            {
                TryDeleteStopSentinelSafe(stopFilePath);
            }
        }

        private static void TryWriteStopSentinelSafe(string stopFilePath)
        {
            if (string.IsNullOrWhiteSpace(stopFilePath)) return;
            SafeExecution.TryBestEffort(() =>
            {
                string dir = Path.GetDirectoryName(stopFilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(stopFilePath, "stop\n", Encoding.UTF8);
            });
        }

        private static void TryDeleteStopSentinelSafe(string stopFilePath)
        {
            if (string.IsNullOrWhiteSpace(stopFilePath)) return;
            SafeExecution.TryBestEffort(() =>
            {
                if (File.Exists(stopFilePath)) File.Delete(stopFilePath);
            });
        }

        public bool TryDequeueLatestFrame(out LivePoseFrame frame)
        {
            lock (_frameGate)
            {
                if (!_hasNewFrame || _latestFrame == null)
                {
                    frame = null;
                    return false;
                }
                frame = _latestFrame;
                _hasNewFrame = false;
                return true;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }

        private async Task ReceiveLoopAsync(UdpClient udp, string expectedSessionToken, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && udp != null)
            {
                try
                {
                    UdpReceiveResult res = await udp.ReceiveAsync();
                    if (res.RemoteEndPoint == null || !IPAddress.IsLoopback(res.RemoteEndPoint.Address))
                    {
                        continue;
                    }
                    if (res.Buffer == null || res.Buffer.Length == 0 || res.Buffer.Length > MaxUdpPacketBytes)
                    {
                        continue;
                    }
                    string json = Encoding.UTF8.GetString(res.Buffer);
                    if (TryParseLivePoseJson(json, out LivePoseFrame parsed, expectedSessionToken))
                    {
                        lock (_frameGate)
                        {
                            _latestFrame = parsed;
                            _hasNewFrame = true;
                        }
                        OnPoseFrameReceived?.Invoke(parsed);
                    }
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (ct.IsCancellationRequested) break;
                }
            }
        }

        public static bool TryParseLivePoseJson(string json, out LivePoseFrame frame)
        {
            return TryParseLivePoseJson(json, out frame, expectedSessionToken: null);
        }

        public static bool TryParseLivePoseJson(string json, out LivePoseFrame frame, string expectedSessionToken)
        {
            frame = null;
            if (string.IsNullOrWhiteSpace(json) || json.Length > MaxUdpPacketBytes) return false;
            if (!MiniJson.TryDeserialize(json, out object rootObj, out _, allowNonFiniteLiterals: false) ||
                rootObj is not Dictionary<string, object> root)
            {
                return false;
            }

            if (!string.IsNullOrEmpty(expectedSessionToken))
            {
                if (!root.TryGetValue("sessionToken", out object tokenObj) ||
                    tokenObj is not string providedToken ||
                    !ConstantTimeEquals(providedToken, expectedSessionToken))
                {
                    return false;
                }
            }

            var f = new LivePoseFrame();
            if (root.TryGetValue("timestampMs", out object tsObj) && tsObj is long tsLong) f.TimestampMs = tsLong;
            if (root.TryGetValue("schemaVersion", out object svObj) && svObj is long svLong) f.SchemaVersion = (int)svLong;
            if (root.TryGetValue("hipsOffset", out object hipsObj) && hipsObj is List<object> hipsList && hipsList.Count >= 3)
            {
                f.HipsOffset = new Vector3(ToFloat(hipsList[0]), ToFloat(hipsList[1]), ToFloat(hipsList[2]));
            }
            if (root.TryGetValue("stanceFeet", out object stObj) && stObj is Dictionary<string, object> stMap)
            {
                if (stMap.TryGetValue("left", out object lObj) && lObj is bool lb) f.LeftFootStance = lb;
                if (stMap.TryGetValue("right", out object rObj) && rObj is bool rb) f.RightFootStance = rb;
            }
            if (root.TryGetValue("viewerHead", out object vhObj) && vhObj is Dictionary<string, object> vhMap)
            {
                float vx = vhMap.TryGetValue("x", out object xObj) ? ToFloat(xObj) : 0f;
                float vy = vhMap.TryGetValue("y", out object yObj) ? ToFloat(yObj) : 0f;
                float vz = vhMap.TryGetValue("z", out object zObj) ? ToFloat(zObj) : DeskWindow3DSolver.DefaultNominalDistanceMeters;
                float vyaw = vhMap.TryGetValue("yawDeg", out object yawObj) ? ToFloat(yawObj) : 0f;
                float vpitch = vhMap.TryGetValue("pitchDeg", out object pitchObj) ? ToFloat(pitchObj) : 0f;
                float vroll = vhMap.TryGetValue("rollDeg", out object rollObj) ? ToFloat(rollObj) : 0f;
                float vconf = vhMap.TryGetValue("confidence", out object confObj) ? ToFloat(confObj) : 1f;
                f.HasViewerHeadPose = true;
                f.ViewerHeadPosMeters = new Vector3(
                    DeskWindow3DSolver.SanitizeFinite(vx, -DeskWindow3DSolver.MaxHeadOffsetXMeters, DeskWindow3DSolver.MaxHeadOffsetXMeters, 0f),
                    DeskWindow3DSolver.SanitizeFinite(vy, -DeskWindow3DSolver.MaxHeadOffsetYMeters, DeskWindow3DSolver.MaxHeadOffsetYMeters, 0f),
                    DeskWindow3DSolver.SanitizeFinite(vz, DeskWindow3DSolver.MinEyeDistanceMeters, DeskWindow3DSolver.MaxEyeDistanceMeters, DeskWindow3DSolver.DefaultNominalDistanceMeters));
                f.ViewerHeadEulerDeg = new Vector3(
                    DeskWindow3DSolver.SanitizeFinite(vpitch, -35f, 35f, 0f),
                    DeskWindow3DSolver.SanitizeFinite(vyaw, -45f, 45f, 0f),
                    DeskWindow3DSolver.SanitizeFinite(vroll, -30f, 30f, 0f));
                f.ViewerHeadConfidence = DeskWindow3DSolver.SanitizeFinite(vconf, 0f, 1f, 0f);
            }
            if (root.TryGetValue("bones", out object bonesObj) && bonesObj is Dictionary<string, object> bonesMap)
            {
                foreach (var kvp in bonesMap)
                {
                    if (kvp.Value is not List<object> qList || qList.Count < 4) continue;
                    if (!Enum.TryParse(kvp.Key, ignoreCase: true, out HumanBodyBones boneId)) continue;
                    if (boneId == HumanBodyBones.LastBone) continue;
                    var q = new Quaternion(ToFloat(qList[0]), ToFloat(qList[1]), ToFloat(qList[2]), ToFloat(qList[3]));
                    float lenSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
                    if (lenSq > 1e-8f) f.BoneLocalRotations[boneId] = Quaternion.Normalize(q);
                }
            }
            if (root.TryGetValue("expressions", out object exprObj) && exprObj is Dictionary<string, object> exprMap)
            {
                f.BlinkLeft = ReadExpr(exprMap, "blinkLeft");
                f.BlinkRight = ReadExpr(exprMap, "blinkRight");
                f.Aa = ReadExpr(exprMap, "aa");
                f.Ih = ReadExpr(exprMap, "ih");
                f.Ou = ReadExpr(exprMap, "ou");
                f.Ee = ReadExpr(exprMap, "ee");
                f.Oh = ReadExpr(exprMap, "oh");
                f.Happy = ReadExpr(exprMap, "happy");
                f.Surprised = ReadExpr(exprMap, "surprised");
                f.Relaxed = ReadExpr(exprMap, "relaxed");
                foreach (var kvp in exprMap)
                {
                    if (Arkit52BlendShapeRemapper.TryMatchCanonicalArkit52Name(kvp.Key, out string canonical))
                    {
                        f.Arkit52Weights ??= new Dictionary<string, float>(52, StringComparer.Ordinal);
                        f.Arkit52Weights[canonical] = Mathf.Clamp01(ToFloat(kvp.Value));
                    }
                }
            }
            if (root.TryGetValue("arkit52", out object arkitObj) && arkitObj is Dictionary<string, object> arkitMap && arkitMap.Count > 0)
            {
                f.Arkit52Weights ??= new Dictionary<string, float>(52, StringComparer.Ordinal);
                foreach (var kvp in arkitMap)
                {
                    if (Arkit52BlendShapeRemapper.TryMatchCanonicalArkit52Name(kvp.Key, out string canonical))
                    {
                        f.Arkit52Weights[canonical] = Mathf.Clamp01(ToFloat(kvp.Value));
                    }
                }
            }
            frame = f;
            return true;
        }

        public static string FindMocapScriptPath(string scriptFileName)
        {
            return FindMocapScriptPath(scriptFileName, trustedRootsOverride: null);
        }

        public static string FindMocapScriptPath(string scriptFileName, IEnumerable<string> trustedRootsOverride)
        {
            return MixamoFbxImportService.FindTrustedToolScriptPath(
                trustedRootsOverride,
                "tools",
                "mocap",
                scriptFileName);
        }

        private static float ReadExpr(Dictionary<string, object> map, string key) =>
            map.TryGetValue(key, out object v) ? Mathf.Clamp01(ToFloat(v)) : 0f;

        private static string GenerateSessionTokenHex()
        {
            byte[] tokenBytes = new byte[16];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(tokenBytes);
            }
            var sb = new StringBuilder(32);
            for (int i = 0; i < tokenBytes.Length; i++)
            {
                sb.Append(tokenBytes[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private static bool ConstantTimeEquals(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            byte[] ba = Encoding.UTF8.GetBytes(a);
            byte[] bb = Encoding.UTF8.GetBytes(b);
            if (ba.Length != bb.Length) return false;
            int diff = 0;
            for (int i = 0; i < ba.Length; i++)
            {
                diff |= ba[i] ^ bb[i];
            }
            return diff == 0;
        }

        private static float ToFloat(object v)
        {
            if (v is double d && !double.IsNaN(d) && !double.IsInfinity(d)) return (float)d;
            if (v is float f && !float.IsNaN(f) && !float.IsInfinity(f)) return f;
            if (v is long l) return l;
            if (v is int i) return i;
            return 0f;
        }

        private static void KillSafe(Process p)
        {
            try { if (!p.HasExited) p.Kill(); }
            catch (InvalidOperationException) { /* Already exited */ }
            catch (System.ComponentModel.Win32Exception) { /* Exiting */ }
        }
    }

    /// <summary>
    /// Live opt-in Webcam Pose Mirror, Dance-With-Me Practice Mode (4-beat count-in, 0.5x-1.25x tempo, A-B loop),
    /// and Record -> .vrma motion pipeline wired to MiyukiUnityBridge.SetLivePoseOverrideProvider.
    /// </summary>
    public sealed class WebcamPoseMirrorService : ILivePoseOverrideProvider, IDisposable
    {
        public const float VramBurstLeaseEstimatedGb = 1.8f;

        private static readonly (HumanBodyBones left, HumanBodyBones right)[] SagittalSwapPairs =
        {
            // 8 Body limb pairs
            (HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder),
            (HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm),
            (HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm),
            (HumanBodyBones.LeftHand, HumanBodyBones.RightHand),
            (HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg),
            (HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg),
            (HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot),
            (HumanBodyBones.LeftToes, HumanBodyBones.RightToes),
            // 15 Finger pairs (30 finger bones)
            (HumanBodyBones.LeftThumbProximal, HumanBodyBones.RightThumbProximal),
            (HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.RightThumbIntermediate),
            (HumanBodyBones.LeftThumbDistal, HumanBodyBones.RightThumbDistal),
            (HumanBodyBones.LeftIndexProximal, HumanBodyBones.RightIndexProximal),
            (HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.RightIndexIntermediate),
            (HumanBodyBones.LeftIndexDistal, HumanBodyBones.RightIndexDistal),
            (HumanBodyBones.LeftMiddleProximal, HumanBodyBones.RightMiddleProximal),
            (HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.RightMiddleIntermediate),
            (HumanBodyBones.LeftMiddleDistal, HumanBodyBones.RightMiddleDistal),
            (HumanBodyBones.LeftRingProximal, HumanBodyBones.RightRingProximal),
            (HumanBodyBones.LeftRingIntermediate, HumanBodyBones.RightRingIntermediate),
            (HumanBodyBones.LeftRingDistal, HumanBodyBones.RightRingDistal),
            (HumanBodyBones.LeftLittleProximal, HumanBodyBones.RightLittleProximal),
            (HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.RightLittleIntermediate),
            (HumanBodyBones.LeftLittleDistal, HumanBodyBones.RightLittleDistal)
        };

        private static readonly HashSet<HumanBodyBones> SagittalSwappedSet = BuildSagittalSwappedSet();

        private static HashSet<HumanBodyBones> BuildSagittalSwappedSet()
        {
            var set = new HashSet<HumanBodyBones>();
            for (int i = 0; i < SagittalSwapPairs.Length; i++)
            {
                set.Add(SagittalSwapPairs[i].left);
                set.Add(SagittalSwapPairs[i].right);
            }
            return set;
        }

        private readonly MiyukiUnityBridge _bridge;
        private readonly MiyukiDanceController _danceController;
        private readonly IWebcamPoseProvider _provider;
        private readonly bool _ownsProvider;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly IGpuVramBudgetScheduler _vramScheduler;
        private IVramLease _activeVramLease;
        private CancellationTokenSource _vramLeaseCts;

        private readonly WebcamMirrorState _mirrorState = new WebcamMirrorState();
        private readonly DancePracticeState _practiceState = new DancePracticeState();
        private readonly LivePoseFrame _mirroredScratch = new LivePoseFrame();
        private readonly LivePoseFrame _smoothedScratch = new LivePoseFrame();
        private readonly List<HumanBodyBones> _staleBonesScratch = new List<HumanBodyBones>(32);
        private readonly List<string> _staleKeysScratch = new List<string>(52);
        private readonly object _mirrorGate = new object();
        private readonly HashSet<string> _passiveConsumers = new HashSet<string>(StringComparer.Ordinal);
        private bool _isFullMirrorRequested;
        private string _activeProviderDevice = "cuda";
        private bool _passivePreferCpu = true;
        private string _passiveSource = "0";
        private int _passiveFps = 30;
        private int _mirrorSessionSeq;

        private LivePoseFrame _latestRawFrame;
        private bool _hasSmoothedFrame;
        private long _lastSmoothedSourceTimestamp = -1L;
        private float _countInBeatElapsed;
        private float _goBannerRemaining;
        private string _activeRecordNpzPath;
        private Process _activeConversionProc;
        private readonly object _procGate = new object();
        private bool _disposed;

        public WebcamPoseMirrorService(
            MiyukiUnityBridge bridge,
            IWebcamPoseProvider poseProvider = null,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            IGpuVramBudgetScheduler vramScheduler = null)
        {
            _bridge = bridge;
            _danceController = bridge != null ? bridge.DanceController : null;
            _provider = poseProvider ?? new UdpWebcamPoseProvider();
            _ownsProvider = poseProvider == null;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _vramScheduler = vramScheduler;

            _provider.OnPoseFrameReceived += HandleIncomingFrame;
            _bridge?.SetLivePoseOverrideProvider(this);
        }

        public WebcamMirrorState MirrorState => _mirrorState;
        public DancePracticeState PracticeState => _practiceState;
        public bool IsMirrorEnabled => _isFullMirrorRequested && _mirrorState.IsStreaming;
        public bool IsHeadOnlyStreamActive
        {
            get
            {
                lock (_mirrorGate)
                {
                    return !_disposed && _passiveConsumers.Count > 0 && (_provider.IsRunning || _mirrorState.IsStreaming);
                }
            }
        }
        public int PassiveConsumerCount
        {
            get
            {
                lock (_mirrorGate)
                {
                    return _passiveConsumers.Count;
                }
            }
        }
        public int ActiveMirrorSessionSeq
        {
            get
            {
                lock (_mirrorGate)
                {
                    return _mirrorSessionSeq;
                }
            }
        }
        public bool MirrorFlip
        {
            get => _mirrorState.MirrorFlip;
            set
            {
                _mirrorState.MirrorFlip = value;
                _provider.MirrorFlip = value;
                _hasSmoothedFrame = false;
            }
        }
        public bool IsLivePoseOverrideActive
        {
            get
            {
                lock (_mirrorGate)
                {
                    return !_disposed && _isFullMirrorRequested && _mirrorState.IsStreaming && _latestRawFrame != null;
                }
            }
        }

        /// <summary>
        /// Acquires a ref-counted passive/head-only webcam consumer lease (used by F1 Glass-Free 3D
        /// and F2 Quiet Pulse micro-gestures) that streams webcam frames WITHOUT activating
        /// <see cref="IsLivePoseOverrideActive"/> (zero full-body avatar hijack!).
        /// When <paramref name="preferCpuDevice"/> is true, spawns the streamer on CPU (0 MB VRAM).
        /// </summary>
        public bool AcquireHeadOnlyConsumer(
            string consumerId,
            bool preferCpuDevice = true,
            string source = "0",
            int fps = 30)
        {
            if (_disposed || string.IsNullOrWhiteSpace(consumerId)) return false;
            string key = consumerId.Trim();
            bool needStart;
            int clampedFps = Math.Clamp(fps, 10, 60);
            bool mirrorFlip;
            lock (_mirrorGate)
            {
                if (_disposed) return false;
                _passiveConsumers.Add(key);
                _passivePreferCpu = _passivePreferCpu && preferCpuDevice;
                _passiveSource = string.IsNullOrWhiteSpace(source) ? "0" : source;
                _passiveFps = clampedFps;
                needStart = !_provider.IsRunning;
                mirrorFlip = _mirrorState.MirrorFlip;
            }
            if (!needStart) return true;

            string targetDevice = preferCpuDevice ? "cpu" : "cuda";
            bool started = false;
            try
            {
                _provider.MirrorFlip = mirrorFlip;
                if (preferCpuDevice && _provider is IWebcamHeadTrackDeviceProvider devProvider)
                {
                    started = devProvider.StartWithDevice(source, clampedFps, device: "cpu", recordNpzPath: null);
                }
                else
                {
                    started = _provider.Start(source, clampedFps, recordNpzPath: null);
                }
            }
            catch (Exception ex)
            {
                lock (_mirrorGate) { _mirrorState.LastError = ex.Message; }
                started = false;
            }

            bool abortLateStart = false;
            bool cancelled = false;
            lock (_mirrorGate)
            {
                if (_disposed || !_passiveConsumers.Contains(key))
                {
                    cancelled = true;
                    abortLateStart = started && !_isFullMirrorRequested && _passiveConsumers.Count == 0;
                }
                else if (!started)
                {
                    _passiveConsumers.Remove(key);
                    if (string.IsNullOrEmpty(_mirrorState.LastError)) _mirrorState.LastError = _provider.LastError;
                    cancelled = true;
                }
                else
                {
                    _activeProviderDevice = targetDevice;
                    _mirrorState.IsStreaming = true;
                    _mirrorState.Fps = clampedFps;
                }
            }
            if (abortLateStart)
            {
                _provider.Stop();
            }
            return !cancelled;
        }

        public void ReleaseHeadOnlyConsumer(string consumerId)
        {
            if (string.IsNullOrWhiteSpace(consumerId)) return;
            string key = consumerId.Trim();
            bool shouldStopProvider = false;
            lock (_mirrorGate)
            {
                _passiveConsumers.Remove(key);
                if (_passiveConsumers.Count == 0 && !_isFullMirrorRequested)
                {
                    _mirrorState.IsStreaming = false;
                    _latestRawFrame = null;
                    _hasSmoothedFrame = false;
                    _lastSmoothedSourceTimestamp = -1L;
                    _hasCoachSmoothedFrame = false;
                    _lastCoachSmoothedTimestamp = -1L;
                    shouldStopProvider = true;
                }
            }
            if (shouldStopProvider)
            {
                _provider.Stop();
            }
        }

        /// <summary>
        /// Non-destructive RAM-only peek of the latest seated viewer 3D head pose for F1 Desk Window.
        /// Works during both Head-Only Consumer leases and full Webcam Mirror sessions.
        /// </summary>
        public bool TryPeekLatestViewerHead(out ViewerHeadPose pose)
        {
            pose = default;
            if (_disposed) return false;
            LivePoseFrame rawSnapshot;
            lock (_mirrorGate)
            {
                if (!_mirrorState.IsStreaming && !_provider.IsRunning)
                {
                    return false;
                }
                if (_provider.TryDequeueLatestFrame(out LivePoseFrame dequeued) && dequeued != null)
                {
                    _latestRawFrame = dequeued;
                }
                rawSnapshot = _latestRawFrame;
            }
            if (rawSnapshot == null || !rawSnapshot.HasViewerHeadPose) return false;
            pose = new ViewerHeadPose
            {
                X = rawSnapshot.ViewerHeadPosMeters.x,
                Y = rawSnapshot.ViewerHeadPosMeters.y,
                Z = rawSnapshot.ViewerHeadPosMeters.z,
                PitchDeg = rawSnapshot.ViewerHeadEulerDeg.x,
                YawDeg = rawSnapshot.ViewerHeadEulerDeg.y,
                RollDeg = rawSnapshot.ViewerHeadEulerDeg.z,
                Confidence01 = rawSnapshot.ViewerHeadConfidence,
                TimestampMs = rawSnapshot.TimestampMs,
                IsValid = true
            };
            return true;
        }

        public bool StartMirror(string source = "0", int fps = 30, string recordNpzPath = null)
        {
            if (_disposed) return false;
            int clampedFps = Math.Clamp(fps, 10, 60);
            int mySeq;
            lock (_mirrorGate)
            {
                if (_disposed) return false;
                mySeq = ++_mirrorSessionSeq;
            }
            ReleaseVramLeaseSafe();

            CancellationTokenSource leaseCts = null;
            Task<IVramLease> leaseTask = null;
            IVramLease immediateLease = null;
            if (_vramScheduler != null)
            {
                leaseCts = new CancellationTokenSource();
                leaseTask = _vramScheduler.AcquireSlot3BurstAsync(
                    ownerTag: "WebcamMocap2",
                    estimatedGb: VramBurstLeaseEstimatedGb,
                    priority: VramLeasePriority.High,
                    ct: leaseCts.Token);
                if (leaseTask.IsCompletedSuccessfully)
                {
                    immediateLease = leaseTask.Result;
                }
            }

            bool mirrorFlip;
            lock (_mirrorGate)
            {
                if (_disposed || _mirrorSessionSeq != mySeq)
                {
                    SafeExecution.TryBestEffort(() => immediateLease?.Dispose());
                    SafeExecution.TryBestEffort(() => leaseCts?.Cancel());
                    SafeExecution.TryBestEffort(() => leaseCts?.Dispose());
                    return false;
                }
                _vramLeaseCts = leaseCts;
                _activeVramLease = immediateLease;
                _mirrorState.LastError = string.Empty;
                _mirrorState.FramesReceived = 0;
                _mirrorState.ActiveBoneCount = 0;
                _mirrorState.ActiveFingerBoneCount = 0;
                _mirrorState.ActiveArkit52Count = 0;
                _mirrorState.Fps = clampedFps;
                _mirrorState.VramBurstLeaseActive = immediateLease != null;
                mirrorFlip = _mirrorState.MirrorFlip;
                _activeRecordNpzPath = recordNpzPath;
            }
            bool started = false;
            string startExceptionMsg = null;
            try
            {
                _provider.MirrorFlip = mirrorFlip;
                started = _provider.Start(source, clampedFps, recordNpzPath);
            }
            catch (Exception ex)
            {
                startExceptionMsg = ex.Message;
                started = false;
            }
            bool abortedMidStart = false;
            bool hasPassiveConsumers;
            bool restartCpuForPassive = false;
            string passiveSourceSnap = "0";
            int passiveFpsSnap = 30;
            bool mirrorFlipSnap = false;
            string statusMsg;
            lock (_mirrorGate)
            {
                hasPassiveConsumers = !_disposed && _passiveConsumers.Count > 0;
                if (_disposed || _mirrorSessionSeq != mySeq)
                {
                    abortedMidStart = started;
                    _isFullMirrorRequested = false;
                    _mirrorState.IsStreaming = hasPassiveConsumers && !abortedMidStart && _provider.IsRunning;
                    _mirrorState.IsRecording = false;
                    _mirrorState.VramBurstLeaseActive = false;
                    restartCpuForPassive = abortedMidStart && hasPassiveConsumers && _passivePreferCpu;
                    passiveSourceSnap = _passiveSource;
                    passiveFpsSnap = _passiveFps;
                    mirrorFlipSnap = _mirrorState.MirrorFlip;
                    statusMsg = "Webcam mirror cancelled.";
                }
                else
                {
                    _isFullMirrorRequested = started;
                    if (started) _activeProviderDevice = "cuda";
                    _mirrorState.IsStreaming = started || (hasPassiveConsumers && _provider.IsRunning);
                    _mirrorState.IsRecording = started && !string.IsNullOrWhiteSpace(recordNpzPath);
                    _mirrorState.VramBurstLeaseActive = started && _activeVramLease != null;
                    if (!started)
                    {
                        _mirrorState.LastError = !string.IsNullOrEmpty(startExceptionMsg)
                            ? startExceptionMsg
                            : _provider.LastError;
                    }
                    statusMsg = started ? "Webcam mirror live (30-Finger + ARKit-52)." : _mirrorState.LastError;
                }
            }
            if (!started || abortedMidStart)
            {
                ReleaseVramLeaseSafe();
                if (abortedMidStart)
                {
                    if (!hasPassiveConsumers || restartCpuForPassive)
                    {
                        _provider.Stop();
                    }
                    if (restartCpuForPassive)
                    {
                        RestartPassiveProviderSafe(passiveSourceSnap, passiveFpsSnap, mirrorFlipSnap, preferCpu: true);
                    }
                    return false;
                }
            }
            else if (leaseTask != null && immediateLease == null)
            {
                AttachPendingVramLeaseAsync(leaseTask, leaseCts, mySeq).SafeFireAndForget(nameof(AttachPendingVramLeaseAsync));
            }
            _eventBus?.Publish(new CreativeStudioStateChangedEvent(statusMsg));
            return started;
        }

        /// <summary>
        /// Awaits Slot-3 VRAM burst acquisition (including async Slot-2 brain parking on 8 GB profiles)
        /// before starting the webcam pose streamer, guaranteeing deterministic VRAM budget compliance.
        /// </summary>
        public async Task<bool> StartMirrorAsync(
            string source = "0",
            int fps = 30,
            string recordNpzPath = null,
            CancellationToken ct = default)
        {
            if (_disposed) return false;
            int clampedFps = Math.Clamp(fps, 10, 60);
            int mySeq;
            lock (_mirrorGate)
            {
                if (_disposed) return false;
                mySeq = ++_mirrorSessionSeq;
            }
            ReleaseVramLeaseSafe();

            CancellationTokenSource leaseCts = null;
            IVramLease acquiredLease = null;
            if (_vramScheduler != null)
            {
                leaseCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                CancellationToken leaseToken = leaseCts.Token;
                lock (_mirrorGate)
                {
                    if (_disposed || _mirrorSessionSeq != mySeq)
                    {
                        SafeExecution.TryBestEffort(() => leaseCts.Dispose());
                        return false;
                    }
                    _vramLeaseCts = leaseCts;
                }
                try
                {
                    // Resume on caller's SynchronizationContext (Unity main thread) so _provider.Start
                    // (Application.dataPath) and _eventBus.Publish (uGUI/TMP UI updates) never run off-thread.
                    acquiredLease = await _vramScheduler.AcquireSlot3BurstAsync(
                        ownerTag: "WebcamMocap2",
                        estimatedGb: VramBurstLeaseEstimatedGb,
                        priority: VramLeasePriority.High,
                        ct: leaseToken);
                }
                catch (OperationCanceledException)
                {
                    ReleaseVramLeaseIfOwned(leaseCts);
                    return false;
                }
                catch (ObjectDisposedException)
                {
                    ReleaseVramLeaseIfOwned(leaseCts);
                    return false;
                }
            }

            bool mirrorFlip;
            bool leaseAccepted = false;
            try
            {
                lock (_mirrorGate)
                {
                    if (_disposed || _mirrorSessionSeq != mySeq ||
                        (leaseCts != null && !ReferenceEquals(_vramLeaseCts, leaseCts)))
                    {
                        return false;
                    }
                    _activeVramLease = acquiredLease;
                    leaseAccepted = true;
                    _mirrorState.LastError = string.Empty;
                    _mirrorState.FramesReceived = 0;
                    _mirrorState.ActiveBoneCount = 0;
                    _mirrorState.ActiveFingerBoneCount = 0;
                    _mirrorState.ActiveArkit52Count = 0;
                    _mirrorState.Fps = clampedFps;
                    _mirrorState.VramBurstLeaseActive = acquiredLease != null;
                    mirrorFlip = _mirrorState.MirrorFlip;
                    _activeRecordNpzPath = recordNpzPath;
                }
            }
            finally
            {
                if (!leaseAccepted && acquiredLease != null)
                {
                    SafeExecution.TryBestEffort(() => acquiredLease.Dispose());
                }
            }

            bool started = false;
            string startExceptionMsg = null;
            try
            {
                _provider.MirrorFlip = mirrorFlip;
                started = _provider.Start(source, clampedFps, recordNpzPath);
            }
            catch (Exception ex)
            {
                startExceptionMsg = ex.Message;
                started = false;
                ReleaseVramLeaseIfOwned(leaseCts);
            }

            bool abortedMidStart = false;
            bool hasPassiveConsumers;
            bool restartCpuForPassive = false;
            string passiveSourceSnap = "0";
            int passiveFpsSnap = 30;
            bool mirrorFlipSnap = false;
            string statusMsg;
            lock (_mirrorGate)
            {
                hasPassiveConsumers = !_disposed && _passiveConsumers.Count > 0;
                if (_disposed || _mirrorSessionSeq != mySeq)
                {
                    abortedMidStart = started;
                    _isFullMirrorRequested = false;
                    _mirrorState.IsStreaming = hasPassiveConsumers && !abortedMidStart && _provider.IsRunning;
                    _mirrorState.IsRecording = false;
                    _mirrorState.VramBurstLeaseActive = false;
                    restartCpuForPassive = abortedMidStart && hasPassiveConsumers && _passivePreferCpu;
                    passiveSourceSnap = _passiveSource;
                    passiveFpsSnap = _passiveFps;
                    mirrorFlipSnap = _mirrorState.MirrorFlip;
                    statusMsg = "Webcam mirror cancelled.";
                }
                else
                {
                    _isFullMirrorRequested = started;
                    if (started) _activeProviderDevice = "cuda";
                    _mirrorState.IsStreaming = started || (hasPassiveConsumers && _provider.IsRunning);
                    _mirrorState.IsRecording = started && !string.IsNullOrWhiteSpace(recordNpzPath);
                    _mirrorState.VramBurstLeaseActive = started && _activeVramLease != null;
                    if (!started)
                    {
                        _mirrorState.LastError = !string.IsNullOrEmpty(startExceptionMsg)
                            ? startExceptionMsg
                            : _provider.LastError;
                    }
                    statusMsg = started ? "Webcam mirror live (30-Finger + ARKit-52)." : _mirrorState.LastError;
                }
            }
            if (!started || abortedMidStart)
            {
                ReleaseVramLeaseIfOwned(leaseCts);
                if (abortedMidStart)
                {
                    if (!hasPassiveConsumers || restartCpuForPassive)
                    {
                        _provider.Stop();
                    }
                    if (restartCpuForPassive)
                    {
                        RestartPassiveProviderSafe(passiveSourceSnap, passiveFpsSnap, mirrorFlipSnap, preferCpu: true);
                    }
                    return false;
                }
            }
            _eventBus?.Publish(new CreativeStudioStateChangedEvent(statusMsg));
            return started;
        }

        private async Task AttachPendingVramLeaseAsync(Task<IVramLease> leaseTask, CancellationTokenSource ownerCts, int sessionSeq)
        {
            IVramLease acquired = null;
            try
            {
                acquired = await leaseTask;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            bool keepLease = false;
            lock (_mirrorGate)
            {
                if (!_disposed && _mirrorSessionSeq == sessionSeq && _mirrorState.IsStreaming &&
                    ReferenceEquals(_vramLeaseCts, ownerCts))
                {
                    _activeVramLease = acquired;
                    _mirrorState.VramBurstLeaseActive = acquired != null;
                    keepLease = true;
                }
            }
            if (!keepLease && acquired != null)
            {
                SafeExecution.TryBestEffort(() => acquired.Dispose());
            }
        }

        public void StopMirror()
        {
            bool shouldStopProvider;
            bool restartPassiveAfterStop;
            bool restartPassivePreferCpu;
            string passiveSourceSnap;
            int passiveFpsSnap;
            bool mirrorFlipSnap;
            lock (_mirrorGate)
            {
                _mirrorSessionSeq++;
                _isFullMirrorRequested = false;
                bool keepPassive = !_disposed && _passiveConsumers.Count > 0;
                bool wasRecording = _mirrorState.IsRecording || !string.IsNullOrWhiteSpace(_activeRecordNpzPath);
                restartPassiveAfterStop = keepPassive &&
                    (wasRecording ||
                     (_passivePreferCpu &&
                      string.Equals(_activeProviderDevice, "cuda", StringComparison.OrdinalIgnoreCase)));
                restartPassivePreferCpu = _passivePreferCpu;
                passiveSourceSnap = _passiveSource;
                passiveFpsSnap = _passiveFps;
                mirrorFlipSnap = _mirrorState.MirrorFlip;
                _mirrorState.IsStreaming = keepPassive;
                _mirrorState.IsRecording = false;
                _mirrorState.ActiveBoneCount = 0;
                _mirrorState.ActiveFingerBoneCount = 0;
                _mirrorState.ActiveArkit52Count = 0;
                _mirrorState.LeftFootStance = false;
                _mirrorState.RightFootStance = false;
                _mirrorState.VramBurstLeaseActive = false;
                if (!keepPassive)
                {
                    _latestRawFrame = null;
                }
                _hasSmoothedFrame = false;
                _lastSmoothedSourceTimestamp = -1L;
                _hasCoachSmoothedFrame = false;
                _lastCoachSmoothedTimestamp = -1L;
                shouldStopProvider = !keepPassive || restartPassiveAfterStop;
            }
            ReleaseVramLeaseSafe();
            if (shouldStopProvider)
            {
                _provider.Stop();
            }
            if (restartPassiveAfterStop)
            {
                RestartPassiveProviderSafe(passiveSourceSnap, passiveFpsSnap, mirrorFlipSnap, restartPassivePreferCpu);
            }
            _eventBus?.Publish(new CreativeStudioStateChangedEvent("Webcam mirror stopped."));
        }

        private void RestartPassiveProviderSafe(string source, int fps, bool mirrorFlip, bool preferCpu)
        {
            bool restarted = false;
            try
            {
                _provider.MirrorFlip = mirrorFlip;
                if (preferCpu && _provider is IWebcamHeadTrackDeviceProvider devProvider)
                {
                    restarted = devProvider.StartWithDevice(source, fps, device: "cpu", recordNpzPath: null);
                }
                else
                {
                    restarted = _provider.Start(source, fps, recordNpzPath: null);
                }
            }
            catch (Exception ex)
            {
                lock (_mirrorGate) { _mirrorState.LastError = ex.Message; }
                restarted = false;
            }
            bool stopLate = false;
            lock (_mirrorGate)
            {
                if (_disposed || (_passiveConsumers.Count == 0 && !_isFullMirrorRequested))
                {
                    stopLate = restarted;
                    _mirrorState.IsStreaming = false;
                }
                else
                {
                    _activeProviderDevice = restarted ? (preferCpu ? "cpu" : "cuda") : _activeProviderDevice;
                    _mirrorState.IsStreaming = restarted;
                }
            }
            if (stopLate)
            {
                _provider.Stop();
            }
        }

        private void ReleaseVramLeaseIfOwned(CancellationTokenSource expectedCts)
        {
            if (expectedCts == null)
            {
                ReleaseVramLeaseSafe();
                return;
            }
            IVramLease leaseToRelease = null;
            CancellationTokenSource ctsToCancel = null;
            lock (_mirrorGate)
            {
                if (ReferenceEquals(_vramLeaseCts, expectedCts))
                {
                    leaseToRelease = _activeVramLease;
                    _activeVramLease = null;
                    ctsToCancel = _vramLeaseCts;
                    _vramLeaseCts = null;
                    _mirrorState.VramBurstLeaseActive = false;
                }
            }
            if (ctsToCancel != null)
            {
                SafeExecution.TryBestEffort(() => ctsToCancel.Cancel());
                SafeExecution.TryBestEffort(() => ctsToCancel.Dispose());
            }
            if (leaseToRelease != null)
            {
                SafeExecution.TryBestEffort(() => leaseToRelease.Dispose());
            }
        }

        private void ReleaseVramLeaseSafe()
        {
            IVramLease leaseToRelease;
            CancellationTokenSource ctsToCancel;
            lock (_mirrorGate)
            {
                leaseToRelease = _activeVramLease;
                _activeVramLease = null;
                ctsToCancel = _vramLeaseCts;
                _vramLeaseCts = null;
                _mirrorState.VramBurstLeaseActive = false;
            }
            if (ctsToCancel != null)
            {
                SafeExecution.TryBestEffort(() => ctsToCancel.Cancel());
                SafeExecution.TryBestEffort(() => ctsToCancel.Dispose());
            }
            if (leaseToRelease != null)
            {
                SafeExecution.TryBestEffort(() => leaseToRelease.Dispose());
            }
        }

        private readonly LivePoseFrame _coachMirroredScratch = new LivePoseFrame();
        private readonly LivePoseFrame _coachSmoothedScratch = new LivePoseFrame();
        private bool _hasCoachSmoothedFrame;
        private bool _lastCoachMirrorApplied = true;
        private long _lastCoachSmoothedTimestamp = -1L;

        /// <summary>
        /// Non-destructive RAM-only peek of the latest smoothed webcam pose for Roadmap #18 (C7)
        /// Choreography Coach Showdown while Miyuki dances the reference routine (so MiyukiUnityBridge
        /// skips live pose override on Miyuki while the coach still receives fresh webcam frames).
        /// Explicit <paramref name="applyMirror"/> avoids accidental double-mirroring.
        /// </summary>
        public bool TryPeekLatestSmoothedPose(out LivePoseFrame frame, bool applyMirror = true)
        {
            if (_disposed)
            {
                frame = null;
                return false;
            }

            LivePoseFrame rawSnapshot;
            lock (_mirrorGate)
            {
                if (!_mirrorState.IsStreaming)
                {
                    _hasCoachSmoothedFrame = false;
                    frame = null;
                    return false;
                }
                if (_provider.TryDequeueLatestFrame(out LivePoseFrame dequeued) && dequeued != null)
                {
                    _latestRawFrame = dequeued;
                }
                rawSnapshot = _latestRawFrame;
            }

            if (rawSnapshot == null)
            {
                frame = null;
                return false;
            }

            LivePoseFrame target;
            if (applyMirror)
            {
                ApplySagittalMirror(rawSnapshot, _coachMirroredScratch);
                target = _coachMirroredScratch;
            }
            else
            {
                target = rawSnapshot;
            }

            if (!_hasCoachSmoothedFrame || _lastCoachMirrorApplied != applyMirror)
            {
                CopyPoseFrame(target, _coachSmoothedScratch);
                _hasCoachSmoothedFrame = true;
                _lastCoachMirrorApplied = applyMirror;
                _lastCoachSmoothedTimestamp = target.TimestampMs;
            }
            else
            {
                bool sameRawFrame = target.TimestampMs == _lastCoachSmoothedTimestamp && target.TimestampMs != 0L;
                SmoothPoseFrameTowards(_coachSmoothedScratch, target, sameRawFrame ? 0.30f : 0.50f);
                _lastCoachSmoothedTimestamp = target.TimestampMs;
            }

            frame = _coachSmoothedScratch;
            return true;
        }

        /// <summary>
        /// Read-only peek of the latest raw pose frame (30-finger + body) without touching
        /// Choreography Coach's temporal smoothing scratch buffer.
        /// </summary>
        public bool TryPeekLatestRawFrame(out LivePoseFrame frame)
        {
            if (_disposed)
            {
                frame = null;
                return false;
            }
            lock (_mirrorGate)
            {
                if (!_mirrorState.IsStreaming || _provider == null)
                {
                    frame = null;
                    return false;
                }
                if (_provider.TryDequeueLatestFrame(out LivePoseFrame dequeued) && dequeued != null)
                {
                    _latestRawFrame = dequeued;
                }
                frame = _latestRawFrame;
                return frame != null;
            }
        }

        public bool TrySampleLivePose(out LivePoseFrame frame)
        {
            if (_disposed)
            {
                frame = null;
                return false;
            }

            LivePoseFrame rawSnapshot;
            bool mirrorFlip;
            lock (_mirrorGate)
            {
                if (!_isFullMirrorRequested || !_mirrorState.IsStreaming)
                {
                    frame = null;
                    return false;
                }
                if (_provider.TryDequeueLatestFrame(out LivePoseFrame dequeued) && dequeued != null)
                {
                    _latestRawFrame = dequeued;
                }
                rawSnapshot = _latestRawFrame;
                mirrorFlip = _mirrorState.MirrorFlip;
            }

            if (rawSnapshot == null)
            {
                frame = null;
                return false;
            }

            LivePoseFrame target;
            if (mirrorFlip)
            {
                ApplySagittalMirror(rawSnapshot, _mirroredScratch);
                target = _mirroredScratch;
            }
            else
            {
                target = rawSnapshot;
            }

            // Velocity-adaptive One-Euro / SLERP smoothing for silky 60 FPS motion from 30 Hz UDP frames;
            // Frame 1 snaps immediately so initial alignment & deterministic single-frame captures stay exact.
            if (!_hasSmoothedFrame)
            {
                CopyPoseFrame(target, _smoothedScratch);
                _hasSmoothedFrame = true;
                _lastSmoothedSourceTimestamp = target.TimestampMs;
            }
            else
            {
                bool sameRawFrame = target.TimestampMs == _lastSmoothedSourceTimestamp && target.TimestampMs != 0L;
                SmoothPoseFrameTowards(_smoothedScratch, target, sameRawFrame ? 0.28f : 0.45f);
                _lastSmoothedSourceTimestamp = target.TimestampMs;
            }

            frame = _smoothedScratch;
            return true;
        }

        private static void CopyPoseFrame(LivePoseFrame src, LivePoseFrame dst)
        {
            dst.HipsOffset = src.HipsOffset;
            dst.BlinkLeft = src.BlinkLeft;
            dst.BlinkRight = src.BlinkRight;
            dst.Aa = src.Aa;
            dst.Ih = src.Ih;
            dst.Ou = src.Ou;
            dst.Ee = src.Ee;
            dst.Oh = src.Oh;
            dst.Happy = src.Happy;
            dst.Surprised = src.Surprised;
            dst.Relaxed = src.Relaxed;
            dst.TimestampMs = src.TimestampMs;
            dst.SchemaVersion = src.SchemaVersion;
            dst.LeftFootStance = src.LeftFootStance;
            dst.RightFootStance = src.RightFootStance;
            dst.HasViewerHeadPose = src.HasViewerHeadPose;
            dst.ViewerHeadPosMeters = src.ViewerHeadPosMeters;
            dst.ViewerHeadEulerDeg = src.ViewerHeadEulerDeg;
            dst.ViewerHeadConfidence = src.ViewerHeadConfidence;
            dst.BoneLocalRotations.Clear();
            foreach (var kvp in src.BoneLocalRotations)
            {
                dst.BoneLocalRotations[kvp.Key] = ChoreographyCoachEvaluator.SanitizeQuaternion(kvp.Value);
            }
            if (src.ExpressionWeights != null && src.ExpressionWeights.Count > 0)
            {
                dst.ExpressionWeights ??= new Dictionary<string, float>(src.ExpressionWeights.Count, StringComparer.OrdinalIgnoreCase);
                dst.ExpressionWeights.Clear();
                foreach (var kvp in src.ExpressionWeights) dst.ExpressionWeights[kvp.Key] = kvp.Value;
            }
            else if (dst.ExpressionWeights != null)
            {
                dst.ExpressionWeights.Clear();
            }
            if (src.Arkit52Weights != null && src.Arkit52Weights.Count > 0)
            {
                dst.Arkit52Weights ??= new Dictionary<string, float>(52, StringComparer.Ordinal);
                dst.Arkit52Weights.Clear();
                foreach (var kvp in src.Arkit52Weights) dst.Arkit52Weights[kvp.Key] = kvp.Value;
            }
            else if (dst.Arkit52Weights != null)
            {
                dst.Arkit52Weights.Clear();
            }
        }

        private void SmoothPoseFrameTowards(LivePoseFrame cur, LivePoseFrame target, float baseAlpha)
        {
            float hipsSpeed = Vector3.Distance(cur.HipsOffset, target.HipsOffset);
            float posAlpha = Mathf.Clamp(baseAlpha + hipsSpeed * 3.5f, 0.25f, 0.90f);
            cur.HipsOffset = Vector3.Lerp(cur.HipsOffset, target.HipsOffset, posAlpha);

            float exprAlpha = Mathf.Clamp(baseAlpha + 0.15f, 0.35f, 0.85f);
            cur.BlinkLeft = Mathf.Lerp(cur.BlinkLeft, target.BlinkLeft, exprAlpha);
            cur.BlinkRight = Mathf.Lerp(cur.BlinkRight, target.BlinkRight, exprAlpha);
            cur.Aa = Mathf.Lerp(cur.Aa, target.Aa, exprAlpha);
            cur.Ih = Mathf.Lerp(cur.Ih, target.Ih, exprAlpha);
            cur.Ou = Mathf.Lerp(cur.Ou, target.Ou, exprAlpha);
            cur.Ee = Mathf.Lerp(cur.Ee, target.Ee, exprAlpha);
            cur.Oh = Mathf.Lerp(cur.Oh, target.Oh, exprAlpha);
            cur.Happy = Mathf.Lerp(cur.Happy, target.Happy, exprAlpha);
            cur.Surprised = Mathf.Lerp(cur.Surprised, target.Surprised, exprAlpha);
            cur.Relaxed = Mathf.Lerp(cur.Relaxed, target.Relaxed, exprAlpha);
            cur.TimestampMs = target.TimestampMs;
            cur.SchemaVersion = target.SchemaVersion;
            cur.LeftFootStance = target.LeftFootStance;
            cur.RightFootStance = target.RightFootStance;
            cur.HasViewerHeadPose = target.HasViewerHeadPose;
            cur.ViewerHeadPosMeters = Vector3.Lerp(cur.ViewerHeadPosMeters, target.ViewerHeadPosMeters, posAlpha);
            cur.ViewerHeadEulerDeg = Vector3.Lerp(cur.ViewerHeadEulerDeg, target.ViewerHeadEulerDeg, posAlpha);
            cur.ViewerHeadConfidence = target.ViewerHeadConfidence;

            // Always evict stale bones omitted in the latest frame (e.g. left fingers omitted then right fingers omitted)
            _staleBonesScratch.Clear();
            foreach (var kvp in cur.BoneLocalRotations)
            {
                if (!target.BoneLocalRotations.ContainsKey(kvp.Key))
                {
                    _staleBonesScratch.Add(kvp.Key);
                }
            }
            for (int i = 0; i < _staleBonesScratch.Count; i++)
            {
                cur.BoneLocalRotations.Remove(_staleBonesScratch[i]);
            }

            foreach (var kvp in target.BoneLocalRotations)
            {
                Quaternion safeTarget = ChoreographyCoachEvaluator.SanitizeQuaternion(kvp.Value);
                if (cur.BoneLocalRotations.TryGetValue(kvp.Key, out Quaternion prevQ))
                {
                    Quaternion safePrev = ChoreographyCoachEvaluator.SanitizeQuaternion(prevQ);
                    float angleDeg = Quaternion.Angle(safePrev, safeTarget);
                    // One-Euro velocity adaptation: smooth micro-jitter when still, snap quickly on fast swings
                    float rotAlpha = Mathf.Clamp(baseAlpha + (angleDeg / 45f) * 0.45f, 0.25f, 0.92f);
                    cur.BoneLocalRotations[kvp.Key] = Quaternion.Slerp(safePrev, safeTarget, rotAlpha);
                }
                else
                {
                    cur.BoneLocalRotations[kvp.Key] = safeTarget;
                }
            }

            if (target.ExpressionWeights != null && target.ExpressionWeights.Count > 0)
            {
                cur.ExpressionWeights ??= new Dictionary<string, float>(target.ExpressionWeights.Count, StringComparer.OrdinalIgnoreCase);
                _staleKeysScratch.Clear();
                foreach (var kvp in cur.ExpressionWeights)
                {
                    if (!target.ExpressionWeights.ContainsKey(kvp.Key)) _staleKeysScratch.Add(kvp.Key);
                }
                for (int i = 0; i < _staleKeysScratch.Count; i++) cur.ExpressionWeights.Remove(_staleKeysScratch[i]);
                foreach (var kvp in target.ExpressionWeights)
                {
                    float prev = cur.ExpressionWeights.TryGetValue(kvp.Key, out float oldVal) ? oldVal : kvp.Value;
                    cur.ExpressionWeights[kvp.Key] = Mathf.Lerp(prev, kvp.Value, exprAlpha);
                }
            }
            else if (cur.ExpressionWeights != null)
            {
                cur.ExpressionWeights.Clear();
            }

            if (target.Arkit52Weights != null && target.Arkit52Weights.Count > 0)
            {
                cur.Arkit52Weights ??= new Dictionary<string, float>(52, StringComparer.Ordinal);
                _staleKeysScratch.Clear();
                foreach (var kvp in cur.Arkit52Weights)
                {
                    if (!target.Arkit52Weights.ContainsKey(kvp.Key)) _staleKeysScratch.Add(kvp.Key);
                }
                for (int i = 0; i < _staleKeysScratch.Count; i++) cur.Arkit52Weights.Remove(_staleKeysScratch[i]);
                foreach (var kvp in target.Arkit52Weights)
                {
                    float prev = cur.Arkit52Weights.TryGetValue(kvp.Key, out float oldVal) ? oldVal : kvp.Value;
                    cur.Arkit52Weights[kvp.Key] = Mathf.Lerp(prev, kvp.Value, exprAlpha);
                }
            }
            else if (cur.Arkit52Weights != null)
            {
                cur.Arkit52Weights.Clear();
            }
        }

        public static void ApplySagittalMirror(LivePoseFrame src, LivePoseFrame dst)
        {
            if (src == null || dst == null) return;

            dst.HipsOffset = new Vector3(-src.HipsOffset.x, src.HipsOffset.y, src.HipsOffset.z);
            dst.BlinkLeft = src.BlinkRight;
            dst.BlinkRight = src.BlinkLeft;
            dst.Aa = src.Aa;
            dst.Ih = src.Ih;
            dst.Ou = src.Ou;
            dst.Ee = src.Ee;
            dst.Oh = src.Oh;
            dst.Happy = src.Happy;
            dst.Surprised = src.Surprised;
            dst.Relaxed = src.Relaxed;
            dst.TimestampMs = src.TimestampMs;
            dst.SchemaVersion = src.SchemaVersion;
            dst.LeftFootStance = src.RightFootStance;
            dst.RightFootStance = src.LeftFootStance;
            dst.HasViewerHeadPose = src.HasViewerHeadPose;
            dst.ViewerHeadPosMeters = src.ViewerHeadPosMeters;
            dst.ViewerHeadEulerDeg = src.ViewerHeadEulerDeg;
            dst.ViewerHeadConfidence = src.ViewerHeadConfidence;

            dst.BoneLocalRotations.Clear();
            for (int i = 0; i < SagittalSwapPairs.Length; i++)
            {
                var (left, right) = SagittalSwapPairs[i];
                if (src.BoneLocalRotations.TryGetValue(right, out Quaternion rq))
                {
                    dst.BoneLocalRotations[left] = MirrorSagittalQuaternion(rq);
                }
                if (src.BoneLocalRotations.TryGetValue(left, out Quaternion lq))
                {
                    dst.BoneLocalRotations[right] = MirrorSagittalQuaternion(lq);
                }
            }

            foreach (var kvp in src.BoneLocalRotations)
            {
                if (!SagittalSwappedSet.Contains(kvp.Key))
                {
                    dst.BoneLocalRotations[kvp.Key] = MirrorSagittalQuaternion(kvp.Value);
                }
            }

            if (src.ExpressionWeights != null && src.ExpressionWeights.Count > 0)
            {
                dst.ExpressionWeights ??= new Dictionary<string, float>(src.ExpressionWeights.Count, StringComparer.OrdinalIgnoreCase);
                dst.ExpressionWeights.Clear();
                foreach (var kvp in src.ExpressionWeights)
                {
                    string key = kvp.Key;
                    if (string.Equals(key, "blinkLeft", StringComparison.OrdinalIgnoreCase)) key = "blinkRight";
                    else if (string.Equals(key, "blinkRight", StringComparison.OrdinalIgnoreCase)) key = "blinkLeft";
                    else if (Arkit52BlendShapeRemapper.TryGetMirroredArkit52Key(key, out string mirroredKey)) key = mirroredKey;
                    dst.ExpressionWeights[key] = kvp.Value;
                }
            }
            else if (dst.ExpressionWeights != null)
            {
                dst.ExpressionWeights.Clear();
            }

            if (src.Arkit52Weights != null && src.Arkit52Weights.Count > 0)
            {
                dst.Arkit52Weights ??= new Dictionary<string, float>(52, StringComparer.Ordinal);
                dst.Arkit52Weights.Clear();
                foreach (var kvp in src.Arkit52Weights)
                {
                    string key = Arkit52BlendShapeRemapper.TryGetMirroredArkit52Key(kvp.Key, out string mirrored)
                        ? mirrored
                        : kvp.Key;
                    dst.Arkit52Weights[key] = kvp.Value;
                }
            }
            else if (dst.Arkit52Weights != null)
            {
                dst.Arkit52Weights.Clear();
            }
        }

        public static Quaternion MirrorSagittalQuaternion(Quaternion q)
        {
            return new Quaternion(q.x, -q.y, -q.z, q.w);
        }

        public void StartPractice(
            string routineId = null,
            float tempoScale = 1.0f,
            float? loopStartSec = null,
            float? loopEndSec = null)
        {
            if (_disposed) return;
            _practiceState.IsActive = true;
            _practiceState.IsCountIn = true;
            _practiceState.CountInBeatRemaining = 4;
            _practiceState.CountInLabel = "4";
            _practiceState.TempoScale = Mathf.Clamp(tempoScale, 0.5f, 1.25f);
            _practiceState.RoutineId = routineId ?? (_danceController != null ? _danceController.ActiveRoutineId : string.Empty);

            if (loopStartSec.HasValue && loopEndSec.HasValue && loopEndSec.Value > loopStartSec.Value + 0.05f)
            {
                _practiceState.LoopStartSec = Mathf.Max(0f, loopStartSec.Value);
                _practiceState.LoopEndSec = loopEndSec.Value;
                _practiceState.HasAbLoop = true;
                _practiceState.CurrentTimeSec = _practiceState.LoopStartSec;
            }
            else
            {
                _practiceState.HasAbLoop = false;
                _practiceState.LoopStartSec = 0f;
                _practiceState.LoopEndSec = 0f;
                _practiceState.CurrentTimeSec = 0f;
            }

            _countInBeatElapsed = 0f;
            _goBannerRemaining = 0f;

            if (_danceController != null)
            {
                // Preserve active external .vrma/.vmd/.choreo.json routines unless a specific built-in routineId is requested
                bool isExplicitBuiltIn = !string.IsNullOrWhiteSpace(routineId) && MiyukiDanceController.IsBuiltInRoutineId(routineId);
                if (isExplicitBuiltIn)
                {
                    _danceController.SelectBuiltInRoutine(routineId, autoPlayMusic: false);
                }
                if (!_danceController.IsDanceActive)
                {
                    _danceController.EnterDanceMode(isExplicitBuiltIn ? routineId : null, autoPlayMusic: false);
                }
                _practiceState.RoutineId = _danceController.ActiveRoutineId;
                _danceController.SetExternalTimeDrive(true, _practiceState.CurrentTimeSec);
                if (!Application.isPlaying)
                {
                    _danceController.EvaluateDanceFrameAtTime(_practiceState.CurrentTimeSec);
                }
            }
            _eventBus?.Publish(new CreativeStudioStateChangedEvent("Practice count-in: 4"));
        }

        public void SetPracticeTempo(float tempoScale)
        {
            _practiceState.TempoScale = Mathf.Clamp(tempoScale, 0.5f, 1.25f);
        }

        public void SetAbLoop(float startSec, float endSec)
        {
            float s = Mathf.Max(0f, startSec);
            float e = Mathf.Max(s + 0.1f, endSec);
            _practiceState.LoopStartSec = s;
            _practiceState.LoopEndSec = e;
            _practiceState.HasAbLoop = true;
            if (_practiceState.CurrentTimeSec < s || _practiceState.CurrentTimeSec > e)
            {
                _practiceState.CurrentTimeSec = s;
            }
        }

        public void ClearAbLoop()
        {
            _practiceState.HasAbLoop = false;
            _practiceState.LoopStartSec = 0f;
            _practiceState.LoopEndSec = 0f;
        }

        public void StopPractice()
        {
            _practiceState.IsActive = false;
            _practiceState.IsCountIn = false;
            _practiceState.CountInBeatRemaining = 0;
            _practiceState.CountInLabel = string.Empty;
            _goBannerRemaining = 0f;
            _danceController?.SetExternalTimeDrive(false);
        }

        public void Tick(float dt)
        {
            if (_disposed) return;

            lock (_mirrorGate)
            {
                if (_mirrorState.IsStreaming && _provider.TryDequeueLatestFrame(out LivePoseFrame dequeued) && dequeued != null)
                {
                    _latestRawFrame = dequeued;
                }
            }

            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            if (!_practiceState.IsActive) return;

            float bpm = _danceController != null ? _danceController.EffectiveBpm : 120f;
            float beatSec = 60f / Mathf.Max(30f, bpm * _practiceState.TempoScale);

            if (_practiceState.IsCountIn)
            {
                _countInBeatElapsed += safeDt;
                while (_countInBeatElapsed >= beatSec && _practiceState.CountInBeatRemaining > 0)
                {
                    _countInBeatElapsed -= beatSec;
                    _practiceState.CountInBeatRemaining--;
                    if (_practiceState.CountInBeatRemaining > 0)
                    {
                        _practiceState.CountInLabel = _practiceState.CountInBeatRemaining.ToString(CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        _practiceState.IsCountIn = false;
                        _practiceState.CountInLabel = "GO!";
                        _goBannerRemaining = 0.85f;
                        _practiceState.CurrentTimeSec = _practiceState.HasAbLoop ? _practiceState.LoopStartSec : 0f;
                        _danceController?.SetExternalTimeDrive(true, _practiceState.CurrentTimeSec);
                        _danceController?.SeekBoundAudioSeconds(_practiceState.CurrentTimeSec);
                        if (!Application.isPlaying)
                        {
                            _danceController?.EvaluateDanceFrameAtTime(_practiceState.CurrentTimeSec);
                        }
                        break;
                    }
                }
                _danceController?.SetExternalTimeDrive(true, _practiceState.CurrentTimeSec);
                return;
            }

            if (_goBannerRemaining > 0f)
            {
                _goBannerRemaining = Mathf.Max(0f, _goBannerRemaining - safeDt);
                if (_goBannerRemaining <= 0f)
                {
                    _practiceState.CountInLabel = string.Empty;
                }
            }

            _practiceState.CurrentTimeSec += safeDt * _practiceState.TempoScale;
            if (_practiceState.HasAbLoop && _practiceState.CurrentTimeSec >= _practiceState.LoopEndSec)
            {
                float loopLen = Mathf.Max(0.1f, _practiceState.LoopEndSec - _practiceState.LoopStartSec);
                _practiceState.CurrentTimeSec = _practiceState.LoopStartSec + ((_practiceState.CurrentTimeSec - _practiceState.LoopStartSec) % loopLen);
                _danceController?.NotifyExternalLoopWrap(_practiceState.CurrentTimeSec);
            }
            _danceController?.SetExternalTimeDrive(true, _practiceState.CurrentTimeSec);
            // In PlayMode, MiyukiUnityBridge.LateUpdate evaluates StepDancePose once per frame (avoid duplicate pass);
            // keep direct evaluation in EditMode for deterministic headless tests.
            if (!Application.isPlaying)
            {
                _danceController?.EvaluateDanceFrameAtTime(_practiceState.CurrentTimeSec);
            }
        }

        public bool StartRecording(string source = "0", int fps = 30)
        {
            string rawNpz = Path.Combine(Path.GetTempPath(), $"miyuki_webcam_raw_{Guid.NewGuid():N}.npz");
            return StartMirror(source, fps, rawNpz);
        }

        public async Task<string> StopRecordingAndConvertToVrmaAsync(
            string outputVrmaName = null,
            CancellationToken ct = default)
        {
            string rawNpz = _activeRecordNpzPath;
            StopMirror();
            _activeRecordNpzPath = null;

            if (string.IsNullOrWhiteSpace(rawNpz) || !File.Exists(rawNpz))
            {
                _mirrorState.LastError = "No recorded webcam pose NPZ found.";
                return null;
            }

            string pythonExe = PyAvMvVideoEncoder.FindMocapPythonExecutable();
            string solveScript = UdpWebcamPoseProvider.FindMocapScriptPath("clean_and_solve_motion.py");
            string blenderScript = UdpWebcamPoseProvider.FindMocapScriptPath("blender_retarget_to_vrma.py");
            string blenderExe = AI.MixamoFbxImportService.FindBlenderExecutable();
            string vrmPath = AI.MixamoFbxImportService.FindDefaultVrmPath();

            if (string.IsNullOrEmpty(pythonExe) || string.IsNullOrEmpty(solveScript) ||
                string.IsNullOrEmpty(blenderScript) || string.IsNullOrEmpty(blenderExe) || string.IsNullOrEmpty(vrmPath))
            {
                _mirrorState.LastError = "Missing mocap solver or Blender 5.3 toolchain.";
                SafeExecution.TryBestEffort(() => File.Delete(rawNpz));
                return null;
            }

            string dancesDir = _danceController != null
                ? _danceController.GetDancesFolderPath()
                : Path.Combine(Path.GetTempPath(), "MiyukiDances");
            Directory.CreateDirectory(dancesDir);

            string safeBase = string.IsNullOrWhiteSpace(outputVrmaName)
                ? $"webcam_take_{_clock.UtcNowMs}"
                : Path.GetFileNameWithoutExtension(outputVrmaName);
            string solvedNpz = Path.Combine(Path.GetTempPath(), $"miyuki_webcam_solved_{Guid.NewGuid():N}.npz");
            string outVrma = Path.Combine(dancesDir, safeBase + ".vrma");

            try
            {
                bool solved = await RunExternalToolAsync(pythonExe, new[]
                {
                    solveScript, "--input", rawNpz, "--output", solvedNpz, "--backend", "rtmw3d", "--smooth", "dance"
                }, ct);
                if (!solved || !File.Exists(solvedNpz))
                {
                    _mirrorState.LastError = "Motion solver failed.";
                    return null;
                }

                bool retargeted = await RunExternalToolAsync(blenderExe, new[]
                {
                    "--background", "--python-exit-code", "1", "--python", blenderScript, "--",
                    "--input", solvedNpz, "--output", outVrma, "--vrm", vrmPath
                }, ct);
                if (!retargeted || !File.Exists(outVrma))
                {
                    _mirrorState.LastError = "Blender VRMA retarget failed.";
                    return null;
                }

                _mirrorState.LastRecordedVrmaPath = outVrma;
                if (_danceController != null)
                {
                    await _danceController.LoadExternalDanceFileAsync(outVrma, enterDanceIfInactive: true, externalToken: ct);
                }
                return outVrma;
            }
            finally
            {
                SafeExecution.TryBestEffort(() => File.Delete(rawNpz));
                SafeExecution.TryBestEffort(() => File.Delete(solvedNpz));
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            lock (_mirrorGate)
            {
                _passiveConsumers.Clear();
                _isFullMirrorRequested = false;
            }
            _provider.OnPoseFrameReceived -= HandleIncomingFrame;
            StopPractice();
            StopMirror();
            lock (_procGate)
            {
                if (_activeConversionProc != null)
                {
                    try { if (!_activeConversionProc.HasExited) _activeConversionProc.Kill(); }
                    catch (ObjectDisposedException) { /* Already disposed */ }
                    catch (InvalidOperationException) { /* Already exited */ }
                    catch (System.ComponentModel.Win32Exception) { /* Exiting */ }
                    _activeConversionProc = null;
                }
            }
            _bridge?.SetLivePoseOverrideProvider(null);
            if (_ownsProvider) _provider.Dispose();
        }

        private void HandleIncomingFrame(LivePoseFrame frame)
        {
            if (frame == null || _disposed) return;
            lock (_mirrorGate)
            {
                _latestRawFrame = frame;
                _mirrorState.FramesReceived++;
                _mirrorState.LastFrameTimestampMs = frame.TimestampMs > 0 ? frame.TimestampMs : _clock.UtcNowMs;
                _mirrorState.ActiveBoneCount = frame.BoneLocalRotations != null ? frame.BoneLocalRotations.Count : 0;
                _mirrorState.ActiveFingerBoneCount = frame.FingerBoneCount;
                _mirrorState.ActiveArkit52Count = frame.Arkit52Weights != null ? frame.Arkit52Weights.Count : 0;
                _mirrorState.LeftFootStance = frame.LeftFootStance;
                _mirrorState.RightFootStance = frame.RightFootStance;
            }
        }

        /// <summary>
        /// Parses and validates an offline 2-person duet manifest produced by `video_to_vrma.py --duet`.
        /// Enforces safe path validation (rejecting directory traversal) and returns clean Dancer A/B paths.
        /// </summary>
        public static bool TryLoadDuetManifest(string manifestJsonPath, out DuetStageManifest manifest, out string error)
        {
            manifest = null;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(manifestJsonPath) || manifestJsonPath.Contains("..", StringComparison.Ordinal))
            {
                error = "Invalid duet manifest path.";
                return false;
            }
            if (!File.Exists(manifestJsonPath))
            {
                error = "Duet manifest file not found.";
                return false;
            }
            try
            {
                string raw = File.ReadAllText(manifestJsonPath, Encoding.UTF8);
                if (raw.Length > 128 * 1024 ||
                    !MiniJson.TryDeserialize(raw, out object rootObj, out _, allowNonFiniteLiterals: false) ||
                    rootObj is not Dictionary<string, object> root)
                {
                    error = "Malformed duet manifest JSON.";
                    return false;
                }
                if (!root.TryGetValue("dancers", out object dancersObj) || dancersObj is not List<object> dancersList || dancersList.Count < 2)
                {
                    error = "Duet manifest must list at least 2 dancers.";
                    return false;
                }

                string manifestDir = Path.GetFullPath(Path.GetDirectoryName(Path.GetFullPath(manifestJsonPath)) ?? string.Empty);
                string scopedDirPrefix = manifestDir.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                    ? manifestDir
                    : manifestDir + Path.DirectorySeparatorChar;

                bool TryResolveScopedAsset(string candidate, string[] allowedExts, out string safeFullPath)
                {
                    safeFullPath = string.Empty;
                    if (string.IsNullOrWhiteSpace(candidate)) return false;
                    string raw = candidate.Trim();
                    if (raw.Contains("..", StringComparison.Ordinal) ||
                        raw.StartsWith("\\\\", StringComparison.Ordinal) ||
                        raw.StartsWith("//", StringComparison.Ordinal))
                    {
                        return false;
                    }
                    string full;
                    try
                    {
                        full = Path.IsPathRooted(raw) ? Path.GetFullPath(raw) : Path.GetFullPath(Path.Combine(manifestDir, raw));
                    }
                    catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
                    {
                        return false;
                    }
                    if (Uri.TryCreate(full, UriKind.Absolute, out Uri parsedUri) && parsedUri.IsUnc) return false;
                    if (!full.StartsWith(scopedDirPrefix, StringComparison.OrdinalIgnoreCase)) return false;
                    string ext = Path.GetExtension(full);
                    bool extOk = false;
                    for (int e = 0; e < allowedExts.Length; e++)
                    {
                        if (string.Equals(ext, allowedExts[e], StringComparison.OrdinalIgnoreCase)) { extOk = true; break; }
                    }
                    if (!extOk || !File.Exists(full)) return false;
                    safeFullPath = full;
                    return true;
                }

                string[] vrmaExts = { ".vrma" };
                string[] audioExts = { ".wav", ".mp3", ".ogg" };
                string ResolveSafeVrma(Dictionary<string, object> entry)
                {
                    string p = entry.TryGetValue("vrmaPath", out object po) && po is string ps ? ps.Trim() : string.Empty;
                    string fn = entry.TryGetValue("fileName", out object fo) && fo is string fs ? fs.Trim() : string.Empty;
                    if (TryResolveScopedAsset(p, vrmaExts, out string resolvedAbs)) return resolvedAbs;
                    if (!string.IsNullOrEmpty(fn) && !fn.Contains("..", StringComparison.Ordinal) &&
                        !fn.Contains('/', StringComparison.Ordinal) && !fn.Contains('\\', StringComparison.Ordinal) &&
                        TryResolveScopedAsset(fn, vrmaExts, out string resolvedRel))
                    {
                        return resolvedRel;
                    }
                    return string.Empty;
                }

                string pathA = dancersList[0] is Dictionary<string, object> dA ? ResolveSafeVrma(dA) : string.Empty;
                string pathB = dancersList[1] is Dictionary<string, object> dB ? ResolveSafeVrma(dB) : string.Empty;
                if (string.IsNullOrEmpty(pathA) || string.IsNullOrEmpty(pathB))
                {
                    error = "Duet manifest references missing or out-of-scope .vrma files.";
                    return false;
                }

                string audioPath = string.Empty;
                if (root.TryGetValue("pairedAudio", out object ao) && ao is string asStr)
                {
                    TryResolveScopedAsset(asStr, audioExts, out audioPath);
                }
                float minSep = root.TryGetValue("minSeparationMeters", out object so) && so is double sd && sd >= 0.35
                    ? (float)sd : 0.55f;
                float bpm = root.TryGetValue("bpm", out object bo) && bo is double bd && bd >= 40.0 && bd <= 240.0
                    ? (float)bd : 120f;

                manifest = new DuetStageManifest
                {
                    SchemaVersion = root.TryGetValue("schemaVersion", out object sv) && sv is long svl ? (int)svl : 2,
                    Title = root.TryGetValue("title", out object to) && to is string ts ? ts.Trim() : Path.GetFileNameWithoutExtension(manifestJsonPath),
                    Formation = "Duo",
                    SyncPattern = root.TryGetValue("syncPattern", out object sp) && sp is string sps ? sps.Trim() : "Unison",
                    MinSeparationMeters = minSep,
                    Bpm = bpm,
                    PairedAudioPath = audioPath,
                    DancerAVrmaPath = pathA,
                    DancerBVrmaPath = pathB
                };
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                error = ex.Message;
                return false;
            }
        }

        private async Task<bool> RunExternalToolAsync(string exePath, IReadOnlyList<string> args, CancellationToken ct)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            for (int i = 0; i < args.Count; i++) psi.ArgumentList.Add(args[i]);

            Process proc = null;
            try
            {
                proc = Process.Start(psi);
                if (proc == null) return false;
                bool disposeImmediately = false;
                lock (_procGate)
                {
                    if (_disposed)
                    {
                        disposeImmediately = true;
                    }
                    else
                    {
                        _activeConversionProc = proc;
                    }
                }
                if (disposeImmediately)
                {
                    try { if (!proc.HasExited) proc.Kill(); }
                    catch (InvalidOperationException) { /* Exited */ }
                    catch (System.ComponentModel.Win32Exception) { /* Exiting */ }
                    return false;
                }
                Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
                Task<string> errTask = proc.StandardError.ReadToEndAsync();
                while (!proc.HasExited)
                {
                    if (ct.IsCancellationRequested || _disposed)
                    {
                        try { if (!proc.HasExited) proc.Kill(); }
                        catch (InvalidOperationException) { /* Exited */ }
                        catch (System.ComponentModel.Win32Exception) { /* Exiting */ }
                        return false;
                    }
                    await Task.Delay(30, ct);
                }
                await Task.WhenAll(outTask, errTask);
                return proc.ExitCode == 0;
            }
            catch (OperationCanceledException)
            {
                if (proc != null)
                {
                    try { if (!proc.HasExited) proc.Kill(); }
                    catch (ObjectDisposedException) { /* Disposed */ }
                    catch (InvalidOperationException) { /* Exited */ }
                    catch (System.ComponentModel.Win32Exception) { /* Exiting */ }
                }
                return false;
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                return false;
            }
            finally
            {
                lock (_procGate)
                {
                    if (ReferenceEquals(_activeConversionProc, proc)) _activeConversionProc = null;
                }
                proc?.Dispose();
            }
        }
    }
}
