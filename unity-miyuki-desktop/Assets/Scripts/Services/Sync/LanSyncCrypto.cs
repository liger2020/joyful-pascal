using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;

namespace JoyfulPascal.Desktop.Sync
{
    /// <summary>
    /// Strict literal-IP validator permitting ONLY private RFC-1918 LAN, loopback,
    /// and IPv6 ::1 / fc00::/7 (ULA) addresses without performing any DNS resolution.
    /// </summary>
    public static class LanIpValidator
    {
        public static bool IsAllowedPrivateLanOrLoopback(string host)
        {
            return TryParseAllowedAddress(host, out _);
        }

        public static bool TryParseAllowedAddress(string host, out IPAddress address)
        {
            address = null;
            if (string.IsNullOrWhiteSpace(host)) return false;

            string trimmed = host.Trim();
            for (int i = 0; i < trimmed.Length; i++)
            {
                char ch = trimmed[i];
                if (char.IsControl(ch) || char.IsWhiteSpace(ch) || ch == '%')
                {
                    return false;
                }
            }

            if (trimmed.StartsWith("[", StringComparison.Ordinal) &&
                trimmed.EndsWith("]", StringComparison.Ordinal) &&
                trimmed.Length >= 4)
            {
                trimmed = trimmed.Substring(1, trimmed.Length - 2);
            }
            else if (trimmed.IndexOf('[') >= 0 || trimmed.IndexOf(']') >= 0)
            {
                return false;
            }

            if (TryParseStrictIpv4Bytes(trimmed, out byte[] ipv4))
            {
                if (IsAllowedIpv4(ipv4))
                {
                    address = new IPAddress(ipv4);
                    return true;
                }
                return false;
            }

            if (TryParseStrictIpv6Bytes(trimmed, out byte[] ipv6))
            {
                if (IsAllowedIpv6(ipv6))
                {
                    address = new IPAddress(ipv6);
                    return true;
                }
                return false;
            }

            return false;
        }

        public static bool IsAllowedIpv4(byte[] b)
        {
            if (b == null || b.Length != 4) return false;
            byte b0 = b[0];
            byte b1 = b[1];

            // 10.0.0.0/8
            if (b0 == 10) return true;
            // 172.16.0.0/12
            if (b0 == 172 && b1 >= 16 && b1 <= 31) return true;
            // 192.168.0.0/16
            if (b0 == 192 && b1 == 168) return true;
            // 127.0.0.0/8 (loopback)
            if (b0 == 127) return true;

            return false;
        }

        public static bool IsAllowedIpv6(byte[] b)
        {
            if (b == null || b.Length != 16) return false;

            // ::1 loopback
            bool isLoopback = true;
            for (int i = 0; i < 15; i++)
            {
                if (b[i] != 0)
                {
                    isLoopback = false;
                    break;
                }
            }
            if (isLoopback && b[15] == 1) return true;

            // fc00::/7 Unique Local Address (fc00..fdff)
            return (b[0] & 0xFE) == 0xFC;
        }

        private static bool TryParseStrictIpv4Bytes(string s, out byte[] bytes)
        {
            bytes = null;
            string[] parts = s.Split('.');
            if (parts.Length != 4) return false;

            var result = new byte[4];
            for (int i = 0; i < 4; i++)
            {
                string part = parts[i];
                if (part.Length == 0 || part.Length > 3) return false;
                if (part.Length > 1 && part[0] == '0') return false;

                int val = 0;
                for (int j = 0; j < part.Length; j++)
                {
                    char c = part[j];
                    if (c < '0' || c > '9') return false;
                    val = val * 10 + (c - '0');
                }
                if (val < 0 || val > 255) return false;
                result[i] = (byte)val;
            }

            bytes = result;
            return true;
        }

