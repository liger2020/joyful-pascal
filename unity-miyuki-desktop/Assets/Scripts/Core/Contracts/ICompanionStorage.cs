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

        CompanionBackupBundleDto ExportBackupBundle();
        void ApplyBackupBundle(CompanionBackupBundleDto bundle);
    }
}
