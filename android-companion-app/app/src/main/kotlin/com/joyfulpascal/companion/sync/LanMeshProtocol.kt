package com.joyfulpascal.companion.sync

import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.data.CrdtSyncMeta
import com.joyfulpascal.companion.data.CryptoManager
import java.io.File
import java.io.FileOutputStream
import java.net.InetSocketAddress
import java.net.Socket
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64
import java.util.Locale
import javax.crypto.Cipher
import javax.crypto.Mac
import javax.crypto.spec.IvParameterSpec
import javax.crypto.spec.SecretKeySpec
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull
import kotlinx.serialization.json.put

@Serializable
data class PairedLanPeerRecord(
  val peerId: String = "",
  val deviceName: String = "Desktop Companion",
  val longTermKeyB64: String = "",
  val lastKnownHost: String = "",
  val lastKnownPort: Int = 0,
  val lastSyncWatermarkUtcMs: Long = 0L,
  val binarySyncEnabled: Boolean = true,
  val revoked: Boolean = false,
  val pairedAtUtcMs: Long = 0L,
  val lastSyncedAtUtcMs: Long = 0L
)

@Serializable
data class PairedLanPeerStore(
  val version: Int = 1,
  val localPeerId: String = "",
  val autoMeshEnabled: Boolean = false,
  val peers: List<PairedLanPeerRecord> = emptyList(),
  val localCrdtMeta: CrdtSyncMeta = CrdtSyncMeta()
)

data class LanMeshQrHints(
  val peerId: String,
  val meshPort: Int
)

/**
 * Cross-platform v3 Continuous Encrypted LAN CRDT Mesh & Resumable 256 KB Binary Sync protocol.
 * Kept intentionally separate from LanSyncCrypto.kt so v2 LanSyncEnvelope (8 fields) and
 * schema-locked DIRECTION_* constants stay 100% untouched.
 * Matches Desktop LanMeshProtocol.cs and tests/golden/u18_lan_mesh_binary_vectors.json byte-for-byte.
 */
object LanMeshProtocol {
  const val PROTOCOL_VERSION = 3
  const val CHUNK_SIZE_BYTES = 256 * 1024
  const val MAX_BINARY_ASSET_BYTES = 64L * 1024L * 1024L
  const val MAX_STAGING_PART_FILES = 8
  const val MAX_TOTAL_STAGING_BYTES = 128L * 1024L * 1024L
  const val MAX_PAIRED_PEERS = 16
  const val HANDSHAKE_SKEW_MS = 5L * 60L * 1000L

  const val ROLE_CLIENT_TO_SERVER = "c2s"
  const val ROLE_SERVER_TO_CLIENT = "s2c"

  const val KIND_HELLO = "MESH_HELLO"
  const val KIND_HELLO_ACK = "MESH_HELLO_ACK"
  const val KIND_CRDT_DELTA_REQ = "CRDT_DELTA_REQ"
  const val KIND_CRDT_DELTA_RES = "CRDT_DELTA_RES"
  const val KIND_BINARY_RESUME_QUERY = "BINARY_RESUME_QUERY"
  const val KIND_BINARY_RESUME_REPLY = "BINARY_RESUME_REPLY"
  const val KIND_BINARY_CHUNK_UPLOAD = "BINARY_CHUNK_UPLOAD"
  const val KIND_BINARY_CHUNK_ACK = "BINARY_CHUNK_ACK"
  const val KIND_WELLBEING_SYNC_REQ = "WELLBEING_STATE_SYNC_REQ"
  const val KIND_WELLBEING_SYNC_RES = "WELLBEING_STATE_SYNC_RES"
  const val MAX_WELLBEING_STATE_JSON_BYTES = 64 * 1024
  const val KIND_FLOW_SHIELD_SYNC_REQ = "FLOW_SHIELD_SYNC_REQ"
  const val KIND_FLOW_SHIELD_SYNC_RES = "FLOW_SHIELD_SYNC_RES"
  const val MAX_FLOW_SHIELD_JSON_BYTES = 8 * 1024
  const val KIND_SLEEP_BIO_SYNC_REQ = "SLEEP_BIO_SYNC_REQ"
  const val KIND_SLEEP_BIO_SYNC_RES = "SLEEP_BIO_SYNC_RES"
  const val MAX_SLEEP_BIO_JSON_BYTES = 4 * 1024
  const val KIND_CONCERT_REMOTE_REQ = "CONCERT_REMOTE_CMD_REQ"
  const val KIND_CONCERT_REMOTE_RES = "CONCERT_REMOTE_CMD_RES"
  const val MAX_CONCERT_REMOTE_JSON_BYTES = 4 * 1024
  const val KIND_REALITY_LOCK_SYNC_REQ = "REALITY_LOCK_SYNC_REQ"
  const val KIND_REALITY_LOCK_SYNC_RES = "REALITY_LOCK_SYNC_RES"
  const val MAX_REALITY_LOCK_JSON_BYTES = 2 * 1024
  const val KIND_QUIET_PULSE_SIGNAL_REQ = "QUIET_PULSE_SIGNAL_REQ"
  const val KIND_QUIET_PULSE_SIGNAL_RES = "QUIET_PULSE_SIGNAL_RES"
  const val MAX_QUIET_PULSE_REQUEST_BYTES = 4 * 1024
  const val MAX_QUIET_PULSE_RESPONSE_BYTES = 8 * 1024
  const val KIND_MESH_ERROR = "MESH_ERROR"

  const val ASSET_PHOTO_DIARY = "photo_diary"
  const val ASSET_VRMA_DANCE = "vrma_dance"
  const val ASSET_SPLAT_ROOM = "splat_room"

  private val SESSION_ENC_LABEL = "miyuki-lan-mesh-enc-v3".toByteArray(Charsets.UTF_8)
  private val SESSION_MAC_LABEL = "miyuki-lan-mesh-mac-v3".toByteArray(Charsets.UTF_8)
  private val SAFE_PEER_ID_REGEX = Regex("^[A-Za-z0-9_-]{3,64}$")
  private val SAFE_HEX_NONCE_REGEX = Regex("^[0-9a-fA-F]{16,64}$")
  private val SAFE_SHA256_REGEX = Regex("^[0-9a-f]{64}$")
  private val SAFE_ASSET_ID_REGEX = Regex("^[A-Za-z0-9_-]{1,64}$")
  private val SAFE_FILE_NAME_REGEX = Regex("^[A-Za-z0-9][A-Za-z0-9._-]{0,95}$")
  private val secureRandom = SecureRandom()

  val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  fun isSafePeerId(peerId: String?): Boolean = !peerId.isNullOrEmpty() && SAFE_PEER_ID_REGEX.matches(peerId)
  fun isSafeHexNonce(hex: String?): Boolean = !hex.isNullOrEmpty() && SAFE_HEX_NONCE_REGEX.matches(hex)
  fun isSafeSha256Hex(sha: String?): Boolean = !sha.isNullOrEmpty() && SAFE_SHA256_REGEX.matches(sha)
  fun isSafeAssetId(id: String?): Boolean = !id.isNullOrEmpty() && SAFE_ASSET_ID_REGEX.matches(id)

  fun isAllowedAssetKind(kind: String?): Boolean =
    kind == ASSET_PHOTO_DIARY || kind == ASSET_VRMA_DANCE || kind == ASSET_SPLAT_ROOM

