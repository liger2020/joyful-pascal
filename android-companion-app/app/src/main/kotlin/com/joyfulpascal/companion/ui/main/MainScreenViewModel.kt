package com.joyfulpascal.companion.ui.main

import android.app.Application
import android.graphics.Bitmap
import android.net.Uri
import android.provider.OpenableColumns
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.joyfulpascal.companion.ai.GeminiNanoEngine
import com.joyfulpascal.companion.ai.LocalRagStudyEngine
import com.joyfulpascal.companion.ai.MiyukiStoryEngine
import com.joyfulpascal.companion.ai.StoryBeatPresentation
import com.joyfulpascal.companion.ai.StoryUiState
import com.joyfulpascal.companion.ai.StreamingSentenceExtractor
import com.joyfulpascal.companion.ai.StudyImageDecoder
import com.joyfulpascal.companion.data.BodyProportions
import com.joyfulpascal.companion.data.CharacterRosterEntry
import com.joyfulpascal.companion.data.CharacterRosterStore
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.DailyFocusBucket
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.EmotionGestureParser
import com.joyfulpascal.companion.data.ImportedVrmaDance
import com.joyfulpascal.companion.data.MemoryBlock
import com.joyfulpascal.companion.data.MessageRole
import com.joyfulpascal.companion.data.ModPackSummary
import com.joyfulpascal.companion.data.ModelStats
import com.joyfulpascal.companion.data.NanoStatus
import com.joyfulpascal.companion.data.PhotoDiaryEntrySummary
import com.joyfulpascal.companion.data.RagDocumentRecord
import com.joyfulpascal.companion.data.RagDocumentSummary
import com.joyfulpascal.companion.data.RagKnowledgeStore
import com.joyfulpascal.companion.data.RagQuizCard
import com.joyfulpascal.companion.data.RosterStore
import com.joyfulpascal.companion.sync.LanSyncClient
import com.joyfulpascal.companion.sync.LanSyncResult
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.SnapshotCapturedPayload
import com.joyfulpascal.companion.ui.components.VrmViewportController
import com.joyfulpascal.companion.voice.MiyukiSingingController
import com.joyfulpascal.companion.voice.MiyukiSoundscapeEngine
import com.joyfulpascal.companion.voice.SingingPcmSynthesizer
import com.joyfulpascal.companion.voice.SingingUiState
import com.joyfulpascal.companion.voice.SoundscapeUiState
import com.joyfulpascal.companion.voice.VoiceAndLipSyncManager
import com.joyfulpascal.companion.widget.MiyukiQuickWidgetProvider
import com.joyfulpascal.companion.widget.WidgetCompanionSummary
import com.joyfulpascal.companion.widget.WidgetSummaryCache
import java.util.Locale
import java.util.UUID
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

data class CompanionUiState(
  val nanoStatus: NanoStatus = NanoStatus.Checking,
  val modelStats: ModelStats = ModelStats(),
  val messages: List<ChatMessage> = emptyList(),
  val pinnedMemories: List<String> = emptyList(),
  val settings: CompanionSettings = CompanionSettings(),
  val activeEmotion: String = "neutral",
  val activeGesture: String = "Idle",
  val activeViseme: String = "silent",
  val activeCameraPreset: String = "upper",
  val activeActivity: String = "SeatedIdle",
  val isGenerating: Boolean = false,
  val isSpeaking: Boolean = false,
  val isAutoTalkEnabled: Boolean = false,
  val isListeningVoice: Boolean = false,
  val isCameraActive: Boolean = false,
  val draftInput: String = "",
  val isChatExpanded: Boolean = true,
  val isPureAvatarMode: Boolean = false,
  val isStudioSheetOpen: Boolean = false,
  val selectedStudioTab: Int = 0,
  val statusBannerMessage: String? = null,
  val lastTokensPerSec: Float? = null,
  val memoryBlocks: List<MemoryBlock> = emptyList(),
  val dailyFocusHistory: List<DailyFocusBucket> = emptyList(),
  val soundscapeState: SoundscapeUiState = SoundscapeUiState(),
  val storyState: StoryUiState = StoryUiState(),
  val lanSyncUriDraft: String = "",
  val isLanSyncing: Boolean = false,
  val lanSyncStatusText: String = "Paste a miyuki-sync://v2 URI from Desktop",
  val lanSyncLastSummary: String? = null,
  val importedVrmaDances: List<ImportedVrmaDance> = emptyList(),
  val activeVrmaDanceId: String? = null,
  val activeVrmaDanceName: String? = null,
  val isVrmaDancePlaying: Boolean = false,
  val vrmaDanceSpeed: Float = 1.0f,
  val characterRoster: CharacterRosterStore = CharacterRosterStore(),
  val isGroupDanceActive: Boolean = false,
  val ragDocuments: List<RagDocumentRecord> = emptyList(),
  val ragRemoteSummaries: List<RagDocumentSummary> = emptyList(),
  val ragTotalChunkCount: Int = 0,
  val ragChatContextEnabled: Boolean = true,
  val ragQuizCorrectCount: Int = 0,
  val ragQuizTotalCount: Int = 0,
  val activeQuizCard: RagQuizCard? = null,
  val isQuizAnswerRevealed: Boolean = false,
  val ragAnswerPreview: String? = null,
  val isRagBusy: Boolean = false,
  val attachedStudyImageBitmap: Bitmap? = null,
  val attachedStudyImageLabel: String? = null,
  val isPoseFrozen: Boolean = false,
  val isCapturingSnapshot: Boolean = false,
  val isDancePracticeActive: Boolean = false,
  val danceCountInLabel: String? = null,
  val isDanceMirrored: Boolean = false,
  val photoDiaryEntries: List<PhotoDiaryEntrySummary> = emptyList(),
  val photoDiaryRemoteSummaries: List<PhotoDiaryEntrySummary> = emptyList(),
  val activeSplatName: String? = null,
  val singingState: SingingUiState = SingingUiState(),
  val activeVoicePackId: String = "miyuki_graceful",
  val installedModPacks: List<ModPackSummary> = emptyList(),
  val syncedRemoteModPacks: List<ModPackSummary> = emptyList()
)

