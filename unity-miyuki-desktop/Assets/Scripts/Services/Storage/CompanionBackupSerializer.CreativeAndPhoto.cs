using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Storage
{
    public static partial class CompanionBackupSerializer
    {
        private static readonly Regex ValidPhotoEntryIdRegex = new Regex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.Compiled);
        private static readonly Regex ValidModPackIdRegex = new Regex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.Compiled);

        public static List<PhotoDiaryEntrySummaryDto> ParsePhotoDiaryEntries(List<object> arr)
        {
            var list = new List<PhotoDiaryEntrySummaryDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new PhotoDiaryEntrySummaryDto
                {
                    entryId = ReadString(item, "entryId", string.Empty),
                    title = ReadString(item, "title", string.Empty),
                    caption = ReadString(item, "caption", string.Empty),
                    mood = ReadString(item, "mood", "neutral"),
                    stagePreset = ReadString(item, "stagePreset", "Cozy Study Desk"),
                    weather = ReadString(item, "weather", "Clear"),
                    characterNames = ReadString(item, "characterNames", "Shiba Miyuki"),
                    contentHash = ReadString(item, "contentHash", string.Empty),
                    capturedAtMs = ReadLong(item, "capturedAtMs", 0L, 0L, long.MaxValue),
                    sourceDevice = ReadString(item, "sourceDevice", "Desktop")
                });
            }
            return list;
        }

        public static List<PhotoDiaryEntrySummaryDto> SanitizePhotoDiaryEntries(IEnumerable<PhotoDiaryEntrySummaryDto> input)
        {
            var result = new List<PhotoDiaryEntrySummaryDto>();
            if (input == null) return result;

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PhotoDiaryEntrySummaryDto item in input)
            {
                if (item == null) continue;

                string entryId = CleanString(item.entryId, string.Empty, 64, allowNewlines: false);
                if (entryId.Length == 0 || !ValidPhotoEntryIdRegex.IsMatch(entryId) || !seenIds.Add(entryId))
                {
                    continue;
                }

                result.Add(new PhotoDiaryEntrySummaryDto
                {
                    entryId = entryId,
                    title = CleanString(item.title, "Photo Moment", 120, allowNewlines: false),
                    caption = CleanString(item.caption, string.Empty, 400, allowNewlines: true),
                    mood = CleanString(item.mood, "neutral", 32, allowNewlines: false),
                    stagePreset = CleanString(item.stagePreset, "Cozy Study Desk", 64, allowNewlines: false),
                    weather = CleanString(item.weather, "Clear", 32, allowNewlines: false),
                    characterNames = CleanString(item.characterNames, "Shiba Miyuki", 200, allowNewlines: false),
                    contentHash = CleanString(item.contentHash, string.Empty, 128, allowNewlines: false),
                    capturedAtMs = Math.Max(0L, item.capturedAtMs),
                    sourceDevice = CleanString(item.sourceDevice, "Desktop", 64, allowNewlines: false)
                });
            }

            result.Sort((a, b) =>
            {
                int tsCmp = b.capturedAtMs.CompareTo(a.capturedAtMs);
                return tsCmp != 0 ? tsCmp : string.Compare(a.entryId, b.entryId, StringComparison.OrdinalIgnoreCase);
            });
            if (result.Count > MaxPhotoDiaryEntries)
            {
                result.RemoveRange(MaxPhotoDiaryEntries, result.Count - MaxPhotoDiaryEntries);
            }
            return result;
        }

        public static List<object> SerializePhotoDiaryEntries(IReadOnlyList<PhotoDiaryEntrySummaryDto> entries)
        {
            var list = new List<object>(entries != null ? entries.Count : 0);
            if (entries == null) return list;
            for (int i = 0; i < entries.Count; i++)
            {
                PhotoDiaryEntrySummaryDto p = entries[i];
                if (p == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "entryId", p.entryId },
                    { "title", p.title },
                    { "caption", p.caption },
                    { "mood", p.mood },
                    { "stagePreset", p.stagePreset },
                    { "weather", p.weather },
                    { "characterNames", p.characterNames },
                    { "contentHash", p.contentHash },
                    { "capturedAtMs", p.capturedAtMs },
                    { "sourceDevice", p.sourceDevice }
                });
            }
            return list;
        }

        public static List<ModPackSummaryDto> ParseModPacks(List<object> arr)
        {
            var list = new List<ModPackSummaryDto>();
            if (arr == null) return list;

            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> item) continue;
                list.Add(new ModPackSummaryDto
                {
                    packId = ReadString(item, "packId", string.Empty),
                    name = ReadString(item, "name", string.Empty),
                    author = ReadString(item, "author", string.Empty),
                    version = ReadString(item, "version", string.Empty),
                    kind = ReadString(item, "kind", "Bundle"),
                    voicePresetId = ReadString(item, "voicePresetId", string.Empty),
                    entryCount = ReadInt(item, "entryCount", 0, 0, CreatorModPackService.MaxEntries),
                    contentHash = ReadString(item, "contentHash", string.Empty),
                    installedAtMs = ReadLong(item, "installedAtMs", 0L, 0L, long.MaxValue)
                });
            }
            return list;
        }

        public static List<ModPackSummaryDto> SanitizeModPacks(IEnumerable<ModPackSummaryDto> input)
        {
            var result = new List<ModPackSummaryDto>();
            if (input == null) return result;

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModPackSummaryDto item in input)
            {
                if (item == null) continue;

                string packId = CleanString(item.packId, string.Empty, 64, allowNewlines: false);
                if (packId.Length == 0 || !ValidModPackIdRegex.IsMatch(packId) || !seenIds.Add(packId))
                {
                    continue;
                }

                string rawVoiceId = CleanString(item.voicePresetId, string.Empty, 64, allowNewlines: false);
                string cleanVoiceId = rawVoiceId.Length > 0 && ValidModPackIdRegex.IsMatch(rawVoiceId)
                    ? rawVoiceId
                    : string.Empty;

                result.Add(new ModPackSummaryDto
                {
                    packId = packId,
                    name = CleanString(item.name, packId, 120, allowNewlines: false),
                    author = CleanString(item.author, "Community Creator", 80, allowNewlines: false),
                    version = CleanString(item.version, "1.0.0", 32, allowNewlines: false),
                    kind = ModPackKindHelper.Normalize(item.kind),
                    voicePresetId = cleanVoiceId,
                    entryCount = Math.Clamp(item.entryCount, 0, CreatorModPackService.MaxEntries),
                    contentHash = CleanString(item.contentHash, string.Empty, 128, allowNewlines: false),
                    installedAtMs = Math.Max(0L, item.installedAtMs)
                });
            }

            result.Sort((a, b) =>
            {
                int tsCmp = b.installedAtMs.CompareTo(a.installedAtMs);
                return tsCmp != 0 ? tsCmp : string.Compare(a.packId, b.packId, StringComparison.OrdinalIgnoreCase);
            });
            if (result.Count > MaxCreatorModPacks)
            {
                result.RemoveRange(MaxCreatorModPacks, result.Count - MaxCreatorModPacks);
            }
            return result;
        }

        public static List<object> SerializeModPacks(IReadOnlyList<ModPackSummaryDto> packs)
        {
            var list = new List<object>(packs != null ? packs.Count : 0);
            if (packs == null) return list;
            for (int i = 0; i < packs.Count; i++)
            {
                ModPackSummaryDto p = packs[i];
                if (p == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "packId", p.packId },
                    { "name", p.name },
                    { "author", p.author },
                    { "version", p.version },
                    { "kind", p.kind },
                    { "voicePresetId", p.voicePresetId },
                    { "entryCount", p.entryCount },
                    { "contentHash", p.contentHash },
                    { "installedAtMs", p.installedAtMs }
                });
            }
            return list;
        }

        public static PhotoWallStateDto ParsePhotoWallState(Dictionary<string, object> obj)
        {
            if (obj == null)
            {
                return null;
            }

            return SanitizePhotoWallState(new PhotoWallStateDto
            {
                framedPhotoEntryId = ReadString(obj, "framedPhotoEntryId", string.Empty),
                framedMemoryBlockId = ReadString(obj, "framedMemoryBlockId", string.Empty),
                framedMemoryQuote = ReadString(obj, "framedMemoryQuote", string.Empty),
                activeKeepsakeSlot = ReadString(obj, "activeKeepsakeSlot", "CrystalSnowflake"),
                activeTeacupStyle = ReadString(obj, "activeTeacupStyle", "PorcelainSnowflake"),
                unlockedKeepsakeIds = ParseStringList(GetArray(obj, "unlockedKeepsakeIds")),
                unlockedTeacupIds = ParseStringList(GetArray(obj, "unlockedTeacupIds")),
                seenMilestoneMemoryIds = ParseStringList(GetArray(obj, "seenMilestoneMemoryIds")),
                pendingOfferMemoryId = ReadString(obj, "pendingOfferMemoryId", string.Empty),
                recollectionCount = ReadInt(obj, "recollectionCount", 0, 0, 1_000_000),
                updatedAtUtcMs = ReadLong(obj, "updatedAtUtcMs", 0L, 0L, long.MaxValue)
            });
        }

        public static PhotoWallStateDto SanitizePhotoWallState(PhotoWallStateDto input)
        {
            PhotoWallStateDto src = input ?? PhotoWallStateDto.CreateDefault();
            string framedEntry = CleanPhotoEntryId(src.framedPhotoEntryId);
            string framedMemId = CleanString(src.framedMemoryBlockId, string.Empty, MaxShortStringLength, allowNewlines: false);
            string framedQuote = CleanString(src.framedMemoryQuote, string.Empty, 240, allowNewlines: false);
            string activeKeepsake = DeskSlotHelper.ToKeepsakeId(DeskSlotHelper.ParseKeepsake(src.activeKeepsakeSlot));
            string activeTeacup = DeskSlotHelper.ToTeacupStyleId(DeskSlotHelper.ParseTeacupStyle(src.activeTeacupStyle));

            var keepsakeSet = new HashSet<string>(DeskSlotHelper.DefaultUnlockedKeepsakeIds, StringComparer.Ordinal);
            if (src.unlockedKeepsakeIds != null)
            {
                for (int i = 0; i < src.unlockedKeepsakeIds.Count; i++)
                {
                    if (string.IsNullOrWhiteSpace(src.unlockedKeepsakeIds[i])) continue;
                    keepsakeSet.Add(DeskSlotHelper.ToKeepsakeId(DeskSlotHelper.ParseKeepsake(src.unlockedKeepsakeIds[i])));
                }
            }
            keepsakeSet.Add(activeKeepsake);
            var cleanKeepsakes = new List<string>(keepsakeSet);
            cleanKeepsakes.Sort(StringComparer.Ordinal);
            if (cleanKeepsakes.Count > 16) cleanKeepsakes.RemoveRange(16, cleanKeepsakes.Count - 16);

            var teacupSet = new HashSet<string>(DeskSlotHelper.DefaultUnlockedTeacupIds, StringComparer.Ordinal);
            if (src.unlockedTeacupIds != null)
            {
                for (int i = 0; i < src.unlockedTeacupIds.Count; i++)
                {
                    if (string.IsNullOrWhiteSpace(src.unlockedTeacupIds[i])) continue;
                    teacupSet.Add(DeskSlotHelper.ToTeacupStyleId(DeskSlotHelper.ParseTeacupStyle(src.unlockedTeacupIds[i])));
                }
            }
            teacupSet.Add(activeTeacup);
            var cleanTeacups = new List<string>(teacupSet);
            cleanTeacups.Sort(StringComparer.Ordinal);
            if (cleanTeacups.Count > 16) cleanTeacups.RemoveRange(16, cleanTeacups.Count - 16);

            var seenSet = new HashSet<string>(StringComparer.Ordinal);
            if (src.seenMilestoneMemoryIds != null)
            {
                for (int i = 0; i < src.seenMilestoneMemoryIds.Count; i++)
                {
                    string cleanId = CleanString(src.seenMilestoneMemoryIds[i], string.Empty, MaxShortStringLength, allowNewlines: false);
                    if (cleanId.Length > 0) seenSet.Add(cleanId);
                }
            }
            var cleanSeen = new List<string>(seenSet);
            cleanSeen.Sort(StringComparer.Ordinal);
            if (cleanSeen.Count > 64) cleanSeen.RemoveRange(64, cleanSeen.Count - 64);

            return new PhotoWallStateDto
            {
                framedPhotoEntryId = framedEntry,
                framedMemoryBlockId = framedMemId,
                framedMemoryQuote = framedQuote,
                activeKeepsakeSlot = activeKeepsake,
                activeTeacupStyle = activeTeacup,
                unlockedKeepsakeIds = cleanKeepsakes,
                unlockedTeacupIds = cleanTeacups,
                seenMilestoneMemoryIds = cleanSeen,
                pendingOfferMemoryId = CleanString(src.pendingOfferMemoryId, string.Empty, MaxShortStringLength, allowNewlines: false),
                recollectionCount = Math.Clamp(src.recollectionCount, 0, 1_000_000),
                updatedAtUtcMs = Math.Max(0L, src.updatedAtUtcMs)
            };
        }

        public static Dictionary<string, object> SerializePhotoWallState(PhotoWallStateDto input)
        {
            PhotoWallStateDto safe = SanitizePhotoWallState(input);
            var keepsakes = new List<object>(safe.unlockedKeepsakeIds.Count);
            for (int i = 0; i < safe.unlockedKeepsakeIds.Count; i++) keepsakes.Add(safe.unlockedKeepsakeIds[i]);
            var teacups = new List<object>(safe.unlockedTeacupIds.Count);
            for (int i = 0; i < safe.unlockedTeacupIds.Count; i++) teacups.Add(safe.unlockedTeacupIds[i]);
            var seen = new List<object>(safe.seenMilestoneMemoryIds.Count);
            for (int i = 0; i < safe.seenMilestoneMemoryIds.Count; i++) seen.Add(safe.seenMilestoneMemoryIds[i]);

            return new Dictionary<string, object>
            {
                { "framedPhotoEntryId", safe.framedPhotoEntryId },
                { "framedMemoryBlockId", safe.framedMemoryBlockId },
                { "framedMemoryQuote", safe.framedMemoryQuote },
                { "activeKeepsakeSlot", safe.activeKeepsakeSlot },
                { "activeTeacupStyle", safe.activeTeacupStyle },
                { "unlockedKeepsakeIds", keepsakes },
                { "unlockedTeacupIds", teacups },
                { "seenMilestoneMemoryIds", seen },
                { "pendingOfferMemoryId", safe.pendingOfferMemoryId },
                { "recollectionCount", safe.recollectionCount },
                { "updatedAtUtcMs", safe.updatedAtUtcMs }
            };
        }

        private static string CleanPhotoEntryId(string raw)
        {
            string s = CleanString(raw, string.Empty, MaxShortStringLength, allowNewlines: false);
            if (s.Length == 0) return string.Empty;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                bool ok = (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-';
                if (!ok) return string.Empty;
            }
            return s;
        }

        public static ScrapbookChapterDto SanitizeScrapbookChapter(
            ScrapbookChapterDto input,
            HashSet<string> redactedMemorySet = null)
        {
            if (input == null) return null;
            string id = CleanPhotoEntryId(input.chapterId);
            string title = CleanString(input.title, string.Empty, 96, allowNewlines: false);
            if (id.Length == 0 || title.Length == 0) return null;

            List<string> cleanSourceIds = DedupeCaseInsensitiveOrdinalMin(
                input.sourceMemoryIds,
                s => CleanString(s, string.Empty, 64, allowNewlines: false),
                MaxScrapbookSourceMemoryIds,
                redactedMemorySet);

            long created = Math.Max(0L, input.createdAtUtcMs);
            long updated = Math.Max(created, input.updatedAtUtcMs);

            return new ScrapbookChapterDto
            {
                chapterId = id,
                title = title,
                summary = CleanString(input.summary, string.Empty, 360, allowNewlines: false),
                stagePreset = NormalizeBackdropPreset(input.stagePreset),
                sourceMemoryIds = cleanSourceIds,
                sourcePhotoEntryId = CleanPhotoEntryId(input.sourcePhotoEntryId),
                focusSummary = CleanString(input.focusSummary, string.Empty, 140, allowNewlines: false),
                episodeId = CleanPhotoEntryId(input.episodeId),
                approvedForEpisodes = !input.deleted && input.approvedForEpisodes,
                deleted = input.deleted,
                createdAtUtcMs = created,
                updatedAtUtcMs = updated
            };
        }

        public static ScrapbookStateDto ParseScrapbookState(Dictionary<string, object> obj)
        {
            if (obj == null) return null;
            var chapters = new List<ScrapbookChapterDto>();
            List<object> arr = GetArray(obj, "chapters");
            if (arr != null)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i] is not Dictionary<string, object> item) continue;
                    chapters.Add(new ScrapbookChapterDto
                    {
                        chapterId = ReadString(item, "chapterId", string.Empty),
                        title = ReadString(item, "title", string.Empty),
                        summary = ReadString(item, "summary", string.Empty),
                        stagePreset = ReadString(item, "stagePreset", "Cozy Study Desk"),
                        sourceMemoryIds = ParseStringList(GetArray(item, "sourceMemoryIds")),
                        sourcePhotoEntryId = ReadString(item, "sourcePhotoEntryId", string.Empty),
                        focusSummary = ReadString(item, "focusSummary", string.Empty),
                        episodeId = ReadString(item, "episodeId", string.Empty),
                        approvedForEpisodes = ReadBool(item, "approvedForEpisodes", true),
                        deleted = ReadBool(item, "deleted", false),
                        createdAtUtcMs = ReadLong(item, "createdAtUtcMs", 0L, 0L, long.MaxValue),
                        updatedAtUtcMs = ReadLong(item, "updatedAtUtcMs", 0L, 0L, long.MaxValue)
                    });
                }
            }

            return SanitizeScrapbookState(new ScrapbookStateDto
            {
                firstCompanionDayIso = ReadString(obj, "firstCompanionDayIso", string.Empty),
                chapters = chapters,
                watchedAnniversaryEpisodeIds = ParseStringList(GetArray(obj, "watchedAnniversaryEpisodeIds")),
                redactedMemoryIds = ParseStringList(GetArray(obj, "redactedMemoryIds")),
                updatedAtUtcMs = ReadLong(obj, "updatedAtUtcMs", 0L, 0L, long.MaxValue)
            });
        }

        public static ScrapbookStateDto SanitizeScrapbookState(ScrapbookStateDto input)
        {
            ScrapbookStateDto src = input ?? ScrapbookStateDto.CreateDefault();

            List<string> cleanRedacted = DedupeCaseInsensitiveOrdinalMin(
                src.redactedMemoryIds,
                s => CleanString(s, string.Empty, 64, allowNewlines: false),
                MaxScrapbookRedactedMemoryIds);
            var redactedSet = new HashSet<string>(cleanRedacted, StringComparer.OrdinalIgnoreCase);

            List<string> cleanWatched = DedupeCaseInsensitiveOrdinalMin(
                src.watchedAnniversaryEpisodeIds,
                CleanPhotoEntryId,
                MaxScrapbookWatchedEpisodes);

            var byId = new Dictionary<string, ScrapbookChapterDto>(StringComparer.OrdinalIgnoreCase);
            if (src.chapters != null)
            {
                for (int i = 0; i < src.chapters.Count; i++)
                {
                    ScrapbookChapterDto clean = SanitizeScrapbookChapter(src.chapters[i], redactedSet);
                    if (clean == null) continue;
                    if (!byId.TryGetValue(clean.chapterId, out ScrapbookChapterDto existing) ||
                        CompareScrapbookChapterForDedup(clean, existing) > 0)
                    {
                        byId[clean.chapterId] = clean;
                    }
                }
            }

            var chapterList = new List<ScrapbookChapterDto>(byId.Values);
            chapterList.Sort((a, b) =>
            {
                int upd = b.updatedAtUtcMs.CompareTo(a.updatedAtUtcMs);
                if (upd != 0) return upd;
                int cr = b.createdAtUtcMs.CompareTo(a.createdAtUtcMs);
                return cr != 0 ? cr : string.CompareOrdinal(a.chapterId, b.chapterId);
            });
            if (chapterList.Count > MaxScrapbookChapters)
            {
                chapterList.RemoveRange(MaxScrapbookChapters, chapterList.Count - MaxScrapbookChapters);
            }

            return new ScrapbookStateDto
            {
                firstCompanionDayIso = NormalizeIsoDateOrEmpty(src.firstCompanionDayIso),
                chapters = chapterList,
                watchedAnniversaryEpisodeIds = cleanWatched,
                redactedMemoryIds = cleanRedacted,
                updatedAtUtcMs = Math.Max(0L, src.updatedAtUtcMs)
            };
        }

        internal static int CompareScrapbookChapterForDedup(ScrapbookChapterDto a, ScrapbookChapterDto b)
        {
            int cmp = a.updatedAtUtcMs.CompareTo(b.updatedAtUtcMs);
            if (cmp != 0) return cmp;
            cmp = a.deleted.CompareTo(b.deleted);
            if (cmp != 0) return cmp;
            cmp = a.createdAtUtcMs.CompareTo(b.createdAtUtcMs);
            if (cmp != 0) return cmp;
            cmp = a.approvedForEpisodes.CompareTo(b.approvedForEpisodes);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.title ?? string.Empty, b.title ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.summary ?? string.Empty, b.summary ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.stagePreset ?? string.Empty, b.stagePreset ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.sourcePhotoEntryId ?? string.Empty, b.sourcePhotoEntryId ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.focusSummary ?? string.Empty, b.focusSummary ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.episodeId ?? string.Empty, b.episodeId ?? string.Empty);
            if (cmp != 0) return cmp;
            int aCount = a.sourceMemoryIds != null ? a.sourceMemoryIds.Count : 0;
            int bCount = b.sourceMemoryIds != null ? b.sourceMemoryIds.Count : 0;
            cmp = aCount.CompareTo(bCount);
            if (cmp != 0) return cmp;
            for (int i = 0; i < aCount; i++)
            {
                cmp = string.CompareOrdinal(a.sourceMemoryIds[i] ?? string.Empty, b.sourceMemoryIds[i] ?? string.Empty);
                if (cmp != 0) return cmp;
            }
            return string.CompareOrdinal(a.chapterId ?? string.Empty, b.chapterId ?? string.Empty);
        }

        public static Dictionary<string, object> SerializeScrapbookChapter(ScrapbookChapterDto input)
        {
            ScrapbookChapterDto safe = SanitizeScrapbookChapter(input);
            if (safe == null) return null;
            return new Dictionary<string, object>
            {
                { "chapterId", safe.chapterId },
                { "title", safe.title },
                { "summary", safe.summary },
                { "stagePreset", safe.stagePreset },
                { "sourceMemoryIds", new List<object>(safe.sourceMemoryIds) },
                { "sourcePhotoEntryId", safe.sourcePhotoEntryId },
                { "focusSummary", safe.focusSummary },
                { "episodeId", safe.episodeId },
                { "approvedForEpisodes", safe.approvedForEpisodes },
                { "deleted", safe.deleted },
                { "createdAtUtcMs", safe.createdAtUtcMs },
                { "updatedAtUtcMs", safe.updatedAtUtcMs }
            };
        }

        public static Dictionary<string, object> SerializeScrapbookState(ScrapbookStateDto input)
        {
            ScrapbookStateDto safe = SanitizeScrapbookState(input);
            var chaptersOut = new List<object>(safe.chapters.Count);
            for (int i = 0; i < safe.chapters.Count; i++)
            {
                Dictionary<string, object> item = SerializeScrapbookChapter(safe.chapters[i]);
                if (item != null) chaptersOut.Add(item);
            }
            return new Dictionary<string, object>
            {
                { "firstCompanionDayIso", safe.firstCompanionDayIso },
                { "chapters", chaptersOut },
                { "watchedAnniversaryEpisodeIds", new List<object>(safe.watchedAnniversaryEpisodeIds) },
                { "redactedMemoryIds", new List<object>(safe.redactedMemoryIds) },
                { "updatedAtUtcMs", safe.updatedAtUtcMs }
            };
        }

        public static ChoreographyCoachStateDto ParseChoreographyCoachState(Dictionary<string, object> obj)
        {
            if (obj == null) return null;
            var records = new List<ChoreographyCoachRecordDto>();
            List<object> rawRecords = GetArray(obj, "records");
            if (rawRecords != null)
            {
                for (int i = 0; i < rawRecords.Count; i++)
                {
                    if (rawRecords[i] is not Dictionary<string, object> recObj) continue;
                    records.Add(new ChoreographyCoachRecordDto
                    {
                        routineId = ReadString(recObj, "routineId", string.Empty),
                        routineDisplayName = ReadString(recObj, "routineDisplayName", string.Empty),
                        bestScore = ReadInt(recObj, "bestScore", 0, 0, 1_000_000),
                        bestAccuracy01 = ReadFloat(recObj, "bestAccuracy01", 0f),
                        bestMaxCombo = ReadInt(recObj, "bestMaxCombo", 0, 0, 10_000),
                        sessionsCompleted = ReadInt(recObj, "sessionsCompleted", 0, 0, 1_000_000),
                        lastPlayedAtUtcMs = ReadLong(recObj, "lastPlayedAtUtcMs", 0L, 0L, long.MaxValue),
                        updatedAtUtcMs = ReadLong(recObj, "updatedAtUtcMs", 0L, 0L, long.MaxValue)
                    });
                }
            }

            return SanitizeChoreographyCoachState(new ChoreographyCoachStateDto
            {
                latencyOffsetMs = ReadInt(obj, "latencyOffsetMs", 0, -250, 250),
                totalSessionsCompleted = ReadInt(obj, "totalSessionsCompleted", 0, 0, 1_000_000),
                totalPerfectBeats = ReadInt(obj, "totalPerfectBeats", 0, 0, 10_000_000),
                records = records,
                updatedAtUtcMs = ReadLong(obj, "updatedAtUtcMs", 0L, 0L, long.MaxValue)
            });
        }

        public static ChoreographyCoachRecordDto SanitizeChoreographyCoachRecord(ChoreographyCoachRecordDto input)
        {
            if (input == null) return null;
            string rid = CleanString(input.routineId, string.Empty, 96, allowNewlines: false);
            if (rid.Length == 0) return null;
            string display = CleanString(input.routineDisplayName, rid, 96, allowNewlines: false);
            return new ChoreographyCoachRecordDto
            {
                routineId = rid,
                routineDisplayName = display,
                bestScore = Math.Clamp(input.bestScore, 0, 1_000_000),
                bestAccuracy01 = SanitizeFloat(input.bestAccuracy01, 0f, 0f, 1f),
                bestMaxCombo = Math.Clamp(input.bestMaxCombo, 0, 10_000),
                sessionsCompleted = Math.Clamp(input.sessionsCompleted, 0, 1_000_000),
                lastPlayedAtUtcMs = Math.Max(0L, input.lastPlayedAtUtcMs),
                updatedAtUtcMs = Math.Max(0L, input.updatedAtUtcMs)
            };
        }

        public static ChoreographyCoachStateDto SanitizeChoreographyCoachState(ChoreographyCoachStateDto input)
        {
            ChoreographyCoachStateDto src = input ?? ChoreographyCoachStateDto.CreateDefault();
            var dedup = new Dictionary<string, ChoreographyCoachRecordDto>(StringComparer.OrdinalIgnoreCase);
            if (src.records != null)
            {
                for (int i = 0; i < src.records.Count; i++)
                {
                    ChoreographyCoachRecordDto clean = SanitizeChoreographyCoachRecord(src.records[i]);
                    if (clean == null) continue;
                    if (!dedup.TryGetValue(clean.routineId, out ChoreographyCoachRecordDto existing))
                    {
                        dedup[clean.routineId] = clean;
                    }
                    else
                    {
                        bool preferCleanName = clean.updatedAtUtcMs > existing.updatedAtUtcMs ||
                            (clean.updatedAtUtcMs == existing.updatedAtUtcMs &&
                             string.CompareOrdinal(clean.routineDisplayName, existing.routineDisplayName) > 0);
                        string canonicalId = string.CompareOrdinal(clean.routineId, existing.routineId) < 0
                            ? clean.routineId
                            : existing.routineId;
                        dedup[clean.routineId] = new ChoreographyCoachRecordDto
                        {
                            routineId = canonicalId,
                            routineDisplayName = preferCleanName ? clean.routineDisplayName : existing.routineDisplayName,
                            bestScore = Math.Max(existing.bestScore, clean.bestScore),
                            bestAccuracy01 = Math.Max(existing.bestAccuracy01, clean.bestAccuracy01),
                            bestMaxCombo = Math.Max(existing.bestMaxCombo, clean.bestMaxCombo),
                            sessionsCompleted = Math.Max(existing.sessionsCompleted, clean.sessionsCompleted),
                            lastPlayedAtUtcMs = Math.Max(existing.lastPlayedAtUtcMs, clean.lastPlayedAtUtcMs),
                            updatedAtUtcMs = Math.Max(existing.updatedAtUtcMs, clean.updatedAtUtcMs)
                        };
                    }
                }
            }

            var list = new List<ChoreographyCoachRecordDto>(dedup.Values);
            list.Sort((a, b) =>
            {
                int cmp = b.bestScore.CompareTo(a.bestScore);
                if (cmp != 0) return cmp;
                cmp = b.updatedAtUtcMs.CompareTo(a.updatedAtUtcMs);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.routineId, b.routineId);
            });
            if (list.Count > ChoreographyCoachStateDto.MaxRecords)
            {
                list.RemoveRange(ChoreographyCoachStateDto.MaxRecords, list.Count - ChoreographyCoachStateDto.MaxRecords);
            }

            return new ChoreographyCoachStateDto
            {
                latencyOffsetMs = ChoreographyCoachEvaluator.ClampLatencyOffsetMs(src.latencyOffsetMs),
                totalSessionsCompleted = Math.Clamp(src.totalSessionsCompleted, 0, 1_000_000),
                totalPerfectBeats = Math.Clamp(src.totalPerfectBeats, 0, 10_000_000),
                records = list,
                updatedAtUtcMs = Math.Max(0L, src.updatedAtUtcMs)
            };
        }

        public static Dictionary<string, object> SerializeChoreographyCoachRecord(ChoreographyCoachRecordDto input)
        {
            ChoreographyCoachRecordDto safe = SanitizeChoreographyCoachRecord(input);
            if (safe == null) return null;
            return new Dictionary<string, object>
            {
                { "routineId", safe.routineId },
                { "routineDisplayName", safe.routineDisplayName },
                { "bestScore", safe.bestScore },
                { "bestAccuracy01", safe.bestAccuracy01 },
                { "bestMaxCombo", safe.bestMaxCombo },
                { "sessionsCompleted", safe.sessionsCompleted },
                { "lastPlayedAtUtcMs", safe.lastPlayedAtUtcMs },
                { "updatedAtUtcMs", safe.updatedAtUtcMs }
            };
        }

        public static Dictionary<string, object> SerializeChoreographyCoachState(ChoreographyCoachStateDto input)
        {
            ChoreographyCoachStateDto safe = SanitizeChoreographyCoachState(input);
            var recordsOut = new List<object>(safe.records.Count);
            for (int i = 0; i < safe.records.Count; i++)
            {
                Dictionary<string, object> item = SerializeChoreographyCoachRecord(safe.records[i]);
                if (item != null) recordsOut.Add(item);
            }
            return new Dictionary<string, object>
            {
                { "latencyOffsetMs", safe.latencyOffsetMs },
                { "totalSessionsCompleted", safe.totalSessionsCompleted },
                { "totalPerfectBeats", safe.totalPerfectBeats },
                { "records", recordsOut },
                { "updatedAtUtcMs", safe.updatedAtUtcMs }
            };
        }
    }
}
