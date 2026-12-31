using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Sync;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Storage
{
    /// <summary>
    /// Thread-safe DPAPI-encrypted local repository persisting companion state atomically
    /// under %LOCALAPPDATA%\JoyfulPascal\MiyukiDesktop\ with corrupt-file quarantine recovery.
    /// </summary>
    public sealed class DesktopStateRepository : ICompanionStorage, IMcpStoreAtomicUpdater, ICoalescedStorageControl, IStudyVaultStorage, ILanMeshPeerStorage, ILanternGuardrailsStorage, IGentleSenseStorage, IFlowGuardianStorage, ISleepSanctuaryStorage, ISingingV2Storage, IBilingualTheaterStorage, IRealityLockStorage, IDeskWindow3DStorage, IQuietPulseStorage
    {
        public const string CompanionSettingsFileName = "settings.dat";
        public const string DesktopSettingsFileName = "desktop_settings.dat";
        public const string ChatHistoryFileName = "chat_history.dat";
        public const string PinnedMemoriesFileName = "pinned_memories.dat";
        public const string MemoryMindMapFileName = "memory_mindmap.dat";
        public const string StoryArcsFileName = "story_arcs.dat";
        public const string McpBridgeFileName = "mcp_bridge.dat";
        public const string TasksAndRemindersFileName = "tasks_and_reminders.dat";
        public const string CharacterRosterFileName = "character_roster.dat";
        public const string RagKnowledgeFileName = "rag_knowledge.dat";
        public const string WatchAlongSettingsFileName = "watch_along.dat";
        public const string PhotoDiaryFileName = "photo_diary.dat";
        public const string PhotoDiaryDirectoryName = "photo_diary";
        public const string ModPacksFileName = "mod_packs.dat";
        public const string ChatArchiveDirectoryName = "chat_archive";
        public const string FocusArchiveFileName = "focus_archive.dat";
        public const string QuickNotesFileName = "quick_notes.dat";
        public const string CompanionBondStateFileName = "companion_bond_state.dat";
        public const string PhotoWallStateFileName = "photo_wall_state.dat";
        public const string WardrobeStudioStateFileName = "wardrobe_studio_v2.dat";
        public const string SocraticDebateStateFileName = "socratic_debate_state.dat";
        public const string ScrapbookStateFileName = "scrapbook_state.dat";
        public const string ChoreographyCoachStateFileName = "choreography_coach.dat";
        public const string LanMeshPeersFileName = "lan_mesh_peers.dat";
        public const string LanternGuardrailsFileName = "lantern_guardrails.dat";
        public const string GentleSenseFileName = "gentle_sense_guardian.dat";
        public const string FlowGuardianFileName = "flow_guardian_state.dat";
        public const string SleepSanctuaryFileName = "sleep_sanctuary_state.dat";
        public const string SingingV2PrefsFileName = "singing_v2_prefs.dat";
        public const string BilingualTheaterStateFileName = "bilingual_theater_state.dat";
        public const string RealityLockPrefsFileName = "reality_lock_prefs.dat";
        public const string DeskWindow3DPrefsFileName = "desk_window_3d_prefs.dat";
        public const string QuietPulsePrefsFileName = "quiet_pulse_prefs.dat";

        private static readonly Regex ValidPhotoEntryIdRegex = new Regex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.Compiled);
        private static readonly Regex ValidArchiveMonthRegex = new Regex("^\\d{4}-\\d{2}$", RegexOptions.Compiled);

        private sealed class PassthroughCryptoProvider : ICryptoProvider
        {
            public byte[] Protect(byte[] plaintext)
            {
                if (plaintext == null) throw new ArgumentNullException(nameof(plaintext));
                var copy = new byte[plaintext.Length];
                Buffer.BlockCopy(plaintext, 0, copy, 0, plaintext.Length);
                return copy;
            }

            public byte[] Unprotect(byte[] protectedPayload)
            {
                if (protectedPayload == null) throw new ArgumentNullException(nameof(protectedPayload));
                var copy = new byte[protectedPayload.Length];
                Buffer.BlockCopy(protectedPayload, 0, copy, 0, protectedPayload.Length);
                return copy;
            }
        }

        private static readonly HashSet<string> CoalescableStoreFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            CompanionSettingsFileName,
            DesktopSettingsFileName,
            CompanionBondStateFileName,
            FocusArchiveFileName,
            TasksAndRemindersFileName,
            QuickNotesFileName,
            WatchAlongSettingsFileName,
            PhotoWallStateFileName,
            WardrobeStudioStateFileName,
            SocraticDebateStateFileName,
            ScrapbookStateFileName,
            ChoreographyCoachStateFileName,
            LanternGuardrailsFileName,
            GentleSenseFileName,
            FlowGuardianFileName,
            SleepSanctuaryFileName,
            SingingV2PrefsFileName,
            BilingualTheaterStateFileName,
            RealityLockPrefsFileName,
            DeskWindow3DPrefsFileName,
            QuietPulsePrefsFileName
        };

        private readonly object _gate = new object();
        private long _ragStoreRevision;
        private int _writeCoalesceWindowMs;
        private readonly Dictionary<string, (byte[] EncryptedBytes, long EnqueuedAtMs)> _pendingWrites =
            new Dictionary<string, (byte[], long)>(StringComparer.OrdinalIgnoreCase);
        private long _totalCoalescedFlushes;
        private long _totalWritesAvoided;

        public long RagStoreRevision
        {
            get { lock (_gate) return _ragStoreRevision; }
        }

        public int WriteCoalesceWindowMs
        {
            get { lock (_gate) return _writeCoalesceWindowMs; }
            set
            {
                lock (_gate)
                {
                    _writeCoalesceWindowMs = Math.Clamp(
                        value,
                        LongevityProfileCatalog.MinCoalesceWindowMs,
                        LongevityProfileCatalog.MaxCoalesceWindowMs);
                    if (_writeCoalesceWindowMs <= 0 && _pendingWrites.Count > 0)
                    {
                        FlushPendingWritesLocked(forceAll: true);
                    }
                }
            }
        }

        public int PendingWriteCount
        {
            get { lock (_gate) return _pendingWrites.Count; }
        }

        public long TotalCoalescedFlushes
        {
            get { lock (_gate) return _totalCoalescedFlushes; }
        }

        public long TotalWritesAvoided
        {
            get { lock (_gate) return _totalWritesAvoided; }
        }

        public int FlushPendingWrites(bool forceAll = true)
        {
            lock (_gate)
            {
                return FlushPendingWritesLocked(forceAll);
            }
        }

        private int FlushPendingWritesLocked(bool forceAll)
        {
            if (_pendingWrites.Count == 0) return 0;

            long nowMs = _clock.UtcNowMs;
            int windowMs = _writeCoalesceWindowMs;
            var due = new List<(string TargetPath, byte[] EncryptedBytes)>(_pendingWrites.Count);
            foreach (var kvp in _pendingWrites)
            {
                if (forceAll || windowMs <= 0 || nowMs < kvp.Value.EnqueuedAtMs || nowMs - kvp.Value.EnqueuedAtMs >= windowMs)
                {
                    due.Add((kvp.Key, kvp.Value.EncryptedBytes));
                }
            }

            if (due.Count == 0) return 0;

            CommitEncryptedBatchStaged(due);
            for (int i = 0; i < due.Count; i++)
            {
                _pendingWrites.Remove(due[i].TargetPath);
            }
            _totalCoalescedFlushes++;
            return due.Count;
        }
        private readonly object _photoBlobGate = new object();
        private readonly ICryptoProvider _crypto;
        private readonly ISystemClock _clock;
        private readonly CompanionEventBus _eventBus;
        private readonly StudyVaultStorageService _studyVault;
        private bool _lanMeshPeersDecryptBlocked;

        public string StorageDirectory { get; }
        public bool IsShardedStudyVaultActive => true;

        public DesktopStateRepository(
            string storageRootDir = null,
            ICryptoProvider cryptoProvider = null,
            ISystemClock clock = null,
            CompanionEventBus eventBus = null)
        {
            StorageDirectory = string.IsNullOrWhiteSpace(storageRootDir)
                ? CompanionStoragePaths.GetDefaultStorageDirectory()
                : storageRootDir;

            _crypto = cryptoProvider ?? new PassthroughCryptoProvider();
            _clock = clock ?? new SystemClock();
            _eventBus = eventBus;
            _studyVault = new StudyVaultStorageService(StorageDirectory, _crypto);
        }

        public static string GetDefaultStorageDirectory()
        {
            return CompanionStoragePaths.GetDefaultStorageDirectory();
        }

        public CompanionSettingsDto LoadCompanionSettings()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(CompanionSettingsFileName, out CompanionSettingsDto loaded) && loaded != null)
                {
                    return CompanionBackupSerializer.SanitizeCompanionSettings(loaded);
                }

                return new CompanionSettingsDto();
            }
        }

        public void SaveCompanionSettings(CompanionSettingsDto settings)
        {
            CompanionSettingsDto safe = CompanionBackupSerializer.SanitizeCompanionSettings(settings);
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(CompanionSettingsFileName, safe);
            }

            _eventBus?.Publish(new SettingsUpdatedEvent(safe.Clone(), LoadDesktopSettings()));
        }

        public DesktopSettingsDto LoadDesktopSettings()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(DesktopSettingsFileName, out DesktopSettingsDto loaded) && loaded != null)
                {
                    return CompanionBackupSerializer.SanitizeDesktopSettings(loaded);
                }

                return new DesktopSettingsDto();
            }
        }

        public void SaveDesktopSettings(DesktopSettingsDto settings)
        {
            DesktopSettingsDto safe = CompanionBackupSerializer.SanitizeDesktopSettings(settings);
            lock (_gate)
            {
                if (settings?.dailyFocusHistory != null && settings.dailyFocusHistory.Count > 0)
                {
                    MergeFocusBucketsIntoArchiveInternal(settings.dailyFocusHistory);
                }
                WriteEncryptedJsonAtomic(DesktopSettingsFileName, safe);
            }

            _eventBus?.Publish(new SettingsUpdatedEvent(LoadCompanionSettings(), safe.Clone()));
        }

        public IReadOnlyList<DailyFocusBucketDto> LoadAllDailyFocusHistory()
        {
            lock (_gate)
            {
                var merged = new Dictionary<string, DailyFocusBucketDto>(StringComparer.Ordinal);
                void Fold(IEnumerable<DailyFocusBucketDto> source)
                {
                    if (source == null) return;
                    foreach (DailyFocusBucketDto b in source)
                    {
                        if (b == null || string.IsNullOrWhiteSpace(b.dateIso)) continue;
                        string iso = b.dateIso.Trim();
                        int mins = Math.Clamp(b.focusMinutes, 0, 1440);
                        int sess = Math.Clamp(b.sessions, 0, 200);
                        if (merged.TryGetValue(iso, out DailyFocusBucketDto existing))
                        {
                            existing.focusMinutes = Math.Max(existing.focusMinutes, mins);
                            existing.sessions = Math.Max(existing.sessions, sess);
                        }
                        else
                        {
                            merged[iso] = new DailyFocusBucketDto
                            {
                                dateIso = iso,
                                focusMinutes = mins,
                                sessions = sess
                            };
                        }
                    }
                }

                if (TryReadEncryptedJson(FocusArchiveFileName, out DailyFocusArchiveStoreDto archive) && archive?.buckets != null)
                {
                    Fold(archive.buckets);
                }

                if (TryReadEncryptedJson(DesktopSettingsFileName, out DesktopSettingsDto current) && current?.dailyFocusHistory != null)
                {
                    Fold(current.dailyFocusHistory);
                }

                var list = new List<DailyFocusBucketDto>(merged.Values);
                list.Sort((a, b) => string.CompareOrdinal(a.dateIso, b.dateIso));
                return list;
            }
        }

        public IReadOnlyList<ChatMessageDto> LoadChatHistory()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(ChatHistoryFileName, out ChatHistoryStoreDto store) && store != null)
                {
                    if (store.hasSeeded)
                    {
                        return CompanionBackupSerializer.SanitizeChatHistory(store.messages);
                    }
                }

                var seeded = new ChatHistoryStoreDto
                {
                    hasSeeded = true,
                    messages = CreateDefaultWelcomeHistory()
                };
                WriteEncryptedJsonAtomic(ChatHistoryFileName, seeded);
                return CompanionBackupSerializer.SanitizeChatHistory(seeded.messages);
            }
        }

        public void SaveChatHistory(IEnumerable<ChatMessageDto> messages)
        {
            List<ChatMessageDto> all = CompanionBackupSerializer.SanitizeChatMessagesUnbounded(messages);
            List<ChatMessageDto> evicted = null;
            List<ChatMessageDto> hot;
            if (all.Count > CompanionBackupSerializer.MaxChatMessages)
            {
                int overflow = all.Count - CompanionBackupSerializer.MaxChatMessages;
                evicted = all.GetRange(0, overflow);
                hot = all.GetRange(overflow, CompanionBackupSerializer.MaxChatMessages);
            }
            else
            {
                hot = all;
            }

            var store = new ChatHistoryStoreDto
            {
                hasSeeded = true,
                messages = hot
            };

            lock (_gate)
            {
                if (evicted != null && evicted.Count > 0)
                {
                    SpillChatMessagesToArchiveInternal(evicted);
                }
                WriteEncryptedJsonAtomic(ChatHistoryFileName, store);
            }
        }

        public void AppendChatMessage(ChatMessageDto message)
        {
            if (message == null) return;

            List<ChatMessageDto> sanitizedOne = CompanionBackupSerializer.SanitizeChatMessagesUnbounded(new[] { message });
            if (sanitizedOne.Count == 0) return;

            ChatMessageDto persisted = sanitizedOne[0];
            lock (_gate)
            {
                var current = new List<ChatMessageDto>(LoadChatHistoryInternal());
                current.Add(persisted);
                if (current.Count > CompanionBackupSerializer.MaxChatMessages)
                {
                    int overflow = current.Count - CompanionBackupSerializer.MaxChatMessages;
                    SpillChatMessagesToArchiveInternal(current.GetRange(0, overflow));
                    current.RemoveRange(0, overflow);
                }

                var store = new ChatHistoryStoreDto
                {
                    hasSeeded = true,
                    messages = current
                };
                WriteEncryptedJsonAtomic(ChatHistoryFileName, store);
            }

            _eventBus?.Publish(new ChatMessageAddedEvent(persisted.Clone()));
        }

        public int GetTotalChatMessageCount()
        {
            lock (_gate)
            {
                return LoadAllChatMessagesMergedInternal().Count;
            }
        }

        public IReadOnlyList<ChatMessageDto> LoadChatHistoryPage(int limit, long beforeTimestampMs = 0L)
        {
            int safeLimit = Math.Clamp(limit, 1, 2000);
            lock (_gate)
            {
                List<ChatMessageDto> all = LoadAllChatMessagesMergedInternal();
                var filtered = new List<ChatMessageDto>(all.Count);
                for (int i = 0; i < all.Count; i++)
                {
                    ChatMessageDto m = all[i];
                    if (beforeTimestampMs > 0L && m.timestampMs >= beforeTimestampMs) continue;
                    filtered.Add(m);
                }

                if (filtered.Count <= safeLimit)
                {
                    return filtered;
                }
                return filtered.GetRange(filtered.Count - safeLimit, safeLimit);
            }
        }

        public IReadOnlyList<ChatMessageDto> SearchChatHistory(string query, int maxResults = 50)
        {
            if (string.IsNullOrWhiteSpace(query)) return Array.Empty<ChatMessageDto>();
            string needle = query.Trim();
            int safeMax = Math.Clamp(maxResults, 1, 500);

            lock (_gate)
            {
                List<ChatMessageDto> all = LoadAllChatMessagesMergedInternal();
                var matches = new List<ChatMessageDto>();
                for (int i = all.Count - 1; i >= 0 && matches.Count < safeMax; i--)
                {
                    ChatMessageDto m = all[i];
                    if (m != null && !string.IsNullOrEmpty(m.text) &&
                        m.text.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        matches.Add(m.Clone());
                    }
                }
                return matches;
            }
        }

        public IReadOnlyList<string> LoadPinnedMemories()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(PinnedMemoriesFileName, out PinnedMemoriesStoreDto store) && store != null)
                {
                    if (store.hasSeeded)
                    {
                        return CompanionBackupSerializer.SanitizePinnedMemories(store.memories);
                    }
                }

                var seeded = new PinnedMemoriesStoreDto
                {
                    hasSeeded = true,
                    memories = CreateDefaultPinnedMemories()
                };
                WriteEncryptedJsonAtomic(PinnedMemoriesFileName, seeded);
                return CompanionBackupSerializer.SanitizePinnedMemories(seeded.memories);
            }
        }

        public void SavePinnedMemories(IEnumerable<string> memories)
        {
            List<string> safePinned = CompanionBackupSerializer.SanitizePinnedMemories(memories);
            var store = new PinnedMemoriesStoreDto
            {
                hasSeeded = true,
                memories = safePinned
            };

            List<MemoryBlockDto> syncedBlocks;
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(PinnedMemoriesFileName, store);
                syncedBlocks = SyncPinnedMemoriesIntoMindMapInternal(safePinned);
            }

            _eventBus?.Publish(new MemoryMindMapUpdatedEvent(syncedBlocks));
        }

        public IReadOnlyList<MemoryBlockDto> LoadMemoryBlocks()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(MemoryMindMapFileName, out MemoryMindMapStoreDto store) &&
                    store != null &&
                    store.hasSeeded)
                {
                    return CompanionBackupSerializer.SanitizeMemoryBlocks(store.blocks);
                }

                List<string> legacyPinned = LoadPinnedMemoriesInternal();
                var migrated = new List<MemoryBlockDto>(legacyPinned.Count);
                long nowMs = _clock.UtcNowMs;
                for (int i = 0; i < legacyPinned.Count; i++)
                {
                    string text = legacyPinned[i];
                    migrated.Add(new MemoryBlockDto
                    {
                        id = Guid.NewGuid().ToString("N"),
                        category = MemoryCategoryHelper.ToDisplayString(MemoryCategoryHelper.InferCategoryFromText(text)),
                        content = text,
                        confidence = 1.0f,
                        createdAtMs = nowMs,
                        updatedAtMs = nowMs,
                        sourceSessionId = "migrated",
                        isPinned = true
                    });
                }

                List<MemoryBlockDto> sanitized = CompanionBackupSerializer.SanitizeMemoryBlocks(migrated);
                WriteEncryptedJsonAtomic(MemoryMindMapFileName, new MemoryMindMapStoreDto
                {
                    hasSeeded = true,
                    blocks = sanitized,
                    lastDistilledAtMs = nowMs
                });
                return sanitized;
            }
        }

        public void SaveMemoryBlocks(IEnumerable<MemoryBlockDto> blocks)
        {
            List<MemoryBlockDto> safeBlocks = CompanionBackupSerializer.SanitizeMemoryBlocks(blocks);
            var pinnedContents = new List<string>();
            for (int i = 0; i < safeBlocks.Count; i++)
            {
                if (safeBlocks[i].isPinned)
                {
                    pinnedContents.Add(safeBlocks[i].content);
                }
            }

            lock (_gate)
            {
                WriteEncryptedJsonAtomic(MemoryMindMapFileName, new MemoryMindMapStoreDto
                {
                    hasSeeded = true,
                    blocks = safeBlocks,
                    lastDistilledAtMs = _clock.UtcNowMs
                });
                WriteEncryptedJsonAtomic(PinnedMemoriesFileName, new PinnedMemoriesStoreDto
                {
                    hasSeeded = true,
                    memories = CompanionBackupSerializer.SanitizePinnedMemories(pinnedContents)
                });
            }

            _eventBus?.Publish(new MemoryMindMapUpdatedEvent(safeBlocks));
        }

        public IReadOnlyList<StoryArcProgressDto> LoadStoryArcProgress()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(StoryArcsFileName, out StoryArcStoreDto store) && store != null)
                {
                    return CompanionBackupSerializer.SanitizeStoryArcProgress(store.arcs);
                }

                return new List<StoryArcProgressDto>();
            }
        }

        public void SaveStoryArcProgress(IEnumerable<StoryArcProgressDto> arcs)
        {
            var store = new StoryArcStoreDto
            {
                arcs = CompanionBackupSerializer.SanitizeStoryArcProgress(arcs)
            };

            lock (_gate)
            {
                WriteEncryptedJsonAtomic(StoryArcsFileName, store);
            }
        }

        public McpBridgeStoreDto LoadMcpStore()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(McpBridgeFileName, out McpBridgeStoreDto store) && store != null)
                {
                    return CompanionBackupSerializer.SanitizeMcpStore(store);
                }

                return new McpBridgeStoreDto();
            }
        }

        public void SaveMcpStore(McpBridgeStoreDto store)
        {
            McpBridgeStoreDto safe = CompanionBackupSerializer.SanitizeMcpStore(store);
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(McpBridgeFileName, safe);
            }
        }

        public void UpdateMcpStore(Action<McpBridgeStoreDto> mutator)
        {
            if (mutator == null) return;
            lock (_gate)
            {
                McpBridgeStoreDto current = TryReadEncryptedJson(McpBridgeFileName, out McpBridgeStoreDto loaded) && loaded != null
                    ? CompanionBackupSerializer.SanitizeMcpStore(loaded)
                    : new McpBridgeStoreDto();
                mutator(current);
                McpBridgeStoreDto safe = CompanionBackupSerializer.SanitizeMcpStore(current);
                WriteEncryptedJsonAtomic(McpBridgeFileName, safe);
            }
        }

        public void AppendMcpAuditEntry(McpAuditEntryDto entry)
        {
            if (entry == null) return;
            lock (_gate)
            {
                McpBridgeStoreDto current = TryReadEncryptedJson(McpBridgeFileName, out McpBridgeStoreDto loaded) && loaded != null
                    ? CompanionBackupSerializer.SanitizeMcpStore(loaded)
                    : new McpBridgeStoreDto();
                current.auditLog.Add(entry.Clone());
                McpBridgeStoreDto safe = CompanionBackupSerializer.SanitizeMcpStore(current);
                WriteEncryptedJsonAtomic(McpBridgeFileName, safe);
            }
        }

        public TasksAndRemindersStateDto LoadTasksAndReminders()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(TasksAndRemindersFileName, out TasksAndRemindersStateDto loaded) && loaded != null)
                {
                    return CompanionBackupSerializer.SanitizeTasksAndReminders(loaded, CompanionBackupSerializer.MaxLocalReminders);
                }

                return new TasksAndRemindersStateDto();
            }
        }

        public void SaveTasksAndReminders(TasksAndRemindersStateDto state)
        {
            TasksAndRemindersStateDto safe = CompanionBackupSerializer.SanitizeTasksAndReminders(state, CompanionBackupSerializer.MaxLocalReminders);
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(TasksAndRemindersFileName, safe);
            }

            _eventBus?.Publish(new TasksAndRemindersUpdatedEvent(safe.Clone()));
        }

        public IReadOnlyList<QuickNoteDto> LoadQuickNotes(bool includeDeleted = false)
        {
            lock (_gate)
            {
                List<QuickNoteDto> all = LoadQuickNotesInternal();
                if (includeDeleted) return all;

                var active = new List<QuickNoteDto>(all.Count);
                for (int i = 0; i < all.Count; i++)
                {
                    if (!all[i].deleted) active.Add(all[i]);
                }
                return active;
            }
        }

        public void SaveQuickNotes(IEnumerable<QuickNoteDto> notes)
        {
            List<QuickNoteDto> safe = CompanionBackupSerializer.SanitizeQuickNotes(notes, CompanionBackupSerializer.MaxLocalQuickNotes);
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(QuickNotesFileName, new QuickNoteStoreDto
                {
                    version = 1,
                    notes = safe
                });
            }

            _eventBus?.Publish(new QuickNotesUpdatedEvent(FilterActiveQuickNotes(safe)));
        }

        public QuickNoteDto UpsertQuickNote(QuickNoteDto note)
        {
            if (note == null) return null;
            long nowMs = _clock.UtcNowMs;
            QuickNoteDto incoming = note.Clone();
            if (string.IsNullOrWhiteSpace(incoming.id)) incoming.id = Guid.NewGuid().ToString("N");
            if (incoming.createdAtMs <= 0L) incoming.createdAtMs = nowMs;
            if (incoming.updatedAtMs <= 0L) incoming.updatedAtMs = nowMs;

            List<QuickNoteDto> sanitizedIncoming = CompanionBackupSerializer.SanitizeQuickNotes(new[] { incoming }, 1);
            if (sanitizedIncoming.Count == 0) return null;
            QuickNoteDto cleanNote = sanitizedIncoming[0];

            List<QuickNoteDto> merged;
            lock (_gate)
            {
                List<QuickNoteDto> existing = LoadQuickNotesInternal();
                merged = LanSyncMergeEngine.MergeQuickNotes(
                    existing,
                    new List<QuickNoteDto> { cleanNote },
                    CompanionBackupSerializer.MaxLocalQuickNotes);
                WriteEncryptedJsonAtomic(QuickNotesFileName, new QuickNoteStoreDto
                {
                    version = 1,
                    notes = merged
                });
            }

            _eventBus?.Publish(new QuickNotesUpdatedEvent(FilterActiveQuickNotes(merged)));
            return cleanNote.Clone();
        }

        public bool DeleteQuickNote(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            string cleanId = id.Trim();
            List<QuickNoteDto> notes;
            bool found = false;

            lock (_gate)
            {
                notes = LoadQuickNotesInternal();
                long nowMs = _clock.UtcNowMs;
                for (int i = 0; i < notes.Count; i++)
                {
                    if (string.Equals(notes[i].id, cleanId, StringComparison.Ordinal))
                    {
                        notes[i].deleted = true;
                        notes[i].pinned = false;
                        notes[i].updatedAtMs = Math.Max(nowMs, notes[i].updatedAtMs + 1L);
                        found = true;
                        break;
                    }
                }

                if (found)
                {
                    notes = CompanionBackupSerializer.SanitizeQuickNotes(notes, CompanionBackupSerializer.MaxLocalQuickNotes);
                    WriteEncryptedJsonAtomic(QuickNotesFileName, new QuickNoteStoreDto
                    {
                        version = 1,
                        notes = notes
                    });
                }
            }

            if (found)
            {
                _eventBus?.Publish(new QuickNotesUpdatedEvent(FilterActiveQuickNotes(notes)));
            }
            return found;
        }

        public CharacterRosterStoreDto LoadCharacterRosterStore()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(CharacterRosterFileName, out CharacterRosterStoreDto stored) && stored != null)
                {
                    CharacterRosterStoreDto sanitized = CompanionBackupSerializer.SanitizeCharacterRosterStore(stored);
                    EnsureSeededRosterDefaults(sanitized, _clock.UtcNowMs);
                    return sanitized;
                }

                CharacterRosterStoreDto seeded = CreateDefaultCharacterRosterStore(_clock.UtcNowMs);
                WriteEncryptedJsonAtomic(CharacterRosterFileName, seeded);
                return seeded.Clone();
            }
        }

        public void SaveCharacterRosterStore(CharacterRosterStoreDto store)
        {
            CharacterRosterStoreDto safe = CompanionBackupSerializer.SanitizeCharacterRosterStore(store);
            EnsureSeededRosterDefaults(safe, _clock.UtcNowMs);
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(CharacterRosterFileName, safe);
            }

            _eventBus?.Publish(new CharacterRosterUpdatedEvent(safe.activeCharacterId, safe.characters.Count));
        }

        public RagKnowledgeStoreDto LoadRagKnowledgeStore()
        {
            lock (_gate)
            {
                string legacyPath = Path.Combine(StorageDirectory, RagKnowledgeFileName);
                return _studyVault.LoadStoreLocked(
                    () => TryReadEncryptedJson(RagKnowledgeFileName, out RagKnowledgeStoreDto loaded) ? loaded : null,
                    legacyFilePathToRetire: legacyPath);
            }
        }

        public void SaveRagKnowledgeStore(RagKnowledgeStoreDto store)
        {
            RagKnowledgeStoreDto safe = CompanionBackupSerializer.SanitizeRagKnowledgeStore(store);
            lock (_gate)
            {
                _studyVault.SaveStoreLocked(safe);
                _ragStoreRevision++;
            }
        }

        public StudyConceptGraphDto LoadStudyConceptGraph()
        {
            lock (_gate)
            {
                return _studyVault.LoadConceptGraphLocked();
            }
        }

        public void SaveStudyConceptGraph(StudyConceptGraphDto graph)
        {
            lock (_gate)
            {
                _studyVault.SaveConceptGraphLocked(graph);
            }
        }

        public bool TryLoadDocumentVectorShard(
            string docId,
            out Dictionary<string, (float Scale, sbyte[] Quantized)> vectors,
            out int dim,
            out string backendLabel)
        {
            lock (_gate)
            {
                return _studyVault.TryLoadDocumentVectorShardLocked(docId, out vectors, out dim, out backendLabel);
            }
        }

        public void SaveDocumentVectorShard(
            string docId,
            int dim,
            string backendLabel,
            IReadOnlyDictionary<string, (float Scale, sbyte[] Quantized)> vectors)
        {
            lock (_gate)
            {
                _studyVault.SaveDocumentVectorShardLocked(docId, dim, backendLabel, vectors);
                _ragStoreRevision++;
            }
        }

        public void DeleteDocumentVaultArtifacts(string docId)
        {
            lock (_gate)
            {
                _studyVault.DeleteDocumentArtifactsLocked(docId);
            }
        }

        public long GetStudyVaultDiskUsageBytes()
        {
            lock (_gate)
            {
                return _studyVault.GetDiskUsageBytesLocked();
            }
        }

        public PairedLanPeerStoreDto LoadPairedLanPeers()
        {
            lock (_gate)
            {
                string path = Path.Combine(StorageDirectory, LanMeshPeersFileName);
                if (!File.Exists(path))
                {
                    _lanMeshPeersDecryptBlocked = false;
                    return new PairedLanPeerStoreDto
                    {
                        version = 1,
                        localPeerId = "desktop_" + Guid.NewGuid().ToString("N").Substring(0, 12)
                    };
                }

                try
                {
                    byte[] raw = File.ReadAllBytes(path);
                    byte[] plain = _crypto.Unprotect(raw);
                    string json = Encoding.UTF8.GetString(plain);
                    PairedLanPeerStoreDto loaded = JsonUtility.FromJson<PairedLanPeerStoreDto>(json);
                    if (loaded == null)
                    {
                        _lanMeshPeersDecryptBlocked = true;
                        return new PairedLanPeerStoreDto { version = 1, localPeerId = "desktop_locked" };
                    }
                    _lanMeshPeersDecryptBlocked = false;
                    return SanitizePairedLanPeerStore(loaded);
                }
                catch (Exception)
                {
                    // H6: Transient DPAPI/I/O wipe-guard — NEVER quarantine or overwrite existing paired peer trust keys!
                    _lanMeshPeersDecryptBlocked = true;
                    return new PairedLanPeerStoreDto { version = 1, localPeerId = "desktop_locked" };
                }
            }
        }

        public void SavePairedLanPeers(PairedLanPeerStoreDto store)
        {
            PairedLanPeerStoreDto safe = SanitizePairedLanPeerStore(store);
            lock (_gate)
            {
                string path = Path.Combine(StorageDirectory, LanMeshPeersFileName);
                if (_lanMeshPeersDecryptBlocked && File.Exists(path))
                {
                    throw new IOException("Refusing to overwrite encrypted lan_mesh_peers.dat while existing DPAPI file failed decryption.");
                }
                WriteEncryptedJsonAtomic(LanMeshPeersFileName, safe);
                _lanMeshPeersDecryptBlocked = false;
            }
        }

        private static PairedLanPeerStoreDto SanitizePairedLanPeerStore(PairedLanPeerStoreDto input)
        {
            var src = input ?? new PairedLanPeerStoreDto();
            string localId = (src.localPeerId ?? string.Empty).Trim();
            if (localId.Length == 0 || localId.Length > 64)
            {
                localId = "desktop_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            }

            var dedup = new Dictionary<string, PairedLanPeerRecordDto>(StringComparer.Ordinal);
            if (src.peers != null)
            {
                for (int i = 0; i < src.peers.Count; i++)
                {
                    PairedLanPeerRecordDto p = src.peers[i];
                    if (p == null) continue;
                    string pid = (p.peerId ?? string.Empty).Trim();
                    if (pid.Length == 0 || pid.Length > 64) continue;
                    string host = (p.lastKnownHost ?? string.Empty).Trim();
                    if (host.Length > 0 && !LanIpValidator.IsAllowedPrivateLanOrLoopback(host))
                    {
                        host = string.Empty;
                    }
                    string keyB64 = (p.longTermKeyB64 ?? string.Empty).Trim();
                    bool validKey = false;
                    if (keyB64.Length > 0 && keyB64.Length <= 80)
                    {
                        try
                        {
                            validKey = Convert.FromBase64String(keyB64).Length == LanSyncCrypto.MasterKeyBytes;
                        }
                        catch (FormatException)
                        {
                            validKey = false;
                        }
                    }
                    if (!validKey) continue;

                    string devName = (p.deviceName ?? "Companion Peer").Replace("\r", "").Replace("\n", "").Trim();
                    if (devName.Length == 0) devName = "Companion Peer";
                    if (devName.Length > 64) devName = devName.Substring(0, 64);

                    dedup[pid] = new PairedLanPeerRecordDto
                    {
                        peerId = pid,
                        deviceName = devName,
                        longTermKeyB64 = keyB64,
                        lastKnownHost = host,
                        lastKnownPort = Math.Clamp(p.lastKnownPort, 0, 65535),
                        lastSyncWatermarkUtcMs = Math.Max(0L, p.lastSyncWatermarkUtcMs),
                        binarySyncEnabled = p.binarySyncEnabled,
                        revoked = p.revoked,
                        pairedAtUtcMs = Math.Max(0L, p.pairedAtUtcMs),
                        lastSyncedAtUtcMs = Math.Max(0L, p.lastSyncedAtUtcMs)
                    };
                }
            }

            var peersList = new List<PairedLanPeerRecordDto>(dedup.Values);
            peersList.Sort((a, b) => b.pairedAtUtcMs.CompareTo(a.pairedAtUtcMs));
            if (peersList.Count > LanMeshCaps.MaxPairedPeers)
            {
                peersList.RemoveRange(LanMeshCaps.MaxPairedPeers, peersList.Count - LanMeshCaps.MaxPairedPeers);
            }

            return new PairedLanPeerStoreDto
            {
                version = 1,
                localPeerId = localId,
                autoMeshEnabled = src.autoMeshEnabled,
                preferredPort = Math.Clamp(src.preferredPort, 0, 65535),
                peers = peersList,
                localCrdtMeta = CompanionBackupSerializer.SanitizeCrdtSyncMeta(src.localCrdtMeta) ?? CrdtSyncMetaDto.CreateDefault()
            };
        }

        public WatchAlongSettingsDto LoadWatchAlongSettings()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(WatchAlongSettingsFileName, out WatchAlongSettingsDto loaded) && loaded != null)
                {
                    WatchAlongSettingsDto safe = CompanionBackupSerializer.SanitizeWatchAlongSettings(loaded);
                    safe.enabled = false; // Strictly opt-in on every boot
                    return safe;
                }

                return new WatchAlongSettingsDto { enabled = false };
            }
        }

        public void SaveWatchAlongSettings(WatchAlongSettingsDto settings)
        {
            WatchAlongSettingsDto safe = CompanionBackupSerializer.SanitizeWatchAlongSettings(settings);
            safe.enabled = false; // Never auto-arm Watch-Along across restarts
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(WatchAlongSettingsFileName, safe);
            }
        }

        public LanternGuardrailsState LoadLanternGuardrailsState()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(LanternGuardrailsFileName, out LanternGuardrailsState loaded) && loaded != null)
                {
                    loaded.Sanitize();
                    return loaded;
                }

                var fresh = new LanternGuardrailsState();
                fresh.Sanitize();
                return fresh;
            }
        }

        public void SaveLanternGuardrailsState(LanternGuardrailsState state)
        {
            LanternGuardrailsState safe = state != null ? state.Clone() : new LanternGuardrailsState();
            safe.Sanitize();
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(LanternGuardrailsFileName, safe);
            }
        }

        public GentleSensePreferences LoadGentleSensePreferences()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(GentleSenseFileName, out GentleSensePreferences loaded) && loaded != null)
                {
                    loaded.Sanitize();
                    return loaded;
                }

                var fresh = new GentleSensePreferences();
                fresh.Sanitize();
                return fresh;
            }
        }

        public void SaveGentleSensePreferences(GentleSensePreferences preferences)
        {
            GentleSensePreferences safe = preferences != null ? preferences.Clone() : new GentleSensePreferences();
            safe.Sanitize();
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(GentleSenseFileName, safe);
            }
        }

        public FlowGuardianPreferences LoadFlowGuardianPreferences()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(FlowGuardianFileName, out FlowGuardianPreferences loaded) && loaded != null)
                {
                    loaded.Sanitize();
                    return loaded;
                }

                var fresh = new FlowGuardianPreferences();
                fresh.Sanitize();
                return fresh;
            }
        }

        public void SaveFlowGuardianPreferences(FlowGuardianPreferences preferences)
        {
            FlowGuardianPreferences safe = preferences != null ? preferences.Clone() : new FlowGuardianPreferences();
            safe.Sanitize();
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(FlowGuardianFileName, safe);
            }
        }

        public SleepSanctuaryPreferences LoadSleepSanctuaryPreferences()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(SleepSanctuaryFileName, out SleepSanctuaryPreferences loaded) && loaded != null)
                {
                    loaded.Sanitize();
                    return loaded;
                }

                var fresh = new SleepSanctuaryPreferences();
                fresh.Sanitize();
                return fresh;
            }
        }

        public void SaveSleepSanctuaryPreferences(SleepSanctuaryPreferences preferences)
        {
            SleepSanctuaryPreferences safe = preferences != null ? preferences.Clone() : new SleepSanctuaryPreferences();
            safe.Sanitize();
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(SleepSanctuaryFileName, safe);
            }
        }

        public SingingV2Preferences LoadSingingV2Preferences()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(SingingV2PrefsFileName, out SingingV2Preferences loaded) && loaded != null)
                {
                    loaded.Sanitize();
                    return loaded;
                }

                var fresh = new SingingV2Preferences();
                fresh.Sanitize();
                return fresh;
            }
        }

        public void SaveSingingV2Preferences(SingingV2Preferences preferences)
        {
            SingingV2Preferences safe = preferences != null ? preferences.Clone() : new SingingV2Preferences();
            safe.Sanitize();
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(SingingV2PrefsFileName, safe);
            }
        }

        public RealityLockPreferences LoadRealityLockPreferences()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(RealityLockPrefsFileName, out RealityLockPreferences loaded) && loaded != null)
                {
                    loaded.Sanitize();
                    return loaded;
                }

                var fresh = new RealityLockPreferences();
                fresh.Sanitize();
                return fresh;
            }
        }

        public void SaveRealityLockPreferences(RealityLockPreferences preferences)
        {
            RealityLockPreferences safe = preferences != null ? preferences.Clone() : new RealityLockPreferences();
            safe.Sanitize();
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(RealityLockPrefsFileName, safe);
            }
        }

        public BilingualTheaterStateDto LoadBilingualTheaterState()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(BilingualTheaterStateFileName, out BilingualTheaterStateDto loaded) && loaded != null)
                {
                    loaded.Sanitize();
                    return loaded;
                }

                var fresh = new BilingualTheaterStateDto();
                fresh.Sanitize();
                return fresh;
            }
        }

        public void SaveBilingualTheaterState(BilingualTheaterStateDto state)
        {
            BilingualTheaterStateDto safe = state != null ? state.Clone() : new BilingualTheaterStateDto();
            safe.Sanitize();
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(BilingualTheaterStateFileName, safe);
            }
        }

        public static bool IsValidPhotoDiaryEntryId(string entryId)
        {
            return !string.IsNullOrEmpty(entryId) && ValidPhotoEntryIdRegex.IsMatch(entryId);
        }

        public bool TryResolvePhotoDiaryBlobPath(string entryId, bool thumbnail, out string fullPath)
        {
            fullPath = string.Empty;
            if (!IsValidPhotoDiaryEntryId(entryId))
            {
                return false;
            }

            string diaryDir = Path.GetFullPath(Path.Combine(StorageDirectory, PhotoDiaryDirectoryName));
            string fileName = thumbnail ? $"{entryId}_thumb.enc" : $"{entryId}.enc";
            string candidate = Path.GetFullPath(Path.Combine(diaryDir, fileName));
            string dirPrefix = diaryDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            fullPath = candidate;
            return true;
        }

        public IReadOnlyList<PhotoDiaryEntrySummaryDto> LoadPhotoDiaryEntries()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(PhotoDiaryFileName, out PhotoDiaryStoreDto store) && store != null)
                {
                    return CompanionBackupSerializer.SanitizePhotoDiaryEntries(store.entries);
                }

                return new List<PhotoDiaryEntrySummaryDto>();
            }
        }

        public void SavePhotoDiaryEntries(IEnumerable<PhotoDiaryEntrySummaryDto> entries)
        {
            var store = new PhotoDiaryStoreDto
            {
                version = 1,
                entries = CompanionBackupSerializer.SanitizePhotoDiaryEntries(entries)
            };

            lock (_gate)
            {
                WriteEncryptedJsonAtomic(PhotoDiaryFileName, store);
            }
        }

        public async Task<bool> SavePhotoDiaryBlobsAsync(
            string entryId,
            byte[] fullImageBytes,
            byte[] thumbnailBytes,
            CancellationToken ct = default)
        {
            if (ct.IsCancellationRequested) return false;
            if (!TryResolvePhotoDiaryBlobPath(entryId, thumbnail: false, out string fullPath) ||
                !TryResolvePhotoDiaryBlobPath(entryId, thumbnail: true, out string thumbPath))
            {
                return false;
            }
            if ((fullImageBytes == null || fullImageBytes.Length == 0) &&
                (thumbnailBytes == null || thumbnailBytes.Length == 0))
            {
                return false;
            }

            byte[] fullCopy = fullImageBytes != null ? (byte[])fullImageBytes.Clone() : null;
            byte[] thumbCopy = thumbnailBytes != null ? (byte[])thumbnailBytes.Clone() : null;

            return await Task.Run(() =>
            {
                if (ct.IsCancellationRequested) return false;

                byte[] encryptedFull = fullCopy != null && fullCopy.Length > 0 ? _crypto.Protect(fullCopy) : null;
                byte[] encryptedThumb = thumbCopy != null && thumbCopy.Length > 0 ? _crypto.Protect(thumbCopy) : null;

                if (ct.IsCancellationRequested) return false;

                lock (_photoBlobGate)
                {
                    string diaryDir = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(diaryDir)) Directory.CreateDirectory(diaryDir);
                    if (encryptedFull != null) WriteBytesAtomic(fullPath, encryptedFull);
                    if (encryptedThumb != null) WriteBytesAtomic(thumbPath, encryptedThumb);
                }
                return true;
            }, ct).ConfigureAwait(false);
        }

        public async Task<byte[]> LoadPhotoDiaryImageBytesAsync(
            string entryId,
            bool thumbnail = false,
            CancellationToken ct = default)
        {
            if (ct.IsCancellationRequested) return Array.Empty<byte>();
            if (!TryResolvePhotoDiaryBlobPath(entryId, thumbnail, out string path))
            {
                return Array.Empty<byte>();
            }

            return await Task.Run(() =>
            {
                if (ct.IsCancellationRequested) return Array.Empty<byte>();
                byte[] encrypted;
                lock (_photoBlobGate)
                {
                    if (!File.Exists(path)) return Array.Empty<byte>();
                    encrypted = File.ReadAllBytes(path);
                }

                try
                {
                    return _crypto.Unprotect(encrypted);
                }
                catch (Exception ex)
                {
                    lock (_photoBlobGate)
                    {
                        QuarantineCorruptFile(path, ex.Message);
                    }
                    return Array.Empty<byte>();
                }
            }, ct).ConfigureAwait(false);
        }

        public void DeletePhotoDiaryBlobs(string entryId)
        {
            if (!TryResolvePhotoDiaryBlobPath(entryId, thumbnail: false, out string fullPath) ||
                !TryResolvePhotoDiaryBlobPath(entryId, thumbnail: true, out string thumbPath))
            {
                return;
            }

            lock (_photoBlobGate)
            {
                if (File.Exists(fullPath)) SafeExecution.TryBestEffort(() => File.Delete(fullPath));
                if (File.Exists(thumbPath)) SafeExecution.TryBestEffort(() => File.Delete(thumbPath));
            }
        }

        public ModPackStoreDto LoadModPackStore()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(ModPacksFileName, out ModPackStoreDto store) && store != null)
                {
                    return new ModPackStoreDto
                    {
                        version = Math.Max(1, store.version),
                        packs = CompanionBackupSerializer.SanitizeModPacks(store.packs)
                    };
                }

                return new ModPackStoreDto();
            }
        }

        public void SaveModPackStore(ModPackStoreDto store)
        {
            var safe = new ModPackStoreDto
            {
                version = store != null ? Math.Max(1, store.version) : 1,
                packs = CompanionBackupSerializer.SanitizeModPacks(store?.packs)
            };

            lock (_gate)
            {
                WriteEncryptedJsonAtomic(ModPacksFileName, safe);
            }
        }

        public CompanionBondStateDto LoadCompanionBondState()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(CompanionBondStateFileName, out CompanionBondStateDto loaded) && loaded != null)
                {
                    return CompanionBackupSerializer.SanitizeCompanionBondState(loaded);
                }

                return CompanionBondStateDto.CreateDefault();
            }
        }

        public void SaveCompanionBondState(CompanionBondStateDto state)
        {
            CompanionBondStateDto safe = CompanionBackupSerializer.SanitizeCompanionBondState(state);
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(CompanionBondStateFileName, safe);
            }
        }

        public PhotoWallStateDto LoadPhotoWallState()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(PhotoWallStateFileName, out PhotoWallStateDto loaded) && loaded != null)
                {
                    return CompanionBackupSerializer.SanitizePhotoWallState(loaded);
                }

                return PhotoWallStateDto.CreateDefault();
            }
        }

        public void SavePhotoWallState(PhotoWallStateDto state)
        {
            PhotoWallStateDto safe = CompanionBackupSerializer.SanitizePhotoWallState(state);
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(PhotoWallStateFileName, safe);
            }
        }

        public WardrobeStudioStateDto LoadWardrobeStudioState()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(WardrobeStudioStateFileName, out WardrobeStudioStateDto loaded) && loaded != null)
                {
                    return CompanionBackupSerializer.SanitizeWardrobeStudioState(loaded);
                }

                return WardrobeStudioStateDto.CreateDefault();
            }
        }

        public void SaveWardrobeStudioState(WardrobeStudioStateDto state)
        {
            WardrobeStudioStateDto safe = CompanionBackupSerializer.SanitizeWardrobeStudioState(state);
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(WardrobeStudioStateFileName, safe);
            }
        }

        public SocraticDebateStateDto LoadSocraticDebateState()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(SocraticDebateStateFileName, out SocraticDebateStateDto loaded) && loaded != null)
                {
                    return CompanionBackupSerializer.SanitizeSocraticDebateState(loaded);
                }

                return SocraticDebateStateDto.CreateDefault();
            }
        }

        public void SaveSocraticDebateState(SocraticDebateStateDto state)
        {
            SocraticDebateStateDto safe = CompanionBackupSerializer.SanitizeSocraticDebateState(state);
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(SocraticDebateStateFileName, safe);
            }
        }

        public ScrapbookStateDto LoadScrapbookState()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(ScrapbookStateFileName, out ScrapbookStateDto loaded) && loaded != null)
                {
                    return CompanionBackupSerializer.SanitizeScrapbookState(loaded);
                }

                return ScrapbookStateDto.CreateDefault();
            }
        }

        public void SaveScrapbookState(ScrapbookStateDto state)
        {
            ScrapbookStateDto safe = CompanionBackupSerializer.SanitizeScrapbookState(state);
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(ScrapbookStateFileName, safe);
            }
        }

        public ChoreographyCoachStateDto LoadChoreographyCoachState()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(ChoreographyCoachStateFileName, out ChoreographyCoachStateDto loaded) && loaded != null)
                {
                    return CompanionBackupSerializer.SanitizeChoreographyCoachState(loaded);
                }
                return ChoreographyCoachStateDto.CreateDefault();
            }
        }

        public void SaveChoreographyCoachState(ChoreographyCoachStateDto state)
        {
            ChoreographyCoachStateDto safe = CompanionBackupSerializer.SanitizeChoreographyCoachState(state);
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(ChoreographyCoachStateFileName, safe);
            }
        }

        private static CharacterRosterStoreDto CreateDefaultCharacterRosterStore(long nowMs)
        {
            var store = new CharacterRosterStoreDto { version = 1, activeCharacterId = "miyuki_primary" };
            EnsureSeededRosterDefaults(store, nowMs);
            return store;
        }

        private static void EnsureSeededRosterDefaults(CharacterRosterStoreDto store, long nowMs)
        {
            if (store.characters == null) store.characters = new List<CharacterRosterEntryDto>();
            if (store.characters.Count == 0)
            {
                store.characters.Add(new CharacterRosterEntryDto
                {
                    characterId = "miyuki_primary",
                    displayName = "Shiba Miyuki",
                    personaPrompt = "Warm, thoughtful anime study-desk companion Shiba Miyuki.",
                    renderStyleMode = "AnimeToon",
                    voiceLanguage = "en",
                    voicePresetId = "miyuki_graceful",
                    accentColorHex = "#60A5FA",
                    outfitId = "HonorUniform",
                    heightScale = 1.0f,
                    isDefault = true,
                    updatedAtMs = nowMs
                });
                store.characters.Add(new CharacterRosterEntryDto
                {
                    characterId = "aria_co",
                    displayName = "Aria",
                    personaPrompt = "Lively, perceptive co-companion Aria who chimes in playfully beside Miyuki.",
                    renderStyleMode = "SemiRealisticPBR",
                    voiceLanguage = "en",
                    voicePresetId = "aria_natural",
                    accentColorHex = "#F472B6",
                    outfitId = "CrystalIdol",
                    heightScale = 0.98f,
                    isDefault = false,
                    updatedAtMs = nowMs
                });
            }
            if (string.IsNullOrWhiteSpace(store.activeCharacterId)) store.activeCharacterId = store.characters[0].characterId;
            if (store.groupConfig == null) store.groupConfig = new GroupDanceConfigDto();
            if (store.groupConfig.rosterMemberIds == null || store.groupConfig.rosterMemberIds.Count == 0)
            {
                store.groupConfig.rosterMemberIds = new List<string>();
                for (int i = 0; i < store.characters.Count && i < 5; i++) store.groupConfig.rosterMemberIds.Add(store.characters[i].characterId);
            }
        }

        public CompanionBackupBundleDto ExportBackupBundle()
        {
            lock (_gate)
            {
                TasksAndRemindersStateDto tasks = LoadTasksAndReminders();
                RagKnowledgeStoreDto ragStore = LoadRagKnowledgeStore();
                var localRagSummaries = new List<RagDocumentSummaryDto>(ragStore.documents.Count);
                for (int i = 0; i < ragStore.documents.Count; i++)
                {
                    if (ragStore.documents[i] != null)
                    {
                        localRagSummaries.Add(ragStore.documents[i].ToSummary());
                    }
                }
                List<RagDocumentSummaryDto> ragSummaries = LanSyncMergeEngine.MergeRagDocuments(
                    localRagSummaries,
                    ragStore.syncedRemoteSummaries);

                var syncReminders = new List<CompanionReminderDto>(tasks.reminders);
                syncReminders.Sort((a, b) =>
                {
                    int updCmp = b.updatedAtMs.CompareTo(a.updatedAtMs);
                    if (updCmp != 0) return updCmp;
                    int dueCmp = b.dueAtMs.CompareTo(a.dueAtMs);
                    return dueCmp != 0 ? dueCmp : string.CompareOrdinal(a.id, b.id);
                });
                var syncQuickNotesRaw = new List<QuickNoteDto>(LoadQuickNotesInternal());
                syncQuickNotesRaw.Sort((a, b) =>
                {
                    int updCmp = b.updatedAtMs.CompareTo(a.updatedAtMs);
                    if (updCmp != 0) return updCmp;
                    int pinCmp = b.pinned.CompareTo(a.pinned);
                    return pinCmp != 0 ? pinCmp : string.CompareOrdinal(a.id, b.id);
                });
                if (syncQuickNotesRaw.Count > CompanionBackupSerializer.MaxQuickNotes)
                {
                    syncQuickNotesRaw.RemoveRange(CompanionBackupSerializer.MaxQuickNotes, syncQuickNotesRaw.Count - CompanionBackupSerializer.MaxQuickNotes);
                }
                List<QuickNoteDto> syncQuickNotes = CompanionBackupSerializer.SanitizeQuickNotes(
                    syncQuickNotesRaw,
                    CompanionBackupSerializer.MaxQuickNotes);

                var exportFsrs = new List<FsrsCardStateDto>(ragStore.fsrsCards);
                if (exportFsrs.Count > StudyVaultCaps.MaxSyncedFsrsCards)
                {
                    exportFsrs.Sort((a, b) =>
                    {
                        int tCmp = b.updatedAtUtcMs.CompareTo(a.updatedAtUtcMs);
                        return tCmp != 0 ? tCmp : string.CompareOrdinal(a.cardKey, b.cardKey);
                    });
                    exportFsrs.RemoveRange(StudyVaultCaps.MaxSyncedFsrsCards, exportFsrs.Count - StudyVaultCaps.MaxSyncedFsrsCards);
                }

                // Ensure any coalesced pending writes are durably persisted before exporting a backup snapshot.
                FlushPendingWritesLocked(forceAll: true);

                return CompanionBackupSerializer.SanitizeBundle(new CompanionBackupBundleDto
                {
                    schemaVersion = CompanionBackupBundleDto.CurrentSchemaVersion,
                    exportedAtMs = _clock.UtcNowMs,
                    settings = LoadCompanionSettings(),
                    desktopSettings = LoadDesktopSettings(),
                    pinnedMemories = new List<string>(LoadPinnedMemories()),
                    memoryBlocks = new List<MemoryBlockDto>(LoadMemoryBlocks()),
                    chatHistory = new List<ChatMessageDto>(LoadChatHistory()),
                    todos = tasks.todos,
                    reminders = syncReminders,
                    quickNotes = syncQuickNotes,
                    storyArcs = new List<StoryArcProgressDto>(LoadStoryArcProgress()),
                    characterRoster = LoadCharacterRosterStore(),
                    ragDocuments = ragSummaries,
                    photoDiaryEntries = new List<PhotoDiaryEntrySummaryDto>(LoadPhotoDiaryEntries()),
                    creatorPacks = new List<ModPackSummaryDto>(LoadModPackStore().packs),
                    companionBondState = LoadCompanionBondState(),
                    fsrsCards = exportFsrs,
                    photoWallState = LoadPhotoWallState(),
                    wardrobeStudioState = LoadWardrobeStudioState(),
                    socraticDebateState = LoadSocraticDebateState(),
                    scrapbookState = LoadScrapbookState(),
                    choreographyCoachState = LoadChoreographyCoachState()
                });
            }
        }

        public void ApplyBackupBundle(CompanionBackupBundleDto bundle)
        {
            ApplyBackupBundle(bundle, publishEvents: true, resetMcpReadOnlyGrants: true);
        }

        public void ApplyBackupBundle(CompanionBackupBundleDto bundle, bool publishEvents)
        {
            ApplyBackupBundle(bundle, publishEvents, resetMcpReadOnlyGrants: true);
        }

        public void ApplyBackupBundle(CompanionBackupBundleDto bundle, bool publishEvents, bool resetMcpReadOnlyGrants)
        {
            CompanionBackupBundleDto safe = CompanionBackupSerializer.SanitizeBundle(bundle);
            TasksAndRemindersStateDto mergedTasks;
            List<QuickNoteDto> mergedNotes;
            RagKnowledgeStoreDto updatedRagStore = null;
            PhotoWallStateDto mergedPhotoWall = null;
            WardrobeStudioStateDto mergedWardrobeStudio = null;
            SocraticDebateStateDto mergedSocraticDebate = null;
            ScrapbookStateDto mergedScrapbook = null;
            ChoreographyCoachStateDto mergedChoreographyCoach = null;
            bool ragStoreUpdated = false;

            lock (_gate)
            {
                // Phase 1: Read existing stores and compute ALL target DTOs in memory before writing any file.
                bool hasPrevDesktop = TryReadEncryptedJson(DesktopSettingsFileName, out DesktopSettingsDto prevDesktop) && prevDesktop != null;
                DesktopSettingsDto safePrevDesktop = hasPrevDesktop ? CompanionBackupSerializer.SanitizeDesktopSettings(prevDesktop) : null;
                if (safe.desktopSettings == null) safe.desktopSettings = new DesktopSettingsDto();

                // F-05: Never allow imported backup bundles to overwrite host-local MCP root paths or autostart/startup flags.
                if (hasPrevDesktop)
                {
                    safe.desktopSettings.mcpCalendarIcsPath = safePrevDesktop.mcpCalendarIcsPath;
                    safe.desktopSettings.mcpGitRepoPath = safePrevDesktop.mcpGitRepoPath;
                    safe.desktopSettings.mcpStudyNotesDir = safePrevDesktop.mcpStudyNotesDir;
                    safe.desktopSettings.dailyBriefingEnabled = safePrevDesktop.dailyBriefingEnabled;
                    safe.desktopSettings.launchOnStartup = safePrevDesktop.launchOnStartup;
                    safe.desktopSettings.autoStartLmStudio = safePrevDesktop.autoStartLmStudio;
                    safe.desktopSettings.autoManageVoiceEngines = safePrevDesktop.autoManageVoiceEngines;
                }
                else if (resetMcpReadOnlyGrants)
                {
                    safe.desktopSettings.mcpCalendarIcsPath = string.Empty;
                    safe.desktopSettings.mcpGitRepoPath = string.Empty;
                    safe.desktopSettings.mcpStudyNotesDir = string.Empty;
                    safe.desktopSettings.dailyBriefingEnabled = false;
                    safe.desktopSettings.launchOnStartup = false;
                    safe.desktopSettings.autoStartLmStudio = false;
                    safe.desktopSettings.autoManageVoiceEngines = false;
                }

                // F-05B: On untrusted JSON backup imports (resetMcpReadOnlyGrants == true), also preserve
                // non-MCP host-local filesystem paths (activeModelSource, deskWallArtCustomPath,
                // activeWardrobeSlotId, and per-character roster vrmPath).
                if (resetMcpReadOnlyGrants)
                {
                    bool hasPrevSettings = TryReadEncryptedJson(CompanionSettingsFileName, out CompanionSettingsDto prevSettings) && prevSettings != null;
                    string preservedModelSource = hasPrevSettings && !string.IsNullOrWhiteSpace(prevSettings.activeModelSource)
                        ? CompanionBackupSerializer.SanitizeCompanionSettings(prevSettings).activeModelSource
                        : "shiba_miyuki.vrm";
                    if (safe.settings == null) safe.settings = new CompanionSettingsDto();
                    safe.settings.activeModelSource = preservedModelSource;

                    safe.desktopSettings.deskWallArtCustomPath = hasPrevDesktop
                        ? (safePrevDesktop.deskWallArtCustomPath ?? string.Empty)
                        : string.Empty;
                    safe.desktopSettings.activeWardrobeSlotId = hasPrevDesktop
                        ? (safePrevDesktop.activeWardrobeSlotId ?? string.Empty)
                        : string.Empty;

                    if (safe.characterRoster?.characters != null)
                    {
                        var localVrmByCharId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        if (TryReadEncryptedJson(CharacterRosterFileName, out CharacterRosterStoreDto prevRoster) &&
                            prevRoster?.characters != null)
                        {
                            CharacterRosterStoreDto safePrevRoster = CompanionBackupSerializer.SanitizeCharacterRosterStore(prevRoster);
                            for (int i = 0; i < safePrevRoster.characters.Count; i++)
                            {
                                CharacterRosterEntryDto entry = safePrevRoster.characters[i];
                                if (entry != null && !string.IsNullOrWhiteSpace(entry.characterId))
                                {
                                    localVrmByCharId[entry.characterId.Trim()] = entry.vrmPath ?? string.Empty;
                                }
                            }
                        }

                        for (int i = 0; i < safe.characterRoster.characters.Count; i++)
                        {
                            CharacterRosterEntryDto incomingEntry = safe.characterRoster.characters[i];
                            if (incomingEntry == null) continue;
                            string cid = (incomingEntry.characterId ?? string.Empty).Trim();
                            incomingEntry.vrmPath = !string.IsNullOrEmpty(cid) && localVrmByCharId.TryGetValue(cid, out string existingVrm)
                                ? existingVrm
                                : string.Empty;
                        }
                    }
                }

                // F-05: Reset AllowReadOnly MCP grants to AskBeforeRun when importing untrusted JSON backups.
                McpBridgeStoreDto downgradedMcpStore = null;
                if (resetMcpReadOnlyGrants &&
                    TryReadEncryptedJson(McpBridgeFileName, out McpBridgeStoreDto existingMcp) &&
                    existingMcp != null)
                {
                    McpBridgeStoreDto cleanMcp = CompanionBackupSerializer.SanitizeMcpStore(existingMcp);
                    bool changedMcp = false;
                    for (int i = 0; i < cleanMcp.permissions.Count; i++)
                    {
                        if (string.Equals(cleanMcp.permissions[i].decision, "AllowReadOnly", StringComparison.OrdinalIgnoreCase))
                        {
                            cleanMcp.permissions[i].decision = "AskBeforeRun";
                            cleanMcp.permissions[i].updatedAtMs = _clock.UtcNowMs;
                            changedMcp = true;
                        }
                    }
                    if (changedMcp)
                    {
                        downgradedMcpStore = cleanMcp;
                    }
                }

                // Compute cold chat archive spills in memory
                List<(string TargetPath, ChatHistoryStoreDto Payload)> chatArchiveShards = null;
                if (TryReadEncryptedJson(ChatHistoryFileName, out ChatHistoryStoreDto existingChat) &&
                    existingChat?.messages != null &&
                    existingChat.messages.Count > 0)
                {
                    var incomingIds = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < safe.chatHistory.Count; i++)
                    {
                        if (!string.IsNullOrWhiteSpace(safe.chatHistory[i]?.id))
                        {
                            incomingIds.Add(safe.chatHistory[i].id);
                        }
                    }

                    var evicted = new List<ChatMessageDto>();
                    for (int i = 0; i < existingChat.messages.Count; i++)
                    {
                        ChatMessageDto m = existingChat.messages[i];
                        if (m != null && !string.IsNullOrWhiteSpace(m.id) && !incomingIds.Contains(m.id))
                        {
                            evicted.Add(m);
                        }
                    }
                    if (evicted.Count > 0)
                    {
                        chatArchiveShards = PrepareChatArchiveShardsInternal(evicted);
                    }
                }

                // Compute merged cold focus archive buckets in memory
                var focusBucketsToArchive = new List<DailyFocusBucketDto>();
                if (hasPrevDesktop && prevDesktop.dailyFocusHistory != null && prevDesktop.dailyFocusHistory.Count > 0)
                {
                    focusBucketsToArchive.AddRange(prevDesktop.dailyFocusHistory);
                }
                if (bundle?.desktopSettings?.dailyFocusHistory != null && bundle.desktopSettings.dailyFocusHistory.Count > 0)
                {
                    focusBucketsToArchive.AddRange(bundle.desktopSettings.dailyFocusHistory);
                }
                else if (safe.desktopSettings?.dailyFocusHistory != null && safe.desktopSettings.dailyFocusHistory.Count > 0)
                {
                    focusBucketsToArchive.AddRange(safe.desktopSettings.dailyFocusHistory);
                }
                DailyFocusArchiveStoreDto mergedFocusArchive = focusBucketsToArchive.Count > 0
                    ? PrepareMergedFocusArchiveInternal(focusBucketsToArchive)
                    : null;

                // Non-destructively merge reminders (up to 2,000 local) & quick notes (up to 5,000 local) with LWW + tombstones
                TasksAndRemindersStateDto existingTasks = TryReadEncryptedJson(TasksAndRemindersFileName, out TasksAndRemindersStateDto loadedTasks) && loadedTasks != null
                    ? CompanionBackupSerializer.SanitizeTasksAndReminders(loadedTasks, CompanionBackupSerializer.MaxLocalReminders)
                    : new TasksAndRemindersStateDto();
                mergedTasks = new TasksAndRemindersStateDto
                {
                    todos = safe.todos,
                    reminders = LanSyncMergeEngine.MergeReminders(
                        existingTasks.reminders,
                        safe.reminders,
                        CompanionBackupSerializer.MaxLocalReminders)
                };

                List<QuickNoteDto> existingNotes = LoadQuickNotesInternal();
                mergedNotes = LanSyncMergeEngine.MergeQuickNotes(
                    existingNotes,
                    safe.quickNotes,
                    CompanionBackupSerializer.MaxLocalQuickNotes);

                // F-09: Non-destructively merge StoryArcProgress across backups & LAN sync
                List<StoryArcProgressDto> existingArcs = TryReadEncryptedJson(StoryArcsFileName, out StoryArcStoreDto loadedArcs) && loadedArcs != null
                    ? CompanionBackupSerializer.SanitizeStoryArcProgress(loadedArcs.arcs)
                    : new List<StoryArcProgressDto>();
                List<StoryArcProgressDto> mergedStoryArcs = LanSyncMergeEngine.MergeStoryArcs(existingArcs, safe.storyArcs);

                if (safe.characterRoster != null)
                {
                    EnsureSeededRosterDefaults(safe.characterRoster, _clock.UtcNowMs);
                }

                // Resolve PhotoWall + Scrapbook redactions + DesktopSettings desk slots ONCE before staging (no double writes!)
                PhotoWallStateDto existingPhotoWall = TryReadEncryptedJson(PhotoWallStateFileName, out PhotoWallStateDto loadedPhotoWall) && loadedPhotoWall != null
                    ? CompanionBackupSerializer.SanitizePhotoWallState(loadedPhotoWall)
                    : null;
                bool writePhotoWall = false;
                if (safe.photoWallState != null)
                {
                    mergedPhotoWall = LanSyncMergeEngine.MergePhotoWallStates(
                        existingPhotoWall ?? PhotoWallStateDto.CreateDefault(),
                        safe.photoWallState);
                    writePhotoWall = true;
                }

                if (safe.wardrobeStudioState != null)
                {
                    WardrobeStudioStateDto existingWardrobe = TryReadEncryptedJson(WardrobeStudioStateFileName, out WardrobeStudioStateDto loadedWardrobe) && loadedWardrobe != null
                        ? CompanionBackupSerializer.SanitizeWardrobeStudioState(loadedWardrobe)
                        : WardrobeStudioStateDto.CreateDefault();
                    mergedWardrobeStudio = LanSyncMergeEngine.MergeWardrobeStudioStates(existingWardrobe, safe.wardrobeStudioState);
                }

                if (safe.socraticDebateState != null)
                {
                    SocraticDebateStateDto existingDebate = TryReadEncryptedJson(SocraticDebateStateFileName, out SocraticDebateStateDto loadedDebate) && loadedDebate != null
                        ? CompanionBackupSerializer.SanitizeSocraticDebateState(loadedDebate)
                        : SocraticDebateStateDto.CreateDefault();
                    mergedSocraticDebate = LanSyncMergeEngine.MergeSocraticDebateStates(existingDebate, safe.socraticDebateState);
                }

                if (safe.scrapbookState != null)
                {
                    ScrapbookStateDto existingScrapbook = TryReadEncryptedJson(ScrapbookStateFileName, out ScrapbookStateDto loadedScrapbook) && loadedScrapbook != null
                        ? CompanionBackupSerializer.SanitizeScrapbookState(loadedScrapbook)
                        : ScrapbookStateDto.CreateDefault();
                    mergedScrapbook = LanSyncMergeEngine.MergeScrapbookStates(existingScrapbook, safe.scrapbookState);

                    PhotoWallStateDto wallToReconcile = mergedPhotoWall ?? existingPhotoWall;
                    bool redactionsChanged = LanSyncMergeEngine.ReconcileScrapbookRedactions(
                        mergedScrapbook,
                        wallToReconcile,
                        safe.memoryBlocks,
                        existingScrapbook,
                        safe.scrapbookState);
                    if (redactionsChanged && wallToReconcile != null)
                    {
                        mergedPhotoWall = wallToReconcile;
                        writePhotoWall = true;
                    }
                }

                if (safe.choreographyCoachState != null)
                {
                    ChoreographyCoachStateDto existingCoach = TryReadEncryptedJson(ChoreographyCoachStateFileName, out ChoreographyCoachStateDto loadedCoach) && loadedCoach != null
                        ? CompanionBackupSerializer.SanitizeChoreographyCoachState(loadedCoach)
                        : ChoreographyCoachStateDto.CreateDefault();
                    mergedChoreographyCoach = LanSyncMergeEngine.MergeChoreographyCoachStates(existingCoach, safe.choreographyCoachState);
                }

                if (mergedPhotoWall != null && mergedPhotoWall.updatedAtUtcMs > 0 && safe.desktopSettings != null)
                {
                    safe.desktopSettings.deskKeepsakeSlot = mergedPhotoWall.activeKeepsakeSlot;
                    safe.desktopSettings.deskTeacupStyle = mergedPhotoWall.activeTeacupStyle;
                    if (!string.IsNullOrWhiteSpace(mergedPhotoWall.framedPhotoEntryId))
                    {
                        safe.desktopSettings.deskWallArtPreset = JoyfulPascal.Miyuki.Core.DeskSlotHelper.ToWallArtPresetId(JoyfulPascal.Miyuki.Core.DeskWallArtPreset.PhotoDiaryMemory);
                        safe.desktopSettings.deskWallArtCustomPath = string.Empty;
                    }
                    else if (JoyfulPascal.Miyuki.Core.DeskSlotHelper.ParseWallArtPreset(safe.desktopSettings.deskWallArtPreset) == JoyfulPascal.Miyuki.Core.DeskWallArtPreset.PhotoDiaryMemory)
                    {
                        safe.desktopSettings.deskWallArtPreset = JoyfulPascal.Miyuki.Core.DeskSlotHelper.ToWallArtPresetId(JoyfulPascal.Miyuki.Core.DeskWallArtPreset.AcademyCrestArt);
                    }
                }

                // Non-destructively merge remote RAG summaries & FSRS review schedules while preserving all local chunks
                RagKnowledgeStoreDto existingRag = _studyVault.LoadStoreReadOnlyLocked(() =>
                    TryReadEncryptedJson(RagKnowledgeFileName, out RagKnowledgeStoreDto loadedRag) ? loadedRag : null);
                var localRagIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var localRagHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < existingRag.documents.Count; i++)
                {
                    RagDocumentRecordDto d = existingRag.documents[i];
                    if (d == null) continue;
                    if (!string.IsNullOrWhiteSpace(d.docId)) localRagIds.Add(d.docId.Trim());
                    if (!string.IsNullOrWhiteSpace(d.contentHash)) localRagHashes.Add(d.contentHash.Trim());
                }
                var remoteOnlyRagSummaries = new List<RagDocumentSummaryDto>();
                for (int i = 0; i < safe.ragDocuments.Count; i++)
                {
                    RagDocumentSummaryDto s = safe.ragDocuments[i];
                    if (s == null) continue;
                    string sid = (s.docId ?? string.Empty).Trim();
                    string shash = (s.contentHash ?? string.Empty).Trim();
                    if ((shash.Length == 0 || !localRagHashes.Contains(shash)) && !localRagIds.Contains(sid))
                    {
                        remoteOnlyRagSummaries.Add(s.Clone());
                    }
                }
                List<FsrsCardStateDto> mergedFsrsCards = LanSyncMergeEngine.MergeFsrsCards(
                    existingRag.fsrsCards,
                    safe.fsrsCards);
                if (remoteOnlyRagSummaries.Count > 0 ||
                    mergedFsrsCards.Count > 0 ||
                    existingRag.syncedRemoteSummaries.Count > 0 ||
                    existingRag.fsrsCards.Count > 0)
                {
                    existingRag.syncedRemoteSummaries = remoteOnlyRagSummaries;
                    existingRag.fsrsCards = mergedFsrsCards;
                    updatedRagStore = CompanionBackupSerializer.SanitizeRagKnowledgeStore(existingRag);
                    ragStoreUpdated = true;
                }

                // Phase 2: Pre-serialize and pre-encrypt ALL target files before touching disk!
                // If encryption fails for any store, ZERO files on disk are created or mutated.
                var batch = new List<(string TargetPath, byte[] EncryptedBytes)>(20);
                void EnqueueFile<T>(string fileName, T payload)
                {
                    batch.Add((Path.Combine(StorageDirectory, fileName), SerializeAndEncryptPayload(payload)));
                }

                if (chatArchiveShards != null)
                {
                    for (int i = 0; i < chatArchiveShards.Count; i++)
                    {
                        batch.Add((chatArchiveShards[i].TargetPath, SerializeAndEncryptPayload(chatArchiveShards[i].Payload)));
                    }
                }
                if (mergedFocusArchive != null)
                {
                    EnqueueFile(FocusArchiveFileName, mergedFocusArchive);
                }
                EnqueueFile(CompanionSettingsFileName, safe.settings);
                EnqueueFile(DesktopSettingsFileName, safe.desktopSettings);
                EnqueueFile(ChatHistoryFileName, new ChatHistoryStoreDto
                {
                    hasSeeded = true,
                    messages = safe.chatHistory
                });
                EnqueueFile(PinnedMemoriesFileName, new PinnedMemoriesStoreDto
                {
                    hasSeeded = true,
                    memories = safe.pinnedMemories
                });
                EnqueueFile(MemoryMindMapFileName, new MemoryMindMapStoreDto
                {
                    hasSeeded = true,
                    blocks = safe.memoryBlocks,
                    lastDistilledAtMs = _clock.UtcNowMs
                });
                EnqueueFile(TasksAndRemindersFileName, mergedTasks);
                EnqueueFile(QuickNotesFileName, new QuickNoteStoreDto
                {
                    version = 1,
                    notes = mergedNotes
                });
                if (mergedStoryArcs.Count > 0 || File.Exists(Path.Combine(StorageDirectory, StoryArcsFileName)))
                {
                    EnqueueFile(StoryArcsFileName, new StoryArcStoreDto { arcs = mergedStoryArcs });
                }
                if (downgradedMcpStore != null)
                {
                    EnqueueFile(McpBridgeFileName, downgradedMcpStore);
                }
                if (safe.characterRoster != null)
                {
                    EnqueueFile(CharacterRosterFileName, safe.characterRoster);
                }
                EnqueueFile(PhotoDiaryFileName, new PhotoDiaryStoreDto
                {
                    version = 1,
                    entries = safe.photoDiaryEntries
                });
                if (safe.creatorPacks.Count > 0 || File.Exists(Path.Combine(StorageDirectory, ModPacksFileName)))
                {
                    EnqueueFile(ModPacksFileName, new ModPackStoreDto
                    {
                        version = 1,
                        packs = safe.creatorPacks
                    });
                }
                if (safe.companionBondState != null)
                {
                    EnqueueFile(CompanionBondStateFileName, safe.companionBondState);
                }
                if (writePhotoWall && mergedPhotoWall != null)
                {
                    EnqueueFile(PhotoWallStateFileName, mergedPhotoWall);
                }
                if (mergedWardrobeStudio != null)
                {
                    EnqueueFile(WardrobeStudioStateFileName, mergedWardrobeStudio);
                }
                if (mergedSocraticDebate != null)
                {
                    EnqueueFile(SocraticDebateStateFileName, mergedSocraticDebate);
                }
                if (mergedScrapbook != null)
                {
                    EnqueueFile(ScrapbookStateFileName, mergedScrapbook);
                }
                if (mergedChoreographyCoach != null)
                {
                    EnqueueFile(ChoreographyCoachStateFileName, mergedChoreographyCoach);
                }
                if (ragStoreUpdated && updatedRagStore != null)
                {
                    List<(string TargetPath, byte[] EncryptedBytes)> ragBatch = _studyVault.BuildBackupApplyBatchEntriesLocked(updatedRagStore);
                    for (int i = 0; i < ragBatch.Count; i++)
                    {
                        batch.Add(ragBatch[i]);
                    }
                }

                // Phase 3: Stage all .tmp files with WriteThrough, then commit swap with rollback on error.
                CommitEncryptedBatchStaged(batch);
                for (int i = 0; i < batch.Count; i++)
                {
                    _pendingWrites.Remove(batch[i].TargetPath);
                }
                if (ragStoreUpdated)
                {
                    _studyVault.CommitBackupApplyCacheLocked(updatedRagStore, Path.Combine(StorageDirectory, RagKnowledgeFileName));
                    _ragStoreRevision++;
                }
            }

            if (publishEvents)
            {
                _eventBus?.Publish(new SettingsUpdatedEvent(safe.settings.Clone(), safe.desktopSettings.Clone()));
                _eventBus?.Publish(new TasksAndRemindersUpdatedEvent(mergedTasks.Clone()));
                _eventBus?.Publish(new QuickNotesUpdatedEvent(FilterActiveQuickNotes(mergedNotes)));
                _eventBus?.Publish(new MemoryMindMapUpdatedEvent(safe.memoryBlocks));
                if (safe.characterRoster != null)
                {
                    _eventBus?.Publish(new CharacterRosterUpdatedEvent(
                        safe.characterRoster.activeCharacterId, safe.characterRoster.characters.Count));
                }
                _eventBus?.Publish(new Creative.PhotoDiaryUpdatedEvent(safe.photoDiaryEntries.Count));
                _eventBus?.Publish(new CreatorModPacksChangedEvent(safe.creatorPacks.Count));
                if (safe.companionBondState != null)
                {
                    _eventBus?.Publish(new CompanionBondStateChangedEvent(safe.companionBondState.Clone(), isExternalSync: true));
                }
                if (mergedScrapbook != null)
                {
                    _eventBus?.Publish(new ScrapbookStateUpdatedEvent(
                        mergedScrapbook.Clone(),
                        "Synced Living Memory Scrapbook state.",
                        isExternalSync: true));
                }
                if (mergedChoreographyCoach != null)
                {
                    _eventBus?.Publish(new ChoreographyCoachStateUpdatedEvent(
                        mergedChoreographyCoach.Clone(),
                        "Synced Choreography Coach Showdown records.",
                        isExternalSync: true));
                }
                if (mergedPhotoWall != null)
                {
                    _eventBus?.Publish(new Creative.PhotoWallStateUpdatedEvent(
                        mergedPhotoWall.Clone(),
                        "Synced Living Photo-Wall state.",
                        isExternalSync: true));
                }
                if (mergedWardrobeStudio != null)
                {
                    _eventBus?.Publish(new WardrobeStudioStateUpdatedEvent(
                        mergedWardrobeStudio.Clone(),
                        "Synced Wardrobe 2.0 & Live Fabric Studio state.",
                        isExternalSync: true));
                }
                if (mergedSocraticDebate != null)
                {
                    _eventBus?.Publish(new SocraticDebateStateUpdatedEvent(
                        mergedSocraticDebate.Clone(),
                        "Synced Socratic Chalkboard Debate state.",
                        isExternalSync: true));
                }
                if (updatedRagStore != null)
                {
                    int totalChunks = 0;
                    for (int i = 0; i < updatedRagStore.documents.Count; i++)
                    {
                        totalChunks += updatedRagStore.documents[i]?.chunks?.Count ?? 0;
                    }
                    _eventBus?.Publish(new RagIndexUpdatedEvent(
                        updatedRagStore.documents.Count,
                        totalChunks,
                        updatedRagStore.ragChatContextEnabled,
                        $"Synced {updatedRagStore.fsrsCards.Count} FSRS cards."));
                }
            }
        }

        private List<string> LoadPinnedMemoriesInternal()
        {
            if (TryReadEncryptedJson(PinnedMemoriesFileName, out PinnedMemoriesStoreDto store) && store != null && store.hasSeeded)
            {
                return CompanionBackupSerializer.SanitizePinnedMemories(store.memories);
            }

            var seeded = new PinnedMemoriesStoreDto
            {
                hasSeeded = true,
                memories = CreateDefaultPinnedMemories()
            };
            WriteEncryptedJsonAtomic(PinnedMemoriesFileName, seeded);
            return CompanionBackupSerializer.SanitizePinnedMemories(seeded.memories);
        }

        private List<MemoryBlockDto> SyncPinnedMemoriesIntoMindMapInternal(List<string> safePinned)
        {
            var existingByContent = new Dictionary<string, MemoryBlockDto>(StringComparer.OrdinalIgnoreCase);
            var merged = new List<MemoryBlockDto>();

            if (TryReadEncryptedJson(MemoryMindMapFileName, out MemoryMindMapStoreDto existingStore) &&
                existingStore != null &&
                existingStore.hasSeeded &&
                existingStore.blocks != null)
            {
                for (int i = 0; i < existingStore.blocks.Count; i++)
                {
                    MemoryBlockDto b = existingStore.blocks[i];
                    if (b == null || string.IsNullOrWhiteSpace(b.content)) continue;
                    existingByContent[b.content.Trim()] = b;
                    if (!b.isPinned)
                    {
                        merged.Add(b);
                    }
                }
            }

            long nowMs = _clock.UtcNowMs;
            for (int i = 0; i < safePinned.Count; i++)
            {
                string text = safePinned[i];
                if (existingByContent.TryGetValue(text, out MemoryBlockDto prev))
                {
                    MemoryBlockDto copy = prev.Clone();
                    copy.isPinned = true;
                    copy.updatedAtMs = nowMs;
                    merged.Add(copy);
                }
                else
                {
                    merged.Add(new MemoryBlockDto
                    {
                        id = Guid.NewGuid().ToString("N"),
                        category = MemoryCategoryHelper.ToDisplayString(MemoryCategoryHelper.InferCategoryFromText(text)),
                        content = text,
                        confidence = 1.0f,
                        createdAtMs = nowMs,
                        updatedAtMs = nowMs,
                        sourceSessionId = "pinned",
                        isPinned = true
                    });
                }
            }

            List<MemoryBlockDto> sanitized = CompanionBackupSerializer.SanitizeMemoryBlocks(merged);
            WriteEncryptedJsonAtomic(MemoryMindMapFileName, new MemoryMindMapStoreDto
            {
                hasSeeded = true,
                blocks = sanitized,
                lastDistilledAtMs = existingStore != null ? existingStore.lastDistilledAtMs : nowMs
            });
            return sanitized;
        }

        private List<ChatMessageDto> LoadChatHistoryInternal()
        {
            if (TryReadEncryptedJson(ChatHistoryFileName, out ChatHistoryStoreDto store) && store != null && store.hasSeeded)
            {
                return CompanionBackupSerializer.SanitizeChatHistory(store.messages);
            }

            return CreateDefaultWelcomeHistory();
        }

        private List<QuickNoteDto> LoadQuickNotesInternal()
        {
            if (TryReadEncryptedJson(QuickNotesFileName, out QuickNoteStoreDto store) && store?.notes != null)
            {
                return CompanionBackupSerializer.SanitizeQuickNotes(store.notes, CompanionBackupSerializer.MaxLocalQuickNotes);
            }
            return new List<QuickNoteDto>();
        }

        private static List<QuickNoteDto> FilterActiveQuickNotes(List<QuickNoteDto> all)
        {
            var active = new List<QuickNoteDto>(all != null ? all.Count : 0);
            if (all == null) return active;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && !all[i].deleted) active.Add(all[i].Clone());
            }
            return active;
        }

        private static string GetArchiveMonthKey(long timestampMs)
        {
            try
            {
                DateTime utc = DateTimeOffset.FromUnixTimeMilliseconds(Math.Max(0L, timestampMs)).UtcDateTime;
                return utc.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            }
            catch (ArgumentOutOfRangeException)
            {
                return "1970-01";
            }
        }

        private bool TryResolveChatArchiveShardPath(string monthKey, out string fullPath)
        {
            fullPath = string.Empty;
            if (string.IsNullOrEmpty(monthKey) || !ValidArchiveMonthRegex.IsMatch(monthKey)) return false;

            string archiveDir = Path.GetFullPath(Path.Combine(StorageDirectory, ChatArchiveDirectoryName));
            string fileName = $"chat_archive_{monthKey.Replace('-', '_')}.dat";
            string candidate = Path.GetFullPath(Path.Combine(archiveDir, fileName));
            string dirPrefix = archiveDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase)) return false;

            fullPath = candidate;
            return true;
        }

        private void SpillChatMessagesToArchiveInternal(IEnumerable<ChatMessageDto> evicted)
        {
            if (evicted == null) return;
            var byMonth = new Dictionary<string, List<ChatMessageDto>>(StringComparer.Ordinal);
            foreach (ChatMessageDto raw in evicted)
            {
                if (raw == null || string.IsNullOrWhiteSpace(raw.text)) continue;
                string monthKey = GetArchiveMonthKey(raw.timestampMs);
                if (!byMonth.TryGetValue(monthKey, out List<ChatMessageDto> bucket))
                {
                    bucket = new List<ChatMessageDto>();
                    byMonth[monthKey] = bucket;
                }
                bucket.Add(raw);
            }

            if (byMonth.Count == 0) return;

            foreach (var kvp in byMonth)
            {
                if (!TryResolveChatArchiveShardPath(kvp.Key, out string shardPath)) continue;
                var byId = new Dictionary<string, ChatMessageDto>(StringComparer.Ordinal);

                if (TryReadEncryptedJsonAtPath(shardPath, out ChatHistoryStoreDto existingShard) && existingShard?.messages != null)
                {
                    List<ChatMessageDto> existingSafe = CompanionBackupSerializer.SanitizeChatMessagesUnbounded(existingShard.messages);
                    for (int i = 0; i < existingSafe.Count; i++)
                    {
                        byId[existingSafe[i].id] = existingSafe[i];
                    }
                }

                List<ChatMessageDto> incomingSafe = CompanionBackupSerializer.SanitizeChatMessagesUnbounded(kvp.Value);
                for (int i = 0; i < incomingSafe.Count; i++)
                {
                    ChatMessageDto m = incomingSafe[i];
                    if (!byId.TryGetValue(m.id, out ChatMessageDto existing) || m.timestampMs >= existing.timestampMs)
                    {
                        byId[m.id] = m;
                    }
                }

                var merged = new List<ChatMessageDto>(byId.Values);
                merged.Sort((a, b) =>
                {
                    int tsCmp = a.timestampMs.CompareTo(b.timestampMs);
                    return tsCmp != 0 ? tsCmp : string.CompareOrdinal(a.id, b.id);
                });

                string archiveDir = Path.GetDirectoryName(shardPath);
                if (!string.IsNullOrEmpty(archiveDir)) Directory.CreateDirectory(archiveDir);
                WriteEncryptedJsonAtomicAtPath(shardPath, new ChatHistoryStoreDto
                {
                    hasSeeded = true,
                    messages = merged
                });
            }
        }

        private List<ChatMessageDto> LoadAllChatMessagesMergedInternal()
        {
            var byId = new Dictionary<string, ChatMessageDto>(StringComparer.Ordinal);

            string archiveDir = Path.Combine(StorageDirectory, ChatArchiveDirectoryName);
            if (Directory.Exists(archiveDir))
            {
                string[] shardFiles = Directory.GetFiles(archiveDir, "chat_archive_*.dat", SearchOption.TopDirectoryOnly);
                Array.Sort(shardFiles, StringComparer.Ordinal);
                for (int f = 0; f < shardFiles.Length; f++)
                {
                    if (TryReadEncryptedJsonAtPath(shardFiles[f], out ChatHistoryStoreDto shard) && shard?.messages != null)
                    {
                        List<ChatMessageDto> safeShard = CompanionBackupSerializer.SanitizeChatMessagesUnbounded(shard.messages);
                        for (int i = 0; i < safeShard.Count; i++)
                        {
                            byId[safeShard[i].id] = safeShard[i];
                        }
                    }
                }
            }

            List<ChatMessageDto> hot = LoadChatHistoryInternal();
            for (int i = 0; i < hot.Count; i++)
            {
                byId[hot[i].id] = hot[i];
            }

            var all = new List<ChatMessageDto>(byId.Values);
            all.Sort((a, b) =>
            {
                int tsCmp = a.timestampMs.CompareTo(b.timestampMs);
                return tsCmp != 0 ? tsCmp : string.CompareOrdinal(a.id, b.id);
            });
            return all;
        }

        private void MergeFocusBucketsIntoArchiveInternal(IEnumerable<DailyFocusBucketDto> incoming)
        {
            if (incoming == null) return;
            var byDate = new Dictionary<string, DailyFocusBucketDto>(StringComparer.Ordinal);

            void Fold(IEnumerable<DailyFocusBucketDto> source)
            {
                if (source == null) return;
                foreach (DailyFocusBucketDto b in source)
                {
                    if (b == null || string.IsNullOrWhiteSpace(b.dateIso)) continue;
                    string iso = b.dateIso.Trim();
                    if (iso.Length != 10 || !DateTime.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                    {
                        continue;
                    }
                    int mins = Math.Clamp(b.focusMinutes, 0, 1440);
                    int sess = Math.Clamp(b.sessions, 0, 200);
                    if (byDate.TryGetValue(iso, out DailyFocusBucketDto existing))
                    {
                        existing.focusMinutes = Math.Max(existing.focusMinutes, mins);
                        existing.sessions = Math.Max(existing.sessions, sess);
                    }
                    else
                    {
                        byDate[iso] = new DailyFocusBucketDto
                        {
                            dateIso = iso,
                            focusMinutes = mins,
                            sessions = sess
                        };
                    }
                }
            }

            if (TryReadEncryptedJson(FocusArchiveFileName, out DailyFocusArchiveStoreDto archive) && archive?.buckets != null)
            {
                Fold(archive.buckets);
            }
            Fold(incoming);

            if (byDate.Count == 0) return;
            var sorted = new List<DailyFocusBucketDto>(byDate.Values);
            sorted.Sort((a, b) => string.CompareOrdinal(a.dateIso, b.dateIso));
            WriteEncryptedJsonAtomic(FocusArchiveFileName, new DailyFocusArchiveStoreDto
            {
                version = 1,
                buckets = sorted
            });
        }

        private List<ChatMessageDto> CreateDefaultWelcomeHistory()
        {
            return new List<ChatMessageDto>
            {
                new ChatMessageDto
                {
                    id = Guid.NewGuid().ToString("N"),
                    role = "ASSISTANT",
                    text = "Good day! I am Shiba Miyuki—right here on your desktop whenever you would like to chat, study, or start a focus timer.",
                    emotion = "happy",
                    gesture = "Wave",
                    timestampMs = _clock.UtcNowMs,
                    tokensPerSec = 0f
                }
            };
        }

        private static List<string> CreateDefaultPinnedMemories()
        {
            return new List<string>
            {
                "Prefer calm, concise 1-3 sentence replies during desktop focus work.",
                "Encourage healthy short breaks during Pomodoro sessions."
            };
        }

        public DeskWindow3DPreferences LoadDeskWindow3DPreferences()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(DeskWindow3DPrefsFileName, out DeskWindow3DPreferences loaded) && loaded != null)
                {
                    return DeskWindow3DPreferences.Sanitize(loaded);
                }
                return new DeskWindow3DPreferences();
            }
        }

        public void SaveDeskWindow3DPreferences(DeskWindow3DPreferences prefs)
        {
            DeskWindow3DPreferences safe = DeskWindow3DPreferences.Sanitize(prefs);
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(DeskWindow3DPrefsFileName, safe);
            }
        }

        public QuietPulsePreferences LoadQuietPulsePreferences()
        {
            lock (_gate)
            {
                if (TryReadEncryptedJson(QuietPulsePrefsFileName, out QuietPulsePreferences loaded) && loaded != null)
                {
                    return QuietPulsePreferences.Sanitize(loaded);
                }
                return new QuietPulsePreferences();
            }
        }

        public void SaveQuietPulsePreferences(QuietPulsePreferences prefs)
        {
            QuietPulsePreferences safe = QuietPulsePreferences.Sanitize(prefs);
            lock (_gate)
            {
                WriteEncryptedJsonAtomic(QuietPulsePrefsFileName, safe);
            }
        }

        private bool TryReadEncryptedJson<T>(string fileName, out T result) where T : class
        {
            return TryReadEncryptedJsonAtPath(Path.Combine(StorageDirectory, fileName), out result);
        }

        private bool TryReadEncryptedJsonAtPath<T>(string path, out T result) where T : class
        {
            result = null;
            if (string.IsNullOrEmpty(path)) return false;

            if (_pendingWrites.TryGetValue(path, out var pending))
            {
                try
                {
                    byte[] pendingPlain = _crypto.Unprotect(pending.EncryptedBytes);
                    string pendingJson = Encoding.UTF8.GetString(pendingPlain);
                    result = !string.IsNullOrWhiteSpace(pendingJson) ? JsonUtility.FromJson<T>(pendingJson) : null;
                    return result != null;
                }
                catch (Exception)
                {
                    result = null;
                    return false;
                }
            }

            if (!File.Exists(path)) return false;

            try
            {
                byte[] encrypted = File.ReadAllBytes(path);
                byte[] plainBytes = _crypto.Unprotect(encrypted);
                string json = Encoding.UTF8.GetString(plainBytes);
                if (string.IsNullOrWhiteSpace(json))
                {
                    QuarantineCorruptFile(path, "Empty decrypted payload.");
                    return false;
                }

                result = JsonUtility.FromJson<T>(json);
                if (result == null)
                {
                    QuarantineCorruptFile(path, "JSON deserialization returned null.");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                QuarantineCorruptFile(path, ex.Message);
                result = null;
                return false;
            }
        }

        private List<(string TargetPath, ChatHistoryStoreDto Payload)> PrepareChatArchiveShardsInternal(List<ChatMessageDto> evicted)
        {
            var result = new List<(string TargetPath, ChatHistoryStoreDto Payload)>();
            if (evicted == null || evicted.Count == 0) return result;

            var byMonth = new Dictionary<string, List<ChatMessageDto>>(StringComparer.Ordinal);
            for (int i = 0; i < evicted.Count; i++)
            {
                ChatMessageDto m = evicted[i];
                if (m == null || string.IsNullOrWhiteSpace(m.text)) continue;
                string monthKey = GetArchiveMonthKey(m.timestampMs);
                if (!byMonth.TryGetValue(monthKey, out List<ChatMessageDto> bucket))
                {
                    bucket = new List<ChatMessageDto>();
                    byMonth[monthKey] = bucket;
                }
                bucket.Add(m);
            }

            foreach (var kvp in byMonth)
            {
                if (!TryResolveChatArchiveShardPath(kvp.Key, out string shardPath)) continue;
                var byId = new Dictionary<string, ChatMessageDto>(StringComparer.Ordinal);
                if (TryReadEncryptedJsonAtPath(shardPath, out ChatHistoryStoreDto existingShard) && existingShard?.messages != null)
                {
                    List<ChatMessageDto> safeExisting = CompanionBackupSerializer.SanitizeChatMessagesUnbounded(existingShard.messages);
                    for (int i = 0; i < safeExisting.Count; i++) byId[safeExisting[i].id] = safeExisting[i];
                }
                List<ChatMessageDto> safeIncoming = CompanionBackupSerializer.SanitizeChatMessagesUnbounded(kvp.Value);
                for (int i = 0; i < safeIncoming.Count; i++)
                {
                    ChatMessageDto m = safeIncoming[i];
                    if (!byId.TryGetValue(m.id, out ChatMessageDto prev) || m.timestampMs >= prev.timestampMs)
                    {
                        byId[m.id] = m;
                    }
                }
                var merged = new List<ChatMessageDto>(byId.Values);
                merged.Sort((a, b) =>
                {
                    int tsCmp = a.timestampMs.CompareTo(b.timestampMs);
                    return tsCmp != 0 ? tsCmp : string.CompareOrdinal(a.id, b.id);
                });
                result.Add((shardPath, new ChatHistoryStoreDto { hasSeeded = true, messages = merged }));
            }
            return result;
        }

        private DailyFocusArchiveStoreDto PrepareMergedFocusArchiveInternal(IEnumerable<DailyFocusBucketDto> incoming)
        {
            if (incoming == null) return null;
            var byDate = new Dictionary<string, DailyFocusBucketDto>(StringComparer.Ordinal);

            void Fold(IEnumerable<DailyFocusBucketDto> source)
            {
                if (source == null) return;
                foreach (DailyFocusBucketDto b in source)
                {
                    if (b == null || string.IsNullOrWhiteSpace(b.dateIso)) continue;
                    string iso = b.dateIso.Trim();
                    if (iso.Length != 10 || !DateTime.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                    {
                        continue;
                    }
                    int mins = Math.Clamp(b.focusMinutes, 0, 1440);
                    int sess = Math.Clamp(b.sessions, 0, 200);
                    if (byDate.TryGetValue(iso, out DailyFocusBucketDto existing))
                    {
                        existing.focusMinutes = Math.Max(existing.focusMinutes, mins);
                        existing.sessions = Math.Max(existing.sessions, sess);
                    }
                    else
                    {
                        byDate[iso] = new DailyFocusBucketDto
                        {
                            dateIso = iso,
                            focusMinutes = mins,
                            sessions = sess
                        };
                    }
                }
            }

            if (TryReadEncryptedJson(FocusArchiveFileName, out DailyFocusArchiveStoreDto archive) && archive?.buckets != null)
            {
                Fold(archive.buckets);
            }
            Fold(incoming);

            if (byDate.Count == 0) return null;
            var sorted = new List<DailyFocusBucketDto>(byDate.Values);
            sorted.Sort((a, b) => string.CompareOrdinal(a.dateIso, b.dateIso));
            return new DailyFocusArchiveStoreDto
            {
                version = 1,
                buckets = sorted
            };
        }

        private byte[] SerializeAndEncryptPayload<T>(T payload)
        {
            string json = JsonUtility.ToJson(payload, prettyPrint: false);
            byte[] plainBytes = Encoding.UTF8.GetBytes(json);
            return _crypto.Protect(plainBytes);
        }

        private void CommitEncryptedBatchStaged(List<(string TargetPath, byte[] EncryptedBytes)> batch)
        {
            if (batch == null || batch.Count == 0) return;

            Directory.CreateDirectory(StorageDirectory);
            string batchId = Guid.NewGuid().ToString("N");
            var staged = new List<(string TargetPath, string TempPath, string BackupPath, bool ExistedBefore)>(batch.Count);

            try
            {
                // Stage every encrypted file to disk with WriteThrough before replacing any live store.
                for (int i = 0; i < batch.Count; i++)
                {
                    string targetPath = batch[i].TargetPath;
                    byte[] bytes = batch[i].EncryptedBytes;
                    string dir = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                    string tempPath = $"{targetPath}.tmp.{batchId}";
                    string backupPath = $"{targetPath}.bak.{batchId}";
                    // Register BEFORE opening FileStream so mid-write I/O errors cannot leak partial *.tmp.* files.
                    staged.Add((targetPath, tempPath, backupPath, File.Exists(targetPath)));
                    using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                        fs.Flush(flushToDisk: true);
                    }
                }

                // Swap staged .tmp files into live paths, keeping backups so partial swap errors roll back cleanly.
                int swappedCount = 0;
                try
                {
                    for (int i = 0; i < staged.Count; i++)
                    {
                        var item = staged[i];
                        if (File.Exists(item.TargetPath))
                        {
                            const int maxAttempts = 5;
                            for (int attempt = 1; ; attempt++)
                            {
                                try
                                {
                                    File.Replace(item.TempPath, item.TargetPath, item.BackupPath, ignoreMetadataErrors: true);
                                    break;
                                }
                                catch (IOException) when (attempt < maxAttempts)
                                {
                                    Thread.Sleep(5 * attempt);
                                }
                                catch (UnauthorizedAccessException) when (attempt < maxAttempts)
                                {
                                    Thread.Sleep(5 * attempt);
                                }
                            }
                        }
                        else
                        {
                            File.Move(item.TempPath, item.TargetPath);
                        }
                        swappedCount = i + 1;
                    }
                }
                catch (Exception)
                {
                    // Roll back every file already swapped in reverse order.
                    for (int i = swappedCount - 1; i >= 0; i--)
                    {
                        var item = staged[i];
                        if (item.ExistedBefore && File.Exists(item.BackupPath))
                        {
                            if (File.Exists(item.TargetPath))
                            {
                                SafeExecution.TryBestEffort(() =>
                                    File.Replace(item.BackupPath, item.TargetPath, destinationBackupFileName: null, ignoreMetadataErrors: true));
                            }
                            else
                            {
                                SafeExecution.TryBestEffort(() =>
                                    File.Move(item.BackupPath, item.TargetPath));
                            }
                        }
                        else if (!item.ExistedBefore && File.Exists(item.TargetPath))
                        {
                            SafeExecution.TryBestEffort(() => File.Delete(item.TargetPath));
                        }
                    }
                    throw;
                }

                // All swaps succeeded: remove temporary backup snapshots.
                for (int i = 0; i < staged.Count; i++)
                {
                    string bak = staged[i].BackupPath;
                    if (File.Exists(bak))
                    {
                        SafeExecution.TryBestEffort(() => File.Delete(bak));
                    }
                }
            }
            finally
            {
                for (int i = 0; i < staged.Count; i++)
                {
                    string tmp = staged[i].TempPath;
                    if (File.Exists(tmp))
                    {
                        SafeExecution.TryBestEffort(() => File.Delete(tmp));
                    }
                }
            }
        }

        private void WriteEncryptedJsonAtomic<T>(string fileName, T payload)
        {
            Directory.CreateDirectory(StorageDirectory);
            string targetPath = Path.Combine(StorageDirectory, fileName);
            if (_writeCoalesceWindowMs > 0 && CoalescableStoreFileNames.Contains(fileName))
            {
                byte[] encryptedBytes = SerializeAndEncryptPayload(payload);
                long firstEnqueuedAtMs = _clock.UtcNowMs;
                if (_pendingWrites.TryGetValue(targetPath, out var existing))
                {
                    _totalWritesAvoided++;
                    firstEnqueuedAtMs = existing.EnqueuedAtMs;
                }
                _pendingWrites[targetPath] = (encryptedBytes, firstEnqueuedAtMs);
                return;
            }

            WriteEncryptedJsonAtomicAtPath(targetPath, payload);
            _pendingWrites.Remove(targetPath);
        }

        private void WriteEncryptedJsonAtomicAtPath<T>(string targetPath, T payload)
        {
            string dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string json = JsonUtility.ToJson(payload, prettyPrint: false);
            byte[] plainBytes = Encoding.UTF8.GetBytes(json);
            byte[] encryptedBytes = _crypto.Protect(plainBytes);
            WriteBytesAtomic(targetPath, encryptedBytes);
        }

        private static void WriteBytesAtomic(string targetPath, byte[] bytes)
        {
            string tempPath = $"{targetPath}.tmp.{Guid.NewGuid():N}";
            try
            {
                using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(flushToDisk: true);
                }

                if (File.Exists(targetPath))
                {
                    const int maxAttempts = 5;
                    for (int attempt = 1; ; attempt++)
                    {
                        try
                        {
                            File.Replace(tempPath, targetPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                            break;
                        }
                        catch (IOException) when (attempt < maxAttempts)
                        {
                            Thread.Sleep(5 * attempt);
                        }
                        catch (UnauthorizedAccessException) when (attempt < maxAttempts)
                        {
                            Thread.Sleep(5 * attempt);
                        }
                    }
                }
                else
                {
                    File.Move(tempPath, targetPath);
                }
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    SafeExecution.TryBestEffort(() => File.Delete(tempPath));
                }
            }
        }

        private void QuarantineCorruptFile(string filePath, string reason)
        {
            try
            {
                if (!File.Exists(filePath)) return;

                string quarantinePath = $"{filePath}.corrupt.{_clock.UtcNowMs}";
                if (File.Exists(quarantinePath))
                {
                    quarantinePath = $"{quarantinePath}.{Guid.NewGuid():N}";
                }

                File.Move(filePath, quarantinePath);
                Debug.LogWarning($"[DesktopStateRepository] Quarantined corrupt store '{Path.GetFileName(filePath)}' -> '{Path.GetFileName(quarantinePath)}': {reason}");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[DesktopStateRepository] Failed to quarantine '{filePath}': {ex.Message}");
            }
        }
    }
}
