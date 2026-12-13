package com.joyfulpascal.companion.sync

import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.InetAddress
import java.net.URLDecoder
import java.net.URLEncoder
import java.nio.charset.StandardCharsets
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.Mac
import javax.crypto.spec.IvParameterSpec
import javax.crypto.spec.SecretKeySpec
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Strict literal-IP validator permitting ONLY private RFC-1918 LAN, loopback,
 * and IPv6 ::1 / fc00::/7 (ULA) addresses without performing any DNS resolution.
 */
object LanIpValidator {
  fun isAllowedPrivateLanOrLoopback(host: String): Boolean {
    return parseAllowedAddressBytes(host) != null
  }

  fun resolveLiteralInetAddressOrNull(host: String): InetAddress? {
    val bytes = parseAllowedAddressBytes(host) ?: return null
    return InetAddress.getByAddress(bytes)
  }

  fun parseAllowedAddressBytes(host: String): ByteArray? {
    if (host.isBlank()) return null
    var trimmed = host.trim()
    for (ch in trimmed) {
      if (ch.isISOControl() || ch.isWhitespace() || ch == '%') {
        return null
      }
    }

    if (trimmed.startsWith("[") && trimmed.endsWith("]") && trimmed.length >= 4) {
      trimmed = trimmed.substring(1, trimmed.length - 1)
    } else if (trimmed.contains('[') || trimmed.contains(']')) {
      return null
    }

    parseStrictIpv4Bytes(trimmed)?.let { ipv4 ->
      return if (isAllowedIpv4(ipv4)) ipv4 else null
    }

    parseStrictIpv6Bytes(trimmed)?.let { ipv6 ->
      return if (isAllowedIpv6(ipv6)) ipv6 else null
    }

    return null
  }

  fun isAllowedIpv4(b: ByteArray): Boolean {
    if (b.size != 4) return false
    val b0 = b[0].toInt() and 0xFF
    val b1 = b[1].toInt() and 0xFF
    if (b0 == 10) return true
    if (b0 == 172 && b1 in 16..31) return true
    if (b0 == 192 && b1 == 168) return true
    if (b0 == 127) return true
    return false
  }

  fun isAllowedIpv6(b: ByteArray): Boolean {
    if (b.size != 16) return false
    var isLoopback = true
    for (i in 0 until 15) {
      if (b[i].toInt() != 0) {
        isLoopback = false
        break
      }
    }
    if (isLoopback && (b[15].toInt() and 0xFF) == 1) return true
    val b0 = b[0].toInt() and 0xFF
    return (b0 and 0xFE) == 0xFC
  }

  private fun parseStrictIpv4Bytes(s: String): ByteArray? {
    val parts = s.split('.')
    if (parts.size != 4) return null
    val out = ByteArray(4)
    for (i in 0 until 4) {
      val part = parts[i]
      if (part.isEmpty() || part.length > 3) return null
      if (part.length > 1 && part[0] == '0') return null
      var acc = 0
      for (c in part) {
        if (c < '0' || c > '9') return null
        acc = acc * 10 + (c - '0')
      }
      if (acc !in 0..255) return null
      out[i] = acc.toByte()
    }
    return out
  }

  private fun parseStrictIpv6Bytes(s: String): ByteArray? {
    if (!s.contains(':') || s.contains('.')) return null
    val doubleColonIdx = s.indexOf("::")
    if (doubleColonIdx >= 0 && s.indexOf("::", doubleColonIdx + 2) >= 0) return null

    val groups = IntArray(8)
    if (doubleColonIdx >= 0) {
      val leftStr = s.substring(0, doubleColonIdx)
      val rightStr = s.substring(doubleColonIdx + 2)
      val leftParts = if (leftStr.isEmpty()) emptyList() else leftStr.split(':')
      val rightParts = if (rightStr.isEmpty()) emptyList() else rightStr.split(':')
      if (leftParts.size + rightParts.size >= 8) return null

      for (i in leftParts.indices) {
        groups[i] = parseHexGroup(leftParts[i]) ?: return null
      }
      val rightStart = 8 - rightParts.size
      for (i in rightParts.indices) {
        groups[rightStart + i] = parseHexGroup(rightParts[i]) ?: return null
      }
    } else {
      val parts = s.split(':')
      if (parts.size != 8) return null
      for (i in 0 until 8) {
        groups[i] = parseHexGroup(parts[i]) ?: return null
      }
    }

    val out = ByteArray(16)
    for (i in 0 until 8) {
      out[i * 2] = ((groups[i] shr 8) and 0xFF).toByte()
      out[i * 2 + 1] = (groups[i] and 0xFF).toByte()
    }
    return out
  }

