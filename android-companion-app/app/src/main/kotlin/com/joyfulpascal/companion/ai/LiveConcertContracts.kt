package com.joyfulpascal.companion.ai

import java.util.Locale
import kotlin.math.floor
import kotlinx.serialization.Serializable

/**
 * Feature #15 (C3) — Autonomous Live Concert Broadcast & Room-Sync Stage.
 * 1:1 Kotlin mirror of `packages-shared/com.joyfulpascal.miyuki.core/Runtime/LiveConcertContracts.cs`
 * verified against `tests/golden/c3_live_concert_vectors.json`.
 */
enum class LiveConcertPhase {
  Idle,
  Countdown,
  Performing,
  Paused,
  Encore,
  Finale,
  Yielded
}

enum class ConcertRemoteCommandVerb {
  StatusPoll,
  Play,
  Pause,
  Stop,
  NextTrack,
  Encore,
  SetFormation,
  SetSyncPattern,
  CameraCut,
  HypePulse
}

data class LiveConcertSetlistEntry(
  val entryId: String,
  val title: String,
  val routineId: String,
  val trackId: String,
  val singingSongId: String,
  val bpm: Float,
  val durationSeconds: Float,
  val defaultFormation: String,
  val defaultSyncPattern: String,
  val mvPresetId: String,
  val spotR: Float,
  val spotG: Float,
  val spotB: Float,
  val baseKelvin: Int,
  val isEncore: Boolean = false
)

object LiveConcertCatalog {
  val MAIN_SETLIST: List<LiveConcertSetlistEntry> = listOf(
    LiveConcertSetlistEntry(
      entryId = "crystal_idol_opener",
      title = "Crystal Idol Opener",
      routineId = "Dance_Crystal_Idol_Step",
      trackId = "idol_crystal_groove",
      singingSongId = "crystal_idol_chorus",
      bpm = 120f,
      durationSeconds = 36f,
      defaultFormation = "VShape",
      defaultSyncPattern = "Unison",
      mvPresetId = "KpopChoreo",
      spotR = 0.38f, spotG = 0.78f, spotB = 1.00f,
      baseKelvin = 4200,
      isEncore = false
    ),
    LiveConcertSetlistEntry(
      entryId = "cozy_pop_groove",
      title = "Cozy Pop Groove",
      routineId = "Dance_Cozy_Pop_Groove",
      trackId = "dance_cozy_pop_groove",
      singingSongId = "crystal_idol_chorus",
      bpm = 120f,
      durationSeconds = 32f,
      defaultFormation = "Triangle",
      defaultSyncPattern = "CanonWave",
      mvPresetId = "HighEnergyCut",
      spotR = 1.00f, spotG = 0.56f, spotB = 0.78f,
      baseKelvin = 3600,
      isEncore = false
    ),
    LiveConcertSetlistEntry(
      entryId = "mellow_moonlight_sway",
      title = "Mellow Moonlight Sway",
      routineId = "Dance_Mellow_Sway",
      trackId = "dance_mellow_sway",
      singingSongId = "moonlit_lullaby",
      bpm = 120f,
      durationSeconds = 32f,
      defaultFormation = "Diamond",
      defaultSyncPattern = "Mirror",
      mvPresetId = "BalconyBallad",
      spotR = 0.58f, spotG = 0.68f, spotB = 1.00f,
      baseKelvin = 2900,
      isEncore = false
    )
  )

  val ENCORE_ENTRY = LiveConcertSetlistEntry(
    entryId = "crystal_encore_finale",
    title = "Crystal Idol Encore (Squad Harmony)",
    routineId = "Dance_Crystal_Idol_Step",
    trackId = "idol_crystal_groove",
    singingSongId = "crystal_idol_chorus",
    bpm = 120f,
    durationSeconds = 28f,
    defaultFormation = "Line5",
    defaultSyncPattern = "CanonWave",
    mvPresetId = "HighEnergyCut",
    spotR = 1.00f, spotG = 0.78f, spotB = 0.34f,
    baseKelvin = 4500,
    isEncore = true
  )

  fun getSetlistEntry(index: Int, isEncore: Boolean = false): LiveConcertSetlistEntry {
    if (isEncore || MAIN_SETLIST.isEmpty()) return ENCORE_ENTRY
    val wrapped = ((index % MAIN_SETLIST.size) + MAIN_SETLIST.size) % MAIN_SETLIST.size
    return MAIN_SETLIST[wrapped]
  }

