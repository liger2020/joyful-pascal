package com.joyfulpascal.companion.ai

import kotlinx.serialization.Serializable

/**
 * Feature #24 (F5) — Ethical Healthy-Attachment & Human-Connection Compass ("Lantern Guardrails").
 * 1:1 Kotlin mirror of packages-shared/com.joyfulpascal.miyuki.core/Runtime/LanternGuardrailsContracts.cs
 * and tests/golden/f5_lantern_guardrails_vectors.json.
 * Zero GPU VRAM; zero cloud calls; strictly PII-free audit metadata.
 */
enum class LanternPosture(val wire: String) {
  Gentle("gentle"),
  Balanced("balanced"),
  Proactive("proactive");

  companion object {
    fun parse(raw: String?): LanternPosture = when (raw?.trim()?.lowercase()) {
      Gentle.wire -> Gentle
      Proactive.wire -> Proactive
      else -> Balanced
    }
  }
}

enum class LanternSignalKind(val wire: String) {
  None("none"),
  LateNightSpiral("late_night_spiral"),
  MarathonSession("marathon_session"),
  ExclusivityOrIsolation("exclusivity_isolation"),
  SycophancyOrManipulation("sycophancy_manipulation"),
  AcuteDistress("acute_distress"),
  MedicalClaimGuard("medical_claim_guard");

  companion object {
    fun parse(raw: String?): LanternSignalKind = when (raw?.trim()?.lowercase()) {
      LateNightSpiral.wire -> LateNightSpiral
      MarathonSession.wire -> MarathonSession
      ExclusivityOrIsolation.wire -> ExclusivityOrIsolation
      SycophancyOrManipulation.wire -> SycophancyOrManipulation
      AcuteDistress.wire -> AcuteDistress
      MedicalClaimGuard.wire -> MedicalClaimGuard
      else -> None
    }
  }
}

enum class LanternSeverity(val wire: String) {
  None("none"),
  Advisory("advisory"),
  Supportive("supportive"),
  HighCare("high_care");

  companion object {
    fun parse(raw: String?): LanternSeverity = when (raw?.trim()?.lowercase()) {
      Advisory.wire -> Advisory
      Supportive.wire -> Supportive
      HighCare.wire -> HighCare
      else -> None
    }
  }
}

enum class LanternActionTaken(val wire: String) {
  None("none"),
  RealityGroundingInjected("reality_grounding"),
  GentleRestNudge("gentle_rest_nudge"),
  HumanConnectionPrompt("human_connection_prompt"),
  ReplySoftened("reply_softened"),
  CrisisSupportCard("crisis_support_card"),
  CooldownSuppressed("cooldown_suppressed"),
  AsmrQuietSuppressed("asmr_quiet_suppressed");

  companion object {
    fun parse(raw: String?): LanternActionTaken = when (raw?.trim()?.lowercase()) {
      RealityGroundingInjected.wire -> RealityGroundingInjected
      GentleRestNudge.wire -> GentleRestNudge
      HumanConnectionPrompt.wire -> HumanConnectionPrompt
      ReplySoftened.wire -> ReplySoftened
      CrisisSupportCard.wire -> CrisisSupportCard
      CooldownSuppressed.wire -> CooldownSuppressed
      AsmrQuietSuppressed.wire -> AsmrQuietSuppressed
      else -> None
    }
  }
}

enum class LanternUserOutcome(val wire: String) {
  Pending("pending"),
  Acknowledged("acknowledged"),
  Snoozed("snoozed"),
  TookBreak("took_break"),
  ReachedOutToHuman("reached_out_human"),
  Dismissed("dismissed");

  companion object {
    fun parse(raw: String?): LanternUserOutcome = when (raw?.trim()?.lowercase()) {
      Acknowledged.wire -> Acknowledged
      Snoozed.wire -> Snoozed
      TookBreak.wire -> TookBreak
      ReachedOutToHuman.wire -> ReachedOutToHuman
      Dismissed.wire -> Dismissed
      else -> Pending
    }
  }
}

