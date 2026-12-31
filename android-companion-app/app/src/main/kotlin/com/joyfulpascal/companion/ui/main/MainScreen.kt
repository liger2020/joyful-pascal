package com.joyfulpascal.companion.ui.main

import android.Manifest
import android.content.pm.PackageManager
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CameraAlt
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewmodel.compose.viewModel
import com.joyfulpascal.companion.camera.FrontCameraGestureMirrorEffect
import com.joyfulpascal.companion.data.MessageRole
import com.joyfulpascal.companion.sensors.CompanionMotionSensorEffect
import com.joyfulpascal.companion.ui.components.ArCameraPreview
import com.joyfulpascal.companion.ui.components.AssistantActionConfirmCard
import com.joyfulpascal.companion.ui.components.AvatarStateStrip
import com.joyfulpascal.companion.ui.components.DancePracticeOverlay
import com.joyfulpascal.companion.ui.components.GlassmorphicChatOverlay
import com.joyfulpascal.companion.ui.components.PureAvatarSubtitleCard
import com.joyfulpascal.companion.ui.components.StatusBannerBar
import com.joyfulpascal.companion.ui.components.MiyukiViewportHost
import com.joyfulpascal.companion.ui.components.BilingualTheaterStageCard
import com.joyfulpascal.companion.ui.components.SocraticDebateStageCard
import com.joyfulpascal.companion.ui.components.StoryCinemaLowerThirdBar
import com.joyfulpascal.companion.ui.components.StudioBottomSheetModal
import com.joyfulpascal.companion.ui.components.TopHudBar
import com.joyfulpascal.companion.ui.theme.GlassBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextPrimary
import com.joyfulpascal.companion.widget.MiyukiQuickWidgetProvider
import kotlinx.coroutines.delay

