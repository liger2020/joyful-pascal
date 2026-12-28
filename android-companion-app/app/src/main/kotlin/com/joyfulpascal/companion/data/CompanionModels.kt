package com.joyfulpascal.companion.data

import com.joyfulpascal.companion.ai.CompanionReminder
import com.joyfulpascal.companion.ai.QuickNoteItem
import kotlinx.serialization.Serializable

@Serializable
enum class MessageRole {
  USER,
  ASSISTANT,
  SYSTEM
}

@Serializable
data class ChatMessage(
  val id: String,
  val role: MessageRole,
  val text: String,
  val emotion: String = "neutral",
  val gesture: String = "Idle",
  val timestampMs: Long = System.currentTimeMillis(),
  val isStreaming: Boolean = false,
  val tokensPerSec: Float? = null
)

@Serializable
data class BodyProportions(
  val bustSize: Float = 0.0f,
  val waistSlim: Float = 0.0f,
  val hipWidth: Float = 0.0f,
  val thighFull: Float = 0.0f
)

@Serializable
data class AvatarCalibrationEntry(
  val avatarKey: String = "shiba_miyuki.vrm",
  val seatHeightOffset: Float = 0.0f,
  val eyeLevelOffset: Float = 0.0f,
  val teacupGripOffset: Float = 0.0f,
  val chairForwardOffset: Float = 0.0f
)

@Serializable
data class CompanionSettings(
  val characterName: String = "Miyuki",
  val systemPrompt: String = DEFAULT_MIYUKI_SYSTEM_PROMPT,
  val temperature: Float = 0.65f,
  val topK: Int = 20,
  val maxOutputTokens: Int = 256,
  val ttsEnabled: Boolean = true,
  val speechRate: Float = 1.04f,
  val speechPitch: Float = 1.10f,
  val outlineEnabled: Boolean = true,
  val backgroundTheme: String = "magic-academy",
  val environmentPreset: String = "Studio Dark",
  val workPeriod: String = "Auto",
  val weatherPreset: String = "Clear",
  val activeModelSource: String = "shiba_miyuki.vrm",
  val bodyProportions: BodyProportions = BodyProportions(),
  val interactionLiveliness: String = "natural",
  val avatarRenderStyle: String = "Auto",
  val backdropPreset: String = "Cozy Study Desk",
  val roomRealismBlend: Float = 0.0f,
  val avatarSeatHeightOffset: Float = 0.0f,
  val avatarEyeLevelOffset: Float = 0.0f,
  val avatarTeacupGripOffset: Float = 0.0f,
  val avatarChairForwardOffset: Float = 0.0f,
  val avatarCalibrations: List<AvatarCalibrationEntry> = emptyList()
) {
  /**
   * Privacy invariant: Front-camera gesture mirror is strictly opt-in per active foreground session,
   * always OFF by default, and never persisted across cold starts or LAN Sync.
   */
  val frontCameraGestureMirrorEnabled: Boolean
    get() = false

  companion object {
    const val DEFAULT_MIYUKI_SYSTEM_PROMPT =
      "You are Shiba Miyuki (V9.1), an elegant, warm, and intelligent First High School magic student and personal 3D companion running on-device via Gemini Nano on the user's Google Pixel 10 Pro XL. " +
        "Start every reply with an emotion tag and a gesture tag in brackets, choosing from " +
        "[emotion:neutral|happy|surprised|relaxed|sad|angry] and [gesture:Idle|Wave|Peace|Nod|Think|Bow]. " +
        "Keep responses natural, affectionate, and concise (1 to 3 sentences)."
  }
}

@Serializable
enum class MemoryCategory {
  Identity,
  Preferences,
  Projects,
  Milestones
}

@Serializable
data class MemoryBlock(
  val id: String,
  val category: MemoryCategory = MemoryCategory.Preferences,
  val content: String,
  val confidence: Float = 0.85f,
  val createdAtMs: Long = 0L,
  val updatedAtMs: Long = 0L,
  val sourceSessionId: String = "",
  val isPinned: Boolean = false
)

@Serializable
data class DailyFocusBucket(
  val dateIso: String,
  val focusMinutes: Int = 0,
  val sessions: Int = 0
)

@Serializable
data class StoryArcProgress(
  val arcId: String,
  val currentChapterIndex: Int = 0,
  val completedChapterIds: List<String> = emptyList(),
  val lastChapterDateIso: String = "",
  val unlockedFlags: List<String> = emptyList()
)

@Serializable
data class SoundscapeSettings(
  val isPlaying: Boolean = false,
  val activeTrackId: String = "proc_lofi_rhodes",
  val masterVolume: Float = 0.45f,
  val rainVolume: Float = 0.0f,
  val snowWindVolume: Float = 0.0f,
  val windChimesVolume: Float = 0.0f,
  val nightAmbienceVolume: Float = 0.0f
)

@Serializable
data class MobilePlaySettings(
  val motionSensorsEnabled: Boolean = true,
  val hapticsEnabled: Boolean = true
)

@Serializable
data class DesktopFocusBridge(
  val dailyFocusHistory: List<DailyFocusBucket> = emptyList()
)

@Serializable
data class CharacterRosterEntry(
  val characterId: String = "",
  val displayName: String = "",
  val personaPrompt: String = "",
  val vrmPath: String = "",
  val renderStyleMode: String = "Auto",
  val voiceLanguage: String = "en",
  val voicePresetId: String = "miyuki_graceful",
  val accentColorHex: String = "#60A5FA",
  val outfitId: String = "HonorUniform",
  val heightScale: Float = 1.0f,
  val isDefault: Boolean = false,
  val updatedAtMs: Long = 0L
)

@Serializable
data class GroupDanceConfig(
  val squadCount: Int = 2,
  val formation: String = "Duo",
  val syncPattern: String = "Unison",
  val canonBeatLag: Float = 0.5f,
  val cameraMode: String = "WideFormation",
  val stageMode: String = "CrystalHoloStage",
  val groupBanterEnabled: Boolean = true,
  val rosterMemberIds: List<String> = emptyList()
)

