package com.joyfulpascal.companion.ai

import java.text.Normalizer
import java.util.Locale
import kotlin.math.roundToInt
import kotlinx.serialization.Serializable

/**
 * Feature #14 (C2) — Deep-Work Flow Guardian ("Flow Shield", Live Score & Ambient Hearth).
 * 1:1 Kotlin mirror of Shared Core `DeepWorkFlowGuardianContracts.cs` &
 * `tests/golden/c2_flow_guardian_vectors.json`.
 *
 * Strictly disarmed on boot; fail-closed app allowlist layered after sensitive-window blocklist;
 * strictly PII-free widget & LAN sync snapshots.
 */
enum class FlowGuardianState(val wire: String) {
  Disarmed("disarmed"),
  Monitoring("monitoring"),
  FlowShielded("flow_shielded"),
  CalmRecovery("calm_recovery");

  companion object {
    fun parse(raw: String?): FlowGuardianState = when (raw?.trim()?.lowercase(Locale.US)) {
      "monitoring" -> Monitoring
      "flow_shielded" -> FlowShielded
      "calm_recovery" -> CalmRecovery
      else -> Disarmed
    }
  }
}

enum class FlowManualOverride {
  None,
  ForceShield,
  ForceCalmRecovery;

  companion object {
    fun parse(raw: String?): FlowManualOverride = when (raw?.trim()?.lowercase(Locale.US)) {
      "forceshield", "force_shield" -> ForceShield
      "forcecalmrecovery", "force_calm_recovery" -> ForceCalmRecovery
      else -> None
    }
  }
}

enum class FlowAppCategory {
  BlockedSensitive,
  Unallowlisted,
  Ide,
  Engine,
  Docs,
  Terminal,
  CustomAllowlisted
}

data class FlowAppFilterResult(
  val isAllowed: Boolean,
  val isBlockedSensitive: Boolean,
  val category: FlowAppCategory,
  val normalizedProcess: String,
  val reason: String
)

/**
 * Persisted preferences ONLY. Armed flag is NEVER persisted so C2 always boots disarmed.
 */
@Serializable
data class FlowGuardianPreferences(
  val schemaVersion: Int = 1,
  val allowedProcesses: List<String> = DEFAULT_ALLOWLIST,
  val useGitBuildLogsConsent: Boolean = false,
  val useCalendarConsent: Boolean = false,
  val useGentleSenseFatigue: Boolean = true,
  val autoSipTeaOnRecovery: Boolean = true,
  val autoSoftenSoundscape: Boolean = true,
  val ambientHearthEnabled: Boolean = false,
  val ambientHearthHost: String = "",
  val ambientHearthPort: Int = 443,
  val ambientHearthPinnedCertSha256: String = "",
  val updatedAtUtcMs: Long = 0L
) {
  companion object {
    const val MAX_ALLOWED_PROCESSES = 32
    val DEFAULT_ALLOWLIST = listOf(
      "code.exe",
      "devenv.exe",
      "idea64.exe",
      "unity.exe",
      "obsidian.exe",
      "rider64.exe",
      "windowsterminal.exe"
    )
  }

  fun sanitized(): FlowGuardianPreferences {
    val cleaned = ArrayList<String>(minOf(allowedProcesses.size, MAX_ALLOWED_PROCESSES))
    val seen = HashSet<String>()
    for (raw in allowedProcesses) {
      if (cleaned.size >= MAX_ALLOWED_PROCESSES) break
      if (FlowAppAllowlistFilter.matchesSensitiveToken(raw)) continue
      val norm = FlowAppAllowlistFilter.normalizeProcessName(raw)
      if (norm.isEmpty() || FlowAppAllowlistFilter.matchesSensitiveToken(norm)) continue
      if (seen.add(norm)) cleaned.add(norm)
    }
    val safeHost = ambientHearthHost.trim().take(64)
    val safePort = if (ambientHearthPort <= 0) 443 else ambientHearthPort.coerceIn(1, 65535)
    val safePin = normalizeSha256Hex(ambientHearthPinnedCertSha256)
    return copy(
      schemaVersion = 1,
      allowedProcesses = cleaned,
      ambientHearthHost = safeHost,
      ambientHearthPort = safePort,
      ambientHearthPinnedCertSha256 = safePin,
      updatedAtUtcMs = updatedAtUtcMs.coerceAtLeast(0L)
    )
  }

  private fun normalizeSha256Hex(raw: String): String {
    val s = raw.trim().replace(":", "").lowercase(Locale.US)
    if (s.length != 64) return ""
    return if (s.all { (it in '0'..'9') || (it in 'a'..'f') }) s else ""
  }
}

