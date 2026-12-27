using System;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using UnityEngine;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// F8 Miyuki Longevity Engine coordinator:
    /// - Zero-VRAM Cold Hibernation (fullscreen game detection + idle timeout + manual trigger + deterministic wake)
    /// - 1.58-bit / 4-bit KV-cache survival profile propagation to LocalLlmClient
    /// - Dynamic Desktop URP renderScale, Gaussian Splat density/pause, and SpringBone tick governor
    /// - Deferred storage write coalescing with guaranteed flush on read/export/backup/shutdown
    /// </summary>
    public sealed class MiyukiLongevityService : IDisposable
    {
        public const float DefaultProbeIntervalSeconds = 1.0f;

        private readonly IGpuVramBudgetScheduler _vramScheduler;
        private readonly IWindowNativeAdapter _windowAdapter;
        private readonly IWin32LongevityProbe _hardwareProbe;
        private readonly ICoalescedStorageControl _coalescedStorage;
        private readonly LocalLlmClient _localLlmClient;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;

        private Func<bool> _isInteractiveBusy;
        private Action<float> _applyRenderScale;
        private Action<float, bool> _applySplatGovernor;
        private Action<int> _applySpringBoneTickInterval;
        private Action<int, int> _applyFramePacing;
        private Action _restoreRenderScaleOnDispose;

        private bool _longevityModeEnabled;
        private LongevityPowerTier _preferredTier = LongevityPowerTier.Balanced;
        private LongevityPowerTier _activeTier = LongevityPowerTier.Performance;
        private bool _coldHibernateOnFullscreenGame = true;
        private int _coldHibernateIdleMinutes = LongevityProfileCatalog.DefaultIdleHibernateMinutes;
        private KvCacheQuantMode _kvQuantMode = KvCacheQuantMode.Auto;
        private bool _dynamicRenderScaleEnabled = true;
        private bool _springBoneThrottleEnabled = true;
        private int _coalesceWindowMs;

        private bool _isColdHibernated;
        private ColdHibernationReason _hibernationReason = ColdHibernationReason.None;
        private int _coldHibernateCount;
        private bool _hibernateInFlight;
        private int _hibernationGeneration;
        private CancellationTokenSource _hibernateCts;
        private bool _lastFullscreenActive;
        private bool _onAcPower = true;
        private int _batteryPercent = 100;
        private double _systemIdleSeconds;
        private float _ramUsedPercent;
        private ulong _availableRamMb;
        private float _probeAccumulator;
        private float _lastUserActivityRealtime;
        private string _lastStatusNote = "Longevity Engine standby (Performance).";
        private bool _disposed;

        private readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public bool IsColdHibernated => _isColdHibernated;
        public ColdHibernationReason HibernationReason => _hibernationReason;
        public LongevityPowerTier ActiveTier => _activeTier;
        public LongevityPowerTier PreferredTier => _preferredTier;
        public KvCacheQuantMode ActiveKvQuantMode => _kvQuantMode;
        public bool LongevityModeEnabled => _longevityModeEnabled;

        public MiyukiLongevityService(
            IGpuVramBudgetScheduler vramScheduler,
            IWindowNativeAdapter windowAdapter,
            ICompanionStorage storage,
            ILlmProvider llmProvider,
            CompanionEventBus eventBus,
            ISystemClock clock,
            IWin32LongevityProbe hardwareProbeOverride = null)
        {
            _vramScheduler = vramScheduler;
            _windowAdapter = windowAdapter;
            _hardwareProbe = hardwareProbeOverride ?? (windowAdapter as IWin32LongevityProbe);
            _coalescedStorage = storage as ICoalescedStorageControl;
            _localLlmClient = llmProvider as LocalLlmClient;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _lastUserActivityRealtime = _clock.RealtimeSinceStartup;

            if (_eventBus != null)
            {
                _eventBus.Subscribe<ChatMessageAddedEvent>(HandleChatActivity);
                _eventBus.Subscribe<AvatarInteractionEvent>(HandleAvatarActivity);
                _eventBus.Subscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
                _eventBus.Subscribe<VramBudgetChangedEvent>(HandleVramBudgetChanged);
            }
        }

        /// <summary>
        /// Binds runtime rendering/physics/activity callbacks without coupling Services directly to URP assets or Bridge.
        /// </summary>
        public void BindRuntimeHooks(
            Func<bool> isInteractiveBusy,
            Action<float> applyRenderScale,
            Action<float, bool> applySplatGovernor,
            Action<int> applySpringBoneTickInterval,
            Action<int, int> applyFramePacing,
            Action restoreRenderScaleOnDispose = null)
        {
            _isInteractiveBusy = isInteractiveBusy;
            _applyRenderScale = applyRenderScale;
            _applySplatGovernor = applySplatGovernor;
            _applySpringBoneTickInterval = applySpringBoneTickInterval;
            _applyFramePacing = applyFramePacing;
            _restoreRenderScaleOnDispose = restoreRenderScaleOnDispose;

            ApplyActiveTierOutputs();
        }

        public void ApplySettings(DesktopSettingsDto settings)
        {
            if (_disposed || settings == null) return;

            _longevityModeEnabled = settings.longevityModeEnabled;
            _preferredTier = LongevityProfileCatalog.ParsePowerTier(settings.longevityPowerTier);
            if (_preferredTier == LongevityPowerTier.ColdHibernated)
            {
                _preferredTier = LongevityPowerTier.Balanced;
            }
            _coldHibernateOnFullscreenGame = settings.coldHibernateOnFullscreenGame;
            _coldHibernateIdleMinutes = Math.Clamp(
                settings.coldHibernateIdleMinutes,
                LongevityProfileCatalog.MinIdleHibernateMinutes,
                LongevityProfileCatalog.MaxIdleHibernateMinutes);
            _kvQuantMode = LongevityProfileCatalog.ParseKvQuantMode(settings.survivalKvQuantMode);
            _dynamicRenderScaleEnabled = settings.dynamicRenderScaleEnabled;
            _springBoneThrottleEnabled = settings.springBoneThrottleEnabled;
            _coalesceWindowMs = Math.Clamp(
                settings.storageWriteCoalesceMs,
                LongevityProfileCatalog.MinCoalesceWindowMs,
                LongevityProfileCatalog.MaxCoalesceWindowMs);

            if (_localLlmClient != null)
            {
                _localLlmClient.ActiveKvQuantMode = _kvQuantMode;
                KvQuantProfileSpec kvSpec = LongevityProfileCatalog.GetKvQuantSpec(_kvQuantMode);
                _localLlmClient.OllamaKeepAliveSecondsOverride = _kvQuantMode != KvCacheQuantMode.Auto
                    ? kvSpec.KeepAliveSeconds
                    : 0;
            }

            if (_coalescedStorage != null)
            {
                int effectiveWindow = _longevityModeEnabled ? _coalesceWindowMs : 0;
                _coalescedStorage.WriteCoalesceWindowMs = effectiveWindow;
                if (effectiveWindow <= 0)
                {
                    _coalescedStorage.FlushPendingWrites(forceAll: true);
                }
            }

            if (!_longevityModeEnabled && _isColdHibernated && _hibernationReason != ColdHibernationReason.Manual)
            {
                WakeFromColdHibernation("Longevity mode disabled");
                return;
            }

            RecomputeActiveTierAndApply(publish: true);
        }

        public void Tick(float dt)
        {
            if (_disposed) return;

            if (_coalescedStorage != null && _coalescedStorage.PendingWriteCount > 0)
            {
                _coalescedStorage.FlushPendingWrites(forceAll: false);
            }

            float safeDt = (!float.IsNaN(dt) && !float.IsInfinity(dt) && dt > 0f) ? Math.Min(dt, 1.0f) : 0f;
            _probeAccumulator += safeDt;
            if (_probeAccumulator < DefaultProbeIntervalSeconds) return;
            _probeAccumulator = 0f;

            PollHardwareAndEvaluateLifecycle();
        }

        /// <summary>
        /// Forces a synchronous telemetry probe and lifecycle evaluation (useful for tests &amp; immediate UI refresh).
        /// </summary>
        public void PollHardwareAndEvaluateLifecycle()
        {
            if (_disposed) return;

            bool prevOnAc = _onAcPower;
            if (_hardwareProbe != null)
            {
                if (_hardwareProbe.TryGetPowerStatus(out bool onAc, out int pct))
                {
                    _onAcPower = onAc;
                    _batteryPercent = pct;
                }
                if (_hardwareProbe.TryGetMemoryStatus(out float ramPct, out ulong availMb))
                {
                    _ramUsedPercent = ramPct;
                    _availableRamMb = availMb;
                }
                if (_hardwareProbe.TryGetSystemIdleSeconds(out double osIdleSec))
                {
                    _systemIdleSeconds = Math.Max(0.0, osIdleSec);
                }
                else
                {
                    _systemIdleSeconds = Math.Max(0.0, _clock.RealtimeSinceStartup - _lastUserActivityRealtime);
                }
            }
            else
            {
                _systemIdleSeconds = Math.Max(0.0, _clock.RealtimeSinceStartup - _lastUserActivityRealtime);
            }

            bool fullscreenNow = _windowAdapter != null && _windowAdapter.IsFullscreenAppActive();
            bool fullscreenExited = _lastFullscreenActive && !fullscreenNow;
            _lastFullscreenActive = fullscreenNow;

            if (_isColdHibernated)
            {
                if (_hibernationReason == ColdHibernationReason.FullscreenGame && fullscreenExited)
                {
                    WakeFromColdHibernation("Fullscreen game exited");
                    return;
                }
                if (_hibernationReason == ColdHibernationReason.IdleTimeout && _systemIdleSeconds < 3.0)
                {
                    WakeFromColdHibernation("User activity detected");
                    return;
                }
                return;
            }

            bool busy = _isInteractiveBusy != null && _isInteractiveBusy();
            (bool shouldHibernate, ColdHibernationReason reason) = LongevityProfileCatalog.EvaluateColdHibernationTrigger(
                _longevityModeEnabled,
                _coldHibernateOnFullscreenGame,
                fullscreenNow,
                _systemIdleSeconds / 60.0,
                _coldHibernateIdleMinutes,
                busy);

            if (shouldHibernate && !_hibernateInFlight)
            {
                EnterColdHibernationAsync(reason, _cts.Token).SafeFireAndForget(nameof(EnterColdHibernationAsync));
                return;
            }

            if (prevOnAc != _onAcPower)
            {
                RecomputeActiveTierAndApply(publish: true);
            }
        }

        /// <summary>
        /// Enters Zero-VRAM Cold Hibernation: flushes pending coalesced writes, unloads Slot-2 AI brain (0 MB AI VRAM),
        /// pauses Gaussian Splat GPU sorting, and drops rendering frame interval for minimal GPU/CPU footprint.
        /// </summary>
        public async Task<bool> EnterColdHibernationAsync(
            ColdHibernationReason reason = ColdHibernationReason.Manual,
            CancellationToken ct = default)
        {
            if (_disposed) return false;
            if (_isColdHibernated) return true;
            if (_hibernateInFlight) return true;
            if (reason != ColdHibernationReason.Manual && _isInteractiveBusy != null && _isInteractiveBusy())
            {
                return false;
            }

            _hibernateInFlight = true;
            int generation = ++_hibernationGeneration;
            CancelAndDisposeHibernateCts();
            _hibernateCts = new CancellationTokenSource();
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, _hibernateCts.Token, ct);
            try
            {
                _coalescedStorage?.FlushPendingWrites(forceAll: true);

                _isColdHibernated = true;
                _hibernationReason = reason == ColdHibernationReason.None ? ColdHibernationReason.Manual : reason;
                _activeTier = LongevityPowerTier.ColdHibernated;
                _coldHibernateCount++;
                _lastStatusNote = $"Cold Hibernating ({_hibernationReason}): releasing Slot-2 AI VRAM...";
                ApplyActiveTierOutputs();
                PublishSnapshot();

                bool unloaded = true;
                if (_vramScheduler != null)
                {
                    unloaded = await _vramScheduler.UnloadSlot2BrainAsync($"F8 Cold Hibernation ({_hibernationReason})", linkedCts.Token);
                }

                if (_disposed || generation != _hibernationGeneration || linkedCts.IsCancellationRequested)
                {
                    return false;
                }

                if (!unloaded)
                {
                    if (_hibernationReason != ColdHibernationReason.Manual)
                    {
                        _isColdHibernated = false;
                        _hibernationReason = ColdHibernationReason.None;
                        _lastStatusNote = "Cold Hibernation skipped: Slot-2 AI brain is actively leased.";
                        RecomputeActiveTierAndApply(publish: true);
                        return false;
                    }

                    _lastStatusNote = "Cold Hibernated (Manual): render paused; AI brain busy (unload deferred).";
                    PublishSnapshot();
                    return true;
                }

                _lastStatusNote = $"Cold Hibernated ({_hibernationReason}): 0 MB AI VRAM, splats paused.";
                PublishSnapshot();
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiLongevityService] Cold hibernation warning: {ex.Message}");
                return _isColdHibernated;
            }
            finally
            {
                if (generation == _hibernationGeneration)
                {
                    _hibernateInFlight = false;
                }
            }
        }

        /// <summary>
        /// Deterministically exits Cold Hibernation and restores active URP render scale, frame pacing,
        /// SpringBone tick rate, and Gaussian Splat rendering.
        /// </summary>
        public void WakeFromColdHibernation(string reason = "Manual wake")
        {
            if (_disposed) return;
            _lastUserActivityRealtime = _clock.RealtimeSinceStartup;
            _systemIdleSeconds = 0.0;
            bool wasInFlight = _hibernateInFlight;
            _hibernationGeneration++;
            _hibernateInFlight = false;
            CancelAndDisposeHibernateCts();
            if (!_isColdHibernated && !wasInFlight) return;

            _isColdHibernated = false;
            _hibernationReason = ColdHibernationReason.None;
            _lastStatusNote = $"Awoke from Cold Hibernation ({reason ?? "wake"}).";
            RecomputeActiveTierAndApply(publish: true);
        }

        public void NotifyUserActivity(string source = null)
        {
            if (_disposed) return;
            _lastUserActivityRealtime = _clock.RealtimeSinceStartup;
            _systemIdleSeconds = 0.0;
            if (_isColdHibernated && _hibernationReason != ColdHibernationReason.Manual)
            {
                WakeFromColdHibernation(string.IsNullOrWhiteSpace(source) ? "User activity" : source);
            }
        }

        public int ForceFlushStorageWrites()
        {
            if (_disposed || _coalescedStorage == null) return 0;
            int flushed = _coalescedStorage.FlushPendingWrites(forceAll: true);
            if (flushed > 0)
            {
                _lastStatusNote = $"Flushed {flushed} coalesced storage write(s).";
                PublishSnapshot();
            }
            return flushed;
        }

        /// <summary>
        /// Computes safe <see cref="VramLoadOptions"/> for the active VRAM profile and F8 survival KV quantization mode.
        /// ContextLength is intentionally unscaled so <see cref="LmStudioProcessManager"/> applies KV scaling exactly once.
        /// </summary>
        public VramLoadOptions BuildActiveVramLoadOptions()
        {
            int baseCtx = _vramScheduler != null
                ? _vramScheduler.ActiveProfile.DefaultContextLength
                : VramProfileCatalog.Desktop12Gb.DefaultContextLength;
            KvQuantProfileSpec kvSpec = LongevityProfileCatalog.GetKvQuantSpec(_kvQuantMode);
            return new VramLoadOptions
            {
                ContextLength = baseCtx,
                KvQuantMode = _kvQuantMode,
                FlashAttention = kvSpec.FlashAttention,
                KeepAliveSeconds = _kvQuantMode != KvCacheQuantMode.Auto ? kvSpec.KeepAliveSeconds : 0
            };
        }

        public LongevityStatusSnapshot GetSnapshot()
        {
            LongevityPowerTierSpec spec = LongevityProfileCatalog.GetPowerTierSpec(_activeTier);
            float effectiveRenderScale = (_longevityModeEnabled && _dynamicRenderScaleEnabled) || _isColdHibernated
                ? spec.RenderScale
                : 1.0f;
            float effectiveSplatDensity = _longevityModeEnabled || _isColdHibernated
                ? spec.SplatDensityScale
                : 1.0f;
            int effectiveSpringInterval = (_longevityModeEnabled && _springBoneThrottleEnabled) || _isColdHibernated
                ? spec.SpringBoneTickInterval
                : 1;
            int effectiveFps = _longevityModeEnabled || _isColdHibernated ? spec.TargetFps : 60;
            int effectiveFrameInterval = _isColdHibernated ? spec.RenderFrameInterval : 1;

            return new LongevityStatusSnapshot(
                longevityModeEnabled: _longevityModeEnabled,
                preferredTier: _preferredTier,
                activeTier: _activeTier,
                isColdHibernated: _isColdHibernated,
                hibernationReason: _hibernationReason,
                kvQuantMode: _kvQuantMode,
                effectiveRenderScale: effectiveRenderScale,
                effectiveSplatDensityScale: effectiveSplatDensity,
                springBoneTickInterval: effectiveSpringInterval,
                targetFps: effectiveFps,
                renderFrameInterval: effectiveFrameInterval,
                splatsPaused: _isColdHibernated && spec.SplatsPaused,
                onAcPower: _onAcPower,
                batteryPercent: _batteryPercent,
                systemIdleSeconds: _systemIdleSeconds,
                ramUsedPercent: _ramUsedPercent,
                availableRamMb: _availableRamMb,
                coalesceWindowMs: _longevityModeEnabled ? _coalesceWindowMs : 0,
                pendingCoalescedWrites: _coalescedStorage?.PendingWriteCount ?? 0,
                totalCoalescedFlushes: _coalescedStorage?.TotalCoalescedFlushes ?? 0L,
                totalWritesAvoided: _coalescedStorage?.TotalWritesAvoided ?? 0L,
                coldHibernateCount: _coldHibernateCount,
                lastStatusNote: _lastStatusNote);
        }

        private void RecomputeActiveTierAndApply(bool publish)
        {
            if (_isColdHibernated)
            {
                _activeTier = LongevityPowerTier.ColdHibernated;
            }
            else if (!_longevityModeEnabled)
            {
                _activeTier = LongevityPowerTier.Performance;
                _lastStatusNote = "Longevity Mode off (Full 60 FPS / 100% scale).";
            }
            else
            {
                LongevityPowerTier resolved = _preferredTier;
                if (_vramScheduler != null &&
                    _vramScheduler.ActiveProfile.ProfileKind == VramProfileKind.Longevity6Gb &&
                    resolved < LongevityPowerTier.Survival6Gb)
                {
                    resolved = LongevityPowerTier.Survival6Gb;
                }
                else if (!_onAcPower && resolved < LongevityPowerTier.EcoBattery)
                {
                    resolved = LongevityPowerTier.EcoBattery;
                }
                _activeTier = resolved;
                _lastStatusNote = $"Active tier: {_activeTier} (KV: {_kvQuantMode}, AC: {(_onAcPower ? "Plugged" : $"{_batteryPercent}%")}).";
            }

            ApplyActiveTierOutputs();
            if (publish)
            {
                PublishSnapshot();
            }
        }

        private void ApplyActiveTierOutputs()
        {
            LongevityStatusSnapshot snap = GetSnapshot();
            _applyRenderScale?.Invoke(snap.EffectiveRenderScale);
            _applySplatGovernor?.Invoke(snap.EffectiveSplatDensityScale, snap.SplatsPaused);
            _applySpringBoneTickInterval?.Invoke(snap.SpringBoneTickInterval);
            _applyFramePacing?.Invoke(snap.TargetFps, snap.RenderFrameInterval);
        }

        private void PublishSnapshot()
        {
            _eventBus?.Publish(new LongevityStateChangedEvent(GetSnapshot()));
        }

        private void HandleChatActivity(ChatMessageAddedEvent evt)
        {
            if (evt.Message != null && string.Equals(evt.Message.role, "USER", StringComparison.OrdinalIgnoreCase))
            {
                NotifyUserActivity("User chat");
            }
        }

        private void HandleAvatarActivity(AvatarInteractionEvent _)
        {
            NotifyUserActivity("Avatar interaction");
        }

        private void HandleFullscreenDndChanged(FullscreenDndChangedEvent evt)
        {
            if (_disposed) return;
            if (evt.IsSuppressed)
            {
                if (_longevityModeEnabled && _coldHibernateOnFullscreenGame && !_isColdHibernated && !_hibernateInFlight)
                {
                    bool busy = _isInteractiveBusy != null && _isInteractiveBusy();
                    if (!busy)
                    {
                        EnterColdHibernationAsync(ColdHibernationReason.FullscreenGame, _cts.Token)
                            .SafeFireAndForget(nameof(EnterColdHibernationAsync));
                    }
                }
            }
            else if (_isColdHibernated && _hibernationReason == ColdHibernationReason.FullscreenGame)
            {
                WakeFromColdHibernation("Fullscreen DND cleared");
            }
        }

        private void HandleVramBudgetChanged(VramBudgetChangedEvent _)
        {
            if (_disposed || _isColdHibernated) return;
            RecomputeActiveTierAndApply(publish: true);
        }

        private void CancelAndDisposeHibernateCts()
        {
            CancellationTokenSource existing = _hibernateCts;
            _hibernateCts = null;
            if (existing == null) return;
            try { existing.Cancel(); } catch (ObjectDisposedException) { }
            try { existing.Dispose(); } catch (ObjectDisposedException) { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _hibernationGeneration++;
            _hibernateInFlight = false;
            CancelAndDisposeHibernateCts();
            try { _cts.Cancel(); } catch (ObjectDisposedException) { }
            _cts.Dispose();

            if (_eventBus != null)
            {
                _eventBus.Unsubscribe<ChatMessageAddedEvent>(HandleChatActivity);
                _eventBus.Unsubscribe<AvatarInteractionEvent>(HandleAvatarActivity);
                _eventBus.Unsubscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
                _eventBus.Unsubscribe<VramBudgetChangedEvent>(HandleVramBudgetChanged);
            }

            // Restore URP renderScale, frame pacing, splats, and SpringBone interval so assets/tests stay clean.
            _applySplatGovernor?.Invoke(1.0f, false);
            _applySpringBoneTickInterval?.Invoke(1);
            _applyFramePacing?.Invoke(60, 1);
            if (_restoreRenderScaleOnDispose != null)
            {
                _restoreRenderScaleOnDispose();
            }
            else
            {
                _applyRenderScale?.Invoke(1.0f);
            }

            if (_coalescedStorage != null)
            {
                _coalescedStorage.WriteCoalesceWindowMs = 0;
                _coalescedStorage.FlushPendingWrites(forceAll: true);
            }
        }
    }
}
