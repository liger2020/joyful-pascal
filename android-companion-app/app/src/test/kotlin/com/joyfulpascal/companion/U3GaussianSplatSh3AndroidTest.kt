package com.joyfulpascal.companion

import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CreatorPackStoreManager
import com.joyfulpascal.companion.sync.LanMeshProtocol
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import java.io.File
import java.security.MessageDigest
import java.util.Base64
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class U3GaussianSplatSh3AndroidTest {

  private fun repoRoot(): File {
    var dir = File(System.getProperty("user.dir") ?: ".").canonicalFile
    repeat(6) {
      if (File(dir, "tests/golden/u3_gsplat_sh3_spz_glb_vectors.json").isFile) return dir
      dir = dir.parentFile ?: return@repeat
    }
    throw IllegalStateException("Could not locate repo root from ${System.getProperty("user.dir")}")
  }

  private fun loadU3Golden(): kotlinx.serialization.json.JsonObject {
    val file = File(repoRoot(), "tests/golden/u3_gsplat_sh3_spz_glb_vectors.json")
    assertTrue("Missing U3 golden vectors file", file.isFile)
    return Json.parseToJsonElement(file.readText(Charsets.UTF_8)).jsonObject
  }

  @Test
  fun validateSpzV3Sh3AndKhrGaussianSplattingGlb_acceptsValidAndRejectsMalicious() {
    val root = loadU3Golden()
    val fx = root["fixtures"]!!.jsonObject

    val spzBytes = Base64.getDecoder().decode(fx["spzV3Sh3AntialiasBase64"]!!.jsonPrimitive.content)
    val spzRes = CreatorPackStoreManager.validateSpzBytes(spzBytes)
    assertTrue("SPZ v3 SH3 golden fixture must pass validation: ${spzRes.exceptionOrNull()}", spzRes.isSuccess)
    assertEquals(fx["spzV3ExpectedPoints"]!!.jsonPrimitive.int, spzRes.getOrThrow())

    val rawGlb = Base64.getDecoder().decode(fx["khrGsplatRawSh3GlbBase64"]!!.jsonPrimitive.content)
    val rawRes = CreatorPackStoreManager.validateKhrGaussianSplatGlbBytes(rawGlb)
    assertTrue("KHR_gaussian_splatting raw SH3 GLB must pass validation: ${rawRes.exceptionOrNull()}", rawRes.isSuccess)

    val spz2Glb = Base64.getDecoder().decode(fx["khrGsplatSpz2GlbBase64"]!!.jsonPrimitive.content)
    val spz2Res = CreatorPackStoreManager.validateKhrGaussianSplatGlbBytes(spz2Glb)
    assertTrue("KHR_gaussian_splatting_compression_spz_2 GLB must pass validation: ${spz2Res.exceptionOrNull()}", spz2Res.isSuccess)

    val evilGlb = Base64.getDecoder().decode(fx["maliciousExternalUriGlbBase64"]!!.jsonPrimitive.content)
    val evilRes = CreatorPackStoreManager.validateKhrGaussianSplatGlbBytes(evilGlb)
    assertTrue("External URI GLB must be rejected", evilRes.isFailure)

    val nonSplatGlb = Base64.getDecoder().decode(fx["nonSplatMeshGlbBase64"]!!.jsonPrimitive.content)
    val nonSplatRes = CreatorPackStoreManager.validateKhrGaussianSplatGlbBytes(nonSplatGlb)
    assertTrue("Standard non-splat mesh GLB must be rejected", nonSplatRes.isFailure)
  }

  @Test
  fun criticSecurityRegressions_rejectsGltfSpz2Bomb_BufferConfusion_Overflow_EmptyPrim_AndDeepJson() {
    val root = loadU3Golden()
    val fx = root["fixtures"]!!.jsonObject
    val validSpzBytes = Base64.getDecoder().decode(fx["spzV3Sh3AntialiasBase64"]!!.jsonPrimitive.content)

    // 1. C2: .gltf with KHR_gaussian_splatting_compression_spz_2 embedded gzip bomb (>64 MB uncompressed) must fail!
    val bombBaos = java.io.ByteArrayOutputStream()
    java.util.zip.GZIPOutputStream(bombBaos).use { gz ->
      val zeros = ByteArray(1024 * 1024)
      repeat(66) { gz.write(zeros) }
    }
    val bombBytes = bombBaos.toByteArray()
    val bombB64 = Base64.getEncoder().encodeToString(bombBytes)
    val gltfBomb = """{"asset":{"version":"2.0"},"extensionsUsed":["KHR_gaussian_splatting","KHR_gaussian_splatting_compression_spz_2"],"buffers":[{"byteLength":${bombBytes.size},"uri":"data:application/octet-stream;base64,$bombB64"}],"bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":${bombBytes.size}}],"meshes":[{"primitives":[{"mode":0,"attributes":{},"extensions":{"KHR_gaussian_splatting":{"extensions":{"KHR_gaussian_splatting_compression_spz_2":{"bufferView":0}}}}}]}]}"""
    assertTrue(
      ".gltf SPZ2 gzip bomb must be rejected",
      CreatorPackStoreManager.validateKhrGaussianSplatGltfBytes(gltfBomb.toByteArray(Charsets.UTF_8)).isFailure
    )

    // 2. C2: Buffer-confusion attack (buffers[0]=valid BIN, buffers[1]=bad data URI, bufferView.buffer=1) must fail!
    val badSpzB64 = Base64.getEncoder().encodeToString(ByteArray(32) { 0x42 })
    val confusionJson = """{"asset":{"version":"2.0"},"extensionsUsed":["KHR_gaussian_splatting","KHR_gaussian_splatting_compression_spz_2"],"buffers":[{"byteLength":${validSpzBytes.size}},{"byteLength":32,"uri":"data:application/octet-stream;base64,$badSpzB64"}],"bufferViews":[{"buffer":1,"byteOffset":0,"byteLength":32}],"meshes":[{"primitives":[{"mode":0,"attributes":{},"extensions":{"KHR_gaussian_splatting_compression_spz_2":{"bufferView":0}}}]}]}"""
    val jsonBytes = confusionJson.toByteArray(Charsets.UTF_8).let { b ->
      val pad = (4 - (b.size % 4)) % 4
      b + ByteArray(pad) { 0x20 }
    }
    val binBytes = validSpzBytes.let { b ->
      val pad = (4 - (b.size % 4)) % 4
      b + ByteArray(pad)
    }
    val glbBuf = java.nio.ByteBuffer.allocate(12 + 8 + jsonBytes.size + 8 + binBytes.size)
      .order(java.nio.ByteOrder.LITTLE_ENDIAN)
      .putInt(0x46546C67).putInt(2).putInt(12 + 8 + jsonBytes.size + 8 + binBytes.size)
      .putInt(jsonBytes.size).putInt(0x4E4F534A).put(jsonBytes)
      .putInt(binBytes.size).putInt(0x004E4942).put(binBytes)
      .array()
    assertTrue(
      "Buffer-confusion GLB pointing SPZ2 to buffers[1] must be rejected",
      CreatorPackStoreManager.validateKhrGaussianSplatGlbBytes(glbBuf).isFailure
    )

    // 3. C2: byteOffset int32 overflow (4294967296) & empty KHR primitive without POSITION must fail!
    val overflowGltf = """{"asset":{"version":"2.0"},"buffers":[{"byteLength":16,"uri":"data:application/octet-stream;base64,AAAAAAAAAAAAAAAAAAAAAA=="}],"bufferViews":[{"buffer":0,"byteOffset":4294967296,"byteLength":16}],"meshes":[{"primitives":[{"extensions":{"KHR_gaussian_splatting_compression_spz_2":{"bufferView":0}}}]}]}"""
    assertTrue(CreatorPackStoreManager.validateKhrGaussianSplatGltfBytes(overflowGltf.toByteArray(Charsets.UTF_8)).isFailure)

    val emptyPrimGltf = """{"asset":{"version":"2.0"},"buffers":[{"byteLength":12,"uri":"data:application/octet-stream;base64,AAAAAAAAAAAAAAAA"}],"meshes":[{"primitives":[{"extensions":{"KHR_gaussian_splatting":{}}}]}]}"""
    assertTrue(CreatorPackStoreManager.validateKhrGaussianSplatGltfBytes(emptyPrimGltf.toByteArray(Charsets.UTF_8)).isFailure)

    // 4. C3: Deeply nested JSON (10,000 brackets) rejected cleanly without StackOverflowError
    val deepJson = "{\"a\":" + "[".repeat(10000) + "]".repeat(10000) + "}"
    assertTrue(CreatorPackStoreManager.validateKhrGaussianSplatGltfBytes(deepJson.toByteArray(Charsets.UTF_8)).isFailure)
  }

  @Test
  fun customSplatUrlsAndLanMeshFileNames_supportGlbGltfSpzAndBlockTraversal() {
    val prefix = MiyukiBridgeScriptBuilder.CUSTOM_SPLAT_URL_PREFIX
    assertTrue(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("${prefix}cozy_sh3.spz"))
    assertTrue(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("${prefix}cozy_sh3.glb"))
    assertTrue(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("${prefix}cozy_sh3.gltf"))
    assertTrue(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("${prefix}legacy.splat"))
    assertTrue(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("${prefix}legacy.ply"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("${prefix}../escape.glb"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("${prefix}evil.glb?x=1"))
    assertFalse(MiyukiBridgeScriptBuilder.isValidCustomSplatUrl("${prefix}script.html"))

    assertTrue(LanMeshProtocol.isSafeAssetFileName("room_sh3.glb", LanMeshProtocol.ASSET_SPLAT_ROOM))
    assertTrue(LanMeshProtocol.isSafeAssetFileName("room_sh3.gltf", LanMeshProtocol.ASSET_SPLAT_ROOM))
    assertTrue(LanMeshProtocol.isSafeAssetFileName("room_sh3.spz", LanMeshProtocol.ASSET_SPLAT_ROOM))
    assertFalse(LanMeshProtocol.isSafeAssetFileName("../evil.glb", LanMeshProtocol.ASSET_SPLAT_ROOM))
    assertTrue(".glb" in CreatorPackStoreManager.ALLOWED_EXTENSIONS)
    assertTrue(".gltf" in CreatorPackStoreManager.ALLOWED_EXTENSIONS)
  }

  @Test
  fun protectedAndroidContracts_vrmSha256_viewModelLineCap_andSettingsCount_remainIntact() {
    val root = repoRoot()
    val vrmFile = File(root, "android-companion-app/app/src/main/assets/models/shiba_miyuki.vrm")
    assertTrue(vrmFile.isFile)
    val digest = MessageDigest.getInstance("SHA-256").digest(vrmFile.readBytes())
      .joinToString("") { "%02X".format(it) }
    assertEquals(
      "2E8F9167B3EE90798D320153CFCF7FF5BE99801754484D160BB50B8273D031FF",
      digest
    )

    val vmFile = File(
      root,
      "android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreenViewModel.kt"
    )
    assertTrue("MainScreenViewModel.kt must remain < 1,350 lines", vmFile.readLines().size < 1350)
    assertEquals(24, CompanionSettings.serializer().descriptor.elementsCount)
  }
}
