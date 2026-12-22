package com.joyfulpascal.companion.ai

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import com.joyfulpascal.companion.data.CryptoManager
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.ui.main.MainScreenViewModel
import java.io.File
import java.nio.file.Files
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
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class CozyActivitiesEngineTest {

  private val testDispatcher = UnconfinedTestDispatcher()
  private lateinit var tempDir: File

  @Before
  fun setUp() {
    Dispatchers.setMain(testDispatcher)
    tempDir = Files.createTempDirectory("miyuki_cozy_activities_test_").toFile()
  }

  @After
  fun tearDown() {
    Dispatchers.resetMain()
    tempDir.deleteRecursively()
  }

  private fun createTestContext(): Application {
    val prefs = InMemorySharedPreferences()
    return object : Application() {
      override fun getApplicationContext(): Context = this
      override fun getFilesDir(): File = tempDir
      override fun getSharedPreferences(name: String?, mode: Int): SharedPreferences = prefs
    }
  }

  @Test
  fun studyTriviaBlitz_zeroDocOfflineFallbackDeck_runs5QuestionsTracksStreaksHintsAndBondXp() {
    val app = createTestContext()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val rag = LocalRagStudyEngine(repo) { 1765600000000L }

    assertTrue(CozyActivitiesSessionController.BUILT_IN_TRIVIA_DECK.size >= 10)

    var awardedKind: String? = null
    var awardedXp = 0
    val controller = CozyActivitiesSessionController(
      ragStudyEngine = rag,
      onAwardBondXp = { kind, xp ->
        awardedKind = kind
        awardedXp += xp
      }
    )

    val started = controller.startTriviaBlitz(durationSec = 60)
    assertTrue(started.isActive)
    assertFalse(started.isComplete)
    assertTrue(started.usedOfflineFallbackDeck)
    assertEquals(5, started.totalQuestions)
    assertNotNull(started.currentCard)

    // Answer Q0, Q1, Q2 correct (3x streak), Q3 wrong (hint), Q4 correct -> complete
    for (q in 0 until 5) {
      val card = controller.state.value.trivia.currentCard!!
      val pick = if (q == 3) "WRONG_ANSWER_CHOICE" else card.answer
      val updated = controller.submitTriviaAnswer(pick)
      if (q == 3) {
        assertEquals(false, updated.lastAnswerCorrect)
        assertEquals(0, updated.currentStreak)
        assertTrue(updated.lastFeedback.contains("Hint:"))
      } else {
        assertEquals(true, updated.lastAnswerCorrect)
      }
    }

    val done = controller.state.value.trivia
    assertTrue(done.isComplete)
    assertEquals(4, done.correctCount)
    assertEquals(3, done.maxStreak)
    assertEquals("study_trivia_blitz", awardedKind)
    assertTrue(awardedXp >= 25)
    assertEquals(awardedXp, done.bondXpAwarded)
  }

  @Test
  fun studyTriviaBlitz_withIndexedRagDocuments_usesRagEngineAndAwardsBondXp() {
    val app = createTestContext()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val rag = LocalRagStudyEngine(repo) { 1765600000000L }
    val doc = rag.ingestText(
      "optics.md",
      "# Quantum Optics\nPhoton entanglement links polarization states instantaneously across optical waveguides.\n## Interference\nConstructive interference amplifies coherent wave amplitudes in interferometers.",
      "md"
    ).getOrThrow()

    var awardedXp = 0
    val controller = CozyActivitiesSessionController(
      ragStudyEngine = rag,
      onAwardBondXp = { _, xp -> awardedXp += xp }
    )

    val started = controller.startTriviaBlitz(durationSec = 75, docIdFilter = doc.docId)
    assertFalse("Indexed RAG docs must drive Trivia Blitz directly", started.usedOfflineFallbackDeck)
    assertEquals("optics.md", started.currentCard?.fileName)
    assertEquals(75, started.remainingSeconds)

    // Verify all 5 questions in a blitz are distinct even when the RAG doc only has 2 chunks!
    val seenQuestions = LinkedHashSet<String>()
    repeat(5) {
      val card = controller.state.value.trivia.currentCard!!
      assertTrue("Blitz must not repeat identical questions", seenQuestions.add(card.question.trim()))
      val res = controller.submitTriviaAnswer(card.answer)
      assertEquals(true, res.lastAnswerCorrect)
    }

    val done = controller.state.value.trivia
    assertTrue(done.isComplete)
    assertEquals(5, done.correctCount)
    assertEquals(5, done.maxStreak)
    assertTrue(awardedXp >= 30)
  }

  @Test
  fun studyTriviaBlitz_countdownTimerAndTimeout_workDeterministically() {
    val app = createTestContext()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val rag = LocalRagStudyEngine(repo) { 1765600000000L }

    var awardedXp = 0
    val controller = CozyActivitiesSessionController(
      ragStudyEngine = rag,
      onAwardBondXp = { _, xp -> awardedXp += xp }
    )

    // Timeout with 0 answers -> 0 XP and clean feedback without "+0 Bond XP"
    controller.startTriviaBlitz(durationSec = 45)
    assertEquals(45, controller.state.value.trivia.remainingSeconds)
    repeat(45) { controller.tickTriviaSecond() }
    val emptyTimeout = controller.state.value.trivia
    assertTrue(emptyTimeout.isComplete)
    assertEquals(0, emptyTimeout.remainingSeconds)
    assertEquals(0, emptyTimeout.bondXpAwarded)
    assertEquals(0, awardedXp)
    assertFalse(emptyTimeout.lastFeedback.contains("+0 Bond XP"))

    // Timeout after answering 2 correctly -> awards Bond XP cleanly
    controller.startTriviaBlitz(durationSec = 45)
    repeat(2) {
      val card = controller.state.value.trivia.currentCard!!
      controller.submitTriviaAnswer(card.answer)
    }
    repeat(45) { controller.tickTriviaSecond() }
    val partialTimeout = controller.state.value.trivia
    assertTrue(partialTimeout.isComplete)
    assertEquals(2, partialTimeout.correctCount)
    assertTrue(partialTimeout.bondXpAwarded >= 20)
    assertEquals(partialTimeout.bondXpAwarded, awardedXp)
  }

  @Test
  fun rpsQuickPlay_bestOf3AndViewModelBondIntegration_workCleanlyAndIdempotently() = runTest {
    val app = createTestContext()
    val repo = DataRepository(app, CryptoManager(context = null), ioDispatcher = testDispatcher)
    val rag = LocalRagStudyEngine(repo) { 1765600000000L }
    val vm = MainScreenViewModel(app, repo, ragStudyEngine = rag, ioDispatcher = testDispatcher)

    val xpStart = vm.uiState.value.bondState.trustXp
    val rpsStart = vm.cozyActivities.startRpsMatch()
    assertTrue(rpsStart.isActive)
    assertFalse(rpsStart.isComplete)

    // Round 1: Tie
    val r1 = vm.cozyActivities.playRpsMove(RpsMove.ROCK, forcedMiyukiMove = RpsMove.ROCK)
    assertEquals(RpsOutcome.TIE, r1.lastOutcome)
    assertEquals(1, r1.ties)
    assertFalse(r1.isComplete)

    // Round 2: Miyuki wins with Scissors vs Paper
    val r2 = vm.cozyActivities.playRpsMove(RpsMove.PAPER, forcedMiyukiMove = RpsMove.SCISSORS)
    assertEquals(RpsOutcome.MIYUKI_WIN, r2.lastOutcome)
    assertEquals(1, r2.miyukiWins)
    assertFalse(r2.isComplete)

    // Round 3: Miyuki wins 2-0 -> match complete + Bond XP added to MainScreenViewModel bondState
    val r3 = vm.cozyActivities.playRpsMove(RpsMove.ROCK, forcedMiyukiMove = RpsMove.PAPER)
    assertEquals(RpsOutcome.MIYUKI_WIN, r3.lastOutcome)
    assertEquals(2, r3.miyukiWins)
    assertTrue(r3.isComplete)
    assertTrue(r3.bondXpAwarded >= 20)
    assertEquals(xpStart + r3.bondXpAwarded, vm.uiState.value.bondState.trustXp)

    // Starting a new match cleanly resets counters while preserving earned Bond XP
    val rematch = vm.cozyActivities.startRpsMatch()
    assertEquals(0, rematch.roundNumber)
    assertEquals(0, rematch.userWins)
    assertEquals(0, rematch.miyukiWins)
    assertEquals(xpStart + r3.bondXpAwarded, vm.uiState.value.bondState.trustXp)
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
