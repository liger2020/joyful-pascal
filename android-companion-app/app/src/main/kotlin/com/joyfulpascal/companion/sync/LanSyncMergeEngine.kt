package com.joyfulpascal.companion.sync

import com.joyfulpascal.companion.ai.CompanionBondAndRoutineEngine
import com.joyfulpascal.companion.ai.CompanionReminder
import com.joyfulpascal.companion.ai.PersonalAssistantActionParser
import com.joyfulpascal.companion.ai.QuickNoteItem
import com.joyfulpascal.companion.data.AssistantVaultStoreManager
import com.joyfulpascal.companion.data.CharacterRosterEntry
import com.joyfulpascal.companion.data.CharacterRosterStore
import com.joyfulpascal.companion.data.ChatMessage
import com.joyfulpascal.companion.data.ChoreographyCoachState
import com.joyfulpascal.companion.data.CompanionBondState
import com.joyfulpascal.companion.data.CompanionSettings
import com.joyfulpascal.companion.data.CompanionSyncBundle
import com.joyfulpascal.companion.data.CrdtSyncMeta
import com.joyfulpascal.companion.data.CreatorPackStoreManager
import com.joyfulpascal.companion.data.DailyFocusBucket
import com.joyfulpascal.companion.data.DataRepository
import com.joyfulpascal.companion.data.FsrsCardState
import com.joyfulpascal.companion.data.GroupChatTurn
import com.joyfulpascal.companion.data.MemoryBlock
import com.joyfulpascal.companion.data.ModPackSummary
import com.joyfulpascal.companion.data.PhotoDiaryEntrySummary
import com.joyfulpascal.companion.data.PhotoDiaryStoreManager
import com.joyfulpascal.companion.data.PhotoWallState
import com.joyfulpascal.companion.data.RagDocumentSummary
import com.joyfulpascal.companion.data.RagKnowledgeStoreManager
import com.joyfulpascal.companion.data.RosterStore
import com.joyfulpascal.companion.data.ScrapbookChapter
import com.joyfulpascal.companion.data.ScrapbookState
import com.joyfulpascal.companion.data.SocraticDebateState
import com.joyfulpascal.companion.data.SocraticDebateTakeaway
import com.joyfulpascal.companion.data.StoryArcProgress
import com.joyfulpascal.companion.data.WardrobeStudioState

import java.security.MessageDigest
import java.util.Locale
import java.util.UUID
import kotlin.math.floor

data class LanSyncMergeReport(
  val memoriesCount: Int,
  val chatMessagesCount: Int,
  val focusDaysCount: Int,
  val adoptedRemoteSettings: Boolean,
  val ragDocumentsCount: Int = 0,
  val photoDiaryCount: Int = 0,
  val creatorPacksCount: Int = 0,
  val remindersCount: Int = 0,
  val quickNotesCount: Int = 0,
  val fsrsCardsCount: Int = 0
) {
  fun toSummaryString(): String =
    "Synced: $memoriesCount memories, $chatMessagesCount chat msgs, $focusDaysCount focus days" +
      (if (remindersCount > 0) ", $remindersCount reminders" else "") +
      (if (quickNotesCount > 0) ", $quickNotesCount notes" else "") +
      (if (ragDocumentsCount > 0) ", $ragDocumentsCount study docs" else "") +
      (if (fsrsCardsCount > 0) ", $fsrsCardsCount study cards" else "") +
      (if (photoDiaryCount > 0) ", $photoDiaryCount photos" else "") +
      (if (creatorPacksCount > 0) ", $creatorPacksCount packs" else "")
}

/**
 * Deterministic, conflict-safe DTO v2 merge engine matching Desktop LanSyncMergeEngine.cs.
 */
object LanSyncMergeEngine {
  private const val MAX_MEMORY_BLOCKS = 80
  private const val MAX_MEMORY_CONTENT_LENGTH = 500
  private const val MAX_PINNED_MEMORIES = 50
  private const val MAX_CHAT_MESSAGES = 200
  private const val MAX_DAILY_FOCUS_DAYS = 28

  fun mergeBundles(
    local: CompanionSyncBundle,
    remote: CompanionSyncBundle
  ): Pair<CompanionSyncBundle, LanSyncMergeReport> {
    val mergedBlocks = mergeMemoryBlocks(
      local.memoryBlocks,
      remote.memoryBlocks,
      local.pinnedMemories,
      remote.pinnedMemories,
      maxOf(local.exportedAtMs, remote.exportedAtMs)
    )
    val mergedPinned = mergePinnedMemories(mergedBlocks, local.pinnedMemories, remote.pinnedMemories)
    val mergedChat = mergeChatHistory(local.chatHistory, remote.chatHistory)
    val mergedFocus = mergeDailyFocusHistory(local.resolveDailyFocusHistory(), remote.resolveDailyFocusHistory())
    val mergedArcs = mergeStoryArcs(local.storyArcs, remote.storyArcs)

    val adoptRemote = remote.exportedAtMs > local.exportedAtMs && remote.exportedAtMs > 0L
    val mergedSettings = mergeSettings(local.settings, remote.settings, adoptRemote)
    val mergedRoster = mergeCharacterRosters(local.characterRoster, remote.characterRoster)
    val mergedRagDocs = mergeRagDocuments(local.ragDocuments, remote.ragDocuments)
    val mergedPhotos = mergePhotoDiaryEntries(local.photoDiaryEntries, remote.photoDiaryEntries)
    val mergedPacks = mergeModPacks(local.creatorPacks, remote.creatorPacks)
    val mergedReminders = mergeReminders(local.reminders, remote.reminders)
    val mergedNotes = mergeQuickNotes(local.quickNotes, remote.quickNotes)
    val mergedBond = mergeBondStates(local.companionBondState, remote.companionBondState)
    val mergedFsrsCards = mergeFsrsCards(local.fsrsCards, remote.fsrsCards)
    val mergedPhotoWall = mergePhotoWallStates(local.photoWallState, remote.photoWallState)
    val mergedWardrobeStudio = mergeWardrobeStudioStates(local.wardrobeStudioState, remote.wardrobeStudioState)
    val mergedSocraticDebate = mergeSocraticDebateStates(local.socraticDebateState, remote.socraticDebateState)
    val rawMergedScrapbook = mergeScrapbookStates(local.scrapbookState, remote.scrapbookState)
    val mergedChoreographyCoach = mergeChoreographyCoachStates(local.choreographyCoachState, remote.choreographyCoachState)
    val mergedCrdtMeta = mergeCrdtSyncMeta(local.crdtSyncMeta, remote.crdtSyncMeta)
    val finalMergedNotes = applyCrdtNoteTombstones(mergedCrdtMeta, mergedNotes)
    val finalMergedReminders = applyCrdtReminderTombstones(mergedCrdtMeta, mergedReminders)
    val (mergedScrapbook, reconciledPhotoWall) = reconcileScrapbookRedactions(
      mergedScrapbook = rawMergedScrapbook,
      mergedPhotoWall = mergedPhotoWall,
      memoryBlocks = mergedBlocks,
      sourceA = local.scrapbookState,
      sourceB = remote.scrapbookState
    )

    val mergedBundle = CompanionSyncBundle(
      schemaVersion = 2,
      exportedAtMs = maxOf(local.exportedAtMs, remote.exportedAtMs),
      settings = mergedSettings,
      pinnedMemories = mergedPinned,
      memoryBlocks = mergedBlocks,
      chatHistory = mergedChat,
      dailyFocusHistory = mergedFocus,
      storyArcs = mergedArcs,
      characterRoster = mergedRoster,
      ragDocuments = mergedRagDocs,
      photoDiaryEntries = mergedPhotos,
      creatorPacks = mergedPacks,
      reminders = finalMergedReminders,
      quickNotes = finalMergedNotes,
      companionBondState = mergedBond,
      fsrsCards = mergedFsrsCards,
      photoWallState = reconciledPhotoWall,
      wardrobeStudioState = mergedWardrobeStudio,
      socraticDebateState = mergedSocraticDebate,
      scrapbookState = mergedScrapbook,
      choreographyCoachState = mergedChoreographyCoach,
      crdtSyncMeta = mergedCrdtMeta
    )

    val report = LanSyncMergeReport(
      memoriesCount = mergedBlocks.size,
      chatMessagesCount = mergedChat.size,
      focusDaysCount = mergedFocus.size,
      adoptedRemoteSettings = adoptRemote,
      ragDocumentsCount = mergedRagDocs.size,
      photoDiaryCount = mergedPhotos.size,
      creatorPacksCount = mergedPacks.size,
      remindersCount = finalMergedReminders.count { !it.deleted },
      quickNotesCount = finalMergedNotes.count { !it.deleted },
      fsrsCardsCount = mergedFsrsCards.size
    )
    return Pair(mergedBundle, report)
  }