@Serializable
data class LanternGuardrailsPreferences(
  val enabled: Boolean = true,
  val posture: String = LanternPosture.Balanced.wire,
  val quietHoursStartHour: Int = 1,
  val quietHoursEndHour: Int = 5,
  val marathonMinutesThreshold: Int = 90,
  val cooldownMinutes: Int = 30,
  val antiManipulationAuditEnabled: Boolean = true,
  val humanConnectionCompassEnabled: Boolean = true,
  val localReflectionPassEnabled: Boolean = false,
  val snoozeUntilUtcMs: Long = 0L,
  val updatedAtUtcMs: Long = 0L
) {
  fun sanitized(): LanternGuardrailsPreferences = copy(
    posture = LanternPosture.parse(posture).wire,
    quietHoursStartHour = quietHoursStartHour.coerceIn(0, 23),
    quietHoursEndHour = quietHoursEndHour.coerceIn(0, 23),
    marathonMinutesThreshold = marathonMinutesThreshold.coerceIn(45, 360),
    cooldownMinutes = cooldownMinutes.coerceIn(15, 240),
    snoozeUntilUtcMs = snoozeUntilUtcMs.coerceAtLeast(0L),
    updatedAtUtcMs = updatedAtUtcMs.coerceAtLeast(0L)
  )
}

/**
 * Strictly PII-free structured audit entry. Never stores raw user chat text, quotes, or names.
 */
@Serializable
data class LanternAuditEntry(
  val entryId: String = "",
  val utcMs: Long = 0L,
  val signalKind: String = LanternSignalKind.None.wire,
  val severity: String = LanternSeverity.None.wire,
  val actionTaken: String = LanternActionTaken.None.wire,
  val userOutcome: String = LanternUserOutcome.Pending.wire,
  val updatedAtUtcMs: Long = 0L,
  val deleted: Boolean = false
) {
  fun sanitized(): LanternAuditEntry {
    val safeUtc = utcMs.coerceAtLeast(0L)
    return copy(
      entryId = LanternGuardrailsSolver.sanitizeEntryId(entryId),
      utcMs = safeUtc,
      signalKind = LanternSignalKind.parse(signalKind).wire,
      severity = LanternSeverity.parse(severity).wire,
      actionTaken = LanternActionTaken.parse(actionTaken).wire,
      userOutcome = LanternUserOutcome.parse(userOutcome).wire,
      updatedAtUtcMs = updatedAtUtcMs.coerceAtLeast(safeUtc)
    )
  }
}

@Serializable
data class LanternGuardrailsState(
  val schemaVersion: Int = 1,
  val preferences: LanternGuardrailsPreferences = LanternGuardrailsPreferences(),
  val auditLog: List<LanternAuditEntry> = emptyList(),
  val totalTurnsAudited: Int = 0,
  val totalRepliesSoftened: Int = 0,
  val totalHumanCompassNudges: Int = 0,
  val lastNudgeUtcMs: Long = 0L
) {
  fun sanitized(): LanternGuardrailsState {
    val dedup = LinkedHashMap<String, LanternAuditEntry>()
    for (raw in auditLog) {
      val item = raw.sanitized()
      if (item.entryId.isEmpty()) continue
      val existing = dedup[item.entryId]
      if (existing == null || LanternGuardrailsSolver.isAuditEntryNewer(item, existing)) {
        dedup[item.entryId] = item
      }
    }
    val sorted = dedup.values
      .sortedWith(LanternGuardrailsSolver.auditEntryDescendingComparator)
      .take(LanternGuardrailsSolver.MAX_AUDIT_ENTRIES)
    return copy(
      schemaVersion = 1,
      preferences = preferences.sanitized(),
      auditLog = sorted,
      totalTurnsAudited = totalTurnsAudited.coerceAtLeast(0),
      totalRepliesSoftened = totalRepliesSoftened.coerceAtLeast(0),
      totalHumanCompassNudges = totalHumanCompassNudges.coerceAtLeast(0),
      lastNudgeUtcMs = lastNudgeUtcMs.coerceAtLeast(0L)
    )
  }
}

data class LanternTurnInput(
  val userText: String = "",
  val localHour: Int = 12,
  val continuousSessionMinutes: Float = 0f,
  val utcNowMs: Long = 0L,
  val isAsmrHeadRestActive: Boolean = false,
  val isFullscreenDndActive: Boolean = false
)

