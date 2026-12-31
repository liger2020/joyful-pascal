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
import androidx.compose.material.icons.filled.AutoStories
import androidx.compose.material.icons.filled.DeleteOutline
import androidx.compose.material.icons.filled.FolderOpen
import androidx.compose.material.icons.filled.MusicNote
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.joyfulpascal.companion.ai.CompanionBondAndRoutineEngine
import com.joyfulpascal.companion.ai.SleepBreathPreset
import com.joyfulpascal.companion.data.ImportedVrmaDance
import com.joyfulpascal.companion.ui.main.AnniversaryEpisodeStatus
import com.joyfulpascal.companion.ui.main.CompanionUiState
import com.joyfulpascal.companion.ui.main.SleepSanctuaryUiState
import com.joyfulpascal.companion.ui.theme.GlassCardBg
import com.joyfulpascal.companion.ui.theme.MintAccent
import com.joyfulpascal.companion.ui.theme.RoyalBlue
import com.joyfulpascal.companion.ui.theme.TextMuted
import com.joyfulpascal.companion.ui.theme.TextPrimary
import com.joyfulpascal.companion.voice.SingingPcmSynthesizer
import java.util.Locale

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun StudioSoundStoryDanceTab(
  state: CompanionUiState,
  onToggleSoundscapePlay: () -> Unit,
  onSelectSoundscapeTrack: (String) -> Unit,
  onSoundscapeMasterVolume: (Float) -> Unit,
  onSoundscapeAmbient: (Float, Float, Float, Float) -> Unit,
  onStartStoryEpisode: (String) -> Unit,
  onStartTimeOfDayStory: () -> Unit,
  onStartResearchArc: () -> Unit,
  onImportVrmaDance: () -> Unit,
  onPlayVrmaDance: (ImportedVrmaDance) -> Unit,
  onStopVrmaDance: () -> Unit,
  onVrmaDanceSpeed: (Float) -> Unit,
  onDeleteVrmaDance: (ImportedVrmaDance) -> Unit,
  onStartDancePractice: () -> Unit = {},
  onStopDancePractice: () -> Unit = {},
  onToggleDanceMirror: (Boolean) -> Unit = {},
  onSelectPracticeTempo: (Float) -> Unit = {},
  onStartSinging: (String) -> Unit = {},
  onStopSinging: () -> Unit = {},
  anniversaryStatuses: List<AnniversaryEpisodeStatus> = emptyList(),
  onPlayAnniversaryEpisode: (String) -> Unit = {},
  sleepSanctuaryState: SleepSanctuaryUiState = SleepSanctuaryUiState(),
  onSleepStartStop: () -> Unit = {},
  onSleepFadeNow: () -> Unit = {},
  onSleepTapPace: () -> Unit = {},
  onSleepSelectPreset: (SleepBreathPreset) -> Unit = {},
  onSleepSelectTimerMinutes: (Int) -> Unit = {},
  onSleepToggleMicPace: (Boolean) -> Unit = {},
  onSleepToggleHealthConnect: (Boolean) -> Unit = {},
  onSleepToggleLanRelay: (Boolean) -> Unit = {},
  onSleepToggleNightDim: (Boolean) -> Unit = {},
  onSleepPurgeRam: () -> Unit = {}
) {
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
          onSoundscapeAmbient(it, soundSettings.snowWindVolume, soundSettings.windChimesVolume, soundSettings.nightAmbienceVolume)
        }
      )
      ProportionSliderRow(
        label = "Ambient: Winter Snow Wind",
        value = soundSettings.snowWindVolume,
        valueRange = 0.0f..1.0f,
        onValueChange = {
          onSoundscapeAmbient(soundSettings.rainVolume, it, soundSettings.windChimesVolume, soundSettings.nightAmbienceVolume)
        }
      )
      ProportionSliderRow(
        label = "Ambient: Glass Wind Chimes",
        value = soundSettings.windChimesVolume,
        valueRange = 0.0f..1.0f,
        onValueChange = {
          onSoundscapeAmbient(soundSettings.rainVolume, soundSettings.snowWindVolume, it, soundSettings.nightAmbienceVolume)
        }
      )
      ProportionSliderRow(
        label = "Ambient: Night Crickets",
        value = soundSettings.nightAmbienceVolume,
        valueRange = 0.0f..1.0f,
        onValueChange = {
          onSoundscapeAmbient(soundSettings.rainVolume, soundSettings.snowWindVolume, soundSettings.windChimesVolume, it)
        }
      )
    }
  }

  var selectedSongId by remember(state.singingState.activeSongId) {
    mutableStateOf(state.singingState.activeSongId)
  }
  Surface(
    color = GlassCardBg,
    shape = RoundedCornerShape(14.dp),
    border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.30f))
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
            text = "Karaoke / Singing Mode",
            color = TextPrimary,
            fontSize = 13.sp,
            fontWeight = FontWeight.Bold
          )
          Text(
            text = if (state.singingState.isSinging) {
              "Now Singing: ${state.singingState.activeSongTitle}"
            } else {
              "Offline formant vocal synthesis with lip-sync"
            },
            color = if (state.singingState.isSinging) MintAccent else TextMuted,
            fontSize = 11.sp
          )
        }
        Button(
          onClick = {
            if (state.singingState.isSinging) onStopSinging() else onStartSinging(selectedSongId)
          },
          colors = ButtonDefaults.buttonColors(
            containerColor = if (state.singingState.isSinging) Color(0xFFEF4444) else RoyalBlue
          ),
          modifier = Modifier.defaultMinSize(minWidth = 96.dp, minHeight = 48.dp)
        ) {
          Icon(
            imageVector = if (state.singingState.isSinging) Icons.Default.Stop else Icons.Default.MusicNote,
            contentDescription = if (state.singingState.isSinging) "Stop Singing" else "Start Singing",
            modifier = Modifier.size(16.dp)
          )
          Spacer(modifier = Modifier.width(4.dp))
          Text(if (state.singingState.isSinging) "Stop" else "Sing", fontSize = 12.sp)
        }
      }

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        SingingPcmSynthesizer.SONGS.forEach { song ->
          FilterChip(
            selected = selectedSongId == song.songId,
            onClick = {
              selectedSongId = song.songId
              if (state.singingState.isSinging) {
                onStartSinging(song.songId)
              }
            },
            label = { Text(song.title, fontSize = 11.5.sp) },
            modifier = Modifier.defaultMinSize(minHeight = 48.dp),
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White
            )
          )
        }
      }

      if (state.singingState.currentLyricLine.isNotBlank()) {
        Surface(
          color = Color(0xFF101A30),
          shape = RoundedCornerShape(10.dp),
          border = BorderStroke(1.dp, MintAccent.copy(alpha = 0.25f)),
          modifier = Modifier.fillMaxWidth()
        ) {
          Text(
            text = "♪ ${state.singingState.currentLyricLine}",
            color = MintAccent,
            fontSize = 12.sp,
            fontWeight = FontWeight.Medium,
            modifier = Modifier.padding(horizontal = 10.dp, vertical = 8.dp)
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

      Text(
        text = "Bond Stories • Lv.${state.bondState.bondLevel} (${state.bondState.trustXp} XP, ${state.bondState.dailyStreakDays}d streak)",
        color = MintAccent,
        fontSize = 11.5.sp,
        fontWeight = FontWeight.SemiBold
      )
      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        listOf(
          Triple(CompanionBondAndRoutineEngine.BOND_EPISODE_1_ID, "Morning Tea & Promises", 2),
          Triple(CompanionBondAndRoutineEngine.BOND_EPISODE_2_ID, "Starlit Confessions", 4),
          Triple(CompanionBondAndRoutineEngine.BOND_EPISODE_3_ID, "Midnight Warm Hands", 6)
        ).forEach { (epId, title, reqLevel) ->
          val rewardId = CompanionBondAndRoutineEngine.MILESTONES.firstOrNull { it.episodeId == epId }?.rewardId.orEmpty()
          val unlocked = state.bondState.bondLevel >= reqLevel ||
            (rewardId.isNotEmpty() && rewardId in state.bondState.unlockedRewardIds)
          val chipText = if (unlocked) "$title (Lv.$reqLevel)" else "$title • Lv.$reqLevel"
          FilterChip(
            selected = state.storyState.isActive && state.storyState.episodeId == epId,
            onClick = { onStartStoryEpisode(epId) },
            label = { Text(chipText, fontSize = 11.sp) },
            modifier = Modifier.defaultMinSize(minHeight = 48.dp),
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White,
              containerColor = if (unlocked) Color(0xFF13263E) else Color(0xFF0E1525),
              labelColor = if (unlocked) TextPrimary else TextMuted
            )
          )
        }
      }

      if (anniversaryStatuses.isNotEmpty()) {
        Text(
          text = "Anniversary Episodes (Living Scrapbook)",
          color = MintAccent,
          fontSize = 11.5.sp,
          fontWeight = FontWeight.SemiBold
        )
        FlowRow(
          horizontalArrangement = Arrangement.spacedBy(8.dp),
          verticalArrangement = Arrangement.spacedBy(6.dp)
        ) {
          anniversaryStatuses.forEach { ep ->
            val badge = if (ep.isWatched) "✓" else if (ep.isUnlocked) "▶" else "🔒"
            FilterChip(
              selected = state.storyState.isActive && state.storyState.episodeId == ep.episodeId,
              onClick = { onPlayAnniversaryEpisode(ep.episodeId) },
              label = { Text("$badge ${ep.title}", fontSize = 11.sp) },
              modifier = Modifier.defaultMinSize(minHeight = 48.dp),
              colors = FilterChipDefaults.filterChipColors(
                selectedContainerColor = RoyalBlue,
                selectedLabelColor = Color.White,
                containerColor = if (ep.isUnlocked) Color(0xFF1A2D4F) else Color(0xFF0E1525),
                labelColor = if (ep.isUnlocked) MintAccent else TextMuted
              )
            )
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
        label = "Dance Speed (${String.format(Locale.US, "%.2fx", state.vrmaDanceSpeed)})",
        value = state.vrmaDanceSpeed,
        valueRange = 0.25f..2.0f,
        onValueChange = onVrmaDanceSpeed
      )

      Text("Dance-With-Me Practice Mode", color = TextPrimary, fontSize = 12.5.sp, fontWeight = FontWeight.Bold)
      Text(
        text = "4-beat count-in, tempo steps & skeletal mirror flip (uses selected .vrma or built-in solo routine).",
        color = TextMuted,
        fontSize = 11.sp
      )

      FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp)
      ) {
        listOf(0.5f to "0.5x", 0.75f to "0.75x", 1.0f to "1.0x").forEach { (tempo, label) ->
          FilterChip(
            selected = kotlin.math.abs(state.vrmaDanceSpeed - tempo) < 0.03f,
            onClick = { onSelectPracticeTempo(tempo) },
            label = { Text(label, fontSize = 11.5.sp) },
            modifier = Modifier.defaultMinSize(minHeight = 48.dp),
            colors = FilterChipDefaults.filterChipColors(
              selectedContainerColor = RoyalBlue,
              selectedLabelColor = Color.White
            )
          )
        }
        FilterChip(
          selected = state.isDanceMirrored,
          onClick = { onToggleDanceMirror(!state.isDanceMirrored) },
          label = { Text("Mirror", fontSize = 11.5.sp) },
          modifier = Modifier.defaultMinSize(minHeight = 48.dp),
          colors = FilterChipDefaults.filterChipColors(
            selectedContainerColor = MintAccent,
            selectedLabelColor = Color(0xFF081020)
          )
        )
      }

      val isPracticeRunning = state.isDancePracticeActive || state.danceCountInLabel != null
      Button(
        onClick = { if (isPracticeRunning) onStopDancePractice() else onStartDancePractice() },
        colors = ButtonDefaults.buttonColors(
          containerColor = if (isPracticeRunning) Color(0xFFEF4444) else MintAccent
        ),
        modifier = Modifier
          .fillMaxWidth()
          .defaultMinSize(minHeight = 48.dp)
      ) {
        Icon(
          imageVector = if (isPracticeRunning) Icons.Default.Stop else Icons.Default.PlayArrow,
          contentDescription = null,
          tint = if (isPracticeRunning) Color.White else Color(0xFF081020),
          modifier = Modifier.size(18.dp)
        )
        Spacer(modifier = Modifier.width(6.dp))
        Text(
          text = if (isPracticeRunning) "Stop Dance-With-Me Practice" else "Start Dance-With-Me (4-3-2-1)",
          color = if (isPracticeRunning) Color.White else Color(0xFF081020),
          fontSize = 12.sp,
          fontWeight = FontWeight.Bold
        )
      }
    }
  }

  StudioSleepSanctuaryCard(
    sleepState = sleepSanctuaryState,
    onStartStop = onSleepStartStop,
    onFadeNow = onSleepFadeNow,
    onTapPace = onSleepTapPace,
    onSelectPreset = onSleepSelectPreset,
    onSelectTimerMinutes = onSleepSelectTimerMinutes,
    onToggleMicPace = onSleepToggleMicPace,
    onToggleHealthConnect = onSleepToggleHealthConnect,
    onToggleLanRelay = onSleepToggleLanRelay,
    onToggleNightDim = onSleepToggleNightDim,
    onPurgeRam = onSleepPurgeRam
  )
}
