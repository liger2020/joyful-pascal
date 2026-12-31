package com.joyfulpascal.companion.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Sync
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.QuietPulseActionKind
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.main.LanMeshUiState
import com.joyfulpascal.companion.ui.main.QuietPulseUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary

@Composable
fun StudioLanSyncTab(
  state: CompanionUiState,
  onLanSyncUriChanged: (String) -> Unit,
  onPerformLanSync: () -> Unit,
  meshState: LanMeshUiState = LanMeshUiState(),
  onToggleAutoMesh: (Boolean) -> Unit = {},
  onTogglePeerBinarySync: (String, Boolean) -> Unit = { _, _ -> },
  onSyncPairedPeerNow: (String) -> Unit = {},
  onRevokePeer: (String) -> Unit = {},
  quietPulseState: QuietPulseUiState = QuietPulseUiState(),
  onToggleQuietPulseEnabled: (Boolean) -> Unit = {},
  onToggleQuietPulseVolumeShortcut: (Boolean) -> Unit = {},
  onToggleQuietPulsePomodoroHaptics: (Boolean) -> Unit = {},
  onToggleQuietPulseAsmrBreathHaptics: (Boolean) -> Unit = {},
  onQuietPulseIntensityChanged: (Float) -> Unit = {},
  onSelectQuietPulseVolumeAction: (QuietPulseActionKind) -> Unit = {},
  onTestQuietPulseHeartbeat: () -> Unit = {},
  onSendQuietPulseBookmark: () -> Unit = {},
  onSendQuietPulseCheckIn: () -> Unit = {}
) {
  Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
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

    // U18 Continuous Encrypted LAN CRDT Mesh & Paired Peers Card
    Surface(
      color = GlassCardBg,
      shape = RoundedCornerShape(14.dp),
      border = BorderStroke(1.dp, RoyalBlue.copy(alpha = 0.45f))
    ) {
      Column(
        modifier = Modifier.padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        Row(
          modifier = Modifier.fillMaxWidth(),
          verticalAlignment = Alignment.CenterVertically,
          horizontalArrangement = Arrangement.SpaceBetween
        ) {
          Column(modifier = Modifier.weight(1f)) {
            Text(
              text = "Continuous LAN CRDT Mesh (Wi-Fi Only)",
              color = TextPrimary,
              fontSize = 12.5.sp,
              fontWeight = FontWeight.Bold
            )
            Text(
              text = meshState.meshStatusText,
              color = MintAccent,
              fontSize = 11.sp
            )
          }
          Switch(
            checked = meshState.autoMeshEnabled,
            onCheckedChange = onToggleAutoMesh
          )
        }

        if (meshState.peers.isEmpty()) {
          Text(
            text = "No paired desktops yet. Pair once via QR above to enable automatic encrypted CRDT & .spz/.vrma binary sync.",
            color = TextMuted,
            fontSize = 11.sp
          )
        } else {
          meshState.peers.forEach { peer ->
            Surface(
              color = Color(0xFF0E1628),
              shape = RoundedCornerShape(10.dp),
              border = BorderStroke(1.dp, Color.White.copy(alpha = 0.12f)),
              modifier = Modifier.fillMaxWidth()
            ) {
              Column(
                modifier = Modifier.padding(10.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
              ) {
                Row(
                  modifier = Modifier.fillMaxWidth(),
                  horizontalArrangement = Arrangement.SpaceBetween,
                  verticalAlignment = Alignment.CenterVertically
                ) {
                  Text(
                    text = "${peer.deviceName} (${if (peer.revoked) "Revoked" else peer.lastKnownHost})",
                    color = if (peer.revoked) TextMuted else TextPrimary,
                    fontSize = 11.5.sp,
                    fontWeight = FontWeight.SemiBold
                  )
                  Text(
                    text = if (peer.binarySyncEnabled) "CRDT + Binary" else "CRDT Only",
                    color = MintAccent,
                    fontSize = 10.5.sp
                  )
                }
                if (!peer.revoked) {
                  Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(6.dp)
                  ) {
                    Button(
                      onClick = { onSyncPairedPeerNow(peer.peerId) },
                      enabled = !state.isLanSyncing && !meshState.isMeshSyncing,
                      modifier = Modifier.weight(1f)
                    ) {
                      Text("Sync Now", fontSize = 11.sp)
                    }
                    OutlinedButton(
                      onClick = { onTogglePeerBinarySync(peer.peerId, !peer.binarySyncEnabled) }
                    ) {
                      Text(if (peer.binarySyncEnabled) "Bin: On" else "Bin: Off", fontSize = 11.sp)
                    }
                    OutlinedButton(
                      onClick = { onRevokePeer(peer.peerId) }
                    ) {
                      Text("Revoke", fontSize = 11.sp, color = MaterialTheme.colorScheme.error)
                    }
                  }
                }
              }
            }
          }
        }
      }
    }

    StudioQuietPulseCard(
      state = quietPulseState,
      onToggleEnabled = onToggleQuietPulseEnabled,
      onToggleVolumeShortcut = onToggleQuietPulseVolumeShortcut,
      onTogglePomodoroHaptics = onToggleQuietPulsePomodoroHaptics,
      onToggleAsmrBreathHaptics = onToggleQuietPulseAsmrBreathHaptics,
      onIntensityChanged = onQuietPulseIntensityChanged,
      onSelectVolumeAction = onSelectQuietPulseVolumeAction,
      onTestHeartbeat = onTestQuietPulseHeartbeat,
      onSendQuietBookmark = onSendQuietPulseBookmark,
      onSendSilentCheckIn = onSendQuietPulseCheckIn
    )
  }
}
