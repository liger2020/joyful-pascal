package com.joyfulpascal.companion.widget

import android.content.Context
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.longPreferencesKey
import androidx.glance.GlanceId
import androidx.glance.GlanceModifier
import androidx.glance.action.ActionParameters
import androidx.glance.appwidget.GlanceAppWidget
import androidx.glance.appwidget.GlanceAppWidgetManager
import androidx.glance.appwidget.GlanceAppWidgetReceiver
import androidx.glance.appwidget.provideContent
import java.util.Locale
import androidx.glance.appwidget.action.ActionCallback
import androidx.glance.appwidget.action.actionRunCallback
import androidx.glance.appwidget.action.actionStartActivity
import androidx.glance.appwidget.cornerRadius
import androidx.glance.appwidget.state.updateAppWidgetState
import androidx.glance.appwidget.updateAll
import androidx.glance.background
import androidx.glance.currentState
import androidx.glance.layout.Alignment
import androidx.glance.layout.Column
import androidx.glance.layout.Row
import androidx.glance.layout.Spacer
import androidx.glance.layout.fillMaxSize
import androidx.glance.layout.fillMaxWidth
import androidx.glance.layout.height
import androidx.glance.layout.padding
import androidx.glance.layout.width
import androidx.glance.state.PreferencesGlanceStateDefinition
import androidx.glance.text.FontWeight
import androidx.glance.text.Text
import androidx.glance.text.TextStyle
import androidx.glance.unit.ColorProvider
import androidx.glance.Button
import androidx.glance.ButtonDefaults
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch

/**
 * Roadmap #12 (U18): Interactive Jetpack Glance Home-Screen Widget.
 * Reads STRICTLY non-sensitive [WidgetSummaryCache] fields (zero transcripts/memories/tokens/SQLite/KeyStore).
 * Supports:
 * 1. 1-Tap Pomodoro Start / Pause toggle
 * 2. Inline FSRS Flashcard Flip preview & 1-Tap Study Coach launch
 * 3. 1-Tap Voice Capture & Encrypted LAN Mesh Sync launch via strict single-segment action whitelist
 */
class MiyukiGlanceWidget : GlanceAppWidget() {

  override val stateDefinition = PreferencesGlanceStateDefinition

  companion object {
    val KEY_CARD_FLIPPED = booleanPreferencesKey("miyuki_glance_card_flipped")
    val KEY_SUMMARY_REVISION = longPreferencesKey("miyuki_glance_summary_rev")
    private val refreshScope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    fun requestRefreshAsync(context: Context) {
      val appCtx = context.applicationContext
      refreshScope.launch {
        runCatching {
          val rev = System.currentTimeMillis()
          val mgr = GlanceAppWidgetManager(appCtx)
          val ids = mgr.getGlanceIds(MiyukiGlanceWidget::class.java)
          for (gid in ids) {
            updateAppWidgetState(appCtx, gid) { prefs ->
              prefs[KEY_SUMMARY_REVISION] = rev
            }
          }
          MiyukiGlanceWidget().updateAll(appCtx)
        }
      }
    }
  }

  override suspend fun provideGlance(context: Context, id: GlanceId) {
    provideContent {
      val prefs = currentState<Preferences>()
      val cardFlipped = prefs[KEY_CARD_FLIPPED] ?: false
      // H9: Read summary inside provideContent keyed on revision so active Glance sessions never display stale state!
      @Suppress("UNUSED_VARIABLE")
      val rev = prefs[KEY_SUMMARY_REVISION] ?: 0L
      val summary = WidgetSummaryCache.loadSummary(context)
      MiyukiGlanceWidgetContent(context = context, summary = summary, cardFlipped = cardFlipped)
    }
  }
}

