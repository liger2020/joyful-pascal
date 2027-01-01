package com.joyfulpascal.companion.data

import android.content.Context
import android.content.SharedPreferences
import androidx.core.content.edit
import com.joyfulpascal.companion.ai.QuantizedVector
import com.joyfulpascal.companion.ai.StudyConceptGraph
import com.joyfulpascal.companion.ai.StudyVaultCaps
import kotlin.math.floor
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Round 3 (#10 / U11) encrypted Study Vault manager backing up to 1,000 docs / 25,000 chunks:
 * - On Pixel/Android devices: persists fail-closed AES-256-GCM rows inside WAL-enabled SQLite
 *   (`rag_study_vault.db`, automatically excluded from Android backup), transparently migrating
 *   any legacy SharedPreferences blob on first load.
 * - In pure-JVM unit tests (where Android SQLiteOpenHelper is unmocked): persists fail-closed
 *   encrypted sharded doc entries + encrypted manifest under SharedPreferences (`enc:v1:`).
 */
internal class RagKnowledgeStoreManager(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any,
  context: Context? = null
) {

  private val sqliteVault: RagVaultDatabaseHelper? = context?.let { RagVaultDatabaseHelper(it, json, cryptoManager) }
  private val jvmVectorCache = HashMap<String, Map<String, QuantizedVector>>()
  private val persistedShardFingerprints = HashMap<String, Pair<String, Int>>()
  @Volatile private var prefsDecryptBlocked: Boolean = false

  @Serializable
  private data class ShardedPrefsManifest(
    val version: Int = 2,
    val sharded: Boolean = true,
    val ragChatContextEnabled: Boolean = true,
    val quizCorrectCount: Int = 0,
    val quizTotalCount: Int = 0,
    val docIds: List<String> = emptyList(),
    val syncedRemoteSummaries: List<RagDocumentSummary> = emptyList(),
    val fsrsCards: List<FsrsCardState> = emptyList()
  )

  companion object {
    private const val TAG = "RagKnowledgeStoreManager"
    const val KEY_RAG_KNOWLEDGE_STORE_ENCRYPTED = "rag_knowledge_store_encrypted"
    private const val KEY_RAG_DOC_SHARD_PREFIX = "rag_vault_doc_enc_"
    const val MAX_RAG_DOCUMENTS = StudyVaultCaps.MAX_DOCUMENTS
    const val MAX_RAG_CHUNKS = StudyVaultCaps.MAX_TOTAL_CHUNKS
    const val MAX_CHUNKS_PER_DOCUMENT = StudyVaultCaps.MAX_CHUNKS_PER_DOCUMENT
    const val MAX_DOC_ID_LEN = 64
    const val MAX_FILE_NAME_LEN = 200
    const val MAX_CONTENT_HASH_LEN = 128
    const val MAX_SOURCE_KIND_LEN = 32
    const val MAX_SECTION_HEADING_LEN = 200
    const val MAX_CHUNK_TEXT_LEN = 4000

    internal fun cleanString(raw: String, fallback: String, maxLen: Int, allowNewlines: Boolean): String {
      if (raw.isEmpty()) return fallback
      val sb = StringBuilder(minOf(raw.length, maxLen))
      var i = 0
      while (i < raw.length && sb.length < maxLen) {
        val ch = raw[i]
        if (ch == '\r') {
          if (allowNewlines) {
            if (i + 1 < raw.length && raw[i + 1] == '\n') i++
            sb.append('\n')
          }
          i++
          continue
        }
        if ((ch == '\n' || ch == '\t') && allowNewlines) {
          sb.append(ch)
          i++
          continue
        }
        if (ch.code >= 0x20 && ch.code != 0x7F) {
          sb.append(ch)
        }
        i++
      }
      val trimmed = sb.toString().trim()
      return trimmed.ifEmpty { fallback }
    }

    fun sanitizeSummary(raw: RagDocumentSummary): RagDocumentSummary? {
      val docId = cleanString(raw.docId, "", MAX_DOC_ID_LEN, allowNewlines = false)
      val fileName = cleanString(raw.fileName, "", MAX_FILE_NAME_LEN, allowNewlines = false)
      if (docId.isEmpty() || fileName.isEmpty()) return null
      return RagDocumentSummary(
        docId = docId,
        fileName = fileName,
        contentHash = cleanString(raw.contentHash, "", MAX_CONTENT_HASH_LEN, allowNewlines = false),
        sourceKind = cleanString(raw.sourceKind, "txt", MAX_SOURCE_KIND_LEN, allowNewlines = false),
        chunkCount = raw.chunkCount.coerceIn(0, MAX_RAG_CHUNKS),
        indexedAtMs = raw.indexedAtMs.coerceAtLeast(0L)
      )
    }

    fun sanitizeStore(input: RagKnowledgeStore): RagKnowledgeStore {
      val safeTotalQuiz = input.quizTotalCount.coerceAtLeast(0)
      val safeCorrectQuiz = input.quizCorrectCount.coerceIn(0, safeTotalQuiz)

      val seenDocIds = HashSet<String>()
      val seenHashes = HashSet<String>()
      val cleanDocs = ArrayList<RagDocumentRecord>(minOf(input.documents.size, MAX_RAG_DOCUMENTS))
      var totalChunks = 0

      for (raw in input.documents) {
        if (cleanDocs.size >= MAX_RAG_DOCUMENTS || totalChunks >= MAX_RAG_CHUNKS) break
        val docId = cleanString(raw.docId, "", MAX_DOC_ID_LEN, allowNewlines = false)
        val fileName = cleanString(raw.fileName, "", MAX_FILE_NAME_LEN, allowNewlines = false)
        if (docId.isEmpty() || fileName.isEmpty()) continue
        if (!seenDocIds.add(docId.lowercase())) continue

        val hash = cleanString(raw.contentHash, "", MAX_CONTENT_HASH_LEN, allowNewlines = false)
        if (hash.isNotEmpty() && !seenHashes.add(hash.lowercase())) continue

        val cleanChunks = ArrayList<RagChunk>(minOf(raw.chunks.size, MAX_CHUNKS_PER_DOCUMENT))
        for (rc in raw.chunks) {
          if (cleanChunks.size >= MAX_CHUNKS_PER_DOCUMENT || totalChunks >= MAX_RAG_CHUNKS) break
          val text = cleanString(rc.text, "", MAX_CHUNK_TEXT_LEN, allowNewlines = true)
          if (text.isEmpty()) continue
          val fallbackChunkId = "${docId}_c${cleanChunks.size}".take(MAX_DOC_ID_LEN)
          cleanChunks.add(
            RagChunk(
              chunkId = cleanString(rc.chunkId, fallbackChunkId, MAX_DOC_ID_LEN, allowNewlines = false),
              docId = docId,
              fileName = fileName,
              sectionHeading = cleanString(rc.sectionHeading, "", MAX_SECTION_HEADING_LEN, allowNewlines = false),
              chunkIndex = rc.chunkIndex.coerceAtLeast(0),
              text = text
            )
          )
          totalChunks++
        }

        cleanDocs.add(
          RagDocumentRecord(
            docId = docId,
            fileName = fileName,
            contentHash = hash,
            sourceKind = cleanString(raw.sourceKind, "txt", MAX_SOURCE_KIND_LEN, allowNewlines = false),
            charCount = raw.charCount.coerceAtLeast(0),
            chunkCount = cleanChunks.size,
            indexedAtMs = raw.indexedAtMs.coerceAtLeast(0L),
            chunks = cleanChunks
          )
        )
      }

      val seenRemoteKeys = HashSet<String>()
      val cleanRemote = ArrayList<RagDocumentSummary>(MAX_RAG_DOCUMENTS)
      for (rawSum in input.syncedRemoteSummaries) {
        if (cleanRemote.size >= MAX_RAG_DOCUMENTS) break
        val s = sanitizeSummary(rawSum) ?: continue
        val hashKey = s.contentHash.lowercase()
        val idKey = s.docId.lowercase()
        if ((hashKey.isNotEmpty() && hashKey in seenHashes) || idKey in seenDocIds) continue
        val dedupKey = hashKey.ifEmpty { idKey }
        if (seenRemoteKeys.add(dedupKey)) {
          cleanRemote.add(s)
        }
      }

      val knownDocIds = HashSet<String>(seenDocIds.size + cleanRemote.size)
      knownDocIds.addAll(seenDocIds)
      for (remoteSum in cleanRemote) {
        knownDocIds.add(remoteSum.docId.lowercase())
      }

      val cleanFsrsCards = sanitizeFsrsCards(
        cards = input.fsrsCards,
        allowedDocIds = knownDocIds,
        maxItems = MAX_RAG_CHUNKS
      )

      return RagKnowledgeStore(
        version = input.version.coerceAtLeast(1),
        ragChatContextEnabled = input.ragChatContextEnabled,
        quizCorrectCount = safeCorrectQuiz,
        quizTotalCount = safeTotalQuiz,
        documents = cleanDocs,
        syncedRemoteSummaries = cleanRemote,
        fsrsCards = cleanFsrsCards
      )
    }

    fun sanitizeFsrsCard(rawCard: FsrsCardState): FsrsCardState? {
      val cardKey = cleanString(rawCard.cardKey, "", MAX_DOC_ID_LEN, allowNewlines = false)
      if (cardKey.isEmpty()) return null
      val cardDocId = cleanString(rawCard.docId, "", MAX_DOC_ID_LEN, allowNewlines = false)
      val rawStability = if (rawCard.stabilityDays.isNaN() || rawCard.stabilityDays.isInfinite()) {
        0f
      } else {
        rawCard.stabilityDays.coerceIn(0f, 3650.0f)
      }
      val safeStabilityRounded = (floor(rawStability.toDouble() * 10000.0 + 0.5) / 10000.0).toFloat()
      val safeStability = if (safeStabilityRounded == 0f) 0f else safeStabilityRounded
      val rawDifficulty = if (rawCard.difficulty.isNaN() || rawCard.difficulty.isInfinite()) {
        5.0f
      } else {
        rawCard.difficulty.coerceIn(1.0f, 10.0f)
      }
      val safeDifficulty = (floor(rawDifficulty.toDouble() * 10000.0 + 0.5) / 10000.0).toFloat()
      return FsrsCardState(
        cardKey = cardKey,
        docId = cardDocId,
        stabilityDays = safeStability,
        difficulty = safeDifficulty,
        reps = rawCard.reps.coerceAtLeast(0),
        lapses = rawCard.lapses.coerceAtLeast(0),
        state = normalizeFsrsState(rawCard.state),
        lastReviewUtcMs = rawCard.lastReviewUtcMs.coerceAtLeast(0L),
        dueUtcMs = rawCard.dueUtcMs.coerceAtLeast(0L),
        updatedAtUtcMs = rawCard.updatedAtUtcMs.coerceAtLeast(0L)
      )
    }

    fun sanitizeFsrsCards(
      cards: List<FsrsCardState>,
      allowedDocIds: Set<String>? = null,
      maxItems: Int = MAX_RAG_CHUNKS
    ): List<FsrsCardState> {
      val cap = maxItems.coerceAtLeast(0)
      val allowedLower = allowedDocIds?.mapTo(HashSet(allowedDocIds.size)) { it.lowercase() }
      val seenCardKeys = HashSet<String>()
      val cleanFsrsCards = ArrayList<FsrsCardState>(minOf(cards.size, cap))
      for (rawCard in cards) {
        if (cleanFsrsCards.size >= cap) break
        val clean = sanitizeFsrsCard(rawCard) ?: continue
        if (!seenCardKeys.add(clean.cardKey.lowercase())) continue
        if (allowedLower != null && clean.docId.isNotEmpty() && clean.docId.lowercase() !in allowedLower) {
          continue
        }
        cleanFsrsCards.add(clean)
      }
      return cleanFsrsCards
    }

    internal fun normalizeFsrsState(rawState: String): String = when (rawState.trim().lowercase()) {
      "learning" -> "Learning"
      "review" -> "Review"
      "relearning" -> "Relearning"
      else -> "New"
    }
  }

  val isEncryptedSqliteActive: Boolean
    get() = sqliteVault?.isSqliteOperational() == true

  fun close() = synchronized(repoLock) {
    runCatching { sqliteVault?.close() }
  }

  internal fun sqliteHelperCloseCountForTest(): Int = sqliteVault?.closeCountForTest() ?: 0

  fun checkpointWalPassive(): Boolean = synchronized(repoLock) {
    sqliteVault?.checkpointWalPassive() ?: false
  }

  fun saveDocumentVectors(docId: String, vectors: Map<String, QuantizedVector>) = synchronized(repoLock) {
    val cleanId = cleanString(docId, "", MAX_DOC_ID_LEN, allowNewlines = false)
    if (cleanId.isEmpty()) return@synchronized
    when (sqliteVault?.saveDocumentVectorsIfAvailable(cleanId, vectors) ?: VaultPersistResult.SQLITE_UNAVAILABLE) {
      VaultPersistResult.PERSISTED -> Unit
      VaultPersistResult.ENCRYPTION_FAILED -> safeRepoLogW(TAG, "Refused vector persistence for $cleanId: encryption unavailable")
      VaultPersistResult.SQLITE_UNAVAILABLE -> jvmVectorCache[cleanId] = HashMap(vectors)
    }
  }

  fun loadDocumentVectors(docId: String): Map<String, QuantizedVector>? = synchronized(repoLock) {
    val cleanId = cleanString(docId, "", MAX_DOC_ID_LEN, allowNewlines = false)
    if (cleanId.isEmpty()) return@synchronized null
    sqliteVault?.loadDocumentVectorsOrNull(cleanId) ?: jvmVectorCache[cleanId]
  }

  fun saveConceptGraph(graph: StudyConceptGraph) = synchronized(repoLock) {
    when (sqliteVault?.saveConceptGraphIfAvailable(graph) ?: VaultPersistResult.SQLITE_UNAVAILABLE) {
      VaultPersistResult.PERSISTED -> Unit
      VaultPersistResult.ENCRYPTION_FAILED -> safeRepoLogW(TAG, "Refused concept graph persistence: encryption unavailable")
      VaultPersistResult.SQLITE_UNAVAILABLE -> Unit
    }
  }

  fun loadStore(): RagKnowledgeStore = synchronized(repoLock) { loadStoreLocked() }

  internal fun loadStoreLocked(): RagKnowledgeStore {
    // 1. Prefer encrypted SQLite WAL vault when available on Android
    val fromSqlite = sqliteVault?.loadStoreOrNull()
    if (fromSqlite != null) return fromSqlite
    // C-4: If encrypted rows exist in SQLite but hit transient Keystore failure, refuse falling through
    if (sqliteVault?.hadEncryptedReadFailure == true) return RagKnowledgeStore()

    // 2. Fallback / one-time migration from encrypted SharedPreferences (legacy inline or sharded manifest)
    val encrypted = prefs.getString(KEY_RAG_KNOWLEDGE_STORE_ENCRYPTED, null) ?: run {
      prefsDecryptBlocked = false
      return RagKnowledgeStore()
    }
    var readFailed = false
    val loaded = runCatching {
      val decrypted = cryptoManager.decrypt(encrypted)
      if (cryptoManager.isEncrypted(decrypted)) {
        readFailed = true
        RagKnowledgeStore()
      } else if (decrypted.contains("\"sharded\":true")) {
        val manifest = json.decodeFromString<ShardedPrefsManifest>(decrypted)
        val docs = ArrayList<RagDocumentRecord>(manifest.docIds.size)
        for (docId in manifest.docIds) {
          val encDoc = prefs.getString(KEY_RAG_DOC_SHARD_PREFIX + docId, null) ?: continue
          val decDoc = cryptoManager.decrypt(encDoc)
          if (!cryptoManager.isEncrypted(decDoc)) {
            runCatching { docs.add(json.decodeFromString<RagDocumentRecord>(decDoc)) }
          }
        }
        sanitizeStore(
          RagKnowledgeStore(
            version = manifest.version,
            ragChatContextEnabled = manifest.ragChatContextEnabled,
            quizCorrectCount = manifest.quizCorrectCount,
            quizTotalCount = manifest.quizTotalCount,
            documents = docs,
            syncedRemoteSummaries = manifest.syncedRemoteSummaries,
            fsrsCards = manifest.fsrsCards
          )
        )
      } else {
        sanitizeStore(json.decodeFromString<RagKnowledgeStore>(decrypted))
      }
    }.getOrElse { e ->
      readFailed = true
      safeRepoLogW(TAG, "Failed to decode encrypted RAG knowledge store; locking against destructive overwrite", e)
      RagKnowledgeStore()
    }
    prefsDecryptBlocked = readFailed
    if (readFailed) return loaded

    // Transparently migrate legacy SharedPrefs payload into encrypted SQLite WAL on device
    if (sqliteVault != null && sqliteVault.isSqliteOperational() &&
      (loaded.documents.isNotEmpty() || loaded.fsrsCards.isNotEmpty() || loaded.syncedRemoteSummaries.isNotEmpty())
    ) {
      sqliteVault.saveStoreIfAvailable(loaded)
    }
    return loaded
  }

  fun saveStore(store: RagKnowledgeStore): RagKnowledgeStore = synchronized(repoLock) {
    saveStoreLocked(store)
  }

  /**
   * C-3: Pre-encrypts ONLY the compact sharded manifest (zero monolithic chunk serialization in SharedPrefs!)
   * so LAN sync Phase 2 stays a single lightweight commit() without OOM or clobbering sharded keys.
   */
  internal fun encryptStoreOrThrow(store: RagKnowledgeStore): Pair<RagKnowledgeStore, String> {
    val safe = sanitizeStore(store)
    val manifest = ShardedPrefsManifest(
      version = safe.version,
      sharded = true,
      ragChatContextEnabled = safe.ragChatContextEnabled,
      quizCorrectCount = safe.quizCorrectCount,
      quizTotalCount = safe.quizTotalCount,
      docIds = safe.documents.map { it.docId },
      syncedRemoteSummaries = safe.syncedRemoteSummaries,
      fsrsCards = safe.fsrsCards
    )
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(manifest))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for RagKnowledgeStore manifest")
    return safe to encrypted
  }

  internal fun prepareSqliteSyncOrNull(store: RagKnowledgeStore): PreparedRagSqliteSync? =
    sqliteVault?.prepareSyncedMetadataAndFsrsOrNull(sanitizeStore(store))

  internal fun snapshotSqliteSyncOrNull(): RagSqliteSyncSnapshot? =
    sqliteVault?.snapshotSyncMetadataAndFsrsOrNull()

  internal fun restoreSqliteSyncSnapshot(snapshot: RagSqliteSyncSnapshot) {
    sqliteVault?.restoreSyncMetadataAndFsrs(snapshot)
  }

  internal fun commitSqliteSyncIfPrepared(prepared: PreparedRagSqliteSync?) {
    if (prepared != null) {
      sqliteVault?.commitPreparedSyncMetadataAndFsrs(prepared)
    }
  }

  internal fun saveStoreLocked(store: RagKnowledgeStore): RagKnowledgeStore {
    if (sqliteVault?.hadEncryptedReadFailure == true || prefsDecryptBlocked) {
      safeRepoLogW(TAG, "Refusing destructive RAG vault write while existing encrypted vault failed decryption.")
      return store
    }
    val safe = sanitizeStore(store)
    val activeIds = safe.documents.mapTo(HashSet(safe.documents.size)) { it.docId }
    jvmVectorCache.keys.retainAll(activeIds)
    for (doc in safe.documents) {
      val prev = persistedShardFingerprints[doc.docId]
      if (prev != null && (prev.first != doc.contentHash || prev.second != doc.chunks.size)) {
        jvmVectorCache.remove(doc.docId)
      }
    }

    // 1. Persist to encrypted SQLite WAL when available on Android device
    if (sqliteVault != null) {
      when (sqliteVault.saveStoreIfAvailable(safe)) {
        VaultPersistResult.PERSISTED -> return safe
        VaultPersistResult.ENCRYPTION_FAILED -> {
          safeRepoLogW(TAG, "Fail-closed SQLite vault write refused: encryption unavailable")
          return safe
        }
        VaultPersistResult.SQLITE_UNAVAILABLE -> { /* Fall through to sharded encrypted prefs in pure-JVM tests */ }
      }
    }

    // 2. Sharded encrypted SharedPreferences fallback for JVM unit tests (fast at 1,000 docs / 25,000 chunks!)
    val manifest = ShardedPrefsManifest(
      version = safe.version,
      sharded = true,
      ragChatContextEnabled = safe.ragChatContextEnabled,
      quizCorrectCount = safe.quizCorrectCount,
      quizTotalCount = safe.quizTotalCount,
      docIds = safe.documents.map { it.docId },
      syncedRemoteSummaries = safe.syncedRemoteSummaries,
      fsrsCards = safe.fsrsCards
    )
    val encManifest = cryptoManager.encryptOrNull(json.encodeToString(manifest))
    if (encManifest == null) {
      safeRepoLogW(TAG, "Refusing to persist plaintext RAG knowledge store: encryption unavailable")
      return safe
    }

    val docsToEncrypt = ArrayList<Pair<String, String>>()
    for (doc in safe.documents) {
      val prev = persistedShardFingerprints[doc.docId]
      val shardKey = KEY_RAG_DOC_SHARD_PREFIX + doc.docId
      if (prev != null && prev.first == doc.contentHash && prev.second == doc.chunks.size && prefs.contains(shardKey)) {
        continue
      }
      val encDoc = cryptoManager.encryptOrNull(json.encodeToString(doc)) ?: return safe
      docsToEncrypt.add(shardKey to encDoc)
    }

    val staleIds = persistedShardFingerprints.keys.filter { it !in activeIds }
    prefs.edit {
      putString(KEY_RAG_KNOWLEDGE_STORE_ENCRYPTED, encManifest)
      for ((k, v) in docsToEncrypt) putString(k, v)
      for (rem in staleIds) remove(KEY_RAG_DOC_SHARD_PREFIX + rem)
    }
    for (doc in safe.documents) {
      persistedShardFingerprints[doc.docId] = doc.contentHash to doc.chunks.size
    }
    for (rem in staleIds) persistedShardFingerprints.remove(rem)
    return safe
  }

  fun updateStore(transform: (RagKnowledgeStore) -> RagKnowledgeStore): RagKnowledgeStore = synchronized(repoLock) {
    val current = loadStoreLocked()
    saveStoreLocked(transform(current))
  }
}
