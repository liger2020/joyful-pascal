package com.joyfulpascal.companion.ui.components

import android.graphics.BitmapFactory
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.horizontalScroll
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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.AutoAwesome
import androidx.compose.material.icons.filled.CameraAlt
import androidx.compose.material.icons.filled.DeleteOutline
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.Photo
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.RecordVoiceOver
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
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
import com.joyfulpascal.companion.ui.main.CinemaStudioUiState
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.main.LivingPhotoWallDelegate
import com.joyfulpascal.companion.ui.main.PhotoWallUiState
import com.joyfulpascal.companion.ui.main.ScrapbookUiState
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

private val ORDERED_KEEPSAKES = listOf(
  "CrystalSnowflake",
  "SakuraPrism",
  "StarlightOrrery",
  "AcademyCrest",
  "MilestoneLantern",
  "MemoryHourglass"
)

private val ORDERED_TEACUPS = listOf(
  "PorcelainSnowflake",
  "SakuraBlush",
  "MidnightGold",
  "MatchaCeramic",
  "AuroraGlaze",
  "KintsugiGold"
)

@Composable
fun StudioPhotoDiaryTab(
  state: CompanionUiState,
  onTogglePoseFreeze: (Boolean) -> Unit,
  onSnapPhoto: (title: String, caption: String) -> Unit,
  onDeletePhoto: (entryId: String) -> Unit,
  loadDecryptedImageBytes: suspend (entryId: String) -> ByteArray? = { null },
  photoWallState: PhotoWallUiState = PhotoWallUiState(),
  onFramePhoto: (entryId: String, memoryBlockId: String?) -> Unit = { _, _ -> },
  onClearFramedPhoto: () -> Unit = {},
  onRecallPhoto: (entryId: String?) -> Unit = {},
  onRecallKeepsake: () -> Unit = {},
  onSelectKeepsake: (slotId: String) -> Unit = {},
  onSelectTeacupStyle: (styleId: String) -> Unit = {},
  onDismissMilestoneOffer: () -> Unit = {},
  scrapbookState: ScrapbookUiState = ScrapbookUiState(),
  onAutoCurateScrapbookDraft: () -> Unit = {},
  onSelectScrapbookChapter: (String) -> Unit = {},
  onSaveApproveScrapbookChapter: (chapterId: String, title: String, summary: String) -> Unit = { _, _, _ -> },
  onRedactScrapbookChapter: (chapterId: String) -> Unit = {},
  onDeleteScrapbookChapter: (chapterId: String) -> Unit = {},
  onFrameScrapbookChapter: (chapterId: String) -> Unit = {},
  onPlayAnniversaryEpisode: (episodeId: String) -> Unit = {},
  cinemaState: CinemaStudioUiState = CinemaStudioUiState(),
  onCinemaScrubBeat: (Float) -> Unit = {},
  onCinemaStopPreview: () -> Unit = {},
  onCinemaAddKeyframe: (Boolean) -> Unit = {},
  onCinemaDeleteKeyframe: () -> Unit = {},
  onCinemaAddCue: (String) -> Unit = {},
  onCinemaCycleResolution: () -> Unit = {},
  onCinemaCycleCodec: () -> Unit = {},
  onCinemaToggleHdr10: () -> Unit = {},
  onCinemaSelectAspect: (String) -> Unit = {},
  onCinemaToggleBrackets: () -> Unit = {},
  onCaptureHdrBurst: () -> Unit = {}
) {
  // 0 = Photo Diary, 1 = Scrapbook & Anniversaries, 2 = MV Cinema 2.0
  var activeSubTab by remember { mutableStateOf(0) }
  Row(
    modifier = Modifier.fillMaxWidth(),
    horizontalArrangement = Arrangement.spacedBy(6.dp)
  ) {
    FilterChip(
      selected = activeSubTab == 0,
      onClick = { activeSubTab = 0 },
      label = { Text("Photo Diary", fontSize = 11.sp, maxLines = 1, overflow = TextOverflow.Ellipsis) },
      modifier = Modifier.weight(1f).defaultMinSize(minHeight = 40.dp),
      colors = FilterChipDefaults.filterChipColors(
        selectedContainerColor = RoyalBlue,
        selectedLabelColor = Color.White
      )
    )
    FilterChip(
      selected = activeSubTab == 1,
      onClick = { activeSubTab = 1 },
      label = { Text("Scrapbook", fontSize = 11.sp, maxLines = 1, overflow = TextOverflow.Ellipsis) },
      modifier = Modifier.weight(1f).defaultMinSize(minHeight = 40.dp),
      colors = FilterChipDefaults.filterChipColors(
        selectedContainerColor = Color(0xFF1F3659),
        selectedLabelColor = MintAccent
      )
    )
    FilterChip(
      selected = activeSubTab == 2,
      onClick = { activeSubTab = 2 },
      label = { Text("MV Cinema", fontSize = 11.sp, maxLines = 1, overflow = TextOverflow.Ellipsis) },
      modifier = Modifier.weight(1f).defaultMinSize(minHeight = 40.dp),
      colors = FilterChipDefaults.filterChipColors(
        selectedContainerColor = Color(0xFF1D3B36),
        selectedLabelColor = MintAccent
      )
    )
  }

  if (activeSubTab == 1) {
    StudioScrapbookSection(
      scrapbookState = scrapbookState,
      onAutoCurateDraft = onAutoCurateScrapbookDraft,
      onSelectChapter = onSelectScrapbookChapter,
      onSaveApproveChapter = onSaveApproveScrapbookChapter,
      onRedactChapterMemories = onRedactScrapbookChapter,
      onDeleteChapter = onDeleteScrapbookChapter,
      onFrameChapterPhoto = onFrameScrapbookChapter,
      onPlayAnniversaryEpisode = onPlayAnniversaryEpisode
    )
    return
  }

  if (activeSubTab == 2) {
    StudioCinemaTimelineSection(
      cinemaState = cinemaState,
      onScrubBeat = onCinemaScrubBeat,
      onStopPreview = onCinemaStopPreview,
      onAddKeyframe = onCinemaAddKeyframe,
      onDeleteKeyframe = onCinemaDeleteKeyframe,
      onAddCue = onCinemaAddCue,
      onCycleResolution = onCinemaCycleResolution,
      onCycleCodec = onCinemaCycleCodec,
      onToggleHdr10 = onCinemaToggleHdr10,
      onSelectAspectPreset = onCinemaSelectAspect,
      onToggleBrackets = onCinemaToggleBrackets,
      onCaptureHdrBurst = onCaptureHdrBurst
    )
    return
  }

  var titleDraft by remember { mutableStateOf("") }
  var captionDraft by remember { mutableStateOf("") }
  val wall = photoWallState.state
  val pendingOffer = photoWallState.pendingOfferMemory

  if (pendingOffer != null) {
    val latestPhoto = state.photoDiaryEntries.firstOrNull() ?: state.photoDiaryRemoteSummaries.firstOrNull()
    Surface(
      color = Color(0xFF1A2540),
      shape = RoundedCornerShape(14.dp),
      border = BorderStroke(1.2.dp, MintAccent.copy(alpha = 0.65f))
    ) {
      Column(
        modifier = Modifier.padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        Row(
          verticalAlignment = Alignment.CenterVertically,
          horizontalArrangement = Arrangement.spacedBy(6.dp)
        ) {
          Icon(Icons.Default.AutoAwesome, contentDescription = null, tint = MintAccent, modifier = Modifier.size(18.dp))
          Text(
            text = "Milestone Memory Offer",
            color = MintAccent,
            fontSize = 13.sp,
            fontWeight = FontWeight.Bold
          )
        }
        Text(
          text = pendingOffer.content,
          color = TextPrimary,
          fontSize = 12.sp,
          maxLines = 2,
          overflow = TextOverflow.Ellipsis
        )
        Row(
          modifier = Modifier.fillMaxWidth(),
          horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
          if (latestPhoto != null) {
            Button(
              onClick = { onFramePhoto(latestPhoto.entryId, pendingOffer.id) },
              colors = ButtonDefaults.buttonColors(containerColor = RoyalBlue),
              modifier = Modifier
                .weight(1.3f)
                .defaultMinSize(minHeight = 48.dp)
            ) {
              Text("Frame Latest Photo", fontSize = 11.5.sp)
            }
          } else {
            Text(
              text = "Snap a 3D photo below to frame this milestone!",
              color = TextMuted,
              fontSize = 11.sp,
              modifier = Modifier
                .weight(1.3f)
                .align(Alignment.CenterVertically)
            )
          }
          OutlinedButton(
            onClick = onDismissMilestoneOffer,
            modifier = Modifier
              .weight(0.7f)
              .defaultMinSize(minHeight = 48.dp)
          ) {
            Text("Dismiss", color = TextMuted, fontSize = 11.5.sp)
          }
        }
      }
    }
  }

  // Living Photo-Wall & Desk Keepsake / Teacup Slot Controls
  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.28f))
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
        Column(modifier = Modifier.weight(1f)) {
          Text(
            text = "Living Photo-Wall & Desk Keepsakes",
            color = TextPrimary,
            fontSize = 13.sp,
            fontWeight = FontWeight.Bold
          )
          Text(
            text = if (wall.framedPhotoEntryId.isNotBlank()) {
              "Wall framed • Tap frame or keepsake in 3D to recall (${wall.recollectionCount} recalled)"
            } else {
              "Tap Frame on any card below to mount it on Miyuki's study wall"
            },
            color = TextMuted,
            fontSize = 11.sp
          )
        }
        if (wall.framedPhotoEntryId.isNotBlank()) {
          OutlinedButton(
            onClick = onClearFramedPhoto,
            contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
            modifier = Modifier.defaultMinSize(minHeight = 48.dp)
          ) {
            Text("Clear", color = TextMuted, fontSize = 11.sp)
          }
        }
      }

      if (!photoWallState.lastRecollectionText.isNullOrBlank()) {
        Surface(
          color = Color(0xFF0E172A),
          shape = RoundedCornerShape(10.dp),
          border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.35f)),
          modifier = Modifier.fillMaxWidth()
        ) {
          Text(
            text = "“${photoWallState.lastRecollectionText}”",
            color = MintAccent,
            fontSize = 11.5.sp,
            modifier = Modifier.padding(10.dp)
          )
        }
      }

      Text("Desk Keepsake", color = TextMuted, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
      Row(
        modifier = Modifier
          .fillMaxWidth()
          .horizontalScroll(rememberScrollState()),
        horizontalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        ORDERED_KEEPSAKES.forEach { slotId ->
          val unlocked = slotId in wall.unlockedKeepsakeIds
          val selected = wall.activeKeepsakeSlot.equals(slotId, ignoreCase = true)
          val label = LivingPhotoWallDelegate.displayNameForKeepsake(slotId)
          FilterChip(
            selected = selected,
            enabled = unlocked,
            onClick = { onSelectKeepsake(slotId) },
            label = {
              Text(
                text = if (unlocked) label else "$label 🔒",
                fontSize = 11.sp,
                maxLines = 1
              )
            },
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White,
              labelColor = TextPrimary
            ),
            modifier = Modifier.defaultMinSize(minHeight = 48.dp)
          )
        }
      }

      Text("Teacup Glaze", color = TextMuted, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
      Row(
        modifier = Modifier
          .fillMaxWidth()
          .horizontalScroll(rememberScrollState()),
        horizontalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        ORDERED_TEACUPS.forEach { styleId ->
          val unlocked = styleId in wall.unlockedTeacupIds
          val selected = wall.activeTeacupStyle.equals(styleId, ignoreCase = true)
          val label = LivingPhotoWallDelegate.displayNameForTeacup(styleId)
          FilterChip(
            selected = selected,
            enabled = unlocked,
            onClick = { onSelectTeacupStyle(styleId) },
            label = {
              Text(
                text = if (unlocked) label else "$label 🔒",
                fontSize = 11.sp,
                maxLines = 1
              )
            },
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White,
              labelColor = TextPrimary
            ),
            modifier = Modifier.defaultMinSize(minHeight = 48.dp)
          )
        }
      }

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        OutlinedButton(
          onClick = { onRecallPhoto(null) },
          enabled = !photoWallState.isRecollecting,
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp),
          modifier = Modifier
            .weight(1f)
            .defaultMinSize(minHeight = 48.dp)
        ) {
          Icon(Icons.Default.RecordVoiceOver, contentDescription = null, tint = MintAccent, modifier = Modifier.size(16.dp))
          Spacer(modifier = Modifier.width(4.dp))
          Text("Recall Wall", color = MintAccent, fontSize = 11.5.sp)
        }
        OutlinedButton(
          onClick = onRecallKeepsake,
          enabled = !photoWallState.isRecollecting,
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp),
          modifier = Modifier
            .weight(1f)
            .defaultMinSize(minHeight = 48.dp)
        ) {
          Icon(Icons.Default.AutoAwesome, contentDescription = null, tint = MintAccent, modifier = Modifier.size(16.dp))
          Spacer(modifier = Modifier.width(4.dp))
          Text("Recall Keepsake", color = MintAccent, fontSize = 11.5.sp)
        }
      }
    }
  }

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

      OutlinedButton(
        onClick = onCaptureHdrBurst,
        enabled = !state.isCapturingSnapshot,
        modifier = Modifier.fillMaxWidth().defaultMinSize(minHeight = 44.dp)
      ) {
        Icon(Icons.Default.AutoAwesome, contentDescription = null, tint = MintAccent, modifier = Modifier.size(15.dp))
        Spacer(modifier = Modifier.width(6.dp))
        Text(
          "HDR Burst (${cinemaState.prefs.hdrBracketCount}EV • ${cinemaState.prefs.photoAspectPreset.removePrefix("Ratio")})",
          color = MintAccent,
          fontSize = 12.sp
        )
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
          val isFramed = wall.framedPhotoEntryId.equals(entry.entryId, ignoreCase = true)
          PhotoDiaryCardRow(
            entry = entry,
            isFramed = isFramed,
            isRecollecting = photoWallState.isRecollecting,
            loadDecryptedImageBytes = loadDecryptedImageBytes,
            onFrame = { onFramePhoto(entry.entryId, pendingOffer?.id) },
            onRecall = { onRecallPhoto(entry.entryId) },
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
          val isFramed = wall.framedPhotoEntryId.equals(remote.entryId, ignoreCase = true)
          Surface(
            color = Color(0xFF0F172A),
            shape = RoundedCornerShape(10.dp),
            border = BorderStroke(1.dp, if (isFramed) MintAccent.copy(alpha = 0.65f) else Color.White.copy(alpha = 0.08f)),
            modifier = Modifier.fillMaxWidth()
          ) {
            Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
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
              Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp)
              ) {
                OutlinedButton(
                  onClick = { onFramePhoto(remote.entryId, pendingOffer?.id) },
                  contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
                  modifier = Modifier
                    .weight(1f)
                    .defaultMinSize(minHeight = 48.dp)
                    .semantics { contentDescription = "Frame photo ${remote.title}" }
                ) {
                  Icon(Icons.Default.Photo, contentDescription = null, tint = MintAccent, modifier = Modifier.size(15.dp))
                  Spacer(modifier = Modifier.width(4.dp))
                  Text(if (isFramed) "Framed" else "Frame", color = MintAccent, fontSize = 11.5.sp)
                }
                OutlinedButton(
                  onClick = { onRecallPhoto(remote.entryId) },
                  enabled = !photoWallState.isRecollecting,
                  contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
                  modifier = Modifier
                    .weight(1f)
                    .defaultMinSize(minHeight = 48.dp)
                    .semantics { contentDescription = "Recall photo ${remote.title}" }
                ) {
                  Icon(Icons.Default.RecordVoiceOver, contentDescription = null, tint = TextPrimary, modifier = Modifier.size(15.dp))
                  Spacer(modifier = Modifier.width(4.dp))
                  Text("Recall", color = TextPrimary, fontSize = 11.5.sp)
                }
              }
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
  isFramed: Boolean,
  isRecollecting: Boolean,
  loadDecryptedImageBytes: suspend (String) -> ByteArray?,
  onFrame: () -> Unit,
  onRecall: () -> Unit,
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
    border = BorderStroke(1.dp, if (isFramed) MintAccent.copy(alpha = 0.7f) else Color.White.copy(alpha = 0.12f)),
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

      Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(8.dp)
      ) {
        Button(
          onClick = onFrame,
          colors = ButtonDefaults.buttonColors(
            containerColor = if (isFramed) MintAccent.copy(alpha = 0.25f) else RoyalBlue
          ),
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
          modifier = Modifier
            .weight(1f)
            .defaultMinSize(minHeight = 48.dp)
            .semantics { contentDescription = "Frame photo ${entry.title}" }
        ) {
          Icon(Icons.Default.Photo, contentDescription = null, tint = if (isFramed) MintAccent else Color.White, modifier = Modifier.size(15.dp))
          Spacer(modifier = Modifier.width(4.dp))
          Text(if (isFramed) "Framed" else "Frame", color = if (isFramed) MintAccent else Color.White, fontSize = 11.5.sp)
        }
        OutlinedButton(
          onClick = onRecall,
          enabled = !isRecollecting,
          contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
          modifier = Modifier
            .weight(1f)
            .defaultMinSize(minHeight = 48.dp)
            .semantics { contentDescription = "Recall photo ${entry.title}" }
        ) {
          Icon(Icons.Default.RecordVoiceOver, contentDescription = null, tint = MintAccent, modifier = Modifier.size(15.dp))
          Spacer(modifier = Modifier.width(4.dp))
          Text("Recall", color = MintAccent, fontSize = 11.5.sp)
        }
      }
    }
  }
}
