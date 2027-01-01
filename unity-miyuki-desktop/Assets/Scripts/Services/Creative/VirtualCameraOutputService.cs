using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.Rendering;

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
                _spoutPrimaryFlippedRt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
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
                _spoutCloseupFlippedRt = new RenderTexture(CloseupWidth, CloseupHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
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
