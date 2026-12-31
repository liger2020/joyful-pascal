using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using JoyfulPascal.Desktop.Core;

namespace JoyfulPascal.Desktop.Sync
{
    /// <summary>
    /// Cross-platform v3 Continuous Encrypted LAN CRDT Mesh &amp; Resumable Binary Chunk protocol helpers.
    /// Kept intentionally separate from LanSyncCrypto.cs so v2 LanSyncEnvelope (8 fields) and its
    /// schema-locked Direction* constants stay 100% unchanged and backward compatible.
    /// Matches Android sync/LanMeshProtocol.kt and tests/golden/u18_lan_mesh_binary_vectors.json byte-for-byte.
    /// </summary>
    public static class LanMeshProtocol
    {
        public const string WireKindHello = "MESH_HELLO";
        public const string WireKindHelloAck = "MESH_HELLO_ACK";
        public const string WireKindCrdtDeltaReq = "CRDT_DELTA_REQ";
        public const string WireKindCrdtDeltaRes = "CRDT_DELTA_RES";
        public const string WireKindBinaryResumeQuery = "BINARY_RESUME_QUERY";
        public const string WireKindBinaryResumeReply = "BINARY_RESUME_REPLY";
        public const string WireKindBinaryChunkUpload = "BINARY_CHUNK_UPLOAD";
        public const string WireKindBinaryChunkAck = "BINARY_CHUNK_ACK";
        public const string WireKindWellbeingSyncReq = "WELLBEING_STATE_SYNC_REQ";
        public const string WireKindWellbeingSyncRes = "WELLBEING_STATE_SYNC_RES";
        public const int MaxWellbeingStateJsonBytes = 64 * 1024;
        public const string WireKindFlowShieldSyncReq = "FLOW_SHIELD_SYNC_REQ";
        public const string WireKindFlowShieldSyncRes = "FLOW_SHIELD_SYNC_RES";
        public const int MaxFlowShieldJsonBytes = 8 * 1024;
        public const string WireKindSleepBioSyncReq = "SLEEP_BIO_SYNC_REQ";
        public const string WireKindSleepBioSyncRes = "SLEEP_BIO_SYNC_RES";
        public const int MaxSleepBioJsonBytes = 4 * 1024;
        public const string WireKindConcertRemoteCmdReq = "CONCERT_REMOTE_CMD_REQ";
        public const string WireKindConcertRemoteCmdRes = "CONCERT_REMOTE_CMD_RES";
        public const int MaxConcertRemoteJsonBytes = 4 * 1024;
        public const string WireKindRealityLockSyncReq = "REALITY_LOCK_SYNC_REQ";
        public const string WireKindRealityLockSyncRes = "REALITY_LOCK_SYNC_RES";
        public const int MaxRealityLockJsonBytes = 2 * 1024;
        public const string WireKindQuietPulseSignalReq = "QUIET_PULSE_SIGNAL_REQ";
        public const string WireKindQuietPulseSignalRes = "QUIET_PULSE_SIGNAL_RES";
        public const int MaxQuietPulseRequestBytes = 4 * 1024;
        public const int MaxQuietPulseResponseBytes = 8 * 1024;
        public const string WireKindMeshError = "MESH_ERROR";
        public const string MeshRoleClientToServer = "c2s";
        public const string MeshRoleServerToClient = "s2c";

        private static readonly byte[] SessionEncLabel = Encoding.UTF8.GetBytes("miyuki-lan-mesh-enc-v3");
        private static readonly byte[] SessionMacLabel = Encoding.UTF8.GetBytes("miyuki-lan-mesh-mac-v3");
        private static readonly Regex SafePeerIdRegex = new Regex("^[A-Za-z0-9_-]{3,64}$", RegexOptions.Compiled);
        private static readonly Regex SafeHexNonceRegex = new Regex("^[0-9a-fA-F]{16,64}$", RegexOptions.Compiled);
        private static readonly Regex SafeSha256HexRegex = new Regex("^[0-9a-f]{64}$", RegexOptions.Compiled);
        private static readonly Regex SafeAssetIdRegex = new Regex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.Compiled);
        private static readonly Regex SafeFileNameRegex = new Regex("^[A-Za-z0-9][A-Za-z0-9._-]{0,95}$", RegexOptions.Compiled);

