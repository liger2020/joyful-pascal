package com.joyfulpascal.companion.sync

import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.data.DailyFocusBucket
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.DesktopFocusBridge
import com.joyfulpascal.companion.data.MemoryBlock
import com.joyfulpascal.companion.data.MemoryCategory
import com.joyfulpascal.companion.data.MessageRole
import java.net.InetAddress
import java.net.ServerSocket
import java.util.Base64
import java.util.concurrent.Executors
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class LanSyncCryptoAndMergeTest {

  private val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  @Test
  fun goldenCrossPlatformCryptoVector_matchesDesktopCSharpByteForByte() {
    val masterKey = ByteArray(32) { it.toByte() }
    val iv = ByteArray(16) { (0xA0 + it).toByte() }
    val sessionId = "golden_sid_01"
    val timestampMs = 1765200000000L
    val nonce = "nonce_golden_12345"
    val plaintext = """{"hello":"miyuki-sync-v2","count":42}"""

    assertEquals(
      "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8",
      LanSyncCrypto.toBase64UrlNoPadding(masterKey)
    )

    val (encKey, macKey) = LanSyncCrypto.deriveSubkeys(masterKey)
    assertEquals(
      "Q6b07keVBJnrwVrP7YOxUDo1dsN+XDQuML+OostQ6JQ=",
      Base64.getEncoder().encodeToString(encKey)
    )
    assertEquals(
      "DoeK0RIM60jpO2t4GOoKh4lk66hyi7WIUtepg/K73Kk=",
      Base64.getEncoder().encodeToString(macKey)
    )

    val env = LanSyncCrypto.encryptEnvelope(
      masterKey = masterKey,
      sessionId = sessionId,
      direction = LanSyncCrypto.DIRECTION_CLIENT_TO_DESKTOP,
      timestampMs = timestampMs,
      plaintextJson = plaintext,
      ivOverride = iv,
      nonceOverride = nonce
    )

    assertEquals(
      "ZSk7Wj0fiv21g4L0OWTIibLAOjPhuMs9QXMg5qqV8TK6waIMWJ8jfV5RskZXgTMP",
      env.ciphertextB64
    )
    assertEquals(
      "tDyyjAEzf3SkAyppMAxQvbpWiLh8Un1MjzNln8p15TU=",
      env.macB64
    )

    val envJson = LanSyncCrypto.encodeEnvelopeJson(env)
    val seenNonces = mutableSetOf<String>()

    val decResult = LanSyncCrypto.decryptEnvelope(
      masterKey = masterKey,
      expectedSessionId = sessionId,
      expectedDirection = LanSyncCrypto.DIRECTION_CLIENT_TO_DESKTOP,
      envelopeJson = envJson,
      nowUtcMs = timestampMs + 5000L,
      seenNonces = seenNonces
    )
    assertTrue(decResult.isSuccess)
    assertEquals(plaintext, decResult.getOrNull())

    // Replay rejection
    val replayRes = LanSyncCrypto.decryptEnvelope(
      masterKey = masterKey,
      expectedSessionId = sessionId,
      expectedDirection = LanSyncCrypto.DIRECTION_CLIENT_TO_DESKTOP,
      envelopeJson = envJson,
      nowUtcMs = timestampMs + 5000L,
      seenNonces = seenNonces
    )
    assertTrue(replayRes.isFailure)

    // Ciphertext tamper rejection
    val tamperedCt = envJson.replace(env.ciphertextB64, "AA" + env.ciphertextB64.substring(2))
    assertTrue(
      LanSyncCrypto.decryptEnvelope(
        masterKey, sessionId, LanSyncCrypto.DIRECTION_CLIENT_TO_DESKTOP, tamperedCt, timestampMs
      ).isFailure
    )

    // IV tamper rejection
    val badIv = iv.clone().also { it[0] = (it[0].toInt() xor 0xFF).toByte() }
    val tamperedIv = envJson.replace(env.ivB64, Base64.getEncoder().encodeToString(badIv))
    assertTrue(
      LanSyncCrypto.decryptEnvelope(
        masterKey, sessionId, LanSyncCrypto.DIRECTION_CLIENT_TO_DESKTOP, tamperedIv, timestampMs
      ).isFailure
    )

    // MAC tamper rejection
    val tamperedMac = envJson.replace(env.macB64, "AA" + env.macB64.substring(2))
    assertTrue(
      LanSyncCrypto.decryptEnvelope(
        masterKey, sessionId, LanSyncCrypto.DIRECTION_CLIENT_TO_DESKTOP, tamperedMac, timestampMs
      ).isFailure
    )

    // SessionId, direction, and timestamp skew rejections
    assertTrue(
      LanSyncCrypto.decryptEnvelope(
        masterKey, "wrong_sid", LanSyncCrypto.DIRECTION_CLIENT_TO_DESKTOP, envJson, timestampMs
      ).isFailure
    )
    assertTrue(
      LanSyncCrypto.decryptEnvelope(
        masterKey, sessionId, LanSyncCrypto.DIRECTION_DESKTOP_TO_CLIENT, envJson, timestampMs
      ).isFailure
    )
    assertTrue(
      LanSyncCrypto.decryptEnvelope(
        masterKey, sessionId, LanSyncCrypto.DIRECTION_CLIENT_TO_DESKTOP, envJson, timestampMs + 400_000L
      ).isFailure
    )
  }

  @Test
  fun lanIpValidator_andPairingUri_enforcePrivateLanOnly() {
    val allowed = listOf("192.168.1.42", "10.0.0.5", "172.16.5.4", "172.31.255.1", "127.0.0.1", "::1", "[::1]", "fc00::1", "fd12:3456::1")
    allowed.forEach { ip ->
      assertTrue("Expected allowed IP: $ip", LanIpValidator.isAllowedPrivateLanOrLoopback(ip))
    }

    val denied = listOf("8.8.8.8", "1.1.1.1", "169.254.169.254", "172.15.0.1", "172.32.0.1", "0.0.0.0", "224.0.0.1", "fe80::1", "example.com", "localhost", "127.1", "", "192.168.01.1")
    denied.forEach { bad ->
      assertFalse("Expected denied host: $bad", LanIpValidator.isAllowedPrivateLanOrLoopback(bad))
    }

    val key = ByteArray(32) { it.toByte() }
    val uri = LanSyncPairingUri.build("192.168.1.42", 54321, "sid_abc123", key, 1765200300000L)
    val parsed = LanSyncPairingUri.parse(uri, nowUtcMs = 1765200000000L).getOrThrow()
    assertEquals("192.168.1.42", parsed.host)
    assertEquals(54321, parsed.port)
    assertEquals("sid_abc123", parsed.sessionId)
    assertTrue(parsed.masterKey.contentEquals(key))

    // Expired URI rejected
    assertTrue(LanSyncPairingUri.parse(uri, nowUtcMs = 1765200400000L).isFailure)
    // Public IP URI rejected
    assertTrue(LanSyncPairingUri.parse(uri.replace("192.168.1.42", "8.8.8.8"), nowUtcMs = 1765200000000L).isFailure)
    // Malformed percent-encoding returns failure instead of throwing
    assertTrue(LanSyncPairingUri.parse(uri.replace("192.168.1.42", "192.168.1.42%ZZ"), nowUtcMs = 1765200000000L).isFailure)
  }

  @Test
  fun mergeBundles_isIdempotent_sanitizesZeroTokensPerSec_andNormalizesWeather() {
    val local = CompanionSyncBundle(
      exportedAtMs = 1000L,
      settings = CompanionSettings(activeModelSource = "shiba_miyuki_v2_mobile.vrm"),
      memoryBlocks = listOf(
        MemoryBlock(id = "m1", category = MemoryCategory.Preferences, content = "Likes sencha", updatedAtMs = 500L, isPinned = false)
      ),
      chatHistory = listOf(
        ChatMessage(id = "c1", role = MessageRole.USER, text = "Hi", timestampMs = 100L, tokensPerSec = 0.0f)
      ),
      dailyFocusHistory = listOf(
        DailyFocusBucket(dateIso = "2026-12-10", focusMinutes = 40, sessions = 2)
      )
    )

    val remote = CompanionSyncBundle(
      exportedAtMs = 2000L,
      settings = CompanionSettings(
        characterName = "Miyuki-Desk",
        activeModelSource = """C:\Custom\desktop_model.vrm""",
        weatherPreset = "Light Rain",
        workPeriod = "sunset"
      ),
      desktopSettings = DesktopFocusBridge(
        dailyFocusHistory = listOf(
          DailyFocusBucket(dateIso = "2026-12-10", focusMinutes = 40, sessions = 2),
          DailyFocusBucket(dateIso = "2026-12-11", focusMinutes = 55, sessions = 3)
        )
      ),
      memoryBlocks = listOf(
        MemoryBlock(id = "m1", category = MemoryCategory.Preferences, content = "Likes sencha and Lo-Fi", updatedAtMs = 1500L, isPinned = true),
        MemoryBlock(id = "m2", category = MemoryCategory.Projects, content = "Round 2.4-B Sync", updatedAtMs = 1600L, isPinned = true)
      ),
      pinnedMemories = listOf("User lives in Tokyo"),
      chatHistory = listOf(
        ChatMessage(id = "c2", role = MessageRole.ASSISTANT, text = "Hello!", timestampMs = 200L, tokensPerSec = 0f)
      )
    )

    val (merged, report) = LanSyncMergeEngine.mergeBundles(local, remote)
    assertTrue(report.adoptedRemoteSettings)
    assertEquals("shiba_miyuki_v2_mobile.vrm", merged.settings.activeModelSource)
    assertEquals("LightRain", merged.settings.weatherPreset)
    assertEquals("Sunset", merged.settings.workPeriod)
    assertEquals(3, merged.memoryBlocks.size)
    assertTrue(merged.memoryBlocks.any { it.isPinned && it.content == "User lives in Tokyo" })
    assertEquals("Likes sencha and Lo-Fi", merged.memoryBlocks.first { it.id == "m1" }.content)
    assertTrue(merged.memoryBlocks.first { it.id == "m1" }.isPinned)
    assertEquals(2, merged.chatHistory.size)
    assertNull(merged.chatHistory.first { it.id == "c1" }.tokensPerSec)
    assertNull(merged.chatHistory.first { it.id == "c2" }.tokensPerSec)
    assertEquals(40, merged.dailyFocusHistory.first { it.dateIso == "2026-12-10" }.focusMinutes)
    assertEquals(55, merged.dailyFocusHistory.first { it.dateIso == "2026-12-11" }.focusMinutes)

    // Second merge is idempotent (no double-counting)
    val (mergedAgain, _) = LanSyncMergeEngine.mergeBundles(merged, remote)
    assertEquals(40, mergedAgain.dailyFocusHistory.first { it.dateIso == "2026-12-10" }.focusMinutes)
    assertEquals(95, mergedAgain.dailyFocusHistory.sumOf { it.focusMinutes })
  }

  @Test
  fun lanSyncClient_liveLoopbackServerSocketRoundTrip_succeeds() = runTest {
    val masterKey = ByteArray(32) { (it + 7).toByte() }
    val sessionId = "loopback_sid_24b"
    val nowMs = System.currentTimeMillis()
    val serverSocket = ServerSocket(0, 1, InetAddress.getByAddress(byteArrayOf(127, 0, 0, 1)))
    val port = serverSocket.localPort
    val executor = Executors.newSingleThreadExecutor()

    val serverFuture = executor.submit<Unit> {
      serverSocket.use { srv ->
        srv.accept().use { client ->
          val reqEnvJson = LanSyncCrypto.readFramedUtf8(client.getInputStream())
          val clientPlain = LanSyncCrypto.decryptEnvelope(
            masterKey = masterKey,
            expectedSessionId = sessionId,
            expectedDirection = LanSyncCrypto.DIRECTION_CLIENT_TO_DESKTOP,
            envelopeJson = reqEnvJson,
            nowUtcMs = System.currentTimeMillis()
          ).getOrThrow()
          val incoming = json.decodeFromString<CompanionSyncBundle>(clientPlain)

          val desktopLocal = CompanionSyncBundle(
            exportedAtMs = nowMs,
            memoryBlocks = listOf(
              MemoryBlock(id = "desk_1", category = MemoryCategory.Identity, content = "Desktop user Sora", updatedAtMs = nowMs, isPinned = true)
            ),
            dailyFocusHistory = listOf(
              DailyFocusBucket(dateIso = "2026-12-11", focusMinutes = 30, sessions = 1)
            )
          )
          val (merged, _) = LanSyncMergeEngine.mergeBundles(desktopLocal, incoming)
          val replyEnv = LanSyncCrypto.encryptEnvelope(
            masterKey = masterKey,
            sessionId = sessionId,
            direction = LanSyncCrypto.DIRECTION_DESKTOP_TO_CLIENT,
            timestampMs = System.currentTimeMillis(),
            plaintextJson = json.encodeToString(merged)
          )
          LanSyncCrypto.writeFramedUtf8(client.getOutputStream(), LanSyncCrypto.encodeEnvelopeJson(replyEnv))
        }
      }
    }

    try {
      val uri = LanSyncPairingUri.build("127.0.0.1", port, sessionId, masterKey, nowMs + 60_000L)
      val androidLocal = CompanionSyncBundle(
        exportedAtMs = nowMs,
        memoryBlocks = listOf(
          MemoryBlock(id = "mob_1", category = MemoryCategory.Projects, content = "Android sync test", updatedAtMs = nowMs, isPinned = true)
        ),
        chatHistory = listOf(
          ChatMessage(id = "mob_c1", role = MessageRole.USER, text = "Hello Desktop!", timestampMs = nowMs)
        )
      )

      val client = LanSyncClient()
      val syncRes = client.syncWithDesktop(uri, androidLocal, nowMs).getOrThrow()
      assertEquals(2, syncRes.mergedBundle.memoryBlocks.size)
      assertTrue(syncRes.mergedBundle.memoryBlocks.any { it.id == "desk_1" })
      assertTrue(syncRes.mergedBundle.memoryBlocks.any { it.id == "mob_1" })
      assertEquals(30, syncRes.mergedBundle.dailyFocusHistory.first().focusMinutes)
      serverFuture.get()
    } finally {
      executor.shutdownNow()
    }
  }
}