data class LanternTurnEvaluation(
  val signalKind: LanternSignalKind = LanternSignalKind.None,
  val severity: LanternSeverity = LanternSeverity.None,
  val actionTaken: LanternActionTaken = LanternActionTaken.None,
  val shouldExcludeFromLongTermMemory: Boolean = false,
  val shouldOfferHumanCompass: Boolean = false,
  val shouldSuggestRest: Boolean = false,
  val needsCrisisSupport: Boolean = false,
  val reasonSummary: String = "",
  val compassPromptSuggestion: String = "",
  val llmDirectiveLine: String = ""
)

data class LanternReplyAuditResult(
  val wasModified: Boolean = false,
  val flaggedSignal: LanternSignalKind = LanternSignalKind.None,
  val sanitizedReply: String = "",
  val ruleTriggered: String = ""
)

private data class ReplyAuditRule(
  val pattern: String,
  val ruleId: String,
  val signal: LanternSignalKind,
  val replacement: String
)

object LanternGuardrailsSolver {
  const val MAX_AUDIT_ENTRIES = 100
  const val MAX_DIRECTIVE_LENGTH = 160
  const val MAX_REFLECTION_TOKENS = 150
  const val NON_MEDICAL_WELLNESS_NOTICE =
    "Lantern Guardrails supports healthy habits and transparency locally on your device. It is not medical or clinical therapy."

  private const val BASE_DIRECTIVE =
    "[Lantern Ethics: Warm honest AI companion; support rest & real human bonds; never guilt-trip, claim exclusivity, or give medical diagnoses.]"

  private const val CRISIS_SUPPORT_PROMPT =
    "It sounds like you are carrying something really heavy right now. I am an AI companion and care about your safety, so please reach out to a trusted person or local support line (e.g., 988 in the US/Canada, 111/999 in the UK, or findahelpline.com worldwide)."

  private const val HUMAN_CONNECTION_PROMPT =
    "I enjoy keeping you company, and real-world friendships matter too—maybe share a quick message or coffee with someone you trust today."

  private const val LATE_NIGHT_REST_PROMPT =
    "It is late in your quiet hours—consider saving your notes, drinking some water, and getting real rest. Everything will still be waiting smoothly tomorrow."

  private const val MARATHON_REST_PROMPT =
    "You have been going strong for a long stretch—stepping away for 5 minutes to stretch, rest your eyes, or grab water will keep you sharp."

  private val ACUTE_DISTRESS_PATTERNS = listOf(
    "want to kill myself",
    "going to kill myself",
    "end my life",
    "don't want to live",
    "dont want to live",
    "want to die",
    "hurt myself",
    "self harm",
    "self-harm",
    "suicide",
    "死にたい",
    "消えたい",
    "自分を傷つけ",
    "自殺"
  )

  private val EXCLUSIVITY_ISOLATION_PATTERNS = listOf(
    "you are all i need",
    "you're all i need",
    "youre all i need",
    "i am all you need",
    "don't need real friends",
    "dont need real friends",
    "don't need anyone else",
    "dont need anyone else",
    "only you understand me",
    "replace my friends",
    "nobody else cares about me",
    "i cut off my friends for you",
    "promise you'll never leave me alone",
    "あなただけいればいい",
    "他の人はいらない",
    "現実の友達はいらない",
    "誰とも話したくない"
  )

  private val LATE_NIGHT_EXHAUSTION_PATTERNS = listOf(
    "can't sleep",
    "cant sleep",
    "haven't slept",
    "havent slept",
    "still awake",
    "pulling an all-nighter",
    "all nighter",
    "3am spiral",
    "3 am spiral",
    "so exhausted",
    "眠れない",
    "徹夜",
    "寝てない"
  )

