package com.joyfulpascal.companion.ui.components

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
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
import androidx.compose.material3.SecondaryScrollableTabRow
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.main.MainScreenViewModel
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.TextMuted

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
  onPickCreatorPack: () -> Unit = {}
) {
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
          onPickGaussianSplat = onPickGaussianSplat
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
          onClearChat = viewModel::clearChatHistory,
          onToggleReminder = viewModel::toggleAssistantReminder,
          onDeleteReminder = viewModel::deleteAssistantReminder,
          onDeleteQuickNote = viewModel::deleteAssistantQuickNote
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
          onStopSinging = viewModel::stopSinging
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
          onStartGroupDance = {
            viewModel.setStudioSheetOpen(false)
            viewModel.startGroupDance()
          },
          onStopGroupDance = viewModel::stopGroupDance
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
          onRecordRagQuizAttempt = viewModel::recordRagQuizAttempt
        )
        7 -> StudioPhotoDiaryTab(
          state = state,
          onTogglePoseFreeze = viewModel::setPoseFrozen,
          onSnapPhoto = viewModel::snapPhotoDiaryEntry,
          onDeletePhoto = viewModel::deletePhotoDiaryEntry,
          loadDecryptedImageBytes = viewModel::loadPhotoDiaryBitmapBytes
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
  content: @Composable () -> Unit
) {
  val tabs = listOf(
    "1. Body & 3D Model",
    "2. Expressions & Rig",
    "3. Nano & Memory",
    "4. Sound, Story & Dance",
    "5. LAN Sync",
    "6. Squad & Group",
    "7. Study & Vision",
    "8. Photo Diary",
    "9. Creator & Packs"
  )
  val targetHeightFraction by animateFloatAsState(
    targetValue = if (state.selectedStudioTab >= 2) 0.78f else 0.50f,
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
      selectedTabIndex = state.selectedStudioTab.coerceIn(0, tabs.lastIndex),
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