  private fun parseHexGroup(token: String): Int? {
    if (token.isEmpty() || token.length > 4) return null
    for (c in token) {
      val ok = c in '0'..'9' || c in 'a'..'f' || c in 'A'..'F'
      if (!ok) return null
    }
    return token.toIntOrNull(16)
  }
}

data class LanSyncPairingUri(
  val host: String,
  val port: Int,
  val sessionId: String,
  val masterKey: ByteArray,
  val expiresAtUtcMs: Long,
  val rawUri: String
) {
  companion object {
    const val SCHEME = "miyuki-sync"
    const val AUTHORITY = "v2"

    fun build(
      host: String,
      port: Int,
      sessionId: String,
      masterKey: ByteArray,
      expiresAtUtcMs: Long
    ): String {
      require(LanIpValidator.isAllowedPrivateLanOrLoopback(host)) { "Disallowed LAN host: $host" }
      require(port in 1..65535) { "Port must be in 1..65535" }
      require(isSafeSessionId(sessionId)) { "Invalid sessionId" }
      require(masterKey.size == LanSyncCrypto.MASTER_KEY_BYTES) { "Master key must be 32 bytes" }

      var cleanHost = host.trim()
      if (cleanHost.startsWith("[") && cleanHost.endsWith("]")) {
        cleanHost = cleanHost.substring(1, cleanHost.length - 1)
      }
      val keyB64Url = LanSyncCrypto.toBase64UrlNoPadding(masterKey)
      val encodedHost = URLEncoder.encode(cleanHost, "UTF-8")
      val encodedSid = URLEncoder.encode(sessionId, "UTF-8")
      return "$SCHEME://$AUTHORITY?host=$encodedHost&port=$port&sid=$encodedSid&key=$keyB64Url&exp=$expiresAtUtcMs"
    }

    fun parse(rawUri: String, nowUtcMs: Long = System.currentTimeMillis()): Result<LanSyncPairingUri> {
      val trimmed = rawUri.trim()
      val prefix = "$SCHEME://$AUTHORITY?"
      if (!trimmed.startsWith(prefix, ignoreCase = true)) {
        return Result.failure(IllegalArgumentException("Pairing URI must begin with miyuki-sync://v2?"))
      }

      val query = trimmed.substring(prefix.length)
      val params = mutableMapOf<String, String>()
      for (pair in query.split('&')) {
        if (pair.isEmpty()) continue
        val eq = pair.indexOf('=')
        if (eq <= 0) {
          return Result.failure(IllegalArgumentException("Malformed query parameter in pairing URI."))
        }
        val k = runCatching { URLDecoder.decode(pair.substring(0, eq), "UTF-8") }.getOrNull()
          ?: return Result.failure(IllegalArgumentException("Malformed URL encoding in pairing URI key."))
        val v = runCatching { URLDecoder.decode(pair.substring(eq + 1), "UTF-8") }.getOrNull()
          ?: return Result.failure(IllegalArgumentException("Malformed URL encoding in pairing URI value."))
        params[k] = v
      }

      val rawHost = params["host"].orEmpty()
      if (!LanIpValidator.isAllowedPrivateLanOrLoopback(rawHost)) {
        return Result.failure(IllegalArgumentException("Host is missing or not a private LAN / loopback IP."))
      }

      val port = params["port"]?.toIntOrNull()
      if (port == null || port !in 1..65535) {
        return Result.failure(IllegalArgumentException("Pairing port is invalid."))
      }

      val sid = params["sid"].orEmpty()
      if (!isSafeSessionId(sid)) {
        return Result.failure(IllegalArgumentException("Pairing session ID is invalid."))
      }

      val keyStr = params["key"].orEmpty()
      val keyBytes = LanSyncCrypto.fromBase64UrlNoPadding(keyStr)
      if (keyBytes == null || keyBytes.size != LanSyncCrypto.MASTER_KEY_BYTES) {
        return Result.failure(IllegalArgumentException("Pairing key must be 32-byte base64url without padding."))
      }

      val exp = params["exp"]?.toLongOrNull()
      if (exp == null || exp <= 0L) {
        return Result.failure(IllegalArgumentException("Pairing expiry timestamp is invalid."))
      }
      if (nowUtcMs > exp) {
        return Result.failure(IllegalArgumentException("Pairing QR session has expired."))
      }

      var cleanHost = rawHost.trim()
      if (cleanHost.startsWith("[") && cleanHost.endsWith("]")) {
        cleanHost = cleanHost.substring(1, cleanHost.length - 1)
      }

      return Result.success(LanSyncPairingUri(cleanHost, port, sid, keyBytes, exp, trimmed))
    }

    fun isSafeSessionId(sid: String): Boolean {
      if (sid.isEmpty() || sid.length > 64) return false
      return sid.all { it in 'a'..'z' || it in 'A'..'Z' || it in '0'..'9' || it == '_' || it == '-' }
    }
  }

  override fun equals(other: Any?): Boolean {
    if (this === other) return true
    if (other !is LanSyncPairingUri) return false
    return host == other.host &&
      port == other.port &&
      sessionId == other.sessionId &&
      masterKey.contentEquals(other.masterKey) &&
      expiresAtUtcMs == other.expiresAtUtcMs
  }

  override fun hashCode(): Int {
    var result = host.hashCode()
    result = 31 * result + port
    result = 31 * result + sessionId.hashCode()
    result = 31 * result + masterKey.contentHashCode()
    result = 31 * result + expiresAtUtcMs.hashCode()
    return result
  }
}

