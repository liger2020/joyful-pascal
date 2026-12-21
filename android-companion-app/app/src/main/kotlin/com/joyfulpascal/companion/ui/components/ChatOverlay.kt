package com.joyfulpascal.companion.ui.components

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.Send
import androidx.compose.material.icons.automirrored.filled.VolumeOff
import androidx.compose.material.icons.automirrored.filled.VolumeUp
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.ExpandLess
import androidx.compose.material.icons.filled.ExpandMore
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.MicOff
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.MessageRole
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.theme.GlassBg
import com.joyfulpascal.companion.ui.theme.GlassBorder
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import java.util.Locale

@Composable
fun PureAvatarSubtitleCard(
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
fun GlassmorphicChatOverlay(
  state: CompanionUiState,
  listState: LazyListState,
  onToggleExpand: () -> Unit,
  onQuickPrompt: (String) -> Unit,
  onOpenStudioTab: (Int) -> Unit,
  onDraftChanged: (String) -> Unit,
  onSend: () -> Unit,
  onStopGeneration: () -> Unit = {},
  onMicClick: () -> Unit,
  onToggleTts: () -> Unit,
  onPickStudyImage: (() -> Unit)? = null,
  onClearStudyImage: (() -> Unit)? = null,
  onLoadOlderMessages: (() -> Unit)? = null,
  onToggleChatSearch: (() -> Unit)? = null,
  onChatSearchQueryChanged: ((String) -> Unit)? = null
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
            QuickPromptChip(
              label = label,
              clickLabel = "Send quick prompt $label",
              onClick = { onQuickPrompt(prompt) }
            )
          }
          item {
            QuickPromptChip(
              label = "🎛️ Body & Pose Sliders",
              clickLabel = "Open Body & Pose Sliders studio tab",
              containerColor = Color(0x336EE7B7),
              borderColor = MintAccent,
              textColor = MintAccent,
              fontWeight = FontWeight.SemiBold,
              onClick = { onOpenStudioTab(0) }
            )
          }
          item {
            QuickPromptChip(
              label = "🎵 Sound & Story",
              clickLabel = "Open Soundscape and Story studio tab",
              borderColor = MintAccent.copy(alpha = 0.5f),
              onClick = { onOpenStudioTab(3) }
            )
          }
          item {
            QuickPromptChip(
              label = "🔗 LAN Sync",
              clickLabel = "Open Encrypted LAN Sync studio tab",
              borderColor = RoyalBlue.copy(alpha = 0.7f),
              onClick = { onOpenStudioTab(4) }
            )
          }
          item {
            QuickPromptChip(
              label = "📚 Study",
              clickLabel = "Open Study and Vision Coach studio tab",
              borderColor = MintAccent.copy(alpha = 0.6f),
              onClick = { onOpenStudioTab(6) }
            )
          }
          if (onToggleChatSearch != null) {
            item {
              QuickPromptChip(
                label = if (state.chatHistoryState.isSearchActive) "✖ Close Search" else "🔎 Search",
                clickLabel = "Search encrypted chat archive",
                borderColor = MintAccent.copy(alpha = 0.65f),
                onClick = onToggleChatSearch
              )
            }
          }
          if (onPickStudyImage != null) {
            item {
              QuickPromptChip(
                label = "📷 Photo",
                clickLabel = "Attach photo or screenshot in RAM",
                borderColor = MintAccent.copy(alpha = 0.7f),
                onClick = onPickStudyImage
              )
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
          Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
            if (state.chatHistoryState.isSearchActive && onChatSearchQueryChanged != null) {
              OutlinedTextField(
                value = state.chatHistoryState.searchQuery,
                onValueChange = onChatSearchQueryChanged,
                placeholder = { Text("Search encrypted chat archive...", fontSize = 12.sp, color = TextMuted) },
                singleLine = true,
                leadingIcon = { Icon(Icons.Default.Search, contentDescription = null, tint = MintAccent, modifier = Modifier.size(18.dp)) },
                trailingIcon = {
                  if (state.chatHistoryState.searchQuery.isNotEmpty()) {
                    IconButton(onClick = { onChatSearchQueryChanged("") }, modifier = Modifier.size(48.dp)) {
                      Icon(Icons.Default.Close, contentDescription = "Clear chat search", tint = TextMuted, modifier = Modifier.size(16.dp))
                    }
                  }
                },
                colors = OutlinedTextFieldDefaults.colors(
                  focusedTextColor = TextPrimary,
                  unfocusedTextColor = TextPrimary,
                  focusedBorderColor = MintAccent,
                  unfocusedBorderColor = GlassBorder
                ),
                modifier = Modifier.fillMaxWidth()
              )
            }

            val displayedList = if (state.chatHistoryState.isSearchActive && state.chatHistoryState.searchQuery.isNotBlank()) {
              state.chatHistoryState.searchResults
            } else {
              state.messages
            }

            LazyColumn(
              state = listState,
              modifier = Modifier
                .fillMaxWidth()
                .heightIn(min = 95.dp, max = 185.dp),
              verticalArrangement = Arrangement.spacedBy(6.dp)
            ) {
              if (!state.chatHistoryState.isSearchActive && state.chatHistoryState.hasMoreOlder && onLoadOlderMessages != null) {
                item(key = "load_older_history_btn") {
                  QuickPromptChip(
                    label = if (state.chatHistoryState.isLoadingOlder) {
                      "Loading older messages..."
                    } else {
                      "⬆ Load older (${state.chatHistoryState.totalMessageCount} stored)"
                    },
                    clickLabel = "Load older encrypted chat messages",
                    borderColor = MintAccent.copy(alpha = 0.6f),
                    textColor = MintAccent,
                    onClick = onLoadOlderMessages
                  )
                }
              }
              if (state.chatHistoryState.isSearchActive && state.chatHistoryState.searchQuery.isNotBlank() && displayedList.isEmpty()) {
                item(key = "search_empty_hint") {
                  Text(
                    text = "No archived messages matched \"${state.chatHistoryState.searchQuery}\".",
                    color = TextMuted,
                    fontSize = 11.5.sp,
                    modifier = Modifier.padding(6.dp)
                  )
                }
              }
              items(displayedList, key = { it.id }) { msg ->
                ChatBubbleItem(
                  msg = msg,
                  characterName = state.settings.characterName
                )
              }
            }
          }
        }
      }

      if (state.attachedStudyImageLabel != null || state.attachedStudyImageBitmap != null) {
        Surface(
          color = Color(0xFF0F172A),
          shape = RoundedCornerShape(10.dp),
          border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.55f)),
          modifier = Modifier.fillMaxWidth()
        ) {
          Row(
            modifier = Modifier.padding(horizontal = 10.dp, vertical = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween
          ) {
            Text(
              text = "📷 ${state.attachedStudyImageLabel ?: "Image attached (RAM-only)"}",
              color = MintAccent,
              fontSize = 11.sp,
              maxLines = 1,
              overflow = TextOverflow.Ellipsis,
              modifier = Modifier.weight(1f)
            )
            if (onClearStudyImage != null) {
              QuickPromptChip(
                label = "Clear",
                clickLabel = "Clear attached study image",
                borderColor = Color.White.copy(alpha = 0.25f),
                onClick = onClearStudyImage
              )
            }
          }
        }
      }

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
              text = when {
                state.isListeningVoice -> "Listening to your voice..."
                state.attachedStudyImageBitmap != null -> "Add a question or tap Send to explain photo..."
                else -> "Ask ${state.settings.characterName} (Gemini Nano)..."
              },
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

        val hasSendableContent = state.draftInput.isNotBlank() || state.attachedStudyImageBitmap != null
        val canStop = (state.isGenerating || state.isSpeaking) && !hasSendableContent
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
            enabled = hasSendableContent,
            modifier = Modifier.size(48.dp)
          ) {
            Box(
              modifier = Modifier
                .size(40.dp)
                .clip(CircleShape)
                .background(
                  if (hasSendableContent) {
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
fun QuickPromptChip(
  label: String,
  clickLabel: String,
  onClick: () -> Unit,
  containerColor: Color = GlassCardBg,
  borderColor: Color = Color.White.copy(alpha = 0.14f),
  textColor: Color = TextPrimary,
  fontWeight: FontWeight = FontWeight.Medium
) {
  Surface(
    color = containerColor,
    shape = RoundedCornerShape(999.dp),
    border = BorderStroke(1.dp, borderColor),
    modifier = Modifier
      .defaultMinSize(minHeight = 40.dp)
      .clickable(
        role = Role.Button,
        onClickLabel = clickLabel,
        onClick = onClick
      )
  ) {
    Box(
      contentAlignment = Alignment.Center,
      modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp)
    ) {
      Text(
        text = label,
        color = textColor,
        fontSize = 11.sp,
        fontWeight = fontWeight
      )
    }
  }
}

@Composable
fun ChatBubbleItem(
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
