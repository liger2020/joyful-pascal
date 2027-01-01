package com.joyfulpascal.companion.ui.main

import android.graphics.Bitmap
import com.joyfulpascal.companion.ai.AssistantActionProposal
import com.joyfulpascal.companion.ai.AssistantUndoEntry
import com.joyfulpascal.companion.ai.CircadianRoutineSlot
import com.joyfulpascal.companion.ai.CompanionBondAndRoutineEngine
import com.joyfulpascal.companion.ai.CompanionReminder
import com.joyfulpascal.companion.ai.QuickNoteItem
import com.joyfulpascal.companion.ai.StoryUiState
import com.joyfulpascal.companion.data.CharacterRosterStore
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.CompanionBondState
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.DailyFocusBucket
import com.joyfulpascal.companion.data.ImportedVrmaDance
import com.joyfulpascal.companion.data.MemoryBlock
import com.joyfulpascal.companion.data.ModPackSummary
import com.joyfulpascal.companion.data.ModelStats
import com.joyfulpascal.companion.data.NanoStatus
import com.joyfulpascal.companion.data.PhotoDiaryEntrySummary
import com.joyfulpascal.companion.data.RagDocumentRecord
import com.joyfulpascal.companion.data.RagDocumentSummary
import com.joyfulpascal.companion.data.RagQuizCard
import com.joyfulpascal.companion.voice.SingingUiState
import com.joyfulpascal.companion.voice.SoundscapeUiState

data class CompanionUiState(
  val nanoStatus: NanoStatus = NanoStatus.Checking,
  val modelStats: ModelStats = ModelStats(),
  val messages: List<ChatMessage> = emptyList(),
  val pinnedMemories: List<String> = emptyList(),
  val settings: CompanionSettings = CompanionSettings(),
  val activeEmotion: String = "neutral",
  val activeGesture: String = "Idle",
  val activeViseme: String = "silent",
  val activeCameraPreset: String = "upper",
  val activeActivity: String = "SeatedIdle",
  val isGenerating: Boolean = false,
  val isSpeaking: Boolean = false,
  val isAutoTalkEnabled: Boolean = false,
  val isListeningVoice: Boolean = false,
  val isCameraActive: Boolean = false,
  val draftInput: String = "",
  val isChatExpanded: Boolean = true,
  val isPureAvatarMode: Boolean = false,
  val isStudioSheetOpen: Boolean = false,
  val selectedStudioTab: Int = 2,
  val statusBannerMessage: String? = null,
  val lastTokensPerSec: Float? = null,
  val memoryBlocks: List<MemoryBlock> = emptyList(),
  val dailyFocusHistory: List<DailyFocusBucket> = emptyList(),
  val soundscapeState: SoundscapeUiState = SoundscapeUiState(),
  val storyState: StoryUiState = StoryUiState(),
  val lanSyncUriDraft: String = "",
  val isLanSyncing: Boolean = false,
  val lanSyncStatusText: String = "Paste a miyuki-sync://v2 URI from Desktop",
  val lanSyncLastSummary: String? = null,
  val importedVrmaDances: List<ImportedVrmaDance> = emptyList(),
  val activeVrmaDanceId: String? = null,
  val activeVrmaDanceName: String? = null,
  val isVrmaDancePlaying: Boolean = false,
  val vrmaDanceSpeed: Float = 1.0f,
  val characterRoster: CharacterRosterStore = CharacterRosterStore(),
  val isGroupDanceActive: Boolean = false,
  val ragDocuments: List<RagDocumentRecord> = emptyList(),
  val ragRemoteSummaries: List<RagDocumentSummary> = emptyList(),
  val ragTotalChunkCount: Int = 0,
  val ragChatContextEnabled: Boolean = true,
  val ragQuizCorrectCount: Int = 0,
  val ragQuizTotalCount: Int = 0,
  val ragDueCardCount: Int = 0,
  val ragLastFsrsFeedback: String? = null,
  val activeQuizCard: RagQuizCard? = null,
  val isQuizAnswerRevealed: Boolean = false,
  val ragAnswerPreview: String? = null,
  val isRagBusy: Boolean = false,
  val attachedStudyImageBitmap: Bitmap? = null,
  val attachedStudyImageLabel: String? = null,
  val isPoseFrozen: Boolean = false,
  val isCapturingSnapshot: Boolean = false,
  val isDancePracticeActive: Boolean = false,
  val danceCountInLabel: String? = null,
  val isDanceMirrored: Boolean = false,
  val photoDiaryEntries: List<PhotoDiaryEntrySummary> = emptyList(),
  val photoDiaryRemoteSummaries: List<PhotoDiaryEntrySummary> = emptyList(),
  val activeSplatName: String? = null,
  val singingState: SingingUiState = SingingUiState(),
  val activeVoicePackId: String = "miyuki_graceful",
  val installedModPacks: List<ModPackSummary> = emptyList(),
  val syncedRemoteModPacks: List<ModPackSummary> = emptyList(),
  val performanceTier: String = "nominal",
  val ecoLongevityEnabled: Boolean = false,
  val pendingAssistantAction: AssistantActionProposal? = null,
  val assistantReminders: List<CompanionReminder> = emptyList(),
  val assistantQuickNotes: List<QuickNoteItem> = emptyList(),
  val assistantUndoJournal: List<AssistantUndoEntry> = emptyList(),
  val chatHistoryState: ChatHistoryUiState = ChatHistoryUiState(),
  val bondState: CompanionBondState = CompanionBondState.createDefault(),
  val activeRoutineSlot: CircadianRoutineSlot = CompanionBondAndRoutineEngine.resolveSlot()
)