  fun isSafeAssetFileName(fileName: String?, assetKind: String): Boolean {
    if (fileName.isNullOrEmpty() || !SAFE_FILE_NAME_REGEX.matches(fileName) || fileName.contains("..")) return false
    val ext = "." + fileName.substringAfterLast('.', "").lowercase(Locale.US)
    return when (assetKind) {
      ASSET_PHOTO_DIARY -> ext in setOf(".png", ".jpg", ".jpeg", ".webp")
      ASSET_VRMA_DANCE -> ext == ".vrma"
      ASSET_SPLAT_ROOM -> ext in setOf(".spz", ".splat", ".ply", ".glb", ".gltf")
      else -> false
    }
  }

  fun generateRandomNonceHex(byteCount: Int = 16): String {
    val bytes = ByteArray(byteCount.coerceIn(16, 32))
    secureRandom.nextBytes(bytes)
    return toLowerHex(bytes)
  }

  fun computeHelloMacHex(
    longTermKey32: ByteArray,
    peerId: String,
    clientNonceHex: String,
    clientTimestampMs: Long
  ): String {
    require(longTermKey32.size == LanSyncCrypto.MASTER_KEY_BYTES) { "Key must be 32 bytes" }
    val msg = "hello|v3|$peerId|$clientNonceHex|$clientTimestampMs".toByteArray(Charsets.UTF_8)
    return toLowerHex(hmacSha256(longTermKey32, msg))
  }

  fun computeAckMacHex(
    longTermKey32: ByteArray,
    peerId: String,
    clientNonceHex: String,
    serverNonceHex: String,
    serverTimestampMs: Long
  ): String {
    require(longTermKey32.size == LanSyncCrypto.MASTER_KEY_BYTES) { "Key must be 32 bytes" }
    val msg = "ack|v3|$peerId|$clientNonceHex|$serverNonceHex|$serverTimestampMs".toByteArray(Charsets.UTF_8)
    return toLowerHex(hmacSha256(longTermKey32, msg))
  }

  data class V3SessionKeys(
    val sessionKey: ByteArray,
    val encKey: ByteArray,
    val macKey: ByteArray
  )

  fun deriveV3SessionKeys(
    longTermKey32: ByteArray,
    peerId: String,
    clientNonceHex: String,
    serverNonceHex: String
  ): V3SessionKeys {
    require(longTermKey32.size == LanSyncCrypto.MASTER_KEY_BYTES) { "Key must be 32 bytes" }
    val info = "miyuki-lan-mesh-v3-session|$peerId|$clientNonceHex|$serverNonceHex".toByteArray(Charsets.UTF_8)
    val sessionKey = hmacSha256(longTermKey32, info)
    val encKey = hmacSha256(sessionKey, SESSION_ENC_LABEL)
    val macKey = hmacSha256(sessionKey, SESSION_MAC_LABEL)
    return V3SessionKeys(sessionKey = sessionKey, encKey = encKey, macKey = macKey)
  }

  /**
   * Derives a dedicated domain-separated 32-byte long-term paired-peer key from a one-time v2 QR
   * session (masterKey, sessionId, peerId) matching Desktop LanMeshProtocol.DeriveLongTermPeerKey 1:1.
   */
  fun deriveLongTermPeerKey(v2MasterKey32: ByteArray, v2SessionId: String, peerId: String): ByteArray {
    require(v2MasterKey32.size == LanSyncCrypto.MASTER_KEY_BYTES) { "Key must be 32 bytes" }
    val info = "miyuki-lan-mesh-ltk-v3|$v2SessionId|$peerId".toByteArray(Charsets.UTF_8)
    return hmacSha256(v2MasterKey32, info)
  }

  fun computeChunkMacHex(
    sessionMacKey32: ByteArray,
    peerId: String,
    assetKind: String,
    assetId: String,
    fileName: String,
    assetSha256: String,
    offset: Long,
    totalBytes: Long,
    chunkIndex: Int,
    chunkPayload: ByteArray
  ): String {
    require(sessionMacKey32.size == LanSyncCrypto.MASTER_KEY_BYTES) { "Key must be 32 bytes" }
    val hdr = "chunk|v3|$peerId|$assetKind|$assetId|$fileName|$assetSha256|$offset|$totalBytes|$chunkIndex|"
      .toByteArray(Charsets.UTF_8)
    val combined = ByteArray(hdr.size + chunkPayload.size)
    System.arraycopy(hdr, 0, combined, 0, hdr.size)
    if (chunkPayload.isNotEmpty()) {
      System.arraycopy(chunkPayload, 0, combined, hdr.size, chunkPayload.size)
    }
    return toLowerHex(hmacSha256(sessionMacKey32, combined))
  }

  fun encryptV3Frame(
    sessionEncKey32: ByteArray,
    sessionMacKey32: ByteArray,
    wireKind: String,
    peerId: String,
    timestampMs: Long,
    plaintextJson: String,
    role: String = ROLE_CLIENT_TO_SERVER,
    nonceOverride: String? = null,
    ivOverride: ByteArray? = null
  ): String {
    require(sessionEncKey32.size == LanSyncCrypto.MASTER_KEY_BYTES && sessionMacKey32.size == LanSyncCrypto.MASTER_KEY_BYTES) {
      "Session keys must be 32 bytes"
    }
    val safeRole = if (role == ROLE_SERVER_TO_CLIENT) ROLE_SERVER_TO_CLIENT else ROLE_CLIENT_TO_SERVER
    val nonce = nonceOverride?.takeIf { isSafeHexNonce(it) } ?: generateRandomNonceHex(16)
    val iv = if (ivOverride != null && ivOverride.size == LanSyncCrypto.IV_BYTES) {
      ivOverride
    } else {
      ByteArray(LanSyncCrypto.IV_BYTES).also { secureRandom.nextBytes(it) }
    }
    val cipher = Cipher.getInstance("AES/CBC/PKCS5Padding")
    cipher.init(Cipher.ENCRYPT_MODE, SecretKeySpec(sessionEncKey32, "AES"), IvParameterSpec(iv))
    val ciphertext = cipher.doFinal(plaintextJson.toByteArray(Charsets.UTF_8))
    val mac = computeV3FrameMac(sessionMacKey32, safeRole, wireKind, peerId, nonce, timestampMs, iv, ciphertext)

    val obj = buildJsonObject {
      put("v", PROTOCOL_VERSION)
      put("role", safeRole)
      put("kind", wireKind)
      put("peerId", peerId)
      put("nonce", nonce)
      put("timestampMs", timestampMs)
      put("ivB64", Base64.getEncoder().encodeToString(iv))
      put("ciphertextB64", Base64.getEncoder().encodeToString(ciphertext))
      put("macHex", toLowerHex(mac))
    }
    return json.encodeToString(JsonObject.serializer(), obj)
  }

