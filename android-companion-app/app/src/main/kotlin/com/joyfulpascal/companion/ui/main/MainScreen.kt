package com.joyfulpascal.companion.ui.main

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.Send
import androidx.compose.material.icons.automirrored.filled.VolumeOff
import androidx.compose.material.icons.automirrored.filled.VolumeUp
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.AutoAwesome
import androidx.compose.material.icons.filled.AutoStories
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.DeleteOutline
import androidx.compose.material.icons.filled.ExpandLess
import androidx.compose.material.icons.filled.ExpandMore
import androidx.compose.material.icons.filled.FolderOpen
import androidx.compose.material.icons.filled.Headphones
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.MicOff
import androidx.compose.material.icons.filled.MusicNote
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Psychology
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material.icons.filled.Sync
import androidx.compose.material.icons.filled.Tune
import androidx.compose.material.icons.filled.Visibility
import androidx.compose.material.icons.filled.VisibilityOff
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.SecondaryScrollableTabRow
import androidx.compose.material3.SecondaryTabRow
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewmodel.compose.viewModel
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.MessageRole
import com.joyfulpascal.companion.data.NanoStatus
import com.joyfulpascal.companion.ui.components.ArCameraPreview
import com.joyfulpascal.companion.ui.components.VrmWebViewViewport
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import com.joyfulpascal.companion.ui.theme.GlassBg
import com.joyfulpascal.companion.ui.theme.GlassBorder
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import java.util.Locale
import kotlinx.coroutines.delay

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun MainScreen(
  viewModel: MainScreenViewModel = viewModel()
) {
  val state by viewModel.uiState.collectAsStateWithLifecycle()
  val context = LocalContext.current
  val focusManager = LocalFocusManager.current
  val listState = rememberLazyListState()

  // Auto-scroll chat list: animate only on new messages; instant scroll during token streaming to prevent 120Hz LTPO stutter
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

  // Runtime permission launcher for Microphone (RECORD_AUDIO)
  val micPermissionLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.RequestPermission()
  ) { granted ->
    if (granted) {
      viewModel.toggleVoiceListening()
    } else {
      viewModel.onMicPermissionDenied()
    }
  }

  // System document picker for custom .vrm / .glb files on Pixel 10 Pro XL storage
  val modelFilePickerLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.OpenDocument()
  ) { uri ->
    if (uri != null) {
      viewModel.loadCustomModelFromUri(uri)
    }
  }

  val vrmaFilePickerLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.OpenDocument()
  ) { uri ->
    if (uri != null) {
      viewModel.importVrmaDanceFromUri(uri)
    }
  }

  // Runtime permission launcher for Camera (AR Desk Mode)
  val cameraPermissionLauncher = rememberLauncherForActivityResult(
    contract = ActivityResultContracts.RequestPermission()
  ) { granted ->
    if (granted) {
      viewModel.setEnvironmentPreset("AR Desk Mode")
    } else {
      viewModel.onCameraPermissionDenied()
    }
  }

  val isArDeskMode = state.settings.environmentPreset == "AR Desk Mode"

  Box(modifier = Modifier.fillMaxSize()) {
    // 0. AR Camera Pass-Through Layer (behind transparent 3D Viewport)
    if (isArDeskMode) {
      ArCameraPreview(
        isArActive = true,
        onCameraActiveChanged = viewModel::setCameraActive,
        onCameraError = {
          viewModel.onCameraPermissionDenied()
        },
        modifier = Modifier.fillMaxSize()
      )
    }

    // 1. Base Layer: Full-Screen 60-120Hz Three.js + @pixiv/three-vrm 3D Viewport
    VrmWebViewViewport(
      controller = viewModel.viewportController,
      onModelLoaded = viewModel::onModelLoaded,
      onModelError = viewModel::onModelError,
      onAvatarTouched = viewModel::onAvatarTouched,
      modifier = Modifier.fillMaxSize(),
      isTransparent = isArDeskMode
    )

    // 2 & 3. Top Floating HUD Bar + Bottom Glassmorphic Companion Chat / Pure Avatar Subtitle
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

        // Active Avatar Rig Telemetry & Touch Hint Strip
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
            onMicClick = {
              val hasPerm = ContextCompat.checkSelfPermission(
                context,
                Manifest.permission.RECORD_AUDIO
              ) == PackageManager.PERMISSION_GRANTED
              if (hasPerm) viewModel.toggleVoiceListening()
              else micPermissionLauncher.launch(Manifest.permission.RECORD_AUDIO)
            },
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
            onMicClick = {
              val hasPerm = ContextCompat.checkSelfPermission(
                context,
                Manifest.permission.RECORD_AUDIO
              ) == PackageManager.PERMISSION_GRANTED
              if (hasPerm) viewModel.toggleVoiceListening()
              else micPermissionLauncher.launch(Manifest.permission.RECORD_AUDIO)
            },
            onToggleTts = viewModel::toggleTtsEnabled
          )
        }
      }
    }

    // 4. Slide-Out 3-Tab Studio & Gemini Nano Customization Bottom Sheet
    if (state.isStudioSheetOpen) {
      val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = false)
      ModalBottomSheet(
        onDismissRequest = { viewModel.setStudioSheetOpen(false) },
        sheetState = sheetState,
        containerColor = MaterialTheme.colorScheme.surfaceContainerHigh.copy(alpha = 0.96f),
        contentColor = MaterialTheme.colorScheme.onSurface,
        scrimColor = Color.Transparent
      ) {
        StudioBottomSheetContent(
          state = state,
          onSelectTab = { viewModel.setStudioSheetOpen(true, it) },
          onUpdateBody = viewModel::updateBodyProportion,
          onResetBody = viewModel::resetBodyProportions,
          onSwitchBundledModel = viewModel::switchBundledModel,
          onPickCustomModel = {
            modelFilePickerLauncher.launch(arrayOf("*/*"))
          },
          onSelectEmotion = viewModel::setEmotion,
          onSelectGesture = { viewModel.setGesture(it, 3.5f) },
          onTriggerViseme = viewModel::triggerManualViseme,
          onToggleAutoTalk = viewModel::toggleSpeakingLoop,
          onUpdateSettings = viewModel::updateSettings,
          onSelectEnvironmentPreset = { preset ->
            if (preset == "AR Desk Mode") {
              val hasCameraPerm = ContextCompat.checkSelfPermission(
                context,
                Manifest.permission.CAMERA
              ) == PackageManager.PERMISSION_GRANTED
              if (hasCameraPerm) {
                viewModel.setEnvironmentPreset("AR Desk Mode")
              } else {
                cameraPermissionLauncher.launch(Manifest.permission.CAMERA)
              }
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
          onAddMemory = viewModel::addPinnedMemory,
          onRemoveMemory = viewModel::removePinnedMemory,
          onExtractMemoryNano = viewModel::extractMemoryFromChatWithNano,
          onClearChat = viewModel::clearChatHistory,
          onRefreshNano = viewModel::refreshGeminiNanoStatus,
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
          onDeleteVrmaDance = viewModel::deleteVrmaDance,
          onLanSyncUriChanged = viewModel::updateLanSyncUriDraft,
          onPerformLanSync = { viewModel.performLanSync() },
          onDismissBanner = viewModel::dismissStatusBanner,
          onClose = { viewModel.setStudioSheetOpen(false) }
        )
      }
    }
  }
}

