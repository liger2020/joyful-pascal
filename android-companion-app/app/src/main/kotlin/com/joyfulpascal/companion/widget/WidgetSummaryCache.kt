package com.joyfulpascal.companion.widget

import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import androidx.core.content.edit

/**
 * Lightweight, non-sensitive summary cached for the Android Home-Screen AppWidget.
 * Contains ZERO chat transcripts, memories, or tokens and NEVER touches DataRepository/KeyStore/SQLite.
 */
data class WidgetCompanionSummary(
  val companionName: String = "Miyuki",
  val mood: String = "happy",
  val stage: String = "Cozy Study Desk",
  val focusMinutes: Int = 0,
  val soundscapePlaying: Boolean = false
)

object WidgetSummaryCache {
  const val PREFS_NAME = "miyuki_widget_summary_prefs"
  private const val KEY_COMPANION_NAME = "companion_name"
  private const val KEY_MOOD = "mood"
  private const val KEY_STAGE = "stage"
  private const val KEY_FOCUS_MINUTES = "focus_minutes"
  private const val KEY_SOUNDSCAPE_PLAYING = "soundscape_playing"

  private fun sanitizeShortText(raw: String?, fallback: String, maxLen: Int): String {
    val cleaned = raw.orEmpty()
      .filterNot { it.code < 0x20 || it.code == 0x7F }
      .trim()
      .take(maxLen)
    return cleaned.ifEmpty { fallback }
  }

  fun saveSummary(context: Context, summary: WidgetCompanionSummary) {
    val prefs = runCatching {
      context.applicationContext.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
    }.getOrNull() ?: return
    val safeName = sanitizeShortText(summary.companionName, "Miyuki", 32)
    val safeMood = sanitizeShortText(summary.mood, "happy", 24)
    val safeStage = sanitizeShortText(summary.stage, "Cozy Study Desk", 36)
    val safeFocus = summary.focusMinutes.coerceIn(0, 1440)
    prefs.edit {
      putString(KEY_COMPANION_NAME, safeName)
      putString(KEY_MOOD, safeMood)
      putString(KEY_STAGE, safeStage)
      putInt(KEY_FOCUS_MINUTES, safeFocus)
      putBoolean(KEY_SOUNDSCAPE_PLAYING, summary.soundscapePlaying)
    }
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
      soundscapePlaying = prefs.getBoolean(KEY_SOUNDSCAPE_PLAYING, false)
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
    }
  }
}