        private static bool TryParseStrictIpv6Bytes(string s, out byte[] bytes)
        {
            bytes = null;
            if (s.IndexOf(':') < 0 || s.IndexOf('.') >= 0) return false;

            int doubleColonIdx = s.IndexOf("::", StringComparison.Ordinal);
            if (doubleColonIdx >= 0 && s.IndexOf("::", doubleColonIdx + 2, StringComparison.Ordinal) >= 0)
            {
                return false;
            }

            var groups = new ushort[8];
            if (doubleColonIdx >= 0)
            {
                string leftStr = s.Substring(0, doubleColonIdx);
                string rightStr = s.Substring(doubleColonIdx + 2);
                string[] leftParts = leftStr.Length == 0 ? Array.Empty<string>() : leftStr.Split(':');
                string[] rightParts = rightStr.Length == 0 ? Array.Empty<string>() : rightStr.Split(':');

                if (leftParts.Length + rightParts.Length >= 8) return false;

                for (int i = 0; i < leftParts.Length; i++)
                {
                    if (!TryParseHexGroup(leftParts[i], out groups[i])) return false;
                }
                int rightStart = 8 - rightParts.Length;
                for (int i = 0; i < rightParts.Length; i++)
                {
                    if (!TryParseHexGroup(rightParts[i], out groups[rightStart + i])) return false;
                }
            }
            else
            {
                string[] parts = s.Split(':');
                if (parts.Length != 8) return false;
                for (int i = 0; i < 8; i++)
                {
                    if (!TryParseHexGroup(parts[i], out groups[i])) return false;
                }
            }

            var outBytes = new byte[16];
            for (int i = 0; i < 8; i++)
            {
                outBytes[i * 2] = (byte)(groups[i] >> 8);
                outBytes[i * 2 + 1] = (byte)(groups[i] & 0xFF);
            }
            bytes = outBytes;
            return true;
        }

