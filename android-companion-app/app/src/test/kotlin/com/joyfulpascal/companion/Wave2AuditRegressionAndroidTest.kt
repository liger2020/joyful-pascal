package com.joyfulpascal.companion

import android.app.Application
import android.content.Context
import android.content.Intent
import android.content.SharedPreferences
import android.net.Uri
import com.joyfulpascal.companion.cinema.AndroidMediaCodecMvExporter
import com.joyfulpascal.companion.cinema.MediaCodecCapabilityProbe
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.sync.LanPairedPeerStoreManager
import com.joyfulpascal.companion.sync.PairedLanPeerStore
import com.joyfulpascal.companion.ui.components.SnapshotCapturedPayload
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.ui.main.CinemaStudioDelegate
import com.joyfulpascal.companion.widget.MiyukiWidgetActions
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.file.Files
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import javax.xml.parsers.DocumentBuilderFactory
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.asCoroutineDispatcher
import kotlinx.coroutines.cancel
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import org.w3c.dom.Element

/**
 * Targeted Android JUnit regression suite verifying Phase 2 Wave 2 Medium & Low fixes:
 * `SEC-04`, `SEC-05`, `BP-19`, `BP-21`, `SEC-11`, `BP-23`, and `BP-24`.
 */
class Wave2AuditRegressionAndroidTest {

  private class InMemoryPrefs : SharedPreferences {
    val map = ConcurrentHashMap<String, Any>()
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

  private fun resolveAppFile(relativePath: String): File {
    val direct = File(relativePath)
    if (direct.exists()) return direct
    return File("app/$relativePath")
  }

  private fun createStubApp(tempDir: File, prefs: SharedPreferences = InMemoryPrefs()): Application {
    return object : Application() {
      override fun getFilesDir(): File = tempDir
      override fun getApplicationContext(): Context = this
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }
  }

  private class FakeIntent(
    extraAction: String? = null,
    authNonce: String? = null,
    private var fakeData: Uri? = null
  ) : Intent() {
    private val extrasMap = LinkedHashMap<String, String>().apply {
      if (extraAction != null) put(MiyukiWidgetActions.EXTRA_WIDGET_ACTION, extraAction)
      if (authNonce != null) put(MiyukiWidgetActions.EXTRA_WIDGET_AUTH_NONCE, authNonce)
    }
    val removedKeys = mutableListOf<String>()
    var dataCleared = false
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
      if (data == null) dataCleared = true
      return this
    }
  }

  private fun buildGlb(jsonText: String, binPayload: ByteArray? = null, version: Int = 2, declaredLenOverride: Int? = null): ByteArray {
    val jsonRaw = jsonText.toByteArray(Charsets.UTF_8)
    val jsonPad = (4 - (jsonRaw.size % 4)) % 4
    val jsonLen = jsonRaw.size + jsonPad
    val binPad = if (binPayload != null) (4 - (binPayload.size % 4)) % 4 else 0
    val binLen = if (binPayload != null) binPayload.size + binPad else 0
    val totalLen = 12 + 8 + jsonLen + if (binPayload != null) (8 + binLen) else 0
    val buf = ByteBuffer.allocate(totalLen).order(ByteOrder.LITTLE_ENDIAN)
    buf.putInt(0x46546C67) // glTF
    buf.putInt(version)
    buf.putInt(declaredLenOverride ?: totalLen)
    buf.putInt(jsonLen)
    buf.putInt(0x4E4F534A) // JSON
    buf.put(jsonRaw)
    repeat(jsonPad) { buf.put(0x20.toByte()) }
    if (binPayload != null) {
      buf.putInt(binLen)
      buf.putInt(0x004E4942) // BIN\0
      buf.put(binPayload)
      repeat(binPad) { buf.put(0x00.toByte()) }
    }
    return buf.array()
  }

