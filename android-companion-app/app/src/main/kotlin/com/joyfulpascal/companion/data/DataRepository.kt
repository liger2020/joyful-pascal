package com.joyfulpascal.companion.data

import android.content.Context
import android.net.Uri
import com.joyfulpascal.companion.ai.AssistantVaultStore
import com.joyfulpascal.companion.ai.ChatHistoryPage
import com.joyfulpascal.companion.ai.CompanionReminder
import com.joyfulpascal.companion.ai.FlowGuardianPreferences
import com.joyfulpascal.companion.ai.SleepSanctuaryPreferences
import com.joyfulpascal.companion.ai.BilingualTheaterStateDto
import com.joyfulpascal.companion.ai.RealityLockPreferences
import com.joyfulpascal.companion.ai.DeskWindow3DPreferences
import com.joyfulpascal.companion.ai.QuietPulsePreferences
import com.joyfulpascal.companion.ai.SingingV2Preferences
import com.joyfulpascal.companion.ai.FlowShieldWidgetSnapshot
import com.joyfulpascal.companion.ai.GentleSensePreferences
import com.joyfulpascal.companion.ai.LanternGuardrailsState
import com.joyfulpascal.companion.ai.QuantizedVector
import com.joyfulpascal.companion.ai.QuickNoteItem
import com.joyfulpascal.companion.ai.StudyConceptGraph
import com.joyfulpascal.companion.sync.LanPairedPeerStoreManager
import com.joyfulpascal.companion.sync.PairedLanPeerRecord
import com.joyfulpascal.companion.sync.PairedLanPeerStore
import java.io.File
import java.io.InputStream
import java.io.OutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.serialization.json.Json

/**
 * Data repository facade for Miyuki Companion app.
 *
 * Delegates persistence across [SettingsStore], [ChatAndMemoryStore], and [MediaImportStore]
 * while sharing a single synchronization lock, encrypted preferences, and AES-256-GCM crypto manager.
 */
