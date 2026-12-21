using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Sync;
using NUnit.Framework;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class DesktopPersonalAssistantV2StorageSyncTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
            public DateTime LocalNow { get; set; } = new DateTime(2026, 12, 21, 8, 0, 0, DateTimeKind.Local);
            public float RealtimeSinceStartup { get; set; } = 10f;
        }

        private string _tempDir;
        private FakeClock _clock;
        private CompanionEventBus _eventBus;
        private DesktopStateRepository _storage;
        private ReminderAndTodoController _reminders;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiAssistantV2_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _clock = new FakeClock();
            _eventBus = new CompanionEventBus();
            _storage = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), _clock, _eventBus);
            _reminders = new ReminderAndTodoController(_storage);
            var ctx = new CompanionContext(_clock, _eventBus, null, null, null);
            ctx.RegisterService<ICompanionStorage>(_storage);
            _reminders.Initialize(ctx);
        }

        [TearDown]
        public void TearDown()
        {
            _reminders?.Shutdown();
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [Test]
        public void DesktopStateRepository_SpillsOldChatsToEncryptedMonthlyShards_AndSupportsPaginationAndSearch()
        {
            long nov2025 = new DateTimeOffset(2025, 11, 10, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
            long jan2026 = new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
            long dec2026 = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

            // Seed explicit history starting cleanly with 260 messages spanning 3 calendar months
            var seed = new List<ChatMessageDto>(260);
            for (int i = 0; i < 30; i++)
            {
                seed.Add(new ChatMessageDto
                {
                    id = $"nov_{i}",
                    role = "USER",
                    text = i == 7 ? "Confidential November secret_november_phrase_991" : $"Nov message #{i}",
                    timestampMs = nov2025 + i * 1_000L
                });
            }
            for (int i = 0; i < 30; i++)
            {
                seed.Add(new ChatMessageDto
                {
                    id = $"jan_{i}",
                    role = "ASSISTANT",
                    text = $"Jan message #{i}",
                    timestampMs = jan2026 + i * 1_000L
                });
            }
            for (int i = 0; i < 200; i++)
            {
                seed.Add(new ChatMessageDto
                {
                    id = $"dec_{i}",
                    role = i % 2 == 0 ? "USER" : "ASSISTANT",
                    text = $"Dec message #{i}",
                    timestampMs = dec2026 + i * 1_000L
                });
            }

            _storage.SaveChatHistory(seed);

            // Hot tier stays capped at 200 while total archived + hot equals 260
            IReadOnlyList<ChatMessageDto> hot = _storage.LoadChatHistory();
            Assert.That(hot.Count, Is.EqualTo(CompanionBackupSerializer.MaxChatMessages));
            Assert.That(hot[0].id, Is.EqualTo("dec_0"));
            Assert.That(_storage.GetTotalChatMessageCount(), Is.EqualTo(260));

            // Monthly DPAPI shards exist and hide plaintext bytes
            string novShard = Path.Combine(_tempDir, DesktopStateRepository.ChatArchiveDirectoryName, "chat_archive_2025_11.dat");
            string janShard = Path.Combine(_tempDir, DesktopStateRepository.ChatArchiveDirectoryName, "chat_archive_2026_01.dat");
            Assert.That(File.Exists(novShard), Is.True);
            Assert.That(File.Exists(janShard), Is.True);
            string rawShardBytes = Encoding.UTF8.GetString(File.ReadAllBytes(novShard));
            Assert.That(rawShardBytes, Does.Not.Contain("secret_november_phrase_991"));

            // Pagination loads across hot + cold boundary seamlessly
            IReadOnlyList<ChatMessageDto> page1 = _storage.LoadChatHistoryPage(40);
            Assert.That(page1.Count, Is.EqualTo(40));
            Assert.That(page1[page1.Count - 1].id, Is.EqualTo("dec_199"));

            IReadOnlyList<ChatMessageDto> beforeDec = _storage.LoadChatHistoryPage(40, beforeTimestampMs: dec2026);
            Assert.That(beforeDec.Count, Is.EqualTo(40));
            Assert.That(beforeDec[beforeDec.Count - 1].id, Is.EqualTo("jan_29"));
            Assert.That(beforeDec[0].id, Is.EqualTo("nov_20"));

            // Search finds evicted cold message from 2025-11 shard
            IReadOnlyList<ChatMessageDto> hits = _storage.SearchChatHistory("secret_november_phrase_991");
            Assert.That(hits.Count, Is.EqualTo(1));
            Assert.That(hits[0].id, Is.EqualTo("nov_7"));

            // AppendChatMessage rollover also spills oldest hot message to cold shard
            _storage.AppendChatMessage(new ChatMessageDto
            {
                id = "dec_200",
                role = "USER",
                text = "Rollover trigger message",
                timestampMs = dec2026 + 250_000L
            });
            Assert.That(_storage.LoadChatHistory().Count, Is.EqualTo(CompanionBackupSerializer.MaxChatMessages));
            Assert.That(_storage.GetTotalChatMessageCount(), Is.EqualTo(261));
            Assert.That(_storage.SearchChatHistory("Dec message #0").Count, Is.EqualTo(1));
        }

        [Test]
        public void DesktopStateRepository_FocusArchivePreservesMultiYearHistoryBeyond28DayHotWindow()
        {
            var ds = new DesktopSettingsDto();
            DateTime startDay = new DateTime(2026, 10, 1);
            for (int i = 0; i < 45; i++)
            {
                ds.dailyFocusHistory.Add(new DailyFocusBucketDto
                {
                    dateIso = startDay.AddDays(i).ToString("yyyy-MM-dd"),
                    focusMinutes = 25 + (i % 3) * 10,
                    sessions = 1 + (i % 2)
                });
            }

            _storage.SaveDesktopSettings(ds);

            DesktopSettingsDto reloadedHot = _storage.LoadDesktopSettings();
            Assert.That(reloadedHot.dailyFocusHistory.Count, Is.EqualTo(CompanionBackupSerializer.MaxDailyFocusDays));

            IReadOnlyList<DailyFocusBucketDto> allYears = _storage.LoadAllDailyFocusHistory();
            Assert.That(allYears.Count, Is.EqualTo(45));
            Assert.That(allYears[0].dateIso, Is.EqualTo("2026-10-01"));
            Assert.That(allYears[allYears.Count - 1].dateIso, Is.EqualTo(startDay.AddDays(44).ToString("yyyy-MM-dd")));
            Assert.That(File.Exists(Path.Combine(_tempDir, DesktopStateRepository.FocusArchiveFileName)), Is.True);
        }

        [Test]
        public void PersonalAssistantActionService_SaveQuickNote_PersistsEncryptedVaultAndMirrorsMarkdown()
        {
            var service = new PersonalAssistantActionService(_storage, _reminders, _eventBus, _clock, null, _tempDir);
            var noteEvents = new List<int>();
            _eventBus.Subscribe<QuickNotesUpdatedEvent>(e => noteEvents.Add(e.Notes.Count));

            service.EvaluateTurn("Save note: backup DPAPI quick notes secret_vault_442", "");
            AssistantActionExecutionResult res = service.ConfirmPendingAction();
            Assert.That(res.Success, Is.True, res.Summary);

            // Both Markdown mirror and encrypted quick_notes.dat vault are populated
            string mdPath = Path.Combine(_tempDir, "QuickNotes", "quick_notes.md");
            string datPath = Path.Combine(_tempDir, DesktopStateRepository.QuickNotesFileName);
            Assert.That(File.Exists(mdPath), Is.True);
            Assert.That(File.ReadAllText(mdPath), Does.Contain("secret_vault_442"));
            Assert.That(File.Exists(datPath), Is.True);
            Assert.That(Encoding.UTF8.GetString(File.ReadAllBytes(datPath)), Does.Not.Contain("secret_vault_442"));

            IReadOnlyList<QuickNoteDto> activeNotes = _storage.LoadQuickNotes();
            Assert.That(activeNotes.Count, Is.EqualTo(1));
            Assert.That(activeNotes[0].body, Does.Contain("secret_vault_442"));
            Assert.That(noteEvents.Count, Is.GreaterThanOrEqualTo(1));

            // Delete creates a tombstone for LAN sync while hiding from active list
            string noteId = activeNotes[0].id;
            Assert.That(_storage.DeleteQuickNote(noteId), Is.True);
            Assert.That(_storage.LoadQuickNotes(includeDeleted: false).Count, Is.EqualTo(0));
            IReadOnlyList<QuickNoteDto> withDeleted = _storage.LoadQuickNotes(includeDeleted: true);
            Assert.That(withDeleted.Count, Is.EqualTo(1));
            Assert.That(withDeleted[0].deleted, Is.True);
        }

        [Test]
        public void LanSyncMergeEngine_BidirectionalRemindersAndQuickNotes_LwwTombstoneAndJsonRoundTrip()
        {
            long t0 = _clock.UtcNowMs;
            var desktopLocal = new CompanionBackupBundleDto
            {
                exportedAtMs = t0 + 1_000L,
                reminders = new List<CompanionReminderDto>
                {
                    new CompanionReminderDto { id = "r1", title = "Desktop Stale", dueAtMs = t0 + 60_000L, updatedAtMs = t0 + 1_000L, enabled = true, deleted = false },
                    new CompanionReminderDto { id = "r_del", title = "Old Alarm", dueAtMs = t0 + 90_000L, updatedAtMs = t0 + 2_000L, enabled = true, deleted = false }
                },
                quickNotes = new List<QuickNoteDto>
                {
                    new QuickNoteDto { id = "n1", title = "PC Note", body = "Newer PC body", createdAtMs = t0, updatedAtMs = t0 + 9_000L, pinned = true, deleted = false },
                    new QuickNoteDto { id = "n_del", title = "Drop Me", body = "Bye", createdAtMs = t0, updatedAtMs = t0 + 1_000L, pinned = true, deleted = false }
                }
            };

            var androidRemote = new CompanionBackupBundleDto
            {
                exportedAtMs = t0 + 5_000L,
                reminders = new List<CompanionReminderDto>
                {
                    new CompanionReminderDto { id = "r1", title = "Android Updated", dueAtMs = t0 + 120_000L, updatedAtMs = t0 + 8_000L, enabled = true, deleted = false },
                    new CompanionReminderDto { id = "r_del", title = "Old Alarm", dueAtMs = t0 + 90_000L, updatedAtMs = t0 + 7_000L, enabled = false, deleted = true },
                    new CompanionReminderDto { id = "r_android", title = "Phone Reminder", dueAtMs = t0 + 180_000L, updatedAtMs = t0 + 6_000L, enabled = true, deleted = false }
                },
                quickNotes = new List<QuickNoteDto>
                {
                    new QuickNoteDto { id = "n1", title = "Phone Stale", body = "Old", createdAtMs = t0 - 500L, updatedAtMs = t0 + 2_000L, pinned = false, deleted = false },
                    new QuickNoteDto { id = "n_del", title = "Drop Me", body = "", createdAtMs = t0, updatedAtMs = t0 + 8_000L, pinned = false, deleted = true },
                    new QuickNoteDto { id = "n_android", title = "Pixel Note", body = "Synced from phone", createdAtMs = t0 + 500L, updatedAtMs = t0 + 6_000L, pinned = false, deleted = false }
                }
            };

            CompanionBackupBundleDto merged = LanSyncMergeEngine.MergeBundles(desktopLocal, androidRemote, out LanSyncMergeReport report);
            Assert.That(report.RemindersMerged, Is.EqualTo(3));
            Assert.That(report.QuickNotesMerged, Is.EqualTo(3));

            string json = CompanionBackupSerializer.ExportJson(merged, prettyPrint: false);
            Assert.That(CompanionBackupSerializer.TryImportJson(json, out CompanionBackupBundleDto roundTripped, out string err), Is.True, err);

            CompanionReminderDto r1 = roundTripped.reminders.Find(x => x.id == "r1");
            CompanionReminderDto rDel = roundTripped.reminders.Find(x => x.id == "r_del");
            QuickNoteDto n1 = roundTripped.quickNotes.Find(x => x.id == "n1");
            QuickNoteDto nDel = roundTripped.quickNotes.Find(x => x.id == "n_del");

            Assert.That(r1.title, Is.EqualTo("Android Updated"));
            Assert.That(rDel.deleted, Is.True);
            Assert.That(rDel.enabled, Is.False);
            Assert.That(n1.body, Is.EqualTo("Newer PC body"));
            Assert.That(n1.pinned, Is.True);
            Assert.That(n1.createdAtMs, Is.EqualTo(t0 - 500L));
            Assert.That(nDel.deleted, Is.True);
            Assert.That(nDel.pinned, Is.False);

            // Idempotence check
            CompanionBackupBundleDto mergedTwice = LanSyncMergeEngine.MergeBundles(merged, androidRemote, out _);
            Assert.That(mergedTwice.reminders.Count, Is.EqualTo(merged.reminders.Count));
            Assert.That(mergedTwice.quickNotes.Count, Is.EqualTo(merged.quickNotes.Count));
        }

        [Test]
        public void ReminderAndTodoController_LiveReloadsAndFiresReminderArrivingFromLanSync()
        {
            long t0 = _clock.UtcNowMs;
            CompanionReminderDto localRem = _reminders.AddScheduledReminder("Old Local To Delete", t0 + 300_000L);
            Assert.That(_reminders.Reminders.Count, Is.EqualTo(1));

            var triggered = new List<ReminderTriggeredEvent>();
            _eventBus.Subscribe<ReminderTriggeredEvent>(e => triggered.Add(e));

            // Simulate LAN sync delivering a new Android reminder + a tombstone for localRem
            var incomingBundle = _storage.ExportBackupBundle();
            incomingBundle.reminders.Add(new CompanionReminderDto
            {
                id = "android_synced_rem",
                title = "Stretch break from Pixel",
                dueAtMs = t0 + 120_000L,
                repeatIntervalMinutes = 0,
                enabled = true,
                updatedAtMs = t0 + 5_000L,
                deleted = false
            });
            CompanionReminderDto localEntry = incomingBundle.reminders.Find(r => r.id == localRem.id);
            localEntry.deleted = true;
            localEntry.enabled = false;
            localEntry.updatedAtMs = t0 + 6_000L;

            _storage.ApplyBackupBundle(incomingBundle, publishEvents: true);

            // Without manual ReloadFromStorage(), ReminderAndTodoController must reflect synced state live!
            Assert.That(_reminders.Reminders.Count, Is.EqualTo(1));
            Assert.That(_reminders.Reminders[0].id, Is.EqualTo("android_synced_rem"));

            // Advance clock past both due times — ONLY the synced Android reminder should trigger
            _clock.UtcNowMs = t0 + 600_000L;
            _reminders.Tick(0.1f);

            Assert.That(triggered.Count, Is.EqualTo(1));
            Assert.That(triggered[0].ReminderId, Is.EqualTo("android_synced_rem"));
            Assert.That(triggered[0].Title, Is.EqualTo("Stretch break from Pixel"));
        }

        [Test]
        public void ApplyBackupBundle_IsNonDestructiveForColdChatArchiveAndLocalVault()
        {
            long baseMs = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
            var initialChats = new List<ChatMessageDto>();
            for (int i = 0; i < 20; i++)
            {
                initialChats.Add(new ChatMessageDto
                {
                    id = $"local_old_{i}",
                    role = "USER",
                    text = $"Preserved local message {i}",
                    timestampMs = baseMs + i * 1_000L
                });
            }
            _storage.SaveChatHistory(initialChats);

            // Create 25 local reminders (> 20 hot sync cap)
            for (int i = 0; i < 25; i++)
            {
                _reminders.AddScheduledReminder($"Local Rem #{i}", baseMs + (i + 1) * 60_000L);
            }
            Assert.That(_reminders.Reminders.Count, Is.EqualTo(25));

            // Apply a compact incoming sync bundle containing only newer chat & 1 remote reminder
            var remoteOnly = new CompanionBackupBundleDto
            {
                exportedAtMs = baseMs + 500_000L,
                chatHistory = new List<ChatMessageDto>
                {
                    new ChatMessageDto
                    {
                        id = "remote_new_1",
                        role = "USER",
                        text = "Brand new phone chat",
                        timestampMs = baseMs + 400_000L
                    }
                },
                reminders = new List<CompanionReminderDto>
                {
                    new CompanionReminderDto
                    {
                        id = "remote_rem_1",
                        title = "Remote Phone Reminder",
                        dueAtMs = baseMs + 600_000L,
                        updatedAtMs = baseMs + 450_000L,
                        enabled = true,
                        deleted = false
                    }
                }
            };

            _storage.ApplyBackupBundle(remoteOnly, publishEvents: true);

            // Older local chats were spilled to archive rather than destroyed!
            Assert.That(_storage.GetTotalChatMessageCount(), Is.EqualTo(21));
            Assert.That(_storage.SearchChatHistory("Preserved local message 0").Count, Is.EqualTo(1));
            // All 25 local reminders + 1 remote reminder preserved in local vault!
            Assert.That(_reminders.Reminders.Count, Is.EqualTo(26));
        }
    }
}