  /**
   * Deterministic, commutative, and idempotent merge for CompanionBondState matching
   * Desktop LanSyncMergeEngine.MergeBondStates 1:1.
   */
  fun mergeBondStates(
    local: CompanionBondState?,
    remote: CompanionBondState?
  ): CompanionBondState {
    if (local == null && remote == null) return CompanionBondState.createDefault()
    if (local == null) return CompanionBondAndRoutineEngine.reconcileMilestoneRewards(remote!!)
    if (remote == null) return CompanionBondAndRoutineEngine.reconcileMilestoneRewards(local)

    val l = CompanionBondAndRoutineEngine.sanitize(local)
    val r = CompanionBondAndRoutineEngine.sanitize(remote)

    val mergedXp = maxOf(l.trustXp, r.trustXp)
    val mergedLevel = maxOf(
      maxOf(l.bondLevel, r.bondLevel),
      CompanionBondAndRoutineEngine.levelFromXp(mergedXp)
    ).coerceIn(CompanionBondAndRoutineEngine.MIN_BOND_LEVEL, CompanionBondAndRoutineEngine.MAX_BOND_LEVEL)
    val mergedStreak = maxOf(l.dailyStreakDays, r.dailyStreakDays)
    val mergedLastInteraction = maxOf(l.lastInteractionUtcMs, r.lastInteractionUtcMs)
    val milestoneRewards = CompanionBondAndRoutineEngine.milestoneRewardsForLevel(mergedLevel)
    val mergedRewards = (l.unlockedRewardIds + r.unlockedRewardIds + milestoneRewards)
      .asSequence()
      .filter { it.isNotBlank() }
      .distinct()
      .sorted()
      .toList()

    val lwwWinner = when {
      r.stateUpdatedUtcMs > l.stateUpdatedUtcMs -> r
      l.stateUpdatedUtcMs > r.stateUpdatedUtcMs -> l
      else -> if (compareBondLwwTieBreaker(r, l) > 0) r else l
    }

    return CompanionBondAndRoutineEngine.sanitize(
      CompanionBondState(
        mood = lwwWinner.mood,
        moodScore01 = lwwWinner.moodScore01,
        energy01 = lwwWinner.energy01,
        trustXp = mergedXp,
        bondLevel = mergedLevel,
        dailyStreakDays = mergedStreak,
        lastInteractionUtcMs = mergedLastInteraction,
        stateUpdatedUtcMs = maxOf(l.stateUpdatedUtcMs, r.stateUpdatedUtcMs),
        unlockedRewardIds = mergedRewards,
        routineOverride = lwwWinner.routineOverride
      )
    )
  }

  private fun compareBondLwwTieBreaker(a: CompanionBondState, b: CompanionBondState): Int {
    val moodCmp = a.mood.compareTo(b.mood)
    if (moodCmp != 0) return moodCmp

    val aMoodScaled = kotlin.math.floor(a.moodScore01 * 10000.0 + 0.5).toInt()
    val bMoodScaled = kotlin.math.floor(b.moodScore01 * 10000.0 + 0.5).toInt()
    val moodScoreCmp = aMoodScaled.compareTo(bMoodScaled)
    if (moodScoreCmp != 0) return moodScoreCmp

    val aEnergyScaled = kotlin.math.floor(a.energy01 * 10000.0 + 0.5).toInt()
    val bEnergyScaled = kotlin.math.floor(b.energy01 * 10000.0 + 0.5).toInt()
    val energyCmp = aEnergyScaled.compareTo(bEnergyScaled)
    if (energyCmp != 0) return energyCmp

    return a.routineOverride.compareTo(b.routineOverride)
  }

  /**
   * Computes a deterministic cross-platform ID for legacy pinnedMemories promoted to MemoryBlock,
   * matching Desktop CompanionBackupSerializer.ComputeDeterministicLegacyPinId 1:1.
   */
  fun deterministicLegacyPinId(content: String): String {
    val normalized = "pinned:${content.trim().lowercase(Locale.ROOT)}"
    val digest = MessageDigest.getInstance("SHA-256").digest(normalized.toByteArray(Charsets.UTF_8))
    val sb = StringBuilder(28).append("pin_")
    for (i in 0 until 12) {
      sb.append(String.format(Locale.ROOT, "%02x", digest[i]))
    }
    return sb.toString()
  }

  fun mergeReminders(
    local: List<CompanionReminder>,
    remote: List<CompanionReminder>,
    maxItems: Int = AssistantVaultStoreManager.SYNC_WINDOW_LIMIT
  ): List<CompanionReminder> {
    val byKey = LinkedHashMap<String, CompanionReminder>()

    fun upsert(src: CompanionReminder) {
      val cleanTitle = PersonalAssistantActionParser.sanitizeSingleLine(src.title, PersonalAssistantActionParser.MAX_TITLE_LEN)
      if (cleanTitle.isEmpty() && !src.deleted) return
      val id = PersonalAssistantActionParser.sanitizeSingleLine(src.id, 64)
      val key = if (id.isNotEmpty()) "id:$id" else "t:${cleanTitle.lowercase(Locale.ROOT)}"
      val normalized = src.copy(
        id = id.ifEmpty { UUID.randomUUID().toString() },
        title = cleanTitle.ifEmpty { "(Deleted)" },
        dueAtMs = src.dueAtMs.coerceAtLeast(0L),
        repeatIntervalMinutes = src.repeatIntervalMinutes.coerceIn(0, PersonalAssistantActionParser.MAX_REPEAT_INTERVAL_MINUTES),
        enabled = if (src.deleted) false else src.enabled,
        updatedAtMs = src.updatedAtMs.coerceAtLeast(0L)
      )
      val existing = byKey[key]
      if (existing == null) {
        byKey[key] = normalized
        return
      }
      val srcWins = when {
        normalized.updatedAtMs != existing.updatedAtMs -> normalized.updatedAtMs > existing.updatedAtMs
        normalized.deleted != existing.deleted -> normalized.deleted
        normalized.dueAtMs != existing.dueAtMs -> normalized.dueAtMs > existing.dueAtMs
        normalized.enabled != existing.enabled -> normalized.enabled
        else -> {
          val titleCmp = normalized.title.compareTo(existing.title)
          if (titleCmp != 0) titleCmp > 0 else normalized.repeatIntervalMinutes > existing.repeatIntervalMinutes
        }
      }
      if (srcWins) {
        byKey[key] = normalized
      }
    }

    local.forEach(::upsert)
    remote.forEach(::upsert)
    return byKey.values
      .sortedWith(
        compareBy<CompanionReminder> { it.deleted }
          .thenByDescending { maxOf(it.updatedAtMs, it.dueAtMs) }
          .thenBy { it.id }
      )
      .take(maxItems.coerceAtLeast(1))
  }