object FlowAppAllowlistFilter {
  val SENSITIVE_TOKENS = listOf(
    "1password", "bitwarden", "keepass", "dashlane", "proton pass", "lastpass", "nordpass",
    "credential", "keychain", "incognito", "inprivate", "private browsing", "private window",
    "tor browser", "password", "sign in", "login", "2fa", "otp", "bank", "checkout",
    "metamask", "ledger", "signal", "authenticator", "windows security"
  )

  fun normalizeProcessName(rawProcess: String?): String {
    if (rawProcess.isNullOrBlank()) return ""
    val normalizedPath = rawProcess.trim().replace('\\', '/')
    val base = normalizedPath.substringAfterLast('/').trim().lowercase(Locale.US)
    if (base.isEmpty() || base.length > 48) return ""
    val ok = base.all { (it in 'a'..'z') || (it in '0'..'9') || it == '.' || it == '_' || it == '-' }
    return if (ok) base else ""
  }

  fun normalizeSensitiveScanText(rawText: String?): String {
    if (rawText.isNullOrBlank()) return ""
    val kc = Normalizer.normalize(rawText, Normalizer.Form.NFKC)
    val sb = StringBuilder(kc.length)
    var prevSpace = false
    for (c in kc) {
      val type = Character.getType(c)
      if (type == Character.FORMAT.toInt() || type == Character.CONTROL.toInt()) continue
      if (Character.isWhitespace(c) || c == '\u00A0') {
        if (!prevSpace && sb.isNotEmpty()) {
          sb.append(' ')
          prevSpace = true
        }
        continue
      }
      sb.append(c)
      prevSpace = false
    }
    return sb.toString()
  }

  fun matchesSensitiveToken(rawText: String?): Boolean {
    val norm = normalizeSensitiveScanText(rawText)
    if (norm.isEmpty()) return false
    return SENSITIVE_TOKENS.any { norm.contains(it, ignoreCase = true) }
  }

  fun evaluate(
    windowTitle: String?,
    processName: String?,
    isProtectedOrElevatedProcess: Boolean,
    allowedProcesses: List<String>
  ): FlowAppFilterResult {
    if (isProtectedOrElevatedProcess) {
      return FlowAppFilterResult(
        isAllowed = false,
        isBlockedSensitive = true,
        category = FlowAppCategory.BlockedSensitive,
        normalizedProcess = "",
        reason = "Blocked elevated or protected process."
      )
    }
    if (matchesSensitiveToken(windowTitle) || matchesSensitiveToken(processName)) {
      return FlowAppFilterResult(
        isAllowed = false,
        isBlockedSensitive = true,
        category = FlowAppCategory.BlockedSensitive,
        normalizedProcess = "",
        reason = "Blocked sensitive window or process."
      )
    }
    val norm = normalizeProcessName(processName)
    if (norm.isEmpty() || allowedProcesses.isEmpty()) {
      return FlowAppFilterResult(
        isAllowed = false,
        isBlockedSensitive = false,
        category = FlowAppCategory.Unallowlisted,
        normalizedProcess = "",
        reason = "Process is not on the Flow Guardian allowlist."
      )
    }
    val matched = allowedProcesses.any { normalizeProcessName(it).equals(norm, ignoreCase = true) }
    if (!matched) {
      return FlowAppFilterResult(
        isAllowed = false,
        isBlockedSensitive = false,
        category = FlowAppCategory.Unallowlisted,
        normalizedProcess = "",
        reason = "Process is not on the Flow Guardian allowlist."
      )
    }
    val category = when (norm) {
      "code.exe", "devenv.exe", "idea64.exe", "rider64.exe", "pycharm64.exe", "studio64.exe", "cursor.exe" -> FlowAppCategory.Ide
      "unity.exe", "blender.exe", "unrealeditor.exe" -> FlowAppCategory.Engine
      "obsidian.exe", "notion.exe", "winword.exe" -> FlowAppCategory.Docs
      "windowsterminal.exe", "powershell.exe", "pwsh.exe", "cmd.exe" -> FlowAppCategory.Terminal
      else -> FlowAppCategory.CustomAllowlisted
    }
    return FlowAppFilterResult(
      isAllowed = true,
      isBlockedSensitive = false,
      category = category,
      normalizedProcess = norm,
      reason = "Allowlisted workspace process."
    )
  }
}