class MainScreenViewModel(
  application: Application,
  private val repository: DataRepository = DataRepository(application.applicationContext),
  private val geminiNanoEngine: GeminiNanoEngine = GeminiNanoEngine(),
  private val lanSyncClient: LanSyncClient = LanSyncClient(),
  val viewportController: VrmViewportController = VrmViewportController(),
  private val ragStudyEngine: LocalRagStudyEngine = LocalRagStudyEngine(repository),
  private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO
) : AndroidViewModel(application) {

  constructor(application: Application) : this(
    application = application,
    repository = DataRepository(application.applicationContext)
  )

  private val _uiState = MutableStateFlow(CompanionUiState())
  val uiState: StateFlow<CompanionUiState> = _uiState.asStateFlow()

  private var generationJob: Job? = null
  private var activeGenerationId: String? = null
  private var nanoStatusJob: Job? = null
  private var hasInitiatedNanoCheck: Boolean = false
  private var saveSettingsJob: Job? = null
  private var saveSoundscapeJob: Job? = null
  private var gestureResetJob: Job? = null
  private var memoryExtractionJob: Job? = null
  private var lanSyncJob: Job? = null
  private var dancePracticeJob: Job? = null
  private var snapshotTimeoutJob: Job? = null
  private var pendingPhotoTitle: String = ""
  private var pendingPhotoCaption: String = ""
  private var lastTouchReactionMs: Long = 0L
  private var hasExplicitActivity: Boolean = false
  @Volatile private var hasUserToggledSoundscape: Boolean = false
  @Volatile private var hasUserMutatedSettings: Boolean = false
  @Volatile private var hasUserMutatedRoster: Boolean = false

  private val soundscapeEngine = MiyukiSoundscapeEngine(
    scope = viewModelScope,
    onSettingsPersist = { soundSettings ->
      saveSoundscapeJob?.cancel()
      saveSoundscapeJob = viewModelScope.launch(Dispatchers.IO) {
        delay(200L)
        repository.saveSoundscapeSettings(soundSettings)
      }
    }
  )

  private val storyEngine = MiyukiStoryEngine(
    onArcProgressPersist = { arcs ->
      viewModelScope.launch(Dispatchers.IO) {
        repository.saveStoryArcProgress(arcs)
      }
    }
  )

  private val voiceManager = VoiceAndLipSyncManager(
    context = application.applicationContext,
    scope = viewModelScope,
    onSpeakingStateChanged = { speaking ->
      _uiState.update { it.copy(isSpeaking = speaking, activeViseme = if (speaking) it.activeViseme else "silent") }
      viewportController.setSpeaking(speaking || _uiState.value.isAutoTalkEnabled || _uiState.value.singingState.isSinging)
      soundscapeEngine.setTtsDucking(speaking || _uiState.value.singingState.isSinging)
    },
    onVisemeChanged = { vowel, weight ->
      _uiState.update { it.copy(activeViseme = vowel ?: "silent") }
      viewportController.setViseme(vowel, weight)
    },
    onListeningStateChanged = { listening ->
      _uiState.update { it.copy(isListeningVoice = listening) }
      viewportController.setListening(listening, if (listening) 0.45f else 0f)
    },
    onPartialTranscript = { partial ->
      _uiState.update { it.copy(draftInput = partial) }
    },
    onFinalTranscript = { finalTranscript ->
      _uiState.update { it.copy(draftInput = "") }
      sendMessage(finalTranscript)
    },
    onVoiceError = { errMsg ->
      _uiState.update { it.copy(statusBannerMessage = errMsg) }
    },
    onListeningRmsChanged = { rms ->
      viewportController.setListening(_uiState.value.isListeningVoice, rms)
    }
  )

  private val singingController = MiyukiSingingController(
    scope = viewModelScope,
    onSingingStateChanged = { sState ->
      _uiState.update {
        it.copy(
          singingState = sState,
          activeViseme = if (sState.isSinging) (sState.activeViseme ?: it.activeViseme) else "silent"
        )
      }
      viewportController.setSpeaking(sState.isSinging || _uiState.value.isSpeaking || _uiState.value.isAutoTalkEnabled)
    },
    onVisemeChanged = { vowel, weight ->
      _uiState.update { it.copy(activeViseme = vowel ?: "silent") }
      viewportController.setViseme(vowel, weight)
    },
    onDuckSoundscape = { duck ->
      soundscapeEngine.setTtsDucking(duck || _uiState.value.isSpeaking)
    }
  )

  init {
    viewportController.onVrmaDanceStateChangedListener = { playing, name ->
      _uiState.update { state ->
        val resolvedName = if (playing) {
          name.ifBlank { state.activeVrmaDanceName }
        } else {
          state.activeVrmaDanceName
        }
        val finishedBanner = if (!playing && state.isVrmaDancePlaying) {
          "Dance finished${resolvedName?.let { ": $it" } ?: ""}"
        } else {
          state.statusBannerMessage
        }
        state.copy(
          isVrmaDancePlaying = playing,
          activeVrmaDanceName = resolvedName,
          statusBannerMessage = finishedBanner
        )
      }
    }
    viewportController.onVrmaDanceErrorListener = { errorMsg ->
      _uiState.update { state ->
        state.copy(
          isVrmaDancePlaying = false,
          statusBannerMessage = "Dance error: $errorMsg"
        )
      }
    }
    viewportController.onGroupDanceClearedListener = {
      _uiState.update { it.copy(isGroupDanceActive = false) }
    }
    viewportController.onSnapshotCapturedListener = { payload ->
      onSnapshotPayloadReceived(payload)
    }
    viewportController.onViewportPausedListener = {
      stopDancePractice()
    }

    viewModelScope.launch(ioDispatcher) {
      val savedSettings = repository.loadSettings()
      val modelTarget = repository.resolveModelLoadTarget(savedSettings.activeModelSource)
      var hydratedSettings = false
      _uiState.update { state ->
        if (hasUserMutatedSettings) {
          state
        } else {
          hydratedSettings = true
          state.copy(settings = savedSettings)
        }
      }
      if (hydratedSettings && !hasUserMutatedSettings) {
        withContext(Dispatchers.Main) {
          if (!hasUserMutatedSettings) {
            viewportController.applyBodyProportions(savedSettings.bodyProportions)
            viewportController.setOutline(savedSettings.outlineEnabled)
            viewportController.setTheme(savedSettings.backgroundTheme)
            viewportController.setEnvironmentPreset(savedSettings.environmentPreset)
            viewportController.setWorkPeriod(savedSettings.workPeriod)
            viewportController.setWeatherPreset(savedSettings.weatherPreset)
            viewportController.setLiveliness(savedSettings.interactionLiveliness)
            viewportController.setRenderStyle(savedSettings.avatarRenderStyle)
            viewportController.setRoomStage(savedSettings.backdropPreset)
            viewportController.setRoomRealismBlend(savedSettings.roomRealismBlend)
            modelTarget?.let { (url, name) ->
              viewportController.loadModelUrl(url, name)
            }
          }
        }
      }

      val history = repository.loadChatHistory()
      val memories = repository.loadPinnedMemories()
      val blocks = repository.loadMemoryBlocks()
      val focusHistory = repository.loadDailyFocusHistory()
      val savedSoundscape = repository.loadSoundscapeSettings()
      val savedArcs = repository.loadStoryArcProgress()
      val savedDances = repository.loadImportedVrmaDances()
      val savedRoster = repository.loadRosterStore()
      val savedRag = repository.loadRagKnowledgeStore()
      val savedPhotoDiary = repository.loadPhotoDiaryStore()
      val savedModPacks = repository.loadModPackStore()
      val activeSplatUrl = repository.resolveActiveSplatUrl()

      if (!hasUserToggledSoundscape) {
        soundscapeEngine.updateSettings(savedSoundscape, persist = false)
      }
      storyEngine.replaceStoredArcs(savedArcs)
      val initialVoiceManifest = resolveVoiceManifestLockedIo(savedModPacks.activeVoicePackId, savedModPacks.packs)
      withContext(Dispatchers.Main) {
        applyVoicePackToManager(savedModPacks.activeVoicePackId, initialVoiceManifest)
      }

      if (activeSplatUrl != null) {
        withContext(Dispatchers.Main) {
          viewportController.loadGaussianSplat(activeSplatUrl)
        }
      }

      _uiState.update {
        it.copy(
          messages = history,
          pinnedMemories = memories,
          memoryBlocks = blocks,
          dailyFocusHistory = focusHistory,
          soundscapeState = soundscapeEngine.uiState.value,
          storyState = storyEngine.uiState.value,
          importedVrmaDances = savedDances,
          characterRoster = if (hasUserMutatedRoster) it.characterRoster else savedRoster,
          ragDocuments = savedRag.documents,
          ragRemoteSummaries = savedRag.syncedRemoteSummaries,
          ragTotalChunkCount = savedRag.documents.sumOf { doc -> doc.chunks.size },
          ragChatContextEnabled = savedRag.ragChatContextEnabled,
          ragQuizCorrectCount = savedRag.quizCorrectCount,
          ragQuizTotalCount = savedRag.quizTotalCount,
          photoDiaryEntries = savedPhotoDiary.entries,
          photoDiaryRemoteSummaries = savedPhotoDiary.syncedRemoteSummaries,
          activeSplatName = savedModPacks.activeSplatFileName.ifBlank { null },
          activeVoicePackId = savedModPacks.activeVoicePackId,
          installedModPacks = savedModPacks.packs,
          syncedRemoteModPacks = savedModPacks.syncedRemotePacks
        )
      }
      syncWidgetSummaryCache()
    }

    viewModelScope.launch {
      soundscapeEngine.uiState.collect { sState ->
        _uiState.update { it.copy(soundscapeState = sState) }
      }
    }

    viewModelScope.launch {
      storyEngine.uiState.collect { stState ->
        _uiState.update { it.copy(storyState = stState) }
      }
    }

    refreshGeminiNanoStatus()
  }

  fun refreshGeminiNanoStatus() {
    val state = _uiState.value
    if (hasInitiatedNanoCheck && (
        state.isGenerating ||
          nanoStatusJob?.isActive == true ||
          state.nanoStatus is NanoStatus.Downloading ||
          state.nanoStatus is NanoStatus.Checking
        )
    ) {
      return
    }
    hasInitiatedNanoCheck = true
    nanoStatusJob = viewModelScope.launch {
      geminiNanoEngine.checkAndPrepareModel { status ->
        _uiState.update { it.copy(nanoStatus = status) }
      }
    }
  }

  fun onModelLoaded(stats: ModelStats) {
    _uiState.update {
      it.copy(
        modelStats = stats,
        statusBannerMessage = "Loaded ${stats.fileName} (${stats.format} • ${stats.triangles} tris)"
      )
    }
    val state = _uiState.value
    val currentSettings = state.settings
    viewportController.applyBodyProportions(currentSettings.bodyProportions)
    viewportController.setOutline(currentSettings.outlineEnabled)
    viewportController.setTheme(currentSettings.backgroundTheme)
    viewportController.setEnvironmentPreset(currentSettings.environmentPreset)
    viewportController.setWorkPeriod(currentSettings.workPeriod)
    viewportController.setWeatherPreset(currentSettings.weatherPreset)
    viewportController.setLiveliness(currentSettings.interactionLiveliness)
    viewportController.setRenderStyle(currentSettings.avatarRenderStyle)
    viewportController.setRoomStage(currentSettings.backdropPreset)
    viewportController.setRoomRealismBlend(currentSettings.roomRealismBlend)
    viewportController.setCameraView(state.activeCameraPreset)
    viewportController.setExpression(state.activeEmotion)
    if (hasExplicitActivity) {
      viewportController.setActivity(state.activeActivity)
    } else {
      viewportController.setGesture(state.activeGesture)
    }
    viewportController.setSpeaking(state.isSpeaking || state.isAutoTalkEnabled || state.singingState.isSinging)
    viewModelScope.launch(Dispatchers.IO) {
      val splatUrl = repository.resolveActiveSplatUrl()
      if (splatUrl != null) {
        withContext(Dispatchers.Main) {
          viewportController.loadGaussianSplat(splatUrl)
        }
      }
    }
  }

  fun onModelError(errorMsg: String) {
    snapshotTimeoutJob?.cancel()
    snapshotTimeoutJob = null
    _uiState.update {
      it.copy(
        isCapturingSnapshot = false,
        statusBannerMessage = "Model load error: $errorMsg"
      )
    }
  }

  fun onAvatarTouched(zone: String) {
    val (touchEmotion, touchGesture, touchPrompt) = when (zone) {
      "headpat" -> Triple("happy", "Headpat_React", "(User gently patted your head)")
      "face_poke" -> Triple("surprised", "Think", "(User playfully tapped your cheek)")
      "shoulder_tap" -> Triple("happy", "Wave", "(User tapped your shoulder to get your attention)")
      else -> Triple("relaxed", "Peace", "(User admired your First High School uniform)")
    }

    val now = System.currentTimeMillis()
    val withinCooldown = (now - lastTouchReactionMs) < 2200L
    if (withinCooldown && zone != "headpat") return

    setEmotion(touchEmotion)
    setGesture(touchGesture, durationSec = 2.8f)

    if (withinCooldown) return
    lastTouchReactionMs = now
    if (_uiState.value.isGenerating || _uiState.value.isSpeaking) return
    sendMessage(touchPrompt, isTouchAction = true)
  }

  fun updateDraftInput(text: String) {
    _uiState.update { it.copy(draftInput = text) }
  }

  fun sendMessage(rawInput: String = _uiState.value.draftInput, isTouchAction: Boolean = false) {
    val trimmed = rawInput.trim()
    if (trimmed.isEmpty()) return

    singingController.stopSinging()
    voiceManager.stopSpeaking()
    generationJob?.cancel()

    val now = System.currentTimeMillis()
    val maxExistingTs = _uiState.value.messages.maxOfOrNull { it.timestampMs } ?: 0L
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
      emotion = if (isTouchAction) _uiState.value.activeEmotion else "neutral",
      gesture = if (isTouchAction) _uiState.value.activeGesture else "Think",
      timestampMs = assistantTs,
      isStreaming = true
    )

    if (!isTouchAction) {
      _uiState.update { it.copy(draftInput = "") }
      viewportController.setGesture("Think", durationSec = 2.0f)
      viewportController.setThinking(true)
    }

    val snapshotHistory = _uiState.value.messages
    val snapshotMemories = _uiState.value.pinnedMemories
    val snapshotSettings = _uiState.value.settings
    val snapshotImageBitmap = if (!isTouchAction) _uiState.value.attachedStudyImageBitmap else null
    val useRagContext = _uiState.value.ragChatContextEnabled && !isTouchAction

    _uiState.update {
      it.copy(
        messages = it.messages + userMessage + placeholderAssistant,
        isGenerating = true,
        attachedStudyImageBitmap = if (!isTouchAction) null else it.attachedStudyImageBitmap,
        attachedStudyImageLabel = if (!isTouchAction) null else it.attachedStudyImageLabel
      )
    }

    activeGenerationId = assistantMsgId
    generationJob = viewModelScope.launch {
      var streamCompletedNormally = false
      var currentCleanText = ""
      var currentEmotion = placeholderAssistant.emotion
      var currentGesture = if (isTouchAction) _uiState.value.activeGesture else "Idle"
      var currentTps: Float? = null
      var lastAppliedEmotion = ""
      var lastAppliedGesture = ""
      var clearedThinking = isTouchAction
      var startedStreamingTts = false
      val sentenceExtractor = StreamingSentenceExtractor()

      try {
        withContext(NonCancellable) {
          repository.insertOrUpdateMessage(userMessage)
        }
        val ragContextChunks = if (useRagContext) {
          withContext(Dispatchers.IO) { ragStudyEngine.buildAugmentedPromptContext(trimmed, 3) }
        } else {
          emptyList()
        }

        geminiNanoEngine.generateCompanionReplyStream(
          userPrompt = trimmed,
          recentHistory = snapshotHistory,
          pinnedMemories = snapshotMemories,
          settings = snapshotSettings,
          ragContextChunks = ragContextChunks,
          attachedImageBitmap = snapshotImageBitmap
        ).collect { chunk ->
          val parsed = EmotionGestureParser.parse(
            rawText = chunk.accumulatedRawText,
            fallbackEmotion = currentEmotion,
            fallbackGesture = currentGesture
          )

          if (!clearedThinking && parsed.cleanText.isNotEmpty()) {
            clearedThinking = true
            viewportController.setThinking(false)
          }

          if (snapshotSettings.ttsEnabled && _uiState.value.settings.ttsEnabled && parsed.cleanText.isNotEmpty()) {
            val completedSentences = sentenceExtractor.consumeCompleted(parsed.cleanText)
            for (sentence in completedSentences) {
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

          _uiState.update { state ->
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
        repository.insertOrUpdateMessage(completedMsg)

        _uiState.update { state ->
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

        if (snapshotSettings.ttsEnabled && _uiState.value.settings.ttsEnabled && currentCleanText.isNotBlank() && currentCleanText != "…") {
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
        _uiState.update { it.copy(statusBannerMessage = "Generation error: ${e.message ?: "unexpected error"}") }
      } finally {
        val isActiveGen = activeGenerationId == assistantMsgId
        if (isActiveGen || !clearedThinking) {
          viewportController.setThinking(false)
        }
        if (!streamCompletedNormally) {
          withContext(NonCancellable) {
            if (currentCleanText.isBlank() || currentCleanText == "…") {
              _uiState.update { state ->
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
              val partialMsg = ChatMessage(
                id = assistantMsgId,
                role = MessageRole.ASSISTANT,
                text = currentCleanText,
                emotion = currentEmotion,
                gesture = currentGesture,
                timestampMs = placeholderAssistant.timestampMs,
                isStreaming = false,
                tokensPerSec = currentTps
              )
              repository.insertOrUpdateMessage(partialMsg)

              _uiState.update { state ->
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
        } else if (isActiveGen) {
          _uiState.update { it.copy(isGenerating = false) }
        }
      }
    }
  }

  fun toggleVoiceListening() {
    if (_uiState.value.isListeningVoice) {
      voiceManager.stopVoiceListening()
    } else {
      voiceManager.startVoiceListening()
    }
  }

  fun toggleTtsEnabled() {
    val next = !_uiState.value.settings.ttsEnabled
    if (!next) voiceManager.stopSpeaking()
    updateSettings(_uiState.value.settings.copy(ttsEnabled = next))
  }

  fun setCameraPreset(preset: String) {
    _uiState.update { it.copy(activeCameraPreset = preset) }
    viewportController.setCameraView(preset)
  }

  fun setEnvironmentPreset(preset: String) {
    val clean = if (preset in MiyukiBridgeScriptBuilder.VALID_ENVIRONMENT_PRESETS) preset else "Studio Dark"
    val updated = _uiState.value.settings.copy(environmentPreset = clean)
    val cameraActive = if (clean == "AR Desk Mode") _uiState.value.isCameraActive else false
    _uiState.update { it.copy(settings = updated, isCameraActive = cameraActive) }
    viewportController.setEnvironmentPreset(clean)
    scheduleSaveSettings(updated)
  }

  fun setCameraActive(active: Boolean) {
    _uiState.update { it.copy(isCameraActive = active) }
  }

  fun onCameraPermissionDenied() {
    setEnvironmentPreset("Studio Dark")
    setCameraActive(false)
    _uiState.update {
      it.copy(
        statusBannerMessage = "Camera permission is required for AR Desk Mode. Reverted to Studio Dark."
      )
    }
  }

  fun setEmotion(emotion: String) {
    _uiState.update { it.copy(activeEmotion = emotion) }
    viewportController.setExpression(emotion)
    syncWidgetSummaryCache()
  }

  fun setGesture(gesture: String, durationSec: Float = 0f) {
    gestureResetJob?.cancel()
    _uiState.update { it.copy(activeGesture = gesture) }
    viewportController.setGesture(gesture, durationSec)
    if (durationSec > 0f && gesture != "Idle") {
      gestureResetJob = viewModelScope.launch {
        delay((durationSec * 1000).toLong())
        _uiState.update { it.copy(activeGesture = "Idle") }
      }
    }
  }

  fun triggerManualViseme(vowel: String?) {
    _uiState.update { it.copy(activeViseme = vowel ?: "silent") }
    viewportController.setViseme(vowel, 0.92f)
  }

  fun toggleSpeakingLoop() {
    val next = !_uiState.value.isAutoTalkEnabled
    _uiState.update { it.copy(isAutoTalkEnabled = next) }
    if (!next) {
      voiceManager.stopSpeaking()
    }
    viewportController.setSpeaking(next || _uiState.value.isSpeaking || _uiState.value.singingState.isSinging)
  }

  fun updateBodyProportion(
    bust: Float = _uiState.value.settings.bodyProportions.bustSize,
    waist: Float = _uiState.value.settings.bodyProportions.waistSlim,
    hip: Float = _uiState.value.settings.bodyProportions.hipWidth,
    thigh: Float = _uiState.value.settings.bodyProportions.thighFull
  ) {
    val updatedProps = BodyProportions(
      bustSize = bust.coerceIn(0f, 1.5f),
      waistSlim = waist.coerceIn(0f, 1.5f),
      hipWidth = hip.coerceIn(0f, 1.5f),
      thighFull = thigh.coerceIn(0f, 1.5f)
    )
    viewportController.applyBodyProportions(updatedProps)
    updateSettings(_uiState.value.settings.copy(bodyProportions = updatedProps))
  }

  fun resetBodyProportions() {
    viewportController.resetBodyMorphs()
    updateSettings(_uiState.value.settings.copy(bodyProportions = BodyProportions()))
  }

  fun switchBundledModel(fileName: String) {
    val safeName = if (fileName == DataRepository.MOBILE_V2_BUNDLED_MODEL) {
      DataRepository.MOBILE_V2_BUNDLED_MODEL
    } else {
      DataRepository.DEFAULT_BUNDLED_MODEL
    }
    val url = "https://appassets.androidplatform.net/assets/models/$safeName"
    viewportController.loadModelUrl(url, safeName)
    _uiState.update { it.copy(isVrmaDancePlaying = false, isGroupDanceActive = false) }
    updateSettings(_uiState.value.settings.copy(activeModelSource = safeName))
  }

  private fun normalizeToken(raw: String): String {
    return raw.trim().replace(" ", "").replace("-", "").replace("_", "").lowercase()
  }

  fun setWorkPeriod(period: String) {
    val norm = normalizeToken(period)
    val clean = MiyukiBridgeScriptBuilder.VALID_WORK_PERIODS.firstOrNull { normalizeToken(it) == norm } ?: "Auto"
    val updated = _uiState.value.settings.copy(workPeriod = clean)
    _uiState.update { it.copy(settings = updated) }
    viewportController.setWorkPeriod(clean)
    scheduleSaveSettings(updated)
  }

  fun setWeatherPreset(preset: String) {
    val norm = normalizeToken(preset)
    val clean = MiyukiBridgeScriptBuilder.VALID_WEATHER_PRESETS.firstOrNull { normalizeToken(it) == norm } ?: "Clear"
    val updated = _uiState.value.settings.copy(weatherPreset = clean)
    _uiState.update { it.copy(settings = updated) }
    viewportController.setWeatherPreset(clean)
    scheduleSaveSettings(updated)
  }

  fun setActivity(activity: String) {
    val norm = normalizeToken(activity)
    val clean = MiyukiBridgeScriptBuilder.VALID_ACTIVITIES.firstOrNull { normalizeToken(it) == norm } ?: "SeatedIdle"
    hasExplicitActivity = true
    _uiState.update { it.copy(activeActivity = clean) }
    viewportController.setActivity(clean)
  }

  fun setAvatarRenderStyle(style: String) {
    val clean = MiyukiBridgeScriptBuilder.normalizeRenderStyle(style)
    val updated = _uiState.value.settings.copy(avatarRenderStyle = clean)
    _uiState.update { it.copy(settings = updated) }
    viewportController.setRenderStyle(clean)
    scheduleSaveSettings(updated)
  }

  fun setRoomStage(stage: String) {
    val clean = MiyukiBridgeScriptBuilder.normalizeRoomStage(stage)
    val updated = _uiState.value.settings.copy(backdropPreset = clean)
    _uiState.update { it.copy(settings = updated) }
    viewportController.setRoomStage(clean)
    scheduleSaveSettings(updated)
    syncWidgetSummaryCache()
  }

  fun setRoomRealismBlend(blend01: Float) {
    val safeBlend = if (blend01.isFinite()) blend01.coerceIn(0f, 1f) else 0f
    val updated = _uiState.value.settings.copy(roomRealismBlend = safeBlend)
    _uiState.update { it.copy(settings = updated) }
    viewportController.setRoomRealismBlend(safeBlend)
    scheduleSaveSettings(updated)
  }

  fun loadCustomModelFromUri(uri: Uri) {
    viewModelScope.launch {
      _uiState.update { it.copy(statusBannerMessage = "Importing 3D model from storage...") }
      val imported = repository.importCustomModelUri(uri)
      if (imported != null) {
        val (webUrl, displayName) = imported
        viewportController.loadModelUrl(webUrl, displayName)
        _uiState.update { it.copy(isVrmaDancePlaying = false, isGroupDanceActive = false) }
        updateSettings(_uiState.value.settings.copy(activeModelSource = displayName))
      } else {
        _uiState.update { it.copy(statusBannerMessage = "Could not read selected .vrm / .glb file.") }
      }
    }
  }

  private fun scheduleSaveSettings(newSettings: CompanionSettings) {
    hasUserMutatedSettings = true
    saveSettingsJob?.cancel()
    saveSettingsJob = viewModelScope.launch(ioDispatcher) {
      delay(200L)
      repository.saveSettings(newSettings)
    }
  }

  fun updateSettings(newSettings: CompanionSettings) {
    val prev = _uiState.value.settings
    _uiState.update { it.copy(settings = newSettings) }
    scheduleSaveSettings(newSettings)
    if (newSettings.outlineEnabled != prev.outlineEnabled) {
      viewportController.setOutline(newSettings.outlineEnabled)
    }
    if (newSettings.backgroundTheme != prev.backgroundTheme) {
      viewportController.setTheme(newSettings.backgroundTheme)
    }
    if (newSettings.environmentPreset != prev.environmentPreset) {
      viewportController.setEnvironmentPreset(newSettings.environmentPreset)
    }
    if (newSettings.workPeriod != prev.workPeriod) {
      viewportController.setWorkPeriod(newSettings.workPeriod)
    }
    if (newSettings.weatherPreset != prev.weatherPreset) {
      viewportController.setWeatherPreset(newSettings.weatherPreset)
    }
    if (newSettings.interactionLiveliness != prev.interactionLiveliness) {
      viewportController.setLiveliness(newSettings.interactionLiveliness)
    }
    if (newSettings.avatarRenderStyle != prev.avatarRenderStyle) {
      viewportController.setRenderStyle(newSettings.avatarRenderStyle)
    }
    if (newSettings.characterName != prev.characterName || newSettings.backdropPreset != prev.backdropPreset) {
      syncWidgetSummaryCache()
    }
  }

  fun onMicPermissionDenied() {
    _uiState.update {
      it.copy(
        statusBannerMessage = "Microphone permission is required for voice chat. Enable it in App Settings."
      )
    }
  }

  fun onAppBackgrounded() {
    stopSinging()
    stopDancePractice()
    snapshotTimeoutJob?.cancel()
    snapshotTimeoutJob = null
    if (_uiState.value.isCapturingSnapshot) {
      pendingPhotoTitle = ""
      pendingPhotoCaption = ""
      _uiState.update { it.copy(isCapturingSnapshot = false) }
    }
    if (_uiState.value.isGroupDanceActive) {
      stopGroupDance()
    }
    if (_uiState.value.isAutoTalkEnabled) {
      toggleSpeakingLoop()
    }
    voiceManager.stopVoiceListening()
    voiceManager.stopSpeaking()
    if (_uiState.value.isCameraActive) {
      setCameraActive(false)
    }
  }

  fun stopGeneration() {
    singingController.stopSinging()
    voiceManager.stopSpeaking()
    generationJob?.cancel()
  }

  fun addPinnedMemory(fact: String) {
    viewModelScope.launch {
      val updated = repository.addPinnedMemory(fact)
      val blocks = withContext(Dispatchers.IO) { repository.loadMemoryBlocks() }
      _uiState.update { it.copy(pinnedMemories = updated, memoryBlocks = blocks) }
    }
  }

  fun removePinnedMemory(fact: String) {
    viewModelScope.launch {
      val updated = repository.removePinnedMemory(fact)
      val blocks = withContext(Dispatchers.IO) { repository.loadMemoryBlocks() }
      _uiState.update { it.copy(pinnedMemories = updated, memoryBlocks = blocks) }
    }
  }

  fun extractMemoryFromChatWithNano() {
    if (memoryExtractionJob?.isActive == true) return
    memoryExtractionJob = viewModelScope.launch {
      val fact = geminiNanoEngine.extractMemoryFact(_uiState.value.messages)
      if (!fact.isNullOrBlank()) {
        val updated = repository.addPinnedMemory(fact)
        val blocks = withContext(Dispatchers.IO) { repository.loadMemoryBlocks() }
        _uiState.update {
          it.copy(
            pinnedMemories = updated,
            memoryBlocks = blocks,
            statusBannerMessage = "Pinned new memory: $fact"
          )
        }
      } else {
        _uiState.update {
          it.copy(
            statusBannerMessage = "Send a message first so Miyuki can extract a memory fact."
          )
        }
      }
    }
  }

  fun clearChatHistory() {
    viewModelScope.launch {
      voiceManager.stopSpeaking()
      generationJob?.cancel()
      val fresh = repository.clearChatHistory()
      _uiState.update { it.copy(messages = fresh) }
    }
  }

  fun setChatExpanded(expanded: Boolean) {
    _uiState.update { it.copy(isChatExpanded = expanded) }
  }

  fun togglePureAvatarMode() {
    _uiState.update { it.copy(isPureAvatarMode = !it.isPureAvatarMode) }
  }

  fun setStudioSheetOpen(open: Boolean, tabIndex: Int = _uiState.value.selectedStudioTab) {
    _uiState.update { it.copy(isStudioSheetOpen = open, selectedStudioTab = tabIndex) }
  }

  fun dismissStatusBanner() {
    _uiState.update { it.copy(statusBannerMessage = null) }
  }

  // ---------------------------------------------------------------------------
  // Round 2.4-B Soundscape Mixer Controls
  // ---------------------------------------------------------------------------

  fun toggleSoundscapePlayPause() {
    hasUserToggledSoundscape = true
    soundscapeEngine.togglePlayPause()
    _uiState.update { it.copy(soundscapeState = soundscapeEngine.uiState.value) }
    syncWidgetSummaryCache()
  }

  fun selectSoundscapeTrack(trackId: String) {
    hasUserToggledSoundscape = true
    soundscapeEngine.selectTrack(trackId, autoPlay = true)
    _uiState.update { it.copy(soundscapeState = soundscapeEngine.uiState.value) }
    syncWidgetSummaryCache()
  }

  fun setSoundscapeMasterVolume(volume: Float) {
    soundscapeEngine.setMasterVolume(volume)
  }

  fun setSoundscapeAmbientVolumes(
    rain: Float = _uiState.value.soundscapeState.settings.rainVolume,
    snowWind: Float = _uiState.value.soundscapeState.settings.snowWindVolume,
    windChimes: Float = _uiState.value.soundscapeState.settings.windChimesVolume,
    nightAmbience: Float = _uiState.value.soundscapeState.settings.nightAmbienceVolume
  ) {
    soundscapeEngine.setAmbientVolumes(
      rain = rain,
      snowWind = snowWind,
      windChimes = windChimes,
      nightAmbience = nightAmbience
    )
  }

  // ---------------------------------------------------------------------------
  // Round 2.4-B Bilingual Story & 3-Day Arc Controls
  // ---------------------------------------------------------------------------

  fun startStoryEpisode(episodeId: String) {
    val presentation = storyEngine.startEpisode(episodeId) ?: return
    applyStoryPresentation(presentation)
  }

  fun startTimeOfDayStory() {
    val presentation = storyEngine.startTimeOfDayEpisode() ?: return
    applyStoryPresentation(presentation)
  }

  fun startOrResumeResearchArc() {
    val presentation = storyEngine.startOrResumeStoryArc() ?: return
    applyStoryPresentation(presentation)
  }

  fun selectStoryChoice(choiceIndex: Int) {
    val state = _uiState.value
    val outcome = storyEngine.selectChoice(
      choiceIndex = choiceIndex,
      settings = state.settings,
      memoryBlocks = state.memoryBlocks,
      pinnedMemories = state.pinnedMemories,
      dailyFocusHistory = state.dailyFocusHistory
    ) ?: return

    setEmotion(outcome.reactionEmotion)
    setGesture(outcome.reactionGesture, durationSec = 2.6f)
    outcome.reactionCameraPreset?.let { setCameraPreset(it) }
    outcome.reactionActivity?.let { setActivity(it) }

    outcome.presentation?.let { applyStoryPresentation(it) }
    outcome.continuation?.let { cont ->
      sendMessage(cont.enrichedPrompt)
    }
  }

  fun dismissStory() {
    storyEngine.dismissStory()
  }

  private fun applyStoryPresentation(presentation: StoryBeatPresentation) {
    setEmotion(presentation.emotion)
    setGesture(presentation.gesture, durationSec = 3.0f)
    presentation.cameraPreset?.let { setCameraPreset(it) }
    presentation.activity?.let { setActivity(it) }

    val settings = _uiState.value.settings
    if (settings.ttsEnabled && presentation.englishLine.isNotBlank()) {
      singingController.stopSinging()
      val rate = if (presentation.isAsmrWhisper) (settings.speechRate * 0.90f).coerceIn(0.6f, 1.4f) else settings.speechRate
      val pitch = if (presentation.isAsmrWhisper) (settings.speechPitch * 0.96f).coerceIn(0.6f, 1.4f) else settings.speechPitch
      voiceManager.speak(presentation.englishLine, rate = rate, pitch = pitch)
    }
  }

  // ---------------------------------------------------------------------------
  // Round 2.4-B Encrypted LAN QR Sync Controls
  // ---------------------------------------------------------------------------

  fun updateLanSyncUriDraft(uri: String) {
    _uiState.update { it.copy(lanSyncUriDraft = uri) }
  }

  fun performLanSync(rawUri: String = _uiState.value.lanSyncUriDraft) {
    if (_uiState.value.isLanSyncing) return
    val trimmed = rawUri.trim()
    if (trimmed.isEmpty()) {
      _uiState.update { it.copy(lanSyncStatusText = "Enter or paste a miyuki-sync://v2 URI first.") }
      return
    }

    lanSyncJob?.cancel()
    lanSyncJob = viewModelScope.launch {
      _uiState.update {
        it.copy(
          isLanSyncing = true,
          lanSyncStatusText = "Connecting & authenticating via AES-256-CBC + HMAC-SHA256..."
        )
      }

      val result = withContext(Dispatchers.IO) {
        val localBundle = repository.exportSyncBundle()
        lanSyncClient.syncWithDesktop(trimmed, localBundle).map { syncRes ->
          val finalBundle = repository.applyMergedSyncBundleWithLocalCatchup(
            merged = syncRes.mergedBundle,
            exportedLocalBundle = localBundle
          )
          val finalReport = syncRes.report.copy(
            memoriesCount = finalBundle.memoryBlocks.size,
            chatMessagesCount = finalBundle.chatHistory.size,
            focusDaysCount = finalBundle.resolveDailyFocusHistory().size,
            ragDocumentsCount = finalBundle.ragDocuments.size,
            photoDiaryCount = finalBundle.photoDiaryEntries.size,
            creatorPacksCount = finalBundle.creatorPacks.size
          )
          LanSyncResult(mergedBundle = finalBundle, report = finalReport)
        }
      }

      result.onSuccess { syncRes ->
        val merged = syncRes.mergedBundle
        val summary = syncRes.report.toSummaryString()
        storyEngine.replaceStoredArcs(merged.storyArcs)
        val syncedRoster = merged.characterRoster ?: repository.loadRosterStore()
        val syncedRag = withContext(Dispatchers.IO) { repository.loadRagKnowledgeStore() }
        val syncedPhotoDiary = withContext(Dispatchers.IO) { repository.loadPhotoDiaryStore() }
        val syncedModPacks = withContext(Dispatchers.IO) { repository.loadModPackStore() }
        _uiState.update {
          it.copy(
            isLanSyncing = false,
            settings = merged.settings,
            messages = merged.chatHistory,
            pinnedMemories = merged.pinnedMemories,
            memoryBlocks = merged.memoryBlocks,
            dailyFocusHistory = merged.resolveDailyFocusHistory(),
            storyState = storyEngine.uiState.value,
            characterRoster = syncedRoster,
            ragDocuments = syncedRag.documents,
            ragRemoteSummaries = syncedRag.syncedRemoteSummaries,
            ragTotalChunkCount = syncedRag.documents.sumOf { doc -> doc.chunks.size },
            ragChatContextEnabled = syncedRag.ragChatContextEnabled,
            ragQuizCorrectCount = syncedRag.quizCorrectCount,
            ragQuizTotalCount = syncedRag.quizTotalCount,
            photoDiaryEntries = syncedPhotoDiary.entries,
            photoDiaryRemoteSummaries = syncedPhotoDiary.syncedRemoteSummaries,
            installedModPacks = syncedModPacks.packs,
            syncedRemoteModPacks = syncedModPacks.syncedRemotePacks,
            lanSyncStatusText = "Sync complete! $summary",
            lanSyncLastSummary = summary,
            statusBannerMessage = "LAN Sync complete: $summary"
          )
        }
        syncWidgetSummaryCache()
        viewportController.applyBodyProportions(merged.settings.bodyProportions)
        viewportController.setOutline(merged.settings.outlineEnabled)
        viewportController.setWorkPeriod(merged.settings.workPeriod)
        viewportController.setWeatherPreset(merged.settings.weatherPreset)
        viewportController.setLiveliness(merged.settings.interactionLiveliness)
        viewportController.setRenderStyle(merged.settings.avatarRenderStyle)
        viewportController.setRoomStage(merged.settings.backdropPreset)
        viewportController.setRoomRealismBlend(merged.settings.roomRealismBlend)
      }.onFailure { err ->
        _uiState.update {
          it.copy(
            isLanSyncing = false,
            lanSyncStatusText = "Sync failed: ${err.message ?: "Unknown error"}",
            statusBannerMessage = "LAN Sync failed: ${err.message ?: "Connection error"}"
          )
        }
      }
    }
  }

  fun importVrmaDanceFromUri(uri: Uri) {
    viewModelScope.launch {
      val imported = repository.importVrmaDance(uri)
      if (imported == null) {
        _uiState.update {
          it.copy(statusBannerMessage = "Invalid .vrma file (missing VRMC_vrm_animation or >32MB).")
        }
        return@launch
      }
      val (dance, _) = imported
      val list = repository.loadImportedVrmaDances()
      _uiState.update {
        it.copy(
          importedVrmaDances = list,
          statusBannerMessage = "Imported dance '${dance.displayName}'"
        )
      }
      playVrmaDance(dance)
    }
  }

  fun playVrmaDance(dance: ImportedVrmaDance) {
    val url = repository.buildCustomDanceUrl(dance.fileName)
    val speed = _uiState.value.vrmaDanceSpeed.coerceIn(0.25f, 2.0f)
    viewportController.setVrmaDanceSpeed(speed)
    viewportController.loadVrmaDance(url, dance.displayName, loop = true)
    _uiState.update {
      it.copy(
        activeVrmaDanceId = dance.id,
        activeVrmaDanceName = dance.displayName,
        isVrmaDancePlaying = true
      )
    }
  }

  fun stopVrmaDance() {
    viewportController.stopVrmaDance()
    _uiState.update {
      it.copy(isVrmaDancePlaying = false)
    }
  }

  fun setVrmaDanceSpeed(speed: Float) {
    val clamped = if (speed.isFinite()) speed.coerceIn(0.25f, 2.0f) else 1.0f
    viewportController.setVrmaDanceSpeed(clamped)
    _uiState.update {
      it.copy(vrmaDanceSpeed = clamped)
    }
  }

  fun deleteVrmaDance(dance: ImportedVrmaDance) {
    if (_uiState.value.activeVrmaDanceId == dance.id && _uiState.value.isVrmaDancePlaying) {
      stopVrmaDance()
    }
    repository.deleteImportedVrmaDance(dance.id)
    val updated = repository.loadImportedVrmaDances()
    _uiState.update {
      it.copy(
        importedVrmaDances = updated,
        activeVrmaDanceId = if (it.activeVrmaDanceId == dance.id) null else it.activeVrmaDanceId,
        activeVrmaDanceName = if (it.activeVrmaDanceId == dance.id) null else it.activeVrmaDanceName
      )
    }
  }

  fun selectRosterCharacter(characterId: String) {
    hasUserMutatedRoster = true
    val updated = repository.selectActiveRosterCharacter(characterId)
    _uiState.update { it.copy(characterRoster = updated) }
    syncActiveCharacterToViewport(updated)
  }

  fun cloneMixedRosterCharacter(sourceId: String? = null) {
    hasUserMutatedRoster = true
    val beforeSize = _uiState.value.characterRoster.characters.size
    val updated = repository.cloneMixedRosterCharacter(sourceId)
    _uiState.update {
      it.copy(
        characterRoster = updated,
        statusBannerMessage = if (updated.characters.size > beforeSize) {
          "Added mixed-style companion (${updated.characters.size}/${RosterStore.MAX_ROSTER_ANDROID_UI})"
        } else {
          "Mobile Roster Vault cap (${RosterStore.MAX_ROSTER_ANDROID_UI}) reached."
        }
      )
    }
  }

  fun cycleRosterCharacterStyle(characterId: String) {
    hasUserMutatedRoster = true
    val updated = repository.cycleRosterCharacterStyle(characterId)
    _uiState.update { it.copy(characterRoster = updated) }
    val entry = updated.characters.firstOrNull { it.characterId == characterId } ?: return
    if (characterId == updated.activeCharacterId) {
      setAvatarRenderStyle(entry.renderStyleMode)
    }
  }

  fun deleteRosterCharacter(characterId: String) {
    hasUserMutatedRoster = true
    val prevActive = _uiState.value.characterRoster.activeCharacterId
    val updated = repository.deleteRosterCharacter(characterId)
    _uiState.update { it.copy(characterRoster = updated) }
    if (!updated.activeCharacterId.equals(prevActive, ignoreCase = true)) {
      syncActiveCharacterToViewport(updated)
    }
  }

  private fun syncActiveCharacterToViewport(roster: CharacterRosterStore) {
    val selected = roster.characters.firstOrNull { it.characterId == roster.activeCharacterId } ?: return
    val leaf = selected.vrmPath.trim().substringAfterLast('/').substringAfterLast('\\')
    val bundledSource = when {
      leaf.equals(DataRepository.DEFAULT_BUNDLED_MODEL, ignoreCase = true) -> DataRepository.DEFAULT_BUNDLED_MODEL
      leaf.equals(DataRepository.MOBILE_V2_BUNDLED_MODEL, ignoreCase = true) -> DataRepository.MOBILE_V2_BUNDLED_MODEL
      else -> null
    }
    if (bundledSource != null && bundledSource != _uiState.value.settings.activeModelSource) {
      switchBundledModel(bundledSource)
    }
    val targetStyle = MiyukiBridgeScriptBuilder.normalizeRenderStyle(selected.renderStyleMode)
    if (targetStyle != _uiState.value.settings.avatarRenderStyle) {
      setAvatarRenderStyle(targetStyle)
    }
  }

  fun toggleRosterSquadMember(characterId: String) {
    hasUserMutatedRoster = true
    val updated = repository.toggleRosterSquadMember(characterId)
    _uiState.update { it.copy(characterRoster = updated) }
  }

  fun setGroupSquadCount(count: Int) {
    hasUserMutatedRoster = true
    val safeCount = count.coerceIn(2, RosterStore.MAX_MOBILE_LAUNCH_SQUAD)
    val updated = repository.updateGroupDanceConfig { it.copy(squadCount = safeCount) }
    _uiState.update { it.copy(characterRoster = updated) }
    if (_uiState.value.isGroupDanceActive) {
      startGroupDance()
    }
  }

  fun setGroupFormation(formation: String) {
    hasUserMutatedRoster = true
    val clean = MiyukiBridgeScriptBuilder.normalizeGroupFormation(formation)
    val updated = repository.updateGroupDanceConfig { it.copy(formation = clean) }
    _uiState.update { it.copy(characterRoster = updated) }
    viewportController.setGroupFormation(clean)
  }

  fun setGroupSyncPattern(
    pattern: String,
    canonBeatLag: Float = _uiState.value.characterRoster.groupConfig.canonBeatLag
  ) {
    hasUserMutatedRoster = true
    val cleanPattern = MiyukiBridgeScriptBuilder.normalizeGroupSyncPattern(pattern)
    val safeLag = if (canonBeatLag.isFinite()) canonBeatLag.coerceIn(0f, 2.0f) else 0.5f
    val updated = repository.updateGroupDanceConfig {
      it.copy(syncPattern = cleanPattern, canonBeatLag = safeLag)
    }
    _uiState.update { it.copy(characterRoster = updated) }
    viewportController.setGroupSyncPattern(cleanPattern, safeLag)
  }

  fun setGroupCanonBeatLag(lag: Float) {
    setGroupSyncPattern(_uiState.value.characterRoster.groupConfig.syncPattern, lag)
  }

  fun startGroupDance() {
    val roster = _uiState.value.characterRoster
    val cfg = roster.groupConfig
    val targetCount = cfg.squadCount.coerceIn(2, RosterStore.MAX_MOBILE_LAUNCH_SQUAD)
    val byId = roster.characters.associateBy { it.characterId }
    val ordered = ArrayList<CharacterRosterEntry>(targetCount)
    for (id in cfg.rosterMemberIds) {
      val m = byId[id]
      if (m != null && ordered.none { it.characterId == m.characterId }) {
        ordered.add(m)
      }
      if (ordered.size >= targetCount) break
    }
    for (m in roster.characters) {
      if (ordered.size >= targetCount) break
      if (ordered.none { it.characterId == m.characterId }) ordered.add(m)
    }
    while (ordered.size < targetCount) {
      val idx = ordered.size + 1
      ordered.add(
        CharacterRosterEntry(
          characterId = "backup_$idx",
          displayName = "Dancer #$idx",
          vrmPath = DataRepository.MOBILE_V2_BUNDLED_MODEL,
          renderStyleMode = "SemiRealisticPBR",
          heightScale = 1.0f
        )
      )
    }
    val payloadArray = JsonArray(
      ordered.map { m ->
        buildJsonObject {
          put("characterId", m.characterId)
          put("displayName", m.displayName)
          put("vrmUrl", RosterStore.resolveWebViewVrmUrl(m.vrmPath))
          put("renderStyleMode", m.renderStyleMode)
          put("heightScale", m.heightScale)
        }
      }
    )
    val formation = MiyukiBridgeScriptBuilder.normalizeGroupFormation(cfg.formation)
    val syncPattern = MiyukiBridgeScriptBuilder.normalizeGroupSyncPattern(cfg.syncPattern)
    val safeLag = if (cfg.canonBeatLag.isFinite()) cfg.canonBeatLag.coerceIn(0f, 2.0f) else 0.5f
    viewportController.setGroupFormation(formation)
    viewportController.setGroupSyncPattern(syncPattern, safeLag)
    viewportController.setGroupDanceSquad(payloadArray.toString())
    _uiState.update {
      it.copy(
        isGroupDanceActive = true,
        statusBannerMessage = "Group Dance started (${ordered.size} dancers • $formation • $syncPattern)"
      )
    }
  }

  fun stopGroupDance() {
    viewportController.stopGroupDance()
    _uiState.update { it.copy(isGroupDanceActive = false) }
  }

  // ---------------------------------------------------------------------------
  // Release 3.0-B Offline RAG Study & Zero-Disk Vision Q&A
  // ---------------------------------------------------------------------------

  private fun applyRagStore(store: RagKnowledgeStore, statusBanner: String? = null) {
    _uiState.update {
      it.copy(
        ragDocuments = store.documents,
        ragRemoteSummaries = store.syncedRemoteSummaries,
        ragTotalChunkCount = store.documents.sumOf { doc -> doc.chunks.size },
        ragChatContextEnabled = store.ragChatContextEnabled,
        ragQuizCorrectCount = store.quizCorrectCount,
        ragQuizTotalCount = store.quizTotalCount,
        statusBannerMessage = statusBanner ?: it.statusBannerMessage
      )
    }
  }

  fun importStudyDocument(uri: Uri) {
    viewModelScope.launch {
      _uiState.update { it.copy(isRagBusy = true) }
      val res = ragStudyEngine.ingestDocumentUri(getApplication(), uri)
      val store = withContext(Dispatchers.IO) { ragStudyEngine.loadStore() }
      _uiState.update { it.copy(isRagBusy = false) }
      res.onSuccess { doc ->
        applyRagStore(store, "Indexed '${doc.fileName}' (${doc.chunkCount} chunks)")
      }.onFailure { err ->
        _uiState.update { it.copy(statusBannerMessage = "Study import failed: ${err.message ?: "Unsupported file"}") }
      }
    }
  }

  fun removeStudyDocument(docId: String) {
    viewModelScope.launch {
      val removed = withContext(Dispatchers.IO) { ragStudyEngine.removeDocument(docId) }
      val store = withContext(Dispatchers.IO) { ragStudyEngine.loadStore() }
      applyRagStore(store, if (removed) "Removed study document from vault." else null)
      if (removed && _uiState.value.activeQuizCard?.docId == docId) {
        _uiState.update { it.copy(activeQuizCard = null, isQuizAnswerRevealed = false) }
      }
    }
  }

  fun toggleRagChatContext(enabled: Boolean) {
    viewModelScope.launch {
      val store = withContext(Dispatchers.IO) { ragStudyEngine.setRagChatContextEnabled(enabled) }
      applyRagStore(store, if (enabled) "Study Vault context enabled in Chat." else "Study Vault chat context paused.")
    }
  }

  fun askRagQuestion(question: String) {
    val trimmed = question.trim()
    if (trimmed.isEmpty()) return
    viewModelScope.launch {
      _uiState.update { it.copy(isRagBusy = true) }
      val (contextLines, hits) = withContext(Dispatchers.IO) { ragStudyEngine.buildQuestionContext(trimmed) }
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
        groundedReply ?: withContext(Dispatchers.IO) { ragStudyEngine.formatOfflineExtractiveAnswer(trimmed) }
      }
      _uiState.update { it.copy(isRagBusy = false, ragAnswerPreview = answer) }
    }
  }

  fun summarizeRagDocument(docId: String) {
    viewModelScope.launch {
      _uiState.update { it.copy(isRagBusy = true) }
      val ctx = withContext(Dispatchers.IO) { ragStudyEngine.buildDocumentSummaryContext(docId) }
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
        nanoReply ?: withContext(Dispatchers.IO) { ragStudyEngine.formatOfflineDocumentSummary(docId) }
      }
      _uiState.update { it.copy(isRagBusy = false, ragAnswerPreview = summary) }
    }
  }

  fun generateRagQuiz(docId: String? = null) {
    viewModelScope.launch {
      val card = withContext(Dispatchers.IO) { ragStudyEngine.generateQuizCard(docId) }
      if (card == null) {
        _uiState.update { it.copy(statusBannerMessage = "Import a study document first to generate a quiz card.") }
      } else {
        _uiState.update { it.copy(activeQuizCard = card, isQuizAnswerRevealed = false) }
      }
    }
  }

  fun revealRagQuizAnswer() {
    _uiState.update { it.copy(isQuizAnswerRevealed = true) }
  }

  fun recordRagQuizAttempt(correct: Boolean) {
    viewModelScope.launch {
      val store = withContext(Dispatchers.IO) { ragStudyEngine.markQuizResult(correct) }
      val nextCard = withContext(Dispatchers.IO) { ragStudyEngine.generateQuizCard(_uiState.value.activeQuizCard?.docId) }
      applyRagStore(store)
      _uiState.update { it.copy(activeQuizCard = nextCard, isQuizAnswerRevealed = false) }
    }
  }

  fun attachStudyImage(uri: Uri) {
    viewModelScope.launch {
      val ctx = getApplication<Application>()
      val label = withContext(Dispatchers.IO) {
        var name = "Selected image"
        runCatching {
          ctx.contentResolver.query(uri, null, null, null, null)?.use { cursor ->
            val idx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
            if (idx >= 0 && cursor.moveToFirst()) {
              val n = cursor.getString(idx)
              if (!n.isNullOrBlank()) name = n
            }
          }
        }
        name
      }
      val decoded = withContext(Dispatchers.IO) {
        StudyImageDecoder.decodeSampledBitmapFromUri(ctx.contentResolver, uri)
      }
      decoded.onSuccess { bitmap ->
        _uiState.update {
          it.copy(
            attachedStudyImageBitmap = bitmap,
            attachedStudyImageLabel = "$label (${bitmap.width}×${bitmap.height}, RAM-only)",
            statusBannerMessage = "Attached '$label' in RAM (zero disk writes)."
          )
        }
      }.onFailure { err ->
        _uiState.update {
          it.copy(statusBannerMessage = "Could not decode image: ${err.message ?: "Unsupported format"}")
        }
      }
    }
  }

  fun clearAttachedStudyImage() {
    _uiState.update {
      it.copy(attachedStudyImageBitmap = null, attachedStudyImageLabel = null)
    }
  }

  // ---------------------------------------------------------------------------
  // Release 3.0-C Dance-With-Me Practice, Pose-Freeze & Encrypted Photo Diary
  // ---------------------------------------------------------------------------

  fun setDanceMirror(mirrored: Boolean) {
    _uiState.update { it.copy(isDanceMirrored = mirrored) }
    viewportController.setDanceMirror(mirrored)
  }

  fun setPracticeTempo(tempo: Float) {
    val clamped = if (tempo.isFinite()) tempo.coerceIn(0.25f, 2.0f) else 1.0f
    setVrmaDanceSpeed(clamped)
  }

  fun startDancePractice(countInStepMs: Long = 500L) {
    dancePracticeJob?.cancel()
    val state = _uiState.value
    if (state.isGroupDanceActive) {
      stopGroupDance()
    }
    if (state.isPoseFrozen) {
      setPoseFrozen(false)
    }
    viewportController.setDanceMirror(state.isDanceMirrored)
    viewportController.setVrmaDanceSpeed(state.vrmaDanceSpeed)
    dancePracticeJob = viewModelScope.launch {
      val beats = listOf("4", "3", "2", "1")
      for (beat in beats) {
        _uiState.update { it.copy(danceCountInLabel = beat, isDancePracticeActive = false) }
        delay(countInStepMs.coerceAtLeast(1L))
      }
      _uiState.update { it.copy(danceCountInLabel = "GO!", isDancePracticeActive = true) }
      val current = _uiState.value
      val selectedDance = current.importedVrmaDances.firstOrNull { it.id == current.activeVrmaDanceId }
      if (selectedDance != null) {
        playVrmaDance(selectedDance)
      } else {
        viewportController.setSoloPracticeDance(true)
      }
      delay((countInStepMs * 0.8f).toLong().coerceAtLeast(1L))
      _uiState.update { it.copy(danceCountInLabel = null) }
    }
  }

  fun stopDancePractice() {
    dancePracticeJob?.cancel()
    dancePracticeJob = null
    viewportController.setSoloPracticeDance(false)
    if (_uiState.value.isVrmaDancePlaying) {
      stopVrmaDance()
    }
    _uiState.update {
      it.copy(
        isDancePracticeActive = false,
        danceCountInLabel = null
      )
    }
  }

  fun setPoseFrozen(frozen: Boolean) {
    _uiState.update { it.copy(isPoseFrozen = frozen) }
    viewportController.setPoseFrozen(frozen)
  }

  fun snapPhotoDiaryEntry(
    customTitle: String = "",
    customCaption: String = "",
    timeoutMs: Long = 6000L
  ) {
    if (_uiState.value.isCapturingSnapshot) return
    pendingPhotoTitle = customTitle.trim()
    pendingPhotoCaption = customCaption.trim()
    _uiState.update { it.copy(isCapturingSnapshot = true) }
    snapshotTimeoutJob?.cancel()
    snapshotTimeoutJob = viewModelScope.launch {
      delay(timeoutMs.coerceAtLeast(100L))
      if (_uiState.value.isCapturingSnapshot) {
        pendingPhotoTitle = ""
        pendingPhotoCaption = ""
        _uiState.update {
          it.copy(
            isCapturingSnapshot = false,
            statusBannerMessage = "3D Snapshot timed out (WebView busy)."
          )
        }
      }
    }
    viewportController.captureSnapshot(720, 0.86f)
  }

  internal fun onSnapshotPayloadReceived(payload: SnapshotCapturedPayload) {
    // Reject unsolicited snapshots from JS when no user-initiated capture is pending.
    if (!_uiState.value.isCapturingSnapshot) {
      return
    }
    snapshotTimeoutJob?.cancel()
    snapshotTimeoutJob = null
    if (payload.dataUrl.length > MiyukiBridgeScriptBuilder.MAX_BRIDGE_SNAPSHOT_CHARS) {
      pendingPhotoTitle = ""
      pendingPhotoCaption = ""
      _uiState.update {
        it.copy(
          isCapturingSnapshot = false,
          statusBannerMessage = "3D Snapshot exceeded safety size limit."
        )
      }
      return
    }
    val rawDataUrl = payload.dataUrl.trim()
    val base64Part = rawDataUrl.substringAfter("base64,", "")
    if (base64Part.isBlank()) {
      pendingPhotoTitle = ""
      pendingPhotoCaption = ""
      _uiState.update {
        it.copy(
          isCapturingSnapshot = false,
          statusBannerMessage = "3D Snapshot could not be captured yet (renderer busy)."
        )
      }
      return
    }

    val stateSnapshot = _uiState.value
    val title = pendingPhotoTitle.ifBlank { "${payload.stage} Moment" }
    val caption = pendingPhotoCaption
    pendingPhotoTitle = ""
    pendingPhotoCaption = ""
    val nowMs = System.currentTimeMillis()
    val entry = PhotoDiaryEntrySummary(
      entryId = "",
      title = title,
      caption = caption,
      mood = payload.emotion.ifBlank { stateSnapshot.activeEmotion },
      stagePreset = payload.stage.ifBlank { stateSnapshot.settings.backdropPreset },
      weather = stateSnapshot.settings.weatherPreset,
      characterNames = stateSnapshot.characterRoster.characters
        .firstOrNull { it.characterId == stateSnapshot.characterRoster.activeCharacterId }
        ?.displayName ?: stateSnapshot.settings.characterName,
      contentHash = "",
      capturedAtMs = nowMs,
      sourceDevice = "Android"
    )

    viewModelScope.launch {
      val jpegBytes = withContext(ioDispatcher) {
        runCatching {
          java.util.Base64.getDecoder().decode(base64Part.replace("\n", "").replace("\r", ""))
        }.getOrNull()
      }
      if (jpegBytes == null || jpegBytes.isEmpty()) {
        _uiState.update {
          it.copy(
            isCapturingSnapshot = false,
            statusBannerMessage = "3D Snapshot image payload was invalid."
          )
        }
        return@launch
      }
      val saveRes = withContext(ioDispatcher) {
        repository.savePhotoDiaryEntry(entry, jpegBytes)
      }
      val store = withContext(ioDispatcher) { repository.loadPhotoDiaryStore() }
      saveRes.onSuccess { saved ->
        _uiState.update {
          it.copy(
            isCapturingSnapshot = false,
            photoDiaryEntries = store.entries,
            photoDiaryRemoteSummaries = store.syncedRemoteSummaries,
            statusBannerMessage = "Saved encrypted Photo Card '${saved.title}'"
          )
        }
      }.onFailure { err ->
        _uiState.update {
          it.copy(
            isCapturingSnapshot = false,
            statusBannerMessage = "Photo Diary encryption failed: ${err.message ?: "unknown error"}"
          )
        }
      }
    }
  }

  fun deletePhotoDiaryEntry(entryId: String) {
    viewModelScope.launch {
      val store = withContext(Dispatchers.IO) { repository.deletePhotoDiaryEntry(entryId) }
      _uiState.update {
        it.copy(
          photoDiaryEntries = store.entries,
          photoDiaryRemoteSummaries = store.syncedRemoteSummaries,
          statusBannerMessage = "Removed Photo Card from Diary."
        )
      }
    }
  }

  fun loadPhotoDiaryBitmapBytes(entryId: String): ByteArray? = repository.loadPhotoDiaryImageBytes(entryId)

  // ---------------------------------------------------------------------------
  // Release 3.0-D: Gaussian Splat Rooms, AR Light, Singing, Creator Mod Packs & AppWidget
  // ---------------------------------------------------------------------------

  fun onArLightEstimateChanged(luxNormalized: Float, r: Float, g: Float, b: Float) {
    if (_uiState.value.settings.environmentPreset != "AR Desk Mode") return
    viewportController.setArLightEstimate(luxNormalized, r, g, b)
  }

  fun importGaussianSplatFromUri(uri: Uri) {
    viewModelScope.launch {
      _uiState.update { it.copy(statusBannerMessage = "Importing 3D Gaussian Splat room...") }
      val result = withContext(Dispatchers.IO) { repository.importCustomSplatUri(uri) }
      result.onSuccess { (url, displayName) ->
        setRoomStage("Gaussian Splat Room")
        viewportController.loadGaussianSplat(url)
        _uiState.update {
          it.copy(
            activeSplatName = displayName,
            statusBannerMessage = "Loaded Gaussian Splat Room: $displayName"
          )
        }
      }.onFailure { err ->
        _uiState.update {
          it.copy(statusBannerMessage = "Splat import failed: ${err.message ?: "Unsupported file"}")
        }
      }
    }
  }

  fun startSinging(songId: String = SingingPcmSynthesizer.SONG_CRYSTAL_IDOL) {
    voiceManager.stopSpeaking()
    val song = SingingPcmSynthesizer.findSong(songId)
    setEmotion("happy")
    singingController.startSinging(song.songId)
    _uiState.update {
      it.copy(statusBannerMessage = "Singing: ${song.title}")
    }
  }

  fun stopSinging() {
    singingController.stopSinging()
  }

  fun importCreatorPackFromUri(uri: Uri) {
    viewModelScope.launch {
      _uiState.update { it.copy(statusBannerMessage = "Validating & installing Creator Mod Pack...") }
      val res = withContext(Dispatchers.IO) { repository.importCreatorPackUri(uri) }
      val store = withContext(Dispatchers.IO) { repository.loadModPackStore() }
      res.onSuccess { pack ->
        _uiState.update {
          it.copy(
            installedModPacks = store.packs,
            syncedRemoteModPacks = store.syncedRemotePacks,
            activeSplatName = store.activeSplatFileName.ifBlank { it.activeSplatName },
            statusBannerMessage = "Installed Mod Pack '${pack.name}' (${pack.kind})"
          )
        }
        applyCreatorPack(pack)
      }.onFailure { err ->
        _uiState.update {
          it.copy(statusBannerMessage = "Mod Pack rejected: ${err.message ?: "Invalid archive"}")
        }
      }
    }
  }

  fun selectVoicePack(voicePresetId: String) {
    viewModelScope.launch {
      val (updated, manifest) = withContext(Dispatchers.IO) {
        val store = repository.setActiveVoicePack(voicePresetId)
        store to resolveVoiceManifestLockedIo(store.activeVoicePackId, store.packs)
      }
      applyVoicePackToManager(updated.activeVoicePackId, manifest)
      _uiState.update {
        it.copy(
          activeVoicePackId = updated.activeVoicePackId,
          statusBannerMessage = "Active voice pack: ${updated.activeVoicePackId}"
        )
      }
    }
  }

  fun applyCreatorPack(pack: ModPackSummary) {
    viewModelScope.launch {
      val (splatFileName, splatUrl) = withContext(Dispatchers.IO) {
        val fileName = repository.resolveCreatorPackSplatFileName(pack.packId)
        val url = repository.resolveCreatorPackSplatUrl(pack.packId)
        fileName to url
      }
      if (pack.voicePresetId.isNotBlank()) {
        val (updated, manifest) = withContext(Dispatchers.IO) {
          val store = repository.setActiveVoicePack(pack.voicePresetId)
          store to resolveVoiceManifestLockedIo(store.activeVoicePackId, store.packs)
        }
        applyVoicePackToManager(updated.activeVoicePackId, manifest)
        _uiState.update { it.copy(activeVoicePackId = updated.activeVoicePackId) }
      }
      if (splatUrl != null && splatFileName != null) {
        withContext(Dispatchers.IO) { repository.setActiveSplatFileName(splatFileName) }
        setRoomStage("Gaussian Splat Room")
        viewportController.loadGaussianSplat(splatUrl)
        _uiState.update { it.copy(activeSplatName = pack.name) }
      }
      _uiState.update {
        it.copy(statusBannerMessage = "Applied Creator Pack '${pack.name}'")
      }
    }
  }

  fun removeCreatorPack(packId: String) {
    viewModelScope.launch {
      val (prevActiveSplat, updated, manifest) = withContext(Dispatchers.IO) {
        val beforeSplat = repository.loadModPackStore().activeSplatFileName
        val store = repository.removeCreatorPack(packId)
        val voiceManifest = resolveVoiceManifestLockedIo(store.activeVoicePackId, store.packs)
        Triple(beforeSplat, store, voiceManifest)
      }
      applyVoicePackToManager(updated.activeVoicePackId, manifest)
      if (prevActiveSplat.isNotBlank() && updated.activeSplatFileName.isBlank()) {
        viewportController.clearGaussianSplat()
      }
      _uiState.update {
        it.copy(
          installedModPacks = updated.packs,
          syncedRemoteModPacks = updated.syncedRemotePacks,
          activeVoicePackId = updated.activeVoicePackId,
          activeSplatName = updated.activeSplatFileName.ifBlank { null },
          statusBannerMessage = "Removed Creator Pack '$packId'"
        )
      }
    }
  }

  private fun resolveVoiceManifestLockedIo(
    voicePresetId: String,
    installedPacks: List<ModPackSummary>
  ): com.joyfulpascal.companion.data.ModPackManifest? {
    if (VoiceAndLipSyncManager.resolveBuiltInVoicePack(voicePresetId) != null) return null
    val ownerPack = installedPacks.firstOrNull { it.voicePresetId.equals(voicePresetId, ignoreCase = true) }
    return ownerPack?.let { repository.resolveCreatorPackManifest(it.packId) }
  }

  private fun applyVoicePackToManager(
    voicePresetId: String,
    manifest: com.joyfulpascal.companion.data.ModPackManifest?
  ) {
    val builtIn = VoiceAndLipSyncManager.resolveBuiltInVoicePack(voicePresetId)
    if (builtIn != null) {
      voiceManager.applyVoicePack(
        packId = builtIn.packId,
        locale = builtIn.locale,
        rateScale = builtIn.rateScale,
        pitchScale = builtIn.pitchScale,
        preferredVoiceName = builtIn.preferredVoiceName
      )
      return
    }
    val locale = if (manifest?.voiceLanguage.equals("ja", ignoreCase = true)) Locale.JAPAN else Locale.US
    voiceManager.applyVoicePack(
      packId = voicePresetId,
      locale = locale,
      rateScale = manifest?.rateScale ?: 1.0f,
      pitchScale = manifest?.pitchScale ?: 1.0f,
      preferredVoiceName = manifest?.preferredVoiceName.orEmpty()
    )
  }

  fun handleWidgetAction(rawToken: String?) {
    val action = MiyukiQuickWidgetProvider.sanitizeWidgetAction(rawToken) ?: return
    when (action) {
      MiyukiQuickWidgetProvider.ACTION_CHAT -> {
        _uiState.update {
          it.copy(
            isStudioSheetOpen = false,
            isPureAvatarMode = false,
            isChatExpanded = true
          )
        }
      }
      MiyukiQuickWidgetProvider.ACTION_VOICE -> {
        _uiState.update { it.copy(isStudioSheetOpen = false) }
        if (!_uiState.value.isListeningVoice) {
          toggleVoiceListening()
        }
      }
      MiyukiQuickWidgetProvider.ACTION_SOUNDSCAPE -> {
        toggleSoundscapePlayPause()
      }
      MiyukiQuickWidgetProvider.ACTION_PHOTO_DIARY -> {
        setStudioSheetOpen(true, tabIndex = 7)
      }
    }
  }

  private fun syncWidgetSummaryCache() {
    val state = _uiState.value
    val latestFocus = state.dailyFocusHistory.lastOrNull()?.focusMinutes ?: 0
    val summary = WidgetCompanionSummary(
      companionName = state.settings.characterName,
      mood = state.activeEmotion,
      stage = state.settings.backdropPreset,
      focusMinutes = latestFocus,
      soundscapePlaying = state.soundscapeState.settings.isPlaying
    )
    val appCtx = getApplication<Application>().applicationContext
    WidgetSummaryCache.saveSummary(appCtx, summary)
    WidgetSummaryCache.requestWidgetRefresh(appCtx)
  }

  override fun onCleared() {
    super.onCleared()
    generationJob?.cancel()
    lanSyncJob?.cancel()
    dancePracticeJob?.cancel()
    snapshotTimeoutJob?.cancel()
    singingController.shutdown()
    soundscapeEngine.shutdown()
    voiceManager.shutdown()
    geminiNanoEngine.close()
    viewportController.onVrmaDanceStateChangedListener = null
    viewportController.onVrmaDanceErrorListener = null
    viewportController.onGroupDanceClearedListener = null
    viewportController.onSnapshotCapturedListener = null
    viewportController.onViewportPausedListener = null
    viewportController.detachWebView()
  }
}