        public static bool IsSafePeerId(string peerId) =>
            !string.IsNullOrEmpty(peerId) && SafePeerIdRegex.IsMatch(peerId);

        public static bool IsSafeHexNonce(string hex) =>
            !string.IsNullOrEmpty(hex) && SafeHexNonceRegex.IsMatch(hex);

        public static bool IsSafeSha256Hex(string sha) =>
            !string.IsNullOrEmpty(sha) && SafeSha256HexRegex.IsMatch(sha);

        public static bool IsSafeAssetId(string assetId) =>
            !string.IsNullOrEmpty(assetId) && SafeAssetIdRegex.IsMatch(assetId);

        public static bool IsSafeAssetFileName(string fileName, string assetKind)
        {
            if (string.IsNullOrEmpty(fileName) || !SafeFileNameRegex.IsMatch(fileName)) return false;
            if (fileName.Contains("..", StringComparison.Ordinal)) return false;
            string ext = Path.GetExtension(fileName).ToLowerInvariant();
            return assetKind switch
            {
                LanMeshCaps.AssetKindPhotoDiary => ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".webp",
                LanMeshCaps.AssetKindVrmaDance => ext == ".vrma",
                LanMeshCaps.AssetKindSplatRoom => ext == ".spz" || ext == ".splat" || ext == ".ply" || ext == ".glb" || ext == ".gltf",
                _ => false
            };
        }

        public static string GenerateRandomNonceHex(int byteCount = 16)
        {
            byte[] bytes = new byte[Math.Clamp(byteCount, 16, 32)];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            return ToLowerHex(bytes);
        }

        public static string ComputeHelloMacHex(
            byte[] longTermKey32,
            string peerId,
            string clientNonceHex,
            long clientTimestampMs)
        {
            ValidateKey32(longTermKey32);
            byte[] msg = Encoding.UTF8.GetBytes($"hello|v3|{peerId}|{clientNonceHex}|{clientTimestampMs}");
            return ToLowerHex(ComputeHmacSha256(longTermKey32, msg));
        }

        public static string ComputeAckMacHex(
            byte[] longTermKey32,
            string peerId,
            string clientNonceHex,
            string serverNonceHex,
            long serverTimestampMs)
        {
            ValidateKey32(longTermKey32);
            byte[] msg = Encoding.UTF8.GetBytes($"ack|v3|{peerId}|{clientNonceHex}|{serverNonceHex}|{serverTimestampMs}");
            return ToLowerHex(ComputeHmacSha256(longTermKey32, msg));
        }

        public static void DeriveV3SessionKeys(
            byte[] longTermKey32,
            string peerId,
            string clientNonceHex,
            string serverNonceHex,
            out byte[] sessionKey32,
            out byte[] encKey32,
            out byte[] macKey32)
        {
            ValidateKey32(longTermKey32);
            byte[] info = Encoding.UTF8.GetBytes($"miyuki-lan-mesh-v3-session|{peerId}|{clientNonceHex}|{serverNonceHex}");
            sessionKey32 = ComputeHmacSha256(longTermKey32, info);
            encKey32 = ComputeHmacSha256(sessionKey32, SessionEncLabel);
            macKey32 = ComputeHmacSha256(sessionKey32, SessionMacLabel);
        }

        /// <summary>
        /// Derives a dedicated domain-separated 32-byte long-term paired-peer key from a one-time v2 QR
        /// pairing session (masterKey, sessionId, peerId) identically on Desktop and Android.
        /// </summary>
        public static byte[] DeriveLongTermPeerKey(byte[] v2MasterKey32, string v2SessionId, string peerId)
        {
            ValidateKey32(v2MasterKey32);
            byte[] info = Encoding.UTF8.GetBytes($"miyuki-lan-mesh-ltk-v3|{v2SessionId}|{peerId}");
            return ComputeHmacSha256(v2MasterKey32, info);
        }