        private static bool TryParseHexGroup(string token, out ushort value)
        {
            value = 0;
            if (string.IsNullOrEmpty(token) || token.Length > 4) return false;
            for (int i = 0; i < token.Length; i++)
            {
                char c = token[i];
                bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!isHex) return false;
            }
            return ushort.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }
    }

    public sealed class LanSyncPairingUri
    {
        public const string Scheme = "miyuki-sync";
        public const string Authority = "v2";

        public string Host { get; }
        public int Port { get; }
        public string SessionId { get; }
        public byte[] MasterKey { get; }
        public long ExpiresAtUtcMs { get; }
        public string RawUri { get; }

        public LanSyncPairingUri(string host, int port, string sessionId, byte[] masterKey, long expiresAtUtcMs, string rawUri = null)
        {
            Host = host ?? string.Empty;
            Port = port;
            SessionId = sessionId ?? string.Empty;
            MasterKey = masterKey ?? Array.Empty<byte>();
            ExpiresAtUtcMs = expiresAtUtcMs;
            RawUri = string.IsNullOrEmpty(rawUri)
                ? Build(Host, Port, SessionId, MasterKey, ExpiresAtUtcMs)
                : rawUri;
        }

        public static string Build(string host, int port, string sessionId, byte[] masterKey, long expiresAtUtcMs)
        {
            if (!LanIpValidator.IsAllowedPrivateLanOrLoopback(host))
            {
                throw new ArgumentException($"Disallowed LAN host '{host}'.", nameof(host));
            }
            if (port < 1 || port > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(port), "Port must be in 1..65535.");
            }
            if (!IsSafeSessionId(sessionId))
            {
                throw new ArgumentException("Invalid sessionId.", nameof(sessionId));
            }
            if (masterKey == null || masterKey.Length != 32)
            {
                throw new ArgumentException("Master key must be exactly 32 bytes.", nameof(masterKey));
            }

            string cleanHost = host.Trim();
            if (cleanHost.StartsWith("[", StringComparison.Ordinal) && cleanHost.EndsWith("]", StringComparison.Ordinal))
            {
                cleanHost = cleanHost.Substring(1, cleanHost.Length - 2);
            }

            string keyB64Url = LanSyncCrypto.ToBase64UrlNoPadding(masterKey);
            return $"{Scheme}://{Authority}?host={Uri.EscapeDataString(cleanHost)}&port={port.ToString(CultureInfo.InvariantCulture)}&sid={Uri.EscapeDataString(sessionId)}&key={keyB64Url}&exp={expiresAtUtcMs.ToString(CultureInfo.InvariantCulture)}";
        }

        public static bool TryParse(string uri, long nowUtcMs, out LanSyncPairingUri parsed, out string error)
        {
            parsed = null;
            if (string.IsNullOrWhiteSpace(uri))
            {
                error = "Pairing URI is empty.";
                return false;
            }

            string trimmed = uri.Trim();
            string prefix = $"{Scheme}://{Authority}?";
            if (!trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                error = "Pairing URI must begin with miyuki-sync://v2?";
                return false;
            }

            string query = trimmed.Substring(prefix.Length);
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            string[] pairs = query.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                string kv = pairs[i];
                if (string.IsNullOrEmpty(kv)) continue;
                int eq = kv.IndexOf('=');
                if (eq <= 0)
                {
                    error = "Malformed query parameter in pairing URI.";
                    return false;
                }
                string k = Uri.UnescapeDataString(kv.Substring(0, eq));
                string v = Uri.UnescapeDataString(kv.Substring(eq + 1));
                map[k] = v;
            }

            if (!map.TryGetValue("host", out string host) || !LanIpValidator.IsAllowedPrivateLanOrLoopback(host))
            {
                error = "Pairing host is missing or not an allowed private-LAN/loopback IP.";
                return false;
            }

            if (!map.TryGetValue("port", out string portStr) ||
                !int.TryParse(portStr, NumberStyles.None, CultureInfo.InvariantCulture, out int port) ||
                port < 1 || port > 65535)
            {
                error = "Pairing port is invalid.";
                return false;
            }

            if (!map.TryGetValue("sid", out string sid) || !IsSafeSessionId(sid))
            {
                error = "Pairing session ID is invalid.";
                return false;
            }

            if (!map.TryGetValue("key", out string keyStr) ||
                !LanSyncCrypto.TryFromBase64UrlNoPadding(keyStr, out byte[] keyBytes) ||
                keyBytes.Length != 32)
            {
                error = "Pairing key must be 32-byte base64url without padding.";
                return false;
            }

            if (!map.TryGetValue("exp", out string expStr) ||
                !long.TryParse(expStr, NumberStyles.None, CultureInfo.InvariantCulture, out long expMs) ||
                expMs <= 0)
            {
                error = "Pairing expiry timestamp is invalid.";
                return false;
            }

            if (nowUtcMs > expMs)
            {
                error = "Pairing QR session has expired.";
                return false;
            }

            string cleanHost = host.Trim();
            if (cleanHost.StartsWith("[", StringComparison.Ordinal) && cleanHost.EndsWith("]", StringComparison.Ordinal))
            {
                cleanHost = cleanHost.Substring(1, cleanHost.Length - 2);
            }

            parsed = new LanSyncPairingUri(cleanHost, port, sid, keyBytes, expMs, trimmed);
            error = string.Empty;
            return true;
        }

        public static bool IsSafeSessionId(string sid)
        {
            if (string.IsNullOrEmpty(sid) || sid.Length > 64) return false;
            for (int i = 0; i < sid.Length; i++)
            {
                char c = sid[i];
                bool ok = (c >= 'a' && c <= 'z') ||
                          (c >= 'A' && c <= 'Z') ||
                          (c >= '0' && c <= '9') ||
                          c == '_' || c == '-';
                if (!ok) return false;
            }
            return true;
        }
    }

    public sealed class LanSyncEnvelope
    {
        public int v = LanSyncCrypto.ProtocolVersion;
        public string sessionId = string.Empty;
        public string direction = string.Empty;
        public string nonce = string.Empty;
        public long timestampMs;
        public string ivB64 = string.Empty;
        public string ciphertextB64 = string.Empty;
        public string macB64 = string.Empty;

        public string ToJson()
        {
            var dict = new Dictionary<string, object>
            {
                { "v", v },
                { "sessionId", sessionId },
                { "direction", direction },
                { "nonce", nonce },
                { "timestampMs", timestampMs },
                { "ivB64", ivB64 },
                { "ciphertextB64", ciphertextB64 },
                { "macB64", macB64 }
            };
            return MiniJson.Serialize(dict, prettyPrint: false);
        }
    }

    /// <summary>
    /// Cross-platform Encrypt-then-MAC (AES-256-CBC-PKCS7 + HMAC-SHA256) wire crypto
    /// and 4-byte big-endian TCP frame codec matching Android LanSyncCrypto.kt byte-for-byte.
    /// </summary>
    public static class LanSyncCrypto
    {
        public const int ProtocolVersion = 2;
        public const int MasterKeyBytes = 32;
        public const int SubkeyBytes = 32;
        public const int IvBytes = 16;
        public const int MacBytes = 32;
        public const int MaxFrameBytes = 8 * 1024 * 1024;
        public const long DefaultTimestampSkewMs = 5L * 60L * 1000L;

        public const string DirectionClientToDesktop = "client_to_desktop";
        public const string DirectionDesktopToClient = "desktop_to_client";

        private static readonly byte[] EncContext = Encoding.UTF8.GetBytes("miyuki-lan-sync-enc-v2");
        private static readonly byte[] MacContext = Encoding.UTF8.GetBytes("miyuki-lan-sync-mac-v2");

        public static byte[] GenerateRandomBytes(int length)
        {
            var bytes = new byte[length];
            using var rng = RandomNumberGenerator.Create();
            rng.GetBytes(bytes);
            return bytes;
        }

        public static string ToBase64UrlNoPadding(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return string.Empty;
            return Convert.ToBase64String(bytes)
                .Replace('+', '-')
                .Replace('/', '_')
                .TrimEnd('=');
        }

        public static bool TryFromBase64UrlNoPadding(string base64Url, out byte[] bytes)
        {
            bytes = null;
            if (string.IsNullOrWhiteSpace(base64Url) || base64Url.IndexOf('=') >= 0) return false;
            string s = base64Url.Replace('-', '+').Replace('_', '/');
            switch (s.Length % 4)
            {
                case 0: break;
                case 2: s += "=="; break;
                case 3: s += "="; break;
                default: return false;
            }

            try
            {
                bytes = Convert.FromBase64String(s);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        public static void DeriveSubkeys(byte[] masterKey, out byte[] encKey, out byte[] macKey)
        {
            if (masterKey == null || masterKey.Length != MasterKeyBytes)
            {
                throw new ArgumentException("Master key must be 32 bytes.", nameof(masterKey));
            }

            using var hmac = new HMACSHA256(masterKey);
            encKey = hmac.ComputeHash(EncContext);
            macKey = hmac.ComputeHash(MacContext);
        }

        public static byte[] BuildAuthBytes(string sessionId, string direction, string nonce, long timestampMs, byte[] iv, byte[] ciphertext)
        {
            string header = $"v{ProtocolVersion}|{sessionId}|{direction}|{nonce}|{timestampMs.ToString(CultureInfo.InvariantCulture)}|";
            byte[] headerBytes = Encoding.UTF8.GetBytes(header);
            var authBytes = new byte[headerBytes.Length + iv.Length + ciphertext.Length];
            Buffer.BlockCopy(headerBytes, 0, authBytes, 0, headerBytes.Length);
            Buffer.BlockCopy(iv, 0, authBytes, headerBytes.Length, iv.Length);
            Buffer.BlockCopy(ciphertext, 0, authBytes, headerBytes.Length + iv.Length, ciphertext.Length);
            return authBytes;
        }

        public static LanSyncEnvelope EncryptEnvelope(
            byte[] masterKey,
            string sessionId,
            string direction,
            long timestampMs,
            string plaintextJson,
            byte[] ivOverride = null,
            string nonceOverride = null)
        {
            if (masterKey == null || masterKey.Length != MasterKeyBytes)
            {
                throw new ArgumentException("Master key must be 32 bytes.", nameof(masterKey));
            }
            if (string.IsNullOrEmpty(sessionId))
            {
                throw new ArgumentException("sessionId cannot be empty.", nameof(sessionId));
            }
            if (!string.Equals(direction, DirectionClientToDesktop, StringComparison.Ordinal) &&
                !string.Equals(direction, DirectionDesktopToClient, StringComparison.Ordinal))
            {
                throw new ArgumentException($"Invalid direction '{direction}'.", nameof(direction));
            }

            byte[] iv = ivOverride != null ? (byte[])ivOverride.Clone() : GenerateRandomBytes(IvBytes);
            if (iv.Length != IvBytes)
            {
                throw new ArgumentException("IV must be 16 bytes.", nameof(ivOverride));
            }

            string nonce = string.IsNullOrEmpty(nonceOverride)
                ? ToBase64UrlNoPadding(GenerateRandomBytes(16))
                : nonceOverride;

            DeriveSubkeys(masterKey, out byte[] encKey, out byte[] macKey);

            byte[] plainBytes = Encoding.UTF8.GetBytes(plaintextJson ?? string.Empty);
            byte[] ciphertext;
            using (var aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.BlockSize = 128;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = encKey;
                aes.IV = iv;

                using var encryptor = aes.CreateEncryptor();
                ciphertext = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);
            }

            byte[] authBytes = BuildAuthBytes(sessionId, direction, nonce, timestampMs, iv, ciphertext);
            byte[] mac;
            using (var hmac = new HMACSHA256(macKey))
            {
                mac = hmac.ComputeHash(authBytes);
            }

            return new LanSyncEnvelope
            {
                v = ProtocolVersion,
                sessionId = sessionId,
                direction = direction,
                nonce = nonce,
                timestampMs = timestampMs,
                ivB64 = Convert.ToBase64String(iv),
                ciphertextB64 = Convert.ToBase64String(ciphertext),
                macB64 = Convert.ToBase64String(mac)
            };
        }

        public static bool TryDecryptEnvelope(
            byte[] masterKey,
            string expectedSessionId,
            string expectedDirection,
            string envelopeJson,
            long nowUtcMs,
            out string plaintextJson,
            out string error,
            ISet<string> seenNonces = null,
            object nonceLock = null,
            long maxSkewMs = DefaultTimestampSkewMs)
        {
            plaintextJson = null;

            if (masterKey == null || masterKey.Length != MasterKeyBytes)
            {
                error = "Invalid master key.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(envelopeJson))
            {
                error = "Envelope JSON is empty.";
                return false;
            }

            if (!MiniJson.TryDeserialize(envelopeJson, out object rawRoot, out string parseErr) ||
                rawRoot is not Dictionary<string, object> root)
            {
                error = $"Malformed envelope JSON: {parseErr}";
                return false;
            }

            if (!TryGetInt(root, "v", out int version) || version != ProtocolVersion)
            {
                error = $"Unsupported envelope version {version}.";
                return false;
            }

            string sessionId = root.TryGetValue("sessionId", out object sidObj) ? sidObj as string : null;
            if (!string.Equals(sessionId, expectedSessionId, StringComparison.Ordinal))
            {
                error = "Envelope sessionId mismatch.";
                return false;
            }

            string direction = root.TryGetValue("direction", out object dirObj) ? dirObj as string : null;
            if (!string.Equals(direction, expectedDirection, StringComparison.Ordinal))
            {
                error = "Envelope direction mismatch.";
                return false;
            }

            string nonce = root.TryGetValue("nonce", out object nonceObj) ? nonceObj as string : null;
            if (string.IsNullOrWhiteSpace(nonce) || nonce.Length > 128)
            {
                error = "Envelope nonce missing or invalid.";
                return false;
            }

            if (!TryGetLong(root, "timestampMs", out long timestampMs))
            {
                error = "Envelope timestampMs missing.";
                return false;
            }

            if (maxSkewMs >= 0 && Math.Abs(nowUtcMs - timestampMs) > maxSkewMs)
            {
                error = "Envelope timestamp outside freshness window.";
                return false;
            }

            if (seenNonces != null)
            {
                bool alreadySeen;
                if (nonceLock != null)
                {
                    lock (nonceLock) { alreadySeen = seenNonces.Contains(nonce); }
                }
                else
                {
                    alreadySeen = seenNonces.Contains(nonce);
                }

                if (alreadySeen)
                {
                    error = "Replay detected: envelope nonce already used.";
                    return false;
                }
            }

            if (!TryDecodeB64Field(root, "ivB64", out byte[] iv) || iv.Length != IvBytes)
            {
                error = "Envelope IV invalid.";
                return false;
            }

            if (!TryDecodeB64Field(root, "ciphertextB64", out byte[] ciphertext) ||
                ciphertext.Length == 0 ||
                ciphertext.Length % 16 != 0)
            {
                error = "Envelope ciphertext invalid.";
                return false;
            }

            if (!TryDecodeB64Field(root, "macB64", out byte[] providedMac) || providedMac.Length != MacBytes)
            {
                error = "Envelope MAC invalid.";
                return false;
            }

            DeriveSubkeys(masterKey, out byte[] encKey, out byte[] macKey);
            byte[] authBytes = BuildAuthBytes(sessionId, direction, nonce, timestampMs, iv, ciphertext);
            byte[] expectedMac;
            using (var hmac = new HMACSHA256(macKey))
            {
                expectedMac = hmac.ComputeHash(authBytes);
            }

            if (!ConstantTimeEquals(expectedMac, providedMac))
            {
                error = "Envelope MAC verification failed.";
                return false;
            }

            if (seenNonces != null)
            {
                if (nonceLock != null)
                {
                    lock (nonceLock)
                    {
                        if (!seenNonces.Add(nonce))
                        {
                            error = "Replay detected: envelope nonce already used.";
                            return false;
                        }
                    }
                }
                else if (!seenNonces.Add(nonce))
                {
                    error = "Replay detected: envelope nonce already used.";
                    return false;
                }
            }

            try
            {
                using var aes = Aes.Create();
                aes.KeySize = 256;
                aes.BlockSize = 128;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = encKey;
                aes.IV = iv;

                using var decryptor = aes.CreateDecryptor();
                byte[] plainBytes = decryptor.TransformFinalBlock(ciphertext, 0, ciphertext.Length);
                plaintextJson = Encoding.UTF8.GetString(plainBytes);
                error = string.Empty;
                return true;
            }
            catch (CryptographicException ex)
            {
                error = $"AES decryption failed: {ex.Message}";
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public static bool ConstantTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
            {
                diff |= a[i] ^ b[i];
            }
            return diff == 0;
        }

        public static async Task WriteFramedUtf8Async(Stream stream, string payload, CancellationToken ct)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            byte[] body = Encoding.UTF8.GetBytes(payload ?? string.Empty);
            if (body.Length <= 0 || body.Length > MaxFrameBytes)
            {
                throw new InvalidOperationException($"Frame length {body.Length} out of allowed bounds 1..{MaxFrameBytes}.");
            }

            byte[] header = new byte[4];
            header[0] = (byte)((body.Length >> 24) & 0xFF);
            header[1] = (byte)((body.Length >> 16) & 0xFF);
            header[2] = (byte)((body.Length >> 8) & 0xFF);
            header[3] = (byte)(body.Length & 0xFF);

            await stream.WriteAsync(header, 0, 4, ct).ConfigureAwait(false);
            await stream.WriteAsync(body, 0, body.Length, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }

        public static async Task<string> ReadFramedUtf8Async(Stream stream, CancellationToken ct)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            byte[] header = await ReadExactAsync(stream, 4, ct).ConfigureAwait(false);
            uint len = ((uint)header[0] << 24) |
                       ((uint)header[1] << 16) |
                       ((uint)header[2] << 8) |
                       header[3];
            if (len == 0 || len > MaxFrameBytes)
            {
                throw new InvalidDataException($"Frame length {len} outside allowed 1..{MaxFrameBytes} byte bounds.");
            }

            byte[] body = await ReadExactAsync(stream, (int)len, ct).ConfigureAwait(false);
            return Encoding.UTF8.GetString(body);
        }

        private static async Task<byte[]> ReadExactAsync(Stream stream, int count, CancellationToken ct)
        {
            var buf = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int read = await stream.ReadAsync(buf, offset, count - offset, ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    throw new EndOfStreamException("Unexpected EOF while reading framed LAN sync packet.");
                }
                offset += read;
            }
            return buf;
        }

        public static string DiscoverBestLanIpv4Address()
        {
            try
            {
                string bestPrimary = null;
                string bestFallback = null;

                NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < interfaces.Length; i++)
                {
                    NetworkInterface nic = interfaces[i];
                    if (nic == null ||
                        nic.OperationalStatus != OperationalStatus.Up ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    {
                        continue;
                    }

                    string nameDesc = ((nic.Name ?? string.Empty) + " " + (nic.Description ?? string.Empty)).ToLowerInvariant();
                    bool looksVirtual = nameDesc.Contains("vethernet") ||
                                        nameDesc.Contains("hyper-v") ||
                                        nameDesc.Contains("wsl") ||
                                        nameDesc.Contains("vmware") ||
                                        nameDesc.Contains("virtualbox") ||
                                        nameDesc.Contains("vbox") ||
                                        nameDesc.Contains("tailscale") ||
                                        nameDesc.Contains("zerotier") ||
                                        nameDesc.Contains("loopback") ||
                                        nameDesc.Contains("docker");

                    IPInterfaceProperties props = nic.GetIPProperties();
                    if (props == null) continue;

                    for (int j = 0; j < props.UnicastAddresses.Count; j++)
                    {
                        UnicastIPAddressInformation ua = props.UnicastAddresses[j];
                        if (ua?.Address == null || ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;

                        byte[] raw = ua.Address.GetAddressBytes();
                        if (!LanIpValidator.IsAllowedIpv4(raw) || raw[0] == 127) continue;

                        string ipStr = ua.Address.ToString();
                        bool hasGateway = props.GatewayAddresses != null && props.GatewayAddresses.Count > 0;
                        if (!looksVirtual && hasGateway)
                        {
                            return ipStr;
                        }
                        if (!looksVirtual && bestPrimary == null)
                        {
                            bestPrimary = ipStr;
                        }
                        if (bestFallback == null)
                        {
                            bestFallback = ipStr;
                        }
                    }
                }

                return bestPrimary ?? bestFallback ?? "127.0.0.1";
            }
            catch (Exception)
            {
                return "127.0.0.1";
            }
        }

        private static bool TryGetInt(Dictionary<string, object> root, string key, out int value)
        {
            value = 0;
            if (!root.TryGetValue(key, out object obj) || obj == null) return false;
            if (obj is long l)
            {
                if (l < int.MinValue || l > int.MaxValue) return false;
                value = (int)l;
                return true;
            }
            if (obj is int i) { value = i; return true; }
            return false;
        }

        private static bool TryGetLong(Dictionary<string, object> root, string key, out long value)
        {
            value = 0;
            if (!root.TryGetValue(key, out object obj) || obj == null) return false;
            if (obj is long l) { value = l; return true; }
            if (obj is int i) { value = i; return true; }
            return false;
        }

        private static bool TryDecodeB64Field(Dictionary<string, object> root, string key, out byte[] bytes)
        {
            bytes = null;
            if (!root.TryGetValue(key, out object obj) || obj is not string s || string.IsNullOrWhiteSpace(s))
            {
                return false;
            }
            try
            {
                bytes = Convert.FromBase64String(s);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }

    public sealed class LanSyncSession
    {
        private readonly HashSet<string> _seenNonces = new HashSet<string>(StringComparer.Ordinal);
        private readonly object _nonceLock = new object();

        public string SessionId { get; }
        public byte[] MasterKey { get; }
        public long ExpiresAtUtcMs { get; }
        public string Host { get; }
        public int Port { get; }
        public string PairingUri { get; }

        public LanSyncSession(string host, int port, string sessionId, byte[] masterKey, long expiresAtUtcMs)
        {
            Host = host;
            Port = port;
            SessionId = sessionId;
            MasterKey = (byte[])masterKey.Clone();
            ExpiresAtUtcMs = expiresAtUtcMs;
            PairingUri = LanSyncPairingUri.Build(host, port, sessionId, masterKey, expiresAtUtcMs);
        }

        public bool TryDecryptClientFrame(string envelopeJson, long nowUtcMs, out string plaintextJson, out string error)
        {
            if (nowUtcMs > ExpiresAtUtcMs)
            {
                plaintextJson = null;
                error = "Pairing session expired.";
                return false;
            }

            return LanSyncCrypto.TryDecryptEnvelope(
                MasterKey,
                SessionId,
                LanSyncCrypto.DirectionClientToDesktop,
                envelopeJson,
                nowUtcMs,
                out plaintextJson,
                out error,
                _seenNonces,
                _nonceLock);
        }

        public LanSyncEnvelope EncryptDesktopReply(string plaintextJson, long nowUtcMs)
        {
            return LanSyncCrypto.EncryptEnvelope(
                MasterKey,
                SessionId,
                LanSyncCrypto.DirectionDesktopToClient,
                nowUtcMs,
                plaintextJson);
        }
    }
}