  fun findMainSetlistIndex(entryId: String?): Int {
    if (entryId.isNullOrBlank()) return -1
    val clean = entryId.trim()
    return MAIN_SETLIST.indexOfFirst { it.entryId.equals(clean, ignoreCase = true) }
  }
}

data class LiveConcertDmxFrame(
  val allowGlobalStageWrite: Boolean,
  val isBassDrop: Boolean,
  val red255: Int,
  val green255: Int,
  val blue255: Int,
  val kelvin: Int,
  val brightness01: Float,
  val stageBurstIntensity01: Float,
  val rimPulseBoost01: Float
)

data class ConcertRemoteCommand(
  val verb: ConcertRemoteCommandVerb,
  val arg: String = ""
)

data class ConcertRemoteValidationResult(
  val valid: Boolean,
  val command: ConcertRemoteCommand? = null,
  val error: String = ""
)

@Serializable
data class ConcertRemoteAckSnapshot(
  val accepted: Boolean = true,
  val error: String = "",
  val phase: String = "Idle",
  val setlistIndex: Int = 0,
  val trackTitle: String = "Crystal Idol Opener",
  val bpm: Float = 120f,
  val activeFormation: String = "VShape",
  val activeSyncPattern: String = "Unison",
  val activeDancerCount: Int = 3,
  val maxDancersForVram: Int = 5,
  val vramTierLabel: String = "12GB: 5D",
  val vocalsEnabled: Boolean = true,
  val spoutActive: Boolean = false,
  val stemsActive: Boolean = false,
  val dmxEnabled: Boolean = false,
  val hypeMeter01: Float = 0f,
  val serverUtcMs: Long = 0L
)

object LiveConcertSolver {
  const val MIN_DMX_PULSE_INTERVAL_SEC = 0.10
  const val MAX_REMOTE_COMMAND_JSON_BYTES = 4 * 1024
  const val MAX_REMOTE_COMMANDS_PER_SECOND = 5
  const val MIN_KELVIN = 2200
  const val MAX_KELVIN = 5000
  const val MIN_DMX_BRIGHTNESS = 0.15f
  const val MAX_DMX_BRIGHTNESS = 1.00f

  private val VALID_FORMATIONS = listOf("Duo", "Triangle", "VShape", "Diamond", "Line5")
  private val VALID_SYNC_PATTERNS = listOf("Unison", "Mirror", "CanonWave")

  fun resolveMaxDancersForVramProfile(vramProfileName: String?, longevityTierName: String? = null): Int {
    if (!longevityTierName.isNullOrBlank()) {
      val lon = longevityTierName.trim().lowercase(Locale.US).replace("_", "").replace("-", "").replace(" ", "")
      if (lon.contains("survival") || lon.contains("coldhibernat")) return 2
    }
    if (vramProfileName.isNullOrBlank()) return 3
    val norm = vramProfileName.trim().lowercase(Locale.US).replace("_", "").replace("-", "").replace(" ", "")
    return when {
      norm.contains("12gb") || norm.contains("desktop12") -> 5
      norm.contains("6gb") || norm.contains("longevity6") || norm.contains("survival") -> 2
      norm.contains("8gb") || norm.contains("laptop8") -> 3
      else -> 3
    }
  }

  fun formatVramCapBadge(maxDancers: Int): String = when {
    maxDancers >= 5 -> "12GB: 5D"
    maxDancers >= 3 -> "8GB: 3D"
    else -> "6GB: 2D"
  }

  fun clampFormationAndSquadCount(
    requestedFormation: String?,
    requestedSquadCount: Int,
    maxDancersForVram: Int
  ): Pair<String, Int> {
    val cap = maxDancersForVram.coerceIn(2, 5)
    val canonical = normalizeFormation(requestedFormation)
    var desired = requestedSquadCount.coerceIn(2, 5)
    if (canonical == "Duo") desired = 2
    else if (canonical == "Line5" || canonical == "Diamond") desired = maxOf(desired, 5)
    else if (canonical == "VShape" || canonical == "Triangle") desired = maxOf(desired, 3)

    val clampedCount = desired.coerceIn(2, cap)
    val clampedForm = when {
      clampedCount <= 2 -> "Duo"
      clampedCount == 3 -> if (canonical == "Line5" || canonical == "Diamond") "Triangle" else canonical
      else -> canonical
    }
    return Pair(clampedForm, clampedCount)
  }

  fun normalizeFormation(raw: String?): String {
    if (raw.isNullOrBlank()) return "VShape"
    val clean = raw.trim().replace("-", "").replace("_", "").replace(" ", "")
    return VALID_FORMATIONS.firstOrNull { it.equals(clean, ignoreCase = true) } ?: "VShape"
  }

