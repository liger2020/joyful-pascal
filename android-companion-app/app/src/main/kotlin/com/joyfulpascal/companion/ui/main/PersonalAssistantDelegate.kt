package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.AssistantActionExecutor
import com.joyfulpascal.companion.ai.PersonalAssistantActionParser
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.ui.components.VrmViewportController
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

data class ChatHistoryUiState(
  val hasMoreOlder: Boolean = false,
  val isLoadingOlder: Boolean = false,
  val totalMessageCount: Int = 0,
  val isSearchActive: Boolean = false,
  val searchQuery: String = "",
  val searchResults: List<ChatMessage> = emptyList()
)

/**
 * Handles Personal Assistant v1/v2 action proposals, 1-tap user confirmations,
 * encrypted Reminders / Quick Notes vault mutations, and long-term paginated chat history/search
 * off MainScreenViewModel (keeping MainScreenViewModel safely under 1,550 lines).
 */
internal class PersonalAssistantDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val executor: AssistantActionExecutor,
  private val viewportController: VrmViewportController,
  private val uiState: MutableStateFlow<CompanionUiState>
) {

  private var actionJob: Job? = null
  private var historyPageJob: Job? = null
  private var searchJob: Job? = null

  fun onAssistantTurnCompleted(userPrompt: String, rawAssistantReply: String) {
    val proposal = PersonalAssistantActionParser.parseFromTurn(
      userPrompt = userPrompt,
      rawAssistantReply = rawAssistantReply
    )
    if (proposal != null) {
      uiState.update { it.copy(pendingAssistantAction = proposal) }
    }
  }

  fun confirmPendingAction() {
    val pending = uiState.value.pendingAssistantAction ?: return
    uiState.update { it.copy(pendingAssistantAction = null) }
    actionJob?.cancel()
    actionJob = scope.launch(ioDispatcher) {
      val result = executor.execute(pending, System.currentTimeMillis())
      val updatedVault = repository.loadAssistantVaultStore()
      uiState.update { state ->
        state.copy(
          assistantReminders = updatedVault.reminders,
          assistantQuickNotes = updatedVault.quickNotes,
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
    scope.launch(ioDispatcher) {
      val vault = repository.toggleAssistantReminder(reminderId)
      uiState.update { it.copy(assistantReminders = vault.reminders) }
    }
  }

  fun deleteReminder(reminderId: String) {
    scope.launch(ioDispatcher) {
      val vault = repository.deleteAssistantReminder(reminderId)
      uiState.update { it.copy(assistantReminders = vault.reminders) }
    }
  }

  fun toggleQuickNotePin(noteId: String) {
    scope.launch(ioDispatcher) {
      val vault = repository.toggleAssistantQuickNotePin(noteId)
      uiState.update { it.copy(assistantQuickNotes = vault.quickNotes) }
    }
  }

  fun deleteQuickNote(noteId: String) {
    scope.launch(ioDispatcher) {
      val vault = repository.deleteAssistantQuickNote(noteId)
      uiState.update { it.copy(assistantQuickNotes = vault.quickNotes) }
    }
  }

  fun loadOlderChatHistory(pageSize: Int = 60) {
    val curState = uiState.value
    if (curState.chatHistoryState.isLoadingOlder || !curState.chatHistoryState.hasMoreOlder) return
    val oldestTs = curState.messages.firstOrNull()?.timestampMs ?: return

    historyPageJob?.cancel()
    uiState.update { it.copy(chatHistoryState = it.chatHistoryState.copy(isLoadingOlder = true)) }
    historyPageJob = scope.launch(ioDispatcher) {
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
    searchJob = scope.launch(ioDispatcher) {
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
    actionJob?.cancel()
    historyPageJob?.cancel()
    searchJob?.cancel()
  }
}