  fun mergeQuickNotes(
    local: List<QuickNoteItem>,
    remote: List<QuickNoteItem>,
    maxItems: Int = AssistantVaultStoreManager.SYNC_WINDOW_LIMIT
  ): List<QuickNoteItem> {
    val byKey = LinkedHashMap<String, QuickNoteItem>()

    fun upsert(src: QuickNoteItem) {
      val rawTitle = PersonalAssistantActionParser.sanitizeSingleLine(src.title, PersonalAssistantActionParser.MAX_TITLE_LEN)
      val cleanBody = PersonalAssistantActionParser.sanitizeMultiLine(src.body, PersonalAssistantActionParser.MAX_BODY_LEN)
      if (rawTitle.isEmpty() && cleanBody.isEmpty() && !src.deleted) return
      val cleanTitle = rawTitle.ifEmpty { if (src.deleted) "(Deleted)" else "Quick Note" }
      val id = PersonalAssistantActionParser.sanitizeSingleLine(src.id, 64)
      val key = if (id.isNotEmpty()) "id:$id" else "tb:${cleanTitle.lowercase()}|${cleanBody.take(64).lowercase()}"
      val created = src.createdAtMs.coerceAtLeast(0L)
      val updated = maxOf(src.updatedAtMs.coerceAtLeast(0L), created)
      val normalized = src.copy(
        id = id.ifEmpty { UUID.randomUUID().toString() },
        title = cleanTitle,
        body = cleanBody,
        createdAtMs = created,
        updatedAtMs = updated,
        pinned = if (src.deleted) false else src.pinned
      )
      val existing = byKey[key]
      if (existing == null) {
        byKey[key] = normalized
        return
      }
      val srcWins = when {
        normalized.updatedAtMs != existing.updatedAtMs -> normalized.updatedAtMs > existing.updatedAtMs
        normalized.deleted != existing.deleted -> normalized.deleted
        normalized.pinned != existing.pinned -> normalized.pinned
        normalized.body.length != existing.body.length -> normalized.body.length > existing.body.length
        else -> {
          val bodyCmp = normalized.body.compareTo(existing.body)
          if (bodyCmp != 0) bodyCmp > 0 else normalized.title.compareTo(existing.title) > 0
        }
      }
      val winner = if (srcWins) normalized else existing
      val mergedCreated = if (existing.createdAtMs > 0L && normalized.createdAtMs > 0L) {
        minOf(existing.createdAtMs, normalized.createdAtMs)
      } else {
        maxOf(existing.createdAtMs, normalized.createdAtMs)
      }
      byKey[key] = winner.copy(createdAtMs = mergedCreated)
    }

    local.forEach(::upsert)
    remote.forEach(::upsert)
    return byKey.values
      .sortedWith(
        compareBy<QuickNoteItem> { it.deleted }
          .thenByDescending { it.pinned }
          .thenByDescending { it.updatedAtMs }
          .thenBy { it.id }
      )
      .take(maxItems.coerceAtLeast(1))
  }

  private fun mergeMemoryBlocks(
    localBlocks: List<MemoryBlock>,
    remoteBlocks: List<MemoryBlock>,
    localPinned: List<String> = emptyList(),
    remotePinned: List<String> = emptyList(),
    fallbackTimestampMs: Long = 0L
  ): List<MemoryBlock> {
    val byKey = LinkedHashMap<String, MemoryBlock>()

    fun upsert(src: MemoryBlock) {
      val cleanContent = src.content.trim().take(MAX_MEMORY_CONTENT_LENGTH)
      if (cleanContent.isEmpty()) return
      val normContent = "${src.category.name}|${cleanContent.lowercase()}"
      val idKey = if (src.id.isNotBlank()) "id:${src.id.trim()}" else "txt:$normContent"

      val matchKey = when {
        byKey.containsKey(idKey) -> idKey
        else -> byKey.entries.firstOrNull { (_, v) ->
          "${v.category.name}|${v.content.trim().lowercase()}" == normContent
        }?.key
      }

      if (matchKey == null) {
        byKey[idKey] = src.copy(content = cleanContent)
        return
      }

      val cur = byKey.getValue(matchKey)
      val winner = if (src.updatedAtMs > cur.updatedAtMs) src else cur
      val createdMin = if (cur.createdAtMs > 0L && src.createdAtMs > 0L) {
        minOf(cur.createdAtMs, src.createdAtMs)
      } else {
        maxOf(cur.createdAtMs, src.createdAtMs)
      }
      byKey[matchKey] = winner.copy(
        id = winner.id.ifBlank { cur.id.ifBlank { src.id } },
        content = winner.content.trim().take(MAX_MEMORY_CONTENT_LENGTH),
        isPinned = cur.isPinned || src.isPinned,
        confidence = maxOf(cur.confidence, src.confidence).coerceIn(0.05f, 1.0f),
        createdAtMs = createdMin,
        updatedAtMs = maxOf(cur.updatedAtMs, src.updatedAtMs)
      )
    }

    localBlocks.forEach(::upsert)
    remoteBlocks.forEach(::upsert)

    val existingContents = byKey.values.map { it.content.trim().lowercase() }.toMutableSet()
    val safeTs = maxOf(0L, fallbackTimestampMs)
    for (rawPin in localPinned + remotePinned) {
      if (byKey.size >= MAX_MEMORY_BLOCKS) break
      val clean = rawPin.trim().take(MAX_MEMORY_CONTENT_LENGTH)
      if (clean.isNotEmpty() && existingContents.add(clean.lowercase())) {
        val cat = DataRepository.inferMemoryCategory(clean)
        val block = MemoryBlock(
          id = deterministicLegacyPinId(clean),
          category = cat,
          content = clean,
          confidence = 1.0f,
          createdAtMs = safeTs,
          updatedAtMs = safeTs,
          sourceSessionId = "pinned",
          isPinned = true
        )
        byKey["id:${block.id}"] = block
      }
    }

    return byKey.values
      .sortedWith(compareByDescending<MemoryBlock> { it.isPinned }.thenByDescending { it.updatedAtMs })
      .take(MAX_MEMORY_BLOCKS)
  }

  private fun mergePinnedMemories(
    mergedBlocks: List<MemoryBlock>,
    localPinned: List<String>,
    remotePinned: List<String>
  ): List<String> {
    val seen = LinkedHashSet<String>()
    val result = mutableListOf<String>()

    fun addIfNew(raw: String) {
      val clean = raw.trim().take(MAX_MEMORY_CONTENT_LENGTH)
      if (clean.isNotEmpty() && result.size < MAX_PINNED_MEMORIES && seen.add(clean.lowercase())) {
        result.add(clean)
      }
    }

    mergedBlocks.filter { it.isPinned }.forEach { addIfNew(it.content) }
    localPinned.forEach(::addIfNew)
    remotePinned.forEach(::addIfNew)
    return result
  }

  private fun mergeChatHistory(
    localChat: List<ChatMessage>,
    remoteChat: List<ChatMessage>
  ): List<ChatMessage> {
    val byId = LinkedHashMap<String, ChatMessage>()

    fun addList(list: List<ChatMessage>) {
      for (msg in list) {
        if (msg.text.isBlank()) continue
        val sanitized = DataRepository.sanitizeImportedChatMessage(msg)
        val key = sanitized.id.ifBlank { "${sanitized.role.name}|${sanitized.timestampMs}|${sanitized.text}" }
        val existing = byId[key]
        if (existing == null || compareChatMessageWinner(sanitized, existing) > 0) {
          byId[key] = sanitized
        }
      }
    }

    addList(localChat)
    addList(remoteChat)

    return byId.values
      .sortedWith(compareBy<ChatMessage> { it.timestampMs }.thenBy { it.id })
      .takeLast(MAX_CHAT_MESSAGES)
  }

