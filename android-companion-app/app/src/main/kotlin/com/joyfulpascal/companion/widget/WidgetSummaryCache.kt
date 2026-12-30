package com.joyfulpascal.companion.widget

import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import androidx.core.content.edit
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Lightweight, strictly non-sensitive summary cached for Android Home-Screen AppWidget,
 * Jetpack Glance interactive widget, and WearOS tile summary contract.
 * Contains ZERO chat transcripts, memories, or tokens and NEVER touches DataRepository/KeyStore/SQLite.
 */
data class WidgetCompanionSummary(
  val companionName: String = "Miyuki",
  val mood: String = "happy",
  val stage: String = "Cozy Study Desk",
  val focusMinutes: Int = 0,
  val soundscapePlaying: Boolean = false,
  val focusRemainingSec: Int = 0,
  val focusTimerRunning: Boolean = false,
  val dueCardCount: Int = 0,
  val safeFlashcardFrontPrompt: String = "",
  val lanMeshStatus: String = "Idle",
  val pairedPeerCount: Int = 0,
  val flowShieldActive: Boolean = false,
  val flowShieldMinutes: Int = 0,
  val flowShieldLabel: String = "Disarmed",
  val updatedAtUtcMs: Long = 0L
)

/**
 * WearOS-ready non-sensitive companion tile summary payload (zero WearOS hardware dependency).
 */
@Serializable
data class WearTileSummaryContract(
  val schemaVersion: Int = 1,
  val companionName: String = "Miyuki",
  val mood: String = "happy",
  val focusMinutes: Int = 0,
  val focusRemainingSec: Int = 0,
  val dueCardCount: Int = 0,
  val lanMeshStatus: String = "Idle",
  val updatedAtUtcMs: Long = 0L
)

object WidgetSummaryCache {
  const val PREFS_NAME = "miyuki_widget_summary_prefs"
  const val MAX_SAFE_PROMPT_CHARS = 96

  private const val KEY_COMPANION_NAME = "companion_name"
  private const val KEY_MOOD = "mood"
  private const val KEY_STAGE = "stage"
  private const val KEY_FOCUS_MINUTES = "focus_minutes"
  private const val KEY_SOUNDSCAPE_PLAYING = "soundscape_playing"
  private const val KEY_FOCUS_REMAINING_SEC = "focus_remaining_sec"
  private const val KEY_FOCUS_TIMER_RUNNING = "focus_timer_running"
  private const val KEY_DUE_CARD_COUNT = "due_card_count"
  private const val KEY_SAFE_FLASHCARD_PROMPT = "safe_flashcard_prompt"
  private const val KEY_LAN_MESH_STATUS = "lan_mesh_status"
  private const val KEY_PAIRED_PEER_COUNT = "paired_peer_count"
  private const val KEY_FLOW_SHIELD_ACTIVE = "flow_shield_active"
  private const val KEY_FLOW_SHIELD_MINUTES = "flow_shield_minutes"
  private const val KEY_FLOW_SHIELD_LABEL = "flow_shield_label"
  private const val KEY_UPDATED_AT_MS = "updated_at_utc_ms"

  private val EMAIL_REGEX = Regex("""[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}""")
  private val URL_REGEX = Regex("""(?:[a-z][a-z0-9+.\-]*://\S+|www\.\S+)""", RegexOption.IGNORE_CASE)
  private val SECRET_TOKEN_REGEX = Regex(
    """(?:bearer\s+\S+|(?:sk|pk|ghp|gho|pat|api[_-]?key|key)[-_:=]?[A-Za-z0-9_\-+/=]{8,}|(?<![A-Za-z0-9])[A-Za-z0-9+/=_\-]{32,}(?![A-Za-z0-9]))""",
    RegexOption.IGNORE_CASE
  )
  private val MULTI_WS_REGEX = Regex("""\s+""")
  private val tileJson = Json { encodeDefaults = true }