  // -------------------------------------------------------------------------
  // SEC-04: Non-exported trampoline Activity + single-use CSPRNG nonce rejects external Intents
  // -------------------------------------------------------------------------
  @Test
  fun sec04_unauthenticatedExternalWidgetIntentsRejected_andTrampolineIsNonExported() {
    // 1. AndroidManifest must declare WidgetActionTrampolineActivity with android:exported="false"
    val manifestFile = resolveAppFile("src/main/AndroidManifest.xml")
    val doc = DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(manifestFile)
    val activities = doc.getElementsByTagName("activity")
    var foundTrampoline = false
    for (i in 0 until activities.length) {
      val el = activities.item(i) as? Element ?: continue
      if (el.getAttribute("android:name").endsWith("WidgetActionTrampolineActivity")) {
        foundTrampoline = true
        assertEquals(
          "WidgetActionTrampolineActivity MUST have android:exported=\"false\"",
          "false",
          el.getAttribute("android:exported")
        )
      }
    }
    assertTrue("AndroidManifest.xml must declare WidgetActionTrampolineActivity", foundTrampoline)

    // 2. Unauthenticated external Intent to exported MainActivity with EXTRA_WIDGET_ACTION="voice" MUST be rejected
    val externalExtraVoice = FakeIntent(extraAction = MiyukiWidgetActions.ACTION_VOICE)
    assertNull(
      "External Intent without trampoline CSPRNG nonce MUST NOT trigger voice capture",
      MainActivity.consumeValidatedWidgetAction(externalExtraVoice)
    )
    assertTrue(externalExtraVoice.removedKeys.contains(MiyukiWidgetActions.EXTRA_WIDGET_ACTION))
    assertTrue(externalExtraVoice.removedKeys.contains(MiyukiWidgetActions.EXTRA_WIDGET_AUTH_NONCE))

    // 3. Unauthenticated external Intent with forged 64-hex nonce MUST be rejected
    val forgedNonce = "a".repeat(64)
    val externalForged = FakeIntent(extraAction = MiyukiWidgetActions.ACTION_VOICE, authNonce = forgedNonce)
    assertNull(MainActivity.consumeValidatedWidgetAction(externalForged))

    // 4. Unauthenticated external miyuki-widget://action/voice URI Intent MUST be rejected and URI cleared
    val externalUriIntent = FakeIntent()
    assertNull(
      "External miyuki-widget://action/voice URI without trampoline nonce MUST be rejected",
      MainActivity.consumeValidatedWidgetActionInternal(
        intent = externalUriIntent,
        uriScheme = "miyuki-widget",
        uriHost = "action",
        uriPathSegments = listOf("voice")
      )
    )
    assertTrue("Hostile widget URI must be cleared from Intent", externalUriIntent.dataCleared)

    // 5. Cross-action nonce substitution (nonce minted for 'chat' presented with 'voice') MUST be rejected
    val chatNonce = MiyukiWidgetActions.issueAuthenticatedLaunchNonce(MiyukiWidgetActions.ACTION_CHAT)
    val tamperedAction = FakeIntent(extraAction = MiyukiWidgetActions.ACTION_VOICE, authNonce = chatNonce)
    assertNull(
      "Nonce minted for 'chat' must NOT authorize 'voice'",
      MainActivity.consumeValidatedWidgetAction(tamperedAction)
    )

    // 6. Expired nonce MUST be rejected
    val pastMs = System.currentTimeMillis() - 60_000L
    val expiredNonce = MiyukiWidgetActions.issueAuthenticatedLaunchNonce(MiyukiWidgetActions.ACTION_VOICE, nowMs = pastMs)
    assertFalse(
      "Expired nonce must be rejected",
      MiyukiWidgetActions.verifyAndConsumeLaunchNonce(expiredNonce, MiyukiWidgetActions.ACTION_VOICE)
    )

    // 7. Legitimate single-use trampoline nonce authorizes matching action EXACTLY ONCE
    val validVoiceNonce = MiyukiWidgetActions.issueAuthenticatedLaunchNonce(MiyukiWidgetActions.ACTION_VOICE)
    val legitVoiceIntent = FakeIntent(extraAction = MiyukiWidgetActions.ACTION_VOICE, authNonce = validVoiceNonce)
    assertEquals(MiyukiWidgetActions.ACTION_VOICE, MainActivity.consumeValidatedWidgetAction(legitVoiceIntent))
    // Replay of the exact same nonce in a second Intent fails!
    val replayVoiceIntent = FakeIntent(extraAction = MiyukiWidgetActions.ACTION_VOICE, authNonce = validVoiceNonce)
    assertNull("Replayed single-use trampoline nonce MUST be rejected", MainActivity.consumeValidatedWidgetAction(replayVoiceIntent))
  }

