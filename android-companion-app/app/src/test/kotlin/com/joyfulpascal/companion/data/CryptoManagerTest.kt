package com.joyfulpascal.companion.data

import java.util.Base64
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

/**
 * Adversarial empirical tests for CryptoManager (AES-256-GCM authenticated encryption).
 */
class CryptoManagerTest {

  private lateinit var crypto: CryptoManager

  @Before
  fun setUp() {
    crypto = CryptoManager(context = null)
  }

  @Test
  fun testEncryptionKeyIs256BitAes() {
    val key = crypto.getOrCreateKey()
    assertEquals("AES", key.algorithm)
    assertEquals(32, key.encoded.size) // 32 bytes = 256 bits
  }

  @Test
  fun testEncryptionProducesEncV1Prefix() {
    val plaintext = "Hello Miyuki! Testing AES-256-GCM encryption."
    val encrypted = crypto.encrypt(plaintext)
    assertTrue("Ciphertext must start with enc:v1: prefix", encrypted.startsWith("enc:v1:"))
    assertTrue("isEncrypted must return true", crypto.isEncrypted(encrypted))
  }

  @Test
  fun testRandomIvEnsuresDistinctCiphertextsForIdenticalPlaintext() {
    val plaintext = "Secret memory fact to be encrypted"
    val ciphertexts = (1..10).map { crypto.encrypt(plaintext) }.toSet()
    // Every single encryption must generate a unique 12-byte IV, resulting in 10 unique ciphertexts
    assertEquals("Every encryption of identical plaintext must produce a distinct ciphertext", 10, ciphertexts.size)
  }

  @Test
  fun testRoundtripEncryptionDecryption() {
    val cases = listOf(
      "Standard English sentence with numbers 12345 and punctuation!@#$%",
      "日本語テスト：柴犬深雪 3Dアバターコンパニオン 🌸✨",
      "Multi-line\nconversation\r\nwith\ttabs",
      "{\"role\":\"ASSISTANT\",\"emotion\":\"happy\",\"gesture\":\"Wave\"}",
      "A".repeat(10_000) // 10KB message
    )

    for (case in cases) {
      val encrypted = crypto.encrypt(case)
      assertNotEquals("Ciphertext must not match plaintext", case, encrypted)
      val decrypted = crypto.decrypt(encrypted)
      assertEquals("Decrypted text must match original plaintext", case, decrypted)
    }
  }

  @Test
  fun testEmptyStringEncryption() {
    val encrypted = crypto.encrypt("")
    assertTrue("Empty string encrypted must still have prefix", encrypted.startsWith("enc:v1:"))
    val decrypted = crypto.decrypt(encrypted)
    assertEquals("Decrypted empty string must be empty string", "", decrypted)
  }

  @Test
  fun testBackwardCompatibilityPlaintext() {
    val legacyPlaintext = "Legacy unencrypted message from version 1"
    assertFalse("Legacy text must not be detected as encrypted", crypto.isEncrypted(legacyPlaintext))
    val result = crypto.decrypt(legacyPlaintext)
    assertEquals("Legacy plaintext must pass through decrypt unmodified", legacyPlaintext, result)
  }

  @Test
  fun testTamperedCiphertextFailsAuthenticationTag() {
    val plaintext = "Sensitive user chat log that must not be forged"
    val encrypted = crypto.encrypt(plaintext)

    // Extract Base64 payload and decode
    val base64 = encrypted.removePrefix("enc:v1:")
    val rawBytes = Base64.getDecoder().decode(base64)
    assertTrue("Payload must be >= 28 bytes (12 IV + 16 Tag)", rawBytes.size >= 28)

    // Flip a bit in the ciphertext / auth tag portion
    rawBytes[rawBytes.size - 1] = (rawBytes[rawBytes.size - 1].toInt() xor 0x01).toByte()
    val tamperedBase64 = "enc:v1:" + Base64.getEncoder().encodeToString(rawBytes)

    // Decrypting tampered ciphertext must fail GCM auth tag verification safely
    val result = crypto.decrypt(tamperedBase64)
    assertNotEquals("Decryption of tampered ciphertext must NOT return plaintext", plaintext, result)
    assertEquals("Decryption of tampered ciphertext must fallback to raw input", tamperedBase64, result)
  }

  @Test
  fun testTruncatedPayloadSafelyFails() {
    // Under 28 bytes (12 IV + 16 tag), payload cannot be valid AES-GCM
    val tinyPayload = "enc:v1:" + Base64.getEncoder().encodeToString(ByteArray(10))
    val result = crypto.decrypt(tinyPayload)
    assertEquals("Truncated payload must return fallback without throwing", tinyPayload, result)
  }
}