        public static string ComputeChunkMacHex(
            byte[] sessionMacKey32,
            string peerId,
            string assetKind,
            string assetId,
            string fileName,
            string assetSha256,
            long offset,
            long totalBytes,
            int chunkIndex,
            byte[] chunkPayload)
        {
            ValidateKey32(sessionMacKey32);
            byte[] hdr = Encoding.UTF8.GetBytes(
                $"chunk|v3|{peerId}|{assetKind}|{assetId}|{fileName}|{assetSha256}|{offset}|{totalBytes}|{chunkIndex}|");
            byte[] payload = chunkPayload ?? Array.Empty<byte>();
            byte[] combined = new byte[hdr.Length + payload.Length];
            Buffer.BlockCopy(hdr, 0, combined, 0, hdr.Length);
            if (payload.Length > 0)
            {
                Buffer.BlockCopy(payload, 0, combined, hdr.Length, payload.Length);
            }
            return ToLowerHex(ComputeHmacSha256(sessionMacKey32, combined));
        }

        /// <summary>
        /// Encrypts a v3 mesh frame payload using session-derived AES-256-CBC + Encrypt-then-MAC HMAC-SHA256
        /// with explicit directional role binding (c2s / s2c) to prevent cross-direction reflection attacks.
        /// </summary>
        public static Dictionary<string, object> EncryptV3Frame(
            byte[] sessionEncKey32,
            byte[] sessionMacKey32,
            string wireKind,
            string peerId,
            long timestampMs,
            string plaintextJson,
            string role = MeshRoleClientToServer,
            string nonceOverride = null,
            byte[] ivOverride = null)
        {
            ValidateKey32(sessionEncKey32);
            ValidateKey32(sessionMacKey32);
            string safeRole = role == MeshRoleServerToClient ? MeshRoleServerToClient : MeshRoleClientToServer;
            string nonce = string.IsNullOrEmpty(nonceOverride) ? GenerateRandomNonceHex(16) : nonceOverride;
            byte[] iv = ivOverride != null && ivOverride.Length == LanSyncCrypto.IvBytes
                ? ivOverride
                : LanSyncCrypto.GenerateRandomBytes(LanSyncCrypto.IvBytes);
            byte[] plainBytes = Encoding.UTF8.GetBytes(plaintextJson ?? "{}");
            byte[] cipherBytes;
            using (var aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = sessionEncKey32;
                aes.IV = iv;
                using (ICryptoTransform enc = aes.CreateEncryptor())
                {
                    cipherBytes = enc.TransformFinalBlock(plainBytes, 0, plainBytes.Length);
                }
            }

            byte[] macBytes = ComputeV3FrameMac(sessionMacKey32, safeRole, wireKind, peerId, nonce, timestampMs, iv, cipherBytes);
            return new Dictionary<string, object>
            {
                { "v", LanMeshCaps.MeshProtocolVersion },
                { "role", safeRole },
                { "kind", wireKind },
                { "peerId", peerId },
                { "nonce", nonce },
                { "timestampMs", timestampMs },
                { "ivB64", Convert.ToBase64String(iv) },
                { "ciphertextB64", Convert.ToBase64String(cipherBytes) },
                { "macHex", ToLowerHex(macBytes) }
            };
        }

