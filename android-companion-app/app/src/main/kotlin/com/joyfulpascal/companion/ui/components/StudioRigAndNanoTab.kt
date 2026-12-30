package com.joyfulpascal.companion.ui.components

import android.os.Build
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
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
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.AutoAwesome
import androidx.compose.material.icons.filled.DeleteOutline
import androidx.compose.material.icons.filled.Psychology
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.FlowManualOverride
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.NanoStatus
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.main.FlowGuardianUiState
import com.joyfulpascal.companion.ui.main.MobileThermalBudgetFormatter
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioRigTab(
  state: CompanionUiState,
  onSelectEmotion: (String) -> Unit,
  onSelectGesture: (String) -> Unit,
  onTriggerViseme: (String?) -> Unit,
  onToggleAutoTalk: () -> Unit,
  flowGuardianState: FlowGuardianUiState = FlowGuardianUiState(),
  onToggleFlowArmed: (Boolean) -> Unit = {},
  onFlowManualOverride: (FlowManualOverride) -> Unit = {},
  onReleaseFlowShield: () -> Unit = {},
  onToggleFlowSoftenSoundscape: (Boolean) -> Unit = {},
  onToggleFlowAutoSipTea: (Boolean) -> Unit = {},
  onAddFlowAllowlist: (String) -> Unit = {},
  onRemoveFlowAllowlist: (String) -> Unit = {}
) {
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

  StudioFlowGuardianCard(
    uiState = flowGuardianState,
    onToggleArmed = onToggleFlowArmed,
    onManualOverride = onFlowManualOverride,
    onReleaseShield = onReleaseFlowShield,
    onToggleSoftenSoundscape = onToggleFlowSoftenSoundscape,
    onToggleAutoSipTea = onToggleFlowAutoSipTea,
    onAddAllowlistProcess = onAddFlowAllowlist,
    onRemoveAllowlistProcess = onRemoveFlowAllowlist
  )
}

