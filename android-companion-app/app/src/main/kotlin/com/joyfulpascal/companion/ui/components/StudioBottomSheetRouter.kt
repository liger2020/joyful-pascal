package com.joyfulpascal.companion.ui.components

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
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
import androidx.compose.material3.SecondaryTabRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.main.MainScreenViewModel
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun StudioBottomSheetModal(
  state: CompanionUiState,
  viewModel: MainScreenViewModel,
  onPickCustomModel: () -> Unit,
  onPickVrmaDance: () -> Unit,
  onPickStudyDoc: () -> Unit,
  onPickStudyImage: () -> Unit,
  onRequestArDeskMode: (Boolean) -> Unit,
  onPickGaussianSplat: () -> Unit = {},
  onPickCreatorPack: () -> Unit = {},
  onPickCustomAccessoryGlb: (String) -> Unit = {},
  onRequestGestureMirrorToggle: (Boolean) -> Unit = { viewModel.interactivePlay.setFrontCameraGestureMirrorEnabled(it) }
) {
  val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = false)
  val cozyState by viewModel.cozyActivities.state.collectAsStateWithLifecycle()
  val interactivePlayState by viewModel.interactivePlay.state.collectAsStateWithLifecycle()
  val photoWallState by viewModel.photoWall.state.collectAsStateWithLifecycle()
  val wardrobeState by viewModel.wardrobe.state.collectAsStateWithLifecycle()
  val lookDevLabState by viewModel.lookDevLab.state.collectAsStateWithLifecycle()
  val moodWeatherState by viewModel.moodWeather.state.collectAsStateWithLifecycle()
  val debateState by viewModel.debate.state.collectAsStateWithLifecycle()
  val scrapbookState by viewModel.scrapbook.state.collectAsStateWithLifecycle()
  val cinemaState by viewModel.cinemaStudio.state.collectAsStateWithLifecycle()
  val studyVaultState by viewModel.studyCoachDelegate.vaultState.collectAsStateWithLifecycle()
  val lanMeshState by viewModel.lanSyncDelegate.meshState.collectAsStateWithLifecycle()
  val lanternGuardrailsState by viewModel.wellnessSafety.lanternGuardrails.state.collectAsStateWithLifecycle()
  val gentleSenseState by viewModel.wellnessSafety.gentleSense.state.collectAsStateWithLifecycle()
  val flowGuardianState by viewModel.wellnessSafety.flowGuardian.state.collectAsStateWithLifecycle()
  val sleepSanctuaryState by viewModel.wellnessSafety.sleepSanctuary.state.collectAsStateWithLifecycle()
  val singingV2State by viewModel.performanceTheater.singingV2.state.collectAsStateWithLifecycle()
  val liveConcertState by viewModel.performanceTheater.liveConcert.state.collectAsStateWithLifecycle()
  val bilingualTheaterState by viewModel.performanceTheater.bilingualTheater.state.collectAsStateWithLifecycle()
  val realityLockState by viewModel.spatialImmersion.realityLock.state.collectAsStateWithLifecycle()
  val deskWindow3DState by viewModel.spatialImmersion.deskWindow3D.state.collectAsStateWithLifecycle()
  val quietPulseState by viewModel.spatialImmersion.quietPulse.state.collectAsStateWithLifecycle()
  var showCozyActivities by rememberSaveable { mutableStateOf(false) }
  ModalBottomSheet(
    onDismissRequest = { viewModel.setStudioSheetOpen(false) },
    sheetState = sheetState,
    containerColor = MaterialTheme.colorScheme.surfaceContainerHigh.copy(alpha = 0.96f),
    contentColor = MaterialTheme.colorScheme.onSurface,
    scrimColor = Color.Transparent
  ) {
    StudioBottomSheetShell(
      state = state,
      showCozyActivities = showCozyActivities,
      onToggleCozyActivities = { showCozyActivities = !showCozyActivities },
      onSelectTab = {
        showCozyActivities = false
        viewModel.setStudioSheetOpen(true, it)
      },
      onDismissBanner = viewModel::dismissStatusBanner,
      onClose = { viewModel.setStudioSheetOpen(false) }
    ) {
      if (showCozyActivities) {
        CozyActivitiesSheet(
          activityState = cozyState,
          onSelectActivityTab = viewModel.cozyActivities::selectActivityTab,
          onStartTriviaBlitz = { viewModel.cozyActivities.startTriviaBlitz() },
          onSubmitTriviaAnswer = viewModel.cozyActivities::submitTriviaAnswer,
          onStartRpsMatch = { viewModel.cozyActivities.startRpsMatch() },
          onPlayRpsMove = { viewModel.cozyActivities.playRpsMove(it) },
          onBackToStudio = { showCozyActivities = false },
          onTickTriviaSecond = { viewModel.cozyActivities.tickTriviaSecond() },
          interactivePlayState = interactivePlayState,
          isArDeskMode = state.settings.environmentPreset == "AR Desk Mode",
          onSelectToy = viewModel.interactivePlay::selectToy,
          onSelectProp = viewModel.interactivePlay::selectHandProp,
          onToggleMotionSensors = viewModel.interactivePlay::setMotionSensorsEnabled,
          onToggleHaptics = viewModel.interactivePlay::setHapticsEnabled,
          onToggleGestureMirror = onRequestGestureMirrorToggle,
          onCancelArWalk = viewModel.interactivePlay::cancelArWalk,
          onRequestArDeskMode = onRequestArDeskMode
        )
      } else when (state.selectedStudioTab) {
        0 -> StudioAvatarTab(
          state = state,
          onUpdateBody = viewModel::updateBodyProportion,
          onResetBody = viewModel::resetBodyProportions,
          onSwitchBundledModel = viewModel::switchBundledModel,
          onPickCustomModel = onPickCustomModel,
          onUpdateSettings = viewModel::updateSettings,
          onSelectEnvironmentPreset = { preset ->
            if (preset == "AR Desk Mode") {
              onRequestArDeskMode(true)
            } else {
              viewModel.setEnvironmentPreset(preset)
            }
          },
          onSelectWorkPeriod = viewModel::setWorkPeriod,
          onSelectWeatherPreset = viewModel::setWeatherPreset,
          onSelectActivity = viewModel::setActivity,
          onSelectRenderStyle = viewModel::setAvatarRenderStyle,
          onSelectRoomStage = viewModel::setRoomStage,
          onRoomRealismBlendChanged = viewModel::setRoomRealismBlend,
          onPickGaussianSplat = onPickGaussianSplat,
          wardrobeState = wardrobeState,
          onSelectFabricPreset = viewModel.wardrobe::selectFabricPreset,
          onSelectWeaveMode = viewModel.wardrobe::setWeaveMode,
          onSelectPrimaryTint = viewModel.wardrobe::setPrimaryTintHex,
          onSelectAccentTint = viewModel.wardrobe::setAccentTintHex,
          onRoughnessChanged = viewModel.wardrobe::setRoughness,
          onSheenChanged = viewModel.wardrobe::setSheen,
          onMetallicTrimChanged = viewModel.wardrobe::setMetallicTrim,
          onResetFabric = viewModel.wardrobe::resetFabricProfile,
          onSelectBuiltInAccessory = viewModel.wardrobe::selectBuiltInAccessory,
          onPickCustomAccessoryGlb = onPickCustomAccessoryGlb,
          onClearModularSlot = viewModel.wardrobe::clearModularSlot,
          onToggleDeskChairColliders = viewModel.wardrobe::setDeskChairCollidersEnabled,
          lookDevLabState = lookDevLabState,
          onSelectLookDevPreset = viewModel.lookDevLab::selectPreset,
          onUpdateLookDevProfile = viewModel.lookDevLab::updateProfile,
          onRebakeFaceSdf = viewModel.lookDevLab::rebakeFaceSdf,
          onResetLookDevLab = viewModel.lookDevLab::resetToCalibrated,
          onSelectLumenMirrorTier = viewModel.lookDevLab::setLumenMirrorTier,
          moodWeatherState = moodWeatherState,
          onToggleMoodWeatherAuto = viewModel.moodWeather::setAutoEnabled,
          onToggleMoodWeatherLock = { viewModel.moodWeather.setManualStageLock(it) },
          onPreviewMoodAtmosphere = { viewModel.moodWeather.previewPreset(it) },
          onMoodWeatherIntensityChanged = viewModel.moodWeather::setIntensityScale,
          realityLockState = realityLockState,
          onToggleRealityLockMaster = viewModel.spatialImmersion.realityLock::setMasterEnabled,
          onSelectRealityLockLightSource = viewModel.spatialImmersion.realityLock::setLightSource,
          onRealityLockStrengthChanged = viewModel.spatialImmersion.realityLock::setChameleonStrength,
          onRealityLockKelvinChanged = viewModel.spatialImmersion.realityLock::setManualKelvin,
          onSelectRealityLockAcousticPreset = viewModel.spatialImmersion.realityLock::setAcousticPreset,
          onRealityLockWetScaleChanged = viewModel.spatialImmersion.realityLock::setAcousticsWetScale,
          onToggleRealityLockLanSync = viewModel.spatialImmersion.realityLock::setLanScalarSyncEnabled,
          deskWindow3DState = deskWindow3DState,
          onToggleDeskWindow3DEnabled = viewModel.spatialImmersion.deskWindow3D::setEnabled,
          onSelectDeskWindow3DMode = viewModel.spatialImmersion.deskWindow3D::selectMode,
          onSelectDeskWindow3DInputSource = viewModel.spatialImmersion.deskWindow3D::selectInputSource,
          onDeskWindow3DDepthChanged = viewModel.spatialImmersion.deskWindow3D::setDepthStrength,
          onDeskWindow3DIpdChanged = viewModel.spatialImmersion.deskWindow3D::setComfortIpdMm,
          onRecenterDeskWindow3D = viewModel.spatialImmersion.deskWindow3D::recenterNeutral
        )
        1 -> StudioRigTab(
          state = state,
          onSelectEmotion = viewModel::setEmotion,
          onSelectGesture = { viewModel.setGesture(it, 3.5f) },
          onTriggerViseme = viewModel::triggerManualViseme,
          onToggleAutoTalk = viewModel::toggleSpeakingLoop,
          flowGuardianState = flowGuardianState,
          onToggleFlowArmed = viewModel.wellnessSafety.flowGuardian::setArmed,
          onFlowManualOverride = viewModel.wellnessSafety.flowGuardian::setManualShieldOverride,
          onReleaseFlowShield = viewModel.wellnessSafety.flowGuardian::releaseShield,
          onToggleFlowSoftenSoundscape = viewModel.wellnessSafety.flowGuardian::setAutoSoftenSoundscape,
          onToggleFlowAutoSipTea = viewModel.wellnessSafety.flowGuardian::setAutoSipTeaOnRecovery,
          onAddFlowAllowlist = viewModel.wellnessSafety.flowGuardian::addAllowlistedProcess,
          onRemoveFlowAllowlist = viewModel.wellnessSafety.flowGuardian::removeAllowlistedProcess
        )
        2 -> StudioNanoTab(
          state = state,
          onRefreshNano = viewModel::refreshGeminiNanoStatus,
          onExtractMemoryNano = viewModel::extractMemoryFromChatWithNano,
          onRemoveMemory = viewModel::removePinnedMemory,
          onAddMemory = viewModel::addPinnedMemory,
          onUpdateSettings = viewModel::updateSettings,
          onClearChat = viewModel::clearChatHistory,
          onToggleReminder = viewModel::toggleAssistantReminder,
          onDeleteReminder = viewModel::deleteAssistantReminder,
          onDeleteQuickNote = viewModel::deleteAssistantQuickNote,
          onUndoAssistantAction = viewModel::undoAssistantAction,
          onUndoLastAssistantAction = viewModel::undoLastAssistantAction,
          onToggleEcoLongevity = viewModel::setEcoLongevityMode,
          lanternGuardrailsState = lanternGuardrailsState,
          onToggleLanternEnabled = viewModel.wellnessSafety.lanternGuardrails::setEnabled,
          onSelectLanternPosture = viewModel.wellnessSafety.lanternGuardrails::setPosture,
          onToggleLanternAntiManipulation = viewModel.wellnessSafety.lanternGuardrails::setAntiManipulationAudit,
          onToggleLanternHumanCompass = viewModel.wellnessSafety.lanternGuardrails::setHumanConnectionCompass,
          onToggleLanternLocalReflection = viewModel.wellnessSafety.lanternGuardrails::setLocalReflectionPass,
          onToggleLanternSnooze = viewModel.wellnessSafety.lanternGuardrails::toggleSnooze60m,
          onCycleLanternQuietHours = viewModel.wellnessSafety.lanternGuardrails::cycleQuietHours,
          onAdjustLanternMarathon = viewModel.wellnessSafety.lanternGuardrails::adjustMarathonMinutes,
          onRecordLanternBreak = viewModel.wellnessSafety.lanternGuardrails::recordBreakTaken,
          onRecordLanternReachedOut = viewModel.wellnessSafety.lanternGuardrails::recordReachedOutToHuman,
          onClearLanternAuditLog = viewModel.wellnessSafety.lanternGuardrails::clearAuditLog,
          gentleSenseState = gentleSenseState,
          onToggleGentleMasterOptIn = viewModel.wellnessSafety.gentleSense::setMasterOptIn,
          onToggleGentleVocalProsody = viewModel.wellnessSafety.gentleSense::setVocalProsodyEnabled,
          onToggleGentleCadenceTimestamps = viewModel.wellnessSafety.gentleSense::setCadenceTimestampsEnabled,
          onToggleGentleFeedMoodWeather = viewModel.wellnessSafety.gentleSense::setFeedMoodWeatherEnabled,
          onToggleGentleBreakNudges = viewModel.wellnessSafety.gentleSense::setGentleBreakNudgesEnabled,
          onSelectGentleProfile = viewModel.wellnessSafety.gentleSense::setSensitivityProfile,
          onPurgeGentleRam = viewModel.wellnessSafety.gentleSense::purgeRamBuffers,
          onCalibrateGentleBaseline = viewModel.wellnessSafety.gentleSense::calibrateBaselineFromCurrentRam
        )
        3 -> StudioSoundStoryDanceTab(
          state = state,
          onToggleSoundscapePlay = viewModel::toggleSoundscapePlayPause,
          onSelectSoundscapeTrack = viewModel::selectSoundscapeTrack,
          onSoundscapeMasterVolume = viewModel::setSoundscapeMasterVolume,
          onSoundscapeAmbient = viewModel::setSoundscapeAmbientVolumes,
          onStartStoryEpisode = { ep ->
            viewModel.setStudioSheetOpen(false)
            viewModel.startStoryEpisode(ep)
          },
          onStartTimeOfDayStory = {
            viewModel.setStudioSheetOpen(false)
            viewModel.startTimeOfDayStory()
          },
          onStartResearchArc = {
            viewModel.setStudioSheetOpen(false)
            viewModel.startOrResumeResearchArc()
          },
          onImportVrmaDance = onPickVrmaDance,
          onPlayVrmaDance = viewModel::playVrmaDance,
          onStopVrmaDance = viewModel::stopVrmaDance,
          onVrmaDanceSpeed = viewModel::setVrmaDanceSpeed,
          onDeleteVrmaDance = viewModel::deleteVrmaDance,
          onStartDancePractice = {
            viewModel.setStudioSheetOpen(false)
            viewModel.startDancePractice()
          },
          onStopDancePractice = viewModel::stopDancePractice,
          onToggleDanceMirror = viewModel::setDanceMirror,
          onSelectPracticeTempo = viewModel::setPracticeTempo,
          onStartSinging = viewModel::startSinging,
          onStopSinging = viewModel::stopSinging,
          singingV2State = singingV2State,
          onSelectHarmonyVoices = viewModel.performanceTheater.singingV2::setHarmonyVoices,
          onSelectHarmonyInterval = viewModel.performanceTheater.singingV2::setHarmonyInterval,
          onSelectTimbrePreset = viewModel.performanceTheater.singingV2::setTimbrePreset,
          onToggleDuetCoach = viewModel.performanceTheater.singingV2::setDuetCoachOptIn,
          onSelectDuetTarget = viewModel.performanceTheater.singingV2::setDuetHarmonyTarget,
          anniversaryStatuses = scrapbookState.episodeStatuses,
          onPlayAnniversaryEpisode = { epId ->
            if (viewModel.scrapbook.playAnniversaryEpisode(epId)) {
              viewModel.setStudioSheetOpen(false)
            }
          },
          sleepSanctuaryState = sleepSanctuaryState,
          onSleepStartStop = {
            if (sleepSanctuaryState.isActive) {
              viewModel.wellnessSafety.sleepSanctuary.stopSanctuary(restorePreviousActivity = true)
            } else {
              viewModel.wellnessSafety.sleepSanctuary.startSanctuary()
              viewModel.setStudioSheetOpen(false)
            }
          },
          onSleepFadeNow = viewModel.wellnessSafety.sleepSanctuary::triggerFadeNow,
          onSleepTapPace = { viewModel.wellnessSafety.sleepSanctuary.recordManualBreathTap() },
          onSleepSelectPreset = viewModel.wellnessSafety.sleepSanctuary::setPreset,
          onSleepSelectTimerMinutes = viewModel.wellnessSafety.sleepSanctuary::setTimerMinutes,
          onSleepToggleMicPace = viewModel.wellnessSafety.sleepSanctuary::setAllowMicPacedBreathing,
          onSleepToggleHealthConnect = viewModel.wellnessSafety.sleepSanctuary::setAllowHealthConnectHrv,
          onSleepToggleLanRelay = viewModel.wellnessSafety.sleepSanctuary::setAllowLanHrvRelay,
          onSleepToggleNightDim = viewModel.wellnessSafety.sleepSanctuary::setSoftenNightLamp,
          onSleepPurgeRam = viewModel.wellnessSafety.sleepSanctuary::purgeRamBuffers
        )
        4 -> StudioLanSyncTab(
          state = state,
          onLanSyncUriChanged = viewModel::updateLanSyncUriDraft,
          onPerformLanSync = { viewModel.performLanSync() },
          meshState = lanMeshState,
          onToggleAutoMesh = viewModel.lanSyncDelegate::setAutoMeshEnabled,
          onTogglePeerBinarySync = viewModel.lanSyncDelegate::setPeerBinarySyncEnabled,
          onSyncPairedPeerNow = viewModel.lanSyncDelegate::syncPairedPeerNow,
          onRevokePeer = viewModel.lanSyncDelegate::revokePeer,
          quietPulseState = quietPulseState,
          onToggleQuietPulseEnabled = viewModel.spatialImmersion.quietPulse::setEnabled,
          onToggleQuietPulseVolumeShortcut = viewModel.spatialImmersion.quietPulse::setVolumeShortcutEnabled,
          onToggleQuietPulsePomodoroHaptics = viewModel.spatialImmersion.quietPulse::setPomodoroHapticSyncEnabled,
          onToggleQuietPulseAsmrBreathHaptics = viewModel.spatialImmersion.quietPulse::setAsmrBreathHapticEnabled,
          onQuietPulseIntensityChanged = viewModel.spatialImmersion.quietPulse::setHapticIntensity,
          onSelectQuietPulseVolumeAction = viewModel.spatialImmersion.quietPulse::setVolumeDoubleTapAction,
          onTestQuietPulseHeartbeat = { viewModel.spatialImmersion.quietPulse.playTestPulse(com.joyfulpascal.companion.ai.QuietPulsePatternKind.SOFT_HEARTBEAT) },
          onSendQuietPulseBookmark = { viewModel.spatialImmersion.quietPulse.sendPhoneAction(com.joyfulpascal.companion.ai.QuietPulseActionKind.SAVE_QUIET_BOOKMARK) },
          onSendQuietPulseCheckIn = { viewModel.spatialImmersion.quietPulse.sendPhoneAction(com.joyfulpascal.companion.ai.QuietPulseActionKind.SILENT_CHECK_IN) }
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
          onStartGroupDance = {
            viewModel.setStudioSheetOpen(false)
            viewModel.startGroupDance()
          },
          onStopGroupDance = viewModel::stopGroupDance,
          liveConcertState = liveConcertState,
          onSendConcertCommand = viewModel.performanceTheater.liveConcert::sendCommand,
          onPollConcertStatus = viewModel.performanceTheater.liveConcert::pollDesktopStatus
        )
        6 -> StudioStudyCoachTab(
          state = state,
          onPickStudyImage = onPickStudyImage,
          onClearStudyImage = viewModel::clearAttachedStudyImage,
          onAskImageInChat = { prompt ->
            viewModel.setStudioSheetOpen(false)
            viewModel.setChatExpanded(true)
            if (prompt.isNotBlank()) viewModel.sendMessage(prompt)
          },
          onImportStudyDoc = onPickStudyDoc,
          onRemoveStudyDoc = viewModel::removeStudyDocument,
          onToggleRagChatContext = viewModel::toggleRagChatContext,
          onAskRagQuestion = viewModel::askRagQuestion,
          onSummarizeRagDoc = viewModel::summarizeRagDocument,
          onGenerateRagQuiz = viewModel::generateRagQuiz,
          onRevealRagQuizAnswer = viewModel::revealRagQuizAnswer,
          onRecordRagQuizAttempt = viewModel::recordRagQuizAttempt,
          onRateRagQuizCard = viewModel::reviewRagQuizCard,
          vaultState = studyVaultState,
          onDrillWeakConcept = viewModel.studyCoachDelegate::drillWeakConcept,
          debateState = debateState,
          onSelectDebatePartner = { preset -> viewModel.debate.setPartnerPreset(preset) },
          onToggleDebateBoard = viewModel.debate::setBoardVisibleOnDesk,
          onStartDebate = { topic ->
            viewModel.setStudioSheetOpen(false)
            viewModel.debate.startDebate(topic)
          },
          onResumeLiveDebate = {
            viewModel.setStudioSheetOpen(false)
            viewModel.debate.resumeLiveDebate()
          },
          onDeleteDebateTakeaway = viewModel.debate::deleteTakeaway,
          theaterState = bilingualTheaterState,
          onOpenRoleplayTheater = {
            viewModel.setStudioSheetOpen(false)
            viewModel.performanceTheater.bilingualTheater.setMode(com.joyfulpascal.companion.ai.BilingualTheaterMode.Roleplay)
          },
          onOpenLyricShadowTheater = {
            viewModel.setStudioSheetOpen(false)
            viewModel.performanceTheater.bilingualTheater.setMode(com.joyfulpascal.companion.ai.BilingualTheaterMode.LyricShadow)
          },
          onDrillDueTheaterFsrs = {
            viewModel.setStudioSheetOpen(false)
            viewModel.performanceTheater.bilingualTheater.drillNextDueFsrsPhrase()
          }
        )
        7 -> StudioPhotoDiaryTab(
          state = state,
          onTogglePoseFreeze = viewModel::setPoseFrozen,
          onSnapPhoto = viewModel::snapPhotoDiaryEntry,
          onDeletePhoto = viewModel::deletePhotoDiaryEntry,
          loadDecryptedImageBytes = viewModel::loadPhotoDiaryBitmapBytes,
          photoWallState = photoWallState,
          onFramePhoto = { entryId, memId -> viewModel.photoWall.framePhotoOnDesk(entryId, memoryBlockId = memId) },
          onClearFramedPhoto = viewModel.photoWall::clearFramedPhoto,
          onRecallPhoto = { entryId -> viewModel.photoWall.recollectMemory(slotKind = "WallArtFrame", explicitEntryId = entryId) },
          onRecallKeepsake = { viewModel.photoWall.recollectMemory(slotKind = "DeskKeepsake") },
          onSelectKeepsake = viewModel.photoWall::selectKeepsake,
          onSelectTeacupStyle = viewModel.photoWall::selectTeacupStyle,
          onDismissMilestoneOffer = viewModel.photoWall::dismissPendingOffer,
          scrapbookState = scrapbookState,
          onAutoCurateScrapbookDraft = { viewModel.scrapbook.autoCuratePreviewDraft() },
          onSelectScrapbookChapter = viewModel.scrapbook::selectChapter,
          onSaveApproveScrapbookChapter = { cid, t, s -> viewModel.scrapbook.saveChapterPreview(cid, t, s, approvedForEpisodes = true) },
          onRedactScrapbookChapter = { cid -> viewModel.scrapbook.excludeOrDeleteChapter(cid, deleteTombstone = false, redactLinkedMemories = true) },
          onDeleteScrapbookChapter = { cid -> viewModel.scrapbook.excludeOrDeleteChapter(cid, deleteTombstone = true, redactLinkedMemories = false) },
          onFrameScrapbookChapter = viewModel.scrapbook::frameChapterPhotoOnDesk,
          onPlayAnniversaryEpisode = { epId ->
            if (viewModel.scrapbook.playAnniversaryEpisode(epId)) {
              viewModel.setStudioSheetOpen(false)
            }
          },
          cinemaState = cinemaState,
          onCinemaScrubBeat = viewModel.cinemaStudio::scrubBeat,
          onCinemaStopPreview = viewModel.cinemaStudio::stopPreview,
          onCinemaAddKeyframe = viewModel.cinemaStudio::addKeyframeAtPlayhead,
          onCinemaDeleteKeyframe = viewModel.cinemaStudio::deleteNearestKeyframe,
          onCinemaAddCue = viewModel.cinemaStudio::addQuickCueAtPlayhead,
          onCinemaCycleResolution = viewModel.cinemaStudio::cycleExportResolution,
          onCinemaCycleCodec = viewModel.cinemaStudio::cycleExportCodec,
          onCinemaToggleHdr10 = viewModel.cinemaStudio::toggleHdr10,
          onCinemaSelectAspect = viewModel.cinemaStudio::selectAspectPreset,
          onCinemaToggleBrackets = viewModel.cinemaStudio::toggleBracketCount,
          onCaptureHdrBurst = { viewModel.cinemaStudio.startHdrBurstCapture() }
        )
        8 -> StudioCreatorPacksTab(
          state = state,
          onImportCreatorPack = onPickCreatorPack,
          onSelectVoicePack = viewModel::selectVoicePack,
          onApplyCreatorPack = viewModel::applyCreatorPack,
          onRemoveCreatorPack = viewModel::removeCreatorPack
        )
      }
    }
  }
}