  fun decryptV3Frame(
    rawFrameJson: String,
    sessionEncKey32: ByteArray,
    sessionMacKey32: ByteArray,
    expectedKind: String,
    expectedPeerId: String,
    nowUtcMs: Long,
    seenNonces: MutableSet<String>?,
    expectedRole: String = ROLE_SERVER_TO_CLIENT,
    maxSkewMs: Long = HANDSHAKE_SKEW_MS
  ): Result<String> {
    return runCatching {
      require(sessionEncKey32.size == LanSyncCrypto.MASTER_KEY_BYTES && sessionMacKey32.size == LanSyncCrypto.MASTER_KEY_BYTES) {
        "Session keys must be 32 bytes"
      }
      val obj = json.parseToJsonElement(rawFrameJson).jsonObject
      val v = obj["v"]?.jsonPrimitive?.longOrNull ?: error("Missing v3 frame version")
      require(v == PROTOCOL_VERSION.toLong()) { "Unsupported v3 frame version $v" }
      val safeExpectedRole = if (expectedRole == ROLE_CLIENT_TO_SERVER) ROLE_CLIENT_TO_SERVER else ROLE_SERVER_TO_CLIENT
      val role = obj["role"]?.jsonPrimitive?.content.orEmpty()
      require(role == safeExpectedRole) { "Unexpected frame role $role (expected $safeExpectedRole)" }
      val kind = obj["kind"]?.jsonPrimitive?.content.orEmpty()
      require(kind == expectedKind) { "Unexpected frame kind $kind" }
      val peerId = obj["peerId"]?.jsonPrimitive?.content.orEmpty()
      require(peerId == expectedPeerId) { "PeerId mismatch" }
      val nonce = obj["nonce"]?.jsonPrimitive?.content.orEmpty()
      require(isSafeHexNonce(nonce)) { "Invalid nonce" }
      val tsMs = obj["timestampMs"]?.jsonPrimitive?.longOrNull ?: error("Missing timestampMs")
      if (maxSkewMs >= 0L) {
        require(kotlin.math.abs(nowUtcMs - tsMs) <= maxSkewMs) { "Timestamp skew exceeded" }
      }
      if (seenNonces != null) {
        require(nonce !in seenNonces) { "Replayed v3 nonce rejected" }
      }
      val iv = Base64.getDecoder().decode(obj["ivB64"]?.jsonPrimitive?.content.orEmpty())
      val ciphertext = Base64.getDecoder().decode(obj["ciphertextB64"]?.jsonPrimitive?.content.orEmpty())
      val providedMac = fromHex(obj["macHex"]?.jsonPrimitive?.content.orEmpty())
      require(iv.size == LanSyncCrypto.IV_BYTES && ciphertext.isNotEmpty() && ciphertext.size % 16 == 0 && providedMac.size == 32) {
        "Invalid IV, ciphertext, or MAC length"
      }
      val expectedMac = computeV3FrameMac(sessionMacKey32, safeExpectedRole, kind, peerId, nonce, tsMs, iv, ciphertext)
      require(MessageDigest.isEqual(expectedMac, providedMac)) { "Frame MAC authentication failed" }
      seenNonces?.add(nonce)

      val cipher = Cipher.getInstance("AES/CBC/PKCS5Padding")
      cipher.init(Cipher.DECRYPT_MODE, SecretKeySpec(sessionEncKey32, "AES"), IvParameterSpec(iv))
      String(cipher.doFinal(ciphertext), Charsets.UTF_8)
    }
  }

  fun extractMeshHintsFromQrUri(rawUri: String): LanMeshQrHints? {
    val qIdx = rawUri.indexOf('?')
    if (qIdx < 0) return null
    val query = rawUri.substring(qIdx + 1)
    var hasMesh = false
    var pid = ""
    var mport = 0
    for (part in query.split('&')) {
      val eq = part.indexOf('=')
      if (eq <= 0) continue
      val k = java.net.URLDecoder.decode(part.substring(0, eq), "UTF-8")
      val v = java.net.URLDecoder.decode(part.substring(eq + 1), "UTF-8")
      when (k) {
        "mesh" -> if (v == "1") hasMesh = true
        "pid" -> if (isSafePeerId(v)) pid = v
        "mport" -> v.toIntOrNull()?.takeIf { it in 1..65535 }?.let { mport = it }
      }
    }
    return if (hasMesh && pid.isNotEmpty() && mport > 0) LanMeshQrHints(pid, mport) else null
  }

  fun sha256Hex(bytes: ByteArray): String =
    toLowerHex(MessageDigest.getInstance("SHA-256").digest(bytes))

  fun constantTimeEqualsHex(a: String, b: String): Boolean {
    if (a.length != b.length || a.isEmpty()) return false
    return MessageDigest.isEqual(
      a.lowercase(Locale.US).toByteArray(Charsets.US_ASCII),
      b.lowercase(Locale.US).toByteArray(Charsets.US_ASCII)
    )
  }

  fun toLowerHex(bytes: ByteArray): String = buildString(bytes.size * 2) {
    for (b in bytes) append("%02x".format(Locale.US, b.toInt() and 0xFF))
  }

  fun fromHex(hex: String): ByteArray {
    require(hex.length % 2 == 0) { "Odd hex string length" }
    return ByteArray(hex.length / 2) { i ->
      hex.substring(i * 2, i * 2 + 2).toInt(16).toByte()
    }
  }

  private fun computeV3FrameMac(
    macKey32: ByteArray,
    role: String,
    kind: String,
    peerId: String,
    nonce: String,
    timestampMs: Long,
    iv: ByteArray,
    cipher: ByteArray
  ): ByteArray {
    val prefix = "v3|$role|$kind|$peerId|$nonce|$timestampMs|".toByteArray(Charsets.UTF_8)
    val auth = ByteArray(prefix.size + iv.size + cipher.size)
    System.arraycopy(prefix, 0, auth, 0, prefix.size)
    System.arraycopy(iv, 0, auth, prefix.size, iv.size)
    System.arraycopy(cipher, 0, auth, prefix.size + iv.size, cipher.size)
    return hmacSha256(macKey32, auth)
  }

  private fun hmacSha256(key: ByteArray, data: ByteArray): ByteArray {
    val mac = Mac.getInstance("HmacSHA256")
    mac.init(SecretKeySpec(key, "HmacSHA256"))
    return mac.doFinal(data)
  }
}

/**
 * Fail-closed encrypted persistence for U18 Paired LAN Peers stored inside miyuki_companion_prefs
 * (without adding a 25th field to CompanionSettings!).
 */
