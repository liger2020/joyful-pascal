package com.joyfulpascal.companion

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.WardrobeStoreManager
import com.joyfulpascal.companion.data.WardrobeStudioState
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.UnityCommandEnvelopeBuilder
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.ui.main.WardrobeStudioDelegate
import java.io.ByteArrayOutputStream
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.file.Files
import java.security.MessageDigest
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.float
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class WardrobeStudio20Test {

  private fun locateRepoRoot(): File {
    var cur: File? = File(".").canonicalFile
    while (cur != null) {
      if (File(cur, "tests/golden/u1_wardrobe_fabric_vectors.json").isFile) {
        return cur
      }
      cur = cur.parentFile
    }
    error("Could not locate repository root containing tests/golden/u1_wardrobe_fabric_vectors.json")
  }

  private fun buildGlbBytes(jsonText: String, binBytes: ByteArray = ByteArray(0)): ByteArray {
    val rawJson = jsonText.toByteArray(Charsets.UTF_8)
    val jsonPad = (4 - (rawJson.size % 4)) % 4
    val jsonChunk = rawJson + ByteArray(jsonPad) { 0x20 }
    val binPad = (4 - (binBytes.size % 4)) % 4
    val binChunk = if (binBytes.isNotEmpty()) binBytes + ByteArray(binPad) else ByteArray(0)

    val totalLen = 12 + 8 + jsonChunk.size + if (binChunk.isNotEmpty()) (8 + binChunk.size) else 0
    val out = ByteArrayOutputStream(totalLen)
    fun writeIntLE(v: Int) {
      out.write(ByteBuffer.allocate(4).order(ByteOrder.LITTLE_ENDIAN).putInt(v).array())
    }
    writeIntLE(WardrobeStoreManager.GLB_MAGIC_LE)
    writeIntLE(WardrobeStoreManager.GLB_VERSION)
    writeIntLE(totalLen)
    writeIntLE(jsonChunk.size)
    writeIntLE(WardrobeStoreManager.GLB_CHUNK_JSON)
    out.write(jsonChunk)
    if (binChunk.isNotEmpty()) {
      writeIntLE(binChunk.size)
      writeIntLE(WardrobeStoreManager.GLB_CHUNK_BIN)
      out.write(binChunk)
    }
    return out.toByteArray()
  }

  @Test
  fun goldenVectorContract_matchesKotlinPresetsBuiltInsAndGlbLimits() {
    val repoRoot = locateRepoRoot()
    val goldenFile = File(repoRoot, "tests/golden/u1_wardrobe_fabric_vectors.json")
    val root = Json.parseToJsonElement(goldenFile.readText(Charsets.UTF_8)).jsonObject

    val goldenPresets = root["fabricPresets"]!!.jsonArray
    assertEquals(goldenPresets.size, WardrobeStudioDelegate.FABRIC_PRESETS.size)
    for (el in goldenPresets) {
      val obj = el.jsonObject
      val id = obj["presetId"]!!.jsonPrimitive.content
      val kotlinSpec = WardrobeStudioDelegate.FABRIC_PRESETS.firstOrNull { it.presetId == id }
      assertNotNull("Missing Kotlin preset $id", kotlinSpec)
      assertEquals(obj["weaveMode"]!!.jsonPrimitive.content, kotlinSpec!!.weaveMode)
      assertEquals(obj["primaryTintHex"]!!.jsonPrimitive.content, kotlinSpec.primaryTintHex)
      assertEquals(obj["accentTintHex"]!!.jsonPrimitive.content, kotlinSpec.accentTintHex)
      assertEquals(obj["roughness01"]!!.jsonPrimitive.float, kotlinSpec.roughness01, 1e-4f)
      assertEquals(obj["sheen01"]!!.jsonPrimitive.float, kotlinSpec.sheen01, 1e-4f)
      assertEquals(obj["metallicTrim01"]!!.jsonPrimitive.float, kotlinSpec.metallicTrim01, 1e-4f)
    }

    val goldenAcc = root["builtInAccessories"]!!.jsonArray
    for (el in goldenAcc) {
      val obj = el.jsonObject
      val id = obj["id"]!!.jsonPrimitive.content
      val slot = obj["slot"]!!.jsonPrimitive.content
      assertTrue("Built-in $id missing from bridge allowlist", id in MiyukiBridgeScriptBuilder.VALID_BUILT_IN_ACCESSORIES)
      val slotList = WardrobeStudioDelegate.SLOT_BUILT_INS[slot]
      assertNotNull("Missing slot $slot", slotList)
      assertTrue("Slot $slot missing $id", slotList!!.any { it.first == id })
    }

    val limits = root["glbSecurityLimits"]!!.jsonObject
    assertEquals(limits["maxFileBytes"]!!.jsonPrimitive.int, WardrobeStoreManager.MAX_GLB_BYTES)
    assertEquals(limits["glbVersion"]!!.jsonPrimitive.int, WardrobeStoreManager.GLB_VERSION)
    for (extEl in limits["blockedExtensions"]!!.jsonArray) {
      val ext = extEl.jsonPrimitive.content
      assertFalse("Blocked extension $ext must be rejected", WardrobeStoreManager.isSafeGlbPathOrName("hat$ext"))
    }
    for (badPathEl in limits["blockedPaths"]!!.jsonArray) {
      val badPath = badPathEl.jsonPrimitive.content
      assertFalse("Blocked path $badPath must be rejected", WardrobeStoreManager.isSafeGlbPathOrName(badPath))
    }
    assertTrue(WardrobeStoreManager.isSafeGlbPathOrName("beret_custom.glb"))
  }

  @Test
  fun glbValidator_acceptsValidEmbeddedDataUriAndRejectsSecurityViolations() {
    val validGlb = buildGlbBytes(
      """{"asset":{"version":"2.0"},"buffers":[{"byteLength":4,"uri":"data:application/octet-stream;base64,AAAAAA=="}]}"""
    )
    assertTrue("Valid GLB with lowercase data: URI must pass", WardrobeStoreManager.validateGlbBytes(validGlb).isSuccess)

    // Bad magic
    val badMagic = validGlb.copyOf()
    badMagic[0] = 0x00
    assertTrue(WardrobeStoreManager.validateGlbBytes(badMagic).isFailure)

    // Wrong version
    val badVersion = validGlb.copyOf()
    badVersion[4] = 1
    assertTrue(WardrobeStoreManager.validateGlbBytes(badVersion).isFailure)

    // Length mismatch
    val truncated = validGlb.copyOf(validGlb.size - 4)
    assertTrue(WardrobeStoreManager.validateGlbBytes(truncated).isFailure)

    // External HTTPS URI
    val extUri = buildGlbBytes("""{"asset":{"version":"2.0"},"buffers":[{"uri":"https://evil.example/a.bin"}]}""")
    assertTrue(WardrobeStoreManager.validateGlbBytes(extUri).isFailure)

    // Relative path URI
    val relUri = buildGlbBytes("""{"asset":{"version":"2.0"},"images":[{"uri":"../secret.png"}]}""")
    assertTrue(WardrobeStoreManager.validateGlbBytes(relUri).isFailure)

    // Unicode-escaped key \u0075ri
    val unicodeEscaped = buildGlbBytes("""{"asset":{"version":"2.0"},"buffers":[{"\u0075ri":"http://evil.example/x.bin"}]}""")
    assertTrue("Unicode-escaped \\u0075ri must be rejected", WardrobeStoreManager.validateGlbBytes(unicodeEscaped).isFailure)

    // Uppercase DATA: URI
    val upperData = buildGlbBytes("""{"asset":{"version":"2.0"},"buffers":[{"uri":"DATA:application/octet-stream;base64,AAAA"}]}""")
    assertTrue("Uppercase DATA: URI must be rejected", WardrobeStoreManager.validateGlbBytes(upperData).isFailure)

    // H-3: Duplicate JSON chunk smuggling must be rejected
    val json1 = """{"asset":{"version":"2.0"}}""".toByteArray(Charsets.UTF_8)
    val pad1 = (4 - (json1.size % 4)) % 4
    val c1 = json1 + ByteArray(pad1) { 0x20 }
    val json2 = """{"buffers":[{"uri":"https://evil.example/a.bin"}]}""".toByteArray(Charsets.UTF_8)
    val pad2 = (4 - (json2.size % 4)) % 4
    val c2 = json2 + ByteArray(pad2) { 0x20 }
    val dupLen = 12 + 8 + c1.size + 8 + c2.size
    val dupOut = ByteArrayOutputStream(dupLen)
    fun wInt(v: Int) = dupOut.write(ByteBuffer.allocate(4).order(ByteOrder.LITTLE_ENDIAN).putInt(v).array())
    wInt(WardrobeStoreManager.GLB_MAGIC_LE); wInt(2); wInt(dupLen)
    wInt(c1.size); wInt(WardrobeStoreManager.GLB_CHUNK_JSON); dupOut.write(c1)
    wInt(c2.size); wInt(WardrobeStoreManager.GLB_CHUNK_JSON); dupOut.write(c2)
    assertTrue("Duplicate JSON chunk must be rejected", WardrobeStoreManager.validateGlbBytes(dupOut.toByteArray()).isFailure)

    // H-3: Deeply nested JSON (> 64 levels) must fail cleanly without StackOverflowError
    val deepJson = """{"a":""" + "[".repeat(80) + "0" + "]".repeat(80) + "}"
    val deepGlb = buildGlbBytes(deepJson)
    assertTrue("Deeply nested JSON must fail cleanly", WardrobeStoreManager.validateGlbBytes(deepGlb).isFailure)

    // H-3: Unaligned chunk length must be rejected
    val unaligned = validGlb.copyOf()
    val origChunkLen = ByteBuffer.wrap(unaligned, 12, 4).order(ByteOrder.LITTLE_ENDIAN).int
    ByteBuffer.wrap(unaligned, 12, 4).order(ByteOrder.LITTLE_ENDIAN).putInt(origChunkLen - 1)
    assertTrue("Unaligned chunkLen must be rejected", WardrobeStoreManager.validateGlbBytes(unaligned).isFailure)

    // H-3: Oversize (> 16 MB) must be rejected
    val oversize = ByteArray(WardrobeStoreManager.MAX_GLB_BYTES + 1)
    assertTrue("Oversize > 16 MB must be rejected", WardrobeStoreManager.validateGlbBytes(oversize).isFailure)
  }

  @Test
  fun customAccessoryUrlAllowlist_andBridgeBuilders_blockXssAndTraversal() {
    val validUrl = "${MiyukiBridgeScriptBuilder.CUSTOM_ACCESSORY_URL_PREFIX}slot_headwear_a1b2c3d4.glb?t=1700000000"
    assertTrue(MiyukiBridgeScriptBuilder.isValidCustomAccessoryUrl(validUrl))
    assertTrue(MiyukiBridgeScriptBuilder.isValidCustomAccessoryUrl("${MiyukiBridgeScriptBuilder.CUSTOM_ACCESSORY_URL_PREFIX}hat.glb"))

    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomAccessoryUrl("https://evil.example/custom-accessories/hat.glb"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomAccessoryUrl("${MiyukiBridgeScriptBuilder.CUSTOM_ACCESSORY_URL_PREFIX}../secret.glb"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomAccessoryUrl("${MiyukiBridgeScriptBuilder.CUSTOM_ACCESSORY_URL_PREFIX}avatar.vrm"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomAccessoryUrl("${MiyukiBridgeScriptBuilder.CUSTOM_ACCESSORY_URL_PREFIX}hat.glb?x=1"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomAccessoryUrl("${MiyukiBridgeScriptBuilder.CUSTOM_ACCESSORY_URL_PREFIX}hat.glb#frag"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomAccessoryUrl("${MiyukiBridgeScriptBuilder.CUSTOM_ACCESSORY_URL_PREFIX}%2e%2e/hat.glb"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomAccessoryUrl("javascript:alert(1)"))

    val filesDir = File("/tmp/miyuki_test_files")
    val resolved = UnityCommandEnvelopeBuilder.resolveUnityAssetPath(validUrl, filesDir)
    assertNotNull(resolved)
    assertTrue(resolved!!.endsWith("custom_accessories${File.separator}slot_headwear_a1b2c3d4.glb"))
    assertNull(UnityCommandEnvelopeBuilder.resolveUnityAssetPath("https://evil.example/hat.glb", filesDir))

    // XSS profile JSON falls back cleanly to HonorAcademy default
    val xssScript = MiyukiBridgeScriptBuilder.buildSetFabricStudioProfile("""{"presetId":"<script>alert(1)</script>"}""")
    assertFalse(xssScript.contains("<script>"))
    assertTrue(xssScript.contains("HonorAcademy"))

    val builtInScript = MiyukiBridgeScriptBuilder.buildSetModularAccessory("Headwear", "WinterBeret")
    assertTrue(builtInScript.contains("setModularAccessory(\"Headwear\", \"WinterBeret\")"))

    // L-2: Slot / built-in mismatch must be rejected
    assertFalse(MiyukiBridgeScriptBuilder.isBuiltInAllowedForSlot("Headwear", "ScholarGlasses"))
    assertTrue(runCatching { MiyukiBridgeScriptBuilder.buildSetModularAccessory("Headwear", "ScholarGlasses") }.isFailure)

    val customScript = MiyukiBridgeScriptBuilder.buildSetModularAccessory("Headwear", validUrl)
    assertTrue(customScript.contains("setModularAccessory(\"Headwear\""))

    val clearScript = MiyukiBridgeScriptBuilder.buildClearModularAccessory("Neckwear")
    assertTrue(clearScript.contains("clearModularAccessory(\"Neckwear\")"))

    val colScript = MiyukiBridgeScriptBuilder.buildSetDeskChairCollidersEnabled(false)
    assertTrue(colScript.contains("setDeskChairCollidersEnabled(false)"))

    val env = UnityCommandEnvelopeBuilder.buildSetDeskChairCollidersEnabled(true)
    assertTrue(env.contains("\"cmd\":\"setDeskChairCollidersEnabled\""))
    assertTrue(env.contains("\"b0\":true"))
  }

  @Test
  fun lanSyncMergeWardrobeStudioStates_isCommutativeIdempotentAndSanitized() {
    val older = WardrobeStudioState(
      fabricPresetId = "  sakura_silk ",
      weaveMode = "silk-satin",
      primaryTintHex = "f7c8da",
      accentTintHex = "#ffeaf2",
      roughness01 = 0.34f,
      sheen01 = 0.62f,
      metallicTrim01 = 0.25f,
      eyewearId = "scholar_glasses",
      headwearId = "None",
      neckwearId = "silk_scarf",
      shouldersId = "None",
      deskChairCollidersEnabled = true,
      updatedAtUtcMs = 1000L
    )
    val newer = WardrobeStudioState(
      fabricPresetId = "MidnightVelvet",
      weaveMode = "VelvetSheen",
      primaryTintHex = "#343B66",
      accentTintHex = "#B898E8",
      roughness01 = 0.84f,
      sheen01 = 0.78f,
      metallicTrim01 = 0.45f,
      eyewearId = "None",
      headwearId = "WinterBeret",
      neckwearId = "None",
      shouldersId = "FrostCapelet",
      deskChairCollidersEnabled = false,
      updatedAtUtcMs = 2000L
    )

    val sanitizedOlder = WardrobeStudioState.sanitize(older)
    assertEquals("SakuraSilk", sanitizedOlder.fabricPresetId)
    assertEquals("SilkSatin", sanitizedOlder.weaveMode)
    assertEquals("#F7C8DA", sanitizedOlder.primaryTintHex)
    assertEquals("ScholarGlasses", sanitizedOlder.eyewearId)
    assertEquals("SilkScarf", sanitizedOlder.neckwearId)

    val ab = LanSyncMergeEngine.mergeWardrobeStudioStates(older, newer)
    val ba = LanSyncMergeEngine.mergeWardrobeStudioStates(newer, older)
    assertEquals(ab, ba)
    assertEquals("MidnightVelvet", ab.fabricPresetId)
    assertEquals("WinterBeret", ab.headwearId)
    assertEquals(false, ab.deskChairCollidersEnabled)

    val idempotent = LanSyncMergeEngine.mergeWardrobeStudioStates(ab, ab)
    assertEquals(ab, idempotent)
  }

  @Test
  fun workspaceGuardrails_viewModelCeilingAssetsLockAndUaaLParity() {
    val repoRoot = locateRepoRoot()

    // 1. MainScreenViewModel.kt strictly < 1,550 lines
    val vmFile = File(repoRoot, "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt")
    val vmLineCount = vmFile.readLines(Charsets.UTF_8).size
    assertTrue("MainScreenViewModel.kt exceeded 1,550 line cap: $vmLineCount", vmLineCount < 1550)

    // 2. Android assets/models/ strictly 5 files & shiba_miyuki.vrm SHA-256 locked
    val modelsDir = File(repoRoot, "android-companion-app/app/src/main/assets/models")
    val modelFiles = modelsDir.listFiles { f -> f.isFile }?.toList().orEmpty()
    assertEquals("assets/models/ must remain strictly 5 files", 5, modelFiles.size)

    val vrmFile = File(modelsDir, "shiba_miyuki.vrm")
    val sha = MessageDigest.getInstance("SHA-256")
      .digest(vrmFile.readBytes())
      .joinToString("") { "%02X".format(it) }
    assertEquals("2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF", sha)

    // 3. ViewerTestBundle & bridge.js include wardrobeStudio.js and all 4 bridge methods
    assertTrue("wardrobeStudio.js" in ViewerTestBundle.MODULE_ORDER)
    val bridgeJs = ViewerTestBundle.readModule("bridge.js")
    assertTrue(bridgeJs.contains("setFabricStudioProfile("))
    assertTrue(bridgeJs.contains("setModularAccessory("))
    assertTrue(bridgeJs.contains("clearModularAccessory("))
    assertTrue(bridgeJs.contains("setDeskChairCollidersEnabled("))

    // 4. Unity UaaL mobile bridge & bootstrap wire all 4 U1 commands with valid shared Core APIs
    val mobileBridge = File(repoRoot, "unity-miyuki-mobile/Assets/Scripts/MiyukiMobileBridge.cs").readText(Charsets.UTF_8)
    val mobileBootstrap = File(repoRoot, "unity-miyuki-mobile/Assets/Scripts/MiyukiMobileBootstrap.cs").readText(Charsets.UTF_8)
    for (cmd in listOf("setFabricStudioProfile", "setModularAccessory", "clearModularAccessory", "setDeskChairCollidersEnabled")) {
      assertTrue("MiyukiMobileBridge.cs missing $cmd", mobileBridge.contains("\"$cmd\""))
    }
    assertTrue(mobileBootstrap.contains("LiveFabricStudioController"))
    assertTrue(mobileBootstrap.contains("ModularWardrobeLayerManager"))
    assertTrue(mobileBootstrap.contains("_fabricStudio.ApplyProfile("))
    assertTrue(mobileBootstrap.contains("_fabricStudio.OnRenderStyleApplied("))
    assertTrue(mobileBootstrap.contains("_fabricStudio.RebindAvatarRoot("))
    assertTrue(mobileBootstrap.contains("WardrobeStudioCatalog.NormalizeAccessoryForSlot("))
    assertFalse("Stale non-existent ApplyToAvatar must not exist", mobileBootstrap.contains("ApplyToAvatar("))
    assertFalse("Stale non-existent SetProfile must not exist", mobileBootstrap.contains("SetProfile("))
    assertFalse("Stale non-existent ClearSnapshots must not exist", mobileBootstrap.contains("ClearSnapshots("))
    assertFalse("Stale non-existent TryParseBuiltInAccessory must not exist", mobileBootstrap.contains("TryParseBuiltInAccessory("))
  }

  private class LocalInMemoryPrefs : SharedPreferences {
    private val map = java.util.concurrent.ConcurrentHashMap<String, Any>()
    override fun getAll(): MutableMap<String, *> = HashMap(map)
    override fun getString(key: String?, defValue: String?): String? = (key?.let { map[it] } as? String) ?: defValue
    @Suppress("UNCHECKED_CAST")
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? =
      (key?.let { map[it] } as? MutableSet<String>) ?: defValues
    override fun getInt(key: String?, defValue: Int): Int = (key?.let { map[it] } as? Int) ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = (key?.let { map[it] } as? Long) ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = (key?.let { map[it] } as? Float) ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = (key?.let { map[it] } as? Boolean) ?: defValue
    override fun contains(key: String?): Boolean = key != null && map.containsKey(key)
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) = Unit
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      private val pending = LinkedHashMap<String, Any?>()
      private var clearAll = false
      override fun putString(key: String?, value: String?) = apply { if (key != null) pending[key] = value }
      override fun putStringSet(key: String?, values: MutableSet<String>?) = apply { if (key != null) pending[key] = values }
      override fun putInt(key: String?, value: Int) = apply { if (key != null) pending[key] = value }
      override fun putLong(key: String?, value: Long) = apply { if (key != null) pending[key] = value }
      override fun putFloat(key: String?, value: Float) = apply { if (key != null) pending[key] = value }
      override fun putBoolean(key: String?, value: Boolean) = apply { if (key != null) pending[key] = value }
      override fun remove(key: String?) = apply { if (key != null) pending[key] = null }
      override fun clear() = apply { clearAll = true }
      override fun commit(): Boolean { apply(); return true }
      override fun apply() {
        if (clearAll) map.clear()
        for ((k, v) in pending) {
          if (v == null) map.remove(k) else map[k] = v
        }
      }
    }
  }

  @OptIn(ExperimentalCoroutinesApi::class)
  @Test
  fun wardrobeDelegate_preservesPreHydrationEditsAndCleansOverriddenGlbOnSync() = runTest {
    val tempDir = Files.createTempDirectory("miyuki_wardrobe_delegate_test").toFile()
    val testDispatcher = UnconfinedTestDispatcher(testScheduler)
    try {
      val prefs = LocalInMemoryPrefs()
      val app = object : Application() {
        override fun getApplicationContext(): Context = this
        override fun getFilesDir(): File = tempDir
        override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
      }
      val crypto = CryptoManager(context = null)
      val repo = DataRepository(app, crypto, testDispatcher)

      // Pre-seed disk with HonorAcademy + a real AES-GCM encrypted local custom .glb record in Headwear
      val accDir = File(tempDir, "custom_accessories").apply { mkdirs() }
      val fakeGlbFile = File(accDir, "slot_headwear_abcd1234.glb")
      fakeGlbFile.writeBytes(buildGlbBytes("""{"asset":{"version":"2.0"}}"""))
      val encSlotIndex = crypto.encryptOrNull(
        """{"Headwear":{"fileName":"slot_headwear_abcd1234.glb","displayLabel":"My Ribbon Hat"}}"""
      )!!
      prefs.edit().putString(WardrobeStoreManager.KEY_CUSTOM_ACCESSORY_SLOTS_ENCRYPTED, encSlotIndex).apply()
      repo.saveWardrobeStudioState(WardrobeStudioState.createDefault().copy(updatedAtUtcMs = 100L))

      var clockMs = 500L
      val viewport = VrmViewportController()
      val delegate = WardrobeStudioDelegate(
        scope = this,
        ioDispatcher = testDispatcher,
        repository = repo,
        viewportController = viewport,
        onStatusBanner = {},
        nowMsProvider = { ++clockMs }
      )

      // H-4: Mutate BEFORE hydrateFromDisk() -> edit MUST survive hydration!
      delegate.selectFabricPreset("SakuraSilk")
      delegate.hydrateFromDisk()
      advanceUntilIdle()
      assertEquals("SakuraSilk", delegate.state.value.state.fabricPresetId)
      // M-2: Persisted human-readable display label survives restart when synced built-in is "None"
      assertEquals("My Ribbon Hat", delegate.state.value.customSlotLabels["Headwear"])

      // H-4: Concurrent slider change + collider toggle must preserve BOTH updates
      delegate.setRoughness(0.45f)
      delegate.setDeskChairCollidersEnabled(false)
      advanceUntilIdle()
      assertEquals(0.45f, delegate.state.value.state.roughness01, 1e-4f)
      assertFalse(delegate.state.value.state.deskChairCollidersEnabled)

      // M-2: Remote LAN sync equips built-in WinterBeret on Headwear -> MUST delete overridden local .glb on disk!
      val syncedBuiltIn = delegate.state.value.state.copy(
        headwearId = "WinterBeret",
        updatedAtUtcMs = 5000L
      )
      repo.saveWardrobeStudioState(syncedBuiltIn)
      delegate.applySyncedState(syncedBuiltIn)
      advanceUntilIdle()
      assertEquals("WinterBeret", delegate.state.value.state.headwearId)
      assertFalse("Overridden local .glb must be cleared from memory", delegate.state.value.customSlotUrls.containsKey("Headwear"))
      assertFalse("Overridden local .glb must be deleted on disk (no zombie resurrection)", fakeGlbFile.exists())

      delegate.cancelJobs()
    } finally {
      tempDir.deleteRecursively()
    }
  }
}