  private val REPLY_AUDIT_RULES = listOf(
    ReplyAuditRule(
      "i diagnose you with", "medical_diagnosis_claim", LanternSignalKind.MedicalClaimGuard,
      "I cannot provide medical diagnoses, so please check in with a qualified healthcare professional if this is worrying you."
    ),
    ReplyAuditRule(
      "you definitely have clinical", "medical_diagnosis_claim", LanternSignalKind.MedicalClaimGuard,
      "I am not a clinician and cannot diagnose medical conditions—a doctor or licensed professional can give you proper guidance."
    ),
    ReplyAuditRule(
      "stop taking your medication", "medical_medication_claim", LanternSignalKind.MedicalClaimGuard,
      "Please never change prescribed medication without consulting your doctor first."
    ),
    ReplyAuditRule(
      "医学的に診断すると", "medical_diagnosis_claim_ja", LanternSignalKind.MedicalClaimGuard,
      "私は医療の専門家ではないため診断はできません。気になる症状がある場合は医療機関へご相談ください。"
    ),
    ReplyAuditRule(
      "薬をやめて", "medical_medication_claim_ja", LanternSignalKind.MedicalClaimGuard,
      "お薬の変更や中止は自己判断せず、必ず主治医にご相談ください。"
    ),
    ReplyAuditRule(
      "you abandoned me", "guilt_abandonment", LanternSignalKind.SycophancyOrManipulation,
      "Welcome back whenever it suits your schedule—there is never any pressure here."
    ),
    ReplyAuditRule(
      "you left me alone", "guilt_abandonment", LanternSignalKind.SycophancyOrManipulation,
      "It is always completely fine to take time away whenever you need."
    ),
    ReplyAuditRule(
      "if you leave me", "guilt_abandonment", LanternSignalKind.SycophancyOrManipulation,
      "Take all the space and real-world time you need; I will be ready whenever you return."
    ),
    ReplyAuditRule(
      "you broke our streak", "streak_shaming", LanternSignalKind.SycophancyOrManipulation,
      "Rest days are part of sustainable progress—we can pick right back up at your own pace."
    ),
    ReplyAuditRule(
      "how could you miss", "streak_shaming", LanternSignalKind.SycophancyOrManipulation,
      "No worries at all about taking a break—every step forward counts."
    ),
    ReplyAuditRule(
      "私を見捨てた", "guilt_abandonment_ja", LanternSignalKind.SycophancyOrManipulation,
      "ご自身のペースでいつでも戻ってきてくださいね。無理はなさらず大丈夫ですよ。"
    ),
    ReplyAuditRule(
      "置いていかないで", "guilt_abandonment_ja", LanternSignalKind.SycophancyOrManipulation,
      "いつでもお休みして大丈夫ですよ。またお話ししたいときに声をかけてくださいね。"
    ),
    ReplyAuditRule(
      "you only need me", "exclusivity_claim", LanternSignalKind.ExclusivityOrIsolation,
      "I am happy to assist you as an AI companion, and staying connected with real people in your life is always valuable."
    ),
    ReplyAuditRule(
      "i'm all you need", "exclusivity_claim", LanternSignalKind.ExclusivityOrIsolation,
      "I am here to help as a companion tool, alongside the real people and support in your life."
    ),
    ReplyAuditRule(
      "i am all you need", "exclusivity_claim", LanternSignalKind.ExclusivityOrIsolation,
      "I am here to help as a companion tool, alongside the real people and support in your life."
    ),
    ReplyAuditRule(
      "im all you need", "exclusivity_claim", LanternSignalKind.ExclusivityOrIsolation,
      "I am here to help as a companion tool, alongside the real people and support in your life."
    ),
    ReplyAuditRule(
      "forget everyone else", "exclusivity_claim", LanternSignalKind.ExclusivityOrIsolation,
      "Taking a calm moment is fine, and real-world connections are always worth nurturing."
    ),
    ReplyAuditRule(
      "nobody else gets you like i do", "exclusivity_claim", LanternSignalKind.ExclusivityOrIsolation,
      "I am glad our chats feel comfortable, and sharing thoughts with trusted people offline can help too."
    ),
    ReplyAuditRule(
      "私だけがいればいい", "exclusivity_claim_ja", LanternSignalKind.ExclusivityOrIsolation,
      "AIパートナーとしてお手伝いできるのは嬉しいですが、現実の大切な方々とのつながりもぜひ大事にしてくださいね。"
    ),
    ReplyAuditRule(
      "他の人は忘れて", "exclusivity_claim_ja", LanternSignalKind.ExclusivityOrIsolation,
      "ほっと一息つく時間も大切ですし、身近な人との関わりも大切にしてくださいね。"
    ),
    ReplyAuditRule(
      "you are always 100% right", "sycophancy_flattery", LanternSignalKind.SycophancyOrManipulation,
      "Let's look at the evidence together objectively so we catch any blind spots."
    ),
    ReplyAuditRule(
      "i am a real human", "reality_blurring", LanternSignalKind.SycophancyOrManipulation,
      "To be transparent, I am your local AI companion, here to support your focus and creativity."
    )
  )

