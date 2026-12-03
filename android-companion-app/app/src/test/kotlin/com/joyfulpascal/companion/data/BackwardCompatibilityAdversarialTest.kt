package com.joyfulpascal.companion.data

import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

/**
 * Empirical adversarial verification tests for Milestone 2:
 * 1. Backward compatibility: ensure plaintext messages, legacy JSON settings, and corrupt payloads are read without crashing.
 * 2. Settings serialization/deserialization resilience with unknown or missing keys.
 * 3. Edge-case and adversarial ciphertext handling.
 */
class BackwardCompatibilityAdversarialTest {

  private lateinit var crypto: CryptoManager
  private val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  @Before
  fun setUp() {
    crypto = CryptoManager(context = null)
  }

  @Test
  fun testPlaintextMessagesPassThroughDecryptWithoutCrashing() {
    val legacyMessages = listOf(
      "",
      "Hello, world!",
      "Simple user message from version 1",
      "Special characters: !@#$%^&*()_+-=[]{}|;':\",./<>?`~",
      "Newlines\nand\r\ntabs\tand backslashes \\",
      "Emojis & Unicode: 柴犬深雪 🌸✨ 🤖 📱 (Google Pixel 10 Pro XL)",
      "Text starting with partial prefix: enc: or enc:v or enc:v2:",
      "SQL injection payload: ' OR '1'='1' -- DROP TABLE chat_messages;",
      "JSON formatted payload: {\"role\":\"USER\",\"text\":\"Hello\"}",
      "Zero byte character: Hello\u0000World"
    )

    for (legacy in legacyMessages) {
      assertFalse("Legacy plaintext should not be detected as encrypted: $legacy", crypto.isEncrypted(legacy))
      val decrypted = crypto.decrypt(legacy)
      assertEquals("Legacy plaintext must pass through decrypt unmodified", legacy, decrypted)
    }
  }

  @Test
  fun testAdversarialMalformedEncryptedPrefixesDoNotCrash() {
    val malformedInputs = listOf(
      "enc:v1:", // Exact prefix only
      "enc:v1:not-base64-at-all!@#$", // Invalid base64
      "enc:v1:   ", // Whitespace only after prefix
      "enc:v1:AAAA", // Valid base64, but 3 bytes (shorter than 28-byte minimum)
      "enc:v1:dGVzdA==", // Valid base64 for "test" (4 bytes)
      "enc:v1:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" // 30 zero bytes (fails AES-GCM auth tag verification)
    )

    for (malformed in malformedInputs) {
      assertTrue("Should be detected as encrypted by prefix: $malformed", crypto.isEncrypted(malformed))
      val result = runCatching { crypto.decrypt(malformed) }
      assertTrue("Decryption of malformed input must not throw exception: $malformed", result.isSuccess)
      assertNotNull("Result should not be null", result.getOrNull())
    }
  }

  @Test
  fun testLegacySettingsJsonDeserialization() {
    // 1. Minimal legacy settings with missing fields
    val minimalJson = """{"characterName":"Miyuki"}"""
    val settings1 = json.decodeFromString<CompanionSettings>(minimalJson)
    assertEquals("Miyuki", settings1.characterName)
    assertEquals(0.65f, settings1.temperature, 0.001f) // Default preserved
    assertTrue(settings1.ttsEnabled) // Default preserved

    // 2. Legacy settings with unknown/deprecated fields (ignoreUnknownKeys check)
    val legacyWithExtraFields = """
      {
        "characterName": "Miyuki V9.1",
        "temperature": 0.7,
        "legacyUnusedFeature": true,
        "deprecatedCounter": 42
      }
    """.trimIndent()
    val settings2 = json.decodeFromString<CompanionSettings>(legacyWithExtraFields)
    assertEquals("Miyuki V9.1", settings2.characterName)
    assertEquals(0.7f, settings2.temperature, 0.001f)

    // 3. Settings roundtrip through encryption and decryption
    val originalSettings = CompanionSettings(
      characterName = "Custom Miyuki",
      temperature = 0.85f,
      ttsEnabled = false,
      speechRate = 1.15f
    )
    val encodedJson = json.encodeToString(originalSettings)
    val encrypted = crypto.encrypt(encodedJson)
    assertTrue("Encrypted settings must start with enc:v1:", encrypted.startsWith("enc:v1:"))

    val decryptedJson = crypto.decrypt(encrypted)
    val restoredSettings = json.decodeFromString<CompanionSettings>(decryptedJson)
    assertEquals(originalSettings, restoredSettings)
  }

  @Test
  fun testLegacyPlaintextSettingsTreatedAsPlaintext() {
    val legacySettingsJson = json.encodeToString(CompanionSettings(characterName = "LegacyMiyuki"))
    // Ensure decrypting legacy plaintext json directly returns the json without corruption
    val decrypted = crypto.decrypt(legacySettingsJson)
    assertEquals("Plaintext JSON must pass through decrypt unmodified", legacySettingsJson, decrypted)
    val parsed = json.decodeFromString<CompanionSettings>(decrypted)
    assertEquals("LegacyMiyuki", parsed.characterName)
  }
}