@Serializable
data class LanSyncEnvelope(
  val v: Int = LanSyncCrypto.PROTOCOL_VERSION,
  val sessionId: String = "",
  val direction: String = "",
  val nonce: String = "",
  val timestampMs: Long = 0L,
  val ivB64: String = "",
  val ciphertextB64: String = "",
  val macB64: String = ""
)

/**
 * Cross-platform Encrypt-then-MAC (AES-256-CBC-PKCS5/PKCS7 + HMAC-SHA256) wire crypto
 * and 4-byte big-endian TCP frame codec matching Desktop LanSyncCrypto.cs byte-for-byte.
 */
object LanSyncCrypto {
  const val PROTOCOL_VERSION = 2
  const val MASTER_KEY_BYTES = 32
  const val IV_BYTES = 16
  const val MAC_BYTES = 32
  const val MAX_FRAME_BYTES = 8 * 1024 * 1024
  const val DEFAULT_TIMESTAMP_SKEW_MS = 5L * 60L * 1000L

  const val DIRECTION_CLIENT_TO_DESKTOP = "client_to_desktop"
  const val DIRECTION_DESKTOP_TO_CLIENT = "desktop_to_client"

  private val ENC_CONTEXT = "miyuki-lan-sync-enc-v2".toByteArray(StandardCharsets.UTF_8)
  private val MAC_CONTEXT = "miyuki-lan-sync-mac-v2".toByteArray(StandardCharsets.UTF_8)
  private val secureRandom = SecureRandom()
  private val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  fun toBase64UrlNoPadding(bytes: ByteArray): String {
    if (bytes.isEmpty()) return ""
    return Base64.getUrlEncoder().withoutPadding().encodeToString(bytes)
  }

  fun fromBase64UrlNoPadding(base64Url: String): ByteArray? {
    if (base64Url.isBlank() || base64Url.contains('=')) return null
    return runCatching { Base64.getUrlDecoder().decode(base64Url) }.getOrNull()
  }

  fun deriveSubkeys(masterKey: ByteArray): Pair<ByteArray, ByteArray> {
    require(masterKey.size == MASTER_KEY_BYTES) { "Master key must be 32 bytes" }
    val mac = Mac.getInstance("HmacSHA256")
    mac.init(SecretKeySpec(masterKey, "HmacSHA256"))
    val encKey = mac.doFinal(ENC_CONTEXT)
    mac.reset()
    val macKey = mac.doFinal(MAC_CONTEXT)
    return Pair(encKey, macKey)
  }

