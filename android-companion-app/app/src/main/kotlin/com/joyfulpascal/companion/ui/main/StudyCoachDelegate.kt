package com.joyfulpascal.companion.ui.main

import android.app.Application
import android.net.Uri
import android.provider.OpenableColumns
import com.joyfulpascal.companion.ai.FsrsRating
import com.joyfulpascal.companion.ai.GeminiNanoEngine
import com.joyfulpascal.companion.ai.LocalRagStudyEngine
import com.joyfulpascal.companion.ai.StudyConceptNode
import com.joyfulpascal.companion.ai.StudyImageDecoder
import com.joyfulpascal.companion.ai.StudyVaultStats
import com.joyfulpascal.companion.data.RagKnowledgeStore
import java.util.Locale
import kotlin.math.roundToInt
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

data class StudyVaultUiState(
  val stats: StudyVaultStats = StudyVaultStats(),
  val weakestConcepts: List<StudyConceptNode> = emptyList(),
  val lastOcrNote: String? = null
)

/**
 * Focused delegate owning offline RAG Study Vault ingestion/search/summarization/quizzing
 * and zero-disk RAM-only Vision Q&A image attachment state for MainScreenViewModel.
 */
internal class StudyCoachDelegate(
  private val application: Application,
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val uiState: MutableStateFlow<CompanionUiState>,
  private val ragStudyEngine: LocalRagStudyEngine,
  private val geminiNanoEngine: GeminiNanoEngine
) {
  private var activeQuizFilterDocId: String? = null
  @Volatile private var isQuizReviewInFlight: Boolean = false
  private val _vaultState = MutableStateFlow(StudyVaultUiState())
  val vaultState: StateFlow<StudyVaultUiState> = _vaultState.asStateFlow()

  fun applyRagStore(store: RagKnowledgeStore, statusBanner: String? = null, ocrNote: String? = null) {
    val dueCount = ragStudyEngine.countDueCards(store)
    uiState.update {
      it.copy(
        ragDocuments = store.documents,
        ragRemoteSummaries = store.syncedRemoteSummaries,
        ragTotalChunkCount = store.documents.sumOf { doc -> doc.chunks.size },
        ragChatContextEnabled = store.ragChatContextEnabled,
        ragQuizCorrectCount = store.quizCorrectCount,
        ragQuizTotalCount = store.quizTotalCount,
        ragDueCardCount = dueCount,
        statusBannerMessage = statusBanner ?: it.statusBannerMessage
      )
    }
    // H-5: Offload SQLite decryption + Concept Knowledge-Graph stats off the Android Main Thread
    scope.launch(ioDispatcher) {
      val stats = runCatching { ragStudyEngine.getVaultStats() }
        .getOrDefault(StudyVaultStats(documentCount = store.documents.size))
      val weakest = runCatching { ragStudyEngine.getWeakestConcepts(topN = 6) }
        .getOrDefault(emptyList())
      _vaultState.update {
        it.copy(
          stats = stats,
          weakestConcepts = weakest,
          lastOcrNote = ocrNote ?: it.lastOcrNote
        )
      }
    }
  }

  fun importStudyDocument(uri: Uri) {
    scope.launch {
      uiState.update { it.copy(isRagBusy = true) }
      val res = ragStudyEngine.ingestDocumentUriWithOcr(application, uri, geminiNanoEngine)
      val store = withContext(ioDispatcher) { ragStudyEngine.loadStore() }
      uiState.update { it.copy(isRagBusy = false) }
      res.onSuccess { (doc, ocrCount) ->
        val ocrSuffix = if (ocrCount > 0) " • $ocrCount OCR diagram(s)" else ""
        applyRagStore(
          store,
          statusBanner = "Indexed '${doc.fileName}' (${doc.chunkCount} chunks$ocrSuffix)",
          ocrNote = if (ocrCount > 0) "Extracted $ocrCount diagram(s) from ${doc.fileName} (untrusted RAG taint)." else null
        )
      }.onFailure { err ->
        uiState.update { it.copy(statusBannerMessage = "Study import failed: ${err.message ?: "Unsupported file"}") }
      }
    }
  }

  fun drillWeakConcept(conceptId: String) {
    scope.launch {
      val card = withContext(ioDispatcher) { ragStudyEngine.generateQuizCardForConcept(conceptId) }
      if (card == null) {
        uiState.update { it.copy(statusBannerMessage = "Import study notes first to drill concept clusters.") }
      } else {
        uiState.update { it.copy(activeQuizCard = card, isQuizAnswerRevealed = false) }
      }
    }
  }

  fun removeStudyDocument(docId: String) {
    scope.launch {
      val removed = withContext(ioDispatcher) { ragStudyEngine.removeDocument(docId) }
      val store = withContext(ioDispatcher) { ragStudyEngine.loadStore() }
      applyRagStore(store, if (removed) "Removed study document from vault." else null)
      if (removed && uiState.value.activeQuizCard?.docId == docId) {
        uiState.update { it.copy(activeQuizCard = null, isQuizAnswerRevealed = false) }
      }
    }
  }

  fun toggleRagChatContext(enabled: Boolean) {
    scope.launch {
      val store = withContext(ioDispatcher) { ragStudyEngine.setRagChatContextEnabled(enabled) }
      applyRagStore(store, if (enabled) "Study Vault context enabled in Chat." else "Study Vault chat context paused.")
    }
  }

  fun askRagQuestion(question: String) {
    val trimmed = question.trim()
    if (trimmed.isEmpty()) return
    scope.launch {
      uiState.update { it.copy(isRagBusy = true) }
      val (contextLines, hits) = withContext(ioDispatcher) { ragStudyEngine.buildQuestionContext(trimmed) }
      val answer = if (hits.isEmpty()) {
        "I could not find a matching passage in your indexed study documents yet."
      } else {
        val nanoReply = geminiNanoEngine.generateStudyReplyOrNull(
          systemInstruction = "You are Shiba Miyuki acting as a study coach. Answer using ONLY the provided Study Material Context and cite [File §Section] inline.",
          userPrompt = trimmed,
          ragContextChunks = contextLines
        )
        val groundedReply = nanoReply?.let { reply ->
          if ('[' in reply) reply
          else "$reply (${hits.map { it.formatCitation() }.distinct().joinToString(", ")})"
        }
        groundedReply ?: withContext(ioDispatcher) { ragStudyEngine.formatOfflineExtractiveAnswer(trimmed) }
      }
      uiState.update { it.copy(isRagBusy = false, ragAnswerPreview = answer) }
    }
  }

  fun summarizeRagDocument(docId: String) {
    scope.launch {
      uiState.update { it.copy(isRagBusy = true) }
      val ctx = withContext(ioDispatcher) { ragStudyEngine.buildDocumentSummaryContext(docId) }
      val summary = if (ctx == null) {
        "Selected study document was not found."
      } else {
        val (doc, sampled) = ctx
        val nanoReply = geminiNanoEngine.generateStudyReplyOrNull(
          systemInstruction = "Summarize the key study points from the provided document excerpts in 3 concise bullets with [File §Section] citations.",
          userPrompt = "Summarize ${doc.fileName}",
          ragContextChunks = sampled,
          temperature = 0.3f
        )
        nanoReply ?: withContext(ioDispatcher) { ragStudyEngine.formatOfflineDocumentSummary(docId) }
      }
      uiState.update { it.copy(isRagBusy = false, ragAnswerPreview = summary) }
    }
  }

  fun generateRagQuiz(docId: String? = null) {
    activeQuizFilterDocId = docId?.trim()?.takeIf { it.isNotEmpty() }
    scope.launch {
      val card = withContext(ioDispatcher) { ragStudyEngine.generateQuizCard(activeQuizFilterDocId) }
      if (card == null) {
        uiState.update { it.copy(statusBannerMessage = "Import a study document first to generate a quiz card.") }
      } else {
        uiState.update { it.copy(activeQuizCard = card, isQuizAnswerRevealed = false) }
      }
    }
  }

  fun revealRagQuizAnswer() {
    uiState.update { it.copy(isQuizAnswerRevealed = true) }
  }

  fun recordRagQuizAttempt(correct: Boolean) {
    reviewRagQuizCard(if (correct) FsrsRating.GOOD else FsrsRating.AGAIN)
  }

  fun reviewRagQuizCard(rating: FsrsRating) {
    if (isQuizReviewInFlight) return
    val activeCard = uiState.value.activeQuizCard ?: return
    isQuizReviewInFlight = true
    scope.launch {
      try {
        val (store, updated) = withContext(ioDispatcher) {
          val reviewed = ragStudyEngine.reviewQuizCard(activeCard, rating)
          val loaded = if (reviewed == null) {
            ragStudyEngine.markQuizResult(rating != FsrsRating.AGAIN)
          } else {
            ragStudyEngine.loadStore()
          }
          Pair(loaded, reviewed)
        }
        val nextCard = withContext(ioDispatcher) { ragStudyEngine.generateQuizCard(activeQuizFilterDocId) }
        val ratingLabel = when (rating) {
          FsrsRating.AGAIN -> "Again"
          FsrsRating.HARD -> "Hard"
          FsrsRating.GOOD -> "Good"
          FsrsRating.EASY -> "Easy"
        }
        val feedback = updated?.let {
          "$ratingLabel • Next review in ${formatNextReviewInterval(it.dueUtcMs - it.lastReviewUtcMs)}"
        } ?: ratingLabel
        applyRagStore(store)
        uiState.update {
          it.copy(
            activeQuizCard = nextCard,
            isQuizAnswerRevealed = false,
            ragLastFsrsFeedback = feedback
          )
        }
      } finally {
        isQuizReviewInFlight = false
      }
    }
  }

  companion object {
    internal fun formatNextReviewInterval(deltaMs: Long): String {
      if (deltaMs <= 0L) return "now"
      val roundedMinutes = maxOf(1, (deltaMs / 60_000.0).roundToInt())
      if (roundedMinutes < 60) return "${roundedMinutes}m"
      val roundedHours = maxOf(1, (deltaMs / 3_600_000.0).roundToInt())
      if (roundedHours < 24) return "${roundedHours}h"
      val days = deltaMs / 86_400_000.0
      return if (days < 9.95) String.format(Locale.US, "%.1fd", days) else "${days.roundToInt()}d"
    }
  }

  fun attachStudyImage(uri: Uri) {
    scope.launch {
      val label = withContext(ioDispatcher) {
        var name = "Selected image"
        runCatching {
          application.contentResolver.query(uri, null, null, null, null)?.use { cursor ->
            val idx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
            if (idx >= 0 && cursor.moveToFirst()) {
              val n = cursor.getString(idx)
              if (!n.isNullOrBlank()) name = n
            }
          }
        }
        name
      }
      val decoded = withContext(ioDispatcher) {
        StudyImageDecoder.decodeSampledBitmapFromUri(application.contentResolver, uri)
      }
      decoded.onSuccess { bitmap ->
        uiState.update {
          it.copy(
            attachedStudyImageBitmap = bitmap,
            attachedStudyImageLabel = "$label (${bitmap.width}×${bitmap.height}, RAM-only)",
            statusBannerMessage = "Attached '$label' in RAM (zero disk writes)."
          )
        }
      }.onFailure { err ->
        uiState.update {
          it.copy(statusBannerMessage = "Could not decode image: ${err.message ?: "Unsupported format"}")
        }
      }
    }
  }

  fun clearAttachedStudyImage() {
    uiState.update {
      it.copy(attachedStudyImageBitmap = null, attachedStudyImageLabel = null)
    }
  }
}
