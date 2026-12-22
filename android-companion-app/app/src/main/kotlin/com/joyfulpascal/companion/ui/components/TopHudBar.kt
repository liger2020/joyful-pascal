package com.joyfulpascal.companion.ui.components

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
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Tune
import androidx.compose.material.icons.filled.Visibility
import androidx.compose.material.icons.filled.VisibilityOff
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.CompanionBondAndRoutineEngine
import com.joyfulpascal.companion.ai.CompanionMoodKind
import com.joyfulpascal.companion.data.NanoStatus
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.theme.GlassBg
import com.joyfulpascal.companion.ui.theme.GlassBorder
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import java.util.Locale
import kotlinx.coroutines.delay

@Composable
fun TopHudBar(
  state: CompanionUiState,
  onRefreshNano: () -> Unit,
  onSelectCamera: (String) -> Unit,
  onTogglePureAvatar: () -> Unit,
  onOpenStudio: () -> Unit,
  isGestureMirrorActive: Boolean = false
) {
  if (state.isPureAvatarMode) {
    Row(
      modifier = Modifier.fillMaxWidth(),
      horizontalArrangement = Arrangement.End,
      verticalAlignment = Alignment.CenterVertically
    ) {
      Surface(
        color = GlassBg.copy(alpha = 0.82f),
        shape = RoundedCornerShape(999.dp),
        border = BorderStroke(1.dp, GlassBorder)
      ) {
        Row(
          modifier = Modifier.padding(horizontal = 6.dp, vertical = 2.dp),
          verticalAlignment = Alignment.CenterVertically,
          horizontalArrangement = Arrangement.spacedBy(2.dp)
        ) {
          if (state.isCameraActive) {
            Box(
              modifier = Modifier
                .padding(start = 6.dp, end = 4.dp)
                .size(10.dp)
                .clip(CircleShape)
                .background(Color(0xFF34D399))
                .semantics { contentDescription = "AR Camera Active Privacy Indicator" }
            )
          }
          IconButton(
            onClick = onTogglePureAvatar,
            modifier = Modifier.size(48.dp)
          ) {
            Icon(
              imageVector = Icons.Default.VisibilityOff,
              contentDescription = "Exit Pure Avatar View",
              tint = MintAccent,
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
    }
    return
  }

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
          } else if (isGestureMirrorActive) {
            Row(
              verticalAlignment = Alignment.CenterVertically,
              modifier = Modifier
                .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
                .clip(RoundedCornerShape(999.dp))
                .background(Color(0xFF1E3A8A))
                .border(1.dp, MintAccent, RoundedCornerShape(999.dp))
                .semantics { contentDescription = "Front Camera Gesture Mirror Active, On-device RAM-only" }
                .padding(horizontal = 10.dp, vertical = 6.dp)
            ) {
              Box(
                modifier = Modifier
                  .size(8.dp)
                  .clip(CircleShape)
                  .background(MintAccent)
              )
              Spacer(modifier = Modifier.width(6.dp))
              Text(
                text = "Gesture Mirror • RAM",
                color = Color(0xFFEFF6FF),
                fontSize = 10.5.sp,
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
fun AvatarStateStrip(
  state: CompanionUiState,
  onDismissBanner: () -> Unit,
  showStatusBanner: Boolean = true,
  onCycleRoutine: () -> Unit = {}
) {
  if (showStatusBanner) {
    LaunchedEffect(state.statusBannerMessage) {
      if (state.statusBannerMessage != null) {
        delay(5000L)
        onDismissBanner()
      }
    }
  }

  Column(
    modifier = Modifier.fillMaxWidth(),
    verticalArrangement = Arrangement.spacedBy(6.dp)
  ) {
    val isAsmrHeadRest = state.activeActivity.equals("AsmrHeadRest", ignoreCase = true)
    if (!isAsmrHeadRest) {
      val moodKind = CompanionBondAndRoutineEngine.parseMood(state.bondState.mood)
      val moodDotColor = when (moodKind) {
        CompanionMoodKind.Joyful -> Color(0xFFFACC57)
        CompanionMoodKind.Playful -> Color(0xFFF58FC7)
        CompanionMoodKind.Focused -> Color(0xFF38BDF8)
        CompanionMoodKind.Shy -> Color(0xFFFA9EAD)
        CompanionMoodKind.Sleepy -> Color(0xFFADB8FA)
        CompanionMoodKind.Cozy -> MintAccent
      }
      val bondSummary = CompanionBondAndRoutineEngine.formatBadgeSummary(
        slot = state.activeRoutineSlot,
        mood = moodKind,
        energy01 = state.bondState.energy01,
        bondLevel = state.bondState.bondLevel
      )
      Box(
        modifier = Modifier
          .defaultMinSize(minHeight = 48.dp)
          .clip(RoundedCornerShape(999.dp))
          .clickable(
            role = Role.Button,
            onClickLabel = "Cycle living routine preview",
            onClick = onCycleRoutine
          ),
        contentAlignment = Alignment.CenterStart
      ) {
        Surface(
          color = Color(0xCC0F172A),
          shape = RoundedCornerShape(999.dp),
          border = BorderStroke(1.dp, moodDotColor.copy(alpha = 0.55f))
        ) {
          Row(
            modifier = Modifier.padding(horizontal = 10.dp, vertical = 5.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(6.dp)
          ) {
            Box(
              modifier = Modifier
                .size(7.dp)
                .clip(CircleShape)
                .background(moodDotColor)
            )
            Text(
              text = bondSummary,
              color = TextPrimary,
              fontSize = 10.5.sp,
              fontWeight = FontWeight.SemiBold,
              maxLines = 1,
              overflow = TextOverflow.Ellipsis
            )
          }
        }
      }
    }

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

    if (showStatusBanner) {
      StatusBannerBar(
        message = state.statusBannerMessage,
        onDismiss = onDismissBanner,
        modifier = Modifier.fillMaxWidth()
      )
    }
  }
}

@Composable
fun StatusBannerBar(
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
fun SmallTelemetryBadge(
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