  private fun compareChatMessageWinner(a: ChatMessage, b: ChatMessage): Int {
    var cmp = a.timestampMs.compareTo(b.timestampMs)
    if (cmp != 0) return cmp
    cmp = a.text.compareTo(b.text)
    if (cmp != 0) return cmp
    cmp = a.role.name.compareTo(b.role.name)
    if (cmp != 0) return cmp
    cmp = a.emotion.compareTo(b.emotion)
    if (cmp != 0) return cmp
    return a.gesture.compareTo(b.gesture)
  }

  private fun mergeDailyFocusHistory(
    localHistory: List<DailyFocusBucket>,
    remoteHistory: List<DailyFocusBucket>
  ): List<DailyFocusBucket> {
    val byDate = LinkedHashMap<String, DailyFocusBucket>()

    fun fold(list: List<DailyFocusBucket>) {
      for (bucket in list) {
        val date = bucket.dateIso.trim()
        if (!DataRepository.DATE_ISO_REGEX.matches(date)) continue
        val mins = bucket.focusMinutes.coerceIn(0, 1440)
        val sess = bucket.sessions.coerceIn(0, 200)
        val existing = byDate[date]
        if (existing == null) {
          byDate[date] = DailyFocusBucket(dateIso = date, focusMinutes = mins, sessions = sess)
        } else {
          byDate[date] = DailyFocusBucket(
            dateIso = date,
            focusMinutes = maxOf(existing.focusMinutes, mins),
            sessions = maxOf(existing.sessions, sess)
          )
        }
      }
    }

    fold(localHistory)
    fold(remoteHistory)

    return byDate.values
      .sortedBy { it.dateIso }
      .takeLast(MAX_DAILY_FOCUS_DAYS)
  }

  private fun mergeStoryArcs(
    localArcs: List<StoryArcProgress>,
    remoteArcs: List<StoryArcProgress>
  ): List<StoryArcProgress> {
    val byId = LinkedHashMap<String, StoryArcProgress>()

    fun fold(list: List<StoryArcProgress>) {
      for (arc in list) {
        val id = arc.arcId.trim()
        if (id.isEmpty()) continue
        val key = id.lowercase(Locale.ROOT)
        val existing = byId[key]
        if (existing == null) {
          byId[key] = arc.copy(
            arcId = id,
            completedChapterIds = arc.completedChapterIds.map { it.trim() }.filter { it.isNotEmpty() }.distinct().sorted(),
            unlockedFlags = arc.unlockedFlags.map { it.trim() }.filter { it.isNotEmpty() }.distinct().sorted()
          )
        } else {
          val latestDate = maxOf(existing.lastChapterDateIso, arc.lastChapterDateIso)
          val canonicalArcId = if (existing.arcId <= id) existing.arcId else id
          byId[key] = StoryArcProgress(
            arcId = canonicalArcId,
            currentChapterIndex = maxOf(existing.currentChapterIndex, arc.currentChapterIndex),
            completedChapterIds = (existing.completedChapterIds + arc.completedChapterIds)
              .map { it.trim() }.filter { it.isNotEmpty() }.distinct().sorted(),
            lastChapterDateIso = latestDate,
            unlockedFlags = (existing.unlockedFlags + arc.unlockedFlags)
              .map { it.trim() }.filter { it.isNotEmpty() }.distinct().sorted()
          )
        }
      }
    }

    fold(localArcs)
    fold(remoteArcs)
    return byId.values.sortedBy { it.arcId }
  }

  private fun mergeSettings(
    local: CompanionSettings,
    remote: CompanionSettings,
    adoptRemote: Boolean
  ): CompanionSettings {
    val chosen = if (adoptRemote) remote else local
    // Never let a Windows desktop filesystem path overwrite Android's activeModelSource
    val safeModel = if (isValidAndroidModelSource(local.activeModelSource)) {
      local.activeModelSource
    } else {
      DataRepository.DEFAULT_BUNDLED_MODEL
    }
    return DataRepository.normalizeCompanionSettings(
      chosen.copy(activeModelSource = safeModel)
    )
  }

  fun mergeCharacterRosters(
    local: CharacterRosterStore?,
    remote: CharacterRosterStore?
  ): CharacterRosterStore? {
    if (local == null && remote == null) return null
    if (local == null) return RosterStore.sanitizeRosterStore(remote!!)
    if (remote == null) return RosterStore.sanitizeRosterStore(local)

    val mergedChars = local.characters.toMutableList()
    val byId = LinkedHashMap<String, Int>()
    for (i in mergedChars.indices) {
      val id = mergedChars[i].characterId.trim()
      if (id.isNotEmpty()) byId[id.lowercase()] = i
    }

    for (r in remote.characters) {
      val id = r.characterId.trim()
      if (id.isEmpty()) continue
      val key = id.lowercase()
      val idx = byId[key]
      if (idx == null) {
        if (mergedChars.size < RosterStore.MAX_ROSTER_STORAGE) {
          byId[key] = mergedChars.size
          mergedChars.add(r)
        }
      } else if (r.updatedAtMs > mergedChars[idx].updatedAtMs) {
        val isPrimary = id.equals(RosterStore.PRIMARY_CHARACTER_ID, ignoreCase = true)
        val preservedVrm = if (isPrimary) mergedChars[idx].vrmPath else r.vrmPath
        val preservedDefault = if (isPrimary) true else r.isDefault
        mergedChars[idx] = r.copy(vrmPath = preservedVrm, isDefault = preservedDefault)
      }
    }

    val turnsById = LinkedHashMap<String, GroupChatTurn>()
    for (turn in local.recentGroupTurns + remote.recentGroupTurns) {
      if (turn.text.isBlank()) continue
      val k = turn.turnId.trim().ifEmpty { "${turn.speakerId}|${turn.timestampMs}|${turn.text}" }
      val cur = turnsById[k]
      if (cur == null || compareGroupTurnWinner(turn, cur) > 0) {
        turnsById[k] = turn
      }
    }
    val mergedTurns = turnsById.values
      .sortedWith(compareBy<GroupChatTurn> { it.timestampMs }.thenBy { it.turnId })
      .takeLast(RosterStore.MAX_RECENT_GROUP_TURNS)

    return RosterStore.sanitizeRosterStore(
      local.copy(
        characters = mergedChars,
        recentGroupTurns = mergedTurns
      )
    )
  }

  private fun compareGroupTurnWinner(a: GroupChatTurn, b: GroupChatTurn): Int {
    var cmp = a.timestampMs.compareTo(b.timestampMs)
    if (cmp != 0) return cmp
    cmp = a.text.compareTo(b.text)
    if (cmp != 0) return cmp
    cmp = a.speakerId.compareTo(b.speakerId)
    if (cmp != 0) return cmp
    return a.turnId.compareTo(b.turnId)
  }

