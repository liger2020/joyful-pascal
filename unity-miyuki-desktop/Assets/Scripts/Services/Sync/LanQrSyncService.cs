using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using UnityEngine;

namespace JoyfulPascal.Desktop.Sync
{
    public readonly struct LanSyncStateChangedEvent
    {
        public readonly bool IsListening;
        public readonly string PairingUri;
        public readonly long ExpiresAtUtcMs;
        public readonly string StatusText;
        public readonly int CompletedSyncCount;
        public readonly LanSyncMergeReport LastReport;

        public LanSyncStateChangedEvent(
            bool isListening,
            string pairingUri,
            long expiresAtUtcMs,
            string statusText,
            int completedSyncCount,
            LanSyncMergeReport lastReport)
        {
            IsListening = isListening;
            PairingUri = pairingUri ?? string.Empty;
            ExpiresAtUtcMs = expiresAtUtcMs;
            StatusText = statusText ?? string.Empty;
            CompletedSyncCount = completedSyncCount;
            LastReport = lastReport;
        }
    }

    /// <summary>
    /// Encrypted LAN QR Sync service hosting an ephemeral TCP listener on demand (zero open sockets when idle).
    /// Performs Encrypt-then-MAC envelope authentication, DTO v2 merge, and queues Unity EventBus UI refreshes to Tick().
    /// </summary>
    public sealed class LanQrSyncService : ICompanionModule, IDisposable
    {
        public const int DefaultPairingTtlSeconds = 300;
        public const int MaxConcurrentClients = 4;
        public const int MaxConcurrentClientsPerIp = 2;
        public const int ClientIoTimeoutMs = 10000;
        public const int DefaultPreAuthHandshakeTimeoutMs = 3000;

        public int ClientIoTimeoutMsOverride { get; set; } = ClientIoTimeoutMs;
        public int PreAuthHandshakeTimeoutMsOverride { get; set; } = DefaultPreAuthHandshakeTimeoutMs;
        public int MaxClientsPerIpOverride { get; set; } = MaxConcurrentClientsPerIp;

        private readonly object _sessionLock = new object();
        private readonly object _storageSyncLock = new object();
        private readonly ConcurrentQueue<Action> _mainThreadQueue = new ConcurrentQueue<Action>();

        private CompanionEventBus _eventBus;
        private ISystemClock _clock;
        private ICompanionStorage _storage;

        private TcpListener _listener;
        private CancellationTokenSource _acceptCts;
        private LanSyncSession _activeSession;
        private Texture2D _qrTexture;

        private string _statusText = "Idle — Click Start QR Session";
        private int _completedSyncCount;
        private LanSyncMergeReport _lastReport;
        private string _displayPairingUri = string.Empty;
        private bool _initialized;
        private bool _disposed;

        public Func<string, string, string> QrUriEnricher { get; set; }
        public Action<string, byte[], string> OnPairingSyncSucceeded { get; set; }

        public string ModuleId => nameof(LanQrSyncService);
        public bool IsListening
        {
            get { lock (_sessionLock) return _listener != null && _activeSession != null; }
        }
        public LanSyncSession ActiveSession
        {
            get { lock (_sessionLock) return _activeSession; }
        }
        public string PairingUri
        {
            get
            {
                lock (_sessionLock)
                {
                    if (_activeSession == null) return string.Empty;
                    return !string.IsNullOrEmpty(_displayPairingUri) ? _displayPairingUri : _activeSession.PairingUri;
                }
            }
        }
        public long ExpiresAtUtcMs => ActiveSession?.ExpiresAtUtcMs ?? 0L;
        public Texture2D QrTexture => _qrTexture;
        public string StatusText => _statusText;
        public int CompletedSyncCount => _completedSyncCount;
        public LanSyncMergeReport LastReport => _lastReport;

        public void Initialize(CompanionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            _eventBus = context.EventBus;
            _clock = context.Clock ?? new SystemClock();
            context.TryGetService(out _storage);
            _initialized = true;
            _disposed = false;
            PublishStateChanged();
        }

        public void Tick(float deltaTime)
        {
            if (!_initialized || _disposed) return;

            while (_mainThreadQueue.TryDequeue(out Action action))
            {
                try
                {
                    action?.Invoke();
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[LanQrSyncService] Main-thread callback warning: {ex.Message}");
                }
            }

            LanSyncSession session = ActiveSession;
            if (session != null && NowUtcMs() > session.ExpiresAtUtcMs)
            {
                StopPairingSession("Pairing session expired.");
            }
        }