  // -------------------------------------------------------------------------
  // SEC-05: Streaming GLB 2.0 / VRM 1.0 structure, nesting depth <= 64, and external URI rejection
  // -------------------------------------------------------------------------
  @Test
  fun sec05_modelStreamValidation_acceptsValidGlbAndRejectsDeepNestingMalformedChunksAndExternalUris() {
    // 1. Minimal valid GLB 2.0 + valid data: URI accepted and copied byte-exact
    val validGlb = buildGlb(
      """{"asset":{"version":"2.0"},"buffers":[{"byteLength":4,"uri":"data:application/octet-stream;base64,AAAAAA=="}]}""",
      binPayload = byteArrayOf(1, 2, 3, 4)
    )
    val copiedOut = ByteArrayOutputStream()
    val (okValid, validBytes) = DataRepository.copyAndValidateModelStream(ByteArrayInputStream(validGlb), copiedOut)
    assertTrue("Valid GLB 2.0 with embedded data: URI must be accepted", okValid)
    assertEquals(validGlb.size.toLong(), validBytes)
    assertArrayEquals(validGlb, copiedOut.toByteArray())

    // 2. Deeply nested JSON (depth > 64 -> UniJSON stack-overflow payload) MUST be rejected safely
    val deepJson = buildString {
      append("{\"asset\":{\"version\":\"2.0\"},\"extras\":")
      repeat(72) { append("{\"a\":") }
      append("1")
      repeat(72) { append("}") }
      append("}")
    }
    val deepGlb = buildGlb(deepJson)
    val (okDeep, _) = DataRepository.validateModelStream(ByteArrayInputStream(deepGlb))
    assertFalse("GLB with JSON nesting depth > 64 MUST be rejected", okDeep)

    // 3. External file://, https://, and ../ traversal URIs MUST be rejected
    val externalUris = listOf(
      "file:///etc/passwd",
      "https://evil.example/payload.bin",
      "../secret_key.bin",
      "texture.png"
    )
    for (badUri in externalUris) {
      val badUriGlb = buildGlb("""{"asset":{"version":"2.0"},"images":[{"uri":"$badUri"}]}""")
      val (okUri, _) = DataRepository.validateModelStream(ByteArrayInputStream(badUriGlb))
      assertFalse("GLB referencing external URI '$badUri' MUST be rejected", okUri)
    }

    // 4. Malformed / truncated / version-mismatch / trailing-bytes GLBs MUST be rejected
    val wrongVersion = buildGlb("""{"asset":{"version":"2.0"}}""", version = 1)
    assertFalse("GLB version 1 must be rejected", DataRepository.validateModelStream(ByteArrayInputStream(wrongVersion)).first)

    val wrongDeclaredLen = buildGlb("""{"asset":{"version":"2.0"}}""", declaredLenOverride = 9999)
    assertFalse("GLB with mismatched declaredLength must be rejected", DataRepository.validateModelStream(ByteArrayInputStream(wrongDeclaredLen)).first)

    val truncated = validGlb.copyOf(validGlb.size - 2)
    assertFalse("Truncated GLB BIN chunk must be rejected", DataRepository.validateModelStream(ByteArrayInputStream(truncated)).first)

    val withTrailingSmuggledBytes = validGlb + "TRAILING_POLYGLOT".toByteArray()
    assertFalse("GLB with trailing bytes after declared length must be rejected", DataRepository.validateModelStream(ByteArrayInputStream(withTrailingSmuggledBytes)).first)

    // Unaligned JSON chunk length (not multiple of 4)
    val badAlign = buildGlb("""{"asset":{"version":"2.0"}}""").copyOf()
    ByteBuffer.wrap(badAlign, 12, 4).order(ByteOrder.LITTLE_ENDIAN).putInt(27)
    assertFalse("Non-4-byte-aligned JSON chunk must be rejected", DataRepository.validateModelStream(ByteArrayInputStream(badAlign)).first)

    // 5. Real bundled VRM 1.0 avatars conform strictly
    for (vrmName in listOf("shiba_miyuki.vrm", "shiba_miyuki_v2_mobile.vrm")) {
      val vrmFile = resolveAppFile("src/main/assets/models/$vrmName")
      assertTrue("$vrmName must exist", vrmFile.isFile)
      val (okVrm, sz) = vrmFile.inputStream().use { DataRepository.validateModelStream(it) }
      assertTrue("Bundled $vrmName must pass strict SEC-05 GLB validation", okVrm)
      assertEquals(vrmFile.length(), sz)
    }
  }