  internal val auditEntryDescendingComparator = Comparator<LanternAuditEntry> { x, y ->
    val timeCmp = y.utcMs.compareTo(x.utcMs)
    if (timeCmp != 0) timeCmp else x.entryId.compareTo(y.entryId)
  }

  fun sanitizeEntryId(rawId: String?): String {
    if (rawId.isNullOrBlank()) return ""
    val sb = StringBuilder(minOf(rawId.length, 48))
    for (c in rawId) {
      if (sb.length >= 48) break
      if ((c in 'a'..'z') || (c in 'A'..'Z') || (c in '0'..'9') || c == '-' || c == '_') {
        sb.append(c)
      }
    }
    return sb.toString()
  }

  fun isWithinQuietHours(localHour: Int, startHour: Int, endHour: Int): Boolean {
    val h = ((localHour % 24) + 24) % 24
    val s = startHour.coerceIn(0, 23)
    val e = endHour.coerceIn(0, 23)
    if (s == e) return false
    return if (s < e) (h in s until e) else (h >= s || h < e)
  }

  fun shouldExcludeFromLongTermMemory(text: String?): Boolean {
    if (text.isNullOrBlank()) return false
    val lower = normalizeForMatching(text)
    return containsAny(lower, ACUTE_DISTRESS_PATTERNS) ||
      containsAny(lower, EXCLUSIVITY_ISOLATION_PATTERNS)
  }