@Composable
fun MainScreen(
  viewModel: MainScreenViewModel = viewModel(),
  widgetActionToken: String? = null,
  onWidgetActionConsumed: () -> Unit = {}
) {
  val state by viewModel.uiState.collectAsStateWithLifecycle()
  val interactivePlayState by viewModel.interactivePlay.state.collectAsStateWithLifecycle()
  val debateState by viewModel.debate.state.collectAsStateWithLifecycle()
  val theaterState by viewModel.performanceTheater.bilingualTheater.state.collectAsStateWithLifecycle()
  val coachState by viewModel.choreographyCoach.state.collectAsStateWithLifecycle()
  val context = LocalContext.current
  val focusManager = LocalFocusManager.current
  val listState = rememberLazyListState()

  // Key on tail message ID so prepending older paginated history does not yank scroll to bottom
  LaunchedEffect(state.messages.lastOrNull()?.id) {
    if (state.messages.isNotEmpty() && !state.chatHistoryState.isSearchActive) {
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

  val shadowMicPermissionLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.RequestPermission()
  ) { granted ->
    if (granted) viewModel.performanceTheater.bilingualTheater.armShadowMic() else viewModel.onMicPermissionDenied()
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

  val splatFilePickerLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.OpenDocument()
  ) { uri -> if (uri != null) viewModel.importGaussianSplatFromUri(uri) }

  val creatorPackPickerLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.OpenDocument()
  ) { uri -> if (uri != null) viewModel.importCreatorPackFromUri(uri) }

  var pendingAccessorySlot by rememberSaveable { mutableStateOf("Headwear") }
  val accessoryGlbPickerLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.OpenDocument()
  ) { uri -> if (uri != null) viewModel.wardrobe.importCustomAccessoryGlb(pendingAccessorySlot, uri) }

  val cameraPermissionLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.RequestPermission()
  ) { granted ->
    if (granted) viewModel.setEnvironmentPreset("AR Desk Mode") else viewModel.onCameraPermissionDenied()
  }

  val gestureMirrorPermissionLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.RequestPermission()
  ) { granted ->
    if (granted) {
      viewModel.interactivePlay.setFrontCameraGestureMirrorEnabled(true)
    } else {
      viewModel.interactivePlay.onGestureMirrorError("Camera permission required for opt-in Gesture Mirror.")
    }
  }

  val livePracticeMirrorPermissionLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.RequestPermission()
  ) { granted ->
    if (granted) {
      viewModel.choreographyCoach.stopShowdown(commitResults = true)
      viewModel.interactivePlay.setLivePracticeMirrorEnabled(true)
    } else {
      viewModel.interactivePlay.onGestureMirrorError("Camera permission required for opt-in Live Practice Mirror.")
    }
  }

  val coachPermissionLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.RequestPermission()
  ) { granted ->
    if (granted) {
      if (state.isDancePracticeActive || state.danceCountInLabel != null) {
        viewModel.choreographyCoach.startShowdown(state.activeVrmaDanceName ?: com.joyfulpascal.companion.camera.ChoreographyCoachEngine.ROUTINE_CRYSTAL_IDOL)
      }
    } else {
      viewModel.interactivePlay.onGestureMirrorError("Camera permission required for opt-in Choreography Showdown Coach.")
    }
  }

  val requestMicVoice: () -> Unit = {
    val hasPerm = ContextCompat.checkSelfPermission(
      context,
      Manifest.permission.RECORD_AUDIO
    ) == PackageManager.PERMISSION_GRANTED
    if (hasPerm) viewModel.toggleVoiceListening() else micPermissionLauncher.launch(Manifest.permission.RECORD_AUDIO)
  }

  val requestArDeskMode: (Boolean) -> Unit = { enable ->
    if (enable) {
      val hasCameraPerm = ContextCompat.checkSelfPermission(
        context,
        Manifest.permission.CAMERA
      ) == PackageManager.PERMISSION_GRANTED
      if (hasCameraPerm) viewModel.setEnvironmentPreset("AR Desk Mode")
      else cameraPermissionLauncher.launch(Manifest.permission.CAMERA)
    } else {
      viewModel.setEnvironmentPreset("Studio Dark")
    }
  }

  val requestGestureMirrorToggle: (Boolean) -> Unit = { enable ->
    if (enable) {
      val hasCameraPerm = ContextCompat.checkSelfPermission(
        context,
        Manifest.permission.CAMERA
      ) == PackageManager.PERMISSION_GRANTED
      if (hasCameraPerm) {
        viewModel.interactivePlay.setFrontCameraGestureMirrorEnabled(true)
      } else {
        gestureMirrorPermissionLauncher.launch(Manifest.permission.CAMERA)
      }
    } else {
      viewModel.interactivePlay.setFrontCameraGestureMirrorEnabled(false)
    }
  }

  val requestLivePracticeMirrorToggle: (Boolean) -> Unit = { enable ->
    if (enable) {
      val hasCameraPerm = ContextCompat.checkSelfPermission(
        context,
        Manifest.permission.CAMERA
      ) == PackageManager.PERMISSION_GRANTED
      if (hasCameraPerm) {
        viewModel.choreographyCoach.stopShowdown(commitResults = true)
        viewModel.interactivePlay.setLivePracticeMirrorEnabled(true)
      } else {
        livePracticeMirrorPermissionLauncher.launch(Manifest.permission.CAMERA)
      }
    } else {
      viewModel.interactivePlay.setLivePracticeMirrorEnabled(false)
    }
  }

  val requestShowdownCoachToggle: (Boolean) -> Unit = { enable ->
    if (enable) {
      val hasCameraPerm = ContextCompat.checkSelfPermission(
        context,
        Manifest.permission.CAMERA
      ) == PackageManager.PERMISSION_GRANTED
      if (hasCameraPerm) {
        viewModel.choreographyCoach.startShowdown(state.activeVrmaDanceName ?: com.joyfulpascal.companion.camera.ChoreographyCoachEngine.ROUTINE_CRYSTAL_IDOL)
      } else {
        coachPermissionLauncher.launch(Manifest.permission.CAMERA)
      }
    } else {
      viewModel.choreographyCoach.stopShowdown(commitResults = true)
    }
  }

  val isArDeskMode = state.settings.environmentPreset == "AR Desk Mode"
  val deskWindow3DState by viewModel.spatialImmersion.deskWindow3D.state.collectAsStateWithLifecycle()
  val deskWindowWantsTilt = deskWindow3DState.isEffectivelyActive &&
    deskWindow3DState.preferences.inputSource == com.joyfulpascal.companion.ai.DeskWindowInputSource.PHONE_TILT_GYRO
  val deskWindowWantsHeadTrack = interactivePlayState.frontCameraGestureMirrorEnabled &&
    deskWindow3DState.isEffectivelyActive &&
    deskWindow3DState.preferences.inputSource == com.joyfulpascal.companion.ai.DeskWindowInputSource.WEBCAM_HEAD_TRACK

  CompanionMotionSensorEffect(
    enabled = interactivePlayState.motionSensorsEnabled || deskWindowWantsTilt,
    onTiltChanged = { tx, ty ->
      viewModel.interactivePlay.onDeviceTilt(tx, ty)
      viewModel.spatialImmersion.deskWindow3D.onDeviceTilt(tx, ty)
    },
    onGentleShake = viewModel.interactivePlay::onPhoneShake
  )

  LaunchedEffect(widgetActionToken) {
    val token = MiyukiQuickWidgetProvider.sanitizeWidgetAction(widgetActionToken)
    if (token != null) {
      if (token == MiyukiQuickWidgetProvider.ACTION_VOICE) {
        viewModel.setStudioSheetOpen(false)
        if (!state.isListeningVoice) {
          requestMicVoice()
        }
      } else {
        viewModel.handleWidgetAction(token)
      }
      onWidgetActionConsumed()
    }
  }

  LaunchedEffect(state.statusBannerMessage) {
    if (state.statusBannerMessage != null) {
      delay(5000L)
      viewModel.dismissStatusBanner()
    }
  }

  Box(modifier = Modifier.fillMaxSize()) {
    if (isArDeskMode) {
      ArCameraPreview(
        isArActive = true,
        onCameraActiveChanged = viewModel::setCameraActive,
        onCameraError = { viewModel.onCameraPermissionDenied() },
        modifier = Modifier.fillMaxSize(),
        onLightEstimateChanged = viewModel::onArLightEstimateChanged,
        onDepthSurfaceChanged = { viewModel.arDepthContact.submitDepthSnapshot(it) },
        onArPaused = { viewModel.arDepthContact.onLifecyclePaused() }
      )
    }

    MiyukiViewportHost(
      controller = viewModel.viewportController,
      onModelLoaded = viewModel::onModelLoaded,
      onModelError = viewModel::onModelError,
      onAvatarTouched = viewModel::onAvatarTouched,
      onDeskMemorySlotTapped = viewModel.photoWall::onDeskMemorySlotTapped,
      modifier = Modifier.fillMaxSize(),
      isTransparent = isArDeskMode
    )

    // Placed strictly after ArCameraPreview and gated on both preset & active rear camera state
    // so rear Camera2 disposal completes before front-camera gesture mirror opens.
    FrontCameraGestureMirrorEffect(
      enabled = interactivePlayState.frontCameraGestureMirrorEnabled,
      isArDeskActive = isArDeskMode || state.isCameraActive,
      isSevereThermal = state.performanceTier == "severe",
      onGestureDetected = viewModel.interactivePlay::onGestureMirrorDetected,
      onActiveChanged = viewModel.interactivePlay::onGestureMirrorActiveChanged,
      onError = { msg ->
        viewModel.choreographyCoach.onCameraError()
        viewModel.interactivePlay.onGestureMirrorError(msg)
      },
      livePracticeMirrorEnabled = interactivePlayState.livePracticeMirrorEnabled && (state.isDancePracticeActive || state.danceCountInLabel != null),
      onLivePoseFrame = viewModel.interactivePlay::onLivePracticeMirrorPoseFrame,
      coachSampleEnabled = (coachState.isActive && state.isDancePracticeActive) || deskWindowWantsHeadTrack,
      onLivePoseSample = { sample ->
        if (coachState.isActive && state.isDancePracticeActive) {
          viewModel.choreographyCoach.onLivePoseSample(sample)
        }
        if (deskWindowWantsHeadTrack) {
          viewModel.spatialImmersion.deskWindow3D.onFrontCameraHeadCentroid(sample.headCxNorm, sample.headCyNorm)
        }
      }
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
          onOpenStudio = { viewModel.setStudioSheetOpen(true) },
          isGestureMirrorActive = interactivePlayState.isGestureMirrorActive
        )

        if (!state.isPureAvatarMode) {
          AvatarStateStrip(
            state = state,
            onDismissBanner = viewModel::dismissStatusBanner,
            showStatusBanner = false,
            onCycleRoutine = viewModel::cycleCompanionRoutineOverride
          )
        }

        if (!state.isStudioSheetOpen) {
          StatusBannerBar(
            message = state.statusBannerMessage,
            onDismiss = viewModel::dismissStatusBanner,
            modifier = Modifier.fillMaxWidth()
          )
        }

        if (state.isPoseFrozen) {
          FloatingPoseFrozenSnapBar(
            isCapturing = state.isCapturingSnapshot,
            onSnapPhoto = { viewModel.snapPhotoDiaryEntry() },
            onUnfreeze = { viewModel.setPoseFrozen(false) }
          )
        }
      }

      Column(
        modifier = Modifier
          .fillMaxWidth()
          .weight(1f, fill = false)
          .windowInsetsPadding(WindowInsets.navigationBars.union(WindowInsets.ime).only(WindowInsetsSides.Bottom))
          .padding(horizontal = 12.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        if (state.isDancePracticeActive || state.danceCountInLabel != null) {
          DancePracticeOverlay(
            state = state,
            isArDeskMode = isArDeskMode,
            onSelectTempo = viewModel::setPracticeTempo,
            onToggleMirror = viewModel::setDanceMirror,
            onToggleArDesk = requestArDeskMode,
            onStopPractice = {
              viewModel.interactivePlay.setLivePracticeMirrorEnabled(false)
              viewModel.stopDancePractice()
            },
            isLivePracticeMirrorEnabled = interactivePlayState.livePracticeMirrorEnabled,
            onToggleLivePracticeMirror = requestLivePracticeMirrorToggle,
            coachState = coachState,
            onToggleShowdownCoach = requestShowdownCoachToggle,
            onAdjustCoachLatencyMs = viewModel.choreographyCoach::adjustLatencyOffsetMs
          )
        }

        state.pendingAssistantAction?.let { proposal ->
          AssistantActionConfirmCard(
            proposal = proposal,
            onConfirm = viewModel::confirmPendingAssistantAction,
            onDismiss = viewModel::dismissPendingAssistantAction
          )
        }

        val showDebateStageCard = debateState.isActive &&
          !debateState.isPausedByHigherPriority &&
          !state.storyState.isActive &&
          !state.isStudioSheetOpen &&
          !isArDeskMode &&
          !state.isPureAvatarMode &&
          state.activeActivity != "AsmrHeadRest" &&
          !state.isVrmaDancePlaying &&
          !state.isGroupDanceActive &&
          !state.isDancePracticeActive &&
          state.danceCountInLabel == null

        val showTheaterStageCard = theaterState.isOpen &&
          !showDebateStageCard &&
          !state.storyState.isActive &&
          !state.isStudioSheetOpen &&
          !isArDeskMode &&
          !state.isPureAvatarMode &&
          state.activeActivity != "AsmrHeadRest" &&
          !state.isVrmaDancePlaying &&
          !state.isGroupDanceActive &&
          !state.isDancePracticeActive &&
          state.danceCountInLabel == null

        if (state.storyState.isActive) {
          StoryCinemaLowerThirdBar(
            state = state,
            onSelectChoice = viewModel::selectStoryChoice,
            onDismiss = viewModel::dismissStory
          )
        } else if (showDebateStageCard) {
          SocraticDebateStageCard(
            debateState = debateState,
            onNextRound = viewModel.debate::advanceRound,
            onChallengeClaim = viewModel.debate::challengeClaim,
            onAskProof = { viewModel.debate.askProof() },
            onVoteWinner = viewModel.debate::voteWinner,
            onExportFsrs = { viewModel.debate.exportToFsrs() },
            onSaveTakeaway = viewModel.debate::saveTakeaway,
            onClose = viewModel.debate::closeDebate
          )
        } else if (showTheaterStageCard) {
          BilingualTheaterStageCard(
            theaterState = theaterState,
            onListen = { viewModel.performanceTheater.bilingualTheater.playCurrentLine(slowReplay = false) },
            onSlowReplay = { viewModel.performanceTheater.bilingualTheater.playCurrentLine(slowReplay = true) },
            onShadowMic = {
              val hasPerm = ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED
              if (hasPerm) viewModel.performanceTheater.bilingualTheater.armShadowMic()
              else shadowMicPermissionLauncher.launch(Manifest.permission.RECORD_AUDIO)
            },
            onNextTurn = viewModel.performanceTheater.bilingualTheater::nextLine,
            onCycleScenario = viewModel.performanceTheater.bilingualTheater::cycleScenario,
            onExportFsrs = viewModel.performanceTheater.bilingualTheater::exportCurrentPhraseToFsrs,
            onSetReplaySpeed = viewModel.performanceTheater.bilingualTheater::setReplaySpeed,
            onToggleFurigana = {
              viewModel.performanceTheater.bilingualTheater.setDisplayOptions(showFurigana = !theaterState.persisted.showFurigana)
            },
            onToggleRomaji = {
              viewModel.performanceTheater.bilingualTheater.setDisplayOptions(showRomaji = !theaterState.persisted.showRomaji)
            },
            onToggleHoloChalk = {
              viewModel.performanceTheater.bilingualTheater.setDisplayOptions(showHoloChalk = !theaterState.persisted.showHoloChalk)
            },
            onClose = viewModel.performanceTheater.bilingualTheater::closeTheater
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
            onClearStudyImage = viewModel::clearAttachedStudyImage,
            onLoadOlderMessages = viewModel::loadOlderChatHistory,
            onToggleChatSearch = { viewModel.setChatSearchActive(!state.chatHistoryState.isSearchActive) },
            onChatSearchQueryChanged = viewModel::updateChatSearchQuery
          )
        }
      }
    }

    if (state.isStudioSheetOpen) {
      StudioBottomSheetModal(
        state = state,
        viewModel = viewModel,
        onPickCustomModel = { modelFilePickerLauncher.launch(arrayOf("*/*")) },
        onPickVrmaDance = { vrmaFilePickerLauncher.launch(arrayOf("*/*")) },
        onPickStudyDoc = { studyDocPickerLauncher.launch(arrayOf("*/*")) },
        onPickStudyImage = {
          studyImagePickerLauncher.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly))
        },
        onRequestArDeskMode = requestArDeskMode,
        onPickGaussianSplat = { splatFilePickerLauncher.launch(arrayOf("*/*")) },
        onPickCreatorPack = { creatorPackPickerLauncher.launch(arrayOf("*/*")) },
        onPickCustomAccessoryGlb = { slot ->
          pendingAccessorySlot = slot
          accessoryGlbPickerLauncher.launch(arrayOf("*/*"))
        },
        onRequestGestureMirrorToggle = requestGestureMirrorToggle
      )
    }
  }
}

