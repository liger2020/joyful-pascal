using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Sync
{
    /// <summary>
    /// Roadmap #12 (U18): Opt-in Continuous Encrypted LAN CRDT Mesh &amp; Resumable 256 KB Binary Sync Service.
    /// Registered via Context.RegisterService (preserving DesktopCompanionApp.Modules.Count == 15) and ticked
    /// on Unity's main thread. Strictly zero sockets opened until AutoMeshEnabled == true AND at least one
    /// non-revoked paired peer exists. Binds exclusively to LanIpValidator-approved private LAN / loopback IPs.
    /// </summary>
    public sealed class LanContinuousMeshSyncService : IDisposable
    {
        public const int MaxConcurrentMeshClients = 4;
        public const int DefaultClientIoTimeoutMs = 15000;
        public const int MaxTrackedHelloNonces = 4096;
        public const int MaxStagingPartFiles = 8;
        public const long MaxTotalStagingBytes = 128L * 1024L * 1024L;
        public const int MaxPhotoBinaryBytes = 16 * 1024 * 1024;
        public const int MaxVrmaBinaryBytes = 32 * 1024 * 1024;
        public const int MaxVrmaJsonChunkBytes = 8 * 1024 * 1024;
        public const string StagingDirName = "lan_sync_staging";
        public const string SyncedDancesDirName = "custom_dances";
        public const string SyncedSplatsDirName = "custom_splats";

        private static readonly HashSet<string> ReservedDosNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private static readonly Regex SafeStagingIdRegex = new Regex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.Compiled);

        private readonly ICompanionStorage _storage;
        private readonly ILanMeshPeerStorage _peerStorage;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly object _stateLock = new object();
        private readonly object _storageSyncLock = new object();
        private readonly ConcurrentQueue<Action> _mainThreadQueue = new ConcurrentQueue<Action>();
        private readonly SemaphoreSlim _clientGate = new SemaphoreSlim(MaxConcurrentMeshClients, MaxConcurrentMeshClients);
        private readonly Dictionary<string, long> _seenHelloNonces = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<CancellationTokenSource>> _activePeerSessionCts =
            new Dictionary<string, List<CancellationTokenSource>>(StringComparer.Ordinal);
        private readonly object _concertRateGate = new object();
        private readonly Dictionary<string, Queue<long>> _concertCmdRateWindows =
            new Dictionary<string, Queue<long>>(StringComparer.Ordinal);
        private readonly object _realityLockRateGate = new object();
        private readonly Dictionary<string, Queue<long>> _realityLockRateWindows =
            new Dictionary<string, Queue<long>>(StringComparer.Ordinal);
        private readonly object _quietPulseRateGate = new object();
        private readonly Dictionary<string, Queue<long>> _quietPulseRateWindows =
            new Dictionary<string, Queue<long>>(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _assetTransferLocks =
            new ConcurrentDictionary<string, SemaphoreSlim>(StringComparer.OrdinalIgnoreCase);

        private PairedLanPeerStoreDto _peerStore;
        private TcpListener _listener;
        private CancellationTokenSource _listenCts;
        private string _boundHost = string.Empty;
        private int _boundPort;
        private string _statusText = "Auto-Mesh paused (pair a device via QR to enroll).";
        private string _activeTransferSummary = string.Empty;
        private int _completedMeshSyncs;
        private int _binaryChunksTransferred;
        private int _activeBinaryUploads;
        private bool _disposed;

        public int ClientIoTimeoutMsOverride { get; set; } = DefaultClientIoTimeoutMs;

        public bool IsListening { get { lock (_stateLock) return _listener != null; } }
        public bool AutoMeshEnabled { get { lock (_stateLock) return _peerStore != null && _peerStore.autoMeshEnabled; } }
        public int BoundPort { get { lock (_stateLock) return _boundPort; } }
        public string BoundHost { get { lock (_stateLock) return _boundHost; } }
        public string BoundEndpoint => IsListening ? $"{BoundHost}:{BoundPort}" : string.Empty;
        public string LocalPeerId { get { lock (_stateLock) return _peerStore?.localPeerId ?? string.Empty; } }
        public string StatusText { get { lock (_stateLock) return _statusText; } }
        public int CompletedMeshSyncs { get { lock (_stateLock) return _completedMeshSyncs; } }
        public int BinaryChunksTransferred { get { lock (_stateLock) return _binaryChunksTransferred; } }
        public string ActiveTransferSummary { get { lock (_stateLock) return _activeTransferSummary; } }
        public bool IsBinaryTransferInProgress => Volatile.Read(ref _activeBinaryUploads) > 0;
        public Func<string, string> WellbeingStateMergeHandler { get; set; }
        public Func<string> WellbeingStateExportHandler { get; set; }
        public Action WellbeingStateChangedMainThreadCallback { get; set; }
        public Func<string, string> FlowShieldMergeHandler { get; set; }
        public Func<string> FlowShieldExportHandler { get; set; }
        public Action FlowShieldChangedMainThreadCallback { get; set; }
        /// <summary>
        /// Feature #17 (C6): Ephemeral RAM-only handler accepting an anonymized relaxation scalar JSON
        /// from an authenticated LAN peer. Never persisted to disk.
        /// </summary>
        public Func<string, string> SleepBioReceiveHandler { get; set; }
        public Action SleepBioChangedMainThreadCallback { get; set; }
        /// <summary>
        /// Feature #15 (C3): Authenticated encrypted v3 backstage concert remote command handler.
        /// Validates allowlist and enqueues Unity scene mutations cleanly onto the main thread.
        /// </summary>
        public Func<string, string, string> ConcertRemoteCommandHandler { get; set; }
        public Action ConcertRemoteCommandMainThreadCallback { get; set; }
        /// <summary>
        /// Feature #16 (C5): Ephemeral RAM-only handler accepting strictly scalar Reality Lock
        /// ambient light &amp; room volume floats from an authenticated LAN peer (zero pixels/audio).
        /// </summary>
        public Func<string, string, string> RealityLockReceiveHandler { get; set; }
        public Action RealityLockChangedMainThreadCallback { get; set; }
        /// <summary>
        /// Feature #22 (F2): Encrypted v3 Quiet Pulse micro-gesture &amp; haptic pocket link handler.
        /// Accepts strictly allowlisted zero-PII signals from Android and returns Desktop's bounded
        /// RAM-only outbound pulse queue inside QUIET_PULSE_SIGNAL_RES (zero unsolicited Android sockets).
        /// </summary>
        public Func<string, string, string> QuietPulseSignalReceiveHandler { get; set; }
        public Action QuietPulseChangedMainThreadCallback { get; set; }

        public int ActivePeerCount
        {
            get
            {
                lock (_stateLock)
                {
                    if (_peerStore?.peers == null) return 0;
                    int c = 0;
                    for (int i = 0; i < _peerStore.peers.Count; i++)
                    {
                        if (_peerStore.peers[i] != null && !_peerStore.peers[i].revoked) c++;
                    }
                    return c;
                }
            }
        }

        public LanContinuousMeshSyncService(
            ICompanionStorage storage,
            CompanionEventBus eventBus = null,
            ISystemClock clock = null)
        {
            _storage = storage;
            _peerStorage = storage as ILanMeshPeerStorage;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();

            _peerStore = _peerStorage != null
                ? _peerStorage.LoadPairedLanPeers()
                : new PairedLanPeerStoreDto { localPeerId = "desktop_" + Guid.NewGuid().ToString("N").Substring(0, 12) };

            if (_peerStore.preferredPort <= 0)
            {
                _peerStore.preferredPort = ComputeDeterministicPreferredPort(_peerStore.localPeerId);
            }

            if (_peerStore.autoMeshEnabled && ActivePeerCount > 0)
            {
                _statusText = $"Auto-Mesh armed ({ActivePeerCount} paired peer(s)).";
            }

            PurgeExpiredStagingParts();
        }

        private static int ComputeDeterministicPreferredPort(string localPeerId)
        {
            uint hash = 2166136261u;
            string s = localPeerId ?? "desktop";
            for (int i = 0; i < s.Length; i++)
            {
                hash ^= s[i];
                hash *= 16777619u;
            }
            return 48210 + (int)(hash % 10000u);
        }

        public int ResolveAdvertisedMeshPort()
        {
            lock (_stateLock)
            {
                if (_listener != null && _boundPort > 0) return _boundPort;
                if (_peerStore.preferredPort <= 0) _peerStore.preferredPort = ComputeDeterministicPreferredPort(_peerStore.localPeerId);
                return _peerStore.preferredPort;
            }
        }

        /// <summary>
        /// Enriches a v2 QR URI with deterministic mesh onboarding hints (&amp;mesh=1&amp;pid=qr_&lt;sid&gt;&amp;mport=&lt;port&gt;)
        /// WITHOUT opening any socket until QR pairing succeeds (solves C2 Catch-22!).
        /// </summary>
        public string EnrichQrUriWithMeshHints(string baseV2QrUri, string v2SessionId = null)
        {
            if (string.IsNullOrWhiteSpace(baseV2QrUri)) return string.Empty;
            string peerId = !string.IsNullOrWhiteSpace(v2SessionId) && LanMeshProtocol.IsSafePeerId("qr_" + v2SessionId)
                ? "qr_" + v2SessionId
                : LocalPeerId;
            int meshPort = ResolveAdvertisedMeshPort();
            return LanMeshProtocol.AppendOptionalMeshHintsToQrUri(baseV2QrUri, peerId, meshPort);
        }

        /// <summary>
        /// Called automatically when a v2 QR pairing handshake completes on Desktop: derives the identical
        /// domain-separated long-term peer key as Android, enrolls peerId = "qr_&lt;sid&gt;", and starts
        /// the private-LAN mesh listener on the advertised port when AutoMeshEnabled is true (or on first pair).
        /// </summary>
        public PairedLanPeerRecordDto EnrollFromCompletedQrPairing(
            string v2SessionId,
            byte[] v2MasterKey32,
            string remoteHost = "",
            bool autoStartListener = true)
        {
            string peerId = "qr_" + v2SessionId;
            byte[] derivedLtk = LanMeshProtocol.DeriveLongTermPeerKey(v2MasterKey32, v2SessionId, peerId);
            string devLabel = string.IsNullOrWhiteSpace(remoteHost) ? "Paired Android Peer" : $"Android Peer ({remoteHost})";
            PairedLanPeerRecordDto enrolled = EnrollPeer(peerId, devLabel, derivedLtk, remoteHost, 0, binarySyncEnabled: true);

            if (autoStartListener && !IsListening)
            {
                int targetPort = ResolveAdvertisedMeshPort();
                try
                {
                    StartMeshListener(bindAddressOverride: null, portOverride: targetPort);
                }
                catch (SocketException)
                {
                    StartMeshListener(bindAddressOverride: null, portOverride: 0);
                }
            }
            return enrolled;
        }

        public IReadOnlyList<PairedLanPeerRecordDto> GetPeersSnapshot()
        {
            lock (_stateLock)
            {
                var list = new List<PairedLanPeerRecordDto>(_peerStore?.peers?.Count ?? 0);
                if (_peerStore?.peers != null)
                {
                    for (int i = 0; i < _peerStore.peers.Count; i++)
                    {
                        if (_peerStore.peers[i] != null) list.Add(_peerStore.peers[i].Clone());
                    }
                }
                return list;
            }
        }

        public PairedLanPeerRecordDto EnrollPeer(
            string peerId,
            string deviceName,
            byte[] longTermKey32,
            string lastKnownHost = "",
            int lastKnownPort = 0,
            bool binarySyncEnabled = true)
        {
            if (!LanMeshProtocol.IsSafePeerId(peerId))
            {
                throw new ArgumentException("Invalid peerId format.", nameof(peerId));
            }
            if (longTermKey32 == null || longTermKey32.Length != LanSyncCrypto.MasterKeyBytes)
            {
                throw new ArgumentException("Long-term key must be 32 bytes.", nameof(longTermKey32));
            }
            string safeHost = !string.IsNullOrWhiteSpace(lastKnownHost) && LanIpValidator.IsAllowedPrivateLanOrLoopback(lastKnownHost.Trim())
                ? lastKnownHost.Trim()
                : string.Empty;

            PairedLanPeerRecordDto saved;
            lock (_stateLock)
            {
                long nowMs = _clock.UtcNowMs;
                PairedLanPeerRecordDto existing = FindPeerLocked(peerId);
                if (existing != null)
                {
                    existing.deviceName = string.IsNullOrWhiteSpace(deviceName) ? existing.deviceName : deviceName.Trim();
                    existing.longTermKeyB64 = Convert.ToBase64String(longTermKey32);
                    existing.lastKnownHost = safeHost.Length > 0 ? safeHost : existing.lastKnownHost;
                    existing.lastKnownPort = lastKnownPort > 0 ? Math.Clamp(lastKnownPort, 1, 65535) : existing.lastKnownPort;
                    existing.binarySyncEnabled = binarySyncEnabled;
                    existing.revoked = false;
                    saved = existing.Clone();
                }
                else
                {
                    var rec = new PairedLanPeerRecordDto
                    {
                        peerId = peerId,
                        deviceName = string.IsNullOrWhiteSpace(deviceName) ? "Pixel Companion" : deviceName.Trim(),
                        longTermKeyB64 = Convert.ToBase64String(longTermKey32),
                        lastKnownHost = safeHost,
                        lastKnownPort = Math.Clamp(lastKnownPort, 0, 65535),
                        binarySyncEnabled = binarySyncEnabled,
                        revoked = false,
                        pairedAtUtcMs = nowMs,
                        lastSyncedAtUtcMs = 0L
                    };
                    _peerStore.peers.Add(rec);
                    saved = rec.Clone();
                }

                PersistPeersLocked();
                _statusText = $"Paired '{saved.deviceName}' ({saved.peerId}).";
            }

            PublishStateChanged();
            return saved;
        }

        public bool RevokePeer(string peerId)
        {
            bool changed = false;
            bool shouldStop = false;
            List<CancellationTokenSource> toCancel = null;
            lock (_stateLock)
            {
                PairedLanPeerRecordDto p = FindPeerLocked(peerId);
                if (p != null && !p.revoked)
                {
                    p.revoked = true;
                    p.longTermKeyB64 = Convert.ToBase64String(LanSyncCrypto.GenerateRandomBytes(32));
                    PersistPeersLocked();
                    _statusText = $"Revoked peer '{p.deviceName}' ({p.peerId}).";
                    changed = true;
                    shouldStop = ActivePeerCount == 0 && _listener != null;
                    toCancel = DetachActivePeerSessionsLocked(peerId);
                }
            }
            if (changed)
            {
                lock (_concertRateGate) _concertCmdRateWindows.Remove(peerId);
                lock (_realityLockRateGate) _realityLockRateWindows.Remove(peerId);
                lock (_quietPulseRateGate) _quietPulseRateWindows.Remove(peerId);
            }
            CancelSessionsSafe(toCancel);
            if (shouldStop) StopMeshListener("All paired peers revoked.");
            else if (changed) PublishStateChanged();
            return changed;
        }

        public byte[] RotatePeerKey(string peerId)
        {
            byte[] nextKey = LanSyncCrypto.GenerateRandomBytes(LanSyncCrypto.MasterKeyBytes);
            List<CancellationTokenSource> toCancel = null;
            lock (_stateLock)
            {
                PairedLanPeerRecordDto p = FindPeerLocked(peerId);
                if (p == null || p.revoked) return null;
                p.longTermKeyB64 = Convert.ToBase64String(nextKey);
                PersistPeersLocked();
                _statusText = $"Rotated key for '{p.deviceName}' — re-pair device to resume.";
                toCancel = DetachActivePeerSessionsLocked(peerId);
            }
            CancelSessionsSafe(toCancel);
            PublishStateChanged();
            return nextKey;
        }

        public bool SetPeerBinarySyncEnabled(string peerId, bool enabled)
        {
            bool changed = false;
            lock (_stateLock)
            {
                PairedLanPeerRecordDto p = FindPeerLocked(peerId);
                if (p != null)
                {
                    p.binarySyncEnabled = enabled;
                    PersistPeersLocked();
                    changed = true;
                }
            }
            if (changed) PublishStateChanged();
            return changed;
        }

        public bool SetAutoMeshEnabled(bool enabled, IPAddress bindAddressOverride = null, int portOverride = 0)
        {
            lock (_stateLock)
            {
                _peerStore.autoMeshEnabled = enabled;
                PersistPeersLocked();
            }

            if (!enabled)
            {
                StopMeshListener("Continuous Auto-Mesh paused.");
                return false;
            }

            if (ActivePeerCount == 0)
            {
                lock (_stateLock)
                {
                    _statusText = "Auto-Mesh armed — pair a device first (zero sockets opened).";
                }
                PublishStateChanged();
                return false;
            }

            return StartMeshListener(bindAddressOverride, portOverride);
        }

        public bool StartMeshListener(IPAddress bindAddressOverride = null, int portOverride = 0)
        {
            if (_disposed) return false;
            if (ActivePeerCount == 0)
            {
                lock (_stateLock) _statusText = "Cannot start LAN Mesh without an active paired peer.";
                PublishStateChanged();
                return false;
            }

            StopMeshListener(null);

            IPAddress bindAddr = bindAddressOverride;
            if (bindAddr == null)
            {
                string bestIp = LanSyncCrypto.DiscoverBestLanIpv4Address();
                if (!LanIpValidator.TryParseAllowedAddress(bestIp, out bindAddr))
                {
                    bindAddr = IPAddress.Loopback;
                }
            }
            if (!LanIpValidator.IsAllowedPrivateLanOrLoopback(bindAddr.ToString()))
            {
                throw new InvalidOperationException("Refused non-private bind address for LAN Mesh.");
            }

            int requestedPort = portOverride > 0 ? Math.Clamp(portOverride, 1, 65535) : 0;
            var listener = new TcpListener(bindAddr, requestedPort);
            listener.Start();
            int actualPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            var cts = new CancellationTokenSource();

            lock (_stateLock)
            {
                _listener = listener;
                _listenCts = cts;
                _boundHost = bindAddr.ToString();
                _boundPort = actualPort;
                _peerStore.autoMeshEnabled = true;
                _peerStore.preferredPort = actualPort;
                PersistPeersLocked();
                _statusText = $"LAN Mesh active on {_boundHost}:{_boundPort} ({ActivePeerCount} peer(s)).";
            }

            PublishStateChanged();
            AcceptLoopAsync(listener, cts.Token).SafeFireAndForget("LanMeshAcceptLoop");
            return true;
        }

        public void StopMeshListener(string reason = "Continuous Auto-Mesh stopped.")
        {
            TcpListener toStop;
            CancellationTokenSource toCancel;
            List<CancellationTokenSource> peerSessions = new List<CancellationTokenSource>();
            lock (_stateLock)
            {
                toStop = _listener;
                toCancel = _listenCts;
                _listener = null;
                _listenCts = null;
                _boundHost = string.Empty;
                _boundPort = 0;
                foreach (var list in _activePeerSessionCts.Values)
                {
                    peerSessions.AddRange(list);
                }
                _activePeerSessionCts.Clear();
                if (!string.IsNullOrEmpty(reason)) _statusText = reason;
            }

            CancelSessionsSafe(peerSessions);
            if (toCancel != null)
            {
                SafeExecution.TryBestEffort(() => toCancel.Cancel());
                SafeExecution.TryBestEffort(() => toCancel.Dispose());
            }
            if (toStop != null)
            {
                SafeExecution.TryBestEffort(() => toStop.Stop());
            }
            if (!_disposed) PublishStateChanged();
        }

        public void Tick(float deltaTime)
        {
            if (_disposed) return;
            while (_mainThreadQueue.TryDequeue(out Action act))
            {
                SafeExecution.TryBestEffort(act);
            }
        }

        public async Task<(bool Ok, LanSyncMergeReport Report, string Error)> SyncCrdtDeltaAsClientAsync(
            string peerId,
            byte[] longTermKey32,
            string host,
            int port,
            CancellationToken ct = default)
        {
            if (!LanMeshProtocol.IsSafePeerId(peerId)) return (false, null, "Invalid peerId.");
            if (!LanIpValidator.TryParseAllowedAddress(host, out IPAddress addr)) return (false, null, "Blocked non-private LAN host.");
            if (port < 1 || port > 65535) return (false, null, "Invalid port.");

            try
            {
                using var tcp = new TcpClient();
                await ConnectWithTimeoutAsync(tcp, addr, port, 5000, ct).ConfigureAwait(false);
                using NetworkStream stream = tcp.GetStream();

                (bool hsOk, byte[] encKey, byte[] macKey, string hsErr) =
                    await PerformClientHandshakeAsync(stream, peerId, longTermKey32, ct).ConfigureAwait(false);
                if (!hsOk) return (false, null, hsErr);

                var seenNonces = new HashSet<string>(StringComparer.Ordinal);
                CompanionBackupBundleDto localBundle = BuildLocalBundleWithCrdtMeta();
                string bundleJson = CompanionBackupSerializer.ExportJson(localBundle, prettyPrint: false);
                Dictionary<string, object> reqFrame = LanMeshProtocol.EncryptV3Frame(
                    encKey, macKey, LanMeshProtocol.WireKindCrdtDeltaReq, peerId, _clock.UtcNowMs, bundleJson, LanMeshProtocol.MeshRoleClientToServer);
                await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(reqFrame, false), ct).ConfigureAwait(false);

                string resJson = await LanSyncCrypto.ReadFramedUtf8Async(stream, ct).ConfigureAwait(false);
                if (!MiniJson.TryDeserialize(resJson, out object resObj, out _) || resObj is not Dictionary<string, object> resDict)
                {
                    return (false, null, "Malformed CRDT_DELTA_RES JSON.");
                }
                if (!LanMeshProtocol.TryDecryptV3Frame(
                    resDict, encKey, macKey, LanMeshProtocol.WireKindCrdtDeltaRes, peerId, _clock.UtcNowMs, seenNonces,
                    out string mergedPlain, out string decErr, expectedRole: LanMeshProtocol.MeshRoleServerToClient))
                {
                    return (false, null, decErr);
                }
                if (!CompanionBackupSerializer.TryImportJson(mergedPlain, out CompanionBackupBundleDto remoteMerged, out string impErr))
                {
                    return (false, null, impErr);
                }

                LanSyncMergeReport report;
                lock (_storageSyncLock)
                {
                    CompanionBackupBundleDto latestLocal = BuildLocalBundleWithCrdtMeta();
                    CompanionBackupBundleDto finalMerged = LanSyncMergeEngine.MergeBundles(latestLocal, remoteMerged, out report);
                    ApplyMergedBundleLocked(finalMerged);
                }
                return (true, report, string.Empty);
            }
            catch (Exception ex)
            {
                return (false, null, ex.Message);
            }
        }

        public async Task<(bool Ok, string MergedJson, string Error)> SyncWellbeingStateAsClientAsync(
            string peerId,
            byte[] longTermKey32,
            string host,
            int port,
            string localStateJson,
            CancellationToken ct = default)
        {
            if (!LanMeshProtocol.IsSafePeerId(peerId)) return (false, string.Empty, "Invalid peerId.");
            if (!LanIpValidator.TryParseAllowedAddress(host, out IPAddress addr)) return (false, string.Empty, "Blocked non-private LAN host.");
            if (port < 1 || port > 65535) return (false, string.Empty, "Invalid port.");

            try
            {
                using var tcp = new TcpClient();
                await ConnectWithTimeoutAsync(tcp, addr, port, 5000, ct).ConfigureAwait(false);
                using NetworkStream stream = tcp.GetStream();

                (bool hsOk, byte[] encKey, byte[] macKey, string hsErr) =
                    await PerformClientHandshakeAsync(stream, peerId, longTermKey32, ct).ConfigureAwait(false);
                if (!hsOk) return (false, string.Empty, hsErr);

                var seenNonces = new HashSet<string>(StringComparer.Ordinal);
                string payloadJson = string.IsNullOrWhiteSpace(localStateJson)
                    ? (WellbeingStateExportHandler != null ? WellbeingStateExportHandler() : "{}")
                    : localStateJson;
                if (Encoding.UTF8.GetByteCount(payloadJson) > LanMeshProtocol.MaxWellbeingStateJsonBytes)
                {
                    return (false, string.Empty, "Local wellbeing payload exceeded 64 KB cap.");
                }
                Dictionary<string, object> reqFrame = LanMeshProtocol.EncryptV3Frame(
                    encKey, macKey, LanMeshProtocol.WireKindWellbeingSyncReq, peerId, _clock.UtcNowMs,
                    payloadJson, LanMeshProtocol.MeshRoleClientToServer);
                await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(reqFrame, false), ct).ConfigureAwait(false);

                string resJson = await LanSyncCrypto.ReadFramedUtf8Async(stream, ct).ConfigureAwait(false);
                if (!MiniJson.TryDeserialize(resJson, out object resObj, out _) || resObj is not Dictionary<string, object> resDict)
                {
                    return (false, string.Empty, "Malformed WELLBEING_STATE_SYNC_RES JSON.");
                }
                if (!LanMeshProtocol.TryDecryptV3Frame(
                    resDict, encKey, macKey, LanMeshProtocol.WireKindWellbeingSyncRes, peerId, _clock.UtcNowMs, seenNonces,
                    out string mergedPlain, out string decErr, expectedRole: LanMeshProtocol.MeshRoleServerToClient))
                {
                    return (false, string.Empty, decErr);
                }
                if (Encoding.UTF8.GetByteCount(mergedPlain ?? string.Empty) > LanMeshProtocol.MaxWellbeingStateJsonBytes)
                {
                    return (false, string.Empty, "Remote wellbeing payload exceeded 64 KB cap.");
                }
                string finalMerged = WellbeingStateMergeHandler != null
                    ? WellbeingStateMergeHandler(mergedPlain)
                    : mergedPlain;
                Action notify = WellbeingStateChangedMainThreadCallback;
                if (notify != null) _mainThreadQueue.Enqueue(notify);
                return (true, finalMerged, string.Empty);
            }
            catch (Exception ex)
            {
                return (false, string.Empty, ex.Message);
            }
        }

        public async Task<(bool Ok, int ChunksSent, long ResumedFromOffset, string Error)> UploadBinaryAssetResumableAsync(
            string peerId,
            byte[] longTermKey32,
            string host,
            int port,
            string assetKind,
            string assetId,
            string fileName,
            byte[] fullPayloadBytes,
            int maxChunksBeforeSimulatedAbort = int.MaxValue,
            CancellationToken ct = default)
        {
            if (!LanMeshCaps.IsAllowedAssetKind(assetKind)) return (false, 0, 0, "Disallowed assetKind.");
            if (!LanMeshProtocol.IsSafeAssetId(assetId)) return (false, 0, 0, "Invalid assetId.");
            if (!LanMeshProtocol.IsSafeAssetFileName(fileName, assetKind)) return (false, 0, 0, "Invalid asset fileName.");
            if (fullPayloadBytes == null || fullPayloadBytes.Length == 0 || fullPayloadBytes.Length > LanMeshCaps.MaxBinaryAssetBytes)
            {
                return (false, 0, 0, "Binary asset length out of bounds.");
            }
            if (!LanIpValidator.TryParseAllowedAddress(host, out IPAddress addr)) return (false, 0, 0, "Blocked non-private LAN host.");

            string assetSha = LanMeshProtocol.ComputeSha256Hex(fullPayloadBytes);
            try
            {
                using var tcp = new TcpClient();
                await ConnectWithTimeoutAsync(tcp, addr, port, 5000, ct).ConfigureAwait(false);
                using NetworkStream stream = tcp.GetStream();

                (bool hsOk, byte[] encKey, byte[] macKey, string hsErr) =
                    await PerformClientHandshakeAsync(stream, peerId, longTermKey32, ct).ConfigureAwait(false);
                if (!hsOk) return (false, 0, 0, hsErr);

                var seenNonces = new HashSet<string>(StringComparer.Ordinal);
                var queryBody = new Dictionary<string, object>
                {
                    { "assetKind", assetKind },
                    { "assetId", assetId },
                    { "fileName", fileName },
                    { "sha256", assetSha },
                    { "totalBytes", (long)fullPayloadBytes.Length }
                };
                Dictionary<string, object> qFrame = LanMeshProtocol.EncryptV3Frame(
                    encKey, macKey, LanMeshProtocol.WireKindBinaryResumeQuery, peerId, _clock.UtcNowMs,
                    MiniJson.Serialize(queryBody, false), LanMeshProtocol.MeshRoleClientToServer);
                await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(qFrame, false), ct).ConfigureAwait(false);

                string qResRaw = await LanSyncCrypto.ReadFramedUtf8Async(stream, ct).ConfigureAwait(false);
                if (!MiniJson.TryDeserialize(qResRaw, out object qrObj, out _) || qrObj is not Dictionary<string, object> qrDict ||
                    !LanMeshProtocol.TryDecryptV3Frame(qrDict, encKey, macKey, LanMeshProtocol.WireKindBinaryResumeReply, peerId, _clock.UtcNowMs, seenNonces,
                        out string qrPlain, out _, expectedRole: LanMeshProtocol.MeshRoleServerToClient))
                {
                    return (false, 0, 0, "Resume query failed.");
                }
                if (!MiniJson.TryDeserialize(qrPlain, out object qrInnerObj, out _) || qrInnerObj is not Dictionary<string, object> qrInner)
                {
                    return (false, 0, 0, "Malformed resume reply.");
                }

                long resumeOffset = LanMeshProtocol.TryReadLong(qrInner, "resumeOffset", out long ro) ? ro : 0L;
                if (resumeOffset < 0 || resumeOffset > fullPayloadBytes.Length) resumeOffset = 0L;

                long offset = resumeOffset;
                int chunkIdx = (int)(offset / LanMeshCaps.ChunkSizeBytes);
                int chunksSent = 0;
                while (offset < fullPayloadBytes.Length)
                {
                    if (chunksSent >= maxChunksBeforeSimulatedAbort)
                    {
                        return (false, chunksSent, resumeOffset, "Simulated mid-transfer disconnect.");
                    }
                    int len = (int)Math.Min(LanMeshCaps.ChunkSizeBytes, fullPayloadBytes.Length - offset);
                    byte[] slice = new byte[len];
                    Buffer.BlockCopy(fullPayloadBytes, (int)offset, slice, 0, len);
                    string chunkMac = LanMeshProtocol.ComputeChunkMacHex(
                        macKey, peerId, assetKind, assetId, fileName, assetSha, offset, fullPayloadBytes.Length, chunkIdx, slice);

                    var chunkBody = new Dictionary<string, object>
                    {
                        { "assetKind", assetKind },
                        { "assetId", assetId },
                        { "fileName", fileName },
                        { "sha256", assetSha },
                        { "offset", offset },
                        { "totalBytes", (long)fullPayloadBytes.Length },
                        { "chunkIndex", chunkIdx },
                        { "payloadB64", Convert.ToBase64String(slice) },
                        { "chunkMacHex", chunkMac }
                    };
                    Dictionary<string, object> cFrame = LanMeshProtocol.EncryptV3Frame(
                        encKey, macKey, LanMeshProtocol.WireKindBinaryChunkUpload, peerId, _clock.UtcNowMs,
                        MiniJson.Serialize(chunkBody, false), LanMeshProtocol.MeshRoleClientToServer);
                    await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(cFrame, false), ct).ConfigureAwait(false);

                    string ackRaw = await LanSyncCrypto.ReadFramedUtf8Async(stream, ct).ConfigureAwait(false);
                    if (!MiniJson.TryDeserialize(ackRaw, out object ackObj, out _) || ackObj is not Dictionary<string, object> ackDict ||
                        !LanMeshProtocol.TryDecryptV3Frame(ackDict, encKey, macKey, LanMeshProtocol.WireKindBinaryChunkAck, peerId, _clock.UtcNowMs, seenNonces,
                            out string ackPlain, out _, expectedRole: LanMeshProtocol.MeshRoleServerToClient))
                    {
                        return (false, chunksSent, resumeOffset, "Chunk ACK failed.");
                    }
                    if (!MiniJson.TryDeserialize(ackPlain, out object aiObj, out _) || aiObj is not Dictionary<string, object> aiDict ||
                        !(aiDict.TryGetValue("ok", out object okVal) && okVal is bool bOk && bOk))
                    {
                        string srvErr = aiObj is Dictionary<string, object> dErr ? LanMeshProtocol.ReadString(dErr, "error") : "Chunk rejected.";
                        return (false, chunksSent, resumeOffset, srvErr);
                    }

                    offset += len;
                    chunkIdx++;
                    chunksSent++;
                }

                return (true, chunksSent, resumeOffset, string.Empty);
            }
            catch (Exception ex)
            {
                return (false, 0, 0, ex.Message);
            }
        }

        private static async Task ConnectWithTimeoutAsync(TcpClient tcp, IPAddress addr, int port, int timeoutMs, CancellationToken ct)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(Math.Clamp(timeoutMs, 500, 30000));
            using var reg = timeoutCts.Token.Register(() => SafeExecution.TryBestEffort(() => tcp.Close()));
            await tcp.ConnectAsync(addr, port).ConfigureAwait(false);
            timeoutCts.Token.ThrowIfCancellationRequested();
        }

        private async Task<(bool Ok, byte[] EncKey, byte[] MacKey, string Error)> PerformClientHandshakeAsync(
            NetworkStream stream,
            string peerId,
            byte[] longTermKey32,
            CancellationToken ct)
        {
            string clientNonce = LanMeshProtocol.GenerateRandomNonceHex(16);
            long clientTs = _clock.UtcNowMs;
            string helloMac = LanMeshProtocol.ComputeHelloMacHex(longTermKey32, peerId, clientNonce, clientTs);
            var hello = new Dictionary<string, object>
            {
                { "v", LanMeshCaps.MeshProtocolVersion },
                { "kind", LanMeshProtocol.WireKindHello },
                { "peerId", peerId },
                { "clientNonceHex", clientNonce },
                { "timestampMs", clientTs },
                { "helloMacHex", helloMac }
            };
            await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(hello, false), ct).ConfigureAwait(false);

            string ackRaw = await LanSyncCrypto.ReadFramedUtf8Async(stream, ct).ConfigureAwait(false);
            if (!MiniJson.TryDeserialize(ackRaw, out object ackObj, out _) || ackObj is not Dictionary<string, object> ackDict)
            {
                return (false, null, null, "Malformed MESH_HELLO_ACK.");
            }
            if (!LanMeshProtocol.TryReadLong(ackDict, "v", out long ackV) || ackV != LanMeshCaps.MeshProtocolVersion)
            {
                return (false, null, null, "Unsupported MESH_HELLO_ACK protocol version.");
            }
            if (LanMeshProtocol.ReadString(ackDict, "kind") != LanMeshProtocol.WireKindHelloAck)
            {
                return (false, null, null, LanMeshProtocol.ReadString(ackDict, "error"));
            }
            string serverNonce = LanMeshProtocol.ReadString(ackDict, "serverNonceHex");
            if (!LanMeshProtocol.IsSafeHexNonce(serverNonce) || !LanMeshProtocol.TryReadLong(ackDict, "timestampMs", out long serverTs))
            {
                return (false, null, null, "Invalid MESH_HELLO_ACK fields.");
            }
            if (Math.Abs(_clock.UtcNowMs - serverTs) > LanMeshCaps.HandshakeSkewMs)
            {
                return (false, null, null, "MESH_HELLO_ACK timestamp skew exceeded.");
            }
            string expectedAckMac = LanMeshProtocol.ComputeAckMacHex(longTermKey32, peerId, clientNonce, serverNonce, serverTs);
            if (!LanMeshProtocol.ConstantTimeEqualsHex(expectedAckMac, LanMeshProtocol.ReadString(ackDict, "ackMacHex")))
            {
                return (false, null, null, "MESH_HELLO_ACK authentication failed.");
            }

            LanMeshProtocol.DeriveV3SessionKeys(longTermKey32, peerId, clientNonce, serverNonce, out _, out byte[] encKey, out byte[] macKey);
            return (true, encKey, macKey, string.Empty);
        }

        private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { break; }
                catch (Exception) { break; }

                bool acquired = false;
                try
                {
                    acquired = await _clientGate.WaitAsync(0, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    SafeExecution.TryBestEffort(() => client.Close());
                    break;
                }

                if (!acquired)
                {
                    SafeExecution.TryBestEffort(() => client.Close());
                    continue;
                }

                HandleClientWithGateAsync(client, ct).SafeFireAndForget("LanMeshClient");
            }
        }

        private async Task HandleClientWithGateAsync(TcpClient client, CancellationToken listenerCt)
        {
            try
            {
                await HandleClientSessionAsync(client, listenerCt).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Bounded session fault isolation
            }
            finally
            {
                SafeExecution.TryBestEffort(() => client.Close());
                SafeExecution.TryBestEffort(() => _clientGate.Release());
            }
        }

        private async Task HandleClientSessionAsync(TcpClient client, CancellationToken listenerCt)
        {
            int frameTimeoutMs = Math.Clamp(ClientIoTimeoutMsOverride, 200, 120000);
            using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(listenerCt);
            using CancellationTokenRegistration closeReg = sessionCts.Token.Register(() => SafeExecution.TryBestEffort(() => client.Close()));
            string registeredPeerId = null;
            bool countedBinaryUpload = false;

            try
            {
                using NetworkStream stream = client.GetStream();

                // Step 1: Authenticate MESH_HELLO with per-frame timeout
                string helloRaw;
                using (var frameCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token))
                {
                    frameCts.CancelAfter(frameTimeoutMs);
                    try
                    {
                        helloRaw = await LanSyncCrypto.ReadFramedUtf8Async(stream, frameCts.Token).ConfigureAwait(false);
                    }
                    catch (Exception) { return; }
                }

                if (!MiniJson.TryDeserialize(helloRaw, out object helloObj, out _) || helloObj is not Dictionary<string, object> helloDict ||
                    !LanMeshProtocol.TryReadLong(helloDict, "v", out long helloV) || helloV != LanMeshCaps.MeshProtocolVersion ||
                    LanMeshProtocol.ReadString(helloDict, "kind") != LanMeshProtocol.WireKindHello)
                {
                    await SendPlainErrorAsync(stream, "Expected valid v3 MESH_HELLO.", sessionCts.Token).ConfigureAwait(false);
                    return;
                }

                string peerId = LanMeshProtocol.ReadString(helloDict, "peerId");
                string clientNonce = LanMeshProtocol.ReadString(helloDict, "clientNonceHex");
                string helloMac = LanMeshProtocol.ReadString(helloDict, "helloMacHex");
                if (!LanMeshProtocol.IsSafePeerId(peerId) || !LanMeshProtocol.IsSafeHexNonce(clientNonce) ||
                    !LanMeshProtocol.TryReadLong(helloDict, "timestampMs", out long clientTs))
                {
                    await SendPlainErrorAsync(stream, "Invalid MESH_HELLO parameters.", sessionCts.Token).ConfigureAwait(false);
                    return;
                }

                long nowMs = _clock.UtcNowMs;
                if (Math.Abs(nowMs - clientTs) > LanMeshCaps.HandshakeSkewMs)
                {
                    await SendPlainErrorAsync(stream, "Timestamp outside skew window.", sessionCts.Token).ConfigureAwait(false);
                    return;
                }

                byte[] ltkBytes = null;
                string sessionLtkB64 = null;
                bool binaryAllowed = false;
                string rejectReason = null;

                lock (_stateLock)
                {
                    // H2: Prune ONLY expired entries; never wipe valid nonces within HandshakeSkewMs!
                    PruneExpiredHelloNoncesLocked(nowMs);
                    string replayKey = peerId + ":" + clientNonce;
                    if (_seenHelloNonces.ContainsKey(replayKey))
                    {
                        rejectReason = "Replayed handshake nonce.";
                    }
                    else if (_seenHelloNonces.Count >= MaxTrackedHelloNonces)
                    {
                        rejectReason = "Handshake nonce table saturated; retry shortly.";
                    }
                    else
                    {
                        PairedLanPeerRecordDto peer = FindPeerLocked(peerId);
                        if (peer == null || peer.revoked)
                        {
                            rejectReason = "Unknown or revoked peer.";
                        }
                        else
                        {
                            try
                            {
                                ltkBytes = Convert.FromBase64String(peer.longTermKeyB64);
                            }
                            catch (FormatException)
                            {
                                rejectReason = "Stored peer key corrupt.";
                            }

                            if (rejectReason == null && (ltkBytes == null || ltkBytes.Length != LanSyncCrypto.MasterKeyBytes))
                            {
                                rejectReason = "Invalid stored peer key length.";
                            }
                            else if (rejectReason == null)
                            {
                                string expectedHelloMac = LanMeshProtocol.ComputeHelloMacHex(ltkBytes, peerId, clientNonce, clientTs);
                                if (!LanMeshProtocol.ConstantTimeEqualsHex(expectedHelloMac, helloMac))
                                {
                                    rejectReason = "Handshake MAC rejected.";
                                }
                                else
                                {
                                    _seenHelloNonces[replayKey] = nowMs;
                                    sessionLtkB64 = peer.longTermKeyB64;
                                    binaryAllowed = peer.binarySyncEnabled;
                                    RegisterActivePeerSessionLocked(peerId, sessionCts);
                                    registeredPeerId = peerId;
                                }
                            }
                        }
                    }
                }

                if (rejectReason != null)
                {
                    // H2: Await error frame cleanly OUTSIDE _stateLock before stream closes
                    await SendPlainErrorAsync(stream, rejectReason, sessionCts.Token).ConfigureAwait(false);
                    return;
                }

                string serverNonce = LanMeshProtocol.GenerateRandomNonceHex(16);
                long serverTs = _clock.UtcNowMs;
                string ackMac = LanMeshProtocol.ComputeAckMacHex(ltkBytes, peerId, clientNonce, serverNonce, serverTs);
                LanMeshProtocol.DeriveV3SessionKeys(ltkBytes, peerId, clientNonce, serverNonce, out _, out byte[] encKey, out byte[] macKey);

                var ackDict = new Dictionary<string, object>
                {
                    { "v", LanMeshCaps.MeshProtocolVersion },
                    { "kind", LanMeshProtocol.WireKindHelloAck },
                    { "peerId", peerId },
                    { "serverNonceHex", serverNonce },
                    { "timestampMs", serverTs },
                    { "ackMacHex", ackMac },
                    { "resumableBinaryEnabled", binaryAllowed }
                };
                await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(ackDict, false), sessionCts.Token).ConfigureAwait(false);

                // Step 2: Process authenticated v3 messages with per-frame timeout & live revocation checks (H3/M3)
                var sessionSeenNonces = new HashSet<string>(StringComparer.Ordinal);
                const int maxFramesPerSession = 512;
                for (int f = 0; f < maxFramesPerSession && !sessionCts.Token.IsCancellationRequested; f++)
                {
                    string frameRaw;
                    using (var frameCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token))
                    {
                        frameCts.CancelAfter(frameTimeoutMs);
                        try
                        {
                            frameRaw = await LanSyncCrypto.ReadFramedUtf8Async(stream, frameCts.Token).ConfigureAwait(false);
                        }
                        catch (EndOfStreamException) { break; }
                        catch (IOException) { break; }
                        catch (OperationCanceledException) { break; }
                    }

                    // H3: Live re-check of revocation / key rotation before processing EVERY frame!
                    if (!IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out bool liveBinaryAllowed))
                    {
                        break;
                    }

                    if (!MiniJson.TryDeserialize(frameRaw, out object fObj, out _) || fObj is not Dictionary<string, object> fDict)
                    {
                        break;
                    }
                    string kind = LanMeshProtocol.ReadString(fDict, "kind");
                    if (kind == LanMeshProtocol.WireKindCrdtDeltaReq)
                    {
                        if (!LanMeshProtocol.TryDecryptV3Frame(
                            fDict, encKey, macKey, kind, peerId, _clock.UtcNowMs, sessionSeenNonces,
                            out string bundleJson, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
                        {
                            break;
                        }
                        if (!CompanionBackupSerializer.TryImportJson(bundleJson, out CompanionBackupBundleDto remoteBundle, out _))
                        {
                            break;
                        }

                        // Re-check authorization right before mutating storage
                        if (!IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out _)) break;

                        CompanionBackupBundleDto merged;
                        LanSyncMergeReport report;
                        lock (_storageSyncLock)
                        {
                            CompanionBackupBundleDto local = BuildLocalBundleWithCrdtMeta();
                            merged = LanSyncMergeEngine.MergeBundles(local, remoteBundle, out report);
                            ApplyMergedBundleLocked(merged);
                        }

                        lock (_stateLock)
                        {
                            PairedLanPeerRecordDto p = FindPeerLocked(peerId);
                            if (p != null && !p.revoked && string.Equals(p.longTermKeyB64, sessionLtkB64, StringComparison.Ordinal))
                            {
                                p.lastSyncedAtUtcMs = _clock.UtcNowMs;
                                p.lastSyncWatermarkUtcMs = Math.Max(p.lastSyncWatermarkUtcMs, merged.crdtSyncMeta?.hlcUtcMs ?? _clock.UtcNowMs);
                                _peerStore.localCrdtMeta = merged.crdtSyncMeta?.Clone() ?? _peerStore.localCrdtMeta;
                                PersistPeersLocked();
                            }
                            _completedMeshSyncs++;
                            _statusText = $"Mesh synced ({report.ToSummaryString()})";
                        }

                        string mergedJson = CompanionBackupSerializer.ExportJson(merged, prettyPrint: false);
                        Dictionary<string, object> resFrame = LanMeshProtocol.EncryptV3Frame(
                            encKey, macKey, LanMeshProtocol.WireKindCrdtDeltaRes, peerId, _clock.UtcNowMs,
                            mergedJson, LanMeshProtocol.MeshRoleServerToClient);
                        await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(resFrame, false), sessionCts.Token).ConfigureAwait(false);

                        _mainThreadQueue.Enqueue(() => PublishMergedEventsOnMainThread(merged));
                    }
                    else if (kind == LanMeshProtocol.WireKindBinaryResumeQuery)
                    {
                        if (!liveBinaryAllowed) break;
                        if (!LanMeshProtocol.TryDecryptV3Frame(
                            fDict, encKey, macKey, kind, peerId, _clock.UtcNowMs, sessionSeenNonces,
                            out string qPlain, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
                        {
                            break;
                        }
                        long resumeOffset = ResolveExistingResumeOffset(qPlain);
                        var replyBody = new Dictionary<string, object> { { "resumeOffset", resumeOffset } };
                        Dictionary<string, object> rFrame = LanMeshProtocol.EncryptV3Frame(
                            encKey, macKey, LanMeshProtocol.WireKindBinaryResumeReply, peerId, _clock.UtcNowMs,
                            MiniJson.Serialize(replyBody, false), LanMeshProtocol.MeshRoleServerToClient);
                        await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(rFrame, false), sessionCts.Token).ConfigureAwait(false);
                    }
                    else if (kind == LanMeshProtocol.WireKindBinaryChunkUpload)
                    {
                        if (!liveBinaryAllowed) break;
                        if (!LanMeshProtocol.TryDecryptV3Frame(
                            fDict, encKey, macKey, kind, peerId, _clock.UtcNowMs, sessionSeenNonces,
                            out string cPlain, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
                        {
                            break;
                        }
                        if (!countedBinaryUpload)
                        {
                            Interlocked.Increment(ref _activeBinaryUploads);
                            countedBinaryUpload = true;
                        }
                        (bool chunkOk, bool completed, long nextOffset, string chunkErr) =
                            await ProcessIncomingBinaryChunkAsync(peerId, macKey, cPlain, sessionCts.Token).ConfigureAwait(false);
                        var ackBody = new Dictionary<string, object>
                        {
                            { "ok", chunkOk },
                            { "completed", completed },
                            { "nextOffset", nextOffset },
                            { "error", chunkErr ?? string.Empty }
                        };
                        Dictionary<string, object> ackFrame = LanMeshProtocol.EncryptV3Frame(
                            encKey, macKey, LanMeshProtocol.WireKindBinaryChunkAck, peerId, _clock.UtcNowMs,
                            MiniJson.Serialize(ackBody, false), LanMeshProtocol.MeshRoleServerToClient);
                        await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(ackFrame, false), sessionCts.Token).ConfigureAwait(false);
                        if (!chunkOk) break;
                    }
                    else if (kind == LanMeshProtocol.WireKindWellbeingSyncReq)
                    {
                        if (!LanMeshProtocol.TryDecryptV3Frame(
                            fDict, encKey, macKey, kind, peerId, _clock.UtcNowMs, sessionSeenNonces,
                            out string remoteWellbeingJson, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
                        {
                            break;
                        }
                        if (Encoding.UTF8.GetByteCount(remoteWellbeingJson ?? string.Empty) > LanMeshProtocol.MaxWellbeingStateJsonBytes)
                        {
                            break;
                        }
                        if (!IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out _)) break;

                        Func<string, string> mergeHandler = WellbeingStateMergeHandler;
                        Func<string> exportHandler = WellbeingStateExportHandler;
                        string mergedWellbeingJson = mergeHandler != null
                            ? mergeHandler(remoteWellbeingJson)
                            : (exportHandler != null ? exportHandler() : "{}");

                        Dictionary<string, object> wbResFrame = LanMeshProtocol.EncryptV3Frame(
                            encKey, macKey, LanMeshProtocol.WireKindWellbeingSyncRes, peerId, _clock.UtcNowMs,
                            mergedWellbeingJson ?? "{}", LanMeshProtocol.MeshRoleServerToClient);
                        await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(wbResFrame, false), sessionCts.Token).ConfigureAwait(false);
                        Action notify = WellbeingStateChangedMainThreadCallback;
                        if (notify != null) _mainThreadQueue.Enqueue(notify);
                    }
                    else if (kind == LanMeshProtocol.WireKindFlowShieldSyncReq)
                    {
                        if (!LanMeshProtocol.TryDecryptV3Frame(
                            fDict, encKey, macKey, kind, peerId, _clock.UtcNowMs, sessionSeenNonces,
                            out string remoteFlowJson, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
                        {
                            break;
                        }
                        if (Encoding.UTF8.GetByteCount(remoteFlowJson ?? string.Empty) > LanMeshProtocol.MaxFlowShieldJsonBytes)
                        {
                            break;
                        }
                        if (!IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out _)) break;

                        Func<string, string> fMerge = FlowShieldMergeHandler;
                        Func<string> fExport = FlowShieldExportHandler;
                        string mergedFlowJson = fMerge != null
                            ? fMerge(remoteFlowJson)
                            : (fExport != null ? fExport() : "{}");

                        Dictionary<string, object> flowResFrame = LanMeshProtocol.EncryptV3Frame(
                            encKey, macKey, LanMeshProtocol.WireKindFlowShieldSyncRes, peerId, _clock.UtcNowMs,
                            mergedFlowJson ?? "{}", LanMeshProtocol.MeshRoleServerToClient);
                        await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(flowResFrame, false), sessionCts.Token).ConfigureAwait(false);
                        Action notify = FlowShieldChangedMainThreadCallback;
                        if (notify != null) _mainThreadQueue.Enqueue(notify);
                    }
                    else if (kind == LanMeshProtocol.WireKindSleepBioSyncReq)
                    {
                        if (!LanMeshProtocol.TryDecryptV3Frame(
                            fDict, encKey, macKey, kind, peerId, _clock.UtcNowMs, sessionSeenNonces,
                            out string remoteSleepJson, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
                        {
                            break;
                        }
                        if (Encoding.UTF8.GetByteCount(remoteSleepJson ?? string.Empty) > LanMeshProtocol.MaxSleepBioJsonBytes)
                        {
                            break;
                        }
                        if (!IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out _)) break;

                        Func<string, string> sRecv = SleepBioReceiveHandler;
                        string ackJson = sRecv != null ? sRecv(remoteSleepJson) : "{\"accepted\":false}";

                        Dictionary<string, object> sleepResFrame = LanMeshProtocol.EncryptV3Frame(
                            encKey, macKey, LanMeshProtocol.WireKindSleepBioSyncRes, peerId, _clock.UtcNowMs,
                            ackJson ?? "{\"accepted\":false}", LanMeshProtocol.MeshRoleServerToClient);
                        await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(sleepResFrame, false), sessionCts.Token).ConfigureAwait(false);
                        Action notify = SleepBioChangedMainThreadCallback;
                        if (notify != null) _mainThreadQueue.Enqueue(notify);
                    }
                    else if (kind == LanMeshProtocol.WireKindConcertRemoteCmdReq)
                    {
                        // Fail-closed pre-decryption raw wire frame cap (<= 8 KB covers encrypted 4 KB JSON + envelope)
                        if (Encoding.UTF8.GetByteCount(frameRaw ?? string.Empty) > LanMeshProtocol.MaxConcertRemoteJsonBytes * 2)
                        {
                            break;
                        }
                        if (!LanMeshProtocol.TryDecryptV3Frame(
                            fDict, encKey, macKey, kind, peerId, _clock.UtcNowMs, sessionSeenNonces,
                            out string remoteCmdJson, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
                        {
                            break;
                        }
                        if (Encoding.UTF8.GetByteCount(remoteCmdJson ?? string.Empty) > LanMeshProtocol.MaxConcertRemoteJsonBytes)
                        {
                            break;
                        }
                        if (!IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out _)) break;

                        bool allowed = TryConsumeConcertRemoteRateSlot(peerId, _clock.UtcNowMs);
                        string ackJson;
                        if (!allowed)
                        {
                            ackJson = "{\"accepted\":false,\"error\":\"Rate limit exceeded (<= 5 cmds/sec).\"}";
                        }
                        else
                        {
                            Func<string, string, string> cHandler = ConcertRemoteCommandHandler;
                            ackJson = cHandler != null
                                ? cHandler(peerId, remoteCmdJson)
                                : "{\"accepted\":false,\"error\":\"Live Concert service unavailable.\"}";
                        }

                        Dictionary<string, object> concertResFrame = LanMeshProtocol.EncryptV3Frame(
                            encKey, macKey, LanMeshProtocol.WireKindConcertRemoteCmdRes, peerId, _clock.UtcNowMs,
                            ackJson ?? "{\"accepted\":false,\"error\":\"No response\"}", LanMeshProtocol.MeshRoleServerToClient);
                        await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(concertResFrame, false), sessionCts.Token).ConfigureAwait(false);
                        if (allowed)
                        {
                            Action notify = ConcertRemoteCommandMainThreadCallback;
                            if (notify != null) _mainThreadQueue.Enqueue(notify);
                        }
                    }
                    else if (kind == LanMeshProtocol.WireKindRealityLockSyncReq)
                    {
                        if (Encoding.UTF8.GetByteCount(frameRaw ?? string.Empty) > LanMeshProtocol.MaxRealityLockJsonBytes * 2)
                        {
                            break;
                        }
                        if (!LanMeshProtocol.TryDecryptV3Frame(
                            fDict, encKey, macKey, kind, peerId, _clock.UtcNowMs, sessionSeenNonces,
                            out string remoteRlJson, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
                        {
                            break;
                        }
                        if (Encoding.UTF8.GetByteCount(remoteRlJson ?? string.Empty) > LanMeshProtocol.MaxRealityLockJsonBytes)
                        {
                            break;
                        }
                        if (!IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out _)) break;

                        bool allowed = TryConsumeRealityLockRateSlot(peerId, _clock.UtcNowMs);
                        string ackJson;
                        if (!allowed)
                        {
                            ackJson = "{\"accepted\":false,\"error\":\"Rate limit exceeded (<= 5/sec).\"}";
                        }
                        else
                        {
                            Func<string, string, string> rlHandler = RealityLockReceiveHandler;
                            ackJson = rlHandler != null
                                ? rlHandler(peerId, remoteRlJson)
                                : "{\"accepted\":false,\"error\":\"Reality Lock service unavailable.\"}";
                        }

                        Dictionary<string, object> rlResFrame = LanMeshProtocol.EncryptV3Frame(
                            encKey, macKey, LanMeshProtocol.WireKindRealityLockSyncRes, peerId, _clock.UtcNowMs,
                            ackJson ?? "{\"accepted\":false}", LanMeshProtocol.MeshRoleServerToClient);
                        await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(rlResFrame, false), sessionCts.Token).ConfigureAwait(false);
                        if (allowed)
                        {
                            Action notify = RealityLockChangedMainThreadCallback;
                            if (notify != null) _mainThreadQueue.Enqueue(notify);
                        }
                    }
                    else if (kind == LanMeshProtocol.WireKindQuietPulseSignalReq)
                    {
                        if (Encoding.UTF8.GetByteCount(frameRaw ?? string.Empty) > LanMeshProtocol.MaxQuietPulseRequestBytes)
                        {
                            break;
                        }
                        if (!LanMeshProtocol.TryDecryptV3Frame(
                            fDict, encKey, macKey, kind, peerId, _clock.UtcNowMs, sessionSeenNonces,
                            out string remoteQpJson, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
                        {
                            break;
                        }
                        if (Encoding.UTF8.GetByteCount(remoteQpJson ?? string.Empty) > JoyfulPascal.Miyuki.Core.QuietPulseProtocol.MaxSignalJsonBytes)
                        {
                            break;
                        }
                        if (!IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out _)) break;

                        bool allowed = TryConsumeQuietPulseRateSlot(peerId, _clock.UtcNowMs);
                        string qpResJson;
                        if (!allowed)
                        {
                            qpResJson = "{\"accepted\":false,\"status\":\"rate_limited\",\"pulses\":[]}";
                        }
                        else
                        {
                            Func<string, string, string> qpHandler = QuietPulseSignalReceiveHandler;
                            qpResJson = qpHandler != null
                                ? qpHandler(peerId, remoteQpJson)
                                : "{\"accepted\":false,\"status\":\"unavailable\",\"pulses\":[]}";
                        }
                        if (Encoding.UTF8.GetByteCount(qpResJson ?? string.Empty) > JoyfulPascal.Miyuki.Core.QuietPulseProtocol.MaxResponseJsonBytes)
                        {
                            qpResJson = "{\"accepted\":false,\"status\":\"response_too_large\",\"pulses\":[]}";
                        }

                        Dictionary<string, object> qpResFrame = LanMeshProtocol.EncryptV3Frame(
                            encKey, macKey, LanMeshProtocol.WireKindQuietPulseSignalRes, peerId, _clock.UtcNowMs,
                            qpResJson ?? "{\"accepted\":false,\"status\":\"error\",\"pulses\":[]}", LanMeshProtocol.MeshRoleServerToClient);
                        await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(qpResFrame, false), sessionCts.Token).ConfigureAwait(false);
                        if (allowed && qpResJson != null && qpResJson.Contains("\"accepted\":true", StringComparison.Ordinal))
                        {
                            Action notify = QuietPulseChangedMainThreadCallback;
                            if (notify != null) _mainThreadQueue.Enqueue(notify);
                        }
                    }
                    else
                    {
                        break;
                    }
                }
            }
            finally
            {
                if (countedBinaryUpload)
                {
                    int remaining = Interlocked.Decrement(ref _activeBinaryUploads);
                    if (remaining <= 0)
                    {
                        lock (_stateLock)
                        {
                            if (!string.IsNullOrEmpty(_activeTransferSummary) && _activeTransferSummary.Contains("%", StringComparison.Ordinal))
                            {
                                _activeTransferSummary = string.Empty;
                            }
                        }
                    }
                }
                if (registeredPeerId != null)
                {
                    lock (_stateLock) UnregisterActivePeerSessionLocked(registeredPeerId, sessionCts);
                }
            }
        }

        private bool TryConsumeConcertRemoteRateSlot(string peerId, long nowUtcMs)
        {
            if (string.IsNullOrEmpty(peerId)) return false;
            lock (_concertRateGate)
            {
                if (!_concertCmdRateWindows.TryGetValue(peerId, out Queue<long> q))
                {
                    q = new Queue<long>(LiveConcertSolver.MaxRemoteCommandsPerSecond + 2);
                    _concertCmdRateWindows[peerId] = q;
                }
                long cutoff = nowUtcMs - 1000L;
                while (q.Count > 0 && q.Peek() < cutoff)
                {
                    q.Dequeue();
                }
                if (q.Count >= LiveConcertSolver.MaxRemoteCommandsPerSecond)
                {
                    return false;
                }
                q.Enqueue(nowUtcMs);
                return true;
            }
        }

        private bool TryConsumeRealityLockRateSlot(string peerId, long nowUtcMs)
        {
            if (string.IsNullOrEmpty(peerId)) return false;
            lock (_realityLockRateGate)
            {
                if (!_realityLockRateWindows.TryGetValue(peerId, out Queue<long> q))
                {
                    q = new Queue<long>(RealityLockSolver.MaxLanSyncCommandsPerSec + 2);
                    _realityLockRateWindows[peerId] = q;
                }
                long cutoff = nowUtcMs - 1000L;
                while (q.Count > 0 && q.Peek() < cutoff)
                {
                    q.Dequeue();
                }
                if (q.Count >= RealityLockSolver.MaxLanSyncCommandsPerSec)
                {
                    return false;
                }
                q.Enqueue(nowUtcMs);
                return true;
            }
        }

        private bool TryConsumeQuietPulseRateSlot(string peerId, long nowUtcMs)
        {
            if (string.IsNullOrEmpty(peerId)) return false;
            lock (_quietPulseRateGate)
            {
                if (!_quietPulseRateWindows.TryGetValue(peerId, out Queue<long> q))
                {
                    q = new Queue<long>(QuietPulseProtocol.MaxLanCommandsPerSec + 2);
                    _quietPulseRateWindows[peerId] = q;
                }
                long cutoff = nowUtcMs - 1000L;
                while (q.Count > 0 && q.Peek() < cutoff)
                {
                    q.Dequeue();
                }
                if (q.Count >= QuietPulseProtocol.MaxLanCommandsPerSec)
                {
                    return false;
                }
                q.Enqueue(nowUtcMs);
                return true;
            }
        }

        private bool IsPeerSessionStillAuthorized(string peerId, string sessionLtkB64, out bool binaryAllowed)
        {
            binaryAllowed = false;
            lock (_stateLock)
            {
                PairedLanPeerRecordDto p = FindPeerLocked(peerId);
                if (p == null || p.revoked || !string.Equals(p.longTermKeyB64, sessionLtkB64, StringComparison.Ordinal))
                {
                    return false;
                }
                binaryAllowed = p.binarySyncEnabled;
                return true;
            }
        }

        private void PruneExpiredHelloNoncesLocked(long nowMs)
        {
            if (_seenHelloNonces.Count == 0) return;
            var expired = new List<string>();
            foreach (var kvp in _seenHelloNonces)
            {
                if (Math.Abs(nowMs - kvp.Value) > LanMeshCaps.HandshakeSkewMs)
                {
                    expired.Add(kvp.Key);
                }
            }
            for (int i = 0; i < expired.Count; i++) _seenHelloNonces.Remove(expired[i]);
        }

        private void RegisterActivePeerSessionLocked(string peerId, CancellationTokenSource cts)
        {
            if (!_activePeerSessionCts.TryGetValue(peerId, out List<CancellationTokenSource> list))
            {
                list = new List<CancellationTokenSource>();
                _activePeerSessionCts[peerId] = list;
            }
            list.Add(cts);
        }

        private void UnregisterActivePeerSessionLocked(string peerId, CancellationTokenSource cts)
        {
            if (_activePeerSessionCts.TryGetValue(peerId, out List<CancellationTokenSource> list))
            {
                list.Remove(cts);
                if (list.Count == 0) _activePeerSessionCts.Remove(peerId);
            }
        }

        private List<CancellationTokenSource> DetachActivePeerSessionsLocked(string peerId)
        {
            if (_activePeerSessionCts.TryGetValue(peerId, out List<CancellationTokenSource> list))
            {
                _activePeerSessionCts.Remove(peerId);
                return list;
            }
            return null;
        }

        private static void CancelSessionsSafe(List<CancellationTokenSource> list)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                CancellationTokenSource c = list[i];
                SafeExecution.TryBestEffort(() => c?.Cancel());
            }
        }

        private long ResolveExistingResumeOffset(string queryJson)
        {
            if (!MiniJson.TryDeserialize(queryJson, out object obj, out _) || obj is not Dictionary<string, object> d) return 0L;
            string assetKind = LanMeshProtocol.ReadString(d, "assetKind");
            string assetId = LanMeshProtocol.ReadString(d, "assetId");
            string sha = LanMeshProtocol.ReadString(d, "sha256");
            if (!LanMeshCaps.IsAllowedAssetKind(assetKind) || !LanMeshProtocol.IsSafeAssetId(assetId) || !LanMeshProtocol.IsSafeSha256Hex(sha))
            {
                return 0L;
            }
            long totalBytes = LanMeshProtocol.TryReadLong(d, "totalBytes", out long tb) ? tb : LanMeshCaps.MaxBinaryAssetBytes;
            if (totalBytes <= 0 || totalBytes > LanMeshCaps.MaxBinaryAssetBytes) return 0L;
            if (!TryResolveStagingPartPath(assetId, sha, out string partPath)) return 0L;
            if (!File.Exists(partPath) || ManagedPdfTextExtractor.HasReparsePointInPath(partPath)) return 0L;
            long len = new FileInfo(partPath).Length;
            if (len < 0 || len > totalBytes || (len < totalBytes && (len % LanMeshCaps.ChunkSizeBytes) != 0L))
            {
                return 0L;
            }
            return len;
        }

        private async Task<(bool Ok, bool Completed, long NextOffset, string Error)> ProcessIncomingBinaryChunkAsync(
            string peerId,
            byte[] sessionMacKey32,
            string chunkJson,
            CancellationToken ct)
        {
            if (!MiniJson.TryDeserialize(chunkJson, out object obj, out _) || obj is not Dictionary<string, object> d)
            {
                return (false, false, 0L, "Malformed chunk JSON.");
            }
            string assetKind = LanMeshProtocol.ReadString(d, "assetKind");
            string assetId = LanMeshProtocol.ReadString(d, "assetId");
            string fileName = LanMeshProtocol.ReadString(d, "fileName");
            string sha = LanMeshProtocol.ReadString(d, "sha256");
            string payloadB64 = LanMeshProtocol.ReadString(d, "payloadB64");
            string chunkMacHex = LanMeshProtocol.ReadString(d, "chunkMacHex");
            if (!LanMeshCaps.IsAllowedAssetKind(assetKind) ||
                !LanMeshProtocol.IsSafeAssetId(assetId) ||
                !LanMeshProtocol.IsSafeAssetFileName(fileName, assetKind) ||
                !LanMeshProtocol.IsSafeSha256Hex(sha) ||
                !LanMeshProtocol.TryReadLong(d, "offset", out long offset) ||
                !LanMeshProtocol.TryReadLong(d, "totalBytes", out long totalBytes) ||
                !LanMeshProtocol.TryReadLong(d, "chunkIndex", out long chunkIdxLong))
            {
                return (false, false, 0L, "Invalid binary chunk metadata.");
            }

            long maxForKind = assetKind switch
            {
                LanMeshCaps.AssetKindPhotoDiary => MaxPhotoBinaryBytes,
                LanMeshCaps.AssetKindVrmaDance => MaxVrmaBinaryBytes,
                _ => LanMeshCaps.MaxBinaryAssetBytes
            };
            if (totalBytes <= 0 || totalBytes > maxForKind || offset < 0 || offset >= totalBytes || chunkIdxLong < 0 || chunkIdxLong > int.MaxValue)
            {
                return (false, false, 0L, "Binary chunk offset/size out of bounds.");
            }

            // M3: Enforce chunk index alignment & full ChunkSizeBytes for all non-final chunks
            if ((offset % LanMeshCaps.ChunkSizeBytes) != 0L || chunkIdxLong != (offset / LanMeshCaps.ChunkSizeBytes))
            {
                return (false, false, 0L, "Misaligned binary chunk offset/index.");
            }

            byte[] payload;
            try
            {
                payload = Convert.FromBase64String(payloadB64);
            }
            catch (FormatException)
            {
                return (false, false, 0L, "Malformed chunk payloadB64.");
            }
            bool isFinalChunk = (offset + payload.Length) == totalBytes;
            if (payload.Length == 0 || payload.Length > LanMeshCaps.ChunkSizeBytes || offset + payload.Length > totalBytes ||
                (!isFinalChunk && payload.Length != LanMeshCaps.ChunkSizeBytes))
            {
                return (false, false, 0L, "Chunk payload size violates alignment or cap.");
            }

            string expectedMac = LanMeshProtocol.ComputeChunkMacHex(
                sessionMacKey32, peerId, assetKind, assetId, fileName, sha, offset, totalBytes, (int)chunkIdxLong, payload);
            if (!LanMeshProtocol.ConstantTimeEqualsHex(expectedMac, chunkMacHex))
            {
                return (false, false, 0L, "Chunk MAC verification failed.");
            }

            if (!TryResolveStagingPartPath(assetId, sha, out string partPath))
            {
                return (false, false, 0L, "Refused unsafe staging path.");
            }

            // H4: Per-asset lock prevents concurrent upload races on the same .part file
            SemaphoreSlim assetLock = _assetTransferLocks.GetOrAdd(partPath, _ => new SemaphoreSlim(1, 1));
            await assetLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                string stagingDir = Path.GetDirectoryName(partPath);
                Directory.CreateDirectory(stagingDir);
                if (ManagedPdfTextExtractor.HasReparsePointInPath(stagingDir) ||
                    (File.Exists(partPath) && ManagedPdfTextExtractor.HasReparsePointInPath(partPath)))
                {
                    return (false, false, 0L, "Refused reparse point in binary staging directory.");
                }

                // H4: Enforce staging quota (max files + max total staging bytes)
                if (!CheckStagingQuota(stagingDir, partPath, payload.Length, out string quotaErr))
                {
                    return (false, false, 0L, quotaErr);
                }

                long currentLen = File.Exists(partPath) ? new FileInfo(partPath).Length : 0L;
                if (offset != currentLen)
                {
                    return (false, false, currentLen, $"Expected contiguous offset {currentLen}, got {offset}.");
                }

                using (var fs = new FileStream(partPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
                {
                    fs.Seek(offset, SeekOrigin.Begin);
                    fs.Write(payload, 0, payload.Length);
                    fs.Flush(flushToDisk: true);
                }

                long nextOffset = offset + payload.Length;
                lock (_stateLock)
                {
                    _binaryChunksTransferred++;
                    _activeTransferSummary = $"{fileName} ({nextOffset * 100 / totalBytes}%)";
                }

                if (nextOffset < totalBytes)
                {
                    _mainThreadQueue.Enqueue(PublishStateChanged);
                    return (true, false, nextOffset, string.Empty);
                }

                string actualSha = LanMeshProtocol.ComputeFileSha256Hex(partPath);
                if (!LanMeshProtocol.ConstantTimeEqualsHex(actualSha, sha))
                {
                    SafeExecution.TryBestEffort(() => File.Delete(partPath));
                    return (false, false, 0L, "Assembled binary SHA-256 mismatch.");
                }

                if (!ValidateCompletedBinaryAsset(partPath, assetKind, fileName, out string valErr))
                {
                    SafeExecution.TryBestEffort(() => File.Delete(partPath));
                    return (false, false, 0L, valErr);
                }

                // C3: Deterministic namespaced target {assetId}_{shortSha12}{ext} prevents arbitrary overwrite of local user files!
                if (!TryResolveNamespacedFinalAssetPath(assetKind, assetId, sha, fileName, out string finalPath))
                {
                    SafeExecution.TryBestEffort(() => File.Delete(partPath));
                    return (false, false, 0L, "Refused unsafe final asset path.");
                }

                string finalDir = Path.GetDirectoryName(finalPath);
                Directory.CreateDirectory(finalDir);
                if (ManagedPdfTextExtractor.HasReparsePointInPath(finalDir) ||
                    (File.Exists(finalPath) && ManagedPdfTextExtractor.HasReparsePointInPath(finalPath)))
                {
                    SafeExecution.TryBestEffort(() => File.Delete(partPath));
                    return (false, false, 0L, "Refused reparse point in final asset destination.");
                }

                if (File.Exists(finalPath))
                {
                    File.Replace(partPath, finalPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(partPath, finalPath);
                }

                lock (_stateLock)
                {
                    _activeTransferSummary = $"Synced {Path.GetFileName(finalPath)}";
                }
                _mainThreadQueue.Enqueue(PublishStateChanged);
                return (true, true, nextOffset, string.Empty);
            }
            finally
            {
                assetLock.Release();
            }
        }

        private void PurgeExpiredStagingParts()
        {
            SafeExecution.TryBestEffort(() =>
            {
                string stagingDir = Path.Combine(GetStorageRootDir(), StagingDirName);
                if (!Directory.Exists(stagingDir)) return;
                DateTime cutoff = DateTime.UtcNow.AddHours(-24);
                string[] parts = Directory.GetFiles(stagingDir, "*.part", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < parts.Length; i++)
                {
                    if (File.GetLastWriteTimeUtc(parts[i]) < cutoff)
                    {
                        SafeExecution.TryBestEffort(() => File.Delete(parts[i]));
                    }
                }
            });
        }

        private static bool CheckStagingQuota(string stagingDir, string currentPartPath, int incomingBytes, out string error)
        {
            error = string.Empty;
            string[] parts = Directory.GetFiles(stagingDir, "*.part", SearchOption.TopDirectoryOnly);
            bool alreadyExists = File.Exists(currentPartPath);
            if (!alreadyExists && parts.Length >= MaxStagingPartFiles)
            {
                error = $"Staging directory limit ({MaxStagingPartFiles} concurrent partial transfers) exceeded.";
                return false;
            }
            long total = incomingBytes;
            for (int i = 0; i < parts.Length; i++)
            {
                total += new FileInfo(parts[i]).Length;
            }
            if (total > MaxTotalStagingBytes)
            {
                error = $"Staging directory disk quota ({MaxTotalStagingBytes / (1024 * 1024)} MiB) exceeded.";
                return false;
            }
            return true;
        }

        /// <summary>
        /// Publicly testable validator for synced .spz/.splat/.ply, photo, and .vrma assets.
        /// Enforces full GLB v2 + VRMC_vrm_animation + zero external URI validation on .vrma (H1)
        /// and streaming header-only reads on photos (M3).
        /// </summary>
        public static bool ValidateCompletedBinaryAsset(string partPath, string assetKind, string fileName, out string error)
        {
            error = string.Empty;
            string ext = Path.GetExtension(fileName).ToLowerInvariant();
            if (assetKind == LanMeshCaps.AssetKindSplatRoom)
            {
                return GaussianSplatParser.TryValidateAssetFileByExtension(partPath, ext, out error);
            }
            if (assetKind == LanMeshCaps.AssetKindPhotoDiary)
            {
                var fi = new FileInfo(partPath);
                if (fi.Length < 16 || fi.Length > MaxPhotoBinaryBytes)
                {
                    error = "Synced photo exceeds 16 MB safety bound.";
                    return false;
                }
                int headLen = (int)Math.Min(65536L, fi.Length);
                byte[] headerBytes = new byte[headLen];
                using (var fs = new FileStream(partPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    int read = fs.Read(headerBytes, 0, headLen);
                    if (read < 16) { error = "Photo header truncated."; return false; }
                    if (read != headLen) Array.Resize(ref headerBytes, read);
                }
                return ManagedPdfTextExtractor.TryValidateDirectImageHeader(headerBytes, out _, out _, out _, out error);
            }
            if (assetKind == LanMeshCaps.AssetKindVrmaDance)
            {
                return ValidateSyncedVrmaGlb(partPath, out error);
            }
            error = "Unsupported binary asset kind.";
            return false;
        }

        /// <summary>
        /// H1: Strict GLB v2 + VRMC_vrm_animation + zero external URI validator for synced .vrma dances.
        /// </summary>
        public static bool ValidateSyncedVrmaGlb(string filePath, out string error)
        {
            error = string.Empty;
            var fi = new FileInfo(filePath);
            if (!fi.Exists || fi.Length < 20 || fi.Length > MaxVrmaBinaryBytes)
            {
                error = "Synced .vrma size out of allowed bounds (20 B .. 32 MiB).";
                return false;
            }
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] header = new byte[20];
            if (fs.Read(header, 0, 20) != 20)
            {
                error = "Truncated GLB header in .vrma.";
                return false;
            }
            uint magic = BitConverter.ToUInt32(header, 0);
            uint version = BitConverter.ToUInt32(header, 4);
            uint declaredLen = BitConverter.ToUInt32(header, 8);
            uint chunkLen = BitConverter.ToUInt32(header, 12);
            uint chunkType = BitConverter.ToUInt32(header, 16);

            if (magic != 0x46546C67u || version != 2u || declaredLen != (uint)fi.Length || chunkType != 0x4E4F534Au)
            {
                error = "Invalid GLB v2 container header or JSON chunk in .vrma.";
                return false;
            }
            if (chunkLen == 0u || chunkLen > MaxVrmaJsonChunkBytes || 20L + chunkLen > fi.Length)
            {
                error = "Invalid GLB JSON chunk length in .vrma.";
                return false;
            }

            byte[] jsonBytes = new byte[chunkLen];
            int totalRead = 0;
            while (totalRead < jsonBytes.Length)
            {
                int n = fs.Read(jsonBytes, totalRead, jsonBytes.Length - totalRead);
                if (n <= 0) break;
                totalRead += n;
            }
            if (totalRead != jsonBytes.Length)
            {
                error = "Truncated GLB JSON chunk in .vrma.";
                return false;
            }

            string jsonText = Encoding.UTF8.GetString(jsonBytes).TrimEnd('\0', ' ');
            if (!MiniJson.TryDeserialize(jsonText, out object rootObj, out string parseErr) ||
                rootObj is not Dictionary<string, object> root)
            {
                error = $"Invalid .vrma glTF JSON: {parseErr}";
                return false;
            }

            bool hasVrmaExt = false;
            if (root.TryGetValue("extensionsUsed", out object extUsedObj) && extUsedObj is List<object> extUsed)
            {
                for (int i = 0; i < extUsed.Count; i++)
                {
                    if (extUsed[i] is string s && string.Equals(s, "VRMC_vrm_animation", StringComparison.Ordinal))
                    {
                        hasVrmaExt = true;
                        break;
                    }
                }
            }
            if (!hasVrmaExt && root.TryGetValue("extensions", out object extMapObj) && extMapObj is Dictionary<string, object> extMap &&
                extMap.ContainsKey("VRMC_vrm_animation"))
            {
                hasVrmaExt = true;
            }
            if (!hasVrmaExt)
            {
                error = "Synced .vrma is missing required VRMC_vrm_animation extension.";
                return false;
            }

            // Reject any external URI on buffers[] or images[] (blocks file://, http://, ../ SSRF / local file disclosure)
            if (HasDisallowedExternalUri(root, "buffers") || HasDisallowedExternalUri(root, "images"))
            {
                error = "Synced .vrma rejected: external buffer/image URI is prohibited.";
                return false;
            }
            return true;
        }

        private static bool HasDisallowedExternalUri(Dictionary<string, object> root, string arrayKey)
        {
            if (!root.TryGetValue(arrayKey, out object arrObj) || arrObj is not List<object> arr) return false;
            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is Dictionary<string, object> item &&
                    item.TryGetValue("uri", out object uriObj) &&
                    uriObj is string uri &&
                    !string.IsNullOrWhiteSpace(uri))
                {
                    return true;
                }
            }
            return false;
        }

        private bool TryResolveStagingPartPath(string assetId, string sha256, out string partPath)
        {
            partPath = string.Empty;
            string root = GetStorageRootDir();
            if (string.IsNullOrEmpty(root) || !SafeStagingIdRegex.IsMatch(assetId) || ReservedDosNames.Contains(assetId))
            {
                return false;
            }
            string stagingDir = Path.GetFullPath(Path.Combine(root, StagingDirName));
            string shortHash = sha256.Length >= 12 ? sha256.Substring(0, 12) : sha256;
            string candidate = Path.GetFullPath(Path.Combine(stagingDir, $"{assetId}_{shortHash}.part"));
            string prefix = stagingDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            partPath = candidate;
            return true;
        }

        /// <summary>
        /// C3: Resolves the namespaced synced asset destination ({assetId}_{shortSha12}{ext}) so an incoming
        /// peer upload can NEVER overwrite an unrelated existing local file via filename collision.
        /// </summary>
        public bool TryResolveNamespacedFinalAssetPath(string assetKind, string assetId, string sha256, string fileName, out string finalPath)
        {
            finalPath = string.Empty;
            string root = GetStorageRootDir();
            string ext = Path.GetExtension(fileName).ToLowerInvariant();
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(ext) ||
                !SafeStagingIdRegex.IsMatch(assetId) || ReservedDosNames.Contains(assetId))
            {
                return false;
            }
            string subDir = assetKind switch
            {
                LanMeshCaps.AssetKindPhotoDiary => DesktopStateRepository.PhotoDiaryDirectoryName,
                LanMeshCaps.AssetKindVrmaDance => SyncedDancesDirName,
                LanMeshCaps.AssetKindSplatRoom => SyncedSplatsDirName,
                _ => string.Empty
            };
            if (subDir.Length == 0) return false;
            string shortHash = sha256.Length >= 12 ? sha256.Substring(0, 12) : sha256;
            string namespacedLeaf = $"{assetId}_{shortHash}{ext}";
            string dirFull = Path.GetFullPath(Path.Combine(root, subDir));
            string candidate = Path.GetFullPath(Path.Combine(dirFull, namespacedLeaf));
            string prefix = dirFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            finalPath = candidate;
            return true;
        }

        private string GetStorageRootDir()
        {
            if (_peerStorage != null && !string.IsNullOrWhiteSpace(_peerStorage.StorageDirectory)) return _peerStorage.StorageDirectory;
            if (_storage != null && !string.IsNullOrWhiteSpace(_storage.StorageDirectory)) return _storage.StorageDirectory;
            return CompanionStoragePaths.GetDefaultStorageDirectory();
        }

        private CompanionBackupBundleDto BuildLocalBundleWithCrdtMeta()
        {
            CompanionBackupBundleDto b = _storage != null ? _storage.ExportBackupBundle() : new CompanionBackupBundleDto();
            lock (_stateLock)
            {
                CrdtSyncMetaDto meta = _peerStore?.localCrdtMeta?.Clone() ?? CrdtSyncMetaDto.CreateDefault();
                meta.peerId = _peerStore?.localPeerId ?? "desktop_local";
                meta.hlcUtcMs = Math.Max(meta.hlcUtcMs, _clock.UtcNowMs);
                b.crdtSyncMeta = meta;
            }
            return b;
        }

        private void ApplyMergedBundleLocked(CompanionBackupBundleDto merged)
        {
            if (_storage is DesktopStateRepository repo)
            {
                repo.ApplyBackupBundle(merged, publishEvents: false, resetMcpReadOnlyGrants: false);
            }
            else
            {
                _storage?.ApplyBackupBundle(merged);
            }
        }

        private void PublishMergedEventsOnMainThread(CompanionBackupBundleDto merged)
        {
            if (_storage != null && _eventBus != null && merged != null)
            {
                _eventBus.Publish(new SettingsUpdatedEvent(merged.settings.Clone(), merged.desktopSettings.Clone()));
                _eventBus.Publish(new TasksAndRemindersUpdatedEvent(_storage.LoadTasksAndReminders()));
                _eventBus.Publish(new QuickNotesUpdatedEvent(_storage.LoadQuickNotes(includeDeleted: false)));
                _eventBus.Publish(new MemoryMindMapUpdatedEvent(merged.memoryBlocks));
                if (merged.companionBondState != null)
                {
                    _eventBus.Publish(new CompanionBondStateChangedEvent(merged.companionBondState.Clone(), isExternalSync: true));
                }
            }
            PublishStateChanged();
        }

        private static async Task SendPlainErrorAsync(NetworkStream stream, string message, CancellationToken ct)
        {
            var err = new Dictionary<string, object>
            {
                { "v", LanMeshCaps.MeshProtocolVersion },
                { "kind", LanMeshProtocol.WireKindMeshError },
                { "error", message ?? "Mesh error." }
            };
            await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(err, false), ct).ConfigureAwait(false);
        }

        private PairedLanPeerRecordDto FindPeerLocked(string peerId)
        {
            if (_peerStore?.peers == null) return null;
            for (int i = 0; i < _peerStore.peers.Count; i++)
            {
                if (_peerStore.peers[i] != null && string.Equals(_peerStore.peers[i].peerId, peerId, StringComparison.Ordinal))
                {
                    return _peerStore.peers[i];
                }
            }
            return null;
        }

        private void PersistPeersLocked()
        {
            _peerStorage?.SavePairedLanPeers(_peerStore);
        }

        private void PublishStateChanged()
        {
            _eventBus?.Publish(new LanMeshStateChangedEvent(
                IsListening,
                AutoMeshEnabled,
                ActivePeerCount,
                BoundEndpoint,
                StatusText,
                CompletedMeshSyncs,
                BinaryChunksTransferred,
                ActiveTransferSummary));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            StopMeshListener(null);
            SafeExecution.TryBestEffort(() => _clientGate.Dispose());
            foreach (var kvp in _assetTransferLocks)
            {
                SafeExecution.TryBestEffort(() => kvp.Value.Dispose());
            }
            _assetTransferLocks.Clear();
        }
    }
}