  fun parseStrictFormationOrNull(raw: String?): String? {
    if (raw.isNullOrBlank()) return null
    val clean = raw.trim()
    return VALID_FORMATIONS.firstOrNull { it.equals(clean, ignoreCase = true) }
  }

  fun normalizeSyncPattern(raw: String?): String {
    if (raw.isNullOrBlank()) return "Unison"
    val clean = raw.trim().replace("-", "").replace("_", "").replace(" ", "")
    return VALID_SYNC_PATTERNS.firstOrNull { it.equals(clean, ignoreCase = true) } ?: "Unison"
  }

  fun parseStrictSyncPatternOrNull(raw: String?): String? {
    if (raw.isNullOrBlank()) return null
    val clean = raw.trim()
    return VALID_SYNC_PATTERNS.firstOrNull { it.equals(clean, ignoreCase = true) }
  }

  fun canSendDmxPulse(nowEpochSec: Double, lastSentEpochSec: Double): Boolean {
    if (!nowEpochSec.isFinite() || nowEpochSec < 0.0) return false
    if (lastSentEpochSec == Double.NEGATIVE_INFINITY || lastSentEpochSec < 0.0) return true
    if (!lastSentEpochSec.isFinite()) return false
    return (nowEpochSec - lastSentEpochSec) >= (MIN_DMX_PULSE_INTERVAL_SEC - 1e-6)
  }

  fun computeBeatDmxFrame(
    entry: LiveConcertSetlistEntry?,
    beatFloat: Float,
    beatPulse01: Float,
    hypeBoost01: Float,
    isEncore: Boolean,
    canWriteGlobals: Boolean,
    isStudioBaselineLocked: Boolean,
    externalLightingOverrideActive: Boolean
  ): LiveConcertDmxFrame {
    val safeEntry = entry ?: LiveConcertCatalog.MAIN_SETLIST.first()
    val safeBeat = if (beatFloat.isFinite()) beatFloat.coerceAtLeast(0f) else 0f
    val safePulse = if (beatPulse01.isFinite()) beatPulse01.coerceIn(0f, 1f) else 0f
    val safeHype = if (hypeBoost01.isFinite()) hypeBoost01.coerceIn(0f, 1f) else 0f

    val allowGlobalWrite = canWriteGlobals && !isStudioBaselineLocked && !externalLightingOverrideActive
    val beatIdx = floor(safeBeat).toInt()
    val beatFrac = safeBeat - beatIdx
    val isDownbeat4 = (beatIdx % 4) == 0 && beatFrac < 0.25f
    val isBassDrop = (isDownbeat4 && safePulse >= 0.65f) || safeHype >= 0.55f

    val energy = (0.45f + 0.40f * safePulse + 0.25f * safeHype + if (isEncore) 0.12f else 0f).coerceIn(0f, 1f)
    val r = (safeEntry.spotR * (0.72f + 0.28f * energy) + if (isBassDrop) 0.12f else 0f).coerceIn(0f, 1f)
    val g = (safeEntry.spotG * (0.72f + 0.28f * energy) + if (isEncore) 0.08f else 0f).coerceIn(0f, 1f)
    val b = (safeEntry.spotB * (0.72f + 0.28f * energy) + if (isBassDrop) 0.10f else 0f).coerceIn(0f, 1f)

    val kelvinOffset = floor(((energy - 0.5f) * 600f + if (isEncore) 200f else 0f) + 0.5f).toInt()
    val kelvin = (safeEntry.baseKelvin + kelvinOffset).coerceIn(MIN_KELVIN, MAX_KELVIN)
    val brightness = (0.32f + 0.52f * energy + if (isBassDrop) 0.16f else 0f).coerceIn(MIN_DMX_BRIGHTNESS, MAX_DMX_BRIGHTNESS)
    val burst = if (isBassDrop) (0.65f + 0.35f * safeHype).coerceIn(0f, 1f) else (safePulse * 0.45f).coerceIn(0f, 1f)
    val rimBoost = if (allowGlobalWrite) (0.12f + 0.18f * energy + if (isBassDrop) 0.05f else 0f).coerceIn(0f, 0.35f) else 0f

    return LiveConcertDmxFrame(
      allowGlobalStageWrite = allowGlobalWrite,
      isBassDrop = isBassDrop,
      red255 = floor(r * 255f + 0.5f).toInt().coerceIn(0, 255),
      green255 = floor(g * 255f + 0.5f).toInt().coerceIn(0, 255),
      blue255 = floor(b * 255f + 0.5f).toInt().coerceIn(0, 255),
      kelvin = kelvin,
      brightness01 = brightness,
      stageBurstIntensity01 = burst,
      rimPulseBoost01 = rimBoost
    )
  }