@Serializable
data class GroupChatTurn(
  val turnId: String = "",
  val speakerId: String = "",
  val speakerName: String = "",
  val accentColorHex: String = "#60A5FA",
  val text: String = "",
  val emotion: String = "neutral",
  val gesture: String = "Idle",
  val voicePresetId: String = "",
  val isBanterReply: Boolean = false,
  val timestampMs: Long = 0L
)

@Serializable
data class CharacterRosterStore(
  val version: Int = 1,
  val activeCharacterId: String = "miyuki_primary",
  val characters: List<CharacterRosterEntry> = emptyList(),
  val groupConfig: GroupDanceConfig = GroupDanceConfig(),
  val recentGroupTurns: List<GroupChatTurn> = emptyList()
)

@Serializable
data class RagDocumentSummary(
  val docId: String = "",
  val fileName: String = "",
  val contentHash: String = "",
  val sourceKind: String = "",
  val chunkCount: Int = 0,
  val indexedAtMs: Long = 0L
)

@Serializable
data class RagChunk(
  val chunkId: String = "",
  val docId: String = "",
  val fileName: String = "",
  val sectionHeading: String = "",
  val chunkIndex: Int = 0,
  val text: String = ""
) {
  fun formatCitation(): String {
    val safeFile = fileName.trim().ifEmpty { "Document" }
    val safeHeading = sectionHeading.trim()
    return if (safeHeading.isEmpty()) "[$safeFile]" else "[$safeFile §$safeHeading]"
  }
}

@Serializable
data class RagDocumentRecord(
  val docId: String = "",
  val fileName: String = "",
  val contentHash: String = "",
  val sourceKind: String = "",
  val charCount: Int = 0,
  val chunkCount: Int = 0,
  val indexedAtMs: Long = 0L,
  val chunks: List<RagChunk> = emptyList()
) {
  fun toSummary(): RagDocumentSummary = RagDocumentSummary(
    docId = docId,
    fileName = fileName,
    contentHash = contentHash,
    sourceKind = sourceKind,
    chunkCount = if (chunks.isNotEmpty()) chunks.size else chunkCount,
    indexedAtMs = indexedAtMs
  )
}

@Serializable
data class FsrsCardState(
  val cardKey: String = "",
  val docId: String = "",
  val stabilityDays: Float = 0f,
  val difficulty: Float = 5.0f,
  val reps: Int = 0,
  val lapses: Int = 0,
  val state: String = "New",
  val lastReviewUtcMs: Long = 0L,
  val dueUtcMs: Long = 0L,
  val updatedAtUtcMs: Long = 0L
)

@Serializable
data class RagKnowledgeStore(
  val version: Int = 1,
  val ragChatContextEnabled: Boolean = true,
  val quizCorrectCount: Int = 0,
  val quizTotalCount: Int = 0,
  val documents: List<RagDocumentRecord> = emptyList(),
  val syncedRemoteSummaries: List<RagDocumentSummary> = emptyList(),
  val fsrsCards: List<FsrsCardState> = emptyList()
)

@Serializable
data class RagSearchHit(
  val docId: String = "",
  val fileName: String = "",
  val sectionHeading: String = "",
  val chunkIndex: Int = 0,
  val text: String = "",
  val score: Float = 0f
) {
  fun formatCitation(): String {
    val safeFile = fileName.trim().ifEmpty { "Document" }
    val safeHeading = sectionHeading.trim()
    return if (safeHeading.isEmpty()) "[$safeFile]" else "[$safeFile §$safeHeading]"
  }
}

@Serializable
data class RagQuizCard(
  val cardId: String = "",
  val docId: String = "",
  val fileName: String = "",
  val sectionHeading: String = "",
  val question: String = "",
  val answer: String = "",
  val hint: String = "",
  val options: List<String> = emptyList(),
  val chunkId: String = ""
)

@Serializable
data class PhotoDiaryEntrySummary(
  val entryId: String = "",
  val title: String = "",
  val caption: String = "",
  val mood: String = "neutral",
  val stagePreset: String = "Cozy Study Desk",
  val weather: String = "Clear",
  val characterNames: String = "Shiba Miyuki",
  val contentHash: String = "",
  val capturedAtMs: Long = 0L,
  val sourceDevice: String = "Android"
)

@Serializable
data class PhotoDiaryStore(
  val version: Int = 1,
  val entries: List<PhotoDiaryEntrySummary> = emptyList(),
  val syncedRemoteSummaries: List<PhotoDiaryEntrySummary> = emptyList()
)

@Serializable
data class PhotoWallState(
  val framedPhotoEntryId: String = "",
  val framedMemoryBlockId: String = "",
  val framedMemoryQuote: String = "",
  val activeKeepsakeSlot: String = "CrystalSnowflake",
  val activeTeacupStyle: String = "PorcelainSnowflake",
  val unlockedKeepsakeIds: List<String> = DEFAULT_UNLOCKED_KEEPSAKES,
  val unlockedTeacupIds: List<String> = DEFAULT_UNLOCKED_TEACUPS,
  val seenMilestoneMemoryIds: List<String> = emptyList(),
  val pendingOfferMemoryId: String = "",
  val recollectionCount: Int = 0,
  val updatedAtUtcMs: Long = 0L
) {
  companion object {
    val DEFAULT_UNLOCKED_KEEPSAKES = listOf(
      "AcademyCrest",
      "CrystalSnowflake",
      "SakuraPrism",
      "StarlightOrrery"
    )
    val DEFAULT_UNLOCKED_TEACUPS = listOf(
      "MatchaCeramic",
      "MidnightGold",
      "PorcelainSnowflake",
      "SakuraBlush"
    )
    val MILESTONE_KEEPSAKE_ORDER = listOf("MilestoneLantern", "MemoryHourglass")
    val MILESTONE_TEACUP_ORDER = listOf("AuroraGlaze", "KintsugiGold")

    fun createDefault(): PhotoWallState = PhotoWallState()
  }
}