        public void Shutdown()
        {
            Dispose();
        }

        public void Dispose()
        {
            lock (_sessionLock)
            {
                if (_disposed) return;
                _disposed = true;
                _initialized = false;
            }
            StopPairingSession("Stopped.");
        }

        public LanSyncSession StartPairingSession(
            int ttlSeconds = DefaultPairingTtlSeconds,
            IPAddress bindAddressOverride = null,
            string advertisedHostOverride = null)
        {
            lock (_sessionLock)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(LanQrSyncService));
            }

            StopPairingSession();

            int safeTtl = Math.Clamp(ttlSeconds, 30, 3600);
            string host = string.IsNullOrWhiteSpace(advertisedHostOverride)
                ? LanSyncCrypto.DiscoverBestLanIpv4Address()
                : advertisedHostOverride.Trim();

            if (!LanIpValidator.IsAllowedPrivateLanOrLoopback(host))
            {
                throw new InvalidOperationException($"Refusing to advertise disallowed host '{host}'.");
            }

            IPAddress bindAddr = bindAddressOverride
                ?? (LanIpValidator.TryParseAllowedAddress(host, out IPAddress selectedAddr) ? selectedAddr : IPAddress.Loopback);
            var listener = new TcpListener(bindAddr, 0);
            CancellationTokenSource cts = null;
            Texture2D newTex = null;
            TcpListener displacedListener = null;
            CancellationTokenSource displacedCts = null;
            Texture2D displacedTex = null;
            LanSyncSession session;
            CancellationToken acceptToken;
            bool committed = false;

            try
            {
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;

                byte[] masterKey = LanSyncCrypto.GenerateRandomBytes(LanSyncCrypto.MasterKeyBytes);
                string sessionId = Guid.NewGuid().ToString("N").Substring(0, 16);
                long expiresAt = NowUtcMs() + safeTtl * 1000L;

                session = new LanSyncSession(host, port, sessionId, masterKey, expiresAt);
                string displayUri = QrUriEnricher != null ? QrUriEnricher(session.PairingUri, sessionId) : session.PairingUri;
                if (string.IsNullOrWhiteSpace(displayUri) || Encoding.UTF8.GetByteCount(displayUri) > 250)
                {
                    displayUri = session.PairingUri;
                }
                bool[,] qrModules = QrMatrixEncoder.EncodeUtf8(displayUri, out _);
                newTex = QrMatrixEncoder.RenderToTexture2D(qrModules, pixelsPerModule: 6, quietZone: 4);

                cts = new CancellationTokenSource();
                lock (_sessionLock)
                {
                    if (_disposed)
                    {
                        throw new ObjectDisposedException(nameof(LanQrSyncService));
                    }

                    displacedListener = _listener;
                    displacedCts = _acceptCts;
                    displacedTex = _qrTexture;

                    _listener = listener;
                    _activeSession = session;
                    _displayPairingUri = displayUri;
                    _acceptCts = cts;
                    _qrTexture = newTex;
                    _statusText = $"Listening on {host}:{port} • Encrypted LAN Sync";
                    acceptToken = cts.Token;
                    committed = true;
                }
            }
            finally
            {
                if (!committed)
                {
                    SafeExecution.TryBestEffort(() => listener.Stop());
                    SafeExecution.TryBestEffort(() => cts?.Dispose());
                    if (newTex != null) DestroyTextureSafe(newTex);
                }
            }

            if (displacedCts != null)
            {
                SafeExecution.TryBestEffort(() => displacedCts.Cancel());
                SafeExecution.TryBestEffort(() => displacedCts.Dispose());
            }
            if (displacedListener != null)
            {
                SafeExecution.TryBestEffort(() => displacedListener.Stop());
            }
            if (displacedTex != null)
            {
                DestroyTextureSafe(displacedTex);
            }