data class FlowGuardianSignalInput(
  val isArmed: Boolean = false,
  val manualOverride: FlowManualOverride = FlowManualOverride.None,
  val windowSwitchesPerMinute: Float = 0f,
  val buildErrorCount: Int = 0,
  val buildWarningCount: Int = 0,
  val upcomingCalendarBlocksNext2h: Int = 0,
  val gentleSenseFatigue01: Float = -1f,
  val pomodoroFocusMinutes: Float = 0f,
  val isAsmrActive: Boolean = false,
  val isFullscreenDndActive: Boolean = false,
  val isDanceOrSpeechActive: Boolean = false,
  val isPerformanceStageActive: Boolean = false,
  val isColdHibernated: Boolean = false
)

data class FlowGuardianHysteresisState(
  val activeState: FlowGuardianState = FlowGuardianState.Disarmed,
  val pendingState: FlowGuardianState = FlowGuardianState.Disarmed,
  val pendingDwellSec: Float = 0f,
  val stateEnteredEpochSec: Double = 0.0
)

data class FlowGuardianEvaluation(
  val state: FlowGuardianState = FlowGuardianState.Disarmed,
  val overloadScore01: Float = 0f,
  val churnFactor01: Float = 0f,
  val buildFactor01: Float = 0f,
  val calendarFactor01: Float = 0f,
  val fatigueFactor01: Float = 0f,
  val sprintFactor01: Float = 0f,
  val drumStrip01: Float = 0f,
  val padWarmth01: Float = 0f,
  val warmthTintR: Float = 1f,
  val warmthTintG: Float = 1f,
  val warmthTintB: Float = 1f,
  val ambientHearthKelvin: Int = 4200,
  val ambientHearthBrightness01: Float = 0.85f,
  val recommendSippingTea: Boolean = false,
  val reasonSummary: String = "Flow Guardian disarmed (explicit arm required each session)."
)

/**
 * Strictly PII-free snapshot shared with Glance Widget and U18 v3 LAN Mesh.
 */
@Serializable
data class FlowShieldWidgetSnapshot(
  val schemaVersion: Int = 1,
  val isShieldActive: Boolean = false,
  val stateWire: String = "disarmed",
  val protectedStreakMinutes: Int = 0,
  val shieldReasonLabel: String = "Disarmed",
  val updatedAtUtcMs: Long = 0L
) {
  fun sanitized(): FlowShieldWidgetSnapshot {
    val parsed = FlowGuardianState.parse(stateWire)
    return copy(
      schemaVersion = 1,
      isShieldActive = parsed == FlowGuardianState.FlowShielded || parsed == FlowGuardianState.CalmRecovery,
      stateWire = parsed.wire,
      protectedStreakMinutes = protectedStreakMinutes.coerceIn(0, 1440),
      shieldReasonLabel = FlowGuardianSolver.toSafeWidgetReasonLabel(parsed),
      updatedAtUtcMs = updatedAtUtcMs.coerceAtLeast(0L)
    )
  }
}

