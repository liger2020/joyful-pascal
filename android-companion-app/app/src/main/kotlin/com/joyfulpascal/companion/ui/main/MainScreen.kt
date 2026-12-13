package com.joyfulpascal.companion.ui.main

import android.Manifest
import android.content.pm.PackageManager
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.SecondaryScrollableTabRow
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewmodel.compose.viewModel
import com.joyfulpascal.companion.data.MessageRole
import com.joyfulpascal.companion.ui.components.ArCameraPreview
import com.joyfulpascal.companion.ui.components.AvatarStateStrip
import com.joyfulpascal.companion.ui.components.GlassmorphicChatOverlay
import com.joyfulpascal.companion.ui.components.PureAvatarSubtitleCard
import com.joyfulpascal.companion.ui.components.StatusBannerBar
import com.joyfulpascal.companion.ui.components.StoryCinemaLowerThirdBar
import com.joyfulpascal.companion.ui.components.StudioAvatarTab
import com.joyfulpascal.companion.ui.components.StudioLanSyncTab
import com.joyfulpascal.companion.ui.components.StudioNanoTab
import com.joyfulpascal.companion.ui.components.StudioRigTab
import com.joyfulpascal.companion.ui.components.StudioSoundStoryDanceTab
import com.joyfulpascal.companion.ui.components.StudioSquadTab
import com.joyfulpascal.companion.ui.components.StudioStudyCoachTab
import com.joyfulpascal.companion.ui.components.TopHudBar
import com.joyfulpascal.companion.ui.components.VrmWebViewViewport
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.TextMuted

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun MainScreen(
  viewModel: MainScreenViewModel = viewModel()
) {
  val state by viewModel.uiState.collectAsStateWithLifecycle()
  val context = LocalContext.current
  val focusManager = LocalFocusManager.current
  val listState = rememberLazyListState()

  // Auto-scroll chat list: animate only on new messages; instant scroll during token streaming
  LaunchedEffect(state.messages.size) {
    if (state.messages.isNotEmpty()) {
      listState.animateScrollToItem(state.messages.size - 1)
    }
  }
  LaunchedEffect(state.messages.lastOrNull()?.text) {
    val last = state.messages.lastOrNull()
    if (last != null && last.isStreaming && state.messages.isNotEmpty() && !listState.isScrollInProgress) {
      listState.scrollToItem(state.messages.size - 1, scrollOffset = 10_000)
    }
  }

  val micPermissionLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.RequestPermission()
  ) { granted ->
    if (granted) viewModel.toggleVoiceListening() else viewModel.onMicPermissionDenied()
  }

  val modelFilePickerLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.OpenDocument()
  ) { uri ->
    if (uri != null) viewModel.loadCustomModelFromUri(uri)
  }

  val vrmaFilePickerLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.OpenDocument()
  ) { uri ->
    if (uri != null) viewModel.importVrmaDanceFromUri(uri)
  }

  val studyDocPickerLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.OpenDocument()
  ) { uri -> if (uri != null) viewModel.importStudyDocument(uri) }

  val studyImagePickerLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.PickVisualMedia()
  ) { uri -> if (uri != null) viewModel.attachStudyImage(uri) }

  val cameraPermissionLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.RequestPermission()
  ) { granted ->
    if (granted) viewModel.setEnvironmentPreset("AR Desk Mode") else viewModel.onCameraPermissionDenied()
  }

  val requestMicVoice: () -> Unit = {
    val hasPerm = ContextCompat.checkSelfPermission(
      context,
      Manifest.permission.RECORD_AUDIO
    ) == PackageManager.PERMISSION_GRANTED
    if (hasPerm) viewModel.toggleVoiceListening() else micPermissionLauncher.launch(Manifest.permission.RECORD_AUDIO)
  }

  val isArDeskMode = state.settings.environmentPreset == "AR Desk Mode"

  Box(modifier = Modifier.fillMaxSize()) {
    if (isArDeskMode) {
      ArCameraPreview(
        isArActive = true,
        onCameraActiveChanged = viewModel::setCameraActive,
        onCameraError = { viewModel.onCameraPermissionDenied() },
        modifier = Modifier.fillMaxSize()
      )
    }

    VrmWebViewViewport(
      controller = viewModel.viewportController,
      onModelLoaded = viewModel::onModelLoaded,
      onModelError = viewModel::onModelError,
      onAvatarTouched = viewModel::onAvatarTouched,
      modifier = Modifier.fillMaxSize(),
      isTransparent = isArDeskMode
    )

    Column(
      modifier = Modifier
        .fillMaxSize()
        .windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Top + WindowInsetsSides.Horizontal)),
      verticalArrangement = Arrangement.SpaceBetween
    ) {
      Column(
        modifier = Modifier
          .fillMaxWidth()
          .padding(horizontal = 12.dp, vertical = 6.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        TopHudBar(
          state = state,
          onRefreshNano = viewModel::refreshGeminiNanoStatus,
          onSelectCamera = viewModel::setCameraPreset,
          onTogglePureAvatar = viewModel::togglePureAvatarMode,
          onOpenStudio = { viewModel.setStudioSheetOpen(true) }
        )

        AvatarStateStrip(
          state = state,
          onDismissBanner = viewModel::dismissStatusBanner
        )
      }

      Column(
        modifier = Modifier
          .fillMaxWidth()
          .weight(1f, fill = false)
          .windowInsetsPadding(WindowInsets.navigationBars.union(WindowInsets.ime).only(WindowInsetsSides.Bottom))
          .padding(horizontal = 12.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        if (state.storyState.isActive) {
          StoryCinemaLowerThirdBar(
            state = state,
            onSelectChoice = viewModel::selectStoryChoice,
            onDismiss = viewModel::dismissStory
          )
        } else if (state.isPureAvatarMode) {
          PureAvatarSubtitleCard(
            latestAssistantMessage = state.messages.lastOrNull { it.role == MessageRole.ASSISTANT },
            isListening = state.isListeningVoice,
            isGeneratingOrSpeaking = state.isGenerating || state.isSpeaking,
            onStopGeneration = viewModel::stopGeneration,
            onMicClick = requestMicVoice,
            onExitPureMode = viewModel::togglePureAvatarMode
          )
        } else {
          GlassmorphicChatOverlay(
            state = state,
            listState = listState,
            onToggleExpand = { viewModel.setChatExpanded(!state.isChatExpanded) },
            onQuickPrompt = { prompt -> viewModel.sendMessage(prompt) },
            onOpenStudioTab = { tab -> viewModel.setStudioSheetOpen(true, tab) },
            onDraftChanged = viewModel::updateDraftInput,
            onSend = {
              focusManager.clearFocus()
              viewModel.sendMessage()
            },
            onStopGeneration = viewModel::stopGeneration,
            onMicClick = requestMicVoice,
            onToggleTts = viewModel::toggleTtsEnabled,
            onPickStudyImage = {
              studyImagePickerLauncher.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly))
            },
            onClearStudyImage = viewModel::clearAttachedStudyImage
          )
        }
      }
    }

    if (state.isStudioSheetOpen) {
      val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = false)
      ModalBottomSheet(
        onDismissRequest = { viewModel.setStudioSheetOpen(false) },
        sheetState = sheetState,
        containerColor = MaterialTheme.colorScheme.surfaceContainerHigh.copy(alpha = 0.96f),
        contentColor = MaterialTheme.colorScheme.onSurface,
        scrimColor = Color.Transparent
      ) {
        StudioBottomSheetShell(
          state = state,
          onSelectTab = { viewModel.setStudioSheetOpen(true, it) },
          onDismissBanner = viewModel::dismissStatusBanner,
          onClose = { viewModel.setStudioSheetOpen(false) }
        ) {
          when (state.selectedStudioTab) {
            0 -> StudioAvatarTab(
              state = state,
              onUpdateBody = viewModel::updateBodyProportion,
              onResetBody = viewModel::resetBodyProportions,
              onSwitchBundledModel = viewModel::switchBundledModel,
              onPickCustomModel = { modelFilePickerLauncher.launch(arrayOf("*/*")) },
              onUpdateSettings = viewModel::updateSettings,
              onSelectEnvironmentPreset = { preset ->
                if (preset == "AR Desk Mode") {
                  val hasCameraPerm = ContextCompat.checkSelfPermission(
                    context,
                    Manifest.permission.CAMERA
                  ) == PackageManager.PERMISSION_GRANTED
                  if (hasCameraPerm) viewModel.setEnvironmentPreset("AR Desk Mode")
                  else cameraPermissionLauncher.launch(Manifest.permission.CAMERA)
                } else {
                  viewModel.setEnvironmentPreset(preset)
                }
              },
              onSelectWorkPeriod = viewModel::setWorkPeriod,
              onSelectWeatherPreset = viewModel::setWeatherPreset,
              onSelectActivity = viewModel::setActivity,
              onSelectRenderStyle = viewModel::setAvatarRenderStyle,
              onSelectRoomStage = viewModel::setRoomStage,
              onRoomRealismBlendChanged = viewModel::setRoomRealismBlend
            )
            1 -> StudioRigTab(
              state = state,
              onSelectEmotion = viewModel::setEmotion,
              onSelectGesture = { viewModel.setGesture(it, 3.5f) },
              onTriggerViseme = viewModel::triggerManualViseme,
              onToggleAutoTalk = viewModel::toggleSpeakingLoop
            )
            2 -> StudioNanoTab(
              state = state,
              onRefreshNano = viewModel::refreshGeminiNanoStatus,
              onExtractMemoryNano = viewModel::extractMemoryFromChatWithNano,
              onRemoveMemory = viewModel::removePinnedMemory,
              onAddMemory = viewModel::addPinnedMemory,
              onUpdateSettings = viewModel::updateSettings,
              onClearChat = viewModel::clearChatHistory
            )
            3 -> StudioSoundStoryDanceTab(
              state = state,
              onToggleSoundscapePlay = viewModel::toggleSoundscapePlayPause,
              onSelectSoundscapeTrack = viewModel::selectSoundscapeTrack,
              onSoundscapeMasterVolume = viewModel::setSoundscapeMasterVolume,
              onSoundscapeAmbient = viewModel::setSoundscapeAmbientVolumes,
              onStartStoryEpisode = viewModel::startStoryEpisode,
              onStartTimeOfDayStory = viewModel::startTimeOfDayStory,
              onStartResearchArc = viewModel::startOrResumeResearchArc,
              onImportVrmaDance = { vrmaFilePickerLauncher.launch(arrayOf("*/*")) },
              onPlayVrmaDance = viewModel::playVrmaDance,
              onStopVrmaDance = viewModel::stopVrmaDance,
              onVrmaDanceSpeed = viewModel::setVrmaDanceSpeed,
              onDeleteVrmaDance = viewModel::deleteVrmaDance
            )
            4 -> StudioLanSyncTab(
              state = state,
              onLanSyncUriChanged = viewModel::updateLanSyncUriDraft,
              onPerformLanSync = { viewModel.performLanSync() }
            )
            5 -> StudioSquadTab(
              state = state,
              onSelectCharacter = viewModel::selectRosterCharacter,
              onCloneMixedCharacter = { viewModel.cloneMixedRosterCharacter() },
              onCycleCharacterStyle = viewModel::cycleRosterCharacterStyle,
              onToggleSquadMember = viewModel::toggleRosterSquadMember,
              onDeleteCharacter = viewModel::deleteRosterCharacter,
              onSelectSquadCount = viewModel::setGroupSquadCount,
              onSelectFormation = viewModel::setGroupFormation,
              onSelectSyncPattern = { viewModel.setGroupSyncPattern(it) },
              onCanonBeatLagChanged = viewModel::setGroupCanonBeatLag,
              onStartGroupDance = viewModel::startGroupDance,
              onStopGroupDance = viewModel::stopGroupDance
            )
            6 -> StudioStudyCoachTab(
              state = state,
              onPickStudyImage = {
                studyImagePickerLauncher.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly))
              },
              onClearStudyImage = viewModel::clearAttachedStudyImage,
              onAskImageInChat = { prompt ->
                viewModel.setStudioSheetOpen(false)
                viewModel.setChatExpanded(true)
                if (prompt.isNotBlank()) viewModel.sendMessage(prompt)
              },
              onImportStudyDoc = { studyDocPickerLauncher.launch(arrayOf("*/*")) },
              onRemoveStudyDoc = viewModel::removeStudyDocument,
              onToggleRagChatContext = viewModel::toggleRagChatContext,
              onAskRagQuestion = viewModel::askRagQuestion,
              onSummarizeRagDoc = viewModel::summarizeRagDocument,
              onGenerateRagQuiz = viewModel::generateRagQuiz,
              onRevealRagQuizAnswer = viewModel::revealRagQuizAnswer,
              onRecordRagQuizAttempt = viewModel::recordRagQuizAttempt
            )
          }
        }
      }
    }
  }
}

