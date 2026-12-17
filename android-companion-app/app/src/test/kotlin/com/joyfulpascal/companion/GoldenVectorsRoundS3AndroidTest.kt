package com.joyfulpascal.companion

import com.joyfulpascal.companion.ai.ManagedPdfTextExtractor
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import java.io.File
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.boolean
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.long
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class GoldenVectorsRoundS3AndroidTest {

  private val json = Json { ignoreUnknownKeys = true }

  private fun resolveGoldenDir(): File {
    val candidates = listOf(
      File("../tests/golden"),
      File("../../tests/golden"),
      File("tests/golden")
    )
    return candidates.firstOrNull { it.isDirectory }
      ?: error("Could not locate shared tests/golden directory from ${File(".").absolutePath}")
  }

  @Test
  fun testSharedGoldenVectors_pdfAndLanMergeMatchManifest() {
    val goldenDir = resolveGoldenDir()
    val manifest = json.parseToJsonElement(File(goldenDir, "golden_manifest.json").readText()).jsonObject

    // 1. Shared .pdf fixture (uncompressed + FlateDecode Tj/TJ streams)
    val pdfSpec = manifest["pdf"]!!.jsonObject
    val pdfBytes = File(goldenDir, pdfSpec["file"]!!.jsonPrimitive.content).readBytes()
    val extracted = ManagedPdfTextExtractor.tryExtractText(pdfBytes).getOrThrow()
    for (subEl in pdfSpec["expectedSubstrings"]!!.jsonArray) {
      val sub = subEl.jsonPrimitive.content
      assertTrue("Missing expected golden PDF substring '$sub' in '$extracted'", extracted.contains(sub))
    }

    // 2. Shared LAN merge fixture (identical local/remote DTOs as Desktop C# test)
    val lanSpec = manifest["lanMerge"]!!.jsonObject
    val lanRoot = json.parseToJsonElement(File(goldenDir, lanSpec["file"]!!.jsonPrimitive.content).readText()).jsonObject
    val localBundle = json.decodeFromJsonElement(CompanionSyncBundle.serializer(), lanRoot["local"]!!)
    val remoteBundle = json.decodeFromJsonElement(CompanionSyncBundle.serializer(), lanRoot["remote"]!!)
    val expected = lanRoot["expected"]!!.jsonObject

    val (merged, report) = LanSyncMergeEngine.mergeBundles(localBundle, remoteBundle)

    assertEquals(expected["adoptedRemoteSettings"]!!.jsonPrimitive.boolean, report.adoptedRemoteSettings)
    assertEquals(expected["exportedAtMs"]!!.jsonPrimitive.long, merged.exportedAtMs)
    assertEquals(expected["weatherPreset"]!!.jsonPrimitive.content, merged.settings.weatherPreset)
    assertEquals(expected["memoryBlockCount"]!!.jsonPrimitive.int, merged.memoryBlocks.size)
    assertEquals(expected["pinnedCount"]!!.jsonPrimitive.int, merged.pinnedMemories.size)

    val expectedChatIds = expected["chatIdsOrdered"]!!.jsonArray.map { it.jsonPrimitive.content }
    assertEquals(expectedChatIds, merged.chatHistory.map { it.id })

    val expectedFocus = expected["focusByDate"]!!.jsonObject.mapValues { it.value.jsonPrimitive.int }
    val actualFocus = merged.resolveDailyFocusHistory().associate { it.dateIso to it.focusMinutes }
    assertEquals(expectedFocus, actualFocus)
  }
}