  fun tryValidateRemoteCommand(
    rawVerb: String?,
    rawArg: String?,
    payloadUtf8Bytes: Int
  ): ConcertRemoteValidationResult {
    if (payloadUtf8Bytes < 0 || payloadUtf8Bytes > MAX_REMOTE_COMMAND_JSON_BYTES) {
      return ConcertRemoteValidationResult(false, null, "Concert remote payload exceeds $MAX_REMOTE_COMMAND_JSON_BYTES byte cap.")
    }
    if (rawVerb.isNullOrBlank() || !isSafeAsciiToken(rawVerb, 32)) {
      return ConcertRemoteValidationResult(false, null, "Invalid or malformed concert remote command verb.")
    }
    val cleanArg = rawArg?.trim().orEmpty()
    if (cleanArg.isNotEmpty() && !isSafeAsciiToken(cleanArg, 48)) {
      return ConcertRemoteValidationResult(false, null, "Invalid characters in concert remote command argument.")
    }
    val verb = parseCommandVerbOrNull(rawVerb.trim())
      ?: return ConcertRemoteValidationResult(false, null, "Disallowed concert remote verb '${rawVerb.trim()}'.")

    return when (verb) {
      ConcertRemoteCommandVerb.SetFormation -> {
        val canon = parseStrictFormationOrNull(cleanArg)
          ?: return ConcertRemoteValidationResult(false, null, "Unknown formation '$cleanArg'.")
        ConcertRemoteValidationResult(true, ConcertRemoteCommand(verb, canon))
      }
      ConcertRemoteCommandVerb.SetSyncPattern -> {
        val canon = parseStrictSyncPatternOrNull(cleanArg)
          ?: return ConcertRemoteValidationResult(false, null, "Unknown sync pattern '$cleanArg'.")
        ConcertRemoteValidationResult(true, ConcertRemoteCommand(verb, canon))
      }
      ConcertRemoteCommandVerb.Play,
      ConcertRemoteCommandVerb.NextTrack -> {
        if (cleanArg.isNotEmpty()) {
          val validIdx = cleanArg.all { it.isDigit() } &&
            cleanArg.toIntOrNull()?.let { it in LiveConcertCatalog.MAIN_SETLIST.indices } == true
          val validId = LiveConcertCatalog.findMainSetlistIndex(cleanArg) >= 0
          if (!validIdx && !validId) {
            return ConcertRemoteValidationResult(false, null, "Unknown setlist target '$cleanArg'.")
          }
        }
        ConcertRemoteValidationResult(true, ConcertRemoteCommand(verb, cleanArg))
      }
      else -> {
        if (cleanArg.length > 32) {
          return ConcertRemoteValidationResult(false, null, "Unexpected oversized command argument.")
        }
        ConcertRemoteValidationResult(true, ConcertRemoteCommand(verb, cleanArg))
      }
    }
  }

  fun parseCommandVerbOrNull(raw: String?): ConcertRemoteCommandVerb? = when (raw?.trim()?.lowercase(Locale.US).orEmpty()) {
    "statuspoll", "status" -> ConcertRemoteCommandVerb.StatusPoll
    "play", "start" -> ConcertRemoteCommandVerb.Play
    "pause" -> ConcertRemoteCommandVerb.Pause
    "stop" -> ConcertRemoteCommandVerb.Stop
    "nexttrack", "next" -> ConcertRemoteCommandVerb.NextTrack
    "encore" -> ConcertRemoteCommandVerb.Encore
    "setformation" -> ConcertRemoteCommandVerb.SetFormation
    "setsyncpattern" -> ConcertRemoteCommandVerb.SetSyncPattern
    "cameracut" -> ConcertRemoteCommandVerb.CameraCut
    "hypepulse" -> ConcertRemoteCommandVerb.HypePulse
    else -> null
  }

  fun isSafeAsciiToken(value: String?, maxLen: Int): Boolean {
    if (value == null || value.length > maxLen) return false
    if (value.contains("..")) return false
    for (c in value) {
      val ok = c in 'A'..'Z' || c in 'a'..'z' || c in '0'..'9' || c == '_' || c == '-'
      if (!ok) return false
    }
    return true
  }
}
