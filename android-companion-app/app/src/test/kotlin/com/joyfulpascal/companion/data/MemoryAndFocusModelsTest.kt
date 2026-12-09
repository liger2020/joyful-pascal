package com.joyfulpascal.companion.data

import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class MemoryAndFocusModelsTest {

  private val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  @Test
  fun testMemoryBlockAndDailyFocusBucketRoundTripAndDesktopCamelCaseParity() {
    val block = MemoryBlock(
      id = "mem-01",
      category = MemoryCategory.Projects,
      content = "Building joyful-pascal local companion",
      confidence = 0.92f,
      createdAtMs = 1765300000000L,
      updatedAtMs = 1765300100000L,
      sourceSessionId = "session-1",
      isPinned = true
    )

    val encoded = json.encodeToString(block)
    assertTrue(encoded.contains("\"category\":\"Projects\""))
    assertTrue(encoded.contains("\"sourceSessionId\":\"session-1\""))
    assertTrue(encoded.contains("\"isPinned\":true"))

    val decoded = json.decodeFromString<MemoryBlock>(encoded)
    assertEquals(block, decoded)

    // Parse Desktop camelCase JSON payload directly
    val desktopMemoryJson = """
      {
        "id": "desk-42",
        "category": "Identity",
        "content": "User name is Tatsuya",
        "confidence": 0.95,
        "createdAtMs": 1765300000123,
        "updatedAtMs": 1765300000456,
        "sourceSessionId": "distill-1",
        "isPinned": false,
        "extraUnknownDesktopKey": "ignored"
      }
    """.trimIndent()
    val fromDesktop = json.decodeFromString<MemoryBlock>(desktopMemoryJson)
    assertEquals("desk-42", fromDesktop.id)
    assertEquals(MemoryCategory.Identity, fromDesktop.category)
    assertEquals("User name is Tatsuya", fromDesktop.content)
    assertEquals(0.95f, fromDesktop.confidence, 0.001f)
    assertEquals("distill-1", fromDesktop.sourceSessionId)
    assertFalse(fromDesktop.isPinned)

    // DailyFocusBucket parity
    val bucket = DailyFocusBucket(dateIso = "2026-12-09", focusMinutes = 75, sessions = 3)
    val bucketJson = json.encodeToString(bucket)
    assertTrue(bucketJson.contains("\"dateIso\":\"2026-12-09\""))
    assertTrue(bucketJson.contains("\"focusMinutes\":75"))
    assertTrue(bucketJson.contains("\"sessions\":3"))
    assertEquals(bucket, json.decodeFromString<DailyFocusBucket>(bucketJson))
  }
}
