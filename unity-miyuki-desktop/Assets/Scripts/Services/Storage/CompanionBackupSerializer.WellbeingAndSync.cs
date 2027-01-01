using System;
using System.Collections.Generic;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Storage
{
    public static partial class CompanionBackupSerializer
    {
        public static List<DailyFocusBucketDto> SanitizeDailyFocusHistory(IEnumerable<DailyFocusBucketDto> input)
        {
            var merged = new Dictionary<string, DailyFocusBucketDto>(StringComparer.Ordinal);
            if (input != null)
            {
                foreach (DailyFocusBucketDto item in input)
                {
                    if (item == null) continue;
                    string dateIso = CleanDateIso(item.dateIso);
                    if (dateIso.Length == 0) continue;

                    int mins = Math.Clamp(item.focusMinutes, 0, 1440);
                    int sess = Math.Clamp(item.sessions, 0, 200);
                    if (merged.TryGetValue(dateIso, out DailyFocusBucketDto existing))
                    {
                        existing.focusMinutes = Math.Clamp(existing.focusMinutes + mins, 0, 1440);
                        existing.sessions = Math.Clamp(existing.sessions + sess, 0, 200);
                    }
                    else
                    {
                        merged[dateIso] = new DailyFocusBucketDto
                        {
                            dateIso = dateIso,
                            focusMinutes = mins,
                            sessions = sess
                        };
                    }
                }
            }

            var list = new List<DailyFocusBucketDto>(merged.Values);
            list.Sort((a, b) => string.CompareOrdinal(a.dateIso, b.dateIso));
            if (list.Count > MaxDailyFocusDays)
            {
                list.RemoveRange(0, list.Count - MaxDailyFocusDays);
            }
            return list;
        }

        public static List<StoryArcProgressDto> SanitizeStoryArcProgress(IEnumerable<StoryArcProgressDto> input)
        {
            var result = new List<StoryArcProgressDto>();
            if (input == null) return result;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (StoryArcProgressDto item in input)
            {
                if (item == null) continue;
                string arcId = CleanString(item.arcId, string.Empty, MaxShortStringLength, allowNewlines: false);
                if (arcId.Length == 0 || !seen.Add(arcId)) continue;

                result.Add(new StoryArcProgressDto
                {
                    arcId = arcId,
                    currentChapterIndex = Math.Clamp(item.currentChapterIndex, 0, 50),
                    completedChapterIds = SanitizePinnedMemories(item.completedChapterIds),
                    lastChapterDateIso = CleanDateIso(item.lastChapterDateIso),
                    unlockedFlags = SanitizePinnedMemories(item.unlockedFlags)
                });
            }

            return result;
        }

        public static TasksAndRemindersStateDto SanitizeTasksAndReminders(
            TasksAndRemindersStateDto input,
            int maxReminders = MaxReminders)
        {
            TasksAndRemindersStateDto src = input ?? new TasksAndRemindersStateDto();
            return new TasksAndRemindersStateDto
            {
                todos = SanitizeTodos(src.todos),
                reminders = SanitizeReminders(src.reminders, maxReminders)
            };
        }

        public static List<TodoItemDto> SanitizeTodos(IEnumerable<TodoItemDto> input)
        {
            var result = new List<TodoItemDto>();
            if (input == null) return result;

            foreach (TodoItemDto item in input)
            {
                if (result.Count >= MaxTodos) break;
                if (item == null) continue;

                string title = CleanString(item.title, string.Empty, MaxTitleLength, allowNewlines: false);
                if (title.Length == 0) continue;

                result.Add(new TodoItemDto
                {
                    id = CleanString(item.id, Guid.NewGuid().ToString("N"), MaxShortStringLength, allowNewlines: false),
                    title = title,
                    completed = item.completed,
                    createdAtMs = Math.Max(0L, item.createdAtMs)
                });
            }

            return result;
        }

        public static List<CompanionReminderDto> SanitizeReminders(
            IEnumerable<CompanionReminderDto> input,
            int maxItems = MaxReminders)
        {
            var result = new List<CompanionReminderDto>();
            if (input == null) return result;
            int cap = Math.Max(0, maxItems);
            if (cap == 0) return result;

            var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (CompanionReminderDto item in input)
            {
                if (item == null) continue;

                string title = CleanString(item.title, string.Empty, MaxTitleLength, allowNewlines: false);
                if (title.Length == 0 && !item.deleted) continue;

                string cleanId = CleanString(item.id, Guid.NewGuid().ToString("N"), MaxShortStringLength, allowNewlines: false);
                long safeDue = Math.Max(0L, item.dueAtMs);
                long safeUpdated = Math.Max(0L, item.updatedAtMs);
                var cleaned = new CompanionReminderDto
                {
                    id = cleanId,
                    title = title,
                    dueAtMs = safeDue,
                    repeatIntervalMinutes = Math.Clamp(item.repeatIntervalMinutes, 0, 10080),
                    enabled = !item.deleted && item.enabled,
                    updatedAtMs = safeUpdated,
                    deleted = item.deleted
                };

                if (indexById.TryGetValue(cleanId, out int existingIdx))
                {
                    CompanionReminderDto existing = result[existingIdx];
                    if (cleaned.updatedAtMs > existing.updatedAtMs ||
                        (cleaned.updatedAtMs == existing.updatedAtMs && cleaned.deleted && !existing.deleted))
                    {
                        result[existingIdx] = cleaned;
                    }
                    continue;
                }

                if (result.Count >= cap) continue;
                indexById[cleanId] = result.Count;
                result.Add(cleaned);
            }

            return result;
        }

        public static List<QuickNoteDto> SanitizeQuickNotes(
            IEnumerable<QuickNoteDto> input,
            int maxItems = MaxQuickNotes)
        {
            var result = new List<QuickNoteDto>();
            if (input == null) return result;
            int cap = Math.Max(0, maxItems);
            if (cap == 0) return result;

            var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (QuickNoteDto item in input)
            {
                if (item == null) continue;

                string title = CleanString(item.title, string.Empty, MaxTitleLength, allowNewlines: false);
                string body = CleanString(item.body, string.Empty, MaxLongTextLength, allowNewlines: true);
                if (title.Length == 0 && body.Length == 0 && !item.deleted) continue;

                string cleanId = CleanString(item.id, Guid.NewGuid().ToString("N"), MaxShortStringLength, allowNewlines: false);
                long safeCreated = Math.Max(0L, item.createdAtMs);
                long safeUpdated = item.updatedAtMs > 0L ? item.updatedAtMs : safeCreated;
                var cleaned = new QuickNoteDto
                {
                    id = cleanId,
                    title = title,
                    body = body,
                    createdAtMs = safeCreated,
                    updatedAtMs = Math.Max(0L, safeUpdated),
                    deleted = item.deleted,
                    pinned = !item.deleted && item.pinned
                };

                if (indexById.TryGetValue(cleanId, out int existingIdx))
                {
                    QuickNoteDto existing = result[existingIdx];
                    if (cleaned.updatedAtMs > existing.updatedAtMs ||
                        (cleaned.updatedAtMs == existing.updatedAtMs && cleaned.deleted && !existing.deleted))
                    {
                        result[existingIdx] = cleaned;
                    }
                    continue;
                }

                indexById[cleanId] = result.Count;
                result.Add(cleaned);
            }

            result.Sort((a, b) =>
            {
                int delCmp = a.deleted.CompareTo(b.deleted);
                if (delCmp != 0) return delCmp;
                int pinCmp = b.pinned.CompareTo(a.pinned);
                if (pinCmp != 0) return pinCmp;
                int tsCmp = b.updatedAtMs.CompareTo(a.updatedAtMs);
                return tsCmp != 0 ? tsCmp : string.CompareOrdinal(a.id, b.id);
            });

            if (result.Count > cap)
            {
                result.RemoveRange(cap, result.Count - cap);
            }

            return result;
        }

        private static List<DailyFocusBucketDto> ParseDailyFocusHistory(List<object> arr)
        {
            var list = new List<DailyFocusBucketDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new DailyFocusBucketDto
                {
                    dateIso = ReadString(item, "dateIso", string.Empty),
                    focusMinutes = ReadInt(item, "focusMinutes", 0, 0, int.MaxValue),
                    sessions = ReadInt(item, "sessions", 0, 0, int.MaxValue)
                });
            }
            return list;
        }

        private static List<StoryArcProgressDto> ParseStoryArcProgress(List<object> arr)
        {
            var list = new List<StoryArcProgressDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new StoryArcProgressDto
                {
                    arcId = ReadString(item, "arcId", string.Empty),
                    currentChapterIndex = ReadInt(item, "currentChapterIndex", 0, 0, 50),
                    completedChapterIds = ParseStringList(GetArray(item, "completedChapterIds")),
                    lastChapterDateIso = ReadString(item, "lastChapterDateIso", string.Empty),
                    unlockedFlags = ParseStringList(GetArray(item, "unlockedFlags"))
                });
            }
            return list;
        }

        private static List<TodoItemDto> ParseTodos(List<object> arr)
        {
            var list = new List<TodoItemDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new TodoItemDto
                {
                    id = ReadString(item, "id", string.Empty),
                    title = ReadString(item, "title", string.Empty),
                    completed = ReadBool(item, "completed", false),
                    createdAtMs = ReadLong(item, "createdAtMs", 0L, 0L, long.MaxValue)
                });
            }
            return list;
        }

        private static List<CompanionReminderDto> ParseReminders(List<object> arr)
        {
            var list = new List<CompanionReminderDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new CompanionReminderDto
                {
                    id = ReadString(item, "id", string.Empty),
                    title = ReadString(item, "title", string.Empty),
                    dueAtMs = ReadLong(item, "dueAtMs", 0L, 0L, long.MaxValue),
                    repeatIntervalMinutes = ReadInt(item, "repeatIntervalMinutes", 0, 0, int.MaxValue),
                    enabled = ReadBool(item, "enabled", true),
                    updatedAtMs = ReadLong(item, "updatedAtMs", 0L, 0L, long.MaxValue),
                    deleted = ReadBool(item, "deleted", false)
                });
            }
            return list;
        }

        private static List<QuickNoteDto> ParseQuickNotes(List<object> arr)
        {
            var list = new List<QuickNoteDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                long created = ReadLong(item, "createdAtMs", 0L, 0L, long.MaxValue);
                list.Add(new QuickNoteDto
                {
                    id = ReadString(item, "id", string.Empty),
                    title = ReadString(item, "title", string.Empty),
                    body = ReadString(item, "body", string.Empty),
                    createdAtMs = created,
                    updatedAtMs = ReadLong(item, "updatedAtMs", created, 0L, long.MaxValue),
                    deleted = ReadBool(item, "deleted", false),
                    pinned = ReadBool(item, "pinned", false)
                });
            }
            return list;
        }

        private static List<object> SerializeDailyFocusHistory(IReadOnlyList<DailyFocusBucketDto> history)
        {
            var list = new List<object>(history != null ? history.Count : 0);
            if (history == null) return list;
            for (int i = 0; i < history.Count; i++)
            {
                DailyFocusBucketDto b = history[i];
                if (b == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "dateIso", b.dateIso },
                    { "focusMinutes", b.focusMinutes },
                    { "sessions", b.sessions }
                });
            }
            return list;
        }

        private static List<object> SerializeStoryArcProgress(IReadOnlyList<StoryArcProgressDto> arcs)
        {
            var list = new List<object>(arcs != null ? arcs.Count : 0);
            if (arcs == null) return list;
            for (int i = 0; i < arcs.Count; i++)
            {
                StoryArcProgressDto a = arcs[i];
                if (a == null || string.IsNullOrWhiteSpace(a.arcId)) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "arcId", a.arcId },
                    { "currentChapterIndex", a.currentChapterIndex },
                    { "completedChapterIds", new List<object>(a.completedChapterIds ?? new List<string>()) },
                    { "lastChapterDateIso", a.lastChapterDateIso ?? string.Empty },
                    { "unlockedFlags", new List<object>(a.unlockedFlags ?? new List<string>()) }
                });
            }
            return list;
        }

        private static List<object> SerializeTodos(IReadOnlyList<TodoItemDto> todos)
        {
            var list = new List<object>(todos.Count);
            for (int i = 0; i < todos.Count; i++)
            {
                TodoItemDto t = todos[i];
                list.Add(new Dictionary<string, object>
                {
                    { "id", t.id },
                    { "title", t.title },
                    { "completed", t.completed },
                    { "createdAtMs", t.createdAtMs }
                });
            }
            return list;
        }

        private static List<object> SerializeReminders(IReadOnlyList<CompanionReminderDto> reminders)
        {
            var list = new List<object>(reminders != null ? reminders.Count : 0);
            if (reminders == null) return list;
            for (int i = 0; i < reminders.Count; i++)
            {
                CompanionReminderDto r = reminders[i];
                if (r == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "id", r.id },
                    { "title", r.title },
                    { "dueAtMs", r.dueAtMs },
                    { "repeatIntervalMinutes", r.repeatIntervalMinutes },
                    { "enabled", r.enabled },
                    { "updatedAtMs", r.updatedAtMs },
                    { "deleted", r.deleted }
                });
            }
            return list;
        }

        private static List<object> SerializeQuickNotes(IReadOnlyList<QuickNoteDto> notes)
        {
            var list = new List<object>(notes != null ? notes.Count : 0);
            if (notes == null) return list;
            for (int i = 0; i < notes.Count; i++)
            {
                QuickNoteDto n = notes[i];
                if (n == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "id", n.id },
                    { "title", n.title },
                    { "body", n.body },
                    { "createdAtMs", n.createdAtMs },
                    { "updatedAtMs", n.updatedAtMs },
                    { "deleted", n.deleted },
                    { "pinned", n.pinned }
                });
            }
            return list;
        }

        public static CompanionBondStateDto ParseCompanionBondState(Dictionary<string, object> obj)
        {
            if (obj == null)
            {
                return CompanionBondStateDto.CreateDefault();
            }

            return SanitizeCompanionBondState(new CompanionBondStateDto
            {
                mood = ReadString(obj, "mood", "Cozy"),
                moodScore01 = ReadFloat(obj, "moodScore01", CircadianRoutineSchedule.DefaultMoodScore01),
                energy01 = ReadFloat(obj, "energy01", CircadianRoutineSchedule.DefaultEnergy01),
                trustXp = ReadInt(obj, "trustXp", 0, 0, 10_000_000),
                bondLevel = ReadInt(obj, "bondLevel", CircadianRoutineSchedule.MinBondLevel, CircadianRoutineSchedule.MinBondLevel, CircadianRoutineSchedule.MaxBondLevel),
                dailyStreakDays = ReadInt(obj, "dailyStreakDays", 0, 0, 36500),
                lastInteractionUtcMs = ReadLong(obj, "lastInteractionUtcMs", 0L, 0L, long.MaxValue),
                stateUpdatedUtcMs = ReadLong(obj, "stateUpdatedUtcMs", 0L, 0L, long.MaxValue),
                unlockedRewardIds = ParseStringList(GetArray(obj, "unlockedRewardIds")),
                routineOverride = ReadString(obj, "routineOverride", "Auto")
            });
        }

        public static CompanionBondStateDto SanitizeCompanionBondState(CompanionBondStateDto input)
        {
            CompanionBondStateDto src = input ?? CompanionBondStateDto.CreateDefault();
            int safeXp = Math.Clamp(src.trustXp, 0, 10_000_000);
            int computedLevel = CircadianRoutineSchedule.LevelFromXp(safeXp);
            int safeLevel = Math.Clamp(Math.Max(src.bondLevel, computedLevel), CircadianRoutineSchedule.MinBondLevel, CircadianRoutineSchedule.MaxBondLevel);

            var rewardSet = new HashSet<string>(StringComparer.Ordinal);
            var cleanRewards = new List<string>();
            if (src.unlockedRewardIds != null)
            {
                int limit = Math.Min(src.unlockedRewardIds.Count, 64);
                for (int i = 0; i < limit; i++)
                {
                    string cleanId = CleanString(src.unlockedRewardIds[i], string.Empty, 64, allowNewlines: false);
                    if (cleanId.Length > 0 && rewardSet.Add(cleanId))
                    {
                        cleanRewards.Add(cleanId);
                    }
                }
            }
            cleanRewards.Sort(StringComparer.Ordinal);

            return new CompanionBondStateDto
            {
                mood = CircadianRoutineSchedule.NormalizeMoodString(src.mood),
                moodScore01 = SanitizeFloat(src.moodScore01, CircadianRoutineSchedule.DefaultMoodScore01, 0f, 1f),
                energy01 = SanitizeFloat(src.energy01, CircadianRoutineSchedule.DefaultEnergy01, 0f, 1f),
                trustXp = safeXp,
                bondLevel = safeLevel,
                dailyStreakDays = Math.Clamp(src.dailyStreakDays, 0, 36500),
                lastInteractionUtcMs = Math.Max(0L, src.lastInteractionUtcMs),
                stateUpdatedUtcMs = Math.Max(0L, src.stateUpdatedUtcMs),
                unlockedRewardIds = cleanRewards,
                routineOverride = CircadianRoutineSchedule.NormalizeRoutineOverrideString(src.routineOverride)
            };
        }

        public static Dictionary<string, object> SerializeCompanionBondState(CompanionBondStateDto input)
        {
            CompanionBondStateDto safe = SanitizeCompanionBondState(input);
            var rewards = new List<object>(safe.unlockedRewardIds.Count);
            for (int i = 0; i < safe.unlockedRewardIds.Count; i++)
            {
                rewards.Add(safe.unlockedRewardIds[i]);
            }

            return new Dictionary<string, object>
            {
                { "mood", safe.mood },
                { "moodScore01", Math.Round(safe.moodScore01, 4, MidpointRounding.AwayFromZero) },
                { "energy01", Math.Round(safe.energy01, 4, MidpointRounding.AwayFromZero) },
                { "trustXp", safe.trustXp },
                { "bondLevel", safe.bondLevel },
                { "dailyStreakDays", safe.dailyStreakDays },
                { "lastInteractionUtcMs", safe.lastInteractionUtcMs },
                { "stateUpdatedUtcMs", safe.stateUpdatedUtcMs },
                { "unlockedRewardIds", rewards },
                { "routineOverride", safe.routineOverride }
            };
        }

        public static CrdtSyncMetaDto ParseCrdtSyncMeta(Dictionary<string, object> obj)
        {
            if (obj == null) return null;

            var watermarks = new List<CrdtDomainWatermarkDto>();
            List<object> wmArr = GetArray(obj, "domainWatermarks");
            if (wmArr != null)
            {
                for (int i = 0; i < wmArr.Count; i++)
                {
                    if (wmArr[i] is not Dictionary<string, object> item) continue;
                    watermarks.Add(new CrdtDomainWatermarkDto
                    {
                        domain = ReadString(item, "domain", string.Empty),
                        watermarkMs = ReadLong(item, "watermarkMs", 0L, 0L, long.MaxValue)
                    });
                }
            }

            var tombstones = new List<CrdtTombstoneDto>();
            List<object> tombArr = GetArray(obj, "tombstones");
            if (tombArr != null)
            {
                for (int i = 0; i < tombArr.Count; i++)
                {
                    if (tombArr[i] is not Dictionary<string, object> item) continue;
                    tombstones.Add(new CrdtTombstoneDto
                    {
                        domain = ReadString(item, "domain", string.Empty),
                        itemId = ReadString(item, "itemId", string.Empty),
                        deletedAtMs = ReadLong(item, "deletedAtMs", 0L, 0L, long.MaxValue)
                    });
                }
            }

            return SanitizeCrdtSyncMeta(new CrdtSyncMetaDto
            {
                peerId = ReadString(obj, "peerId", string.Empty),
                hlcUtcMs = ReadLong(obj, "hlcUtcMs", 0L, 0L, long.MaxValue),
                domainWatermarks = watermarks,
                tombstones = tombstones
            });
        }

        public static CrdtSyncMetaDto SanitizeCrdtSyncMeta(CrdtSyncMetaDto input)
        {
            if (input == null) return null;

            var wmMap = new Dictionary<string, long>(StringComparer.Ordinal);
            if (input.domainWatermarks != null)
            {
                for (int i = 0; i < input.domainWatermarks.Count; i++)
                {
                    CrdtDomainWatermarkDto w = input.domainWatermarks[i];
                    if (w == null) continue;
                    string domain = CleanString(w.domain, string.Empty, 64, allowNewlines: false);
                    if (domain.Length == 0) continue;
                    long ts = Math.Max(0L, w.watermarkMs);
                    if (!wmMap.TryGetValue(domain, out long existing) || ts > existing)
                    {
                        wmMap[domain] = ts;
                    }
                }
            }
            var wmList = new List<CrdtDomainWatermarkDto>(wmMap.Count);
            foreach (var kvp in wmMap)
            {
                wmList.Add(new CrdtDomainWatermarkDto { domain = kvp.Key, watermarkMs = kvp.Value });
            }
            wmList.Sort((a, b) => string.CompareOrdinal(a.domain, b.domain));
            if (wmList.Count > CrdtSyncMetaDto.MaxDomainWatermarks)
            {
                wmList.RemoveRange(CrdtSyncMetaDto.MaxDomainWatermarks, wmList.Count - CrdtSyncMetaDto.MaxDomainWatermarks);
            }

            var tombMap = new Dictionary<string, CrdtTombstoneDto>(StringComparer.Ordinal);
            if (input.tombstones != null)
            {
                for (int i = 0; i < input.tombstones.Count; i++)
                {
                    CrdtTombstoneDto t = input.tombstones[i];
                    if (t == null) continue;
                    string domain = CleanString(t.domain, string.Empty, 64, allowNewlines: false);
                    string itemId = CleanString(t.itemId, string.Empty, 128, allowNewlines: false);
                    if (domain.Length == 0 || itemId.Length == 0) continue;
                    long ts = Math.Max(0L, t.deletedAtMs);
                    string key = domain + ":" + itemId;
                    if (!tombMap.TryGetValue(key, out CrdtTombstoneDto existing) || ts > existing.deletedAtMs)
                    {
                        tombMap[key] = new CrdtTombstoneDto { domain = domain, itemId = itemId, deletedAtMs = ts };
                    }
                }
            }
            var tombList = new List<CrdtTombstoneDto>(tombMap.Values);
            tombList.Sort((a, b) =>
            {
                int cmp = b.deletedAtMs.CompareTo(a.deletedAtMs);
                if (cmp != 0) return cmp;
                cmp = string.CompareOrdinal(a.domain, b.domain);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.itemId, b.itemId);
            });
            if (tombList.Count > CrdtSyncMetaDto.MaxTombstones)
            {
                tombList.RemoveRange(CrdtSyncMetaDto.MaxTombstones, tombList.Count - CrdtSyncMetaDto.MaxTombstones);
            }

            return new CrdtSyncMetaDto
            {
                peerId = CleanString(input.peerId, string.Empty, 64, allowNewlines: false),
                hlcUtcMs = Math.Max(0L, input.hlcUtcMs),
                domainWatermarks = wmList,
                tombstones = tombList
            };
        }

        public static Dictionary<string, object> SerializeCrdtDomainWatermark(CrdtDomainWatermarkDto input)
        {
            if (input == null) return null;
            string domain = CleanString(input.domain, string.Empty, 64, allowNewlines: false);
            if (domain.Length == 0) return null;
            return new Dictionary<string, object>
            {
                { "domain", domain },
                { "watermarkMs", Math.Max(0L, input.watermarkMs) }
            };
        }

        public static Dictionary<string, object> SerializeCrdtTombstone(CrdtTombstoneDto input)
        {
            if (input == null) return null;
            string domain = CleanString(input.domain, string.Empty, 64, allowNewlines: false);
            string itemId = CleanString(input.itemId, string.Empty, 128, allowNewlines: false);
            if (domain.Length == 0 || itemId.Length == 0) return null;
            return new Dictionary<string, object>
            {
                { "domain", domain },
                { "itemId", itemId },
                { "deletedAtMs", Math.Max(0L, input.deletedAtMs) }
            };
        }

        public static Dictionary<string, object> SerializeCrdtSyncMeta(CrdtSyncMetaDto input)
        {
            CrdtSyncMetaDto safe = SanitizeCrdtSyncMeta(input);
            if (safe == null) return null;
            var wmOut = new List<object>(safe.domainWatermarks.Count);
            for (int i = 0; i < safe.domainWatermarks.Count; i++)
            {
                Dictionary<string, object> item = SerializeCrdtDomainWatermark(safe.domainWatermarks[i]);
                if (item != null) wmOut.Add(item);
            }
            var tombOut = new List<object>(safe.tombstones.Count);
            for (int i = 0; i < safe.tombstones.Count; i++)
            {
                Dictionary<string, object> item = SerializeCrdtTombstone(safe.tombstones[i]);
                if (item != null) tombOut.Add(item);
            }
            return new Dictionary<string, object>
            {
                { "peerId", safe.peerId },
                { "hlcUtcMs", safe.hlcUtcMs },
                { "domainWatermarks", wmOut },
                { "tombstones", tombOut }
            };
        }
    }
}