@Composable
private fun TopHudBar(
  state: CompanionUiState,
  onRefreshNano: () -> Unit,
  onSelectCamera: (String) -> Unit,
  onTogglePureAvatar: () -> Unit,
  onOpenStudio: () -> Unit
) {
  Surface(
    color = GlassBg,
    shape = RoundedCornerShape(18.dp),
    border = BorderStroke(1.dp, GlassBorder),
    modifier = Modifier.fillMaxWidth()
  ) {
    Column(
      modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp),
      verticalArrangement = Arrangement.spacedBy(6.dp)
    ) {
      Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween
      ) {
        // Gemini Nano AICore Status Pill
        val (dotColor, statusText) = when (val ns = state.nanoStatus) {
          is NanoStatus.Available -> Color(0xFF34D399) to "Gemini Nano Ready • AICore NPU"
          is NanoStatus.Generating -> Color(0xFF38BDF8) to "Nano Streaming (${ns.tokensGenerated} tok)"
          is NanoStatus.Checking -> Color(0xFFFBBF24) to "Checking Pixel AICore..."
          is NanoStatus.Downloadable -> Color(0xFFFBBF24) to "Nano Downloadable via AICore"
          is NanoStatus.Downloading -> {
            val mb = ns.bytesDownloaded / (1024f * 1024f)
            Color(0xFF60A5FA) to String.format(Locale.US, "Downloading Nano (%.1f MB)", mb)
          }
          is NanoStatus.Unavailable -> Color(0xFFF59E0B) to "AICore Standby • Local Persona"
        }

        Row(
          verticalAlignment = Alignment.CenterVertically,
          modifier = Modifier
            .weight(1f, fill = false)
            .defaultMinSize(minHeight = 48.dp)
            .clip(RoundedCornerShape(999.dp))
            .background(Color(0xFF0B1120))
            .border(1.dp, dotColor.copy(alpha = 0.5f), RoundedCornerShape(999.dp))
            .clickable(
              role = Role.Button,
              onClickLabel = "Refresh Google AICore Status",
              onClick = onRefreshNano
            )
            .padding(horizontal = 12.dp, vertical = 8.dp)
        ) {
          Box(
            modifier = Modifier
              .size(10.dp)
              .clip(CircleShape)
              .background(dotColor)
          )
          Spacer(modifier = Modifier.width(8.dp))
          Text(
            text = statusText,
            color = TextPrimary,
            fontSize = 11.5.sp,
            fontWeight = FontWeight.SemiBold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.weight(1f, fill = false)
          )
          if (state.lastTokensPerSec != null) {
            Spacer(modifier = Modifier.width(6.dp))
            Text(
              text = String.format(Locale.US, "%.1f t/s", state.lastTokensPerSec),
              color = MintAccent,
              fontSize = 10.5.sp,
              fontFamily = FontFamily.Monospace,
              fontWeight = FontWeight.Bold
            )
          }
        }

        // Right Action Icons (Pure Avatar Mode + Studio Settings Drawer)
        Row(
          verticalAlignment = Alignment.CenterVertically,
          horizontalArrangement = Arrangement.spacedBy(4.dp)
        ) {
          if (state.isCameraActive) {
            Row(
              verticalAlignment = Alignment.CenterVertically,
              modifier = Modifier
                .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
                .clip(RoundedCornerShape(999.dp))
                .background(Color(0xFF064E3B))
                .border(1.dp, Color(0xFF10B981), RoundedCornerShape(999.dp))
                .semantics { contentDescription = "AR Camera Active Privacy Indicator" }
                .padding(horizontal = 10.dp, vertical = 6.dp)
            ) {
              Box(
                modifier = Modifier
                  .size(8.dp)
                  .clip(CircleShape)
                  .background(Color(0xFF34D399))
              )
              Spacer(modifier = Modifier.width(6.dp))
              Text(
                text = "AR Camera Active",
                color = Color(0xFFECFDF5),
                fontSize = 11.sp,
                fontWeight = FontWeight.Bold
              )
            }
          }

          IconButton(
            onClick = onTogglePureAvatar,
            modifier = Modifier.size(48.dp)
          ) {
            Icon(
              imageVector = if (state.isPureAvatarMode) Icons.Default.VisibilityOff else Icons.Default.Visibility,
              contentDescription = if (state.isPureAvatarMode) "Exit Pure Avatar View" else "Enter Pure Avatar View",
              tint = if (state.isPureAvatarMode) MintAccent else TextPrimary,
              modifier = Modifier.size(22.dp)
            )
          }
          IconButton(
            onClick = onOpenStudio,
            modifier = Modifier.size(48.dp)
          ) {
            Box(
              modifier = Modifier
                .size(36.dp)
                .clip(CircleShape)
                .background(Brush.linearGradient(listOf(RoyalBlue, Color(0xFF2563EB)))),
              contentAlignment = Alignment.Center
            ) {
              Icon(
                imageVector = Icons.Default.Tune,
                contentDescription = "Open 3D Studio & Gemini Nano Settings",
                tint = Color.White,
                modifier = Modifier.size(20.dp)
              )
            }
          }
        }
      }

      // Camera Framing Selector + Model Info Badge
      Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween
      ) {
        Row(
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          modifier = Modifier.weight(1f, fill = false)
        ) {
          listOf(
            "face" to "Face",
            "upper" to "Waist",
            "full" to "Body"
          ).forEach { (preset, label) ->
            val selected = state.activeCameraPreset == preset
            Surface(
              color = if (selected) RoyalBlue.copy(alpha = 0.85f) else Color(0xFF17223B),
              shape = RoundedCornerShape(8.dp),
              border = BorderStroke(
                1.dp,
                if (selected) MintAccent else Color.White.copy(alpha = 0.12f)
              ),
              modifier = Modifier
                .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
                .clickable(
                  role = Role.RadioButton,
                  onClickLabel = "Select $label camera preset",
                  onClick = { onSelectCamera(preset) }
                )
            ) {
              Box(
                modifier = Modifier.padding(horizontal = 8.dp, vertical = 6.dp),
                contentAlignment = Alignment.Center
              ) {
                Text(
                  text = label,
                  color = Color.White,
                  fontSize = 11.5.sp,
                  fontWeight = if (selected) FontWeight.Bold else FontWeight.Medium
                )
              }
            }
          }
        }

        Spacer(modifier = Modifier.width(6.dp))

        Surface(
          color = Color(0x660B1120),
          shape = RoundedCornerShape(6.dp),
          modifier = Modifier.padding(vertical = 2.dp)
        ) {
          Text(
            text = "${state.modelStats.format.take(7)} • ${state.modelStats.triangles / 1000}k tris",
            color = TextMuted,
            fontSize = 10.5.sp,
            fontFamily = FontFamily.Monospace,
            modifier = Modifier.padding(horizontal = 6.dp, vertical = 3.dp)
          )
        }
      }
    }
  }
}

@Composable
private fun AvatarStateStrip(
  state: CompanionUiState,
  onDismissBanner: () -> Unit
) {
  LaunchedEffect(state.statusBannerMessage) {
    if (state.statusBannerMessage != null) {
      delay(5000L)
      onDismissBanner()
    }
  }

  Column(
    modifier = Modifier.fillMaxWidth(),
    verticalArrangement = Arrangement.spacedBy(6.dp)
  ) {
    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
      SmallTelemetryBadge(label = "Emotion", value = state.activeEmotion)
      SmallTelemetryBadge(label = "Pose", value = state.activeGesture)
      if (state.isSpeaking || state.isAutoTalkEnabled || state.activeViseme != "silent") {
        SmallTelemetryBadge(
          label = "Viseme",
          value = if (state.isAutoTalkEnabled && state.activeViseme == "silent") "auto" else state.activeViseme,
          highlight = true
        )
      }
    }

    StatusBannerBar(
      message = state.statusBannerMessage,
      onDismiss = onDismissBanner,
      modifier = Modifier.fillMaxWidth()
    )
  }
}

@Composable
private fun StatusBannerBar(
  message: String?,
  onDismiss: () -> Unit,
  modifier: Modifier = Modifier,
  compact: Boolean = false
) {
  AnimatedVisibility(
    visible = message != null,
    enter = fadeIn(),
    exit = fadeOut(),
    modifier = modifier
  ) {
    val text = message.orEmpty()
    val isError = text.contains("error", ignoreCase = true) ||
      text.contains("fail", ignoreCase = true) ||
      text.contains("permission", ignoreCase = true) ||
      text.contains("could not", ignoreCase = true)
    val bgColor = if (isError) MaterialTheme.colorScheme.errorContainer else Color(0xE6064E3B)
    val fgColor = if (isError) MaterialTheme.colorScheme.onErrorContainer else Color(0xFFD1FAE5)
    val borderColor = if (isError) MaterialTheme.colorScheme.error.copy(alpha = 0.7f) else MintAccent.copy(alpha = 0.6f)

    Surface(
      color = bgColor,
      shape = RoundedCornerShape(if (compact) 12.dp else 14.dp),
      border = BorderStroke(1.dp, borderColor),
      modifier = Modifier
        .fillMaxWidth()
        .defaultMinSize(minHeight = if (compact) 36.dp else 48.dp)
        .clickable(
          role = Role.Button,
          onClickLabel = "Dismiss status notification",
          onClick = onDismiss
        )
    ) {
      Row(
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        modifier = Modifier.padding(horizontal = 12.dp, vertical = if (compact) 6.dp else 8.dp)
      ) {
        Text(
          text = text,
          color = fgColor,
          fontSize = 11.5.sp,
          lineHeight = 15.sp,
          maxLines = 2,
          overflow = TextOverflow.Ellipsis,
          modifier = Modifier.weight(1f)
        )
        Icon(
          imageVector = Icons.Default.Close,
          contentDescription = "Dismiss notification",
          tint = fgColor,
          modifier = Modifier.size(16.dp)
        )
      }
    }
  }
}

@Composable
private fun SmallTelemetryBadge(
  label: String,
  value: String,
  highlight: Boolean = false
) {
  Surface(
    color = if (highlight) Color(0xD9065F46) else Color(0xBF0F172A),
    shape = RoundedCornerShape(8.dp),
    border = BorderStroke(
      1.dp,
      if (highlight) MintAccent else Color.White.copy(alpha = 0.12f)
    )
  ) {
    Row(
      modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp),
      verticalAlignment = Alignment.CenterVertically,
      horizontalArrangement = Arrangement.spacedBy(4.dp)
    ) {
      Text(
        text = "$label:",
        color = TextMuted,
        fontSize = 10.sp
      )
      Text(
        text = value,
        color = if (highlight) MintAccent else TextPrimary,
        fontSize = 10.5.sp,
        fontWeight = FontWeight.Bold,
        fontFamily = FontFamily.Monospace
      )
    }
  }
}

@Composable
private fun PureAvatarSubtitleCard(
  latestAssistantMessage: ChatMessage?,
  isListening: Boolean,
  isGeneratingOrSpeaking: Boolean = false,
  onStopGeneration: () -> Unit = {},
  onMicClick: () -> Unit,
  onExitPureMode: () -> Unit
) {
  Surface(
    color = GlassBg,
    shape = RoundedCornerShape(20.dp),
    border = BorderStroke(1.dp, GlassBorder),
    modifier = Modifier.fillMaxWidth()
  ) {
    Row(
      modifier = Modifier.padding(horizontal = 14.dp, vertical = 12.dp),
      verticalAlignment = Alignment.CenterVertically,
      horizontalArrangement = Arrangement.spacedBy(10.dp)
    ) {
      Column(modifier = Modifier.weight(1f)) {
        Text(
          text = latestAssistantMessage?.text
            ?: "Tap anywhere on Miyuki in 3D or press the microphone to talk.",
          color = TextPrimary,
          fontSize = 13.5.sp,
          lineHeight = 18.sp,
          maxLines = 3,
          overflow = TextOverflow.Ellipsis
        )
      }

      if (isGeneratingOrSpeaking) {
        IconButton(
          onClick = onStopGeneration,
          modifier = Modifier
            .size(48.dp)
            .clip(CircleShape)
            .background(MaterialTheme.colorScheme.errorContainer.copy(alpha = 0.85f))
        ) {
          Icon(
            imageVector = Icons.Default.Stop,
            contentDescription = "Stop response",
            tint = MaterialTheme.colorScheme.error,
            modifier = Modifier.size(20.dp)
          )
        }
      }

      IconButton(
        onClick = onMicClick,
        modifier = Modifier
          .size(48.dp)
          .clip(CircleShape)
          .background(if (isListening) Color(0xFFEF4444) else RoyalBlue)
      ) {
        Icon(
          imageVector = if (isListening) Icons.Default.MicOff else Icons.Default.Mic,
          contentDescription = if (isListening) "Stop voice listening" else "Start voice listening",
          tint = Color.White,
          modifier = Modifier.size(22.dp)
        )
      }

      IconButton(
        onClick = onExitPureMode,
        modifier = Modifier.size(48.dp)
      ) {
        Icon(
          imageVector = Icons.Default.ExpandLess,
          contentDescription = "Show Full Chat Overlay",
          tint = MintAccent,
          modifier = Modifier.size(24.dp)
        )
      }
    }
  }
}

