package com.joyfulpascal.companion.ui.main

import android.app.Application
import android.graphics.Bitmap
import android.net.Uri
import android.provider.OpenableColumns
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.joyfulpascal.companion.ai.AndroidAssistantActionExecutor
import com.joyfulpascal.companion.ai.AssistantActionExecutor
import com.joyfulpascal.companion.ai.AssistantActionProposal
import com.joyfulpascal.companion.ai.CircadianRoutineSlot
import com.joyfulpascal.companion.ai.CompanionBondAndRoutineEngine
import com.joyfulpascal.companion.ai.CompanionReminder
import com.joyfulpascal.companion.ai.CozyActivitiesSessionController
import com.joyfulpascal.companion.ai.FsrsRating
import com.joyfulpascal.companion.ai.GeminiNanoEngine
import com.joyfulpascal.companion.ai.LocalRagStudyEngine
import com.joyfulpascal.companion.ai.MiyukiStoryEngine
import com.joyfulpascal.companion.ai.QuickNoteItem
import com.joyfulpascal.companion.ai.StoryBeatPresentation
import com.joyfulpascal.companion.ai.StoryUiState
import com.joyfulpascal.companion.ai.StreamingSentenceExtractor
import com.joyfulpascal.companion.ai.StudyImageDecoder
import com.joyfulpascal.companion.data.BodyProportions
import com.joyfulpascal.companion.data.CharacterRosterEntry
import com.joyfulpascal.companion.data.CharacterRosterStore
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.CompanionBondState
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
import com.joyfulpascal.companion.sensors.PixelHapticsFeedback
import com.joyfulpascal.companion.sync.LanSyncClient
import com.joyfulpascal.companion.sync.LanSyncResult
import com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder
import com.joyfulpascal.companion.ui.components.SnapshotCapturedPayload
import com.joyfulpascal.companion.ui.components.ThermalPerformanceMonitor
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
  val selectedStudioTab: Int = 2,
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
  val ragDueCardCount: Int = 0,
  val ragLastFsrsFeedback: String? = null,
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
  val syncedRemoteModPacks: List<ModPackSummary> = emptyList(),
  val performanceTier: String = "nominal",
  val pendingAssistantAction: AssistantActionProposal? = null,
  val assistantReminders: List<CompanionReminder> = emptyList(),
  val assistantQuickNotes: List<QuickNoteItem> = emptyList(),
  val chatHistoryState: ChatHistoryUiState = ChatHistoryUiState(),
  val bondState: CompanionBondState = CompanionBondState.createDefault(),
  val activeRoutineSlot: CircadianRoutineSlot = CompanionBondAndRoutineEngine.resolveSlot()
)

