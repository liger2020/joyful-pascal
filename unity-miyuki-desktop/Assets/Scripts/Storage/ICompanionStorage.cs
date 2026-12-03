using System.Collections.Generic;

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

        TasksAndRemindersStateDto LoadTasksAndReminders();
        void SaveTasksAndReminders(TasksAndRemindersStateDto state);

        CompanionBackupBundleDto ExportBackupBundle();
        void ApplyBackupBundle(CompanionBackupBundleDto bundle);
    }
}
