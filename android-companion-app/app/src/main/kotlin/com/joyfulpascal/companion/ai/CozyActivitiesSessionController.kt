package com.joyfulpascal.companion.ai

import com.joyfulpascal.companion.data.RagQuizCard
import kotlin.random.Random
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update

enum class RpsMove(val displayName: String) {
  ROCK("Rock"),
  PAPER("Paper"),
  SCISSORS("Scissors")
}

enum class RpsOutcome {
  NONE,
  USER_WIN,
  MIYUKI_WIN,
  TIE
}

data class BuiltInTriviaQuestion(
  val topic: String,
  val question: String,
  val answer: String,
  val hint: String,
  val options: List<String>
)

data class TriviaBlitzUiState(
  val isActive: Boolean = false,
  val isComplete: Boolean = false,
  val usedOfflineFallbackDeck: Boolean = false,
  val totalQuestions: Int = CozyActivitiesSessionController.QUESTIONS_PER_BLITZ,
  val currentQuestionIndex: Int = 0,
  val currentCard: RagQuizCard? = null,
  val correctCount: Int = 0,
  val answeredCount: Int = 0,
  val currentStreak: Int = 0,
  val maxStreak: Int = 0,
  val durationSeconds: Int = CozyActivitiesSessionController.DEFAULT_TRIVIA_DURATION_SEC,
  val remainingSeconds: Int = CozyActivitiesSessionController.DEFAULT_TRIVIA_DURATION_SEC,
  val lastAnswerCorrect: Boolean? = null,
  val lastFeedback: String = "Start a 5-question Study Trivia Blitz!",
  val bondXpAwarded: Int = 0
)

data class RpsQuickPlayUiState(
  val isActive: Boolean = false,
  val isComplete: Boolean = false,
  val roundNumber: Int = 0,
  val userWins: Int = 0,
  val miyukiWins: Int = 0,
  val ties: Int = 0,
  val lastUserMove: RpsMove? = null,
  val lastMiyukiMove: RpsMove? = null,
  val lastOutcome: RpsOutcome = RpsOutcome.NONE,
  val statusLine: String = "Jan-Ken-Pon! Best of 3 (~30s).",
  val japaneseReaction: String = "じゃんけん、勝負しましょう！",
  val bondXpAwarded: Int = 0
)

data class CozyActivitiesUiState(
  val selectedActivityTab: Int = 0, // 0 = Trivia Blitz, 1 = Rock-Paper-Scissors, 2 = Mobile & AR Play
  val trivia: TriviaBlitzUiState = TriviaBlitzUiState(),
  val rps: RpsQuickPlayUiState = RpsQuickPlayUiState()
)

/**
 * Modular Android Phase 2B Cozy Activities controller powering:
 * 1) 5-question Study Trivia Blitz backed directly by LocalRagStudyEngine (with a 12-question
 *    curated built-in cozy/study fallback deck whenever 0 RAG documents are indexed), and
 * 2) 30-second Best-of-3 Rock-Paper-Scissors quick play with smug/pout/surprised reactions.
 * Awards Bond XP cleanly via CompanionBondAndRoutineEngine / CompanionBondDelegate.
 */