@Composable
private fun GlassmorphicChatOverlay(
  state: CompanionUiState,
  listState: androidx.compose.foundation.lazy.LazyListState,
  onToggleExpand: () -> Unit,
  onQuickPrompt: (String) -> Unit,
  onOpenStudioTab: (Int) -> Unit,
  onDraftChanged: (String) -> Unit,
  onSend: () -> Unit,
  onStopGeneration: () -> Unit = {},
  onMicClick: () -> Unit,
  onToggleTts: () -> Unit
) {
  Surface(
    color = GlassBg,
    shape = RoundedCornerShape(22.dp),
    border = BorderStroke(1.dp, GlassBorder),
    modifier = Modifier.fillMaxWidth()
  ) {
    Column(
      modifier = Modifier
        .fillMaxWidth()
        .padding(horizontal = 12.dp, vertical = 10.dp),
      verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
      // Header bar of chat overlay with expand/collapse + quick action chips
      Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween
      ) {
        LazyRow(
          modifier = Modifier.weight(1f),
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          contentPadding = PaddingValues(end = 8.dp)
        ) {
          val quickChips = listOf(
            "👋 Greet" to "Hello Miyuki! How are you feeling today?",
            "✨ Head-pat" to "(User gently patted your head)",
            "🎓 Magic Lore" to "Tell me something fascinating about First High School magic and CADs!",
            "💡 Daily Plan" to "Help me focus and organize my top priorities for today."
          )
          items(quickChips) { (label, prompt) ->
            Surface(
              color = GlassCardBg,
              shape = RoundedCornerShape(999.dp),
              border = BorderStroke(1.dp, Color.White.copy(alpha = 0.14f)),
              modifier = Modifier
                .defaultMinSize(minHeight = 40.dp)
                .clickable(
                  role = Role.Button,
                  onClickLabel = "Send quick prompt $label",
                  onClick = { onQuickPrompt(prompt) }
                )
            ) {
              Box(
                contentAlignment = Alignment.Center,
                modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp)
              ) {
                Text(
                  text = label,
                  color = TextPrimary,
                  fontSize = 11.sp,
                  fontWeight = FontWeight.Medium
                )
              }
            }
          }
          item {
            Surface(
              color = Color(0x336EE7B7),
              shape = RoundedCornerShape(999.dp),
              border = BorderStroke(1.dp, MintAccent),
              modifier = Modifier
                .defaultMinSize(minHeight = 40.dp)
                .clickable(
                  role = Role.Button,
                  onClickLabel = "Open Body & Pose Sliders studio tab",
                  onClick = { onOpenStudioTab(0) }
                )
            ) {
              Box(
                contentAlignment = Alignment.Center,
                modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp)
              ) {
                Text(
                  text = "🎛️ Body & Pose Sliders",
                  color = MintAccent,
                  fontSize = 11.sp,
                  fontWeight = FontWeight.SemiBold
                )
              }
            }
          }
          item {
            Surface(
              color = GlassCardBg,
              shape = RoundedCornerShape(999.dp),
              border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.5f)),
              modifier = Modifier
                .defaultMinSize(minHeight = 40.dp)
                .clickable(
                  role = Role.Button,
                  onClickLabel = "Open Soundscape and Story studio tab",
                  onClick = { onOpenStudioTab(3) }
                )
            ) {
              Box(
                contentAlignment = Alignment.Center,
                modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp)
              ) {
                Text(
                  text = "🎵 Sound & Story",
                  color = TextPrimary,
                  fontSize = 11.sp,
                  fontWeight = FontWeight.Medium
                )
              }
            }
          }
          item {
            Surface(
              color = GlassCardBg,
              shape = RoundedCornerShape(999.dp),
              border = BorderStroke(1.dp, RoyalBlue.copy(alpha = 0.7f)),
              modifier = Modifier
                .defaultMinSize(minHeight = 40.dp)
                .clickable(
                  role = Role.Button,
                  onClickLabel = "Open Encrypted LAN Sync studio tab",
                  onClick = { onOpenStudioTab(4) }
                )
            ) {
              Box(
                contentAlignment = Alignment.Center,
                modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp)
              ) {
                Text(
                  text = "🔗 LAN Sync",
                  color = TextPrimary,
                  fontSize = 11.sp,
                  fontWeight = FontWeight.Medium
                )
              }
            }
          }
        }

        IconButton(
          onClick = onToggleExpand,
          modifier = Modifier.size(48.dp)
        ) {
          Icon(
            imageVector = if (state.isChatExpanded) Icons.Default.ExpandMore else Icons.Default.ExpandLess,
            contentDescription = if (state.isChatExpanded) "Collapse Chat History" else "Expand Chat History",
            tint = MintAccent,
            modifier = Modifier.size(22.dp)
          )
        }
      }

      // Collapsible Chat Message History or Greeting Placeholder Card
      AnimatedVisibility(
        visible = state.isChatExpanded,
        modifier = Modifier.weight(1f, fill = false)
      ) {
        if (state.messages.isEmpty()) {
          Surface(
            color = Color(0x660B1120),
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, Color.White.copy(alpha = 0.08f)),
            modifier = Modifier
              .fillMaxWidth()
              .heightIn(min = 90.dp)
          ) {
            Column(
              modifier = Modifier
                .fillMaxWidth()
                .padding(14.dp),
              horizontalAlignment = Alignment.CenterHorizontally,
              verticalArrangement = Arrangement.Center
            ) {
              Text(
                text = "✨ Welcome to ${state.settings.characterName} AI Companion",
                color = MintAccent,
                fontSize = 12.5.sp,
                fontWeight = FontWeight.SemiBold
              )
              Spacer(modifier = Modifier.height(4.dp))
              Text(
                text = "Tap a prompt above, speak into the mic, or type to chat with on-device Gemini Nano.",
                color = TextMuted,
                fontSize = 11.5.sp,
                textAlign = TextAlign.Center,
                lineHeight = 16.sp
              )
            }
          }
        } else {
          LazyColumn(
            state = listState,
            modifier = Modifier
              .fillMaxWidth()
              .heightIn(min = 95.dp, max = 185.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp)
          ) {
            items(state.messages, key = { it.id }) { msg ->
              ChatBubbleItem(
                msg = msg,
                characterName = state.settings.characterName
              )
            }
          }
        }
      }

      // Bottom Input Bar: Mic Button + Text Field + TTS Mute Toggle + Send Button
      Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        IconButton(
          onClick = onMicClick,
          modifier = Modifier.size(48.dp)
        ) {
          Box(
            modifier = Modifier
              .size(40.dp)
              .clip(CircleShape)
              .background(
                if (state.isListeningVoice) Color(0xFFEF4444) else Color(0xFF1E293B)
              )
              .border(
                1.dp,
                if (state.isListeningVoice) Color.White else MintAccent.copy(alpha = 0.5f),
                CircleShape
              ),
            contentAlignment = Alignment.Center
          ) {
            Icon(
              imageVector = if (state.isListeningVoice) Icons.Default.MicOff else Icons.Default.Mic,
              contentDescription = if (state.isListeningVoice) "Stop voice listening" else "Start voice listening (On-Device SpeechRecognizer)",
              tint = if (state.isListeningVoice) Color.White else MintAccent,
              modifier = Modifier.size(20.dp)
            )
          }
        }

        OutlinedTextField(
          value = state.draftInput,
          onValueChange = onDraftChanged,
          placeholder = {
            Text(
              text = if (state.isListeningVoice) "Listening to your voice..."
              else "Ask ${state.settings.characterName} (Gemini Nano)...",
              color = TextMuted,
              fontSize = 13.sp
            )
          },
          singleLine = true,
          shape = RoundedCornerShape(14.dp),
          colors = OutlinedTextFieldDefaults.colors(
            focusedTextColor = MaterialTheme.colorScheme.onSurface,
            unfocusedTextColor = MaterialTheme.colorScheme.onSurface,
            focusedContainerColor = MaterialTheme.colorScheme.surfaceContainerLowest,
            unfocusedContainerColor = MaterialTheme.colorScheme.surfaceContainerLowest,
            focusedBorderColor = MintAccent,
            unfocusedBorderColor = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f),
            cursorColor = MintAccent
          ),
          keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send),
          keyboardActions = KeyboardActions(onSend = { onSend() }),
          modifier = Modifier.weight(1f)
        )

        IconButton(
          onClick = onToggleTts,
          modifier = Modifier.size(48.dp)
        ) {
          Box(
            modifier = Modifier
              .size(38.dp)
              .clip(CircleShape)
              .background(Color(0xFF1E293B)),
            contentAlignment = Alignment.Center
          ) {
            Icon(
              imageVector = if (state.settings.ttsEnabled) {
                Icons.AutoMirrored.Filled.VolumeUp
              } else {
                Icons.AutoMirrored.Filled.VolumeOff
              },
              contentDescription = if (state.settings.ttsEnabled) "Disable spoken voice" else "Enable spoken voice & lip-sync",
              tint = if (state.settings.ttsEnabled) MintAccent else TextMuted,
              modifier = Modifier.size(20.dp)
            )
          }
        }

        val canStop = (state.isGenerating || state.isSpeaking) && state.draftInput.isBlank()
        if (canStop) {
          IconButton(
            onClick = onStopGeneration,
            modifier = Modifier.size(48.dp)
          ) {
            Box(
              modifier = Modifier
                .size(40.dp)
                .clip(CircleShape)
                .background(MaterialTheme.colorScheme.errorContainer),
              contentAlignment = Alignment.Center
            ) {
              Icon(
                imageVector = Icons.Default.Stop,
                contentDescription = "Stop response",
                tint = MaterialTheme.colorScheme.error,
                modifier = Modifier.size(20.dp)
              )
            }
          }
        } else {
          IconButton(
            onClick = onSend,
            enabled = state.draftInput.isNotBlank(),
            modifier = Modifier.size(48.dp)
          ) {
            Box(
              modifier = Modifier
                .size(40.dp)
                .clip(CircleShape)
                .background(
                  if (state.draftInput.isNotBlank()) {
                    Brush.linearGradient(listOf(RoyalBlue, MintAccent))
                  } else {
                    Brush.linearGradient(listOf(Color(0xFF1E293B), Color(0xFF1E293B)))
                  }
                ),
              contentAlignment = Alignment.Center
            ) {
              Icon(
                imageVector = Icons.AutoMirrored.Filled.Send,
                contentDescription = "Send message to Gemini Nano",
                tint = Color.White,
                modifier = Modifier.size(20.dp)
              )
            }
          }
        }
      }
    }
  }
}