@Serializable
data class ModPackSummary(
  val packId: String = "",
  val name: String = "",
  val author: String = "",
  val version: String = "1.0.0",
  val kind: String = "Bundle",
  val voicePresetId: String = "",
  val entryCount: Int = 0,
  val contentHash: String = "",
  val installedAtMs: Long = 0L
)

@Serializable
data class ModPackManifest(
  val packId: String = "",
  val name: String = "",
  val author: String = "",
  val version: String = "1.0.0",
  val kind: String = "Bundle",
  val description: String = "",
  val voicePresetId: String = "",
  val voicePresetDisplayName: String = "",
  val voiceLanguage: String = "en",
  val voiceReferenceAudio: String = "",
  val splatRoomFile: String = "",
  val avatarVrmFile: String = "",
  val danceFiles: List<String> = emptyList(),
  val lyricFiles: List<String> = emptyList(),
  val rateScale: Float = 1.0f,
  val pitchScale: Float = 1.0f,
  val preferredVoiceName: String = ""
)

@Serializable
data class ModPackStore(
  val version: Int = 1,
  val activeVoicePackId: String = "miyuki_graceful",
  val activeSplatFileName: String = "",
  val packs: List<ModPackSummary> = emptyList(),
  val syncedRemotePacks: List<ModPackSummary> = emptyList()
)

@Serializable
data class CompanionBondState(
  val mood: String = "Cozy",
  val moodScore01: Float = 0.65f,
  val energy01: Float = 0.75f,
  val trustXp: Int = 0,
  val bondLevel: Int = 1,
  val dailyStreakDays: Int = 0,
  val lastInteractionUtcMs: Long = 0L,
  val stateUpdatedUtcMs: Long = 0L,
  val unlockedRewardIds: List<String> = emptyList(),
  val routineOverride: String = "Auto"
) {
  companion object {
    fun createDefault(): CompanionBondState = CompanionBondState()
  }
}

@Serializable
data class WardrobeStudioState(
  val fabricPresetId: String = "HonorAcademy",
  val weaveMode: String = "Smooth",
  val primaryTintHex: String = "#FFFFFF",
  val accentTintHex: String = "#FFFFFF",
  val roughness01: Float = 0.72f,
  val sheen01: Float = 0.0f,
  val metallicTrim01: Float = 0.0f,
  val eyewearId: String = "None",
  val headwearId: String = "None",
  val neckwearId: String = "None",
  val shouldersId: String = "None",
  val deskChairCollidersEnabled: Boolean = true,
  val updatedAtUtcMs: Long = 0L
) {
  companion object {
    val VALID_FABRIC_PRESETS = setOf(
      "HonorAcademy", "MidnightVelvet", "SakuraSilk", "SnowflakeSatin", "CozyKnitWarm", "CyberNeon", "Custom"
    )
    val VALID_WEAVE_MODES = setOf(
      "Smooth", "CottonTwill", "CozyKnit", "SilkSatin", "VelvetSheen"
    )
    val VALID_EYEWEAR_IDS = setOf("None", "ScholarGlasses", "StarlightVisor")
    val VALID_HEADWEAR_IDS = setOf("None", "VelvetRibbonBow", "WinterBeret")
    val VALID_NECKWEAR_IDS = setOf("None", "SilkScarf", "CrystalChoker")
    val VALID_SHOULDERS_IDS = setOf("None", "FrostCapelet")
    private val HEX_COLOR_REGEX = Regex("^#[0-9A-Fa-f]{6}$")

    fun createDefault(): WardrobeStudioState = WardrobeStudioState()

    fun normalizeHexColor(raw: String?, fallback: String = "#FFFFFF"): String {
      val s = raw?.trim().orEmpty()
      val prefixed = if (s.startsWith("#")) s else "#$s"
      return if (HEX_COLOR_REGEX.matches(prefixed)) prefixed.uppercase() else fallback
    }

    fun sanitize(input: WardrobeStudioState?): WardrobeStudioState {
      val src = input ?: return createDefault()
      fun matchCanonical(raw: String?, valid: Set<String>, fallback: String): String {
        val token = raw?.trim()?.replace("_", "")?.replace("-", "")?.replace(" ", "")?.lowercase().orEmpty()
        return valid.firstOrNull { it.lowercase() == token } ?: fallback
      }
      val preset = matchCanonical(src.fabricPresetId, VALID_FABRIC_PRESETS, "HonorAcademy")
      val weave = matchCanonical(src.weaveMode, VALID_WEAVE_MODES, "Smooth")
      val eyewear = matchCanonical(src.eyewearId, VALID_EYEWEAR_IDS, "None")
      val headwear = matchCanonical(src.headwearId, VALID_HEADWEAR_IDS, "None")
      val neckwear = matchCanonical(src.neckwearId, VALID_NECKWEAR_IDS, "None")
      val shoulders = matchCanonical(src.shouldersId, VALID_SHOULDERS_IDS, "None")
      fun safe01(v: Float, def: Float): Float = if (v.isNaN() || v.isInfinite()) def else v.coerceIn(0f, 1f)
      return WardrobeStudioState(
        fabricPresetId = preset,
        weaveMode = weave,
        primaryTintHex = normalizeHexColor(src.primaryTintHex, "#FFFFFF"),
        accentTintHex = normalizeHexColor(src.accentTintHex, "#FFFFFF"),
        roughness01 = safe01(src.roughness01, 0.72f),
        sheen01 = safe01(src.sheen01, 0.0f),
        metallicTrim01 = safe01(src.metallicTrim01, 0.0f),
        eyewearId = eyewear,
        headwearId = headwear,
        neckwearId = neckwear,
        shouldersId = shoulders,
        deskChairCollidersEnabled = src.deskChairCollidersEnabled,
        updatedAtUtcMs = src.updatedAtUtcMs.coerceAtLeast(0L)
      )
    }
  }
}

