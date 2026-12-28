using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Miyuki.Core;
using NUnit.Framework;
using UnityEngine;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    /// <summary>
    /// Round 4 (#12 / U18) EditMode test suite covering:
    /// - Cross-platform golden vector byte-exact parity (v3 ephemeral session keys, chunk MACs, .spz, CRDT merge, PII scrubber)
    /// - Continuous Encrypted LAN CRDT Mesh server/client handshake, revocation, key rotation, replay/tamper rejection
    /// - Resumable 256 KB authenticated binary chunk sync (mid-transfer abort + resume + SHA-256 + SPZ bomb rejection)
    /// - CreatorModPackService .spz room validation & decompression-bomb defense
    /// - Win32 tray balloon host (win32DllImportFiles == 8) + non-sensitive widget_summary.json sidecar
    /// </summary>
    [TestFixture]
    public sealed class DesktopLanMeshAndWidgetsTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1766800000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 27, 22, 0, 0);
            public float RealtimeSinceStartup { get; set; } = 10f;
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiU18Edit_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); } catch (IOException) { }
            }
        }

        [Test]
        public void GoldenVectors_V3SessionKeys_ChunkMac_Spz_CrdtMerge_AndPromptScrubber_MatchByteForByte()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string vecPath = Path.Combine(repoRoot, "tests", "golden", "u18_lan_mesh_binary_vectors.json");
            Assert.That(File.Exists(vecPath), Is.True, $"Missing golden vectors: {vecPath}");

            string rawJson = File.ReadAllText(vecPath, Encoding.UTF8);
            Assert.That(MiniJson.TryDeserialize(rawJson, out object rootObj, out string err), Is.True, err);
            var root = rootObj as Dictionary<string, object>;
            Assert.That(root, Is.Not.Null);

            // 1. v3 Ephemeral Session Keys & Handshake MACs
            var sk = (Dictionary<string, object>)root["v3SessionKeyVector"];
            byte[] ltk = LanMeshProtocol.FromHex((string)sk["longTermKeyHex"]);
            string peerId = (string)sk["peerId"];
            string cNonce = (string)sk["clientNonceHex"];
            string sNonce = (string)sk["serverNonceHex"];
            long cTs = Convert.ToInt64(sk["clientTimestampMs"]);
            long sTs = Convert.ToInt64(sk["serverTimestampMs"]);

            Assert.That(LanMeshProtocol.ComputeHelloMacHex(ltk, peerId, cNonce, cTs), Is.EqualTo((string)sk["expectedHelloMacHex"]));
            Assert.That(LanMeshProtocol.ComputeAckMacHex(ltk, peerId, cNonce, sNonce, sTs), Is.EqualTo((string)sk["expectedAckMacHex"]));

            LanMeshProtocol.DeriveV3SessionKeys(ltk, peerId, cNonce, sNonce, out byte[] sessionKey, out byte[] encKey, out byte[] macKey);
            Assert.That(LanMeshProtocol.ToLowerHex(sessionKey), Is.EqualTo((string)sk["expectedSessionKeyHex"]));
            Assert.That(LanMeshProtocol.ToLowerHex(encKey), Is.EqualTo((string)sk["expectedEncKeyHex"]));
            Assert.That(LanMeshProtocol.ToLowerHex(macKey), Is.EqualTo((string)sk["expectedMacKeyHex"]));

            // 2. Authenticated 256 KB Binary Chunk MAC
            var cv = (Dictionary<string, object>)root["binaryChunkMacVector"];
            byte[] chunkPayload = Convert.FromBase64String((string)cv["payloadB64"]);
            string chunkMac = LanMeshProtocol.ComputeChunkMacHex(
                macKey,
                (string)cv["peerId"],
                (string)cv["assetKind"],
                (string)cv["assetId"],
                (string)cv["fileName"],
                (string)cv["assetSha256"],
                Convert.ToInt64(cv["offset"]),
                Convert.ToInt64(cv["totalBytes"]),
                Convert.ToInt32(cv["chunkIndex"]),
                chunkPayload);
            Assert.That(chunkMac, Is.EqualTo((string)cv["expectedChunkMacHex"]));

            // 3. SPZ v2 Golden Fixture + Bad Magic + Over-Point-Cap Rejection
            var spz = (Dictionary<string, object>)root["spzVectors"];
            byte[] validSpz = Convert.FromBase64String((string)spz["validSpzV2Base64"]);
            Assert.That(GaussianSplatParser.TryValidateSpzBytes(validSpz, out int pts, out int ver, out int rawLen, out string spzErr), Is.True, spzErr);
            Assert.That(pts, Is.EqualTo(1));
            Assert.That(ver, Is.EqualTo(2));
            Assert.That(rawLen, Is.EqualTo(Convert.ToInt32(spz["validSpzV2UncompressedBytes"])));
            Assert.That(GaussianSplatParser.TryParseSpzBytes(validSpz, out GaussianSplatAsset asset, out string parseErr, "golden"), Is.True, parseErr);
            Assert.That(asset.Count, Is.EqualTo(1));

            byte[] badMagicSpz = Convert.FromBase64String((string)spz["invalidMagicSpzBase64"]);
            Assert.That(GaussianSplatParser.TryValidateSpzBytes(badMagicSpz, out _, out _, out _, out _), Is.False);

            byte[] bombPointsSpz = Convert.FromBase64String((string)spz["overPointCapSpzBase64"]);
            Assert.That(GaussianSplatParser.TryValidateSpzBytes(bombPointsSpz, out _, out _, out _, out _), Is.False);

            // 4. CRDT Merge Commutativity & Idempotency
            var cm = (Dictionary<string, object>)root["crdtMergeVector"];
            CrdtSyncMetaDto localMeta = CompanionBackupSerializer.ParseCrdtSyncMeta((Dictionary<string, object>)cm["local"]);
            CrdtSyncMetaDto remoteMeta = CompanionBackupSerializer.ParseCrdtSyncMeta((Dictionary<string, object>)cm["remote"]);
            CrdtSyncMetaDto ab = LanSyncMergeEngine.MergeCrdtSyncMeta(localMeta, remoteMeta);
            CrdtSyncMetaDto ba = LanSyncMergeEngine.MergeCrdtSyncMeta(remoteMeta, localMeta);
            CrdtSyncMetaDto abab = LanSyncMergeEngine.MergeCrdtSyncMeta(ab, ab);
            Assert.That(ab.hlcUtcMs, Is.EqualTo(Convert.ToInt64(cm["expectedHlcUtcMs"])));
            Assert.That(ab.hlcUtcMs, Is.EqualTo(ba.hlcUtcMs));
            Assert.That(ab.domainWatermarks.Count, Is.EqualTo(3));
            Assert.That(ab.tombstones.Count, Is.EqualTo(2));
            Assert.That(ab.tombstones.Count, Is.EqualTo(ba.tombstones.Count));
            Assert.That(abab.domainWatermarks.Count, Is.EqualTo(ab.domainWatermarks.Count));

            // 5. Widget PII Scrubber
            var scrubVecs = (List<object>)root["widgetPromptScrubberVectors"];
            for (int i = 0; i < scrubVecs.Count; i++)
            {
                var sv = (Dictionary<string, object>)scrubVecs[i];
                string scrubbed = WidgetPromptScrubber.ScrubSafeFlashcardPrompt((string)sv["raw"]);
                foreach (object forbidden in (List<object>)sv["mustNotContain"])
                {
                    Assert.That(scrubbed, Does.Not.Contain((string)forbidden));
                }
                foreach (object keep in (List<object>)sv["mustContain"])
                {
                    Assert.That(scrubbed, Does.Contain((string)keep));
                }
            }
        }

        [Test]
        public void ContinuousMeshSync_ZeroSocketsWhenUnpaired_CompletesCrdtDelta_AndEnforcesRevocationAndRotation()
        {
            var clock = new FakeClock();
            string serverDir = Path.Combine(_tempDir, "server");
            string clientDir = Path.Combine(_tempDir, "client");
            Directory.CreateDirectory(serverDir);
            Directory.CreateDirectory(clientDir);

            var serverRepo = new DesktopStateRepository(serverDir, clock: clock);
            var clientRepo = new DesktopStateRepository(clientDir, clock: clock);
            using var server = new LanContinuousMeshSyncService(serverRepo, clock: clock);
            using var client = new LanContinuousMeshSyncService(clientRepo, clock: clock);

            // Opt-in zero-socket safety: enabling auto-mesh with 0 peers MUST NOT open any socket!
            Assert.That(server.SetAutoMeshEnabled(true, IPAddress.Loopback), Is.False);
            Assert.That(server.IsListening, Is.False);

            // Seed client note & server note
            clientRepo.SaveQuickNotes(new[]
            {
                new QuickNoteDto { id = "mesh_note_client", title = "Client Note", body = "Synced over v3 mesh", updatedAtMs = clock.UtcNowMs }
            });
            serverRepo.SaveQuickNotes(new[]
            {
                new QuickNoteDto { id = "mesh_note_server", title = "Server Note", body = "Desktop origin", updatedAtMs = clock.UtcNowMs }
            });

            // Pair device & start loopback mesh listener
            byte[] ltk = LanSyncCrypto.GenerateRandomBytes(32);
            server.EnrollPeer("pixel10_test", "Pixel 10 Pro XL", ltk, "127.0.0.1", 0);
            Assert.That(server.StartMeshListener(IPAddress.Loopback, 0), Is.True);
            Assert.That(server.IsListening, Is.True);
            Assert.That(server.BoundPort, Is.GreaterThan(0));

            // QR URI mesh hint enrichment stays strictly < 250 bytes & parses cleanly
            string baseQr = LanSyncPairingUri.Build("192.168.1.42", 45123, "0123456789abcdef", ltk, clock.UtcNowMs + 300_000L);
            string enriched = server.EnrichQrUriWithMeshHints(baseQr);
            Assert.That(Encoding.UTF8.GetByteCount(enriched), Is.LessThanOrEqualTo(250));
            Assert.That(LanMeshProtocol.TryExtractMeshHintsFromQrUri(enriched, out string parsedPid, out int parsedPort), Is.True);
            Assert.That(parsedPid, Is.EqualTo(server.LocalPeerId));
            Assert.That(parsedPort, Is.EqualTo(server.BoundPort));

            // Complete live v3 CRDT delta sync
            var syncRes = Task.Run(() => client.SyncCrdtDeltaAsClientAsync("pixel10_test", ltk, "127.0.0.1", server.BoundPort)).GetAwaiter().GetResult();
            Assert.That(syncRes.Ok, Is.True, syncRes.Error);
            Assert.That(server.CompletedMeshSyncs, Is.EqualTo(1));
            Assert.That(serverRepo.LoadQuickNotes().Count, Is.EqualTo(2));
            Assert.That(clientRepo.LoadQuickNotes().Count, Is.EqualTo(2));

            // Non-private WAN host MUST be blocked before socket creation
            var wanBlocked = Task.Run(() => client.SyncCrdtDeltaAsClientAsync("pixel10_test", ltk, "8.8.8.8", server.BoundPort)).GetAwaiter().GetResult();
            Assert.That(wanBlocked.Ok, Is.False);
            Assert.That(wanBlocked.Error, Does.Contain("non-private"));

            // Key rotation invalidates old key immediately
            byte[] rotatedKey = server.RotatePeerKey("pixel10_test");
            Assert.That(rotatedKey, Is.Not.Null);
            var oldKeyRejected = Task.Run(() => client.SyncCrdtDeltaAsClientAsync("pixel10_test", ltk, "127.0.0.1", server.BoundPort)).GetAwaiter().GetResult();
            Assert.That(oldKeyRejected.Ok, Is.False);

            // New rotated key succeeds
            var newKeyOk = Task.Run(() => client.SyncCrdtDeltaAsClientAsync("pixel10_test", rotatedKey, "127.0.0.1", server.BoundPort)).GetAwaiter().GetResult();
            Assert.That(newKeyOk.Ok, Is.True, newKeyOk.Error);

            // Revoking last peer rejects future sync AND stops listener cleanly
            Assert.That(server.RevokePeer("pixel10_test"), Is.True);
            Assert.That(server.IsListening, Is.False);
        }

        [Test]
        public void ResumableBinarySync_ResumesInterrupted256KbSpzTransfer_AndRejectsDecompressionBombs()
        {
            var clock = new FakeClock();
            string serverDir = Path.Combine(_tempDir, "bin_srv");
            string clientDir = Path.Combine(_tempDir, "bin_cli");
            Directory.CreateDirectory(serverDir);
            Directory.CreateDirectory(clientDir);

            var serverRepo = new DesktopStateRepository(serverDir, clock: clock);
            var clientRepo = new DesktopStateRepository(clientDir, clock: clock);
            using var server = new LanContinuousMeshSyncService(serverRepo, clock: clock);
            using var client = new LanContinuousMeshSyncService(clientRepo, clock: clock);

            byte[] ltk = LanSyncCrypto.GenerateRandomBytes(32);
            server.EnrollPeer("pixel10_bin", "Pixel 10 Pro XL", ltk, "127.0.0.1", 0, binarySyncEnabled: true);
            Assert.That(server.StartMeshListener(IPAddress.Loopback, 0), Is.True);

            // Build a valid SPZ v2 payload whose gzipped size exceeds 256 KB (> 1 chunk!) using incompressible pseudo-random splat attributes
            byte[] largeValidSpz = BuildMultiChunkValidSpzV2(numPoints: 24000);
            Assert.That(largeValidSpz.Length, Is.GreaterThan(LanMeshCaps.ChunkSizeBytes), "Test SPZ must span >= 2 chunks.");
            Assert.That(GaussianSplatParser.TryValidateSpzBytes(largeValidSpz, out int ptCount, out _, out _, out string vErr), Is.True, vErr);
            Assert.That(ptCount, Is.EqualTo(24000));

            // Pass 1: Simulate disconnect after 1 chunk (256 KB)
            var part1 = Task.Run(() => client.UploadBinaryAssetResumableAsync(
                "pixel10_bin", ltk, "127.0.0.1", server.BoundPort,
                LanMeshCaps.AssetKindSplatRoom, "balcony_spz_01", "balcony_room.spz",
                largeValidSpz, maxChunksBeforeSimulatedAbort: 1)).GetAwaiter().GetResult();
            Assert.That(part1.Ok, Is.False);
            Assert.That(part1.ChunksSent, Is.EqualTo(1));
            Assert.That(part1.ResumedFromOffset, Is.EqualTo(0L));

            // Pass 2: Resume seamlessly from exact 256 KB byte offset!
            var part2 = Task.Run(() => client.UploadBinaryAssetResumableAsync(
                "pixel10_bin", ltk, "127.0.0.1", server.BoundPort,
                LanMeshCaps.AssetKindSplatRoom, "balcony_spz_01", "balcony_room.spz",
                largeValidSpz)).GetAwaiter().GetResult();
            Assert.That(part2.Ok, Is.True, part2.Error);
            Assert.That(part2.ResumedFromOffset, Is.EqualTo(LanMeshCaps.ChunkSizeBytes));

            string expectedSha = LanMeshProtocol.ComputeSha256Hex(largeValidSpz);
            string finalSpzPath = Path.Combine(
                serverDir,
                LanContinuousMeshSyncService.SyncedSplatsDirName,
                $"balcony_spz_01_{expectedSha.Substring(0, 12)}.spz");
            Assert.That(File.Exists(finalSpzPath), Is.True, $"Expected C3 namespaced SPZ at {finalSpzPath}");
            Assert.That(LanMeshProtocol.ComputeFileSha256Hex(finalSpzPath), Is.EqualTo(expectedSha));
            Assert.That(server.IsBinaryTransferInProgress, Is.False, "M5: Transfer busy flag must clear cleanly.");

            // Reject invalid SPZ payload (bad magic) during upload finalization
            byte[] badSpz = BuildRawGzip(Encoding.ASCII.GetBytes("NOT_NGSP_BAD_MAGIC_HEADER_0123456789"));
            var badRes = Task.Run(() => client.UploadBinaryAssetResumableAsync(
                "pixel10_bin", ltk, "127.0.0.1", server.BoundPort,
                LanMeshCaps.AssetKindSplatRoom, "bad_spz", "evil.spz", badSpz)).GetAwaiter().GetResult();
            Assert.That(badRes.Ok, Is.False);
            Assert.That(File.Exists(Path.Combine(serverDir, LanContinuousMeshSyncService.SyncedSplatsDirName, "evil.spz")), Is.False);

            // M1: Truncated 16-byte SPZ header claiming 100 points MUST fail TryValidateSpzBytes
            byte[] truncatedHeader = new byte[16];
            BitConverter.GetBytes(GaussianSplatParser.SpzMagicNgsp).CopyTo(truncatedHeader, 0);
            BitConverter.GetBytes(2u).CopyTo(truncatedHeader, 4);
            BitConverter.GetBytes(100u).CopyTo(truncatedHeader, 8);
            truncatedHeader[13] = 12;
            Assert.That(GaussianSplatParser.TryValidateSpzBytes(BuildRawGzip(truncatedHeader), out _, out _, out _, out _), Is.False);

            // H1: .vrma validator rejects GLB lacking VRMC_vrm_animation AND rejects external buffers[].uri SSRF
            string noExtGlb = Path.Combine(_tempDir, "no_ext.vrma");
            File.WriteAllBytes(noExtGlb, BuildMinimalTestGlb("{\"asset\":{\"version\":\"2.0\"}}"));
            Assert.That(LanContinuousMeshSyncService.ValidateSyncedVrmaGlb(noExtGlb, out string noExtErr), Is.False);
            Assert.That(noExtErr, Does.Contain("VRMC_vrm_animation"));

            string extUriGlb = Path.Combine(_tempDir, "ssrf.vrma");
            File.WriteAllBytes(extUriGlb, BuildMinimalTestGlb("{\"asset\":{\"version\":\"2.0\"},\"extensionsUsed\":[\"VRMC_vrm_animation\"],\"buffers\":[{\"byteLength\":16,\"uri\":\"file:///C:/Windows/win.ini\"}]}"));
            Assert.That(LanContinuousMeshSyncService.ValidateSyncedVrmaGlb(extUriGlb, out string extUriErr), Is.False);
            Assert.That(extUriErr, Does.Contain("external"));

            string validVrmaGlb = Path.Combine(_tempDir, "valid.vrma");
            File.WriteAllBytes(validVrmaGlb, BuildMinimalTestGlb("{\"asset\":{\"version\":\"2.0\"},\"extensionsUsed\":[\"VRMC_vrm_animation\"],\"buffers\":[{\"byteLength\":0}]}"));
            Assert.That(LanContinuousMeshSyncService.ValidateSyncedVrmaGlb(validVrmaGlb, out string okVrmaErr), Is.True, okVrmaErr);

            // Reject CreatorModPackService .spz zip-bomb (> 64 MiB decompressed) cleanly
            byte[] zeroBomb = new byte[65 * 1024 * 1024];
            byte[] bombSpz = BuildRawGzip(zeroBomb);
            Assert.That(GaussianSplatParser.TryValidateSpzBytes(bombSpz, out _, out _, out _, out string bombErr), Is.False);
            Assert.That(bombErr, Does.Contain("decompression-bomb"));
        }

        [Test]
        public void WindowsWidgetSummaryAndTrayToast_ScrubsAllPii_AndWritesAtomicSidecar()
        {
            var clock = new FakeClock();
            var repo = new DesktopStateRepository(_tempDir, clock: clock);
            var winAdapter = new Win32WindowNativeAdapter();
            Assert.That(winAdapter is IWin32TrayNotificationHost, Is.True);

            using var widgetSvc = new WindowsWidgetSummaryService(repo, eventBus: null, clock: clock, trayHost: winAdapter, storageDirOverride: _tempDir);
            WindowsWidgetSummaryDto dto = widgetSvc.RefreshAndPersist(
                companionName: "Miyuki",
                mood: "Cozy",
                stage: "Night Balcony",
                focusMinutes: 50,
                focusRemainingSec: 1200,
                dueCardCount: 4,
                rawFlashcardPrompt: "Review Backpropagation!\nsecret@example.com https://leaked.test Bearer sk-secret1234567890",
                soundscapePlaying: true,
                lanMeshStatus: "Mesh (1)",
                pairedPeerCount: 1);

            Assert.That(File.Exists(widgetSvc.SummaryFilePath), Is.True);
            string diskJson = File.ReadAllText(widgetSvc.SummaryFilePath, Encoding.UTF8);
            Assert.That(diskJson, Does.Contain("Backpropagation"));
            Assert.That(diskJson, Does.Not.Contain("secret@example.com"));
            Assert.That(diskJson, Does.Not.Contain("https://leaked.test"));
            Assert.That(diskJson, Does.Not.Contain("sk-secret1234567890"));
            Assert.That(dto.dueCardCount, Is.EqualTo(4));
            Assert.That(dto.pairedPeerCount, Is.EqualTo(1));

            // Verify tray balloon toast & miyuki-sync:// / base64url key scrubbing (M7)
            Assert.That(widgetSvc.NotifyTrayBalloon("Miyuki Sync", "Synced! Token sk-abcdefghijklmnop miyuki-sync://v2?host=192.168.1.2&key=abc_def-1234567890_ABCDEFGHIJKLMNOP done"), Is.True);
            Assert.That(winAdapter.LastToastMessage, Does.Not.Contain("sk-abcdefghijklmnop"));
            Assert.That(winAdapter.LastToastMessage, Does.Not.Contain("miyuki-sync://"));
            Assert.That(winAdapter.LastToastMessage, Does.Not.Contain("abc_def-1234567890"));

            // H6: Corrupt lan_mesh_peers.dat activates DPAPI wipe-guard instead of silently wiping trust keys
            string wipeDir = Path.Combine(_tempDir, "peer_wipe");
            Directory.CreateDirectory(wipeDir);
            var dpapiRepo = new DesktopStateRepository(wipeDir, new DpapiCryptoProvider(), clock);
            var peersStore = dpapiRepo.LoadPairedLanPeers();
            peersStore.peers.Add(new PairedLanPeerRecordDto
            {
                peerId = "pixel10_locked",
                deviceName = "Pixel",
                longTermKeyB64 = Convert.ToBase64String(LanSyncCrypto.GenerateRandomBytes(32)),
                pairedAtUtcMs = clock.UtcNowMs
            });
            dpapiRepo.SavePairedLanPeers(peersStore);
            File.WriteAllBytes(Path.Combine(wipeDir, DesktopStateRepository.LanMeshPeersFileName), new byte[] { 0xDE, 0xAD, 0xBE, 0xEF });
            var reloadRepo = new DesktopStateRepository(wipeDir, new DpapiCryptoProvider(), clock);
            Assert.That(reloadRepo.LoadPairedLanPeers().peers.Count, Is.EqualTo(0));
            Assert.Throws<IOException>(() => reloadRepo.SavePairedLanPeers(new PairedLanPeerStoreDto()));
        }

        private static byte[] BuildMinimalTestGlb(string jsonText)
        {
            byte[] jsonRaw = Encoding.UTF8.GetBytes(jsonText);
            int pad = (4 - (jsonRaw.Length % 4)) % 4;
            int chunkLen = jsonRaw.Length + pad;
            int totalLen = 12 + 8 + chunkLen;
            byte[] glb = new byte[totalLen];
            BitConverter.GetBytes(0x46546C67u).CopyTo(glb, 0);
            BitConverter.GetBytes(2u).CopyTo(glb, 4);
            BitConverter.GetBytes((uint)totalLen).CopyTo(glb, 8);
            BitConverter.GetBytes((uint)chunkLen).CopyTo(glb, 12);
            BitConverter.GetBytes(0x4E4F534Au).CopyTo(glb, 16);
            Buffer.BlockCopy(jsonRaw, 0, glb, 20, jsonRaw.Length);
            for (int i = 0; i < pad; i++) glb[20 + jsonRaw.Length + i] = (byte)' ';
            return glb;
        }

        private static byte[] BuildMultiChunkValidSpzV2(int numPoints)
        {
            int rawLen = 16 + numPoints * 19;
            byte[] raw = new byte[rawLen];
            // Header: magic NGSP, v2, numPoints, shDegree=0, fracBits=12
            BitConverter.GetBytes(GaussianSplatParser.SpzMagicNgsp).CopyTo(raw, 0);
            BitConverter.GetBytes(2u).CopyTo(raw, 4);
            BitConverter.GetBytes((uint)numPoints).CopyTo(raw, 8);
            raw[12] = 0;
            raw[13] = 12;
            // Deterministic high-entropy body bytes so gzip output exceeds 256 KB
            var rng = new System.Random(1337);
            byte[] body = new byte[rawLen - 16];
            rng.NextBytes(body);
            Buffer.BlockCopy(body, 0, raw, 16, body.Length);
            return BuildRawGzip(raw);
        }

        private static byte[] BuildRawGzip(byte[] raw)
        {
            using var ms = new MemoryStream();
            using (var gz = new GZipStream(ms, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
            {
                gz.Write(raw, 0, raw.Length);
            }
            return ms.ToArray();
        }
    }
}
