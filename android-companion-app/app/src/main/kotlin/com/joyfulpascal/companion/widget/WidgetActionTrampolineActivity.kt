package com.joyfulpascal.companion.widget

import android.app.Activity
import android.os.Bundle

/**
 * SEC-04: Strictly non-exported (`android:exported="false"`) internal trampoline Activity for
 * Jetpack Glance Home-Screen Widget actions.
 *
 * Because Android prevents external third-party apps from starting non-exported activities while
 * still allowing our own Glance widget's `PendingIntent` (executed under our app UID), this
 * trampoline validates the widget action token, mints a single-use in-process CSPRNG launch nonce
 * bound to that exact token, forwards to [com.joyfulpascal.companion.MainActivity], and finishes.
 */
class WidgetActionTrampolineActivity : Activity() {
  override fun onCreate(savedInstanceState: Bundle?) {
    super.onCreate(savedInstanceState)
    val rawToken = MiyukiWidgetActions.extractUnauthenticatedWidgetActionFromTrampoline(intent)
    if (rawToken != null) {
      val authenticatedForward = MiyukiWidgetActions.buildAuthenticatedMainActivityIntent(this, rawToken)
      runCatching { startActivity(authenticatedForward) }
    }
    finish()
  }
}