class CozyActivitiesSessionController(
  private val ragStudyEngine: LocalRagStudyEngine,
  private val onAwardBondXp: (interactionKind: String, xpDelta: Int) -> Unit = { _, _ -> },
  private val onReaction: (emotion: String, gesture: String, banner: String?) -> Unit = { _, _, _ -> },
  private val rpsMoveSelector: ((roundNumber: Int) -> RpsMove)? = null,
  private val onBeforeStartActivity: () -> Unit = {},
  private val isBlockedByHigherPriority: () -> Boolean = { false }
) {

  companion object {
    const val QUESTIONS_PER_BLITZ = 5
    const val MIN_TRIVIA_DURATION_SEC = 45
    const val MAX_TRIVIA_DURATION_SEC = 90
    const val DEFAULT_TRIVIA_DURATION_SEC = 60
    const val RPS_WINS_REQUIRED = 2

    val BUILT_IN_TRIVIA_DECK: List<BuiltInTriviaQuestion> = listOf(
      BuiltInTriviaQuestion(
        topic = "Study Science",
        question = "Which active memory technique schedules reviews at increasing intervals to strengthen long-term recall?",
        answer = "Spaced Repetition",
        hint = "Think of flashcards reviewed after 1 day, 3 days, then 7 days.",
        options = listOf("Spaced Repetition", "Passive Highlighting", "Cramming", "Skim Reading")
      ),
      BuiltInTriviaQuestion(
        topic = "Focus Craft",
        question = "In the classic Pomodoro technique, how long is one standard deep-focus work interval?",
        answer = "25 minutes",
        hint = "Followed by a refreshing 5-minute tea break!",
        options = listOf("10 minutes", "25 minutes", "60 minutes", "90 minutes")
      ),
      BuiltInTriviaQuestion(
        topic = "Computer Science",
        question = "What is the average time complexity of searching a balanced binary search tree with n nodes?",
        answer = "O(log n)",
        hint = "Each comparison halves the remaining search space cleanly.",
        options = listOf("O(1)", "O(log n)", "O(n)", "O(n^2)")
      ),
      BuiltInTriviaQuestion(
        topic = "Japanese Tea",
        question = "Which finely ground shade-grown Japanese green tea powder is whisked with a bamboo chasen?",
        answer = "Matcha",
        hint = "Miyuki's favorite vibrant green afternoon study treat!",
        options = listOf("Matcha", "Hojicha", "Genmaicha", "Mugicha")
      ),
      BuiltInTriviaQuestion(
        topic = "Astronomy",
        question = "Which planet in our solar system has the largest ring system visible from Earth through a small telescope?",
        answer = "Saturn",
        hint = "Its icy rings shine bright gold in night sky observations.",
        options = listOf("Mars", "Venus", "Saturn", "Mercury")
      ),
      BuiltInTriviaQuestion(
        topic = "Music Theory",
        question = "At 120 BPM (beats per minute), how many milliseconds separate two consecutive quarter-note beats?",
        answer = "500 ms",
        hint = "120 beats per 60 seconds equals exactly 2 beats every second.",
        options = listOf("250 ms", "500 ms", "750 ms", "1000 ms")
      ),
      BuiltInTriviaQuestion(
        topic = "Linear Algebra",
        question = "A non-zero vector that only scales without changing direction under a linear transformation is called an:",
        answer = "Eigenvector",
        hint = "Paired with its scalar factor known as an eigenvalue.",
        options = listOf("Eigenvector", "Tangent", "Determinant", "Gradient")
      ),
      BuiltInTriviaQuestion(
        topic = "Japanese Culture",
        question = "What Japanese seasonal word refers to enjoying blooming cherry blossoms under spring trees?",
        answer = "Hanami",
        hint = "Literally 'flower viewing'—often with warm tea and snacks.",
        options = listOf("Hanami", "Origami", "Tsukimi", "Ikebana")
      ),
      BuiltInTriviaQuestion(
        topic = "Physics",
        question = "Which fundamental law of thermodynamics states that total entropy in an isolated system never decreases?",
        answer = "Second Law",
        hint = "It explains why a hot teacup cools naturally to room temperature.",
        options = listOf("Zeroth Law", "First Law", "Second Law", "Third Law")
      ),
      BuiltInTriviaQuestion(
        topic = "Cryptography",
        question = "Which authenticated symmetric encryption mode pairs AES confidentiality with a built-in integrity tag?",
        answer = "AES-GCM",
        hint = "Used in our local LAN QR Sync to protect companion backups!",
        options = listOf("AES-ECB", "AES-GCM", "ROT13", "MD5")
      ),
      BuiltInTriviaQuestion(
        topic = "3D Graphics",
        question = "In Physically Based Rendering (PBR), which value describes how shiny or micro-faceted a surface appears?",
        answer = "Roughness",
        hint = "Lower roughness produces sharper specular reflections.",
        options = listOf("Roughness", "UV Padding", "Mip Bias", "Backface Cull")
      ),
      BuiltInTriviaQuestion(
        topic = "Biology",
        question = "Which cellular organelle generates most of a cell's chemical energy in the form of ATP?",
        answer = "Mitochondria",
        hint = "Famous across every biology flashcard deck as the powerhouse of the cell!",
        options = listOf("Ribosome", "Mitochondria", "Golgi Apparatus", "Lysosome")
      )
    )

    fun evaluateRpsOutcome(userMove: RpsMove, miyukiMove: RpsMove): RpsOutcome {
      if (userMove == miyukiMove) return RpsOutcome.TIE
      val userWins =
        (userMove == RpsMove.ROCK && miyukiMove == RpsMove.SCISSORS) ||
          (userMove == RpsMove.PAPER && miyukiMove == RpsMove.ROCK) ||
          (userMove == RpsMove.SCISSORS && miyukiMove == RpsMove.PAPER)
      return if (userWins) RpsOutcome.USER_WIN else RpsOutcome.MIYUKI_WIN
    }
  }

  private data class BlitzEntry(val card: RagQuizCard, val fromRag: Boolean)

  private val _state = MutableStateFlow(CozyActivitiesUiState())
  val state: StateFlow<CozyActivitiesUiState> = _state.asStateFlow()

  private val rng = Random(2026)
  private var blitzDeck: List<BlitzEntry> = emptyList()
  private var fallbackDeckCursor: Int = 0
  private var rpsXpPaidForMatch: Boolean = false

  fun selectActivityTab(tabIndex: Int) {
    _state.update { it.copy(selectedActivityTab = tabIndex.coerceIn(0, 2)) }
  }

  fun cancelActiveActivities() {
    _state.update {
      it.copy(
        trivia = if (it.trivia.isActive) it.trivia.copy(isActive = false, currentCard = null) else it.trivia,
        rps = if (it.rps.isActive) it.rps.copy(isActive = false) else it.rps
      )
    }
  }

  fun startTriviaBlitz(
    durationSec: Int = DEFAULT_TRIVIA_DURATION_SEC,
    docIdFilter: String? = null
  ): TriviaBlitzUiState {
    if (isBlockedByHigherPriority()) {
      cancelActiveActivities()
      return _state.value.trivia
    }
    onBeforeStartActivity()
    val safeDur = durationSec.coerceIn(MIN_TRIVIA_DURATION_SEC, MAX_TRIVIA_DURATION_SEC)
    val built = ArrayList<BlitzEntry>(QUESTIONS_PER_BLITZ)

    ragStudyEngine.resetQuizCursor()
    val seenQuestions = HashSet<String>()
    val seenChunks = HashSet<String>()
    val maxRagAttempts = QUESTIONS_PER_BLITZ * 3
    for (i in 0 until maxRagAttempts) {
      if (built.size >= QUESTIONS_PER_BLITZ) break
      val ragCard = ragStudyEngine.generateQuizCard(docIdFilter) ?: break
      val chunkKey = ragCard.chunkId.trim().lowercase().ifEmpty { ragCard.cardId.lowercase() }
      if (!seenChunks.add(chunkKey)) break
      val dedupKey = ragCard.question.trim().lowercase().ifEmpty { chunkKey }
      if (!seenQuestions.add(dedupKey)) continue
      built.add(BlitzEntry(ragCard, fromRag = true))
    }
    val usedFallback = built.isEmpty()
    val needed = QUESTIONS_PER_BLITZ - built.size
    for (i in 0 until needed) {
      val item = BUILT_IN_TRIVIA_DECK[(fallbackDeckCursor + i) % BUILT_IN_TRIVIA_DECK.size]
      built.add(
        BlitzEntry(
          RagQuizCard(
            cardId = "cozy_deck_${i}_${item.topic}",
            docId = "built_in_cozy_deck",
            fileName = "Cozy Study Deck",
            sectionHeading = item.topic,
            question = item.question,
            answer = item.answer,
            hint = item.hint,
            options = item.options
          ),
          fromRag = false
        )
      )
    }
    if (needed > 0) {
      fallbackDeckCursor = (fallbackDeckCursor + needed) % BUILT_IN_TRIVIA_DECK.size
    }
    blitzDeck = built

    val nextTrivia = TriviaBlitzUiState(
      isActive = true,
      isComplete = false,
      usedOfflineFallbackDeck = usedFallback,
      totalQuestions = blitzDeck.size,
      currentQuestionIndex = 0,
      currentCard = blitzDeck.firstOrNull()?.card,
      correctCount = 0,
      answeredCount = 0,
      currentStreak = 0,
      maxStreak = 0,
      durationSeconds = safeDur,
      remainingSeconds = safeDur,
      lastAnswerCorrect = null,
      lastFeedback = if (usedFallback) {
        "Cozy Study Deck ready! Let's ace 5 quick questions!"
      } else {
        "Your RAG Study Vault is loaded! 5-question Trivia Blitz!"
      },
      bondXpAwarded = 0
    )
    _state.update {
      it.copy(
        selectedActivityTab = 0,
        trivia = nextTrivia,
        rps = if (it.rps.isActive) it.rps.copy(isActive = false) else it.rps
      )
    }
    onReaction("happy", "Nod", null)
    return nextTrivia
  }

  fun submitTriviaAnswer(selectedOption: String): TriviaBlitzUiState {
    val cur = _state.value.trivia
    if (!cur.isActive || cur.isComplete || cur.currentQuestionIndex >= blitzDeck.size) {
      return cur
    }

    val entry = blitzDeck[cur.currentQuestionIndex]
    val card = entry.card
    val correct = if (entry.fromRag) {
      ragStudyEngine.evaluateQuizAnswer(card, selectedOption)
    } else {
      selectedOption.trim().equals(card.answer.trim(), ignoreCase = true)
    }

    val nextCorrect = cur.correctCount + if (correct) 1 else 0
    val nextAnswered = cur.answeredCount + 1
    val nextStreak = if (correct) cur.currentStreak + 1 else 0
    val nextMaxStreak = maxOf(cur.maxStreak, nextStreak)
    val nextIndex = cur.currentQuestionIndex + 1
    val completed = nextIndex >= blitzDeck.size

    var xpAwarded = 0
    var feedback = if (correct) {
      when {
        nextStreak >= 3 -> "Amazing ${nextStreak}x streak! \"${card.answer}\" is spot on!"
        nextStreak == 2 -> "Nice 2x streak! You nailed \"${card.answer}\"!"
        else -> "Correct! \"${card.answer}\"—great focus!"
      }
    } else {
      "Close! Answer: ${card.answer}. Hint: ${card.hint}"
    }

    if (completed) {
      xpAwarded = (12 + nextCorrect * 4 + if (nextMaxStreak >= 3) 5 else 0).coerceIn(12, 37)
      onAwardBondXp("study_trivia_blitz", xpAwarded)
      feedback = "$feedback • Blitz Complete: $nextCorrect/${blitzDeck.size} (+$xpAwarded Bond XP!)"
    }

    val emotion = if (correct) "happy" else "relaxed"
    val gesture = if (correct) {
      if (nextStreak >= 2 || completed) "Cheer" else "Nod"
    } else {
      "Think"
    }
    onReaction(emotion, gesture, if (completed) "Study Trivia Blitz complete! +$xpAwarded Bond XP" else null)

    val updated = cur.copy(
      isComplete = completed,
      currentQuestionIndex = nextIndex,
      currentCard = if (completed) null else blitzDeck[nextIndex].card,
      correctCount = nextCorrect,
      answeredCount = nextAnswered,
      currentStreak = nextStreak,
      maxStreak = nextMaxStreak,
      lastAnswerCorrect = correct,
      lastFeedback = feedback,
      bondXpAwarded = xpAwarded
    )
    _state.update { it.copy(trivia = updated) }
    return updated
  }

  fun tickTriviaSecond(): TriviaBlitzUiState {
    val cur = _state.value.trivia
    if (!cur.isActive || cur.isComplete) return cur
    val nextRem = (cur.remainingSeconds - 1).coerceAtLeast(0)
    if (nextRem > 0) {
      val ticked = cur.copy(remainingSeconds = nextRem)
      _state.update { it.copy(trivia = ticked) }
      return ticked
    }
    val xpAwarded = if (cur.answeredCount > 0) {
      (12 + cur.correctCount * 4 + if (cur.maxStreak >= 3) 5 else 0).coerceIn(12, 37)
    } else {
      0
    }
    if (xpAwarded > 0) {
      onAwardBondXp("study_trivia_blitz", xpAwarded)
    }
    val xpSuffix = if (xpAwarded > 0) " (+$xpAwarded Bond XP!)" else ""
    val feedback = "Time's up! Score: ${cur.correctCount}/${cur.totalQuestions}$xpSuffix"
    onReaction(
      if (cur.correctCount > 0) "happy" else "relaxed",
      if (cur.correctCount > 0) "Cheer" else "Nod",
      if (xpAwarded > 0) "Trivia Blitz finished! +$xpAwarded Bond XP" else null
    )
    val timedOut = cur.copy(
      isComplete = true,
      currentCard = null,
      remainingSeconds = 0,
      lastFeedback = feedback,
      bondXpAwarded = xpAwarded
    )
    _state.update { it.copy(trivia = timedOut) }
    return timedOut
  }

  fun startRpsMatch(): RpsQuickPlayUiState {
    if (isBlockedByHigherPriority()) {
      cancelActiveActivities()
      return _state.value.rps
    }
    onBeforeStartActivity()
    rpsXpPaidForMatch = false
    val fresh = RpsQuickPlayUiState(
      isActive = true,
      isComplete = false,
      roundNumber = 0,
      userWins = 0,
      miyukiWins = 0,
      ties = 0,
      lastUserMove = null,
      lastMiyukiMove = null,
      lastOutcome = RpsOutcome.NONE,
      statusLine = "Jan-Ken-Pon! Pick Rock, Paper, or Scissors!",
      japaneseReaction = "じゃんけん、勝負しましょう！",
      bondXpAwarded = 0
    )
    _state.update {
      it.copy(
        selectedActivityTab = 1,
        rps = fresh,
        trivia = if (it.trivia.isActive) it.trivia.copy(isActive = false, currentCard = null) else it.trivia
      )
    }
    onReaction("happy", "Wave", null)
    return fresh
  }

  fun playRpsMove(
    userMove: RpsMove,
    forcedMiyukiMove: RpsMove? = null
  ): RpsQuickPlayUiState {
    if (isBlockedByHigherPriority()) {
      cancelActiveActivities()
      return _state.value.rps
    }
    val base = if (!_state.value.rps.isActive || _state.value.rps.isComplete) {
      startRpsMatch()
    } else {
      _state.value.rps
    }

    val nextRound = base.roundNumber + 1
    val miyukiMove = forcedMiyukiMove ?: rpsMoveSelector?.invoke(nextRound) ?: RpsMove.entries[rng.nextInt(RpsMove.entries.size)]
    val outcome = evaluateRpsOutcome(userMove, miyukiMove)

    val userWins = base.userWins + if (outcome == RpsOutcome.USER_WIN) 1 else 0
    val miyukiWins = base.miyukiWins + if (outcome == RpsOutcome.MIYUKI_WIN) 1 else 0
    val ties = base.ties + if (outcome == RpsOutcome.TIE) 1 else 0
    val done = userWins >= RPS_WINS_REQUIRED || miyukiWins >= RPS_WINS_REQUIRED

    var xpAwarded = base.bondXpAwarded
    if (done && !rpsXpPaidForMatch) {
      rpsXpPaidForMatch = true
      xpAwarded = 16 + if (userWins >= RPS_WINS_REQUIRED) 6 else 8
      onAwardBondXp("rps_activity", xpAwarded)
    }

    val (emotion, gesture, enLine, jpLine) = when (outcome) {
      RpsOutcome.MIYUKI_WIN -> Quad4(
        "happy",
        "Cheer",
        if (done) "Hehe, my ${miyukiMove.displayName} beats ${userMove.displayName}—I win! (+$xpAwarded Bond XP)"
        else "Hehe, gotcha! My ${miyukiMove.displayName} beats ${userMove.displayName}!",
        "ふふっ、読み通りです！わたしの勝ちですね♪"
      )
      RpsOutcome.USER_WIN -> Quad4(
        "relaxed",
        "Think",
        if (done) "Muu... your ${userMove.displayName} beat my ${miyukiMove.displayName}! You win! (+$xpAwarded Bond XP)"
        else "Muu... you read my ${miyukiMove.displayName}! Next round I won't lose!",
        "むぅ…やられました！次は負けませんよっ！"
      )
      else -> Quad4(
        "surprised",
        "Nod",
        "Aiko desho! We both picked ${miyukiMove.displayName}!",
        "あいこでしょ！気が合いますね、ふふっ♪"
      )
    }

    onReaction(emotion, gesture, if (done) "RPS match complete! +$xpAwarded Bond XP" else null)

    val next = RpsQuickPlayUiState(
      isActive = true,
      isComplete = done,
      roundNumber = nextRound,
      userWins = userWins,
      miyukiWins = miyukiWins,
      ties = ties,
      lastUserMove = userMove,
      lastMiyukiMove = miyukiMove,
      lastOutcome = outcome,
      statusLine = enLine,
      japaneseReaction = jpLine,
      bondXpAwarded = xpAwarded
    )
    _state.update { it.copy(rps = next) }
    return next
  }

  private data class Quad4(val a: String, val b: String, val c: String, val d: String)
}