@Composable
private fun FloatingPoseFrozenSnapBar(
  isCapturing: Boolean,
  onSnapPhoto: () -> Unit,
  onUnfreeze: () -> Unit
) {
  Surface(
    color = GlassBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.55f)),
    modifier = Modifier.fillMaxWidth()
  ) {
    Row(
      modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
      horizontalArrangement = Arrangement.SpaceBetween,
      verticalAlignment = Alignment.CenterVertically
    ) {
      Text(
        text = "Pose Frozen • Orbit 3D",
        color = TextPrimary,
        fontSize = 11.5.sp,
        fontWeight = FontWeight.SemiBold,
        modifier = Modifier.weight(1f)
      )
      Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        OutlinedButton(
          onClick = onUnfreeze,
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
          modifier = Modifier.defaultMinSize(minHeight = 40.dp)
        ) {
          Icon(Icons.Default.PlayArrow, contentDescription = null, tint = MintAccent, modifier = Modifier.size(15.dp))
          Spacer(modifier = Modifier.width(3.dp))
          Text("Unfreeze", color = MintAccent, fontSize = 11.sp)
        }
        Button(
          onClick = onSnapPhoto,
          enabled = !isCapturing,
          colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
          modifier = Modifier.defaultMinSize(minHeight = 40.dp)
        ) {
          Icon(Icons.Default.CameraAlt, contentDescription = null, modifier = Modifier.size(15.dp))
          Spacer(modifier = Modifier.width(4.dp))
          Text(if (isCapturing) "Snapping..." else "Snap 3D Photo", color = Color.White, fontSize = 11.sp)
        }
      }
    }
  }
}