            Task.Run(() => AcceptLoopAsync(listener, session, acceptToken))
                .SafeFireAndForget("LanQrSyncService.AcceptLoop");
            PublishStateChanged();
            return session;
        }

        public void StopPairingSession(string statusOverride = null)
        {
            TcpListener listenerToStop;
            CancellationTokenSource ctsToCancel;
            Texture2D texToDestroy;

            lock (_sessionLock)
            {
                listenerToStop = _listener;
                ctsToCancel = _acceptCts;
                texToDestroy = _qrTexture;

                _listener = null;
                _activeSession = null;
                _displayPairingUri = string.Empty;
                _acceptCts = null;
                _qrTexture = null;
                _statusText = string.IsNullOrWhiteSpace(statusOverride)
                    ? "Idle — Click Start QR Session"
                    : statusOverride;
            }

            if (ctsToCancel != null)
            {
                SafeExecution.TryBestEffort(() => ctsToCancel.Cancel());
                SafeExecution.TryBestEffort(() => ctsToCancel.Dispose());
            }

            if (listenerToStop != null)
            {
                SafeExecution.TryBestEffort(() => listenerToStop.Stop());
            }

            if (texToDestroy != null)
            {
                DestroyTextureSafe(texToDestroy);
            }

            if (_initialized && !_disposed)
            {
                PublishStateChanged();
            }
        }

        public bool ExportEncryptedSyncFile(string filePath, byte[] masterKey32, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(filePath))
            {
                error = "Output path is empty.";
                return false;
            }
            if (_storage == null)
            {
                error = "Storage service unavailable.";
                return false;
            }
            if (masterKey32 == null || masterKey32.Length != LanSyncCrypto.MasterKeyBytes)
            {
                error = "Master key must be 32 bytes.";
                return false;
            }

            try
            {
                CompanionBackupBundleDto bundle = _storage.ExportBackupBundle();
                string json = CompanionBackupSerializer.ExportJson(bundle, prettyPrint: false);
                LanSyncEnvelope env = LanSyncCrypto.EncryptEnvelope(
                    masterKey32,
                    "offline_file_v2",
                    LanSyncCrypto.DirectionDesktopToClient,
                    NowUtcMs(),
                    json);
                AtomicFileHelper.WriteAllTextAtomic(filePath, env.ToJson(), AtomicFileHelper.Utf8NoBom);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public bool ImportEncryptedSyncFile(
            string filePath,
            byte[] masterKey32,
            out LanSyncMergeReport report,
            out string error)
        {
            report = null;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                error = "Sync file not found.";
                return false;
            }
            if (_storage == null)
            {
                error = "Storage service unavailable.";
                return false;
            }

            try
            {
                var info = new FileInfo(filePath);
                if (info.Length <= 0 || info.Length > LanSyncCrypto.MaxFrameBytes)
                {
                    error = "Sync file exceeds allowed size limits.";
                    return false;
                }

                string envelopeJson = File.ReadAllText(filePath, Encoding.UTF8);
                if (!LanSyncCrypto.TryDecryptEnvelope(
                    masterKey32,
                    "offline_file_v2",
                    LanSyncCrypto.DirectionDesktopToClient,
                    envelopeJson,
                    NowUtcMs(),
                    out string plainJson,
                    out error,
                    maxSkewMs: -1L))
                {
                    return false;
                }

                if (!CompanionBackupSerializer.TryImportJson(plainJson, out CompanionBackupBundleDto remoteBundle, out error))
                {
                    return false;
                }

                lock (_storageSyncLock)
                {
                    CompanionBackupBundleDto local = _storage.ExportBackupBundle();
                    CompanionBackupBundleDto merged = LanSyncMergeEngine.MergeBundles(local, remoteBundle, out report);
                    if (_storage is DesktopStateRepository repo)
                    {
                        repo.ApplyBackupBundle(merged, publishEvents: true, resetMcpReadOnlyGrants: false);
                    }
                    else
                    {
                        _storage.ApplyBackupBundle(merged);
                    }
                }

                _completedSyncCount++;
                _lastReport = report;
                _statusText = report.ToSummaryString();
                PublishStateChanged();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static string NormalizeRemoteIpKey(IPAddress address)
        {
            if (address == null) return "unknown";
            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }
            return address.ToString();
        }

        private static void ReleasePerIpSlot(object perIpGate, Dictionary<string, int> activeClientsByIp, string remoteIp)
        {
            if (string.IsNullOrEmpty(remoteIp)) return;
            lock (perIpGate)
            {
                if (activeClientsByIp.TryGetValue(remoteIp, out int c))
                {
                    if (c <= 1) activeClientsByIp.Remove(remoteIp);
                    else activeClientsByIp[remoteIp] = c - 1;
                }
            }
        }

        private async Task AcceptLoopAsync(TcpListener listener, LanSyncSession session, CancellationToken ct)
        {
            using var clientGate = new SemaphoreSlim(MaxConcurrentClients, MaxConcurrentClients);
            var perIpGate = new object();
            var activeClientsByIp = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var activeClientTasks = new ConcurrentDictionary<Task, byte>();
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    TcpClient client = null;
                    string remoteIp = null;
                    bool ipSlotAcquired = false;
                    bool gateAcquired = false;
                    try
                    {
                        client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                        remoteIp = NormalizeRemoteIpKey((client.Client?.RemoteEndPoint as IPEndPoint)?.Address);
                        int perIpCap = Math.Max(1, MaxClientsPerIpOverride);

                        lock (perIpGate)
                        {
                            activeClientsByIp.TryGetValue(remoteIp, out int ipCount);
                            if (ipCount < perIpCap)
                            {
                                activeClientsByIp[remoteIp] = ipCount + 1;
                                ipSlotAcquired = true;
                            }
                        }
                        if (!ipSlotAcquired)
                        {
                            SafeExecution.TryBestEffort(() => client.Close());
                            continue;
                        }

                        gateAcquired = await clientGate.WaitAsync(0, ct).ConfigureAwait(false);
                        if (!gateAcquired)
                        {
                            ReleasePerIpSlot(perIpGate, activeClientsByIp, remoteIp);
                            ipSlotAcquired = false;
                            SafeExecution.TryBestEffort(() => client.Close());
                            continue;
                        }

                        TcpClient acceptedClient = client;
                        string acceptedIp = remoteIp;
                        client = null;
                        ipSlotAcquired = false;
                        gateAcquired = false;
                        Task clientTask;
                        try
                        {
                            clientTask = Task.Run(() => HandleClientWithGateAsync(acceptedClient, session, clientGate, perIpGate, activeClientsByIp, acceptedIp, ct));
                        }
                        catch
                        {
                            SafeExecution.TryBestEffort(() => acceptedClient.Close());
                            SafeExecution.TryBestEffort(() => clientGate.Release());
                            ReleasePerIpSlot(perIpGate, activeClientsByIp, acceptedIp);
                            throw;
                        }
                        activeClientTasks.TryAdd(clientTask, 0);
                        _ = clientTask.ContinueWith(
                            t => activeClientTasks.TryRemove(t, out _),
                            CancellationToken.None,
                            TaskContinuationOptions.ExecuteSynchronously,
                            TaskScheduler.Default);
                        clientTask.SafeFireAndForget("LanQrSyncService.HandleClient");
                    }
                    catch (OperationCanceledException)
                    {
                        client?.Dispose();
                        break;
                    }
                    catch (ObjectDisposedException)
                    {
                        client?.Dispose();
                        break;
                    }
                    catch (SocketException)
                    {
                        client?.Dispose();
                        if (ct.IsCancellationRequested) break;
                    }
                    catch (Exception ex)
                    {
                        client?.Dispose();
                        if (!ct.IsCancellationRequested)
                        {
                            EnqueueStatusUpdate($"Accept error: {ex.Message}");
                        }
                    }
                    finally
                    {
                        if (gateAcquired) SafeExecution.TryBestEffort(() => clientGate.Release());
                        if (ipSlotAcquired) ReleasePerIpSlot(perIpGate, activeClientsByIp, remoteIp);
                    }
                }
            }
            finally
            {
                var remaining = new List<Task>();
                foreach (var kvp in activeClientTasks)
                {
                    if (kvp.Key != null && !kvp.Key.IsCompleted)
                    {
                        remaining.Add(kvp.Key);
                    }
                }
                if (remaining.Count > 0)
                {
                    try
                    {
                        await Task.WhenAny(Task.WhenAll(remaining), Task.Delay(2000)).ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        // Faults are already isolated per client handler
                    }
                }
            }
        }

        private async Task HandleClientWithGateAsync(
            TcpClient client,
            LanSyncSession session,
            SemaphoreSlim clientGate,
            object perIpGate,
            Dictionary<string, int> activeClientsByIp,
            string remoteIp,
            CancellationToken ct)
        {
            try
            {
                await HandleClientAsync(client, session, ct).ConfigureAwait(false);
            }
            finally
            {
                SafeExecution.TryBestEffort(() => clientGate.Release());
                lock (perIpGate)
                {
                    if (activeClientsByIp.TryGetValue(remoteIp, out int c))
                    {
                        if (c <= 1) activeClientsByIp.Remove(remoteIp);
                        else activeClientsByIp[remoteIp] = c - 1;
                    }
                }
            }
        }

        private async Task HandleClientAsync(TcpClient client, LanSyncSession session, CancellationToken ct)
        {
            using (client)
            {
                if (ct.IsCancellationRequested) return;

                CancellationTokenSource ioCts;
                try
                {
                    ioCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                int ioTimeoutMs = Math.Max(50, ClientIoTimeoutMsOverride);
                int preAuthTimeoutMs = Math.Min(Math.Clamp(PreAuthHandshakeTimeoutMsOverride, 50, 30000), ioTimeoutMs);
                using (ioCts)
                {
                    // SEC-06: Enforce shorter pre-auth timeout while waiting for initial encrypted pairing envelope.
                    ioCts.CancelAfter(preAuthTimeoutMs);
                    CancellationToken ioCt = ioCts.Token;
                    using (CancellationTokenRegistration cancelReg = ioCt.Register(() => SafeExecution.TryBestEffort(() => client.Close())))
                    {
                        try
                        {
                            client.ReceiveTimeout = preAuthTimeoutMs;
                            client.SendTimeout = ioTimeoutMs;
                            using NetworkStream stream = client.GetStream();

                            string reqEnvelopeJson = await LanSyncCrypto.ReadFramedUtf8Async(stream, ioCt).ConfigureAwait(false);
                            long nowMs = NowUtcMs();

                            if (!session.TryDecryptClientFrame(reqEnvelopeJson, nowMs, out string remoteBundleJson, out string decErr))
                            {
                                EnqueueStatusUpdate($"Rejected LAN packet: {decErr}");
                                return;
                            }

                            // Upgrade to full I/O timeout once the pairing envelope MAC/decrypt succeeds.
                            ioCts.CancelAfter(ioTimeoutMs);
                            client.ReceiveTimeout = ioTimeoutMs;

                            if (!CompanionBackupSerializer.TryImportJson(remoteBundleJson, out CompanionBackupBundleDto remoteBundle, out string parseErr))
                            {
                                EnqueueStatusUpdate($"Rejected bundle JSON: {parseErr}");
                                return;
                            }

                            CompanionBackupBundleDto merged;
                            LanSyncMergeReport report;
                            lock (_storageSyncLock)
                            {
                                CompanionBackupBundleDto localBundle = _storage != null
                                    ? _storage.ExportBackupBundle()
                                    : new CompanionBackupBundleDto();
                                merged = LanSyncMergeEngine.MergeBundles(localBundle, remoteBundle, out report);

                                if (_storage is DesktopStateRepository repo)
                                {
                                    // Persist atomically under repository lock without touching Unity UI on background thread
                                    repo.ApplyBackupBundle(merged, publishEvents: false, resetMcpReadOnlyGrants: false);
                                }
                                else
                                {
                                    _storage?.ApplyBackupBundle(merged);
                                }
                            }

                            string mergedJson = CompanionBackupSerializer.ExportJson(merged, prettyPrint: false);
                            LanSyncEnvelope replyEnv = session.EncryptDesktopReply(mergedJson, NowUtcMs());
                            await LanSyncCrypto.WriteFramedUtf8Async(stream, replyEnv.ToJson(), ioCt).ConfigureAwait(false);

                            string remoteIp = (client.Client?.RemoteEndPoint as IPEndPoint)?.Address?.ToString() ?? string.Empty;
                            string completedSessionId = session.SessionId;
                            byte[] keyCopy = new byte[session.MasterKey.Length];
                            Buffer.BlockCopy(session.MasterKey, 0, keyCopy, 0, keyCopy.Length);

                            _mainThreadQueue.Enqueue(() =>
                            {
                                // BP-01: Run pairing enrollment, UI EventBus notifications, and auto-mesh
                                // listener startup strictly on Unity's main thread (drained via Tick()).
                                Action<string, byte[], string> onPaired = OnPairingSyncSucceeded;
                                if (onPaired != null)
                                {
                                    try
                                    {
                                        onPaired(completedSessionId, keyCopy, remoteIp);
                                    }
                                    catch (Exception ex)
                                    {
                                        Debug.LogWarning($"[LanQrSyncService] OnPairingSyncSucceeded callback warning: {ex.Message}");
                                    }
                                }

                                _completedSyncCount++;
                                _lastReport = report;
                                _statusText = report.ToSummaryString();

                                if (_storage is DesktopStateRepository && _eventBus != null)
                                {
                                    TasksAndRemindersStateDto fullTasks = _storage.LoadTasksAndReminders();
                                    IReadOnlyList<QuickNoteDto> activeNotes = _storage.LoadQuickNotes(includeDeleted: false);
                                    _eventBus.Publish(new SettingsUpdatedEvent(merged.settings.Clone(), merged.desktopSettings.Clone()));
                                    _eventBus.Publish(new TasksAndRemindersUpdatedEvent(fullTasks));
                                    _eventBus.Publish(new QuickNotesUpdatedEvent(activeNotes));
                                    _eventBus.Publish(new MemoryMindMapUpdatedEvent(merged.memoryBlocks));
                                    if (merged.companionBondState != null)
                                    {
                                        _eventBus.Publish(new CompanionBondStateChangedEvent(
                                            merged.companionBondState.Clone(),
                                            isExternalSync: true));
                                    }
                                    RagKnowledgeStoreDto ragStore = _storage.LoadRagKnowledgeStore();
                                    int totalChunks = 0;
                                    for (int i = 0; i < ragStore.documents.Count; i++)
                                    {
                                        totalChunks += ragStore.documents[i]?.chunks?.Count ?? 0;
                                    }
                                    _eventBus.Publish(new RagIndexUpdatedEvent(
                                        ragStore.documents.Count,
                                        totalChunks,
                                        ragStore.ragChatContextEnabled,
                                        $"Synced {ragStore.fsrsCards.Count} FSRS cards."));
                                    ScrapbookStateDto syncedScrapbook = _storage.LoadScrapbookState();
                                    _eventBus.Publish(new ScrapbookStateUpdatedEvent(
                                        syncedScrapbook.Clone(),
                                        "Synced Living Memory Scrapbook state.",
                                        isExternalSync: true));
                                    PhotoWallStateDto syncedPhotoWall = _storage.LoadPhotoWallState();
                                    _eventBus.Publish(new Creative.PhotoWallStateUpdatedEvent(
                                        syncedPhotoWall.Clone(),
                                        "Synced Living Photo-Wall state.",
                                        isExternalSync: true));
                                    WardrobeStudioStateDto syncedWardrobe = _storage.LoadWardrobeStudioState();
                                    _eventBus.Publish(new WardrobeStudioStateUpdatedEvent(
                                        syncedWardrobe.Clone(),
                                        "Synced Wardrobe 2.0 & Live Fabric Studio state.",
                                        isExternalSync: true));
                                    SocraticDebateStateDto syncedDebate = _storage.LoadSocraticDebateState();
                                    _eventBus.Publish(new SocraticDebateStateUpdatedEvent(
                                        syncedDebate.Clone(),
                                        "Synced Socratic Chalkboard Debate state.",
                                        isExternalSync: true));
                                }

                                PublishStateChanged();
                            });
                        }
                        catch (OperationCanceledException)
                        {
                            // Expected during per-client I/O timeout or stop/shutdown
                        }
                        catch (Exception ex)
                        {
                            if (!ioCt.IsCancellationRequested)
                            {
                                EnqueueStatusUpdate($"Sync error: {ex.Message}");
                            }
                        }
                    }
                }
            }
        }

        private void EnqueueStatusUpdate(string message)
        {
            _mainThreadQueue.Enqueue(() =>
            {
                _statusText = message ?? string.Empty;
                PublishStateChanged();
            });
        }

        private void PublishStateChanged()
        {
            LanSyncSession s = ActiveSession;
            _eventBus?.Publish(new LanSyncStateChangedEvent(
                s != null,
                s?.PairingUri ?? string.Empty,
                s?.ExpiresAtUtcMs ?? 0L,
                _statusText,
                _completedSyncCount,
                _lastReport));
        }

        private long NowUtcMs()
        {
            return _clock != null ? _clock.UtcNowMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        private static void DestroyTextureSafe(Texture2D tex)
        {
            if (tex == null) return;
            try
            {
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(tex);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(tex);
                }
            }
            catch (Exception)
            {
                // Ignore if invoked off-thread during teardown
            }
        }
    }
}
