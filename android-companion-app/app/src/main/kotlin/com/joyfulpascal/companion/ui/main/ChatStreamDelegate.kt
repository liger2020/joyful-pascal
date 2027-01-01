package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.AssistantTaintContext
import com.joyfulpascal.companion.ai.GeminiNanoEngine
import com.joyfulpascal.companion.ai.LocalRagStudyEngine
import com.joyfulpascal.companion.ai.StreamingSentenceExtractor
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.EmotionGestureParser
import com.joyfulpascal.companion.data.MessageRole
import com.joyfulpascal.companion.data.NanoStatus
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.voice.MiyukiSingingController
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager
import java.util.UUID
import java.util.concurrent.atomic.AtomicLong
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/**
 * Owns streaming LLM companion turn orchestration, sentence-level TTS pumping,
 * Lantern safety/taint auditing, cancellation partial-save, and memory pin/extraction.
 */
internal class ChatStreamDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val geminiNanoEngine: GeminiNanoEngine,
  private val ragStudyEngine: LocalRagStudyEngine,
  private val viewportController: VrmViewportController,
  private val voiceManager: VoiceAndLipSyncManager,
  private val singingController: MiyukiSingingController,
  private val wellnessSafety: WellnessAndSafetyCoordinatorDelegate,
  private val bondDelegate: CompanionBondDelegate,
  private val personalAssistantDelegate: PersonalAssistantDelegate,
  private val photoWall: LivingPhotoWallDelegate,
  private val scrapbook: LivingScrapbookDelegate,
  private val uiState: MutableStateFlow<CompanionUiState>,
  private val onYieldSiblingFeaturesForChat: () -> Unit
) {
  private var generationJob: Job? = null
  @Volatile private var activeGenerationId: String? = null
  private val clearEpoch = AtomicLong(0L)
  private var memoryExtractionJob: Job? = null
  internal var replyStreamFactoryForTest: ((String) -> kotlinx.coroutines.flow.Flow<com.joyfulpascal.companion.ai.StreamChunkUpdate>)? = null

  fun cancelGeneration() {
    generationJob?.cancel()
  }

  fun cancelAllJobs() {
    generationJob?.cancel()
    memoryExtractionJob?.cancel()
  }

  fun resolveSendPrompt(
    rawInput: String,
    hasAttachedPhoto: Boolean,
    isTouchAction: Boolean
  ): String {
    val rawTrimmed = rawInput.trim()
    return if (rawTrimmed.isEmpty() && hasAttachedPhoto && !isTouchAction) {
      "Explain this image."
    } else {
      rawTrimmed
    }
  }

  fun sendMessage(rawInput: String = uiState.value.draftInput, isTouchAction: Boolean = false) {
    val hasAttachedPhoto = !isTouchAction && uiState.value.attachedStudyImageBitmap != null
    val trimmed = resolveSendPrompt(rawInput, hasAttachedPhoto, isTouchAction)
    if (trimmed.isEmpty()) return

    singingController.stopSinging()
    voiceManager.stopSpeaking()
    generationJob?.cancel()
    onYieldSiblingFeaturesForChat()

    val now = System.currentTimeMillis()
    val maxExistingTs = uiState.value.messages.maxOfOrNull { it.timestampMs } ?: 0L
    val userTs = maxOf(now, maxExistingTs + 2L)
    val assistantTs = userTs + 1L

    val userMessage = ChatMessage(
      id = UUID.randomUUID().toString(),
      role = MessageRole.USER,
      text = trimmed,
      timestampMs = userTs
    )

    val assistantMsgId = UUID.randomUUID().toString()
    val placeholderAssistant = ChatMessage(
      id = assistantMsgId,
      role = MessageRole.ASSISTANT,
      text = "…",
      emotion = if (isTouchAction) uiState.value.activeEmotion else "neutral",
      gesture = if (isTouchAction) uiState.value.activeGesture else "Think",
      timestampMs = assistantTs,
      isStreaming = true
    )

    if (!isTouchAction) {
      uiState.update { it.copy(draftInput = "") }
      viewportController.setGesture("Think", durationSec = 2.0f)
      viewportController.setThinking(true)
    }

    val snapshotHistory = uiState.value.messages
    val snapshotMemories = scrapbook.filterUnredactedPinned(uiState.value.pinnedMemories, uiState.value.memoryBlocks)
    val snapshotSettings = uiState.value.settings
    val turnCtx = wellnessSafety.composeTurnContextLine(
      bondDelegate.formatLlmContextLine(),
      trimmed,
      uiState.value.activeActivity == "AsmrHeadRest",
      isTouchAction
    )
    val companionStateContextLine = turnCtx.contextLine
    val snapshotImageBitmap = if (!isTouchAction) uiState.value.attachedStudyImageBitmap else null
    val useRagContext = uiState.value.ragChatContextEnabled && !isTouchAction
    if (!isTouchAction) bondDelegate.recordInteraction("chat")

    uiState.update {
      it.copy(
        messages = it.messages + userMessage + placeholderAssistant,
        isGenerating = true,
        attachedStudyImageBitmap = if (!isTouchAction) null else it.attachedStudyImageBitmap,
        attachedStudyImageLabel = if (!isTouchAction) null else it.attachedStudyImageLabel
      )
    }

    activeGenerationId = assistantMsgId
    val startClearEpoch = clearEpoch.get()
    generationJob = scope.launch {
      var streamCompletedNormally = false
      var currentCleanText = ""
      var lastRawText = ""
      var currentEmotion = placeholderAssistant.emotion
      var currentGesture = if (isTouchAction) uiState.value.activeGesture else "Idle"
      var currentTps: Float? = null
      var lastAppliedEmotion = ""
      var lastAppliedGesture = ""
      var clearedThinking = isTouchAction
      var startedStreamingTts = false
      val sentenceExtractor = StreamingSentenceExtractor()

      try {
        withContext(NonCancellable) {
          if (clearEpoch.get() == startClearEpoch) {
            repository.insertOrUpdateMessage(userMessage)
          }
        }
        if (clearEpoch.get() != startClearEpoch) return@launch
        val ragContextChunks = if (useRagContext) {
          withContext(ioDispatcher) { ragStudyEngine.buildAugmentedPromptContext(trimmed, 3) }
        } else {
          emptyList()
        }

        val replyStream = replyStreamFactoryForTest?.invoke(trimmed)
          ?: geminiNanoEngine.generateCompanionReplyStream(
            userPrompt = trimmed,
            recentHistory = snapshotHistory,
            pinnedMemories = snapshotMemories,
            settings = snapshotSettings,
            ragContextChunks = ragContextChunks,
            attachedImageBitmap = snapshotImageBitmap,
            companionStateContextLine = companionStateContextLine
          )
        replyStream.collect { chunk ->
          lastRawText = chunk.accumulatedRawText
          val parsed = EmotionGestureParser.parse(
            rawText = chunk.accumulatedRawText,
            fallbackEmotion = currentEmotion,
            fallbackGesture = currentGesture
          )

          if (!clearedThinking && parsed.cleanText.isNotEmpty()) {
            clearedThinking = true
            if (activeGenerationId == assistantMsgId) {
              viewportController.setThinking(false)
            }
          }

          if (snapshotSettings.ttsEnabled && uiState.value.settings.ttsEnabled && parsed.cleanText.isNotEmpty()) {
            val completedSentences = sentenceExtractor.consumeCompleted(parsed.cleanText)
            for (sentence in completedSentences) {
              if (!wellnessSafety.isStreamingSentenceAllowedForTts(sentence, turnCtx.evaluation)) continue
              voiceManager.enqueueSentence(
                text = sentence,
                rate = snapshotSettings.speechRate,
                pitch = snapshotSettings.speechPitch,
                flushFirst = !startedStreamingTts
              )
              startedStreamingTts = true
            }
          }

          currentCleanText = parsed.cleanText.ifEmpty { "…" }
          currentEmotion = parsed.emotion
          currentGesture = parsed.gesture
          currentTps = if (chunk.usedOnDeviceNano) chunk.tokensPerSec else null

          if (currentEmotion != lastAppliedEmotion) {
            lastAppliedEmotion = currentEmotion
            viewportController.setExpression(currentEmotion)
          }
          if (currentGesture != lastAppliedGesture) {
            lastAppliedGesture = currentGesture
            if (currentGesture != "Idle") {
              viewportController.setGesture(currentGesture, durationSec = 3.2f)
            }
          }

          uiState.update { state ->
            val updatedList = state.messages.map { m ->
              if (m.id == assistantMsgId) {
                m.copy(
                  text = currentCleanText,
                  emotion = currentEmotion,
                  gesture = currentGesture,
                  isStreaming = true,
                  tokensPerSec = currentTps
                )
              } else {
                m
              }
            }
            state.copy(
              messages = updatedList,
              activeEmotion = currentEmotion,
              activeGesture = currentGesture,
              lastTokensPerSec = currentTps,
              nanoStatus = if (chunk.usedOnDeviceNano) {
                NanoStatus.Generating(chunk.tokensGenerated)
              } else {
                state.nanoStatus
              }
            )
          }
        }

        streamCompletedNormally = true
        val audited = wellnessSafety.auditAssistantReplyAsync(currentCleanText, turnCtx.evaluation)
        if (audited.wasModified || audited.needsCrisisSupport) {
          currentCleanText = audited.text
          if (audited.needsCrisisSupport) {
            currentEmotion = "relaxed"
            currentGesture = "Nod"
            viewportController.setExpression("relaxed")
          }
          voiceManager.stopSpeaking()
          sentenceExtractor.reset()
          startedStreamingTts = false
        }

        val completedMsg = ChatMessage(
          id = assistantMsgId,
          role = MessageRole.ASSISTANT,
          text = currentCleanText,
          emotion = currentEmotion,
          gesture = currentGesture,
          timestampMs = placeholderAssistant.timestampMs,
          isStreaming = false,
          tokensPerSec = currentTps
        )
        if (clearEpoch.get() != startClearEpoch) return@launch
        repository.insertOrUpdateMessage(completedMsg)

        uiState.update { state ->
          val updatedList = state.messages.map { m ->
            if (m.id == assistantMsgId) completedMsg else m
          }
          val restoredNanoStatus = if (state.nanoStatus is NanoStatus.Generating) {
            NanoStatus.Available
          } else {
            state.nanoStatus
          }
          state.copy(
            messages = updatedList,
            nanoStatus = restoredNanoStatus
          )
        }

        if (!isTouchAction && !audited.wasModified && !audited.needsCrisisSupport) {
          var turnTaint = if (ragContextChunks.isNotEmpty()) {
            AssistantTaintContext.fromRag("${ragContextChunks.size} RAG study chunk(s)")
          } else {
            AssistantTaintContext.Clean
          }
          if (snapshotImageBitmap != null) {
            turnTaint = AssistantTaintContext.combine(turnTaint, AssistantTaintContext.fromWatchAlong("Attached study image"))
          }
          if (trimmed.contains("<untrusted_memory_context>", ignoreCase = true)) {
            turnTaint = AssistantTaintContext.combine(turnTaint, AssistantTaintContext.fromExternalMcp("Story continuation memory context"))
          }
          personalAssistantDelegate.onAssistantTurnCompleted(trimmed, lastRawText, turnTaint)
        }

        if (snapshotSettings.ttsEnabled && uiState.value.settings.ttsEnabled && currentCleanText.isNotBlank() && currentCleanText != "…") {
          val remainder = sentenceExtractor.flushRemainder(currentCleanText)
          if (!remainder.isNullOrBlank()) {
            voiceManager.enqueueSentence(
              text = remainder,
              rate = snapshotSettings.speechRate,
              pitch = snapshotSettings.speechPitch,
              flushFirst = !startedStreamingTts
            )
            startedStreamingTts = true
          }
        }
      } catch (e: CancellationException) {
        throw e
      } catch (e: Exception) {
        uiState.update { it.copy(statusBannerMessage = "Generation error: ${e.message ?: "unexpected error"}") }
      } finally {
        val isActiveGen = activeGenerationId == assistantMsgId
        val wasCleared = clearEpoch.get() != startClearEpoch
        if (isActiveGen) {
          viewportController.setThinking(false)
        }
        if (!streamCompletedNormally) {
          withContext(NonCancellable) {
            if (wasCleared || clearEpoch.get() != startClearEpoch) {
              if (isActiveGen) {
                uiState.update { state ->
                  val restoredNanoStatus = if (state.nanoStatus is NanoStatus.Generating) {
                    NanoStatus.Available
                  } else {
                    state.nanoStatus
                  }
                  state.copy(
                    isGenerating = false,
                    nanoStatus = restoredNanoStatus
                  )
                }
              }
            } else if (currentCleanText.isBlank() || currentCleanText == "…") {
              uiState.update { state ->
                val filteredList = state.messages.filterNot { it.id == assistantMsgId }
                val restoredNanoStatus = if (isActiveGen && state.nanoStatus is NanoStatus.Generating) {
                  NanoStatus.Available
                } else {
                  state.nanoStatus
                }
                state.copy(
                  messages = filteredList,
                  isGenerating = if (isActiveGen) false else state.isGenerating,
                  nanoStatus = restoredNanoStatus
                )
              }
            } else {
              val safePartialText = wellnessSafety.auditAssistantReplySync(currentCleanText, turnCtx.evaluation).text
              val partialMsg = ChatMessage(
                id = assistantMsgId,
                role = MessageRole.ASSISTANT,
                text = safePartialText,
                emotion = currentEmotion,
                gesture = currentGesture,
                timestampMs = placeholderAssistant.timestampMs,
                isStreaming = false,
                tokensPerSec = currentTps
              )
              if (clearEpoch.get() == startClearEpoch) {
                repository.insertOrUpdateMessage(partialMsg)
                uiState.update { state ->
                  val updatedList = state.messages.map { m ->
                    if (m.id == assistantMsgId) partialMsg else m
                  }
                  val restoredNanoStatus = if (isActiveGen && state.nanoStatus is NanoStatus.Generating) {
                    NanoStatus.Available
                  } else {
                    state.nanoStatus
                  }
                  state.copy(
                    messages = updatedList,
                    isGenerating = if (isActiveGen) false else state.isGenerating,
                    nanoStatus = restoredNanoStatus
                  )
                }
              }
            }
          }
        } else if (isActiveGen) {
          uiState.update { it.copy(isGenerating = false) }
        }
      }
    }
  }

  fun addPinnedMemory(fact: String) {
    scope.launch {
      val updated = repository.addPinnedMemory(fact)
      val blocks = withContext(ioDispatcher) { repository.loadMemoryBlocks() }
      uiState.update { it.copy(pinnedMemories = updated, memoryBlocks = blocks) }
      photoWall.processMemories(blocks)
    }
  }

  fun removePinnedMemory(fact: String) {
    scope.launch {
      val updated = repository.removePinnedMemory(fact)
      val blocks = withContext(ioDispatcher) { repository.loadMemoryBlocks() }
      uiState.update { it.copy(pinnedMemories = updated, memoryBlocks = blocks) }
      photoWall.reconcileMemories(blocks)
    }
  }

  fun extractMemoryFromChatWithNano() {
    if (memoryExtractionJob?.isActive == true) return
    memoryExtractionJob = scope.launch {
      val fact = geminiNanoEngine.extractMemoryFact(uiState.value.messages)
      if (!fact.isNullOrBlank()) {
        val updated = repository.addPinnedMemory(fact)
        val blocks = withContext(ioDispatcher) { repository.loadMemoryBlocks() }
        uiState.update { it.copy(pinnedMemories = updated, memoryBlocks = blocks, statusBannerMessage = "Pinned new memory: $fact") }
        photoWall.processMemories(blocks)
      } else {
        uiState.update { it.copy(statusBannerMessage = "Send a message first so Miyuki can extract a memory fact.") }
      }
    }
  }

  fun clearChatHistory() {
    val targetEpoch = clearEpoch.incrementAndGet()
    activeGenerationId = null
    personalAssistantDelegate.clearSessionTaint()
    val jobToCancel = generationJob
    generationJob = null
    jobToCancel?.cancel()
    viewportController.setThinking(false)
    scope.launch {
      voiceManager.stopSpeaking()
      jobToCancel?.join()
      val fresh = repository.clearChatHistory()
      if (clearEpoch.get() == targetEpoch && activeGenerationId == null) {
        uiState.update { it.copy(messages = fresh, isGenerating = false) }
      }
    }
  }
}
