package com.joyfulpascal.companion.widget

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.Context
import android.content.Intent
import android.widget.RemoteViews
import androidx.core.net.toUri
import com.joyfulpascal.companion.MainActivity
import com.joyfulpascal.companion.R
import java.util.Locale

/**
 * Standard Android Home-Screen Quick Companion AppWidget.
 * Reads ONLY lightweight non-sensitive [WidgetSummaryCache] preferences (never touches DataRepository/KeyStore/SQLite).
 */
class MiyukiQuickWidgetProvider : AppWidgetProvider() {

  companion object {
    const val EXTRA_WIDGET_ACTION = "com.joyfulpascal.companion.EXTRA_WIDGET_ACTION"
    const val ACTION_CHAT = "chat"
    const val ACTION_VOICE = "voice"
    const val ACTION_SOUNDSCAPE = "soundscape"
    const val ACTION_PHOTO_DIARY = "photo_diary"
    const val ACTION_POMODORO_TOGGLE = "pomodoro_toggle"
    const val ACTION_STUDY_FLASHCARD = "study_flashcard"
    const val ACTION_LAN_SYNC_NOW = "lan_sync_now"
    const val ACTION_URI_PREFIX = "miyuki-widget://action/"

    val VALID_WIDGET_ACTIONS = setOf(
      ACTION_CHAT,
      ACTION_VOICE,
      ACTION_SOUNDSCAPE,
      ACTION_PHOTO_DIARY,
      ACTION_POMODORO_TOGGLE,
      ACTION_STUDY_FLASHCARD,
      ACTION_LAN_SYNC_NOW
    )

    private const val REQ_CODE_CHAT = 4101
    private const val REQ_CODE_VOICE = 4102
    private const val REQ_CODE_SOUNDSCAPE = 4103
    private const val REQ_CODE_PHOTO_DIARY = 4104

    fun sanitizeWidgetAction(raw: String?): String? {
      val clean = raw?.trim()?.lowercase(Locale.US) ?: return null
      return if (clean in VALID_WIDGET_ACTIONS) clean else null
    }

    fun buildActionIntent(context: Context, actionToken: String): Intent {
      val safeToken = sanitizeWidgetAction(actionToken) ?: ACTION_CHAT
      return Intent(context, MainActivity::class.java).apply {
        action = Intent.ACTION_VIEW
        data = "$ACTION_URI_PREFIX$safeToken".toUri()
        putExtra(EXTRA_WIDGET_ACTION, safeToken)
        flags = Intent.FLAG_ACTIVITY_NEW_TASK or
          Intent.FLAG_ACTIVITY_CLEAR_TOP or
          Intent.FLAG_ACTIVITY_SINGLE_TOP
      }
    }

    fun buildActionPendingIntent(context: Context, actionToken: String, requestCode: Int): PendingIntent {
      val intent = buildActionIntent(context, actionToken)
      return PendingIntent.getActivity(
        context,
        requestCode,
        intent,
        PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
      )
    }

    fun buildRemoteViews(context: Context): RemoteViews {
      val summary = WidgetSummaryCache.loadSummary(context)
      val views = RemoteViews(context.packageName, R.layout.widget_miyuki_quick)

      val moodDisplay = summary.mood.replaceFirstChar { ch ->
        if (ch.isLowerCase()) ch.titlecase(Locale.US) else ch.toString()
      }
      val loFiLabel = context.getString(
        if (summary.soundscapePlaying) R.string.widget_lofi_on else R.string.widget_lofi_off
      )
      val statsText = context.getString(R.string.widget_stats_format, summary.focusMinutes, loFiLabel)

      views.setTextViewText(R.id.tv_widget_title, summary.companionName)
      views.setTextViewText(R.id.tv_widget_subtitle, context.getString(R.string.widget_subtitle_format, moodDisplay, summary.stage))
      views.setTextViewText(R.id.tv_widget_stats, statsText)

      views.setOnClickPendingIntent(
        R.id.btn_widget_chat,
        buildActionPendingIntent(context, ACTION_CHAT, REQ_CODE_CHAT)
      )
      views.setOnClickPendingIntent(
        R.id.btn_widget_voice,
        buildActionPendingIntent(context, ACTION_VOICE, REQ_CODE_VOICE)
      )
      views.setOnClickPendingIntent(
        R.id.btn_widget_soundscape,
        buildActionPendingIntent(context, ACTION_SOUNDSCAPE, REQ_CODE_SOUNDSCAPE)
      )
      views.setOnClickPendingIntent(
        R.id.btn_widget_photo_diary,
        buildActionPendingIntent(context, ACTION_PHOTO_DIARY, REQ_CODE_PHOTO_DIARY)
      )
      return views
    }
  }

  override fun onUpdate(
    context: Context,
    appWidgetManager: AppWidgetManager,
    appWidgetIds: IntArray
  ) {
    val views = buildRemoteViews(context)
    for (widgetId in appWidgetIds) {
      appWidgetManager.updateAppWidget(widgetId, views)
    }
  }
}