  fun buildAuthBytes(
    sessionId: String,
    direction: String,
    nonce: String,
    timestampMs: Long,
    iv: ByteArray,
    ciphertext: ByteArray
  ): ByteArray {
    val header = "v$PROTOCOL_VERSION|$sessionId|$direction|$nonce|$timestampMs|".toByteArray(StandardCharsets.UTF_8)
    val out = ByteArray(header.size + iv.size + ciphertext.size)
    System.arraycopy(header, 0, out, 0, header.size)
    System.arraycopy(iv, 0, out, header.size, iv.size)
    System.arraycopy(ciphertext, 0, out, header.size + iv.size, ciphertext.size)
    return out
  }

  fun encryptEnvelope(
    masterKey: ByteArray,
    sessionId: String,
    direction: String,
    timestampMs: Long,
    plaintextJson: String,
    ivOverride: ByteArray? = null,
    nonceOverride: String? = null
  ): LanSyncEnvelope {
    require(masterKey.size == MASTER_KEY_BYTES) { "Master key must be 32 bytes" }
    require(sessionId.isNotEmpty()) { "sessionId cannot be empty" }
    require(direction == DIRECTION_CLIENT_TO_DESKTOP || direction == DIRECTION_DESKTOP_TO_CLIENT) {
      "Invalid direction: $direction"
    }

    val iv = ivOverride?.clone() ?: ByteArray(IV_BYTES).also { secureRandom.nextBytes(it) }
    require(iv.size == IV_BYTES) { "IV must be 16 bytes" }

    val nonce = if (nonceOverride.isNullOrEmpty()) {
      ByteArray(16).also { secureRandom.nextBytes(it) }.let { toBase64UrlNoPadding(it) }
    } else {
      nonceOverride
    }

    val (encKey, macKey) = deriveSubkeys(masterKey)
    val cipher = Cipher.getInstance("AES/CBC/PKCS5Padding")
    cipher.init(Cipher.ENCRYPT_MODE, SecretKeySpec(encKey, "AES"), IvParameterSpec(iv))
    val ciphertext = cipher.doFinal(plaintextJson.toByteArray(StandardCharsets.UTF_8))

    val authBytes = buildAuthBytes(sessionId, direction, nonce, timestampMs, iv, ciphertext)
    val hmac = Mac.getInstance("HmacSHA256")
    hmac.init(SecretKeySpec(macKey, "HmacSHA256"))
    val macBytes = hmac.doFinal(authBytes)

    return LanSyncEnvelope(
      v = PROTOCOL_VERSION,
      sessionId = sessionId,
      direction = direction,
      nonce = nonce,
      timestampMs = timestampMs,
      ivB64 = Base64.getEncoder().encodeToString(iv),
      ciphertextB64 = Base64.getEncoder().encodeToString(ciphertext),
      macB64 = Base64.getEncoder().encodeToString(macBytes)
    )
  }

  fun encodeEnvelopeJson(envelope: LanSyncEnvelope): String {
    return json.encodeToString(envelope)
  }