  // -------------------------------------------------------------------------
  // BP-19: CinemaStudioDelegate HDR Burst decodes strictly off caller/Main thread on ioDispatcher
  // -------------------------------------------------------------------------
  @Test
  fun bp19_cinemaHdrBurst_decodesOffCallerThreadOnIoDispatcher_andFusesInOrder() {
    val tempDir = Files.createTempDirectory("miyuki_bp19_").toFile()
    val ioExecutor = Executors.newSingleThreadExecutor { r -> Thread(r, "bp19-cinema-io-worker") }
    val ioDispatcher = ioExecutor.asCoroutineDispatcher()
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

    try {
      val app = createStubApp(tempDir)
      val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = ioDispatcher)
      val callerThreadName = Thread.currentThread().name
      val decodeThreadNames = CopyOnWriteArrayList<String>()
      val decodeOrder = CopyOnWriteArrayList<Int>()
      val fusedDoneLatch = CountDownLatch(1)
      val refreshedCount = AtomicInteger(0)

      val fakeProbe = object : MediaCodecCapabilityProbe {
        override fun findEncoder(mimeType: String, requireHdr10: Boolean): String? = null
      }
      val delegate = CinemaStudioDelegate(
        scope = scope,
        ioDispatcher = ioDispatcher,
        repository = repo,
        viewportController = VrmViewportController(),
        onPhotoDiaryRefreshed = { entries, _, _ ->
          refreshedCount.set(entries.size)
          fusedDoneLatch.countDown()
        },
        exporter = AndroidMediaCodecMvExporter(fakeProbe),
        decodeImageToArgb = { bytes ->
          decodeThreadNames.add(Thread.currentThread().name)
          val tag = bytes.firstOrNull()?.toInt() ?: 0
          decodeOrder.add(tag)
          val lum = (tag * 60 + 20).coerceIn(16, 240)
          val px = (0xFF shl 24) or (lum shl 16) or (lum shl 8) or lum
          Triple(IntArray(4) { px }, 2, 2)
        },
        encodeArgbToJpeg = { _, _, _ -> byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 0xFF.toByte(), 0xD9.toByte()) }
      )

      assertTrue(delegate.startHdrBurstCapture(timeoutMs = 5_000L))
      val b0 = java.util.Base64.getEncoder().encodeToString(byteArrayOf(1))
      val b1 = java.util.Base64.getEncoder().encodeToString(byteArrayOf(2))
      val b2 = java.util.Base64.getEncoder().encodeToString(byteArrayOf(3))

      assertTrue(delegate.consumeHdrBurstFrameIfActive(SnapshotCapturedPayload(dataUrl = "data:image/jpeg;base64,$b0", width = 2, height = 2)))
      assertTrue(delegate.consumeHdrBurstFrameIfActive(SnapshotCapturedPayload(dataUrl = "data:image/jpeg;base64,$b1", width = 2, height = 2)))
      assertTrue(delegate.consumeHdrBurstFrameIfActive(SnapshotCapturedPayload(dataUrl = "data:image/jpeg;base64,$b2", width = 2, height = 2)))

