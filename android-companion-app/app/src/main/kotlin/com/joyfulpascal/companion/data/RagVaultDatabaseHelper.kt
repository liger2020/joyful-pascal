package com.joyfulpascal.companion.data

import android.content.ContentValues
import android.content.Context
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteOpenHelper
import com.joyfulpascal.companion.ai.QuantizedVector
import com.joyfulpascal.companion.ai.StudyConceptGraph
import com.joyfulpascal.companion.ai.StudyDenseVectorMath
import java.util.concurrent.atomic.AtomicInteger
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Round 3 (#10 / U11) dedicated encrypted SQLite Study Vault (`rag_study_vault.db`)
 * configured with WAL mode (`PRAGMA synchronous = NORMAL`, `wal_autocheckpoint = 200`),
 * normalized tables for up to 1,000 docs / 25,000 chunks, fail-closed AES-256-GCM encryption
 * on every sensitive text/vector payload, and automatic exclusion from Android backup via
 * `<exclude domain="database" path="." />` in backup_rules.xml & data_extraction_rules.xml.
 *
 * Gracefully detects pure-JVM unit tests (where Android SQLiteOpenHelper throws "not mocked")
 * so callers fall back seamlessly to encrypted sharded SharedPreferences.
 */
internal enum class VaultPersistResult {
  PERSISTED,
  SQLITE_UNAVAILABLE,
  ENCRYPTION_FAILED
}

internal data class PreparedRagSqliteSync(
  val encMeta: String,
  val encFsrsCards: List<Pair<FsrsCardState, String>>
)

internal data class RagSqliteSyncSnapshot(
  val encMeta: String?,
  val encFsrsCards: List<Triple<String, String, String>>
)

internal class RagVaultDatabaseHelper(
  context: Context,
  private val json: Json,
  private val cryptoManager: CryptoManager
) : SQLiteOpenHelper(context, DATABASE_NAME, null, DATABASE_VERSION) {

  companion object {
    const val DATABASE_NAME = "rag_study_vault.db"
    const val DATABASE_VERSION = 1
    private const val TAG = "RagVaultDatabaseHelper"

    private const val META_KEY_STATE = "vault_meta"

    internal fun configureWalPragmas(
      enableWal: () -> Unit,
      execSql: (String) -> Unit,
      queryAndStep: (String) -> Unit
    ) {
      enableWal()
      val syncPragma = "PRAGMA synchronous = ${ChatAndMemoryStore.SQLITE_SYNCHRONOUS_MODE}"
      runCatching { execSql(syncPragma) }.onFailure { queryAndStep(syncPragma) }
      val checkpointPragma = "PRAGMA wal_autocheckpoint = ${ChatAndMemoryStore.SQLITE_WAL_AUTOCHECKPOINT_PAGES}"
      runCatching { execSql(checkpointPragma) }.onFailure { queryAndStep(checkpointPragma) }
    }

    internal fun deleteReplacedDocumentChildren(
      deleteFn: (table: String, whereClause: String, whereArgs: Array<String>) -> Unit,
      docId: String
    ) {
      val args = arrayOf(docId)
      deleteFn("rag_chunks", "doc_id = ?", args)
      deleteFn("rag_chunk_vectors", "doc_id = ?", args)
    }
  }

  private val closeCount = AtomicInteger(0)

  internal fun closeCountForTest(): Int = closeCount.get()

  override fun close() {
    closeCount.incrementAndGet()
    runCatching { super.close() }
  }

  @Volatile var hadEncryptedReadFailure: Boolean = false
    private set

  @Serializable
  private data class VaultMetaPayload(
    val version: Int = 2,
    val ragChatContextEnabled: Boolean = true,
    val quizCorrectCount: Int = 0,
    val quizTotalCount: Int = 0,
    val syncedRemoteSummaries: List<RagDocumentSummary> = emptyList()
  )

  @Serializable
  private data class DocHeaderPayload(
    val docId: String = "",
    val fileName: String = "",
    val contentHash: String = "",
    val sourceKind: String = "txt",
    val charCount: Int = 0,
    val chunkCount: Int = 0,
    val indexedAtMs: Long = 0L
  )

  override fun onConfigure(db: SQLiteDatabase) {
    super.onConfigure(db)
    runCatching {
      configureWalPragmas(
        enableWal = { db.enableWriteAheadLogging() },
        execSql = { sql -> db.execSQL(sql) },
        queryAndStep = { sql -> db.rawQuery(sql, null).use { it.moveToFirst() } }
      )
    }.onFailure { err ->
      if (err.message?.contains("not mocked", ignoreCase = true) != true) {
        safeRepoLogW(TAG, "Failed configuring WAL on $DATABASE_NAME", err)
      }
    }
  }

  override fun onCreate(db: SQLiteDatabase) {
    db.execSQL(
      """
      CREATE TABLE IF NOT EXISTS rag_meta (
        meta_key TEXT PRIMARY KEY,
        payload_enc TEXT NOT NULL
      )
      """.trimIndent()
    )
    db.execSQL(
      """
      CREATE TABLE IF NOT EXISTS rag_documents (
        doc_id TEXT PRIMARY KEY,
        content_hash TEXT NOT NULL,
        chunk_count INTEGER NOT NULL,
        indexed_at_ms INTEGER NOT NULL,
        metadata_enc TEXT NOT NULL
      )
      """.trimIndent()
    )
    db.execSQL(
      """
      CREATE TABLE IF NOT EXISTS rag_chunks (
        chunk_id TEXT PRIMARY KEY,
        doc_id TEXT NOT NULL,
        chunk_index INTEGER NOT NULL,
        payload_enc TEXT NOT NULL
      )
      """.trimIndent()
    )
    db.execSQL("CREATE INDEX IF NOT EXISTS idx_rag_chunks_doc ON rag_chunks(doc_id, chunk_index)")
    db.execSQL(
      """
      CREATE TABLE IF NOT EXISTS rag_chunk_vectors (
        chunk_id TEXT PRIMARY KEY,
        doc_id TEXT NOT NULL,
        dim INTEGER NOT NULL,
        vector_enc BLOB NOT NULL
      )
      """.trimIndent()
    )
    db.execSQL("CREATE INDEX IF NOT EXISTS idx_rag_vectors_doc ON rag_chunk_vectors(doc_id)")
    db.execSQL(
      """
      CREATE TABLE IF NOT EXISTS rag_concept_graph (
        graph_id INTEGER PRIMARY KEY,
        payload_enc TEXT NOT NULL
      )
      """.trimIndent()
    )
    db.execSQL(
      """
      CREATE TABLE IF NOT EXISTS rag_fsrs_cards (
        card_key TEXT PRIMARY KEY,
        doc_id TEXT NOT NULL,
        payload_enc TEXT NOT NULL
      )
      """.trimIndent()
    )
  }

  override fun onUpgrade(db: SQLiteDatabase, oldVersion: Int, newVersion: Int) {
    onCreate(db)
  }

  override fun onDowngrade(db: SQLiteDatabase, oldVersion: Int, newVersion: Int) {
    // Non-destructive no-op to protect encrypted study vault across builds
  }

  private fun openWritableOrNull(): SQLiteDatabase? {
    return try {
      writableDatabase
    } catch (e: RuntimeException) {
      if (e.message?.contains("not mocked", ignoreCase = true) != true) {
        safeRepoLogW(TAG, "Unable to open $DATABASE_NAME", e)
      }
      null
    }
  }

  fun isSqliteOperational(): Boolean = openWritableOrNull() != null

  fun checkpointWalPassive(): Boolean {
    val db = openWritableOrNull() ?: return false
    return runCatching {
      db.rawQuery("PRAGMA wal_checkpoint(PASSIVE)", null).use { it.moveToFirst() }
      true
    }.getOrElse { false }
  }

  /**
   * Loads the full [RagKnowledgeStore] from encrypted SQLite tables, or returns null when
   * SQLite is not mocked (JVM tests) or uninitialized (so legacy migration can run).
   */
  fun loadStoreOrNull(): RagKnowledgeStore? {
    val db = openWritableOrNull() ?: return null
    return runCatching {
      var sawEncryptedRow = false
      var failedDecrypt = false
      var meta: VaultMetaPayload? = null
      db.rawQuery("SELECT payload_enc FROM rag_meta WHERE meta_key = ?", arrayOf(META_KEY_STATE)).use { cur ->
        if (cur.moveToFirst()) {
          sawEncryptedRow = true
          val dec = cryptoManager.decrypt(cur.getString(0))
          if (cryptoManager.isEncrypted(dec)) {
            failedDecrypt = true
          } else {
            runCatching { meta = json.decodeFromString<VaultMetaPayload>(dec) }.onFailure { failedDecrypt = true }
          }
        }
      }

      val headers = ArrayList<DocHeaderPayload>()
      db.rawQuery("SELECT metadata_enc FROM rag_documents ORDER BY indexed_at_ms ASC, doc_id ASC", null).use { cur ->
        while (cur.moveToNext()) {
          sawEncryptedRow = true
          val dec = cryptoManager.decrypt(cur.getString(0))
          if (cryptoManager.isEncrypted(dec)) {
            failedDecrypt = true
          } else {
            runCatching { headers.add(json.decodeFromString<DocHeaderPayload>(dec)) }.onFailure { failedDecrypt = true }
          }
        }
      }

      // C-4: Never silently return empty/null and allow a subsequent save to DELETE all rows on transient Keystore failure!
      if (sawEncryptedRow && failedDecrypt && meta == null && headers.isEmpty()) {
        hadEncryptedReadFailure = true
        safeRepoLogW(TAG, "Encrypted rows exist in $DATABASE_NAME but failed decryption; locking vault against destructive overwrite.")
        return null
      }

      if (meta == null && headers.isEmpty()) {
        hadEncryptedReadFailure = false
        return null
      }

      val chunksByDoc = HashMap<String, ArrayList<RagChunk>>(headers.size)
      db.rawQuery("SELECT doc_id, payload_enc FROM rag_chunks ORDER BY doc_id ASC, chunk_index ASC", null).use { cur ->
        while (cur.moveToNext()) {
          val docId = cur.getString(0)
          val dec = cryptoManager.decrypt(cur.getString(1))
          if (!cryptoManager.isEncrypted(dec)) {
            runCatching {
              val chunk = json.decodeFromString<RagChunk>(dec)
              chunksByDoc.getOrPut(docId) { ArrayList() }.add(chunk)
            }
          }
        }
      }

      val fsrsCards = ArrayList<FsrsCardState>()
      db.rawQuery("SELECT payload_enc FROM rag_fsrs_cards", null).use { cur ->
        while (cur.moveToNext()) {
          val dec = cryptoManager.decrypt(cur.getString(0))
          if (!cryptoManager.isEncrypted(dec)) {
            runCatching { fsrsCards.add(json.decodeFromString<FsrsCardState>(dec)) }
          }
        }
      }

      val docs = headers.map { h ->
        val list = chunksByDoc[h.docId] ?: emptyList()
        RagDocumentRecord(
          docId = h.docId,
          fileName = h.fileName,
          contentHash = h.contentHash,
          sourceKind = h.sourceKind,
          charCount = h.charCount,
          chunkCount = list.size,
          indexedAtMs = h.indexedAtMs,
          chunks = list
        )
      }

      hadEncryptedReadFailure = false
      val m = meta ?: VaultMetaPayload()
      RagKnowledgeStoreManager.sanitizeStore(
        RagKnowledgeStore(
          version = m.version,
          ragChatContextEnabled = m.ragChatContextEnabled,
          quizCorrectCount = m.quizCorrectCount,
          quizTotalCount = m.quizTotalCount,
          documents = docs,
          syncedRemoteSummaries = m.syncedRemoteSummaries,
          fsrsCards = fsrsCards
        )
      )
    }.getOrNull()
  }

  /**
   * Atomically persists [safe] to encrypted SQLite tables using fail-closed AES-256-GCM.
   * Returns a tri-state [VaultPersistResult] so callers never silently mistake encryption failures
   * for successful persistence (H-1) and never wipe rows after a transient decrypt failure (C-4).
   */
  fun saveStoreIfAvailable(safe: RagKnowledgeStore): VaultPersistResult {
    val db = openWritableOrNull() ?: return VaultPersistResult.SQLITE_UNAVAILABLE
    if (hadEncryptedReadFailure) {
      safeRepoLogW(TAG, "Refusing destructive SQLite vault write while transient Keystore decrypt lock is active.")
      return VaultPersistResult.ENCRYPTION_FAILED
    }

    // Fail-closed: pre-encrypt metadata before touching the database
    val metaPayload = VaultMetaPayload(
      version = safe.version,
      ragChatContextEnabled = safe.ragChatContextEnabled,
      quizCorrectCount = safe.quizCorrectCount,
      quizTotalCount = safe.quizTotalCount,
      syncedRemoteSummaries = safe.syncedRemoteSummaries
    )
    val encMeta = cryptoManager.encryptOrNull(json.encodeToString(metaPayload)) ?: run {
      safeRepoLogW(TAG, "Fail-closed: refusing to write unencrypted vault metadata to $DATABASE_NAME")
      return VaultPersistResult.ENCRYPTION_FAILED
    }

    val existingFingerprints = HashMap<String, Pair<String, Int>>()
    runCatching {
      db.rawQuery("SELECT doc_id, content_hash, chunk_count FROM rag_documents", null).use { cur ->
        while (cur.moveToNext()) {
          existingFingerprints[cur.getString(0)] = cur.getString(1) to cur.getInt(2)
        }
      }
    }

    val activeIds = safe.documents.mapTo(HashSet(safe.documents.size)) { it.docId }
    val removedIds = existingFingerprints.keys.filter { it !in activeIds }

    val docsToWrite = ArrayList<Triple<RagDocumentRecord, String, List<Pair<RagChunk, String>>>>()
    for (doc in safe.documents) {
      val prev = existingFingerprints[doc.docId]
      if (prev != null && prev.first == doc.contentHash && prev.second == doc.chunks.size) continue
      val header = DocHeaderPayload(
        docId = doc.docId,
        fileName = doc.fileName,
        contentHash = doc.contentHash,
        sourceKind = doc.sourceKind,
        charCount = doc.charCount,
        chunkCount = doc.chunks.size,
        indexedAtMs = doc.indexedAtMs
      )
      val encHeader = cryptoManager.encryptOrNull(json.encodeToString(header)) ?: run {
        safeRepoLogW(TAG, "Fail-closed: encryption failed for doc header ${doc.docId}")
        return VaultPersistResult.ENCRYPTION_FAILED
      }
      val encChunks = ArrayList<Pair<RagChunk, String>>(doc.chunks.size)
      for (ch in doc.chunks) {
        val encCh = cryptoManager.encryptOrNull(json.encodeToString(ch)) ?: run {
          safeRepoLogW(TAG, "Fail-closed: encryption failed for chunk ${ch.chunkId}")
          return VaultPersistResult.ENCRYPTION_FAILED
        }
        encChunks.add(ch to encCh)
      }
      docsToWrite.add(Triple(doc, encHeader, encChunks))
    }

    val encFsrs = ArrayList<Pair<FsrsCardState, String>>(safe.fsrsCards.size)
    for (card in safe.fsrsCards) {
      val encCard = cryptoManager.encryptOrNull(json.encodeToString(card)) ?: run {
        safeRepoLogW(TAG, "Fail-closed: encryption failed for FSRS card ${card.cardKey}")
        return VaultPersistResult.ENCRYPTION_FAILED
      }
      encFsrs.add(card to encCard)
    }

    db.beginTransaction()
    try {
      val metaCv = ContentValues().apply {
        put("meta_key", META_KEY_STATE)
        put("payload_enc", encMeta)
      }
      db.insertWithOnConflict("rag_meta", null, metaCv, SQLiteDatabase.CONFLICT_REPLACE)

      for (remId in removedIds) {
        db.delete("rag_documents", "doc_id = ?", arrayOf(remId))
        db.delete("rag_chunks", "doc_id = ?", arrayOf(remId))
        db.delete("rag_chunk_vectors", "doc_id = ?", arrayOf(remId))
      }

      for ((doc, encHeader, encChunks) in docsToWrite) {
        val docCv = ContentValues().apply {
          put("doc_id", doc.docId)
          put("content_hash", doc.contentHash)
          put("chunk_count", doc.chunks.size)
          put("indexed_at_ms", doc.indexedAtMs)
          put("metadata_enc", encHeader)
        }
        db.insertWithOnConflict("rag_documents", null, docCv, SQLiteDatabase.CONFLICT_REPLACE)
        deleteReplacedDocumentChildren(
          { table, whereClause, whereArgs -> db.delete(table, whereClause, whereArgs) },
          doc.docId
        )
        for ((ch, encCh) in encChunks) {
          val chCv = ContentValues().apply {
            put("chunk_id", ch.chunkId)
            put("doc_id", doc.docId)
            put("chunk_index", ch.chunkIndex)
            put("payload_enc", encCh)
          }
          db.insertWithOnConflict("rag_chunks", null, chCv, SQLiteDatabase.CONFLICT_REPLACE)
        }
      }

      db.delete("rag_fsrs_cards", null, null)
      for ((card, encCard) in encFsrs) {
        val fcCv = ContentValues().apply {
          put("card_key", card.cardKey)
          put("doc_id", card.docId)
          put("payload_enc", encCard)
        }
        db.insertWithOnConflict("rag_fsrs_cards", null, fcCv, SQLiteDatabase.CONFLICT_REPLACE)
      }

      db.setTransactionSuccessful()
      return VaultPersistResult.PERSISTED
    } finally {
      db.endTransaction()
    }
  }

  /**
   * C-3: Pre-encrypts ONLY synced RAG metadata (`syncedRemoteSummaries`) and `fsrsCards` in Phase 1
   * of LAN sync so Phase 3 atomically updates `rag_study_vault.db` without touching local docs/chunks.
   */
  fun prepareSyncedMetadataAndFsrsOrNull(safe: RagKnowledgeStore): PreparedRagSqliteSync? {
    if (openWritableOrNull() == null) return null
    if (hadEncryptedReadFailure) {
      throw IllegalStateException("Refusing LAN sync SQLite RAG update while transient Keystore decrypt lock is active.")
    }
    val metaPayload = VaultMetaPayload(
      version = safe.version,
      ragChatContextEnabled = safe.ragChatContextEnabled,
      quizCorrectCount = safe.quizCorrectCount,
      quizTotalCount = safe.quizTotalCount,
      syncedRemoteSummaries = safe.syncedRemoteSummaries
    )
    val encMeta = cryptoManager.encryptOrNull(json.encodeToString(metaPayload))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for synced RAG metadata.")
    val encFsrs = ArrayList<Pair<FsrsCardState, String>>(safe.fsrsCards.size)
    for (card in safe.fsrsCards) {
      val enc = cryptoManager.encryptOrNull(json.encodeToString(card))
        ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for synced FSRS card.")
      encFsrs.add(card to enc)
    }
    return PreparedRagSqliteSync(encMeta, encFsrs)
  }

  fun commitPreparedSyncMetadataAndFsrs(prepared: PreparedRagSqliteSync) {
    val db = openWritableOrNull() ?: return
    db.beginTransaction()
    try {
      val metaCv = ContentValues().apply {
        put("meta_key", META_KEY_STATE)
        put("payload_enc", prepared.encMeta)
      }
      db.insertWithOnConflict("rag_meta", null, metaCv, SQLiteDatabase.CONFLICT_REPLACE)
      db.delete("rag_fsrs_cards", null, null)
      for ((card, encCard) in prepared.encFsrsCards) {
        val fcCv = ContentValues().apply {
          put("card_key", card.cardKey)
          put("doc_id", card.docId)
          put("payload_enc", encCard)
        }
        db.insertWithOnConflict("rag_fsrs_cards", null, fcCv, SQLiteDatabase.CONFLICT_REPLACE)
      }
      db.setTransactionSuccessful()
    } finally {
      db.endTransaction()
    }
  }

  fun snapshotSyncMetadataAndFsrsOrNull(): RagSqliteSyncSnapshot? {
    val db = openWritableOrNull() ?: return null
    return runCatching {
      var encMeta: String? = null
      db.rawQuery("SELECT payload_enc FROM rag_meta WHERE meta_key = ?", arrayOf(META_KEY_STATE)).use { cur ->
        if (cur.moveToFirst()) encMeta = cur.getString(0)
      }
      val cards = ArrayList<Triple<String, String, String>>()
      db.rawQuery("SELECT card_key, doc_id, payload_enc FROM rag_fsrs_cards", null).use { cur ->
        while (cur.moveToNext()) {
          cards.add(Triple(cur.getString(0), cur.getString(1), cur.getString(2)))
        }
      }
      RagSqliteSyncSnapshot(encMeta, cards)
    }.getOrNull()
  }

  fun restoreSyncMetadataAndFsrs(snapshot: RagSqliteSyncSnapshot) {
    val db = openWritableOrNull() ?: return
    db.beginTransaction()
    try {
      if (snapshot.encMeta == null) {
        db.delete("rag_meta", "meta_key = ?", arrayOf(META_KEY_STATE))
      } else {
        val metaCv = ContentValues().apply {
          put("meta_key", META_KEY_STATE)
          put("payload_enc", snapshot.encMeta)
        }
        db.insertWithOnConflict("rag_meta", null, metaCv, SQLiteDatabase.CONFLICT_REPLACE)
      }
      db.delete("rag_fsrs_cards", null, null)
      for ((cardKey, docId, encCard) in snapshot.encFsrsCards) {
        val fcCv = ContentValues().apply {
          put("card_key", cardKey)
          put("doc_id", docId)
          put("payload_enc", encCard)
        }
        db.insertWithOnConflict("rag_fsrs_cards", null, fcCv, SQLiteDatabase.CONFLICT_REPLACE)
      }
      db.setTransactionSuccessful()
    } finally {
      db.endTransaction()
    }
  }

  fun saveDocumentVectorsIfAvailable(docId: String, vectors: Map<String, QuantizedVector>): VaultPersistResult {
    val db = openWritableOrNull() ?: return VaultPersistResult.SQLITE_UNAVAILABLE
    val encryptedRows = ArrayList<Triple<String, Int, ByteArray>>(vectors.size)
    for ((chunkId, qvec) in vectors) {
      val blob = StudyDenseVectorMath.serializeVectorBlob(qvec)
      val encBlob = cryptoManager.encryptBytes(blob) ?: run {
        safeRepoLogW(TAG, "Fail-closed: vector encryption failed for $docId/$chunkId")
        return VaultPersistResult.ENCRYPTION_FAILED
      }
      encryptedRows.add(Triple(chunkId, qvec.values.size, encBlob))
    }
    db.beginTransaction()
    try {
      db.delete("rag_chunk_vectors", "doc_id = ?", arrayOf(docId))
      for ((chunkId, dim, encBlob) in encryptedRows) {
        val cv = ContentValues().apply {
          put("chunk_id", chunkId)
          put("doc_id", docId)
          put("dim", dim)
          put("vector_enc", encBlob)
        }
        db.insertWithOnConflict("rag_chunk_vectors", null, cv, SQLiteDatabase.CONFLICT_REPLACE)
      }
      db.setTransactionSuccessful()
      return VaultPersistResult.PERSISTED
    } finally {
      db.endTransaction()
    }
  }

  fun loadDocumentVectorsOrNull(docId: String): Map<String, QuantizedVector>? {
    val db = openWritableOrNull() ?: return null
    return runCatching {
      val out = HashMap<String, QuantizedVector>()
      db.rawQuery("SELECT chunk_id, vector_enc FROM rag_chunk_vectors WHERE doc_id = ?", arrayOf(docId)).use { cur ->
        while (cur.moveToNext()) {
          val cid = cur.getString(0)
          val enc = cur.getBlob(1) ?: continue
          val plain = cryptoManager.decryptBytes(enc) ?: continue
          val q = StudyDenseVectorMath.deserializeVectorBlob(plain) ?: continue
          out[cid] = q
        }
      }
      out
    }.getOrNull()
  }

  fun saveConceptGraphIfAvailable(graph: StudyConceptGraph): VaultPersistResult {
    val db = openWritableOrNull() ?: return VaultPersistResult.SQLITE_UNAVAILABLE
    val enc = cryptoManager.encryptOrNull(json.encodeToString(graph)) ?: run {
      safeRepoLogW(TAG, "Fail-closed: concept graph encryption failed")
      return VaultPersistResult.ENCRYPTION_FAILED
    }
    val cv = ContentValues().apply {
      put("graph_id", 1)
      put("payload_enc", enc)
    }
    db.insertWithOnConflict("rag_concept_graph", null, cv, SQLiteDatabase.CONFLICT_REPLACE)
    return VaultPersistResult.PERSISTED
  }
}