class LanPairedPeerStoreManager(
  private val prefs: SharedPreferences?,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any
) {
  companion object {
    const val KEY_PAIRED_PEERS_ENCRYPTED = "lan_mesh_paired_peers_v1_enc"
  }

  @Volatile private var memoryStore: PairedLanPeerStore = PairedLanPeerStore(
    localPeerId = "android_" + LanMeshProtocol.generateRandomNonceHex(16).take(12)
  )
  @Volatile private var hasProbedPrefs: Boolean = false
  @Volatile private var decryptBlocked: Boolean = false

  internal val isDecryptBlockedForTest: Boolean
    get() = decryptBlocked

  fun loadStore(): PairedLanPeerStore = synchronized(repoLock) {
    val p = prefs ?: return@synchronized memoryStore
    hasProbedPrefs = true
    val raw = p.getString(KEY_PAIRED_PEERS_ENCRYPTED, null)
    if (raw.isNullOrBlank()) {
      decryptBlocked = false
      return@synchronized memoryStore
    }
    // BP-21: Reject tampered/unencrypted plaintext JSON before decryption (matching EncryptedJsonPrefStore)
    if (!cryptoManager.isEncrypted(raw)) {
      decryptBlocked = true
      return@synchronized PairedLanPeerStore(localPeerId = memoryStore.localPeerId)
    }
    val plain = cryptoManager.decrypt(raw)
    if (cryptoManager.isEncrypted(plain) || plain.isBlank()) {
      decryptBlocked = true
      return@synchronized PairedLanPeerStore(localPeerId = memoryStore.localPeerId)
    }
    val parsed = runCatching { LanMeshProtocol.json.decodeFromString<PairedLanPeerStore>(plain) }.getOrNull()
    if (parsed != null) {
      decryptBlocked = false
      memoryStore = sanitizeStore(parsed)
    } else {
      decryptBlocked = true
      return@synchronized PairedLanPeerStore(localPeerId = memoryStore.localPeerId)
    }
    memoryStore
  }

  fun saveStore(store: PairedLanPeerStore): PairedLanPeerStore = synchronized(repoLock) {
    if (!hasProbedPrefs && prefs != null) {
      loadStore()
    }
    if (decryptBlocked && prefs?.contains(KEY_PAIRED_PEERS_ENCRYPTED) == true) {
      throw IllegalStateException("Refusing to overwrite encrypted paired peers while existing keystore payload failed decryption")
    }
    val clean = sanitizeStore(store)
    val p = prefs
    if (p != null) {
      val jsonStr = LanMeshProtocol.json.encodeToString(clean)
      val enc = cryptoManager.encryptOrNull(jsonStr)
        ?: throw IllegalStateException("Refused plaintext fallback for paired LAN peer keys")
      check(p.edit().putString(KEY_PAIRED_PEERS_ENCRYPTED, enc).commit()) {
        "Failed persisting encrypted paired LAN peer store"
      }
    }
    memoryStore = clean
    clean
  }

  fun enrollPeer(record: PairedLanPeerRecord, autoMesh: Boolean? = null): PairedLanPeerStore = synchronized(repoLock) {
    val current = loadStore()
    val filtered = current.peers.filterNot { it.peerId == record.peerId }
    val updated = current.copy(
      autoMeshEnabled = autoMesh ?: current.autoMeshEnabled,
      peers = listOf(record) + filtered
    )
    saveStore(updated)
  }

  fun revokePeer(peerId: String): PairedLanPeerStore = synchronized(repoLock) {
    val current = loadStore()
    val nextPeers = current.peers.map { p ->
      if (p.peerId == peerId) {
        val junkKey = ByteArray(32).also { SecureRandom().nextBytes(it) }
        p.copy(revoked = true, longTermKeyB64 = Base64.getEncoder().encodeToString(junkKey))
      } else p
    }
    saveStore(current.copy(peers = nextPeers))
  }

  fun setAutoMeshEnabled(enabled: Boolean): PairedLanPeerStore = synchronized(repoLock) {
    saveStore(loadStore().copy(autoMeshEnabled = enabled))
  }

  fun setBinarySyncEnabled(peerId: String, enabled: Boolean): PairedLanPeerStore = synchronized(repoLock) {
    val current = loadStore()
    saveStore(current.copy(peers = current.peers.map { if (it.peerId == peerId) it.copy(binarySyncEnabled = enabled) else it }))
  }

  private fun sanitizeStore(input: PairedLanPeerStore): PairedLanPeerStore {
    val safeLocalId = input.localPeerId.trim().takeIf { LanMeshProtocol.isSafePeerId(it) }
      ?: ("android_" + LanMeshProtocol.generateRandomNonceHex(16).take(12))
    val seen = LinkedHashMap<String, PairedLanPeerRecord>()
    for (p in input.peers) {
      if (!LanMeshProtocol.isSafePeerId(p.peerId)) continue
      val keyOk = runCatching { Base64.getDecoder().decode(p.longTermKeyB64).size == 32 }.getOrDefault(false)
      if (!keyOk) continue
      val safeHost = p.lastKnownHost.trim().takeIf { it.isNotEmpty() && LanIpValidator.isAllowedPrivateLanOrLoopback(it) }.orEmpty()
      seen[p.peerId] = p.copy(
        deviceName = p.deviceName.replace("\r", "").replace("\n", "").trim().ifEmpty { "Desktop Companion" }.take(64),
        lastKnownHost = safeHost,
        lastKnownPort = p.lastKnownPort.coerceIn(0, 65535),
        lastSyncWatermarkUtcMs = p.lastSyncWatermarkUtcMs.coerceAtLeast(0L),
        pairedAtUtcMs = p.pairedAtUtcMs.coerceAtLeast(0L),
        lastSyncedAtUtcMs = p.lastSyncedAtUtcMs.coerceAtLeast(0L)
      )
    }
    val sorted = seen.values.sortedByDescending { it.pairedAtUtcMs }.take(LanMeshProtocol.MAX_PAIRED_PEERS)
    return PairedLanPeerStore(
      version = 1,
      localPeerId = safeLocalId,
      autoMeshEnabled = input.autoMeshEnabled,
      peers = sorted,
      localCrdtMeta = CrdtSyncMeta.sanitize(input.localCrdtMeta) ?: CrdtSyncMeta()
    )
  }
}

/**
 * Authenticated v3 Continuous LAN CRDT Delta & Resumable 256 KB Binary Mesh Client.
 * Strictly RFC-1918 literal IPv4/IPv6 TCP (zero DNS, zero cleartext HTTP).
 * Binary staging happens strictly in filesDir/lan_sync_staging/ OUTSIDE repoLock.
 */
