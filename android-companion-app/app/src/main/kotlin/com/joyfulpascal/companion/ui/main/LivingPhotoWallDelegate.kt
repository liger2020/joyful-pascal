package com.joyfulpascal.companion.ui.main

import com.joyfulpascal.companion.ai.GeminiNanoEngine
import com.joyfulpascal.companion.ai.LivingPhotoWallEngine
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.EmotionGestureParser
import com.joyfulpascal.companion.data.MemoryBlock
import com.joyfulpascal.companion.data.PhotoDiaryEntrySummary
import com.joyfulpascal.companion.data.PhotoDiaryStoreManager
import com.joyfulpascal.companion.data.PhotoWallState
import com.joyfulpascal.companion.sync.LanSyncMergeEngine
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull

data class PhotoWallUiState(
  val state: PhotoWallState = PhotoWallState.createDefault(),
  val pendingOfferMemory: MemoryBlock? = null,
  val lastRecollectionText: String? = null,
  val isRecollecting: Boolean = false
)

/**
 * Dedicated modular delegate owning C4 Living Photo-Wall & Keepsake Memory Triggers on Android.
 * Pure domain logic (milestone classification, prompt sanitization, RAM-only JPEG encoding,
 * offline recollections) lives in [LivingPhotoWallEngine].
 */
