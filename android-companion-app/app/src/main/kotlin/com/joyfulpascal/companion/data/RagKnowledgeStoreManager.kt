package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import androidx.core.content.edit
import kotlin.math.floor
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Encrypted SharedPreferences store for local RAG study documents, chunks, quiz stats,
 * and remote Desktop RAG document summaries.
 */
internal class RagKnowledgeStoreManager(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any
) {

  companion object {
    private const val TAG = "RagKnowledgeStoreManager"
    const val KEY_RAG_KNOWLEDGE_STORE_ENCRYPTED = "rag_knowledge_store_encrypted"
    const val MAX_RAG_DOCUMENTS = 16
    const val MAX_RAG_CHUNKS = 400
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

        val cleanChunks = ArrayList<RagChunk>(raw.chunks.size)
        for (rc in raw.chunks) {
          if (totalChunks >= MAX_RAG_CHUNKS) break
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

  fun loadStore(): RagKnowledgeStore = synchronized(repoLock) { loadStoreLocked() }

  internal fun loadStoreLocked(): RagKnowledgeStore {
    val encrypted = prefs.getString(KEY_RAG_KNOWLEDGE_STORE_ENCRYPTED, null) ?: return RagKnowledgeStore()
    return runCatching {
      val decrypted = cryptoManager.decrypt(encrypted)
      if (cryptoManager.isEncrypted(decrypted)) {
        RagKnowledgeStore()
      } else {
        sanitizeStore(json.decodeFromString<RagKnowledgeStore>(decrypted))
      }
    }.getOrElse { e ->
      safeRepoLogW(TAG, "Failed to decode encrypted RAG knowledge store; returning empty store", e)
      RagKnowledgeStore()
    }
  }

  fun saveStore(store: RagKnowledgeStore): RagKnowledgeStore = synchronized(repoLock) {
    saveStoreLocked(store)
  }

  internal fun encryptStoreOrThrow(store: RagKnowledgeStore): Pair<RagKnowledgeStore, String> {
    val safe = sanitizeStore(store)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for RagKnowledgeStore")
    return safe to encrypted
  }

  internal fun saveStoreLocked(store: RagKnowledgeStore): RagKnowledgeStore {
    val safe = sanitizeStore(store)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
    if (encrypted == null) {
      safeRepoLogW(TAG, "Refusing to persist plaintext RAG knowledge store: encryption unavailable")
      return safe
    }
    prefs.edit { putString(KEY_RAG_KNOWLEDGE_STORE_ENCRYPTED, encrypted) }
    return safe
  }

  fun updateStore(transform: (RagKnowledgeStore) -> RagKnowledgeStore): RagKnowledgeStore = synchronized(repoLock) {
    val current = loadStoreLocked()
    saveStoreLocked(transform(current))
  }
}
