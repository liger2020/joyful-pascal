package com.joyfulpascal.companion.sync

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.CompanionBondState
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DailyFocusBucket
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.DesktopFocusBridge
import com.joyfulpascal.companion.data.ImportedVrmaDance
import com.joyfulpascal.companion.data.MediaImportStore
import com.joyfulpascal.companion.data.MemoryBlock
import com.joyfulpascal.companion.data.MemoryCategory
import com.joyfulpascal.companion.data.MessageRole
import java.io.File
import java.net.InetAddress
import java.net.ServerSocket
import java.nio.file.Files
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
      "fLFoeAbPJuDTVVUSwJOIz2rfgYWuIeyyXM91a4A9Hjo=",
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

    // Nonce tamper rejection (HMAC covers nonce)
    val tamperedNonce = envJson.replace(nonce, "nonce_tampered_999")
    val nonceRes = LanSyncCrypto.decryptEnvelope(
      masterKey, sessionId, LanSyncCrypto.DIRECTION_CLIENT_TO_DESKTOP, tamperedNonce, timestampMs
    )
    assertTrue("Modifying envelope.nonce must fail HMAC verification", nonceRes.isFailure)
    assertTrue(
      "Failure must come from MAC verification",
      nonceRes.exceptionOrNull()?.message?.contains("MAC") == true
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

  @Test
  fun mergeBundles_enforcesDateIsoRegexAndCapsMemoryContentTo500Chars() {
    val longText = "A".repeat(650)
    val local = CompanionSyncBundle(
      exportedAtMs = 1000L,
      memoryBlocks = listOf(
        MemoryBlock(id = "m_long", category = MemoryCategory.Preferences, content = "  $longText  ", updatedAtMs = 500L)
      ),
      dailyFocusHistory = listOf(
        DailyFocusBucket(dateIso = "2026-12-12", focusMinutes = 25, sessions = 1),
        DailyFocusBucket(dateIso = "not-a-date", focusMinutes = 99, sessions = 4),
        DailyFocusBucket(dateIso = "2026/12/13", focusMinutes = 15, sessions = 1)
      )
    )
    val remote = CompanionSyncBundle(
      exportedAtMs = 2000L,
      pinnedMemories = listOf("B".repeat(700)),
      dailyFocusHistory = listOf(
        DailyFocusBucket(dateIso = "2026-12-13", focusMinutes = 40, sessions = 2),
        DailyFocusBucket(dateIso = "2026-1-3", focusMinutes = 10, sessions = 1)
      )
    )

    val (merged, _) = LanSyncMergeEngine.mergeBundles(local, remote)
    assertEquals(500, merged.memoryBlocks.first { it.id == "m_long" }.content.length)
    assertTrue(merged.memoryBlocks.all { it.content.length <= 500 })
    assertTrue(merged.pinnedMemories.all { it.length <= 500 })
    assertEquals(listOf("2026-12-12", "2026-12-13"), merged.dailyFocusHistory.map { it.dateIso })
  }

  @Test
  fun settingsStoreAndDataRepository_normalizeSchemaAndPreserveConcurrentWritesDuringLanSync() = runTest {
    val tempDir = Files.createTempDirectory("miyuki_sync_catchup_").toFile()
    val prefs = InMemoryTestSharedPreferences()
    val app = object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }

    try {
      val repo = DataRepository(app, CryptoManager(context = null))

      // 1. SettingsStore DTO v2 normalization on save/load
      val unnormalized = CompanionSettings(
        characterName = "   ",
        systemPrompt = "S".repeat(4500),
        environmentPreset = "sunset-warmth",
        interactionLiveliness = "EXPRESSIVE",
        avatarRenderStyle = "Semi-Realistic PBR"
      )
      repo.saveSettings(unnormalized)
      val loaded = repo.loadSettings()
      assertEquals("Miyuki", loaded.characterName)
      assertEquals(4000, loaded.systemPrompt.length)
      assertEquals("Sunset Warmth", loaded.environmentPreset)
      assertEquals("expressive", loaded.interactionLiveliness)
      assertEquals("SemiRealisticPBR", loaded.avatarRenderStyle)

      repo.saveSettings(
        loaded.copy(
          characterName = "N".repeat(90),
          environmentPreset = "bogus_env",
          interactionLiveliness = "invalid",
          avatarRenderStyle = "bogus_style"
        )
      )
      val loaded2 = repo.loadSettings()
      assertEquals(64, loaded2.characterName.length)
      assertEquals("Studio Dark", loaded2.environmentPreset)
      assertEquals("natural", loaded2.interactionLiveliness)
      assertEquals("Auto", loaded2.avatarRenderStyle)

      // DailyFocusBucket dateIso normalization
      repo.saveDailyFocusHistory(
        listOf(
          DailyFocusBucket(dateIso = "2026-12-12", focusMinutes = 30, sessions = 1),
          DailyFocusBucket(dateIso = "invalid-date", focusMinutes = 50, sessions = 2),
          DailyFocusBucket(dateIso = "2026-12-13", focusMinutes = 45, sessions = 2)
        )
      )
      assertEquals(listOf("2026-12-12", "2026-12-13"), repo.loadDailyFocusHistory().map { it.dateIso })

      // 2. Trimmed removePinnedMemory
      repo.addPinnedMemory("User drinks sencha")
      val afterRemove = repo.removePinnedMemory("  User drinks sencha  ")
      assertFalse(afterRemove.contains("User drinks sencha"))
      assertTrue(repo.loadMemoryBlocks().none { it.content == "User drinks sencha" })

      // 3. TOCTOU catch-up: concurrent local write between exportSyncBundle() and applyMergedSyncBundleWithLocalCatchup()
      val preSyncExport = repo.exportSyncBundle(nowMs = 10_000L)
      val desktopMerged = CompanionSyncBundle(
        schemaVersion = 2,
        exportedAtMs = 15_000L,
        memoryBlocks = listOf(
          MemoryBlock(id = "desk_block", category = MemoryCategory.Identity, content = "From Desktop", updatedAtMs = 15_000L, isPinned = true)
        ),
        pinnedMemories = listOf("From Desktop"),
        chatHistory = listOf(
          ChatMessage(id = "desk_msg", role = MessageRole.ASSISTANT, text = "Synced from Desktop", timestampMs = 14_000L)
        )
      )

      // Simulate concurrent local writes during TCP I/O (pinned + unpinned block + focus bucket)
      repo.addPinnedMemory("Concurrent local fact during sync")
      val existingBlocks = repo.loadMemoryBlocks()
      repo.saveMemoryBlocks(
        existingBlocks + MemoryBlock(
          id = "local_concurrent_block",
          category = MemoryCategory.Projects,
          content = "Concurrent unpinned project note",
          updatedAtMs = 16_000L,
          isPinned = false
        )
      )
      repo.saveDailyFocusHistory(
        repo.loadDailyFocusHistory() + DailyFocusBucket(dateIso = "2026-12-14", focusMinutes = 20, sessions = 1)
      )

      val finalMerged = repo.applyMergedSyncBundleWithLocalCatchup(
        merged = desktopMerged,
        exportedLocalBundle = preSyncExport
      )
      assertTrue(finalMerged.memoryBlocks.any { it.content == "From Desktop" })
      assertTrue(finalMerged.memoryBlocks.any { it.content == "Concurrent local fact during sync" })
      assertTrue(finalMerged.memoryBlocks.any { it.id == "local_concurrent_block" && !it.isPinned })
      assertTrue(finalMerged.dailyFocusHistory.any { it.dateIso == "2026-12-14" && it.focusMinutes == 20 })
      assertTrue(repo.loadPinnedMemories().contains("Concurrent local fact during sync"))
      assertTrue(repo.loadPinnedMemories().contains("From Desktop"))
      assertTrue(repo.loadMemoryBlocks().any { it.id == "local_concurrent_block" })

      // 3b. Encrypted bond persistence & concurrent local catchup (XP never lost)
      val initialBond = CompanionBondState(
        mood = "Cozy",
        energy01 = 0.75f,
        trustXp = 120,
        bondLevel = 2,
        dailyStreakDays = 2,
        stateUpdatedUtcMs = 2000L,
        unlockedRewardIds = listOf("reward_bond_starlight_lantern")
      )
      repo.saveCompanionBondState(initialBond)
      val bondExport = repo.exportSyncBundle(nowMs = 2100L)
      assertEquals(120, bondExport.companionBondState?.trustXp)

      // Concurrent local XP gain while sync is in flight
      repo.saveCompanionBondState(initialBond.copy(trustXp = 410, bondLevel = 4, stateUpdatedUtcMs = 2200L))
      val remoteMerged = bondExport.copy(
        companionBondState = initialBond.copy(
          mood = "Playful",
          trustXp = 200,
          bondLevel = 2,
          dailyStreakDays = 5,
          stateUpdatedUtcMs = 2500L,
          unlockedRewardIds = listOf("reward_bond_heart_bow_gesture", "reward_bond_starlight_lantern")
        )
      )
      val bondAfterCatchup = repo.applyMergedSyncBundleWithLocalCatchup(remoteMerged, bondExport).companionBondState
      assertEquals(410, bondAfterCatchup?.trustXp)
      assertEquals(4, bondAfterCatchup?.bondLevel)
      assertEquals(5, bondAfterCatchup?.dailyStreakDays)
      assertEquals("Playful", bondAfterCatchup?.mood)
      assertEquals(410, repo.loadCompanionBondState().trustXp)

      // 4. Evicted .vrma dance files deleted on disk when exceeding 24 dances
      val store = MediaImportStore(app, prefs, json, CryptoManager(context = null), Any())
      val dancesDir = store.customDancesDirectory()
      val dances = (1..26).map { idx ->
        val fileName = "dance_${idx}.vrma"
        File(dancesDir, fileName).writeBytes(byteArrayOf(1, 2, 3, 4))
        ImportedVrmaDance(
          id = "id_$idx",
          displayName = "Dance $idx",
          fileName = fileName,
          fileBytes = 4L,
          importedAtMs = (1000L + idx)
        )
      }
      store.saveImportedVrmaDancesLocked(dances)
      assertEquals(24, store.loadImportedVrmaDances().size)
      assertFalse("Evicted dance_25.vrma must be deleted from disk", File(dancesDir, "dance_25.vrma").exists())
      assertFalse("Evicted dance_26.vrma must be deleted from disk", File(dancesDir, "dance_26.vrma").exists())
      assertTrue("Retained dance_1.vrma must remain on disk", File(dancesDir, "dance_1.vrma").exists())
    } finally {
      tempDir.deleteRecursively()
    }
  }

  private class InMemoryTestSharedPreferences : SharedPreferences {
    private val data = mutableMapOf<String, Any?>()
    override fun getAll(): MutableMap<String, *> = data.toMutableMap()
    override fun getString(key: String?, defValue: String?): String? = data[key] as? String ?: defValue
    @Suppress("UNCHECKED_CAST")
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? =
      (data[key] as? MutableSet<String>) ?: defValues
    override fun getInt(key: String?, defValue: Int): Int = data[key] as? Int ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = data[key] as? Long ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = data[key] as? Float ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = data[key] as? Boolean ?: defValue
    override fun contains(key: String?): Boolean = data.containsKey(key)
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) {}
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) {}
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      private val pending = mutableMapOf<String, Any?>()
      private val removals = mutableSetOf<String>()
      private var clearAll = false
      override fun putString(key: String?, value: String?): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putStringSet(key: String?, values: MutableSet<String>?): SharedPreferences.Editor = apply { if (key != null) pending[key] = values }
      override fun putInt(key: String?, value: Int): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putLong(key: String?, value: Long): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putFloat(key: String?, value: Float): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putBoolean(key: String?, value: Boolean): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun remove(key: String?): SharedPreferences.Editor = apply { if (key != null) removals.add(key) }
      override fun clear(): SharedPreferences.Editor = apply { clearAll = true }
      override fun commit(): Boolean { apply(); return true }
      override fun apply() {
        if (clearAll) data.clear()
        removals.forEach { data.remove(it) }
        data.putAll(pending)
      }
    }
  }
}