object FlowGuardianSolver {
  const val SHIELD_ENTER_THRESHOLD = 0.56f
  const val CALM_RECOVERY_ENTER_THRESHOLD = 0.78f
  const val RELEASE_EXIT_THRESHOLD = 0.36f
  const val ENTER_SHIELD_DWELL_SECONDS = 15.0f
  const val ENTER_RECOVERY_DWELL_SECONDS = 20.0f
  const val RELEASE_DWELL_SECONDS = 45.0f
  const val MAX_WARMTH_TINT_DEVIATION = 0.18f
  const val MIN_AMBIENT_HEARTH_INTERVAL_SECONDS = 0.10

  fun toSafeWidgetReasonLabel(state: FlowGuardianState): String = when (state) {
    FlowGuardianState.CalmRecovery -> "Calm Tea Recovery"
    FlowGuardianState.FlowShielded -> "Flow Shield Active"
    FlowGuardianState.Monitoring -> "Monitoring Focus"
    FlowGuardianState.Disarmed -> "Disarmed"
  }

  fun buildSafeWidgetSnapshot(
    state: FlowGuardianState,
    protectedStreakMinutes: Int,
    updatedAtUtcMs: Long
  ): FlowShieldWidgetSnapshot = FlowShieldWidgetSnapshot(
    schemaVersion = 1,
    isShieldActive = state == FlowGuardianState.FlowShielded || state == FlowGuardianState.CalmRecovery,
    stateWire = state.wire,
    protectedStreakMinutes = protectedStreakMinutes.coerceIn(0, 1440),
    shieldReasonLabel = toSafeWidgetReasonLabel(state),
    updatedAtUtcMs = updatedAtUtcMs.coerceAtLeast(0L)
  ).sanitized()

  fun mergeWidgetSnapshots(
    local: FlowShieldWidgetSnapshot?,
    remote: FlowShieldWidgetSnapshot?
  ): FlowShieldWidgetSnapshot {
    val a = (local ?: FlowShieldWidgetSnapshot()).sanitized()
    if (remote == null) return a
    val b = remote.sanitized()
    val winner = if (b.updatedAtUtcMs > a.updatedAtUtcMs) b else a
    return winner.copy(protectedStreakMinutes = maxOf(a.protectedStreakMinutes, b.protectedStreakMinutes)).sanitized()
  }

  fun canSendAmbientHearthUpdate(nowEpochSec: Double, lastSentEpochSec: Double): Boolean {
    if (!nowEpochSec.isFinite()) return false
    if (lastSentEpochSec.isNaN() || lastSentEpochSec == Double.NEGATIVE_INFINITY) return true
    return (nowEpochSec - lastSentEpochSec) >= MIN_AMBIENT_HEARTH_INTERVAL_SECONDS
  }