        public static bool TryDecryptV3Frame(
            Dictionary<string, object> frameObj,
            byte[] sessionEncKey32,
            byte[] sessionMacKey32,
            string expectedKind,
            string expectedPeerId,
            long nowUtcMs,
            HashSet<string> seenNonces,
            out string plaintextJson,
            out string error,
            string expectedRole = MeshRoleClientToServer,
            long maxSkewMs = LanMeshCaps.HandshakeSkewMs)
        {
            plaintextJson = string.Empty;
            error = string.Empty;

            if (frameObj == null)
            {
                error = "Empty v3 mesh frame.";
                return false;
            }
            if (!TryReadLong(frameObj, "v", out long v) || v != LanMeshCaps.MeshProtocolVersion)
            {
                error = "Unsupported v3 mesh frame version.";
                return false;
            }
            string role = ReadString(frameObj, "role");
            string safeExpectedRole = expectedRole == MeshRoleServerToClient ? MeshRoleServerToClient : MeshRoleClientToServer;
            if (!string.Equals(role, safeExpectedRole, StringComparison.Ordinal))
            {
                error = $"Unexpected mesh frame role '{role}' (expected '{safeExpectedRole}').";
                return false;
            }
            string kind = ReadString(frameObj, "kind");
            if (!string.Equals(kind, expectedKind, StringComparison.Ordinal))
            {
                error = $"Unexpected mesh frame kind '{kind}' (expected '{expectedKind}').";
                return false;
            }
            string peerId = ReadString(frameObj, "peerId");
            if (!string.Equals(peerId, expectedPeerId, StringComparison.Ordinal))
            {
                error = "Mesh frame peerId mismatch.";
                return false;
            }
            string nonce = ReadString(frameObj, "nonce");
            if (!IsSafeHexNonce(nonce))
            {
                error = "Invalid mesh frame nonce.";
                return false;
            }
            if (!TryReadLong(frameObj, "timestampMs", out long tsMs))
            {
                error = "Missing mesh frame timestamp.";
                return false;
            }
            if (maxSkewMs >= 0L && Math.Abs(nowUtcMs - tsMs) > maxSkewMs)
            {
                error = "Mesh frame timestamp outside allowed skew window.";
                return false;
            }
            if (seenNonces != null && seenNonces.Contains(nonce))
            {
                error = "Replayed mesh frame nonce rejected.";
                return false;
            }

            byte[] iv;
            byte[] cipher;
            byte[] providedMac;
            try
            {
                iv = Convert.FromBase64String(ReadString(frameObj, "ivB64"));
                cipher = Convert.FromBase64String(ReadString(frameObj, "ciphertextB64"));
                providedMac = FromHex(ReadString(frameObj, "macHex"));
            }
            catch (Exception)
            {
                error = "Malformed base64/hex in v3 mesh frame.";
                return false;
            }
            if (iv.Length != LanSyncCrypto.IvBytes || cipher.Length == 0 || (cipher.Length % 16) != 0 || providedMac.Length != LanSyncCrypto.MacBytes)
            {
                error = "Invalid IV, ciphertext, or MAC length in v3 mesh frame.";
                return false;
            }

            byte[] expectedMac = ComputeV3FrameMac(sessionMacKey32, safeExpectedRole, kind, peerId, nonce, tsMs, iv, cipher);
            if (!ConstantTimeEquals(expectedMac, providedMac))
            {
                error = "Mesh frame MAC authentication failed.";
                return false;
            }

            seenNonces?.Add(nonce);
            try
            {
                using (var aes = Aes.Create())
                {
                    aes.KeySize = 256;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = sessionEncKey32;
                    aes.IV = iv;
                    using (ICryptoTransform dec = aes.CreateDecryptor())
                    {
                        byte[] plain = dec.TransformFinalBlock(cipher, 0, cipher.Length);
                        plaintextJson = Encoding.UTF8.GetString(plain);
                        return true;
                    }
                }
            }
            catch (CryptographicException)
            {
                error = "Mesh frame AES decryption failed.";
                return false;
            }
        }

        /// <summary>
        /// Appends backward-compatible optional mesh hints (&amp;mesh=1&amp;pid=...&amp;mport=...) to a v2 QR URI
        /// while staying well inside QrMatrixEncoder's 287-byte Version 12 Level M capacity.
        /// </summary>
        public static string AppendOptionalMeshHintsToQrUri(string baseV2Uri, string localPeerId, int meshPort)
        {
            if (string.IsNullOrWhiteSpace(baseV2Uri) || !IsSafePeerId(localPeerId) || meshPort <= 0 || meshPort > 65535)
            {
                return baseV2Uri ?? string.Empty;
            }
            string candidate = $"{baseV2Uri}&mesh=1&pid={Uri.EscapeDataString(localPeerId)}&mport={meshPort}";
            return Encoding.UTF8.GetByteCount(candidate) <= 250 ? candidate : baseV2Uri;
        }

