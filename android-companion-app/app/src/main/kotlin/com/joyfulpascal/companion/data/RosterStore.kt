package com.joyfulpascal.companion.data

import android.content.SharedPreferences
import androidx.core.content.edit
import java.util.UUID
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

internal class RosterStore(
  private val prefs: SharedPreferences,
  private val json: Json,
  private val cryptoManager: CryptoManager,
  private val repoLock: Any
) {

  companion object {
    internal const val KEY_CHARACTER_ROSTER_ENCRYPTED = "character_roster_store_encrypted"
    const val PRIMARY_CHARACTER_ID = "miyuki_primary"
    const val CO_HOST_CHARACTER_ID = "aria_co"
    const val MAX_ROSTER_ANDROID_UI = 5
    const val MAX_ROSTER_STORAGE = 24
    const val MAX_SQUAD_MEMBERS = 5
    const val MAX_MOBILE_LAUNCH_SQUAD = 3
    const val MAX_RECENT_GROUP_TURNS = 60

    val VALID_RENDER_STYLES = setOf("Auto", "AnimeToon", "SemiRealisticPBR")
    val VALID_FORMATIONS = setOf("Duo", "Triangle", "VShape", "Diamond", "Line5")
    val VALID_SYNC_PATTERNS = setOf("Unison", "Mirror", "CanonWave")
    val VALID_CAMERA_MODES = setOf("WideFormation", "AutoSoloistCuts")
    val VALID_STAGE_MODES = setOf("CrystalHoloStage", "CozyRoomOpenFloor", "NightBalcony", "GaussianSplatRoom")

    private val CLONE_ACCENTS = listOf("#34D399", "#A78BFA", "#FBBF24", "#FB7185")
    private val HEX_COLOR_REGEX = Regex("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")

    fun resolveWebViewVrmUrl(vrmPath: String?): String {
      val clean = vrmPath?.trim().orEmpty()
      val base = "https://appassets.androidplatform.net/assets/models/"
      if (clean.isEmpty() || clean.contains("..")) return "$base${DataRepository.MOBILE_V2_BUNDLED_MODEL}"
      val leaf = clean.substringAfterLast('/').substringAfterLast('\\')
      return if (leaf.equals(DataRepository.DEFAULT_BUNDLED_MODEL, ignoreCase = true)) {
        "$base${DataRepository.DEFAULT_BUNDLED_MODEL}"
      } else {
        "$base${DataRepository.MOBILE_V2_BUNDLED_MODEL}"
      }
    }

    fun createDefaultRosterStore(nowMs: Long = System.currentTimeMillis()): CharacterRosterStore {
      val miyuki = CharacterRosterEntry(
        characterId = PRIMARY_CHARACTER_ID,
        displayName = "Shiba Miyuki",
        personaPrompt = CompanionSettings.DEFAULT_MIYUKI_SYSTEM_PROMPT,
        vrmPath = DataRepository.DEFAULT_BUNDLED_MODEL,
        renderStyleMode = "AnimeToon",
        accentColorHex = "#60A5FA",
        isDefault = true,
        updatedAtMs = nowMs
      )
      val aria = CharacterRosterEntry(
        characterId = CO_HOST_CHARACTER_ID,
        displayName = "Aria (Co-Host)",
        personaPrompt = "You are Aria, Miyuki's stylish studio co-host and dance partner.",
        vrmPath = DataRepository.MOBILE_V2_BUNDLED_MODEL,
        renderStyleMode = "SemiRealisticPBR",
        voicePresetId = "aria_bright",
        accentColorHex = "#F472B6",
        outfitId = "StudioChic",
        heightScale = 0.98f,
        updatedAtMs = nowMs
      )
      return CharacterRosterStore(
        characters = listOf(miyuki, aria),
        groupConfig = GroupDanceConfig(rosterMemberIds = listOf(PRIMARY_CHARACTER_ID, CO_HOST_CHARACTER_ID))
      )
    }

    fun sanitizeRosterStore(input: CharacterRosterStore): CharacterRosterStore {
      val seenIds = HashSet<String>()
      val cleanChars = ArrayList<CharacterRosterEntry>(MAX_ROSTER_STORAGE)
      for (raw in input.characters) {
        if (cleanChars.size >= MAX_ROSTER_STORAGE) break
        val id = raw.characterId.trim().take(64)
        if (id.isEmpty() || !seenIds.add(id.lowercase())) continue
        val cleanPath = raw.vrmPath.trim().take(512).let { if (it.contains("..")) "" else it }
        val style = DataRepository.normalizeAvatarRenderStyle(raw.renderStyleMode)
        val color = raw.accentColorHex.trim().let { if (HEX_COLOR_REGEX.matches(it)) it else "#60A5FA" }
        val scale = if (raw.heightScale.isFinite()) raw.heightScale.coerceIn(0.65f, 1.45f) else 1.0f
        cleanChars.add(
          raw.copy(
            characterId = id,
            displayName = raw.displayName.trim().take(200).ifEmpty { id },
            personaPrompt = raw.personaPrompt.trim().take(4000),
            vrmPath = cleanPath,
            renderStyleMode = if (style in VALID_RENDER_STYLES) style else "Auto",
            voiceLanguage = raw.voiceLanguage.trim().take(16).ifEmpty { "en" },
            voicePresetId = raw.voicePresetId.trim().take(64).ifEmpty { "miyuki_graceful" },
            accentColorHex = color,
            outfitId = raw.outfitId.trim().take(64).ifEmpty { "HonorUniform" },
            heightScale = scale,
            isDefault = raw.isDefault || id.equals(PRIMARY_CHARACTER_ID, ignoreCase = true),
            updatedAtMs = raw.updatedAtMs.coerceAtLeast(0L)
          )
        )
      }
      val finalChars = cleanChars.ifEmpty { createDefaultRosterStore().characters }
      val activeId = input.activeCharacterId.trim().take(64).let { id ->
        if (finalChars.any { it.characterId.equals(id, ignoreCase = true) }) id else finalChars.first().characterId
      }
      val cfg = input.groupConfig
      val cleanIds = cfg.rosterMemberIds.map { it.trim().take(64) }.filter { it.isNotEmpty() }.distinctBy { it.lowercase() }.take(MAX_SQUAD_MEMBERS)
      val safeLag = if (cfg.canonBeatLag.isFinite()) cfg.canonBeatLag.coerceIn(0f, 2.0f) else 0.5f
      val cleanConfig = GroupDanceConfig(
        squadCount = cfg.squadCount.coerceIn(2, MAX_SQUAD_MEMBERS),
        formation = VALID_FORMATIONS.firstOrNull { it.equals(cfg.formation.trim(), ignoreCase = true) } ?: "Duo",
        syncPattern = VALID_SYNC_PATTERNS.firstOrNull { it.equals(cfg.syncPattern.trim(), ignoreCase = true) } ?: "Unison",
        canonBeatLag = safeLag,
        cameraMode = VALID_CAMERA_MODES.firstOrNull { it.equals(cfg.cameraMode.trim(), ignoreCase = true) } ?: "WideFormation",
        stageMode = VALID_STAGE_MODES.firstOrNull { it.equals(cfg.stageMode.trim(), ignoreCase = true) } ?: "CrystalHoloStage",
        groupBanterEnabled = cfg.groupBanterEnabled,
        rosterMemberIds = cleanIds.ifEmpty { finalChars.take(2).map { it.characterId } }
      )
      return CharacterRosterStore(
        version = input.version.coerceAtLeast(1),
        activeCharacterId = activeId,
        characters = finalChars,
        groupConfig = cleanConfig,
        recentGroupTurns = input.recentGroupTurns.filter { it.text.isNotBlank() }.takeLast(MAX_RECENT_GROUP_TURNS)
      )
    }

    fun selectActive(current: CharacterRosterStore, characterId: String): CharacterRosterStore {
      val cur = sanitizeRosterStore(current)
      val match = cur.characters.firstOrNull { it.characterId.equals(characterId.trim(), ignoreCase = true) } ?: return cur
      return sanitizeRosterStore(cur.copy(activeCharacterId = match.characterId))
    }

    fun cloneMixed(
      current: CharacterRosterStore,
      sourceCharacterId: String? = null,
      nowMs: Long = System.currentTimeMillis()
    ): CharacterRosterStore {
      val cur = sanitizeRosterStore(current)
      if (cur.characters.size >= MAX_ROSTER_ANDROID_UI) return cur
      val src = cur.characters.firstOrNull { it.characterId == sourceCharacterId }
        ?: cur.characters.firstOrNull { it.characterId == cur.activeCharacterId }
        ?: cur.characters.first()
      val nextStyle = if (src.renderStyleMode == "SemiRealisticPBR") "AnimeToon" else "SemiRealisticPBR"
      val idx = cur.characters.size
      val clone = src.copy(
        characterId = "clone_${UUID.randomUUID().toString().take(8)}",
        displayName = "${src.displayName.take(24)} #${idx + 1}",
        vrmPath = DataRepository.MOBILE_V2_BUNDLED_MODEL,
        renderStyleMode = nextStyle,
        accentColorHex = CLONE_ACCENTS[(idx - 2).coerceAtLeast(0) % CLONE_ACCENTS.size],
        isDefault = false,
        updatedAtMs = nowMs
      )
      val nextMembers = if (cur.groupConfig.rosterMemberIds.size < MAX_SQUAD_MEMBERS) {
        cur.groupConfig.rosterMemberIds + clone.characterId
      } else {
        cur.groupConfig.rosterMemberIds
      }
      return sanitizeRosterStore(
        cur.copy(
          characters = cur.characters + clone,
          groupConfig = cur.groupConfig.copy(rosterMemberIds = nextMembers)
        )
      )
    }

    fun cycleRenderStyle(
      current: CharacterRosterStore,
      characterId: String,
      nowMs: Long = System.currentTimeMillis()
    ): CharacterRosterStore {
      val cur = sanitizeRosterStore(current)
      val updated = cur.characters.map { entry ->
        if (!entry.characterId.equals(characterId.trim(), ignoreCase = true)) entry
        else {
          val next = when (entry.renderStyleMode) {
            "AnimeToon" -> "SemiRealisticPBR"
            "SemiRealisticPBR" -> "Auto"
            else -> "AnimeToon"
          }
          entry.copy(renderStyleMode = next, updatedAtMs = nowMs)
        }
      }
      return sanitizeRosterStore(cur.copy(characters = updated))
    }

    fun deleteCharacter(current: CharacterRosterStore, characterId: String): CharacterRosterStore {
      val cur = sanitizeRosterStore(current)
      val target = cur.characters.firstOrNull { it.characterId.equals(characterId.trim(), ignoreCase = true) } ?: return cur
      if (target.isDefault || target.characterId.equals(PRIMARY_CHARACTER_ID, ignoreCase = true)) return cur
      return sanitizeRosterStore(
        cur.copy(
          activeCharacterId = if (cur.activeCharacterId == target.characterId) PRIMARY_CHARACTER_ID else cur.activeCharacterId,
          characters = cur.characters.filterNot { it.characterId == target.characterId },
          groupConfig = cur.groupConfig.copy(rosterMemberIds = cur.groupConfig.rosterMemberIds.filterNot { it == target.characterId })
        )
      )
    }

    fun toggleSquadMember(current: CharacterRosterStore, characterId: String): CharacterRosterStore {
      val cur = sanitizeRosterStore(current)
      if (cur.characters.none { it.characterId == characterId }) return cur
      val ids = cur.groupConfig.rosterMemberIds.toMutableList()
      if (characterId in ids) {
        if (ids.size > 1) ids.remove(characterId)
      } else if (ids.size < MAX_SQUAD_MEMBERS) {
        ids.add(characterId)
      }
      return sanitizeRosterStore(cur.copy(groupConfig = cur.groupConfig.copy(rosterMemberIds = ids)))
    }

    fun updateGroupConfig(
      current: CharacterRosterStore,
      transform: (GroupDanceConfig) -> GroupDanceConfig
    ): CharacterRosterStore {
      val cur = sanitizeRosterStore(current)
      return sanitizeRosterStore(cur.copy(groupConfig = transform(cur.groupConfig)))
    }
  }

  fun loadRosterStore(): CharacterRosterStore = synchronized(repoLock) { loadRosterStoreLocked() }

  fun loadRosterStoreLocked(): CharacterRosterStore {
    val encrypted = prefs.getString(KEY_CHARACTER_ROSTER_ENCRYPTED, null)
    if (encrypted != null) {
      val decoded = runCatching {
        sanitizeRosterStore(json.decodeFromString<CharacterRosterStore>(cryptoManager.decrypt(encrypted)))
      }.getOrNull()
      if (decoded != null) return decoded
    }
    return saveRosterStoreLocked(createDefaultRosterStore())
  }

  fun saveRosterStore(store: CharacterRosterStore) = synchronized(repoLock) { saveRosterStoreLocked(store) }

  internal fun encryptRosterStoreOrThrow(store: CharacterRosterStore): Pair<CharacterRosterStore, String> {
    val safe = sanitizeRosterStore(store)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
      ?: throw IllegalStateException("Fail-closed AES-256-GCM encryption failed for CharacterRosterStore")
    return safe to encrypted
  }

  fun saveRosterStoreLocked(store: CharacterRosterStore): CharacterRosterStore {
    val safe = sanitizeRosterStore(store)
    val encrypted = cryptoManager.encryptOrNull(json.encodeToString(safe))
    if (encrypted == null) {
      safeRepoLogW("RosterStore", "Refusing to persist plaintext roster store: encryption unavailable")
      return safe
    }
    prefs.edit { putString(KEY_CHARACTER_ROSTER_ENCRYPTED, encrypted) }
    return safe
  }

  fun selectActiveCharacter(characterId: String): CharacterRosterStore = synchronized(repoLock) {
    saveRosterStoreLocked(selectActive(loadRosterStoreLocked(), characterId))
  }

  fun cloneMixedCharacter(sourceCharacterId: String? = null): CharacterRosterStore = synchronized(repoLock) {
    saveRosterStoreLocked(cloneMixed(loadRosterStoreLocked(), sourceCharacterId))
  }

  fun cycleCharacterRenderStyle(characterId: String): CharacterRosterStore = synchronized(repoLock) {
    saveRosterStoreLocked(cycleRenderStyle(loadRosterStoreLocked(), characterId))
  }

  fun deleteCharacter(characterId: String): CharacterRosterStore = synchronized(repoLock) {
    saveRosterStoreLocked(deleteCharacter(loadRosterStoreLocked(), characterId))
  }

  fun toggleSquadMember(characterId: String): CharacterRosterStore = synchronized(repoLock) {
    saveRosterStoreLocked(toggleSquadMember(loadRosterStoreLocked(), characterId))
  }

  fun updateGroupConfig(transform: (GroupDanceConfig) -> GroupDanceConfig): CharacterRosterStore = synchronized(repoLock) {
    saveRosterStoreLocked(updateGroupConfig(loadRosterStoreLocked(), transform))
  }
}
