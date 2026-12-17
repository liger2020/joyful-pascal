package com.joyfulpascal.companion.data

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyPermanentlyInvalidatedException
import android.security.keystore.KeyProperties
import android.util.Log
import java.io.File
import java.security.KeyStore
import java.security.SecureRandom
import java.security.UnrecoverableKeyException
import java.util.Base64
import java.util.concurrent.ConcurrentHashMap
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/**
 * AES-256-GCM authenticated encryption manager backed by AndroidKeyStore.
 *
 * Protects sensitive chat transcripts, pinned memory facts, and companion settings against physical
 * and unauthorized data extraction. Supports seamless backward compatibility for unencrypted legacy
 * records and graceful JVM fallback for local unit test execution.
 */
class CryptoManager(
  private val context: Context? = null,
  private val keyAlias: String = DEFAULT_KEY_ALIAS
) {

  companion object {
    private const val TAG = "CryptoManager"
    const val DEFAULT_KEY_ALIAS = "miyuki_companion_master_key"
    private const val ANDROID_KEYSTORE = "AndroidKeyStore"
    private const val TRANSFORMATION = "AES/GCM/NoPadding"
    private const val GCM_IV_LENGTH_BYTES = 12
    private const val GCM_TAG_LENGTH_BITS = 128
    const val ENCRYPTION_PREFIX = "enc:v1:"
    private const val LEGACY_JVM_KEY_FILE = ".jvm_crypto_key"

    private val fallbackKeys = ConcurrentHashMap<String, SecretKey>()

    internal fun isPermanentKeyCorruption(error: Throwable): Boolean {
      var cur: Throwable? = error
      while (cur != null) {
        if (cur is UnrecoverableKeyException || cur is KeyPermanentlyInvalidatedException) {
          return true
        }
        cur = cur.cause
      }
      return false
    }
  }

  private val secureRandom = SecureRandom()

  @Volatile
  private var cachedKey: SecretKey? = null

  init {
    cleanupLegacyJvmKeyFile()
  }

  private fun cleanupLegacyJvmKeyFile() {
    val dir = context?.filesDir ?: return
    runCatching {
      val legacyFile = File(dir, LEGACY_JVM_KEY_FILE)
      if (legacyFile.exists()) {
        legacyFile.delete()
      }
    }
  }

  private val isAndroidKeyStoreAvailable: Boolean by lazy {
    try {
      val ks = KeyStore.getInstance(ANDROID_KEYSTORE)
      ks.load(null)
      true
    } catch (_: Throwable) {
      false
    }
  }

  /**
   * Retrieves the existing AES-256 key from AndroidKeyStore, or generates a new one.
   */
  @Synchronized
  fun getOrCreateKey(): SecretKey {
    cachedKey?.let { return it }

    val key = if (context != null) {
      check(isAndroidKeyStoreAvailable) { "AndroidKeyStore is unavailable when Context is provided" }
      getOrCreateAndroidKeyStoreKey()
    } else if (isAndroidKeyStoreAvailable) {
      getOrCreateAndroidKeyStoreKey()
    } else {
      getOrCreateJvmFallbackKey()
    }
    cachedKey = key
    return key
  }

  private fun getOrCreateAndroidKeyStoreKey(): SecretKey {
    val keyStore = KeyStore.getInstance(ANDROID_KEYSTORE).apply { load(null) }
    val existingKey = retrieveExistingKeyOrThrowTransient(
      containsAlias = { keyStore.containsAlias(keyAlias) },
      loadKey = { keyStore.getKey(keyAlias, null) as? SecretKey },
      deleteEntry = { keyStore.deleteEntry(keyAlias) }
    )

    if (existingKey != null) {
      return existingKey
    }

    val keyGenerator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, ANDROID_KEYSTORE)
    val keyGenSpec = KeyGenParameterSpec.Builder(
      keyAlias,
      KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT
    )
      .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
      .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
      .setKeySize(256)
      .build()

    keyGenerator.init(keyGenSpec)
    return keyGenerator.generateKey()
  }

  /**
   * Retrieves an existing key entry safely. Only deletes and rotates the alias when the error is
   * permanent corruption ([UnrecoverableKeyException] / [KeyPermanentlyInvalidatedException]);
   * transient Keymaster/KeyStore failures are rethrown so existing user data is never wiped.
   */
  internal fun retrieveExistingKeyOrThrowTransient(
    containsAlias: () -> Boolean,
    loadKey: () -> SecretKey?,
    deleteEntry: () -> Unit
  ): SecretKey? {
    if (!containsAlias()) {
      return null
    }
    return try {
      val key = loadKey()
      if (key == null) {
        runCatching { deleteEntry() }
      }
      key
    } catch (e: Exception) {
      if (isPermanentKeyCorruption(e)) {
        safeLogW(TAG, "AndroidKeyStore key permanently invalidated/unrecoverable; rotating alias", e)
        runCatching { deleteEntry() }
        null
      } else {
        safeLogW(TAG, "Transient AndroidKeyStore error; preserving existing key alias", e)
        throw e
      }
    }
  }

  /**
   * In-memory fallback key provider for JVM unit tests where AndroidKeyStore
   * is not provided by the mockable Android runtime.
   */
  private fun getOrCreateJvmFallbackKey(): SecretKey {
    return fallbackKeys.computeIfAbsent(keyAlias) {
      val rawBytes = ByteArray(32)
      secureRandom.nextBytes(rawBytes)
      SecretKeySpec(rawBytes, "AES")
    }
  }

  /**
   * Checks whether the given string has the authenticated encryption prefix.
   */
  fun isEncrypted(data: String): Boolean {
    return data.startsWith(ENCRYPTION_PREFIX)
  }

  /**
   * Fail-closed AES-256-GCM encryption for UTF-8 strings.
   * Returns null if encryption cannot be performed and NEVER returns raw plaintext.
   */
  fun encryptOrNull(plaintext: String): String? {
    return try {
      val key = getOrCreateKey()
      val cipher = Cipher.getInstance(TRANSFORMATION)
      cipher.init(Cipher.ENCRYPT_MODE, key)
      val iv = cipher.iv // 12-byte initialization vector
      val cipherText = cipher.doFinal(plaintext.toByteArray(Charsets.UTF_8))

      val combined = ByteArray(iv.size + cipherText.size)
      System.arraycopy(iv, 0, combined, 0, iv.size)
      System.arraycopy(cipherText, 0, combined, iv.size, cipherText.size)

      val encoded = Base64.getEncoder().encodeToString(combined)
      ENCRYPTION_PREFIX + encoded
    } catch (e: Exception) {
      safeLogW(TAG, "Fail-closed string encryption failed", e)
      null
    }
  }

  /**
   * Fail-closed AES-256-GCM encryption for UTF-8 strings.
   * Throws [IllegalStateException] if encryption fails — never falls back to plaintext.
   */
  fun encrypt(plaintext: String): String {
    return encryptOrNull(plaintext)
      ?: throw IllegalStateException("Fail-closed encryption failed: encryption key unavailable")
  }

  /**
   * Decrypts an authenticated ciphertext formatted with "enc:v1:" prefix.
   *
   * If the ciphertext does not start with "enc:v1:", it is assumed to be unencrypted legacy
   * data and returned as-is for backward compatibility.
   *
   * @param ciphertext Encrypted ciphertext or legacy plaintext string.
   * @return Decrypted UTF-8 plaintext string.
   */
  fun decrypt(ciphertext: String): String {
    if (!isEncrypted(ciphertext)) {
      // Backward compatibility: not encrypted, return as is
      return ciphertext
    }

    return try {
      val base64Payload = ciphertext.substring(ENCRYPTION_PREFIX.length)
      val combined = Base64.getDecoder().decode(base64Payload)

      if (combined.size < GCM_IV_LENGTH_BYTES + (GCM_TAG_LENGTH_BITS / 8)) {
        safeLogW(TAG, "Ciphertext payload is shorter than minimum IV + auth tag length")
        return ciphertext
      }

      val iv = ByteArray(GCM_IV_LENGTH_BYTES)
      System.arraycopy(combined, 0, iv, 0, GCM_IV_LENGTH_BYTES)

      val encryptedDataLength = combined.size - GCM_IV_LENGTH_BYTES
      val encryptedData = ByteArray(encryptedDataLength)
      System.arraycopy(combined, GCM_IV_LENGTH_BYTES, encryptedData, 0, encryptedDataLength)

      val key = getOrCreateKey()
      val cipher = Cipher.getInstance(TRANSFORMATION)
      val spec = GCMParameterSpec(GCM_TAG_LENGTH_BITS, iv)
      cipher.init(Cipher.DECRYPT_MODE, key, spec)

      val plainBytes = cipher.doFinal(encryptedData)
      String(plainBytes, Charsets.UTF_8)
    } catch (e: Exception) {
      safeLogW(TAG, "Decryption failed; returning ciphertext as fallback", e)
      ciphertext
    }
  }

  /**
   * Fail-closed AES-256-GCM encryption for binary payloads (e.g., Photo Diary JPEGs).
   * Returns null on error and NEVER falls back to returning unencrypted plaintext bytes.
   */
  fun encryptBytes(plainBytes: ByteArray): ByteArray? {
    return try {
      val key = getOrCreateKey()
      val cipher = Cipher.getInstance(TRANSFORMATION)
      cipher.init(Cipher.ENCRYPT_MODE, key)
      val iv = cipher.iv
      val cipherText = cipher.doFinal(plainBytes)
      val combined = ByteArray(iv.size + cipherText.size)
      System.arraycopy(iv, 0, combined, 0, iv.size)
      System.arraycopy(cipherText, 0, combined, iv.size, cipherText.size)
      combined
    } catch (e: Exception) {
      safeLogW(TAG, "Fail-closed byte encryption failed", e)
      null
    }
  }

  /**
   * Fail-closed AES-256-GCM decryption for binary payloads.
   * Returns null on tampered, truncated, or invalid payloads.
   */
  fun decryptBytes(cipherBytes: ByteArray): ByteArray? {
    if (cipherBytes.size < GCM_IV_LENGTH_BYTES + (GCM_TAG_LENGTH_BITS / 8)) {
      safeLogW(TAG, "Encrypted byte payload shorter than minimum IV + auth tag length")
      return null
    }
    return try {
      val iv = ByteArray(GCM_IV_LENGTH_BYTES)
      System.arraycopy(cipherBytes, 0, iv, 0, GCM_IV_LENGTH_BYTES)
      val encryptedDataLength = cipherBytes.size - GCM_IV_LENGTH_BYTES
      val encryptedData = ByteArray(encryptedDataLength)
      System.arraycopy(cipherBytes, GCM_IV_LENGTH_BYTES, encryptedData, 0, encryptedDataLength)
      val key = getOrCreateKey()
      val cipher = Cipher.getInstance(TRANSFORMATION)
      val spec = GCMParameterSpec(GCM_TAG_LENGTH_BITS, iv)
      cipher.init(Cipher.DECRYPT_MODE, key, spec)
      cipher.doFinal(encryptedData)
    } catch (e: Exception) {
      safeLogW(TAG, "Fail-closed byte decryption failed", e)
      null
    }
  }

  private fun safeLogW(tag: String, message: String, throwable: Throwable? = null) {
    try {
      if (throwable != null) {
        Log.w(tag, message, throwable)
      } else {
        Log.w(tag, message)
      }
    } catch (_: Throwable) {
      System.err.println("[$tag] WARN: $message ${throwable?.message ?: ""}")
    }
  }
}