@Composable
private fun MiyukiGlanceWidgetContent(
  context: Context,
  summary: WidgetCompanionSummary,
  cardFlipped: Boolean
) {
  val bgDark = Color(0xFF10172A)
  val cardSurface = Color(0xFF1B2540)
  val cyan = Color(0xFF7CE8FF)
  val amber = Color(0xFFFFD166)
  val mint = Color(0xFF74F0C8)
  val white = Color(0xFFF3F6FF)
  val muted = Color(0xFFAAB7D6)

  val remMin = summary.focusRemainingSec / 60
  val remSec = summary.focusRemainingSec % 60
  val timerLabel = if (summary.focusRemainingSec > 0) {
    String.format(Locale.US, "%02d:%02d", remMin, remSec)
  } else {
    "${summary.focusMinutes}m"
  }

  Column(
    modifier = GlanceModifier
      .fillMaxSize()
      .background(bgDark)
      .cornerRadius(16.dp)
      .padding(12.dp),
    verticalAlignment = Alignment.Top
  ) {
    // Header row: Companion name + Mood + LAN Mesh badge
    Row(
      modifier = GlanceModifier.fillMaxWidth(),
      verticalAlignment = Alignment.CenterVertically
    ) {
      Text(
        text = "${summary.companionName} • ${summary.mood}",
        style = TextStyle(color = ColorProvider(white), fontSize = 14.sp, fontWeight = FontWeight.Bold),
        modifier = GlanceModifier.defaultWeight()
      )
      Text(
        text = "LAN: ${summary.lanMeshStatus}",
        style = TextStyle(color = ColorProvider(mint), fontSize = 11.sp, fontWeight = FontWeight.Medium)
      )
    }

    Spacer(modifier = GlanceModifier.height(6.dp))

    // Focus Pomodoro + Inline FSRS Card preview panel
    Column(
      modifier = GlanceModifier
        .fillMaxWidth()
        .background(cardSurface)
        .cornerRadius(10.dp)
        .padding(8.dp)
    ) {
      val shieldBadge = if (summary.flowShieldActive) {
        " • Shield ${summary.flowShieldMinutes}m"
      } else {
        ""
      }
      Text(
        text = "Focus: $timerLabel • Due: ${summary.dueCardCount} cards$shieldBadge",
        style = TextStyle(color = ColorProvider(if (summary.flowShieldActive) mint else cyan), fontSize = 11.sp, fontWeight = FontWeight.Bold)
      )
      Spacer(modifier = GlanceModifier.height(3.dp))
      val promptLine = when {
        cardFlipped && summary.dueCardCount > 0 ->
          "Tap Study to rate Again / Hard / Good / Easy in Miyuki Study Coach."
        summary.safeFlashcardFrontPrompt.isNotEmpty() ->
          summary.safeFlashcardFrontPrompt
        else ->
          "Ready for a cozy Pomodoro or quick FSRS flashcard drill."
      }
      Text(
        text = promptLine,
        style = TextStyle(color = ColorProvider(if (cardFlipped) amber else muted), fontSize = 11.sp),
        maxLines = 2
      )
    }

    Spacer(modifier = GlanceModifier.height(8.dp))

    // Interactive Action Bar: Pomodoro Toggle | Flip Card | Voice | Sync Now
    Row(
      modifier = GlanceModifier.fillMaxWidth(),
      verticalAlignment = Alignment.CenterVertically
    ) {
      Button(
        text = if (summary.focusTimerRunning) "Pause" else "Focus",
        onClick = actionRunCallback<GlanceTogglePomodoroAction>(),
        colors = ButtonDefaults.buttonColors(
          backgroundColor = ColorProvider(Color(0xFF1F3B5E)),
          contentColor = ColorProvider(cyan)
        ),
        modifier = GlanceModifier.defaultWeight()
      )
      Spacer(modifier = GlanceModifier.width(4.dp))
      Button(
        text = if (cardFlipped) "Study" else "Flip",
        onClick = if (cardFlipped) {
          actionStartActivity(
            MiyukiQuickWidgetProvider.buildActionIntent(context, MiyukiQuickWidgetProvider.ACTION_STUDY_FLASHCARD)
          )
        } else {
          actionRunCallback<GlanceFlipCardAction>()
        },
        colors = ButtonDefaults.buttonColors(
          backgroundColor = ColorProvider(Color(0xFF3E301B)),
          contentColor = ColorProvider(amber)
        ),
        modifier = GlanceModifier.defaultWeight()
      )
      Spacer(modifier = GlanceModifier.width(4.dp))
      Button(
        text = "Voice",
        onClick = actionStartActivity(
          MiyukiQuickWidgetProvider.buildActionIntent(context, MiyukiQuickWidgetProvider.ACTION_VOICE)
        ),
        colors = ButtonDefaults.buttonColors(
          backgroundColor = ColorProvider(Color(0xFF3D2246)),
          contentColor = ColorProvider(Color(0xFFFFA8D5))
        ),
        modifier = GlanceModifier.defaultWeight()
      )
      Spacer(modifier = GlanceModifier.width(4.dp))
      Button(
        text = "Sync",
        onClick = actionStartActivity(
          MiyukiQuickWidgetProvider.buildActionIntent(context, MiyukiQuickWidgetProvider.ACTION_LAN_SYNC_NOW)
        ),
        colors = ButtonDefaults.buttonColors(
          backgroundColor = ColorProvider(Color(0xFF193C32)),
          contentColor = ColorProvider(mint)
        ),
        modifier = GlanceModifier.defaultWeight()
      )
    }
  }
}

class GlanceTogglePomodoroAction : ActionCallback {
  override suspend fun onAction(context: Context, glanceId: GlanceId, parameters: ActionParameters) {
    val current = WidgetSummaryCache.loadSummary(context)
    val nextRunning = !current.focusTimerRunning
    val nextRem = if (nextRunning && current.focusRemainingSec <= 0) 25 * 60 else current.focusRemainingSec
    WidgetSummaryCache.saveSummary(
      context,
      current.copy(
        focusTimerRunning = nextRunning,
        focusRemainingSec = nextRem,
        updatedAtUtcMs = System.currentTimeMillis()
      )
    )
    updateAppWidgetState(context, glanceId) { prefs ->
      prefs[MiyukiGlanceWidget.KEY_SUMMARY_REVISION] = System.currentTimeMillis()
    }
    MiyukiGlanceWidget().update(context, glanceId)
  }
}

class GlanceFlipCardAction : ActionCallback {
  override suspend fun onAction(context: Context, glanceId: GlanceId, parameters: ActionParameters) {
    updateAppWidgetState(context, glanceId) { prefs ->
      val current = prefs[MiyukiGlanceWidget.KEY_CARD_FLIPPED] ?: false
      prefs[MiyukiGlanceWidget.KEY_CARD_FLIPPED] = !current
    }
    MiyukiGlanceWidget().update(context, glanceId)
  }
}

class MiyukiGlanceWidgetReceiver : GlanceAppWidgetReceiver() {
  override val glanceAppWidget: GlanceAppWidget = MiyukiGlanceWidget()
}