  fun decryptEnvelope(
    masterKey: ByteArray,
    expectedSessionId: String,
    expectedDirection: String,
    envelopeJson: String,
    nowUtcMs: Long = System.currentTimeMillis(),
    seenNonces: MutableSet<String>? = null,
    maxSkewMs: Long = DEFAULT_TIMESTAMP_SKEW_MS
  ): Result<String> {
    if (masterKey.size != MASTER_KEY_BYTES) {
      return Result.failure(SecurityException("Invalid master key."))
    }
    if (envelopeJson.isBlank()) {
      return Result.failure(IllegalArgumentException("Envelope JSON is empty."))
    }

    val env = runCatching { json.decodeFromString<LanSyncEnvelope>(envelopeJson) }.getOrElse {
      return Result.failure(IllegalArgumentException("Malformed envelope JSON: ${it.message}"))
    }

    if (env.v != PROTOCOL_VERSION) {
      return Result.failure(SecurityException("Unsupported envelope version ${env.v}."))
    }
    if (env.sessionId != expectedSessionId) {
      return Result.failure(SecurityException("Envelope sessionId mismatch."))
    }
    if (env.direction != expectedDirection) {
      return Result.failure(SecurityException("Envelope direction mismatch."))
    }
    if (env.nonce.isBlank() || env.nonce.length > 128) {
      return Result.failure(SecurityException("Envelope nonce missing or invalid."))
    }
    if (maxSkewMs >= 0L && kotlin.math.abs(nowUtcMs - env.timestampMs) > maxSkewMs) {
      return Result.failure(SecurityException("Envelope timestamp outside freshness window."))
    }

    if (seenNonces != null) {
      val alreadySeen = synchronized(seenNonces) { seenNonces.contains(env.nonce) }
      if (alreadySeen) {
        return Result.failure(SecurityException("Replay detected: envelope nonce already used."))
      }
    }

    val iv = runCatching { Base64.getDecoder().decode(env.ivB64) }.getOrNull()
    if (iv == null || iv.size != IV_BYTES) {
      return Result.failure(SecurityException("Envelope IV invalid."))
    }

    val ciphertext = runCatching { Base64.getDecoder().decode(env.ciphertextB64) }.getOrNull()
    if (ciphertext == null || ciphertext.isEmpty() || ciphertext.size % 16 != 0) {
      return Result.failure(SecurityException("Envelope ciphertext invalid."))
    }

    val providedMac = runCatching { Base64.getDecoder().decode(env.macB64) }.getOrNull()
    if (providedMac == null || providedMac.size != MAC_BYTES) {
      return Result.failure(SecurityException("Envelope MAC invalid."))
    }

    val (encKey, macKey) = deriveSubkeys(masterKey)
    val authBytes = buildAuthBytes(env.sessionId, env.direction, env.nonce, env.timestampMs, iv, ciphertext)
    val hmac = Mac.getInstance("HmacSHA256")
    hmac.init(SecretKeySpec(macKey, "HmacSHA256"))
    val expectedMac = hmac.doFinal(authBytes)

    // Constant-time MAC verification strictly BEFORE decryption
    if (!MessageDigest.isEqual(expectedMac, providedMac)) {
      return Result.failure(SecurityException("Envelope MAC verification failed."))
    }

    if (seenNonces != null) {
      val added = synchronized(seenNonces) { seenNonces.add(env.nonce) }
      if (!added) {
        return Result.failure(SecurityException("Replay detected: envelope nonce already used."))
      }
    }

    return runCatching {
      val cipher = Cipher.getInstance("AES/CBC/PKCS5Padding")
      cipher.init(Cipher.DECRYPT_MODE, SecretKeySpec(encKey, "AES"), IvParameterSpec(iv))
      val plainBytes = cipher.doFinal(ciphertext)
      String(plainBytes, StandardCharsets.UTF_8)
    }
  }

  fun writeFramedUtf8(output: OutputStream, payload: String) {
    val body = payload.toByteArray(StandardCharsets.UTF_8)
    if (body.isEmpty() || body.size > MAX_FRAME_BYTES) {
      throw IOException("Frame length ${body.size} outside 1..$MAX_FRAME_BYTES bytes.")
    }
    val header = byteArrayOf(
      ((body.size ushr 24) and 0xFF).toByte(),
      ((body.size ushr 16) and 0xFF).toByte(),
      ((body.size ushr 8) and 0xFF).toByte(),
      (body.size and 0xFF).toByte()
    )
    output.write(header)
    output.write(body)
    output.flush()
  }

  fun readFramedUtf8(input: InputStream): String {
    val header = readExact(input, 4)
    val length = ((header[0].toInt() and 0xFF) shl 24) or
      ((header[1].toInt() and 0xFF) shl 16) or
      ((header[2].toInt() and 0xFF) shl 8) or
      (header[3].toInt() and 0xFF)
    if (length <= 0 || length > MAX_FRAME_BYTES) {
      throw IOException("Frame length $length outside 1..$MAX_FRAME_BYTES bytes.")
    }
    val body = readExact(input, length)
    return String(body, StandardCharsets.UTF_8)
  }

  private fun readExact(input: InputStream, count: Int): ByteArray {
    val buf = ByteArray(count)
    var offset = 0
    while (offset < count) {
      val read = input.read(buf, offset, count - offset)
      if (read < 0) {
        throw EOFException("Unexpected EOF while reading framed LAN sync packet.")
      }
      offset += read
    }
    return buf
  }
}