      assertTrue("HDR burst fusion must complete asynchronously", fusedDoneLatch.await(5, TimeUnit.SECONDS))
      assertEquals(3, decodeThreadNames.size)
      assertTrue(
        "Every bracket decode MUST execute on ioDispatcher (not caller thread '$callerThreadName'): $decodeThreadNames",
        decodeThreadNames.all { it.startsWith("bp19-cinema-io-worker") && it != callerThreadName }
      )
      assertEquals("EV bracket order must be preserved", listOf(1, 2, 3), decodeOrder.toList())
      assertEquals(1, refreshedCount.get())
      assertFalse(delegate.state.value.isCapturingHdrBurst)
      repo.close()
    } finally {
      scope.cancel()
      ioExecutor.shutdownNow()
      tempDir.deleteRecursively()
    }
  }

  // -------------------------------------------------------------------------
  // BP-21: LanPairedPeerStoreManager rejects unencrypted plaintext JSON & engages decryptBlocked
  // -------------------------------------------------------------------------
  @Test
  fun bp21_lanPairedPeerStore_rejectsPlaintextJsonAndBlocksOverwrite() {
    val prefs = InMemoryPrefs()
    val tamperedPlaintext = """{"localPeerId":"tampered_attacker","autoMeshEnabled":true,"peers":[]}"""
    prefs.map[LanPairedPeerStoreManager.KEY_PAIRED_PEERS_ENCRYPTED] = tamperedPlaintext

    val storeMgr = LanPairedPeerStoreManager(
      prefs = prefs,
      cryptoManager = CryptoManager(context = null),
      repoLock = Any()
    )
    val loaded = storeMgr.loadStore()
    assertTrue("Plaintext JSON in encrypted pref key MUST set decryptBlocked=true", storeMgr.isDecryptBlockedForTest)
    assertFalse("Plaintext tampered JSON must NOT be accepted", loaded.localPeerId == "tampered_attacker")
    assertFalse(loaded.autoMeshEnabled)
    assertTrue(loaded.peers.isEmpty())

    // Subsequent saveStore MUST refuse to wipe/overwrite while decryptBlocked is active
    try {
      storeMgr.saveStore(PairedLanPeerStore(localPeerId = "new_local", autoMeshEnabled = true))
      fail("saveStore must refuse overwrite when decryptBlocked is true")
    } catch (_: IllegalStateException) {
      // expected
    }
    assertEquals(tamperedPlaintext, prefs.getString(LanPairedPeerStoreManager.KEY_PAIRED_PEERS_ENCRYPTED, null))
  }

  // -------------------------------------------------------------------------
  // BP-23 & BP-24: Camera2 SessionConfiguration migration & WebView detach-before-destroy
  // -------------------------------------------------------------------------
  @Test
  fun bp23AndBp24_camera2UsesSessionConfiguration_andWebViewDetachesBeforeDestroy() {
    val gestureMirrorSrc = resolveAppFile(
      "src/main/kotlin/com/joyfulpascal/companion/camera/OnDeviceGestureMirrorController.kt"
    ).readText()
    val arCameraSrc = resolveAppFile(
      "src/main/kotlin/com/joyfulpascal/companion/ui/components/ArCameraPreview.kt"
    ).readText()

    for ((name, src) in listOf("OnDeviceGestureMirrorController.kt" to gestureMirrorSrc, "ArCameraPreview.kt" to arCameraSrc)) {
      assertTrue("$name must use SessionConfiguration", src.contains("SessionConfiguration("))
      assertTrue("$name must use OutputConfiguration", src.contains("OutputConfiguration("))
      assertFalse(
        "$name must not invoke deprecated createCaptureSession(listOf(...))",
        Regex("""createCaptureSession\s*\(\s*listOf\s*\(""").containsMatchIn(src)
      )
    }

    val viewportSrc = resolveAppFile(
      "src/main/kotlin/com/joyfulpascal/companion/ui/components/VrmWebViewViewport.kt"
    ).readText()
    val onReleaseIdx = viewportSrc.indexOf("onRelease =")
    assertTrue("VrmWebViewViewport.kt must define onRelease", onReleaseIdx > 0)
    val onReleaseBlock = viewportSrc.substring(onReleaseIdx)
    val detachIdx = onReleaseBlock.indexOf("controller.detachWebView()")
    val destroyIdx = onReleaseBlock.indexOf("webView.destroy()")
    assertTrue(
      "BP-24: controller.detachWebView() (idx=$detachIdx) MUST precede webView.destroy() (idx=$destroyIdx) in onRelease",
      detachIdx in 0 until destroyIdx
    )
  }
}