@Composable
private fun StudioBottomSheetShell(
  state: CompanionUiState,
  onSelectTab: (Int) -> Unit,
  onDismissBanner: () -> Unit,
  onClose: () -> Unit,
  content: @Composable () -> Unit
) {
  val tabs = listOf(
    "1. Body & 3D Model",
    "2. Expressions & Rig",
    "3. Nano & Memory",
    "4. Sound, Story & Dance",
    "5. LAN Sync",
    "6. Squad & Group",
    "7. Study & Vision"
  )
  Column(
    modifier = Modifier
      .fillMaxWidth()
      .fillMaxHeight(if (state.selectedStudioTab >= 2) 0.78f else 0.50f)
      .padding(horizontal = 16.dp)
      .padding(bottom = 24.dp)
  ) {
    Row(
      modifier = Modifier.fillMaxWidth(),
      horizontalArrangement = Arrangement.SpaceBetween,
      verticalAlignment = Alignment.CenterVertically
    ) {
      Text(
        text = "3D Companion & Gemini Nano Studio",
        color = MintAccent,
        fontSize = 16.sp,
        fontWeight = FontWeight.Bold
      )
      IconButton(onClick = onClose, modifier = Modifier.size(48.dp)) {
        Icon(Icons.Default.Close, contentDescription = "Close Studio", tint = TextMuted, modifier = Modifier.size(22.dp))
      }
    }

    StatusBannerBar(
      message = state.statusBannerMessage,
      onDismiss = onDismissBanner,
      compact = true,
      modifier = Modifier
        .fillMaxWidth()
        .padding(bottom = 8.dp)
    )

    SecondaryScrollableTabRow(
      selectedTabIndex = state.selectedStudioTab,
      edgePadding = 0.dp,
      containerColor = Color(0xFF17223B),
      contentColor = MintAccent,
      modifier = Modifier.clip(RoundedCornerShape(12.dp))
    ) {
      tabs.forEachIndexed { idx, title ->
        Tab(
          selected = state.selectedStudioTab == idx,
          onClick = { onSelectTab(idx) },
          text = {
            Text(
              text = title,
              fontSize = 11.5.sp,
              fontWeight = if (state.selectedStudioTab == idx) FontWeight.Bold else FontWeight.Medium,
              maxLines = 1,
              overflow = TextOverflow.Ellipsis
            )
          }
        )
      }
    }

    Spacer(modifier = Modifier.height(14.dp))

    Column(
      modifier = Modifier
        .fillMaxWidth()
        .weight(1f)
        .imePadding()
        .verticalScroll(rememberScrollState()),
      verticalArrangement = Arrangement.spacedBy(14.dp)
    ) {
      content()
    }
  }
}