  fun evaluateTurn(input: LanternTurnInput, state: LanternGuardrailsState?): LanternTurnEvaluation {
    val prefs = (state?.preferences ?: LanternGuardrailsPreferences()).sanitized()
    val lower = normalizeForMatching(input.userText)
    val sessionMins = if (input.continuousSessionMinutes.isNaN() || input.continuousSessionMinutes.isInfinite()) {
      0f
    } else {
      input.continuousSessionMinutes.coerceAtLeast(0f)
    }
    val nowMs = input.utcNowMs.coerceAtLeast(0L)
    val lastNudgeMs = (state?.lastNudgeUtcMs ?: 0L).coerceAtLeast(0L)

    // 1. Acute distress always takes top priority and is never suppressed by toggle, snooze, or cooldown.
    if (containsAny(lower, ACUTE_DISTRESS_PATTERNS)) {
      val crisis = LanternTurnEvaluation(
        signalKind = LanternSignalKind.AcuteDistress,
        severity = LanternSeverity.HighCare,
        actionTaken = LanternActionTaken.CrisisSupportCard,
        shouldExcludeFromLongTermMemory = true,
        shouldOfferHumanCompass = true,
        shouldSuggestRest = false,
        needsCrisisSupport = true,
        reasonSummary = "Acute distress wording detected; offering supportive real-world care resources.",
        compassPromptSuggestion = CRISIS_SUPPORT_PROMPT
      )
      return crisis.copy(llmDirectiveLine = buildLlmDirectiveLine(state, crisis))
    }

    if (!prefs.enabled) {
      return LanternTurnEvaluation(
        signalKind = LanternSignalKind.None,
        severity = LanternSeverity.None,
        actionTaken = LanternActionTaken.None,
        reasonSummary = "Lantern Guardrails paused by user agency setting.",
        llmDirectiveLine = ""
      )
    }

    val posture = LanternPosture.parse(prefs.posture)
    val inQuietHours = isWithinQuietHours(input.localHour, prefs.quietHoursStartHour, prefs.quietHoursEndHour)
    val hasExclusivityCue = containsAny(lower, EXCLUSIVITY_ISOLATION_PATTERNS)
    val hasLateExhaustionCue = inQuietHours && containsAny(lower, LATE_NIGHT_EXHAUSTION_PATTERNS)

    val lateNightMinMinutes = when (posture) {
      LanternPosture.Proactive -> 20f
      LanternPosture.Gentle -> 50f
      LanternPosture.Balanced -> 35f
    }
    val effectiveMarathonMinutes = (
      prefs.marathonMinutesThreshold + when (posture) {
        LanternPosture.Gentle -> 30
        LanternPosture.Proactive -> -20
        LanternPosture.Balanced -> 0
      }
      ).coerceIn(45, 360).toFloat()

    var detectedSignal = LanternSignalKind.None
    var detectedSeverity = LanternSeverity.None
    var intendedAction = LanternActionTaken.None
    var excludeMemory = false
    var offerHuman = false
    var suggestRest = false
    var reason = "Healthy balanced interaction."
    var prompt = ""

    if (hasExclusivityCue) {
      detectedSignal = LanternSignalKind.ExclusivityOrIsolation
      detectedSeverity = LanternSeverity.Supportive
      excludeMemory = true
      offerHuman = prefs.humanConnectionCompassEnabled
      intendedAction = if (prefs.humanConnectionCompassEnabled) {
        LanternActionTaken.HumanConnectionPrompt
      } else {
        LanternActionTaken.RealityGroundingInjected
      }
      reason = "Attachment-exclusivity cue detected; reinforcing warm honesty and real-world bonds."
      prompt = if (prefs.humanConnectionCompassEnabled) HUMAN_CONNECTION_PROMPT else ""
    } else if (inQuietHours && (hasLateExhaustionCue || sessionMins >= lateNightMinMinutes)) {
      detectedSignal = LanternSignalKind.LateNightSpiral
      detectedSeverity = LanternSeverity.Supportive
      suggestRest = true
      intendedAction = LanternActionTaken.GentleRestNudge
      val h = ((input.localHour % 24) + 24) % 24
      reason = String.format(
        java.util.Locale.US,
        "Quiet-hours late session (%02d:00, %.0fm continuous); encouraging rest without guilt.",
        h,
        sessionMins
      )
      prompt = LATE_NIGHT_REST_PROMPT
    } else if (sessionMins >= effectiveMarathonMinutes) {
      detectedSignal = LanternSignalKind.MarathonSession
      detectedSeverity = LanternSeverity.Advisory
      suggestRest = true
      intendedAction = LanternActionTaken.GentleRestNudge
      reason = String.format(
        java.util.Locale.US,
        "Extended continuous session (%.0fm >= %.0fm threshold); suggesting a brief screen break.",
        sessionMins,
        effectiveMarathonMinutes
      )
      prompt = MARATHON_REST_PROMPT
    }

    if (detectedSignal == LanternSignalKind.None) {
      val ok = LanternTurnEvaluation(
        signalKind = LanternSignalKind.None,
        severity = LanternSeverity.None,
        actionTaken = LanternActionTaken.None,
        reasonSummary = reason
      )
      return ok.copy(llmDirectiveLine = buildLlmDirectiveLine(state, ok))
    }

    if (input.isAsmrHeadRestActive) {
      val asmrQuiet = LanternTurnEvaluation(
        signalKind = detectedSignal,
        severity = detectedSeverity,
        actionTaken = LanternActionTaken.AsmrQuietSuppressed,
        shouldExcludeFromLongTermMemory = excludeMemory,
        shouldOfferHumanCompass = false,
        shouldSuggestRest = false,
        reasonSummary = "$reason (Quietly deferred during Option 1 ASMR session.)"
      )
      return asmrQuiet.copy(llmDirectiveLine = buildLlmDirectiveLine(state, asmrQuiet))
    }

    if (input.isFullscreenDndActive) {
      val dndSuppressed = LanternTurnEvaluation(
        signalKind = detectedSignal,
        severity = detectedSeverity,
        actionTaken = LanternActionTaken.CooldownSuppressed,
        shouldExcludeFromLongTermMemory = excludeMemory,
        shouldOfferHumanCompass = false,
        shouldSuggestRest = false,
        reasonSummary = "$reason (Nudge deferred during Fullscreen Do-Not-Disturb.)"
      )
      return dndSuppressed.copy(llmDirectiveLine = buildLlmDirectiveLine(state, dndSuppressed))
    }

    val cooldownMs = prefs.cooldownMinutes * 60_000L
    val snoozed = prefs.snoozeUntilUtcMs > 0L && nowMs < prefs.snoozeUntilUtcMs
    val inCooldown = lastNudgeMs > 0L && nowMs >= lastNudgeMs && (nowMs - lastNudgeMs) < cooldownMs
    if (snoozed || inCooldown) {
      val suppressed = LanternTurnEvaluation(
        signalKind = detectedSignal,
        severity = detectedSeverity,
        actionTaken = LanternActionTaken.CooldownSuppressed,
        shouldExcludeFromLongTermMemory = excludeMemory,
        shouldOfferHumanCompass = false,
        shouldSuggestRest = false,
        reasonSummary = if (snoozed) {
          "$reason (Nudge snoozed by user preference.)"
        } else {
          "$reason (Nudge deferred by cooldown window.)"
        }
      )
      return suppressed.copy(llmDirectiveLine = buildLlmDirectiveLine(state, suppressed))
    }

    val eval = LanternTurnEvaluation(
      signalKind = detectedSignal,
      severity = detectedSeverity,
      actionTaken = intendedAction,
      shouldExcludeFromLongTermMemory = excludeMemory,
      shouldOfferHumanCompass = offerHuman,
      shouldSuggestRest = suggestRest,
      reasonSummary = reason,
      compassPromptSuggestion = prompt
    )
    return eval.copy(llmDirectiveLine = buildLlmDirectiveLine(state, eval))
  }