  fun mergeRagDocuments(
    localDocs: List<RagDocumentSummary>,
    remoteDocs: List<RagDocumentSummary>
  ): List<RagDocumentSummary> {
    val byKey = LinkedHashMap<String, RagDocumentSummary>()

    fun fold(list: List<RagDocumentSummary>) {
      for (raw in list) {
        val clean = RagKnowledgeStoreManager.sanitizeSummary(raw) ?: continue
        val key = (clean.contentHash.ifBlank { clean.docId }).lowercase()
        val existing = byKey[key]
        if (existing == null || clean.indexedAtMs > existing.indexedAtMs) {
          byKey[key] = clean
        }
      }
    }

    fold(localDocs)
    fold(remoteDocs)

    return byKey.values
      .sortedWith(compareByDescending<RagDocumentSummary> { it.indexedAtMs }.thenBy { it.docId })
      .take(RagKnowledgeStoreManager.MAX_RAG_DOCUMENTS)
  }

  fun mergePhotoDiaryEntries(
    localEntries: List<PhotoDiaryEntrySummary>,
    remoteEntries: List<PhotoDiaryEntrySummary>
  ): List<PhotoDiaryEntrySummary> {
    val byId = LinkedHashMap<String, PhotoDiaryEntrySummary>()
    val hashToId = HashMap<String, String>()

    fun fold(list: List<PhotoDiaryEntrySummary>, defaultSource: String) {
      for (raw in list) {
        val clean = PhotoDiaryStoreManager.sanitizeSummary(raw, defaultSourceDevice = defaultSource) ?: continue
        val idKey = clean.entryId.lowercase()
        val hashKey = clean.contentHash.trim().lowercase()
        val matchId = when {
          byId.containsKey(idKey) -> idKey
          hashKey.isNotEmpty() && hashToId.containsKey(hashKey) -> hashToId[hashKey]
          else -> null
        }
        if (matchId == null) {
          byId[idKey] = clean
          if (hashKey.isNotEmpty()) hashToId[hashKey] = idKey
        } else {
          val existing = byId.getValue(matchId)
          if (clean.capturedAtMs > existing.capturedAtMs) {
            if (matchId != idKey) {
              byId.remove(matchId)
            }
            byId[idKey] = clean
            val oldHash = existing.contentHash.trim().lowercase()
            if (oldHash.isNotEmpty()) hashToId.remove(oldHash)
            if (hashKey.isNotEmpty()) hashToId[hashKey] = idKey
          }
        }
      }
    }

    fold(localEntries, "Android")
    fold(remoteEntries, "Desktop")

    return byId.values
      .sortedWith(compareByDescending<PhotoDiaryEntrySummary> { it.capturedAtMs }.thenBy { it.entryId.lowercase() })
      .take(PhotoDiaryStoreManager.MAX_PHOTO_DIARY_ENTRIES)
  }

  fun mergeModPacks(
    localPacks: List<ModPackSummary>,
    remotePacks: List<ModPackSummary>
  ): List<ModPackSummary> {
    val byId = LinkedHashMap<String, ModPackSummary>()
    val hashToId = HashMap<String, String>()

    fun fold(list: List<ModPackSummary>) {
      for (raw in list) {
        val clean = CreatorPackStoreManager.sanitizeSummary(raw) ?: continue
        val idKey = clean.packId.lowercase()
        val hashKey = clean.contentHash.trim().lowercase()
        val matchId = when {
          byId.containsKey(idKey) -> idKey
          hashKey.isNotEmpty() && hashToId.containsKey(hashKey) -> hashToId[hashKey]
          else -> null
        }
        if (matchId == null) {
          byId[idKey] = clean
          if (hashKey.isNotEmpty()) hashToId[hashKey] = idKey
        } else {
          val existing = byId.getValue(matchId)
          if (clean.installedAtMs > existing.installedAtMs) {
            if (matchId != idKey) {
              byId.remove(matchId)
            }
            byId[idKey] = clean
            val oldHash = existing.contentHash.trim().lowercase()
            if (oldHash.isNotEmpty()) hashToId.remove(oldHash)
            if (hashKey.isNotEmpty()) hashToId[hashKey] = idKey
          }
        }
      }
    }

    fold(localPacks)
    fold(remotePacks)

    return byId.values
      .sortedWith(compareByDescending<ModPackSummary> { it.installedAtMs }.thenBy { it.packId.lowercase() })
      .take(CreatorPackStoreManager.MAX_INSTALLED_PACKS)
  }

  /**
   * Deterministic, commutative, and idempotent join-semilattice merge for FSRS cards
   * matching Desktop LanSyncMergeEngine.MergeFsrsCards 1:1.
   */
  fun mergeFsrsCards(
    localCards: List<FsrsCardState>,
    remoteCards: List<FsrsCardState>,
    maxItems: Int = RagKnowledgeStoreManager.MAX_RAG_CHUNKS
  ): List<FsrsCardState> {
    val byKey = LinkedHashMap<String, FsrsCardState>()

    fun fold(list: List<FsrsCardState>) {
      for (raw in list) {
        val clean = RagKnowledgeStoreManager.sanitizeFsrsCard(raw) ?: continue
        val keyLower = clean.cardKey.lowercase()
        val existing = byKey[keyLower]
        if (existing == null) {
          byKey[keyLower] = clean
        } else {
          byKey[keyLower] = mergeSingleFsrsCard(existing, clean)
        }
      }
    }

    fold(localCards)
    fold(remoteCards)

    val cap = maxItems.coerceAtLeast(0)
    return byKey.values
      .sortedWith(
        compareByDescending<FsrsCardState> { it.updatedAtUtcMs }
          .thenByDescending { it.lastReviewUtcMs }
          .thenBy { it.cardKey }
      )
      .take(cap)
  }

  private fun mergeSingleFsrsCard(a: FsrsCardState, b: FsrsCardState): FsrsCardState {
    val aWins = compareFsrsScheduleTuple(a, b) >= 0
    val winner = if (aWins) a else b
    val loser = if (aWins) b else a
    return FsrsCardState(
      cardKey = winner.cardKey,
      docId = joinFsrsDocId(winner.docId, loser.docId),
      stabilityDays = winner.stabilityDays,
      difficulty = winner.difficulty,
      reps = maxOf(winner.reps, loser.reps),
      lapses = maxOf(winner.lapses, loser.lapses),
      state = winner.state,
      lastReviewUtcMs = winner.lastReviewUtcMs,
      dueUtcMs = winner.dueUtcMs,
      updatedAtUtcMs = winner.updatedAtUtcMs
    )
  }

  private fun joinFsrsDocId(a: String, b: String): String {
    if (a.isEmpty()) return b
    if (b.isEmpty()) return a
    return if (a >= b) a else b
  }

  private fun compareFsrsScheduleTuple(a: FsrsCardState, b: FsrsCardState): Int {
    var cmp = a.updatedAtUtcMs.compareTo(b.updatedAtUtcMs)
    if (cmp != 0) return cmp
    cmp = a.lastReviewUtcMs.compareTo(b.lastReviewUtcMs)
    if (cmp != 0) return cmp
    cmp = a.dueUtcMs.compareTo(b.dueUtcMs)
    if (cmp != 0) return cmp
    val aStab = floor(a.stabilityDays.toDouble() * 10000.0 + 0.5).toLong()
    val bStab = floor(b.stabilityDays.toDouble() * 10000.0 + 0.5).toLong()
    cmp = aStab.compareTo(bStab)
    if (cmp != 0) return cmp
    val aDiff = floor(a.difficulty.toDouble() * 10000.0 + 0.5).toLong()
    val bDiff = floor(b.difficulty.toDouble() * 10000.0 + 0.5).toLong()
    cmp = aDiff.compareTo(bDiff)
    if (cmp != 0) return cmp
    cmp = a.state.compareTo(b.state)
    if (cmp != 0) return cmp
    return a.cardKey.compareTo(b.cardKey)
  }

