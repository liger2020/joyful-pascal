package com.joyfulpascal.companion.sync

import com.joyfulpascal.companion.data.CompanionSyncBundle
import java.net.InetSocketAddress
import java.net.Socket
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

data class LanSyncResult(
  val mergedBundle: CompanionSyncBundle,
  val report: LanSyncMergeReport
)

/**
 * Coroutine TCP client for encrypted Desktop <-> Android LAN QR Sync.
 * Strictly validates private-LAN / loopback literal IPs before opening any socket
 * and uses Encrypt-then-MAC (AES-256-CBC + HMAC-SHA256) with 4-byte BE length framing.
 */
class LanSyncClient(
  private val connectTimeoutMs: Int = 5000,
  private val readTimeoutMs: Int = 10000,
  private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO
) {
  private val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  suspend fun syncWithDesktop(
    rawPairingUri: String,
    localBundle: CompanionSyncBundle,
    nowUtcMs: Long = System.currentTimeMillis()
  ): Result<LanSyncResult> = withContext(ioDispatcher) {
    runCatching {
      val pairing = LanSyncPairingUri.parse(rawPairingUri, nowUtcMs).getOrThrow()
      val inetAddress = LanIpValidator.resolveLiteralInetAddressOrNull(pairing.host)
        ?: throw SecurityException("Rejected non-private or non-literal host: ${pairing.host}")

      val payloadJson = json.encodeToString(localBundle)
      val requestEnvelope = LanSyncCrypto.encryptEnvelope(
        masterKey = pairing.masterKey,
        sessionId = pairing.sessionId,
        direction = LanSyncCrypto.DIRECTION_CLIENT_TO_DESKTOP,
        timestampMs = nowUtcMs,
        plaintextJson = payloadJson
      )
      val requestEnvelopeJson = LanSyncCrypto.encodeEnvelopeJson(requestEnvelope)

      val seenNonces = mutableSetOf(requestEnvelope.nonce)

      val replyEnvelopeJson = Socket().use { socket ->
        socket.soTimeout = readTimeoutMs
        socket.connect(InetSocketAddress(inetAddress, pairing.port), connectTimeoutMs)
        LanSyncCrypto.writeFramedUtf8(socket.getOutputStream(), requestEnvelopeJson)
        LanSyncCrypto.readFramedUtf8(socket.getInputStream())
      }

      val replyPlainJson = LanSyncCrypto.decryptEnvelope(
        masterKey = pairing.masterKey,
        expectedSessionId = pairing.sessionId,
        expectedDirection = LanSyncCrypto.DIRECTION_DESKTOP_TO_CLIENT,
        envelopeJson = replyEnvelopeJson,
        nowUtcMs = System.currentTimeMillis().coerceAtLeast(nowUtcMs),
        seenNonces = seenNonces
      ).getOrThrow()

      val desktopMerged = json.decodeFromString<CompanionSyncBundle>(replyPlainJson)
      val (finalBundle, report) = LanSyncMergeEngine.mergeBundles(localBundle, desktopMerged)
      LanSyncResult(mergedBundle = finalBundle, report = report)
    }
  }
}