@Serializable
data class SocraticDebateTakeaway(
  val takeawayId: String = "",
  val topic: String = "",
  val proSummary: String = "",
  val conSummary: String = "",
  val synthesis: String = "",
  val citations: List<String> = emptyList(),
  val sourceDocId: String = "",
  val fsrsCardKey: String = "",
  val createdAtUtcMs: Long = 0L,
  val updatedAtUtcMs: Long = 0L,
  val deleted: Boolean = false
) {
  companion object {
    const val MAX_CITATIONS = 6
    private val VALID_ID_REGEX = Regex("^[A-Za-z0-9_-]{1,64}$")

    internal fun cleanSingleLine(raw: String?, maxLen: Int): String {
      if (raw.isNullOrEmpty()) return ""
      val sb = StringBuilder(minOf(raw.length, maxLen))
      for (ch in raw) {
        if (ch < ' ' || ch == '\u007F') continue
        sb.append(ch)
        if (sb.length >= maxLen) break
      }
      return sb.toString().trim()
    }

    fun sanitize(input: SocraticDebateTakeaway?): SocraticDebateTakeaway? {
      if (input == null) return null
      val id = cleanSingleLine(input.takeawayId, 64)
      val topic = cleanSingleLine(input.topic, 160)
      if (!VALID_ID_REGEX.matches(id) || topic.isEmpty()) return null
      val cleanCitations = ArrayList<String>(MAX_CITATIONS)
      val seenLower = HashSet<String>()
      for (c in input.citations) {
        if (cleanCitations.size >= MAX_CITATIONS) break
        val cc = cleanSingleLine(c, 120)
        if (cc.isNotEmpty() && seenLower.add(cc.lowercase())) cleanCitations.add(cc)
      }
      val created = input.createdAtUtcMs.coerceAtLeast(0L)
      val updated = maxOf(created, input.updatedAtUtcMs.coerceAtLeast(0L))
      return SocraticDebateTakeaway(
        takeawayId = id,
        topic = topic,
        proSummary = cleanSingleLine(input.proSummary, 360),
        conSummary = cleanSingleLine(input.conSummary, 360),
        synthesis = cleanSingleLine(input.synthesis, 420),
        citations = cleanCitations,
        sourceDocId = cleanSingleLine(input.sourceDocId, 64),
        fsrsCardKey = cleanSingleLine(input.fsrsCardKey, 96),
        createdAtUtcMs = created,
        updatedAtUtcMs = updated,
        deleted = input.deleted
      )
    }

    internal fun compareForMerge(a: SocraticDebateTakeaway, b: SocraticDebateTakeaway): Int {
      var cmp = a.updatedAtUtcMs.compareTo(b.updatedAtUtcMs)
      if (cmp != 0) return cmp
      cmp = a.deleted.compareTo(b.deleted)
      if (cmp != 0) return cmp
      cmp = a.createdAtUtcMs.compareTo(b.createdAtUtcMs)
      if (cmp != 0) return cmp
      cmp = a.topic.compareTo(b.topic)
      if (cmp != 0) return cmp
      cmp = a.synthesis.compareTo(b.synthesis)
      if (cmp != 0) return cmp
      cmp = a.proSummary.compareTo(b.proSummary)
      if (cmp != 0) return cmp
      cmp = a.conSummary.compareTo(b.conSummary)
      if (cmp != 0) return cmp
      cmp = a.sourceDocId.compareTo(b.sourceDocId)
      if (cmp != 0) return cmp
      cmp = a.fsrsCardKey.compareTo(b.fsrsCardKey)
      if (cmp != 0) return cmp
      cmp = a.citations.size.compareTo(b.citations.size)
      if (cmp != 0) return cmp
      for (i in a.citations.indices) {
        cmp = a.citations[i].compareTo(b.citations[i])
        if (cmp != 0) return cmp
      }
      return a.takeawayId.compareTo(b.takeawayId)
    }
  }
}

@Serializable
data class SocraticDebateState(
  val activePartnerPresetId: String = "AnimeClassmate",
  val activePartnerCharacterId: String = "",
  val boardVisibleOnDesk: Boolean = true,
  val completedDebatesCount: Int = 0,
  val savedTakeaways: List<SocraticDebateTakeaway> = emptyList(),
  val updatedAtUtcMs: Long = 0L
) {
  companion object {
    const val MAX_SAVED_TAKEAWAYS = 24
    val VALID_PARTNER_PRESETS = setOf("AnimeClassmate", "SemiRealProfessor", "RosterPartner")

    fun createDefault(): SocraticDebateState = SocraticDebateState()

    fun normalizePartnerPreset(raw: String?): String {
      val token = raw?.trim()?.replace("_", "")?.replace("-", "")?.replace(" ", "")?.lowercase().orEmpty()
      return when (token) {
        "semirealprofessor", "professor", "semirealisticpbr" -> "SemiRealProfessor"
        "rosterpartner", "roster", "cohost" -> "RosterPartner"
        else -> "AnimeClassmate"
      }
    }

    fun sanitize(input: SocraticDebateState?): SocraticDebateState {
      val src = input ?: return createDefault()
      val byId = LinkedHashMap<String, SocraticDebateTakeaway>()
      for (raw in src.savedTakeaways) {
        val clean = SocraticDebateTakeaway.sanitize(raw) ?: continue
        val key = clean.takeawayId.lowercase()
        val prev = byId[key]
        if (prev == null || SocraticDebateTakeaway.compareForMerge(clean, prev) > 0) {
          byId[key] = clean
        }
      }
      val sorted = byId.values
        .sortedWith(
          compareByDescending<SocraticDebateTakeaway> { it.updatedAtUtcMs }
            .thenByDescending { it.createdAtUtcMs }
            .thenBy { it.takeawayId }
        )
        .take(MAX_SAVED_TAKEAWAYS)

      return SocraticDebateState(
        activePartnerPresetId = normalizePartnerPreset(src.activePartnerPresetId),
        activePartnerCharacterId = SocraticDebateTakeaway.cleanSingleLine(src.activePartnerCharacterId, 64),
        boardVisibleOnDesk = src.boardVisibleOnDesk,
        completedDebatesCount = src.completedDebatesCount.coerceIn(0, 1_000_000),
        savedTakeaways = sorted,
        updatedAtUtcMs = src.updatedAtUtcMs.coerceAtLeast(0L)
      )
    }
  }
}