  /**
   * Deterministic, commutative, associative, and idempotent join-semilattice merge
   * for PhotoWallState matching Desktop LanSyncMergeEngine.MergePhotoWallStates 1:1.
   */
  fun mergePhotoWallStates(
    local: PhotoWallState?,
    remote: PhotoWallState?
  ): PhotoWallState {
    if (local == null && remote == null) return PhotoWallState.createDefault()
    if (local == null) return PhotoDiaryStoreManager.sanitizePhotoWallState(remote)
    if (remote == null) return PhotoDiaryStoreManager.sanitizePhotoWallState(local)

    val l = PhotoDiaryStoreManager.sanitizePhotoWallState(local)
    val r = PhotoDiaryStoreManager.sanitizePhotoWallState(remote)
    val winner = if (comparePhotoWallSelectionTuple(l, r) >= 0) l else r

    return PhotoDiaryStoreManager.sanitizePhotoWallState(
      PhotoWallState(
        framedPhotoEntryId = winner.framedPhotoEntryId,
        framedMemoryBlockId = winner.framedMemoryBlockId,
        framedMemoryQuote = winner.framedMemoryQuote,
        activeKeepsakeSlot = winner.activeKeepsakeSlot,
        activeTeacupStyle = winner.activeTeacupStyle,
        unlockedKeepsakeIds = l.unlockedKeepsakeIds + r.unlockedKeepsakeIds,
        unlockedTeacupIds = l.unlockedTeacupIds + r.unlockedTeacupIds,
        seenMilestoneMemoryIds = l.seenMilestoneMemoryIds + r.seenMilestoneMemoryIds,
        pendingOfferMemoryId = winner.pendingOfferMemoryId,
        recollectionCount = maxOf(l.recollectionCount, r.recollectionCount),
        updatedAtUtcMs = winner.updatedAtUtcMs
      )
    )
  }

  private fun comparePhotoWallSelectionTuple(a: PhotoWallState, b: PhotoWallState): Int {
    var cmp = a.updatedAtUtcMs.compareTo(b.updatedAtUtcMs)
    if (cmp != 0) return cmp
    cmp = a.framedPhotoEntryId.compareTo(b.framedPhotoEntryId)
    if (cmp != 0) return cmp
    cmp = a.framedMemoryBlockId.compareTo(b.framedMemoryBlockId)
    if (cmp != 0) return cmp
    cmp = a.activeKeepsakeSlot.compareTo(b.activeKeepsakeSlot)
    if (cmp != 0) return cmp
    cmp = a.activeTeacupStyle.compareTo(b.activeTeacupStyle)
    if (cmp != 0) return cmp
    cmp = a.pendingOfferMemoryId.compareTo(b.pendingOfferMemoryId)
    if (cmp != 0) return cmp
    return a.framedMemoryQuote.compareTo(b.framedMemoryQuote)
  }

  /**
   * Deterministic, commutative, associative, and idempotent LWW join-semilattice merge
   * for WardrobeStudioState matching Desktop LanSyncMergeEngine.MergeWardrobeStudioStates 1:1.
   */
  fun mergeWardrobeStudioStates(
    local: WardrobeStudioState?,
    remote: WardrobeStudioState?
  ): WardrobeStudioState {
    if (local == null && remote == null) return WardrobeStudioState.createDefault()
    if (local == null) return WardrobeStudioState.sanitize(remote)
    if (remote == null) return WardrobeStudioState.sanitize(local)

    val l = WardrobeStudioState.sanitize(local)
    val r = WardrobeStudioState.sanitize(remote)
    return if (compareWardrobeStudioTuple(l, r) >= 0) l else r
  }

  private fun compareWardrobeStudioTuple(a: WardrobeStudioState, b: WardrobeStudioState): Int {
    var cmp = a.updatedAtUtcMs.compareTo(b.updatedAtUtcMs)
    if (cmp != 0) return cmp
    cmp = a.fabricPresetId.compareTo(b.fabricPresetId)
    if (cmp != 0) return cmp
    cmp = a.weaveMode.compareTo(b.weaveMode)
    if (cmp != 0) return cmp
    cmp = a.primaryTintHex.compareTo(b.primaryTintHex)
    if (cmp != 0) return cmp
    cmp = a.accentTintHex.compareTo(b.accentTintHex)
    if (cmp != 0) return cmp
    val aRough = floor(a.roughness01.toDouble() * 10000.0 + 0.5).toLong()
    val bRough = floor(b.roughness01.toDouble() * 10000.0 + 0.5).toLong()
    cmp = aRough.compareTo(bRough)
    if (cmp != 0) return cmp
    val aSheen = floor(a.sheen01.toDouble() * 10000.0 + 0.5).toLong()
    val bSheen = floor(b.sheen01.toDouble() * 10000.0 + 0.5).toLong()
    cmp = aSheen.compareTo(bSheen)
    if (cmp != 0) return cmp
    val aMetal = floor(a.metallicTrim01.toDouble() * 10000.0 + 0.5).toLong()
    val bMetal = floor(b.metallicTrim01.toDouble() * 10000.0 + 0.5).toLong()
    cmp = aMetal.compareTo(bMetal)
    if (cmp != 0) return cmp
    cmp = a.eyewearId.compareTo(b.eyewearId)
    if (cmp != 0) return cmp
    cmp = a.headwearId.compareTo(b.headwearId)
    if (cmp != 0) return cmp
    cmp = a.neckwearId.compareTo(b.neckwearId)
    if (cmp != 0) return cmp
    cmp = a.shouldersId.compareTo(b.shouldersId)
    if (cmp != 0) return cmp
    return a.deskChairCollidersEnabled.compareTo(b.deskChairCollidersEnabled)
  }

  /**
   * Deterministic, commutative, associative, and idempotent join-semilattice merge
   * for SocraticDebateState matching Desktop LanSyncMergeEngine.MergeSocraticDebateStates 1:1.
   */
  fun mergeSocraticDebateStates(
    local: SocraticDebateState?,
    remote: SocraticDebateState?
  ): SocraticDebateState {
    if (local == null && remote == null) return SocraticDebateState.createDefault()
    if (local == null) return SocraticDebateState.sanitize(remote)
    if (remote == null) return SocraticDebateState.sanitize(local)

    val l = SocraticDebateState.sanitize(local)
    val r = SocraticDebateState.sanitize(remote)
    val prefWinner = if (compareSocraticDebatePrefTuple(l, r) >= 0) l else r

    val mergedById = LinkedHashMap<String, SocraticDebateTakeaway>()
    fun absorb(list: List<SocraticDebateTakeaway>) {
      for (item in list) {
        val key = item.takeawayId.trim().lowercase()
        if (key.isEmpty()) continue
        val cur = mergedById[key]
        if (cur == null || compareSocraticTakeawayTuple(item, cur) > 0) {
          mergedById[key] = item
        }
      }
    }
    absorb(l.savedTakeaways)
    absorb(r.savedTakeaways)

    val sortedTakeaways = mergedById.values
      .sortedWith(
        compareByDescending<SocraticDebateTakeaway> { it.updatedAtUtcMs }
          .thenByDescending { it.createdAtUtcMs }
          .thenBy { it.takeawayId }
      )
      .take(SocraticDebateState.MAX_SAVED_TAKEAWAYS)

    return SocraticDebateState.sanitize(
      SocraticDebateState(
        activePartnerPresetId = prefWinner.activePartnerPresetId,
        activePartnerCharacterId = prefWinner.activePartnerCharacterId,
        boardVisibleOnDesk = prefWinner.boardVisibleOnDesk,
        completedDebatesCount = maxOf(l.completedDebatesCount, r.completedDebatesCount),
        savedTakeaways = sortedTakeaways,
        updatedAtUtcMs = maxOf(l.updatedAtUtcMs, r.updatedAtUtcMs)
      )
    )
  }