@Composable
fun StudioBottomSheetShell(
  state: CompanionUiState,
  onSelectTab: (Int) -> Unit,
  onDismissBanner: () -> Unit,
  onClose: () -> Unit,
  showCozyActivities: Boolean = false,
  onToggleCozyActivities: () -> Unit = {},
  content: @Composable () -> Unit
) {
  val activeMode = StudioWorkspaceMode.fromTabIndex(state.selectedStudioTab)
  val modeTabs = activeMode.tabs
  val localSelectedIdx = activeMode.localTabPosition(state.selectedStudioTab)
  val assistantVaultCount = state.assistantReminders.size + state.assistantQuickNotes.size
  val targetHeightFraction by animateFloatAsState(
    targetValue = if (!showCozyActivities && activeMode == StudioWorkspaceMode.COMPANION && state.selectedStudioTab <= 1) 0.54f else 0.80f,
    animationSpec = tween(durationMillis = 220),
    label = "studioSheetHeight"
  )
  Column(
    modifier = Modifier
      .fillMaxWidth()
      .fillMaxHeight(targetHeightFraction)
      .padding(horizontal = 16.dp)
      .padding(bottom = 24.dp)
  ) {
    Row(
      modifier = Modifier.fillMaxWidth(),
      horizontalArrangement = Arrangement.SpaceBetween,
      verticalAlignment = Alignment.CenterVertically
    ) {
      Column(modifier = Modifier.weight(1f)) {
        Text(
          text = activeMode.headerTitle,
          color = MintAccent,
          fontSize = 16.sp,
          fontWeight = FontWeight.Bold
        )
        Text(
          text = activeMode.subtitle,
          color = TextMuted,
          fontSize = 11.sp,
          maxLines = 1,
          overflow = TextOverflow.Ellipsis
        )
      }
      Surface(
        color = if (showCozyActivities) RoyalBlue else Color(0xFF17223B),
        shape = RoundedCornerShape(999.dp),
        border = BorderStroke(1.dp, if (showCozyActivities) MintAccent else MintAccent.copy(alpha = 0.45f)),
        modifier = Modifier
          .defaultMinSize(minHeight = 48.dp)
          .clip(RoundedCornerShape(999.dp))
          .clickable(role = Role.Button, onClick = onToggleCozyActivities)
          .semantics { contentDescription = "Toggle Cozy Play-Together Activities" }
      ) {
        Box(
          contentAlignment = Alignment.Center,
          modifier = Modifier.padding(horizontal = 12.dp, vertical = 6.dp)
        ) {
          Text(
            text = if (showCozyActivities) "Studio" else "Play",
            color = if (showCozyActivities) Color.White else MintAccent,
            fontSize = 11.5.sp,
            fontWeight = FontWeight.Bold
          )
        }
      }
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

    if (!showCozyActivities) {
      // Tier 1: Clean 3-Mode Workspace Switcher (Assistant | Companion | Creative)
      Surface(
        color = Color(0xFF0E172A),
        shape = RoundedCornerShape(14.dp),
        border = BorderStroke(1.dp, Color(0xFF233554)),
        modifier = Modifier
          .fillMaxWidth()
          .padding(bottom = 8.dp)
      ) {
        Row(
          modifier = Modifier
            .fillMaxWidth()
            .padding(4.dp),
          horizontalArrangement = Arrangement.spacedBy(4.dp)
        ) {
          StudioWorkspaceMode.entries.forEach { mode ->
            val selected = mode == activeMode
            val badgeSuffix = if (mode == StudioWorkspaceMode.ASSISTANT && assistantVaultCount > 0) {
              " ($assistantVaultCount)"
            } else {
              ""
            }
            Box(
              contentAlignment = Alignment.Center,
              modifier = Modifier
                .weight(1f)
                .defaultMinSize(minHeight = 36.dp)
                .clip(RoundedCornerShape(10.dp))
                .background(if (selected) RoyalBlue.copy(alpha = 0.88f) else Color.Transparent)
                .clickable(role = Role.Tab) {
                  if (!selected) onSelectTab(mode.defaultTabIndex)
                }
                .padding(horizontal = 8.dp, vertical = 6.dp)
            ) {
              Text(
                text = "${mode.shortLabel}$badgeSuffix",
                color = if (selected) Color.White else TextPrimary.copy(alpha = 0.78f),
                fontSize = 12.sp,
                fontWeight = if (selected) FontWeight.Bold else FontWeight.Medium,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
              )
            }
          }
        }
      }

      // Tier 2: 3 Contextual Sub-Tabs for the active mode (fits cleanly without horizontal scrolling)
      SecondaryTabRow(
        selectedTabIndex = localSelectedIdx,
        containerColor = Color(0xFF17223B),
        contentColor = MintAccent,
        modifier = Modifier.clip(RoundedCornerShape(12.dp))
      ) {
        modeTabs.forEachIndexed { idx, modeTab ->
          Tab(
            selected = localSelectedIdx == idx,
            onClick = { onSelectTab(modeTab.tabIndex) },
            text = {
              Text(
                text = modeTab.label,
                fontSize = 11.5.sp,
                fontWeight = if (localSelectedIdx == idx) FontWeight.Bold else FontWeight.Medium,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
              )
            }
          )
        }
      }
    }

    Spacer(modifier = Modifier.height(14.dp))

    val tabScrollState = key(state.selectedStudioTab) { rememberScrollState() }
    Column(
      modifier = Modifier
        .fillMaxWidth()
        .weight(1f)
        .imePadding()
        .verticalScroll(tabScrollState),
      verticalArrangement = Arrangement.spacedBy(14.dp)
    ) {
      content()
    }
  }
}