class LivingPhotoWallDelegate(
  private val scope: CoroutineScope,
  private val ioDispatcher: CoroutineDispatcher,
  private val repository: DataRepository,
  private val viewportController: VrmViewportController,
  private val geminiNanoEngine: GeminiNanoEngine,
  private val voiceManager: VoiceAndLipSyncManager,
  private val uiState: StateFlow<CompanionUiState>,
  private val onApplyCompanionReaction: (emotion: String, gesture: String, durationSec: Float, banner: String?) -> Unit,
  private val onRecordBondInteraction: (kind: String, xpOverride: Int?) -> Unit,
  private val onStatusBanner: (String) -> Unit,
  private val onBeforeSpeak: () -> Unit = {},
  private val nowMsProvider: () -> Long = { System.currentTimeMillis() },
  private val encodePhotoDataUrl: (ByteArray) -> String? = ::encodeBoundedJpegDataUrl
) {
  companion object {
    const val MAX_WALL_ART_DIM_PX = LivingPhotoWallEngine.MAX_WALL_ART_DIM_PX
    const val RECOLLECTION_COOLDOWN_MS = LivingPhotoWallEngine.RECOLLECTION_COOLDOWN_MS
    const val BOND_XP_COOLDOWN_MS = LivingPhotoWallEngine.BOND_XP_COOLDOWN_MS
    const val RECOLLECTION_BOND_XP = LivingPhotoWallEngine.RECOLLECTION_BOND_XP
    private const val NANO_TIMEOUT_MS = 2_500L

    val MILESTONE_KEEPSAKES = LivingPhotoWallEngine.MILESTONE_KEEPSAKES
    val MILESTONE_TEACUPS = LivingPhotoWallEngine.MILESTONE_TEACUPS

    fun sanitizeUntrustedField(raw: String?, maxLen: Int = 220): String =
      LivingPhotoWallEngine.sanitizeUntrustedField(raw, maxLen)

    fun isMilestoneCandidate(block: MemoryBlock): Boolean =
      LivingPhotoWallEngine.isMilestoneCandidate(block)

    fun encodeBoundedJpegDataUrl(rawImageBytes: ByteArray): String? =
      LivingPhotoWallEngine.encodeBoundedJpegDataUrl(rawImageBytes, MiyukiBridgeScriptBuilder::isValidWallArtDataUrl)

    fun displayNameForKeepsake(slotId: String): String =
      LivingPhotoWallEngine.displayNameForKeepsake(slotId)

    fun displayNameForTeacup(styleId: String): String =
      LivingPhotoWallEngine.displayNameForTeacup(styleId)
  }

  private val _state = MutableStateFlow(PhotoWallUiState())
  val state: StateFlow<PhotoWallUiState> = _state.asStateFlow()

  private val stateMutex = Mutex()
  private var recollectionJob: Job? = null
  private var viewportPushJob: Job? = null
  @Volatile private var hasHydrated: Boolean = false
  @Volatile private var hasUserMutatedBeforeHydration: Boolean = false
  @Volatile private var viewportPushGeneration: Long = 0L
  @Volatile private var recollectionGeneration: Long = 0L
  @Volatile private var lastRecollectionMs: Long = Long.MIN_VALUE
  @Volatile private var lastBondXpMs: Long = Long.MIN_VALUE

  fun cancelJobs() {
    recollectionGeneration++
    viewportPushGeneration++
    recollectionJob?.cancel()
    recollectionJob = null
    viewportPushJob?.cancel()
    viewportPushJob = null
  }

  suspend fun hydrateFromDisk(initialBlocks: List<MemoryBlock> = emptyList()) {
    val (finalState, unlockBanner) = stateMutex.withLock {
      val loaded = withContext(ioDispatcher) { repository.loadPhotoWallState() }
      val redactedLower = loadRedactedMemoryIdsLower()
      val base = if (hasUserMutatedBeforeHydration) {
        LanSyncMergeEngine.mergePhotoWallStates(loaded, _state.value.state)
      } else {
        loaded
      }
      val (evaluated, banner) = LivingPhotoWallEngine.evaluateMilestones(base, initialBlocks, redactedLower, nowMsProvider())
      val saved = if (evaluated != loaded) {
        withContext(ioDispatcher) { repository.savePhotoWallState(evaluated) }
      } else {
        loaded
      }
      hasHydrated = true
      val offer = LivingPhotoWallEngine.resolvePendingOffer(saved, initialBlocks, redactedLower)
      _state.update { it.copy(state = saved, pendingOfferMemory = offer) }
      saved to banner
    }
    if (unlockBanner != null) {
      onStatusBanner(unlockBanner)
    }
    pushVisualsWithGeneration(finalState)
  }

  fun reapplyVisualsToViewport() {
    if (!hasHydrated) return
    scheduleViewportPush(_state.value.state)
  }

  suspend fun applySyncedState(
    @Suppress("UNUSED_PARAMETER") synced: PhotoWallState?,
    blocks: List<MemoryBlock>
  ) {
    val (finalState, unlockBanner) = stateMutex.withLock {
      val persisted = withContext(ioDispatcher) { repository.loadPhotoWallState() }
      val redactedLower = loadRedactedMemoryIdsLower()
      val (evaluated, banner) = LivingPhotoWallEngine.evaluateMilestones(persisted, blocks, redactedLower, nowMsProvider())
      val saved = if (evaluated != persisted) {
        withContext(ioDispatcher) { repository.savePhotoWallState(evaluated) }
      } else {
        persisted
      }
      hasHydrated = true
      val offer = LivingPhotoWallEngine.resolvePendingOffer(saved, blocks, redactedLower)
      _state.update { it.copy(state = saved, pendingOfferMemory = offer) }
      saved to banner
    }
    if (unlockBanner != null) {
      onStatusBanner(unlockBanner)
    }
    pushVisualsWithGeneration(finalState)
  }

  fun processMemories(blocks: List<MemoryBlock>) {
    scope.launch {
      val unlockBanner = stateMutex.withLock {
        val current = _state.value.state
        val redactedLower = loadRedactedMemoryIdsLower()
        val (updated, banner) = LivingPhotoWallEngine.evaluateMilestones(current, blocks, redactedLower, nowMsProvider())
        val saved = if (updated != current) {
          withContext(ioDispatcher) { repository.savePhotoWallState(updated) }
        } else {
          current
        }
        val offer = LivingPhotoWallEngine.resolvePendingOffer(saved, blocks, redactedLower)
        _state.update { it.copy(state = saved, pendingOfferMemory = offer) }
        banner
      }
      if (unlockBanner != null) {
        onStatusBanner(unlockBanner)
      }
    }
  }

  fun reconcileMemories(blocks: List<MemoryBlock>) {
    scope.launch {
      stateMutex.withLock {
        val current = _state.value.state
        val redactedLower = loadRedactedMemoryIdsLower()
        val offer = LivingPhotoWallEngine.resolvePendingOffer(current, blocks, redactedLower)
        val shouldClearPendingId = current.pendingOfferMemoryId.isNotBlank() && offer == null
        val saved = if (shouldClearPendingId) {
          val next = current.copy(pendingOfferMemoryId = "", updatedAtUtcMs = nowMsProvider())
          withContext(ioDispatcher) { repository.savePhotoWallState(next) }
        } else {
          current
        }
        _state.update { it.copy(state = saved, pendingOfferMemory = offer) }
      }
    }
  }

  fun previewPhotoOnDeskTransient(entryId: String) {
    val cleanId = PhotoDiaryStoreManager.sanitizeEntryId(entryId) ?: return
    viewportPushJob?.cancel()
    viewportPushJob = scope.launch {
      val gen = ++viewportPushGeneration
      val dataUrl = withContext(ioDispatcher) { loadAndEncodePhotoDataUrl(cleanId) }.orEmpty()
      if (gen != viewportPushGeneration) return@launch
      if (dataUrl.isNotEmpty()) {
        viewportController.setDeskWallArtDataUrl(dataUrl)
      }
    }
  }

  fun framePhotoOnDesk(
    entryId: String,
    memoryBlockId: String? = null,
    memoryQuote: String? = null
  ) {
    val cleanId = PhotoDiaryStoreManager.sanitizeEntryId(entryId) ?: return
    val appState = uiState.value
    val entry = findPhotoEntry(cleanId, appState) ?: return

    scope.launch {
      val saved = stateMutex.withLock {
        if (!hasHydrated) hasUserMutatedBeforeHydration = true
        val cur = _state.value.state
        val redactedLower = loadRedactedMemoryIdsLower()
        val requestedRedacted = !memoryBlockId.isNullOrBlank() &&
          memoryBlockId.trim().lowercase() in redactedLower
        val candidateBlock = memoryBlockId?.takeIf { it.isNotBlank() }?.let { mid ->
          uiState.value.memoryBlocks.firstOrNull { it.id.equals(mid, ignoreCase = true) }
        } ?: _state.value.pendingOfferMemory
        val linkedBlock = candidateBlock?.takeUnless { it.id.trim().lowercase() in redactedLower }

        val resolvedBlockId = linkedBlock?.id.orEmpty()
        val safeExplicitQuote = if (requestedRedacted) null else memoryQuote?.takeIf { it.isNotBlank() }
        val resolvedQuote = (
          safeExplicitQuote
            ?: linkedBlock?.content?.takeIf { it.isNotBlank() }
            ?: entry.caption.takeIf { it.isNotBlank() }
            ?: entry.title
          ).take(240)

        val clearedOffer = if (resolvedBlockId.isNotEmpty() && cur.pendingOfferMemoryId.equals(resolvedBlockId, ignoreCase = true)) {
          ""
        } else {
          cur.pendingOfferMemoryId
        }
        val next = cur.copy(
          framedPhotoEntryId = cleanId,
          framedMemoryBlockId = resolvedBlockId,
          framedMemoryQuote = resolvedQuote,
          pendingOfferMemoryId = clearedOffer,
          updatedAtUtcMs = nowMsProvider()
        )
        val persisted = withContext(ioDispatcher) { repository.savePhotoWallState(next) }
        val offer = LivingPhotoWallEngine.resolvePendingOffer(persisted, uiState.value.memoryBlocks, redactedLower)
        _state.update { it.copy(state = persisted, pendingOfferMemory = offer) }
        persisted
      }

      scheduleViewportPush(
        state = saved,
        onWallArtApplied = { hasImage ->
          if (hasImage) {
            onStatusBanner("Framed '${entry.title}' on Miyuki's study wall.")
          } else {
            onStatusBanner("Linked '${entry.title}' to wall frame (recollection ready).")
          }
        }
      )
    }
  }

  fun clearFramedPhoto() {
    scope.launch {
      val saved = stateMutex.withLock {
        if (!hasHydrated) hasUserMutatedBeforeHydration = true
        val cur = _state.value.state
        val next = cur.copy(
          framedPhotoEntryId = "",
          framedMemoryBlockId = "",
          framedMemoryQuote = "",
          updatedAtUtcMs = nowMsProvider()
        )
        val persisted = withContext(ioDispatcher) { repository.savePhotoWallState(next) }
        _state.update { it.copy(state = persisted) }
        persisted
      }
      scheduleViewportPush(saved)
      onStatusBanner("Restored default wall artwork.")
    }
  }

  fun clearFramedMemoryQuoteIfRedacted(memoryId: String, redactedContent: String? = null) {
    val needle = memoryId.trim()
    if (needle.isEmpty()) return
    val contentNeedles = LanSyncMergeEngine.buildRedactionNeedles(redactedContent)
    scope.launch {
      stateMutex.withLock {
        val cur = _state.value.state
        val clearFrameQuote = cur.framedMemoryBlockId.equals(needle, ignoreCase = true)
        val clearOffer = cur.pendingOfferMemoryId.equals(needle, ignoreCase = true)
        var nextQuote = if (clearFrameQuote) "" else cur.framedMemoryQuote
        var quoteScrubbed = false
        if (!clearFrameQuote && nextQuote.isNotBlank() && contentNeedles.isNotEmpty()) {
          val scrubbed = LanSyncMergeEngine.scrubTextWithNeedles(nextQuote, contentNeedles)
          if (scrubbed != nextQuote) {
            nextQuote = if (scrubbed == "[redacted]") "" else scrubbed
            quoteScrubbed = true
          }
        }
        if (!clearFrameQuote && !clearOffer && !quoteScrubbed) return@withLock
        val next = cur.copy(
          framedMemoryBlockId = if (clearFrameQuote) "" else cur.framedMemoryBlockId,
          framedMemoryQuote = nextQuote,
          pendingOfferMemoryId = if (clearOffer) "" else cur.pendingOfferMemoryId,
          updatedAtUtcMs = nowMsProvider()
        )
        val persisted = withContext(ioDispatcher) { repository.savePhotoWallState(next) }
        _state.update {
          it.copy(
            state = persisted,
            pendingOfferMemory = if (clearOffer) null else it.pendingOfferMemory
          )
        }
      }
    }
  }

  private suspend fun loadRedactedMemoryIdsLower(): Set<String> = withContext(ioDispatcher) {
    repository.loadScrapbookState().redactedMemoryIds.mapTo(HashSet()) { it.trim().lowercase() }
  }

  fun selectKeepsake(slotId: String) {
    val clean = PhotoDiaryStoreManager.normalizeKeepsakeSlot(slotId)
    scope.launch {
      val saved = stateMutex.withLock {
        val cur = _state.value.state
        if (clean !in cur.unlockedKeepsakeIds) return@withLock null
        if (!hasHydrated) hasUserMutatedBeforeHydration = true
        val next = cur.copy(activeKeepsakeSlot = clean, updatedAtUtcMs = nowMsProvider())
        val persisted = withContext(ioDispatcher) { repository.savePhotoWallState(next) }
        _state.update { it.copy(state = persisted) }
        persisted
      }
      if (saved == null) {
        onStatusBanner("Unlock '${displayNameForKeepsake(clean)}' by recording a milestone memory.")
        return@launch
      }
      viewportController.setDeskKeepsakeVisual(saved.activeKeepsakeSlot)
      onStatusBanner("Placed ${displayNameForKeepsake(saved.activeKeepsakeSlot)} on Miyuki's desk.")
    }
  }

  fun selectTeacupStyle(styleId: String) {
    val clean = PhotoDiaryStoreManager.normalizeTeacupStyle(styleId)
    scope.launch {
      val saved = stateMutex.withLock {
        val cur = _state.value.state
        if (clean !in cur.unlockedTeacupIds) return@withLock null
        if (!hasHydrated) hasUserMutatedBeforeHydration = true
        val next = cur.copy(activeTeacupStyle = clean, updatedAtUtcMs = nowMsProvider())
        val persisted = withContext(ioDispatcher) { repository.savePhotoWallState(next) }
        _state.update { it.copy(state = persisted) }
        persisted
      }
      if (saved == null) {
        onStatusBanner("Unlock '${displayNameForTeacup(clean)}' by recording a milestone memory.")
        return@launch
      }
      viewportController.setDeskTeacupStyle(saved.activeTeacupStyle)
      onStatusBanner("Switched teacup glaze to ${displayNameForTeacup(saved.activeTeacupStyle)}.")
    }
  }

  fun dismissPendingOffer() {
    scope.launch {
      stateMutex.withLock {
        val cur = _state.value.state
        if (cur.pendingOfferMemoryId.isBlank() && _state.value.pendingOfferMemory == null) return@withLock
        if (!hasHydrated) hasUserMutatedBeforeHydration = true
        val next = cur.copy(pendingOfferMemoryId = "", updatedAtUtcMs = nowMsProvider())
        val saved = withContext(ioDispatcher) { repository.savePhotoWallState(next) }
        _state.update { it.copy(state = saved, pendingOfferMemory = null) }
      }
    }
  }

  fun reconcileAfterPhotoDeleted(deletedEntryId: String) {
    val clean = PhotoDiaryStoreManager.sanitizeEntryId(deletedEntryId) ?: return
    scope.launch {
      val cleared = stateMutex.withLock {
        val cur = _state.value.state
        if (!cur.framedPhotoEntryId.equals(clean, ignoreCase = true)) return@withLock null
        val next = cur.copy(
          framedPhotoEntryId = "",
          framedMemoryBlockId = "",
          framedMemoryQuote = "",
          updatedAtUtcMs = nowMsProvider()
        )
        val saved = withContext(ioDispatcher) { repository.savePhotoWallState(next) }
        _state.update { it.copy(state = saved) }
        saved
      }
      if (cleared != null) {
        scheduleViewportPush(cleared)
      }
    }
  }

  private fun isHigherPriorityBlockingDeskTap(appState: CompanionUiState): Boolean {
    return appState.activeActivity == "AsmrHeadRest" ||
      appState.settings.environmentPreset == "AR Desk Mode" ||
      appState.isGroupDanceActive ||
      appState.isVrmaDancePlaying ||
      appState.isDancePracticeActive ||
      appState.storyState.isActive
  }

  fun onDeskMemorySlotTapped(slotKind: String) {
    val cleanSlot = MiyukiBridgeScriptBuilder.normalizeDeskMemorySlotKind(slotKind) ?: return
    if (isHigherPriorityBlockingDeskTap(uiState.value)) return
    recollectMemory(slotKind = cleanSlot, explicitEntryId = null, fromDeskTap = true)
  }

  fun recollectMemory(
    slotKind: String = "WallArtFrame",
    explicitEntryId: String? = null,
    fromDeskTap: Boolean = false
  ) {
    val cleanSlot = MiyukiBridgeScriptBuilder.normalizeDeskMemorySlotKind(slotKind) ?: "WallArtFrame"
    val nowMs = nowMsProvider()
    if (lastRecollectionMs != Long.MIN_VALUE && (nowMs - lastRecollectionMs) < RECOLLECTION_COOLDOWN_MS) {
      return
    }
    lastRecollectionMs = nowMs

    val myGen = ++recollectionGeneration
    recollectionJob?.cancel()
    recollectionJob = scope.launch {
      _state.update { it.copy(isRecollecting = true) }
      try {
        val appState = uiState.value
        val wallState = _state.value.state
        val isFramedCardRecall = cleanSlot == "DeskKeepsake" ||
          explicitEntryId.isNullOrBlank() ||
          explicitEntryId.equals(wallState.framedPhotoEntryId, ignoreCase = true)
        val targetEntryId = explicitEntryId?.takeIf { it.isNotBlank() } ?: wallState.framedPhotoEntryId
        val entry = targetEntryId.takeIf { it.isNotBlank() }?.let { findPhotoEntry(it, appState) }
        val redactedLower = withContext(ioDispatcher) {
          repository.loadScrapbookState().redactedMemoryIds.mapTo(HashSet()) { it.lowercase() }
        }
        val frameMemRedacted = wallState.framedMemoryBlockId.isNotBlank() &&
          wallState.framedMemoryBlockId.trim().lowercase() in redactedLower
        val linkedBlock = if (isFramedCardRecall && wallState.framedMemoryBlockId.isNotBlank() && !frameMemRedacted) {
          appState.memoryBlocks.firstOrNull { it.id.equals(wallState.framedMemoryBlockId, ignoreCase = true) }
        } else {
          null
        }

        val cleanTitle = sanitizeUntrustedField(entry?.title, 100)
        val cleanCaption = sanitizeUntrustedField(entry?.caption, 180)
        val cleanQuote = if (isFramedCardRecall && !frameMemRedacted) {
          sanitizeUntrustedField(wallState.framedMemoryQuote.ifBlank { linkedBlock?.content.orEmpty() }, 180)
        } else {
          cleanCaption
        }
        val keepsakeName = displayNameForKeepsake(wallState.activeKeepsakeSlot).replace(" ★", "")
        val teacupName = displayNameForTeacup(wallState.activeTeacupStyle).replace(" ★", "")
        val (sysPrompt, userPrompt) = LivingPhotoWallEngine.buildRecollectionPrompt(
          appState.settings.characterName, cleanSlot, keepsakeName, teacupName, cleanTitle, cleanCaption, cleanQuote
        )

        val rawNanoReply = withContext(ioDispatcher) {
          withTimeoutOrNull(NANO_TIMEOUT_MS) {
            geminiNanoEngine.generateStudyReplyOrNull(
              systemInstruction = sysPrompt,
              userPrompt = userPrompt,
              ragContextChunks = emptyList(),
              temperature = 0.55f,
              maxOutputTokens = 96
            )
          }
        }

        if (myGen != recollectionGeneration) return@launch

        val liveAppState = uiState.value
        val isAsmrNow = liveAppState.activeActivity == "AsmrHeadRest"
        if (fromDeskTap && isHigherPriorityBlockingDeskTap(liveAppState)) {
          return@launch
        }

        val (emotion, gesture, spokenLine) = if (!rawNanoReply.isNullOrBlank()) {
          val parsed = EmotionGestureParser.parse(rawNanoReply)
          val text = parsed.cleanText.trim().take(240)
          if (text.isNotEmpty()) {
            Triple(parsed.emotion, parsed.gesture, text)
          } else {
            LivingPhotoWallEngine.buildOfflineRecollection(cleanSlot, cleanTitle, cleanQuote, keepsakeName, teacupName, isFramedCardRecall)
          }
        } else {
          LivingPhotoWallEngine.buildOfflineRecollection(cleanSlot, cleanTitle, cleanQuote, keepsakeName, teacupName, isFramedCardRecall)
        }

        stateMutex.withLock {
          if (myGen != recollectionGeneration) return@launch
          val latest = _state.value.state
          val nextCount = (latest.recollectionCount + 1).coerceAtMost(1_000_000)
          val updatedState = latest.copy(
            recollectionCount = nextCount,
            updatedAtUtcMs = nowMsProvider()
          )
          val saved = withContext(ioDispatcher) { repository.savePhotoWallState(updatedState) }
          _state.update {
            it.copy(
              state = saved,
              lastRecollectionText = spokenLine,
              isRecollecting = false
            )
          }
        }

        if (isAsmrNow) {
          viewportController.setExpression("relaxed")
          onStatusBanner(spokenLine)
          if (liveAppState.settings.ttsEnabled) {
            onBeforeSpeak()
            val rate = (liveAppState.settings.speechRate * 0.90f).coerceIn(0.6f, 1.4f)
            val pitch = (liveAppState.settings.speechPitch * 0.96f).coerceIn(0.6f, 1.4f)
            voiceManager.speak(spokenLine, rate = rate, pitch = pitch)
          }
        } else {
          val safeGesture = if (
            liveAppState.isGroupDanceActive ||
            liveAppState.isVrmaDancePlaying ||
            liveAppState.isDancePracticeActive ||
            liveAppState.storyState.isActive
          ) {
            ""
          } else {
            gesture
          }
          onApplyCompanionReaction(emotion, safeGesture, 2.8f, spokenLine)
          if (liveAppState.settings.ttsEnabled) {
            onBeforeSpeak()
            voiceManager.speak(
              spokenLine,
              rate = liveAppState.settings.speechRate,
              pitch = liveAppState.settings.speechPitch
            )
          }
        }

        val xpNow = nowMsProvider()
        if (lastBondXpMs == Long.MIN_VALUE || (xpNow - lastBondXpMs) >= BOND_XP_COOLDOWN_MS) {
          lastBondXpMs = xpNow
          onRecordBondInteraction("photo_wall_recollection", RECOLLECTION_BOND_XP)
        }
      } catch (e: CancellationException) {
        throw e
      } finally {
        if (myGen == recollectionGeneration) {
          _state.update { it.copy(isRecollecting = false) }
        }
      }
    }
  }

  private fun scheduleViewportPush(
    state: PhotoWallState,
    onWallArtApplied: ((Boolean) -> Unit)? = null
  ) {
    viewportPushJob?.cancel()
    viewportPushJob = scope.launch {
      pushVisualsWithGeneration(state, onWallArtApplied)
    }
  }

  private suspend fun pushVisualsWithGeneration(
    state: PhotoWallState,
    onWallArtApplied: ((Boolean) -> Unit)? = null
  ) {
    val gen = ++viewportPushGeneration
    viewportController.setDeskKeepsakeVisual(state.activeKeepsakeSlot)
    viewportController.setDeskTeacupStyle(state.activeTeacupStyle)
    val dataUrl = if (state.framedPhotoEntryId.isNotBlank()) {
      withContext(ioDispatcher) { loadAndEncodePhotoDataUrl(state.framedPhotoEntryId) }.orEmpty()
    } else {
      ""
    }
    if (gen != viewportPushGeneration) return
    viewportController.setDeskWallArtDataUrl(dataUrl)
    onWallArtApplied?.invoke(dataUrl.isNotEmpty())
  }

  private fun loadAndEncodePhotoDataUrl(entryId: String): String? {
    val bytes = repository.loadPhotoDiaryImageBytes(entryId) ?: return null
    return encodePhotoDataUrl(bytes)
  }

  private fun findPhotoEntry(entryId: String, appState: CompanionUiState): PhotoDiaryEntrySummary? {
    return appState.photoDiaryEntries.firstOrNull { it.entryId.equals(entryId, ignoreCase = true) }
      ?: appState.photoDiaryRemoteSummaries.firstOrNull { it.entryId.equals(entryId, ignoreCase = true) }
  }
}
