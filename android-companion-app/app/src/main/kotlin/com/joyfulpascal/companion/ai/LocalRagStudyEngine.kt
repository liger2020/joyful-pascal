package com.joyfulpascal.companion.ai

import android.content.Context
import android.net.Uri
import android.provider.OpenableColumns
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.FsrsCardState
import com.joyfulpascal.companion.data.RagChunk
import com.joyfulpascal.companion.data.RagDocumentRecord
import com.joyfulpascal.companion.data.RagKnowledgeStore
import com.joyfulpascal.companion.data.RagKnowledgeStoreManager
import com.joyfulpascal.companion.data.RagQuizCard
import com.joyfulpascal.companion.data.RagSearchHit
import java.io.ByteArrayOutputStream
import java.io.File
import java.security.MessageDigest
import java.util.UUID
import java.util.concurrent.atomic.AtomicInteger
import kotlin.math.ln
import kotlin.math.sqrt
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * 100% offline Local RAG Study Engine matching Desktop LocalRagStudyService.cs:
 * PDF/Markdown/Text/Code ingestion (<=16 MB, <=16 docs, <=400 chunks), SHA-256 dedup,
 * 450-char overlapping heading-aware chunks, hybrid BM25 + char-trigram retrieval,
 * grounded extractive answers, document summaries, and flashcard quiz scoring.
 */
