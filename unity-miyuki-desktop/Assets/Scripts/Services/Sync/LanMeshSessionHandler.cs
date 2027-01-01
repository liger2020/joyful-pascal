using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Sync
{
    /// <summary>
    /// Handles authenticated v3 LAN mesh client sessions, per-peer rate limiting, and
    /// resumable 256 KB binary staging/verification on behalf of <see cref="LanContinuousMeshSyncService"/>.
    /// </summary>
    internal sealed class LanMeshSessionHandler : IDisposable
    {
        private readonly LanContinuousMeshSyncService _owner;
        private readonly object _concertRateGate = new object();
        private readonly Dictionary<string, Queue<long>> _concertCmdRateWindows =
            new Dictionary<string, Queue<long>>(StringComparer.Ordinal);
        private readonly object _realityLockRateGate = new object();
        private readonly Dictionary<string, Queue<long>> _realityLockRateWindows =
            new Dictionary<string, Queue<long>>(StringComparer.Ordinal);
        private readonly object _quietPulseRateGate = new object();
        private readonly Dictionary<string, Queue<long>> _quietPulseRateWindows =
            new Dictionary<string, Queue<long>>(StringComparer.Ordinal);
        private sealed class RefCountedAssetLock
        {
            public readonly SemaphoreSlim Semaphore = new SemaphoreSlim(1, 1);
            public int RefCount;
            public bool Disposed;
        }

        private readonly object _assetLocksGate = new object();
        private readonly Dictionary<string, RefCountedAssetLock> _assetTransferLocks =
            new Dictionary<string, RefCountedAssetLock>(StringComparer.OrdinalIgnoreCase);
        private bool _disposed;

        private int _activeBinaryUploads;

        public bool IsBinaryTransferInProgress => Volatile.Read(ref _activeBinaryUploads) > 0;
        public int ActiveAssetTransferLockCount { get { lock (_assetLocksGate) return _assetTransferLocks.Count; } }

        public LanMeshSessionHandler(LanContinuousMeshSyncService owner)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        }

        public void ClearPeerRateWindows(string peerId)
        {
            if (string.IsNullOrEmpty(peerId)) return;
            lock (_concertRateGate) _concertCmdRateWindows.Remove(peerId);
            lock (_realityLockRateGate) _realityLockRateWindows.Remove(peerId);
            lock (_quietPulseRateGate) _quietPulseRateWindows.Remove(peerId);
        }

        public async Task HandleClientSessionAsync(
            TcpClient client,
            CancellationToken listenerCt,
            Func<CancellationToken, Task<bool>> onAuthenticatedAsync = null)
        {
            int frameTimeoutMs = Math.Clamp(_owner.ClientIoTimeoutMsOverride, 200, 120000);
            int preAuthTimeoutMs = Math.Min(Math.Clamp(_owner.PreAuthHandshakeTimeoutMsOverride, 50, 30000), frameTimeoutMs);
            using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(listenerCt);
            using CancellationTokenRegistration closeReg = sessionCts.Token.Register(() => SafeExecution.TryBestEffort(() => client.Close()));
            string registeredPeerId = null;
            bool countedBinaryUpload = false;

            try
            {
                using NetworkStream stream = client.GetStream();

                // Step 1: Authenticate MESH_HELLO with shorter pre-auth timeout (SEC-06)
                (bool hsOk, string peerId, string sessionLtkB64, byte[] encKey, byte[] macKey) =
                    await AuthenticateHelloHandshakeAsync(stream, preAuthTimeoutMs, sessionCts, onAuthenticatedAsync).ConfigureAwait(false);
                registeredPeerId = peerId;
                if (!hsOk) return;

                // Step 2: Process authenticated v3 messages with per-frame timeout & live revocation checks (H3/M3)
                var sessionSeenNonces = new HashSet<string>(StringComparer.Ordinal);
                const int maxFramesPerSession = 512;
                Action markBinaryUploadActive = () =>
                {
                    if (!countedBinaryUpload)
                    {
                        Interlocked.Increment(ref _activeBinaryUploads);
                        countedBinaryUpload = true;
                    }
                };

                for (int f = 0; f < maxFramesPerSession && !sessionCts.Token.IsCancellationRequested; f++)
                {
                    string frameRaw;
                    int frameReadCompleted = 0;
                    using (var frameCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token))
                    using (frameCts.Token.Register(() =>
                    {
                        if (Volatile.Read(ref frameReadCompleted) == 0)
                        {
                            SafeExecution.TryBestEffort(() => sessionCts.Cancel());
                        }
                    }))
                    {
                        frameCts.CancelAfter(frameTimeoutMs);
                        try
                        {
                            frameRaw = await LanSyncCrypto.ReadFramedUtf8Async(stream, frameCts.Token).ConfigureAwait(false);
                            Interlocked.Exchange(ref frameReadCompleted, 1);
                        }
                        catch (EndOfStreamException) { break; }
                        catch (IOException) { break; }
                        catch (ObjectDisposedException) { break; }
                        catch (OperationCanceledException) { break; }
                    }

                    // H3: Live re-check of revocation / key rotation before processing EVERY frame!
                    if (!_owner.IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out bool liveBinaryAllowed))
                    {
                        break;
                    }

                    if (!MiniJson.TryDeserialize(frameRaw, out object fObj, out _) || fObj is not Dictionary<string, object> fDict)
                    {
                        break;
                    }

                    bool keepAlive = await DispatchAuthenticatedFrameAsync(
                        stream,
                        peerId,
                        sessionLtkB64,
                        liveBinaryAllowed,
                        encKey,
                        macKey,
                        sessionSeenNonces,
                        frameRaw,
                        fDict,
                        markBinaryUploadActive,
                        sessionCts.Token).ConfigureAwait(false);
                    if (!keepAlive) break;
                }
            }
            finally
            {
                if (countedBinaryUpload)
                {
                    int remaining = Interlocked.Decrement(ref _activeBinaryUploads);
                    if (remaining <= 0)
                    {
                        _owner.ClearInProgressTransferSummaryIfStale();
                    }
                }
                if (registeredPeerId != null)
                {
                    _owner.UnregisterActivePeerSession(registeredPeerId, sessionCts);
                }
            }
        }

        private async Task<(bool Ok, string PeerId, string SessionLtkB64, byte[] EncKey, byte[] MacKey)> AuthenticateHelloHandshakeAsync(
            NetworkStream stream,
            int frameTimeoutMs,
            CancellationTokenSource sessionCts,
            Func<CancellationToken, Task<bool>> onAuthenticatedAsync)
        {
            string helloRaw;
            int readCompleted = 0;
            using (var frameCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token))
            using (frameCts.Token.Register(() =>
            {
                if (Volatile.Read(ref readCompleted) == 0)
                {
                    SafeExecution.TryBestEffort(() => sessionCts.Cancel());
                }
            }))
            {
                frameCts.CancelAfter(frameTimeoutMs);
                try
                {
                    helloRaw = await LanSyncCrypto.ReadFramedUtf8Async(stream, frameCts.Token).ConfigureAwait(false);
                    Interlocked.Exchange(ref readCompleted, 1);
                }
                catch (Exception) { return (false, null, null, null, null); }
            }

            if (!MiniJson.TryDeserialize(helloRaw, out object helloObj, out _) || helloObj is not Dictionary<string, object> helloDict ||
                !LanMeshProtocol.TryReadLong(helloDict, "v", out long helloV) || helloV != LanMeshCaps.MeshProtocolVersion ||
                LanMeshProtocol.ReadString(helloDict, "kind") != LanMeshProtocol.WireKindHello)
            {
                await SendPlainErrorAsync(stream, "Expected valid v3 MESH_HELLO.", sessionCts.Token).ConfigureAwait(false);
                return (false, null, null, null, null);
            }

            string peerId = LanMeshProtocol.ReadString(helloDict, "peerId");
            string clientNonce = LanMeshProtocol.ReadString(helloDict, "clientNonceHex");
            string helloMac = LanMeshProtocol.ReadString(helloDict, "helloMacHex");
            if (!LanMeshProtocol.IsSafePeerId(peerId) || !LanMeshProtocol.IsSafeHexNonce(clientNonce) ||
                !LanMeshProtocol.TryReadLong(helloDict, "timestampMs", out long clientTs))
            {
                await SendPlainErrorAsync(stream, "Invalid MESH_HELLO parameters.", sessionCts.Token).ConfigureAwait(false);
                return (false, null, null, null, null);
            }

            long nowMs = _owner.Clock.UtcNowMs;
            if (Math.Abs(nowMs - clientTs) > LanMeshCaps.HandshakeSkewMs)
            {
                await SendPlainErrorAsync(stream, "Timestamp outside skew window.", sessionCts.Token).ConfigureAwait(false);
                return (false, null, null, null, null);
            }

            if (!_owner.TryAuthenticateHelloAndRegisterSession(
                peerId,
                clientNonce,
                clientTs,
                helloMac,
                nowMs,
                sessionCts,
                out byte[] ltkBytes,
                out string sessionLtkB64,
                out bool binaryAllowed,
                out string rejectReason))
            {
                // H2: Await error frame cleanly OUTSIDE _stateLock before stream closes
                await SendPlainErrorAsync(stream, rejectReason, sessionCts.Token).ConfigureAwait(false);
                return (false, null, null, null, null);
            }

            if (onAuthenticatedAsync != null && !await onAuthenticatedAsync(sessionCts.Token).ConfigureAwait(false))
            {
                await SendPlainErrorAsync(stream, "Server busy; max authenticated peers reached.", sessionCts.Token).ConfigureAwait(false);
                return (false, peerId, null, null, null);
            }

            string serverNonce = LanMeshProtocol.GenerateRandomNonceHex(16);
            long serverTs = _owner.Clock.UtcNowMs;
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
            return (true, peerId, sessionLtkB64, encKey, macKey);
        }

        private Task<bool> DispatchAuthenticatedFrameAsync(
            NetworkStream stream,
            string peerId,
            string sessionLtkB64,
            bool liveBinaryAllowed,
            byte[] encKey,
            byte[] macKey,
            HashSet<string> sessionSeenNonces,
            string frameRaw,
            Dictionary<string, object> fDict,
            Action markBinaryUploadActive,
            CancellationToken ct)
        {
            string kind = LanMeshProtocol.ReadString(fDict, "kind");
            if (kind == LanMeshProtocol.WireKindCrdtDeltaReq)
            {
                return HandleCrdtDeltaReqAsync(stream, peerId, sessionLtkB64, encKey, macKey, sessionSeenNonces, fDict, ct);
            }
            if (kind == LanMeshProtocol.WireKindBinaryResumeQuery)
            {
                return HandleBinaryResumeQueryAsync(stream, peerId, liveBinaryAllowed, encKey, macKey, sessionSeenNonces, fDict, ct);
            }
            if (kind == LanMeshProtocol.WireKindBinaryChunkUpload)
            {
                return HandleBinaryChunkUploadAsync(stream, peerId, liveBinaryAllowed, encKey, macKey, sessionSeenNonces, fDict, markBinaryUploadActive, ct);
            }
            if (kind == LanMeshProtocol.WireKindWellbeingSyncReq)
            {
                return HandleWellbeingSyncReqAsync(stream, peerId, sessionLtkB64, encKey, macKey, sessionSeenNonces, fDict, ct);
            }
            if (kind == LanMeshProtocol.WireKindFlowShieldSyncReq)
            {
                return HandleFlowShieldSyncReqAsync(stream, peerId, sessionLtkB64, encKey, macKey, sessionSeenNonces, fDict, ct);
            }
            if (kind == LanMeshProtocol.WireKindSleepBioSyncReq)
            {
                return HandleSleepBioSyncReqAsync(stream, peerId, sessionLtkB64, encKey, macKey, sessionSeenNonces, fDict, ct);
            }
            if (kind == LanMeshProtocol.WireKindConcertRemoteCmdReq)
            {
                return HandleConcertRemoteCmdReqAsync(stream, peerId, sessionLtkB64, encKey, macKey, sessionSeenNonces, frameRaw, fDict, ct);
            }
            if (kind == LanMeshProtocol.WireKindRealityLockSyncReq)
            {
                return HandleRealityLockSyncReqAsync(stream, peerId, sessionLtkB64, encKey, macKey, sessionSeenNonces, frameRaw, fDict, ct);
            }
            if (kind == LanMeshProtocol.WireKindQuietPulseSignalReq)
            {
                return HandleQuietPulseSignalReqAsync(stream, peerId, sessionLtkB64, encKey, macKey, sessionSeenNonces, frameRaw, fDict, ct);
            }
            return Task.FromResult(false);
        }

        private async Task<bool> HandleCrdtDeltaReqAsync(
            NetworkStream stream,
            string peerId,
            string sessionLtkB64,
            byte[] encKey,
            byte[] macKey,
            HashSet<string> sessionSeenNonces,
            Dictionary<string, object> fDict,
            CancellationToken ct)
        {
            if (!LanMeshProtocol.TryDecryptV3Frame(
                fDict, encKey, macKey, LanMeshProtocol.WireKindCrdtDeltaReq, peerId, _owner.Clock.UtcNowMs, sessionSeenNonces,
                out string bundleJson, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
            {
                return false;
            }
            if (!CompanionBackupSerializer.TryImportJson(bundleJson, out CompanionBackupBundleDto remoteBundle, out _))
            {
                return false;
            }

            // Re-check authorization right before mutating storage
            if (!_owner.IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out _)) return false;

            CompanionBackupBundleDto merged = _owner.ApplyRemoteCrdtDeltaAndRecordSync(peerId, sessionLtkB64, remoteBundle);
            string mergedJson = CompanionBackupSerializer.ExportJson(merged, prettyPrint: false);
            Dictionary<string, object> resFrame = LanMeshProtocol.EncryptV3Frame(
                encKey, macKey, LanMeshProtocol.WireKindCrdtDeltaRes, peerId, _owner.Clock.UtcNowMs,
                mergedJson, LanMeshProtocol.MeshRoleServerToClient);
            await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(resFrame, false), ct).ConfigureAwait(false);

            _owner.EnqueueMergedEventsNotification(merged);
            return true;
        }

        private async Task<bool> HandleBinaryResumeQueryAsync(
            NetworkStream stream,
            string peerId,
            bool liveBinaryAllowed,
            byte[] encKey,
            byte[] macKey,
            HashSet<string> sessionSeenNonces,
            Dictionary<string, object> fDict,
            CancellationToken ct)
        {
            if (!liveBinaryAllowed) return false;
            if (!LanMeshProtocol.TryDecryptV3Frame(
                fDict, encKey, macKey, LanMeshProtocol.WireKindBinaryResumeQuery, peerId, _owner.Clock.UtcNowMs, sessionSeenNonces,
                out string qPlain, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
            {
                return false;
            }
            long resumeOffset = ResolveExistingResumeOffset(qPlain);
            var replyBody = new Dictionary<string, object> { { "resumeOffset", resumeOffset } };
            Dictionary<string, object> rFrame = LanMeshProtocol.EncryptV3Frame(
                encKey, macKey, LanMeshProtocol.WireKindBinaryResumeReply, peerId, _owner.Clock.UtcNowMs,
                MiniJson.Serialize(replyBody, false), LanMeshProtocol.MeshRoleServerToClient);
            await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(rFrame, false), ct).ConfigureAwait(false);
            return true;
        }

        private async Task<bool> HandleBinaryChunkUploadAsync(
            NetworkStream stream,
            string peerId,
            bool liveBinaryAllowed,
            byte[] encKey,
            byte[] macKey,
            HashSet<string> sessionSeenNonces,
            Dictionary<string, object> fDict,
            Action markBinaryUploadActive,
            CancellationToken ct)
        {
            if (!liveBinaryAllowed) return false;
            if (!LanMeshProtocol.TryDecryptV3Frame(
                fDict, encKey, macKey, LanMeshProtocol.WireKindBinaryChunkUpload, peerId, _owner.Clock.UtcNowMs, sessionSeenNonces,
                out string cPlain, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
            {
                return false;
            }
            markBinaryUploadActive();
            (bool chunkOk, bool completed, long nextOffset, string chunkErr) =
                await ProcessIncomingBinaryChunkAsync(peerId, macKey, cPlain, ct).ConfigureAwait(false);
            var ackBody = new Dictionary<string, object>
            {
                { "ok", chunkOk },
                { "completed", completed },
                { "nextOffset", nextOffset },
                { "error", chunkErr ?? string.Empty }
            };
            Dictionary<string, object> ackFrame = LanMeshProtocol.EncryptV3Frame(
                encKey, macKey, LanMeshProtocol.WireKindBinaryChunkAck, peerId, _owner.Clock.UtcNowMs,
                MiniJson.Serialize(ackBody, false), LanMeshProtocol.MeshRoleServerToClient);
            await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(ackFrame, false), ct).ConfigureAwait(false);
            return chunkOk;
        }

        private async Task<bool> HandleWellbeingSyncReqAsync(
            NetworkStream stream,
            string peerId,
            string sessionLtkB64,
            byte[] encKey,
            byte[] macKey,
            HashSet<string> sessionSeenNonces,
            Dictionary<string, object> fDict,
            CancellationToken ct)
        {
            if (!LanMeshProtocol.TryDecryptV3Frame(
                fDict, encKey, macKey, LanMeshProtocol.WireKindWellbeingSyncReq, peerId, _owner.Clock.UtcNowMs, sessionSeenNonces,
                out string remoteWellbeingJson, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
            {
                return false;
            }
            if (Encoding.UTF8.GetByteCount(remoteWellbeingJson ?? string.Empty) > LanMeshProtocol.MaxWellbeingStateJsonBytes)
            {
                return false;
            }
            if (!_owner.IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out _)) return false;

            Func<string, string> mergeHandler = _owner.WellbeingStateMergeHandler;
            Func<string> exportHandler = _owner.WellbeingStateExportHandler;
            string mergedWellbeingJson = mergeHandler != null
                ? mergeHandler(remoteWellbeingJson)
                : (exportHandler != null ? exportHandler() : "{}");

            Dictionary<string, object> wbResFrame = LanMeshProtocol.EncryptV3Frame(
                encKey, macKey, LanMeshProtocol.WireKindWellbeingSyncRes, peerId, _owner.Clock.UtcNowMs,
                mergedWellbeingJson ?? "{}", LanMeshProtocol.MeshRoleServerToClient);
            await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(wbResFrame, false), ct).ConfigureAwait(false);
            _owner.EnqueueMainThreadAction(_owner.WellbeingStateChangedMainThreadCallback);
            return true;
        }

        private async Task<bool> HandleFlowShieldSyncReqAsync(
            NetworkStream stream,
            string peerId,
            string sessionLtkB64,
            byte[] encKey,
            byte[] macKey,
            HashSet<string> sessionSeenNonces,
            Dictionary<string, object> fDict,
            CancellationToken ct)
        {
            if (!LanMeshProtocol.TryDecryptV3Frame(
                fDict, encKey, macKey, LanMeshProtocol.WireKindFlowShieldSyncReq, peerId, _owner.Clock.UtcNowMs, sessionSeenNonces,
                out string remoteFlowJson, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
            {
                return false;
            }
            if (Encoding.UTF8.GetByteCount(remoteFlowJson ?? string.Empty) > LanMeshProtocol.MaxFlowShieldJsonBytes)
            {
                return false;
            }
            if (!_owner.IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out _)) return false;

            Func<string, string> fMerge = _owner.FlowShieldMergeHandler;
            Func<string> fExport = _owner.FlowShieldExportHandler;
            string mergedFlowJson = fMerge != null
                ? fMerge(remoteFlowJson)
                : (fExport != null ? fExport() : "{}");

            Dictionary<string, object> flowResFrame = LanMeshProtocol.EncryptV3Frame(
                encKey, macKey, LanMeshProtocol.WireKindFlowShieldSyncRes, peerId, _owner.Clock.UtcNowMs,
                mergedFlowJson ?? "{}", LanMeshProtocol.MeshRoleServerToClient);
            await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(flowResFrame, false), ct).ConfigureAwait(false);
            _owner.EnqueueMainThreadAction(_owner.FlowShieldChangedMainThreadCallback);
            return true;
        }

        private async Task<bool> HandleSleepBioSyncReqAsync(
            NetworkStream stream,
            string peerId,
            string sessionLtkB64,
            byte[] encKey,
            byte[] macKey,
            HashSet<string> sessionSeenNonces,
            Dictionary<string, object> fDict,
            CancellationToken ct)
        {
            if (!LanMeshProtocol.TryDecryptV3Frame(
                fDict, encKey, macKey, LanMeshProtocol.WireKindSleepBioSyncReq, peerId, _owner.Clock.UtcNowMs, sessionSeenNonces,
                out string remoteSleepJson, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
            {
                return false;
            }
            if (Encoding.UTF8.GetByteCount(remoteSleepJson ?? string.Empty) > LanMeshProtocol.MaxSleepBioJsonBytes)
            {
                return false;
            }
            if (!_owner.IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out _)) return false;

            Func<string, string> sRecv = _owner.SleepBioReceiveHandler;
            string ackJson = sRecv != null ? sRecv(remoteSleepJson) : "{\"accepted\":false}";

            Dictionary<string, object> sleepResFrame = LanMeshProtocol.EncryptV3Frame(
                encKey, macKey, LanMeshProtocol.WireKindSleepBioSyncRes, peerId, _owner.Clock.UtcNowMs,
                ackJson ?? "{\"accepted\":false}", LanMeshProtocol.MeshRoleServerToClient);
            await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(sleepResFrame, false), ct).ConfigureAwait(false);
            _owner.EnqueueMainThreadAction(_owner.SleepBioChangedMainThreadCallback);
            return true;
        }

        private async Task<bool> HandleConcertRemoteCmdReqAsync(
            NetworkStream stream,
            string peerId,
            string sessionLtkB64,
            byte[] encKey,
            byte[] macKey,
            HashSet<string> sessionSeenNonces,
            string frameRaw,
            Dictionary<string, object> fDict,
            CancellationToken ct)
        {
            // Fail-closed pre-decryption raw wire frame cap (<= 8 KB covers encrypted 4 KB JSON + envelope)
            if (Encoding.UTF8.GetByteCount(frameRaw ?? string.Empty) > LanContinuousMeshSyncService.MaxConcertRemoteEnvelopeBytes)
            {
                return false;
            }
            if (!LanMeshProtocol.TryDecryptV3Frame(
                fDict, encKey, macKey, LanMeshProtocol.WireKindConcertRemoteCmdReq, peerId, _owner.Clock.UtcNowMs, sessionSeenNonces,
                out string remoteCmdJson, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
            {
                return false;
            }
            if (Encoding.UTF8.GetByteCount(remoteCmdJson ?? string.Empty) > LanMeshProtocol.MaxConcertRemoteJsonBytes)
            {
                return false;
            }
            if (!_owner.IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out _)) return false;

            bool allowed = TryConsumeConcertRemoteRateSlot(peerId, _owner.Clock.UtcNowMs);
            string ackJson;
            if (!allowed)
            {
                ackJson = "{\"accepted\":false,\"error\":\"Rate limit exceeded (<= 5 cmds/sec).\"}";
            }
            else
            {
                Func<string, string, string> cHandler = _owner.ConcertRemoteCommandHandler;
                ackJson = cHandler != null
                    ? cHandler(peerId, remoteCmdJson)
                    : "{\"accepted\":false,\"error\":\"Live Concert service unavailable.\"}";
            }

            Dictionary<string, object> concertResFrame = LanMeshProtocol.EncryptV3Frame(
                encKey, macKey, LanMeshProtocol.WireKindConcertRemoteCmdRes, peerId, _owner.Clock.UtcNowMs,
                ackJson ?? "{\"accepted\":false,\"error\":\"No response\"}", LanMeshProtocol.MeshRoleServerToClient);
            await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(concertResFrame, false), ct).ConfigureAwait(false);
            if (allowed)
            {
                _owner.EnqueueMainThreadAction(_owner.ConcertRemoteCommandMainThreadCallback);
            }
            return true;
        }

        private async Task<bool> HandleRealityLockSyncReqAsync(
            NetworkStream stream,
            string peerId,
            string sessionLtkB64,
            byte[] encKey,
            byte[] macKey,
            HashSet<string> sessionSeenNonces,
            string frameRaw,
            Dictionary<string, object> fDict,
            CancellationToken ct)
        {
            if (Encoding.UTF8.GetByteCount(frameRaw ?? string.Empty) > LanMeshProtocol.MaxRealityLockJsonBytes * 2)
            {
                return false;
            }
            if (!LanMeshProtocol.TryDecryptV3Frame(
                fDict, encKey, macKey, LanMeshProtocol.WireKindRealityLockSyncReq, peerId, _owner.Clock.UtcNowMs, sessionSeenNonces,
                out string remoteRlJson, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
            {
                return false;
            }
            if (Encoding.UTF8.GetByteCount(remoteRlJson ?? string.Empty) > LanMeshProtocol.MaxRealityLockJsonBytes)
            {
                return false;
            }
            if (!_owner.IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out _)) return false;

            bool allowed = TryConsumeRealityLockRateSlot(peerId, _owner.Clock.UtcNowMs);
            string ackJson;
            if (!allowed)
            {
                ackJson = "{\"accepted\":false,\"error\":\"Rate limit exceeded (<= 5/sec).\"}";
            }
            else
            {
                Func<string, string, string> rlHandler = _owner.RealityLockReceiveHandler;
                ackJson = rlHandler != null
                    ? rlHandler(peerId, remoteRlJson)
                    : "{\"accepted\":false,\"error\":\"Reality Lock service unavailable.\"}";
            }

            Dictionary<string, object> rlResFrame = LanMeshProtocol.EncryptV3Frame(
                encKey, macKey, LanMeshProtocol.WireKindRealityLockSyncRes, peerId, _owner.Clock.UtcNowMs,
                ackJson ?? "{\"accepted\":false}", LanMeshProtocol.MeshRoleServerToClient);
            await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(rlResFrame, false), ct).ConfigureAwait(false);
            if (allowed)
            {
                _owner.EnqueueMainThreadAction(_owner.RealityLockChangedMainThreadCallback);
            }
            return true;
        }

        private async Task<bool> HandleQuietPulseSignalReqAsync(
            NetworkStream stream,
            string peerId,
            string sessionLtkB64,
            byte[] encKey,
            byte[] macKey,
            HashSet<string> sessionSeenNonces,
            string frameRaw,
            Dictionary<string, object> fDict,
            CancellationToken ct)
        {
            if (Encoding.UTF8.GetByteCount(frameRaw ?? string.Empty) > LanMeshProtocol.MaxQuietPulseRequestBytes)
            {
                return false;
            }
            if (!LanMeshProtocol.TryDecryptV3Frame(
                fDict, encKey, macKey, LanMeshProtocol.WireKindQuietPulseSignalReq, peerId, _owner.Clock.UtcNowMs, sessionSeenNonces,
                out string remoteQpJson, out _, expectedRole: LanMeshProtocol.MeshRoleClientToServer))
            {
                return false;
            }
            if (Encoding.UTF8.GetByteCount(remoteQpJson ?? string.Empty) > QuietPulseProtocol.MaxSignalJsonBytes)
            {
                return false;
            }
            if (!_owner.IsPeerSessionStillAuthorized(peerId, sessionLtkB64, out _)) return false;

            bool allowed = TryConsumeQuietPulseRateSlot(peerId, _owner.Clock.UtcNowMs);
            string qpResJson;
            if (!allowed)
            {
                qpResJson = "{\"accepted\":false,\"status\":\"rate_limited\",\"pulses\":[]}";
            }
            else
            {
                Func<string, string, string> qpHandler = _owner.QuietPulseSignalReceiveHandler;
                qpResJson = qpHandler != null
                    ? qpHandler(peerId, remoteQpJson)
                    : "{\"accepted\":false,\"status\":\"unavailable\",\"pulses\":[]}";
            }
            if (Encoding.UTF8.GetByteCount(qpResJson ?? string.Empty) > QuietPulseProtocol.MaxResponseJsonBytes)
            {
                qpResJson = "{\"accepted\":false,\"status\":\"response_too_large\",\"pulses\":[]}";
            }

            Dictionary<string, object> qpResFrame = LanMeshProtocol.EncryptV3Frame(
                encKey, macKey, LanMeshProtocol.WireKindQuietPulseSignalRes, peerId, _owner.Clock.UtcNowMs,
                qpResJson ?? "{\"accepted\":false,\"status\":\"error\",\"pulses\":[]}", LanMeshProtocol.MeshRoleServerToClient);
            await LanSyncCrypto.WriteFramedUtf8Async(stream, MiniJson.Serialize(qpResFrame, false), ct).ConfigureAwait(false);
            if (allowed && qpResJson != null && qpResJson.Contains("\"accepted\":true", StringComparison.Ordinal))
            {
                _owner.EnqueueMainThreadAction(_owner.QuietPulseChangedMainThreadCallback);
            }
            return true;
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
                LanMeshCaps.AssetKindPhotoDiary => LanContinuousMeshSyncService.MaxPhotoBinaryBytes,
                LanMeshCaps.AssetKindVrmaDance => LanContinuousMeshSyncService.MaxVrmaBinaryBytes,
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

            // H4 & BP-12: Ref-counted per-asset lock prevents concurrent upload races on the same .part file
            // and evicts + disposes the SemaphoreSlim once the last waiter exits.
            RefCountedAssetLock lockEntry;
            lock (_assetLocksGate)
            {
                if (_disposed)
                {
                    return (false, false, 0L, "Mesh session handler disposed.");
                }
                if (!_assetTransferLocks.TryGetValue(partPath, out lockEntry))
                {
                    lockEntry = new RefCountedAssetLock();
                    _assetTransferLocks[partPath] = lockEntry;
                }
                lockEntry.RefCount++;
            }

            bool lockAcquired = false;
            try
            {
                await lockEntry.Semaphore.WaitAsync(ct).ConfigureAwait(false);
                lockAcquired = true;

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
                _owner.RecordBinaryChunkProgress(fileName, nextOffset, totalBytes);

                if (nextOffset < totalBytes)
                {
                    return (true, false, nextOffset, string.Empty);
                }

                string actualSha = LanMeshProtocol.ComputeFileSha256Hex(partPath);
                if (!LanMeshProtocol.ConstantTimeEqualsHex(actualSha, sha))
                {
                    SafeExecution.TryBestEffort(() => File.Delete(partPath));
                    return (false, false, 0L, "Assembled binary SHA-256 mismatch.");
                }

                if (!LanContinuousMeshSyncService.ValidateCompletedBinaryAsset(partPath, assetKind, fileName, out string valErr))
                {
                    SafeExecution.TryBestEffort(() => File.Delete(partPath));
                    return (false, false, 0L, valErr);
                }

                // C3: Deterministic namespaced target {assetId}_{shortSha12}{ext} prevents arbitrary overwrite of local user files!
                if (!_owner.TryResolveNamespacedFinalAssetPath(assetKind, assetId, sha, fileName, out string finalPath))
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

                AtomicFileHelper.ReplaceOrMoveAtomic(partPath, finalPath);
                _owner.RecordBinaryAssetCompleted(finalPath);
                return (true, true, nextOffset, string.Empty);
            }
            catch (ObjectDisposedException)
            {
                return (false, false, 0L, "Mesh session handler disposed.");
            }
            finally
            {
                ReleaseAssetLock(partPath, lockEntry, lockAcquired);
            }
        }

        private void ReleaseAssetLock(string partPath, RefCountedAssetLock entry, bool lockAcquired)
        {
            if (lockAcquired)
            {
                SafeExecution.TryBestEffort(() => entry.Semaphore.Release());
            }

            bool shouldDispose = false;
            lock (_assetLocksGate)
            {
                entry.RefCount--;
                if (entry.RefCount <= 0)
                {
                    if (_assetTransferLocks.TryGetValue(partPath, out RefCountedAssetLock current) &&
                        ReferenceEquals(current, entry))
                    {
                        _assetTransferLocks.Remove(partPath);
                    }
                    if (!entry.Disposed)
                    {
                        entry.Disposed = true;
                        shouldDispose = true;
                    }
                }
            }

            if (shouldDispose)
            {
                SafeExecution.TryBestEffort(() => entry.Semaphore.Dispose());
            }
        }

        private static bool CheckStagingQuota(string stagingDir, string currentPartPath, int incomingBytes, out string error)
        {
            error = string.Empty;
            string[] parts = Directory.GetFiles(stagingDir, "*.part", SearchOption.TopDirectoryOnly);
            bool alreadyExists = File.Exists(currentPartPath);
            if (!alreadyExists && parts.Length >= LanContinuousMeshSyncService.MaxStagingPartFiles)
            {
                error = $"Staging directory limit ({LanContinuousMeshSyncService.MaxStagingPartFiles} concurrent partial transfers) exceeded.";
                return false;
            }
            long total = incomingBytes;
            for (int i = 0; i < parts.Length; i++)
            {
                total += new FileInfo(parts[i]).Length;
            }
            if (total > LanContinuousMeshSyncService.MaxTotalStagingBytes)
            {
                error = $"Staging directory disk quota ({LanContinuousMeshSyncService.MaxTotalStagingBytes / (1024 * 1024)} MiB) exceeded.";
                return false;
            }
            return true;
        }

        private bool TryResolveStagingPartPath(string assetId, string sha256, out string partPath)
        {
            partPath = string.Empty;
            string root = _owner.GetStorageRootDir();
            if (string.IsNullOrEmpty(root) || !_owner.IsSafeStagingId(assetId))
            {
                return false;
            }
            string stagingDir = Path.GetFullPath(Path.Combine(root, LanContinuousMeshSyncService.StagingDirName));
            string shortHash = sha256.Length >= 12 ? sha256.Substring(0, 12) : sha256;
            string candidate = Path.GetFullPath(Path.Combine(stagingDir, $"{assetId}_{shortHash}.part"));
            string prefix = stagingDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            partPath = candidate;
            return true;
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

        public void Dispose()
        {
            List<RefCountedAssetLock> toDispose = null;
            lock (_assetLocksGate)
            {
                if (_disposed) return;
                _disposed = true;
                if (_assetTransferLocks.Count > 0)
                {
                    toDispose = new List<RefCountedAssetLock>(_assetTransferLocks.Count);
                    foreach (var kvp in _assetTransferLocks)
                    {
                        if (kvp.Value.RefCount <= 0 && !kvp.Value.Disposed)
                        {
                            kvp.Value.Disposed = true;
                            toDispose.Add(kvp.Value);
                        }
                    }
                    _assetTransferLocks.Clear();
                }
            }
            if (toDispose != null)
            {
                for (int i = 0; i < toDispose.Count; i++)
                {
                    SafeExecution.TryBestEffort(() => toDispose[i].Semaphore.Dispose());
                }
            }
        }
    }
}
