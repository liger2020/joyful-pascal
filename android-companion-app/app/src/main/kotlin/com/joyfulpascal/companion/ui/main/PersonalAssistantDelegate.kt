package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.AssistantActionExecutor
import com.joyfulpascal.companion.ai.AssistantActionKind
import com.joyfulpascal.companion.ai.AssistantTaintContext
import com.joyfulpascal.companion.ai.AssistantUndoEntry
import com.joyfulpascal.companion.ai.McpTaintPolicyEvaluator
import com.joyfulpascal.companion.ai.PersonalAssistantActionParser
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.ui.components.VrmViewportController
import java.util.UUID
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

data class ChatHistoryUiState(
  val hasMoreOlder: Boolean = false,
  val isLoadingOlder: Boolean = false,
  val totalMessageCount: Int = 0,
  val isSearchActive: Boolean = false,
  val searchQuery: String = "",
  val searchResults: List<ChatMessage> = emptyList()
)

/**
 * Handles Personal Assistant v1/v2 action proposals, 1-tap user confirmations, multi-turn taint
 * provenance, serialized encrypted Reminders/Quick Notes vault mutations & Undo journal, and
 * paginated chat history/search off MainScreenViewModel.
 */
internal class PersonalAssistantDelegate(
  scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val executor: AssistantActionExecutor,
  private val viewportController: VrmViewportController,
  private val uiState: MutableStateFlow<CompanionUiState>
) {

  companion object {
    private const val TAINT_HISTORY_WINDOW_TURNS = 12
  }

  private val delegateJob = SupervisorJob(scope.coroutineContext[Job])
  private val delegateScope = CoroutineScope(scope.coroutineContext + delegateJob)
  private val vaultMutex = Mutex()
  private val taintLock = Any()
  private val recentTurnTaints = ArrayDeque<AssistantTaintContext>()

  private var historyPageJob: Job? = null
  private var searchJob: Job? = null

  fun clearSessionTaint() {
    synchronized(taintLock) { recentTurnTaints.clear() }
  }

  fun onAssistantTurnCompleted(
    userPrompt: String,
    rawAssistantReply: String,
    taint: AssistantTaintContext = AssistantTaintContext.Clean
  ) {
    val effectiveTaint = recordAndCombineSessionTaint(taint)
    val parsed = PersonalAssistantActionParser.parseFromTurn(
      userPrompt = userPrompt,
      rawAssistantReply = rawAssistantReply
    )
    if (parsed != null) {
      val preview = McpTaintPolicyEvaluator.buildDryRunPreview(parsed, effectiveTaint)
      val enriched = parsed.copy(taint = effectiveTaint, dryRunPreview = preview)
      uiState.update { it.copy(pendingAssistantAction = enriched) }
    }
  }

  fun confirmPendingAction() {
    val pending = uiState.value.pendingAssistantAction ?: return
    uiState.update { it.copy(pendingAssistantAction = null) }
    delegateScope.launch(ioDispatcher) {
      vaultMutex.withLock {
        val nowMs = System.currentTimeMillis()
        val result = executor.execute(pending, nowMs)
        val updatedVault = repository.loadAssistantVaultStore()
        val undoEntry = if (result.success) {
          val recordId = result.savedReminder?.id ?: result.savedNote?.id
          if (!recordId.isNullOrBlank()) {
            AssistantUndoEntry(
              entryId = "undo_${UUID.randomUUID().toString().take(8)}",
              timestampMs = nowMs,
              kind = pending.kind,
              recordId = recordId,
              summary = result.summary,
              taintLabel = pending.taint.sourceLabel,
              rolledBack = false
            )
          } else {
            null
          }
        } else {
          null
        }
        uiState.update { state ->
          val updatedJournal = if (undoEntry != null) {
            (listOf(undoEntry) + state.assistantUndoJournal).take(McpTaintPolicyEvaluator.MAX_UNDO_ENTRIES)
          } else {
            state.assistantUndoJournal
          }
          state.copy(
            assistantReminders = updatedVault.reminders,
            assistantQuickNotes = updatedVault.quickNotes,
            assistantUndoJournal = updatedJournal,
            statusBannerMessage = result.summary,
            activeEmotion = if (result.success) "happy" else state.activeEmotion,
            activeGesture = if (result.success) "Nod" else state.activeGesture
          )
        }
        if (result.success) {
          viewportController.setExpression("happy")
          viewportController.setGesture("Nod", durationSec = 2.6f)
        }
      }
    }
  }

  fun undoAction(entryId: String) {
    // Atomically claim the entry before launching IO to prevent rapid double-tap duplicate undos.
    var claimedEntry: AssistantUndoEntry? = null
    uiState.update { state ->
      val target = state.assistantUndoJournal.firstOrNull {
        it.entryId == entryId && !it.rolledBack &&
          (it.kind == AssistantActionKind.CreateReminder || it.kind == AssistantActionKind.SaveQuickNote)
      }
      if (target == null) {
        state
      } else {
        claimedEntry = target
        state.copy(
          assistantUndoJournal = state.assistantUndoJournal.map {
            if (it.entryId == entryId) it.copy(rolledBack = true) else it
          }
        )
      }
    }
    val entry = claimedEntry ?: return

    delegateScope.launch(ioDispatcher) {
      vaultMutex.withLock {
        val updatedVault = when (entry.kind) {
          AssistantActionKind.CreateReminder -> repository.deleteAssistantReminder(entry.recordId)
          AssistantActionKind.SaveQuickNote -> repository.deleteAssistantQuickNote(entry.recordId)
          else -> return@withLock
        }
        uiState.update { state ->
          state.copy(
            assistantReminders = updatedVault.reminders,
            assistantQuickNotes = updatedVault.quickNotes,
            statusBannerMessage = "Undid action: ${entry.summary}"
          )
        }
      }
    }
  }

  fun undoLastAction() {
    val latest = uiState.value.assistantUndoJournal.firstOrNull {
      !it.rolledBack && (it.kind == AssistantActionKind.CreateReminder || it.kind == AssistantActionKind.SaveQuickNote)
    } ?: return
    undoAction(latest.entryId)
  }

  fun dismissPendingAction() {
    val pending = uiState.value.pendingAssistantAction ?: return
    uiState.update {
      it.copy(
        pendingAssistantAction = null,
        statusBannerMessage = "Dismissed assistant action: ${pending.title}"
      )
    }
  }

  fun toggleReminder(reminderId: String) {
    delegateScope.launch(ioDispatcher) {
      vaultMutex.withLock {
        val vault = repository.toggleAssistantReminder(reminderId)
        uiState.update { it.copy(assistantReminders = vault.reminders) }
      }
    }
  }

  fun deleteReminder(reminderId: String) {
    delegateScope.launch(ioDispatcher) {
      vaultMutex.withLock {
        val vault = repository.deleteAssistantReminder(reminderId)
        uiState.update { state ->
          state.copy(
            assistantReminders = vault.reminders,
            assistantUndoJournal = state.assistantUndoJournal.map {
              if (it.kind == AssistantActionKind.CreateReminder && it.recordId == reminderId) it.copy(rolledBack = true) else it
            }
          )
        }
      }
    }
  }

  fun toggleQuickNotePin(noteId: String) {
    delegateScope.launch(ioDispatcher) {
      vaultMutex.withLock {
        val vault = repository.toggleAssistantQuickNotePin(noteId)
        uiState.update { it.copy(assistantQuickNotes = vault.quickNotes) }
      }
    }
  }

  fun deleteQuickNote(noteId: String) {
    delegateScope.launch(ioDispatcher) {
      vaultMutex.withLock {
        val vault = repository.deleteAssistantQuickNote(noteId)
        uiState.update { state ->
          state.copy(
            assistantQuickNotes = vault.quickNotes,
            assistantUndoJournal = state.assistantUndoJournal.map {
              if (it.kind == AssistantActionKind.SaveQuickNote && it.recordId == noteId) it.copy(rolledBack = true) else it
            }
          )
        }
      }
    }
  }

  fun loadOlderChatHistory(pageSize: Int = 60) {
    val curState = uiState.value
    if (curState.chatHistoryState.isLoadingOlder || !curState.chatHistoryState.hasMoreOlder) return
    val oldestTs = curState.messages.firstOrNull()?.timestampMs ?: return

    historyPageJob?.cancel()
    uiState.update { it.copy(chatHistoryState = it.chatHistoryState.copy(isLoadingOlder = true)) }
    historyPageJob = delegateScope.launch(ioDispatcher) {
      val page = repository.loadChatHistoryPage(limit = pageSize, beforeTimestampMs = oldestTs)
      uiState.update { state ->
        val existingIds = state.messages.mapTo(HashSet()) { it.id }
        val prepended = page.messages.filterNot { it.id in existingIds }
        state.copy(
          messages = prepended + state.messages,
          chatHistoryState = state.chatHistoryState.copy(
            hasMoreOlder = page.hasMoreOlder,
            isLoadingOlder = false,
            totalMessageCount = maxOf(page.totalCount, prepended.size + state.messages.size)
          )
        )
      }
    }
  }

  fun setChatSearchActive(active: Boolean) {
    searchJob?.cancel()
    uiState.update {
      it.copy(
        chatHistoryState = it.chatHistoryState.copy(
          isSearchActive = active,
          searchQuery = if (active) it.chatHistoryState.searchQuery else "",
          searchResults = if (active) it.chatHistoryState.searchResults else emptyList()
        )
      )
    }
  }

  fun updateChatSearchQuery(query: String) {
    val trimmed = query.take(120)
    uiState.update { it.copy(chatHistoryState = it.chatHistoryState.copy(searchQuery = trimmed)) }
    searchJob?.cancel()
    if (trimmed.isBlank()) {
      uiState.update { it.copy(chatHistoryState = it.chatHistoryState.copy(searchResults = emptyList())) }
      return
    }
    searchJob = delegateScope.launch(ioDispatcher) {
      val dbHits = repository.searchChatHistory(trimmed, limit = 40)
      val hits = if (dbHits.isNotEmpty()) {
        dbHits
      } else {
        val needle = trimmed.lowercase()
        uiState.value.messages.filter { it.text.lowercase().contains(needle) }.takeLast(40).reversed()
      }
      uiState.update { state ->
        if (state.chatHistoryState.searchQuery == trimmed) {
          state.copy(chatHistoryState = state.chatHistoryState.copy(searchResults = hits))
        } else {
          state
        }
      }
    }
  }

  fun cancelJobs() {
    historyPageJob?.cancel()
    searchJob?.cancel()
    delegateJob.cancel()
  }

  private fun recordAndCombineSessionTaint(current: AssistantTaintContext): AssistantTaintContext {
    synchronized(taintLock) {
      var combined = current
      for (prior in recentTurnTaints) {
        combined = AssistantTaintContext.combine(combined, prior)
      }
      recentTurnTaints.addLast(current)
      while (recentTurnTaints.size > TAINT_HISTORY_WINDOW_TURNS) {
        recentTurnTaints.removeFirst()
      }
      return combined
    }
  }
}