  private fun sanitizeShortText(raw: String?, fallback: String, maxLen: Int): String {
    val cleaned = raw.orEmpty()
      .filterNot { it.code < 0x20 || it.code == 0x7F }
      .trim()
      .take(maxLen)
    return cleaned.ifEmpty { fallback }
  }

  /**
   * Strips emails, URLs, API/bearer tokens, control characters, and newlines so no PII or
   * secret can ever enter widget SharedPreferences or Glance RemoteViews.
   * Matches Desktop WidgetPromptScrubber.ScrubSafeFlashcardPrompt 1:1.
   */
  fun scrubSafeFlashcardPrompt(rawPrompt: String?): String {
    if (rawPrompt.isNullOrBlank()) return ""
    var s = rawPrompt
      .replace("\r", " ")
      .replace("\n", " ")
      .replace("\t", " ")
      .filterNot { it.code < 0x20 || it.code == 0x7F }
    s = URL_REGEX.replace(s, "")
    s = EMAIL_REGEX.replace(s, "")
    s = SECRET_TOKEN_REGEX.replace(s, "")
    s = MULTI_WS_REGEX.replace(s, " ").trim()
    if (s.length > MAX_SAFE_PROMPT_CHARS) {
      s = s.substring(0, MAX_SAFE_PROMPT_CHARS - 1).trimEnd() + "…"
    }
    return s
  }

  fun toWearTileSummaryJson(summary: WidgetCompanionSummary): String {
    val contract = WearTileSummaryContract(
      schemaVersion = 1,
      companionName = sanitizeShortText(summary.companionName, "Miyuki", 32),
      mood = sanitizeShortText(summary.mood, "happy", 24),
      focusMinutes = summary.focusMinutes.coerceIn(0, 1440),
      focusRemainingSec = summary.focusRemainingSec.coerceIn(0, 24 * 3600),
      dueCardCount = summary.dueCardCount.coerceIn(0, 25000),
      lanMeshStatus = sanitizeShortText(summary.lanMeshStatus, "Idle", 32),
      updatedAtUtcMs = summary.updatedAtUtcMs.coerceAtLeast(0L)
    )
    return tileJson.encodeToString(contract)
  }

  fun saveSummary(context: Context, summary: WidgetCompanionSummary) {
    val prefs = runCatching {
      context.applicationContext.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
    }.getOrNull() ?: return
    val safeName = sanitizeShortText(summary.companionName, "Miyuki", 32)
    val safeMood = sanitizeShortText(summary.mood, "happy", 24)
    val safeStage = sanitizeShortText(summary.stage, "Cozy Study Desk", 36)
    val safeFocus = summary.focusMinutes.coerceIn(0, 1440)
    val safeRem = summary.focusRemainingSec.coerceIn(0, 24 * 3600)
    val safeDue = summary.dueCardCount.coerceIn(0, 25000)
    val safePrompt = scrubSafeFlashcardPrompt(summary.safeFlashcardFrontPrompt)
    val safeMesh = sanitizeShortText(summary.lanMeshStatus, "Idle", 32)
    val safePeers = summary.pairedPeerCount.coerceIn(0, 16)
    val safeShieldMins = summary.flowShieldMinutes.coerceIn(0, 1440)
    val safeShieldLabel = sanitizeFlowShieldLabel(summary.flowShieldLabel)
    prefs.edit {
      putString(KEY_COMPANION_NAME, safeName)
      putString(KEY_MOOD, safeMood)
      putString(KEY_STAGE, safeStage)
      putInt(KEY_FOCUS_MINUTES, safeFocus)
      putBoolean(KEY_SOUNDSCAPE_PLAYING, summary.soundscapePlaying)
      putInt(KEY_FOCUS_REMAINING_SEC, safeRem)
      putBoolean(KEY_FOCUS_TIMER_RUNNING, summary.focusTimerRunning)
      putInt(KEY_DUE_CARD_COUNT, safeDue)
      putString(KEY_SAFE_FLASHCARD_PROMPT, safePrompt)
      putString(KEY_LAN_MESH_STATUS, safeMesh)
      putInt(KEY_PAIRED_PEER_COUNT, safePeers)
      putBoolean(KEY_FLOW_SHIELD_ACTIVE, summary.flowShieldActive)
      putInt(KEY_FLOW_SHIELD_MINUTES, safeShieldMins)
      putString(KEY_FLOW_SHIELD_LABEL, safeShieldLabel)
      putLong(KEY_UPDATED_AT_MS, summary.updatedAtUtcMs.coerceAtLeast(0L))
    }
  }