  fun evaluate(
    prefs: FlowGuardianPreferences?,
    input: FlowGuardianSignalInput,
    hysteresis: FlowGuardianHysteresisState,
    dtSeconds: Float,
    nowEpochSec: Double
  ): Pair<FlowGuardianEvaluation, FlowGuardianHysteresisState> {
    val safePrefs = (prefs ?: FlowGuardianPreferences()).sanitized()
    val dt = if (dtSeconds.isFinite()) dtSeconds.coerceIn(0f, 30f) else 0f

    if (!input.isArmed) {
      val nextHyst = hysteresis.copy(
        activeState = FlowGuardianState.Disarmed,
        pendingState = FlowGuardianState.Disarmed,
        pendingDwellSec = 0f
      )
      return Pair(
        FlowGuardianEvaluation(
          state = FlowGuardianState.Disarmed,
          reasonSummary = "Flow Guardian disarmed (explicit arm required each session)."
        ),
        nextHyst
      )
    }

    var curHyst = if (hysteresis.activeState == FlowGuardianState.Disarmed) {
      hysteresis.copy(
        activeState = FlowGuardianState.Monitoring,
        pendingState = FlowGuardianState.Monitoring,
        pendingDwellSec = 0f,
        stateEnteredEpochSec = nowEpochSec
      )
    } else {
      hysteresis
    }

    val safeChurn = if (input.windowSwitchesPerMinute.isFinite()) input.windowSwitchesPerMinute.coerceAtLeast(0f) else 0f
    val churnFactor = ((safeChurn - 3f) / 9f).coerceIn(0f, 1f)

    val safeErrs = if (safePrefs.useGitBuildLogsConsent) input.buildErrorCount.coerceAtLeast(0) else 0
    val safeWarns = if (safePrefs.useGitBuildLogsConsent) input.buildWarningCount.coerceAtLeast(0) else 0
    val buildFactor = (safeErrs * 0.25f + safeWarns * 0.04f).coerceIn(0f, 1f)

    val safeCal = if (safePrefs.useCalendarConsent) input.upcomingCalendarBlocksNext2h.coerceAtLeast(0) else 0
    val calendarFactor = ((safeCal - 1f) / 3f).coerceIn(0f, 1f)

    val hasFatigue = safePrefs.useGentleSenseFatigue &&
      input.gentleSenseFatigue01.isFinite() &&
      input.gentleSenseFatigue01 >= 0f
    val fatigueFactor = if (hasFatigue) input.gentleSenseFatigue01.coerceIn(0f, 1f) else 0f

    val safeSprint = if (input.pomodoroFocusMinutes.isFinite()) input.pomodoroFocusMinutes.coerceAtLeast(0f) else 0f
    val sprintFactor = ((safeSprint - 35f) / 55f).coerceIn(0f, 1f)

    val wChurn = 0.34f
    val wBuild = if (safePrefs.useGitBuildLogsConsent) 0.24f else 0f
    val wCal = if (safePrefs.useCalendarConsent) 0.16f else 0f
    val wFatigue = if (hasFatigue) 0.16f else 0f
    val wSprint = 0.10f
    val totalW = wChurn + wBuild + wCal + wFatigue + wSprint
    val overload01 = if (totalW > 1e-4f) {
      ((churnFactor * wChurn + buildFactor * wBuild + calendarFactor * wCal + fatigueFactor * wFatigue + sprintFactor * wSprint) / totalW)
        .coerceIn(0f, 1f)
    } else 0f

    curHyst = when (input.manualOverride) {
      FlowManualOverride.ForceCalmRecovery -> curHyst.copy(
        activeState = FlowGuardianState.CalmRecovery,
        pendingState = FlowGuardianState.CalmRecovery,
        pendingDwellSec = 0f,
        stateEnteredEpochSec = if (curHyst.activeState != FlowGuardianState.CalmRecovery) nowEpochSec else curHyst.stateEnteredEpochSec
      )
      FlowManualOverride.ForceShield -> curHyst.copy(
        activeState = FlowGuardianState.FlowShielded,
        pendingState = FlowGuardianState.FlowShielded,
        pendingDwellSec = 0f,
        stateEnteredEpochSec = if (curHyst.activeState != FlowGuardianState.FlowShielded) nowEpochSec else curHyst.stateEnteredEpochSec
      )
      FlowManualOverride.None -> {
        val target = when {
          overload01 >= CALM_RECOVERY_ENTER_THRESHOLD -> FlowGuardianState.CalmRecovery
          overload01 >= SHIELD_ENTER_THRESHOLD ->
            if (curHyst.activeState == FlowGuardianState.CalmRecovery) FlowGuardianState.CalmRecovery
            else FlowGuardianState.FlowShielded
          overload01 <= RELEASE_EXIT_THRESHOLD -> FlowGuardianState.Monitoring
          else -> curHyst.activeState
        }
        if (target != curHyst.activeState) {
          val dwell = if (curHyst.pendingState != target) dt else curHyst.pendingDwellSec + dt
          val required = when (target) {
            FlowGuardianState.CalmRecovery -> ENTER_RECOVERY_DWELL_SECONDS
            FlowGuardianState.FlowShielded -> ENTER_SHIELD_DWELL_SECONDS
            else -> RELEASE_DWELL_SECONDS
          }
          if (dwell >= required) {
            curHyst.copy(
              activeState = target,
              pendingState = target,
              pendingDwellSec = 0f,
              stateEnteredEpochSec = nowEpochSec
            )
          } else {
            curHyst.copy(pendingState = target, pendingDwellSec = dwell)
          }
        } else {
          curHyst.copy(pendingState = curHyst.activeState, pendingDwellSec = 0f)
        }
      }
    }

    val state = curHyst.activeState
    val stageSuppressed = input.isAsmrActive ||
      input.isFullscreenDndActive ||
      input.isColdHibernated ||
      input.isPerformanceStageActive

    var drumStrip = 0f
    var padWarmth = 0f
    if (!stageSuppressed && safePrefs.autoSoftenSoundscape) {
      when (state) {
        FlowGuardianState.CalmRecovery -> {
          drumStrip = 0.90f
          padWarmth = 0.85f
        }
        FlowGuardianState.FlowShielded -> {
          drumStrip = (0.45f + 0.35f * overload01).coerceIn(0.45f, 0.80f)
          padWarmth = (0.40f + 0.30f * overload01).coerceIn(0.40f, 0.70f)
        }
        else -> Unit
      }
    }

    val warmBlend = when {
      stageSuppressed -> 0f
      state == FlowGuardianState.CalmRecovery -> 0.85f
      state == FlowGuardianState.FlowShielded -> 0.50f
      else -> 0f
    }
    val tintR = (1f + 0.08f * warmBlend).coerceIn(1f - MAX_WARMTH_TINT_DEVIATION, 1f + MAX_WARMTH_TINT_DEVIATION)
    val tintG = (1f + 0.01f * warmBlend).coerceIn(1f - MAX_WARMTH_TINT_DEVIATION, 1f + MAX_WARMTH_TINT_DEVIATION)
    val tintB = (1f - 0.09f * warmBlend).coerceIn(1f - MAX_WARMTH_TINT_DEVIATION, 1f + MAX_WARMTH_TINT_DEVIATION)
    val kelvin = (4200.0 - 1500.0 * warmBlend).roundToInt().coerceIn(2200, 5000)
    val brightness = (0.85f - 0.33f * warmBlend).coerceIn(0.20f, 1.0f)

    val recommendTea = state == FlowGuardianState.CalmRecovery &&
      safePrefs.autoSipTeaOnRecovery &&
      !stageSuppressed &&
      !input.isDanceOrSpeechActive

    val reason = when (input.manualOverride) {
      FlowManualOverride.ForceCalmRecovery -> "Calm Tea Recovery active (manual override) — Live Score softened & warm desk glow."
      FlowManualOverride.ForceShield -> "Flow Shield active (manual override) — stripping harsh percussion into warm pads."
      FlowManualOverride.None -> {
        val parts = ArrayList<String>(4)
        if (churnFactor >= 0.25f) parts.add(String.format(Locale.US, "app churn %.0f%%", churnFactor * 100f))
        if (safePrefs.useGitBuildLogsConsent && buildFactor >= 0.25f) parts.add(String.format(Locale.US, "build errors %.0f%%", buildFactor * 100f))
        if (safePrefs.useCalendarConsent && calendarFactor >= 0.25f) parts.add(String.format(Locale.US, "dense calendar %.0f%%", calendarFactor * 100f))
        if (hasFatigue && fatigueFactor >= 0.25f) parts.add(String.format(Locale.US, "gentle fatigue %.0f%%", fatigueFactor * 100f))
        val factors = if (parts.isNotEmpty()) parts.joinToString(" • ") else "steady deep-work rhythm"
        String.format(Locale.US, "%s (%.0f%% load): %s.", toSafeWidgetReasonLabel(state), overload01 * 100f, factors)
      }
    }

    val eval = FlowGuardianEvaluation(
      state = state,
      overloadScore01 = overload01,
      churnFactor01 = churnFactor,
      buildFactor01 = buildFactor,
      calendarFactor01 = calendarFactor,
      fatigueFactor01 = fatigueFactor,
      sprintFactor01 = sprintFactor,
      drumStrip01 = drumStrip,
      padWarmth01 = padWarmth,
      warmthTintR = tintR,
      warmthTintG = tintG,
      warmthTintB = tintB,
      ambientHearthKelvin = kelvin,
      ambientHearthBrightness01 = brightness,
      recommendSippingTea = recommendTea,
      reasonSummary = reason
    )
    return Pair(eval, curHyst)
  }
}