@Serializable
data class ScrapbookChapter(
  val chapterId: String = "",
  val title: String = "",
  val summary: String = "",
  val stagePreset: String = "Cozy Study Desk",
  val sourceMemoryIds: List<String> = emptyList(),
  val sourcePhotoEntryId: String = "",
  val focusSummary: String = "",
  val episodeId: String = "",
  val approvedForEpisodes: Boolean = true,
  val deleted: Boolean = false,
  val createdAtUtcMs: Long = 0L,
  val updatedAtUtcMs: Long = 0L
) {
  companion object {
    const val MAX_SOURCE_MEMORY_IDS = 12
    private val VALID_ID_REGEX = Regex("^[A-Za-z0-9_-]{1,64}$")

    fun normalizeStagePreset(raw: String?): String {
      val n = raw?.trim()?.replace("_", " ")?.replace("-", " ")?.lowercase().orEmpty()
      return when {
        n.contains("splat") || n.contains("gaussian") || n.contains("3dgs") -> "Gaussian Splat Room"
        n.contains("balcony") -> "Night Balcony"
        n.contains("loft") -> "Modern Loft"
        n.contains("cafe") || n.contains("bistro") -> "Cafe Window"
        n.contains("stage") || n.contains("minimal") || n.contains("webgl") -> "Studio Stage"
        n.contains("anime") || n.contains("2.5d") || n == "room" -> "Anime Room"
        else -> "Cozy Study Desk"
      }
    }

    fun cleanId(raw: String?): String {
      if (raw.isNullOrEmpty()) return ""
      val sb = StringBuilder(minOf(raw.length, 64))
      for (ch in raw) {
        if (ch.code < 0x20 || ch.code == 0x7F) continue
        sb.append(ch)
        if (sb.length >= 64) break
      }
      val s = sb.toString().trim()
      return if (VALID_ID_REGEX.matches(s)) s else ""
    }

    fun sanitize(input: ScrapbookChapter?, redactedMemorySet: Set<String> = emptySet()): ScrapbookChapter? {
      if (input == null) return null
      val id = cleanId(input.chapterId)
      val title = SocraticDebateTakeaway.cleanSingleLine(input.title, 96)
      if (id.isEmpty() || title.isEmpty()) return null

      val cleanSources = ScrapbookState.dedupeCaseInsensitiveOrdinalMin(
        raw = input.sourceMemoryIds,
        cleaner = { SocraticDebateTakeaway.cleanSingleLine(it, 64) },
        maxItems = MAX_SOURCE_MEMORY_IDS,
        excludeLower = redactedMemorySet
      )

      val created = input.createdAtUtcMs.coerceAtLeast(0L)
      val updated = maxOf(created, input.updatedAtUtcMs)
      return ScrapbookChapter(
        chapterId = id,
        title = title,
        summary = SocraticDebateTakeaway.cleanSingleLine(input.summary, 360),
        stagePreset = normalizeStagePreset(input.stagePreset),
        sourceMemoryIds = cleanSources,
        sourcePhotoEntryId = cleanId(input.sourcePhotoEntryId),
        focusSummary = SocraticDebateTakeaway.cleanSingleLine(input.focusSummary, 140),
        episodeId = cleanId(input.episodeId),
        approvedForEpisodes = !input.deleted && input.approvedForEpisodes,
        deleted = input.deleted,
        createdAtUtcMs = created,
        updatedAtUtcMs = updated
      )
    }

    fun compareForMerge(a: ScrapbookChapter, b: ScrapbookChapter): Int {
      var cmp = a.updatedAtUtcMs.compareTo(b.updatedAtUtcMs)
      if (cmp != 0) return cmp
      cmp = a.deleted.compareTo(b.deleted)
      if (cmp != 0) return cmp
      cmp = a.createdAtUtcMs.compareTo(b.createdAtUtcMs)
      if (cmp != 0) return cmp
      cmp = a.approvedForEpisodes.compareTo(b.approvedForEpisodes)
      if (cmp != 0) return cmp
      cmp = a.title.compareTo(b.title)
      if (cmp != 0) return cmp
      cmp = a.summary.compareTo(b.summary)
      if (cmp != 0) return cmp
      cmp = a.stagePreset.compareTo(b.stagePreset)
      if (cmp != 0) return cmp
      cmp = a.sourcePhotoEntryId.compareTo(b.sourcePhotoEntryId)
      if (cmp != 0) return cmp
      cmp = a.focusSummary.compareTo(b.focusSummary)
      if (cmp != 0) return cmp
      cmp = a.episodeId.compareTo(b.episodeId)
      if (cmp != 0) return cmp
      cmp = a.sourceMemoryIds.size.compareTo(b.sourceMemoryIds.size)
      if (cmp != 0) return cmp
      for (i in a.sourceMemoryIds.indices) {
        cmp = a.sourceMemoryIds[i].compareTo(b.sourceMemoryIds[i])
        if (cmp != 0) return cmp
      }
      return a.chapterId.compareTo(b.chapterId)
    }
  }
}