  private fun sanitizeFlowShieldLabel(raw: String?): String = when (raw?.trim()) {
    "Flow Shield Active", "Calm Tea Recovery", "Monitoring Focus", "Disarmed" -> raw.trim()
    else -> "Disarmed"
  }

  fun loadSummary(context: Context): WidgetCompanionSummary {
    val prefs = runCatching {
      context.applicationContext.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
    }.getOrNull() ?: return WidgetCompanionSummary()
    return WidgetCompanionSummary(
      companionName = sanitizeShortText(prefs.getString(KEY_COMPANION_NAME, null), "Miyuki", 32),
      mood = sanitizeShortText(prefs.getString(KEY_MOOD, null), "happy", 24),
      stage = sanitizeShortText(prefs.getString(KEY_STAGE, null), "Cozy Study Desk", 36),
      focusMinutes = prefs.getInt(KEY_FOCUS_MINUTES, 0).coerceIn(0, 1440),
      soundscapePlaying = prefs.getBoolean(KEY_SOUNDSCAPE_PLAYING, false),
      focusRemainingSec = prefs.getInt(KEY_FOCUS_REMAINING_SEC, 0).coerceIn(0, 24 * 3600),
      focusTimerRunning = prefs.getBoolean(KEY_FOCUS_TIMER_RUNNING, false),
      dueCardCount = prefs.getInt(KEY_DUE_CARD_COUNT, 0).coerceIn(0, 25000),
      safeFlashcardFrontPrompt = scrubSafeFlashcardPrompt(prefs.getString(KEY_SAFE_FLASHCARD_PROMPT, null)),
      lanMeshStatus = sanitizeShortText(prefs.getString(KEY_LAN_MESH_STATUS, null), "Idle", 32),
      pairedPeerCount = prefs.getInt(KEY_PAIRED_PEER_COUNT, 0).coerceIn(0, 16),
      flowShieldActive = prefs.getBoolean(KEY_FLOW_SHIELD_ACTIVE, false),
      flowShieldMinutes = prefs.getInt(KEY_FLOW_SHIELD_MINUTES, 0).coerceIn(0, 1440),
      flowShieldLabel = sanitizeFlowShieldLabel(prefs.getString(KEY_FLOW_SHIELD_LABEL, null)),
      updatedAtUtcMs = prefs.getLong(KEY_UPDATED_AT_MS, 0L).coerceAtLeast(0L)
    )
  }

  fun requestWidgetRefresh(context: Context) {
    runCatching {
      val appCtx = context.applicationContext
      val mgr = AppWidgetManager.getInstance(appCtx) ?: return
      val ids = mgr.getAppWidgetIds(ComponentName(appCtx, MiyukiQuickWidgetProvider::class.java))
      if (ids != null && ids.isNotEmpty()) {
        val updateIntent = Intent(appCtx, MiyukiQuickWidgetProvider::class.java).apply {
          action = AppWidgetManager.ACTION_APPWIDGET_UPDATE
          putExtra(AppWidgetManager.EXTRA_APPWIDGET_IDS, ids)
        }
        appCtx.sendBroadcast(updateIntent)
      }
      MiyukiGlanceWidget.requestRefreshAsync(appCtx)
    }
  }
}
