using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Sync
{
    public sealed class LanSyncMergeReport
    {
        public int MemoriesMerged { get; set; }
        public int ChatMessagesMerged { get; set; }
        public int FocusDaysMerged { get; set; }
        public int TodosMerged { get; set; }
        public int RemindersMerged { get; set; }
        public int QuickNotesMerged { get; set; }
        public int PhotoDiaryEntriesMerged { get; set; }
        public int CreatorPacksMerged { get; set; }
        public int FsrsCardsMerged { get; set; }
        public bool AdoptedRemoteSettings { get; set; }

        public string ToSummaryString()
        {
            string baseSummary = $"Synced: {MemoriesMerged} memories, {ChatMessagesMerged} chat msgs, {FocusDaysMerged} focus days";
            if (RemindersMerged > 0 || QuickNotesMerged > 0)
            {
                baseSummary = $"{baseSummary}, {RemindersMerged} reminders, {QuickNotesMerged} notes";
            }
            if (FsrsCardsMerged > 0)
            {
                baseSummary = $"{baseSummary}, {FsrsCardsMerged} study cards";
            }
            return baseSummary;
        }
    }

    /// <summary>
    /// Deterministic, idempotent DTO v2 merge engine shared in logic with Android LanSyncMergeEngine.kt.
    /// </summary>
    public static class LanSyncMergeEngine
    {
        public static CompanionBackupBundleDto MergeBundles(
            CompanionBackupBundleDto desktopLocal,
            CompanionBackupBundleDto remoteIncoming,
            out LanSyncMergeReport report)
        {
            CompanionBackupBundleDto local = CompanionBackupSerializer.SanitizeBundle(desktopLocal);
            CompanionBackupBundleDto remote = CompanionBackupSerializer.SanitizeBundle(remoteIncoming);

            report = new LanSyncMergeReport();

            // 1. Memory blocks + pinned memories
            List<MemoryBlockDto> mergedBlocks = MergeMemoryBlocks(local.memoryBlocks, remote.memoryBlocks);
            List<string> mergedPinned = MergePinnedMemories(mergedBlocks, local.pinnedMemories, remote.pinnedMemories);
            report.MemoriesMerged = mergedBlocks.Count;

            // 2. Chat history (union by id, sorted ascending by timestampMs, capped at 200)
            List<ChatMessageDto> mergedChat = MergeChatHistory(local.chatHistory, remote.chatHistory);
            report.ChatMessagesMerged = mergedChat.Count;

            // 3. Daily focus history (idempotent max by dateIso, never double counts)
            DesktopSettingsDto mergedDesktop = MergeDesktopSettings(local.desktopSettings, remote.desktopSettings, out int focusDays);
            report.FocusDaysMerged = focusDays;

            // 4. Todos, Reminders & Quick Notes (bidirectional LWW + tombstone sync)
            List<TodoItemDto> mergedTodos = MergeTodos(local.todos, remote.todos);
            List<CompanionReminderDto> mergedReminders = MergeReminders(local.reminders, remote.reminders);
            List<QuickNoteDto> mergedQuickNotes = MergeQuickNotes(local.quickNotes, remote.quickNotes);
            report.TodosMerged = mergedTodos.Count;
            report.RemindersMerged = mergedReminders.Count;
            report.QuickNotesMerged = mergedQuickNotes.Count;

            // 5. Companion settings (adopt newer exportedAtMs fields, NEVER overwrite Desktop activeModelSource)
            bool adoptRemote = remote.exportedAtMs > local.exportedAtMs && remote.exportedAtMs > 0;
            report.AdoptedRemoteSettings = adoptRemote;
            CompanionSettingsDto mergedCompanion = MergeCompanionSettings(local.settings, remote.settings, adoptRemote);
            List<StoryArcProgressDto> mergedStoryArcs = MergeStoryArcs(local.storyArcs, remote.storyArcs);

            long mergedExportedAt = Math.Max(local.exportedAtMs, remote.exportedAtMs);
            CharacterRosterStoreDto mergedRoster = MergeCharacterRosters(local.characterRoster, remote.characterRoster);
            List<RagDocumentSummaryDto> mergedRagDocs = MergeRagDocuments(local.ragDocuments, remote.ragDocuments);
            List<PhotoDiaryEntrySummaryDto> mergedPhotos = MergePhotoDiaryEntries(local.photoDiaryEntries, remote.photoDiaryEntries);
            report.PhotoDiaryEntriesMerged = mergedPhotos.Count;
            List<ModPackSummaryDto> mergedPacks = MergeModPacks(local.creatorPacks, remote.creatorPacks);
            report.CreatorPacksMerged = mergedPacks.Count;
            CompanionBondStateDto mergedBond = MergeBondStates(local.companionBondState, remote.companionBondState);
            List<FsrsCardStateDto> mergedFsrsCards = MergeFsrsCards(local.fsrsCards, remote.fsrsCards);
            report.FsrsCardsMerged = mergedFsrsCards.Count;
            PhotoWallStateDto mergedPhotoWall = MergePhotoWallStates(local.photoWallState, remote.photoWallState);
            WardrobeStudioStateDto mergedWardrobeStudio = MergeWardrobeStudioStates(local.wardrobeStudioState, remote.wardrobeStudioState);
            SocraticDebateStateDto mergedSocraticDebate = MergeSocraticDebateStates(local.socraticDebateState, remote.socraticDebateState);
            ScrapbookStateDto mergedScrapbook = MergeScrapbookStates(local.scrapbookState, remote.scrapbookState);
            ChoreographyCoachStateDto mergedChoreographyCoach = MergeChoreographyCoachStates(local.choreographyCoachState, remote.choreographyCoachState);
            CrdtSyncMetaDto mergedCrdtMeta = MergeCrdtSyncMeta(local.crdtSyncMeta, remote.crdtSyncMeta);
            ApplyCrdtTombstones(mergedCrdtMeta, mergedQuickNotes, mergedReminders);
            ReconcileScrapbookRedactions(mergedScrapbook, mergedPhotoWall, mergedBlocks, local.scrapbookState, remote.scrapbookState);
            if (mergedPhotoWall != null && mergedPhotoWall.updatedAtUtcMs > 0 && mergedDesktop != null)
            {
                mergedDesktop.deskKeepsakeSlot = mergedPhotoWall.activeKeepsakeSlot;
                mergedDesktop.deskTeacupStyle = mergedPhotoWall.activeTeacupStyle;
                if (!string.IsNullOrWhiteSpace(mergedPhotoWall.framedPhotoEntryId))
                {
                    mergedDesktop.deskWallArtPreset = DeskSlotHelper.ToWallArtPresetId(DeskWallArtPreset.PhotoDiaryMemory);
                    mergedDesktop.deskWallArtCustomPath = string.Empty;
                }
                else if (DeskSlotHelper.ParseWallArtPreset(mergedDesktop.deskWallArtPreset) == DeskWallArtPreset.PhotoDiaryMemory)
                {
                    mergedDesktop.deskWallArtPreset = DeskSlotHelper.ToWallArtPresetId(DeskWallArtPreset.AcademyCrestArt);
                }
            }

            return CompanionBackupSerializer.SanitizeBundle(new CompanionBackupBundleDto
            {
                schemaVersion = CompanionBackupBundleDto.CurrentSchemaVersion,
                exportedAtMs = mergedExportedAt,
                settings = mergedCompanion,
                desktopSettings = mergedDesktop,
                pinnedMemories = mergedPinned,
                memoryBlocks = mergedBlocks,
                chatHistory = mergedChat,
                todos = mergedTodos,
                reminders = mergedReminders,
                quickNotes = mergedQuickNotes,
                storyArcs = mergedStoryArcs,
                characterRoster = mergedRoster,
                ragDocuments = mergedRagDocs,
                photoDiaryEntries = mergedPhotos,
                creatorPacks = mergedPacks,
                companionBondState = mergedBond,
                fsrsCards = mergedFsrsCards,
                photoWallState = mergedPhotoWall,
                wardrobeStudioState = mergedWardrobeStudio,
                socraticDebateState = mergedSocraticDebate,
                scrapbookState = mergedScrapbook,
                choreographyCoachState = mergedChoreographyCoach,
                crdtSyncMeta = mergedCrdtMeta
            });
        }

        /// <summary>
        /// Deterministic, commutative, and idempotent merge for CompanionBondStateDto matching
        /// Android LanSyncMergeEngine.mergeBondStates 1:1.
        /// </summary>
        public static CompanionBondStateDto MergeBondStates(
            CompanionBondStateDto localBond,
            CompanionBondStateDto remoteBond)
        {
            if (localBond == null && remoteBond == null)
            {
                return CompanionBondStateDto.CreateDefault();
            }
            if (localBond == null)
            {
                return ReconcileMergedBondRewards(CompanionBackupSerializer.SanitizeCompanionBondState(remoteBond));
            }
            if (remoteBond == null)
            {
                return ReconcileMergedBondRewards(CompanionBackupSerializer.SanitizeCompanionBondState(localBond));
            }

            CompanionBondStateDto l = CompanionBackupSerializer.SanitizeCompanionBondState(localBond);
            CompanionBondStateDto r = CompanionBackupSerializer.SanitizeCompanionBondState(remoteBond);

            int mergedXp = Math.Max(l.trustXp, r.trustXp);
            int mergedLevel = Math.Clamp(
                Math.Max(Math.Max(l.bondLevel, r.bondLevel), CircadianRoutineSchedule.LevelFromXp(mergedXp)),
                CircadianRoutineSchedule.MinBondLevel,
                CircadianRoutineSchedule.MaxBondLevel);
            int mergedStreak = Math.Max(l.dailyStreakDays, r.dailyStreakDays);
            long mergedLastInteraction = Math.Max(l.lastInteractionUtcMs, r.lastInteractionUtcMs);

            var rewardSet = new HashSet<string>(StringComparer.Ordinal);
            var mergedRewards = new List<string>();
            void FoldRewards(List<string> source)
            {
                if (source == null) return;
                for (int i = 0; i < source.Count; i++)
                {
                    string id = source[i];
                    if (!string.IsNullOrWhiteSpace(id) && rewardSet.Add(id))
                    {
                        mergedRewards.Add(id);
                    }
                }
            }
            FoldRewards(l.unlockedRewardIds);
            FoldRewards(r.unlockedRewardIds);
            FoldRewards(CircadianRoutineSchedule.GetMilestoneRewardsForLevel(mergedLevel));
            mergedRewards.Sort(StringComparer.Ordinal);

            CompanionBondStateDto lwwWinner;
            if (r.stateUpdatedUtcMs > l.stateUpdatedUtcMs)
            {
                lwwWinner = r;
            }
            else if (l.stateUpdatedUtcMs > r.stateUpdatedUtcMs)
            {
                lwwWinner = l;
            }
            else
            {
                lwwWinner = CompareBondLwwTieBreaker(r, l) > 0 ? r : l;
            }

            return CompanionBackupSerializer.SanitizeCompanionBondState(new CompanionBondStateDto
            {
                mood = lwwWinner.mood,
                moodScore01 = lwwWinner.moodScore01,
                energy01 = lwwWinner.energy01,
                trustXp = mergedXp,
                bondLevel = mergedLevel,
                dailyStreakDays = mergedStreak,
                lastInteractionUtcMs = mergedLastInteraction,
                stateUpdatedUtcMs = Math.Max(l.stateUpdatedUtcMs, r.stateUpdatedUtcMs),
                unlockedRewardIds = mergedRewards,
                routineOverride = lwwWinner.routineOverride
            });
        }

        private static CompanionBondStateDto ReconcileMergedBondRewards(CompanionBondStateDto state)
        {
            if (state == null) return CompanionBondStateDto.CreateDefault();
            var set = new HashSet<string>(state.unlockedRewardIds ?? new List<string>(), StringComparer.Ordinal);
            List<string> expected = CircadianRoutineSchedule.GetMilestoneRewardsForLevel(state.bondLevel);
            for (int i = 0; i < expected.Count; i++)
            {
                if (set.Add(expected[i]))
                {
                    state.unlockedRewardIds.Add(expected[i]);
                }
            }
            state.unlockedRewardIds.Sort(StringComparer.Ordinal);
            return state;
        }

        private static int CompareBondLwwTieBreaker(CompanionBondStateDto a, CompanionBondStateDto b)
        {
            int cmp = string.CompareOrdinal(a.mood ?? string.Empty, b.mood ?? string.Empty);
            if (cmp != 0) return cmp;

            int aMoodScaled = (int)Math.Floor(a.moodScore01 * 10000.0 + 0.5);
            int bMoodScaled = (int)Math.Floor(b.moodScore01 * 10000.0 + 0.5);
            cmp = aMoodScaled.CompareTo(bMoodScaled);
            if (cmp != 0) return cmp;

            int aEnergyScaled = (int)Math.Floor(a.energy01 * 10000.0 + 0.5);
            int bEnergyScaled = (int)Math.Floor(b.energy01 * 10000.0 + 0.5);
            cmp = aEnergyScaled.CompareTo(bEnergyScaled);
            if (cmp != 0) return cmp;

            return string.CompareOrdinal(a.routineOverride ?? string.Empty, b.routineOverride ?? string.Empty);
        }

        public static List<ModPackSummaryDto> MergeModPacks(
            List<ModPackSummaryDto> localPacks,
            List<ModPackSummaryDto> remotePacks)
        {
            List<ModPackSummaryDto> safeLocal = CompanionBackupSerializer.SanitizeModPacks(localPacks);
            List<ModPackSummaryDto> safeRemote = CompanionBackupSerializer.SanitizeModPacks(remotePacks);

            var byId = new Dictionary<string, ModPackSummaryDto>(StringComparer.OrdinalIgnoreCase);
            var idByHash = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            void Fold(List<ModPackSummaryDto> list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    ModPackSummaryDto pack = list[i];
                    if (pack == null || string.IsNullOrWhiteSpace(pack.packId)) continue;

                    string matchedId = null;
                    if (byId.ContainsKey(pack.packId))
                    {
                        matchedId = pack.packId;
                    }
                    else if (!string.IsNullOrWhiteSpace(pack.contentHash) &&
                             idByHash.TryGetValue(pack.contentHash.Trim(), out string hashMatchedId) &&
                             byId.ContainsKey(hashMatchedId))
                    {
                        matchedId = hashMatchedId;
                    }

                    if (matchedId == null)
                    {
                        ModPackSummaryDto copy = pack.Clone();
                        byId[copy.packId] = copy;
                        if (!string.IsNullOrWhiteSpace(copy.contentHash))
                        {
                            idByHash[copy.contentHash.Trim()] = copy.packId;
                        }
                    }
                    else
                    {
                        ModPackSummaryDto existing = byId[matchedId];
                        if (pack.installedAtMs > existing.installedAtMs)
                        {
                            if (!string.IsNullOrWhiteSpace(existing.contentHash))
                            {
                                idByHash.Remove(existing.contentHash.Trim());
                            }
                            byId.Remove(matchedId);
                            ModPackSummaryDto copy = pack.Clone();
                            byId[copy.packId] = copy;
                            if (!string.IsNullOrWhiteSpace(copy.contentHash))
                            {
                                idByHash[copy.contentHash.Trim()] = copy.packId;
                            }
                        }
                    }
                }
            }

            Fold(safeLocal);
            Fold(safeRemote);

            var merged = new List<ModPackSummaryDto>(byId.Values);
            merged.Sort((a, b) =>
            {
                int tsCmp = b.installedAtMs.CompareTo(a.installedAtMs);
                return tsCmp != 0 ? tsCmp : string.Compare(a.packId, b.packId, StringComparison.OrdinalIgnoreCase);
            });
            if (merged.Count > CompanionBackupSerializer.MaxCreatorModPacks)
            {
                merged.RemoveRange(
                    CompanionBackupSerializer.MaxCreatorModPacks,
                    merged.Count - CompanionBackupSerializer.MaxCreatorModPacks);
            }
            return merged;
        }

        public static List<PhotoDiaryEntrySummaryDto> MergePhotoDiaryEntries(
            List<PhotoDiaryEntrySummaryDto> localEntries,
            List<PhotoDiaryEntrySummaryDto> remoteEntries)
        {
            List<PhotoDiaryEntrySummaryDto> safeLocal = CompanionBackupSerializer.SanitizePhotoDiaryEntries(localEntries);
            List<PhotoDiaryEntrySummaryDto> safeRemote = CompanionBackupSerializer.SanitizePhotoDiaryEntries(remoteEntries);

            var byId = new Dictionary<string, PhotoDiaryEntrySummaryDto>(StringComparer.OrdinalIgnoreCase);
            var idByHash = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            void Fold(List<PhotoDiaryEntrySummaryDto> list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    PhotoDiaryEntrySummaryDto entry = list[i];
                    if (entry == null || string.IsNullOrWhiteSpace(entry.entryId)) continue;

                    string matchedId = null;
                    if (byId.ContainsKey(entry.entryId))
                    {
                        matchedId = entry.entryId;
                    }
                    else if (!string.IsNullOrWhiteSpace(entry.contentHash) &&
                             idByHash.TryGetValue(entry.contentHash.Trim(), out string hashMatchedId) &&
                             byId.ContainsKey(hashMatchedId))
                    {
                        matchedId = hashMatchedId;
                    }

                    if (matchedId == null)
                    {
                        PhotoDiaryEntrySummaryDto copy = entry.Clone();
                        byId[copy.entryId] = copy;
                        if (!string.IsNullOrWhiteSpace(copy.contentHash))
                        {
                            idByHash[copy.contentHash.Trim()] = copy.entryId;
                        }
                    }
                    else
                    {
                        PhotoDiaryEntrySummaryDto existing = byId[matchedId];
                        if (entry.capturedAtMs > existing.capturedAtMs)
                        {
                            if (!string.IsNullOrWhiteSpace(existing.contentHash))
                            {
                                idByHash.Remove(existing.contentHash.Trim());
                            }
                            byId.Remove(matchedId);
                            PhotoDiaryEntrySummaryDto copy = entry.Clone();
                            byId[copy.entryId] = copy;
                            if (!string.IsNullOrWhiteSpace(copy.contentHash))
                            {
                                idByHash[copy.contentHash.Trim()] = copy.entryId;
                            }
                        }
                    }
                }
            }

            Fold(safeLocal);
            Fold(safeRemote);

            var merged = new List<PhotoDiaryEntrySummaryDto>(byId.Values);
            merged.Sort((a, b) =>
            {
                int tsCmp = b.capturedAtMs.CompareTo(a.capturedAtMs);
                return tsCmp != 0 ? tsCmp : string.Compare(a.entryId, b.entryId, StringComparison.OrdinalIgnoreCase);
            });
            if (merged.Count > CompanionBackupSerializer.MaxPhotoDiaryEntries)
            {
                merged.RemoveRange(
                    CompanionBackupSerializer.MaxPhotoDiaryEntries,
                    merged.Count - CompanionBackupSerializer.MaxPhotoDiaryEntries);
            }
            return merged;
        }

        public static List<RagDocumentSummaryDto> MergeRagDocuments(
            List<RagDocumentSummaryDto> localDocs,
            List<RagDocumentSummaryDto> remoteDocs)
        {
            var byKey = new Dictionary<string, RagDocumentSummaryDto>(StringComparer.OrdinalIgnoreCase);

            void Fold(List<RagDocumentSummaryDto> list)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    RagDocumentSummaryDto doc = list[i];
                    if (doc == null || string.IsNullOrWhiteSpace(doc.docId) || string.IsNullOrWhiteSpace(doc.fileName)) continue;
                    string key = !string.IsNullOrWhiteSpace(doc.contentHash) ? doc.contentHash.Trim() : doc.docId.Trim();
                    if (!byKey.TryGetValue(key, out RagDocumentSummaryDto existing) || doc.indexedAtMs > existing.indexedAtMs)
                    {
                        byKey[key] = doc.Clone();
                    }
                }
            }

            Fold(localDocs);
            Fold(remoteDocs);

            var merged = new List<RagDocumentSummaryDto>(byKey.Values);
            merged.Sort((a, b) =>
            {
                int tsCmp = b.indexedAtMs.CompareTo(a.indexedAtMs);
                return tsCmp != 0 ? tsCmp : string.CompareOrdinal(a.docId, b.docId);
            });
            if (merged.Count > CompanionBackupSerializer.MaxRagDocuments)
            {
                merged.RemoveRange(CompanionBackupSerializer.MaxRagDocuments, merged.Count - CompanionBackupSerializer.MaxRagDocuments);
            }
            return merged;
        }

        /// <summary>
        /// Deterministic, commutative, and idempotent StoryArcProgress merge matching
        /// Android LanSyncMergeEngine.mergeStoryArcs 1:1.
        /// </summary>
        public static List<StoryArcProgressDto> MergeStoryArcs(
            List<StoryArcProgressDto> localArcs,
            List<StoryArcProgressDto> remoteArcs)
        {
            var byId = new Dictionary<string, StoryArcProgressDto>(StringComparer.OrdinalIgnoreCase);

            void Fold(List<StoryArcProgressDto> list)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    StoryArcProgressDto arc = list[i];
                    if (arc == null || string.IsNullOrWhiteSpace(arc.arcId)) continue;
                    string id = arc.arcId.Trim();
                    if (!byId.TryGetValue(id, out StoryArcProgressDto existing))
                    {
                        StoryArcProgressDto copy = arc.Clone();
                        copy.arcId = id;
                        copy.completedChapterIds = DedupeSortedOrdinal(copy.completedChapterIds);
                        copy.unlockedFlags = DedupeSortedOrdinal(copy.unlockedFlags);
                        byId[id] = copy;
                    }
                    else
                    {
                        string latestDate = string.CompareOrdinal(existing.lastChapterDateIso ?? string.Empty, arc.lastChapterDateIso ?? string.Empty) >= 0
                            ? (existing.lastChapterDateIso ?? string.Empty)
                            : (arc.lastChapterDateIso ?? string.Empty);

                        var combinedChapters = new List<string>(existing.completedChapterIds);
                        if (arc.completedChapterIds != null) combinedChapters.AddRange(arc.completedChapterIds);
                        var combinedFlags = new List<string>(existing.unlockedFlags);
                        if (arc.unlockedFlags != null) combinedFlags.AddRange(arc.unlockedFlags);

                        string canonicalArcId = string.CompareOrdinal(existing.arcId, id) <= 0 ? existing.arcId : id;
                        byId[id] = new StoryArcProgressDto
                        {
                            arcId = canonicalArcId,
                            currentChapterIndex = Math.Max(existing.currentChapterIndex, arc.currentChapterIndex),
                            completedChapterIds = DedupeSortedOrdinal(combinedChapters),
                            lastChapterDateIso = latestDate,
                            unlockedFlags = DedupeSortedOrdinal(combinedFlags)
                        };
                    }
                }
            }

            Fold(localArcs);
            Fold(remoteArcs);

            var merged = new List<StoryArcProgressDto>(byId.Values);
            merged.Sort((a, b) => string.CompareOrdinal(a.arcId, b.arcId));
            return CompanionBackupSerializer.SanitizeStoryArcProgress(merged);
        }

        private static List<string> DedupeSortedOrdinal(List<string> items)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<string>();
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    string s = items[i]?.Trim();
                    if (!string.IsNullOrEmpty(s) && set.Add(s))
                    {
                        list.Add(s);
                    }
                }
            }
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        private static CharacterRosterStoreDto MergeCharacterRosters(CharacterRosterStoreDto local, CharacterRosterStoreDto remote)
        {
            if (local == null && remote == null) return null;
            if (local == null)
            {
                CharacterRosterStoreDto sanitizedRemote = CompanionBackupSerializer.SanitizeCharacterRosterStore(remote);
                // Never adopt remote host-local vrmPath values onto this host.
                for (int i = 0; i < sanitizedRemote.characters.Count; i++)
                {
                    sanitizedRemote.characters[i].vrmPath = string.Empty;
                }
                return sanitizedRemote;
            }
            if (remote == null) return CompanionBackupSerializer.SanitizeCharacterRosterStore(local);

            CharacterRosterStoreDto merged = local.Clone();
            var byId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < merged.characters.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(merged.characters[i]?.characterId))
                    byId[merged.characters[i].characterId] = i;
            }
            if (remote.characters != null)
            {
                for (int i = 0; i < remote.characters.Count; i++)
                {
                    CharacterRosterEntryDto r = remote.characters[i];
                    if (r == null || string.IsNullOrWhiteSpace(r.characterId)) continue;
                    if (!byId.TryGetValue(r.characterId, out int idx))
                    {
                        byId[r.characterId] = merged.characters.Count;
                        CharacterRosterEntryDto added = r.Clone();
                        // Never adopt remote host-local vrmPath for characters arriving from another device.
                        added.vrmPath = string.Empty;
                        merged.characters.Add(added);
                    }
                    else if (r.updatedAtMs > merged.characters[idx].updatedAtMs)
                    {
                        string preservedLocalVrm = merged.characters[idx].vrmPath ?? string.Empty;
                        bool isPrimary = string.Equals(r.characterId, "miyuki_primary", StringComparison.OrdinalIgnoreCase);
                        merged.characters[idx] = r.Clone();
                        // Always preserve host-local vrmPath across devices (never adopt remote vrmPath).
                        merged.characters[idx].vrmPath = preservedLocalVrm;
                        if (isPrimary) merged.characters[idx].isDefault = true;
                    }
                }
            }

            // Merge recentGroupTurns deterministically (1:1 parity with Android LanSyncMergeEngine.mergeCharacterRosters)
            var turnsById = new Dictionary<string, GroupChatTurnDto>(StringComparer.Ordinal);
            void FoldTurns(List<GroupChatTurnDto> turns)
            {
                if (turns == null) return;
                for (int i = 0; i < turns.Count; i++)
                {
                    GroupChatTurnDto t = turns[i];
                    if (t == null || string.IsNullOrWhiteSpace(t.text)) continue;
                    string key = !string.IsNullOrWhiteSpace(t.turnId)
                        ? t.turnId.Trim()
                        : $"{t.speakerId}|{t.timestampMs}|{t.text}";
                    if (!turnsById.TryGetValue(key, out GroupChatTurnDto cur) ||
                        CompareGroupTurnWinner(t, cur) > 0)
                    {
                        turnsById[key] = t.Clone();
                    }
                }
            }
            FoldTurns(local.recentGroupTurns);
            FoldTurns(remote.recentGroupTurns);
            var mergedTurns = new List<GroupChatTurnDto>(turnsById.Values);
            mergedTurns.Sort((a, b) =>
            {
                int tsCmp = a.timestampMs.CompareTo(b.timestampMs);
                return tsCmp != 0 ? tsCmp : string.CompareOrdinal(a.turnId ?? string.Empty, b.turnId ?? string.Empty);
            });
            if (mergedTurns.Count > CompanionBackupSerializer.MaxRecentGroupTurns)
            {
                mergedTurns.RemoveRange(0, mergedTurns.Count - CompanionBackupSerializer.MaxRecentGroupTurns);
            }
            merged.recentGroupTurns = mergedTurns;

            return CompanionBackupSerializer.SanitizeCharacterRosterStore(merged);
        }

        private static int CompareGroupTurnWinner(GroupChatTurnDto a, GroupChatTurnDto b)
        {
            int cmp = a.timestampMs.CompareTo(b.timestampMs);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.text ?? string.Empty, b.text ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.speakerId ?? string.Empty, b.speakerId ?? string.Empty);
            if (cmp != 0) return cmp;
            return string.CompareOrdinal(a.turnId ?? string.Empty, b.turnId ?? string.Empty);
        }

        private static List<MemoryBlockDto> MergeMemoryBlocks(
            List<MemoryBlockDto> localBlocks,
            List<MemoryBlockDto> remoteBlocks)
        {
            var byKey = new Dictionary<string, MemoryBlockDto>(StringComparer.OrdinalIgnoreCase);
            var orderedKeys = new List<string>();

            void Upsert(MemoryBlockDto src)
            {
                if (src == null || string.IsNullOrWhiteSpace(src.content)) return;
                string normContent = MemoryCategoryHelper.Normalize(src.category) + "|" + src.content.Trim().ToLowerInvariant();
                string idKey = !string.IsNullOrWhiteSpace(src.id) ? "id:" + src.id.Trim() : "txt:" + normContent;

                // Prefer matching by id first, or fallback by normalized category|content
                string matchKey = null;
                if (byKey.ContainsKey(idKey))
                {
                    matchKey = idKey;
                }
                else
                {
                    foreach (var kvp in byKey)
                    {
                        string existingNorm = MemoryCategoryHelper.Normalize(kvp.Value.category) + "|" +
                                              kvp.Value.content.Trim().ToLowerInvariant();
                        if (string.Equals(existingNorm, normContent, StringComparison.OrdinalIgnoreCase))
                        {
                            matchKey = kvp.Key;
                            break;
                        }
                    }
                }

                if (matchKey == null)
                {
                    byKey[idKey] = src.Clone();
                    orderedKeys.Add(idKey);
                    return;
                }

                MemoryBlockDto cur = byKey[matchKey];
                bool incomingNewer = src.updatedAtMs > cur.updatedAtMs;
                MemoryBlockDto winner = incomingNewer ? src.Clone() : cur.Clone();
                winner.isPinned = cur.isPinned || src.isPinned;
                winner.confidence = Math.Max(cur.confidence, src.confidence);
                winner.createdAtMs = (cur.createdAtMs > 0 && src.createdAtMs > 0)
                    ? Math.Min(cur.createdAtMs, src.createdAtMs)
                    : Math.Max(cur.createdAtMs, src.createdAtMs);
                winner.updatedAtMs = Math.Max(cur.updatedAtMs, src.updatedAtMs);
                if (string.IsNullOrWhiteSpace(winner.id))
                {
                    winner.id = !string.IsNullOrWhiteSpace(cur.id) ? cur.id : src.id;
                }
                byKey[matchKey] = winner;
            }

            if (localBlocks != null)
            {
                for (int i = 0; i < localBlocks.Count; i++) Upsert(localBlocks[i]);
            }
            if (remoteBlocks != null)
            {
                for (int i = 0; i < remoteBlocks.Count; i++) Upsert(remoteBlocks[i]);
            }

            var merged = new List<MemoryBlockDto>(orderedKeys.Count);
            for (int i = 0; i < orderedKeys.Count; i++)
            {
                merged.Add(byKey[orderedKeys[i]]);
            }

            merged.Sort((a, b) =>
            {
                int pinCmp = b.isPinned.CompareTo(a.isPinned);
                if (pinCmp != 0) return pinCmp;
                return b.updatedAtMs.CompareTo(a.updatedAtMs);
            });

            if (merged.Count > CompanionBackupSerializer.MaxMemoryBlocks)
            {
                merged.RemoveRange(CompanionBackupSerializer.MaxMemoryBlocks, merged.Count - CompanionBackupSerializer.MaxMemoryBlocks);
            }
            return merged;
        }

        private static List<string> MergePinnedMemories(
            List<MemoryBlockDto> mergedBlocks,
            List<string> localPinned,
            List<string> remotePinned)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < mergedBlocks.Count && result.Count < CompanionBackupSerializer.MaxPinnedMemories; i++)
            {
                MemoryBlockDto b = mergedBlocks[i];
                if (b.isPinned && !string.IsNullOrWhiteSpace(b.content) && seen.Add(b.content.Trim()))
                {
                    result.Add(b.content.Trim());
                }
            }

            void AddList(List<string> list)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count && result.Count < CompanionBackupSerializer.MaxPinnedMemories; i++)
                {
                    string s = list[i];
                    if (!string.IsNullOrWhiteSpace(s) && seen.Add(s.Trim()))
                    {
                        result.Add(s.Trim());
                    }
                }
            }

            AddList(localPinned);
            AddList(remotePinned);
            return result;
        }

        private static List<ChatMessageDto> MergeChatHistory(
            List<ChatMessageDto> localChat,
            List<ChatMessageDto> remoteChat)
        {
            var byId = new Dictionary<string, ChatMessageDto>(StringComparer.Ordinal);
            void AddRange(List<ChatMessageDto> list)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    ChatMessageDto m = list[i];
                    if (m == null || string.IsNullOrWhiteSpace(m.text)) continue;
                    string key = !string.IsNullOrWhiteSpace(m.id)
                        ? m.id
                        : $"{m.role}|{m.timestampMs}|{m.text}";
                    if (!byId.TryGetValue(key, out ChatMessageDto existing) ||
                        CompareChatMessageWinner(m, existing) > 0)
                    {
                        byId[key] = m.Clone();
                    }
                }
            }

            AddRange(localChat);
            AddRange(remoteChat);

            var sorted = new List<ChatMessageDto>(byId.Values);
            sorted.Sort((a, b) =>
            {
                int tsCmp = a.timestampMs.CompareTo(b.timestampMs);
                return tsCmp != 0 ? tsCmp : string.CompareOrdinal(a.id, b.id);
            });

            if (sorted.Count > CompanionBackupSerializer.MaxChatMessages)
            {
                sorted.RemoveRange(0, sorted.Count - CompanionBackupSerializer.MaxChatMessages);
            }
            return sorted;
        }

        private static int CompareChatMessageWinner(ChatMessageDto a, ChatMessageDto b)
        {
            int cmp = a.timestampMs.CompareTo(b.timestampMs);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.text ?? string.Empty, b.text ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.role ?? string.Empty, b.role ?? string.Empty);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.emotion ?? string.Empty, b.emotion ?? string.Empty);
            if (cmp != 0) return cmp;
            return string.CompareOrdinal(a.gesture ?? string.Empty, b.gesture ?? string.Empty);
        }

        private static DesktopSettingsDto MergeDesktopSettings(
            DesktopSettingsDto localDesktop,
            DesktopSettingsDto remoteDesktop,
            out int mergedFocusDays)
        {
            DesktopSettingsDto merged = localDesktop != null ? localDesktop.Clone() : new DesktopSettingsDto();
            DesktopSettingsDto remote = remoteDesktop ?? new DesktopSettingsDto();

            var byDate = new Dictionary<string, DailyFocusBucketDto>(StringComparer.Ordinal);
            void Fold(List<DailyFocusBucketDto> list)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    DailyFocusBucketDto b = list[i];
                    if (b == null || string.IsNullOrWhiteSpace(b.dateIso)) continue;
                    string iso = b.dateIso.Trim();
                    if (byDate.TryGetValue(iso, out DailyFocusBucketDto existing))
                    {
                        existing.focusMinutes = Math.Max(existing.focusMinutes, b.focusMinutes);
                        existing.sessions = Math.Max(existing.sessions, b.sessions);
                    }
                    else
                    {
                        byDate[iso] = new DailyFocusBucketDto
                        {
                            dateIso = iso,
                            focusMinutes = Math.Max(0, b.focusMinutes),
                            sessions = Math.Max(0, b.sessions)
                        };
                    }
                }
            }

            Fold(merged.dailyFocusHistory);
            Fold(remote.dailyFocusHistory);

            var history = new List<DailyFocusBucketDto>(byDate.Values);
            history.Sort((a, b) => string.CompareOrdinal(a.dateIso, b.dateIso));
            if (history.Count > CompanionBackupSerializer.MaxDailyFocusDays)
            {
                history.RemoveRange(0, history.Count - CompanionBackupSerializer.MaxDailyFocusDays);
            }

            int sumMinutes = 0;
            int sumSessions = 0;
            for (int i = 0; i < history.Count; i++)
            {
                sumMinutes += history[i].focusMinutes;
                sumSessions += history[i].sessions;
            }

            merged.dailyFocusHistory = history;
            merged.totalFocusMinutes = Math.Max(merged.totalFocusMinutes, Math.Max(remote.totalFocusMinutes, sumMinutes));
            merged.totalFocusSessions = Math.Max(merged.totalFocusSessions, Math.Max(remote.totalFocusSessions, sumSessions));
            merged.keepsakeSnowflakeUnlocked = merged.keepsakeSnowflakeUnlocked || remote.keepsakeSnowflakeUnlocked || merged.totalFocusSessions >= 1;

            if (history.Count > 0)
            {
                DailyFocusBucketDto latest = history[history.Count - 1];
                if (string.IsNullOrEmpty(merged.lastFocusDateIso) ||
                    string.CompareOrdinal(latest.dateIso, merged.lastFocusDateIso) >= 0)
                {
                    bool sameDateAsLocal = string.Equals(latest.dateIso, merged.lastFocusDateIso, StringComparison.Ordinal);
                    merged.lastFocusDateIso = latest.dateIso;
                    merged.todayFocusMinutes = sameDateAsLocal
                        ? Math.Max(merged.todayFocusMinutes, latest.focusMinutes)
                        : latest.focusMinutes;
                }
            }

            mergedFocusDays = history.Count;
            return merged;
        }

        private static List<TodoItemDto> MergeTodos(List<TodoItemDto> localTodos, List<TodoItemDto> remoteTodos)
        {
            var byId = new Dictionary<string, TodoItemDto>(StringComparer.Ordinal);
            void Add(List<TodoItemDto> list, bool preferOverwrite)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    TodoItemDto t = list[i];
                    if (t == null || string.IsNullOrWhiteSpace(t.title)) continue;
                    string id = !string.IsNullOrWhiteSpace(t.id) ? t.id : t.title.Trim();
                    if (!byId.TryGetValue(id, out TodoItemDto existing))
                    {
                        byId[id] = t.Clone();
                    }
                    else if (preferOverwrite || t.createdAtMs > existing.createdAtMs)
                    {
                        TodoItemDto copy = t.Clone();
                        copy.completed = existing.completed || t.completed;
                        byId[id] = copy;
                    }
                }
            }

            Add(localTodos, false);
            Add(remoteTodos, false);

            var list = new List<TodoItemDto>(byId.Values);
            if (list.Count > CompanionBackupSerializer.MaxTodos)
            {
                list.RemoveRange(CompanionBackupSerializer.MaxTodos, list.Count - CompanionBackupSerializer.MaxTodos);
            }
            return list;
        }

        public static List<CompanionReminderDto> MergeReminders(
            List<CompanionReminderDto> localReminders,
            List<CompanionReminderDto> remoteReminders,
            int maxItems = CompanionBackupSerializer.MaxReminders)
        {
            var byId = new Dictionary<string, CompanionReminderDto>(StringComparer.Ordinal);
            void Add(List<CompanionReminderDto> list)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    CompanionReminderDto r = list[i];
                    if (r == null) continue;
                    if (string.IsNullOrWhiteSpace(r.title) && !r.deleted) continue;
                    string trimmedId = (r.id ?? string.Empty).Trim();
                    string trimmedTitle = (r.title ?? string.Empty).Trim();
                    string key = !string.IsNullOrEmpty(trimmedId)
                        ? "id:" + trimmedId
                        : "t:" + trimmedTitle.ToLowerInvariant();
                    string id = !string.IsNullOrEmpty(trimmedId) ? trimmedId : trimmedTitle;
                    if (string.IsNullOrWhiteSpace(id)) continue;

                    CompanionReminderDto candidate = r.Clone();
                    candidate.id = id;
                    if (candidate.deleted) candidate.enabled = false;

                    if (!byId.TryGetValue(key, out CompanionReminderDto existing))
                    {
                        byId[key] = candidate;
                        continue;
                    }

                    bool candidateWins;
                    if (candidate.updatedAtMs != existing.updatedAtMs)
                    {
                        candidateWins = candidate.updatedAtMs > existing.updatedAtMs;
                    }
                    else if (candidate.deleted != existing.deleted)
                    {
                        candidateWins = candidate.deleted;
                    }
                    else if (candidate.dueAtMs != existing.dueAtMs)
                    {
                        candidateWins = candidate.dueAtMs > existing.dueAtMs;
                    }
                    else if (candidate.enabled != existing.enabled)
                    {
                        candidateWins = candidate.enabled;
                    }
                    else
                    {
                        int titleCmp = string.CompareOrdinal(candidate.title ?? string.Empty, existing.title ?? string.Empty);
                        candidateWins = titleCmp != 0
                            ? titleCmp > 0
                            : candidate.repeatIntervalMinutes > existing.repeatIntervalMinutes;
                    }

                    if (candidateWins)
                    {
                        byId[key] = candidate;
                    }
                }
            }

            Add(localReminders);
            Add(remoteReminders);

            var list = new List<CompanionReminderDto>(byId.Values);
            list.Sort((a, b) =>
            {
                int delCmp = a.deleted.CompareTo(b.deleted);
                if (delCmp != 0) return delCmp;
                long aKey = Math.Max(a.updatedAtMs, a.dueAtMs);
                long bKey = Math.Max(b.updatedAtMs, b.dueAtMs);
                int tsCmp = bKey.CompareTo(aKey);
                return tsCmp != 0 ? tsCmp : string.CompareOrdinal(a.id, b.id);
            });

            int cap = Math.Max(0, maxItems);
            if (list.Count > cap)
            {
                list.RemoveRange(cap, list.Count - cap);
            }
            return list;
        }

        public static List<QuickNoteDto> MergeQuickNotes(
            List<QuickNoteDto> localNotes,
            List<QuickNoteDto> remoteNotes,
            int maxItems = CompanionBackupSerializer.MaxQuickNotes)
        {
            var byId = new Dictionary<string, QuickNoteDto>(StringComparer.Ordinal);
            void Add(List<QuickNoteDto> list)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    QuickNoteDto n = list[i];
                    if (n == null) continue;
                    if (string.IsNullOrWhiteSpace(n.title) && string.IsNullOrWhiteSpace(n.body) && !n.deleted) continue;
                    string id = !string.IsNullOrWhiteSpace(n.id) ? n.id.Trim() : Guid.NewGuid().ToString("N");

                    QuickNoteDto candidate = n.Clone();
                    candidate.id = id;
                    if (candidate.updatedAtMs <= 0L) candidate.updatedAtMs = Math.Max(0L, candidate.createdAtMs);
                    if (candidate.deleted) candidate.pinned = false;

                    if (!byId.TryGetValue(id, out QuickNoteDto existing))
                    {
                        byId[id] = candidate;
                        continue;
                    }

                    bool candidateWins;
                    if (candidate.updatedAtMs != existing.updatedAtMs)
                    {
                        candidateWins = candidate.updatedAtMs > existing.updatedAtMs;
                    }
                    else if (candidate.deleted != existing.deleted)
                    {
                        candidateWins = candidate.deleted;
                    }
                    else if (candidate.pinned != existing.pinned)
                    {
                        candidateWins = candidate.pinned;
                    }
                    else
                    {
                        int candBodyLen = candidate.body?.Length ?? 0;
                        int existBodyLen = existing.body?.Length ?? 0;
                        if (candBodyLen != existBodyLen)
                        {
                            candidateWins = candBodyLen > existBodyLen;
                        }
                        else
                        {
                            int bodyCmp = string.CompareOrdinal(candidate.body ?? string.Empty, existing.body ?? string.Empty);
                            candidateWins = bodyCmp != 0
                                ? bodyCmp > 0
                                : string.CompareOrdinal(candidate.title ?? string.Empty, existing.title ?? string.Empty) > 0;
                        }
                    }

                    QuickNoteDto winner = candidateWins ? candidate : existing;
                    if (existing.createdAtMs > 0L && candidate.createdAtMs > 0L)
                    {
                        winner.createdAtMs = Math.Min(existing.createdAtMs, candidate.createdAtMs);
                    }
                    else
                    {
                        winner.createdAtMs = Math.Max(existing.createdAtMs, candidate.createdAtMs);
                    }
                    byId[id] = winner;
                }
            }

            Add(localNotes);
            Add(remoteNotes);

            var list = new List<QuickNoteDto>(byId.Values);
            list.Sort((a, b) =>
            {
                int delCmp = a.deleted.CompareTo(b.deleted);
                if (delCmp != 0) return delCmp;
                int pinCmp = b.pinned.CompareTo(a.pinned);
                if (pinCmp != 0) return pinCmp;
                int tsCmp = b.updatedAtMs.CompareTo(a.updatedAtMs);
                return tsCmp != 0 ? tsCmp : string.CompareOrdinal(a.id, b.id);
            });

            int cap = Math.Max(0, maxItems);
            if (list.Count > cap)
            {
                list.RemoveRange(cap, list.Count - cap);
            }
            return list;
        }

        /// <summary>
        /// Deterministic, commutative, and idempotent join-semilattice merge for FSRS cards
        /// matching Android LanSyncMergeEngine.mergeFsrsCards 1:1.
        /// </summary>
        public static List<FsrsCardStateDto> MergeFsrsCards(
            List<FsrsCardStateDto> localCards,
            List<FsrsCardStateDto> remoteCards,
            int maxItems = CompanionBackupSerializer.MaxRagChunks)
        {
            var byKey = new Dictionary<string, FsrsCardStateDto>(StringComparer.OrdinalIgnoreCase);

            void Fold(List<FsrsCardStateDto> list)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    FsrsCardStateDto clean = CompanionBackupSerializer.SanitizeFsrsCard(list[i]);
                    if (clean == null) continue;
                    if (!byKey.TryGetValue(clean.cardKey, out FsrsCardStateDto existing))
                    {
                        byKey[clean.cardKey] = clean;
                    }
                    else
                    {
                        byKey[clean.cardKey] = MergeSingleFsrsCard(existing, clean);
                    }
                }
            }

            Fold(localCards);
            Fold(remoteCards);

            var merged = new List<FsrsCardStateDto>(byKey.Values);
            merged.Sort((a, b) =>
            {
                int updCmp = b.updatedAtUtcMs.CompareTo(a.updatedAtUtcMs);
                if (updCmp != 0) return updCmp;
                int revCmp = b.lastReviewUtcMs.CompareTo(a.lastReviewUtcMs);
                if (revCmp != 0) return revCmp;
                return string.CompareOrdinal(a.cardKey, b.cardKey);
            });

            int cap = Math.Max(0, maxItems);
            if (merged.Count > cap)
            {
                merged.RemoveRange(cap, merged.Count - cap);
            }
            return merged;
        }

        private static FsrsCardStateDto MergeSingleFsrsCard(FsrsCardStateDto a, FsrsCardStateDto b)
        {
            bool aWins = CompareFsrsScheduleTuple(a, b) >= 0;
            FsrsCardStateDto winner = aWins ? a : b;
            FsrsCardStateDto loser = aWins ? b : a;
            return new FsrsCardStateDto
            {
                cardKey = winner.cardKey,
                docId = JoinFsrsDocId(winner.docId, loser.docId),
                stabilityDays = winner.stabilityDays,
                difficulty = winner.difficulty,
                reps = Math.Max(winner.reps, loser.reps),
                lapses = Math.Max(winner.lapses, loser.lapses),
                state = winner.state,
                lastReviewUtcMs = winner.lastReviewUtcMs,
                dueUtcMs = winner.dueUtcMs,
                updatedAtUtcMs = winner.updatedAtUtcMs
            };
        }

        private static string JoinFsrsDocId(string a, string b)
        {
            if (string.IsNullOrEmpty(a)) return b ?? string.Empty;
            if (string.IsNullOrEmpty(b)) return a;
            return string.CompareOrdinal(a, b) >= 0 ? a : b;
        }

        private static int CompareFsrsScheduleTuple(FsrsCardStateDto a, FsrsCardStateDto b)
        {
            int cmp = a.updatedAtUtcMs.CompareTo(b.updatedAtUtcMs);
            if (cmp != 0) return cmp;
            cmp = a.lastReviewUtcMs.CompareTo(b.lastReviewUtcMs);
            if (cmp != 0) return cmp;
            cmp = a.dueUtcMs.CompareTo(b.dueUtcMs);
            if (cmp != 0) return cmp;
            long aStab = (long)Math.Floor((double)a.stabilityDays * 10000.0 + 0.5);
            long bStab = (long)Math.Floor((double)b.stabilityDays * 10000.0 + 0.5);
            cmp = aStab.CompareTo(bStab);
            if (cmp != 0) return cmp;
            long aDiff = (long)Math.Floor((double)a.difficulty * 10000.0 + 0.5);
            long bDiff = (long)Math.Floor((double)b.difficulty * 10000.0 + 0.5);
            cmp = aDiff.CompareTo(bDiff);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.state, b.state);
            if (cmp != 0) return cmp;
            return string.CompareOrdinal(a.cardKey, b.cardKey);
        }

        /// <summary>
        /// Deterministic, commutative, associative, and idempotent join-semilattice merge
        /// for PhotoWallStateDto matching Android LanSyncMergeEngine.mergePhotoWallStates 1:1.
        /// </summary>
        public static PhotoWallStateDto MergePhotoWallStates(
            PhotoWallStateDto localState,
            PhotoWallStateDto remoteState)
        {
            if (localState == null && remoteState == null) return PhotoWallStateDto.CreateDefault();
            if (localState == null) return CompanionBackupSerializer.SanitizePhotoWallState(remoteState);
            if (remoteState == null) return CompanionBackupSerializer.SanitizePhotoWallState(localState);

            PhotoWallStateDto l = CompanionBackupSerializer.SanitizePhotoWallState(localState);
            PhotoWallStateDto r = CompanionBackupSerializer.SanitizePhotoWallState(remoteState);

            PhotoWallStateDto winner = ComparePhotoWallSelectionTuple(l, r) >= 0 ? l : r;

            var mergedKeepsakes = new List<string>(l.unlockedKeepsakeIds.Count + r.unlockedKeepsakeIds.Count);
            mergedKeepsakes.AddRange(l.unlockedKeepsakeIds);
            mergedKeepsakes.AddRange(r.unlockedKeepsakeIds);

            var mergedTeacups = new List<string>(l.unlockedTeacupIds.Count + r.unlockedTeacupIds.Count);
            mergedTeacups.AddRange(l.unlockedTeacupIds);
            mergedTeacups.AddRange(r.unlockedTeacupIds);

            var mergedSeen = new List<string>(l.seenMilestoneMemoryIds.Count + r.seenMilestoneMemoryIds.Count);
            mergedSeen.AddRange(l.seenMilestoneMemoryIds);
            mergedSeen.AddRange(r.seenMilestoneMemoryIds);

            return CompanionBackupSerializer.SanitizePhotoWallState(new PhotoWallStateDto
            {
                framedPhotoEntryId = winner.framedPhotoEntryId,
                framedMemoryBlockId = winner.framedMemoryBlockId,
                framedMemoryQuote = winner.framedMemoryQuote,
                activeKeepsakeSlot = winner.activeKeepsakeSlot,
                activeTeacupStyle = winner.activeTeacupStyle,
                unlockedKeepsakeIds = mergedKeepsakes,
                unlockedTeacupIds = mergedTeacups,
                seenMilestoneMemoryIds = mergedSeen,
                pendingOfferMemoryId = winner.pendingOfferMemoryId,
                recollectionCount = Math.Max(l.recollectionCount, r.recollectionCount),
                updatedAtUtcMs = winner.updatedAtUtcMs
            });
        }

        private static int ComparePhotoWallSelectionTuple(PhotoWallStateDto a, PhotoWallStateDto b)
        {
            int cmp = a.updatedAtUtcMs.CompareTo(b.updatedAtUtcMs);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.framedPhotoEntryId, b.framedPhotoEntryId);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.framedMemoryBlockId, b.framedMemoryBlockId);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.activeKeepsakeSlot, b.activeKeepsakeSlot);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.activeTeacupStyle, b.activeTeacupStyle);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.pendingOfferMemoryId, b.pendingOfferMemoryId);
            if (cmp != 0) return cmp;
            return string.CompareOrdinal(a.framedMemoryQuote, b.framedMemoryQuote);
        }

        /// <summary>
        /// Deterministic, commutative, associative, and idempotent LWW join-semilattice merge
        /// for WardrobeStudioStateDto matching Android LanSyncMergeEngine.mergeWardrobeStudioStates 1:1.
        /// </summary>
        public static WardrobeStudioStateDto MergeWardrobeStudioStates(
            WardrobeStudioStateDto localState,
            WardrobeStudioStateDto remoteState)
        {
            if (localState == null && remoteState == null) return WardrobeStudioStateDto.CreateDefault();
            if (localState == null) return CompanionBackupSerializer.SanitizeWardrobeStudioState(remoteState);
            if (remoteState == null) return CompanionBackupSerializer.SanitizeWardrobeStudioState(localState);

            WardrobeStudioStateDto l = CompanionBackupSerializer.SanitizeWardrobeStudioState(localState);
            WardrobeStudioStateDto r = CompanionBackupSerializer.SanitizeWardrobeStudioState(remoteState);
            return CompareWardrobeStudioTuple(l, r) >= 0 ? l.Clone() : r.Clone();
        }

        private static int CompareWardrobeStudioTuple(WardrobeStudioStateDto a, WardrobeStudioStateDto b)
        {
            int cmp = a.updatedAtUtcMs.CompareTo(b.updatedAtUtcMs);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.fabricPresetId, b.fabricPresetId);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.weaveMode, b.weaveMode);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.primaryTintHex, b.primaryTintHex);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.accentTintHex, b.accentTintHex);
            if (cmp != 0) return cmp;
            long aRough = (long)Math.Floor((double)a.roughness01 * 10000.0 + 0.5);
            long bRough = (long)Math.Floor((double)b.roughness01 * 10000.0 + 0.5);
            cmp = aRough.CompareTo(bRough);
            if (cmp != 0) return cmp;
            long aSheen = (long)Math.Floor((double)a.sheen01 * 10000.0 + 0.5);
            long bSheen = (long)Math.Floor((double)b.sheen01 * 10000.0 + 0.5);
            cmp = aSheen.CompareTo(bSheen);
            if (cmp != 0) return cmp;
            long aMetal = (long)Math.Floor((double)a.metallicTrim01 * 10000.0 + 0.5);
            long bMetal = (long)Math.Floor((double)b.metallicTrim01 * 10000.0 + 0.5);
            cmp = aMetal.CompareTo(bMetal);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.eyewearId, b.eyewearId);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.headwearId, b.headwearId);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.neckwearId, b.neckwearId);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.shouldersId, b.shouldersId);
            if (cmp != 0) return cmp;
            return a.deskChairCollidersEnabled.CompareTo(b.deskChairCollidersEnabled);
        }

        /// <summary>
        /// Deterministic, commutative, associative, and idempotent join-semilattice merge
        /// for SocraticDebateStateDto matching Android LanSyncMergeEngine.mergeSocraticDebateStates 1:1.
        /// </summary>
        public static SocraticDebateStateDto MergeSocraticDebateStates(
            SocraticDebateStateDto localState,
            SocraticDebateStateDto remoteState)
        {
            if (localState == null && remoteState == null) return SocraticDebateStateDto.CreateDefault();
            if (localState == null) return CompanionBackupSerializer.SanitizeSocraticDebateState(remoteState);
            if (remoteState == null) return CompanionBackupSerializer.SanitizeSocraticDebateState(localState);

            SocraticDebateStateDto l = CompanionBackupSerializer.SanitizeSocraticDebateState(localState);
            SocraticDebateStateDto r = CompanionBackupSerializer.SanitizeSocraticDebateState(remoteState);

            SocraticDebateStateDto prefWinner = CompareSocraticDebatePrefTuple(l, r) >= 0 ? l : r;
            var mergedById = new Dictionary<string, SocraticDebateTakeawayDto>(StringComparer.OrdinalIgnoreCase);

            void Absorb(List<SocraticDebateTakeawayDto> list)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    SocraticDebateTakeawayDto item = list[i];
                    if (item == null || string.IsNullOrWhiteSpace(item.takeawayId)) continue;
                    string key = item.takeawayId.Trim();
                    if (!mergedById.TryGetValue(key, out SocraticDebateTakeawayDto cur) ||
                        CompareSocraticTakeawayTuple(item, cur) > 0)
                    {
                        mergedById[key] = item.Clone();
                    }
                }
            }

            Absorb(l.savedTakeaways);
            Absorb(r.savedTakeaways);

            var mergedTakeaways = new List<SocraticDebateTakeawayDto>(mergedById.Values);
            mergedTakeaways.Sort((a, b) =>
            {
                int upd = b.updatedAtUtcMs.CompareTo(a.updatedAtUtcMs);
                if (upd != 0) return upd;
                int cr = b.createdAtUtcMs.CompareTo(a.createdAtUtcMs);
                return cr != 0 ? cr : string.CompareOrdinal(a.takeawayId, b.takeawayId);
            });
            if (mergedTakeaways.Count > CompanionBackupSerializer.MaxSavedDebateTakeaways)
            {
                mergedTakeaways.RemoveRange(
                    CompanionBackupSerializer.MaxSavedDebateTakeaways,
                    mergedTakeaways.Count - CompanionBackupSerializer.MaxSavedDebateTakeaways);
            }

            return CompanionBackupSerializer.SanitizeSocraticDebateState(new SocraticDebateStateDto
            {
                activePartnerPresetId = prefWinner.activePartnerPresetId,
                activePartnerCharacterId = prefWinner.activePartnerCharacterId,
                boardVisibleOnDesk = prefWinner.boardVisibleOnDesk,
                completedDebatesCount = Math.Max(l.completedDebatesCount, r.completedDebatesCount),
                savedTakeaways = mergedTakeaways,
                updatedAtUtcMs = Math.Max(l.updatedAtUtcMs, r.updatedAtUtcMs)
            });
        }

        private static int CompareSocraticDebatePrefTuple(SocraticDebateStateDto a, SocraticDebateStateDto b)
        {
            int cmp = a.updatedAtUtcMs.CompareTo(b.updatedAtUtcMs);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.activePartnerPresetId, b.activePartnerPresetId);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.activePartnerCharacterId, b.activePartnerCharacterId);
            if (cmp != 0) return cmp;
            return a.boardVisibleOnDesk.CompareTo(b.boardVisibleOnDesk);
        }

        private static int CompareSocraticTakeawayTuple(SocraticDebateTakeawayDto a, SocraticDebateTakeawayDto b)
        {
            int cmp = a.updatedAtUtcMs.CompareTo(b.updatedAtUtcMs);
            if (cmp != 0) return cmp;
            cmp = a.deleted.CompareTo(b.deleted);
            if (cmp != 0) return cmp;
            cmp = a.createdAtUtcMs.CompareTo(b.createdAtUtcMs);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.topic, b.topic);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.synthesis, b.synthesis);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.proSummary, b.proSummary);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.conSummary, b.conSummary);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.sourceDocId, b.sourceDocId);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.fsrsCardKey, b.fsrsCardKey);
            if (cmp != 0) return cmp;
            int aCount = a.citations != null ? a.citations.Count : 0;
            int bCount = b.citations != null ? b.citations.Count : 0;
            cmp = aCount.CompareTo(bCount);
            if (cmp != 0) return cmp;
            for (int i = 0; i < aCount; i++)
            {
                cmp = string.CompareOrdinal(a.citations[i] ?? string.Empty, b.citations[i] ?? string.Empty);
                if (cmp != 0) return cmp;
            }
            return string.CompareOrdinal(a.takeawayId, b.takeawayId);
        }

        /// <summary>
        /// Deterministic, commutative, associative, and idempotent join-semilattice merge
        /// for ScrapbookStateDto matching Android LanSyncMergeEngine.mergeScrapbookStates 1:1.
        /// Enforces earliest firstCompanionDayIso, monotone grow-only redactedMemoryIds (stripped
        /// from chapter sourceMemoryIds), tombstone-preserving LWW chapter merge, and union watched episodes.
        /// </summary>
        public static ScrapbookStateDto MergeScrapbookStates(
            ScrapbookStateDto localState,
            ScrapbookStateDto remoteState)
        {
            if (localState == null && remoteState == null) return ScrapbookStateDto.CreateDefault();
            if (localState == null) return CompanionBackupSerializer.SanitizeScrapbookState(remoteState);
            if (remoteState == null) return CompanionBackupSerializer.SanitizeScrapbookState(localState);

            ScrapbookStateDto l = CompanionBackupSerializer.SanitizeScrapbookState(localState);
            ScrapbookStateDto r = CompanionBackupSerializer.SanitizeScrapbookState(remoteState);

            string earliestDay = ChooseEarliestIsoDate(l.firstCompanionDayIso, r.firstCompanionDayIso);

            // Monotone grow-only redaction union with deterministic Ordinal-min case tie-break
            var combinedRedacted = new List<string>(l.redactedMemoryIds.Count + r.redactedMemoryIds.Count);
            combinedRedacted.AddRange(l.redactedMemoryIds);
            combinedRedacted.AddRange(r.redactedMemoryIds);
            List<string> mergedRedacted = CompanionBackupSerializer.DedupeCaseInsensitiveOrdinalMin(
                combinedRedacted,
                s => (s ?? string.Empty).Trim(),
                CompanionBackupSerializer.MaxScrapbookRedactedMemoryIds);
            var redactedSet = new HashSet<string>(mergedRedacted, StringComparer.OrdinalIgnoreCase);

            // Union watched anniversary episodes with deterministic Ordinal-min case tie-break
            var combinedWatched = new List<string>(l.watchedAnniversaryEpisodeIds.Count + r.watchedAnniversaryEpisodeIds.Count);
            combinedWatched.AddRange(l.watchedAnniversaryEpisodeIds);
            combinedWatched.AddRange(r.watchedAnniversaryEpisodeIds);
            List<string> mergedWatched = CompanionBackupSerializer.DedupeCaseInsensitiveOrdinalMin(
                combinedWatched,
                s => (s ?? string.Empty).Trim(),
                CompanionBackupSerializer.MaxScrapbookWatchedEpisodes);

            // Deterministic LWW chapter merge preserving tombstones & stripping redacted sourceMemoryIds
            var mergedById = new Dictionary<string, ScrapbookChapterDto>(StringComparer.OrdinalIgnoreCase);
            void AbsorbChapters(List<ScrapbookChapterDto> list)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    ScrapbookChapterDto clean = CompanionBackupSerializer.SanitizeScrapbookChapter(list[i], redactedSet);
                    if (clean == null || string.IsNullOrWhiteSpace(clean.chapterId)) continue;
                    string key = clean.chapterId.Trim();
                    if (!mergedById.TryGetValue(key, out ScrapbookChapterDto cur) ||
                        CompanionBackupSerializer.CompareScrapbookChapterForDedup(clean, cur) > 0)
                    {
                        mergedById[key] = clean;
                    }
                }
            }
            AbsorbChapters(l.chapters);
            AbsorbChapters(r.chapters);

            var mergedChapters = new List<ScrapbookChapterDto>(mergedById.Values);
            mergedChapters.Sort((a, b) =>
            {
                int upd = b.updatedAtUtcMs.CompareTo(a.updatedAtUtcMs);
                if (upd != 0) return upd;
                int cr = b.createdAtUtcMs.CompareTo(a.createdAtUtcMs);
                return cr != 0 ? cr : string.CompareOrdinal(a.chapterId, b.chapterId);
            });
            if (mergedChapters.Count > CompanionBackupSerializer.MaxScrapbookChapters)
            {
                mergedChapters.RemoveRange(
                    CompanionBackupSerializer.MaxScrapbookChapters,
                    mergedChapters.Count - CompanionBackupSerializer.MaxScrapbookChapters);
            }

            return CompanionBackupSerializer.SanitizeScrapbookState(new ScrapbookStateDto
            {
                firstCompanionDayIso = earliestDay,
                chapters = mergedChapters,
                watchedAnniversaryEpisodeIds = mergedWatched,
                redactedMemoryIds = mergedRedacted,
                updatedAtUtcMs = Math.Max(l.updatedAtUtcMs, r.updatedAtUtcMs)
            });
        }

        private static string ChooseEarliestIsoDate(string a, string b)
        {
            string ca = CompanionBackupSerializer.NormalizeIsoDateOrEmpty(a);
            string cb = CompanionBackupSerializer.NormalizeIsoDateOrEmpty(b);
            if (ca.Length == 0) return cb;
            if (cb.Length == 0) return ca;
            return string.CompareOrdinal(ca, cb) <= 0 ? ca : cb;
        }

        /// <summary>
        /// Cross-device redaction reconciliation (C2): scrubs any redacted memory IDs &amp; matching
        /// content prefix needles from merged Scrapbook chapters AND merged Photo-Wall state, and
        /// revokes episode approval on chapters whose source memories were remotely redacted when
        /// the underlying memory text is unavailable for exact scrubbing.
        /// </summary>
        public static bool ReconcileScrapbookRedactions(
            ScrapbookStateDto mergedScrapbook,
            PhotoWallStateDto mergedPhotoWall,
            IReadOnlyList<MemoryBlockDto> memoryBlocks,
            ScrapbookStateDto sourceA = null,
            ScrapbookStateDto sourceB = null)
        {
            if (mergedScrapbook?.redactedMemoryIds == null || mergedScrapbook.redactedMemoryIds.Count == 0)
            {
                return false;
            }

            var redactedIds = new HashSet<string>(mergedScrapbook.redactedMemoryIds, StringComparer.OrdinalIgnoreCase);
            var knownRedactedBlockIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var needles = new List<string>();
            var seenNeedles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (memoryBlocks != null)
            {
                for (int i = 0; i < memoryBlocks.Count; i++)
                {
                    MemoryBlockDto b = memoryBlocks[i];
                    if (b == null || string.IsNullOrWhiteSpace(b.id) || !redactedIds.Contains(b.id.Trim())) continue;
                    knownRedactedBlockIds.Add(b.id.Trim());
                    if (string.IsNullOrWhiteSpace(b.content)) continue;
                    List<string> blockNeedles = Creative.LivingScrapbookService.BuildRedactionNeedles(b.content);
                    for (int n = 0; n < blockNeedles.Count; n++)
                    {
                        if (seenNeedles.Add(blockNeedles[n])) needles.Add(blockNeedles[n]);
                    }
                }
            }
            needles.Sort((x, y) => y.Length.CompareTo(x.Length));

            bool changed = false;

            // Track chapters that referenced a now-redacted sourceMemoryId prior to merge
            var chaptersWithMissingRedactedSource = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void ScanSources(ScrapbookStateDto src)
            {
                if (src?.chapters == null) return;
                for (int i = 0; i < src.chapters.Count; i++)
                {
                    ScrapbookChapterDto ch = src.chapters[i];
                    if (ch == null || string.IsNullOrWhiteSpace(ch.chapterId) || ch.sourceMemoryIds == null) continue;
                    for (int j = 0; j < ch.sourceMemoryIds.Count; j++)
                    {
                        string mid = (ch.sourceMemoryIds[j] ?? string.Empty).Trim();
                        if (mid.Length > 0 && redactedIds.Contains(mid) && !knownRedactedBlockIds.Contains(mid))
                        {
                            chaptersWithMissingRedactedSource.Add(ch.chapterId.Trim());
                        }
                    }
                }
            }
            ScanSources(sourceA);
            ScanSources(sourceB);

            if (mergedScrapbook.chapters != null)
            {
                for (int i = 0; i < mergedScrapbook.chapters.Count; i++)
                {
                    ScrapbookChapterDto ch = mergedScrapbook.chapters[i];
                    if (ch == null) continue;
                    bool chChanged = false;
                    if (!string.IsNullOrEmpty(ch.summary) && needles.Count > 0)
                    {
                        string scrubbed = Creative.LivingScrapbookService.ScrubTextWithNeedles(ch.summary, needles);
                        if (!string.Equals(scrubbed, ch.summary, StringComparison.Ordinal))
                        {
                            ch.summary = scrubbed;
                            chChanged = true;
                        }
                    }
                    if (!string.IsNullOrEmpty(ch.title) && needles.Count > 0)
                    {
                        string scrubbedTitle = Creative.LivingScrapbookService.ScrubTextWithNeedles(ch.title, needles);
                        if (!string.Equals(scrubbedTitle, ch.title, StringComparison.Ordinal))
                        {
                            ch.title = "Redacted Memory Chapter";
                            chChanged = true;
                        }
                    }
                    if (!string.IsNullOrWhiteSpace(ch.chapterId) &&
                        chaptersWithMissingRedactedSource.Contains(ch.chapterId.Trim()))
                    {
                        if (ch.approvedForEpisodes || !string.IsNullOrEmpty(ch.summary))
                        {
                            ch.approvedForEpisodes = false;
                            ch.summary = string.Empty;
                            chChanged = true;
                        }
                    }
                    if (chChanged) changed = true;
                }
            }

            if (mergedPhotoWall != null)
            {
                if (!string.IsNullOrWhiteSpace(mergedPhotoWall.framedMemoryBlockId) &&
                    redactedIds.Contains(mergedPhotoWall.framedMemoryBlockId.Trim()))
                {
                    mergedPhotoWall.framedMemoryBlockId = string.Empty;
                    mergedPhotoWall.framedMemoryQuote = string.Empty;
                    changed = true;
                }
                if (!string.IsNullOrWhiteSpace(mergedPhotoWall.pendingOfferMemoryId) &&
                    redactedIds.Contains(mergedPhotoWall.pendingOfferMemoryId.Trim()))
                {
                    mergedPhotoWall.pendingOfferMemoryId = string.Empty;
                    changed = true;
                }
                if (!string.IsNullOrWhiteSpace(mergedPhotoWall.framedMemoryQuote) && needles.Count > 0)
                {
                    string scrubbedQuote = Creative.LivingScrapbookService.ScrubTextWithNeedles(mergedPhotoWall.framedMemoryQuote, needles);
                    if (!string.Equals(scrubbedQuote, mergedPhotoWall.framedMemoryQuote, StringComparison.Ordinal))
                    {
                        mergedPhotoWall.framedMemoryQuote = scrubbedQuote == "[redacted]" ? string.Empty : scrubbedQuote;
                        changed = true;
                    }
                }
            }

            return changed;
        }

        /// <summary>
        /// Deterministic, commutative, and idempotent merge for ChoreographyCoachStateDto matching
        /// Android LanSyncMergeEngine.mergeChoreographyCoachStates 1:1.
        /// </summary>
        public static ChoreographyCoachStateDto MergeChoreographyCoachStates(
            ChoreographyCoachStateDto localState,
            ChoreographyCoachStateDto remoteState)
        {
            if (localState == null && remoteState == null) return ChoreographyCoachStateDto.CreateDefault();
            if (localState == null) return CompanionBackupSerializer.SanitizeChoreographyCoachState(remoteState);
            if (remoteState == null) return CompanionBackupSerializer.SanitizeChoreographyCoachState(localState);

            ChoreographyCoachStateDto l = CompanionBackupSerializer.SanitizeChoreographyCoachState(localState);
            ChoreographyCoachStateDto r = CompanionBackupSerializer.SanitizeChoreographyCoachState(remoteState);

            int mergedLatency;
            if (l.updatedAtUtcMs > r.updatedAtUtcMs) mergedLatency = l.latencyOffsetMs;
            else if (r.updatedAtUtcMs > l.updatedAtUtcMs) mergedLatency = r.latencyOffsetMs;
            else mergedLatency = Math.Max(l.latencyOffsetMs, r.latencyOffsetMs);

            var combined = new List<ChoreographyCoachRecordDto>(l.records.Count + r.records.Count);
            combined.AddRange(l.records);
            combined.AddRange(r.records);

            return CompanionBackupSerializer.SanitizeChoreographyCoachState(new ChoreographyCoachStateDto
            {
                latencyOffsetMs = mergedLatency,
                totalSessionsCompleted = Math.Max(l.totalSessionsCompleted, r.totalSessionsCompleted),
                totalPerfectBeats = Math.Max(l.totalPerfectBeats, r.totalPerfectBeats),
                records = combined,
                updatedAtUtcMs = Math.Max(l.updatedAtUtcMs, r.updatedAtUtcMs)
            });
        }

        /// <summary>
        /// Deterministic, commutative, and idempotent join-semilattice merge for U18 CRDT delta watermarks
        /// and deletion tombstones, matching Android LanSyncMergeEngine.mergeCrdtSyncMeta 1:1.
        /// </summary>
        public static CrdtSyncMetaDto MergeCrdtSyncMeta(CrdtSyncMetaDto localMeta, CrdtSyncMetaDto remoteMeta)
        {
            if (localMeta == null && remoteMeta == null) return null;
            if (localMeta == null) return CompanionBackupSerializer.SanitizeCrdtSyncMeta(remoteMeta);
            if (remoteMeta == null) return CompanionBackupSerializer.SanitizeCrdtSyncMeta(localMeta);

            CrdtSyncMetaDto l = CompanionBackupSerializer.SanitizeCrdtSyncMeta(localMeta);
            CrdtSyncMetaDto r = CompanionBackupSerializer.SanitizeCrdtSyncMeta(remoteMeta);

            var combinedWm = new List<CrdtDomainWatermarkDto>(l.domainWatermarks.Count + r.domainWatermarks.Count);
            combinedWm.AddRange(l.domainWatermarks);
            combinedWm.AddRange(r.domainWatermarks);

            var combinedTombs = new List<CrdtTombstoneDto>(l.tombstones.Count + r.tombstones.Count);
            combinedTombs.AddRange(l.tombstones);
            combinedTombs.AddRange(r.tombstones);

            string mergedPeerId;
            if (l.hlcUtcMs > r.hlcUtcMs) mergedPeerId = l.peerId;
            else if (r.hlcUtcMs > l.hlcUtcMs) mergedPeerId = r.peerId;
            else mergedPeerId = string.CompareOrdinal(l.peerId, r.peerId) >= 0 ? l.peerId : r.peerId;

            return CompanionBackupSerializer.SanitizeCrdtSyncMeta(new CrdtSyncMetaDto
            {
                peerId = mergedPeerId,
                hlcUtcMs = Math.Max(l.hlcUtcMs, r.hlcUtcMs),
                domainWatermarks = combinedWm,
                tombstones = combinedTombs
            });
        }

        private static void ApplyCrdtTombstones(
            CrdtSyncMetaDto crdtMeta,
            List<QuickNoteDto> quickNotes,
            List<CompanionReminderDto> reminders)
        {
            if (crdtMeta?.tombstones == null || crdtMeta.tombstones.Count == 0) return;

            var noteTombs = new Dictionary<string, long>(StringComparer.Ordinal);
            var remTombs = new Dictionary<string, long>(StringComparer.Ordinal);
            for (int i = 0; i < crdtMeta.tombstones.Count; i++)
            {
                CrdtTombstoneDto t = crdtMeta.tombstones[i];
                if (t == null || string.IsNullOrEmpty(t.itemId)) continue;
                if (string.Equals(t.domain, "quickNotes", StringComparison.Ordinal))
                {
                    if (!noteTombs.TryGetValue(t.itemId, out long prev) || t.deletedAtMs > prev)
                        noteTombs[t.itemId] = t.deletedAtMs;
                }
                else if (string.Equals(t.domain, "reminders", StringComparison.Ordinal))
                {
                    if (!remTombs.TryGetValue(t.itemId, out long prev) || t.deletedAtMs > prev)
                        remTombs[t.itemId] = t.deletedAtMs;
                }
            }

            if (quickNotes != null && noteTombs.Count > 0)
            {
                for (int i = 0; i < quickNotes.Count; i++)
                {
                    QuickNoteDto n = quickNotes[i];
                    if (n != null && noteTombs.TryGetValue(n.id, out long delAt) && delAt >= n.updatedAtMs)
                    {
                        n.deleted = true;
                        n.pinned = false;
                        n.updatedAtMs = delAt;
                    }
                }
                quickNotes.Sort((a, b) =>
                {
                    int delCmp = a.deleted.CompareTo(b.deleted);
                    if (delCmp != 0) return delCmp;
                    int pinCmp = b.pinned.CompareTo(a.pinned);
                    if (pinCmp != 0) return pinCmp;
                    int tsCmp = b.updatedAtMs.CompareTo(a.updatedAtMs);
                    return tsCmp != 0 ? tsCmp : string.CompareOrdinal(a.id, b.id);
                });
            }

            if (reminders != null && remTombs.Count > 0)
            {
                for (int i = 0; i < reminders.Count; i++)
                {
                    CompanionReminderDto rem = reminders[i];
                    if (rem != null && remTombs.TryGetValue(rem.id, out long delAt) && delAt >= rem.updatedAtMs)
                    {
                        rem.deleted = true;
                        rem.enabled = false;
                        rem.updatedAtMs = delAt;
                    }
                }
                reminders.Sort((a, b) =>
                {
                    int delCmp = a.deleted.CompareTo(b.deleted);
                    if (delCmp != 0) return delCmp;
                    long aKey = Math.Max(a.updatedAtMs, a.dueAtMs);
                    long bKey = Math.Max(b.updatedAtMs, b.dueAtMs);
                    int tsCmp = bKey.CompareTo(aKey);
                    return tsCmp != 0 ? tsCmp : string.CompareOrdinal(a.id, b.id);
                });
            }
        }

        private static CompanionSettingsDto MergeCompanionSettings(
            CompanionSettingsDto local,
            CompanionSettingsDto remote,
            bool adoptRemote)
        {
            CompanionSettingsDto baseLocal = local != null ? local.Clone() : new CompanionSettingsDto();
            if (!adoptRemote || remote == null)
            {
                return baseLocal;
            }

            CompanionSettingsDto merged = remote.Clone();
            // Always preserve Desktop activeModelSource and Desktop backdropPreset if remote came from Android default
            merged.activeModelSource = baseLocal.activeModelSource;
            if (!string.IsNullOrWhiteSpace(baseLocal.backdropPreset))
            {
                merged.backdropPreset = baseLocal.backdropPreset;
            }
            return merged;
        }
    }
}