@Serializable
data class ScrapbookState(
  val firstCompanionDayIso: String = "",
  val chapters: List<ScrapbookChapter> = emptyList(),
  val watchedAnniversaryEpisodeIds: List<String> = emptyList(),
  val redactedMemoryIds: List<String> = emptyList(),
  val updatedAtUtcMs: Long = 0L
) {
  companion object {
    const val MAX_CHAPTERS = 24
    const val MAX_WATCHED_EPISODES = 16
    const val MAX_REDACTED_MEMORY_IDS = 128
    private val VALID_ISO_DATE_REGEX = Regex("^\\d{4}-\\d{2}-\\d{2}$")

    fun createDefault(): ScrapbookState = ScrapbookState()

    fun normalizeIsoDateOrEmpty(raw: String?): String {
      val s = raw?.trim().orEmpty()
      if (!VALID_ISO_DATE_REGEX.matches(s)) return ""
      val y = s.substring(0, 4).toIntOrNull() ?: return ""
      val m = s.substring(5, 7).toIntOrNull() ?: return ""
      val d = s.substring(8, 10).toIntOrNull() ?: return ""
      if (y < 1970 || m !in 1..12 || d !in 1..31) return ""
      val maxDay = when (m) {
        2 -> if ((y % 4 == 0 && y % 100 != 0) || y % 400 == 0) 29 else 28
        4, 6, 9, 11 -> 30
        else -> 31
      }
      return if (d <= maxDay) s else ""
    }

    fun dedupeCaseInsensitiveOrdinalMin(
      raw: List<String>,
      cleaner: (String) -> String,
      maxItems: Int,
      excludeLower: Set<String> = emptySet()
    ): List<String> {
      val winners = HashMap<String, String>()
      for (item in raw) {
        val clean = cleaner(item)
        if (clean.isEmpty()) continue
        val key = clean.lowercase()
        if (key in excludeLower) continue
        val existing = winners[key]
        if (existing == null || clean < existing) {
          winners[key] = clean
        }
      }
      val sorted = winners.values.sorted()
      return if (maxItems >= 0 && sorted.size > maxItems) sorted.take(maxItems) else sorted
    }

    fun sanitize(input: ScrapbookState?): ScrapbookState {
      val src = input ?: return createDefault()

      val cappedRedacted = dedupeCaseInsensitiveOrdinalMin(
        raw = src.redactedMemoryIds,
        cleaner = { SocraticDebateTakeaway.cleanSingleLine(it, 64) },
        maxItems = MAX_REDACTED_MEMORY_IDS
      )
      val redactedLower = cappedRedacted.mapTo(HashSet()) { it.lowercase() }

      val cappedWatched = dedupeCaseInsensitiveOrdinalMin(
        raw = src.watchedAnniversaryEpisodeIds,
        cleaner = { ScrapbookChapter.cleanId(it) },
        maxItems = MAX_WATCHED_EPISODES
      )

      val byId = LinkedHashMap<String, ScrapbookChapter>()
      for (raw in src.chapters) {
        val clean = ScrapbookChapter.sanitize(raw, redactedLower) ?: continue
        val key = clean.chapterId.lowercase()
        val prev = byId[key]
        if (prev == null || ScrapbookChapter.compareForMerge(clean, prev) > 0) {
          byId[key] = clean
        }
      }
      val sortedChapters = byId.values
        .sortedWith(
          compareByDescending<ScrapbookChapter> { it.updatedAtUtcMs }
            .thenByDescending { it.createdAtUtcMs }
            .thenBy { it.chapterId }
        )
        .take(MAX_CHAPTERS)

      return ScrapbookState(
        firstCompanionDayIso = normalizeIsoDateOrEmpty(src.firstCompanionDayIso),
        chapters = sortedChapters,
        watchedAnniversaryEpisodeIds = cappedWatched,
        redactedMemoryIds = cappedRedacted,
        updatedAtUtcMs = src.updatedAtUtcMs.coerceAtLeast(0L)
      )
    }
  }
}

@Serializable
data class ChoreographyCoachRecord(
  val routineId: String = "",
  val routineDisplayName: String = "",
  val bestScore: Int = 0,
  val bestAccuracy01: Float = 0f,
  val bestMaxCombo: Int = 0,
  val sessionsCompleted: Int = 0,
  val lastPlayedAtUtcMs: Long = 0L,
  val updatedAtUtcMs: Long = 0L
) {
  companion object {
    private fun cleanCoachString(raw: String): String {
      val sb = StringBuilder(minOf(raw.length, 96))
      for (ch in raw) {
        if (ch >= ' ' && ch != '\u007F') {
          sb.append(ch)
          if (sb.length >= 96) break
        }
      }
      return sb.toString().trim()
    }

    fun sanitize(input: ChoreographyCoachRecord?): ChoreographyCoachRecord? {
      if (input == null) return null
      val rid = cleanCoachString(input.routineId)
      if (rid.isEmpty()) return null
      val display = cleanCoachString(input.routineDisplayName).ifEmpty { rid }
      val safeAcc = if (input.bestAccuracy01.isFinite()) input.bestAccuracy01.coerceIn(0f, 1f) else 0f
      return ChoreographyCoachRecord(
        routineId = rid,
        routineDisplayName = display,
        bestScore = input.bestScore.coerceIn(0, 1_000_000),
        bestAccuracy01 = safeAcc,
        bestMaxCombo = input.bestMaxCombo.coerceIn(0, 10_000),
        sessionsCompleted = input.sessionsCompleted.coerceIn(0, 1_000_000),
        lastPlayedAtUtcMs = input.lastPlayedAtUtcMs.coerceAtLeast(0L),
        updatedAtUtcMs = input.updatedAtUtcMs.coerceAtLeast(0L)
      )
    }
  }
}

