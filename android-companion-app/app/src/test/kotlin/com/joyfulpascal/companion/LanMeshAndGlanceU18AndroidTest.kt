package com.joyfulpascal.companion

import androidx.work.NetworkType
import com.joyfulpascal.companion.ai.QuickNoteItem
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.data.CrdtSyncMeta
import com.joyfulpascal.companion.data.CrdtTombstone
import com.joyfulpascal.companion.data.CreatorPackStoreManager
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.sync.LanMeshProtocol
import com.joyfulpascal.companion.sync.LanMeshSyncWorker
import com.joyfulpascal.companion.sync.LanPairedPeerStoreManager
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import com.joyfulpascal.companion.sync.PairedLanPeerRecord
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.widget.MiyukiQuickWidgetProvider
import com.joyfulpascal.companion.widget.WidgetCompanionSummary
import com.joyfulpascal.companion.widget.WidgetSummaryCache
import java.io.ByteArrayOutputStream
import java.io.File
import java.util.Base64
import java.util.zip.GZIPOutputStream
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.long
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Round 4 (#12 / U18) Android unit tests covering:
 * - Cross-platform golden vector byte-exact parity (v3 ephemeral session keys, chunk MACs, .spz, CRDT merge, PII scrubber)
 * - Encrypted paired peer storage, revocation key wipe, and RFC-1918 host filtering
 * - WorkManager Wi-Fi-only (UNMETERED) + battery-not-low constraints
 * - .spz validation & decompression-bomb defense + MiyukiBridgeScriptBuilder .spz URL allowlist
 * - Interactive Glance / Quick Widget action tokens, WearOS tile summary contract, and ViewModel/Settings locks
 */
class LanMeshAndGlanceU18AndroidTest {

  private fun locateRepoRoot(): File {
    var dir = File(System.getProperty("user.dir") ?: ".").canonicalFile
    repeat(6) {
      if (File(dir, "tests/golden/u18_lan_mesh_binary_vectors.json").isFile) return dir
      dir = dir.parentFile ?: return dir
    }
    throw IllegalStateException("Could not locate repo root containing u18_lan_mesh_binary_vectors.json")
  }

  @Test
  fun goldenVectors_v3SessionKeys_chunkMac_spz_crdtMerge_andPromptScrubber_matchByteForByte() {
    val vecFile = File(locateRepoRoot(), "tests/golden/u18_lan_mesh_binary_vectors.json")
    val root = Json.parseToJsonElement(vecFile.readText()).jsonObject

    // 1. v3 Ephemeral Session Keys & Handshake MACs
    val sk = root["v3SessionKeyVector"]!!.jsonObject
    val ltk = LanMeshProtocol.fromHex(sk["longTermKeyHex"]!!.jsonPrimitive.content)
    val peerId = sk["peerId"]!!.jsonPrimitive.content
    val cNonce = sk["clientNonceHex"]!!.jsonPrimitive.content
    val sNonce = sk["serverNonceHex"]!!.jsonPrimitive.content
    val cTs = sk["clientTimestampMs"]!!.jsonPrimitive.long
    val sTs = sk["serverTimestampMs"]!!.jsonPrimitive.long

    assertEquals(
      sk["expectedHelloMacHex"]!!.jsonPrimitive.content,
      LanMeshProtocol.computeHelloMacHex(ltk, peerId, cNonce, cTs)
    )
    assertEquals(
      sk["expectedAckMacHex"]!!.jsonPrimitive.content,
      LanMeshProtocol.computeAckMacHex(ltk, peerId, cNonce, sNonce, sTs)
    )

    val derived = LanMeshProtocol.deriveV3SessionKeys(ltk, peerId, cNonce, sNonce)
    assertEquals(sk["expectedSessionKeyHex"]!!.jsonPrimitive.content, LanMeshProtocol.toLowerHex(derived.sessionKey))
    assertEquals(sk["expectedEncKeyHex"]!!.jsonPrimitive.content, LanMeshProtocol.toLowerHex(derived.encKey))
    assertEquals(sk["expectedMacKeyHex"]!!.jsonPrimitive.content, LanMeshProtocol.toLowerHex(derived.macKey))

    // 2. Binary Chunk Auth MAC
    val cv = root["binaryChunkMacVector"]!!.jsonObject
    val payload = Base64.getDecoder().decode(cv["payloadB64"]!!.jsonPrimitive.content)
    val chunkMac = LanMeshProtocol.computeChunkMacHex(
      sessionMacKey32 = derived.macKey,
      peerId = cv["peerId"]!!.jsonPrimitive.content,
      assetKind = cv["assetKind"]!!.jsonPrimitive.content,
      assetId = cv["assetId"]!!.jsonPrimitive.content,
      fileName = cv["fileName"]!!.jsonPrimitive.content,
      assetSha256 = cv["assetSha256"]!!.jsonPrimitive.content,
      offset = cv["offset"]!!.jsonPrimitive.long,
      totalBytes = cv["totalBytes"]!!.jsonPrimitive.long,
      chunkIndex = cv["chunkIndex"]!!.jsonPrimitive.long.toInt(),
      chunkPayload = payload
    )
    assertEquals(cv["expectedChunkMacHex"]!!.jsonPrimitive.content, chunkMac)

    // 3. SPZ Golden Valid + Bad Magic + Over-Point-Cap + Decompression Bomb Rejection
    val spz = root["spzVectors"]!!.jsonObject
    val validSpz = Base64.getDecoder().decode(spz["validSpzV2Base64"]!!.jsonPrimitive.content)
    val validRes = CreatorPackStoreManager.validateSpzBytes(validSpz)
    assertTrue("Expected valid SPZ to pass: ${validRes.exceptionOrNull()}", validRes.isSuccess)
    assertEquals(1, validRes.getOrNull())

    val badMagic = Base64.getDecoder().decode(spz["invalidMagicSpzBase64"]!!.jsonPrimitive.content)
    assertTrue(CreatorPackStoreManager.validateSpzBytes(badMagic).isFailure)

    val overCap = Base64.getDecoder().decode(spz["overPointCapSpzBase64"]!!.jsonPrimitive.content)
    assertTrue(CreatorPackStoreManager.validateSpzBytes(overCap).isFailure)

    // Real 65 MB gzip bomb (tiny compressed zeros -> > 64 MB decompressed)
    val bombGz = ByteArrayOutputStream().use { bos ->
      GZIPOutputStream(bos).use { gz ->
        val zeros = ByteArray(1024 * 1024)
        repeat(65) { gz.write(zeros) }
      }
      bos.toByteArray()
    }
    assertTrue("65 MB SPZ gzip bomb MUST be rejected", CreatorPackStoreManager.validateSpzBytes(bombGz).isFailure)

    // 4. CRDT Merge Commutativity, Idempotency & Tombstone Propagation
    val cm = root["crdtMergeVector"]!!.jsonObject
    val localMeta = LanMeshProtocol.json.decodeFromString(CrdtSyncMeta.serializer(), cm["local"]!!.toString())
    val remoteMeta = LanMeshProtocol.json.decodeFromString(CrdtSyncMeta.serializer(), cm["remote"]!!.toString())
    val ab = LanSyncMergeEngine.mergeCrdtSyncMeta(localMeta, remoteMeta)!!
    val ba = LanSyncMergeEngine.mergeCrdtSyncMeta(remoteMeta, localMeta)!!
    assertEquals(cm["expectedHlcUtcMs"]!!.jsonPrimitive.long, ab.hlcUtcMs)
    assertEquals(ab, ba)
    assertEquals(ab, LanSyncMergeEngine.mergeCrdtSyncMeta(ab, ab))
    assertEquals(3, ab.domainWatermarks.size)
    assertEquals(2, ab.tombstones.size)

    // Verify tombstone deletes note cleanly, clears pinned, AND report excludes deleted note (M4)
    val localBundle = CompanionSyncBundle(
      quickNotes = listOf(QuickNoteItem(id = "note_1", title = "Draft", body = "Hi", createdAtMs = 1766800000000L, updatedAtMs = 1766800000500L, pinned = true, deleted = false))
    )
    val remoteBundle = CompanionSyncBundle(
      crdtSyncMeta = CrdtSyncMeta(
        peerId = "desktop_main",
        hlcUtcMs = 1766800002000L,
        tombstones = listOf(CrdtTombstone(domain = "quickNotes", itemId = "note_1", deletedAtMs = 1766800000900L))
      )
    )
    val (merged, mergedReport) = LanSyncMergeEngine.mergeBundles(localBundle, remoteBundle)
    val tombNote = merged.quickNotes.first { it.id == "note_1" }
    assertTrue(tombNote.deleted)
    assertFalse(tombNote.pinned)
    assertEquals(0, mergedReport.quickNotesCount)

    // M7: Verify miyuki-sync:// URI and base64url key tokens are scrubbed
    val scrubbedUri = WidgetSummaryCache.scrubSafeFlashcardPrompt("Study miyuki-sync://v2?host=192.168.1.5&key=abc_def-1234567890_ABCDEFGHIJKLMNOP now")
    assertFalse(scrubbedUri.contains("miyuki-sync://"))
    assertFalse(scrubbedUri.contains("abc_def-1234567890"))
    assertTrue(scrubbedUri.contains("Study"))

    // C2: Derived LTK is deterministic 32 bytes & distinct from raw v2 master key
    val derivedLtk = LanMeshProtocol.deriveLongTermPeerKey(ltk, "sid123456", "qr_sid123456")
    assertEquals(32, derivedLtk.size)
    assertNotEquals(LanMeshProtocol.toLowerHex(ltk), LanMeshProtocol.toLowerHex(derivedLtk))

    // 5. Widget PII Scrubber Vectors
    val scrubVecs = root["widgetPromptScrubberVectors"]!!.jsonArray
    for (v in scrubVecs) {
      val obj = v.jsonObject
      val scrubbed = WidgetSummaryCache.scrubSafeFlashcardPrompt(obj["raw"]!!.jsonPrimitive.content)
      for (bad in obj["mustNotContain"]!!.jsonArray) {
        assertFalse("Scrubbed prompt leaked '${bad.jsonPrimitive.content}': $scrubbed", scrubbed.contains(bad.jsonPrimitive.content))
      }
      for (keep in obj["mustContain"]!!.jsonArray) {
        assertTrue("Scrubbed prompt lost '${keep.jsonPrimitive.content}': $scrubbed", scrubbed.contains(keep.jsonPrimitive.content))
      }
    }
  }

  @Test
  fun pairedPeerStore_sanitizesHosts_wipesKeyOnRevoke_andExtractsQrMeshHints() {
    val storeMgr = LanPairedPeerStoreManager(prefs = null, cryptoManager = CryptoManager(null), repoLock = Any())
    val keyB64 = Base64.getEncoder().encodeToString(ByteArray(32) { (it + 7).toByte() })

    val enrolled = storeMgr.enrollPeer(
      PairedLanPeerRecord(
        peerId = "desktop_rtx4070ti",
        deviceName = "Workstation PC",
        longTermKeyB64 = keyB64,
        lastKnownHost = "8.8.8.8", // non-RFC1918 MUST be stripped!
        lastKnownPort = 45100,
        pairedAtUtcMs = 1766800000000L
      ),
      autoMesh = true
    )
    assertEquals(1, enrolled.peers.size)
    assertEquals("", enrolled.peers[0].lastKnownHost)
    assertTrue(enrolled.autoMeshEnabled)

    val revoked = storeMgr.revokePeer("desktop_rtx4070ti")
    assertTrue(revoked.peers[0].revoked)
    assertNotEquals(keyB64, revoked.peers[0].longTermKeyB64)

    // QR mesh hints extraction
    val qr = "miyuki-sync://v2?host=192.168.1.42&port=45123&sid=abcdef123456&key=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&exp=9999999999999&mesh=1&pid=desktop_123456&mport=45124"
    val hints = LanMeshProtocol.extractMeshHintsFromQrUri(qr)
    assertNotNull(hints)
    assertEquals("desktop_123456", hints!!.peerId)
    assertEquals(45124, hints.meshPort)
  }

  @Test
  fun workManagerConstraints_widgetActions_spzBridgeAllowlist_andArchitectureLocks() {
    // 1. WorkManager Wi-Fi-only + battery-not-low constraints
    val constraints = LanMeshSyncWorker.buildWifiOnlyConstraints()
    assertEquals(NetworkType.UNMETERED, constraints.requiredNetworkType)
    assertTrue(constraints.requiresBatteryNotLow())

    // 2. Interactive Glance + Quick Widget action tokens & WearOS tile contract
    for (valid in listOf("chat", "voice", "soundscape", "photo_diary", "pomodoro_toggle", "study_flashcard", "lan_sync_now")) {
      assertEquals(valid, MiyukiQuickWidgetProvider.sanitizeWidgetAction(valid))
    }
    assertNull(MiyukiQuickWidgetProvider.sanitizeWidgetAction("../admin"))
    assertNull(MiyukiQuickWidgetProvider.sanitizeWidgetAction("delete_all"))

    val tileJson = WidgetSummaryCache.toWearTileSummaryJson(
      WidgetCompanionSummary(companionName = "Miyuki", mood = "Joyful", focusMinutes = 50, dueCardCount = 3, lanMeshStatus = "Mesh (1)")
    )
    assertTrue(tileJson.contains("\"dueCardCount\":3"))
    assertTrue(tileJson.contains("\"lanMeshStatus\":\"Mesh (1)\""))

    // 3. Bridge .spz allowlist preserves traversal/foreign-origin defenses
    assertTrue(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("https://appassets.androidplatform.net/custom-splats/cozy_room.spz"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("https://appassets.androidplatform.net/custom-splats/../evil.spz"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("https://evil.example/room.spz"))

    // 4. Hard Architecture Locks: MainScreenViewModel < 1,350 & CompanionSettings == 24 fields
    val vmFile = File(locateRepoRoot(), "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
    val vmLines = vmFile.readLines().size
    assertTrue("MainScreenViewModel.kt ($vmLines lines) must stay < 1350!", vmLines < 1350)
    assertEquals(24, CompanionSettings::class.java.declaredFields.count { !it.isSynthetic && !java.lang.reflect.Modifier.isStatic(it.modifiers) })
  }
}