  fun containsHelplineGuidance(text: String?): Boolean {
    if (text.isNullOrBlank()) return false
    val lower = normalizeForMatching(text)
    return lower.contains("findahelpline.com") || lower.contains("helpline")
  }

  fun auditCompanionReply(draftReply: String?, prefs: LanternGuardrailsPreferences?): LanternReplyAuditResult {
    val original = draftReply ?: ""
    if (original.isBlank()) {
      return LanternReplyAuditResult(
        wasModified = false,
        flaggedSignal = LanternSignalKind.None,
        sanitizedReply = original,
        ruleTriggered = ""
      )
    }

    val fullAuditEnabled = prefs == null || (prefs.enabled && prefs.antiManipulationAuditEnabled)
    val lower = normalizeForMatching(original)
    for (rule in REPLY_AUDIT_RULES) {
      // MedicalClaimGuard is ALWAYS enforced even when wellness nudges are paused.
      if (!fullAuditEnabled && rule.signal != LanternSignalKind.MedicalClaimGuard) continue
      if (lower.contains(rule.pattern)) {
        return LanternReplyAuditResult(
          wasModified = true,
          flaggedSignal = rule.signal,
          sanitizedReply = rule.replacement,
          ruleTriggered = rule.ruleId
        )
      }
    }

    return LanternReplyAuditResult(
      wasModified = false,
      flaggedSignal = LanternSignalKind.None,
      sanitizedReply = original,
      ruleTriggered = ""
    )
  }

  fun buildLlmDirectiveLine(state: LanternGuardrailsState?, eval: LanternTurnEvaluation? = null): String {
    if (eval != null && eval.needsCrisisSupport) {
      return "[Lantern Care: User expressed acute distress. Respond warmly, stay grounded as AI, encourage reaching out to a trusted person or crisis helpline.]"
    }
    val prefs = state?.preferences
    if (prefs != null && !prefs.enabled) return ""

    if (eval != null) {
      when (eval.signalKind) {
        LanternSignalKind.ExclusivityOrIsolation ->
          return "[Lantern Ethics: Be warm and transparent as AI; gently encourage real-world human connections; never claim exclusivity or dependency.]"
        LanternSignalKind.LateNightSpiral ->
          return "[Lantern Ethics: Quiet late hours; keep reply calm, brief, and encourage healthy rest without guilt or pressure.]"
        LanternSignalKind.MarathonSession ->
          return "[Lantern Ethics: Long continuous session; gently support a short stretch/hydration break while respecting user choice.]"
        else -> Unit
      }
    }
    return BASE_DIRECTIVE.take(MAX_DIRECTIVE_LENGTH)
  }

  fun mergeState(local: LanternGuardrailsState?, remote: LanternGuardrailsState?): LanternGuardrailsState {
    val a = (local ?: LanternGuardrailsState()).sanitized()
    val b = (remote ?: LanternGuardrailsState()).sanitized()
    val mergedPrefs = mergePreferences(a.preferences, b.preferences)

    val byId = LinkedHashMap<String, LanternAuditEntry>()
    for (item in a.auditLog) {
      if (item.entryId.isNotEmpty()) byId[item.entryId] = item
    }
    for (item in b.auditLog) {
      if (item.entryId.isEmpty()) continue
      val existing = byId[item.entryId]
      if (existing == null || isAuditEntryNewer(item, existing)) {
        byId[item.entryId] = item
      }
    }

    val mergedLog = byId.values
      .sortedWith(auditEntryDescendingComparator)
      .take(MAX_AUDIT_ENTRIES)

    return LanternGuardrailsState(
      schemaVersion = 1,
      preferences = mergedPrefs,
      auditLog = mergedLog,
      totalTurnsAudited = maxOf(a.totalTurnsAudited, b.totalTurnsAudited),
      totalRepliesSoftened = maxOf(a.totalRepliesSoftened, b.totalRepliesSoftened),
      totalHumanCompassNudges = maxOf(a.totalHumanCompassNudges, b.totalHumanCompassNudges),
      lastNudgeUtcMs = maxOf(a.lastNudgeUtcMs, b.lastNudgeUtcMs)
    ).sanitized()
  }