@Serializable
data class ChoreographyCoachState(
  val latencyOffsetMs: Int = 0,
  val totalSessionsCompleted: Int = 0,
  val totalPerfectBeats: Int = 0,
  val records: List<ChoreographyCoachRecord> = emptyList(),
  val updatedAtUtcMs: Long = 0L
) {
  companion object {
    const val MAX_RECORDS = 64
    const val MIN_LATENCY_OFFSET_MS = -250
    const val MAX_LATENCY_OFFSET_MS = 250

    fun createDefault(): ChoreographyCoachState = ChoreographyCoachState()

    fun sanitize(input: ChoreographyCoachState?): ChoreographyCoachState {
      val src = input ?: return createDefault()
      val dedup = LinkedHashMap<String, ChoreographyCoachRecord>()
      for (raw in src.records) {
        val clean = ChoreographyCoachRecord.sanitize(raw) ?: continue
        val key = clean.routineId.lowercase()
        val existing = dedup[key]
        if (existing == null) {
          dedup[key] = clean
        } else {
          val preferCleanName = clean.updatedAtUtcMs > existing.updatedAtUtcMs ||
            (clean.updatedAtUtcMs == existing.updatedAtUtcMs && clean.routineDisplayName > existing.routineDisplayName)
          val canonicalId = if (clean.routineId < existing.routineId) clean.routineId else existing.routineId
          dedup[key] = ChoreographyCoachRecord(
            routineId = canonicalId,
            routineDisplayName = if (preferCleanName) clean.routineDisplayName else existing.routineDisplayName,
            bestScore = maxOf(existing.bestScore, clean.bestScore),
            bestAccuracy01 = maxOf(existing.bestAccuracy01, clean.bestAccuracy01),
            bestMaxCombo = maxOf(existing.bestMaxCombo, clean.bestMaxCombo),
            sessionsCompleted = maxOf(existing.sessionsCompleted, clean.sessionsCompleted),
            lastPlayedAtUtcMs = maxOf(existing.lastPlayedAtUtcMs, clean.lastPlayedAtUtcMs),
            updatedAtUtcMs = maxOf(existing.updatedAtUtcMs, clean.updatedAtUtcMs)
          )
        }
      }
      val sorted = dedup.values
        .sortedWith(
          compareByDescending<ChoreographyCoachRecord> { it.bestScore }
            .thenByDescending { it.updatedAtUtcMs }
            .thenBy { it.routineId }
        )
        .take(MAX_RECORDS)
      return ChoreographyCoachState(
        latencyOffsetMs = src.latencyOffsetMs.coerceIn(MIN_LATENCY_OFFSET_MS, MAX_LATENCY_OFFSET_MS),
        totalSessionsCompleted = src.totalSessionsCompleted.coerceIn(0, 1_000_000),
        totalPerfectBeats = src.totalPerfectBeats.coerceIn(0, 10_000_000),
        records = sorted,
        updatedAtUtcMs = src.updatedAtUtcMs.coerceAtLeast(0L)
      )
    }
  }
}

@Serializable
data class CrdtDomainWatermark(
  val domain: String = "",
  val watermarkMs: Long = 0L
)

@Serializable
data class CrdtTombstone(
  val domain: String = "",
  val itemId: String = "",
  val deletedAtMs: Long = 0L
)

@Serializable
data class CrdtSyncMeta(
  val peerId: String = "",
  val hlcUtcMs: Long = 0L,
  val domainWatermarks: List<CrdtDomainWatermark> = emptyList(),
  val tombstones: List<CrdtTombstone> = emptyList()
) {
  companion object {
    const val MAX_DOMAIN_WATERMARKS = 32
    const val MAX_TOMBSTONES = 512

    private fun cleanCrdtToken(raw: String, maxLen: Int): String =
      raw.filterNot { it.code < 0x20 || it.code == 0x7F }.trim().take(maxLen)

    fun sanitize(input: CrdtSyncMeta?): CrdtSyncMeta? {
      if (input == null) return null
      val wmMap = linkedMapOf<String, Long>()
      for (w in input.domainWatermarks) {
        val d = cleanCrdtToken(w.domain, 64)
        if (d.isEmpty()) continue
        val ts = w.watermarkMs.coerceAtLeast(0L)
        val prev = wmMap[d]
        if (prev == null || ts > prev) wmMap[d] = ts
      }
      val sortedWm = wmMap.entries
        .sortedBy { it.key }
        .take(MAX_DOMAIN_WATERMARKS)
        .map { CrdtDomainWatermark(domain = it.key, watermarkMs = it.value) }

      val tombMap = linkedMapOf<String, CrdtTombstone>()
      for (t in input.tombstones) {
        val d = cleanCrdtToken(t.domain, 64)
        val id = cleanCrdtToken(t.itemId, 128)
        if (d.isEmpty() || id.isEmpty()) continue
        val ts = t.deletedAtMs.coerceAtLeast(0L)
        val key = "$d:$id"
        val prev = tombMap[key]
        if (prev == null || ts > prev.deletedAtMs) {
          tombMap[key] = CrdtTombstone(domain = d, itemId = id, deletedAtMs = ts)
        }
      }
      val sortedTombs = tombMap.values
        .sortedWith(compareByDescending<CrdtTombstone> { it.deletedAtMs }.thenBy { it.domain }.thenBy { it.itemId })
        .take(MAX_TOMBSTONES)

      return CrdtSyncMeta(
        peerId = cleanCrdtToken(input.peerId, 64),
        hlcUtcMs = input.hlcUtcMs.coerceAtLeast(0L),
        domainWatermarks = sortedWm,
        tombstones = sortedTombs
      )
    }
  }
}

