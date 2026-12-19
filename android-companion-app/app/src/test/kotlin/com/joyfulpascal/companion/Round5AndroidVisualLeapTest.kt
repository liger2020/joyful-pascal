package com.joyfulpascal.companion

import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.security.MessageDigest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Round 5 (Phases M1-A + M1-B) Android Visual Leap contract tests.
 * Verifies bundled HDRIs, Draco+KTX2 mobile stages, same-origin WASM workers,
 * WebView MIME mappings, Gradle noCompress rules, and the strict 5-file assets/models/ lock.
 */
class Round5AndroidVisualLeapTest {

  private fun locateAssetsDir(): File {
    return ViewerTestBundle.locateViewerDir().parentFile
  }

  private fun locateAppDir(): File {
    val candidates = listOf(
      File("."),
      File("app"),
      File("android-companion-app/app")
    )
    return candidates.firstOrNull { File(it, "build.gradle.kts").isFile }
      ?: error("Could not locate Android app/ directory from ${File(".").absolutePath}")
  }

  @Test
  fun modelsDirectoryRemainsStrictlyFiveFilesAndLockedShibaMiyukiUntouched() {
    val modelsDir = File(locateAssetsDir(), "models")
    val entries = modelsDir.listFiles()?.map { it.name }?.toSet() ?: emptySet()
    assertEquals(
      setOf(
        "shiba_miyuki.vrm",
        "shiba_miyuki_v2_mobile.vrm",
        "miyuki_animations.glb",
        "miyuki_mellow_animations.glb",
        "miyuki_studio_room.glb"
      ),
      entries
    )
    val sha256 = MessageDigest.getInstance("SHA-256")
      .digest(File(modelsDir, "shiba_miyuki.vrm").readBytes())
      .joinToString("") { "%02X".format(it) }
    assertEquals("2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF", sha256)
  }

  @Test
  fun bundledMobileHdrisExistAndAreCompactRadianceFiles() {
    val envDir = File(locateAssetsDir(), "env")
    assertTrue("assets/env/ must exist", envDir.isDirectory)
    val expected = listOf(
      "HDRI_Morning_Clear.hdr",
      "HDRI_Noon_Daylight.hdr",
      "HDRI_Sunset_Golden.hdr",
      "HDRI_Night_CitySky.hdr",
      "HDRI_Midnight_Neon.hdr"
    )
    for (name in expected) {
      val file = File(envDir, name)
      assertTrue("Missing bundled HDRI: $name", file.isFile)
      assertTrue("HDRI $name must be < 150 KB", file.length() in 4_096L..150_000L)
      val head = file.inputStream().use { ins ->
        val buf = ByteArray(16)
        val n = ins.read(buf)
        String(buf, 0, n.coerceAtLeast(0), Charsets.US_ASCII)
      }
      assertTrue("HDRI $name must have Radiance header", head.startsWith("#?RADIANCE"))
    }
  }

  @Test
  fun authoredMobileStagesExistUnder3MbAndUseDracoPlusKtx2() {
    val stagesDir = File(locateAssetsDir(), "stages")
    assertTrue("assets/stages/ must exist", stagesDir.isDirectory)
    for (name in listOf("modern_loft.glb", "cafe_window.glb", "night_balcony.glb")) {
      val file = File(stagesDir, name)
      assertTrue("Missing mobile stage GLB: $name", file.isFile)
      assertTrue("Mobile stage $name exceeds 3 MiB budget (${file.length()} bytes)", file.length() in 32_768L..(3L * 1024 * 1024))
      val bytes = file.readBytes()
      val header = ByteBuffer.wrap(bytes, 0, 20).order(ByteOrder.LITTLE_ENDIAN)
      assertEquals("GLB magic mismatch for $name", 0x46546C67, header.int)
      assertEquals("GLB version mismatch for $name", 2, header.int)
      header.int // total length
      val jsonLen = header.int
      val jsonType = header.int
      assertEquals("JSON chunk mismatch for $name", 0x4E4F534A, jsonType)
      val jsonText = String(bytes, 20, jsonLen, Charsets.UTF_8)
      assertTrue("$name must use KHR_draco_mesh_compression", jsonText.contains("KHR_draco_mesh_compression"))
      assertTrue("$name must use KHR_texture_basisu", jsonText.contains("KHR_texture_basisu"))
    }
  }

  @Test
  fun viewerHasSameOriginWasmWorkersStrictCspAndNoBlobWorkerUrls() {
    val viewerDir = ViewerTestBundle.locateViewerDir()
    val indexHtml = ViewerTestBundle.readIndexHtml()
    assertTrue(indexHtml.lines().size < 120)
    assertTrue("CSP must allow wasm-unsafe-eval", indexHtml.contains("'wasm-unsafe-eval'"))
    assertTrue("CSP must lock worker-src 'self'", indexHtml.contains("worker-src 'self';"))
    assertFalse("CSP must never permit blob: workers", indexHtml.contains("worker-src 'self' blob:"))

    val libDir = File(viewerDir, "lib")
    for (fileName in listOf(
      "RGBELoader.js",
      "DRACOLoader.js",
      "KTX2Loader.js",
      "draco_wasm_wrapper.js",
      "draco_decoder.wasm",
      "dracoWorker.js",
      "basis_transcoder.js",
      "basis_transcoder.wasm",
      "ktx2Worker.js"
    )) {
      assertTrue("Missing viewer/lib/$fileName", File(libDir, fileName).isFile)
    }

    assertFalse("DRACOLoader must not spawn blob: workers", File(libDir, "DRACOLoader.js").readText().contains("new Blob("))
    assertFalse("KTX2Loader must not spawn blob: workers", File(libDir, "KTX2Loader.js").readText().contains("new Blob("))

    val srcDir = File(viewerDir, "src")
    for (fileName in listOf("postfx.js", "animePolish.js", "contactShadow.js", "splatSortWorker.js")) {
      assertTrue("Missing viewer/src/$fileName", File(srcDir, fileName).isFile)
    }

    val combined = ViewerTestBundle.readCombinedViewerText()
    assertTrue(combined.contains("renderSceneWithPostFx"))
    assertTrue(combined.contains("THREE.NearestFilter"))
    assertTrue(combined.contains("aSmoothNormal"))
    assertTrue(combined.contains("updateContactShadows"))
    assertTrue(combined.contains("Math.min(window.devicePixelRatio || 1, 2.0)"))
  }

  @Test
  fun gradleNoCompressAndWebViewMimeOverridesCoverWasmKtx2Hdr() {
    val appDir = locateAppDir()
    val gradleText = File(appDir, "build.gradle.kts").readText(Charsets.UTF_8)
    assertTrue(gradleText.contains("\"ktx2\""))
    assertTrue(gradleText.contains("\"hdr\""))
    assertTrue(gradleText.contains("\"wasm\""))

    val viewportText = File(
      appDir,
      "src/main/kotlin/com/joyfulpascal/companion/ui/components/VrmWebViewViewport.kt"
    ).readText(Charsets.UTF_8)
    assertTrue(viewportText.contains("application/wasm"))
    assertTrue(viewportText.contains("image/ktx2"))
    assertTrue(viewportText.contains("model/gltf-binary"))
  }
}
