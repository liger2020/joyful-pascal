package com.joyfulpascal.companion.widget

import android.content.Context
import android.content.Intent
import androidx.core.net.toUri
import com.joyfulpascal.companion.MainActivity
import java.security.SecureRandom
import java.util.Locale
import java.util.concurrent.ConcurrentHashMap

/**
 * Shared deep-link action constants, strict single-segment whitelist sanitizer,
 * single-use in-process CSPRNG trampoline launch nonce authenticator (SEC-04),
 * and Intent builder for Miyuki's Jetpack Glance Home-Screen Widget.
 */
object MiyukiWidgetActions {
  const val EXTRA_WIDGET_ACTION = "com.joyfulpascal.companion.EXTRA_WIDGET_ACTION"
  const val EXTRA_WIDGET_AUTH_NONCE = "com.joyfulpascal.companion.EXTRA_WIDGET_AUTH_NONCE"
  const val ACTION_CHAT = "chat"
  const val ACTION_VOICE = "voice"
  const val ACTION_SOUNDSCAPE = "soundscape"
  const val ACTION_PHOTO_DIARY = "photo_diary"
  const val ACTION_POMODORO_TOGGLE = "pomodoro_toggle"
  const val ACTION_STUDY_FLASHCARD = "study_flashcard"
  const val ACTION_LAN_SYNC_NOW = "lan_sync_now"
  const val ACTION_URI_PREFIX = "miyuki-widget://action/"

  private const val NONCE_TTL_MS = 30_000L
  private const val MAX_PENDING_NONCES = 64
  private val secureRandom = SecureRandom()

  private data class PendingNonce(
    val actionToken: String,
    val expiresAtMs: Long
  )

  private val pendingNonces = ConcurrentHashMap<String, PendingNonce>()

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

  /**
   * Mints a single-use 256-bit CSPRNG launch nonce bound strictly to [actionToken] inside the app
   * process. Only called by our non-exported [WidgetActionTrampolineActivity] (and unit tests).
   */
  internal fun issueAuthenticatedLaunchNonce(
    actionToken: String,
    nowMs: Long = System.currentTimeMillis()
  ): String {
    val safeToken = sanitizeWidgetAction(actionToken)
      ?: throw IllegalArgumentException("Invalid widget action token: $actionToken")
    pruneExpiredNonces(nowMs)
    if (pendingNonces.size >= MAX_PENDING_NONCES) {
      pendingNonces.clear()
    }
    val bytes = ByteArray(32)
    secureRandom.nextBytes(bytes)
    val nonce = bytes.joinToString("") { "%02x".format(it) }
    pendingNonces[nonce] = PendingNonce(actionToken = safeToken, expiresAtMs = nowMs + NONCE_TTL_MS)
    return nonce
  }

  /**
   * Verifies and atomically consumes a single-use launch [nonce] bound to [expectedActionToken].
   * Rejects missing, unknown, expired, replayed, or action-mismatched nonces.
   */
  internal fun verifyAndConsumeLaunchNonce(
    nonce: String?,
    expectedActionToken: String,
    nowMs: Long = System.currentTimeMillis()
  ): Boolean {
    val cleanNonce = nonce?.trim().orEmpty()
    if (cleanNonce.length != 64) return false
    val safeToken = sanitizeWidgetAction(expectedActionToken) ?: return false
    pruneExpiredNonces(nowMs)
    val entry = pendingNonces.remove(cleanNonce) ?: return false
    return entry.actionToken == safeToken && nowMs <= entry.expiresAtMs
  }

  private fun pruneExpiredNonces(nowMs: Long) {
    val it = pendingNonces.entries.iterator()
    while (it.hasNext()) {
      if (it.next().value.expiresAtMs < nowMs) {
        it.remove()
      }
    }
  }

  /**
   * Builds a Glance widget action Intent targeting the non-exported [WidgetActionTrampolineActivity]
   * so external apps cannot directly invoke widget actions on exported [MainActivity].
   */
  fun buildActionIntent(context: Context, actionToken: String): Intent {
    val safeToken = sanitizeWidgetAction(actionToken) ?: ACTION_CHAT
    return Intent(context, WidgetActionTrampolineActivity::class.java).apply {
      action = Intent.ACTION_VIEW
      data = "$ACTION_URI_PREFIX$safeToken".toUri()
      putExtra(EXTRA_WIDGET_ACTION, safeToken)
      flags = Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_NO_ANIMATION
    }
  }

  internal fun extractUnauthenticatedWidgetActionFromTrampoline(intent: Intent?): String? {
    if (intent == null) return null
    val fromExtra = intent.getStringExtra(EXTRA_WIDGET_ACTION)
    val fromUri = intent.data?.let { MainActivity.parseValidatedWidgetUri(it.scheme, it.host, it.pathSegments) }
    intent.removeExtra(EXTRA_WIDGET_ACTION)
    if (fromUri != null) {
      intent.data = null
    }
    return sanitizeWidgetAction(fromExtra ?: fromUri)
  }

  internal fun buildAuthenticatedMainActivityIntent(context: Context, actionToken: String): Intent {
    val safeToken = sanitizeWidgetAction(actionToken) ?: ACTION_CHAT
    val nonce = issueAuthenticatedLaunchNonce(safeToken)
    return Intent(context, MainActivity::class.java).apply {
      action = Intent.ACTION_VIEW
      data = "$ACTION_URI_PREFIX$safeToken".toUri()
      putExtra(EXTRA_WIDGET_ACTION, safeToken)
      putExtra(EXTRA_WIDGET_AUTH_NONCE, nonce)
      flags = Intent.FLAG_ACTIVITY_NEW_TASK or
        Intent.FLAG_ACTIVITY_CLEAR_TOP or
        Intent.FLAG_ACTIVITY_SINGLE_TOP
    }
  }
}