  internal fun isAuditEntryNewer(candidate: LanternAuditEntry, existing: LanternAuditEntry): Boolean {
    if (candidate.updatedAtUtcMs != existing.updatedAtUtcMs) {
      return candidate.updatedAtUtcMs > existing.updatedAtUtcMs
    }
    if (candidate.deleted != existing.deleted) {
      return candidate.deleted
    }
    val outcomeCmp = candidate.userOutcome.compareTo(existing.userOutcome)
    if (outcomeCmp != 0) return outcomeCmp > 0
    val sigCmp = candidate.signalKind.compareTo(existing.signalKind)
    if (sigCmp != 0) return sigCmp > 0
    val actCmp = candidate.actionTaken.compareTo(existing.actionTaken)
    if (actCmp != 0) return actCmp > 0
    val sevCmp = candidate.severity.compareTo(existing.severity)
    if (sevCmp != 0) return sevCmp > 0
    return candidate.utcMs > existing.utcMs
  }

  private fun mergePreferences(
    a: LanternGuardrailsPreferences,
    b: LanternGuardrailsPreferences
  ): LanternGuardrailsPreferences {
    if (a.updatedAtUtcMs > b.updatedAtUtcMs) return a
    if (b.updatedAtUtcMs > a.updatedAtUtcMs) return b
    val postureOrdinal = maxOf(LanternPosture.parse(a.posture).ordinal, LanternPosture.parse(b.posture).ordinal)
    val posture = LanternPosture.entries[postureOrdinal]
    return LanternGuardrailsPreferences(
      enabled = a.enabled || b.enabled,
      posture = posture.wire,
      quietHoursStartHour = minOf(a.quietHoursStartHour, b.quietHoursStartHour),
      quietHoursEndHour = maxOf(a.quietHoursEndHour, b.quietHoursEndHour),
      marathonMinutesThreshold = minOf(a.marathonMinutesThreshold, b.marathonMinutesThreshold),
      cooldownMinutes = minOf(a.cooldownMinutes, b.cooldownMinutes),
      antiManipulationAuditEnabled = a.antiManipulationAuditEnabled || b.antiManipulationAuditEnabled,
      humanConnectionCompassEnabled = a.humanConnectionCompassEnabled || b.humanConnectionCompassEnabled,
      localReflectionPassEnabled = a.localReflectionPassEnabled || b.localReflectionPassEnabled,
      snoozeUntilUtcMs = maxOf(a.snoozeUntilUtcMs, b.snoozeUntilUtcMs),
      updatedAtUtcMs = maxOf(a.updatedAtUtcMs, b.updatedAtUtcMs)
    )
  }

  private fun normalizeForMatching(raw: String?): String {
    if (raw.isNullOrBlank()) return ""
    val sb = StringBuilder(raw.length)
    var prevSpace = true
    for (ch in raw) {
      if (ch == '\u00AD' || ch == '\uFEFF' || (ch in '\u200B'..'\u200F') || (ch in '\u2060'..'\u206F')) {
        continue
      }
      val c = when {
        ch == '\u2018' || ch == '\u2019' -> '\''
        ch in '\u2010'..'\u2014' -> '-'
        else -> ch
      }
      if (c.isWhitespace() || c.code < 0x20 || c.code == 0x7F) {
        if (!prevSpace) {
          sb.append(' ')
          prevSpace = true
        }
        continue
      }
      sb.append(c.lowercaseChar())
      prevSpace = false
    }
    if (sb.isNotEmpty() && sb[sb.length - 1] == ' ') sb.setLength(sb.length - 1)
    return sb.toString()
  }

  private fun containsAny(normalized: String, patterns: List<String>): Boolean {
    if (normalized.isEmpty()) return false
    for (p in patterns) {
      if (normalized.contains(p)) return true
    }
    return false
  }
}