@Serializable
data class CompanionSyncBundle(
  val schemaVersion: Int = 2,
  val exportedAtMs: Long = 0L,
  val settings: CompanionSettings = CompanionSettings(),
  val desktopSettings: DesktopFocusBridge? = null,
  val pinnedMemories: List<String> = emptyList(),
  val memoryBlocks: List<MemoryBlock> = emptyList(),
  val chatHistory: List<ChatMessage> = emptyList(),
  val dailyFocusHistory: List<DailyFocusBucket> = emptyList(),
  val storyArcs: List<StoryArcProgress> = emptyList(),
  val characterRoster: CharacterRosterStore? = null,
  val ragDocuments: List<RagDocumentSummary> = emptyList(),
  val photoDiaryEntries: List<PhotoDiaryEntrySummary> = emptyList(),
  val creatorPacks: List<ModPackSummary> = emptyList(),
  val reminders: List<CompanionReminder> = emptyList(),
  val quickNotes: List<QuickNoteItem> = emptyList(),
  val companionBondState: CompanionBondState? = null,
  val fsrsCards: List<FsrsCardState> = emptyList(),
  val photoWallState: PhotoWallState? = null,
  val wardrobeStudioState: WardrobeStudioState? = null,
  val socraticDebateState: SocraticDebateState? = null,
  val scrapbookState: ScrapbookState? = null,
  val choreographyCoachState: ChoreographyCoachState? = null,
  val crdtSyncMeta: CrdtSyncMeta? = null
) {
  fun resolveDailyFocusHistory(): List<DailyFocusBucket> {
    return if (dailyFocusHistory.isNotEmpty()) {
      dailyFocusHistory
    } else {
      desktopSettings?.dailyFocusHistory.orEmpty()
    }
  }
}

@Serializable
data class ModelStats(
  val fileName: String = "shiba_miyuki.vrm",
  val format: String = "VRM 1.0 (MToon + SpringBone)",
  val triangles: Int = 126086,
  val bones: Int = 54,
  val shapeKeys: Int = 19
)

sealed interface NanoStatus {
  data object Checking : NanoStatus
  data object Available : NanoStatus
  data object Downloadable : NanoStatus
  data class Downloading(val bytesDownloaded: Long) : NanoStatus
  data class Generating(val tokensGenerated: Int) : NanoStatus
  data class Unavailable(val reason: String) : NanoStatus
}

data class ParsedCompanionReply(
  val cleanText: String,
  val emotion: String,
  val gesture: String
)

object EmotionGestureParser {
  private val emotionRegex = Regex("""\[\s*emotion\s*:\s*([a-zA-Z]+)\s*]""", RegexOption.IGNORE_CASE)
  private val gestureRegex = Regex("""\[\s*gesture\s*:\s*([a-zA-Z]+)\s*]""", RegexOption.IGNORE_CASE)
  private val actionRegex = Regex("""\[\s*action\s*:[^\]]*]""", RegexOption.IGNORE_CASE)
  private val validEmotions = setOf("neutral", "happy", "angry", "sad", "relaxed", "surprised")
  private val validGestures = mapOf(
    "idle" to "Idle",
    "wave" to "Wave",
    "peace" to "Peace",
    "nod" to "Nod",
    "think" to "Think",
    "bow" to "Bow",
    "heartbow" to "HeartBow"
  )

  fun parse(rawText: String, fallbackEmotion: String = "neutral", fallbackGesture: String = "Idle"): ParsedCompanionReply {
    var detectedEmotion = fallbackEmotion
    var detectedGesture = fallbackGesture
    var hasExplicitEmotion = false
    var hasExplicitGesture = false

    emotionRegex.find(rawText)?.groupValues?.getOrNull(1)?.lowercase()?.let { em ->
      if (em in validEmotions) {
        detectedEmotion = em
        hasExplicitEmotion = true
      }
    }

    gestureRegex.find(rawText)?.groupValues?.getOrNull(1)?.lowercase()?.let { gs ->
      validGestures[gs]?.let {
        detectedGesture = it
        hasExplicitGesture = true
      }
    }

    val stripped = rawText
      .replace(emotionRegex, "")
      .replace(gestureRegex, "")
      .replace(actionRegex, "")
      // Also strip incomplete trailing bracket tags during streaming
      .replace(Regex("""\s*\[[^\]]*$"""), "")
      .trim()

    // Sentiment fallback if Gemini Nano didn't emit explicit tags
    if (!hasExplicitEmotion && detectedEmotion == "neutral" && stripped.isNotEmpty()) {
      val lower = stripped.lowercase()
      detectedEmotion = when {
        lower.contains("glad") || lower.contains("happy") || lower.contains("wonderful") ||
          lower.contains("smile") || lower.contains("hehe") || lower.contains("delighted") ||
          lower.contains("thank you") -> "happy"
        lower.contains("oh!") || lower.contains("wow") || lower.contains("really?") ||
          lower.contains("surprised") || lower.contains("my goodness") -> "surprised"
        lower.contains("calm") || lower.contains("peaceful") || lower.contains("gentle") ||
          lower.contains("rest") -> "relaxed"
        lower.contains("sorry") || lower.contains("sad") || lower.contains("unfortunately") -> "sad"
        else -> "neutral"
      }
    }

    if (!hasExplicitGesture && detectedGesture == "Idle" && stripped.isNotEmpty()) {
      val lower = stripped.lowercase()
      detectedGesture = when {
        lower.startsWith("hello") || lower.startsWith("hi ") || lower.contains("welcome back") -> "Wave"
        lower.contains("let me think") || lower.contains("hmm") || lower.contains("consider") -> "Think"
        lower.contains("honor") || lower.contains("pleasure") || lower.contains("at your service") -> "Bow"
        lower.contains("certainly") || lower.contains("of course") || lower.contains("understood") -> "Nod"
        else -> "Idle"
      }
    }

    return ParsedCompanionReply(
      cleanText = stripped,
      emotion = detectedEmotion,
      gesture = detectedGesture
    )
  }
}

@Serializable
data class ImportedVrmaDance(
  val id: String,
  val displayName: String,
  val fileName: String,
  val fileBytes: Long,
  val importedAtMs: Long
)
