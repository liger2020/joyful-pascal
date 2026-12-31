package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.FolderOpen
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.ChameleonLightSource
import com.joyfulpascal.companion.ai.DeskWindow3DMode
import com.joyfulpascal.companion.ai.DeskWindowInputSource
import com.joyfulpascal.companion.ai.RoomAcousticPreset
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.LookDevShaderLabProfile
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.main.DeskWindow3DUiState
import com.joyfulpascal.companion.ui.main.LookDevLabUiState
import com.joyfulpascal.companion.ui.main.MoodWeatherUiState
import com.joyfulpascal.companion.ui.main.RealityLockUiState
import com.joyfulpascal.companion.ui.main.WardrobeStudioUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioAvatarTab(
  state: CompanionUiState,
  onUpdateBody: (Float, Float, Float, Float) -> Unit,
  onResetBody: () -> Unit,
  onSwitchBundledModel: (String) -> Unit,
  onPickCustomModel: () -> Unit,
  onUpdateSettings: (CompanionSettings) -> Unit,
  onSelectEnvironmentPreset: (String) -> Unit,
  onSelectWorkPeriod: (String) -> Unit,
  onSelectWeatherPreset: (String) -> Unit,
  onSelectActivity: (String) -> Unit,
  onSelectRenderStyle: (String) -> Unit,
  onSelectRoomStage: (String) -> Unit,
  onRoomRealismBlendChanged: (Float) -> Unit,
  onPickGaussianSplat: () -> Unit = {},
  wardrobeState: WardrobeStudioUiState = WardrobeStudioUiState(),
  onSelectFabricPreset: (String) -> Unit = {},
  onSelectWeaveMode: (String) -> Unit = {},
  onSelectPrimaryTint: (String) -> Unit = {},
  onSelectAccentTint: (String) -> Unit = {},
  onRoughnessChanged: (Float) -> Unit = {},
  onSheenChanged: (Float) -> Unit = {},
  onMetallicTrimChanged: (Float) -> Unit = {},
  onResetFabric: () -> Unit = {},
  onSelectBuiltInAccessory: (String, String) -> Unit = { _, _ -> },
  onPickCustomAccessoryGlb: (String) -> Unit = {},
  onClearModularSlot: (String) -> Unit = {},
  onToggleDeskChairColliders: (Boolean) -> Unit = {},
  lookDevLabState: LookDevLabUiState = LookDevLabUiState(),
  onSelectLookDevPreset: (String) -> Unit = {},
  onUpdateLookDevProfile: ((LookDevShaderLabProfile) -> LookDevShaderLabProfile) -> Unit = {},
  onRebakeFaceSdf: () -> Unit = {},
  onResetLookDevLab: () -> Unit = {},
  onSelectLumenMirrorTier: (String) -> Unit = {},
  moodWeatherState: MoodWeatherUiState = MoodWeatherUiState(),
  onToggleMoodWeatherAuto: (Boolean) -> Unit = {},
  onToggleMoodWeatherLock: (Boolean) -> Unit = {},
  onPreviewMoodAtmosphere: (String) -> Unit = {},
  onMoodWeatherIntensityChanged: (Float) -> Unit = {},
  realityLockState: RealityLockUiState = RealityLockUiState(),
  onToggleRealityLockMaster: (Boolean) -> Unit = {},
  onSelectRealityLockLightSource: (ChameleonLightSource) -> Unit = {},
  onRealityLockStrengthChanged: (Float) -> Unit = {},
  onRealityLockKelvinChanged: (Float) -> Unit = {},
  onSelectRealityLockAcousticPreset: (RoomAcousticPreset) -> Unit = {},
  onRealityLockWetScaleChanged: (Float) -> Unit = {},
  onToggleRealityLockLanSync: (Boolean) -> Unit = {},
  deskWindow3DState: DeskWindow3DUiState = DeskWindow3DUiState(),
  onToggleDeskWindow3DEnabled: (Boolean) -> Unit = {},
  onSelectDeskWindow3DMode: (DeskWindow3DMode) -> Unit = {},
  onSelectDeskWindow3DInputSource: (DeskWindowInputSource) -> Unit = {},
  onDeskWindow3DDepthChanged: (Float) -> Unit = {},
  onDeskWindow3DIpdChanged: (Float) -> Unit = {},
  onRecenterDeskWindow3D: () -> Unit = {}
) {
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

  StudioWardrobeCard(
    wardrobeState = wardrobeState,
    onSelectFabricPreset = onSelectFabricPreset,
    onSelectWeaveMode = onSelectWeaveMode,
    onSelectPrimaryTint = onSelectPrimaryTint,
    onSelectAccentTint = onSelectAccentTint,
    onRoughnessChanged = onRoughnessChanged,
    onSheenChanged = onSheenChanged,
    onMetallicTrimChanged = onMetallicTrimChanged,
    onResetFabric = onResetFabric,
    onSelectBuiltInAccessory = onSelectBuiltInAccessory,
    onPickCustomAccessoryGlb = onPickCustomAccessoryGlb,
    onClearModularSlot = onClearModularSlot,
    onToggleDeskChairColliders = onToggleDeskChairColliders
  )

  StudioLookDevLabCard(
    labState = lookDevLabState,
    onSelectPreset = onSelectLookDevPreset,
    onUpdateProfile = onUpdateLookDevProfile,
    onRebakeSdf = onRebakeFaceSdf,
    onResetLab = onResetLookDevLab,
    onSelectLumenMirrorTier = onSelectLumenMirrorTier
  )

  StudioMoodWeatherCard(
    moodState = moodWeatherState,
    onToggleAuto = onToggleMoodWeatherAuto,
    onToggleLock = onToggleMoodWeatherLock,
    onPreviewPreset = onPreviewMoodAtmosphere,
    onIntensityChanged = onMoodWeatherIntensityChanged
  )

  StudioDeskWindow3DCard(
    uiState = deskWindow3DState,
    onToggleEnabled = onToggleDeskWindow3DEnabled,
    onSelectMode = onSelectDeskWindow3DMode,
    onSelectInputSource = onSelectDeskWindow3DInputSource,
    onDepthStrengthChanged = onDeskWindow3DDepthChanged,
    onComfortIpdChanged = onDeskWindow3DIpdChanged,
    onRecenterNeutral = onRecenterDeskWindow3D
  )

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
        val activeRenderStyle = MiyukiBridgeScriptBuilder.normalizeRenderStyle(state.settings.avatarRenderStyle)
        listOf(
          "Auto" to "Auto",
          "AnimeToon" to "Anime Cel",
          "SemiRealisticPBR" to "Semi-Real PBR"
        ).forEach { (styleId, label) ->
          StudioChip(
            label = label,
            selected = activeRenderStyle == styleId,
            semanticsDesc = "Select $label render style",
            onClick = { onSelectRenderStyle(styleId) }
          )
        }
      }

      Text("3D Stage", color = TextMuted, fontSize = 12.sp)
      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        val activeStage = MiyukiBridgeScriptBuilder.normalizeRoomStage(state.settings.backdropPreset)
        listOf(
          "Cozy Study Desk" to "Study Desk",
          "Modern Loft" to "Modern Loft",
          "Cafe Window" to "Cafe Window",
          "Night Balcony" to "Night Balcony",
          "Gaussian Splat Room" to "Gaussian Splat Room",
          "Studio Stage" to "Studio Stage"
        ).forEach { (stageId, label) ->
          StudioChip(
            label = label,
            selected = activeStage == stageId,
            semanticsDesc = "Select $label 3D stage",
            onClick = { onSelectRoomStage(stageId) }
          )
        }
      }

      OutlinedButton(
        onClick = onPickGaussianSplat,
        modifier = Modifier
          .fillMaxWidth()
          .defaultMinSize(minHeight = 48.dp)
      ) {
        Icon(Icons.Default.FolderOpen, contentDescription = null, tint = MintAccent, modifier = Modifier.size(16.dp))
        Spacer(modifier = Modifier.width(6.dp))
        Text(
          text = state.activeSplatName?.let { "Import .splat/.ply (Active: $it)" } ?: "Import .splat/.ply",
          color = MintAccent,
          fontSize = 12.sp,
          maxLines = 1,
          overflow = TextOverflow.Ellipsis
        )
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

      StudioRealityLockCard(
        uiState = realityLockState,
        onToggleMaster = onToggleRealityLockMaster,
        onSelectLightSource = onSelectRealityLockLightSource,
        onStrengthChanged = onRealityLockStrengthChanged,
        onManualKelvinChanged = onRealityLockKelvinChanged,
        onSelectAcousticPreset = onSelectRealityLockAcousticPreset,
        onWetScaleChanged = onRealityLockWetScaleChanged,
        onToggleLanScalarSync = onToggleRealityLockLanSync
      )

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
          StudioChip(
            label = label,
            selected = state.settings.interactionLiveliness == presetId,
            semanticsDesc = "Select $label interaction liveliness",
            onClick = { onUpdateSettings(state.settings.copy(interactionLiveliness = presetId)) }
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
          StudioChip(
            label = label,
            selected = state.settings.environmentPreset == presetId,
            semanticsDesc = "Select $label environment preset",
            onClick = { onSelectEnvironmentPreset(presetId) }
          )
        }
      }

      Text("Work Period", color = TextMuted, fontSize = 12.sp)
      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        listOf("Auto", "Morning", "Noon", "Sunset", "Night").forEach { period ->
          StudioChip(
            label = period,
            selected = state.settings.workPeriod == period,
            semanticsDesc = "Select $period work period",
            onClick = { onSelectWorkPeriod(period) }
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
          StudioChip(
            label = label,
            selected = state.settings.weatherPreset == presetId,
            semanticsDesc = "Select $label weather preset",
            onClick = { onSelectWeatherPreset(presetId) }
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
          StudioChip(
            label = label,
            selected = state.activeActivity == activityId,
            semanticsDesc = "Select $label companion activity",
            onClick = { onSelectActivity(activityId) }
          )
        }
      }
    }
  }
}

@Composable
private fun StudioChip(
  label: String,
  selected: Boolean,
  semanticsDesc: String,
  onClick: () -> Unit
) {
  FilterChip(
    selected = selected,
    onClick = onClick,
    label = { Text(label, fontSize = 11.5.sp) },
    modifier = Modifier
      .defaultMinSize(minHeight = 48.dp)
      .semantics { contentDescription = semanticsDesc },
    colors = FilterChipDefaults.filterChipColors(
      selectedContainerColor = RoyalBlue,
      selectedLabelColor = Color.White
    )
  )
}
