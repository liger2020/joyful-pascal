package com.joyfulpascal.companion.ui.components

import android.graphics.BitmapFactory
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CameraAlt
import androidx.compose.material.icons.filled.DeleteOutline
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.data.PhotoDiaryEntrySummary
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

@Composable
fun StudioPhotoDiaryTab(
  state: CompanionUiState,
  onTogglePoseFreeze: (Boolean) -> Unit,
  onSnapPhoto: (title: String, caption: String) -> Unit,
  onDeletePhoto: (entryId: String) -> Unit,
  loadDecryptedImageBytes: suspend (entryId: String) -> ByteArray? = { null }
) {
  var titleDraft by remember { mutableStateOf("") }
  var captionDraft by remember { mutableStateOf("") }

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
        Column(modifier = Modifier.weight(1f)) {
          Text(
            text = "Encrypted 3D Photo Diary",
            color = TextPrimary,
            fontSize = 13.5.sp,
            fontWeight = FontWeight.Bold
          )
          Text(
            text = "Captures only the 3D WebGL scene (never camera pixels) with AES-256-GCM storage.",
            color = TextMuted,
            fontSize = 11.sp
          )
        }
        Icon(Icons.Default.Lock, contentDescription = null, tint = MintAccent, modifier = Modifier.size(18.dp))
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Column(modifier = Modifier.weight(1f)) {
          Text("Freeze 3D Pose for Orbit & Framing", color = TextPrimary, fontSize = 12.5.sp, fontWeight = FontWeight.SemiBold)
          Text(
            text = if (state.isPoseFrozen) "Pose frozen — drag 3D viewport to orbit camera" else "Live idle & dance playback running",
            color = if (state.isPoseFrozen) MintAccent else TextMuted,
            fontSize = 11.sp
          )
        }
        Switch(
          checked = state.isPoseFrozen,
          onCheckedChange = onTogglePoseFreeze,
          modifier = Modifier.semantics { contentDescription = "Toggle Pose Freeze" },
          colors = SwitchDefaults.colors(checkedThumbColor = MintAccent)
        )
      }

      OutlinedTextField(
        value = titleDraft,
        onValueChange = { titleDraft = it.take(120) },
        label = { Text("Photo Title (optional)", fontSize = 11.5.sp) },
        singleLine = true,
        colors = OutlinedTextFieldDefaults.colors(
          focusedBorderColor = MintAccent,
          unfocusedBorderColor = Color.White.copy(alpha = 0.2f),
          focusedTextColor = TextPrimary,
          unfocusedTextColor = TextPrimary
        ),
        modifier = Modifier.fillMaxWidth()
      )

      OutlinedTextField(
        value = captionDraft,
        onValueChange = { captionDraft = it.take(400) },
        label = { Text("Memory Caption (optional)", fontSize = 11.5.sp) },
        maxLines = 2,
        colors = OutlinedTextFieldDefaults.colors(
          focusedBorderColor = MintAccent,
          unfocusedBorderColor = Color.White.copy(alpha = 0.2f),
          focusedTextColor = TextPrimary,
          unfocusedTextColor = TextPrimary
        ),
        modifier = Modifier.fillMaxWidth()
      )

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        OutlinedButton(
          onClick = { onTogglePoseFreeze(!state.isPoseFrozen) },
          contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
          modifier = Modifier
            .weight(1f)
            .defaultMinSize(minHeight = 48.dp)
        ) {
          Icon(
            imageVector = if (state.isPoseFrozen) Icons.Default.PlayArrow else Icons.Default.Pause,
            contentDescription = null,
            tint = MintAccent,
            modifier = Modifier.size(16.dp)
          )
          Spacer(modifier = Modifier.width(4.dp))
          Text(if (state.isPoseFrozen) "Unfreeze" else "Freeze Pose", color = MintAccent, fontSize = 12.sp)
        }

        Button(
          onClick = {
            onSnapPhoto(titleDraft.trim(), captionDraft.trim())
            titleDraft = ""
            captionDraft = ""
          },
          enabled = !state.isCapturingSnapshot,
          colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
          modifier = Modifier
            .weight(1.2f)
            .defaultMinSize(minHeight = 48.dp)
        ) {
          Icon(Icons.Default.CameraAlt, contentDescription = null, modifier = Modifier.size(16.dp))
          Spacer(modifier = Modifier.width(6.dp))
          Text(if (state.isCapturingSnapshot) "Snapping..." else "Snap 3D Photo", fontSize = 12.sp)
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
      Text(
        text = "Encrypted Photo Cards (${state.photoDiaryEntries.size}/32)",
        color = TextPrimary,
        fontSize = 13.sp,
        fontWeight = FontWeight.Bold
      )
      if (state.photoDiaryEntries.isEmpty()) {
        Text(
          text = "No encrypted snapshots yet. Frame Miyuki in 3D and tap Snap 3D Photo.",
          color = TextMuted,
          fontSize = 11.5.sp
        )
      } else {
        state.photoDiaryEntries.forEach { entry ->
          PhotoDiaryCardRow(
            entry = entry,
            loadDecryptedImageBytes = loadDecryptedImageBytes,
            onDelete = { onDeletePhoto(entry.entryId) }
          )
        }
      }
    }
  }

  if (state.photoDiaryRemoteSummaries.isNotEmpty()) {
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
          text = "Synced from Desktop (${state.photoDiaryRemoteSummaries.size})",
          color = MintAccent,
          fontSize = 12.5.sp,
          fontWeight = FontWeight.Bold
        )
        state.photoDiaryRemoteSummaries.forEach { remote ->
          Surface(
            color = Color(0xFF0F172A),
            shape = RoundedCornerShape(10.dp),
            border = BorderStroke(1.dp, Color.White.copy(alpha = 0.08f)),
            modifier = Modifier.fillMaxWidth()
          ) {
            Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
              Text(
                text = remote.title.ifBlank { "Photo Moment" },
                color = TextPrimary,
                fontSize = 12.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
              )
              if (remote.caption.isNotBlank()) {
                Text(remote.caption, color = TextMuted, fontSize = 11.sp, maxLines = 2, overflow = TextOverflow.Ellipsis)
              }
              Text(
                text = "${remote.stagePreset} • ${remote.mood} • ${remote.sourceDevice}",
                color = MintAccent.copy(alpha = 0.85f),
                fontSize = 10.5.sp
              )
            }
          }
        }
      }
    }
  }
}