        public static bool TryExtractMeshHintsFromQrUri(string rawUri, out string peerId, out int meshPort)
        {
            peerId = string.Empty;
            meshPort = 0;
            if (string.IsNullOrWhiteSpace(rawUri) || !Uri.TryCreate(rawUri.Trim(), UriKind.Absolute, out Uri parsed))
            {
                return false;
            }
            string q = parsed.Query.TrimStart('?');
            if (q.Length == 0) return false;
            bool hasMesh = false;
            string[] pairs = q.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                int eq = pairs[i].IndexOf('=');
                if (eq <= 0) continue;
                string k = Uri.UnescapeDataString(pairs[i].Substring(0, eq));
                string v = Uri.UnescapeDataString(pairs[i].Substring(eq + 1));
                if (k == "mesh" && v == "1") hasMesh = true;
                else if (k == "pid" && IsSafePeerId(v)) peerId = v;
                else if (k == "mport" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mp) && mp > 0 && mp <= 65535)
                {
                    meshPort = mp;
                }
            }
            return hasMesh && !string.IsNullOrEmpty(peerId) && meshPort > 0;
        }

        public static bool ConstantTimeEqualsHex(string aHex, string bHex)
        {
            if (string.IsNullOrEmpty(aHex) || string.IsNullOrEmpty(bHex) || aHex.Length != bHex.Length) return false;
            int diff = 0;
            for (int i = 0; i < aHex.Length; i++)
            {
                diff |= char.ToLowerInvariant(aHex[i]) ^ char.ToLowerInvariant(bHex[i]);
            }
            return diff == 0;
        }

        public static bool ConstantTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        public static string ComputeSha256Hex(byte[] data)
        {
            using var sha = SHA256.Create();
            return ToLowerHex(sha.ComputeHash(data ?? Array.Empty<byte>()));
        }

        public static string ComputeFileSha256Hex(string filePath)
        {
            using var sha = SHA256.Create();
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return ToLowerHex(sha.ComputeHash(fs));
        }

        public static string ToLowerHex(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return string.Empty;
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
            {
                sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static byte[] FromHex(string hex)
        {
            if (string.IsNullOrEmpty(hex) || (hex.Length % 2) != 0) throw new FormatException("Invalid hex length.");
            byte[] res = new byte[hex.Length / 2];
            for (int i = 0; i < res.Length; i++)
            {
                res[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            }
            return res;
        }

        private static byte[] ComputeV3FrameMac(
            byte[] macKey32,
            string role,
            string kind,
            string peerId,
            string nonce,
            long timestampMs,
            byte[] iv,
            byte[] cipher)
        {
            byte[] prefix = Encoding.UTF8.GetBytes($"v3|{role}|{kind}|{peerId}|{nonce}|{timestampMs}|");
            byte[] auth = new byte[prefix.Length + iv.Length + cipher.Length];
            Buffer.BlockCopy(prefix, 0, auth, 0, prefix.Length);
            Buffer.BlockCopy(iv, 0, auth, prefix.Length, iv.Length);
            Buffer.BlockCopy(cipher, 0, auth, prefix.Length + iv.Length, cipher.Length);
            return ComputeHmacSha256(macKey32, auth);
        }

        private static byte[] ComputeHmacSha256(byte[] key, byte[] data)
        {
            using var hmac = new HMACSHA256(key);
            return hmac.ComputeHash(data);
        }

        private static void ValidateKey32(byte[] key)
        {
            if (key == null || key.Length != LanSyncCrypto.MasterKeyBytes)
            {
                throw new ArgumentException("Key must be exactly 32 bytes.", nameof(key));
            }
        }

        internal static string ReadString(Dictionary<string, object> obj, string key)
        {
            if (obj != null && obj.TryGetValue(key, out object v) && v is string s) return s;
            return string.Empty;
        }

        internal static bool TryReadLong(Dictionary<string, object> obj, string key, out long val)
        {
            val = 0L;
            if (obj == null || !obj.TryGetValue(key, out object v) || v == null) return false;
            if (v is long l) { val = l; return true; }
            if (v is int i) { val = i; return true; }
            if (v is double d && double.IsFinite(d) && d >= long.MinValue && d <= long.MaxValue && Math.Abs(d - Math.Truncate(d)) < 1e-9)
            {
                val = (long)d;
                return true;
            }
            return false;
        }
    }
}