class DataRepository(
  private val context: Context,
  private val cryptoManager: CryptoManager = CryptoManager(context),
  private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO
) {

  companion object {
    private const val GLTF_MAGIC_LE = 0x46546C67 // "glTF" in ASCII, little-endian uint32
    internal const val MAX_MODEL_BYTES = 100L * 1024L * 1024L // 100MB maximum
    private const val PREFS_NAME = "miyuki_companion_prefs"
    internal val SHARED_REPO_LOCK = Any()
    internal const val DEFAULT_BUNDLED_MODEL = "shiba_miyuki.vrm"
    internal const val MOBILE_V2_BUNDLED_MODEL = "shiba_miyuki_v2_mobile.vrm"

    internal val DATE_ISO_REGEX = Regex("^\\d{4}-\\d{2}-\\d{2}$")

    internal fun normalizeWeatherPreset(raw: String): String {
      val norm = raw.trim().replace(" ", "").replace("-", "").replace("_", "").lowercase()
      return when {
        norm.contains("rain") -> "LightRain"
        norm.contains("snow") -> "Snowflakes"
        norm.contains("cherry") || norm.contains("sakura") || norm.contains("blossom") -> "CherryBlossoms"
        norm.contains("star") || norm.contains("meteor") -> "ShootingStars"
        norm.contains("firework") -> "Fireworks"
        else -> "Clear"
      }
    }

    internal fun normalizeWorkPeriod(raw: String): String {
      return when (raw.trim().replace(" ", "").replace("-", "").replace("_", "").lowercase()) {
        "morning" -> "Morning"
        "noon", "day", "daylight" -> "Noon"
        "sunset", "evening", "dusk" -> "Sunset"
        "night", "midnight" -> "Night"
        else -> "Auto"
      }
    }

    internal fun normalizeBackdropPreset(raw: String): String {
      val n = raw.trim().replace("_", " ").replace("-", " ").lowercase()
      return when {
        n.contains("splat") || n.contains("gaussian") -> "Gaussian Splat Room"
        n.contains("balcony") -> "Night Balcony"
        n.contains("loft") -> "Modern Loft"
        n.contains("cafe") || n.contains("bistro") -> "Cafe Window"
        n.contains("stage") || n.contains("minimal") || n.contains("webgl") -> "Studio Stage"
        n.contains("anime") || n.contains("2.5d") || n == "room" -> "Anime Room"
        else -> "Cozy Study Desk"
      }
    }

    internal fun sanitizeRoomRealismBlend(value: Float): Float {
      return if (value.isFinite()) value.coerceIn(0.0f, 1.0f) else 0.0f
    }

    internal fun normalizeEnvironmentPreset(raw: String): String {
      return when (raw.trim().replace(" ", "").replace("-", "").replace("_", "").lowercase()) {
        "daylightsun" -> "Daylight Sun"
        "sunsetwarmth" -> "Sunset Warmth"
        "midnightneon" -> "Midnight Neon"
        "ardeskmode" -> "AR Desk Mode"
        else -> "Studio Dark"
      }
    }

    internal fun normalizeInteractionLiveliness(raw: String): String {
      return when (raw.trim().lowercase()) {
        "calm" -> "calm"
        "expressive" -> "expressive"
        else -> "natural"
      }
    }

    internal fun normalizeAvatarRenderStyle(raw: String): String {
      return when (raw.trim().replace(" ", "").replace("-", "").replace("_", "").lowercase()) {
        "animetoon", "anime", "animecel", "toon" -> "AnimeToon"
        "semirealisticpbr", "semirealpbr", "pbr", "semirealistic" -> "SemiRealisticPBR"
        else -> "Auto"
      }
    }

    internal fun normalizeCharacterName(raw: String): String {
      val cleaned = raw.filterNot { it.code < 0x20 || it.code == 0x7F }.trim()
      return cleaned.take(64).trim().ifEmpty { "Miyuki" }
    }

    internal fun normalizeSystemPrompt(raw: String): String {
      val trimmed = raw.trim()
      val sb = StringBuilder(minOf(trimmed.length, 4000))
      var i = 0
      while (i < trimmed.length && sb.length < 4000) {
        val ch = trimmed[i]
        if (ch == '\r') {
          if (i + 1 < trimmed.length && trimmed[i + 1] == '\n') i++
          sb.append('\n')
        } else if (ch == '\n' || ch == '\t' || (ch.code >= 0x20 && ch.code != 0x7F)) {
          sb.append(ch)
        }
        i++
      }
      return sb.toString().trim().take(4000)
    }

    internal fun normalizeCompanionSettings(settings: CompanionSettings): CompanionSettings {
      return settings.copy(
        characterName = normalizeCharacterName(settings.characterName),
        systemPrompt = normalizeSystemPrompt(settings.systemPrompt),
        environmentPreset = normalizeEnvironmentPreset(settings.environmentPreset),
        workPeriod = normalizeWorkPeriod(settings.workPeriod),
        weatherPreset = normalizeWeatherPreset(settings.weatherPreset),
        interactionLiveliness = normalizeInteractionLiveliness(settings.interactionLiveliness),
        avatarRenderStyle = normalizeAvatarRenderStyle(settings.avatarRenderStyle),
        backdropPreset = normalizeBackdropPreset(settings.backdropPreset),
        roomRealismBlend = sanitizeRoomRealismBlend(settings.roomRealismBlend)
      )
    }

    internal fun sanitizeImportedChatMessage(msg: ChatMessage): ChatMessage {
      val safeTps = msg.tokensPerSec?.takeIf { it.isFinite() && it > 0f }
      return msg.copy(
        isStreaming = false,
        tokensPerSec = safeTps
      )
    }

    internal fun inferMemoryCategory(text: String): MemoryCategory {
      val lower = text.trim().lowercase()
      return when {
        lower.contains("my name") || lower.contains("call me") || lower.contains("i am a ") ||
          lower.contains("i'm a ") || lower.contains("live in") || lower.contains("timezone") ||
          lower.contains("pixel") || lower.contains("miyuki") -> MemoryCategory.Identity
        lower.contains("finished") || lower.contains("shipped") || lower.contains("completed") ||
          lower.contains("graduated") || lower.contains("milestone") || lower.contains("achieved") ||
          lower.contains("unlocked") -> MemoryCategory.Milestones
        lower.contains("working on") || lower.contains("project") || lower.contains("building") ||
          lower.contains("repo") || lower.contains("studying") || lower.contains("developing") ||
          lower.contains("research") -> MemoryCategory.Projects
        else -> MemoryCategory.Preferences
      }
    }

    internal fun resolveModelLoadTarget(
      activeModelSource: String,
      customModelsDir: File?
    ): Pair<String, String>? {
      if (activeModelSource.isBlank() || activeModelSource == DEFAULT_BUNDLED_MODEL) {
        return null
      }
      if (activeModelSource == MOBILE_V2_BUNDLED_MODEL) {
        return Pair(
          "https://appassets.androidplatform.net/assets/models/$MOBILE_V2_BUNDLED_MODEL",
          MOBILE_V2_BUNDLED_MODEL
        )
      }
      if (customModelsDir == null) {
        return null
      }
      val preferredExt = if (activeModelSource.lowercase().endsWith(".glb")) "glb" else "vrm"
      val file = File(customModelsDir, "user_loaded_model.$preferredExt")
      return if (file.exists()) {
        Pair(
          "https://appassets.androidplatform.net/custom-models/user_loaded_model.$preferredExt?t=${file.lastModified()}",
          activeModelSource
        )
      } else {
        null
      }
    }

    internal fun validateModelStream(inputStream: InputStream): Pair<Boolean, Long> =
      copyAndValidateModelStream(inputStream, outputStream = null)

    internal fun copyAndValidateModelStream(
      inputStream: InputStream,
      outputStream: OutputStream?
    ): Pair<Boolean, Long> {
      val magicBuffer = ByteArray(4)
      var magicBytesRead = 0
      while (magicBytesRead < 4) {
        val count = inputStream.read(magicBuffer, magicBytesRead, 4 - magicBytesRead)
        if (count == -1) break
        magicBytesRead += count
      }

      if (magicBytesRead < 4) {
        return Pair(false, magicBytesRead.toLong())
      }

      val magic = ByteBuffer.wrap(magicBuffer).order(ByteOrder.LITTLE_ENDIAN).int
      if (magic != GLTF_MAGIC_LE) {
        return Pair(false, 4L)
      }

      outputStream?.write(magicBuffer, 0, 4)
      var totalBytes = 4L
      val buffer = ByteArray(8192)
      while (true) {
        val read = inputStream.read(buffer)
        if (read == -1) break
        totalBytes += read
        if (totalBytes > MAX_MODEL_BYTES) {
          return Pair(false, totalBytes)
        }
        outputStream?.write(buffer, 0, read)
      }
      outputStream?.flush()
      return Pair(true, totalBytes)
    }
  }

  private val json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
  }

  private val prefs = context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
  private val repoLock = SHARED_REPO_LOCK

  private val settingsStore = SettingsStore(prefs, json, cryptoManager, repoLock)
  private val rosterStore = RosterStore(prefs, json, cryptoManager, repoLock)
  private val ragStoreManager = RagKnowledgeStoreManager(prefs, json, cryptoManager, repoLock, context)
  private val photoDiaryStoreManager = PhotoDiaryStoreManager(context, prefs, json, cryptoManager, repoLock)
  private val wardrobeStoreManager = WardrobeStoreManager(context, prefs, json, cryptoManager, repoLock, ioDispatcher)
  private val socraticDebateStoreManager = SocraticDebateStoreManager(prefs, json, cryptoManager, repoLock)
  private val scrapbookStoreManager = ScrapbookStoreManager(prefs, json, cryptoManager, repoLock)
  private val lookDevLabStoreManager = LookDevLabStoreManager(prefs, json, cryptoManager, repoLock)
  private val moodWeatherStoreManager = MoodWeatherStoreManager(prefs, json, cryptoManager, repoLock)
  private val lanternGuardrailsStoreManager = LanternGuardrailsStoreManager(prefs, json, cryptoManager, repoLock)
  private val gentleSenseStoreManager = GentleSenseStoreManager(prefs, json, cryptoManager, repoLock)
  private val flowGuardianStoreManager = FlowGuardianStoreManager(prefs, json, cryptoManager, repoLock)
  private val sleepSanctuaryStoreManager = SleepSanctuaryStoreManager(prefs, json, cryptoManager, repoLock)
  private val singingV2StoreManager = SingingV2StoreManager(prefs, json, cryptoManager, repoLock)
  private val bilingualTheaterStoreManager = BilingualTheaterStoreManager(prefs, json, cryptoManager, repoLock)
  private val realityLockStoreManager = RealityLockStoreManager(prefs, json, cryptoManager, repoLock)
  private val deskWindow3DStoreManager = DeskWindow3DStoreManager(prefs, json, cryptoManager, repoLock)
  private val quietPulseStoreManager = QuietPulseStoreManager(prefs, json, cryptoManager, repoLock)
  private val cinemaStudioStoreManager = CinemaStudioStoreManager(prefs, json, cryptoManager, repoLock)
  internal val creatorPackStoreManager = CreatorPackStoreManager(context, prefs, json, cryptoManager, repoLock)
  private val assistantVaultStoreManager = AssistantVaultStoreManager(prefs, json, cryptoManager, repoLock)
  private val pairedPeerStoreManager = LanPairedPeerStoreManager(prefs, cryptoManager, repoLock)
  private val chatAndMemoryStore = ChatAndMemoryStore(context, prefs, json, cryptoManager, repoLock, settingsStore, rosterStore, ragStoreManager, photoDiaryStoreManager, wardrobeStoreManager, socraticDebateStoreManager, scrapbookStoreManager, creatorPackStoreManager, assistantVaultStoreManager, ioDispatcher)
  private val mediaImportStore = MediaImportStore(context, prefs, json, cryptoManager, repoLock, ioDispatcher)

  fun loadSettings(): CompanionSettings = settingsStore.loadSettings()
  fun saveSettings(settings: CompanionSettings) = settingsStore.saveSettings(settings)
  suspend fun loadChatHistory(limit: Int = 60): List<ChatMessage> = chatAndMemoryStore.loadChatHistory(limit)
  suspend fun loadChatHistoryPage(limit: Int = 60, beforeTimestampMs: Long? = null): ChatHistoryPage = chatAndMemoryStore.loadChatHistoryPage(limit, beforeTimestampMs)
  suspend fun searchChatHistory(query: String, limit: Int = 50): List<ChatMessage> = chatAndMemoryStore.searchChatHistory(query, limit)
  suspend fun insertOrUpdateMessage(msg: ChatMessage) = chatAndMemoryStore.insertOrUpdateMessage(msg)
  suspend fun clearChatHistory(): List<ChatMessage> = chatAndMemoryStore.clearChatHistory()
  suspend fun loadPinnedMemories(): List<String> = chatAndMemoryStore.loadPinnedMemories()
  suspend fun addPinnedMemory(fact: String): List<String> = chatAndMemoryStore.addPinnedMemory(fact)
  suspend fun removePinnedMemory(fact: String): List<String> = chatAndMemoryStore.removePinnedMemory(fact)
  fun loadMemoryBlocks(): List<MemoryBlock> = chatAndMemoryStore.loadMemoryBlocks()
  fun saveMemoryBlocks(blocks: List<MemoryBlock>) = chatAndMemoryStore.saveMemoryBlocks(blocks)
  fun loadDailyFocusHistory(): List<DailyFocusBucket> = settingsStore.loadDailyFocusHistory()
  fun saveDailyFocusHistory(history: List<DailyFocusBucket>) = settingsStore.saveDailyFocusHistory(history)
  fun loadStoryArcProgress(): List<StoryArcProgress> = settingsStore.loadStoryArcProgress()
  fun saveStoryArcProgress(arcs: List<StoryArcProgress>) = settingsStore.saveStoryArcProgress(arcs)
  fun loadSoundscapeSettings(): SoundscapeSettings = settingsStore.loadSoundscapeSettings()
  fun saveSoundscapeSettings(settings: SoundscapeSettings) = settingsStore.saveSoundscapeSettings(settings)
  fun loadCompanionBondState(): CompanionBondState = settingsStore.loadCompanionBondState()
  fun saveCompanionBondState(state: CompanionBondState) = settingsStore.saveCompanionBondState(state)
  fun loadMobilePlaySettings(): MobilePlaySettings = settingsStore.loadMobilePlaySettings()
  fun saveMobilePlaySettings(settings: MobilePlaySettings) = settingsStore.saveMobilePlaySettings(settings)
  fun loadEcoLongevityEnabled(): Boolean = settingsStore.loadEcoLongevityEnabled()
  fun saveEcoLongevityEnabled(enabled: Boolean) = settingsStore.saveEcoLongevityEnabled(enabled)
  fun checkpointDatabaseWal(mode: String = "PASSIVE"): Boolean {
    val mainOk = chatAndMemoryStore.checkpointDatabaseWal(mode)
    ragStoreManager.checkpointWalPassive()
    return mainOk
  }
  @Volatile private var ragStoreRevisionCounter: Long = 0L

  fun ragStoreRevision(): Long = ragStoreRevisionCounter

  fun exportSyncBundle(nowMs: Long = System.currentTimeMillis()): CompanionSyncBundle = chatAndMemoryStore.exportSyncBundle(nowMs)
  fun applyMergedSyncBundle(merged: CompanionSyncBundle) {
    chatAndMemoryStore.applyMergedSyncBundle(merged)
    ragStoreRevisionCounter++
  }
  internal fun setSyncSqliteCommitOverrideForTest(
    override: ((List<String>, List<android.content.ContentValues>, List<android.content.ContentValues>, List<android.content.ContentValues>) -> Unit)?
  ) {
    chatAndMemoryStore.sqliteSyncCommitOverrideForTest = override
  }
  fun applyMergedSyncBundleWithLocalCatchup(merged: CompanionSyncBundle, exportedLocalBundle: CompanionSyncBundle): CompanionSyncBundle {
    val result = chatAndMemoryStore.applyMergedSyncBundleWithLocalCatchup(merged, exportedLocalBundle)
    ragStoreRevisionCounter++
    return result
  }
  fun resolveModelLoadTarget(activeModelSource: String): Pair<String, String>? = mediaImportStore.resolveModelLoadTarget(activeModelSource)
  suspend fun importCustomModelUri(uri: Uri): Pair<String, String>? = mediaImportStore.importCustomModel(uri)
  suspend fun importCustomModel(uri: Uri): Pair<String, String>? = mediaImportStore.importCustomModel(uri)
  fun customDancesDirectory(): File = mediaImportStore.customDancesDirectory()
  fun buildCustomDanceUrl(fileName: String): String = mediaImportStore.buildCustomDanceUrl(fileName)
  fun loadImportedVrmaDances(): List<ImportedVrmaDance> = mediaImportStore.loadImportedVrmaDances()
  suspend fun importVrmaDance(uri: Uri): Pair<ImportedVrmaDance, String>? = mediaImportStore.importVrmaDance(uri)
  fun deleteImportedVrmaDance(danceId: String) = mediaImportStore.deleteImportedVrmaDance(danceId)
  fun loadRosterStore(): CharacterRosterStore = rosterStore.loadRosterStore()
  fun saveRosterStore(store: CharacterRosterStore) { rosterStore.saveRosterStore(store) }
  fun selectActiveRosterCharacter(characterId: String): CharacterRosterStore = rosterStore.selectActiveCharacter(characterId)
  fun cloneMixedRosterCharacter(sourceId: String? = null): CharacterRosterStore = rosterStore.cloneMixedCharacter(sourceId)
  fun cycleRosterCharacterStyle(characterId: String): CharacterRosterStore = rosterStore.cycleCharacterRenderStyle(characterId)
  fun deleteRosterCharacter(characterId: String): CharacterRosterStore = rosterStore.deleteCharacter(characterId)
  fun toggleRosterSquadMember(characterId: String): CharacterRosterStore = rosterStore.toggleSquadMember(characterId)
  fun updateGroupDanceConfig(transform: (GroupDanceConfig) -> GroupDanceConfig): CharacterRosterStore = rosterStore.updateGroupConfig(transform)
  fun loadRagKnowledgeStore(): RagKnowledgeStore = ragStoreManager.loadStore()
  fun saveRagKnowledgeStore(store: RagKnowledgeStore): RagKnowledgeStore =
    ragStoreManager.saveStore(store).also { ragStoreRevisionCounter++ }
  fun updateRagKnowledgeStore(transform: (RagKnowledgeStore) -> RagKnowledgeStore): RagKnowledgeStore =
    ragStoreManager.updateStore(transform).also { ragStoreRevisionCounter++ }
  fun isRagSqliteVaultActive(): Boolean = ragStoreManager.isEncryptedSqliteActive
  fun saveRagDocumentVectors(docId: String, vectors: Map<String, QuantizedVector>) =
    ragStoreManager.saveDocumentVectors(docId, vectors)
  fun loadRagDocumentVectors(docId: String): Map<String, QuantizedVector>? =
    ragStoreManager.loadDocumentVectors(docId)
  fun saveRagConceptGraph(graph: StudyConceptGraph) = ragStoreManager.saveConceptGraph(graph)
  fun loadRagConceptGraph(): StudyConceptGraph = ragStoreManager.loadConceptGraph()
  fun loadPhotoDiaryStore(): PhotoDiaryStore = photoDiaryStoreManager.loadStore()
  fun savePhotoDiaryEntry(entry: PhotoDiaryEntrySummary, jpegBytes: ByteArray): Result<PhotoDiaryEntrySummary> = photoDiaryStoreManager.savePhotoEntry(entry, jpegBytes)
  fun loadPhotoDiaryImageBytes(entryId: String): ByteArray? = photoDiaryStoreManager.loadPhotoBytes(entryId)
  fun deletePhotoDiaryEntry(entryId: String): PhotoDiaryStore = photoDiaryStoreManager.deletePhotoEntry(entryId)
  fun loadPhotoWallState(): PhotoWallState = photoDiaryStoreManager.loadPhotoWallState()
  fun savePhotoWallState(state: PhotoWallState): PhotoWallState = photoDiaryStoreManager.savePhotoWallState(state)
  fun loadWardrobeStudioState(): WardrobeStudioState = wardrobeStoreManager.loadState()
  fun saveWardrobeStudioState(state: WardrobeStudioState): WardrobeStudioState = wardrobeStoreManager.saveState(state)
  fun loadSocraticDebateState(): SocraticDebateState = socraticDebateStoreManager.loadState()
  fun saveSocraticDebateState(state: SocraticDebateState): SocraticDebateState = socraticDebateStoreManager.saveState(state)
  fun loadScrapbookState(): ScrapbookState = scrapbookStoreManager.loadState()
  fun saveScrapbookState(state: ScrapbookState): ScrapbookState = scrapbookStoreManager.saveState(state)
  fun loadLookDevShaderLabProfile(): LookDevShaderLabProfile = lookDevLabStoreManager.loadProfile()
  fun saveLookDevShaderLabProfile(profile: LookDevShaderLabProfile): LookDevShaderLabProfile = lookDevLabStoreManager.saveProfile(profile)
  fun loadMoodWeatherState(): MoodWeatherPrefsState = moodWeatherStoreManager.loadState()
  fun saveMoodWeatherState(state: MoodWeatherPrefsState): MoodWeatherPrefsState = moodWeatherStoreManager.saveState(state)
  fun loadLanternGuardrailsState(): LanternGuardrailsState = lanternGuardrailsStoreManager.loadState()
  fun saveLanternGuardrailsState(state: LanternGuardrailsState): LanternGuardrailsState = lanternGuardrailsStoreManager.saveState(state)
  fun mergeAndSaveLanternGuardrailsState(remote: LanternGuardrailsState): LanternGuardrailsState =
    lanternGuardrailsStoreManager.mergeAndSaveState(remote)
  fun loadGentleSensePreferences(): GentleSensePreferences = gentleSenseStoreManager.loadPreferences()
  fun saveGentleSensePreferences(preferences: GentleSensePreferences): GentleSensePreferences =
    gentleSenseStoreManager.savePreferences(preferences)
  fun loadFlowGuardianPreferences(): FlowGuardianPreferences = flowGuardianStoreManager.loadPreferences()
  fun saveFlowGuardianPreferences(preferences: FlowGuardianPreferences): FlowGuardianPreferences =
    flowGuardianStoreManager.savePreferences(preferences)
  fun loadFlowShieldSnapshot(): FlowShieldWidgetSnapshot = flowGuardianStoreManager.loadWidgetSnapshot()
  fun saveFlowShieldSnapshot(snapshot: FlowShieldWidgetSnapshot): FlowShieldWidgetSnapshot =
    flowGuardianStoreManager.saveWidgetSnapshot(snapshot)
  fun mergeAndSaveFlowShieldSnapshot(remote: FlowShieldWidgetSnapshot): FlowShieldWidgetSnapshot =
    flowGuardianStoreManager.mergeAndSaveWidgetSnapshot(remote)

  fun loadSleepSanctuaryPreferences(): SleepSanctuaryPreferences =
    sleepSanctuaryStoreManager.loadPreferences()

  fun saveSleepSanctuaryPreferences(preferences: SleepSanctuaryPreferences): SleepSanctuaryPreferences =
    sleepSanctuaryStoreManager.savePreferences(preferences)

  fun loadSingingV2Preferences(): SingingV2Preferences =
    singingV2StoreManager.loadPreferences()

  fun saveSingingV2Preferences(preferences: SingingV2Preferences): SingingV2Preferences =
    singingV2StoreManager.savePreferences(preferences)

  fun loadBilingualTheaterState(): BilingualTheaterStateDto =
    bilingualTheaterStoreManager.loadState()

  fun saveBilingualTheaterState(state: BilingualTheaterStateDto): BilingualTheaterStateDto =
    bilingualTheaterStoreManager.saveState(state)

  fun loadRealityLockPreferences(): RealityLockPreferences =
    realityLockStoreManager.loadPreferences()

  fun saveRealityLockPreferences(preferences: RealityLockPreferences): RealityLockPreferences =
    realityLockStoreManager.savePreferences(preferences)

  fun loadDeskWindow3DPreferences(): DeskWindow3DPreferences =
    deskWindow3DStoreManager.loadPreferences()

  fun saveDeskWindow3DPreferences(preferences: DeskWindow3DPreferences): DeskWindow3DPreferences =
    deskWindow3DStoreManager.savePreferences(preferences)

  fun loadQuietPulsePreferences(): QuietPulsePreferences =
    quietPulseStoreManager.loadPreferences()

  fun saveQuietPulsePreferences(preferences: QuietPulsePreferences): QuietPulsePreferences =
    quietPulseStoreManager.savePreferences(preferences)
  fun loadCinemaStudioState(): CinemaStudioPrefsState = cinemaStudioStoreManager.loadState()
  fun saveCinemaStudioState(state: CinemaStudioPrefsState): CinemaStudioPrefsState = cinemaStudioStoreManager.saveState(state)
  fun loadChoreographyCoachState(): ChoreographyCoachState = settingsStore.loadChoreographyCoachState()
  fun saveChoreographyCoachState(state: ChoreographyCoachState): ChoreographyCoachState = settingsStore.saveChoreographyCoachState(state)
  fun loadCustomAccessorySlotUrls(): Map<String, Pair<String, String>> = wardrobeStoreManager.loadCustomAccessorySlotUrls()
  suspend fun importCustomAccessoryGlb(slot: String, uri: Uri): Result<Pair<String, String>> = wardrobeStoreManager.importCustomAccessoryGlb(slot, uri)
  fun clearCustomAccessoryGlb(slot: String) = wardrobeStoreManager.clearCustomAccessoryGlb(slot)
  fun loadModPackStore(): ModPackStore = creatorPackStoreManager.loadStore()
  fun importCreatorPackUri(uri: Uri): Result<ModPackSummary> = creatorPackStoreManager.importPackUri(uri)
  fun removeCreatorPack(packId: String): ModPackStore = creatorPackStoreManager.removePack(packId)
  fun importCustomSplatUri(uri: Uri): Result<Pair<String, String>> = creatorPackStoreManager.importCustomSplatUri(uri)
  fun setActiveVoicePack(voicePresetId: String): ModPackStore = creatorPackStoreManager.setActiveVoicePack(voicePresetId)
  fun setActiveSplatFileName(fileName: String): ModPackStore = creatorPackStoreManager.setActiveSplatFileName(fileName)
  fun resolveCreatorPackManifest(packId: String): ModPackManifest? = creatorPackStoreManager.resolvePackManifest(packId)
  fun resolveCreatorPackSplatFileName(packId: String): String? = creatorPackStoreManager.resolvePackSplatFileName(packId)
  fun resolveCreatorPackSplatUrl(packId: String): String? = creatorPackStoreManager.resolvePackSplatUrl(packId)
  fun resolveActiveSplatUrl(): String? = creatorPackStoreManager.resolveActiveSplatUrl()
  fun loadAssistantVaultStore(includeDeleted: Boolean = false): AssistantVaultStore = assistantVaultStoreManager.loadStore(includeDeleted)
  fun addAssistantReminder(reminder: CompanionReminder): AssistantVaultStore = assistantVaultStoreManager.addReminder(reminder)
  fun toggleAssistantReminder(reminderId: String): AssistantVaultStore = assistantVaultStoreManager.toggleReminder(reminderId)
  fun deleteAssistantReminder(reminderId: String): AssistantVaultStore = assistantVaultStoreManager.deleteReminder(reminderId)
  fun addAssistantQuickNote(note: QuickNoteItem): AssistantVaultStore = assistantVaultStoreManager.addQuickNote(note)
  fun toggleAssistantQuickNotePin(noteId: String): AssistantVaultStore = assistantVaultStoreManager.toggleQuickNotePin(noteId)
  fun deleteAssistantQuickNote(noteId: String): AssistantVaultStore = assistantVaultStoreManager.deleteQuickNote(noteId)
  fun loadPairedLanPeers(): PairedLanPeerStore = pairedPeerStoreManager.loadStore()
  fun savePairedLanPeers(store: PairedLanPeerStore): PairedLanPeerStore = pairedPeerStoreManager.saveStore(store)
  fun enrollPairedLanPeer(record: PairedLanPeerRecord, autoMesh: Boolean? = null): PairedLanPeerStore =
    pairedPeerStoreManager.enrollPeer(record, autoMesh)
  fun revokePairedLanPeer(peerId: String): PairedLanPeerStore = pairedPeerStoreManager.revokePeer(peerId)
  fun setLanAutoMeshEnabled(enabled: Boolean): PairedLanPeerStore = pairedPeerStoreManager.setAutoMeshEnabled(enabled)
  fun setLanPeerBinarySyncEnabled(peerId: String, enabled: Boolean): PairedLanPeerStore =
    pairedPeerStoreManager.setBinarySyncEnabled(peerId, enabled)
}