@Composable
private fun PhotoDiaryCardRow(
  entry: PhotoDiaryEntrySummary,
  loadDecryptedImageBytes: suspend (String) -> ByteArray?,
  onDelete: () -> Unit
) {
  val bitmapState by produceState<ImageBitmap?>(
    initialValue = null,
    key1 = entry.entryId,
    key2 = entry.contentHash,
    key3 = entry.capturedAtMs
  ) {
    value = withContext(Dispatchers.IO) {
      val bytes = loadDecryptedImageBytes(entry.entryId) ?: return@withContext null
      runCatching {
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size)?.asImageBitmap()
      }.getOrNull()
    }
  }
  val dateStr = remember(entry.capturedAtMs) {
    SimpleDateFormat("MMM d, HH:mm", Locale.US).format(Date(entry.capturedAtMs))
  }

  Surface(
    color = Color(0xFF0F172A),
    shape = RoundedCornerShape(12.dp),
    border = BorderStroke(1.dp, Color.White.copy(alpha = 0.12f)),
    modifier = Modifier.fillMaxWidth()
  ) {
    Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
      val bmp = bitmapState
      if (bmp != null) {
        Image(
          bitmap = bmp,
          contentDescription = entry.title,
          contentScale = ContentScale.Crop,
          modifier = Modifier
            .fillMaxWidth()
            .height(140.dp)
            .clip(RoundedCornerShape(8.dp))
        )
      } else {
        Box(
          modifier = Modifier
            .fillMaxWidth()
            .height(64.dp)
            .clip(RoundedCornerShape(8.dp))
            .background(Color(0xFF17223B)),
          contentAlignment = Alignment.Center
        ) {
          Text("Encrypted Photo Card", color = TextMuted, fontSize = 11.sp)
        }
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
      ) {
        Column(modifier = Modifier.weight(1f)) {
          Text(
            text = entry.title.ifBlank { "Photo Moment" },
            color = TextPrimary,
            fontSize = 12.5.sp,
            fontWeight = FontWeight.SemiBold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis
          )
          if (entry.caption.isNotBlank()) {
            Text(
              text = entry.caption,
              color = TextMuted,
              fontSize = 11.sp,
              maxLines = 2,
              overflow = TextOverflow.Ellipsis
            )
          }
          Text(
            text = "${entry.stagePreset} • ${entry.mood} • $dateStr",
            color = MintAccent,
            fontSize = 10.5.sp
          )
        }
        IconButton(
          onClick = onDelete,
          modifier = Modifier.defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
        ) {
          Icon(
            imageVector = Icons.Default.DeleteOutline,
            contentDescription = "Delete photo ${entry.title}",
            tint = TextMuted,
            modifier = Modifier.size(18.dp)
          )
        }
      }
    }
  }
}