@Composable
private fun ChatBubbleItem(
  msg: ChatMessage,
  characterName: String
) {
  val isUser = msg.role == MessageRole.USER
  Row(
    modifier = Modifier.fillMaxWidth(),
    horizontalArrangement = if (isUser) Arrangement.End else Arrangement.Start
  ) {
    Surface(
      color = if (isUser) MaterialTheme.colorScheme.primaryContainer.copy(alpha = 0.85f) else GlassCardBg,
      shape = RoundedCornerShape(
        topStart = 14.dp,
        topEnd = 14.dp,
        bottomStart = if (isUser) 14.dp else 4.dp,
        bottomEnd = if (isUser) 4.dp else 14.dp
      ),
      border = BorderStroke(
        1.dp,
        if (isUser) MaterialTheme.colorScheme.primary.copy(alpha = 0.6f) else MintAccent.copy(alpha = 0.28f)
      ),
      modifier = Modifier.fillMaxWidth(0.88f)
    ) {
      Column(
        modifier = Modifier.padding(horizontal = 11.dp, vertical = 7.dp),
        verticalArrangement = Arrangement.spacedBy(3.dp)
      ) {
        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.SpaceBetween,
          verticalAlignment = Alignment.CenterVertically
        ) {
          Text(
            text = if (isUser) "You" else characterName,
            color = if (isUser) MaterialTheme.colorScheme.onPrimaryContainer else MintAccent,
            style = MaterialTheme.typography.labelSmall,
            fontWeight = FontWeight.Bold
          )
          if (!isUser) {
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
              Text(
                text = "[${msg.emotion} • ${msg.gesture}]",
                color = TextMuted,
                style = MaterialTheme.typography.labelSmall,
                fontFamily = FontFamily.Monospace
              )
              if (msg.tokensPerSec != null) {
                Text(
                  text = String.format(Locale.US, "%.1f tok/s", msg.tokensPerSec),
                  color = MintAccent.copy(alpha = 0.85f),
                  style = MaterialTheme.typography.labelSmall,
                  fontFamily = FontFamily.Monospace
                )
              }
            }
          }
        }
        Text(
          text = msg.text,
          color = if (isUser) MaterialTheme.colorScheme.onSurface else TextPrimary,
          style = MaterialTheme.typography.bodyMedium,
          lineHeight = 18.sp
        )
      }
    }
  }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun StudioBottomSheetContent(
  state: CompanionUiState,
  onSelectTab: (Int) -> Unit,
  onUpdateBody: (Float, Float, Float, Float) -> Unit,
  onResetBody: () -> Unit,
  onSwitchBundledModel: (String) -> Unit,
  onPickCustomModel: () -> Unit,
  onSelectEmotion: (String) -> Unit,
  onSelectGesture: (String) -> Unit,
  onTriggerViseme: (String?) -> Unit,
  onToggleAutoTalk: () -> Unit,
  onUpdateSettings: (com.joyfulpascal.companion.data.CompanionSettings) -> Unit,
  onSelectEnvironmentPreset: (String) -> Unit = {},
  onSelectWorkPeriod: (String) -> Unit = {},
  onSelectWeatherPreset: (String) -> Unit = {},
  onSelectActivity: (String) -> Unit = {},
  onSelectRenderStyle: (String) -> Unit = {},
  onSelectRoomStage: (String) -> Unit = {},
  onRoomRealismBlendChanged: (Float) -> Unit = {},
  onAddMemory: (String) -> Unit,
  onRemoveMemory: (String) -> Unit,
  onExtractMemoryNano: () -> Unit,
  onClearChat: () -> Unit,
  onRefreshNano: () -> Unit,
  onToggleSoundscapePlay: () -> Unit = {},
  onSelectSoundscapeTrack: (String) -> Unit = {},
  onSoundscapeMasterVolume: (Float) -> Unit = {},
  onSoundscapeAmbient: (Float, Float, Float, Float) -> Unit = { _, _, _, _ -> },
  onStartStoryEpisode: (String) -> Unit = {},
  onStartTimeOfDayStory: () -> Unit = {},
  onStartResearchArc: () -> Unit = {},
  onImportVrmaDance: () -> Unit = {},
  onPlayVrmaDance: (com.joyfulpascal.companion.data.ImportedVrmaDance) -> Unit = {},
  onStopVrmaDance: () -> Unit = {},
  onVrmaDanceSpeed: (Float) -> Unit = {},
  onDeleteVrmaDance: (com.joyfulpascal.companion.data.ImportedVrmaDance) -> Unit = {},
  onLanSyncUriChanged: (String) -> Unit = {},
  onPerformLanSync: () -> Unit = {},
  onDismissBanner: () -> Unit,
  onClose: () -> Unit
) {
  val tabs = listOf(
    "1. Body & 3D Model",
    "2. Expressions & Rig",
    "3. Nano & Memory",
    "4. Sound, Story & Dance",
    "5. LAN Sync"
  )
  var personaNameDraft by remember(state.settings.characterName) {
    mutableStateOf(state.settings.characterName)
  }
  var systemPromptDraft by remember(state.settings.systemPrompt) {
    mutableStateOf(state.settings.systemPrompt)
  }
  var newMemoryDraft by remember { mutableStateOf("") }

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
      when (state.selectedStudioTab) {
        0 -> {
          // TAB 0: BODY PROPORTIONS & 3D MODEL LOADER
          val props = state.settings.bodyProportions

          Surface(
            color = GlassCardBg,
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
          ) {
            Column(
              modifier = Modifier.padding(12.dp),
              verticalArrangement = Arrangement.spacedBy(10.dp)
            ) {
              Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
              ) {
                Text(
                  text = "Active 3D File: ${state.modelStats.fileName}",
                  color = TextPrimary,
                  fontSize = 13.sp,
                  fontWeight = FontWeight.Bold
                )
                Text(
                  text = "${state.modelStats.bones} bones • ${state.modelStats.shapeKeys} morphs",
                  color = MintAccent,
                  fontSize = 11.sp,
                  fontFamily = FontFamily.Monospace
                )
              }

              Text("Bundled Avatar", color = TextMuted, fontSize = 12.sp)
              Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp)
              ) {
                listOf(
                  "shiba_miyuki.vrm" to "Character 1.0 (Classic)",
                  "shiba_miyuki_v2_mobile.vrm" to "Character 2.0 (Mobile <12MB)"
                ).forEach { (modelFile, label) ->
                  val isSelected = state.settings.activeModelSource == modelFile
                  Surface(
                    color = if (isSelected) RoyalBlue.copy(alpha = 0.85f) else Color(0xFF17223B),
                    shape = RoundedCornerShape(999.dp),
                    border = BorderStroke(
                      1.dp,
                      if (isSelected) MintAccent else Color.White.copy(alpha = 0.16f)
                    ),
                    modifier = Modifier
                      .weight(1f)
                      .defaultMinSize(minHeight = 48.dp)
                      .clickable(
                        role = Role.RadioButton,
                        onClickLabel = "Switch bundled avatar to $label",
                        onClick = { onSwitchBundledModel(modelFile) }
                      )
                      .semantics {
                        contentDescription = "Select bundled avatar $label"
                      }
                  ) {
                    Box(
                      modifier = Modifier.padding(horizontal = 10.dp, vertical = 8.dp),
                      contentAlignment = Alignment.Center
                    ) {
                      Text(
                        text = label,
                        color = Color.White,
                        fontSize = 11.5.sp,
                        fontWeight = if (isSelected) FontWeight.Bold else FontWeight.Medium,
                        textAlign = TextAlign.Center,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis
                      )
                    }
                  }
                }
              }

              Button(
                onClick = onPickCustomModel,
                colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
                modifier = Modifier.fillMaxWidth()
              ) {
                Icon(Icons.Default.FolderOpen, contentDescription = null, modifier = Modifier.size(18.dp))
                Spacer(modifier = Modifier.width(8.dp))
                Text("Load Custom .vrm / .glb from Pixel Storage", fontSize = 12.5.sp)
              }
            }
          }

          Surface(
            color = GlassCardBg,
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
          ) {
            Column(
              modifier = Modifier.padding(12.dp),
              verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
              Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
              ) {
                Text(
                  text = "Live 3D Body Proportion Shape Keys",
                  color = TextPrimary,
                  fontSize = 13.sp,
                  fontWeight = FontWeight.Bold
                )
                OutlinedButton(
                  onClick = onResetBody,
                  contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                  modifier = Modifier.defaultMinSize(minHeight = 48.dp)
                ) {
                  Text("Reset", fontSize = 12.sp, color = MintAccent)
                }
              }

              ProportionSliderRow(
                label = "Bust Contour",
                value = props.bustSize,
                onValueChange = { onUpdateBody(it, props.waistSlim, props.hipWidth, props.thighFull) }
              )
              ProportionSliderRow(
                label = "Waist Taper",
                value = props.waistSlim,
                onValueChange = { onUpdateBody(props.bustSize, it, props.hipWidth, props.thighFull) }
              )
              ProportionSliderRow(
                label = "Hip Width",
                value = props.hipWidth,
                onValueChange = { onUpdateBody(props.bustSize, props.waistSlim, it, props.thighFull) }
              )
              ProportionSliderRow(
                label = "Thigh Volume",
                value = props.thighFull,
                onValueChange = { onUpdateBody(props.bustSize, props.waistSlim, props.hipWidth, it) }
              )
            }
          }

          Surface(
            color = GlassCardBg,
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
          ) {
            Column(
              modifier = Modifier.padding(12.dp),
              verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
              Text("Render Style", color = TextMuted, fontSize = 12.sp)
              FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
              ) {
                val activeRenderStyle = com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder.normalizeRenderStyle(state.settings.avatarRenderStyle)
                listOf(
                  "Auto" to "Auto",
                  "AnimeToon" to "Anime Cel",
                  "SemiRealisticPBR" to "Semi-Real PBR"
                ).forEach { (styleId, label) ->
                  val isSelected = activeRenderStyle == styleId
                  FilterChip(
                    selected = isSelected,
                    onClick = { onSelectRenderStyle(styleId) },
                    label = { Text(label, fontSize = 11.5.sp) },
                    modifier = Modifier
                      .defaultMinSize(minHeight = 48.dp)
                      .semantics {
                        contentDescription = "Select $label render style"
                      },
                    colors = FilterChipDefaults.filterChipColors(
                      selectedContainerColor = RoyalBlue,
                      selectedLabelColor = Color.White
                    )
                  )
                }
              }

              Text("3D Stage", color = TextMuted, fontSize = 12.sp)
              FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
              ) {
                val activeStage = com.joyfulpascal.companion.ui.components.MiyukiBridgeScriptBuilder.normalizeRoomStage(state.settings.backdropPreset)
                listOf(
                  "Cozy Study Desk" to "Study Desk",
                  "Modern Loft" to "Modern Loft",
                  "Cafe Window" to "Cafe Window",
                  "Studio Stage" to "Studio Stage"
                ).forEach { (stageId, label) ->
                  val isSelected = activeStage == stageId
                  FilterChip(
                    selected = isSelected,
                    onClick = { onSelectRoomStage(stageId) },
                    label = { Text(label, fontSize = 11.5.sp) },
                    modifier = Modifier
                      .defaultMinSize(minHeight = 48.dp)
                      .semantics {
                        contentDescription = "Select $label 3D stage"
                      },
                    colors = FilterChipDefaults.filterChipColors(
                      selectedContainerColor = RoyalBlue,
                      selectedLabelColor = Color.White
                    )
                  )
                }
              }

              Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Row(
                  modifier = Modifier.fillMaxWidth(),
                  horizontalArrangement = Arrangement.SpaceBetween
                ) {
                  Text("Room Realism Blend", color = TextPrimary, fontSize = 12.sp)
                  Text(
                    "${(state.settings.roomRealismBlend.coerceIn(0f, 1f) * 100).toInt()}%",
                    color = MintAccent,
                    fontSize = 12.sp
                  )
                }
                Slider(
                  value = state.settings.roomRealismBlend.coerceIn(0f, 1f),
                  onValueChange = onRoomRealismBlendChanged,
                  valueRange = 0f..1f
                )
              }

              Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
              ) {
                Text("Anime Ink Outline Pass", color = TextPrimary, fontSize = 13.sp)
                Switch(
                  checked = state.settings.outlineEnabled,
                  onCheckedChange = {
                    onUpdateSettings(state.settings.copy(outlineEnabled = it))
                  },
                  colors = SwitchDefaults.colors(checkedThumbColor = MintAccent)
                )
              }

              Text("Interaction Liveliness", color = TextMuted, fontSize = 12.sp)
              FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
              ) {
                listOf(
                  "calm" to "Calm",
                  "natural" to "Natural",
                  "expressive" to "Expressive"
                ).forEach { (presetId, label) ->
                  val isSelected = state.settings.interactionLiveliness == presetId
                  FilterChip(
                    selected = isSelected,
                    onClick = {
                      onUpdateSettings(state.settings.copy(interactionLiveliness = presetId))
                    },
                    label = { Text(label, fontSize = 11.5.sp) },
                    modifier = Modifier
                      .defaultMinSize(minHeight = 48.dp)
                      .semantics {
                        contentDescription = "Select $label interaction liveliness"
                      },
                    colors = FilterChipDefaults.filterChipColors(
                      selectedContainerColor = RoyalBlue,
                      selectedLabelColor = Color.White
                    )
                  )
                }
              }

              Text("Environment & Lighting Presets", color = TextMuted, fontSize = 12.sp)
              FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
              ) {
                listOf(
                  "Studio Dark" to "Studio Dark",
                  "Daylight Sun" to "Daylight Sun",
                  "Sunset Warmth" to "Sunset Warmth",
                  "Midnight Neon" to "Midnight Neon",
                  "AR Desk Mode" to "AR Desk Mode"
                ).forEach { (presetId, label) ->
                  val isSelected = state.settings.environmentPreset == presetId
                  FilterChip(
                    selected = isSelected,
                    onClick = { onSelectEnvironmentPreset(presetId) },
                    label = { Text(label, fontSize = 11.5.sp) },
                    modifier = Modifier
                      .defaultMinSize(minHeight = 48.dp)
                      .semantics {
                        contentDescription = "Select $label environment preset"
                      },
                    colors = FilterChipDefaults.filterChipColors(
                      selectedContainerColor = RoyalBlue,
                      selectedLabelColor = Color.White
                    )
                  )
                }
              }

              Text("Work Period", color = TextMuted, fontSize = 12.sp)
              FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
              ) {
                listOf("Auto", "Morning", "Noon", "Sunset", "Night").forEach { period ->
                  val isSelected = state.settings.workPeriod == period
                  FilterChip(
                    selected = isSelected,
                    onClick = { onSelectWorkPeriod(period) },
                    label = { Text(period, fontSize = 11.5.sp) },
                    modifier = Modifier
                      .defaultMinSize(minHeight = 48.dp)
                      .semantics {
                        contentDescription = "Select $period work period"
                      },
                    colors = FilterChipDefaults.filterChipColors(
                      selectedContainerColor = RoyalBlue,
                      selectedLabelColor = Color.White
                    )
                  )
                }
              }

              Text("Weather", color = TextMuted, fontSize = 12.sp)
              FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
              ) {
                listOf(
                  "Clear" to "Clear",
                  "LightRain" to "Light Rain",
                  "Snowflakes" to "Snowflakes",
                  "CherryBlossoms" to "Cherry Blossoms",
                  "ShootingStars" to "Shooting Stars",
                  "Fireworks" to "Fireworks"
                ).forEach { (presetId, label) ->
                  val isSelected = state.settings.weatherPreset == presetId
                  FilterChip(
                    selected = isSelected,
                    onClick = { onSelectWeatherPreset(presetId) },
                    label = { Text(label, fontSize = 11.5.sp) },
                    modifier = Modifier
                      .defaultMinSize(minHeight = 48.dp)
                      .semantics {
                        contentDescription = "Select $label weather preset"
                      },
                    colors = FilterChipDefaults.filterChipColors(
                      selectedContainerColor = RoyalBlue,
                      selectedLabelColor = Color.White
                    )
                  )
                }
              }

              Text("Companion Activity", color = TextMuted, fontSize = 12.sp)
              FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
              ) {
                listOf(
                  "SeatedIdle" to "Seated Idle",
                  "WorkingFocus" to "Working Focus",
                  "SippingTea" to "Sipping Tea",
                  "BreakStretch" to "Break Stretch",
                  "GreetingWave" to "Greeting Wave",
                  "ChatListening" to "Chat Listening",
                  "AsmrHeadRest" to "ASMR Head Rest"
                ).forEach { (activityId, label) ->
                  val isSelected = state.activeActivity == activityId
                  FilterChip(
                    selected = isSelected,
                    onClick = { onSelectActivity(activityId) },
                    label = { Text(label, fontSize = 11.5.sp) },
                    modifier = Modifier
                      .defaultMinSize(minHeight = 48.dp)
                      .semantics {
                        contentDescription = "Select $label companion activity"
                      },
                    colors = FilterChipDefaults.filterChipColors(
                      selectedContainerColor = RoyalBlue,
                      selectedLabelColor = Color.White
                    )
                  )
                }
              }
            }
          }
        }

        1 -> {
          // TAB 1: FACIAL EXPRESSIONS, HAND/BODY GESTURES & VISEME LIP-SYNC SANDBOX
          Surface(
            color = GlassCardBg,
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
          ) {
            Column(
              modifier = Modifier.padding(12.dp),
              verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
              Text(
                text = "VRM 1.0 Facial Emotions (Active: ${state.activeEmotion})",
                color = TextPrimary,
                fontSize = 13.sp,
                fontWeight = FontWeight.Bold
              )
              FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
              ) {
                listOf(
                  "neutral" to "😐 Neutral",
                  "happy" to "😊 Happy",
                  "surprised" to "😮 Surprised",
                  "relaxed" to "😌 Relaxed",
                  "angry" to "😠 Angry",
                  "sad" to "😢 Sad"
                ).forEach { (em, label) ->
                  FilterChip(
                    selected = state.activeEmotion == em,
                    onClick = { onSelectEmotion(em) },
                    label = { Text(label, fontSize = 12.sp) },
                    colors = FilterChipDefaults.filterChipColors(
                      selectedContainerColor = RoyalBlue,
                      selectedLabelColor = Color.White
                    )
                  )
                }
              }
            }
          }

          Surface(
            color = GlassCardBg,
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
          ) {
            Column(
              modifier = Modifier.padding(12.dp),
              verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
              Text(
                text = "${state.modelStats.bones}-Bone Humanoid & Finger Poses (Active: ${state.activeGesture})",
                color = TextPrimary,
                fontSize = 13.sp,
                fontWeight = FontWeight.Bold
              )
              FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
              ) {
                listOf(
                  "Idle" to "🧍 Idle Breath",
                  "Wave" to "👋 Wave Hand",
                  "Peace" to "✌️ Peace Sign (Fingers)",
                  "Nod" to "頷 Affirmative Nod",
                  "Think" to "🤔 Chin Think",
                  "Bow" to "🙇 Formal Academy Bow"
                ).forEach { (gs, label) ->
                  FilterChip(
                    selected = state.activeGesture == gs,
                    onClick = { onSelectGesture(gs) },
                    label = { Text(label, fontSize = 12.sp) },
                    colors = FilterChipDefaults.filterChipColors(
                      selectedContainerColor = RoyalBlue,
                      selectedLabelColor = Color.White
                    )
                  )
                }
              }
            }
          }

          Surface(
            color = GlassCardBg,
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
          ) {
            Column(
              modifier = Modifier.padding(12.dp),
              verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
              Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
              ) {
                Text(
                  text = "Mouth Vowel Visemes (${state.activeViseme})",
                  color = TextPrimary,
                  fontSize = 13.sp,
                  fontWeight = FontWeight.Bold
                )
                OutlinedButton(
                  onClick = onToggleAutoTalk,
                  contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                  modifier = Modifier.defaultMinSize(minHeight = 48.dp)
                ) {
                  Text(
                    text = if (state.isAutoTalkEnabled) "👄 Lip-Sync Demo: ON" else "👄 Lip-Sync Demo: OFF",
                    color = MintAccent,
                    fontSize = 12.sp
                  )
                }
              }
              FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
              ) {
                listOf("aa", "ih", "ou", "ee", "oh").forEach { v ->
                  FilterChip(
                    selected = state.activeViseme == v,
                    onClick = { onTriggerViseme(v) },
                    label = { Text("👄 $v", fontSize = 12.sp) }
                  )
                }
                FilterChip(
                  selected = state.activeViseme == "silent",
                  onClick = { onTriggerViseme(null) },
                  label = { Text("🔇 Reset Mouth", fontSize = 12.sp) }
                )
              }
            }
          }
        }

        2 -> {
          // TAB 2: GEMINI NANO AICORE, PERSONA & PERSISTENT MEMORY
          val deviceModel = Build.MODEL.ifBlank { "Android Device" }

          Surface(
            color = GlassCardBg,
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.35f))
          ) {
            Column(
              modifier = Modifier.padding(12.dp),
              verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
              Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
              ) {
                Row(
                  verticalAlignment = Alignment.CenterVertically,
                  horizontalArrangement = Arrangement.spacedBy(6.dp),
                  modifier = Modifier.weight(1f)
                ) {
                  Icon(Icons.Default.Psychology, contentDescription = null, tint = MintAccent)
                  Text(
                    text = "$deviceModel • On-Device Gemini Nano",
                    color = TextPrimary,
                    fontSize = 13.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis
                  )
                }
                IconButton(onClick = onRefreshNano, modifier = Modifier.size(48.dp)) {
                  Icon(
                    Icons.Default.Refresh,
                    contentDescription = "Refresh AICore status",
                    tint = MintAccent,
                    modifier = Modifier.size(22.dp)
                  )
                }
              }

              val detailText = when (val ns = state.nanoStatus) {
                is NanoStatus.Available ->
                  "Connected to Android AICore (com.google.mlkit:genai-prompt). Inference runs 100% locally on your $deviceModel NPU."
                is NanoStatus.Generating ->
                  "Streaming tokens directly from Gemini Nano (${ns.tokensGenerated} tokens generated)..."
                is NanoStatus.Checking ->
                  "Querying Google AICore system service status..."
                is NanoStatus.Downloadable ->
                  "Gemini Nano is downloadable on this device. Tap Refresh to trigger AICore model download."
                is NanoStatus.Downloading ->
                  "AICore is downloading Gemini Nano weights (${ns.bytesDownloaded / 1024} KB)..."
                is NanoStatus.Unavailable ->
                  ns.reason
              }
              Text(text = detailText, color = TextMuted, fontSize = 11.5.sp, lineHeight = 16.sp)
            }
          }

          // Pinned Memory Facts Manager
          Surface(
            color = GlassCardBg,
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
          ) {
            Column(
              modifier = Modifier.padding(12.dp),
              verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
              Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
              ) {
                Text(
                  text = "Pinned Companion Memories (${state.pinnedMemories.size})",
                  color = TextPrimary,
                  fontSize = 13.sp,
                  fontWeight = FontWeight.Bold
                )
                OutlinedButton(
                  onClick = onExtractMemoryNano,
                  contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                  modifier = Modifier.defaultMinSize(minHeight = 48.dp)
                ) {
                  Icon(
                    Icons.Default.AutoAwesome,
                    contentDescription = null,
                    tint = MintAccent,
                    modifier = Modifier.size(16.dp)
                  )
                  Spacer(modifier = Modifier.width(6.dp))
                  Text("Extract from Chat", fontSize = 11.5.sp, color = MintAccent)
                }
              }

              state.pinnedMemories.forEach { fact ->
                Row(
                  modifier = Modifier
                    .fillMaxWidth()
                    .clip(RoundedCornerShape(8.dp))
                    .background(Color(0xFF0B1120))
                    .padding(horizontal = 10.dp, vertical = 6.dp),
                  verticalAlignment = Alignment.CenterVertically,
                  horizontalArrangement = Arrangement.SpaceBetween
                ) {
                  Text(
                    text = "• $fact",
                    color = TextPrimary,
                    fontSize = 11.5.sp,
                    modifier = Modifier.weight(1f)
                  )
                  IconButton(
                    onClick = { onRemoveMemory(fact) },
                    modifier = Modifier.size(48.dp)
                  ) {
                    Icon(
                      Icons.Default.DeleteOutline,
                      contentDescription = "Delete memory fact: $fact",
                      tint = MaterialTheme.colorScheme.error,
                      modifier = Modifier.size(20.dp)
                    )
                  }
                }
              }

              Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp)
              ) {
                OutlinedTextField(
                  value = newMemoryDraft,
                  onValueChange = { newMemoryDraft = it },
                  placeholder = { Text("Add a persistent fact for Miyuki...", fontSize = 12.sp) },
                  singleLine = true,
                  modifier = Modifier.weight(1f)
                )
                IconButton(
                  onClick = {
                    if (newMemoryDraft.isNotBlank()) {
                      onAddMemory(newMemoryDraft)
                      newMemoryDraft = ""
                    }
                  },
                  modifier = Modifier
                    .size(48.dp)
                    .clip(CircleShape)
                    .background(RoyalBlue)
                ) {
                  Icon(
                    Icons.Default.Add,
                    contentDescription = "Add persistent memory fact",
                    tint = Color.White,
                    modifier = Modifier.size(22.dp)
                  )
                }
              }
            }
          }

          // Persona & Generation Parameters
          Surface(
            color = GlassCardBg,
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
          ) {
            Column(
              modifier = Modifier.padding(12.dp),
              verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
              Text(
                text = "Companion Persona & System Instruction",
                color = TextPrimary,
                fontSize = 13.sp,
                fontWeight = FontWeight.Bold
              )
              OutlinedTextField(
                value = personaNameDraft,
                onValueChange = { personaNameDraft = it },
                label = { Text("Companion Name") },
                singleLine = true,
                modifier = Modifier.fillMaxWidth()
              )
              OutlinedTextField(
                value = systemPromptDraft,
                onValueChange = { systemPromptDraft = it },
                label = { Text("System Instruction (Gemini Nano V3+)") },
                minLines = 3,
                maxLines = 5,
                modifier = Modifier.fillMaxWidth()
              )
              Button(
                onClick = {
                  onUpdateSettings(
                    state.settings.copy(
                      characterName = personaNameDraft.trim().ifEmpty { "Miyuki" },
                      systemPrompt = systemPromptDraft.trim()
                    )
                  )
                },
                colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
                modifier = Modifier.fillMaxWidth()
              ) {
                Text("Save Persona & System Prompt", fontSize = 12.5.sp)
              }

              HorizontalDivider(color = Color.White.copy(alpha = 0.1f))

              ProportionSliderRow(
                label = "Temperature",
                value = state.settings.temperature,
                valueRange = 0.0f..1.0f,
                onValueChange = { onUpdateSettings(state.settings.copy(temperature = it)) }
              )
              ProportionSliderRow(
                label = "TTS Voice Pitch",
                value = state.settings.speechPitch,
                valueRange = 0.7f..1.5f,
                onValueChange = { onUpdateSettings(state.settings.copy(speechPitch = it)) }
              )
              ProportionSliderRow(
                label = "TTS Speech Speed",
                value = state.settings.speechRate,
                valueRange = 0.7f..1.5f,
                onValueChange = { onUpdateSettings(state.settings.copy(speechRate = it)) }
              )

              var showClearChatConfirm by remember { mutableStateOf(false) }

              OutlinedButton(
                onClick = { showClearChatConfirm = true },
                border = BorderStroke(1.dp, MaterialTheme.colorScheme.error),
                modifier = Modifier
                  .fillMaxWidth()
                  .defaultMinSize(minHeight = 48.dp)
              ) {
                Icon(
                  Icons.Default.DeleteOutline,
                  contentDescription = null,
                  tint = MaterialTheme.colorScheme.error,
                  modifier = Modifier.size(18.dp)
                )
                Spacer(modifier = Modifier.width(6.dp))
                Text("Clear Conversation History", color = MaterialTheme.colorScheme.error, fontSize = 12.sp)
              }

              if (showClearChatConfirm) {
                AlertDialog(
                  onDismissRequest = { showClearChatConfirm = false },
                  title = { Text("Clear Conversation History?") },
                  text = { Text("This will permanently delete all saved chat messages with ${state.settings.characterName}.") },
                  confirmButton = {
                    TextButton(
                      onClick = {
                        showClearChatConfirm = false
                        onClearChat()
                      }
                    ) {
                      Text("Clear", color = MaterialTheme.colorScheme.error)
                    }
                  },
                  dismissButton = {
                    TextButton(onClick = { showClearChatConfirm = false }) {
                      Text("Cancel")
                    }
                  }
                )
              }
            }
          }
        }

        3 -> {
          // TAB 3: SOUNDSCAPE MIXER & BILINGUAL STORY ENGINE
          val soundSettings = state.soundscapeState.settings
          Surface(
            color = GlassCardBg,
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.28f))
          ) {
            Column(
              modifier = Modifier.padding(12.dp),
              verticalArrangement = Arrangement.spacedBy(10.dp)
            ) {
              Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
              ) {
                Row(
                  verticalAlignment = Alignment.CenterVertically,
                  horizontalArrangement = Arrangement.spacedBy(8.dp),
                  modifier = Modifier.weight(1f)
                ) {
                  Icon(Icons.Default.MusicNote, contentDescription = null, tint = MintAccent)
                  Column {
                    Text(
                      text = state.soundscapeState.activeTrackTitle,
                      color = TextPrimary,
                      fontSize = 13.sp,
                      fontWeight = FontWeight.Bold
                    )
                    Text(
                      text = when {
                        state.soundscapeState.isDucking -> "TTS Ducking (30% gain)"
                        soundSettings.isPlaying -> "Procedural Lo-Fi Playing"
                        else -> "Soundscape Paused"
                      },
                      color = if (state.soundscapeState.isDucking) Color(0xFFFBBF24) else TextMuted,
                      fontSize = 11.sp
                    )
                  }
                }
                Button(
                  onClick = onToggleSoundscapePlay,
                  colors = ButtonDefaults.buttonColors(
                    containerColor = if (soundSettings.isPlaying) RoyalBlue else Color(0xFF17223B)
                  ),
                  modifier = Modifier.defaultMinSize(minWidth = 96.dp, minHeight = 48.dp)
                ) {
                  Icon(
                    imageVector = if (soundSettings.isPlaying) Icons.Default.Pause else Icons.Default.PlayArrow,
                    contentDescription = if (soundSettings.isPlaying) "Pause Soundscape" else "Play Soundscape",
                    modifier = Modifier.size(18.dp)
                  )
                  Spacer(modifier = Modifier.width(4.dp))
                  Text(if (soundSettings.isPlaying) "Pause" else "Play", fontSize = 12.sp)
                }
              }

              Text("Procedural Lo-Fi Tracks", color = TextMuted, fontSize = 12.sp)
              FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
              ) {
                state.soundscapeState.tracks.forEach { track ->
                  val selected = soundSettings.activeTrackId == track.id
                  FilterChip(
                    selected = selected,
                    onClick = { onSelectSoundscapeTrack(track.id) },
                    label = { Text(track.title, fontSize = 11.5.sp) },
                    modifier = Modifier.defaultMinSize(minHeight = 48.dp),
                    colors = FilterChipDefaults.filterChipColors(
                      selectedContainerColor = RoyalBlue,
                      selectedLabelColor = Color.White
                    )
                  )
                }
              }

              ProportionSliderRow(
                label = "Music Master Volume",
                value = soundSettings.masterVolume,
                valueRange = 0.0f..1.0f,
                onValueChange = onSoundscapeMasterVolume
              )
              ProportionSliderRow(
                label = "Ambient: Rain on Glass",
                value = soundSettings.rainVolume,
                valueRange = 0.0f..1.0f,
                onValueChange = {
                  onSoundscapeAmbient(
                    it,
                    soundSettings.snowWindVolume,
                    soundSettings.windChimesVolume,
                    soundSettings.nightAmbienceVolume
                  )
                }
              )
              ProportionSliderRow(
                label = "Ambient: Winter Snow Wind",
                value = soundSettings.snowWindVolume,
                valueRange = 0.0f..1.0f,
                onValueChange = {
                  onSoundscapeAmbient(
                    soundSettings.rainVolume,
                    it,
                    soundSettings.windChimesVolume,
                    soundSettings.nightAmbienceVolume
                  )
                }
              )
              ProportionSliderRow(
                label = "Ambient: Glass Wind Chimes",
                value = soundSettings.windChimesVolume,
                valueRange = 0.0f..1.0f,
                onValueChange = {
                  onSoundscapeAmbient(
                    soundSettings.rainVolume,
                    soundSettings.snowWindVolume,
                    it,
                    soundSettings.nightAmbienceVolume
                  )
                }
              )
              ProportionSliderRow(
                label = "Ambient: Night Crickets",
                value = soundSettings.nightAmbienceVolume,
                valueRange = 0.0f..1.0f,
                onValueChange = {
                  onSoundscapeAmbient(
                    soundSettings.rainVolume,
                    soundSettings.snowWindVolume,
                    soundSettings.windChimesVolume,
                    it
                  )
                }
              )
            }
          }

          Surface(
            color = GlassCardBg,
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
          ) {
            Column(
              modifier = Modifier.padding(12.dp),
              verticalArrangement = Arrangement.spacedBy(10.dp)
            ) {
              Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp)
              ) {
                Icon(Icons.Default.AutoStories, contentDescription = null, tint = MintAccent)
                Text(
                  text = "Bilingual Companion Stories & 3-Day Arc",
                  color = TextPrimary,
                  fontSize = 13.sp,
                  fontWeight = FontWeight.Bold
                )
              }

              val arc = state.storyState.arcProgress
              Text(
                text = "Academy Research Week: Day ${arc.currentChapterIndex + 1}/3 • Completed: ${arc.completedChapterIds.size}",
                color = TextMuted,
                fontSize = 11.5.sp
              )

              Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp)
              ) {
                Button(
                  onClick = onStartTimeOfDayStory,
                  colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
                  modifier = Modifier
                    .weight(1f)
                    .defaultMinSize(minHeight = 48.dp)
                ) {
                  Text("Time-of-Day Story", fontSize = 11.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                OutlinedButton(
                  onClick = onStartResearchArc,
                  modifier = Modifier
                    .weight(1f)
                    .defaultMinSize(minHeight = 48.dp)
                ) {
                  Text("3-Day Arc", fontSize = 11.5.sp, color = MintAccent, maxLines = 1)
                }
              }

              FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
              ) {
                listOf(
                  "morning_desk_greeting" to "Morning Check-In",
                  "sunset_window_reflection" to "Sunset Stretch",
                  "late_night_asmr_rest" to "ASMR Desk Whisper",
                  "cozy_study_check_in" to "Study Check-In"
                ).forEach { (epId, label) ->
                  FilterChip(
                    selected = state.storyState.isActive && state.storyState.episodeId == epId,
                    onClick = { onStartStoryEpisode(epId) },
                    label = { Text(label, fontSize = 11.5.sp) },
                    modifier = Modifier.defaultMinSize(minHeight = 48.dp),
                    colors = FilterChipDefaults.filterChipColors(
                      selectedContainerColor = RoyalBlue,
                      selectedLabelColor = Color.White
                    )
                  )
                }
              }
            }
          }

          Surface(
            color = GlassCardBg,
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f))
          ) {
            Column(
              modifier = Modifier.padding(12.dp),
              verticalArrangement = Arrangement.spacedBy(10.dp)
            ) {
              Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
              ) {
                Column(modifier = Modifier.weight(1f)) {
                  Text(
                    text = "Custom Dance (.vrma)",
                    color = TextPrimary,
                    fontSize = 13.sp,
                    fontWeight = FontWeight.Bold
                  )
                  Text(
                    text = if (state.isVrmaDancePlaying) {
                      "Playing: ${state.activeVrmaDanceName ?: "Custom Dance"}"
                    } else {
                      "Import VRMC_vrm_animation 1.0 files (${state.importedVrmaDances.size} saved)"
                    },
                    color = if (state.isVrmaDancePlaying) MintAccent else TextMuted,
                    fontSize = 11.sp
                  )
                }
                Button(
                  onClick = onImportVrmaDance,
                  colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
                  modifier = Modifier.defaultMinSize(minWidth = 112.dp, minHeight = 48.dp)
                ) {
                  Icon(
                    imageVector = Icons.Default.FolderOpen,
                    contentDescription = "Import .vrma dance",
                    modifier = Modifier.size(16.dp)
                  )
                  Spacer(modifier = Modifier.width(6.dp))
                  Text("Import .vrma", fontSize = 12.sp)
                }
              }

              if (state.isVrmaDancePlaying) {
                OutlinedButton(
                  onClick = onStopVrmaDance,
                  modifier = Modifier
                    .fillMaxWidth()
                    .defaultMinSize(minHeight = 48.dp)
                ) {
                  Icon(
                    imageVector = Icons.Default.Stop,
                    contentDescription = "Stop custom dance",
                    modifier = Modifier.size(16.dp)
                  )
                  Spacer(modifier = Modifier.width(6.dp))
                  Text("Stop Dance", fontSize = 12.sp)
                }
              }

              if (state.importedVrmaDances.isNotEmpty()) {
                FlowRow(
                  horizontalArrangement = Arrangement.spacedBy(8.dp),
                  verticalArrangement = Arrangement.spacedBy(6.dp)
                ) {
                  state.importedVrmaDances.forEach { dance ->
                    val isPlayingThis = state.isVrmaDancePlaying && state.activeVrmaDanceId == dance.id
                    Row(verticalAlignment = Alignment.CenterVertically) {
                      FilterChip(
                        selected = isPlayingThis,
                        onClick = {
                          if (isPlayingThis) onStopVrmaDance() else onPlayVrmaDance(dance)
                        },
                        label = { Text(dance.displayName, fontSize = 11.5.sp) },
                        leadingIcon = {
                          Icon(
                            imageVector = if (isPlayingThis) Icons.Default.Stop else Icons.Default.PlayArrow,
                            contentDescription = if (isPlayingThis) "Stop ${dance.displayName}" else "Play ${dance.displayName}",
                            modifier = Modifier.size(16.dp)
                          )
                        },
                        modifier = Modifier.defaultMinSize(minHeight = 48.dp),
                        colors = FilterChipDefaults.filterChipColors(
                          selectedContainerColor = RoyalBlue,
                          selectedLabelColor = Color.White
                        )
                      )
                      IconButton(
                        onClick = { onDeleteVrmaDance(dance) },
                        modifier = Modifier.defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
                      ) {
                        Icon(
                          imageVector = Icons.Default.DeleteOutline,
                          contentDescription = "Delete ${dance.displayName}",
                          tint = TextMuted,
                          modifier = Modifier.size(18.dp)
                        )
                      }
                    }
                  }
                }
              }

              ProportionSliderRow(
                label = "Dance Speed (${String.format(java.util.Locale.US, "%.2fx", state.vrmaDanceSpeed)})",
                value = state.vrmaDanceSpeed,
                valueRange = 0.25f..2.0f,
                onValueChange = onVrmaDanceSpeed
              )
            }
          }
        }

        4 -> {
          // TAB 4: ENCRYPTED LAN QR SYNC (DESKTOP <-> ANDROID)
          Surface(
            color = GlassCardBg,
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.35f))
          ) {
            Column(
              modifier = Modifier.padding(12.dp),
              verticalArrangement = Arrangement.spacedBy(10.dp)
            ) {
              Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp)
              ) {
                Icon(Icons.Default.Sync, contentDescription = null, tint = MintAccent)
                Text(
                  text = "Encrypted LAN Sync (Desktop ↔ Android)",
                  color = TextPrimary,
                  fontSize = 13.sp,
                  fontWeight = FontWeight.Bold
                )
              }

              Text(
                text = "Open Desktop Settings → Sync QR (or Encrypted LAN QR Sync) and paste the pairing URI below. Strictly private RFC-1918 LAN / loopback only; zero cloud servers.",
                color = TextMuted,
                fontSize = 11.5.sp,
                lineHeight = 16.sp
              )

              OutlinedTextField(
                value = state.lanSyncUriDraft,
                onValueChange = onLanSyncUriChanged,
                label = { Text("miyuki-sync://v2 Pairing URI") },
                placeholder = { Text("miyuki-sync://v2?host=192.168.1.42&port=...", fontSize = 11.5.sp) },
                minLines = 2,
                maxLines = 4,
                modifier = Modifier.fillMaxWidth()
              )

              Button(
                onClick = onPerformLanSync,
                enabled = !state.isLanSyncing && state.lanSyncUriDraft.isNotBlank(),
                colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
                modifier = Modifier
                  .fillMaxWidth()
                  .defaultMinSize(minHeight = 48.dp)
              ) {
                Icon(Icons.Default.Sync, contentDescription = null, modifier = Modifier.size(18.dp))
                Spacer(modifier = Modifier.width(8.dp))
                Text(
                  text = if (state.isLanSyncing) "Syncing Encrypted Bundle..." else "Sync Now with Desktop",
                  fontSize = 12.5.sp
                )
              }

              Surface(
                color = Color(0xFF0B1120),
                shape = RoundedCornerShape(10.dp),
                border = BorderStroke(1.dp, Color.White.copy(alpha = 0.1f)),
                modifier = Modifier.fillMaxWidth()
              ) {
                Column(
                  modifier = Modifier.padding(10.dp),
                  verticalArrangement = Arrangement.spacedBy(4.dp)
                ) {
                  Text(
                    text = state.lanSyncStatusText,
                    color = if (state.lanSyncStatusText.contains("failed", ignoreCase = true)) {
                      MaterialTheme.colorScheme.error
                    } else {
                      MintAccent
                    },
                    fontSize = 11.5.sp,
                    fontWeight = FontWeight.SemiBold
                  )
                  Text(
                    text = "Local Data: ${state.memoryBlocks.size} memory blocks • ${state.messages.size} chat msgs • ${state.dailyFocusHistory.size} focus days",
                    color = TextMuted,
                    fontSize = 11.sp
                  )
                  if (state.lanSyncLastSummary != null) {
                    Text(
                      text = "Last Sync: ${state.lanSyncLastSummary}",
                      color = TextPrimary,
                      fontSize = 11.sp
                    )
                  }
                  Text(
                    text = "Crypto: AES-256-CBC + HMAC-SHA256 (Encrypt-then-MAC)",
                    color = TextMuted,
                    fontSize = 10.5.sp,
                    fontFamily = FontFamily.Monospace
                  )
                }
              }
            }
          }
        }
      }
    }
  }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun StoryCinemaLowerThirdBar(
  state: CompanionUiState,
  onSelectChoice: (Int) -> Unit,
  onDismiss: () -> Unit
) {
  val beat = state.storyState.currentBeat ?: return
  Surface(
    color = GlassBg,
    shape = RoundedCornerShape(20.dp),
    border = BorderStroke(1.dp, if (beat.isAsmrWhisper) Color(0xFFF472B6) else MintAccent.copy(alpha = 0.7f)),
    modifier = Modifier.fillMaxWidth()
  ) {
    Column(
      modifier = Modifier
        .fillMaxWidth()
        .padding(horizontal = 14.dp, vertical = 12.dp),
      verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Row(
          verticalAlignment = Alignment.CenterVertically,
          horizontalArrangement = Arrangement.spacedBy(6.dp),
          modifier = Modifier.weight(1f)
        ) {
          Text(
            text = state.storyState.episodeTitle,
            color = MintAccent,
            fontSize = 12.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis
          )
          if (beat.isAsmrWhisper) {
            Surface(
              color = Color(0x33F472B6),
              shape = RoundedCornerShape(999.dp),
              border = BorderStroke(1.dp, Color(0xFFF472B6))
            ) {
              Row(
                modifier = Modifier.padding(horizontal = 8.dp, vertical = 2.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(4.dp)
              ) {
                Icon(Icons.Default.Headphones, contentDescription = null, tint = Color(0xFFF9A8D4), modifier = Modifier.size(12.dp))
                Text("ASMR", color = Color(0xFFF9A8D4), fontSize = 10.sp, fontWeight = FontWeight.Bold)
              }
            }
          }
        }
        IconButton(onClick = onDismiss, modifier = Modifier.size(48.dp)) {
          Icon(Icons.Default.Close, contentDescription = "Close Story", tint = TextMuted, modifier = Modifier.size(20.dp))
        }
      }

      Text(
        text = state.storyState.displayEnglishLine.ifEmpty { beat.englishLine },
        color = TextPrimary,
        fontSize = 13.5.sp,
        lineHeight = 18.sp
      )
      if (beat.japaneseLine.isNotBlank()) {
        Text(
          text = beat.japaneseLine,
          color = TextMuted,
          fontSize = 11.5.sp,
          lineHeight = 16.sp
        )
      }

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        beat.choices.forEachIndexed { idx, choice ->
          Button(
            onClick = { onSelectChoice(idx) },
            colors = ButtonDefaults.buttonColors(
              containerColor = if (choice.continueIntoLlmChat) RoyalBlue else Color(0xFF17223B)
            ),
            border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.45f)),
            modifier = Modifier.defaultMinSize(minHeight = 48.dp)
          ) {
            Text(
              text = choice.label,
              color = Color.White,
              fontSize = 12.sp,
              fontWeight = FontWeight.SemiBold
            )
          }
        }
      }
    }
  }
}

@Composable
private fun ProportionSliderRow(
  label: String,
  value: Float,
  valueRange: ClosedFloatingPointRange<Float> = 0.0f..1.5f,
  onValueChange: (Float) -> Unit
) {
  Column(modifier = Modifier.fillMaxWidth()) {
    Row(
      modifier = Modifier.fillMaxWidth(),
      horizontalArrangement = Arrangement.SpaceBetween
    ) {
      Text(text = label, color = TextPrimary, fontSize = 12.sp)
      Text(
        text = String.format(Locale.US, "%.2f", value),
        color = MintAccent,
        fontSize = 12.sp,
        fontFamily = FontFamily.Monospace,
        fontWeight = FontWeight.Bold
      )
    }
    Slider(
      value = value,
      onValueChange = onValueChange,
      valueRange = valueRange,
      colors = SliderDefaults.colors(
        thumbColor = MintAccent,
        activeTrackColor = RoyalBlue,
        inactiveTrackColor = Color.White.copy(alpha = 0.16f)
      ),
      modifier = Modifier
        .fillMaxWidth()
        .defaultMinSize(minHeight = 48.dp)
    )
  }
}
