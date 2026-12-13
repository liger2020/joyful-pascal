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
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.joyfulpascal.companion.ai.StoryBeat
import com.joyfulpascal.companion.ai.StoryChoiceOption
import com.joyfulpascal.companion.ai.StoryUiState
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.MessageRole
import com.joyfulpascal.companion.data.NanoStatus
import com.joyfulpascal.companion.ui.components.GlassmorphicChatOverlay
import com.joyfulpascal.companion.ui.components.StoryCinemaLowerThirdBar
import com.joyfulpascal.companion.ui.components.StudioAvatarTab
import com.joyfulpascal.companion.ui.components.TopHudBar
import com.joyfulpascal.companion.ui.theme.MiyukiCompanionTheme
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

    composeRule.onNodeWithText("ASMR Head Rest").performScrollTo().performClick()
    assertEquals("AsmrHeadRest", selectedActivity)
  }
}
