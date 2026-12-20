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
    public sealed class UdpWebcamPoseProvider : IWebcamPoseProvider
    {
        public const int MaxUdpPacketBytes = 16 * 1024;
        public const string SessionTokenEnvVar = "MIYUKI_WEBCAM_TOKEN";

        private readonly object _frameGate = new object();
        private UdpClient _udp;
        private Process _process;
        private CancellationTokenSource _cts;
        private Task _recvTask;
        private LivePoseFrame _latestFrame;
        private bool _hasNewFrame;
        private bool _isRunning;
        private bool _disposed;
        private string _sessionToken = string.Empty;
        private int _boundPort;

        public bool IsRunning => _isRunning;
        public bool MirrorFlip { get; set; }
        public string LastError { get; private set; } = string.Empty;
        public string SessionToken => _sessionToken;
        public int BoundPort => _boundPort;
        public event Action<LivePoseFrame> OnPoseFrameReceived;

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
                _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                _boundPort = ((IPEndPoint)_udp.Client.LocalEndPoint).Port;
                _sessionToken = !string.IsNullOrWhiteSpace(explicitSessionToken)
                    ? explicitSessionToken.Trim()
                    : GenerateSessionTokenHex();
                _cts = new CancellationTokenSource();
                _isRunning = true;
                LastError = string.Empty;
                string tokenSnapshot = _sessionToken;
                _recvTask = Task.Run(() => ReceiveLoopAsync(_udp, tokenSnapshot, _cts.Token), _cts.Token);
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
            Stop();
            if (_disposed) return false;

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

            try
            {
                _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                int port = ((IPEndPoint)_udp.Client.LocalEndPoint).Port;
                _boundPort = port;
                _sessionToken = GenerateSessionTokenHex();

                var psi = new ProcessStartInfo
                {
                    FileName = pythonExe,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                // Pass per-session secret strictly via child environment variable (never CLI argv).
                psi.Environment[SessionTokenEnvVar] = _sessionToken;
                psi.ArgumentList.Add(scriptPath);
                psi.ArgumentList.Add("--source");
                psi.ArgumentList.Add(string.IsNullOrWhiteSpace(source) ? "0" : source.Trim());
                psi.ArgumentList.Add("--udp-host");
                psi.ArgumentList.Add("127.0.0.1");
                psi.ArgumentList.Add("--udp-port");
                psi.ArgumentList.Add(port.ToString(CultureInfo.InvariantCulture));
                psi.ArgumentList.Add("--fps");
                psi.ArgumentList.Add(Math.Clamp(fps, 10, 60).ToString(CultureInfo.InvariantCulture));
                if (!string.IsNullOrWhiteSpace(recordNpzPath))
                {
                    string dir = Path.GetDirectoryName(recordNpzPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    psi.ArgumentList.Add("--record-npz");
                    psi.ArgumentList.Add(Path.GetFullPath(recordNpzPath));
                }

                _process = Process.Start(psi);
                if (_process == null)
                {
                    LastError = "Failed to launch webcam pose streamer process.";
                    Stop();
                    return false;
                }
                _process.OutputDataReceived += (_, __) => { };
                _process.ErrorDataReceived += (_, evt) =>
                {
                    if (!string.IsNullOrWhiteSpace(evt.Data)) LastError = evt.Data.Trim();
                };
                _process.BeginOutputReadLine();
                _process.BeginErrorReadLine();

                _cts = new CancellationTokenSource();
                _isRunning = true;
                LastError = string.Empty;
                string tokenSnapshot = _sessionToken;
                _recvTask = Task.Run(() => ReceiveLoopAsync(_udp, tokenSnapshot, _cts.Token), _cts.Token);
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
            _isRunning = false;
            _boundPort = 0;
            _sessionToken = string.Empty;
            if (_cts != null)
            {
                try { _cts.Cancel(); }
                catch (ObjectDisposedException) { /* Already disposed */ }
                _cts.Dispose();
                _cts = null;
            }
            if (_udp != null)
            {
                SafeExecution.TryBestEffort(() => _udp.Close());
                _udp.Dispose();
                _udp = null;
            }
            if (_process != null)
            {
                KillSafe(_process);
                _process.Dispose();
                _process = null;
            }
            lock (_frameGate)
            {
                _latestFrame = null;
                _hasNewFrame = false;
            }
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
            if (root.TryGetValue("hipsOffset", out object hipsObj) && hipsObj is List<object> hipsList && hipsList.Count >= 3)
            {
                f.HipsOffset = new Vector3(ToFloat(hipsList[0]), ToFloat(hipsList[1]), ToFloat(hipsList[2]));
            }
            if (root.TryGetValue("bones", out object bonesObj) && bonesObj is Dictionary<string, object> bonesMap)
            {
                foreach (var kvp in bonesMap)
                {
                    if (kvp.Value is not List<object> qList || qList.Count < 4) continue;
                    if (!Enum.TryParse(kvp.Key, ignoreCase: true, out HumanBodyBones boneId)) continue;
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
                f.Oh = ReadExpr(exprMap, "oh");
            }
            frame = f;
            return true;
        }

        public static string FindMocapScriptPath(string scriptFileName)
        {
            string[] roots = { Application.dataPath, Directory.GetCurrentDirectory(), AppDomain.CurrentDomain.BaseDirectory };
            for (int r = 0; r < roots.Length; r++)
            {
                if (string.IsNullOrEmpty(roots[r])) continue;
                var dir = new DirectoryInfo(roots[r]);
                for (int d = 0; d < 6 && dir != null; d++)
                {
                    string candidate = Path.Combine(dir.FullName, "tools", "mocap", scriptFileName);
                    if (File.Exists(candidate)) return Path.GetFullPath(candidate);
                    dir = dir.Parent;
                }
            }
            return null;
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
        private static readonly (HumanBodyBones left, HumanBodyBones right)[] SagittalSwapPairs =
        {
            (HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder),
            (HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm),
            (HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm),
            (HumanBodyBones.LeftHand, HumanBodyBones.RightHand),
            (HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg),
            (HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg),
            (HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot),
            (HumanBodyBones.LeftToes, HumanBodyBones.RightToes)
        };

        private static readonly HashSet<HumanBodyBones> SagittalSwappedSet = new HashSet<HumanBodyBones>
        {
            HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm,
            HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm,
            HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
            HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
            HumanBodyBones.LeftToes, HumanBodyBones.RightToes
        };

        private readonly MiyukiUnityBridge _bridge;
        private readonly MiyukiDanceController _danceController;
        private readonly IWebcamPoseProvider _provider;
        private readonly bool _ownsProvider;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;

        private readonly WebcamMirrorState _mirrorState = new WebcamMirrorState();
        private readonly DancePracticeState _practiceState = new DancePracticeState();
        private readonly LivePoseFrame _mirroredScratch = new LivePoseFrame();
        private readonly LivePoseFrame _smoothedScratch = new LivePoseFrame();
        private readonly object _mirrorGate = new object();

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
            ISystemClock clock = null)
        {
            _bridge = bridge;
            _danceController = bridge != null ? bridge.DanceController : null;
            _provider = poseProvider ?? new UdpWebcamPoseProvider();
            _ownsProvider = poseProvider == null;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();

            _provider.OnPoseFrameReceived += HandleIncomingFrame;
            _bridge?.SetLivePoseOverrideProvider(this);
        }

        public WebcamMirrorState MirrorState => _mirrorState;
        public DancePracticeState PracticeState => _practiceState;
        public bool IsMirrorEnabled => _mirrorState.IsStreaming;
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
                    return !_disposed && _mirrorState.IsStreaming && _latestRawFrame != null;
                }
            }
        }

        public bool StartMirror(string source = "0", int fps = 30, string recordNpzPath = null)
        {
            if (_disposed) return false;
            int clampedFps = Math.Clamp(fps, 10, 60);
            bool mirrorFlip;
            lock (_mirrorGate)
            {
                _mirrorState.LastError = string.Empty;
                _mirrorState.FramesReceived = 0;
                _mirrorState.Fps = clampedFps;
                mirrorFlip = _mirrorState.MirrorFlip;
                _activeRecordNpzPath = recordNpzPath;
            }
            _provider.MirrorFlip = mirrorFlip;

            bool started = _provider.Start(source, clampedFps, recordNpzPath);
            string statusMsg;
            lock (_mirrorGate)
            {
                _mirrorState.IsStreaming = started;
                _mirrorState.IsRecording = started && !string.IsNullOrWhiteSpace(recordNpzPath);
                if (!started)
                {
                    _mirrorState.LastError = _provider.LastError;
                }
                statusMsg = started ? "Webcam mirror live." : _mirrorState.LastError;
            }
            _eventBus?.Publish(new CreativeStudioStateChangedEvent(statusMsg));
            return started;
        }

        public void StopMirror()
        {
            lock (_mirrorGate)
            {
                _mirrorState.IsStreaming = false;
                _mirrorState.IsRecording = false;
                _latestRawFrame = null;
                _hasSmoothedFrame = false;
                _lastSmoothedSourceTimestamp = -1L;
            }
            _provider.Stop();
            _eventBus?.Publish(new CreativeStudioStateChangedEvent("Webcam mirror stopped."));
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
                if (!_mirrorState.IsStreaming)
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
            dst.BoneLocalRotations.Clear();
            foreach (var kvp in src.BoneLocalRotations) dst.BoneLocalRotations[kvp.Key] = kvp.Value;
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
        }

        private static void SmoothPoseFrameTowards(LivePoseFrame cur, LivePoseFrame target, float baseAlpha)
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

            foreach (var kvp in target.BoneLocalRotations)
            {
                if (cur.BoneLocalRotations.TryGetValue(kvp.Key, out Quaternion prevQ))
                {
                    float angleDeg = Quaternion.Angle(prevQ, kvp.Value);
                    // One-Euro velocity adaptation: smooth micro-jitter when still, snap quickly on fast swings
                    float rotAlpha = Mathf.Clamp(baseAlpha + (angleDeg / 45f) * 0.45f, 0.25f, 0.92f);
                    cur.BoneLocalRotations[kvp.Key] = Quaternion.Slerp(prevQ, kvp.Value, rotAlpha);
                }
                else
                {
                    cur.BoneLocalRotations[kvp.Key] = kvp.Value;
                }
            }

            if (target.ExpressionWeights != null && target.ExpressionWeights.Count > 0)
            {
                cur.ExpressionWeights ??= new Dictionary<string, float>(target.ExpressionWeights.Count, StringComparer.OrdinalIgnoreCase);
                foreach (var kvp in target.ExpressionWeights)
                {
                    float prev = cur.ExpressionWeights.TryGetValue(kvp.Key, out float oldVal) ? oldVal : kvp.Value;
                    cur.ExpressionWeights[kvp.Key] = Mathf.Lerp(prev, kvp.Value, exprAlpha);
                }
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
                    dst.ExpressionWeights[key] = kvp.Value;
                }
            }
            else if (dst.ExpressionWeights != null)
            {
                dst.ExpressionWeights.Clear();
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
