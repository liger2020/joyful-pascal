using System;
using System.Globalization;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Creative;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Coordinates Roadmap #21 (F1) Head-Tracked 3D Desk Window &amp; Optional Light-Field Parallax.
    /// Strict privacy &amp; comfort invariants:
    ///  - Opt-in (disabled by default); zero webcam frames or head-pose telemetry ever written to disk.
    ///  - Acquires a ref-counted Head-Only Consumer Lease on WebcamPoseMirrorService (never hijacks full-body
    ///    animations, prefers --device cpu on tight 6/8 GB VRAM profiles for 0 MB VRAM cost).
    ///  - Hard-yields on DND, application pause, Overlay mode, ASMR, Dance, External Camera, or Studio Baseline.
    /// </summary>
    public sealed class DeskWindow3DService : IDisposable
    {
        public const string WebcamHeadOnlyConsumerId = "DeskWindow3D";
        private const float HeadSmoothingRate = 12f;

        private readonly IDeskWindow3DStorage _storage;
        private readonly MiyukiUnityBridge _bridge;
        private readonly IWindowNativeAdapter _windowAdapter;
        private readonly IWin32StereoDisplayProbe _displayProbe;
        private readonly WebcamPoseMirrorService _webcamService;
        private readonly IGpuVramBudgetScheduler _vramScheduler;
        private readonly ISystemClock _clock;
        private readonly Func<bool> _isDndProbe;

        private DeskWindow3DPreferences _prefs;
        private StereoDisplayCapability _displayCapability;
        private DeskWindow3DEffectiveState _currentState;

        private ViewerHeadPose _latestRawHead;
        private ViewerHeadPose _smoothedHead;
        private bool _hasSmoothedHead;
        private bool _holdsWebcamHeadLease;
        private int _webcamAcquireFailureCount;
        private long _nextWebcamAcquireAttemptMs;
        private bool _isHostPaused;
        private bool _disposed;

        public event Action<DeskWindow3DEffectiveState> OnStateChanged;

        public DeskWindow3DEffectiveState CurrentState => _currentState;
        public StereoDisplayCapability DisplayCapability => _displayCapability;
        public bool HoldsWebcamHeadLease => _holdsWebcamHeadLease;

        public DeskWindow3DService(
            IDeskWindow3DStorage storage,
            MiyukiUnityBridge bridge,
            IWindowNativeAdapter windowAdapter = null,
            IWin32StereoDisplayProbe displayProbe = null,
            WebcamPoseMirrorService webcamService = null,
            IGpuVramBudgetScheduler vramScheduler = null,
            ISystemClock clock = null,
            Func<bool> isDndProbe = null)
        {
            _storage = storage;
            _bridge = bridge;
            _windowAdapter = windowAdapter;
            _displayProbe = displayProbe ?? (windowAdapter as IWin32StereoDisplayProbe);
            _webcamService = webcamService;
            _vramScheduler = vramScheduler;
            _clock = clock ?? new SystemClock();
            _isDndProbe = isDndProbe;

            _prefs = DeskWindow3DPreferences.Sanitize(_storage?.LoadDeskWindow3DPreferences());
            _displayCapability = ResolveDisplayCapability();
            _latestRawHead = ViewerHeadPose.Neutral(_clock.UtcNowMs);
            _smoothedHead = _latestRawHead;

            if (_windowAdapter != null)
            {
                _windowAdapter.OnDisplayChanged += HandleDisplayChanged;
            }

            RecomputeAndApply(0f, forcePublish: true);
        }

        public DeskWindow3DPreferences GetPreferencesSnapshot() => _prefs.Clone();

        public void SetEnabled(bool enabled)
        {
            if (_disposed) return;
            _prefs.enabled = enabled;
            if (enabled && _prefs.ModeEnum == DeskWindow3DMode.Off)
            {
                _prefs.ModeEnum = DeskWindow3DMode.OffAxis2DWindow;
            }
            if (!enabled)
            {
                ReleaseWebcamLeaseAndPurgeRam();
            }
            else
            {
                ResetWebcamAcquireBackoff();
            }
            PersistPreferences();
            RecomputeAndApply(0f, forcePublish: true);
        }

        public void SetMode(DeskWindow3DMode mode)
        {
            if (_disposed) return;
            DeskWindow3DMode safe = DeskWindow3DSolver.SanitizeMode(mode);
            _prefs.ModeEnum = safe;
            if (safe == DeskWindow3DMode.Off)
            {
                _prefs.enabled = false;
                ReleaseWebcamLeaseAndPurgeRam();
            }
            PersistPreferences();
            RecomputeAndApply(0f, forcePublish: true);
        }

        public void CycleMode()
        {
            if (_disposed) return;
            DeskWindow3DMode next = _prefs.ModeEnum switch
            {
                DeskWindow3DMode.OffAxis2DWindow => DeskWindow3DMode.SideBySideStereo,
                DeskWindow3DMode.SideBySideStereo => DeskWindow3DMode.AnaglyphPreview,
                DeskWindow3DMode.AnaglyphPreview => DeskWindow3DMode.AutoLightField,
                _ => DeskWindow3DMode.OffAxis2DWindow
            };
            _prefs.ModeEnum = next;
            PersistPreferences();
            RecomputeAndApply(0f, forcePublish: true);
        }

        public void SetInputSource(DeskWindowInputSource source)
        {
            if (_disposed) return;
            DeskWindowInputSource safe = DeskWindow3DSolver.SanitizeInputSource(source);
            if (safe == DeskWindowInputSource.PhoneTiltGyro)
            {
                // Desktop uses Mouse Fallback or Webcam Head-Track
                safe = DeskWindowInputSource.MouseSubtleFallback;
            }
            _prefs.InputSourceEnum = safe;
            if (safe != DeskWindowInputSource.WebcamHeadTrack)
            {
                ReleaseWebcamLeaseAndPurgeRam();
            }
            else
            {
                ResetWebcamAcquireBackoff();
            }
            PersistPreferences();
            RecomputeAndApply(0f, forcePublish: true);
        }

        public void CycleInputSource()
        {
            if (_disposed) return;
            DeskWindowInputSource next = _prefs.InputSourceEnum == DeskWindowInputSource.MouseSubtleFallback
                ? DeskWindowInputSource.WebcamHeadTrack
                : DeskWindowInputSource.MouseSubtleFallback;
            SetInputSource(next);
        }

        public void SetDepthStrength(float strength01)
        {
            if (_disposed) return;
            _prefs.depthStrength01 = DeskWindow3DSolver.SanitizeDepthStrength(strength01);
            PersistPreferences();
            RecomputeAndApply(0f, forcePublish: true);
        }

        public void SetComfortIpdMm(float ipdMm)
        {
            if (_disposed) return;
            _prefs.comfortIpdMm = DeskWindow3DSolver.SanitizeComfortIpdMm(ipdMm);
            PersistPreferences();
            RecomputeAndApply(0f, forcePublish: true);
        }

        public void RecenterNeutral()
        {
            if (_disposed) return;
            if (_prefs.InputSourceEnum == DeskWindowInputSource.WebcamHeadTrack && _latestRawHead.IsValid)
            {
                _prefs.neutralHeadX = DeskWindow3DSolver.SanitizeFinite(_latestRawHead.X, -DeskWindow3DSolver.MaxHeadOffsetXMeters, DeskWindow3DSolver.MaxHeadOffsetXMeters, 0f);
                _prefs.neutralHeadY = DeskWindow3DSolver.SanitizeFinite(_latestRawHead.Y, -DeskWindow3DSolver.MaxHeadOffsetYMeters, DeskWindow3DSolver.MaxHeadOffsetYMeters, 0f);
                _prefs.neutralHeadZ = DeskWindow3DSolver.SanitizeFinite(_latestRawHead.Z, DeskWindow3DSolver.MinEyeDistanceMeters, DeskWindow3DSolver.MaxEyeDistanceMeters, DeskWindow3DSolver.DefaultNominalDistanceMeters);
            }
            else
            {
                _prefs.neutralHeadX = 0f;
                _prefs.neutralHeadY = 0f;
                _prefs.neutralHeadZ = DeskWindow3DSolver.DefaultNominalDistanceMeters;
                _latestRawHead = ViewerHeadPose.Neutral(_clock.UtcNowMs);
            }
            _smoothedHead = ViewerHeadPose.Neutral(_clock.UtcNowMs);
            _hasSmoothedHead = true;
            PersistPreferences();
            RecomputeAndApply(0f, forcePublish: true, pollLiveInput: false);
        }

        /// <summary>
        /// Injects an explicit ephemeral RAM-only viewer head pose (used by deterministic tests and visual QA).
        /// </summary>
        public void InjectViewerHeadPose(in ViewerHeadPose pose, bool snapImmediate = true)
        {
            if (_disposed) return;
            _latestRawHead = pose;
            if (snapImmediate)
            {
                _hasSmoothedHead = false;
            }
            RecomputeAndApply(0f, forcePublish: true, pollLiveInput: false);
        }

        public void RefreshDisplayCapability()
        {
            if (_disposed) return;
            _displayCapability = ResolveDisplayCapability();
            RecomputeAndApply(0f, forcePublish: true);
        }

        private StereoDisplayCapability ResolveDisplayCapability()
        {
            if (_displayProbe == null) return StereoDisplayCapability.StandardDesktopDefault();
            Win32DisplayStereoInfo info = _displayProbe.ProbeActiveDisplayStereoInfo();
            StereoDisplayCapability cap = StereoDisplayCapability.StandardDesktopDefault();
            cap.DisplayName = info.DisplayName;
            if (info.IsLightField)
            {
                cap.DisplayKind = StereoDisplayKind.AutostereoscopicLightField;
                cap.SupportsNativeStereo = true;
                cap.RecommendedMode = DeskWindow3DMode.SideBySideStereo;
            }
            else if (info.IsSideBySide3D)
            {
                cap.DisplayKind = StereoDisplayKind.SideBySide3D;
                cap.SupportsNativeStereo = true;
                cap.RecommendedMode = DeskWindow3DMode.SideBySideStereo;
            }
            return cap;
        }

        public void OnHostPaused()
        {
            if (_disposed) return;
            _isHostPaused = true;
            ReleaseWebcamLeaseAndPurgeRam();
            RecomputeAndApply(0f, forcePublish: true);
        }

        public void OnHostResumed()
        {
            if (_disposed) return;
            _isHostPaused = false;
            ResetWebcamAcquireBackoff();
            RecomputeAndApply(0f, forcePublish: true);
        }

        public void Tick(float dt)
        {
            if (_disposed) return;
            RecomputeAndApply(Mathf.Clamp(dt, 0f, 0.1f), forcePublish: false);
        }

        public string BuildGlassBoxStatusLine()
        {
            if (!_prefs.enabled)
            {
                return $"Display: {_displayCapability.DisplayName} • Off (RAM-only)";
            }
            if (_currentState.IsYielded)
            {
                return $"Yielded ({_currentState.YieldReason}) • {_displayCapability.DisplayName}";
            }
            string modeLabel = _currentState.EffectiveMode switch
            {
                DeskWindow3DMode.SideBySideStereo => "SBS Stereo",
                DeskWindow3DMode.AnaglyphPreview => "Anaglyph",
                _ => "2D Off-Axis"
            };
            string srcLabel = _prefs.InputSourceEnum == DeskWindowInputSource.WebcamHeadTrack
                ? (_holdsWebcamHeadLease ? "Webcam Head (0-VRAM)" : "Webcam Fallback")
                : "Mouse Fallback";
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} • {1} • IPD {2:0}mm • {3}",
                modeLabel,
                srcLabel,
                _prefs.comfortIpdMm,
                _displayCapability.DisplayName);
        }

        private void HandleDisplayChanged()
        {
            RefreshDisplayCapability();
        }

        private bool ShouldPreferCpuWebcamDevice()
        {
            if (!_prefs.useCpuWebcamOnTightVram) return false;
            if (_vramScheduler == null) return true;
            VramProfileKind kind = _vramScheduler.ActiveProfile != null
                ? _vramScheduler.ActiveProfile.ProfileKind
                : VramProfileKind.Laptop8Gb;
            return kind == VramProfileKind.Longevity6Gb || kind == VramProfileKind.Laptop8Gb;
        }

        private void RecomputeAndApply(float dt, bool forcePublish, bool pollLiveInput = true)
        {
            DeskWindow3DMode effectiveMode = _prefs.enabled
                ? DeskWindow3DSolver.ResolveEffectiveMode(_prefs.ModeEnum, in _displayCapability)
                : DeskWindow3DMode.Off;

            bool isDnd = _isDndProbe != null && _isDndProbe();
            bool isBridgeYielded = _bridge != null &&
                (_bridge.IsAsmrHeadRestActive ||
                 (_bridge.CameraDirector != null &&
                  (_bridge.CameraDirector.CurrentView == CameraViewAngle.DeskHeadRestAsmr ||
                   _bridge.CameraDirector.IsOverlayFraming ||
                   _bridge.CameraDirector.HasExternalCameraOverride ||
                   _bridge.CameraDirector.IsDanceMode ||
                   _bridge.CameraDirector.HasGroupDanceOverride)) ||
                 (_bridge.DanceController != null && _bridge.DanceController.IsDanceActive) ||
                 (_bridge.EnvironmentDirector != null && _bridge.EnvironmentDirector.IsStudioBaselineModeLocked));

            bool canRun = _prefs.enabled && effectiveMode != DeskWindow3DMode.Off && !_isHostPaused && !isDnd && !isBridgeYielded;

            if (!canRun)
            {
                if (_holdsWebcamHeadLease)
                {
                    ReleaseWebcamLeaseAndPurgeRam();
                }

                string reason = !_prefs.enabled ? "Disabled"
                    : _isHostPaused ? "Paused"
                    : isDnd ? "FullscreenDnd"
                    : isBridgeYielded ? "PriorityModeYield"
                    : "Disabled";

                bool stateChanged = _currentState.IsActive || !_currentState.IsYielded ||
                    !string.Equals(_currentState.YieldReason, reason, StringComparison.Ordinal);

                _currentState = new DeskWindow3DEffectiveState
                {
                    IsActive = false,
                    RequestedMode = _prefs.ModeEnum,
                    EffectiveMode = DeskWindow3DMode.Off,
                    InputSource = _prefs.InputSourceEnum,
                    FilteredHeadPose = ViewerHeadPose.Neutral(_clock.UtcNowMs),
                    DepthStrength01 = _prefs.depthStrength01,
                    ComfortIpdMeters = _prefs.comfortIpdMm * 0.001f,
                    LateralScale01 = 1f,
                    IsYielded = true,
                    YieldReason = reason,
                    DisplayCapability = _displayCapability
                };

                if (_bridge != null)
                {
                    _bridge.ClearDeskWindow3D();
                }
                if (forcePublish || stateChanged)
                {
                    OnStateChanged?.Invoke(_currentState);
                }
                return;
            }

            // Active path: acquire/release webcam head-only consumer cleanly with bounded exponential backoff
            if (_prefs.InputSourceEnum == DeskWindowInputSource.WebcamHeadTrack)
            {
                if (_holdsWebcamHeadLease && _webcamService != null && !_webcamService.IsHeadOnlyStreamActive)
                {
                    _holdsWebcamHeadLease = false;
                    _webcamService.ReleaseHeadOnlyConsumer(WebcamHeadOnlyConsumerId);
                    RecordWebcamAcquireFailure();
                }

                long nowMs = _clock.UtcNowMs;
                if (!_holdsWebcamHeadLease && _webcamService != null && nowMs >= _nextWebcamAcquireAttemptMs)
                {
                    _holdsWebcamHeadLease = _webcamService.AcquireHeadOnlyConsumer(
                        WebcamHeadOnlyConsumerId,
                        preferCpuDevice: ShouldPreferCpuWebcamDevice());
                    if (_holdsWebcamHeadLease)
                    {
                        ResetWebcamAcquireBackoff();
                    }
                    else
                    {
                        RecordWebcamAcquireFailure();
                    }
                }
                if (pollLiveInput && _holdsWebcamHeadLease && _webcamService != null &&
                    _webcamService.TryPeekLatestViewerHead(out ViewerHeadPose webcamPose))
                {
                    _latestRawHead = webcamPose;
                }
            }
            else
            {
                if (_holdsWebcamHeadLease)
                {
                    ReleaseWebcamLeaseAndPurgeRam();
                }
                if (pollLiveInput &&
                    _windowAdapter != null &&
                    _windowAdapter.IsWindowVisible() &&
                    _windowAdapter.TryGetCursorClientPoint(out int cx, out int cy, out int cw, out int ch) &&
                    cw > 0 && ch > 0 && cx >= 0 && cy >= 0 && cx <= cw && cy <= ch)
                {
                    float normX = ((cx / (float)cw) * 2f) - 1f;
                    float normY = 1f - ((cy / (float)ch) * 2f);
                    _latestRawHead = DeskWindow3DSolver.SolveMouseFallbackHeadPose(normX, normY, _clock.UtcNowMs);
                }
            }

            float lateralScale = (_bridge != null && _bridge.IsHoloChalkBoardVisible)
                ? DeskWindow3DSolver.HoloChalkParallaxScale
                : 1f;

            // Pass lateralScale01 = 1f here so MiyukiDeskWindowProjectionController is the single place
            // applying HoloChalkParallaxScale (avoiding 0.25x double-attenuation).
            ViewerHeadPose target = DeskWindow3DSolver.SanitizeHeadPose(
                in _latestRawHead,
                _prefs.neutralHeadX,
                _prefs.neutralHeadY,
                _prefs.neutralHeadZ,
                _prefs.depthStrength01,
                lateralScale01: 1f);

            if (!_hasSmoothedHead || dt <= 1e-5f)
            {
                _smoothedHead = target;
                _hasSmoothedHead = true;
            }
            else
            {
                float alpha = 1f - Mathf.Exp(-HeadSmoothingRate * dt);
                _smoothedHead = new ViewerHeadPose
                {
                    X = Mathf.Lerp(_smoothedHead.X, target.X, alpha),
                    Y = Mathf.Lerp(_smoothedHead.Y, target.Y, alpha),
                    Z = Mathf.Lerp(_smoothedHead.Z, target.Z, alpha),
                    YawDeg = Mathf.Lerp(_smoothedHead.YawDeg, target.YawDeg, alpha),
                    PitchDeg = Mathf.Lerp(_smoothedHead.PitchDeg, target.PitchDeg, alpha),
                    RollDeg = Mathf.Lerp(_smoothedHead.RollDeg, target.RollDeg, alpha),
                    Confidence01 = target.Confidence01,
                    TimestampMs = target.TimestampMs,
                    IsValid = true
                };
            }

            bool becameActive = !_currentState.IsActive || _currentState.IsYielded ||
                _currentState.EffectiveMode != effectiveMode;

            _currentState = new DeskWindow3DEffectiveState
            {
                IsActive = true,
                RequestedMode = _prefs.ModeEnum,
                EffectiveMode = effectiveMode,
                InputSource = _prefs.InputSourceEnum,
                FilteredHeadPose = _smoothedHead,
                DepthStrength01 = _prefs.depthStrength01,
                ComfortIpdMeters = _prefs.comfortIpdMm * 0.001f,
                LateralScale01 = lateralScale,
                IsYielded = false,
                YieldReason = string.Empty,
                DisplayCapability = _displayCapability
            };

            if (_bridge != null)
            {
                _bridge.ApplyDeskWindow3D(in _currentState);
            }

            if (forcePublish || becameActive)
            {
                OnStateChanged?.Invoke(_currentState);
            }
        }

        private void ResetWebcamAcquireBackoff()
        {
            _webcamAcquireFailureCount = 0;
            _nextWebcamAcquireAttemptMs = 0L;
        }

        private void RecordWebcamAcquireFailure()
        {
            _webcamAcquireFailureCount = Math.Min(_webcamAcquireFailureCount + 1, 4);
            long delayMs = Math.Min(30000L, 5000L * (1L << (_webcamAcquireFailureCount - 1)));
            _nextWebcamAcquireAttemptMs = _clock.UtcNowMs + delayMs;
        }

        private void ReleaseWebcamLeaseAndPurgeRam()
        {
            if (_holdsWebcamHeadLease)
            {
                _holdsWebcamHeadLease = false;
                _webcamService?.ReleaseHeadOnlyConsumer(WebcamHeadOnlyConsumerId);
            }
            _latestRawHead = ViewerHeadPose.Neutral(_clock.UtcNowMs);
            _smoothedHead = _latestRawHead;
            _hasSmoothedHead = false;
        }

        private void PersistPreferences()
        {
            _storage?.SaveDeskWindow3DPreferences(_prefs.Clone());
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_windowAdapter != null)
            {
                _windowAdapter.OnDisplayChanged -= HandleDisplayChanged;
            }
            ReleaseWebcamLeaseAndPurgeRam();
            if (_bridge != null)
            {
                _bridge.ClearDeskWindow3D();
            }
        }
    }
}
