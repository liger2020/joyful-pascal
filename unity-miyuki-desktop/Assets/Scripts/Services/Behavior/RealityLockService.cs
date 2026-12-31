using System;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Feature #16 (C5) Digital Twin Reality Lock runtime orchestrator (+ Wave 3.1 Chameleon Light
    /// &amp; Whisper-to-Room Acoustics). Strictly RAM-only scalar telemetry, cel-safe &lt;= +/-18% tint,
    /// Studio Baseline bypass, Option 1 ASMR intimate acoustics clamp, and optional RFC-1918 HTTPS
    /// Ambient Hearth sync.
    /// </summary>
    public sealed class RealityLockService : IDisposable
    {
        public const float DefaultMonitorSampleIntervalSec = 1.5f;
        public const long LanScalarStaleTimeoutMs = 45_000L;

        private readonly IRealityLockStorage _storage;
        private readonly MiyukiUnityBridge _bridge;
        private readonly DesktopVoiceManager _voiceManager;
        private readonly IAmbientScreenColorProbe _ambientProbe;
        private readonly LocalAmbientHearthClient _ambientHearth;
        private readonly Func<FlowGuardianPreferences> _hearthConfigProvider;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly Func<bool> _isAsmrProbe;
        private readonly Func<bool> _isDndProbe;

        private readonly object _gate = new object();

        private RealityLockPreferences _prefs;
        private RealityLockScalarSample? _latestMonitorSample;
        private RealityLockScalarSample? _latestLanSample;
        private RealityLockScalarSample? _pendingLanSample;
        private RealityLockEffectiveState _effectiveState = RealityLockEffectiveState.Inactive;
        private float _monitorSampleAccumSec;
        private bool _lastAsmrState;
        private GaussianSplatAsset _lastObservedSplat;
        private bool _lastSplatActive;
        private string _lastHearthStatus = "Hearth Off";
        private bool _disposed;

        public event Action<RealityLockEffectiveState> OnStateChanged;

        public RealityLockEffectiveState CurrentState
        {
            get { lock (_gate) return _effectiveState; }
        }

        public string LastHearthStatus
        {
            get { lock (_gate) return _lastHearthStatus; }
        }

        public bool HasEphemeralExternalSample
        {
            get { lock (_gate) return _latestMonitorSample.HasValue || _latestLanSample.HasValue || _pendingLanSample.HasValue; }
        }

        public RealityLockService(
            IRealityLockStorage storage,
            MiyukiUnityBridge bridge,
            DesktopVoiceManager voiceManager = null,
            IAmbientScreenColorProbe ambientProbe = null,
            LocalAmbientHearthClient ambientHearth = null,
            Func<FlowGuardianPreferences> hearthConfigProvider = null,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            Func<bool> isAsmrProbe = null,
            Func<bool> isDndProbe = null)
        {
            _storage = storage;
            _bridge = bridge;
            _voiceManager = voiceManager;
            _ambientProbe = ambientProbe;
            _ambientHearth = ambientHearth;
            _hearthConfigProvider = hearthConfigProvider;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _isAsmrProbe = isAsmrProbe;
            _isDndProbe = isDndProbe;

            _prefs = _storage != null ? _storage.LoadRealityLockPreferences() : new RealityLockPreferences();
            _prefs.Sanitize();

            ReevaluateAndApply(forceNotify: false);
        }

        public RealityLockPreferences GetPreferencesSnapshot()
        {
            lock (_gate) return _prefs.Clone();
        }

        public void SetMasterEnabled(bool enabled)
        {
            if (_disposed) return;
            lock (_gate)
            {
                if (_prefs.masterEnabled == enabled) return;
                _prefs.masterEnabled = enabled;
                _prefs.updatedAtUtcMs = _clock.UtcNowMs;
                if (!enabled)
                {
                    PurgeEphemeralRamLocked();
                }
            }
            SavePrefsSafe();
            ReevaluateAndApply(forceNotify: true);
        }

        public void SetLightSource(ChameleonLightSource source)
        {
            if (_disposed) return;
            lock (_gate)
            {
                _prefs.chameleonLightSource = RealityLockSolver.ToSourceString(source);
                _prefs.updatedAtUtcMs = _clock.UtcNowMs;
                if (source == ChameleonLightSource.Off)
                {
                    PurgeEphemeralRamLocked();
                }
            }
            SavePrefsSafe();
            ReevaluateAndApply(forceNotify: true);
        }

        public void CycleLightSource()
        {
            ChameleonLightSource cur = RealityLockSolver.ParseLightSource(GetPreferencesSnapshot().chameleonLightSource);
            ChameleonLightSource next = cur switch
            {
                ChameleonLightSource.SplatRoomDerived => ChameleonLightSource.MonitorBorderAmbient,
                ChameleonLightSource.MonitorBorderAmbient => ChameleonLightSource.AndroidLightSensorLan,
                ChameleonLightSource.AndroidLightSensorLan => ChameleonLightSource.ManualKelvin,
                ChameleonLightSource.ManualKelvin => ChameleonLightSource.Off,
                _ => ChameleonLightSource.SplatRoomDerived
            };
            SetLightSource(next);
        }

        public void SetChameleonStrength(float strength01)
        {
            if (_disposed) return;
            lock (_gate)
            {
                _prefs.chameleonStrength01 = RealityLockSolver.SafeClamp(strength01, 0f, 1f, 0.75f);
                _prefs.updatedAtUtcMs = _clock.UtcNowMs;
            }
            SavePrefsSafe();
            ReevaluateAndApply(forceNotify: true);
        }

        public void SetManualKelvin(float kelvin)
        {
            if (_disposed) return;
            lock (_gate)
            {
                _prefs.manualKelvin = RealityLockSolver.SafeClamp(kelvin, RealityLockSolver.MinKelvin, RealityLockSolver.MaxKelvin, 5200f);
                _prefs.updatedAtUtcMs = _clock.UtcNowMs;
            }
            SavePrefsSafe();
            ReevaluateAndApply(forceNotify: true);
        }

        public void SetAcousticPreset(RoomAcousticPreset preset)
        {
            if (_disposed) return;
            lock (_gate)
            {
                _prefs.acousticsPreset = RealityLockSolver.ToAcousticPresetString(preset);
                _prefs.updatedAtUtcMs = _clock.UtcNowMs;
            }
            SavePrefsSafe();
            ReevaluateAndApply(forceNotify: true);
        }

        public void CycleAcousticPreset()
        {
            RoomAcousticPreset cur = RealityLockSolver.ParseAcousticPreset(GetPreferencesSnapshot().acousticsPreset);
            RoomAcousticPreset next = cur switch
            {
                RoomAcousticPreset.SplatAutoDerived => RoomAcousticPreset.IntimateDesk,
                RoomAcousticPreset.IntimateDesk => RoomAcousticPreset.CozyBedroom,
                RoomAcousticPreset.CozyBedroom => RoomAcousticPreset.CafeLounge,
                RoomAcousticPreset.CafeLounge => RoomAcousticPreset.OpenHall,
                RoomAcousticPreset.OpenHall => RoomAcousticPreset.Off,
                _ => RoomAcousticPreset.SplatAutoDerived
            };
            SetAcousticPreset(next);
        }

        public void SetAcousticsWetScale(float wetScale01)
        {
            if (_disposed) return;
            lock (_gate)
            {
                _prefs.acousticsWetScale01 = RealityLockSolver.SafeClamp(wetScale01, 0f, 1f, 0.65f);
                _prefs.updatedAtUtcMs = _clock.UtcNowMs;
            }
            SavePrefsSafe();
            ReevaluateAndApply(forceNotify: true);
        }

        public void SetLanScalarSyncEnabled(bool enabled)
        {
            if (_disposed) return;
            lock (_gate)
            {
                _prefs.lanScalarSyncEnabled = enabled;
                _prefs.updatedAtUtcMs = _clock.UtcNowMs;
                if (!enabled)
                {
                    _latestLanSample = null;
                    _pendingLanSample = null;
                }
            }
            SavePrefsSafe();
            ReevaluateAndApply(forceNotify: true);
        }

        public void SetAmbientHearthSyncEnabled(bool enabled)
        {
            if (_disposed) return;
            lock (_gate)
            {
                _prefs.ambientHearthSyncEnabled = enabled;
                _prefs.updatedAtUtcMs = _clock.UtcNowMs;
            }
            SavePrefsSafe();
            ReevaluateAndApply(forceNotify: true);
        }

        /// <summary>
        /// Thread-safe ingestion entry point called by LanContinuousMeshSyncService background socket worker.
        /// Validates strict scalar-only bounds and enqueues onto main thread without touching Unity APIs off-thread.
        /// </summary>
        public string ReceiveEphemeralLanScalarJson(string peerId, string rawJson)
        {
            if (_disposed) return "{\"accepted\":false,\"error\":\"Service disposed.\"}";
            bool allowLan;
            lock (_gate)
            {
                allowLan = _prefs.masterEnabled && _prefs.lanScalarSyncEnabled;
            }
            if (!allowLan)
            {
                return "{\"accepted\":false,\"error\":\"Reality Lock LAN scalar sync is disabled.\"}";
            }

            if (!RealityLockSolver.TryParseScalarWireJson(rawJson, out RealityLockScalarSample sample, out string err))
            {
                string safeErr = (err ?? "Invalid payload")
                    .Replace("\\", "/")
                    .Replace("\"", "'")
                    .Replace("\r", " ")
                    .Replace("\n", " ");
                return $"{{\"accepted\":false,\"error\":\"{safeErr}\"}}";
            }

            lock (_gate)
            {
                _pendingLanSample = new RealityLockScalarSample(
                    sample.LuxNormalized01,
                    sample.RawTintR,
                    sample.RawTintG,
                    sample.RawTintB,
                    sample.Kelvin,
                    sample.RoomVolumeM3,
                    ChameleonLightSource.AndroidLightSensorLan,
                    _clock.UtcNowMs);
            }

            // Return current Desktop scalar snapshot (still strictly scalars only)
            RealityLockEffectiveState snap = CurrentState;
            return RealityLockSolver.BuildScalarWireJson(in snap, _clock.UtcNowMs);
        }

        public string ExportCurrentScalarJson()
        {
            RealityLockEffectiveState snap = CurrentState;
            return RealityLockSolver.BuildScalarWireJson(in snap, _clock.UtcNowMs);
        }

        public void OnHostPaused()
        {
            if (_disposed) return;
            lock (_gate)
            {
                PurgeEphemeralRamLocked();
            }
            _monitorSampleAccumSec = 0f;
            ReevaluateAndApply(forceNotify: true);
        }

        public void Tick(float deltaTime)
        {
            if (_disposed) return;

            bool dirty = false;

            // Drain latest authenticated LAN scalar sample onto main thread (bounded single-slot)
            bool masterOn;
            ChameleonLightSource src;
            long nowMs = _clock.UtcNowMs;
            lock (_gate)
            {
                if (_pendingLanSample.HasValue)
                {
                    if (_prefs.masterEnabled && _prefs.lanScalarSyncEnabled)
                    {
                        _latestLanSample = _pendingLanSample;
                        dirty = true;
                    }
                    _pendingLanSample = null;
                }

                masterOn = _prefs.masterEnabled;
                src = RealityLockSolver.ParseLightSource(_prefs.chameleonLightSource);

                // Expire stale LAN scalar sample strictly in RAM
                if (_latestLanSample.HasValue &&
                    nowMs - _latestLanSample.Value.UtcTimestampMs > LanScalarStaleTimeoutMs)
                {
                    _latestLanSample = null;
                    dirty = true;
                }
            }

            if (!masterOn)
            {
                if (dirty) ReevaluateAndApply(forceNotify: true);
                return;
            }

            // Detect Option 1 ASMR state transitions so acoustics immediately clamp/relax
            bool isAsmr = ResolveIsAsmrActive();
            if (isAsmr != _lastAsmrState)
            {
                _lastAsmrState = isAsmr;
                dirty = true;
            }

            // Detect active U3 Gaussian Splat room changes
            bool splatActive = TryReadActiveSplatRoom(out GaussianSplatAsset splatAsset, out _, out _, out _);
            if (splatActive != _lastSplatActive || !ReferenceEquals(splatAsset, _lastObservedSplat))
            {
                _lastSplatActive = splatActive;
                _lastObservedSplat = splatAsset;
                dirty = true;
            }

            // Opt-in RAM-only Desktop monitor border RGB sampling (never runs during Fullscreen DND!)
            if (src == ChameleonLightSource.MonitorBorderAmbient && _ambientProbe != null && !IsFullscreenDndActive())
            {
                _monitorSampleAccumSec += Math.Max(0f, deltaTime);
                if (_monitorSampleAccumSec >= DefaultMonitorSampleIntervalSec)
                {
                    _monitorSampleAccumSec = 0f;
                    if (_ambientProbe.TrySampleMonitorAmbientRgb(out float r, out float g, out float b, out float lux, out _))
                    {
                        float estK = RealityLockSolver.EstimateKelvinFromTint(r, g, b);
                        lock (_gate)
                        {
                            _latestMonitorSample = new RealityLockScalarSample(
                                lux, r, g, b, estK, 0f, ChameleonLightSource.MonitorBorderAmbient, nowMs);
                        }
                        dirty = true;
                    }
                }
            }

            if (dirty)
            {
                ReevaluateAndApply(forceNotify: true);
            }
        }

        public void SampleMonitorNowForUi()
        {
            if (_disposed || _ambientProbe == null) return;
            if (IsFullscreenDndActive()) return;
            if (_ambientProbe.TrySampleMonitorAmbientRgb(out float r, out float g, out float b, out float lux, out _))
            {
                float estK = RealityLockSolver.EstimateKelvinFromTint(r, g, b);
                lock (_gate)
                {
                    _latestMonitorSample = new RealityLockScalarSample(
                        lux, r, g, b, estK, 0f, ChameleonLightSource.MonitorBorderAmbient, _clock.UtcNowMs);
                }
                ReevaluateAndApply(forceNotify: true);
            }
        }

        private void ReevaluateAndApply(bool forceNotify)
        {
            RealityLockPreferences prefsCopy;
            RealityLockScalarSample? sampleCopy;
            lock (_gate)
            {
                prefsCopy = _prefs.Clone();
                ChameleonLightSource reqSrc = RealityLockSolver.ParseLightSource(prefsCopy.chameleonLightSource);
                sampleCopy = reqSrc switch
                {
                    ChameleonLightSource.MonitorBorderAmbient => _latestMonitorSample,
                    ChameleonLightSource.AndroidLightSensorLan => _latestLanSample,
                    _ => null
                };
            }

            bool isAsmr = ResolveIsAsmrActive();
            _lastAsmrState = isAsmr;

            bool hasSplat = TryReadActiveSplatRoom(out _, out Vector3 splatSize, out Color splatAmb, out Color splatKey);
            RealityLockEffectiveState next = RealityLockSolver.Evaluate(
                prefsCopy,
                sampleCopy,
                hasSplat,
                splatSize,
                splatAmb,
                splatKey,
                splatAbsorption01: 0.55f,
                isAsmrActive: isAsmr);

            // Compute unclamped base acoustics for DesktopVoiceManager so exiting Option 1 ASMR relaxes cleanly
            RealityLockEffectiveState unclampedForVoice = isAsmr && next.IsActive
                ? RealityLockSolver.Evaluate(
                    prefsCopy, sampleCopy, hasSplat, splatSize, splatAmb, splatKey,
                    splatAbsorption01: 0.55f, isAsmrActive: false)
                : next;

            lock (_gate)
            {
                _effectiveState = next;
            }

            if (next.IsActive)
            {
                if (_bridge != null) _bridge.ApplyRealityLockState(in next);
                _voiceManager?.ApplyRoomAcousticsProfile(in unclampedForVoice.Acoustics, isAsmr);
                TryPushOptionalAmbientHearth(prefsCopy, in next);
            }
            else
            {
                if (_bridge != null) _bridge.ClearRealityLockState();
                _voiceManager?.ClearRoomAcousticsProfile();
                lock (_gate) _lastHearthStatus = "Hearth Off";
            }

            if (forceNotify)
            {
                OnStateChanged?.Invoke(next);
            }
        }

        private void TryPushOptionalAmbientHearth(RealityLockPreferences prefs, in RealityLockEffectiveState state)
        {
            if (!prefs.ambientHearthSyncEnabled || _ambientHearth == null || _hearthConfigProvider == null || IsFullscreenDndActive())
            {
                lock (_gate) _lastHearthStatus = prefs.ambientHearthSyncEnabled ? "Hearth Paused (DND/Unconfigured)" : "Hearth Off";
                return;
            }

            FlowGuardianPreferences fp = _hearthConfigProvider();
            if (fp == null || !fp.ambientHearthEnabled)
            {
                lock (_gate) _lastHearthStatus = "Configure Ambient Hearth in Flow Guardian first";
                return;
            }

            double nowSec = _clock.UtcNowMs / 1000.0;
            _ambientHearth.TrySendRealityLockAmbient(
                enabled: true,
                rawHost: fp.ambientHearthHost,
                port: fp.ambientHearthPort,
                pinnedCertSha256: fp.ambientHearthPinnedCertSha256,
                clampedTint: state.ClampedTint,
                kelvin: state.EstimatedKelvin,
                brightness01: Math.Clamp(0.28f + 0.52f * state.LuxNormalized01, 0.20f, 0.88f),
                nowEpochSec: nowSec,
                out string hStatus);
            lock (_gate) _lastHearthStatus = hStatus ?? string.Empty;
        }

        private bool ResolveIsAsmrActive()
        {
            if (_isAsmrProbe != null) return _isAsmrProbe();
            return _bridge != null && _bridge.IsAsmrHeadRestActive;
        }

        private bool IsFullscreenDndActive()
        {
            return _isDndProbe != null && _isDndProbe();
        }

        private bool TryReadActiveSplatRoom(
            out GaussianSplatAsset asset,
            out Vector3 sizeMeters,
            out Color ambientTint,
            out Color keyTint)
        {
            asset = null;
            sizeMeters = new Vector3(3.8f, 2.8f, 4.0f);
            ambientTint = Color.white;
            keyTint = Color.white;

            MiyukiBackdropController bc = _bridge?.BackdropController;
            if (bc == null || bc.IsArHidden || bc.GaussianSplatRoomRoot == null || !bc.GaussianSplatRoomRoot.activeInHierarchy)
            {
                return false;
            }

            asset = bc.ActiveGaussianSplatAsset;
            if (asset == null) return false;

            float scale = Math.Max(0.1f, bc.SplatScale);
            Vector3 rawSize = asset.Bounds.size * scale;
            if (rawSize.sqrMagnitude > 0.25f)
            {
                sizeMeters = rawSize;
            }
            ambientTint = asset.AmbientTint;
            keyTint = asset.KeyTint;
            return true;
        }

        private void PurgeEphemeralRamLocked()
        {
            _latestMonitorSample = null;
            _latestLanSample = null;
            _pendingLanSample = null;
        }

        private void SavePrefsSafe()
        {
            if (_storage == null) return;
            RealityLockPreferences copy;
            lock (_gate) copy = _prefs.Clone();
            _storage.SaveRealityLockPreferences(copy);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            lock (_gate)
            {
                PurgeEphemeralRamLocked();
                _effectiveState = RealityLockEffectiveState.Inactive;
            }
            if (_bridge != null) _bridge.ClearRealityLockState();
            _voiceManager?.ClearRoomAcousticsProfile();
            OnStateChanged = null;
        }
    }
}