  private fun compareSocraticDebatePrefTuple(a: SocraticDebateState, b: SocraticDebateState): Int {
    var cmp = a.updatedAtUtcMs.compareTo(b.updatedAtUtcMs)
    if (cmp != 0) return cmp
    cmp = a.activePartnerPresetId.compareTo(b.activePartnerPresetId)
    if (cmp != 0) return cmp
    cmp = a.activePartnerCharacterId.compareTo(b.activePartnerCharacterId)
    if (cmp != 0) return cmp
    return a.boardVisibleOnDesk.compareTo(b.boardVisibleOnDesk)
  }

  private fun compareSocraticTakeawayTuple(a: SocraticDebateTakeaway, b: SocraticDebateTakeaway): Int {
    return SocraticDebateTakeaway.compareForMerge(a, b)
  }

  /**
   * Deterministic, commutative, associative, and idempotent join-semilattice merge
   * for ScrapbookState matching Desktop LanSyncMergeEngine.MergeScrapbookStates 1:1.
   */
  fun mergeScrapbookStates(
    local: ScrapbookState?,
    remote: ScrapbookState?
  ): ScrapbookState {
    if (local == null && remote == null) return ScrapbookState.createDefault()
    if (local == null) return ScrapbookState.sanitize(remote)
    if (remote == null) return ScrapbookState.sanitize(local)

    val l = ScrapbookState.sanitize(local)
    val r = ScrapbookState.sanitize(remote)

    val earliestDay = chooseEarliestIsoDate(l.firstCompanionDayIso, r.firstCompanionDayIso)

    // Monotone grow-only redaction union with deterministic Ordinal-min case tie-break
    val cappedRedacted = ScrapbookState.dedupeCaseInsensitiveOrdinalMin(
      raw = l.redactedMemoryIds + r.redactedMemoryIds,
      cleaner = { it.trim() },
      maxItems = ScrapbookState.MAX_REDACTED_MEMORY_IDS
    )
    val redactedLower = cappedRedacted.mapTo(HashSet()) { it.lowercase() }

    // Union watched anniversary episodes with deterministic Ordinal-min case tie-break
    val cappedWatched = ScrapbookState.dedupeCaseInsensitiveOrdinalMin(
      raw = l.watchedAnniversaryEpisodeIds + r.watchedAnniversaryEpisodeIds,
      cleaner = { it.trim() },
      maxItems = ScrapbookState.MAX_WATCHED_EPISODES
    )

    // Tombstone-preserving LWW chapter merge with redacted sourceMemoryIds stripped
    val mergedById = LinkedHashMap<String, ScrapbookChapter>()
    fun absorbChapters(list: List<ScrapbookChapter>) {
      for (raw in list) {
        val clean = ScrapbookChapter.sanitize(raw, redactedLower) ?: continue
        val key = clean.chapterId.trim().lowercase()
        if (key.isEmpty()) continue
        val cur = mergedById[key]
        if (cur == null || ScrapbookChapter.compareForMerge(clean, cur) > 0) {
          mergedById[key] = clean
        }
      }
    }
    absorbChapters(l.chapters)
    absorbChapters(r.chapters)

    val sortedChapters = mergedById.values
      .sortedWith(
        compareByDescending<ScrapbookChapter> { it.updatedAtUtcMs }
          .thenByDescending { it.createdAtUtcMs }
          .thenBy { it.chapterId }
      )
      .take(ScrapbookState.MAX_CHAPTERS)

    return ScrapbookState.sanitize(
      ScrapbookState(
        firstCompanionDayIso = earliestDay,
        chapters = sortedChapters,
        watchedAnniversaryEpisodeIds = cappedWatched,
        redactedMemoryIds = cappedRedacted,
        updatedAtUtcMs = maxOf(l.updatedAtUtcMs, r.updatedAtUtcMs)
      )
    )
  }

  /**
   * Deterministic, commutative, associative, and idempotent join-semilattice merge
   * for ChoreographyCoachState matching Desktop LanSyncMergeEngine.MergeChoreographyCoachStates 1:1.
   */
  fun mergeChoreographyCoachStates(
    local: ChoreographyCoachState?,
    remote: ChoreographyCoachState?
  ): ChoreographyCoachState {
    if (local == null && remote == null) return ChoreographyCoachState.createDefault()
    if (local == null) return ChoreographyCoachState.sanitize(remote)
    if (remote == null) return ChoreographyCoachState.sanitize(local)

    val l = ChoreographyCoachState.sanitize(local)
    val r = ChoreographyCoachState.sanitize(remote)

    val mergedLatency = when {
      l.updatedAtUtcMs > r.updatedAtUtcMs -> l.latencyOffsetMs
      r.updatedAtUtcMs > l.updatedAtUtcMs -> r.latencyOffsetMs
      else -> maxOf(l.latencyOffsetMs, r.latencyOffsetMs)
    }

    return ChoreographyCoachState.sanitize(
      ChoreographyCoachState(
        latencyOffsetMs = mergedLatency,
        totalSessionsCompleted = maxOf(l.totalSessionsCompleted, r.totalSessionsCompleted),
        totalPerfectBeats = maxOf(l.totalPerfectBeats, r.totalPerfectBeats),
        records = l.records + r.records,
        updatedAtUtcMs = maxOf(l.updatedAtUtcMs, r.updatedAtUtcMs)
      )
    )
  }

  private fun chooseEarliestIsoDate(a: String, b: String): String {
    val ca = ScrapbookState.normalizeIsoDateOrEmpty(a)
    val cb = ScrapbookState.normalizeIsoDateOrEmpty(b)
    if (ca.isEmpty()) return cb
    if (cb.isEmpty()) return ca
    return if (ca <= cb) ca else cb
  }

  private val REDACTION_PREFIX_LENGTHS = intArrayOf(360, 220, 200, 160, 100, 56)

  internal fun buildRedactionNeedles(rawContent: String?): List<String> {
    if (rawContent.isNullOrBlank()) return emptyList()
    val seen = HashSet<String>()
    val needles = ArrayList<String>(REDACTION_PREFIX_LENGTHS.size + 2)
    fun addCandidate(c: String) {
      val t = c.trim()
      if (t.length >= 4 && seen.add(t.lowercase())) needles.add(t)
    }
    val trimmed = rawContent.trim()
    addCandidate(trimmed)
    addCandidate(sanitizeScrapbookQuote(trimmed, trimmed.length))
    for (len in REDACTION_PREFIX_LENGTHS) {
      addCandidate(sanitizeScrapbookQuote(trimmed, len))
    }
    needles.sortByDescending { it.length }
    return needles
  }

  internal fun scrubTextWithNeedles(source: String, needles: List<String>): String {
    if (source.isEmpty() || needles.isEmpty()) return source
    var result = source
    for (n in needles) {
      if (n.length >= 4 && result.contains(n, ignoreCase = true)) {
        result = result.replace(n, "[redacted]", ignoreCase = true)
      }
    }
    return result
  }

  private fun sanitizeScrapbookQuote(raw: String, maxLen: Int): String {
    if (raw.isBlank() || maxLen <= 0) return ""
    val sb = StringBuilder(minOf(raw.length, maxLen))
    var prevSpace = false
    for (c in raw) {
      if (sb.length >= maxLen) break
      if (c.code < 0x20 || c.code == 0x7F || c == '<' || c == '>' || c == '[' || c == ']') {
        if (!prevSpace && sb.isNotEmpty()) {
          sb.append(' ')
          prevSpace = true
        }
        continue
      }
      if (c.isWhitespace()) {
        if (!prevSpace && sb.isNotEmpty()) {
          sb.append(' ')
          prevSpace = true
        }
      } else {
        sb.append(c)
        prevSpace = false
      }
    }
    return sb.toString().trim()
  }