class MainScreenViewModel(
  application: Application,
  private val repository: DataRepository = DataRepository(application.applicationContext),
  private val geminiNanoEngine: GeminiNanoEngine = GeminiNanoEngine(),
  private val lanSyncClient: LanSyncClient = LanSyncClient(),
  val viewportController: VrmViewportController = VrmViewportController(),
  private val ragStudyEngine: LocalRagStudyEngine = LocalRagStudyEngine(repository),
  private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
  private val assistantActionExecutor: AssistantActionExecutor = AndroidAssistantActionExecutor(application.applicationContext, repository)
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
  private var lastTouchReactionMs: Long = 0L
  private var hasExplicitActivity: Boolean = false
  @Volatile private var hasUserToggledSoundscape: Boolean = false
  @Volatile private var hasUserMutatedSettings: Boolean = false
  @Volatile private var hasUserMutatedRoster: Boolean = false

  private val soundscapeEngine = MiyukiSoundscapeEngine(
    scope = viewModelScope,
    onSettingsPersist = { soundSettings ->
      saveSoundscapeJob?.cancel()
      saveSoundscapeJob = viewModelScope.launch(ioDispatcher) {
        delay(200L)
        repository.saveSoundscapeSettings(soundSettings)
      }
    }
  )

  private val storyEngine = MiyukiStoryEngine(
    onArcProgressPersist = { arcs ->
      viewModelScope.launch(ioDispatcher) {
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
      soundscapeEngine.setTtsDucking(speaking)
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
    },
    onSpeechArticulationFrame = { frame -> viewportController.setSpeechArticulationFrame((frame ?: com.joyfulpascal.companion.voice.SpeechArticulationFrame.ZERO).toCompactJson()) }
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
    onDuckSoundscape = { _ ->
      // Singing layers directly over the ambient soundscape without triggering TTS ducking.
    },
    onSpeechArticulationFrame = { frame -> viewportController.setSpeechArticulationFrame((frame ?: com.joyfulpascal.companion.voice.SpeechArticulationFrame.ZERO).toCompactJson()) }
  )

  private val studyCoachDelegate = StudyCoachDelegate(
    application = application,
    scope = viewModelScope,
    ioDispatcher = ioDispatcher,
    uiState = _uiState,
    ragStudyEngine = ragStudyEngine,
    geminiNanoEngine = geminiNanoEngine
  )

  private val rosterAndDanceDelegate = RosterAndDanceDelegate(
    scope = viewModelScope,
    ioDispatcher = ioDispatcher,
    repository = repository,
    viewportController = viewportController,
    uiState = _uiState,
    markRosterMutated = { hasUserMutatedRoster = true },
    onSwitchBundledModel = ::switchBundledModel,
    onSetAvatarRenderStyle = ::setAvatarRenderStyle,
    onSetVrmaDanceSpeed = ::setVrmaDanceSpeed,
    onPlayVrmaDance = ::playVrmaDance,
    onStopVrmaDance = ::stopVrmaDance
  )

  private val creativeAndPackDelegate = CreativeAndPackDelegate(
    scope = viewModelScope,
    ioDispatcher = ioDispatcher,
    repository = repository,
    viewportController = viewportController,
    voiceManager = voiceManager,
    singingController = singingController,
    uiState = _uiState,
    onSetRoomStage = ::setRoomStage,
    onSetEmotion = ::setEmotion
  )

  private val thermalMonitor = ThermalPerformanceMonitor(
    context = application.applicationContext,
    scope = viewModelScope,
    onTierChanged = { tier ->
      _uiState.update { it.copy(performanceTier = tier.wireToken) }
      viewportController.setPerformanceTier(tier.wireToken)
      interactivePlay.onThermalTierChanged(tier.wireToken)
    }
  )

  private val personalAssistantDelegate = PersonalAssistantDelegate(
    scope = viewModelScope, ioDispatcher = ioDispatcher, repository = repository,
    executor = assistantActionExecutor, viewportController = viewportController, uiState = _uiState
  )
  private fun isDanceHigherPriority(): Boolean { val s = _uiState.value; return s.isGroupDanceActive || s.isVrmaDancePlaying || s.isDancePracticeActive }
  private fun isHigherPriorityThanActivities(): Boolean { val s = _uiState.value; return isDanceHigherPriority() || s.storyState.isActive || s.activeActivity == "AsmrHeadRest" }
  private val bondDelegate = CompanionBondDelegate(viewModelScope, ioDispatcher, repository, voiceManager, _uiState)
  val interactivePlay = InteractivePlayDelegate(
    scope = viewModelScope, ioDispatcher = ioDispatcher, repository = repository,
    viewportController = viewportController, haptics = PixelHapticsFeedback(application.applicationContext),
    onApplyCompanionReaction = { em, g, dur, b -> setEmotion(em); if (g.isNotEmpty()) setGesture(g, dur); if (b != null) _uiState.update { it.copy(statusBannerMessage = b) } },
    onRecordBondInteraction = { kind, xp -> bondDelegate.recordInteraction(kind, xpOverride = xp) },
    onExitArDeskForGestureMirror = { if (_uiState.value.settings.environmentPreset == "AR Desk Mode") setEnvironmentPreset("Studio Dark") },
    onStatusBanner = { msg -> _uiState.update { it.copy(statusBannerMessage = msg) } },
    isBlockedByHigherPriority = { isHigherPriorityThanActivities() || cozyActivities.state.value.let { (it.rps.isActive && !it.rps.isComplete) || (it.trivia.isActive && !it.trivia.isComplete) } }
  )
  val photoWall = LivingPhotoWallDelegate(
    scope = viewModelScope, ioDispatcher = ioDispatcher, repository = repository, viewportController = viewportController,
    geminiNanoEngine = geminiNanoEngine, voiceManager = voiceManager, uiState = _uiState,
    onApplyCompanionReaction = { em, g, dur, b -> setEmotion(em); if (g.isNotEmpty()) setGesture(g, dur); if (b != null) _uiState.update { it.copy(statusBannerMessage = b) } },
    onRecordBondInteraction = { kind, xp -> bondDelegate.recordInteraction(kind, xpOverride = xp) },
    onStatusBanner = { msg -> _uiState.update { it.copy(statusBannerMessage = msg) } },
    onBeforeSpeak = { singingController.stopSinging() }
  )
  val wardrobe = WardrobeStudioDelegate(
    scope = viewModelScope, ioDispatcher = ioDispatcher, repository = repository, viewportController = viewportController,
    onStatusBanner = { msg -> _uiState.update { it.copy(statusBannerMessage = msg) } }
  )
  val debate = SocraticDebateDelegate(
    scope = viewModelScope, ioDispatcher = ioDispatcher, repository = repository, ragStudyEngine = ragStudyEngine,
    geminiNanoEngine = geminiNanoEngine, viewportController = viewportController, voiceManager = voiceManager, uiState = _uiState,
    isBlockedByHigherPriority = { isHigherPriorityThanActivities() },
    onApplyCompanionReaction = { em, g, dur, b -> setEmotion(em); if (g.isNotEmpty()) setGesture(g, dur); if (b != null) _uiState.update { it.copy(statusBannerMessage = b) } },
    onRecordBondInteraction = { kind, xp -> bondDelegate.recordInteraction(kind, xpOverride = xp) },
    onRagStoreUpdated = { store -> studyCoachDelegate.applyRagStore(store) },
    onStatusBanner = { msg -> _uiState.update { it.copy(statusBannerMessage = msg) } },
    onBeforeSpeak = { singingController.stopSinging() },
    onYieldSiblingActivities = { generationJob?.cancel(); singingController.stopSinging(); interactivePlay.clearTransientPlayForHigherPriority(); cozyActivities.cancelActiveActivities() }
  )

  init {
    geminiNanoEngine.onInferenceActiveChanged = { active -> thermalMonitor.setGeminiNanoStreaming(active) }
    thermalMonitor.start()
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
    viewportController.onSnapshotCapturedListener = { payload -> onSnapshotPayloadReceived(payload) }
    viewportController.onViewportPausedListener = { stopDancePractice(); interactivePlay.onHostPaused(); debate.yieldForHigherPriority("Debate paused.") }
    viewportController.onArWalkStateChangedListener = { st, x, z -> interactivePlay.onArWalkStateChanged(st, x, z) }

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

      val historyPage = repository.loadChatHistoryPage(limit = 60)
      val history = historyPage.messages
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
      val savedAssistantVault = repository.loadAssistantVaultStore()
      val (savedBondState, initialSlot) = bondDelegate.hydrateFromDisk(repository.loadCompanionBondState())
      interactivePlay.hydrateSettings(repository.loadMobilePlaySettings())
      val activeSplatUrl = repository.resolveActiveSplatUrl()

      if (!hasUserToggledSoundscape) {
        soundscapeEngine.updateSettings(savedSoundscape, persist = false)
      }
      storyEngine.replaceStoredArcs(savedArcs)
      val initialVoiceManifest = creativeAndPackDelegate.resolveVoiceManifestLockedIo(savedModPacks.activeVoicePackId, savedModPacks.packs)
      withContext(Dispatchers.Main) {
        creativeAndPackDelegate.applyVoicePackToManager(savedModPacks.activeVoicePackId, initialVoiceManifest)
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
          bondState = savedBondState,
          activeRoutineSlot = initialSlot,
          importedVrmaDances = savedDances,
          characterRoster = if (hasUserMutatedRoster) it.characterRoster else savedRoster,
          ragDocuments = savedRag.documents,
          ragRemoteSummaries = savedRag.syncedRemoteSummaries,
          ragTotalChunkCount = savedRag.documents.sumOf { doc -> doc.chunks.size },
          ragChatContextEnabled = savedRag.ragChatContextEnabled,
          ragQuizCorrectCount = savedRag.quizCorrectCount,
          ragQuizTotalCount = savedRag.quizTotalCount,
          ragDueCardCount = ragStudyEngine.countDueCards(savedRag),
          photoDiaryEntries = savedPhotoDiary.entries,
          photoDiaryRemoteSummaries = savedPhotoDiary.syncedRemoteSummaries,
          activeSplatName = savedModPacks.activeSplatFileName.ifBlank { null },
          activeVoicePackId = savedModPacks.activeVoicePackId,
          installedModPacks = savedModPacks.packs,
          syncedRemoteModPacks = savedModPacks.syncedRemotePacks,
          assistantReminders = savedAssistantVault.reminders,
          assistantQuickNotes = savedAssistantVault.quickNotes,
          chatHistoryState = it.chatHistoryState.copy(
            hasMoreOlder = historyPage.hasMoreOlder,
            totalMessageCount = historyPage.totalCount
          )
        )
      }
      syncWidgetSummaryCache()
      photoWall.hydrateFromDisk(blocks)
      wardrobe.hydrateFromDisk()
      debate.hydrateFromDisk()
    }

    viewModelScope.launch { soundscapeEngine.uiState.collect { sState -> _uiState.update { it.copy(soundscapeState = sState) } } }
    viewModelScope.launch { storyEngine.uiState.collect { stState -> _uiState.update { it.copy(storyState = stState) } } }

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
    viewportController.setPerformanceTier(state.performanceTier)
    viewportController.setCameraView(state.activeCameraPreset)
    viewportController.setExpression(state.activeEmotion)
    if (hasExplicitActivity) {
      viewportController.setActivity(state.activeActivity)
    } else {
      viewportController.setGesture(state.activeGesture)
    }
    viewportController.setSpeaking(state.isSpeaking || state.isAutoTalkEnabled || state.singingState.isSinging)
    interactivePlay.reapplyStateToViewport()
    photoWall.reapplyVisualsToViewport()
    wardrobe.reapplyVisualsToViewport()
    debate.reapplyVisualsToViewport()
    viewModelScope.launch(ioDispatcher) {
      val splatUrl = repository.resolveActiveSplatUrl()
      if (splatUrl != null) {
        withContext(Dispatchers.Main) {
          viewportController.loadGaussianSplat(splatUrl)
        }
      }
    }
  }

  fun onModelError(errorMsg: String) {
    val isRendererRecovery = errorMsg.contains("recovered after memory pressure", ignoreCase = true)
    if (isRendererRecovery) {
      creativeAndPackDelegate.cancelPendingSnapshot(errorMsg)
      return
    }
    val currentSource = _uiState.value.settings.activeModelSource
    if (currentSource != DataRepository.DEFAULT_BUNDLED_MODEL) {
      switchBundledModel(DataRepository.DEFAULT_BUNDLED_MODEL)
      creativeAndPackDelegate.cancelPendingSnapshot(
        "Model load failed ($errorMsg). Reverted to default Miyuki."
      )
    } else {
      creativeAndPackDelegate.cancelPendingSnapshot("Model load error: $errorMsg")
    }
  }

  fun onAvatarTouched(zone: String) {
    val (touchEmotion, touchGesture, touchPrompt) = interactivePlay.resolveTouchReaction(zone)
    val now = System.currentTimeMillis()
    val withinCooldown = (now - lastTouchReactionMs) < 2200L
    if (withinCooldown && zone != "headpat") return
    setEmotion(touchEmotion)
    if (touchGesture.isNotBlank()) setGesture(touchGesture, durationSec = 2.8f)
    recordBondInteraction(zone)
    if (withinCooldown) return
    lastTouchReactionMs = now
    if (_uiState.value.isGenerating || _uiState.value.isSpeaking) return
    sendMessage(touchPrompt, isTouchAction = true)
  }

  fun updateDraftInput(text: String) {
    _uiState.update { it.copy(draftInput = text) }
  }

  internal fun resolveSendPrompt(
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

  fun sendMessage(rawInput: String = _uiState.value.draftInput, isTouchAction: Boolean = false) {
    val hasAttachedPhoto = !isTouchAction && _uiState.value.attachedStudyImageBitmap != null
    val trimmed = resolveSendPrompt(rawInput, hasAttachedPhoto, isTouchAction)
    if (trimmed.isEmpty()) return

    singingController.stopSinging()
    voiceManager.stopSpeaking()
    generationJob?.cancel(); debate.yieldForHigherPriority("Debate paused for chat.")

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
    val companionStateContextLine = bondDelegate.formatLlmContextLine()
    val snapshotImageBitmap = if (!isTouchAction) _uiState.value.attachedStudyImageBitmap else null
    val useRagContext = _uiState.value.ragChatContextEnabled && !isTouchAction
    if (!isTouchAction) bondDelegate.recordInteraction("chat")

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
      var lastRawText = ""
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
          withContext(ioDispatcher) { ragStudyEngine.buildAugmentedPromptContext(trimmed, 3) }
        } else {
          emptyList()
        }

        geminiNanoEngine.generateCompanionReplyStream(
          userPrompt = trimmed,
          recentHistory = snapshotHistory,
          pinnedMemories = snapshotMemories,
          settings = snapshotSettings,
          ragContextChunks = ragContextChunks,
          attachedImageBitmap = snapshotImageBitmap,
          companionStateContextLine = companionStateContextLine
        ).collect { chunk ->
          lastRawText = chunk.accumulatedRawText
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

        if (!isTouchAction) {
          personalAssistantDelegate.onAssistantTurnCompleted(trimmed, lastRawText)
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
    interactivePlay.onArDeskModeChanged(clean == "AR Desk Mode"); debate.onArDeskModeChanged(clean == "AR Desk Mode")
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
    if (clean == "AsmrHeadRest") { interactivePlay.clearTransientPlayForHigherPriority(); cozyActivities.cancelActiveActivities(); debate.yieldForHigherPriority("Socratic debate paused for ASMR rest.") }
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
      interactivePlay.onArDeskModeChanged(newSettings.environmentPreset == "AR Desk Mode"); debate.onArDeskModeChanged(newSettings.environmentPreset == "AR Desk Mode")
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
    stopSinging(); stopDancePractice(); creativeAndPackDelegate.cancelPendingSnapshot(); interactivePlay.onHostPaused(); debate.yieldForHigherPriority("Debate paused in background.")
    if (_uiState.value.isGroupDanceActive) stopGroupDance()
    if (_uiState.value.isAutoTalkEnabled) toggleSpeakingLoop()
    voiceManager.stopVoiceListening(); voiceManager.stopSpeaking()
    if (_uiState.value.isCameraActive) setCameraActive(false)
  }

  fun stopGeneration() {
    singingController.stopSinging()
    voiceManager.stopSpeaking()
    generationJob?.cancel(); debate.yieldForHigherPriority("Debate paused.")
  }

  fun addPinnedMemory(fact: String) {
    viewModelScope.launch {
      val updated = repository.addPinnedMemory(fact)
      val blocks = withContext(ioDispatcher) { repository.loadMemoryBlocks() }
      _uiState.update { it.copy(pinnedMemories = updated, memoryBlocks = blocks) }
      photoWall.processMemories(blocks)
    }
  }

  fun removePinnedMemory(fact: String) {
    viewModelScope.launch {
      val updated = repository.removePinnedMemory(fact)
      val blocks = withContext(ioDispatcher) { repository.loadMemoryBlocks() }
      _uiState.update { it.copy(pinnedMemories = updated, memoryBlocks = blocks) }
      photoWall.reconcileMemories(blocks)
    }
  }

  fun extractMemoryFromChatWithNano() {
    if (memoryExtractionJob?.isActive == true) return
    memoryExtractionJob = viewModelScope.launch {
      val fact = geminiNanoEngine.extractMemoryFact(_uiState.value.messages)
      if (!fact.isNullOrBlank()) {
        val updated = repository.addPinnedMemory(fact)
        val blocks = withContext(ioDispatcher) { repository.loadMemoryBlocks() }
        _uiState.update { it.copy(pinnedMemories = updated, memoryBlocks = blocks, statusBannerMessage = "Pinned new memory: $fact") }
        photoWall.processMemories(blocks)
      } else {
        _uiState.update { it.copy(statusBannerMessage = "Send a message first so Miyuki can extract a memory fact.") }
      }
    }
  }

  fun clearChatHistory() {
    viewModelScope.launch { voiceManager.stopSpeaking(); generationJob?.cancel(); val fresh = repository.clearChatHistory(); _uiState.update { it.copy(messages = fresh) } }
  }

  fun setChatExpanded(expanded: Boolean) = _uiState.update { it.copy(isChatExpanded = expanded) }
  fun togglePureAvatarMode() = _uiState.update { it.copy(isPureAvatarMode = !it.isPureAvatarMode) }
  fun setStudioSheetOpen(open: Boolean, tabIndex: Int = _uiState.value.selectedStudioTab) = _uiState.update { it.copy(isStudioSheetOpen = open, selectedStudioTab = tabIndex) }
  fun dismissStatusBanner() = _uiState.update { it.copy(statusBannerMessage = null) }

  // Round 2.4-B Soundscape Mixer Controls
  fun toggleSoundscapePlayPause() { hasUserToggledSoundscape = true; soundscapeEngine.togglePlayPause(); _uiState.update { it.copy(soundscapeState = soundscapeEngine.uiState.value) }; syncWidgetSummaryCache() }
  fun selectSoundscapeTrack(trackId: String) { hasUserToggledSoundscape = true; soundscapeEngine.selectTrack(trackId, autoPlay = true); _uiState.update { it.copy(soundscapeState = soundscapeEngine.uiState.value) }; syncWidgetSummaryCache() }
  fun setSoundscapeMasterVolume(volume: Float) = soundscapeEngine.setMasterVolume(volume)
  fun setSoundscapeAmbientVolumes(
    rain: Float = _uiState.value.soundscapeState.settings.rainVolume,
    snowWind: Float = _uiState.value.soundscapeState.settings.snowWindVolume,
    windChimes: Float = _uiState.value.soundscapeState.settings.windChimesVolume,
    nightAmbience: Float = _uiState.value.soundscapeState.settings.nightAmbienceVolume
  ) = soundscapeEngine.setAmbientVolumes(rain = rain, snowWind = snowWind, windChimes = windChimes, nightAmbience = nightAmbience)

  // ---------------------------------------------------------------------------
  // Round 2.4-B Bilingual Story & 3-Day Arc Controls
  // ---------------------------------------------------------------------------

  fun startStoryEpisode(episodeId: String) {
    if (isDanceHigherPriority()) return
    if (bondDelegate.checkStoryUnlockedOrNotify(storyEngine, episodeId)) {
      storyEngine.startEpisodeWithBondCheck(episodeId, _uiState.value.bondState)?.let(::applyStoryPresentation)
    }
  }
  fun cycleCompanionRoutineOverride() = bondDelegate.cycleRoutineOverride()
  fun recordBondInteraction(interactionKind: String) = bondDelegate.recordInteraction(interactionKind)

  fun startTimeOfDayStory() {
    if (isDanceHigherPriority()) return
    val presentation = storyEngine.startTimeOfDayEpisode() ?: return
    applyStoryPresentation(presentation)
  }

  fun startOrResumeResearchArc() {
    if (isDanceHigherPriority()) return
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
    interactivePlay.clearTransientPlayForHigherPriority(); cozyActivities.cancelActiveActivities(); debate.yieldForHigherPriority("Debate paused for Story episode.")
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

      val result = withContext(ioDispatcher) {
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
            creatorPacksCount = finalBundle.creatorPacks.size,
            remindersCount = finalBundle.reminders.count { !it.deleted },
            quickNotesCount = finalBundle.quickNotes.count { !it.deleted },
            fsrsCardsCount = finalBundle.fsrsCards.size
          )
          LanSyncResult(mergedBundle = finalBundle, report = finalReport)
        }
      }

      result.onSuccess { syncRes ->
        val merged = syncRes.mergedBundle
        val summary = syncRes.report.toSummaryString()
        storyEngine.replaceStoredArcs(merged.storyArcs)
        val syncedRoster = merged.characterRoster ?: withContext(ioDispatcher) { repository.loadRosterStore() }
        val syncedRag = withContext(ioDispatcher) { repository.loadRagKnowledgeStore() }
        val syncedPhotoDiary = withContext(ioDispatcher) { repository.loadPhotoDiaryStore() }
        val syncedModPacks = withContext(ioDispatcher) { repository.loadModPackStore() }
        val syncedAssistantVault = withContext(ioDispatcher) { repository.loadAssistantVaultStore() }
        val (syncedBondState, syncedRoutineSlot) = withContext(ioDispatcher) { bondDelegate.applySyncedBondState(merged.companionBondState) }
        val syncedChatPage = withContext(ioDispatcher) { repository.loadChatHistoryPage(limit = 60) }
        val displayedMessages = if (syncedChatPage.messages.isNotEmpty()) syncedChatPage.messages else merged.chatHistory
        _uiState.update {
          it.copy(
            isLanSyncing = false,
            settings = merged.settings,
            messages = displayedMessages,
            pinnedMemories = merged.pinnedMemories,
            memoryBlocks = merged.memoryBlocks,
            dailyFocusHistory = merged.resolveDailyFocusHistory(),
            storyState = storyEngine.uiState.value,
            bondState = syncedBondState,
            activeRoutineSlot = syncedRoutineSlot,
            characterRoster = syncedRoster,
            ragDocuments = syncedRag.documents,
            ragRemoteSummaries = syncedRag.syncedRemoteSummaries,
            ragTotalChunkCount = syncedRag.documents.sumOf { doc -> doc.chunks.size },
            ragChatContextEnabled = syncedRag.ragChatContextEnabled,
            ragQuizCorrectCount = syncedRag.quizCorrectCount,
            ragQuizTotalCount = syncedRag.quizTotalCount,
            ragDueCardCount = ragStudyEngine.countDueCards(syncedRag),
            photoDiaryEntries = syncedPhotoDiary.entries,
            photoDiaryRemoteSummaries = syncedPhotoDiary.syncedRemoteSummaries,
            installedModPacks = syncedModPacks.packs,
            syncedRemoteModPacks = syncedModPacks.syncedRemotePacks,
            assistantReminders = syncedAssistantVault.reminders,
            assistantQuickNotes = syncedAssistantVault.quickNotes,
            chatHistoryState = it.chatHistoryState.copy(
              hasMoreOlder = syncedChatPage.hasMoreOlder,
              totalMessageCount = maxOf(syncedChatPage.totalCount, displayedMessages.size)
            ),
            lanSyncStatusText = "Sync complete! $summary",
            lanSyncLastSummary = summary,
            statusBannerMessage = "LAN Sync complete: $summary"
          )
        }
        syncWidgetSummaryCache()
        photoWall.applySyncedState(merged.photoWallState, merged.memoryBlocks)
        viewportController.applyBodyProportions(merged.settings.bodyProportions)
        viewportController.setOutline(merged.settings.outlineEnabled)
        viewportController.setWorkPeriod(merged.settings.workPeriod)
        viewportController.setWeatherPreset(merged.settings.weatherPreset)
        viewportController.setLiveliness(merged.settings.interactionLiveliness)
        viewportController.setRenderStyle(merged.settings.avatarRenderStyle)
        viewportController.setRoomStage(merged.settings.backdropPreset)
        viewportController.setRoomRealismBlend(merged.settings.roomRealismBlend)
        wardrobe.applySyncedState(merged.wardrobeStudioState)
        debate.applySyncedState(merged.socraticDebateState)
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
      val imported = withContext(ioDispatcher) { repository.importVrmaDance(uri) }
      if (imported == null) {
        _uiState.update {
          it.copy(statusBannerMessage = "Invalid .vrma file (missing VRMC_vrm_animation or >32MB).")
        }
        return@launch
      }
      val (dance, _) = imported
      val list = withContext(ioDispatcher) { repository.loadImportedVrmaDances() }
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
    dismissStory(); interactivePlay.clearTransientPlayForHigherPriority(); cozyActivities.cancelActiveActivities(); debate.yieldForHigherPriority("Debate paused for dance.")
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
    _uiState.update {
      it.copy(
        importedVrmaDances = it.importedVrmaDances.filterNot { item -> item.id == dance.id },
        activeVrmaDanceId = if (it.activeVrmaDanceId == dance.id) null else it.activeVrmaDanceId,
        activeVrmaDanceName = if (it.activeVrmaDanceId == dance.id) null else it.activeVrmaDanceName
      )
    }
    viewModelScope.launch(ioDispatcher) {
      repository.deleteImportedVrmaDance(dance.id)
    }
  }

  fun selectRosterCharacter(characterId: String) = rosterAndDanceDelegate.selectRosterCharacter(characterId)
  fun cloneMixedRosterCharacter(sourceId: String? = null) = rosterAndDanceDelegate.cloneMixedRosterCharacter(sourceId)
  fun cycleRosterCharacterStyle(characterId: String) = rosterAndDanceDelegate.cycleRosterCharacterStyle(characterId)
  fun deleteRosterCharacter(characterId: String) = rosterAndDanceDelegate.deleteRosterCharacter(characterId)
  fun toggleRosterSquadMember(characterId: String) = rosterAndDanceDelegate.toggleRosterSquadMember(characterId)
  fun setGroupSquadCount(count: Int) = rosterAndDanceDelegate.setGroupSquadCount(count)
  fun setGroupFormation(formation: String) = rosterAndDanceDelegate.setGroupFormation(formation)
  fun setGroupSyncPattern(
    pattern: String,
    canonBeatLag: Float = _uiState.value.characterRoster.groupConfig.canonBeatLag
  ) = rosterAndDanceDelegate.setGroupSyncPattern(pattern, canonBeatLag)
  fun setGroupCanonBeatLag(lag: Float) = rosterAndDanceDelegate.setGroupCanonBeatLag(lag)
  fun startGroupDance() { dismissStory(); interactivePlay.clearTransientPlayForHigherPriority(); cozyActivities.cancelActiveActivities(); debate.yieldForHigherPriority("Debate paused for group dance."); rosterAndDanceDelegate.startGroupDance() }
  fun stopGroupDance() = rosterAndDanceDelegate.stopGroupDance()

  // Release 3.0-B Offline RAG Study & Zero-Disk Vision Q&A (delegated to StudyCoachDelegate)
  fun importStudyDocument(uri: Uri) = studyCoachDelegate.importStudyDocument(uri)
  fun removeStudyDocument(docId: String) = studyCoachDelegate.removeStudyDocument(docId)
  fun toggleRagChatContext(enabled: Boolean) = studyCoachDelegate.toggleRagChatContext(enabled)
  fun askRagQuestion(question: String) = studyCoachDelegate.askRagQuestion(question)
  fun summarizeRagDocument(docId: String) = studyCoachDelegate.summarizeRagDocument(docId)
  fun generateRagQuiz(docId: String? = null) = studyCoachDelegate.generateRagQuiz(docId)
  fun revealRagQuizAnswer() = studyCoachDelegate.revealRagQuizAnswer()
  fun recordRagQuizAttempt(correct: Boolean) = studyCoachDelegate.recordRagQuizAttempt(correct)
  fun reviewRagQuizCard(rating: FsrsRating) = studyCoachDelegate.reviewRagQuizCard(rating)
  fun attachStudyImage(uri: Uri) = studyCoachDelegate.attachStudyImage(uri)
  fun clearAttachedStudyImage() = studyCoachDelegate.clearAttachedStudyImage()
  val cozyActivities: CozyActivitiesSessionController by lazy {
    CozyActivitiesSessionController(ragStudyEngine, { kind, xp -> bondDelegate.recordInteraction(kind, xpOverride = xp) }, { em, g, b -> setEmotion(em); setGesture(g, 2.8f); if (b != null) _uiState.update { it.copy(statusBannerMessage = b) } }, onBeforeStartActivity = { interactivePlay.clearTransientPlayForHigherPriority(); debate.yieldForHigherPriority("Debate paused for cozy activity.") }, isBlockedByHigherPriority = { isHigherPriorityThanActivities() })
  }

  // Release 3.0-C/D Dance Practice, Photo Diary, 3DGS, Singing & Creator Packs (delegated)
  fun setDanceMirror(mirrored: Boolean) = rosterAndDanceDelegate.setDanceMirror(mirrored)
  fun setPracticeTempo(tempo: Float) = rosterAndDanceDelegate.setPracticeTempo(tempo)
  fun startDancePractice(countInStepMs: Long = 500L) { dismissStory(); interactivePlay.clearTransientPlayForHigherPriority(); cozyActivities.cancelActiveActivities(); debate.yieldForHigherPriority("Debate paused for dance practice."); rosterAndDanceDelegate.startDancePractice(countInStepMs) }
  fun stopDancePractice() = rosterAndDanceDelegate.stopDancePractice()
  fun setPoseFrozen(frozen: Boolean) = rosterAndDanceDelegate.setPoseFrozen(frozen)
  fun snapPhotoDiaryEntry(
    customTitle: String = "",
    customCaption: String = "",
    timeoutMs: Long = 6000L
  ) = creativeAndPackDelegate.snapPhotoDiaryEntry(customTitle, customCaption, timeoutMs)
  internal fun onSnapshotPayloadReceived(payload: SnapshotCapturedPayload) = creativeAndPackDelegate.onSnapshotPayloadReceived(payload)
  fun deletePhotoDiaryEntry(entryId: String) { creativeAndPackDelegate.deletePhotoDiaryEntry(entryId); photoWall.reconcileAfterPhotoDeleted(entryId) }
  fun loadPhotoDiaryBitmapBytes(entryId: String): ByteArray? = creativeAndPackDelegate.loadPhotoDiaryBitmapBytes(entryId)
  fun onArLightEstimateChanged(luxNormalized: Float, r: Float, g: Float, b: Float) = creativeAndPackDelegate.onArLightEstimateChanged(luxNormalized, r, g, b)
  fun importGaussianSplatFromUri(uri: Uri) = creativeAndPackDelegate.importGaussianSplatFromUri(uri)
  fun startSinging(songId: String = SingingPcmSynthesizer.SONG_CRYSTAL_IDOL) = creativeAndPackDelegate.startSinging(songId)
  fun stopSinging() = creativeAndPackDelegate.stopSinging()
  fun importCreatorPackFromUri(uri: Uri) = creativeAndPackDelegate.importCreatorPackFromUri(uri)
  fun selectVoicePack(voicePresetId: String) = creativeAndPackDelegate.selectVoicePack(voicePresetId)
  fun applyCreatorPack(pack: ModPackSummary) = creativeAndPackDelegate.applyCreatorPack(pack)
  fun removeCreatorPack(packId: String) = creativeAndPackDelegate.removeCreatorPack(packId)
  fun confirmPendingAssistantAction() = personalAssistantDelegate.confirmPendingAction()
  fun dismissPendingAssistantAction() = personalAssistantDelegate.dismissPendingAction()
  fun toggleAssistantReminder(reminderId: String) = personalAssistantDelegate.toggleReminder(reminderId)
  fun deleteAssistantReminder(reminderId: String) = personalAssistantDelegate.deleteReminder(reminderId)
  fun toggleAssistantQuickNotePin(noteId: String) = personalAssistantDelegate.toggleQuickNotePin(noteId)
  fun deleteAssistantQuickNote(noteId: String) = personalAssistantDelegate.deleteQuickNote(noteId)
  fun loadOlderChatHistory() = personalAssistantDelegate.loadOlderChatHistory()
  fun setChatSearchActive(active: Boolean) = personalAssistantDelegate.setChatSearchActive(active)
  fun updateChatSearchQuery(query: String) = personalAssistantDelegate.updateChatSearchQuery(query)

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
    generationJob?.cancel(); lanSyncJob?.cancel()
    rosterAndDanceDelegate.cancelJobs(); creativeAndPackDelegate.cancelJobs(); personalAssistantDelegate.cancelJobs(); interactivePlay.shutdown(); photoWall.cancelJobs(); wardrobe.cancelJobs(); debate.cancelJobs()
    singingController.shutdown(); soundscapeEngine.shutdown(); voiceManager.shutdown()
    geminiNanoEngine.onInferenceActiveChanged = null; thermalMonitor.stop(); geminiNanoEngine.close()
    viewportController.onVrmaDanceStateChangedListener = null; viewportController.onVrmaDanceErrorListener = null
    viewportController.onGroupDanceClearedListener = null; viewportController.onSnapshotCapturedListener = null
    viewportController.onViewportPausedListener = null; viewportController.onArWalkStateChangedListener = null; viewportController.onDeskMemorySlotTappedListener = null
    viewportController.detachWebView()
  }
}