@Composable
fun StudioNanoTab(
  state: CompanionUiState,
  onRefreshNano: () -> Unit,
  onExtractMemoryNano: () -> Unit,
  onRemoveMemory: (String) -> Unit,
  onAddMemory: (String) -> Unit,
  onUpdateSettings: (CompanionSettings) -> Unit,
  onClearChat: () -> Unit,
  onToggleReminder: (String) -> Unit = {},
  onDeleteReminder: (String) -> Unit = {},
  onDeleteQuickNote: (String) -> Unit = {},
  onUndoAssistantAction: (String) -> Unit = {},
  onUndoLastAssistantAction: () -> Unit = {},
  onToggleEcoLongevity: (Boolean) -> Unit = {},
  lanternGuardrailsState: com.joyfulpascal.companion.ui.main.LanternGuardrailsUiState? = null,
  onToggleLanternEnabled: (Boolean) -> Unit = {},
  onSelectLanternPosture: (com.joyfulpascal.companion.ai.LanternPosture) -> Unit = {},
  onToggleLanternAntiManipulation: (Boolean) -> Unit = {},
  onToggleLanternHumanCompass: (Boolean) -> Unit = {},
  onToggleLanternLocalReflection: (Boolean) -> Unit = {},
  onToggleLanternSnooze: () -> Unit = {},
  onCycleLanternQuietHours: () -> Unit = {},
  onAdjustLanternMarathon: (Int) -> Unit = {},
  onRecordLanternBreak: () -> Unit = {},
  onRecordLanternReachedOut: () -> Unit = {},
  onClearLanternAuditLog: () -> Unit = {},
  gentleSenseState: com.joyfulpascal.companion.ui.main.GentleSenseUiState? = null,
  onToggleGentleMasterOptIn: (Boolean) -> Unit = {},
  onToggleGentleVocalProsody: (Boolean) -> Unit = {},
  onToggleGentleCadenceTimestamps: (Boolean) -> Unit = {},
  onToggleGentleFeedMoodWeather: (Boolean) -> Unit = {},
  onToggleGentleBreakNudges: (Boolean) -> Unit = {},
  onSelectGentleProfile: (com.joyfulpascal.companion.ai.GentleSenseSensitivityProfile) -> Unit = {},
  onPurgeGentleRam: () -> Unit = {},
  onCalibrateGentleBaseline: () -> Unit = {}
) {
  val deviceModel = Build.MODEL.ifBlank { "Android Device" }
  var personaNameDraft by remember(state.settings.characterName) {
    mutableStateOf(state.settings.characterName)
  }
  var systemPromptDraft by remember(state.settings.systemPrompt) {
    mutableStateOf(state.settings.systemPrompt)
  }
  var newMemoryDraft by remember { mutableStateOf("") }
  var showClearChatConfirm by remember { mutableStateOf(false) }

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
        is NanoStatus.Unavailable -> ns.reason
      }
      Text(text = detailText, color = TextMuted, fontSize = 11.5.sp, lineHeight = 16.sp)
      HorizontalDivider(color = Color.White.copy(alpha = 0.08f))
      Text(
        text = MobileThermalBudgetFormatter.formatBudgetLine(state.performanceTier, state.isGenerating),
        color = MintAccent,
        fontSize = 11.sp,
        lineHeight = 15.sp
      )
      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Text(
          text = "F8 Longevity Eco Mode (Cool Battery + SQLite WAL)",
          color = TextMuted,
          fontSize = 11.sp,
          modifier = Modifier.weight(1f)
        )
        FilterChip(
          selected = state.ecoLongevityEnabled,
          onClick = { onToggleEcoLongevity(!state.ecoLongevityEnabled) },
          label = { Text(if (state.ecoLongevityEnabled) "Eco ON" else "Eco OFF", fontSize = 11.sp) },
          colors = FilterChipDefaults.filterChipColors(
            selectedContainerColor = MintAccent.copy(alpha = 0.25f),
            selectedLabelColor = MintAccent
          )
        )
      }
    }
  }

  if (lanternGuardrailsState != null) {
    StudioLanternGuardrailsCard(
      uiState = lanternGuardrailsState,
      onToggleEnabled = onToggleLanternEnabled,
      onSelectPosture = onSelectLanternPosture,
      onToggleAntiManipulation = onToggleLanternAntiManipulation,
      onToggleHumanCompass = onToggleLanternHumanCompass,
      onToggleLocalReflection = onToggleLanternLocalReflection,
      onToggleSnooze = onToggleLanternSnooze,
      onCycleQuietHours = onCycleLanternQuietHours,
      onAdjustMarathon = onAdjustLanternMarathon,
      onRecordBreak = onRecordLanternBreak,
      onRecordReachedOut = onRecordLanternReachedOut,
      onClearAuditLog = onClearLanternAuditLog
    )
  }

  if (gentleSenseState != null) {
    StudioGentleSenseCard(
      uiState = gentleSenseState,
      onToggleMasterOptIn = onToggleGentleMasterOptIn,
      onToggleVocalProsody = onToggleGentleVocalProsody,
      onToggleCadenceTimestamps = onToggleGentleCadenceTimestamps,
      onToggleFeedMoodWeather = onToggleGentleFeedMoodWeather,
      onToggleGentleNudges = onToggleGentleBreakNudges,
      onSelectProfile = onSelectGentleProfile,
      onPurgeRam = onPurgeGentleRam,
      onCalibrateBaseline = onCalibrateGentleBaseline
    )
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

  AssistantVaultSectionCard(
    reminders = state.assistantReminders,
    quickNotes = state.assistantQuickNotes,
    onToggleReminder = onToggleReminder,
    onDeleteReminder = onDeleteReminder,
    onDeleteQuickNote = onDeleteQuickNote
  )

  if (state.assistantUndoJournal.isNotEmpty()) {
    Surface(
      color = GlassCardBg,
      shape = RoundedCornerShape(14.dp),
      border = BorderStroke(1.dp, Color(0xFFF59E0B).copy(alpha = 0.35f))
    ) {
      Column(
        modifier = Modifier.fillMaxWidth().padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.SpaceBetween,
          verticalAlignment = Alignment.CenterVertically
        ) {
          Text(
            text = "Reversible Action Undo Journal (${state.assistantUndoJournal.count { !it.rolledBack }} active)",
            color = TextPrimary,
            fontSize = 12.5.sp,
            fontWeight = FontWeight.Bold
          )
          OutlinedButton(
            onClick = onUndoLastAssistantAction,
            enabled = state.assistantUndoJournal.any { !it.rolledBack },
            contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp),
            modifier = Modifier.defaultMinSize(minHeight = 48.dp)
          ) {
            Text("Undo Last", color = Color(0xFFFBBF24), fontSize = 11.sp)
          }
        }
        state.assistantUndoJournal.take(5).forEach { entry ->
          Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
          ) {
            val tag = if (entry.taintLabel.isNotBlank()) "[${entry.taintLabel}] " else ""
            val prefix = if (entry.rolledBack) "[Undone] " else ""
            Text(
              text = "$prefix$tag${entry.summary}",
              color = if (entry.rolledBack) TextMuted else TextPrimary,
              fontSize = 11.sp,
              maxLines = 2,
              overflow = TextOverflow.Ellipsis,
              modifier = Modifier.weight(1f)
            )
            if (!entry.rolledBack) {
              TextButton(onClick = { onUndoAssistantAction(entry.entryId) }) {
                Text("Undo", color = Color(0xFFFBBF24), fontSize = 11.sp)
              }
            }
          }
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
