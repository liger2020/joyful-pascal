using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace JoyfulPascal.Desktop.Storage
{
    /// <summary>
    /// Encrypted local persistence contract for settings, chat history, pinned memories,
    /// tasks/reminders, and sanitized JSON backup bundles.
    /// </summary>
    public interface ICompanionStorage
    {
        string StorageDirectory { get; }

        CompanionSettingsDto LoadCompanionSettings();
        void SaveCompanionSettings(CompanionSettingsDto settings);

        DesktopSettingsDto LoadDesktopSettings();
        void SaveDesktopSettings(DesktopSettingsDto settings);

        IReadOnlyList<ChatMessageDto> LoadChatHistory();
        void SaveChatHistory(IEnumerable<ChatMessageDto> messages);
        void AppendChatMessage(ChatMessageDto message);
        int GetTotalChatMessageCount();
        IReadOnlyList<ChatMessageDto> LoadChatHistoryPage(int limit, long beforeTimestampMs = 0L);
        IReadOnlyList<ChatMessageDto> SearchChatHistory(string query, int maxResults = 50);

        IReadOnlyList<DailyFocusBucketDto> LoadAllDailyFocusHistory();

        IReadOnlyList<string> LoadPinnedMemories();
        void SavePinnedMemories(IEnumerable<string> memories);

        IReadOnlyList<MemoryBlockDto> LoadMemoryBlocks();
        void SaveMemoryBlocks(IEnumerable<MemoryBlockDto> blocks);

        IReadOnlyList<StoryArcProgressDto> LoadStoryArcProgress();
        void SaveStoryArcProgress(IEnumerable<StoryArcProgressDto> arcs);

        McpBridgeStoreDto LoadMcpStore();
        void SaveMcpStore(McpBridgeStoreDto store);
        void AppendMcpAuditEntry(McpAuditEntryDto entry);

        TasksAndRemindersStateDto LoadTasksAndReminders();
        void SaveTasksAndReminders(TasksAndRemindersStateDto state);

        IReadOnlyList<QuickNoteDto> LoadQuickNotes(bool includeDeleted = false);
        void SaveQuickNotes(IEnumerable<QuickNoteDto> notes);
        QuickNoteDto UpsertQuickNote(QuickNoteDto note);
        bool DeleteQuickNote(string id);

        CharacterRosterStoreDto LoadCharacterRosterStore();
        void SaveCharacterRosterStore(CharacterRosterStoreDto store);

        long RagStoreRevision { get; }
        RagKnowledgeStoreDto LoadRagKnowledgeStore();
        void SaveRagKnowledgeStore(RagKnowledgeStoreDto store);

        WatchAlongSettingsDto LoadWatchAlongSettings();
        void SaveWatchAlongSettings(WatchAlongSettingsDto settings);

        IReadOnlyList<PhotoDiaryEntrySummaryDto> LoadPhotoDiaryEntries();
        void SavePhotoDiaryEntries(IEnumerable<PhotoDiaryEntrySummaryDto> entries);
        Task<bool> SavePhotoDiaryBlobsAsync(string entryId, byte[] fullImageBytes, byte[] thumbnailBytes, CancellationToken ct = default);
        Task<byte[]> LoadPhotoDiaryImageBytesAsync(string entryId, bool thumbnail = false, CancellationToken ct = default);
        void DeletePhotoDiaryBlobs(string entryId);

        ModPackStoreDto LoadModPackStore();
        void SaveModPackStore(ModPackStoreDto store);

        CompanionBondStateDto LoadCompanionBondState();
        void SaveCompanionBondState(CompanionBondStateDto state);

        PhotoWallStateDto LoadPhotoWallState();
        void SavePhotoWallState(PhotoWallStateDto state);

        WardrobeStudioStateDto LoadWardrobeStudioState();
        void SaveWardrobeStudioState(WardrobeStudioStateDto state);

        SocraticDebateStateDto LoadSocraticDebateState();
        void SaveSocraticDebateState(SocraticDebateStateDto state);

        ScrapbookStateDto LoadScrapbookState();
        void SaveScrapbookState(ScrapbookStateDto state);

        ChoreographyCoachStateDto LoadChoreographyCoachState();
        void SaveChoreographyCoachState(ChoreographyCoachStateDto state);

        CompanionBackupBundleDto ExportBackupBundle();
        void ApplyBackupBundle(CompanionBackupBundleDto bundle);
    }
}
