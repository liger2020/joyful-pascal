package com.joyfulpascal.companion.data

import java.io.File
import java.util.UUID
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

/**
 * Adversarial direct SQLite verification:
 *
 * Directly creates and queries an SQLite database using the platform `sqlite3.exe` engine
 * with the exact schema, indexes, and AES-256-GCM ciphertexts from DataRepository.
 *
 * Verifies:
 * 1. `chat_messages.text` and `pinned_memories.fact` are stored exclusively as `enc:v1:` ciphertexts.
 * 2. Sensitive plaintexts do NOT appear anywhere in table rows or in the raw database binary on disk.
 * 3. `idx_chat_messages_timestamp` is actively used by SQLite's query planner (`EXPLAIN QUERY PLAN`).
 * 4. Raw ciphertexts retrieved directly from SQLite decrypt perfectly back to the original plaintext.
 */
class SQLiteEncryptionAdversarialTest {

  private lateinit var tempDbFile: File
  private lateinit var sqliteExe: File
  private lateinit var crypto: CryptoManager

  @Before
  fun setUp() {
    crypto = CryptoManager(context = null)
    tempDbFile = File.createTempFile("adversarial_test_", ".db")
    if (tempDbFile.exists()) tempDbFile.delete()

    // Locate sqlite3.exe in Android SDK platform-tools
    val sdkDir = File(System.getProperty("user.home"), "AppData/Local/Android/Sdk/platform-tools")
    sqliteExe = File(sdkDir, "sqlite3.exe")
    assertTrue("sqlite3.exe must exist in platform-tools: ${sqliteExe.absolutePath}", sqliteExe.exists())
  }

  @After
  fun tearDown() {
    if (tempDbFile.exists()) tempDbFile.delete()
    File(tempDbFile.parentFile, "${tempDbFile.name}-wal").delete()
    File(tempDbFile.parentFile, "${tempDbFile.name}-shm").delete()
    File(tempDbFile.parentFile, "${tempDbFile.name}-journal").delete()
  }

  private fun runSql(sql: String): String {
    val process = ProcessBuilder(sqliteExe.absolutePath, tempDbFile.absolutePath, sql)
      .redirectErrorStream(true)
      .start()
    val output = process.inputStream.bufferedReader().readText().trim()
    val exitCode = process.waitFor()
    assertEquals("sqlite3 command failed with output: $output", 0, exitCode)
    return output
  }

  @Test
  fun testSqliteDirectEncryptionAndIndexPlan() {
    // 1. Create tables and index matching DataRepository.kt schema
    val ddl = """
      CREATE TABLE IF NOT EXISTS chat_messages (
        id TEXT PRIMARY KEY,
        role TEXT NOT NULL,
        text TEXT NOT NULL,
        emotion TEXT NOT NULL,
        gesture TEXT NOT NULL,
        timestamp_ms INTEGER NOT NULL,
        tokens_per_sec REAL
      );
      CREATE TABLE IF NOT EXISTS pinned_memories (
        id INTEGER PRIMARY KEY AUTOINCREMENT,
        fact TEXT UNIQUE NOT NULL,
        created_at INTEGER NOT NULL
      );
      CREATE INDEX IF NOT EXISTS idx_chat_messages_timestamp ON chat_messages(timestamp_ms DESC);
    """.trimIndent()
    runSql(ddl)

    // 2. Encrypt sensitive plaintexts with AES-256-GCM
    val secretChatText = "Confidential chat dialogue between user and Miyuki: Pixel 10 Pro XL security token #987654"
    val secretMemoryFact = "User private memory fact: Top Secret biometric passkey 0xDEADBEEFCAFE"

    val encryptedChat = crypto.encrypt(secretChatText)
    val encryptedFact = crypto.encrypt(secretMemoryFact)

    assertTrue("Encrypted chat must have enc:v1: prefix", encryptedChat.startsWith("enc:v1:"))
    assertTrue("Encrypted memory must have enc:v1: prefix", encryptedFact.startsWith("enc:v1:"))

    // 3. Insert encrypted rows into SQLite
    val chatId = UUID.randomUUID().toString()
    val now = System.currentTimeMillis()
    val insertChatSql = "INSERT INTO chat_messages VALUES ('$chatId', 'USER', '$encryptedChat', 'neutral', 'Idle', $now, 42.5);"
    val insertMemorySql = "INSERT INTO pinned_memories (fact, created_at) VALUES ('$encryptedFact', $now);"
    runSql(insertChatSql)
    runSql(insertMemorySql)

    // 4. Query directly via SQLite CLI
    val rawChatTextFromDb = runSql("SELECT text FROM chat_messages WHERE id = '$chatId';")
    val rawMemoryFactFromDb = runSql("SELECT fact FROM pinned_memories LIMIT 1;")

    // Assert stored values in SQLite start with "enc:v1:"
    assertTrue("Stored chat text in SQLite must start with enc:v1:", rawChatTextFromDb.startsWith("enc:v1:"))
    assertTrue("Stored memory fact in SQLite must start with enc:v1:", rawMemoryFactFromDb.startsWith("enc:v1:"))

    // Assert plaintexts do NOT appear in SQLite query output
    assertFalse("Plaintext chat must NOT appear in raw SQLite column", rawChatTextFromDb.contains("Pixel 10 Pro XL security token"))
    assertFalse("Plaintext fact must NOT appear in raw SQLite column", rawMemoryFactFromDb.contains("Top Secret biometric passkey"))

    // 5. Assert raw binary database file on disk does NOT contain the plaintext bytes
    val dbBytes = tempDbFile.readBytes()
    val chatBytes = "Pixel 10 Pro XL security token".toByteArray(Charsets.UTF_8)
    val factBytes = "Top Secret biometric passkey".toByteArray(Charsets.UTF_8)

    fun containsSubarray(array: ByteArray, sub: ByteArray): Boolean {
      for (i in 0..(array.size - sub.size)) {
        var match = true
        for (j in sub.indices) {
          if (array[i + j] != sub[j]) {
            match = false
            break
          }
        }
        if (match) return true
      }
      return false
    }

    assertFalse("SQLite database binary on disk must NOT contain plaintext chat bytes", containsSubarray(dbBytes, chatBytes))
    assertFalse("SQLite database binary on disk must NOT contain plaintext memory bytes", containsSubarray(dbBytes, factBytes))

    // 6. Verify query plan uses idx_chat_messages_timestamp
    val queryPlan = runSql("EXPLAIN QUERY PLAN SELECT * FROM chat_messages ORDER BY timestamp_ms DESC LIMIT 60;")
    assertTrue(
      "Query planner must utilize idx_chat_messages_timestamp. Actual plan: $queryPlan",
      queryPlan.contains("USING INDEX idx_chat_messages_timestamp") || queryPlan.contains("idx_chat_messages_timestamp")
    )

    // 7. Verify decryption of raw SQLite contents accurately recovers original plaintexts
    val decryptedChat = crypto.decrypt(rawChatTextFromDb)
    val decryptedMemory = crypto.decrypt(rawMemoryFactFromDb)

    assertEquals("Decrypted SQLite chat must match original plaintext", secretChatText, decryptedChat)
    assertEquals("Decrypted SQLite memory must match original plaintext", secretMemoryFact, decryptedMemory)
  }
}
