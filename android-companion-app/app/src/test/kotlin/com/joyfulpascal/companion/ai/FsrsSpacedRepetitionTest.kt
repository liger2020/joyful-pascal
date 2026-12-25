package com.joyfulpascal.companion.ai

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.FsrsCardState
import com.joyfulpascal.companion.data.RagDocumentSummary
import com.joyfulpascal.companion.data.RagKnowledgeStore
import com.joyfulpascal.companion.data.RagKnowledgeStoreManager
import com.joyfulpascal.companion.data.RagQuizCard
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.main.StudyCoachDelegate
import java.io.File
import java.nio.file.Files
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlin.math.roundToLong
import kotlinx.serialization.json.Json
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

class FsrsSpacedRepetitionTest {

  private lateinit var tempDir: File
  private var nowMs: Long = 1_765_600_000_000L

  @Before
  fun setUp() {
    tempDir = Files.createTempDirectory("miyuki_fsrs_test_").toFile()
    nowMs = 1_765_600_000_000L
  }

  @After
  fun tearDown() {
    tempDir.deleteRecursively()
  }

  private fun createEngine(): Pair<LocalRagStudyEngine, DataRepository> {
    val prefs = InMemorySharedPreferences()
    val app = object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }
    val repo = DataRepository(app, CryptoManager(context = null))
    val engine = LocalRagStudyEngine(repo) { nowMs }
    return engine to repo
  }

  @Test
  fun computeRetrievability_decaysMonotonicallyFromOneToZero() {
    val r0 = FsrsSpacedRepetitionScheduler.computeRetrievability(10f, 0.0)
    val r1 = FsrsSpacedRepetitionScheduler.computeRetrievability(10f, 1.0)
    val r10 = FsrsSpacedRepetitionScheduler.computeRetrievability(10f, 10.0)
    val r90 = FsrsSpacedRepetitionScheduler.computeRetrievability(10f, 90.0)
    val r3650 = FsrsSpacedRepetitionScheduler.computeRetrievability(10f, 3650.0)

    assertEquals(1.0f, r0, 0.0001f)
    assertTrue(r0 > r1)
    assertTrue(r1 > r10)
    assertTrue(r10 > r90)
    assertEquals(0.5f, r90, 0.001f)
    assertTrue(r3650 in 0.0f..0.03f)
    assertEquals(0.0f, FsrsSpacedRepetitionScheduler.computeRetrievability(0f, 5.0), 0.0001f)
    assertEquals(0.0f, FsrsSpacedRepetitionScheduler.computeRetrievability(Float.NaN, 5.0), 0.0001f)
  }

  @Test
  fun scheduleReview_firstReviewOrdersAgainHardGoodEasyAndMatchesDesktopConstants() {
    val base = FsrsCardState(cardKey = "rag_1_c0", docId = "rag_1", state = "New")

    val again = FsrsSpacedRepetitionScheduler.scheduleReview(base, FsrsRating.AGAIN, nowMs)
    val hard = FsrsSpacedRepetitionScheduler.scheduleReview(base, FsrsRating.HARD, nowMs)
    val good = FsrsSpacedRepetitionScheduler.scheduleReview(base, FsrsRating.GOOD, nowMs)
    val easy = FsrsSpacedRepetitionScheduler.scheduleReview(base, FsrsRating.EASY, nowMs)

    assertTrue(again.stabilityDays < hard.stabilityDays)
    assertTrue(hard.stabilityDays < good.stabilityDays)
    assertTrue(good.stabilityDays < easy.stabilityDays)

    assertTrue(again.dueUtcMs < hard.dueUtcMs)
    assertTrue(hard.dueUtcMs < good.dueUtcMs)
    assertTrue(good.dueUtcMs < easy.dueUtcMs)

    assertTrue(again.difficulty > hard.difficulty)
    assertTrue(hard.difficulty > good.difficulty)
    assertTrue(good.difficulty > easy.difficulty)

    assertEquals(2.4f, good.stabilityDays, 0.0001f)
    assertEquals(5.0f, good.difficulty, 0.0001f)
    assertEquals(1, again.lapses)
    assertEquals(1, good.reps)
    assertEquals("New", base.state)
  }

  @Test
  fun scheduleReview_repeatedGoodGrowsStabilityAndAgainTriggersRelearning() {
    val t0 = nowMs
    val c1 = FsrsSpacedRepetitionScheduler.scheduleReview(null, FsrsRating.GOOD, t0)
    assertEquals("Review", c1.state)

    val t1 = c1.dueUtcMs
    val c2 = FsrsSpacedRepetitionScheduler.scheduleReview(c1, FsrsRating.GOOD, t1)
    val t2 = c2.dueUtcMs
    val c3 = FsrsSpacedRepetitionScheduler.scheduleReview(c2, FsrsRating.GOOD, t2)

    assertTrue(c2.stabilityDays > c1.stabilityDays)
    assertTrue(c3.stabilityDays > c2.stabilityDays)
    assertTrue((c2.dueUtcMs - t1) > (c1.dueUtcMs - t0))
    assertTrue((c3.dueUtcMs - t2) > (c2.dueUtcMs - t1))
    assertEquals(3, c3.reps)

    val lapseTime = t2 + 86_400_000L
    val lapsed = FsrsSpacedRepetitionScheduler.scheduleReview(c3, FsrsRating.AGAIN, lapseTime)
    assertEquals(1, lapsed.lapses)
    assertEquals("Relearning", lapsed.state)
    assertTrue(lapsed.stabilityDays < c3.stabilityDays)
    assertTrue(lapsed.difficulty > c3.difficulty)
    val relearnMinutes = (lapsed.dueUtcMs - lapseTime).toDouble() / 60_000.0
    assertTrue("Expected relearn interval in 5..35 min, got $relearnMinutes", relearnMinutes in 5.0..35.0)
  }

  @Test
  fun localRagStudyEngine_prioritizesOverdueCards_updatesStatsOnce_andPrunesOnRemove() {
    val (engine, _) = createEngine()
    val studyDoc = """
      # Algorithms
      Quicksort partitions arrays around a pivot element for efficient sorting.

      # Cryptography
      Authenticated encryption combines confidentiality with cryptographic integrity verification.

      # Linear Algebra
      Eigenvectors preserve their direction under linear matrix transformations.
    """.trimIndent()

    val doc = engine.ingestText("cs_notes.md", studyDoc, "md").getOrThrow()
    assertEquals(3, doc.chunks.size)
    assertEquals(3, engine.getDueCardCount())

    val card0 = engine.generateQuizCard()
    assertNotNull(card0)
    assertTrue(card0!!.chunkId.isNotBlank())
    assertFalse(engine.evaluateQuizAnswer(card0, "DefinitelyWrongAnswer"))

    val card1 = engine.generateQuizCard()!!
    assertTrue(engine.evaluateQuizAnswer(card1, card1.answer))

    val card2 = engine.generateQuizCard()!!
    val easyState = engine.reviewQuizCard(card2, FsrsRating.EASY)
    assertNotNull(easyState)
    assertEquals("Review", easyState!!.state)

    val storeAfter = engine.loadStore()
    assertEquals(3, storeAfter.quizTotalCount)
    assertEquals(2, storeAfter.quizCorrectCount)
    assertEquals(3, storeAfter.fsrsCards.size)

    // Advance 30 minutes: only failed card0 is due again; card1 & card2 are days away
    nowMs += 30L * 60_000L
    assertEquals(1, engine.getDueCardCount())

    val nextCard = engine.generateQuizCard()
    assertNotNull(nextCard)
    assertEquals(card0.chunkId, nextCard!!.chunkId)

    assertTrue(engine.removeDocument(doc.docId))
    assertEquals(0, engine.loadStore().fsrsCards.size)
    assertEquals(0, engine.getDueCardCount())
  }

  @Test
  fun cozyActivitiesTriviaBlitz_receivesFiveDistinctRagCardsAndRecordsFsrs() {
    val (engine, _) = createEngine()
    val fiveSections = """
      # One
      Photosynthesis transforms sunlight into chemical energy inside plant chloroplasts.

      # Two
      Thermodynamics studies heat transfer and entropy across physical systems.

      # Three
      Mitochondria synthesize adenosine triphosphate for cellular respiration.

      # Four
      Polymorphism allows objects to share unified interfaces with specialized behavior.

      # Five
      Backpropagation computes parameter gradients efficiently across neural network layers.
    """.trimIndent()

    val doc = engine.ingestText("multi_topic.md", fiveSections, "md").getOrThrow()
    assertEquals(5, doc.chunks.size)

    val controller = CozyActivitiesSessionController(engine)
    val started = controller.startTriviaBlitz()
    assertTrue(started.isActive)
    assertFalse(started.usedOfflineFallbackDeck)

    val seenChunkIds = HashSet<String>()
    repeat(CozyActivitiesSessionController.QUESTIONS_PER_BLITZ) { idx ->
      val cur = controller.state.value.trivia.currentCard
      assertNotNull("Expected card at index $idx", cur)
      assertTrue("Expected distinct chunk at index $idx", seenChunkIds.add(cur!!.chunkId))
      controller.submitTriviaAnswer(cur.answer)
    }
    assertTrue(controller.state.value.trivia.isComplete)
    assertEquals(5, controller.state.value.trivia.correctCount)
    assertEquals(5, engine.loadStore().fsrsCards.size)
  }

  @Test
  fun sanitizeStore_clampsNanAndInvalidValues_andPreservesLegacyJsonCompatibility() {
    val legacyJson = """
      {"version":1,"ragChatContextEnabled":true,"quizCorrectCount":2,"quizTotalCount":4,
      "documents":[{"docId":"rag_legacy","fileName":"legacy.txt","contentHash":"abc","sourceKind":"txt",
      "charCount":42,"chunkCount":1,"indexedAtMs":1000,
      "chunks":[{"chunkId":"rag_legacy_c0","docId":"rag_legacy","fileName":"legacy.txt",
      "sectionHeading":"Intro","chunkIndex":0,"text":"Spaced repetition strengthens recall effectively."}]}]}
    """.trimIndent()

    val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }
    val decoded = json.decodeFromString<RagKnowledgeStore>(legacyJson)
    assertTrue(decoded.fsrsCards.isEmpty())

    val dirty = decoded.copy(
      fsrsCards = listOf(
        FsrsCardState(
          cardKey = "rag_legacy_c0",
          docId = "rag_legacy",
          stabilityDays = Float.NaN,
          difficulty = 99.0f,
          reps = -3,
          lapses = -1,
          state = "BogusState",
          lastReviewUtcMs = -5L,
          dueUtcMs = -10L,
          updatedAtUtcMs = -1L
        ),
        FsrsCardState(
          cardKey = "rag_legacy_c0",
          docId = "rag_legacy",
          stabilityDays = 10.0f
        ),
        FsrsCardState(
          cardKey = "rag_orphan_c0",
          docId = "rag_missing_doc",
          stabilityDays = 5.0f
        )
      )
    )

    val sanitized = RagKnowledgeStoreManager.sanitizeStore(dirty)
    assertEquals(1, sanitized.fsrsCards.size)
    val c = sanitized.fsrsCards.first()
    assertEquals("rag_legacy_c0", c.cardKey)
    assertEquals(0f, c.stabilityDays, 0.0001f)
    assertEquals(10.0f, c.difficulty, 0.0001f)
    assertEquals(0, c.reps)
    assertEquals(0, c.lapses)
    assertEquals("New", c.state)
    assertEquals(0L, c.lastReviewUtcMs)
    assertEquals(0L, c.dueUtcMs)
    assertEquals(0L, c.updatedAtUtcMs)
  }

  @Test
  fun auditRegressions_roundingParity_overflow_firstReviewAgainAtEpochZero_andPositiveInfinity() {
    // [LOW-1] +Infinity elapsed time decays retrievability to 0.0f
    assertEquals(0.0f, FsrsSpacedRepetitionScheduler.computeRetrievability(10f, Double.POSITIVE_INFINITY), 0.0001f)
    assertEquals(1.0f, FsrsSpacedRepetitionScheduler.computeRetrievability(10f, Double.NEGATIVE_INFINITY), 0.0001f)

    // [MEDIUM-1] Exact midpoint (78_595_312.50 ms) matches Desktop AwayFromZero -> 78_595_313L
    val midpointStability = 207f / 2048f
    val exactMs = FsrsSpacedRepetitionScheduler.computeIntervalDays(midpointStability, 0.50f) * FsrsSpacedRepetitionScheduler.MS_PER_DAY
    assertEquals(78_595_312.5, exactMs, 0.0001)
    assertEquals(78_595_313L, exactMs.roundToLong())

    // [HIGH-3] Saturating dueUtcMs prevents 64-bit wrap to negative
    val maxTime = FsrsSpacedRepetitionScheduler.scheduleReview(null, FsrsRating.GOOD, Long.MAX_VALUE - 1000L)
    assertEquals(Long.MAX_VALUE, maxTime.dueUtcMs)
    assertFalse(FsrsSpacedRepetitionScheduler.isDue(maxTime, Long.MAX_VALUE - 1000L))

    // [HIGH-4] First-review Again at epoch 0 does NOT re-trigger isFirstReview on review 2
    val r1 = FsrsSpacedRepetitionScheduler.scheduleReview(null, FsrsRating.AGAIN, 0L)
    assertEquals(1, r1.lapses)
    assertEquals("Learning", r1.state)
    val r2 = FsrsSpacedRepetitionScheduler.scheduleReview(r1, FsrsRating.AGAIN, 900_000L)
    assertEquals("Relearning", r2.state)
    assertEquals(2, r2.lapses)
    assertTrue(r2.stabilityDays < r1.stabilityDays)
    assertTrue(r2.difficulty > r1.difficulty)

    // [LOW-2] Saturating reps/lapses and trimmed state
    val extreme = FsrsCardState(state = "  Review  ", stabilityDays = 5f, reps = Int.MAX_VALUE, lapses = Int.MAX_VALUE, lastReviewUtcMs = 1000L)
    assertEquals(Int.MAX_VALUE, FsrsSpacedRepetitionScheduler.scheduleReview(extreme, FsrsRating.GOOD, 86_401_000L).reps)
    assertEquals(Int.MAX_VALUE, FsrsSpacedRepetitionScheduler.scheduleReview(extreme, FsrsRating.AGAIN, 86_401_000L).lapses)
  }

  @OptIn(ExperimentalCoroutinesApi::class)
  @Test
  fun auditRegressions_caseInsensitiveKeys_orphanPruning_capEviction_studyAhead_andStudyCoachDelegate() {
    val prefs = InMemorySharedPreferences()
    val app = object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }
    val repo = DataRepository(app, CryptoManager(context = null))
    val engine = LocalRagStudyEngine(repo) { nowMs }

    val docA = engine.ingestText(
      "doc_a.md",
      """
      # SecA
      Quantum entanglement links particle states across arbitrary spatial distances.

      # SecB
      Superposition lets quantum bits occupy linear combinations of basis states.
      """.trimIndent(),
      "md"
    ).getOrThrow()

    // [HIGH-1] Mixed-case existing FSRS cardKey updates in place without silent drop
    repo.updateRagKnowledgeStore { store ->
      store.copy(
        fsrsCards = listOf(
          FsrsCardState(
            cardKey = docA.chunks[0].chunkId.uppercase(),
            docId = docA.docId.uppercase(),
            stabilityDays = 2.4f,
            difficulty = 5.0f,
            reps = 1,
            state = "Review",
            lastReviewUtcMs = nowMs - 86_400_000L,
            dueUtcMs = nowMs + 86_400_000L,
            updatedAtUtcMs = nowMs - 86_400_000L
          )
        )
      )
    }
    assertEquals(1, engine.getDueCardCount(docA.docId))

    val card0 = RagQuizCard(cardId = "cid0", docId = docA.docId, answer = "Quantum", chunkId = docA.chunks[0].chunkId)
    val updated0 = engine.reviewQuizCard(card0, FsrsRating.GOOD)
    assertNotNull(updated0)
    assertEquals(2, updated0!!.reps)
    assertEquals(1, engine.loadStore().fsrsCards.size)
    assertEquals(2, engine.loadStore().fsrsCards.first().reps)

    // [MEDIUM-2] Study-ahead rotation avoids repeating just-reviewed card when all cards are future-scheduled
    val card1 = RagQuizCard(cardId = "cid1", docId = docA.docId, answer = "Superposition", chunkId = docA.chunks[1].chunkId)
    engine.reviewQuizCard(card1, FsrsRating.EASY)
    engine.reviewQuizCard(card0, FsrsRating.AGAIN)
    nowMs += 20L * 60_000L
    engine.reviewQuizCard(card0, FsrsRating.GOOD)
    val nextStudyAhead = engine.generateQuizCard(docA.docId)
    assertEquals(docA.chunks[1].chunkId, nextStudyAhead!!.chunkId)

    // [HIGH-2] Orphan doc-bound cards pruned even when 0 documents remain
    val prunedEmptyDocs = RagKnowledgeStoreManager.sanitizeStore(
      RagKnowledgeStore(
        documents = emptyList(),
        fsrsCards = listOf(FsrsCardState(cardKey = "rag_gone_c0", docId = "rag_gone", stabilityDays = 2f))
      )
    )
    assertTrue(prunedEmptyDocs.fsrsCards.isEmpty())

    // [HIGH-2] 400-card cap evicts stale entry instead of dropping newest review
    repo.updateRagKnowledgeStore { store ->
      val filled = ArrayList(store.fsrsCards)
      var i = 0
      while (filled.size < LocalRagStudyEngine.MAX_TOTAL_CHUNKS) {
        filled.add(FsrsCardState(cardKey = "synthetic_stale_$i", docId = "", stabilityDays = 1f, updatedAtUtcMs = 1000L + i))
        i++
      }
      store.copy(fsrsCards = filled)
    }
    assertEquals(LocalRagStudyEngine.MAX_TOTAL_CHUNKS, engine.loadStore().fsrsCards.size)

    val freshCard = RagQuizCard(cardId = "fresh_new_card", docId = docA.docId, answer = "Fresh", chunkId = "fresh_new_card")
    assertNotNull(engine.reviewQuizCard(freshCard, FsrsRating.GOOD))
    val afterEvict = engine.loadStore()
    assertEquals(LocalRagStudyEngine.MAX_TOTAL_CHUNKS, afterEvict.fsrsCards.size)
    assertTrue(afterEvict.fsrsCards.any { it.cardKey == "fresh_new_card" })

    // [HIGH-5] StudyCoachDelegate.recordRagQuizAttempt routes through FSRS reviewQuizCard
    val uiState = MutableStateFlow(CompanionUiState(activeQuizCard = card1))
    val dispatcher = UnconfinedTestDispatcher()
    val delegate = StudyCoachDelegate(
      application = app,
      scope = CoroutineScope(dispatcher),
      ioDispatcher = dispatcher,
      uiState = uiState,
      ragStudyEngine = engine,
      geminiNanoEngine = GeminiNanoEngine()
    )
    val repsBeforeDelegate = engine.loadStore().fsrsCards.first { it.cardKey.equals(card1.chunkId, ignoreCase = true) }.reps
    delegate.recordRagQuizAttempt(correct = true)
    val repsAfterDelegate = engine.loadStore().fsrsCards.first { it.cardKey.equals(card1.chunkId, ignoreCase = true) }.reps
    assertEquals(repsBeforeDelegate + 1, repsAfterDelegate)
  }

  @Test
  fun lanSyncMergeEngine_mergeFsrsCards_isCommutativeIdempotentAndMatchesDesktop() {
    val local = listOf(
      FsrsCardState(
        cardKey = "rag_docA_c0",
        docId = "rag_docA",
        stabilityDays = 3.173f,
        difficulty = 5.28f,
        reps = 2,
        lapses = 0,
        state = "Review",
        lastReviewUtcMs = 1_765_600_000_000L,
        dueUtcMs = 1_765_874_147_200L,
        updatedAtUtcMs = 1_765_600_000_000L
      ),
      FsrsCardState(
        cardKey = "rag_docA_c1",
        docId = "",
        stabilityDays = 1.2f,
        difficulty = 6.0f,
        reps = 1,
        lapses = 2,
        state = "Relearning",
        lastReviewUtcMs = 1_765_500_000_000L,
        dueUtcMs = 1_765_500_840_000L,
        updatedAtUtcMs = 1_765_500_000_000L
      )
    )
    val remote = listOf(
      FsrsCardState(
        cardKey = "RAG_DOCA_C0",
        docId = "rag_docA",
        stabilityDays = 7.45f,
        difficulty = 4.92f,
        reps = 1,
        lapses = 1,
        state = "Review",
        lastReviewUtcMs = 1_765_650_000_000L,
        dueUtcMs = 1_766_293_680_000L,
        updatedAtUtcMs = 1_765_650_000_000L
      ),
      FsrsCardState(
        cardKey = "rag_docA_c1",
        docId = "rag_docA",
        stabilityDays = 1.2f,
        difficulty = 6.0f,
        reps = 1,
        lapses = 1,
        state = "Relearning",
        lastReviewUtcMs = 1_765_500_000_000L,
        dueUtcMs = 1_765_500_840_000L,
        updatedAtUtcMs = 1_765_500_000_000L
      ),
      FsrsCardState(
        cardKey = "rag_docB_c0",
        docId = "rag_docB",
        stabilityDays = 5.83f,
        difficulty = 3.22f,
        reps = 1,
        lapses = 0,
        state = "Review",
        lastReviewUtcMs = 1_765_700_000_000L,
        dueUtcMs = 1_766_203_712_000L,
        updatedAtUtcMs = 1_765_700_000_000L
      )
    )

    val ab = LanSyncMergeEngine.mergeFsrsCards(local, remote)
    val ba = LanSyncMergeEngine.mergeFsrsCards(remote, local)
    val abb = LanSyncMergeEngine.mergeFsrsCards(ab, remote)
    val aba = LanSyncMergeEngine.mergeFsrsCards(ab, local)

    assertEquals(3, ab.size)
    assertEquals(ab, ba)
    assertEquals(ab, abb)
    assertEquals(ab, aba)

    val c0 = ab.first { it.cardKey.equals("rag_docA_c0", ignoreCase = true) }
    assertEquals(7.45f, c0.stabilityDays, 1e-4f)
    assertEquals(2, c0.reps)
    assertEquals(1, c0.lapses)

    val c1 = ab.first { it.cardKey.equals("rag_docA_c1", ignoreCase = true) }
    assertEquals("rag_docA", c1.docId)
    assertEquals(2, c1.lapses)

    val (mergedBundle, report) = LanSyncMergeEngine.mergeBundles(
      CompanionSyncBundle(exportedAtMs = 1_765_600_000_000L, fsrsCards = local),
      CompanionSyncBundle(exportedAtMs = 1_765_700_000_000L, fsrsCards = remote)
    )
    assertEquals(3, mergedBundle.fsrsCards.size)
    assertEquals(3, report.fsrsCardsCount)
    assertTrue(report.toSummaryString().contains("3 study cards"))

    // Associativity: (a U b) U c == a U (b U c) on mixed reps/lapses/docId triple
    val cardA = FsrsCardState("k_assoc", "docA", 5.0f, 5.0f, 2, 0, "Review", 100L, 200L, 100L)
    val cardB = FsrsCardState("k_assoc", "", 2.0f, 5.0f, 1, 2, "Review", 100L, 200L, 100L)
    val cardC = FsrsCardState("k_assoc", "docB", 1.0f, 5.0f, 2, 1, "Review", 100L, 200L, 100L)
    val leftAssoc = LanSyncMergeEngine.mergeFsrsCards(
      LanSyncMergeEngine.mergeFsrsCards(listOf(cardA), listOf(cardB)),
      listOf(cardC)
    )
    val rightAssoc = LanSyncMergeEngine.mergeFsrsCards(
      listOf(cardA),
      LanSyncMergeEngine.mergeFsrsCards(listOf(cardB), listOf(cardC))
    )
    assertEquals(leftAssoc, rightAssoc)
    assertEquals(2, leftAssoc.first().reps)
    assertEquals(2, leftAssoc.first().lapses)
    assertEquals("docB", leftAssoc.first().docId)

    // Mixed-case allowedDocIds in sanitizeFsrsCards
    val mixedCaseFiltered = RagKnowledgeStoreManager.sanitizeFsrsCards(
      listOf(FsrsCardState(cardKey = "k1", docId = "rag_MixedDoc", stabilityDays = -0.0f, difficulty = 5.12346f)),
      allowedDocIds = setOf("RAG_MIXEDDOC")
    )
    assertEquals(1, mixedCaseFiltered.size)
    assertEquals(0.0f, mixedCaseFiltered.first().stabilityDays, 0.0f)
    assertEquals(5.1235f, mixedCaseFiltered.first().difficulty, 1e-5f)
  }

  @Test
  fun lanSyncBundle_crossPlatformDesktopJson_andLocalCatchupPreservesFsrsReviews() {
    val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }
    val desktopPayload = """
      {
        "schemaVersion": 2,
        "exportedAtMs": 1765700000000,
        "settings": {},
        "pinnedMemories": [],
        "memoryBlocks": [],
        "chatHistory": [],
        "ragDocuments": [
          {
            "docId": "rag_desktop_only",
            "fileName": "desktop_guide.md",
            "contentHash": "1111222233334444555566667777888899990000aaaabbbbccccddddeeeeffff",
            "sourceKind": "md",
            "chunkCount": 2,
            "indexedAtMs": 1765650000000
          }
        ],
        "fsrsCards": [
          {
            "cardKey": "rag_desktop_only_c0",
            "docId": "rag_desktop_only",
            "stabilityDays": 3.173,
            "difficulty": 5.28,
            "reps": 1,
            "lapses": 0,
            "state": "Review",
            "lastReviewUtcMs": 1765650000000,
            "dueUtcMs": 1765924147200,
            "updatedAtUtcMs": 1765650000000
          }
        ]
      }
    """.trimIndent()

    val decoded = json.decodeFromString<CompanionSyncBundle>(desktopPayload)
    assertEquals(1, decoded.fsrsCards.size)
    assertEquals("rag_desktop_only_c0", decoded.fsrsCards.first().cardKey)
    assertEquals(3.173f, decoded.fsrsCards.first().stabilityDays, 1e-4f)

    // Legacy v2 payload without fsrsCards decodes cleanly
    val legacyPayload = """{"schemaVersion":2,"exportedAtMs":1765600000000,"settings":{},"pinnedMemories":[],"memoryBlocks":[],"chatHistory":[]}"""
    val decodedLegacy = json.decodeFromString<CompanionSyncBundle>(legacyPayload)
    assertTrue(decodedLegacy.fsrsCards.isEmpty())

    // Repository catchup preserves in-flight local review AND keeps remote-doc FSRS card
    val (engine, repo) = createEngine()
    val localDoc = engine.ingestText(
      "phone_notes.md",
      "# Calculus\nDerivatives measure instantaneous slopes along smooth continuous curves.",
      "md"
    ).getOrThrow()

    val exportedBeforeFlight = repo.exportSyncBundle(nowMs = nowMs)

    // Simulate user reviewing a local card while LAN sync is in flight
    val card = engine.generateQuizCard(localDoc.docId)!!
    val reviewedInFlight = engine.reviewQuizCard(card, FsrsRating.EASY)!!
    assertEquals(1, reviewedInFlight.reps)

    val mergedFromServer = LanSyncMergeEngine.mergeBundles(exportedBeforeFlight, decoded).first
    val finalApplied = repo.applyMergedSyncBundleWithLocalCatchup(mergedFromServer, exportedBeforeFlight)

    assertEquals(2, finalApplied.fsrsCards.size)
    val stored = repo.loadRagKnowledgeStore()
    assertEquals(1, stored.documents.size)
    assertEquals(1, stored.syncedRemoteSummaries.size)
    assertEquals(2, stored.fsrsCards.size)
    assertTrue(stored.fsrsCards.any { it.cardKey == reviewedInFlight.cardKey && it.reps == 1 })
    assertTrue(stored.fsrsCards.any { it.cardKey == "rag_desktop_only_c0" && it.docId == "rag_desktop_only" })
  }

  @OptIn(ExperimentalCoroutinesApi::class)
  @Test
  fun studyCoachDelegate_reviewRagQuizCard_updatesDueTodayCountAndFeedbackForAllRatings() {
    val prefs = InMemorySharedPreferences()
    val app = object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }
    val repo = DataRepository(app, CryptoManager(context = null))
    val engine = LocalRagStudyEngine(repo) { nowMs }
    val doc = engine.ingestText(
      "fsrs_ui_mobile.md",
      "# Section Alpha\n" +
        "Vulkan pipelines compile shader stages ahead of time to reduce frame hitching on mobile GPUs.\n" +
        "# Section Beta\n" +
        "Spaced repetition intervals expand exponentially when cards are recalled accurately.",
      "md"
    ).getOrThrow()
    assertEquals(2, doc.chunks.size)

    val uiState = MutableStateFlow(CompanionUiState())
    val dispatcher = UnconfinedTestDispatcher()
    val delegate = StudyCoachDelegate(
      application = app,
      scope = CoroutineScope(dispatcher),
      ioDispatcher = dispatcher,
      uiState = uiState,
      ragStudyEngine = engine,
      geminiNanoEngine = GeminiNanoEngine()
    )

    delegate.applyRagStore(engine.loadStore())
    assertEquals(2, uiState.value.ragDueCardCount)

    // Null activeQuizCard must NOT inflate quiz totals
    delegate.reviewRagQuizCard(FsrsRating.GOOD)
    assertEquals(0, uiState.value.ragQuizTotalCount)

    delegate.generateRagQuiz(doc.docId)
    assertNotNull(uiState.value.activeQuizCard)

    delegate.reviewRagQuizCard(FsrsRating.HARD)
    assertEquals(1, uiState.value.ragDueCardCount)
    assertEquals(1, uiState.value.ragQuizCorrectCount)
    assertEquals(1, uiState.value.ragQuizTotalCount)
    assertTrue(uiState.value.ragLastFsrsFeedback.orEmpty().startsWith("Hard • Next review in "))

    delegate.reviewRagQuizCard(FsrsRating.EASY)
    assertEquals(0, uiState.value.ragDueCardCount)
    assertEquals(2, uiState.value.ragQuizCorrectCount)
    assertEquals(2, uiState.value.ragQuizTotalCount)
    assertTrue(uiState.value.ragLastFsrsFeedback.orEmpty().startsWith("Easy • Next review in "))

    delegate.reviewRagQuizCard(FsrsRating.AGAIN)
    assertEquals(2, uiState.value.ragQuizCorrectCount)
    assertEquals(3, uiState.value.ragQuizTotalCount)
    assertTrue(uiState.value.ragLastFsrsFeedback.orEmpty().startsWith("Again • Next review in "))

    // Interval rounding boundary checks matching Desktop 1:1
    assertEquals("1h", StudyCoachDelegate.formatNextReviewInterval(59L * 60_000L + 40_000L))
    assertEquals("1.0d", StudyCoachDelegate.formatNextReviewInterval(23L * 3_600_000L + 2_400_000L))
    assertEquals("10d", StudyCoachDelegate.formatNextReviewInterval((9.96 * 86_400_000L).toLong()))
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
