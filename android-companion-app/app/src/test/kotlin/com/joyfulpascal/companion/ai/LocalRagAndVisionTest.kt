package com.joyfulpascal.companion.ai

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.RagDocumentSummary
import com.joyfulpascal.companion.data.RagKnowledgeStoreManager
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import com.joyfulpascal.companion.ui.main.MainScreenViewModel
import java.io.ByteArrayOutputStream
import java.io.File
import java.nio.charset.StandardCharsets
import java.nio.file.Files
import java.util.zip.Deflater
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class LocalRagAndVisionTest {

  private val testDispatcher = UnconfinedTestDispatcher()
  private lateinit var tempDir: File

  @Before
  fun setUp() {
    Dispatchers.setMain(testDispatcher)
    tempDir = Files.createTempDirectory("miyuki_rag_test_").toFile()
  }

  @After
  fun tearDown() {
    Dispatchers.resetMain()
    tempDir.deleteRecursively()
  }

  private fun createTestContext(): Pair<Application, InMemorySharedPreferences> {
    val prefs = InMemorySharedPreferences()
    val app = object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }
    return app to prefs
  }

  private fun deflateBytes(input: ByteArray, nowrap: Boolean): ByteArray {
    val deflater = Deflater(Deflater.DEFAULT_COMPRESSION, nowrap)
    return try {
      deflater.setInput(input)
      deflater.finish()
      val out = ByteArrayOutputStream()
      val buf = ByteArray(4096)
      while (!deflater.finished()) {
        val count = deflater.deflate(buf)
        if (count > 0) out.write(buf, 0, count) else break
      }
      out.toByteArray()
    } finally {
      deflater.end()
    }
  }

  private fun buildMinimalPdf(streamDict: String, streamPayload: ByteArray): ByteArray {
    val out = ByteArrayOutputStream()
    out.write("%PDF-1.4\n1 0 obj\n$streamDict\nstream\n".toByteArray(StandardCharsets.US_ASCII))
    out.write(streamPayload)
    out.write("\nendstream\nendobj\n%%EOF".toByteArray(StandardCharsets.US_ASCII))
    return out.toByteArray()
  }

  @Test
  fun pdfExtractor_supportsZlibWrapped_rawDeflate_hex_literal_andEnforcesCaps() {
    val content = "BT (Quantum Mechanics) Tj [(Wave) -200 (Equation)] TJ <48656C6C6F> Tj (LineTwo)' ET"
    val contentBytes = content.toByteArray(StandardCharsets.US_ASCII)

    // 1. Uncompressed stream
    val plainPdf = buildMinimalPdf("<< /Length ${contentBytes.size} >>", contentBytes)
    val plainText = ManagedPdfTextExtractor.tryExtractText(plainPdf).getOrThrow()
    assertTrue(plainText.contains("Quantum Mechanics"))
    assertTrue(plainText.contains("Wave Equation"))
    assertTrue(plainText.contains("Hello"))
    assertTrue(plainText.contains("LineTwo"))

    // 2. Zlib-wrapped /FlateDecode (Inflater(false))
    val zlibCompressed = deflateBytes(contentBytes, nowrap = false)
    assertTrue(ManagedPdfTextExtractor.hasRfc1950ZlibHeader(zlibCompressed, 0, zlibCompressed.size))
    val zlibPdf = buildMinimalPdf("<< /Filter /FlateDecode /Length ${zlibCompressed.size} >>", zlibCompressed)
    val zlibText = ManagedPdfTextExtractor.tryExtractText(zlibPdf).getOrThrow()
    assertTrue(zlibText.contains("Quantum Mechanics"))

    // 3. Raw deflate /FlateDecode without zlib header (Inflater(true))
    val rawCompressed = deflateBytes(contentBytes, nowrap = true)
    val rawPdf = buildMinimalPdf("<< /Filter /FlateDecode /Length ${rawCompressed.size} >>", rawCompressed)
    val rawText = ManagedPdfTextExtractor.tryExtractText(rawPdf).getOrThrow()
    assertTrue(rawText.contains("Quantum Mechanics"))

    // 3b. Raw deflate whose first 2 bytes mimic RFC 1950 zlib header with FDICT=1 (0x78 0xBB)
    // stored block LEN=187 (0xBB,0x00), NLEN=0xFF44 (0x44,0xFF) followed by final empty block
    val literalOps = "BT (False Zlib Header FDICT Fallback OK) Tj ET".padEnd(187, ' ').toByteArray(StandardCharsets.US_ASCII)
    assertEquals(187, literalOps.size)
    val falseZlibRawStream = ByteArrayOutputStream().apply {
      write(byteArrayOf(0x78, 0xBB.toByte(), 0x00, 0x44, 0xFF.toByte()))
      write(literalOps)
      write(byteArrayOf(0x01, 0x00, 0x00, 0xFF.toByte(), 0xFF.toByte()))
    }.toByteArray()
    assertTrue(ManagedPdfTextExtractor.hasRfc1950ZlibHeader(falseZlibRawStream, 0, falseZlibRawStream.size))
    val falseZlibPdf = buildMinimalPdf("<< /Filter /FlateDecode /Length ${falseZlibRawStream.size} >>", falseZlibRawStream)
    val falseZlibText = ManagedPdfTextExtractor.tryExtractText(falseZlibPdf).getOrThrow()
    assertTrue(falseZlibText.contains("False Zlib Header FDICT Fallback OK"))

    // 4. Decompression bomb > 8 MB fails cleanly
    val bombPayload = ByteArray(ManagedPdfTextExtractor.MAX_DECOMPRESSED_STREAM_BYTES + 1024) { 'A'.code.toByte() }
    val bombCompressed = deflateBytes(bombPayload, nowrap = false)
    val bombPdf = buildMinimalPdf("<< /Filter /FlateDecode /Length ${bombCompressed.size} >>", bombCompressed)
    assertTrue(ManagedPdfTextExtractor.tryExtractText(bombPdf).isFailure)

    // 5. Invalid PDF header & empty payload fail cleanly
    assertTrue(ManagedPdfTextExtractor.tryExtractText("NOT_A_PDF_HEADER".toByteArray()).isFailure)
    assertTrue(ManagedPdfTextExtractor.tryExtractText(ByteArray(0)).isFailure)
  }

  @Test
  fun localRagEngine_chunksDedupsCapsRetrievesCitesQuizzesAndPersistsEncrypted() {
    val (app, prefs) = createTestContext()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val engine = LocalRagStudyEngine(repo) { 1765600000000L }

    // Disallowed extension fails
    assertTrue(engine.ingestBytes("malware.exe", "hello".toByteArray()).isFailure)

    // HTML stripping + ingestion
    val htmlDoc = engine.ingestBytes(
      "notes.html",
      "<h1>Thermodynamics</h1><p>Entropy always increases in an isolated thermodynamic system.</p>".toByteArray()
    ).getOrThrow()
    assertEquals("html", htmlDoc.sourceKind)
    assertFalse(htmlDoc.chunks.first().text.contains("<h1>"))

    // Long markdown with heading tracking + overlapping chunks
    val longBody = buildString {
      append("# Linear Algebra\n")
      repeat(12) { idx ->
        append("Eigenvalues and eigenvectors satisfy A v = lambda v in vector space step $idx. ")
      }
      append("\n## Spectral Theorem\n")
      append("Every symmetric real matrix is orthogonally diagonalizable with real eigenvalues.")
    }
    val mdDoc = engine.ingestText("algebra.md", longBody, "md").getOrThrow()
    assertTrue(mdDoc.chunks.size >= 2)
    assertTrue(mdDoc.chunks.any { it.sectionHeading == "Spectral Theorem" })

    // SHA-256 deduplication returns same docId without duplicating
    val dupDoc = engine.ingestText("algebra_copy.md", longBody, "md").getOrThrow()
    assertEquals(mdDoc.docId, dupDoc.docId)
    assertEquals(2, engine.loadStore().documents.size)

    // Encrypted persistence check (raw pref starts with enc:v1:)
    val rawPref = prefs.getString(RagKnowledgeStoreManager.KEY_RAG_KNOWLEDGE_STORE_ENCRYPTED, null)
    assertNotNull(rawPref)
    assertTrue(rawPref!!.startsWith(CryptoManager.ENCRYPTION_PREFIX))

    // Hybrid BM25 + trigram search & citation formatting
    val hits = engine.search("symmetric matrix orthogonally diagonalizable", topK = 2)
    assertTrue(hits.isNotEmpty())
    assertEquals("algebra.md", hits.first().fileName)
    assertTrue(hits.first().formatCitation().contains("[algebra.md"))

    // Grounded offline answer includes citation
    val answer = engine.formatOfflineExtractiveAnswer("What does Spectral Theorem state?")
    assertTrue(answer.contains("[algebra.md"))

    // Quiz generation + scoring
    val card = engine.generateQuizCard(mdDoc.docId)
    assertNotNull(card)
    assertTrue(engine.evaluateQuizAnswer(card, card!!.answer))
    assertFalse(engine.evaluateQuizAnswer(card, "wrong_answer_xyz"))
    val storeAfterQuiz = engine.loadStore()
    assertEquals(1, storeAfterQuiz.quizCorrectCount)
    assertEquals(2, storeAfterQuiz.quizTotalCount)

    // 1,000-document cap enforcement
    val (capApp, _) = createTestContext()
    val capRepo = DataRepository(capApp, CryptoManager(context = null))
    val capEngine = LocalRagStudyEngine(capRepo)
    repeat(RagKnowledgeStoreManager.MAX_RAG_DOCUMENTS) { i ->
      assertTrue(capEngine.ingestText("doc_$i.txt", "Unique study note content number $i for cap check.", "txt").isSuccess)
    }
    assertTrue(capEngine.ingestText("doc_overflow.txt", "Overflow document beyond cap", "txt").isFailure)

    // 25,000-chunk cap enforcement (respecting 256 chunks/doc cap)
    val (chunkApp, _) = createTestContext()
    val chunkRepo = DataRepository(chunkApp, CryptoManager(context = null))
    val chunkEngine = LocalRagStudyEngine(chunkRepo)
    val hugeParagraph = (1..1400).joinToString(" ") { "Sentence $it explains Fourier transforms and harmonic analysis clearly." }
    var totalCreated = 0
    for (d in 1..RagKnowledgeStoreManager.MAX_RAG_DOCUMENTS) {
      val res = chunkEngine.ingestText("big_$d.txt", "Batch $d: $hugeParagraph", "txt")
      if (res.isFailure) break
      totalCreated += res.getOrThrow().chunkCount
      if (totalCreated >= RagKnowledgeStoreManager.MAX_RAG_CHUNKS) break
    }
    assertEquals(RagKnowledgeStoreManager.MAX_RAG_CHUNKS, chunkEngine.loadStore().documents.sumOf { it.chunks.size })
    assertTrue(chunkEngine.ingestText("overflow.txt", "One more chunk should fail", "txt").isFailure)
  }

  @Test
  fun lanSyncMerge_andToctouCatchup_preserveLocalChunksAndMergeRemoteSummaries() {
    val (app, _) = createTestContext()
    val repo = DataRepository(app, CryptoManager(context = null))
    val engine = LocalRagStudyEngine(repo) { 10_000L }

    // 1. Direct mergeRagDocuments dedup + ordering + cap
    val localDocs = listOf(
      RagDocumentSummary("rag_1", "old.md", "hash_a", "md", 3, 1000L),
      RagDocumentSummary("rag_2", "local.txt", "hash_b", "txt", 2, 2000L)
    )
    val remoteDocs = listOf(
      RagDocumentSummary("rag_1", "renamed_newer.md", "HASH_A", "md", 5, 5000L),
      RagDocumentSummary("rag_3", "desktop.pdf", "hash_c", "pdf", 8, 4000L)
    )
    val merged = LanSyncMergeEngine.mergeRagDocuments(localDocs, remoteDocs)
    assertEquals(3, merged.size)
    assertEquals("rag_1", merged[0].docId)
    assertEquals("renamed_newer.md", merged[0].fileName)
    assertEquals("rag_3", merged[1].docId)
    assertEquals("rag_2", merged[2].docId)

    // 2. TOCTOU catch-up: concurrent local RAG ingest during LAN sync
    val initialLocalDoc = engine.ingestText("local_pre.md", "Pre-sync quantum optics notes.", "md").getOrThrow()
    val preSyncExport = repo.exportSyncBundle(nowMs = 10_000L)
    assertEquals(1, preSyncExport.ragDocuments.size)

    // Remote desktop merged bundle includes initialLocalDoc + remote-only desktop PDF summary
    val remoteDesktopSummary = RagDocumentSummary(
      docId = "rag_desk99",
      fileName = "desktop_slides.pdf",
      contentHash = "hash_desk_99",
      sourceKind = "pdf",
      chunkCount = 14,
      indexedAtMs = 15_000L
    )
    val desktopMerged = CompanionSyncBundle(
      schemaVersion = 2,
      exportedAtMs = 15_000L,
      ragDocuments = listOf(initialLocalDoc.toSummary(), remoteDesktopSummary)
    )

    // Concurrent local document indexed while TCP sync was in flight
    val concurrentDoc = engine.ingestText("concurrent.kt", "fun solveEigenvalue() = 42", "kt").getOrThrow()

    val finalBundle = repo.applyMergedSyncBundleWithLocalCatchup(desktopMerged, preSyncExport)
    assertEquals(3, finalBundle.ragDocuments.size)

    val stored = repo.loadRagKnowledgeStore()
    // Both local chunked documents remain intact with their chunks
    assertEquals(2, stored.documents.size)
    assertTrue(stored.documents.any { it.docId == initialLocalDoc.docId && it.chunks.isNotEmpty() })
    assertTrue(stored.documents.any { it.docId == concurrentDoc.docId && it.chunks.isNotEmpty() })
    // Remote-only summary is stored cleanly in syncedRemoteSummaries
    assertEquals(1, stored.syncedRemoteSummaries.size)
    assertEquals("desktop_slides.pdf", stored.syncedRemoteSummaries.first().fileName)
  }

  private fun awaitUntil(timeoutMs: Long = 2000L, predicate: () -> Boolean) {
    val deadline = System.currentTimeMillis() + timeoutMs
    while (!predicate() && System.currentTimeMillis() < deadline) {
      Thread.sleep(10L)
    }
    assertTrue("Timed out waiting for async ViewModel state condition", predicate())
  }

  @Test
  fun studyImageDecoder_andViewModelRagActions_updateStateCleanly() = runTest {
    // StudyImageDecoder sampling & guardrails
    assertEquals(1, StudyImageDecoder.calculateInSampleSize(800, 600, 1024))
    assertEquals(4, StudyImageDecoder.calculateInSampleSize(4096, 2048, 1024))
    assertTrue(StudyImageDecoder.decodeSampledBitmapFromBytes(ByteArray(0)).isFailure)
    assertTrue(StudyImageDecoder.decodeSampledBitmapFromBytes(ByteArray(StudyImageDecoder.MAX_IMAGE_BYTES + 1)).isFailure)

    val (app, _) = createTestContext()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val engine = LocalRagStudyEngine(repo) { 1765600000000L }
    val doc = engine.ingestText(
      "cad_manual.md",
      "# CAD Activation\nCasting Assistant Devices convert psion waves into structured magic sequences.",
      "md"
    ).getOrThrow()

    val vm = MainScreenViewModel(app, repo, ragStudyEngine = engine, ioDispatcher = testDispatcher)
    awaitUntil { vm.uiState.value.ragDocuments.size == 1 }
    assertTrue(vm.uiState.value.ragChatContextEnabled)

    vm.askRagQuestion("What do Casting Assistant Devices do?")
    awaitUntil { !vm.uiState.value.isRagBusy && vm.uiState.value.ragAnswerPreview?.contains("cad_manual.md") == true }

    vm.summarizeRagDocument(doc.docId)
    awaitUntil { !vm.uiState.value.isRagBusy && vm.uiState.value.ragAnswerPreview?.contains("Summary of [cad_manual.md]") == true }

    vm.generateRagQuiz(doc.docId)
    awaitUntil { vm.uiState.value.activeQuizCard != null }
    assertFalse(vm.uiState.value.isQuizAnswerRevealed)
    vm.revealRagQuizAnswer()
    assertTrue(vm.uiState.value.isQuizAnswerRevealed)
    vm.recordRagQuizAttempt(true)
    awaitUntil { vm.uiState.value.ragQuizCorrectCount == 1 && vm.uiState.value.ragQuizTotalCount == 1 }

    vm.toggleRagChatContext(false)
    awaitUntil { !vm.uiState.value.ragChatContextEnabled }
    assertTrue(engine.buildAugmentedPromptContext("CAD").isEmpty())

    vm.clearAttachedStudyImage()
    assertNull(vm.uiState.value.attachedStudyImageBitmap)
    assertNull(vm.uiState.value.attachedStudyImageLabel)

    vm.sendMessage("Summarize CAD activation")
    assertNull(vm.uiState.value.attachedStudyImageBitmap)
    assertNull(vm.uiState.value.attachedStudyImageLabel)

    vm.removeStudyDocument(doc.docId)
    awaitUntil { vm.uiState.value.ragDocuments.isEmpty() && vm.uiState.value.activeQuizCard == null }
  }

  @Test
  fun localRagEngine_round3RelevanceGateCacheInvalidationAndQuizStopwords() {
    val (app, _) = createTestContext()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val engine = LocalRagStudyEngine(repo) { 1765600000000L }

    val doc = engine.ingestText(
      "cad_notes.md",
      "# CAD Activation\nActually, typically Casting Assistant Devices really convert psion waves into structured magic sequences.",
      "md"
    ).getOrThrow()
    val rev1 = repo.ragStoreRevision()
    assertTrue(rev1 > 0L)

    // 1. Relevance gate suppresses casual greetings while passing topical queries
    val casual = engine.buildAugmentedPromptContext("Hey Miyuki, how are you doing today?", maxChunks = 3)
    assertTrue("Casual chat greeting must not inject noisy RAG chunks", casual.isEmpty())

    val topical = engine.buildAugmentedPromptContext("How do Casting Assistant Devices convert psion waves?", maxChunks = 3)
    assertTrue(topical.isNotEmpty())
    assertTrue(topical.first().contains("[cad_notes.md"))

    // 2. Pre-tokenized index cache invalidates immediately on next document ingestion
    engine.ingestText(
      "orbital.md",
      "# Keplerian Orbits\nEvery planetary trajectory traces a Keplerian ellipse with the focus at the central star.",
      "md"
    ).getOrThrow()
    assertTrue(repo.ragStoreRevision() > rev1)
    val orbitalHits = engine.search("Keplerian ellipse planetary", topK = 2)
    assertTrue(orbitalHits.isNotEmpty())
    assertEquals("orbital.md", orbitalHits.first().fileName)

    // 3. Quiz blank skips stopwords & common adverbs
    val card = engine.generateQuizCard(doc.docId)
    assertNotNull(card)
    val lowerAns = card!!.answer.trim().lowercase()
    assertFalse(lowerAns in setOf("actually", "typically", "really", "into", "their", "however"))
  }

  private class InMemorySharedPreferences : SharedPreferences {
    private val data = mutableMapOf<String, Any?>()
    override fun getAll(): MutableMap<String, *> = data.toMutableMap()
    override fun getString(key: String?, defValue: String?): String? = data[key] as? String ?: defValue
    @Suppress("UNCHECKED_CAST")
    override fun getStringSet(key: String?, defValues: MutableSet<String>?): MutableSet<String>? =
      (data[key] as? MutableSet<String>) ?: defValues
    override fun getInt(key: String?, defValue: Int): Int = data[key] as? Int ?: defValue
    override fun getLong(key: String?, defValue: Long): Long = data[key] as? Long ?: defValue
    override fun getFloat(key: String?, defValue: Float): Float = data[key] as? Float ?: defValue
    override fun getBoolean(key: String?, defValue: Boolean): Boolean = data[key] as? Boolean ?: defValue
    override fun contains(key: String?): Boolean = data.containsKey(key)
    override fun registerOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) {}
    override fun unregisterOnSharedPreferenceChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener?) {}
    override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
      private val pending = mutableMapOf<String, Any?>()
      private val removals = mutableSetOf<String>()
      private var clearAll = false
      override fun putString(key: String?, value: String?): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putStringSet(key: String?, values: MutableSet<String>?): SharedPreferences.Editor = apply { if (key != null) pending[key] = values }
      override fun putInt(key: String?, value: Int): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putLong(key: String?, value: Long): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putFloat(key: String?, value: Float): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun putBoolean(key: String?, value: Boolean): SharedPreferences.Editor = apply { if (key != null) pending[key] = value }
      override fun remove(key: String?): SharedPreferences.Editor = apply { if (key != null) removals.add(key) }
      override fun clear(): SharedPreferences.Editor = apply { clearAll = true }
      override fun commit(): Boolean { apply(); return true }
      override fun apply() {
        if (clearAll) data.clear()
        removals.forEach { data.remove(it) }
        data.putAll(pending)
      }
    }
  }
}