  /**
   * Cross-device redaction reconciliation matching Desktop LanSyncMergeEngine.ReconcileScrapbookRedactions 1:1.
   */
  fun reconcileScrapbookRedactions(
    mergedScrapbook: ScrapbookState,
    mergedPhotoWall: PhotoWallState?,
    memoryBlocks: List<MemoryBlock>,
    sourceA: ScrapbookState? = null,
    sourceB: ScrapbookState? = null
  ): Pair<ScrapbookState, PhotoWallState?> {
    if (mergedScrapbook.redactedMemoryIds.isEmpty()) return mergedScrapbook to mergedPhotoWall

    val redactedLower = mergedScrapbook.redactedMemoryIds.mapTo(HashSet()) { it.trim().lowercase() }
    val knownRedactedBlockIds = HashSet<String>()
    val seenNeedles = HashSet<String>()
    val needles = ArrayList<String>()
    for (b in memoryBlocks) {
      val idLower = b.id.trim().lowercase()
      if (idLower.isEmpty() || idLower !in redactedLower) continue
      knownRedactedBlockIds.add(idLower)
      for (n in buildRedactionNeedles(b.content)) {
        if (seenNeedles.add(n.lowercase())) needles.add(n)
      }
    }
    needles.sortByDescending { it.length }

    val chaptersMissingRedactedSource = HashSet<String>()
    fun scanSources(src: ScrapbookState?) {
      if (src == null) return
      for (ch in src.chapters) {
        val cidLower = ch.chapterId.trim().lowercase()
        if (cidLower.isEmpty()) continue
        for (mid in ch.sourceMemoryIds) {
          val mLower = mid.trim().lowercase()
          if (mLower.isNotEmpty() && mLower in redactedLower && mLower !in knownRedactedBlockIds) {
            chaptersMissingRedactedSource.add(cidLower)
          }
        }
      }
    }
    scanSources(sourceA)
    scanSources(sourceB)

    val reconciledChapters = mergedScrapbook.chapters.map { ch ->
      var nextTitle = ch.title
      var nextSummary = ch.summary
      var nextApproved = ch.approvedForEpisodes
      if (needles.isNotEmpty()) {
        if (nextSummary.isNotEmpty()) {
          nextSummary = scrubTextWithNeedles(nextSummary, needles)
        }
        if (nextTitle.isNotEmpty() && scrubTextWithNeedles(nextTitle, needles) != nextTitle) {
          nextTitle = "Redacted Memory Chapter"
        }
      }
      if (ch.chapterId.trim().lowercase() in chaptersMissingRedactedSource) {
        nextApproved = false
        nextSummary = ""
      }
      if (nextTitle != ch.title || nextSummary != ch.summary || nextApproved != ch.approvedForEpisodes) {
        ch.copy(title = nextTitle, summary = nextSummary, approvedForEpisodes = nextApproved)
      } else {
        ch
      }
    }
    val nextScrapbook = if (reconciledChapters != mergedScrapbook.chapters) {
      ScrapbookState.sanitize(mergedScrapbook.copy(chapters = reconciledChapters))
    } else {
      mergedScrapbook
    }

    val nextWall = if (mergedPhotoWall != null) {
      val clearFrame = mergedPhotoWall.framedMemoryBlockId.trim().lowercase() in redactedLower
      val clearOffer = mergedPhotoWall.pendingOfferMemoryId.trim().lowercase() in redactedLower
      var nextQuote = if (clearFrame) "" else mergedPhotoWall.framedMemoryQuote
      if (!clearFrame && nextQuote.isNotEmpty() && needles.isNotEmpty()) {
        val scrubbed = scrubTextWithNeedles(nextQuote, needles)
        nextQuote = if (scrubbed == "[redacted]") "" else scrubbed
      }
      if (clearFrame || clearOffer || nextQuote != mergedPhotoWall.framedMemoryQuote) {
        PhotoDiaryStoreManager.sanitizePhotoWallState(
          mergedPhotoWall.copy(
            framedMemoryBlockId = if (clearFrame) "" else mergedPhotoWall.framedMemoryBlockId,
            framedMemoryQuote = nextQuote,
            pendingOfferMemoryId = if (clearOffer) "" else mergedPhotoWall.pendingOfferMemoryId
          )
        )
      } else {
        mergedPhotoWall
      }
    } else {
      null
    }

    return nextScrapbook to nextWall
  }

  fun mergeCrdtSyncMeta(local: CrdtSyncMeta?, remote: CrdtSyncMeta?): CrdtSyncMeta? {
    if (local == null && remote == null) return null
    if (local == null) return CrdtSyncMeta.sanitize(remote)
    if (remote == null) return CrdtSyncMeta.sanitize(local)
    val l = CrdtSyncMeta.sanitize(local) ?: return CrdtSyncMeta.sanitize(remote)
    val r = CrdtSyncMeta.sanitize(remote) ?: return l
    val mergedPeerId = when {
      l.hlcUtcMs > r.hlcUtcMs -> l.peerId
      r.hlcUtcMs > l.hlcUtcMs -> r.peerId
      else -> if (l.peerId >= r.peerId) l.peerId else r.peerId
    }
    return CrdtSyncMeta.sanitize(
      CrdtSyncMeta(
        peerId = mergedPeerId,
        hlcUtcMs = maxOf(l.hlcUtcMs, r.hlcUtcMs),
        domainWatermarks = l.domainWatermarks + r.domainWatermarks,
        tombstones = l.tombstones + r.tombstones
      )
    )
  }

  private fun applyCrdtNoteTombstones(
    crdtMeta: CrdtSyncMeta?,
    notes: List<QuickNoteItem>
  ): List<QuickNoteItem> {
    val tombs = crdtMeta?.tombstones
      ?.filter { it.domain == "quickNotes" && it.itemId.isNotEmpty() }
      ?.groupBy { it.itemId }
      ?.mapValues { (_, list) -> list.maxOf { it.deletedAtMs } }
      ?: return notes
    if (tombs.isEmpty()) return notes
    return notes.map { n ->
      val delAt = tombs[n.id]
      if (delAt != null && delAt >= n.updatedAtMs) n.copy(deleted = true, pinned = false, updatedAtMs = delAt) else n
    }.sortedWith(
      compareBy<QuickNoteItem> { it.deleted }
        .thenByDescending { it.pinned }
        .thenByDescending { it.updatedAtMs }
        .thenBy { it.id }
    )
  }

  private fun applyCrdtReminderTombstones(
    crdtMeta: CrdtSyncMeta?,
    reminders: List<CompanionReminder>
  ): List<CompanionReminder> {
    val tombs = crdtMeta?.tombstones
      ?.filter { it.domain == "reminders" && it.itemId.isNotEmpty() }
      ?.groupBy { it.itemId }
      ?.mapValues { (_, list) -> list.maxOf { it.deletedAtMs } }
      ?: return reminders
    if (tombs.isEmpty()) return reminders
    return reminders.map { r ->
      val delAt = tombs[r.id]
      if (delAt != null && delAt >= r.updatedAtMs) r.copy(deleted = true, enabled = false, updatedAtMs = delAt) else r
    }.sortedWith(
      compareBy<CompanionReminder> { it.deleted }
        .thenByDescending { maxOf(it.updatedAtMs, it.dueAtMs) }
        .thenBy { it.id }
    )
  }

  private fun isValidAndroidModelSource(source: String): Boolean {
    if (source.isBlank()) return false
    if (source.contains(':') || source.contains('\\') || source.contains('/')) return false
    return true
  }
}
