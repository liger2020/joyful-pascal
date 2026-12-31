package com.joyfulpascal.companion.ui.main

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.compose.ui.test.performTextInput
import androidx.compose.ui.test.performTextReplacement
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.joyfulpascal.companion.ai.StoryBeat
import com.joyfulpascal.companion.ai.StoryChoiceOption
import com.joyfulpascal.companion.ai.StoryUiState
import com.joyfulpascal.companion.data.CharacterRosterEntry
import com.joyfulpascal.companion.data.CharacterRosterStore
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.GroupDanceConfig
import com.joyfulpascal.companion.data.ImportedVrmaDance
import com.joyfulpascal.companion.data.MessageRole
import com.joyfulpascal.companion.data.ModPackSummary
import com.joyfulpascal.companion.data.NanoStatus
import com.joyfulpascal.companion.data.PhotoDiaryEntrySummary
import com.joyfulpascal.companion.data.RagChunk
import com.joyfulpascal.companion.data.RagDocumentRecord
import com.joyfulpascal.companion.data.RagDocumentSummary
import com.joyfulpascal.companion.data.RagQuizCard
import com.joyfulpascal.companion.ui.components.DancePracticeOverlay
import com.joyfulpascal.companion.ui.components.GlassmorphicChatOverlay
import com.joyfulpascal.companion.ui.components.PureAvatarSubtitleCard
import com.joyfulpascal.companion.ui.components.StoryCinemaLowerThirdBar
import com.joyfulpascal.companion.ui.components.StudioAvatarTab
import com.joyfulpascal.companion.ui.components.StudioCreatorPacksTab
import com.joyfulpascal.companion.ui.components.StudioLanSyncTab
import com.joyfulpascal.companion.ui.components.StudioNanoTab
import com.joyfulpascal.companion.ui.components.StudioPhotoDiaryTab
import com.joyfulpascal.companion.ui.components.StudioRigTab
import com.joyfulpascal.companion.ui.components.StudioSoundStoryDanceTab
import com.joyfulpascal.companion.ui.components.StudioSquadTab
import com.joyfulpascal.companion.ui.components.StudioStudyCoachTab
import com.joyfulpascal.companion.ui.components.TopHudBar
import com.joyfulpascal.companion.ui.theme.MiyukiCompanionTheme
import com.joyfulpascal.companion.voice.SoundscapeUiState
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class MainScreenComposeTest {

  @get:Rule
  val composeRule = createComposeRule()

  @Test
  fun topHudBar_displaysStatusCameraPresetsAndPrivacyIndicator() {
    var selectedCamera = ""
    var studioOpened = false
    var pureToggled = false

    val state = CompanionUiState(
      nanoStatus = NanoStatus.Available,
      isCameraActive = true,
      activeCameraPreset = "upper"
    )

    composeRule.setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        TopHudBar(
          state = state,
          onRefreshNano = {},
          onSelectCamera = { selectedCamera = it },
          onTogglePureAvatar = { pureToggled = true },
          onOpenStudio = { studioOpened = true }
        )
      }
    }

    composeRule.onNodeWithText("Gemini Nano Ready • AICore NPU").assertIsDisplayed()
    composeRule.onNodeWithContentDescription("AR Camera Active Privacy Indicator").assertIsDisplayed()
    composeRule.onNodeWithText("Face").performClick()
    assertEquals("face", selectedCamera)

    composeRule.onNodeWithContentDescription("Enter Pure Avatar View").performClick()
    assertTrue(pureToggled)

    composeRule.onNodeWithContentDescription("Open 3D Studio & Gemini Nano Settings").performClick()
    assertTrue(studioOpened)
  }

  @Test
  fun chatOverlay_rendersMessagesAndTriggersQuickPromptAndToggle() {
    var prompted = ""
    var toggledExpand = false
    var sent = false

    val state = CompanionUiState(
      draftInput = "Hello",
      isChatExpanded = true,
      messages = listOf(
        ChatMessage(
          id = "m1",
          role = MessageRole.ASSISTANT,
          text = "Ready to study together!",
          emotion = "happy",
          gesture = "Wave",
          timestampMs = 1000L
        )
      )
    )

    composeRule.setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        val listState = rememberLazyListState()
        GlassmorphicChatOverlay(
          state = state,
          listState = listState,
          onToggleExpand = { toggledExpand = true },
          onQuickPrompt = { prompted = it },
          onOpenStudioTab = {},
          onDraftChanged = {},
          onSend = { sent = true },
          onMicClick = {},
          onToggleTts = {}
        )
      }
    }

    composeRule.onNodeWithText("Ready to study together!").assertIsDisplayed()
    composeRule.onNodeWithText("👋 Greet").performClick()
    assertTrue(prompted.contains("Miyuki"))

    composeRule.onNodeWithContentDescription("Collapse Chat History").performClick()
    assertTrue(toggledExpand)

    composeRule.onNodeWithContentDescription("Send message to Gemini Nano").performClick()
    assertTrue(sent)
  }

  @Test
  fun storyCinemaBar_displaysBilingualBeatAsmrBadgeAndChoices() {
    var chosenIdx = -1
    var dismissed = false

    val beat = StoryBeat(
      englishLine = "Rest your eyes for a moment.",
      japaneseLine = "少し目を閉じて休んでください。",
      emotion = "relaxed",
      gesture = "Idle",
      isAsmrWhisper = true,
      choices = listOf(
        StoryChoiceOption(label = "Stay Quietly", nextBeatIndex = -1),
        StoryChoiceOption(label = "Keep Working", nextBeatIndex = -1, continueIntoLlmChat = true)
      )
    )
    val state = CompanionUiState(
      storyState = StoryUiState(
        isActive = true,
        episodeId = "late_night_asmr_rest",
        episodeTitle = "Late Night ASMR Desk",
        beatIndex = 0,
        currentBeat = beat,
        displayEnglishLine = beat.englishLine
      )
    )

    composeRule.setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        StoryCinemaLowerThirdBar(
          state = state,
          onSelectChoice = { chosenIdx = it },
          onDismiss = { dismissed = true }
        )
      }
    }

    composeRule.onNodeWithText("Late Night ASMR Desk").assertIsDisplayed()
    composeRule.onNodeWithText("ASMR").assertIsDisplayed()
    composeRule.onNodeWithText("Rest your eyes for a moment.").assertIsDisplayed()
    composeRule.onNodeWithText("Stay Quietly").performClick()
    assertEquals(0, chosenIdx)

    composeRule.onNodeWithContentDescription("Close Story").performClick()
    assertTrue(dismissed)
  }

  @Test
  fun studioAvatarTab_rendersControlsAndInvokesCallbacks() {
    var switchedModel = ""
    var selectedStyle = ""
    var selectedStage = ""
    var selectedActivity = ""

    val state = CompanionUiState(
      settings = CompanionSettings(
        activeModelSource = "shiba_miyuki.vrm",
        avatarRenderStyle = "Auto",
        backdropPreset = "Cozy Study Desk"
      ),
      activeActivity = "SeatedIdle"
    )

    composeRule.setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        Column(modifier = androidx.compose.ui.Modifier.verticalScroll(rememberScrollState())) {
          StudioAvatarTab(
            state = state,
            onUpdateBody = { _, _, _, _ -> },
            onResetBody = {},
            onSwitchBundledModel = { switchedModel = it },
            onPickCustomModel = {},
            onUpdateSettings = {},
            onSelectEnvironmentPreset = {},
            onSelectWorkPeriod = {},
            onSelectWeatherPreset = {},
            onSelectActivity = { selectedActivity = it },
            onSelectRenderStyle = { selectedStyle = it },
            onSelectRoomStage = { selectedStage = it },
            onRoomRealismBlendChanged = {}
          )
        }
      }
    }

    composeRule.onNodeWithText("Character 2.0 (Mobile <12MB)").performScrollTo().performClick()
    assertEquals("shiba_miyuki_v2_mobile.vrm", switchedModel)

    composeRule.onNodeWithText("Semi-Real PBR").performScrollTo().performClick()
    assertEquals("SemiRealisticPBR", selectedStyle)

    composeRule.onNodeWithText("Modern Loft").performScrollTo().performClick()
    assertEquals("Modern Loft", selectedStage)

    composeRule.onNodeWithText("Night Balcony").performScrollTo().performClick()
    assertEquals("Night Balcony", selectedStage)

    composeRule.onNodeWithText("Gaussian Splat Room").performScrollTo().performClick()
    assertEquals("Gaussian Splat Room", selectedStage)

    composeRule.onNodeWithText("ASMR Head Rest").performScrollTo().performClick()
    assertEquals("AsmrHeadRest", selectedActivity)
  }

  @Test
  fun pureAvatarSubtitleCard_displaysMessageAndHandlesStopMicExitActions() {
    var stopped = false
    var micClicked = false
    var exited = false

    val msg = ChatMessage(
      id = "pure_1",
      role = MessageRole.ASSISTANT,
      text = "I am right here beside you.",
      emotion = "relaxed",
      gesture = "Idle",
      timestampMs = 2000L
    )

    composeRule.setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        PureAvatarSubtitleCard(
          latestAssistantMessage = msg,
          isListening = false,
          isGeneratingOrSpeaking = true,
          onStopGeneration = { stopped = true },
          onMicClick = { micClicked = true },
          onExitPureMode = { exited = true }
        )
      }
    }

    composeRule.onNodeWithText("I am right here beside you.").assertIsDisplayed()
    composeRule.onNodeWithContentDescription("Stop response").performClick()
    assertTrue(stopped)

    composeRule.onNodeWithContentDescription("Start voice listening").performClick()
    assertTrue(micClicked)

    composeRule.onNodeWithContentDescription("Show Full Chat Overlay").performClick()
    assertTrue(exited)
  }

  @Test
  fun studioRigTab_andStudioNanoTab_renderControlsAndInvokeActions() {
    var selectedEmotion = ""
    var selectedGesture = ""
    var triggeredViseme: String? = "unset"
    var autoTalkToggled = false
    var refreshedNano = false
    var extractedNano = false
    var removedMemory = ""
    var addedMemory = ""
    var updatedSettings: CompanionSettings? = null
    var clearedChat = false

    val state = CompanionUiState(
      nanoStatus = NanoStatus.Available,
      pinnedMemories = listOf("User enjoys sencha"),
      settings = CompanionSettings(characterName = "Miyuki", systemPrompt = "Be warm and concise.")
    )

    composeRule.setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        Column(modifier = androidx.compose.ui.Modifier.verticalScroll(rememberScrollState())) {
          StudioRigTab(
            state = state,
            onSelectEmotion = { selectedEmotion = it },
            onSelectGesture = { selectedGesture = it },
            onTriggerViseme = { triggeredViseme = it },
            onToggleAutoTalk = { autoTalkToggled = true }
          )
          StudioNanoTab(
            state = state,
            onRefreshNano = { refreshedNano = true },
            onExtractMemoryNano = { extractedNano = true },
            onRemoveMemory = { removedMemory = it },
            onAddMemory = { addedMemory = it },
            onUpdateSettings = { updatedSettings = it },
            onClearChat = { clearedChat = true }
          )
        }
      }
    }

    composeRule.onNodeWithText("😊 Happy").performScrollTo().performClick()
    assertEquals("happy", selectedEmotion)

    composeRule.onNodeWithText("✌️ Peace Sign (Fingers)").performScrollTo().performClick()
    assertEquals("Peace", selectedGesture)

    composeRule.onNodeWithText("👄 aa").performScrollTo().performClick()
    assertEquals("aa", triggeredViseme)

    composeRule.onNodeWithText("🔇 Reset Mouth").performScrollTo().performClick()
    assertEquals(null, triggeredViseme)

    composeRule.onNodeWithText("👄 Lip-Sync Demo: OFF").performScrollTo().performClick()
    assertTrue(autoTalkToggled)

    composeRule.onNodeWithContentDescription("Refresh AICore status").performScrollTo().performClick()
    assertTrue(refreshedNano)

    composeRule.onNodeWithText("Extract from Chat").performScrollTo().performClick()
    assertTrue(extractedNano)

    composeRule.onNodeWithText("• User enjoys sencha").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithContentDescription("Delete memory fact: User enjoys sencha").performScrollTo().performClick()
    assertEquals("User enjoys sencha", removedMemory)

    composeRule.onNodeWithText("Add a persistent fact for Miyuki...").performScrollTo().performTextInput("Loves Lo-Fi")
    composeRule.onNodeWithContentDescription("Add persistent memory fact").performScrollTo().performClick()
    assertEquals("Loves Lo-Fi", addedMemory)

    composeRule.onNodeWithText("Save Persona & System Prompt").performScrollTo().performClick()
    assertTrue(updatedSettings != null)

    composeRule.onNodeWithText("Clear Conversation History").performScrollTo().performClick()
    composeRule.onNodeWithText("Clear").performClick()
    assertTrue(clearedChat)
  }

  @Test
  fun studioSoundStoryDanceTab_andStudioLanSyncTab_renderAndInvokeCallbacks() {
    var toggledSound = false
    var startedTimeStory = false
    var startedArc = false
    var importedDance = false
    var stoppedDance = false
    var deletedDanceId = ""
    var updatedUri = ""
    var performedSync = false

    val dance = ImportedVrmaDance(
      id = "dance_1",
      displayName = "Idol Spin",
      fileName = "dance_1_idol_spin.vrma",
      fileBytes = 2048L,
      importedAtMs = 1000L
    )
    val state = CompanionUiState(
      soundscapeState = SoundscapeUiState(),
      importedVrmaDances = listOf(dance),
      isVrmaDancePlaying = true,
      activeVrmaDanceId = "dance_1",
      activeVrmaDanceName = "Idol Spin",
      lanSyncUriDraft = "miyuki-sync://v2?host=192.168.1.42&port=54321&sid=abc&key=AAEC&exp=9999999999999",
      lanSyncLastSummary = "Synced: 2 memories, 4 chat msgs, 1 focus days"
    )

    composeRule.setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        Column(modifier = androidx.compose.ui.Modifier.verticalScroll(rememberScrollState())) {
          StudioSoundStoryDanceTab(
            state = state,
            onToggleSoundscapePlay = { toggledSound = true },
            onSelectSoundscapeTrack = {},
            onSoundscapeMasterVolume = {},
            onSoundscapeAmbient = { _, _, _, _ -> },
            onStartStoryEpisode = {},
            onStartTimeOfDayStory = { startedTimeStory = true },
            onStartResearchArc = { startedArc = true },
            onImportVrmaDance = { importedDance = true },
            onPlayVrmaDance = {},
            onStopVrmaDance = { stoppedDance = true },
            onVrmaDanceSpeed = {},
            onDeleteVrmaDance = { deletedDanceId = it.id }
          )
          StudioLanSyncTab(
            state = state,
            onLanSyncUriChanged = { updatedUri = it },
            onPerformLanSync = { performedSync = true }
          )
        }
      }
    }

    composeRule.onNodeWithText("Play").performScrollTo().performClick()
    assertTrue(toggledSound)

    composeRule.onNodeWithText("Time-of-Day Story").performScrollTo().performClick()
    assertTrue(startedTimeStory)

    composeRule.onNodeWithText("3-Day Arc").performScrollTo().performClick()
    assertTrue(startedArc)

    composeRule.onNodeWithText("Import .vrma").performScrollTo().performClick()
    assertTrue(importedDance)

    composeRule.onNodeWithText("Stop Dance").performScrollTo().performClick()
    assertTrue(stoppedDance)

    composeRule.onNodeWithContentDescription("Delete Idol Spin").performScrollTo().performClick()
    assertEquals("dance_1", deletedDanceId)

    composeRule.onNodeWithText("Encrypted LAN Sync (Desktop ↔ Android)").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithText("Last Sync: Synced: 2 memories, 4 chat msgs, 1 focus days").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithText("Sync Now with Desktop").performScrollTo().performClick()
    assertTrue(performedSync)

    composeRule.onNodeWithText("miyuki-sync://v2 Pairing URI").performScrollTo().performTextReplacement("miyuki-sync://v2?host=10.0.0.2")
    assertEquals("miyuki-sync://v2?host=10.0.0.2", updatedUri)
  }

  @Test
  fun studioSquadTab_rendersRosterAndInvokesGroupDanceCallbacks() {
    var selectedCharId = ""
    var cloned = false
    var styledCharId = ""
    var toggledSquadId = ""
    var deletedCharId = ""
    var squadCount = 0
    var formation = ""
    var syncPattern = ""
    var startedGroup = false

    val state = CompanionUiState(
      characterRoster = CharacterRosterStore(
        activeCharacterId = "miyuki_primary",
        characters = listOf(
          CharacterRosterEntry(
            characterId = "miyuki_primary",
            displayName = "Shiba Miyuki",
            vrmPath = "shiba_miyuki.vrm",
            renderStyleMode = "AnimeToon",
            isDefault = true
          ),
          CharacterRosterEntry(
            characterId = "aria_co",
            displayName = "Aria (Co-Host)",
            vrmPath = "shiba_miyuki_v2_mobile.vrm",
            renderStyleMode = "SemiRealisticPBR",
            isDefault = false
          )
        ),
        groupConfig = GroupDanceConfig(
          squadCount = 2,
          formation = "Duo",
          syncPattern = "Unison",
          canonBeatLag = 0.5f,
          rosterMemberIds = listOf("miyuki_primary", "aria_co")
        )
      ),
      isGroupDanceActive = false
    )

    composeRule.setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        Column(modifier = androidx.compose.ui.Modifier.verticalScroll(rememberScrollState())) {
          StudioSquadTab(
            state = state,
            onSelectCharacter = { selectedCharId = it },
            onCloneMixedCharacter = { cloned = true },
            onCycleCharacterStyle = { styledCharId = it },
            onToggleSquadMember = { toggledSquadId = it },
            onDeleteCharacter = { deletedCharId = it },
            onSelectSquadCount = { squadCount = it },
            onSelectFormation = { formation = it },
            onSelectSyncPattern = { syncPattern = it },
            onCanonBeatLagChanged = {},
            onStartGroupDance = { startedGroup = true },
            onStopGroupDance = {}
          )
        }
      }
    }

    composeRule.onNodeWithText("Roster Vault (2/5)").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithContentDescription("Add mixed-style companion clone to Roster Vault").performScrollTo().performClick()
    assertTrue(cloned)

    composeRule.onNodeWithContentDescription("Activate Aria (Co-Host)").performScrollTo().performClick()
    assertEquals("aria_co", selectedCharId)

    composeRule.onNodeWithContentDescription("Cycle render style for Shiba Miyuki").performScrollTo().performClick()
    assertEquals("miyuki_primary", styledCharId)

    composeRule.onNodeWithContentDescription("Toggle Aria (Co-Host) in squad").performScrollTo().performClick()
    assertEquals("aria_co", toggledSquadId)

    composeRule.onNodeWithContentDescription("Delete Aria (Co-Host)").performScrollTo().performClick()
    assertEquals("aria_co", deletedCharId)

    composeRule.onNodeWithText("3 Dancers").performScrollTo().performClick()
    assertEquals(3, squadCount)

    composeRule.onNodeWithContentDescription("Select V-Shape group formation").performScrollTo().performClick()
    assertEquals("VShape", formation)

    composeRule.onNodeWithContentDescription("Select Canon Wave sync pattern").performScrollTo().performClick()
    assertEquals("CanonWave", syncPattern)

    composeRule.onNodeWithText("Start Group Dance").performScrollTo().performClick()
    assertTrue(startedGroup)
  }

  @Test
  fun studioStudyCoachTab_rendersControlsAndInvokesCallbacks() {
    var pickedImage = false
    var clearedImage = false
    var askedImagePrompt = ""
    var importedDoc = false
    var removedDocId = ""
    var toggledContext: Boolean? = null
    var askedQuestion = ""
    var summarizedDocId = ""
    var generatedQuizDocId: String? = "unset"
    var revealedQuiz = false
    var recordedCorrect: Boolean? = null

    val doc = RagDocumentRecord(
      docId = "rag_doc1",
      fileName = "linear_algebra.md",
      contentHash = "abc123",
      sourceKind = "md",
      chunkCount = 2,
      chunks = listOf(
        RagChunk(chunkId = "c0", docId = "rag_doc1", fileName = "linear_algebra.md", sectionHeading = "Intro", chunkIndex = 0, text = "Matrix rank equals pivot count.")
      )
    )
    val remoteSummary = RagDocumentSummary(
      docId = "rag_desk1",
      fileName = "desktop_notes.pdf",
      contentHash = "def456",
      sourceKind = "pdf",
      chunkCount = 7,
      indexedAtMs = 1000L
    )
    val quizCard = RagQuizCard(
      cardId = "q1",
      docId = "rag_doc1",
      fileName = "linear_algebra.md",
      sectionHeading = "Intro",
      question = "Fill in the missing term: Matrix rank equals _____ count.",
      answer = "pivot",
      hint = "Source: [linear_algebra.md §Intro]"
    )
    val state = CompanionUiState(
      attachedStudyImageLabel = "screen_01.png (1024×768, RAM-only)",
      ragDocuments = listOf(doc),
      ragRemoteSummaries = listOf(remoteSummary),
      ragTotalChunkCount = 1,
      ragChatContextEnabled = true,
      ragQuizCorrectCount = 2,
      ragQuizTotalCount = 3,
      ragDueCardCount = 4,
      ragAnswerPreview = "From [linear_algebra.md §Intro]: Matrix rank equals pivot count.",
      activeQuizCard = quizCard,
      isQuizAnswerRevealed = false
    )

    composeRule.setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        Column(modifier = androidx.compose.ui.Modifier.verticalScroll(rememberScrollState())) {
          StudioStudyCoachTab(
            state = state,
            onPickStudyImage = { pickedImage = true },
            onClearStudyImage = { clearedImage = true },
            onAskImageInChat = { askedImagePrompt = it },
            onImportStudyDoc = { importedDoc = true },
            onRemoveStudyDoc = { removedDocId = it },
            onToggleRagChatContext = { toggledContext = it },
            onAskRagQuestion = { askedQuestion = it },
            onSummarizeRagDoc = { summarizedDocId = it },
            onGenerateRagQuiz = { generatedQuizDocId = it },
            onRevealRagQuizAnswer = { revealedQuiz = true },
            onRecordRagQuizAttempt = { recordedCorrect = it }
          )
        }
      }
    }

    composeRule.onNodeWithText("Pick Photo / Screenshot").performScrollTo().performClick()
    assertTrue(pickedImage)

    composeRule.onNodeWithText("Clear Image").performScrollTo().performClick()
    assertTrue(clearedImage)

    composeRule.onNodeWithText("Explain this screen").performScrollTo().performClick()
    assertTrue(askedImagePrompt.contains("Explain"))

    composeRule.onNodeWithText("+ Import Doc").performScrollTo().performClick()
    assertTrue(importedDoc)

    composeRule.onNodeWithText("Docs: 1 • Chunks: 1").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithContentDescription("Use Study Vault context in Chat").performScrollTo().performClick()
    assertEquals(false, toggledContext)

    composeRule.onNodeWithContentDescription("Summarize linear_algebra.md").performScrollTo().performClick()
    assertEquals("rag_doc1", summarizedDocId)

    composeRule.onNodeWithContentDescription("Quiz me on linear_algebra.md").performScrollTo().performClick()
    assertEquals("rag_doc1", generatedQuizDocId)

    composeRule.onNodeWithContentDescription("Delete linear_algebra.md").performScrollTo().performClick()
    assertEquals("rag_doc1", removedDocId)

    composeRule.onNodeWithText("Synced from Desktop (re-import file for offline chunks)").performScrollTo().assertIsDisplayed()

    composeRule.onNodeWithText("Ask a question across your docs...").performScrollTo().performTextInput("What is matrix rank?")
    composeRule.onNodeWithText("Ask Docs").performScrollTo().performClick()
    assertEquals("What is matrix rank?", askedQuestion)

    composeRule.onNodeWithText("Due Today: 4").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithText("Score: 2 / 3").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithText("Reveal").performScrollTo().performClick()
    assertTrue(revealedQuiz)

    composeRule.onNodeWithText("Again").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithText("Hard").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithText("Easy").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithText("Good").performScrollTo().performClick()
    assertEquals(true, recordedCorrect)
  }

  @Test
  fun chatOverlay_rendersSingleRamOnlyAttachmentBannerAndStudyChips() {
    var cleared = false
    var pickedPhoto = false
    var openedStudyTab = -1

    val state = CompanionUiState(
      isChatExpanded = true,
      attachedStudyImageLabel = "screen.png (1024×768, RAM-only)"
    )

    composeRule.setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        val listState = rememberLazyListState()
        GlassmorphicChatOverlay(
          state = state,
          listState = listState,
          onToggleExpand = {},
          onQuickPrompt = {},
          onOpenStudioTab = { openedStudyTab = it },
          onDraftChanged = {},
          onSend = {},
          onMicClick = {},
          onToggleTts = {},
          onPickStudyImage = { pickedPhoto = true },
          onClearStudyImage = { cleared = true }
        )
      }
    }

    composeRule.onNodeWithText("📷 screen.png (1024×768, RAM-only)").assertIsDisplayed()
    composeRule.onNodeWithContentDescription("Clear attached study image").performClick()
    assertTrue(cleared)

    composeRule.onNodeWithText("📚 Study").performScrollTo().performClick()
    assertEquals(6, openedStudyTab)

    composeRule.onNodeWithText("📷 Photo").performScrollTo().performClick()
    assertTrue(pickedPhoto)
  }

  @Test
  fun studioPhotoDiaryTab_rendersAndInvokesCallbacks() {
    var poseFrozenToggled: Boolean? = null
    var snappedTitle = ""
    var snappedCaption = ""
    var deletedEntryId = ""

    val localEntry = PhotoDiaryEntrySummary(
      entryId = "pd_local_1",
      title = "Balcony Tea Break",
      caption = "Warm lantern light",
      mood = "relaxed",
      stagePreset = "Night Balcony",
      capturedAtMs = 1765600000000L,
      sourceDevice = "Android"
    )
    val remoteEntry = PhotoDiaryEntrySummary(
      entryId = "pd_desk_1",
      title = "Desktop Studio Pose",
      caption = "Synced from PC",
      mood = "happy",
      stagePreset = "Cozy Study Desk",
      capturedAtMs = 1765500000000L,
      sourceDevice = "Desktop"
    )
    val state = CompanionUiState(
      isPoseFrozen = false,
      photoDiaryEntries = listOf(localEntry),
      photoDiaryRemoteSummaries = listOf(remoteEntry)
    )

    composeRule.setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        Column(modifier = androidx.compose.ui.Modifier.verticalScroll(rememberScrollState())) {
          StudioPhotoDiaryTab(
            state = state,
            onTogglePoseFreeze = { poseFrozenToggled = it },
            onSnapPhoto = { title, caption ->
              snappedTitle = title
              snappedCaption = caption
            },
            onDeletePhoto = { deletedEntryId = it }
          )
        }
      }
    }

    composeRule.onNodeWithText("Encrypted 3D Photo Diary").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithContentDescription("Toggle Pose Freeze").performScrollTo().performClick()
    assertEquals(true, poseFrozenToggled)

    composeRule.onNodeWithText("Photo Title (optional)").performScrollTo().performTextInput("Starry Pose")
    composeRule.onNodeWithText("Memory Caption (optional)").performScrollTo().performTextInput("Balcony night")
    composeRule.onNodeWithText("Snap 3D Photo").performScrollTo().performClick()
    assertEquals("Starry Pose", snappedTitle)
    assertEquals("Balcony night", snappedCaption)

    composeRule.onNodeWithText("Balcony Tea Break").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithContentDescription("Delete photo Balcony Tea Break").performScrollTo().performClick()
    assertEquals("pd_local_1", deletedEntryId)

    composeRule.onNodeWithText("Synced from Desktop (1)").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithText("Desktop Studio Pose").performScrollTo().assertIsDisplayed()
  }

  @Test
  fun studioPhotoDiaryTab_c4LivingPhotoWall_rendersOfferChipsAndActions() {
    var framedPair: Pair<String, String?>? = null
    var recalledEntryId: String? = "unset"
    var recalledKeepsake = false
    var selectedKeepsake = ""
    var selectedTeacup = ""
    var offerDismissed = false

    val localEntry = PhotoDiaryEntrySummary(
      entryId = "pd_c4_1",
      title = "Graduation Milestone",
      caption = "Celebrated shipping v1!",
      mood = "happy",
      stagePreset = "Cozy Study Desk",
      capturedAtMs = 1765600000000L,
      sourceDevice = "Android"
    )
    val offerBlock = com.joyfulpascal.companion.data.MemoryBlock(
      id = "mem_ms_1",
      category = com.joyfulpascal.companion.data.MemoryCategory.Milestones,
      content = "Graduated with honors",
      confidence = 0.95f,
      createdAtMs = 1765600000000L
    )
    val wallState = PhotoWallUiState(
      state = com.joyfulpascal.companion.data.PhotoWallState(
        framedPhotoEntryId = "pd_c4_1",
        activeKeepsakeSlot = "CrystalSnowflake",
        activeTeacupStyle = "PorcelainSnowflake",
        unlockedKeepsakeIds = com.joyfulpascal.companion.data.PhotoWallState.DEFAULT_UNLOCKED_KEEPSAKES + "MilestoneLantern",
        unlockedTeacupIds = com.joyfulpascal.companion.data.PhotoWallState.DEFAULT_UNLOCKED_TEACUPS + "AuroraGlaze",
        pendingOfferMemoryId = "mem_ms_1",
        recollectionCount = 2
      ),
      pendingOfferMemory = offerBlock,
      lastRecollectionText = "I still smile thinking about Graduation Milestone!"
    )
    val state = CompanionUiState(photoDiaryEntries = listOf(localEntry))

    composeRule.setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        Column(modifier = androidx.compose.ui.Modifier.verticalScroll(rememberScrollState())) {
          StudioPhotoDiaryTab(
            state = state,
            onTogglePoseFreeze = {},
            onSnapPhoto = { _, _ -> },
            onDeletePhoto = {},
            photoWallState = wallState,
            onFramePhoto = { id, memId -> framedPair = id to memId },
            onRecallPhoto = { recalledEntryId = it },
            onRecallKeepsake = { recalledKeepsake = true },
            onSelectKeepsake = { selectedKeepsake = it },
            onSelectTeacupStyle = { selectedTeacup = it },
            onDismissMilestoneOffer = { offerDismissed = true }
          )
        }
      }
    }

    composeRule.onNodeWithText("Milestone Memory Offer").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithText("Graduated with honors").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithText("Frame Latest Photo").performScrollTo().performClick()
    assertEquals("pd_c4_1" to "mem_ms_1", framedPair)

    composeRule.onNodeWithText("Dismiss").performScrollTo().performClick()
    assertTrue(offerDismissed)

    composeRule.onNodeWithText("Milestone Lantern ★").performScrollTo().performClick()
    assertEquals("MilestoneLantern", selectedKeepsake)

    composeRule.onNodeWithText("Aurora Glaze ★").performScrollTo().performClick()
    assertEquals("AuroraGlaze", selectedTeacup)

    composeRule.onNodeWithText("Recall Keepsake").performScrollTo().performClick()
    assertTrue(recalledKeepsake)

    composeRule.onNodeWithContentDescription("Recall photo Graduation Milestone").performScrollTo().performClick()
    assertEquals("pd_c4_1", recalledEntryId)
  }

  @Test
  fun dancePracticeOverlay_rendersCountInAndTempoControls() {
    var selectedTempo = 0f
    var mirrored: Boolean? = null
    var arToggled: Boolean? = null
    var stopped = false

    val state = CompanionUiState(
      isDancePracticeActive = false,
      danceCountInLabel = "3",
      vrmaDanceSpeed = 1.0f,
      isDanceMirrored = false
    )

    composeRule.setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        DancePracticeOverlay(
          state = state,
          isArDeskMode = false,
          onSelectTempo = { selectedTempo = it },
          onToggleMirror = { mirrored = it },
          onToggleArDesk = { arToggled = it },
          onStopPractice = { stopped = true }
        )
      }
    }

    composeRule.onNodeWithText("Dance-With-Me Count-In").assertIsDisplayed()
    composeRule.onNodeWithText("3").assertIsDisplayed()
    composeRule.onNodeWithText("0.5x").performClick()
    assertEquals(0.5f, selectedTempo, 1e-4f)

    composeRule.onNodeWithText("Mirror").performClick()
    assertEquals(true, mirrored)

    composeRule.onNodeWithText("AR Desk").performClick()
    assertEquals(true, arToggled)

    composeRule.onNodeWithText("Stop").performClick()
    assertTrue(stopped)
  }

  @Test
  fun studioCreatorPacksTab_rendersAndInvokesCallbacks() {
    var importedPack = false
    var selectedVoice = ""
    var appliedPackId = ""
    var removedPackId = ""

    val localPack = ModPackSummary(
      packId = "cozy_lantern_v1",
      name = "Cozy Lantern Room",
      author = "JoyfulPascal",
      version = "1.0.0",
      kind = "SplatRoom",
      voicePresetId = "lantern_voice",
      entryCount = 3,
      installedAtMs = 1765600000000L
    )
    val remotePack = ModPackSummary(
      packId = "desk_idol_pack",
      name = "Desktop Idol Voice Pack",
      author = "Miyuki Club",
      version = "1.1.0",
      kind = "VoicePack",
      voicePresetId = "idol_bright",
      entryCount = 2,
      installedAtMs = 1765500000000L
    )
    val state = CompanionUiState(
      activeVoicePackId = "miyuki_graceful",
      installedModPacks = listOf(localPack),
      syncedRemoteModPacks = listOf(remotePack)
    )

    composeRule.setContent {
      MiyukiCompanionTheme(darkTheme = true, dynamicColor = false) {
        Column(modifier = androidx.compose.ui.Modifier.verticalScroll(rememberScrollState())) {
          StudioCreatorPacksTab(
            state = state,
            onImportCreatorPack = { importedPack = true },
            onSelectVoicePack = { selectedVoice = it },
            onApplyCreatorPack = { appliedPackId = it.packId },
            onRemoveCreatorPack = { removedPackId = it }
          )
        }
      }
    }

    composeRule.onNodeWithText("+ Import Mod Pack (.miyukipack/.zip)").performScrollTo().performClick()
    assertTrue(importedPack)

    composeRule.onNodeWithText("Miyuki Warm (EN)").performScrollTo().performClick()
    assertEquals("miyuki_warm", selectedVoice)

    composeRule.onNodeWithText("Cozy Lantern Room").performScrollTo().assertIsDisplayed()
    composeRule.onNodeWithContentDescription("Apply pack Cozy Lantern Room").performScrollTo().performClick()
    assertEquals("cozy_lantern_v1", appliedPackId)

    composeRule.onNodeWithContentDescription("Remove pack Cozy Lantern Room").performScrollTo().performClick()
    assertEquals("cozy_lantern_v1", removedPackId)

    composeRule.onNodeWithText("Synced Desktop Packs (1)").performScrollTo().assertIsDisplayed()
  }
}
