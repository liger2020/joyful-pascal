package com.joyfulpascal.companion.ai

import android.app.Application
import android.content.Context
import android.content.Intent
import android.content.SharedPreferences
import android.net.Uri
import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.ViewModelStore
import com.joyfulpascal.companion.MainActivity
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.data.CreatorPackStoreManager
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.GroupDanceConfig
import com.joyfulpascal.companion.data.ModPackSummary
import com.joyfulpascal.companion.data.RosterStore
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import com.joyfulpascal.companion.ui.components.ArLightEstimateMath
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.ui.main.MainScreenViewModel
import com.joyfulpascal.companion.voice.MiyukiSingingController
import com.joyfulpascal.companion.voice.SingingPcmSynthesizer
import com.joyfulpascal.companion.widget.MiyukiWidgetActions
import com.joyfulpascal.companion.widget.WidgetCompanionSummary
import com.joyfulpascal.companion.widget.WidgetSummaryCache
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.file.Files
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream
import kotlin.math.abs
import kotlin.math.ln
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class Release30DAndroidTest {

  private val testDispatcher = UnconfinedTestDispatcher()
  private lateinit var tempDir: File

  @Before
  fun setUp() {
    Dispatchers.setMain(testDispatcher)
    tempDir = Files.createTempDirectory("miyuki_r30d_test_").toFile()
  }

  @After
  fun tearDown() {
    Dispatchers.resetMain()
    tempDir.deleteRecursively()
  }

  private fun createTestApp(): Pair<Application, Map<String, InMemorySharedPreferences>> {
    val prefsByName = LinkedHashMap<String, InMemorySharedPreferences>()
    val app = object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences {
        return prefsByName.getOrPut(name ?: "default") { InMemorySharedPreferences() }
      }
    }
    return app to prefsByName
  }

  private fun createManagedViewModel(
    app: Application,
    repo: DataRepository
  ): Pair<MainScreenViewModel, ViewModelStore> {
    val store = ViewModelStore()
    val factory = object : ViewModelProvider.Factory {
      @Suppress("UNCHECKED_CAST")
      override fun <T : ViewModel> create(modelClass: Class<T>): T = MainScreenViewModel(app, repo, ioDispatcher = testDispatcher) as T
    }
    val vm = ViewModelProvider(store, factory)[MainScreenViewModel::class.java]
    return vm to store
  }

  private fun awaitCondition(timeoutMs: Long = 2_000L, predicate: () -> Boolean) {
    val deadline = System.currentTimeMillis() + timeoutMs
    while (!predicate() && System.currentTimeMillis() < deadline) {
      Thread.sleep(10L)
    }
  }

  private fun buildSyntheticSplatBytes(count: Int = 8): ByteArray {
    val buf = ByteBuffer.allocate(count * 32).order(ByteOrder.LITTLE_ENDIAN)
    for (i in 0 until count) {
      buf.putFloat(-1.0f + i * 0.25f)
      buf.putFloat(0.5f)
      buf.putFloat(-2.0f)
      buf.putFloat(0.08f)
      buf.putFloat(0.08f)
      buf.putFloat(0.08f)
      buf.put(220.toByte())
      buf.put(160.toByte())
      buf.put(90.toByte())
      buf.put(230.toByte())
      buf.put(255.toByte())
      buf.put(128.toByte())
      buf.put(128.toByte())
      buf.put(128.toByte())
    }
    return buf.array()
  }

  private fun buildSyntheticBinaryPlyBytes(): ByteArray {
    val header = (
      "ply\n" +
        "format binary_little_endian 1.0\n" +
        "element vertex 1\n" +
        "property float x\n" +
        "property float y\n" +
        "property float z\n" +
        "end_header\n"
      ).toByteArray(Charsets.US_ASCII)
    val body = ByteBuffer.allocate(12).order(ByteOrder.LITTLE_ENDIAN)
      .putFloat(0f).putFloat(1f).putFloat(-2f).array()
    return header + body
  }

  private fun buildZipBytes(entries: List<Pair<String, ByteArray>>): ByteArray {
    val baos = ByteArrayOutputStream()
    ZipOutputStream(baos).use { zos ->
      for ((name, data) in entries) {
        zos.putNextEntry(ZipEntry(name))
        zos.write(data)
        zos.closeEntry()
      }
    }
    return baos.toByteArray()
  }

  // =========================================================================
  // 1. AR DESK LIGHT ESTIMATION MATH & PENDING-SCRIPTS NON-FLOODING
  // =========================================================================

  @Test
  fun arLightEstimateMath_invertsColorGains_normalizesLux_andFallsBackFromEv() {
    // Logarithmic lux normalization ln(1 + lux) / ln(2001)
    assertEquals(0.0f, ArLightEstimateMath.normalizeLux(0f), 1e-5f)
    assertEquals(1.0f, ArLightEstimateMath.normalizeLux(2000f), 1e-5f)
    assertEquals(1.0f, ArLightEstimateMath.normalizeLux(10000f), 1e-5f)
    assertEquals((ln(101.0) / ln(2001.0)).toFloat(), ArLightEstimateMath.normalizeLux(100f), 1e-4f)
    assertEquals(0.5f, ArLightEstimateMath.normalizeLux(Float.NaN), 1e-5f)
    assertEquals(0.5f, ArLightEstimateMath.normalizeLux(-5f), 1e-5f)

    // Warm indoor lamp -> Camera2 AWB boosts blue (high bGain, low rGain) -> inverted tint must have R > B
    val warm = ArLightEstimateMath.computeInvertedColorTint(1.1f, 1.0f, 1.0f, 2.2f)
    assertTrue("Warm scene must yield R > B (got $warm)", warm.first > warm.third)
    assertTrue(warm.first in 0.75f..1.25f && warm.second in 0.75f..1.25f && warm.third in 0.75f..1.25f)

    // Cool daylight shade -> Camera2 AWB boosts red (high rGain, low bGain) -> inverted tint must have B > R
    val cool = ArLightEstimateMath.computeInvertedColorTint(2.3f, 1.0f, 1.0f, 1.05f)
    assertTrue("Cool scene must yield B > R (got $cool)", cool.third > cool.first)
    assertTrue(cool.first in 0.75f..1.25f && cool.second in 0.75f..1.25f && cool.third in 0.75f..1.25f)

    // Null / invalid gains -> neutral (1, 1, 1) fallback
    assertEquals(Triple(1f, 1f, 1f), ArLightEstimateMath.computeInvertedColorTint(null, 1f, 1f, 1f))
    assertEquals(Triple(1f, 1f, 1f), ArLightEstimateMath.computeInvertedColorTint(0f, 1f, 1f, 1f))
    assertEquals(Triple(1f, 1f, 1f), ArLightEstimateMath.computeInvertedColorTint(Float.NaN, 1f, 1f, 1f))

    // Inverse EV lux fallback: bright exposure (1/1000s @ ISO 100) >> dim exposure (1/20s @ ISO 1600)
    val brightLux = ArLightEstimateMath.estimateLuxFromExposure(1_000_000L, 100)
    val dimLux = ArLightEstimateMath.estimateLuxFromExposure(50_000_000L, 1600)
    assertNotNull(brightLux)
    assertNotNull(dimLux)
    assertTrue("Bright EV lux ($brightLux) must far exceed dim EV lux ($dimLux)", brightLux!! > dimLux!! * 20f)
    assertNull(ArLightEstimateMath.estimateLuxFromExposure(null, 100))
    assertNull(ArLightEstimateMath.estimateLuxFromExposure(0L, 100))

    // VrmViewportController.setArLightEstimate MUST drop/coalesce when !isPageLoaded so pendingScripts NEVER floods
    val controller = VrmViewportController()
    repeat(50) {
      controller.setArLightEstimate(0.7f, 1.1f, 1.0f, 0.9f)
    }
    assertEquals("pendingScripts must remain empty when page is not loaded", 0, controller.pendingScripts.size)

    // Script builder clamps and rejects NaN
    val script = MiyukiBridgeScriptBuilder.buildSetArLightEstimate(Float.NaN, 5.0f, -1.0f, 1.05f)
    assertFalse(script.contains("NaN"))
    assertEquals(
      "window.CompanionBridge && window.CompanionBridge.setArLightEstimate(0.5, 1.25, 0.75, 1.05);",
      script
    )
  }

  // =========================================================================
  // 2. FORMANT SINGING SYNTHESIZER & CONTROLLER
  // =========================================================================

  @Test
  fun miyukiSingingSynthesizer_generatesBoundedPcmAndVisemesForBothSongs() = runTest {
    assertEquals(2, SingingPcmSynthesizer.SONGS.size)
    for (song in SingingPcmSynthesizer.SONGS) {
      val pcm = SingingPcmSynthesizer.synthesizeSongPcm16(song, SingingPcmSynthesizer.SAMPLE_RATE)
      assertTrue("Song ${song.title} must synthesize > 1s of PCM16", pcm.size > SingingPcmSynthesizer.SAMPLE_RATE)
      val peak = pcm.maxOf { abs(it.toInt()) }
      assertTrue("Song ${song.title} must produce audible non-silent PCM (peak=$peak)", peak > 1500)
      assertTrue("Song ${song.title} must avoid harsh clipping", peak <= 32767)

      val (viseme, lyric) = SingingPcmSynthesizer.resolveActiveVisemeAndLyric(song, 0.2f)
      assertNotNull("Active viseme expected during first note", viseme)
      assertTrue(viseme in setOf("aa", "ih", "ou", "ee", "oh"))
      assertTrue("Active lyric expected during song", lyric.isNotBlank())
    }

    // Controller ducks soundscape on start and restores on stop
    val duckEvents = mutableListOf<Boolean>()
    val visemeEvents = mutableListOf<String?>()
    val controller = MiyukiSingingController(
      scope = backgroundScope,
      onVisemeChanged = { v, _ -> visemeEvents.add(v) },
      onDuckSoundscape = { duckEvents.add(it) },
      workerDispatcher = testDispatcher,
      mainDispatcher = testDispatcher
    )
    controller.startSinging(SingingPcmSynthesizer.SONG_MOONLIT_LULLABY)
    assertTrue(controller.uiState.value.isSinging)
    assertEquals("Moonlit Lullaby", controller.uiState.value.activeSongTitle)
    assertTrue("Starting singing must duck soundscape", duckEvents.firstOrNull() == true)
    assertTrue("Singing controller must emit vowel visemes", visemeEvents.any { it != null })

    // Advance 650ms inside Moonlit Lullaby's first 0.70s 'oh' note and verify keep-alive refreshes (<0.35s)
    advanceTimeBy(650L)
    val ohEmissions = visemeEvents.count { it == "oh" }
    assertTrue("Sustained 'oh' note must keep-alive viseme >= 3 times in 650ms (got $ohEmissions)", ohEmissions >= 3)

    controller.stopSinging()
    assertFalse(controller.uiState.value.isSinging)
    assertEquals("Stopping singing must release soundscape ducking", false, duckEvents.lastOrNull())
    controller.shutdown()
  }

  // =========================================================================
  // 3. SANDBOXED CREATOR MOD PACK STORE, MERGE & TOCTOU CATCH-UP
  // =========================================================================

  @Test
  fun creatorPackStoreManager_rejectsZipSlipDisallowedExtensionsAndOversizedEntries() {
    val (app, _) = createTestApp()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val manager = repo.creatorPackStoreManager

    // Zip-slip traversal rejected
    val zipSlip = buildZipBytes(listOf("../evil.json" to """{"packId":"evil"}""".toByteArray()))
    val slipRes = manager.importArchiveStream(ByteArrayInputStream(zipSlip), "slip.miyukipack")
    assertTrue("Zip-slip must fail", slipRes.isFailure)
    assertFalse(File(tempDir, "evil.json").exists())

    // Absolute path rejected
    val absZip = buildZipBytes(listOf("/etc/passwd.json" to "{}".toByteArray()))
    assertTrue("Absolute archive entry must fail", manager.importArchiveStream(ByteArrayInputStream(absZip), "abs.zip").isFailure)

    // Disallowed executable/script extensions rejected
    for (badName in listOf("payload.exe", "inject.dex", "hook.js", "run.sh", "page.html")) {
      val badZip = buildZipBytes(listOf(badName to "bad".toByteArray()))
      assertTrue("Extension $badName must be rejected", manager.importArchiveStream(ByteArrayInputStream(badZip), "bad.zip").isFailure)
    }

    // Over 256 entries rejected
    val tooManyEntries = (1..260).map { i -> "note_$i.lrc" to "[00:00.00]Line $i".toByteArray() }
    val bombZip = buildZipBytes(tooManyEntries)
    assertTrue("Archive with >256 entries must fail", manager.importArchiveStream(ByteArrayInputStream(bombZip), "bomb.zip").isFailure)

    // Valid .miyukipack archive with pack.json + .splat room installs cleanly and stages isolated custom_splats file
    val manifestJson = """
      {
        "packId": "lantern_room_v1",
        "name": "Cozy Lantern Alcove",
        "author": "Miyuki Studio",
        "version": "1.0.0",
        "kind": "SplatRoom",
        "voicePresetId": "lantern_voice_en",
        "splatRoomFile": "alcove.splat"
      }
    """.trimIndent().toByteArray(Charsets.UTF_8)
    val validZip = buildZipBytes(
      listOf(
        "pack.json" to manifestJson,
        "alcove.splat" to buildSyntheticSplatBytes(8)
      )
    )
    val okRes = manager.importArchiveStream(ByteArrayInputStream(validZip), "lantern_room_v1.miyukipack", nowMs = 50_000L)
    assertTrue("Valid creator pack must succeed: ${okRes.exceptionOrNull()}", okRes.isSuccess)
    val installed = okRes.getOrThrow()
    assertEquals("lantern_room_v1", installed.packId)
    assertEquals("SplatRoom", installed.kind)
    assertEquals("lantern_voice_en", installed.voicePresetId)
    assertEquals(2, installed.entryCount)
    assertEquals(64, installed.contentHash.length)

    val splatUrl = manager.resolvePackSplatUrl("lantern_room_v1")
    assertNotNull("Bundled .splat must be staged into isolated custom_splats", splatUrl)
    assertTrue(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl(splatUrl))

    // Standalone pack.json manifest import
    val standaloneRes = manager.importStandaloneManifestStream(
      ByteArrayInputStream("""{"packId":"solo_voice","name":"Solo Voice","kind":"VoicePack","voicePresetId":"solo_v1"}""".toByteArray()),
      "pack.json",
      nowMs = 60_000L
    )
    assertTrue(standaloneRes.isSuccess)
    assertEquals(2, repo.loadModPackStore().packs.size)

    // Custom .splat and binary .ply validation
    val goodPlyRes = manager.importCustomSplatStream(ByteArrayInputStream(buildSyntheticBinaryPlyBytes()), "room.ply")
    assertTrue("Valid binary LE .ply must succeed", goodPlyRes.isSuccess)
    val badSplatRes = manager.importCustomSplatStream(ByteArrayInputStream(ByteArray(31)), "broken.splat")
    assertTrue("Non-32-byte-aligned .splat must fail", badSplatRes.isFailure)
    val asciiPlyRes = manager.importCustomSplatStream(ByteArrayInputStream("ply\nformat ascii 1.0\nend_header\n".toByteArray()), "ascii.ply")
    assertTrue("ASCII .ply must fail", asciiPlyRes.isFailure)

    // Remove pack cleans disk directory and staged splat
    val afterRemove = repo.removeCreatorPack("lantern_room_v1")
    assertTrue(afterRemove.packs.none { it.packId == "lantern_room_v1" })
    assertNull(manager.resolvePackSplatUrl("lantern_room_v1"))

    // Prefix collision isolation: packId "miyuki" must NOT collide with or delete "miyuki_v2"'s splat!
    val zipA = buildZipBytes(
      listOf(
        "pack.json" to """{"packId":"miyuki","name":"Miyuki Room","kind":"SplatRoom","splatRoomFile":"rooms/sub.splat"}""".toByteArray(),
        "rooms/sub.splat" to buildSyntheticSplatBytes(4)
      )
    )
    val zipB = buildZipBytes(
      listOf(
        "pack.json" to """{"packId":"miyuki_v2","name":"Miyuki Room V2","kind":"SplatRoom"}""".toByteArray(),
        "v2.splat" to buildSyntheticSplatBytes(6)
      )
    )
    assertTrue("Subdirectory splatRoomFile must install", manager.importArchiveStream(ByteArrayInputStream(zipA), "a.miyukipack", nowMs = 70_000L).isSuccess)
    assertTrue(manager.importArchiveStream(ByteArrayInputStream(zipB), "b.miyukipack", nowMs = 71_000L).isSuccess)
    assertEquals("${MiyukiBridgeScriptBuilder.CUSTOM_SPLAT_URL_PREFIX}miyuki_room.splat", manager.resolvePackSplatUrl("miyuki"))
    assertEquals("${MiyukiBridgeScriptBuilder.CUSTOM_SPLAT_URL_PREFIX}miyuki_v2_room.splat", manager.resolvePackSplatUrl("miyuki_v2"))

    // Removing "miyuki" must leave "miyuki_v2_room.splat" AND activeSplatFileName intact
    val afterRemoveA = repo.removeCreatorPack("miyuki")
    assertNull(manager.resolvePackSplatUrl("miyuki"))
    assertEquals("${MiyukiBridgeScriptBuilder.CUSTOM_SPLAT_URL_PREFIX}miyuki_v2_room.splat", manager.resolvePackSplatUrl("miyuki_v2"))
    assertEquals("miyuki_v2_room.splat", afterRemoveA.activeSplatFileName)

    // Duplicate zip entries, malformed pack.json, and explicit traversal packId are rejected
    val dupZip = buildZipBytes(listOf("pack.json" to "{}".toByteArray(), "PACK.JSON" to "{}".toByteArray()))
    assertTrue("Duplicate entry must fail", manager.importArchiveStream(ByteArrayInputStream(dupZip), "dup.zip").isFailure)

    val corruptManifestZip = buildZipBytes(listOf("pack.json" to "{not valid json".toByteArray()))
    assertTrue("Malformed pack.json in archive must fail", manager.importArchiveStream(ByteArrayInputStream(corruptManifestZip), "bad_json.zip").isFailure)

    val badPackIdZip = buildZipBytes(listOf("pack.json" to """{"packId":"../escape","name":"Evil"}""".toByteArray()))
    assertTrue("Explicit traversal packId in archive must fail", manager.importArchiveStream(ByteArrayInputStream(badPackIdZip), "bad_id.zip").isFailure)
    assertTrue(
      "Explicit traversal packId in standalone manifest must fail",
      manager.importStandaloneManifestStream(ByteArrayInputStream("""{"packId":"../escape","name":"Evil"}""".toByteArray())).isFailure
    )
  }

  @Test
  fun applyCreatorPack_persistsActiveSplatAcrossUnrelatedRemoval_andEvictionCleansSplats() {
    val (app, _) = createTestApp()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val manager = repo.creatorPackStoreManager

    val packA = manager.importArchiveStream(
      ByteArrayInputStream(
        buildZipBytes(
          listOf(
            "pack.json" to """{"packId":"pack_a","name":"Pack A","kind":"SplatRoom"}""".toByteArray(),
            "a.splat" to buildSyntheticSplatBytes(4)
          )
        )
      ),
      "a.miyukipack",
      nowMs = 10_000L
    ).getOrThrow()
    manager.importArchiveStream(
      ByteArrayInputStream(
        buildZipBytes(
          listOf(
            "pack.json" to """{"packId":"pack_b","name":"Pack B","kind":"SplatRoom"}""".toByteArray(),
            "b.splat" to buildSyntheticSplatBytes(6)
          )
        )
      ),
      "b.miyukipack",
      nowMs = 20_000L
    ).getOrThrow()
    assertEquals("pack_b_room.splat", repo.loadModPackStore().activeSplatFileName)

    val (vm, store) = createManagedViewModel(app, repo)
    try {
      vm.applyCreatorPack(packA)
      awaitCondition { repo.loadModPackStore().activeSplatFileName == "pack_a_room.splat" }
      assertEquals("pack_a_room.splat", repo.loadModPackStore().activeSplatFileName)

      // Deleting pack_b must NOT wipe pack_a as active splat
      vm.removeCreatorPack("pack_b")
      awaitCondition { repo.loadModPackStore().packs.none { it.packId == "pack_b" } }
      assertEquals("pack_a_room.splat", repo.loadModPackStore().activeSplatFileName)
      assertNotNull(manager.resolvePackSplatUrl("pack_a"))
    } finally {
      store.clear()
    }

    // Eviction beyond 32 packs deletes evicted pack's splat file from custom_splats/
    for (i in 1..33) {
      val z = buildZipBytes(
        listOf(
          "pack.json" to """{"packId":"evict_$i","name":"Pack $i","kind":"SplatRoom"}""".toByteArray(),
          "r.splat" to buildSyntheticSplatBytes(2)
        )
      )
      assertTrue(manager.importArchiveStream(ByteArrayInputStream(z), "p$i.miyukipack", nowMs = 100_000L + i).isSuccess)
    }
    assertEquals(32, repo.loadModPackStore().packs.size)
    assertNull("Evicted pack_a splat must be deleted from custom_splats/", manager.resolvePackSplatUrl("pack_a"))
    assertNull("Evicted evict_1 splat must be deleted from custom_splats/", manager.resolvePackSplatUrl("evict_1"))
    assertNotNull("Newest evict_33 splat must remain", manager.resolvePackSplatUrl("evict_33"))
  }

  @Test
  fun lanSyncMergeModPacks_andToctouCatchup_dedupCapAndPreserveLocalPacks() {
    // 1. mergeModPacks deduplicates by packId and contentHash, newer wins, caps at 32
    val localPacks = (1..20).map { i ->
      ModPackSummary(
        packId = "local_$i",
        name = "Local $i",
        kind = "Bundle",
        entryCount = 2,
        contentHash = "hash_local_$i",
        installedAtMs = 1000L + i
      )
    }
    val remotePacks = listOf(
      // Same packId as local_1 with newer timestamp -> replaces local_1
      ModPackSummary(
        packId = "local_1",
        name = "Local 1 Updated",
        kind = "VoicePack",
        entryCount = 3,
        contentHash = "hash_local_1_new",
        installedAtMs = 999_999L
      ),
      // Different packId but same contentHash as local_2 with newer timestamp -> deduplicates
      ModPackSummary(
        packId = "renamed_local_2",
        name = "Renamed Local 2",
        kind = "SplatRoom",
        entryCount = 2,
        contentHash = "hash_local_2",
        installedAtMs = 888_888L
      )
    ) + (1..25).map { j ->
      ModPackSummary(
        packId = "remote_$j",
        name = "Remote $j",
        kind = "DancePack",
        entryCount = 1,
        contentHash = "hash_remote_$j",
        installedAtMs = 5000L + j
      )
    }

    val merged = LanSyncMergeEngine.mergeModPacks(localPacks, remotePacks)
    assertEquals("Merged creator packs must cap at 32", 32, merged.size)
    assertEquals("local_1", merged.first().packId)
    assertEquals("Local 1 Updated", merged.first().name)
    assertTrue("Duplicate contentHash must collapse to single entry", merged.count { it.contentHash == "hash_local_2" } == 1)

    // 2. TOCTOU catch-up preserves a Creator Mod Pack installed locally while LAN sync was in flight
    val (app, _) = createTestApp()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val exportedBefore = repo.exportSyncBundle(nowMs = 10_000L)
    assertTrue(exportedBefore.creatorPacks.isEmpty())

    // Simulate user importing a pack mid-sync
    val midSyncRes = repo.creatorPackStoreManager.importStandaloneManifestStream(
      ByteArrayInputStream("""{"packId":"mid_sync_pack","name":"Mid Sync Voice","kind":"VoicePack","voicePresetId":"mid_v1"}""".toByteArray()),
      "pack.json",
      nowMs = 12_000L
    )
    assertTrue(midSyncRes.isSuccess)

    val remoteDesktopBundle = CompanionSyncBundle(
      schemaVersion = 2,
      exportedAtMs = 11_000L,
      creatorPacks = listOf(
        ModPackSummary(
          packId = "desktop_pack_1",
          name = "Desktop Splat Pack",
          author = "Desktop",
          version = "1.0.0",
          kind = "SplatRoom",
          entryCount = 5,
          contentHash = "desktop_hash_01",
          installedAtMs = 11_000L
        )
      )
    )
    val (preCatchupMerged, _) = LanSyncMergeEngine.mergeBundles(exportedBefore, remoteDesktopBundle)
    val finalBundle = repo.applyMergedSyncBundleWithLocalCatchup(preCatchupMerged, exportedBefore)
    assertTrue(
      "TOCTOU catch-up must keep locally installed mid_sync_pack",
      finalBundle.creatorPacks.any { it.packId == "mid_sync_pack" }
    )
    assertTrue(
      "Merged bundle must keep desktop_pack_1",
      finalBundle.creatorPacks.any { it.packId == "desktop_pack_1" }
    )
    val reloadedStore = repo.loadModPackStore()
    assertTrue(reloadedStore.packs.any { it.packId == "mid_sync_pack" })
    assertTrue(reloadedStore.syncedRemotePacks.any { it.packId == "desktop_pack_1" })

    // Same-packId in-flight local upgrade (v1 -> v2) must also survive TOCTOU catch-up
    val exportedWithV1 = repo.exportSyncBundle(nowMs = 13_000L)
    assertTrue(
      repo.creatorPackStoreManager.importStandaloneManifestStream(
        ByteArrayInputStream("""{"packId":"mid_sync_pack","name":"Mid Sync Voice v2","version":"2.0.0","kind":"VoicePack","voicePresetId":"mid_v2"}""".toByteArray()),
        "pack.json",
        nowMs = 14_000L
      ).isSuccess
    )
    val (preCatchupV2, _) = LanSyncMergeEngine.mergeBundles(exportedWithV1, remoteDesktopBundle)
    val afterCatchupV2 = repo.applyMergedSyncBundleWithLocalCatchup(preCatchupV2, exportedWithV1)
    assertEquals("2.0.0", afterCatchupV2.creatorPacks.first { it.packId == "mid_sync_pack" }.version)
  }

  // =========================================================================
  // 4. HOME-SCREEN APPWIDGET CACHE, TOKEN WHITELIST & VIEWMODEL ROUTING
  // =========================================================================

  @Test
  fun widgetSummaryCache_andMainActivityActionWhitelist_areIsolatedAndConsumeOnce() {
    val (app, prefsByName) = createTestApp()
    val saved = WidgetCompanionSummary(
      companionName = "Miyuki\n\r",
      mood = "relaxed",
      stage = "Gaussian Splat Room",
      focusMinutes = 45,
      soundscapePlaying = true
    )
    WidgetSummaryCache.saveSummary(app, saved)

    // Verify ONLY lightweight non-sensitive prefs file was touched (never companion_memory.db or encrypted prefs)
    assertTrue(prefsByName.containsKey(WidgetSummaryCache.PREFS_NAME))
    assertFalse(prefsByName.containsKey("miyuki_companion_prefs"))

    val restored = WidgetSummaryCache.loadSummary(app)
    assertEquals("Miyuki", restored.companionName)
    assertEquals("relaxed", restored.mood)
    assertEquals("Gaussian Splat Room", restored.stage)
    assertEquals(45, restored.focusMinutes)
    assertTrue(restored.soundscapePlaying)

    // Strict widget action whitelist
    for (valid in listOf("chat", "voice", "soundscape", "photo_diary", " CHAT ", "Photo_Diary")) {
      assertNotNull("Expected valid action for '$valid'", MiyukiWidgetActions.sanitizeWidgetAction(valid))
    }
    for (invalid in listOf(null, "", "admin", "delete_all", "../chat", "javascript:alert(1)")) {
      assertNull("Expected rejection for '$invalid'", MiyukiWidgetActions.sanitizeWidgetAction(invalid))
    }

    // MainActivity.consumeValidatedWidgetAction requires trampoline-minted auth nonce and consumes extra once via removeExtra
    val authNonce = MiyukiWidgetActions.issueAuthenticatedLaunchNonce("photo_diary")
    val fakeIntent = FakeWidgetIntent(extraAction = "photo_diary", authNonce = authNonce)
    assertEquals("photo_diary", MainActivity.consumeValidatedWidgetAction(fakeIntent))
    assertNull("Second consumption must return null after removeExtra", MainActivity.consumeValidatedWidgetAction(fakeIntent))

    // SEC-04: Unauthenticated external Intent (without trampoline CSPRNG nonce) MUST be rejected!
    val unauthenticatedVoiceIntent = FakeWidgetIntent(extraAction = "voice")
    assertNull(
      "Unauthenticated external Intent with EXTRA_WIDGET_ACTION=voice must be rejected",
      MainActivity.consumeValidatedWidgetAction(unauthenticatedVoiceIntent)
    )

    val hostileIntent = FakeWidgetIntent(extraAction = "drop_table")
    assertNull(MainActivity.consumeValidatedWidgetAction(hostileIntent))
    assertTrue("removeExtra must still be invoked on invalid extra", fakeIntent.removedKeys.contains(MiyukiWidgetActions.EXTRA_WIDGET_ACTION))

    // URI path validation: accept single-segment miyuki-widget://action/<token>, reject multi-segment
    assertEquals("voice", MainActivity.parseValidatedWidgetUri("miyuki-widget", "action", listOf("voice")))
    assertNull("Multi-segment widget URI must be rejected", MainActivity.parseValidatedWidgetUri("miyuki-widget", "action", listOf("extra", "voice")))
    assertNull("Wrong scheme must be rejected", MainActivity.parseValidatedWidgetUri("https", "action", listOf("voice")))
    assertNull("Wrong host must be rejected", MainActivity.parseValidatedWidgetUri("miyuki-widget", "other", listOf("voice")))

    // ViewModel widget action routing
    val (vm, vmStore) = createManagedViewModel(app, DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher))
    try {
      vm.handleWidgetAction("photo_diary")
      assertTrue(vm.uiState.value.isStudioSheetOpen)
      assertEquals(7, vm.uiState.value.selectedStudioTab)

      vm.handleWidgetAction("chat")
      assertFalse(vm.uiState.value.isStudioSheetOpen)
      assertTrue(vm.uiState.value.isChatExpanded)
      assertFalse(vm.uiState.value.isPureAvatarMode)

      val wasPlaying = vm.uiState.value.soundscapeState.settings.isPlaying
      vm.handleWidgetAction("soundscape")
      assertEquals(!wasPlaying, vm.uiState.value.soundscapeState.settings.isPlaying)
      assertEquals(!wasPlaying, WidgetSummaryCache.loadSummary(app).soundscapePlaying)
      // Toggle back off so background audio synthesizer coroutine stops cleanly
      vm.handleWidgetAction("soundscape")
      assertEquals(wasPlaying, vm.uiState.value.soundscapeState.settings.isPlaying)
    } finally {
      vmStore.clear()
    }
  }

  // =========================================================================
  // 5. GAUSSIAN SPLAT ROOM NORMALIZATION & URL SANDBOX VALIDATION
  // =========================================================================

  @Test
  fun gaussianSplatRoom_normalizationAndCustomSplatUrlValidation() {
    assertEquals("Gaussian Splat Room", DataRepository.normalizeBackdropPreset("Gaussian Splat Room"))
    assertEquals("Gaussian Splat Room", DataRepository.normalizeBackdropPreset("gaussian_splat_room"))
    assertEquals("Gaussian Splat Room", DataRepository.normalizeBackdropPreset("splat"))
    assertEquals("Gaussian Splat Room", MiyukiBridgeScriptBuilder.normalizeRoomStage("Gaussian Splat Room"))
    assertEquals("Gaussian Splat Room", MiyukiBridgeScriptBuilder.normalizeRoomStage("gaussian-splat"))
    assertTrue("Gaussian Splat Room" in MiyukiBridgeScriptBuilder.VALID_ROOM_STAGES)

    val sanitizedRoster = RosterStore.sanitizeRosterStore(
      RosterStore.createDefaultRosterStore().copy(
        groupConfig = GroupDanceConfig(stageMode = "GaussianSplatRoom")
      )
    )
    assertEquals("GaussianSplatRoom", sanitizedRoster.groupConfig.stageMode)
    assertTrue("GaussianSplatRoom" in RosterStore.VALID_STAGE_MODES)

    // Custom splat URL validation strictly confines to /custom-splats/<single-file>.(splat|ply)
    assertTrue(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("https://appassets.androidplatform.net/custom-splats/room_1.splat"))
    assertTrue(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("https://appassets.androidplatform.net/custom-splats/room_2.ply"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("https://appassets.androidplatform.net/custom-splats/../photo_diary/secret.splat"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("https://appassets.androidplatform.net/custom-splats/sub/room.splat"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("https://appassets.androidplatform.net/custom-splats/room.splat?x=1"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("https://appassets.androidplatform.net/custom-splats/%2e%2e/secret.splat"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("https://appassets.androidplatform.net/custom-splats/.hidden.splat"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("https://appassets.androidplatform.net/custom-splats/evil.js"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("https://evil.example/custom-splats/room.splat"))
  }

  private class FakeWidgetIntent(
    extraAction: String?,
    authNonce: String? = null
  ) : Intent() {
    private val extrasMap = LinkedHashMap<String, String>().apply {
      if (extraAction != null) put(MiyukiWidgetActions.EXTRA_WIDGET_ACTION, extraAction)
      if (authNonce != null) put(MiyukiWidgetActions.EXTRA_WIDGET_AUTH_NONCE, authNonce)
    }
    val removedKeys = mutableListOf<String>()
    private var fakeData: Uri? = null

    override fun getStringExtra(name: String?): String? = name?.let { extrasMap[it] }
    override fun removeExtra(name: String?) {
      if (name != null) {
        extrasMap.remove(name)
        removedKeys.add(name)
      }
    }
    override fun getData(): Uri? = fakeData
    override fun setData(data: Uri?): Intent {
      fakeData = data
      return this
    }
  }

  private class InMemorySharedPreferences : SharedPreferences {
    private val values = LinkedHashMap<String, Any?>()

    override fun getAll(): MutableMap<String, *> = LinkedHashMap(values)
    override fun getString(key: String?, defValue: String?): String? = values[key] as? String ?: defValue
    @Suppress("UNCHECKED_CAST")
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? =
      values[key] as? MutableSet<String> ?: defValues
    override fun getInt(key: String?, defValue: Int): Int = values[key] as? Int ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = values[key] as? Long ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = values[key] as? Float ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = values[key] as? Boolean ?: defValue
    override fun contains(key: String?): Boolean = values.containsKey(key)
    override fun edit(): SharedPreferences.Editor = EditorImpl(values)
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit

    private class EditorImpl(private val target: MutableMap<String, Any?>) : SharedPreferences.Editor {
      private val staged = LinkedHashMap<String, Any?>()
      private val removed = HashSet<String>()
      private var clearAll = false

      override fun putString(key: String?, value: String?): SharedPreferences.Editor = apply {
        if (key != null) staged[key] = value
      }
      override fun putStringSet(key: String?, values: MutableSet<String>?): SharedPreferences.Editor = apply {
        if (key != null) staged[key] = values
      }
      override fun putInt(key: String?, value: Int): SharedPreferences.Editor = apply {
        if (key != null) staged[key] = value
      }
      override fun putLong(key: String?, value: Long): SharedPreferences.Editor = apply {
        if (key != null) staged[key] = value
      }
      override fun putFloat(key: String?, value: Float): SharedPreferences.Editor = apply {
        if (key != null) staged[key] = value
      }
      override fun putBoolean(key: String?, value: Boolean): SharedPreferences.Editor = apply {
        if (key != null) staged[key] = value
      }
      override fun remove(key: String?): SharedPreferences.Editor = apply {
        if (key != null) removed.add(key)
      }
      override fun clear(): SharedPreferences.Editor = apply { clearAll = true }
      override fun commit(): Boolean {
        apply()
        return true
      }
      override fun apply() {
        if (clearAll) target.clear()
        removed.forEach { target.remove(it) }
        target.putAll(staged)
      }
    }
  }
}