class LocalRagStudyEngine(
  private val repository: DataRepository,
  private val nowMsProvider: () -> Long = { System.currentTimeMillis() }
) {

  companion object {
    const val MAX_FILE_BYTES = 16 * 1024 * 1024
    const val MAX_DOCUMENTS = RagKnowledgeStoreManager.MAX_RAG_DOCUMENTS
    const val MAX_TOTAL_CHUNKS = RagKnowledgeStoreManager.MAX_RAG_CHUNKS
    const val CHUNK_TARGET_CHARS = 450
    const val CHUNK_OVERLAP_CHARS = 80
    const val MIN_CHAT_INJECTION_BM25 = 0.35
    const val MIN_CHAT_INJECTION_TRIGRAM = 0.22
    val ALLOWED_EXTENSIONS = setOf("pdf", "md", "txt", "cs", "kt", "py", "js", "ts", "json", "csv", "xml", "html")
    private val QUERY_STOPWORDS = setOf(
      "the", "and", "for", "are", "you", "how", "hey", "hello", "good", "morning", "evening", "night",
      "today", "this", "that", "with", "from", "have", "has", "had", "what", "when", "where", "which",
      "about", "your", "please", "thanks", "thank", "can", "could", "would", "should", "will", "just",
      "like", "into", "over", "does", "did", "was", "were", "been", "being", "there", "their", "they"
    )
    private val QUIZ_STOPWORDS = setOf(
      "about", "above", "actually", "after", "again", "against", "almost", "already", "also", "although",
      "always", "among", "another", "around", "basically", "because", "before", "being", "below", "between",
      "beyond", "commonly", "completely", "could", "currently", "different", "during", "easily", "especially",
      "essentially", "every", "everything", "example", "examples", "finally", "first", "following", "further",
      "generally", "greatly", "having", "hence", "however", "important", "including", "instead", "largely",
      "mainly", "maybe", "might", "mostly", "nearly", "never", "normally", "often", "other", "otherwise",
      "overall", "particularly", "perhaps", "possibly", "probably", "quickly", "quite", "rather", "really",
      "recently", "simply", "since", "slightly", "slowly", "something", "sometimes", "still", "strongly",
      "their", "there", "therefore", "these", "thing", "things", "those", "though", "through", "together",
      "toward", "towards", "truly", "typically", "under", "unless", "until", "usually", "using", "various",
      "where", "whereas", "whether", "which", "while", "within", "without", "would"
    )
    private val FALLBACK_DISTRACTORS = listOf("Encapsulation", "Polymorphism", "Concurrency", "Normalization", "Backpropagation", "Memoization")
    private val HEADING_LINE_REGEX = Regex("""^(?:#{1,6}\s+(.+)|(?:Chapter|Section)\s+[\w.\-]+[:.\s]*(.*)|(?:\d+(?:\.\d+)*)[.)]\s+([A-Z].{2,64}))$""")
    private val HTML_SCRIPT_STYLE_REGEX = Regex("""<(script|style)\b[^>]*>[\s\S]*?</\1\s*>""", RegexOption.IGNORE_CASE)
    private val HTML_TAG_REGEX = Regex("<[^>]+>")
    private val MULTI_WS_REGEX = Regex("\\s+")

    internal fun stripHtmlSafely(raw: String): String {
      if (raw.isEmpty()) return ""
      val noBlocks = HTML_SCRIPT_STYLE_REGEX.replace(raw, " ")
      return HTML_TAG_REGEX.replace(noBlocks, " ")
    }
  }

  private val quizCursor = AtomicInteger(0)
  private val quizStateLock = Any()
  private var lastQuizFilterDocId: String = ""
  private var lastReviewedCardKey: String = ""

  fun loadStore(): RagKnowledgeStore = repository.loadRagKnowledgeStore()

  fun resetQuizCursor() {
    synchronized(quizStateLock) {
      quizCursor.set(0)
    }
  }

  fun setRagChatContextEnabled(enabled: Boolean): RagKnowledgeStore =
    repository.updateRagKnowledgeStore { it.copy(ragChatContextEnabled = enabled) }

  fun removeDocument(docId: String): Boolean {
    val cleanId = docId.trim()
    if (cleanId.isEmpty()) return false
    var removed = false
    repository.updateRagKnowledgeStore { store ->
      val nextDocs = store.documents.filterNot {
        it.docId.equals(cleanId, ignoreCase = true).also { m -> if (m) removed = true }
      }
      val nextRemote = store.syncedRemoteSummaries.filterNot {
        it.docId.equals(cleanId, ignoreCase = true).also { m -> if (m) removed = true }
      }
      val nextFsrs = store.fsrsCards.filterNot { it.docId.equals(cleanId, ignoreCase = true) }
      store.copy(documents = nextDocs, syncedRemoteSummaries = nextRemote, fsrsCards = nextFsrs)
    }
    return removed
  }

  suspend fun ingestDocumentUri(context: Context, uri: Uri): Result<RagDocumentRecord> = withContext(Dispatchers.IO) {
    runCatching {
      var displayName = uri.lastPathSegment?.substringAfterLast('/')?.takeIf { '.' in it } ?: "study_note.txt"
      runCatching {
        context.contentResolver.query(uri, null, null, null, null)?.use { c ->
          val idx = c.getColumnIndex(OpenableColumns.DISPLAY_NAME)
          if (idx >= 0 && c.moveToFirst()) c.getString(idx)?.takeIf { it.isNotBlank() }?.let { displayName = it }
        }
      }
      val bytes = context.contentResolver.openInputStream(uri)?.use { input ->
        val out = ByteArrayOutputStream(); val buf = ByteArray(16384); var total = 0
        while (true) {
          val read = input.read(buf); if (read < 0) break
          total += read; if (total > MAX_FILE_BYTES) throw IllegalArgumentException("Selected study file exceeds 16 MB limit.")
          out.write(buf, 0, read)
        }
        out.toByteArray()
      } ?: throw IllegalStateException("Cannot open selected document URI.")
      ingestBytes(displayName, bytes).getOrThrow()
    }
  }

  fun ingestBytes(fileName: String, bytes: ByteArray): Result<RagDocumentRecord> {
    if (bytes.isEmpty()) return Result.failure(IllegalArgumentException("Selected study file is empty."))
    if (bytes.size > MAX_FILE_BYTES) return Result.failure(IllegalArgumentException("File size (${bytes.size} bytes) exceeds 16 MB limit."))
    val safeName = File(fileName.trim().ifEmpty { "study_note.txt" }).name
    val ext = safeName.substringAfterLast('.', "").lowercase()
    if (ext !in ALLOWED_EXTENSIONS) return Result.failure(IllegalArgumentException("Unsupported study file extension '.$ext'."))
    val extracted = if (ext == "pdf") {
      val pdfRes = ManagedPdfTextExtractor.tryExtractText(bytes)
      if (pdfRes.isFailure) return Result.failure(pdfRes.exceptionOrNull()!!)
      pdfRes.getOrThrow()
    } else {
      val raw = String(bytes, Charsets.UTF_8)
      if (ext == "html") stripHtmlSafely(raw) else raw
    }
    return ingestText(safeName, extracted, ext)
  }

  fun ingestText(fileName: String, rawText: String, sourceKind: String = "txt"): Result<RagDocumentRecord> {
    val safeName = File(fileName.trim().ifEmpty { "study_note.txt" }).name.take(RagKnowledgeStoreManager.MAX_FILE_NAME_LEN)
    val safeKind = sourceKind.trim().lowercase().ifEmpty { "txt" }.take(RagKnowledgeStoreManager.MAX_SOURCE_KIND_LEN)
    val normalized = normalizeDocumentText(rawText)
    if (normalized.isEmpty()) return Result.failure(IllegalArgumentException("Document contains no indexable text."))
    val contentHash = computeSha256Hex(normalized)
    val docId = "rag_${contentHash.take(12)}"

    var resultDoc: RagDocumentRecord? = null
    var failure: Throwable? = null
    repository.updateRagKnowledgeStore { store ->
      val existing = store.documents.firstOrNull { it.contentHash.equals(contentHash, ignoreCase = true) }
      if (existing != null) { resultDoc = existing; return@updateRagKnowledgeStore store }
      if (store.documents.size >= MAX_DOCUMENTS) {
        failure = IllegalStateException("Maximum indexed documents ($MAX_DOCUMENTS) reached."); return@updateRagKnowledgeStore store
      }
      val remainingBudget = MAX_TOTAL_CHUNKS - store.documents.sumOf { it.chunks.size }
      if (remainingBudget <= 0) {
        failure = IllegalStateException("Maximum total chunks ($MAX_TOTAL_CHUNKS) reached."); return@updateRagKnowledgeStore store
      }
      val chunks = buildOverlappingChunks(docId, safeName, normalized, minOf(remainingBudget, StudyVaultCaps.MAX_CHUNKS_PER_DOCUMENT))
      if (chunks.isEmpty()) {
        failure = IllegalStateException("Failed to produce chunks from document."); return@updateRagKnowledgeStore store
      }
      val record = RagDocumentRecord(
        docId = docId, fileName = safeName, contentHash = contentHash, sourceKind = safeKind,
        charCount = normalized.length, chunkCount = chunks.size, indexedAtMs = nowMsProvider(), chunks = chunks
      )
      resultDoc = record
      val filteredRemote = store.syncedRemoteSummaries.filterNot {
        it.contentHash.equals(contentHash, ignoreCase = true) || it.docId.equals(docId, ignoreCase = true)
      }
      store.copy(documents = store.documents + record, syncedRemoteSummaries = filteredRemote)
    }
    resultDoc?.let { persistOfflineVectorShard(it) }
    return failure?.let { Result.failure(it) } ?: resultDoc?.let { Result.success(it) }
      ?: Result.failure(IllegalStateException("Failed to ingest document."))
  }

  private fun persistOfflineVectorShard(record: RagDocumentRecord) {
    if (record.chunks.isEmpty()) return
    val vectors = HashMap<String, QuantizedVector>(record.chunks.size)
    for (ch in record.chunks) {
      if (ch.chunkId.isBlank()) continue
      val proj = StudyDenseVectorMath.projectOfflineDense256("${ch.sectionHeading} ${ch.text}")
      vectors[ch.chunkId] = StudyDenseVectorMath.quantizeInt8(proj)
    }
    if (vectors.isNotEmpty()) {
      repository.saveRagDocumentVectors(record.docId, vectors)
    }
  }

  /**
   * Round 3 (#10 / U11) bounded multimodal PDF / image ingestion with on-device diagram & math OCR.
   * Every OCR string is sanitized via [GeminiNanoEngine.sanitizeUntrustedStudyChunk] before indexing
   * under `# Diagram OCR p.N` so diagram-embedded prompt injections cannot steer assistant actions.
   */
  suspend fun ingestPdfWithDiagramOcr(
    fileName: String,
    pdfBytes: ByteArray,
    ocrTranscriber: (suspend (ExtractedPdfDiagramImage) -> String?)? = null
  ): Result<Pair<RagDocumentRecord, Int>> {
    val textRes = ManagedPdfTextExtractor.tryExtractText(pdfBytes)
    val imgRes = ManagedPdfTextExtractor.extractEmbeddedDiagramImages(pdfBytes)
    // M-2: Never swallow decompression-bomb / pixel-bomb / budget failures even if sibling extractor succeeded
    textRes.exceptionOrNull()?.let { err -> if (isSecurityLimitError(err.message)) return Result.failure(err) }
    imgRes.exceptionOrNull()?.let { err -> if (isSecurityLimitError(err.message)) return Result.failure(err) }
    if (imgRes.isFailure && textRes.isFailure) {
      return Result.failure(imgRes.exceptionOrNull() ?: textRes.exceptionOrNull()!!)
    }

    val sb = StringBuilder()
    textRes.getOrNull()?.takeIf { it.isNotBlank() }?.let { sb.append(it) }

    val diagrams = imgRes.getOrNull().orEmpty()
    var ocrCount = 0
    for (img in diagrams) {
      val rawOcr = ocrTranscriber?.invoke(img)
      val cleanOcr = rawOcr?.let { neutralizeOcrHeadings(GeminiNanoEngine.sanitizeUntrustedStudyChunk(it)) }?.takeIf { it.isNotBlank() }
        ?: "Embedded diagram #${img.imageIndex + 1} from $fileName (${img.width}x${img.height} px, ${img.filterKind}). Enable Gemini Nano for automatic math and chart OCR."
      if (sb.isNotEmpty()) sb.append("\n\n")
      sb.append("# Diagram OCR p.").append(img.imageIndex + 1).append('\n').append(cleanOcr)
      ocrCount++
    }

    if (sb.isEmpty()) {
      return Result.failure(textRes.exceptionOrNull() ?: IllegalStateException("No readable text or diagrams found in PDF."))
    }
    return ingestText(fileName, sb.toString(), "pdf").map { it to ocrCount }
  }

  private fun isSecurityLimitError(msg: String?): Boolean {
    if (msg.isNullOrBlank()) return false
    return msg.contains("bomb", ignoreCase = true) ||
      msg.contains("pixel-bomb", ignoreCase = true) ||
      msg.contains("safety cap", ignoreCase = true) ||
      msg.contains("budget", ignoreCase = true) ||
      msg.contains("stream count limit", ignoreCase = true)
  }

  private fun neutralizeOcrHeadings(ocrText: String): String {
    if (ocrText.isBlank()) return ""
    val lines = ocrText.replace("\r\n", "\n").replace('\r', '\n').split('\n')
    val sb = StringBuilder(ocrText.length + 16)
    for (line in lines) {
      val trimmed = line.trim()
      if (trimmed.isEmpty()) continue
      if (sb.isNotEmpty()) sb.append('\n')
      if (HEADING_LINE_REGEX.matches(trimmed) || trimmed.startsWith("#")) {
        sb.append("• ").append(trimmed.trimStart('#', ' '))
      } else {
        sb.append(trimmed)
      }
    }
    return sb.toString()
  }

  private fun resolveDisplayName(context: Context, uri: Uri): String {
    var name = "study_document.txt"
    runCatching {
      context.contentResolver.query(uri, null, null, null, null)?.use { cursor ->
        val idx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
        if (idx >= 0 && cursor.moveToFirst()) {
          cursor.getString(idx)?.takeIf { it.isNotBlank() }?.let { name = it }
        }
      }
    }
    return name
  }

  suspend fun ingestDocumentUriWithOcr(
    context: Context,
    uri: Uri,
    geminiNanoEngine: GeminiNanoEngine?
  ): Result<Pair<RagDocumentRecord, Int>> = withContext(Dispatchers.IO) {
    val fileName = resolveDisplayName(context, uri)
    val ext = fileName.substringAfterLast('.', "").lowercase()

    // Direct image diagram / whiteboard OCR ingestion (bounded via StudyImageDecoder)
    if (ext in setOf("png", "jpg", "jpeg", "webp")) {
      val decoded = StudyImageDecoder.decodeSampledBitmapFromUri(context.contentResolver, uri)
      val bmp = decoded.getOrElse { return@withContext Result.failure(it) }
      return@withContext try {
        val rawOcr = geminiNanoEngine?.transcribeStudyDiagramOrNull(bmp, fileName)
        val cleanOcr = rawOcr?.let { neutralizeOcrHeadings(GeminiNanoEngine.sanitizeUntrustedStudyChunk(it)) }?.takeIf { it.isNotBlank() }
          ?: "Study diagram image $fileName (${bmp.width}x${bmp.height} px). Enable Gemini Nano for automatic math and chart OCR."
        ingestText(fileName, "# Diagram OCR p.1\n$cleanOcr", "ocr_image").map { it to 1 }
      } finally {
        runCatching { bmp.recycle() }
      }
    }

    if (ext == "pdf") {
      val bytes = readBoundedUriBytes(context, uri).getOrElse { return@withContext Result.failure(it) }
      return@withContext ingestPdfWithDiagramOcr(fileName, bytes) { img ->
        if (geminiNanoEngine == null) return@ingestPdfWithDiagramOcr null
        val decoded = StudyImageDecoder.decodeSampledBitmapFromBytes(img.imageBytes)
        val bmp = decoded.getOrNull() ?: return@ingestPdfWithDiagramOcr null
        try {
          geminiNanoEngine.transcribeStudyDiagramOrNull(bmp, "$fileName (diagram #${img.imageIndex + 1})")
        } finally {
          runCatching { bmp.recycle() }
        }
      }
    }

    ingestDocumentUri(context, uri).map { it to 0 }
  }

  private fun readBoundedUriBytes(context: Context, uri: Uri): Result<ByteArray> = runCatching {
    val input = context.contentResolver.openInputStream(uri)
      ?: throw IllegalStateException("Unable to read selected document.")
    input.use { stream ->
      val out = java.io.ByteArrayOutputStream()
      val buf = ByteArray(16384)
      var total = 0
      while (true) {
        val n = stream.read(buf)
        if (n <= 0) break
        total += n
        if (total > MAX_FILE_BYTES) throw IllegalArgumentException("File exceeds 16 MB safety limit.")
        out.write(buf, 0, n)
      }
      out.toByteArray()
    }
  }

  private data class CachedChunkEntry(
    val chunk: RagChunk,
    val tokenFreqs: Map<String, Int>,
    val trigrams: Map<String, Int>,
    val docLength: Int,
    val denseVec: QuantizedVector
  )

  private data class CachedRagIndex(
    val revision: Long,
    val store: RagKnowledgeStore,
    val graph: StudyConceptGraph,
    val vectorChunkCount: Int,
    val ocrDiagramChunkCount: Int,
    val entries: List<CachedChunkEntry>,
    val df: Map<String, Int>,
    val avgDocLen: Double
  )

  @Volatile private var cachedIndex: CachedRagIndex? = null

  private fun getOrBuildIndexCache(): CachedRagIndex {
    val rev = repository.ragStoreRevision()
    val existing = cachedIndex
    if (existing != null && existing.revision == rev) return existing

    val store = repository.loadRagKnowledgeStore()
    val entries = ArrayList<CachedChunkEntry>()
    val df = HashMap<String, Int>()
    var totalLen = 0.0
    var vecCount = 0
    var ocrCount = 0
    for (doc in store.documents) {
      val savedVectors = repository.loadRagDocumentVectors(doc.docId)
      for (ch in doc.chunks) {
        if (ch.sectionHeading.startsWith("Diagram OCR", ignoreCase = true)) ocrCount++
        val tokens = tokenizeWords("${ch.fileName} ${ch.sectionHeading} ${ch.text}")
        val docLen = maxOf(1, tokens.size)
        totalLen += docLen
        val tf = HashMap<String, Int>()
        for (t in tokens) tf[t] = (tf[t] ?: 0) + 1
        for (uniqueTerm in tf.keys) df[uniqueTerm] = (df[uniqueTerm] ?: 0) + 1
        val qvec = savedVectors?.get(ch.chunkId)
          ?: StudyDenseVectorMath.quantizeInt8(StudyDenseVectorMath.projectOfflineDense256("${ch.sectionHeading} ${ch.text}"))
        if (qvec.scale > 0f && qvec.values.isNotEmpty()) vecCount++
        entries.add(CachedChunkEntry(ch, tf, buildCharTrigrams("${ch.sectionHeading} ${ch.text}"), docLen, qvec))
      }
    }
    val avgDocLen = if (entries.isNotEmpty()) maxOf(1.0, totalLen / entries.size) else 1.0
    val graph = StudyConceptGraphBuilder.buildGraph(store, nowMsProvider())
    repository.saveRagConceptGraph(graph)
    return CachedRagIndex(rev, store, graph, vecCount, ocrCount, entries, df, avgDocLen).also { cachedIndex = it }
  }

  fun getConceptGraph(): StudyConceptGraph = getOrBuildIndexCache().graph

  fun getWeakestConcepts(topN: Int = 6): List<StudyConceptNode> =
    StudyConceptGraphBuilder.getWeakestConcepts(getConceptGraph(), topN)

  fun getVaultStats(): StudyVaultStats {
    val cache = getOrBuildIndexCache()
    return StudyVaultStats(
      documentCount = cache.store.documents.size,
      maxDocuments = MAX_DOCUMENTS,
      totalChunkCount = cache.entries.size,
      maxTotalChunks = MAX_TOTAL_CHUNKS,
      vectorChunkCount = cache.vectorChunkCount,
      conceptNodeCount = cache.graph.nodes.size,
      conceptEdgeCount = cache.graph.edges.size,
      ocrDiagramChunkCount = cache.ocrDiagramChunkCount,
      vectorBackendLabel = "offline-hash-256",
      isEncryptedSqliteVault = repository.isRagSqliteVaultActive()
    )
  }

  fun generateQuizCardForConcept(conceptId: String): RagQuizCard? {
    val graph = getConceptGraph()
    val target = graph.nodes.firstOrNull { it.conceptId.equals(conceptId.trim(), ignoreCase = true) }
      ?: return generateQuizCard()
    if (target.chunkIds.isEmpty()) return generateQuizCard()

    val allowed = target.chunkIds.mapTo(HashSet(target.chunkIds.size)) { it.lowercase() }
    val store = repository.loadRagKnowledgeStore()
    val nowUtcMs = nowMsProvider()
    val fsrsByKey = store.fsrsCards.associateBy { it.cardKey.lowercase() }
    val vocab = ArrayList<String>()
    var bestChunk: RagChunk? = null
    var bestBucket = 99
    var bestDue = Long.MAX_VALUE

    for (doc in store.documents) {
      for (ch in doc.chunks) {
        if (ch.text.isBlank()) continue
        collectVocabTerms(ch.text, vocab)
        if (ch.chunkId.lowercase() !in allowed) continue
        val fsrs = fsrsByKey[ch.chunkId.lowercase()]
        val bucket = when {
          fsrs == null -> 1
          fsrs.dueUtcMs <= nowUtcMs -> 0
          else -> 2
        }
        val due = fsrs?.dueUtcMs ?: 0L
        if (bestChunk == null || bucket < bestBucket || (bucket == bestBucket && due < bestDue)) {
          bestChunk = ch
          bestBucket = bucket
          bestDue = due
        }
      }
    }
    val picked = bestChunk ?: return generateQuizCard()
    val (question, answer) = extractQuestionAndAnswer(picked)
    val options = ArrayList<String>(4).apply { add(answer) }
    val used = HashSet<String>().apply { add(answer.lowercase()) }
    for (v in vocab) {
      if (options.size >= 4) break
      if (used.add(v.lowercase())) options.add(v)
    }
    for (d in FALLBACK_DISTRACTORS) {
      if (options.size >= 4) break
      if (used.add(d.lowercase())) options.add(d)
    }
    // M-5: Rotate options deterministically so Option A is not always the correct answer
    if (options.size > 1) {
      val rot = (StudyDenseVectorMath.computeFnv1a32("$conceptId:${picked.chunkId}") % options.size.toLong()).toInt()
      if (rot > 0) {
        val first = options[0]
        options[0] = options[rot]
        options[rot] = first
      }
    }
    return RagQuizCard(
      cardId = java.util.UUID.randomUUID().toString().replace("-", ""),
      docId = picked.docId,
      fileName = picked.fileName,
      sectionHeading = picked.sectionHeading,
      question = question,
      answer = answer,
      hint = "Concept: ${target.label} • ${picked.formatCitation()}",
      options = options,
      chunkId = picked.chunkId
    )
  }

  fun search(query: String, topK: Int = 4, docIdFilter: String? = null): List<RagSearchHit> =
    searchInternal(query, topK, docIdFilter, strictChatGate = false)

  private fun searchInternal(query: String, topK: Int, docIdFilter: String?, strictChatGate: Boolean): List<RagSearchHit> {
    if (query.isBlank() || topK <= 0) return emptyList()
    val cache = getOrBuildIndexCache()
    if (cache.entries.isEmpty()) return emptyList()

    val filter = docIdFilter?.trim().orEmpty()
    val rawTerms = tokenizeWords(query)
    val filteredTerms = rawTerms.filterNot { it in QUERY_STOPWORDS }
    val queryTerms = if (filteredTerms.isNotEmpty()) filteredTerms else rawTerms
    val queryTrigrams = buildCharTrigrams(query)
    val queryQVec = StudyDenseVectorMath.quantizeInt8(StudyDenseVectorMath.projectOfflineDense256(query))
    val graphBoosts = StudyConceptGraphBuilder.computeQueryGraphBoosts(cache.graph, query)

    val n = cache.entries.size
    val avgDocLen = cache.avgDocLen
    val k1 = 1.5; val b = 0.75
    val minBm25 = if (strictChatGate) MIN_CHAT_INJECTION_BM25 else 0.20
    val minTrigram = if (strictChatGate) MIN_CHAT_INJECTION_TRIGRAM else 0.14
    val hits = ArrayList<RagSearchHit>()
    for (entry in cache.entries) {
      val chunk = entry.chunk
      if (filter.isNotEmpty() && chunk.docId != filter) continue
      val tf = entry.tokenFreqs
      var bm25 = 0.0
      for (qTerm in queryTerms) {
        val freq = tf[qTerm] ?: 0; if (freq <= 0) continue
        val termDf = cache.df[qTerm] ?: 0
        val rawIdf = ln((n - termDf + 0.5) / (termDf + 0.5) + 1.0)
        val idf = if (n <= 2) maxOf(0.55, rawIdf) else rawIdf
        bm25 += idf * ((freq * (k1 + 1.0)) / maxOf(0.0001, freq + k1 * (1.0 - b + b * (entry.docLength / avgDocLen))))
      }
      val trigramSim = cosineSimilarity(queryTrigrams, entry.trigrams)
      val denseCos = if (entry.denseVec.values.size == queryQVec.values.size && entry.denseVec.scale > 0f && queryQVec.scale > 0f) {
        StudyDenseVectorMath.computeCosineInt8(queryQVec.values, queryQVec.scale, entry.denseVec.values, entry.denseVec.scale)
      } else {
        0f
      }
      val graphBoost = graphBoosts[chunk.chunkId.lowercase()] ?: 0f
      val passesGate = if (strictChatGate) {
        bm25 >= minBm25 || trigramSim >= minTrigram || (denseCos >= 0.48f && (bm25 > 0.05 || graphBoost > 0f))
      } else {
        bm25 >= minBm25 || trigramSim >= minTrigram || denseCos >= 0.35f || graphBoost >= 0.12f
      }
      if (!passesGate) continue
      val hybridScore = StudyDenseVectorMath.computeHybridScore(denseCos, bm25.toFloat(), trigramSim.toFloat(), graphBoost)
      hits.add(RagSearchHit(chunk.docId, chunk.fileName, chunk.sectionHeading, chunk.chunkIndex, chunk.text, hybridScore))
    }
    return hits.sortedWith(compareByDescending<RagSearchHit> { it.score }.thenBy { it.chunkIndex }).take(topK)
  }

  fun buildAugmentedPromptContext(query: String, maxChunks: Int = 3): List<String> {
    if (query.isBlank() || maxChunks <= 0) return emptyList()
    val cache = getOrBuildIndexCache()
    if (!cache.store.ragChatContextEnabled) return emptyList()
    return searchInternal(query, maxChunks, docIdFilter = null, strictChatGate = true).map { "${it.formatCitation()} ${it.text}" }
  }

  fun buildQuestionContext(question: String, docId: String? = null, maxChunks: Int = 3): Pair<List<String>, List<RagSearchHit>> {
    val hits = search(question, maxChunks, docId)
    return hits.map { "${it.formatCitation()} ${it.text}" } to hits
  }

  fun formatOfflineExtractiveAnswer(question: String, docId: String? = null): String {
    if (question.isBlank()) return "Please ask a question about your study material."
    val hits = search(question, topK = 3, docIdFilter = docId)
    if (hits.isEmpty()) return "I could not find a matching passage in your indexed study documents yet."
    val snippet = hits[0].text.let { if (it.length > 260) it.take(257).trimEnd() + "..." else it }
    return "From ${hits[0].formatCitation()}: $snippet"
  }

  fun buildDocumentSummaryContext(docId: String): Pair<RagDocumentRecord, List<String>>? {
    val doc = repository.loadRagKnowledgeStore().documents.firstOrNull { it.docId == docId } ?: return null
    if (doc.chunks.isEmpty()) return null
    val indices = if (doc.chunks.size <= 3) listOf(0, 1, 2) else listOf(0, doc.chunks.size / 2, doc.chunks.size - 1)
    return doc to indices.filter { it < doc.chunks.size }.map { "${doc.chunks[it].formatCitation()} ${doc.chunks[it].text}" }
  }

  fun formatOfflineDocumentSummary(docId: String): String {
    val (doc, sampled) = buildDocumentSummaryContext(docId) ?: return "Selected study document was not found."
    val raw = "Summary of [${doc.fileName}] (${doc.chunks.size} chunks): ${sampled.first()}"
    return if (raw.length > 340) raw.take(337).trimEnd() + "..." else raw
  }

  private data class PrioritizedQuizCandidate(
    val chunk: RagChunk,
    val fsrs: FsrsCardState?,
    val order: Int
  )

  fun generateQuizCard(docId: String? = null): RagQuizCard? {
    val store = repository.loadRagKnowledgeStore()
    val nowUtcMs = nowMsProvider()
    val filterDocId = docId?.trim().orEmpty()
    val fsrsByKey = HashMap<String, FsrsCardState>(store.fsrsCards.size)
    for (fc in store.fsrsCards) {
      val cleanKey = RagKnowledgeStoreManager.cleanString(
        fc.cardKey, "", RagKnowledgeStoreManager.MAX_DOC_ID_LEN, allowNewlines = false
      ).lowercase()
      if (cleanKey.isNotEmpty() && !fsrsByKey.containsKey(cleanKey)) {
        fsrsByKey[cleanKey] = fc
      }
    }

    val candidates = ArrayList<PrioritizedQuizCandidate>()
    val vocab = ArrayList<String>()
    var order = 0
    for (doc in store.documents) {
      for (ch in doc.chunks) {
        if (ch.text.isBlank()) continue
        collectVocabTerms(ch.text, vocab)
        if (filterDocId.isEmpty() || doc.docId.equals(filterDocId, ignoreCase = true)) {
          val chKey = RagKnowledgeStoreManager.cleanString(
            ch.chunkId, "", RagKnowledgeStoreManager.MAX_DOC_ID_LEN, allowNewlines = false
          ).lowercase()
          val fsrs = chKey.takeIf { it.isNotEmpty() }?.let { fsrsByKey[it] }
          candidates.add(PrioritizedQuizCandidate(ch, fsrs, order++))
        }
      }
    }
    if (candidates.isEmpty()) return null

    candidates.sortWith { a, b ->
      val bucketA = when {
        a.fsrs == null -> 1
        a.fsrs.dueUtcMs <= nowUtcMs -> 0
        else -> 2
      }
      val bucketB = when {
        b.fsrs == null -> 1
        b.fsrs.dueUtcMs <= nowUtcMs -> 0
        else -> 2
      }
      val bucketCmp = bucketA.compareTo(bucketB)
      if (bucketCmp != 0) return@sortWith bucketCmp
      if (bucketA == 0 || bucketA == 2) {
        val dueCmp = (a.fsrs?.dueUtcMs ?: 0L).compareTo(b.fsrs?.dueUtcMs ?: 0L)
        if (dueCmp != 0) return@sortWith dueCmp
      }
      a.order.compareTo(b.order)
    }

    val idx = synchronized(quizStateLock) {
      if (!lastQuizFilterDocId.equals(filterDocId, ignoreCase = true)) {
        quizCursor.set(0)
        lastQuizFilterDocId = filterDocId
      }
      val rawStep = quizCursor.getAndIncrement() and Int.MAX_VALUE
      var selected = rawStep % candidates.size
      if (candidates.size > 1 && lastReviewedCardKey.isNotEmpty()) {
        val chosen = candidates[selected]
        val chosenIsFuture = chosen.fsrs != null && chosen.fsrs.dueUtcMs > nowUtcMs
        val chosenKey = RagKnowledgeStoreManager.cleanString(
          chosen.chunk.chunkId, "", RagKnowledgeStoreManager.MAX_DOC_ID_LEN, allowNewlines = false
        )
        if (chosenIsFuture && chosenKey.equals(lastReviewedCardKey, ignoreCase = true)) {
          selected = (selected + 1) % candidates.size
          quizCursor.incrementAndGet()
        }
      }
      selected
    }

    val picked = candidates[idx].chunk
    val (question, answer) = extractQuestionAndAnswer(picked)
    val options = ArrayList<String>(4).apply { add(answer) }
    val used = HashSet<String>().apply { add(answer.lowercase()) }
    for (i in vocab.indices) {
      if (options.size >= 4) break
      val c = vocab[(i + idx * 3) % vocab.size]
      if (used.add(c.lowercase())) options.add(c)
    }
    for (d in FALLBACK_DISTRACTORS) {
      if (options.size >= 4) break
      if (used.add(d.lowercase())) options.add(d)
    }
    val rotate = idx % options.size
    if (rotate > 0) {
      val first = options[0]
      options[0] = options[rotate]
      options[rotate] = first
    }
    return RagQuizCard(
      cardId = UUID.randomUUID().toString().replace("-", ""),
      docId = picked.docId,
      fileName = picked.fileName,
      sectionHeading = picked.sectionHeading,
      question = question,
      answer = answer,
      hint = "Source: ${picked.formatCitation()}",
      options = options,
      chunkId = picked.chunkId
    )
  }

  fun reviewQuizCard(card: RagQuizCard?, rating: FsrsRating): FsrsCardState? {
    if (card == null) return null
    val rawKey = card.chunkId.trim().ifEmpty { card.cardId.trim() }
    val cardKey = RagKnowledgeStoreManager.cleanString(
      rawKey, "", RagKnowledgeStoreManager.MAX_DOC_ID_LEN, allowNewlines = false
    )
    if (cardKey.isEmpty()) return null
    val cleanDocId = RagKnowledgeStoreManager.cleanString(
      card.docId, "", RagKnowledgeStoreManager.MAX_DOC_ID_LEN, allowNewlines = false
    )

    val nowUtcMs = nowMsProvider()
    var scheduledResult: FsrsCardState? = null
    repository.updateRagKnowledgeStore { store ->
      val existingIdx = store.fsrsCards.indexOfFirst { existing ->
        RagKnowledgeStoreManager.cleanString(
          existing.cardKey, "", RagKnowledgeStoreManager.MAX_DOC_ID_LEN, allowNewlines = false
        ).equals(cardKey, ignoreCase = true)
      }
      val baseline = if (existingIdx >= 0) {
        store.fsrsCards[existingIdx]
      } else {
        FsrsCardState(cardKey = cardKey, docId = cleanDocId)
      }
      val scheduled = FsrsSpacedRepetitionScheduler.scheduleReview(baseline, rating, nowUtcMs).let { next ->
        val resolvedDocId = next.docId.ifBlank { cleanDocId }
        next.copy(cardKey = cardKey, docId = resolvedDocId)
      }
      scheduledResult = scheduled
      val nextCards = ArrayList(store.fsrsCards)
      if (existingIdx >= 0) {
        nextCards[existingIdx] = scheduled
      } else {
        if (nextCards.size >= MAX_TOTAL_CHUNKS) {
          evictOneFsrsCardForCapacity(store, nextCards)
        }
        nextCards.add(scheduled)
      }
      synchronized(quizStateLock) {
        quizCursor.set(0)
        lastReviewedCardKey = cardKey
      }
      store.copy(
        quizTotalCount = store.quizTotalCount + 1,
        quizCorrectCount = store.quizCorrectCount + if (rating != FsrsRating.AGAIN) 1 else 0,
        fsrsCards = nextCards
      )
    }
    return scheduledResult
  }

  /**
   * Feature #20 (C9): Upserts an external (docId = "") FSRS card such as "c9_<phraseId>" into
   * RagKnowledgeStore.fsrsCards so U18 LAN Mesh syncs it PC<->Android with zero DTO edits.
   */
  fun upsertExternalFsrsCard(rawCardKey: String, rating: FsrsRating = FsrsRating.HARD): FsrsCardState? {
    val cardKey = RagKnowledgeStoreManager.cleanString(
      rawCardKey, "", RagKnowledgeStoreManager.MAX_DOC_ID_LEN, allowNewlines = false
    )
    if (cardKey.isEmpty()) return null
    val nowUtcMs = nowMsProvider()
    var scheduledResult: FsrsCardState? = null
    repository.updateRagKnowledgeStore { store ->
      val existingIdx = store.fsrsCards.indexOfFirst { existing ->
        RagKnowledgeStoreManager.cleanString(
          existing.cardKey, "", RagKnowledgeStoreManager.MAX_DOC_ID_LEN, allowNewlines = false
        ).equals(cardKey, ignoreCase = true)
      }
      val baseline = if (existingIdx >= 0) store.fsrsCards[existingIdx] else FsrsCardState(cardKey = cardKey, docId = "")
      val scheduled = FsrsSpacedRepetitionScheduler.scheduleReview(baseline, rating, nowUtcMs)
        .copy(cardKey = cardKey, docId = "")
      scheduledResult = scheduled
      val nextCards = ArrayList(store.fsrsCards)
      if (existingIdx >= 0) {
        nextCards[existingIdx] = scheduled
      } else {
        if (nextCards.size >= MAX_TOTAL_CHUNKS) evictOneFsrsCardForCapacity(store, nextCards)
        nextCards.add(scheduled)
      }
      store.copy(fsrsCards = nextCards)
    }
    return scheduledResult
  }

  fun getExternalFsrsCardKeys(prefix: String = "c9_", dueOnly: Boolean = false): List<String> {
    val nowUtcMs = nowMsProvider()
    val store = repository.loadRagKnowledgeStore()
    return store.fsrsCards
      .mapNotNull { fc ->
        val k = RagKnowledgeStoreManager.cleanString(
          fc.cardKey, "", RagKnowledgeStoreManager.MAX_DOC_ID_LEN, allowNewlines = false
        )
        if (!k.startsWith(prefix, ignoreCase = true)) return@mapNotNull null
        if (dueOnly && fc.dueUtcMs > nowUtcMs) return@mapNotNull null
        k to fc.dueUtcMs
      }
      .sortedBy { it.second }
      .map { it.first }
  }

  private fun evictOneFsrsCardForCapacity(store: RagKnowledgeStore, cards: MutableList<FsrsCardState>) {
    if (cards.isEmpty()) return
    val activeChunkKeys = HashSet<String>()
    for (doc in store.documents) {
      for (ch in doc.chunks) {
        val k = RagKnowledgeStoreManager.cleanString(
          ch.chunkId, "", RagKnowledgeStoreManager.MAX_DOC_ID_LEN, allowNewlines = false
        ).lowercase()
        if (k.isNotEmpty()) activeChunkKeys.add(k)
      }
    }
    var evictIdx = -1
    var oldestUpdated = Long.MAX_VALUE
    for (i in cards.indices) {
      val fc = cards[i]
      val k = RagKnowledgeStoreManager.cleanString(
        fc.cardKey, "", RagKnowledgeStoreManager.MAX_DOC_ID_LEN, allowNewlines = false
      ).lowercase()
      val isExternalCard = fc.docId.isBlank() || k.startsWith("c9_") || k.startsWith("debate_")
      if (!isExternalCard && k !in activeChunkKeys && fc.updatedAtUtcMs < oldestUpdated) {
        oldestUpdated = fc.updatedAtUtcMs
        evictIdx = i
      }
    }
    if (evictIdx < 0) {
      oldestUpdated = Long.MAX_VALUE
      for (i in cards.indices) {
        val ts = cards[i].updatedAtUtcMs
        if (ts < oldestUpdated) {
          oldestUpdated = ts
          evictIdx = i
        }
      }
    }
    if (evictIdx in cards.indices) {
      cards.removeAt(evictIdx)
    }
  }

  fun evaluateQuizAnswer(card: RagQuizCard?, selectedAnswer: String): Boolean {
    if (card == null || card.answer.isBlank()) return false
    val correct = selectedAnswer.trim().equals(card.answer.trim(), ignoreCase = true)
    val updated = reviewQuizCard(card, if (correct) FsrsRating.GOOD else FsrsRating.AGAIN)
    if (updated == null) {
      markQuizResult(correct)
    }
    return correct
  }

  fun getDueCardCount(docId: String? = null): Int =
    countDueCards(repository.loadRagKnowledgeStore(), docId)

  fun countDueCards(store: RagKnowledgeStore, docId: String? = null): Int {
    val nowUtcMs = nowMsProvider()
    val filterDocId = docId?.trim().orEmpty()
    val fsrsByKey = HashMap<String, FsrsCardState>(store.fsrsCards.size)
    for (fc in store.fsrsCards) {
      val cleanKey = RagKnowledgeStoreManager.cleanString(
        fc.cardKey, "", RagKnowledgeStoreManager.MAX_DOC_ID_LEN, allowNewlines = false
      ).lowercase()
      if (cleanKey.isNotEmpty() && !fsrsByKey.containsKey(cleanKey)) {
        fsrsByKey[cleanKey] = fc
      }
    }

    var dueCount = 0
    for (doc in store.documents) {
      if (filterDocId.isNotEmpty() && !doc.docId.equals(filterDocId, ignoreCase = true)) continue
      for (ch in doc.chunks) {
        if (ch.text.isBlank()) continue
        val chKey = RagKnowledgeStoreManager.cleanString(
          ch.chunkId, "", RagKnowledgeStoreManager.MAX_DOC_ID_LEN, allowNewlines = false
        ).lowercase()
        val fsrs = chKey.takeIf { it.isNotEmpty() }?.let { fsrsByKey[it] }
        if (FsrsSpacedRepetitionScheduler.isDue(fsrs, nowUtcMs)) {
          dueCount++
        }
      }
    }
    return dueCount
  }

  fun markQuizResult(correct: Boolean): RagKnowledgeStore = repository.updateRagKnowledgeStore { store ->
    store.copy(quizTotalCount = store.quizTotalCount + 1, quizCorrectCount = store.quizCorrectCount + if (correct) 1 else 0)
  }

  private fun buildOverlappingChunks(docId: String, fileName: String, text: String, maxChunks: Int): List<RagChunk> {
    val chunks = ArrayList<RagChunk>()
    val sectionBlocks = ArrayList<Pair<String, String>>()
    var activeHeading = ""
    val currentBody = StringBuilder()

    for (rawLine in text.split('\n')) {
      val line = rawLine.trim()
      if (line.isEmpty()) { if (currentBody.isNotEmpty()) currentBody.append('\n'); continue }
      if (line.length <= 80 && HEADING_LINE_REGEX.matches(line)) {
        if (currentBody.isNotEmpty()) { sectionBlocks.add(activeHeading to currentBody.toString().trim()); currentBody.setLength(0) }
        activeHeading = line.trimStart('#', ' ', '\t').trim(); continue
      }
      if (currentBody.isNotEmpty()) currentBody.append(' ')
      currentBody.append(line)
    }
    if (currentBody.isNotEmpty()) sectionBlocks.add(activeHeading to currentBody.toString().trim())
    if (sectionBlocks.isEmpty()) sectionBlocks.add("" to text)

    for ((heading, body) in sectionBlocks) {
      if (chunks.size >= maxChunks || body.isBlank()) continue
      var start = 0
      while (start < body.length && chunks.size < maxChunks) {
        var end = minOf(body.length, start + CHUNK_TARGET_CHARS)
        if (end < body.length) {
          val split = findSentenceBreak(body, start + CHUNK_TARGET_CHARS / 2, end)
          if (split > start + 80) end = split
        }
        val slice = body.substring(start, end).trim()
        if (slice.isNotEmpty()) {
          val idx = chunks.size
          chunks.add(RagChunk("${docId}_c$idx", docId, fileName, heading.take(RagKnowledgeStoreManager.MAX_SECTION_HEADING_LEN), idx, slice))
        }
        if (end >= body.length) break
        start = maxOf(start + 1, end - CHUNK_OVERLAP_CHARS)
      }
    }
    return chunks
  }

  private fun findSentenceBreak(text: String, minIdx: Int, maxIdx: Int): Int {
    for (i in (maxIdx - 1) downTo minIdx) if (text[i] == '.' || text[i] == '!' || text[i] == '?' || text[i] == '\n') return i + 1
    for (i in (maxIdx - 1) downTo minIdx) if (text[i].isWhitespace()) return i + 1
    return maxIdx
  }

  private fun isGenericQuizStopwordOrAdverb(word: String): Boolean {
    if (word.isBlank()) return true
    val lower = word.lowercase()
    if (lower in QUIZ_STOPWORDS) return true
    return lower.length >= 6 && lower.endsWith("ly") && lower !in setOf("family", "supply", "assembly")
  }

  private fun extractQuestionAndAnswer(chunk: RagChunk): Pair<String, String> {
    val text = chunk.text.trim()
    val chosen = text.split('.', '!', '?', '\n').map { it.trim() }.firstOrNull { it.length >= 24 } ?: text
    var bestWord = ""
    var fallbackWord = ""
    val words = chosen.split(' ', '\t', ',', ';', ':', '(', ')', '[', ']').filter { it.isNotEmpty() }
    for (raw in words) {
      val w = raw.trim('\'', '"', '`', '.', '!', '?')
      if (w.length < 5 || !w[0].isLetter()) continue
      if (w.length > fallbackWord.length) fallbackWord = w
      if (isGenericQuizStopwordOrAdverb(w)) continue
      if (w.length > bestWord.length) bestWord = w
    }
    if (bestWord.isEmpty()) bestWord = fallbackWord
    if (bestWord.isEmpty()) {
      return "According to ${chunk.formatCitation()}, which concept completes: \"$chosen (_____)\"?" to (words.firstOrNull() ?: "Concept")
    }
    val pos = chosen.indexOf(bestWord)
    val blanked = if (pos >= 0) chosen.substring(0, pos) + "_____" + chosen.substring(pos + bestWord.length) else chosen
    return "Fill in the missing term from ${chunk.formatCitation()}: \"$blanked\"" to bestWord
  }

  private fun collectVocabTerms(text: String, vocab: MutableList<String>) {
    for (raw in text.split(' ', '\t', ',', '.', ';', ':', '(', ')', '[', ']', '\n')) {
      if (vocab.size >= 120) break
      val w = raw.trim('\'', '"', '`')
      if (w.length >= 5 && w[0].isLetter() && !isGenericQuizStopwordOrAdverb(w) && w !in vocab) vocab.add(w)
    }
  }

  private fun tokenizeWords(text: String): List<String> {
    if (text.isBlank()) return emptyList()
    val tokens = ArrayList<String>()
    val cur = StringBuilder(24)
    for (ch in text) {
      val lower = ch.lowercaseChar()
      if (lower.isLetterOrDigit()) cur.append(lower)
      else if (cur.isNotEmpty()) { if (cur.length >= 2) tokens.add(cur.toString()); cur.setLength(0) }
    }
    if (cur.length >= 2) tokens.add(cur.toString())
    return tokens
  }

  private fun buildCharTrigrams(text: String): Map<String, Int> {
    if (text.isBlank()) return emptyMap()
    val clean = MULTI_WS_REGEX.replace(text.lowercase(), " ").trim()
    if (clean.length < 3) return if (clean.isNotEmpty()) mapOf(clean to 1) else emptyMap()
    val grams = HashMap<String, Int>()
    for (i in 0..(clean.length - 3)) { val g = clean.substring(i, i + 3); grams[g] = (grams[g] ?: 0) + 1 }
    return grams
  }

  private fun cosineSimilarity(a: Map<String, Int>, b: Map<String, Int>): Double {
    if (a.isEmpty() || b.isEmpty()) return 0.0
    var dot = 0.0; var normA = 0.0; var normB = 0.0
    for ((k, v) in a) { normA += v.toDouble() * v; b[k]?.let { bv -> dot += v.toDouble() * bv } }
    for (v in b.values) normB += v.toDouble() * v
    val denom = sqrt(normA) * sqrt(normB)
    return if (denom > 0.0) dot / denom else 0.0
  }

  private fun normalizeDocumentText(raw: String): String {
    val unified = raw.replace("\r\n", "\n").replace('\r', '\n')
    val sb = StringBuilder(unified.length)
    for (ch in unified) if (ch == '\n' || ch == '\t' || !ch.isISOControl()) sb.append(ch)
    return sb.toString().trim()
  }

  private fun computeSha256Hex(text: String): String =
    MessageDigest.getInstance("SHA-256").digest(text.toByteArray(Charsets.UTF_8)).joinToString("") { "%02x".format(it) }
}