class LanMeshSyncClient(
  private val connectTimeoutMs: Int = 5000,
  private val readTimeoutMs: Int = 15000,
  private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO
) {
  suspend fun syncCrdtDeltaWithPeer(
    peer: PairedLanPeerRecord,
    localBundle: CompanionSyncBundle,
    nowUtcMs: Long = System.currentTimeMillis()
  ): Result<LanSyncResult> = withContext(ioDispatcher) {
    runCatching {
      require(!peer.revoked) { "Paired peer '${peer.peerId}' is revoked." }
      require(LanMeshProtocol.isSafePeerId(peer.peerId)) { "Invalid peerId." }
      val addr = LanIpValidator.resolveLiteralInetAddressOrNull(peer.lastKnownHost)
        ?: throw SecurityException("Blocked non-private LAN host '${peer.lastKnownHost}'.")
      require(peer.lastKnownPort in 1..65535) { "Invalid mesh port ${peer.lastKnownPort}." }
      val ltk = Base64.getDecoder().decode(peer.longTermKeyB64)
      require(ltk.size == 32) { "Invalid long-term peer key length." }

      Socket().use { socket ->
        socket.connect(InetSocketAddress(addr, peer.lastKnownPort), connectTimeoutMs)
        socket.soTimeout = readTimeoutMs
        val out = socket.getOutputStream()
        val inp = socket.getInputStream()

        val keys = performClientHandshake(inp, out, peer.peerId, ltk, nowUtcMs)
        val seenNonces = HashSet<String>()
        val bundleJson = LanMeshProtocol.json.encodeToString(localBundle)
        val reqFrame = LanMeshProtocol.encryptV3Frame(
          keys.encKey, keys.macKey, LanMeshProtocol.KIND_CRDT_DELTA_REQ, peer.peerId, nowUtcMs, bundleJson
        )
        LanSyncCrypto.writeFramedUtf8(out, reqFrame)

        val resRaw = LanSyncCrypto.readFramedUtf8(inp)
        val mergedPlain = LanMeshProtocol.decryptV3Frame(
          resRaw, keys.encKey, keys.macKey, LanMeshProtocol.KIND_CRDT_DELTA_RES, peer.peerId, nowUtcMs, seenNonces
        ).getOrThrow()
        val desktopMerged = LanMeshProtocol.json.decodeFromString<CompanionSyncBundle>(mergedPlain)
        val (finalMerged, report) = LanSyncMergeEngine.mergeBundles(localBundle, desktopMerged)
        LanSyncResult(mergedBundle = finalMerged, report = report)
      }
    }
  }

  suspend fun syncWellbeingStateWithPeer(
    peer: PairedLanPeerRecord,
    localWellbeingJson: String,
    nowUtcMs: Long = System.currentTimeMillis()
  ): Result<String> = withContext(ioDispatcher) {
    runCatching {
      require(!peer.revoked) { "Paired peer '${peer.peerId}' is revoked." }
      require(LanMeshProtocol.isSafePeerId(peer.peerId)) { "Invalid peerId." }
      val addr = LanIpValidator.resolveLiteralInetAddressOrNull(peer.lastKnownHost)
        ?: throw SecurityException("Blocked non-private LAN host '${peer.lastKnownHost}'.")
      require(peer.lastKnownPort in 1..65535) { "Invalid mesh port ${peer.lastKnownPort}." }
      val ltk = Base64.getDecoder().decode(peer.longTermKeyB64)
      require(ltk.size == 32) { "Invalid long-term peer key length." }

      Socket().use { socket ->
        socket.connect(InetSocketAddress(addr, peer.lastKnownPort), connectTimeoutMs)
        socket.soTimeout = readTimeoutMs
        val out = socket.getOutputStream()
        val inp = socket.getInputStream()

        val keys = performClientHandshake(inp, out, peer.peerId, ltk, nowUtcMs)
        val seenNonces = HashSet<String>()
        val outbound = localWellbeingJson.ifBlank { "{}" }
        require(outbound.toByteArray(Charsets.UTF_8).size <= LanMeshProtocol.MAX_WELLBEING_STATE_JSON_BYTES) {
          "Local wellbeing payload exceeded 64 KB cap."
        }
        val reqFrame = LanMeshProtocol.encryptV3Frame(
          keys.encKey, keys.macKey, LanMeshProtocol.KIND_WELLBEING_SYNC_REQ, peer.peerId, nowUtcMs,
          outbound, LanMeshProtocol.ROLE_CLIENT_TO_SERVER
        )
        LanSyncCrypto.writeFramedUtf8(out, reqFrame)

        val resRaw = LanSyncCrypto.readFramedUtf8(inp)
        val mergedPlain = LanMeshProtocol.decryptV3Frame(
          resRaw, keys.encKey, keys.macKey, LanMeshProtocol.KIND_WELLBEING_SYNC_RES, peer.peerId, nowUtcMs,
          seenNonces, expectedRole = LanMeshProtocol.ROLE_SERVER_TO_CLIENT
        ).getOrThrow()
        require(mergedPlain.toByteArray(Charsets.UTF_8).size <= LanMeshProtocol.MAX_WELLBEING_STATE_JSON_BYTES) {
          "Remote wellbeing payload exceeded 64 KB cap."
        }
        mergedPlain
      }
    }
  }

  /**
   * Feature #14 (C2): Syncs strictly PII-free FlowShieldWidgetSnapshot JSON over encrypted v3 LAN Mesh.
   */
  suspend fun syncFlowShieldWithPeer(
    peer: PairedLanPeerRecord,
    localFlowShieldJson: String,
    nowUtcMs: Long = System.currentTimeMillis()
  ): Result<String> = withContext(ioDispatcher) {
    runCatching {
      require(!peer.revoked) { "Paired peer '${peer.peerId}' has been revoked." }
      require(LanMeshProtocol.isSafePeerId(peer.peerId)) { "Invalid peerId." }
      val addr = LanIpValidator.resolveLiteralInetAddressOrNull(peer.lastKnownHost)
        ?: throw SecurityException("Blocked non-private LAN host '${peer.lastKnownHost}'.")
      require(peer.lastKnownPort in 1..65535) { "Invalid mesh port ${peer.lastKnownPort}." }
      val ltk = Base64.getDecoder().decode(peer.longTermKeyB64)
      require(ltk.size == 32) { "Invalid long-term peer key length." }

      Socket().use { socket ->
        socket.connect(InetSocketAddress(addr, peer.lastKnownPort), connectTimeoutMs)
        socket.soTimeout = readTimeoutMs
        val out = socket.getOutputStream()
        val inp = socket.getInputStream()

        val keys = performClientHandshake(inp, out, peer.peerId, ltk, nowUtcMs)
        val seenNonces = HashSet<String>()
        val outbound = localFlowShieldJson.ifBlank { "{}" }
        require(outbound.toByteArray(Charsets.UTF_8).size <= LanMeshProtocol.MAX_FLOW_SHIELD_JSON_BYTES) {
          "Local Flow Shield payload exceeded 8 KB cap."
        }
        val reqFrame = LanMeshProtocol.encryptV3Frame(
          keys.encKey, keys.macKey, LanMeshProtocol.KIND_FLOW_SHIELD_SYNC_REQ, peer.peerId, nowUtcMs,
          outbound, LanMeshProtocol.ROLE_CLIENT_TO_SERVER
        )
        LanSyncCrypto.writeFramedUtf8(out, reqFrame)

        val resRaw = LanSyncCrypto.readFramedUtf8(inp)
        val mergedPlain = LanMeshProtocol.decryptV3Frame(
          resRaw, keys.encKey, keys.macKey, LanMeshProtocol.KIND_FLOW_SHIELD_SYNC_RES, peer.peerId, nowUtcMs,
          seenNonces, expectedRole = LanMeshProtocol.ROLE_SERVER_TO_CLIENT
        ).getOrThrow()
        require(mergedPlain.toByteArray(Charsets.UTF_8).size <= LanMeshProtocol.MAX_FLOW_SHIELD_JSON_BYTES) {
          "Remote Flow Shield payload exceeded 8 KB cap."
        }
        mergedPlain
      }
    }
  }

  /**
   * Feature #17 (C6): Pushes an ephemeral RAM-only relaxation scalar [0, 1] to paired Desktop
   * over encrypted v3 LAN Mesh. Never persisted to disk; zero raw HR/HRV/PII transmitted.
   */
  suspend fun pushEphemeralSleepBioScalarToPeer(
    peer: PairedLanPeerRecord,
    relaxationIndex01: Float,
    nowUtcMs: Long = System.currentTimeMillis()
  ): Result<String> = withContext(ioDispatcher) {
    runCatching {
      require(!peer.revoked) { "Paired peer '${peer.peerId}' has been revoked." }
      require(LanMeshProtocol.isSafePeerId(peer.peerId)) { "Invalid peerId." }
      require(relaxationIndex01.isFinite() && relaxationIndex01 in 0f..1f) { "Relaxation scalar out of range." }
      val addr = LanIpValidator.resolveLiteralInetAddressOrNull(peer.lastKnownHost)
        ?: throw SecurityException("Blocked non-private LAN host '${peer.lastKnownHost}'.")
      require(peer.lastKnownPort in 1..65535) { "Invalid mesh port ${peer.lastKnownPort}." }
      val ltk = Base64.getDecoder().decode(peer.longTermKeyB64)
      require(ltk.size == 32) { "Invalid long-term peer key length." }

      val outbound = String.format(
        java.util.Locale.US,
        """{"schemaVersion":1,"relaxationIndex01":%.4f,"sourceKind":3,"sentAtUtcMs":%d,"ttlMs":45000}""",
        relaxationIndex01,
        nowUtcMs
      )
      require(outbound.toByteArray(Charsets.UTF_8).size <= LanMeshProtocol.MAX_SLEEP_BIO_JSON_BYTES) {
        "Ephemeral sleep scalar payload exceeded 4 KB cap."
      }

      Socket().use { socket ->
        socket.connect(InetSocketAddress(addr, peer.lastKnownPort), connectTimeoutMs)
        socket.soTimeout = readTimeoutMs
        val out = socket.getOutputStream()
        val inp = socket.getInputStream()

        val keys = performClientHandshake(inp, out, peer.peerId, ltk, nowUtcMs)
        val seenNonces = HashSet<String>()
        val reqFrame = LanMeshProtocol.encryptV3Frame(
          keys.encKey, keys.macKey, LanMeshProtocol.KIND_SLEEP_BIO_SYNC_REQ, peer.peerId, nowUtcMs,
          outbound, LanMeshProtocol.ROLE_CLIENT_TO_SERVER
        )
        LanSyncCrypto.writeFramedUtf8(out, reqFrame)

        val resRaw = LanSyncCrypto.readFramedUtf8(inp)
        val ackPlain = LanMeshProtocol.decryptV3Frame(
          resRaw, keys.encKey, keys.macKey, LanMeshProtocol.KIND_SLEEP_BIO_SYNC_RES, peer.peerId, nowUtcMs,
          seenNonces, expectedRole = LanMeshProtocol.ROLE_SERVER_TO_CLIENT
        ).getOrThrow()
        require(ackPlain.toByteArray(Charsets.UTF_8).size <= LanMeshProtocol.MAX_SLEEP_BIO_JSON_BYTES) {
          "Remote sleep scalar ack exceeded 4 KB cap."
        }
        ackPlain
      }
    }
  }

  /**
   * Feature #16 (C5): Pushes strictly scalar Reality Lock ambient light &amp; room-volume floats
   * (&lt;= 2 KB, zero camera pixels, zero audio PCM) to paired Desktop over encrypted v3 LAN Mesh.
   */
  suspend fun pushEphemeralRealityLockScalarsToPeer(
    peer: PairedLanPeerRecord,
    scalarWireJson: String,
    nowUtcMs: Long = System.currentTimeMillis()
  ): Result<String> = withContext(ioDispatcher) {
    runCatching {
      require(!peer.revoked) { "Paired peer '${peer.peerId}' has been revoked." }
      require(LanMeshProtocol.isSafePeerId(peer.peerId)) { "Invalid peerId." }
      require(scalarWireJson.toByteArray(Charsets.UTF_8).size <= LanMeshProtocol.MAX_REALITY_LOCK_JSON_BYTES) {
        "Reality Lock scalar payload exceeded 2 KB cap."
      }
      val addr = LanIpValidator.resolveLiteralInetAddressOrNull(peer.lastKnownHost)
        ?: throw SecurityException("Blocked non-private LAN host '${peer.lastKnownHost}'.")
      require(peer.lastKnownPort in 1..65535) { "Invalid mesh port ${peer.lastKnownPort}." }
      val ltk = Base64.getDecoder().decode(peer.longTermKeyB64)
      require(ltk.size == 32) { "Invalid long-term peer key length." }

      Socket().use { socket ->
        socket.connect(InetSocketAddress(addr, peer.lastKnownPort), connectTimeoutMs)
        socket.soTimeout = readTimeoutMs
        val out = socket.getOutputStream()
        val inp = socket.getInputStream()

        val keys = performClientHandshake(inp, out, peer.peerId, ltk, nowUtcMs)
        val seenNonces = HashSet<String>()
        val reqFrame = LanMeshProtocol.encryptV3Frame(
          keys.encKey, keys.macKey, LanMeshProtocol.KIND_REALITY_LOCK_SYNC_REQ, peer.peerId, nowUtcMs,
          scalarWireJson, LanMeshProtocol.ROLE_CLIENT_TO_SERVER
        )
        LanSyncCrypto.writeFramedUtf8(out, reqFrame)

        val resRaw = LanSyncCrypto.readFramedUtf8(inp)
        val ackPlain = LanMeshProtocol.decryptV3Frame(
          resRaw, keys.encKey, keys.macKey, LanMeshProtocol.KIND_REALITY_LOCK_SYNC_RES, peer.peerId, nowUtcMs,
          seenNonces, expectedRole = LanMeshProtocol.ROLE_SERVER_TO_CLIENT
        ).getOrThrow()
        require(ackPlain.toByteArray(Charsets.UTF_8).size <= LanMeshProtocol.MAX_REALITY_LOCK_JSON_BYTES) {
          "Remote Reality Lock ack exceeded 2 KB cap."
        }
        ackPlain
      }
    }
  }

  /**
   * Feature #22 (F2): Exchanges a strictly 8-key zero-PII Quiet Pulse signal (or armed poll)
   * over encrypted v3 LAN Mesh and returns Desktop's validated outbound haptic pulse queue JSON.
   */
  suspend fun exchangeQuietPulseSignalWithPeer(
    peer: PairedLanPeerRecord,
    signalWireJson: String,
    nowUtcMs: Long = System.currentTimeMillis()
  ): Result<String> = withContext(ioDispatcher) {
    runCatching {
      require(!peer.revoked) { "Paired peer '${peer.peerId}' has been revoked." }
      require(LanMeshProtocol.isSafePeerId(peer.peerId)) { "Invalid peerId." }
      require(signalWireJson.toByteArray(Charsets.UTF_8).size <= com.joyfulpascal.companion.ai.QuietPulseEngine.MAX_SIGNAL_JSON_BYTES) {
        "Quiet Pulse signal payload exceeded 2 KB cap."
      }
      require(com.joyfulpascal.companion.ai.QuietPulseEngine.parseSignalWireJson(signalWireJson) != null) {
        "Quiet Pulse outbound signal failed strict 8-key allowlist validation."
      }
      val addr = LanIpValidator.resolveLiteralInetAddressOrNull(peer.lastKnownHost)
        ?: throw SecurityException("Blocked non-private LAN host '${peer.lastKnownHost}'.")
      require(peer.lastKnownPort in 1..65535) { "Invalid mesh port ${peer.lastKnownPort}." }
      val ltk = Base64.getDecoder().decode(peer.longTermKeyB64)
      require(ltk.size == 32) { "Invalid long-term peer key length." }

      Socket().use { socket ->
        socket.connect(InetSocketAddress(addr, peer.lastKnownPort), connectTimeoutMs)
        socket.soTimeout = readTimeoutMs
        val out = socket.getOutputStream()
        val inp = socket.getInputStream()

        val keys = performClientHandshake(inp, out, peer.peerId, ltk, nowUtcMs)
        val seenNonces = HashSet<String>()
        val reqFrame = LanMeshProtocol.encryptV3Frame(
          keys.encKey, keys.macKey, LanMeshProtocol.KIND_QUIET_PULSE_SIGNAL_REQ, peer.peerId, nowUtcMs,
          signalWireJson, LanMeshProtocol.ROLE_CLIENT_TO_SERVER
        )
        require(reqFrame.toByteArray(Charsets.UTF_8).size <= LanMeshProtocol.MAX_QUIET_PULSE_REQUEST_BYTES) {
          "Quiet Pulse request frame exceeded 4 KB cap."
        }
        LanSyncCrypto.writeFramedUtf8(out, reqFrame)

        val resRaw = LanSyncCrypto.readFramedUtf8(inp)
        require(resRaw.toByteArray(Charsets.UTF_8).size <= LanMeshProtocol.MAX_QUIET_PULSE_RESPONSE_BYTES) {
          "Quiet Pulse response frame exceeded 8 KB cap."
        }
        val resPlain = LanMeshProtocol.decryptV3Frame(
          resRaw, keys.encKey, keys.macKey, LanMeshProtocol.KIND_QUIET_PULSE_SIGNAL_RES, peer.peerId, nowUtcMs,
          seenNonces, expectedRole = LanMeshProtocol.ROLE_SERVER_TO_CLIENT
        ).getOrThrow()
        require(resPlain.toByteArray(Charsets.UTF_8).size <= com.joyfulpascal.companion.ai.QuietPulseEngine.MAX_RESPONSE_JSON_BYTES) {
          "Remote Quiet Pulse response exceeded 4 KB cap."
        }
        resPlain
      }
    }
  }

  /**
   * Feature #15 (C3): Sends a fail-closed allowlisted backstage concert remote command to a paired
   * Desktop host over encrypted v3 LAN Mesh and returns the verified [ConcertRemoteAckSnapshot] JSON.
   */
  suspend fun sendConcertRemoteCommandToPeer(
    peer: PairedLanPeerRecord,
    verb: String,
    arg: String = "",
    nowUtcMs: Long = System.currentTimeMillis()
  ): Result<String> = withContext(ioDispatcher) {
    runCatching {
      require(!peer.revoked) { "Paired peer '${peer.peerId}' has been revoked." }
      require(LanMeshProtocol.isSafePeerId(peer.peerId)) { "Invalid peerId." }
      val addr = LanIpValidator.resolveLiteralInetAddressOrNull(peer.lastKnownHost)
        ?: throw SecurityException("Blocked non-private LAN host '${peer.lastKnownHost}'.")
      require(peer.lastKnownPort in 1..65535) { "Invalid mesh port ${peer.lastKnownPort}." }
      val ltk = Base64.getDecoder().decode(peer.longTermKeyB64)
      require(ltk.size == 32) { "Invalid long-term peer key length." }

      val outbound = LanMeshProtocol.json.encodeToString(
        JsonObject.serializer(),
        buildJsonObject {
          put("verb", verb.trim())
          put("arg", arg.trim())
          put("sentAtUtcMs", nowUtcMs)
        }
      )
      val outBytes = outbound.toByteArray(Charsets.UTF_8).size
      val check = com.joyfulpascal.companion.ai.LiveConcertSolver.tryValidateRemoteCommand(verb, arg, outBytes)
      require(check.valid) { check.error }
      require(outBytes <= LanMeshProtocol.MAX_CONCERT_REMOTE_JSON_BYTES) {
        "Concert remote payload exceeded 4 KB cap."
      }

      Socket().use { socket ->
        socket.connect(InetSocketAddress(addr, peer.lastKnownPort), connectTimeoutMs)
        socket.soTimeout = readTimeoutMs
        val out = socket.getOutputStream()
        val inp = socket.getInputStream()

        val keys = performClientHandshake(inp, out, peer.peerId, ltk, nowUtcMs)
        val seenNonces = HashSet<String>()
        val reqFrame = LanMeshProtocol.encryptV3Frame(
          keys.encKey, keys.macKey, LanMeshProtocol.KIND_CONCERT_REMOTE_REQ, peer.peerId, nowUtcMs,
          outbound, LanMeshProtocol.ROLE_CLIENT_TO_SERVER
        )
        LanSyncCrypto.writeFramedUtf8(out, reqFrame)

        val resRaw = LanSyncCrypto.readFramedUtf8(inp)
        val ackPlain = LanMeshProtocol.decryptV3Frame(
          resRaw, keys.encKey, keys.macKey, LanMeshProtocol.KIND_CONCERT_REMOTE_RES, peer.peerId, nowUtcMs,
          seenNonces, expectedRole = LanMeshProtocol.ROLE_SERVER_TO_CLIENT
        ).getOrThrow()
        require(ackPlain.toByteArray(Charsets.UTF_8).size <= LanMeshProtocol.MAX_CONCERT_REMOTE_JSON_BYTES) {
          "Concert remote ack exceeded 4 KB cap."
        }
        ackPlain
      }
    }
  }

  suspend fun uploadBinaryAssetResumable(
    peer: PairedLanPeerRecord,
    assetKind: String,
    assetId: String,
    fileName: String,
    payloadBytes: ByteArray,
    nowUtcMs: Long = System.currentTimeMillis()
  ): Result<Pair<Int, Long>> = withContext(ioDispatcher) {
    runCatching {
      require(!peer.revoked && peer.binarySyncEnabled) { "Binary sync disabled or peer revoked." }
      require(LanMeshProtocol.isAllowedAssetKind(assetKind)) { "Disallowed assetKind '$assetKind'." }
      require(LanMeshProtocol.isSafeAssetId(assetId)) { "Invalid assetId." }
      require(LanMeshProtocol.isSafeAssetFileName(fileName, assetKind)) { "Invalid fileName." }
      require(payloadBytes.isNotEmpty() && payloadBytes.size.toLong() <= LanMeshProtocol.MAX_BINARY_ASSET_BYTES) {
        "Binary payload out of bounds."
      }
      val addr = LanIpValidator.resolveLiteralInetAddressOrNull(peer.lastKnownHost)
        ?: throw SecurityException("Blocked non-private LAN host.")
      val ltk = Base64.getDecoder().decode(peer.longTermKeyB64)
      val assetSha = LanMeshProtocol.sha256Hex(payloadBytes)

      Socket().use { socket ->
        socket.connect(InetSocketAddress(addr, peer.lastKnownPort), connectTimeoutMs)
        socket.soTimeout = readTimeoutMs
        val out = socket.getOutputStream()
        val inp = socket.getInputStream()

        val keys = performClientHandshake(inp, out, peer.peerId, ltk, nowUtcMs)
        val seenNonces = HashSet<String>()

        val queryJson = LanMeshProtocol.json.encodeToString(
          JsonObject.serializer(),
          buildJsonObject {
            put("assetKind", assetKind)
            put("assetId", assetId)
            put("fileName", fileName)
            put("sha256", assetSha)
            put("totalBytes", payloadBytes.size.toLong())
          }
        )
        LanSyncCrypto.writeFramedUtf8(
          out,
          LanMeshProtocol.encryptV3Frame(keys.encKey, keys.macKey, LanMeshProtocol.KIND_BINARY_RESUME_QUERY, peer.peerId, nowUtcMs, queryJson)
        )
        val qrPlain = LanMeshProtocol.decryptV3Frame(
          LanSyncCrypto.readFramedUtf8(inp), keys.encKey, keys.macKey, LanMeshProtocol.KIND_BINARY_RESUME_REPLY, peer.peerId, nowUtcMs, seenNonces
        ).getOrThrow()
        val resumeOffset = (LanMeshProtocol.json.parseToJsonElement(qrPlain).jsonObject["resumeOffset"]?.jsonPrimitive?.longOrNull ?: 0L)
          .coerceIn(0L, payloadBytes.size.toLong())

        var offset = resumeOffset
        var chunkIndex = (offset / LanMeshProtocol.CHUNK_SIZE_BYTES).toInt()
        var chunksSent = 0
        while (offset < payloadBytes.size.toLong()) {
          val len = minOf(LanMeshProtocol.CHUNK_SIZE_BYTES.toLong(), payloadBytes.size.toLong() - offset).toInt()
          val slice = payloadBytes.copyOfRange(offset.toInt(), offset.toInt() + len)
          val chunkMac = LanMeshProtocol.computeChunkMacHex(
            keys.macKey, peer.peerId, assetKind, assetId, fileName, assetSha, offset, payloadBytes.size.toLong(), chunkIndex, slice
          )
          val chunkJson = LanMeshProtocol.json.encodeToString(
            JsonObject.serializer(),
            buildJsonObject {
              put("assetKind", assetKind)
              put("assetId", assetId)
              put("fileName", fileName)
              put("sha256", assetSha)
              put("offset", offset)
              put("totalBytes", payloadBytes.size.toLong())
              put("chunkIndex", chunkIndex)
              put("payloadB64", Base64.getEncoder().encodeToString(slice))
              put("chunkMacHex", chunkMac)
            }
          )
          val chunkNowMs = System.currentTimeMillis()
          LanSyncCrypto.writeFramedUtf8(
            out,
            LanMeshProtocol.encryptV3Frame(keys.encKey, keys.macKey, LanMeshProtocol.KIND_BINARY_CHUNK_UPLOAD, peer.peerId, chunkNowMs, chunkJson)
          )
          val ackPlain = LanMeshProtocol.decryptV3Frame(
            LanSyncCrypto.readFramedUtf8(inp), keys.encKey, keys.macKey, LanMeshProtocol.KIND_BINARY_CHUNK_ACK, peer.peerId, System.currentTimeMillis(), seenNonces
          ).getOrThrow()
          val ackObj = LanMeshProtocol.json.parseToJsonElement(ackPlain).jsonObject
          val ok = ackObj["ok"]?.jsonPrimitive?.booleanOrNull == true
          require(ok) { ackObj["error"]?.jsonPrimitive?.content ?: "Binary chunk rejected." }
          offset += len
          chunkIndex++
          chunksSent++
        }
        chunksSent to resumeOffset
      }
    }
  }

  /**
   * Stages a received binary asset into filesDir/lan_sync_staging/ strictly outside repoLock,
   * verifying SHA-256 integrity before promoting to final storage.
   */
  fun stageAndVerifyBinaryOutsideLock(
    context: Context,
    assetId: String,
    expectedSha256: String,
    bytes: ByteArray
  ): Result<File> = runCatching {
    require(LanMeshProtocol.isSafeAssetId(assetId)) { "Unsafe assetId" }
    require(LanMeshProtocol.isSafeSha256Hex(expectedSha256)) { "Unsafe sha256" }
    require(bytes.isNotEmpty() && bytes.size.toLong() <= LanMeshProtocol.MAX_BINARY_ASSET_BYTES) { "Payload out of bounds" }
    val stagingDir = File(context.filesDir, "lan_sync_staging").apply { mkdirs() }
    val cutoff = System.currentTimeMillis() - 24L * 3600L * 1000L
    stagingDir.listFiles { f -> f.isFile && f.name.endsWith(".part") }?.forEach { stale ->
      if (stale.lastModified() < cutoff) runCatching { stale.delete() }
    }
    val activeParts = stagingDir.listFiles { f -> f.isFile && f.name.endsWith(".part") }.orEmpty()
    val partFile = File(stagingDir, "${assetId}_${expectedSha256.take(12)}.part").canonicalFile
    require(partFile.path.startsWith(stagingDir.canonicalPath + File.separator)) { "Staging path traversal rejected" }
    if (!partFile.exists()) {
      require(activeParts.size < LanMeshProtocol.MAX_STAGING_PART_FILES) { "Staging file count quota exceeded" }
    }
    val existingBytes = activeParts.filterNot { it.canonicalPath == partFile.canonicalPath }.sumOf { it.length() }
    require(existingBytes + bytes.size.toLong() <= LanMeshProtocol.MAX_TOTAL_STAGING_BYTES) { "Staging disk quota exceeded" }
    FileOutputStream(partFile).use { fos ->
      fos.write(bytes)
      fos.flush()
    }
    val actual = LanMeshProtocol.sha256Hex(partFile.readBytes())
    if (!LanMeshProtocol.constantTimeEqualsHex(actual, expectedSha256)) {
      partFile.delete()
      throw SecurityException("Staged binary SHA-256 mismatch")
    }
    partFile
  }

  private fun performClientHandshake(
    inp: java.io.InputStream,
    out: java.io.OutputStream,
    peerId: String,
    longTermKey32: ByteArray,
    nowUtcMs: Long
  ): LanMeshProtocol.V3SessionKeys {
    val clientNonce = LanMeshProtocol.generateRandomNonceHex(16)
    val helloMac = LanMeshProtocol.computeHelloMacHex(longTermKey32, peerId, clientNonce, nowUtcMs)
    val helloJson = LanMeshProtocol.json.encodeToString(
      JsonObject.serializer(),
      buildJsonObject {
        put("v", LanMeshProtocol.PROTOCOL_VERSION)
        put("kind", LanMeshProtocol.KIND_HELLO)
        put("peerId", peerId)
        put("clientNonceHex", clientNonce)
        put("timestampMs", nowUtcMs)
        put("helloMacHex", helloMac)
      }
    )
    LanSyncCrypto.writeFramedUtf8(out, helloJson)
    val ackRaw = LanSyncCrypto.readFramedUtf8(inp)
    val ackObj = LanMeshProtocol.json.parseToJsonElement(ackRaw).jsonObject
    val ackVer = ackObj["v"]?.jsonPrimitive?.longOrNull ?: error("Missing MESH_HELLO_ACK version")
    require(ackVer == LanMeshProtocol.PROTOCOL_VERSION.toLong()) { "Unsupported MESH_HELLO_ACK version $ackVer" }
    val kind = ackObj["kind"]?.jsonPrimitive?.content.orEmpty()
    require(kind == LanMeshProtocol.KIND_HELLO_ACK) {
      ackObj["error"]?.jsonPrimitive?.content ?: "Handshake rejected by peer ($kind)"
    }
    val serverNonce = ackObj["serverNonceHex"]?.jsonPrimitive?.content.orEmpty()
    val serverTs = ackObj["timestampMs"]?.jsonPrimitive?.longOrNull ?: error("Missing server timestamp")
    val ackMac = ackObj["ackMacHex"]?.jsonPrimitive?.content.orEmpty()
    require(LanMeshProtocol.isSafeHexNonce(serverNonce)) { "Invalid serverNonceHex" }
    require(kotlin.math.abs(nowUtcMs - serverTs) <= LanMeshProtocol.HANDSHAKE_SKEW_MS) { "Handshake skew exceeded" }
    val expectedAck = LanMeshProtocol.computeAckMacHex(longTermKey32, peerId, clientNonce, serverNonce, serverTs)
    require(LanMeshProtocol.constantTimeEqualsHex(expectedAck, ackMac)) { "MESH_HELLO_ACK MAC failed" }
    return LanMeshProtocol.deriveV3SessionKeys(longTermKey32, peerId, clientNonce, serverNonce)
  }
}
