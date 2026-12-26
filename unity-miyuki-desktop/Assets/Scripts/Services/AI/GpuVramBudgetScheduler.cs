using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Core;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Deterministic 3-slot GPU VRAM budget scheduler for 6-12 GB consumer GPUs:
    /// - Slot 1: Permanent Render &amp; Voice Reserve (Unity URP + Kokoro/VOICEVOX + Whisper)
    /// - Slot 2: Single-Flight Unified Brain (LM Studio / Ollama / llama.cpp) with Pinned-RAM KV-Cache prefix tracking
    /// - Slot 3: Single Transient Burst Sidecar (3D / media bursts), automatically parking Slot 2 on &lt;=8 GB profiles.
    /// Registered via CompanionContext.RegisterService (preserves DesktopCompanionApp.Modules.Count == 15).
    /// </summary>
    public sealed class GpuVramBudgetScheduler : IGpuVramBudgetScheduler
    {
        private const int MaxWarmPrefixSlots = 8;

        private sealed class WarmPrefixEntry
        {
            public string PersonaSlotKey;
            public string ModelId;
            public string PrefixHashHex;
            public long LastUsedMs;
            public bool ParkedInHostRam;
        }

        private sealed class BrainWaiter
        {
            public long Sequence;
            public VramLeasePriority Priority;
            public string OwnerTag;
            public string ModelId;
            public string PersonaSlotKey;
            public string PrefixHashHex;
            public float RequestedGb;
            public TaskCompletionSource<IVramLease> Tcs;
            public CancellationTokenRegistration CancelRegistration;
            public bool Completed;
        }

        private sealed class BurstWaiter
        {
            public long Sequence;
            public VramLeasePriority Priority;
            public string OwnerTag;
            public float RequestedGb;
            public TaskCompletionSource<IVramLease> Tcs;
            public CancellationTokenRegistration CancelRegistration;
            public bool Completed;
            public CancellationToken Token;
        }

        private sealed class ActiveLease : IVramLease
        {
            private readonly GpuVramBudgetScheduler _owner;
            private int _releasedFlag;

            public string LeaseId { get; }
            public VramSlotKind SlotKind { get; }
            public string OwnerTag { get; }
            public string ModelId { get; }
            public float EstimatedGb { get; }
            public VramLeasePriority Priority { get; }
            public bool WasPrefixCacheHit { get; }
            public bool WasReloadedFromHostRam { get; }
            public bool IsReleased => Interlocked.CompareExchange(ref _releasedFlag, 0, 0) != 0;

            public ActiveLease(
                GpuVramBudgetScheduler owner,
                string leaseId,
                VramSlotKind slotKind,
                string ownerTag,
                string modelId,
                float estimatedGb,
                VramLeasePriority priority,
                bool wasPrefixCacheHit,
                bool wasReloadedFromHostRam)
            {
                _owner = owner;
                LeaseId = leaseId;
                SlotKind = slotKind;
                OwnerTag = ownerTag ?? string.Empty;
                ModelId = modelId ?? string.Empty;
                EstimatedGb = Math.Max(0f, estimatedGb);
                Priority = priority;
                WasPrefixCacheHit = wasPrefixCacheHit;
                WasReloadedFromHostRam = wasReloadedFromHostRam;
            }

            public void Release()
            {
                if (Interlocked.Exchange(ref _releasedFlag, 1) != 0) return;
                _owner.ReleaseLeaseInternal(this);
            }

            public void Dispose() => Release();
        }

        private readonly object _gate = new object();
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly CancellationTokenSource _disposeCts = new CancellationTokenSource();
        private readonly List<BrainWaiter> _brainQueue = new List<BrainWaiter>();
        private readonly List<BurstWaiter> _burstQueue = new List<BurstWaiter>();
        private readonly Dictionary<string, WarmPrefixEntry> _warmPrefixes = new Dictionary<string, WarmPrefixEntry>(StringComparer.OrdinalIgnoreCase);

        private Func<string, CancellationToken, Task<bool>> _slot2UnloadHandler;
        private VramProfileKind _configuredProfile = VramProfileKind.Auto;
        private VramProfileSpec _activeProfile = VramProfileCatalog.Desktop12Gb;
        private int _detectedSystemVramMb;
        private bool _promptPrefixCacheEnabled = true;

        private ActiveLease _slot2Active;
        private ActiveLease _slot3Active;
        private string _slot2LoadedModelId = string.Empty;
        private string _slot2LastPersonaKey = string.Empty;
        private string _slot2LastPrefixHash = string.Empty;
        private long _slot2AcquiredAtMs;
        private long _slot3AcquiredAtMs;
        private bool _slot2ParkedInHostRam;
        private bool _parkingInProgress;
        private bool _unloadingSlot2;
        private string _lastStatusNote = "3-Slot VRAM Scheduler ready.";

        private int _prefixCacheHitCount;
        private int _prefixCacheMissCount;
        private int _parkReloadCount;
        private long _nextSequence;
        private bool _disposed;

        public VramProfileKind ConfiguredProfile
        {
            get { lock (_gate) { return _configuredProfile; } }
        }

        public VramProfileSpec ActiveProfile
        {
            get { lock (_gate) { return _activeProfile; } }
        }

        public bool PromptPrefixCacheEnabled
        {
            get { lock (_gate) { return _promptPrefixCacheEnabled; } }
            set
            {
                VramBudgetSnapshot snap;
                lock (_gate)
                {
                    if (_promptPrefixCacheEnabled == value) return;
                    _promptPrefixCacheEnabled = value;
                    if (!value)
                    {
                        _warmPrefixes.Clear();
                    }
                    _lastStatusNote = value
                        ? "Pinned-RAM KV prefix cache enabled."
                        : "Pinned-RAM KV prefix cache disabled.";
                    snap = BuildSnapshotLocked();
                }
                PublishSnapshot(snap);
            }
        }

        public GpuVramBudgetScheduler(
            CompanionEventBus eventBus = null,
            ISystemClock clock = null,
            VramProfileKind initialProfile = VramProfileKind.Auto,
            int detectedSystemVramMb = 0)
        {
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _configuredProfile = initialProfile;
            _detectedSystemVramMb = Math.Max(0, detectedSystemVramMb);
            _activeProfile = VramProfileCatalog.ResolveSpec(_configuredProfile, _detectedSystemVramMb);
            _lastStatusNote = $"Active profile: {_activeProfile.DisplayLabel}";
        }

        public void ConfigureProfile(VramProfileKind profile, int detectedSystemVramMb = 0)
        {
            VramBudgetSnapshot snap;
            lock (_gate)
            {
                if (_disposed) return;
                if (detectedSystemVramMb > 0)
                {
                    _detectedSystemVramMb = detectedSystemVramMb;
                }
                _configuredProfile = profile;
                _activeProfile = VramProfileCatalog.ResolveSpec(_configuredProfile, _detectedSystemVramMb);
                _lastStatusNote = $"Active profile: {_activeProfile.DisplayLabel}";
                snap = BuildSnapshotLocked();
            }
            PublishSnapshot(snap);
            PumpQueues();
        }

        public void RegisterSlot2UnloadHandler(Func<string, CancellationToken, Task<bool>> unloadHandler)
        {
            lock (_gate)
            {
                _slot2UnloadHandler = unloadHandler;
            }
        }

        public Task<IVramLease> AcquireSlot2BrainAsync(
            string ownerTag,
            VramLeasePriority priority,
            string modelId = null,
            string personaCacheSlotId = "chat",
            string stablePrefixKey = null,
            float estimatedGb = 0f,
            CancellationToken ct = default)
        {
            if (ct.IsCancellationRequested) return Task.FromCanceled<IVramLease>(ct);

            string cleanOwner = string.IsNullOrWhiteSpace(ownerTag) ? "LocalLlm" : ownerTag.Trim();
            string cleanModel = (modelId ?? string.Empty).Trim();
            string cleanSlotKey = NormalizePersonaSlotKey(personaCacheSlotId);
            string prefixHash = string.IsNullOrEmpty(stablePrefixKey)
                ? string.Empty
                : VramProfileCatalog.ComputeStablePrefixHash(stablePrefixKey);

            VramBudgetSnapshot immediateSnap = null;
            ActiveLease immediateLease = null;
            BrainWaiter queuedWaiter = null;

            lock (_gate)
            {
                if (_disposed)
                {
                    return Task.FromException<IVramLease>(new ObjectDisposedException(nameof(GpuVramBudgetScheduler)));
                }

                float safeGb = ResolveSlot2GbLocked(estimatedGb);
                bool burstBlocksSlot2 = _unloadingSlot2 ||
                                        (_activeProfile.ParkSlot2OnBurst &&
                                         (_slot3Active != null || _parkingInProgress || _burstQueue.Count > 0));

                if (_slot2Active == null && !burstBlocksSlot2 && _brainQueue.Count == 0)
                {
                    immediateLease = GrantSlot2Locked(cleanOwner, priority, cleanModel, cleanSlotKey, prefixHash, safeGb);
                    immediateSnap = BuildSnapshotLocked();
                }
                else
                {
                    queuedWaiter = new BrainWaiter
                    {
                        Sequence = Interlocked.Increment(ref _nextSequence),
                        Priority = priority,
                        OwnerTag = cleanOwner,
                        ModelId = cleanModel,
                        PersonaSlotKey = cleanSlotKey,
                        PrefixHashHex = prefixHash,
                        RequestedGb = safeGb,
                        Tcs = new TaskCompletionSource<IVramLease>(TaskCreationOptions.RunContinuationsAsynchronously)
                    };
                    InsertBrainWaiterLocked(queuedWaiter);
                    immediateSnap = BuildSnapshotLocked();
                }
            }

            if (immediateLease != null)
            {
                PublishSnapshot(immediateSnap);
                return Task.FromResult<IVramLease>(immediateLease);
            }

            if (ct.CanBeCanceled)
            {
                CancellationTokenRegistration reg = ct.Register(() => CancelBrainWaiter(queuedWaiter, ct));
                bool disposeNow;
                lock (_gate)
                {
                    disposeNow = queuedWaiter.Completed;
                    if (!disposeNow) queuedWaiter.CancelRegistration = reg;
                }
                if (disposeNow) reg.Dispose();
            }

            PublishSnapshot(immediateSnap);
            return queuedWaiter.Tcs.Task;
        }

        public Task<IVramLease> AcquireSlot3BurstAsync(
            string ownerTag,
            float estimatedGb = 0f,
            VramLeasePriority priority = VramLeasePriority.High,
            CancellationToken ct = default)
        {
            if (ct.IsCancellationRequested) return Task.FromCanceled<IVramLease>(ct);

            string cleanOwner = string.IsNullOrWhiteSpace(ownerTag) ? "BurstSidecar" : ownerTag.Trim();
            BurstWaiter waiter;
            VramBudgetSnapshot snap;

            lock (_gate)
            {
                if (_disposed)
                {
                    return Task.FromException<IVramLease>(new ObjectDisposedException(nameof(GpuVramBudgetScheduler)));
                }

                float safeGb = ResolveSlot3GbLocked(estimatedGb);
                waiter = new BurstWaiter
                {
                    Sequence = Interlocked.Increment(ref _nextSequence),
                    Priority = priority,
                    OwnerTag = cleanOwner,
                    RequestedGb = safeGb,
                    Tcs = new TaskCompletionSource<IVramLease>(TaskCreationOptions.RunContinuationsAsynchronously),
                    Token = ct
                };
                InsertBurstWaiterLocked(waiter);
                snap = BuildSnapshotLocked();
            }

            if (ct.CanBeCanceled)
            {
                CancellationTokenRegistration reg = ct.Register(() => CancelBurstWaiter(waiter, ct));
                bool disposeNow;
                lock (_gate)
                {
                    disposeNow = waiter.Completed;
                    if (!disposeNow) waiter.CancelRegistration = reg;
                }
                if (disposeNow) reg.Dispose();
            }

            PublishSnapshot(snap);
            PumpQueues();
            return waiter.Tcs.Task;
        }

        public async Task<bool> UnloadSlot2BrainAsync(string reason = "Manual unload", CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            Func<string, CancellationToken, Task<bool>> unloadHandler;
            string modelToUnload;

            lock (_gate)
            {
                if (_disposed) return false;
                if (_slot2Active != null || _parkingInProgress || _unloadingSlot2)
                {
                    _lastStatusNote = "Cannot unload Slot 2 while active inference or unload is in progress.";
                    return false;
                }
                _unloadingSlot2 = true;
                unloadHandler = _slot2UnloadHandler;
                modelToUnload = _slot2LoadedModelId;
            }

            bool unloaded = true;
            try
            {
                if (unloadHandler != null)
                {
                    using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _disposeCts.Token);
                    unloaded = await unloadHandler(modelToUnload, linkedCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                VramBudgetSnapshot cancelSnap = null;
                lock (_gate)
                {
                    _unloadingSlot2 = false;
                    if (!_disposed)
                    {
                        _lastStatusNote = $"Slot 2 unload cancelled ({reason}).";
                        cancelSnap = BuildSnapshotLocked();
                    }
                }
                PublishSnapshot(cancelSnap);
                PumpQueues();
                if (ct.IsCancellationRequested) throw;
                return false;
            }
            catch (Exception)
            {
                unloaded = false;
            }

            VramBudgetSnapshot snap = null;
            lock (_gate)
            {
                _unloadingSlot2 = false;
                if (!_disposed)
                {
                    if (unloaded && _slot2Active == null)
                    {
                        _slot2ParkedInHostRam = true;
                        MarkWarmPrefixesParkedLocked(true);
                        _lastStatusNote = $"Slot 2 parked to host RAM ({reason}).";
                    }
                    else
                    {
                        _lastStatusNote = $"Slot 2 unload reported warning ({reason}).";
                    }
                    snap = BuildSnapshotLocked();
                }
            }

            PublishSnapshot(snap);
            PumpQueues();
            return unloaded;
        }

        public VramBudgetSnapshot GetSnapshot()
        {
            lock (_gate)
            {
                return BuildSnapshotLocked();
            }
        }

        public void Dispose()
        {
            List<BrainWaiter> brains;
            List<BurstWaiter> bursts;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                brains = new List<BrainWaiter>(_brainQueue);
                bursts = new List<BurstWaiter>(_burstQueue);
                _brainQueue.Clear();
                _burstQueue.Clear();
                for (int i = 0; i < brains.Count; i++) brains[i].Completed = true;
                for (int i = 0; i < bursts.Count; i++) bursts[i].Completed = true;
                _slot2UnloadHandler = null;
            }

            try { _disposeCts.Cancel(); } catch (ObjectDisposedException) { }
            _disposeCts.Dispose();

            for (int i = 0; i < brains.Count; i++)
            {
                brains[i].CancelRegistration.Dispose();
                brains[i].Tcs.TrySetCanceled();
            }
            for (int i = 0; i < bursts.Count; i++)
            {
                bursts[i].CancelRegistration.Dispose();
                bursts[i].Tcs.TrySetCanceled();
            }
        }

        private void ReleaseLeaseInternal(ActiveLease lease)
        {
            VramBudgetSnapshot snap;
            lock (_gate)
            {
                if (lease.SlotKind == VramSlotKind.UnifiedBrain && ReferenceEquals(_slot2Active, lease))
                {
                    _slot2Active = null;
                    _lastStatusNote = $"Slot 2 idle (warm: {_slot2LoadedModelId}).";
                }
                else if (lease.SlotKind == VramSlotKind.TransientBurst && ReferenceEquals(_slot3Active, lease))
                {
                    _slot3Active = null;
                    _lastStatusNote = $"Slot 3 burst '{lease.OwnerTag}' released.";
                }
                snap = BuildSnapshotLocked();
            }

            PublishSnapshot(snap);
            PumpQueues();
        }

        private void PumpQueues()
        {
            List<(BrainWaiter Waiter, ActiveLease Lease)> grantedBrains = null;
            List<(BurstWaiter Waiter, ActiveLease Lease)> grantedBursts = null;
            BurstWaiter burstNeedingPark = null;
            Func<string, CancellationToken, Task<bool>> parkHandler = null;
            string modelToPark = string.Empty;
            VramBudgetSnapshot snap = null;

            lock (_gate)
            {
                if (_disposed) return;

                // 1. Check Slot 3 burst queue first (highest burst priority)
                if (_slot3Active == null && !_parkingInProgress && !_unloadingSlot2 && _burstQueue.Count > 0)
                {
                    BurstWaiter nextBurst = _burstQueue[0];
                    bool needsPark = _activeProfile.ParkSlot2OnBurst && !_slot2ParkedInHostRam;

                    if (needsPark)
                    {
                        // Wait until active Slot 2 lease drains before parking Slot 2
                        if (_slot2Active == null)
                        {
                            _burstQueue.RemoveAt(0);
                            nextBurst.Completed = true;
                            _parkingInProgress = true;
                            burstNeedingPark = nextBurst;
                            parkHandler = _slot2UnloadHandler;
                            modelToPark = _slot2LoadedModelId;
                            _lastStatusNote = $"Parking Slot 2 to host RAM for burst '{nextBurst.OwnerTag}'...";
                            snap = BuildSnapshotLocked();
                        }
                    }
                    else if (!_activeProfile.ParkSlot2OnBurst || _slot2Active == null)
                    {
                        _burstQueue.RemoveAt(0);
                        nextBurst.Completed = true;
                        ActiveLease burstLease = GrantSlot3Locked(nextBurst.OwnerTag, nextBurst.RequestedGb, nextBurst.Priority);
                        grantedBursts = new List<(BurstWaiter, ActiveLease)>(1) { (nextBurst, burstLease) };
                        snap = BuildSnapshotLocked();
                    }
                }

                // 2. Check Slot 2 unified brain queue
                bool burstBlocksSlot2 = _unloadingSlot2 ||
                                        (_activeProfile.ParkSlot2OnBurst &&
                                         (_slot3Active != null || _parkingInProgress || _burstQueue.Count > 0));
                if (_slot2Active == null && !burstBlocksSlot2 && _brainQueue.Count > 0)
                {
                    BrainWaiter nextBrain = _brainQueue[0];
                    _brainQueue.RemoveAt(0);
                    nextBrain.Completed = true;
                    ActiveLease brainLease = GrantSlot2Locked(
                        nextBrain.OwnerTag,
                        nextBrain.Priority,
                        nextBrain.ModelId,
                        nextBrain.PersonaSlotKey,
                        nextBrain.PrefixHashHex,
                        nextBrain.RequestedGb);
                    grantedBrains = new List<(BrainWaiter, ActiveLease)>(1) { (nextBrain, brainLease) };
                    snap = BuildSnapshotLocked();
                }
            }

            if (grantedBursts != null)
            {
                for (int i = 0; i < grantedBursts.Count; i++)
                {
                    grantedBursts[i].Waiter.CancelRegistration.Dispose();
                    grantedBursts[i].Waiter.Tcs.TrySetResult(grantedBursts[i].Lease);
                }
            }

            if (grantedBrains != null)
            {
                for (int i = 0; i < grantedBrains.Count; i++)
                {
                    grantedBrains[i].Waiter.CancelRegistration.Dispose();
                    grantedBrains[i].Waiter.Tcs.TrySetResult(grantedBrains[i].Lease);
                }
            }

            if (snap != null)
            {
                PublishSnapshot(snap);
            }

            if (burstNeedingPark != null)
            {
                _ = CompleteParkAndGrantBurstAsync(burstNeedingPark, parkHandler, modelToPark);
            }
        }

        private async Task CompleteParkAndGrantBurstAsync(
            BurstWaiter waiter,
            Func<string, CancellationToken, Task<bool>> parkHandler,
            string modelToPark)
        {
            waiter.CancelRegistration.Dispose();

            bool parked = true;
            try
            {
                if (_disposed || waiter.Token.IsCancellationRequested)
                {
                    AbortParkingAndRepump(waiter, canceled: true, ex: null);
                    return;
                }

                if (parkHandler != null)
                {
                    using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(waiter.Token, _disposeCts.Token);
                    parked = await parkHandler(modelToPark, linkedCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                AbortParkingAndRepump(waiter, canceled: true, ex: null);
                return;
            }
            catch (Exception ex)
            {
                AbortParkingAndRepump(waiter, canceled: false, ex: ex);
                return;
            }

            if (!parked)
            {
                AbortParkingAndRepump(
                    waiter,
                    canceled: false,
                    ex: new InvalidOperationException("Slot 2 unload failed; refused Slot 3 burst to protect VRAM budget."));
                return;
            }

            ActiveLease lease = null;
            VramBudgetSnapshot snap = null;
            lock (_gate)
            {
                _parkingInProgress = false;
                if (!_disposed && !waiter.Token.IsCancellationRequested)
                {
                    _slot2ParkedInHostRam = true;
                    MarkWarmPrefixesParkedLocked(true);
                    lease = GrantSlot3Locked(waiter.OwnerTag, waiter.RequestedGb, waiter.Priority);
                    _lastStatusNote = $"Slot 2 parked; burst '{waiter.OwnerTag}' active in Slot 3.";
                    snap = BuildSnapshotLocked();
                }
                else if (!_disposed)
                {
                    _slot2ParkedInHostRam = true;
                    MarkWarmPrefixesParkedLocked(true);
                    snap = BuildSnapshotLocked();
                }
            }

            // Settle waiter BEFORE publishing events so subscriber errors can never leak _slot3Active.
            if (lease != null)
            {
                waiter.Tcs.TrySetResult(lease);
                PublishSnapshot(snap);
            }
            else
            {
                waiter.Tcs.TrySetCanceled(waiter.Token);
                PublishSnapshot(snap);
                PumpQueues();
            }
        }

        private void AbortParkingAndRepump(BurstWaiter waiter, bool canceled, Exception ex)
        {
            VramBudgetSnapshot snap = null;
            lock (_gate)
            {
                _parkingInProgress = false;
                if (!_disposed)
                {
                    _lastStatusNote = canceled
                        ? $"Burst '{waiter.OwnerTag}' cancelled before parking Slot 2."
                        : $"Slot 2 park failed ({ex?.Message}); burst aborted safely.";
                    snap = BuildSnapshotLocked();
                }
            }

            if (canceled)
            {
                waiter.Tcs.TrySetCanceled(waiter.Token);
            }
            else if (ex != null)
            {
                waiter.Tcs.TrySetException(ex);
            }
            PublishSnapshot(snap);
            PumpQueues();
        }

        private ActiveLease GrantSlot2Locked(
            string ownerTag,
            VramLeasePriority priority,
            string modelId,
            string personaSlotKey,
            string prefixHash,
            float requestedGb)
        {
            long nowMs = _clock.UtcNowMs;
            string effectiveModel = !string.IsNullOrEmpty(modelId) ? modelId : _slot2LoadedModelId;
            bool reloadedFromHostRam = _slot2ParkedInHostRam;
            if (reloadedFromHostRam)
            {
                _slot2ParkedInHostRam = false;
                _parkReloadCount++;
                MarkWarmPrefixesParkedLocked(false);
            }

            bool prefixHit = false;
            if (_promptPrefixCacheEnabled && !string.IsNullOrEmpty(prefixHash))
            {
                if (_warmPrefixes.TryGetValue(personaSlotKey, out WarmPrefixEntry existing) &&
                    string.Equals(existing.PrefixHashHex, prefixHash, StringComparison.Ordinal) &&
                    string.Equals(existing.ModelId, effectiveModel, StringComparison.OrdinalIgnoreCase))
                {
                    prefixHit = true;
                    existing.LastUsedMs = nowMs;
                    existing.ParkedInHostRam = false;
                    _prefixCacheHitCount++;
                }
                else
                {
                    EvictOldestPrefixIfFullLocked();
                    _warmPrefixes[personaSlotKey] = new WarmPrefixEntry
                    {
                        PersonaSlotKey = personaSlotKey,
                        ModelId = effectiveModel,
                        PrefixHashHex = prefixHash,
                        LastUsedMs = nowMs,
                        ParkedInHostRam = false
                    };
                    _prefixCacheMissCount++;
                }
            }

            _slot2LoadedModelId = effectiveModel;
            _slot2LastPersonaKey = personaSlotKey;
            _slot2LastPrefixHash = prefixHash;
            _slot2AcquiredAtMs = nowMs;

            var lease = new ActiveLease(
                this,
                Guid.NewGuid().ToString("N"),
                VramSlotKind.UnifiedBrain,
                ownerTag,
                effectiveModel,
                requestedGb,
                priority,
                wasPrefixCacheHit: prefixHit,
                wasReloadedFromHostRam: reloadedFromHostRam);
            _slot2Active = lease;
            _lastStatusNote = reloadedFromHostRam
                ? $"Slot 2 reloaded from pinned RAM for {ownerTag} ({personaSlotKey})."
                : $"Slot 2 active: {ownerTag} ({personaSlotKey}{(prefixHit ? ", KV hit" : "")}).";
            return lease;
        }

        private ActiveLease GrantSlot3Locked(string ownerTag, float requestedGb, VramLeasePriority priority)
        {
            _slot3AcquiredAtMs = _clock.UtcNowMs;
            var lease = new ActiveLease(
                this,
                Guid.NewGuid().ToString("N"),
                VramSlotKind.TransientBurst,
                ownerTag,
                ownerTag,
                requestedGb,
                priority,
                wasPrefixCacheHit: false,
                wasReloadedFromHostRam: false);
            _slot3Active = lease;
            _lastStatusNote = $"Slot 3 burst active: {ownerTag} ({requestedGb:0.0} GB).";
            return lease;
        }

        private void CancelBrainWaiter(BrainWaiter waiter, CancellationToken ct)
        {
            bool removed;
            VramBudgetSnapshot snap = null;
            lock (_gate)
            {
                if (waiter.Completed) return;
                removed = _brainQueue.Remove(waiter);
                if (removed)
                {
                    waiter.Completed = true;
                    snap = BuildSnapshotLocked();
                }
            }

            if (removed)
            {
                waiter.CancelRegistration.Dispose();
                waiter.Tcs.TrySetCanceled(ct);
                PublishSnapshot(snap);
            }
        }

        private void CancelBurstWaiter(BurstWaiter waiter, CancellationToken ct)
        {
            bool removed;
            VramBudgetSnapshot snap = null;
            lock (_gate)
            {
                if (waiter.Completed) return;
                removed = _burstQueue.Remove(waiter);
                if (removed)
                {
                    waiter.Completed = true;
                    snap = BuildSnapshotLocked();
                }
            }

            if (removed)
            {
                waiter.CancelRegistration.Dispose();
                waiter.Tcs.TrySetCanceled(ct);
                PublishSnapshot(snap);
                PumpQueues();
            }
        }

        private void InsertBrainWaiterLocked(BrainWaiter waiter)
        {
            int insertAt = _brainQueue.Count;
            for (int i = 0; i < _brainQueue.Count; i++)
            {
                BrainWaiter cur = _brainQueue[i];
                if (waiter.Priority > cur.Priority ||
                    (waiter.Priority == cur.Priority && waiter.Sequence < cur.Sequence))
                {
                    insertAt = i;
                    break;
                }
            }
            _brainQueue.Insert(insertAt, waiter);
        }

        private void InsertBurstWaiterLocked(BurstWaiter waiter)
        {
            int insertAt = _burstQueue.Count;
            for (int i = 0; i < _burstQueue.Count; i++)
            {
                BurstWaiter cur = _burstQueue[i];
                if (waiter.Priority > cur.Priority ||
                    (waiter.Priority == cur.Priority && waiter.Sequence < cur.Sequence))
                {
                    insertAt = i;
                    break;
                }
            }
            _burstQueue.Insert(insertAt, waiter);
        }

        private float ResolveSlot2GbLocked(float requestedGb)
        {
            if (requestedGb <= 0f || float.IsNaN(requestedGb) || float.IsInfinity(requestedGb))
            {
                return _activeProfile.Slot2BrainBudgetGb;
            }
            return Math.Clamp(requestedGb, 0.25f, _activeProfile.Slot2BrainBudgetGb);
        }

        private float ResolveSlot3GbLocked(float requestedGb)
        {
            if (requestedGb <= 0f || float.IsNaN(requestedGb) || float.IsInfinity(requestedGb))
            {
                return _activeProfile.Slot3BurstBudgetGb;
            }
            return Math.Clamp(requestedGb, 0.1f, _activeProfile.Slot3BurstBudgetGb);
        }

        private void MarkWarmPrefixesParkedLocked(bool parked)
        {
            foreach (WarmPrefixEntry entry in _warmPrefixes.Values)
            {
                entry.ParkedInHostRam = parked;
            }
        }

        private void EvictOldestPrefixIfFullLocked()
        {
            if (_warmPrefixes.Count < MaxWarmPrefixSlots) return;
            string oldestKey = null;
            long oldestMs = long.MaxValue;
            foreach (var kvp in _warmPrefixes)
            {
                if (kvp.Value.LastUsedMs < oldestMs)
                {
                    oldestMs = kvp.Value.LastUsedMs;
                    oldestKey = kvp.Key;
                }
            }
            if (oldestKey != null) _warmPrefixes.Remove(oldestKey);
        }

        private static string NormalizePersonaSlotKey(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "chat";
            return raw.Trim().ToLowerInvariant();
        }

        private VramBudgetSnapshot BuildSnapshotLocked()
        {
            var slot1 = new VramSlotOccupancy(
                VramSlotKind.RenderReserve,
                isOccupied: true,
                ownerTag: "Unity URP + Voice",
                modelId: "Permanent Reserve",
                estimatedGb: _activeProfile.Slot1RenderReserveGb);

            float slot2Gb = _slot2Active != null
                ? _slot2Active.EstimatedGb
                : (!_slot2ParkedInHostRam && !string.IsNullOrEmpty(_slot2LoadedModelId)
                    ? _activeProfile.Slot2BrainBudgetGb
                    : 0f);

            var slot2 = new VramSlotOccupancy(
                VramSlotKind.UnifiedBrain,
                isOccupied: _slot2Active != null,
                ownerTag: _slot2Active != null
                    ? _slot2Active.OwnerTag
                    : (_slot2ParkedInHostRam ? "Parked (Host RAM)" : "Idle"),
                modelId: _slot2LoadedModelId,
                estimatedGb: slot2Gb,
                personaCacheSlotId: _slot2LastPersonaKey,
                isParkedInHostRam: _slot2ParkedInHostRam,
                prefixHashHex: _slot2LastPrefixHash,
                acquiredAtMs: _slot2AcquiredAtMs);

            var slot3 = new VramSlotOccupancy(
                VramSlotKind.TransientBurst,
                isOccupied: _slot3Active != null,
                ownerTag: _slot3Active != null
                    ? _slot3Active.OwnerTag
                    : (_parkingInProgress ? "Parking Slot 2..." : "Idle"),
                modelId: _slot3Active != null ? _slot3Active.ModelId : string.Empty,
                estimatedGb: _slot3Active != null ? _slot3Active.EstimatedGb : 0f,
                acquiredAtMs: _slot3AcquiredAtMs);

            return new VramBudgetSnapshot(
                _configuredProfile,
                _activeProfile,
                slot1,
                slot2,
                slot3,
                _brainQueue.Count,
                _burstQueue.Count,
                _promptPrefixCacheEnabled,
                _warmPrefixes.Count,
                _prefixCacheHitCount,
                _prefixCacheMissCount,
                _parkReloadCount,
                _lastStatusNote);
        }

        private void PublishSnapshot(VramBudgetSnapshot snap)
        {
            if (snap == null || _eventBus == null) return;
            lock (_gate)
            {
                if (_disposed) return;
            }
            try
            {
                _eventBus.Publish(new VramBudgetChangedEvent(snap));
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning($"[GpuVramBudgetScheduler] Snapshot subscriber warning: {ex.Message}");
            }
        }
    }
}
