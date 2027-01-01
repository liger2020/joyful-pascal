package com.joyfulpascal.companion.widget

import android.content.Context
import android.content.Intent
import androidx.core.net.toUri
import com.joyfulpascal.companion.MainActivity
import java.util.Locale

/**
 * Shared deep-link action constants, strict single-segment whitelist sanitizer,
 * and Intent builder for Miyuki's Jetpack Glance Home-Screen Widget.
 */
object MiyukiWidgetActions {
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
}
