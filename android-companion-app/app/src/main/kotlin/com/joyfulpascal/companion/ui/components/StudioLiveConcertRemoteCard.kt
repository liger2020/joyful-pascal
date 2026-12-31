package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.ConcertRemoteCommandVerb
import com.joyfulpascal.companion.ui.main.LiveConcertRemoteUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

/**
 * Feature #15 (C3) Encrypted LAN v3 Live Concert Backstage Remote card mounted inside
 * Tab 5 ([StudioSquadTab]). All touch targets strictly enforce Material 3 >= 48.dp height/width.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioLiveConcertRemoteCard(
  concertState: LiveConcertRemoteUiState,
  onSendCommand: (ConcertRemoteCommandVerb, String) -> Unit,
  onPollStatus: () -> Unit
) {
  val snap = concertState.snapshot
  val isEncore = snap.phase.equals("Encore", ignoreCase = true)
  val isLive = snap.phase.equals("Performing", ignoreCase = true) ||
    isEncore ||
    snap.phase.equals("Countdown", ignoreCase = true)
  val isPaused = snap.phase.equals("Paused", ignoreCase = true)

  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.34f))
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
            text = "Live Concert Backstage Remote",
            color = TextPrimary,
            fontSize = 13.sp,
            fontWeight = FontWeight.Bold
          )
          Text(
            text = if (isEncore) {
              "ENCORE · ${snap.trackTitle} (${snap.bpm.toInt()} BPM)"
            } else {
              "${snap.phase} · ${snap.setlistIndex + 1}/3 ${snap.trackTitle} (${snap.bpm.toInt()} BPM)"
            },
            color = if (isLive) MintAccent else TextMuted,
            fontSize = 11.sp
          )
        }
        OutlinedButton(
          onClick = onPollStatus,
          modifier = Modifier
            .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
            .semantics { contentDescription = "Sync Desktop Live Concert status" }
        ) {
          Icon(Icons.Default.Refresh, contentDescription = null, modifier = Modifier.size(16.dp))
          Spacer(modifier = Modifier.width(4.dp))
          Text(snap.vramTierLabel, fontSize = 11.sp)
        }
      }

      LinearProgressIndicator(
        progress = { snap.hypeMeter01.coerceIn(0f, 1f) },
        modifier = Modifier.fillMaxWidth(),
        color = MintAccent,
        trackColor = Color(0xFF1A2540)
      )

      // Transport Controls
      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        Button(
          onClick = {
            if (isLive || isPaused) onSendCommand(ConcertRemoteCommandVerb.Stop, "")
            else onSendCommand(ConcertRemoteCommandVerb.Play, "")
          },
          colors = ButtonDefaults.buttonColors(
            containerColor = if (isLive || isPaused) Color(0xFFEF4444) else RoyalBlue
          ),
          modifier = Modifier.defaultMinSize(minWidth = 92.dp, minHeight = 48.dp)
        ) {
          Icon(
            imageVector = if (isLive || isPaused) Icons.Default.Stop else Icons.Default.PlayArrow,
            contentDescription = null,
            modifier = Modifier.size(16.dp)
          )
          Spacer(modifier = Modifier.width(4.dp))
          Text(if (isLive || isPaused) "Stop" else "Start Show", fontSize = 11.5.sp)
        }

        OutlinedButton(
          onClick = {
            onSendCommand(if (isPaused) ConcertRemoteCommandVerb.Play else ConcertRemoteCommandVerb.Pause, "")
          },
          enabled = isLive || isPaused,
          modifier = Modifier.defaultMinSize(minWidth = 72.dp, minHeight = 48.dp)
        ) {
          Text(if (isPaused) "Resume" else "Pause", fontSize = 11.5.sp)
        }

        OutlinedButton(
          onClick = { onSendCommand(ConcertRemoteCommandVerb.NextTrack, "") },
          modifier = Modifier.defaultMinSize(minWidth = 68.dp, minHeight = 48.dp)
        ) {
          Text("Next", fontSize = 11.5.sp)
        }

        Button(
          onClick = { onSendCommand(ConcertRemoteCommandVerb.Encore, "") },
          colors = ButtonDefaults.buttonColors(containerColor = Color(0xFFB45309)),
          modifier = Modifier.defaultMinSize(minWidth = 78.dp, minHeight = 48.dp)
        ) {
          Text("Encore!", fontSize = 11.5.sp, color = Color.White)
        }
      }

      // Live Formation & Sync Pattern Chips
      Text("Live Formation (${snap.activeDancerCount}D / Max ${snap.maxDancersForVram}D)", color = TextMuted, fontSize = 11.5.sp)
      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        listOf("Duo" to "Duo", "Triangle" to "Triangle", "VShape" to "V-Shape", "Diamond" to "Diamond", "Line5" to "Line-5").forEach { (id, label) ->
          FilterChip(
            selected = snap.activeFormation.equals(id, ignoreCase = true),
            onClick = { onSendCommand(ConcertRemoteCommandVerb.SetFormation, id) },
            label = { Text(label, fontSize = 11.sp) },
            modifier = Modifier
              .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
              .semantics { contentDescription = "Concert remote formation $label" },
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White
            )
          )
        }
      }

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(6.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        listOf("Unison" to "Unison", "Mirror" to "Mirror", "CanonWave" to "Canon Wave").forEach { (id, label) ->
          FilterChip(
            selected = snap.activeSyncPattern.equals(id, ignoreCase = true),
            onClick = { onSendCommand(ConcertRemoteCommandVerb.SetSyncPattern, id) },
            label = { Text(label, fontSize = 11.sp) },
            modifier = Modifier
              .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
              .semantics { contentDescription = "Concert remote sync $label" },
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = Color(0xFF0F766E),
              selectedLabelColor = Color.White
            )
          )
        }
      }

      // Stage FX Row
      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        OutlinedButton(
          onClick = { onSendCommand(ConcertRemoteCommandVerb.CameraCut, "") },
          modifier = Modifier.weight(1f).defaultMinSize(minHeight = 48.dp)
        ) {
          Text("Camera Cut", fontSize = 11.5.sp)
        }
        Button(
          onClick = { onSendCommand(ConcertRemoteCommandVerb.HypePulse, "") },
          colors = ButtonDefaults.buttonColors(containerColor = Color(0xFF9D174D)),
          modifier = Modifier.weight(1f).defaultMinSize(minHeight = 48.dp)
        ) {
          Text("Hype Burst", fontSize = 11.5.sp, color = Color.White)
        }
      }

      Text(
        text = "Broadcast: ${if (snap.spoutActive) "Spout2 LIVE" else "Spout2 Ready"} · ${if (snap.stemsActive) "4-Stem Split" else "4-Stem Mix"} · ${if (snap.dmxEnabled) "DMX <=10Hz" else "DMX Off"}",
        color = TextMuted,
        fontSize = 10.5.sp
      )
      Text(
        text = concertState.statusDetail,
        color = if (concertState.isPairedDesktopAvailable) MintAccent else Color(0xFFFBBF24),
        fontSize = 10.5.sp
      )
    }
  }
}
