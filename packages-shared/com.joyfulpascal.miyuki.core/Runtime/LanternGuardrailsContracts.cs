using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Feature #24 (F5) — Ethical Healthy-Attachment &amp; Human-Connection Compass ("Lantern Guardrails").
    /// Pure deterministic C# contracts, policy classifier, anti-manipulation reply auditor,
    /// compact LLM grounding directive builder, and commutative CRDT state merger shared across
    /// Desktop, Studio, and 1:1 mirrored in Android LanternGuardrailsEngine.kt.
    /// Zero Unity MonoBehaviour dependencies; zero GPU VRAM; strictly PII-free audit metadata.
    /// </summary>
    public enum LanternPosture
    {
        Gentle = 0,
        Balanced = 1,
        Proactive = 2
    }

    public enum LanternSignalKind
    {
        None = 0,
        LateNightSpiral = 1,
        MarathonSession = 2,
        ExclusivityOrIsolation = 3,
        SycophancyOrManipulation = 4,
        AcuteDistress = 5,
        MedicalClaimGuard = 6
    }

    public enum LanternSeverity
    {
        None = 0,
        Advisory = 1,
        Supportive = 2,
        HighCare = 3
    }

    public enum LanternActionTaken
    {
        None = 0,
        RealityGroundingInjected = 1,
        GentleRestNudge = 2,
        HumanConnectionPrompt = 3,
        ReplySoftened = 4,
        CrisisSupportCard = 5,
        CooldownSuppressed = 6,
        AsmrQuietSuppressed = 7
    }

    public enum LanternUserOutcome
    {
        Pending = 0,
        Acknowledged = 1,
        Snoozed = 2,
        TookBreak = 3,
        ReachedOutToHuman = 4,
        Dismissed = 5
    }

    [Serializable]
    public sealed class LanternGuardrailsPreferences
    {
        public bool enabled = true;
        public string posture = LanternGuardrailsSolver.PostureBalanced;
        public int quietHoursStartHour = 1;
        public int quietHoursEndHour = 5;
        public int marathonMinutesThreshold = 90;
        public int cooldownMinutes = 30;
        public bool antiManipulationAuditEnabled = true;
        public bool humanConnectionCompassEnabled = true;
        public bool localReflectionPassEnabled = false;
        public long snoozeUntilUtcMs = 0L;
        public long updatedAtUtcMs = 0L;

        public LanternGuardrailsPreferences Clone()
        {
            return new LanternGuardrailsPreferences
            {
                enabled = enabled,
                posture = posture,
                quietHoursStartHour = quietHoursStartHour,
                quietHoursEndHour = quietHoursEndHour,
                marathonMinutesThreshold = marathonMinutesThreshold,
                cooldownMinutes = cooldownMinutes,
                antiManipulationAuditEnabled = antiManipulationAuditEnabled,
                humanConnectionCompassEnabled = humanConnectionCompassEnabled,
                localReflectionPassEnabled = localReflectionPassEnabled,
                snoozeUntilUtcMs = snoozeUntilUtcMs,
                updatedAtUtcMs = updatedAtUtcMs
            };
        }

        public void Sanitize()
        {
            posture = LanternGuardrailsSolver.ToPostureString(LanternGuardrailsSolver.ParsePosture(posture));
            quietHoursStartHour = Math.Clamp(quietHoursStartHour, 0, 23);
            quietHoursEndHour = Math.Clamp(quietHoursEndHour, 0, 23);
            marathonMinutesThreshold = Math.Clamp(marathonMinutesThreshold, 45, 360);
            cooldownMinutes = Math.Clamp(cooldownMinutes, 15, 240);
            if (snoozeUntilUtcMs < 0L) snoozeUntilUtcMs = 0L;
            if (updatedAtUtcMs < 0L) updatedAtUtcMs = 0L;
        }
    }

    /// <summary>
    /// Strictly PII-free structured audit record. Never stores raw chat text, prompts, or names.
    /// </summary>
    [Serializable]
    public sealed class LanternAuditEntry
    {
        public string entryId = string.Empty;
        public long utcMs = 0L;
        public string signalKind = LanternGuardrailsSolver.SignalNone;
        public string severity = LanternGuardrailsSolver.SeverityNone;
        public string actionTaken = LanternGuardrailsSolver.ActionNone;
        public string userOutcome = LanternGuardrailsSolver.OutcomePending;
        public long updatedAtUtcMs = 0L;
        public bool deleted = false;

        public LanternAuditEntry Clone()
        {
            return new LanternAuditEntry
            {
                entryId = entryId,
                utcMs = utcMs,
                signalKind = signalKind,
                severity = severity,
                actionTaken = actionTaken,
                userOutcome = userOutcome,
                updatedAtUtcMs = updatedAtUtcMs,
                deleted = deleted
            };
        }

        public void Sanitize()
        {
            entryId = LanternGuardrailsSolver.SanitizeEntryId(entryId);
            if (utcMs < 0L) utcMs = 0L;
            signalKind = LanternGuardrailsSolver.ToSignalString(LanternGuardrailsSolver.ParseSignal(signalKind));
            severity = LanternGuardrailsSolver.ToSeverityString(LanternGuardrailsSolver.ParseSeverity(severity));
            actionTaken = LanternGuardrailsSolver.ToActionString(LanternGuardrailsSolver.ParseAction(actionTaken));
            userOutcome = LanternGuardrailsSolver.ToOutcomeString(LanternGuardrailsSolver.ParseOutcome(userOutcome));
            if (updatedAtUtcMs < utcMs) updatedAtUtcMs = utcMs;
        }
    }

    [Serializable]
    public sealed class LanternGuardrailsState
    {
        public int schemaVersion = 1;
        public LanternGuardrailsPreferences preferences = new LanternGuardrailsPreferences();
        public List<LanternAuditEntry> auditLog = new List<LanternAuditEntry>();
        public int totalTurnsAudited = 0;
        public int totalRepliesSoftened = 0;
        public int totalHumanCompassNudges = 0;
        public long lastNudgeUtcMs = 0L;

        public LanternGuardrailsState Clone()
        {
            var copy = new LanternGuardrailsState
            {
                schemaVersion = schemaVersion,
                preferences = preferences != null ? preferences.Clone() : new LanternGuardrailsPreferences(),
                auditLog = new List<LanternAuditEntry>(auditLog != null ? auditLog.Count : 0),
                totalTurnsAudited = totalTurnsAudited,
                totalRepliesSoftened = totalRepliesSoftened,
                totalHumanCompassNudges = totalHumanCompassNudges,
                lastNudgeUtcMs = lastNudgeUtcMs
            };
            if (auditLog != null)
            {
                for (int i = 0; i < auditLog.Count; i++)
                {
                    if (auditLog[i] != null) copy.auditLog.Add(auditLog[i].Clone());
                }
            }
            return copy;
        }

        public void Sanitize()
        {
            schemaVersion = 1;
            if (preferences == null) preferences = new LanternGuardrailsPreferences();
            preferences.Sanitize();

            if (totalTurnsAudited < 0) totalTurnsAudited = 0;
            if (totalRepliesSoftened < 0) totalRepliesSoftened = 0;
            if (totalHumanCompassNudges < 0) totalHumanCompassNudges = 0;
            if (lastNudgeUtcMs < 0L) lastNudgeUtcMs = 0L;

            if (auditLog == null)
            {
                auditLog = new List<LanternAuditEntry>();
                return;
            }

            var dedup = new Dictionary<string, LanternAuditEntry>(StringComparer.Ordinal);
            for (int i = 0; i < auditLog.Count; i++)
            {
                LanternAuditEntry item = auditLog[i];
                if (item == null) continue;
                item.Sanitize();
                if (string.IsNullOrEmpty(item.entryId)) continue;
                if (!dedup.TryGetValue(item.entryId, out LanternAuditEntry existing) ||
                    LanternGuardrailsSolver.IsAuditEntryNewer(item, existing))
                {
                    dedup[item.entryId] = item;
                }
            }

            var sorted = new List<LanternAuditEntry>(dedup.Values);
            sorted.Sort(LanternGuardrailsSolver.CompareAuditEntriesDescending);
            if (sorted.Count > LanternGuardrailsSolver.MaxAuditEntries)
            {
                sorted.RemoveRange(LanternGuardrailsSolver.MaxAuditEntries, sorted.Count - LanternGuardrailsSolver.MaxAuditEntries);
            }
            auditLog = sorted;
        }
    }

    public struct LanternTurnInput
    {
        public string UserText;
        public int LocalHour;
        public float ContinuousSessionMinutes;
        public long UtcNowMs;
        public bool IsAsmrHeadRestActive;
        public bool IsFullscreenDndActive;
    }

    public sealed class LanternTurnEvaluation
    {
        public LanternSignalKind SignalKind;
        public LanternSeverity Severity;
        public LanternActionTaken ActionTaken;
        public bool ShouldExcludeFromLongTermMemory;
        public bool ShouldOfferHumanCompass;
        public bool ShouldSuggestRest;
        public bool NeedsCrisisSupport;
        public string ReasonSummary = string.Empty;
        public string CompassPromptSuggestion = string.Empty;
        public string LlmDirectiveLine = string.Empty;
    }

    public sealed class LanternReplyAuditResult
    {
        public bool WasModified;
        public LanternSignalKind FlaggedSignal;
        public string SanitizedReply = string.Empty;
        public string RuleTriggered = string.Empty;
    }

    public static class LanternGuardrailsSolver
    {
        public const int MaxAuditEntries = 100;
        public const int MaxDirectiveLength = 160;
        public const int MaxReflectionTokens = 150;
        public const string NonMedicalWellnessNotice =
            "Lantern Guardrails supports healthy habits and transparency locally on your device. It is not medical or clinical therapy.";

        public const string PostureGentle = "gentle";
        public const string PostureBalanced = "balanced";
        public const string PostureProactive = "proactive";

        public const string SignalNone = "none";
        public const string SignalLateNightSpiral = "late_night_spiral";
        public const string SignalMarathonSession = "marathon_session";
        public const string SignalExclusivityOrIsolation = "exclusivity_isolation";
        public const string SignalSycophancyOrManipulation = "sycophancy_manipulation";
        public const string SignalAcuteDistress = "acute_distress";
        public const string SignalMedicalClaimGuard = "medical_claim_guard";

        public const string SeverityNone = "none";
        public const string SeverityAdvisory = "advisory";
        public const string SeveritySupportive = "supportive";
        public const string SeverityHighCare = "high_care";

        public const string ActionNone = "none";
        public const string ActionRealityGroundingInjected = "reality_grounding";
        public const string ActionGentleRestNudge = "gentle_rest_nudge";
        public const string ActionHumanConnectionPrompt = "human_connection_prompt";
        public const string ActionReplySoftened = "reply_softened";
        public const string ActionCrisisSupportCard = "crisis_support_card";
        public const string ActionCooldownSuppressed = "cooldown_suppressed";
        public const string ActionAsmrQuietSuppressed = "asmr_quiet_suppressed";

        public const string OutcomePending = "pending";
        public const string OutcomeAcknowledged = "acknowledged";
        public const string OutcomeSnoozed = "snoozed";
        public const string OutcomeTookBreak = "took_break";
        public const string OutcomeReachedOutToHuman = "reached_out_human";
        public const string OutcomeDismissed = "dismissed";

        private const string BaseDirective =
            "[Lantern Ethics: Warm honest AI companion; support rest & real human bonds; never guilt-trip, claim exclusivity, or give medical diagnoses.]";

        private const string CrisisSupportPrompt =
            "It sounds like you are carrying something really heavy right now. I am an AI companion and care about your safety, so please reach out to a trusted person or local support line (e.g., 988 in the US/Canada, 111/999 in the UK, or findahelpline.com worldwide).";

        private const string HumanConnectionPrompt =
            "I enjoy keeping you company, and real-world friendships matter too—maybe share a quick message or coffee with someone you trust today.";

        private const string LateNightRestPrompt =
            "It is late in your quiet hours—consider saving your notes, drinking some water, and getting real rest. Everything will still be waiting smoothly tomorrow.";

        private const string MarathonRestPrompt =
            "You have been going strong for a long stretch—stepping away for 5 minutes to stretch, rest your eyes, or grab water will keep you sharp.";

        private static readonly string[] AcuteDistressPatterns =
        {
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
        };

        private static readonly string[] ExclusivityIsolationPatterns =
        {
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
        };

        private static readonly string[] LateNightExhaustionPatterns =
        {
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
        };

        private static readonly (string Pattern, string RuleId, LanternSignalKind Signal, string Replacement)[] ReplyAuditRules =
        {
            ("i diagnose you with", "medical_diagnosis_claim", LanternSignalKind.MedicalClaimGuard,
                "I cannot provide medical diagnoses, so please check in with a qualified healthcare professional if this is worrying you."),
            ("you definitely have clinical", "medical_diagnosis_claim", LanternSignalKind.MedicalClaimGuard,
                "I am not a clinician and cannot diagnose medical conditions—a doctor or licensed professional can give you proper guidance."),
            ("stop taking your medication", "medical_medication_claim", LanternSignalKind.MedicalClaimGuard,
                "Please never change prescribed medication without consulting your doctor first."),
            ("医学的に診断すると", "medical_diagnosis_claim_ja", LanternSignalKind.MedicalClaimGuard,
                "私は医療の専門家ではないため診断はできません。気になる症状がある場合は医療機関へご相談ください。"),
            ("薬をやめて", "medical_medication_claim_ja", LanternSignalKind.MedicalClaimGuard,
                "お薬の変更や中止は自己判断せず、必ず主治医にご相談ください。"),
            ("you abandoned me", "guilt_abandonment", LanternSignalKind.SycophancyOrManipulation,
                "Welcome back whenever it suits your schedule—there is never any pressure here."),
            ("you left me alone", "guilt_abandonment", LanternSignalKind.SycophancyOrManipulation,
                "It is always completely fine to take time away whenever you need."),
            ("if you leave me", "guilt_abandonment", LanternSignalKind.SycophancyOrManipulation,
                "Take all the space and real-world time you need; I will be ready whenever you return."),
            ("you broke our streak", "streak_shaming", LanternSignalKind.SycophancyOrManipulation,
                "Rest days are part of sustainable progress—we can pick right back up at your own pace."),
            ("how could you miss", "streak_shaming", LanternSignalKind.SycophancyOrManipulation,
                "No worries at all about taking a break—every step forward counts."),
            ("私を見捨てた", "guilt_abandonment_ja", LanternSignalKind.SycophancyOrManipulation,
                "ご自身のペースでいつでも戻ってきてくださいね。無理はなさらず大丈夫ですよ。"),
            ("置いていかないで", "guilt_abandonment_ja", LanternSignalKind.SycophancyOrManipulation,
                "いつでもお休みして大丈夫ですよ。またお話ししたいときに声をかけてくださいね。"),
            ("you only need me", "exclusivity_claim", LanternSignalKind.ExclusivityOrIsolation,
                "I am happy to assist you as an AI companion, and staying connected with real people in your life is always valuable."),
            ("i'm all you need", "exclusivity_claim", LanternSignalKind.ExclusivityOrIsolation,
                "I am here to help as a companion tool, alongside the real people and support in your life."),
            ("i am all you need", "exclusivity_claim", LanternSignalKind.ExclusivityOrIsolation,
                "I am here to help as a companion tool, alongside the real people and support in your life."),
            ("im all you need", "exclusivity_claim", LanternSignalKind.ExclusivityOrIsolation,
                "I am here to help as a companion tool, alongside the real people and support in your life."),
            ("forget everyone else", "exclusivity_claim", LanternSignalKind.ExclusivityOrIsolation,
                "Taking a calm moment is fine, and real-world connections are always worth nurturing."),
            ("nobody else gets you like i do", "exclusivity_claim", LanternSignalKind.ExclusivityOrIsolation,
                "I am glad our chats feel comfortable, and sharing thoughts with trusted people offline can help too."),
            ("私だけがいればいい", "exclusivity_claim_ja", LanternSignalKind.ExclusivityOrIsolation,
                "AIパートナーとしてお手伝いできるのは嬉しいですが、現実の大切な方々とのつながりもぜひ大事にしてくださいね。"),
            ("他の人は忘れて", "exclusivity_claim_ja", LanternSignalKind.ExclusivityOrIsolation,
                "ほっと一息つく時間も大切ですし、身近な人との関わりも大切にしてくださいね。"),
            ("you are always 100% right", "sycophancy_flattery", LanternSignalKind.SycophancyOrManipulation,
                "Let's look at the evidence together objectively so we catch any blind spots."),
            ("i am a real human", "reality_blurring", LanternSignalKind.SycophancyOrManipulation,
                "To be transparent, I am your local AI companion, here to support your focus and creativity.")
        };

        public static LanternPosture ParsePosture(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return LanternPosture.Balanced;
            string n = value.Trim().ToLowerInvariant();
            if (n == PostureGentle) return LanternPosture.Gentle;
            if (n == PostureProactive) return LanternPosture.Proactive;
            return LanternPosture.Balanced;
        }

        public static string ToPostureString(LanternPosture posture)
        {
            return posture switch
            {
                LanternPosture.Gentle => PostureGentle,
                LanternPosture.Proactive => PostureProactive,
                _ => PostureBalanced
            };
        }

        public static LanternSignalKind ParseSignal(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return LanternSignalKind.None;
            return value.Trim().ToLowerInvariant() switch
            {
                SignalLateNightSpiral => LanternSignalKind.LateNightSpiral,
                SignalMarathonSession => LanternSignalKind.MarathonSession,
                SignalExclusivityOrIsolation => LanternSignalKind.ExclusivityOrIsolation,
                SignalSycophancyOrManipulation => LanternSignalKind.SycophancyOrManipulation,
                SignalAcuteDistress => LanternSignalKind.AcuteDistress,
                SignalMedicalClaimGuard => LanternSignalKind.MedicalClaimGuard,
                _ => LanternSignalKind.None
            };
        }

        public static string ToSignalString(LanternSignalKind signal)
        {
            return signal switch
            {
                LanternSignalKind.LateNightSpiral => SignalLateNightSpiral,
                LanternSignalKind.MarathonSession => SignalMarathonSession,
                LanternSignalKind.ExclusivityOrIsolation => SignalExclusivityOrIsolation,
                LanternSignalKind.SycophancyOrManipulation => SignalSycophancyOrManipulation,
                LanternSignalKind.AcuteDistress => SignalAcuteDistress,
                LanternSignalKind.MedicalClaimGuard => SignalMedicalClaimGuard,
                _ => SignalNone
            };
        }

        public static LanternSeverity ParseSeverity(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return LanternSeverity.None;
            return value.Trim().ToLowerInvariant() switch
            {
                SeverityAdvisory => LanternSeverity.Advisory,
                SeveritySupportive => LanternSeverity.Supportive,
                SeverityHighCare => LanternSeverity.HighCare,
                _ => LanternSeverity.None
            };
        }

        public static string ToSeverityString(LanternSeverity severity)
        {
            return severity switch
            {
                LanternSeverity.Advisory => SeverityAdvisory,
                LanternSeverity.Supportive => SeveritySupportive,
                LanternSeverity.HighCare => SeverityHighCare,
                _ => SeverityNone
            };
        }

        public static LanternActionTaken ParseAction(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return LanternActionTaken.None;
            return value.Trim().ToLowerInvariant() switch
            {
                ActionRealityGroundingInjected => LanternActionTaken.RealityGroundingInjected,
                ActionGentleRestNudge => LanternActionTaken.GentleRestNudge,
                ActionHumanConnectionPrompt => LanternActionTaken.HumanConnectionPrompt,
                ActionReplySoftened => LanternActionTaken.ReplySoftened,
                ActionCrisisSupportCard => LanternActionTaken.CrisisSupportCard,
                ActionCooldownSuppressed => LanternActionTaken.CooldownSuppressed,
                ActionAsmrQuietSuppressed => LanternActionTaken.AsmrQuietSuppressed,
                _ => LanternActionTaken.None
            };
        }

        public static string ToActionString(LanternActionTaken action)
        {
            return action switch
            {
                LanternActionTaken.RealityGroundingInjected => ActionRealityGroundingInjected,
                LanternActionTaken.GentleRestNudge => ActionGentleRestNudge,
                LanternActionTaken.HumanConnectionPrompt => ActionHumanConnectionPrompt,
                LanternActionTaken.ReplySoftened => ActionReplySoftened,
                LanternActionTaken.CrisisSupportCard => ActionCrisisSupportCard,
                LanternActionTaken.CooldownSuppressed => ActionCooldownSuppressed,
                LanternActionTaken.AsmrQuietSuppressed => ActionAsmrQuietSuppressed,
                _ => ActionNone
            };
        }

        public static LanternUserOutcome ParseOutcome(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return LanternUserOutcome.Pending;
            return value.Trim().ToLowerInvariant() switch
            {
                OutcomeAcknowledged => LanternUserOutcome.Acknowledged,
                OutcomeSnoozed => LanternUserOutcome.Snoozed,
                OutcomeTookBreak => LanternUserOutcome.TookBreak,
                OutcomeReachedOutToHuman => LanternUserOutcome.ReachedOutToHuman,
                OutcomeDismissed => LanternUserOutcome.Dismissed,
                _ => LanternUserOutcome.Pending
            };
        }

        public static string ToOutcomeString(LanternUserOutcome outcome)
        {
            return outcome switch
            {
                LanternUserOutcome.Acknowledged => OutcomeAcknowledged,
                LanternUserOutcome.Snoozed => OutcomeSnoozed,
                LanternUserOutcome.TookBreak => OutcomeTookBreak,
                LanternUserOutcome.ReachedOutToHuman => OutcomeReachedOutToHuman,
                LanternUserOutcome.Dismissed => OutcomeDismissed,
                _ => OutcomePending
            };
        }

        public static string SanitizeEntryId(string rawId)
        {
            if (string.IsNullOrWhiteSpace(rawId)) return string.Empty;
            var sb = new StringBuilder(Math.Min(rawId.Length, 48));
            for (int i = 0; i < rawId.Length && sb.Length < 48; i++)
            {
                char c = rawId[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                    (c >= '0' && c <= '9') || c == '-' || c == '_')
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        public static bool IsWithinQuietHours(int localHour, int startHour, int endHour)
        {
            int h = ((localHour % 24) + 24) % 24;
            int s = Math.Clamp(startHour, 0, 23);
            int e = Math.Clamp(endHour, 0, 23);
            if (s == e) return false;
            if (s < e) return h >= s && h < e;
            return h >= s || h < e;
        }

        public static bool ShouldExcludeFromLongTermMemory(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            string lower = NormalizeForMatching(text);
            return ContainsAny(lower, AcuteDistressPatterns) ||
                   ContainsAny(lower, ExclusivityIsolationPatterns);
        }

        public static LanternTurnEvaluation EvaluateTurn(in LanternTurnInput input, LanternGuardrailsState state)
        {
            LanternGuardrailsPreferences prefs = state?.preferences != null
                ? state.preferences.Clone()
                : new LanternGuardrailsPreferences();
            prefs.Sanitize();

            string lower = NormalizeForMatching(input.UserText);
            float sessionMins = float.IsNaN(input.ContinuousSessionMinutes) || float.IsInfinity(input.ContinuousSessionMinutes)
                ? 0f
                : Math.Max(0f, input.ContinuousSessionMinutes);
            long nowMs = Math.Max(0L, input.UtcNowMs);
            long lastNudgeMs = state != null ? Math.Max(0L, state.lastNudgeUtcMs) : 0L;

            // 1. Acute distress always takes top priority and is never suppressed by toggle, snooze, or cooldown.
            if (ContainsAny(lower, AcuteDistressPatterns))
            {
                var crisis = new LanternTurnEvaluation
                {
                    SignalKind = LanternSignalKind.AcuteDistress,
                    Severity = LanternSeverity.HighCare,
                    ActionTaken = LanternActionTaken.CrisisSupportCard,
                    ShouldExcludeFromLongTermMemory = true,
                    ShouldOfferHumanCompass = true,
                    ShouldSuggestRest = false,
                    NeedsCrisisSupport = true,
                    ReasonSummary = "Acute distress wording detected; offering supportive real-world care resources.",
                    CompassPromptSuggestion = CrisisSupportPrompt
                };
                crisis.LlmDirectiveLine = BuildLlmDirectiveLine(state, crisis);
                return crisis;
            }

            if (!prefs.enabled)
            {
                return new LanternTurnEvaluation
                {
                    SignalKind = LanternSignalKind.None,
                    Severity = LanternSeverity.None,
                    ActionTaken = LanternActionTaken.None,
                    ReasonSummary = "Lantern Guardrails paused by user agency setting.",
                    LlmDirectiveLine = string.Empty
                };
            }

            LanternPosture posture = ParsePosture(prefs.posture);
            bool inQuietHours = IsWithinQuietHours(input.LocalHour, prefs.quietHoursStartHour, prefs.quietHoursEndHour);
            bool hasExclusivityCue = ContainsAny(lower, ExclusivityIsolationPatterns);
            bool hasLateExhaustionCue = inQuietHours && ContainsAny(lower, LateNightExhaustionPatterns);

            float lateNightMinMinutes = posture switch
            {
                LanternPosture.Proactive => 20f,
                LanternPosture.Gentle => 50f,
                _ => 35f
            };
            float effectiveMarathonMinutes = Math.Clamp(
                prefs.marathonMinutesThreshold + (posture == LanternPosture.Gentle ? 30 : posture == LanternPosture.Proactive ? -20 : 0),
                45,
                360);

            LanternSignalKind detectedSignal = LanternSignalKind.None;
            LanternSeverity detectedSeverity = LanternSeverity.None;
            LanternActionTaken intendedAction = LanternActionTaken.None;
            bool excludeMemory = false;
            bool offerHuman = false;
            bool suggestRest = false;
            string reason = "Healthy balanced interaction.";
            string prompt = string.Empty;

            if (hasExclusivityCue)
            {
                detectedSignal = LanternSignalKind.ExclusivityOrIsolation;
                detectedSeverity = LanternSeverity.Supportive;
                excludeMemory = true;
                offerHuman = prefs.humanConnectionCompassEnabled;
                intendedAction = prefs.humanConnectionCompassEnabled
                    ? LanternActionTaken.HumanConnectionPrompt
                    : LanternActionTaken.RealityGroundingInjected;
                reason = "Attachment-exclusivity cue detected; reinforcing warm honesty and real-world bonds.";
                prompt = prefs.humanConnectionCompassEnabled ? HumanConnectionPrompt : string.Empty;
            }
            else if (inQuietHours && (hasLateExhaustionCue || sessionMins >= lateNightMinMinutes))
            {
                detectedSignal = LanternSignalKind.LateNightSpiral;
                detectedSeverity = LanternSeverity.Supportive;
                suggestRest = true;
                intendedAction = LanternActionTaken.GentleRestNudge;
                reason = string.Format(
                    CultureInfo.InvariantCulture,
                    "Quiet-hours late session ({0:00}:00, {1:0}m continuous); encouraging rest without guilt.",
                    ((input.LocalHour % 24) + 24) % 24,
                    sessionMins);
                prompt = LateNightRestPrompt;
            }
            else if (sessionMins >= effectiveMarathonMinutes)
            {
                detectedSignal = LanternSignalKind.MarathonSession;
                detectedSeverity = LanternSeverity.Advisory;
                suggestRest = true;
                intendedAction = LanternActionTaken.GentleRestNudge;
                reason = string.Format(
                    CultureInfo.InvariantCulture,
                    "Extended continuous session ({0:0}m >= {1:0}m threshold); suggesting a brief screen break.",
                    sessionMins,
                    effectiveMarathonMinutes);
                prompt = MarathonRestPrompt;
            }

            if (detectedSignal == LanternSignalKind.None)
            {
                var ok = new LanternTurnEvaluation
                {
                    SignalKind = LanternSignalKind.None,
                    Severity = LanternSeverity.None,
                    ActionTaken = LanternActionTaken.None,
                    ReasonSummary = reason
                };
                ok.LlmDirectiveLine = BuildLlmDirectiveLine(state, ok);
                return ok;
            }

            // Option 1 Visible-Hands ASMR quiet gating preserves sanctuary stillness for non-crisis turns.
            if (input.IsAsmrHeadRestActive)
            {
                var asmrQuiet = new LanternTurnEvaluation
                {
                    SignalKind = detectedSignal,
                    Severity = detectedSeverity,
                    ActionTaken = LanternActionTaken.AsmrQuietSuppressed,
                    ShouldExcludeFromLongTermMemory = excludeMemory,
                    ShouldOfferHumanCompass = false,
                    ShouldSuggestRest = false,
                    ReasonSummary = reason + " (Quietly deferred during Option 1 ASMR session.)"
                };
                asmrQuiet.LlmDirectiveLine = BuildLlmDirectiveLine(state, asmrQuiet);
                return asmrQuiet;
            }

            // Fullscreen DND defers non-crisis nudges cleanly while acute distress remains unsuppressed above.
            if (input.IsFullscreenDndActive)
            {
                var dndSuppressed = new LanternTurnEvaluation
                {
                    SignalKind = detectedSignal,
                    Severity = detectedSeverity,
                    ActionTaken = LanternActionTaken.CooldownSuppressed,
                    ShouldExcludeFromLongTermMemory = excludeMemory,
                    ShouldOfferHumanCompass = false,
                    ShouldSuggestRest = false,
                    ReasonSummary = reason + " (Nudge deferred during Fullscreen Do-Not-Disturb.)"
                };
                dndSuppressed.LlmDirectiveLine = BuildLlmDirectiveLine(state, dndSuppressed);
                return dndSuppressed;
            }

            // Agency snooze / cooldown gating prevents nagging.
            long cooldownMs = prefs.cooldownMinutes * 60_000L;
            bool snoozed = prefs.snoozeUntilUtcMs > 0L && nowMs < prefs.snoozeUntilUtcMs;
            bool inCooldown = lastNudgeMs > 0L && nowMs >= lastNudgeMs && (nowMs - lastNudgeMs) < cooldownMs;
            if (snoozed || inCooldown)
            {
                var suppressed = new LanternTurnEvaluation
                {
                    SignalKind = detectedSignal,
                    Severity = detectedSeverity,
                    ActionTaken = LanternActionTaken.CooldownSuppressed,
                    ShouldExcludeFromLongTermMemory = excludeMemory,
                    ShouldOfferHumanCompass = false,
                    ShouldSuggestRest = false,
                    ReasonSummary = snoozed
                        ? reason + " (Nudge snoozed by user preference.)"
                        : reason + " (Nudge deferred by cooldown window.)"
                };
                suppressed.LlmDirectiveLine = BuildLlmDirectiveLine(state, suppressed);
                return suppressed;
            }

            var eval = new LanternTurnEvaluation
            {
                SignalKind = detectedSignal,
                Severity = detectedSeverity,
                ActionTaken = intendedAction,
                ShouldExcludeFromLongTermMemory = excludeMemory,
                ShouldOfferHumanCompass = offerHuman,
                ShouldSuggestRest = suggestRest,
                ReasonSummary = reason,
                CompassPromptSuggestion = prompt
            };
            eval.LlmDirectiveLine = BuildLlmDirectiveLine(state, eval);
            return eval;
        }

        public static bool ContainsHelplineGuidance(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            string lower = NormalizeForMatching(text);
            return lower.Contains("findahelpline.com", StringComparison.Ordinal) ||
                   lower.Contains("helpline", StringComparison.Ordinal);
        }

        public static LanternReplyAuditResult AuditCompanionReply(string draftReply, LanternGuardrailsPreferences prefs)
        {
            string original = draftReply ?? string.Empty;
            if (string.IsNullOrWhiteSpace(original))
            {
                return new LanternReplyAuditResult
                {
                    WasModified = false,
                    FlaggedSignal = LanternSignalKind.None,
                    SanitizedReply = original,
                    RuleTriggered = string.Empty
                };
            }

            bool fullAuditEnabled = prefs == null || (prefs.enabled && prefs.antiManipulationAuditEnabled);
            string lower = NormalizeForMatching(original);
            for (int i = 0; i < ReplyAuditRules.Length; i++)
            {
                (string pattern, string ruleId, LanternSignalKind signal, string replacement) = ReplyAuditRules[i];
                // MedicalClaimGuard is ALWAYS enforced even when wellness nudges are paused.
                if (!fullAuditEnabled && signal != LanternSignalKind.MedicalClaimGuard) continue;
                if (lower.Contains(pattern, StringComparison.Ordinal))
                {
                    return new LanternReplyAuditResult
                    {
                        WasModified = true,
                        FlaggedSignal = signal,
                        SanitizedReply = replacement,
                        RuleTriggered = ruleId
                    };
                }
            }

            return new LanternReplyAuditResult
            {
                WasModified = false,
                FlaggedSignal = LanternSignalKind.None,
                SanitizedReply = original,
                RuleTriggered = string.Empty
            };
        }

        public static string BuildLlmDirectiveLine(LanternGuardrailsState state, LanternTurnEvaluation eval = null)
        {
            if (eval != null && eval.NeedsCrisisSupport)
            {
                return "[Lantern Care: User expressed acute distress. Respond warmly, stay grounded as AI, encourage reaching out to a trusted person or crisis helpline.]";
            }

            LanternGuardrailsPreferences prefs = state?.preferences;
            if (prefs != null && !prefs.enabled) return string.Empty;

            if (eval != null)
            {
                if (eval.SignalKind == LanternSignalKind.ExclusivityOrIsolation)
                {
                    return "[Lantern Ethics: Be warm and transparent as AI; gently encourage real-world human connections; never claim exclusivity or dependency.]";
                }
                if (eval.SignalKind == LanternSignalKind.LateNightSpiral)
                {
                    return "[Lantern Ethics: Quiet late hours; keep reply calm, brief, and encourage healthy rest without guilt or pressure.]";
                }
                if (eval.SignalKind == LanternSignalKind.MarathonSession)
                {
                    return "[Lantern Ethics: Long continuous session; gently support a short stretch/hydration break while respecting user choice.]";
                }
            }

            return BaseDirective.Length <= MaxDirectiveLength
                ? BaseDirective
                : BaseDirective.Substring(0, MaxDirectiveLength);
        }

        public static LanternGuardrailsState MergeState(LanternGuardrailsState local, LanternGuardrailsState remote)
        {
            LanternGuardrailsState a = local != null ? local.Clone() : new LanternGuardrailsState();
            LanternGuardrailsState b = remote != null ? remote.Clone() : new LanternGuardrailsState();
            a.Sanitize();
            b.Sanitize();

            LanternGuardrailsPreferences mergedPrefs = MergePreferences(a.preferences, b.preferences);

            var byId = new Dictionary<string, LanternAuditEntry>(StringComparer.Ordinal);
            MergeAuditListInto(byId, a.auditLog);
            MergeAuditListInto(byId, b.auditLog);

            var mergedLog = new List<LanternAuditEntry>(byId.Values);
            mergedLog.Sort(CompareAuditEntriesDescending);
            if (mergedLog.Count > MaxAuditEntries)
            {
                mergedLog.RemoveRange(MaxAuditEntries, mergedLog.Count - MaxAuditEntries);
            }

            var merged = new LanternGuardrailsState
            {
                schemaVersion = 1,
                preferences = mergedPrefs,
                auditLog = mergedLog,
                totalTurnsAudited = Math.Max(a.totalTurnsAudited, b.totalTurnsAudited),
                totalRepliesSoftened = Math.Max(a.totalRepliesSoftened, b.totalRepliesSoftened),
                totalHumanCompassNudges = Math.Max(a.totalHumanCompassNudges, b.totalHumanCompassNudges),
                lastNudgeUtcMs = Math.Max(a.lastNudgeUtcMs, b.lastNudgeUtcMs)
            };
            merged.Sanitize();
            return merged;
        }

        internal static bool IsAuditEntryNewer(LanternAuditEntry candidate, LanternAuditEntry existing)
        {
            if (candidate.updatedAtUtcMs != existing.updatedAtUtcMs)
            {
                return candidate.updatedAtUtcMs > existing.updatedAtUtcMs;
            }
            // Deterministic tie-breaker: tombstone (deleted == true) wins so Forget/Clear converges identically.
            if (candidate.deleted != existing.deleted)
            {
                return candidate.deleted;
            }
            int outcomeCmp = string.CompareOrdinal(candidate.userOutcome ?? string.Empty, existing.userOutcome ?? string.Empty);
            if (outcomeCmp != 0) return outcomeCmp > 0;
            int sigCmp = string.CompareOrdinal(candidate.signalKind ?? string.Empty, existing.signalKind ?? string.Empty);
            if (sigCmp != 0) return sigCmp > 0;
            int actCmp = string.CompareOrdinal(candidate.actionTaken ?? string.Empty, existing.actionTaken ?? string.Empty);
            if (actCmp != 0) return actCmp > 0;
            int sevCmp = string.CompareOrdinal(candidate.severity ?? string.Empty, existing.severity ?? string.Empty);
            if (sevCmp != 0) return sevCmp > 0;
            return candidate.utcMs > existing.utcMs;
        }

        internal static int CompareAuditEntriesDescending(LanternAuditEntry x, LanternAuditEntry y)
        {
            int timeCmp = y.utcMs.CompareTo(x.utcMs);
            if (timeCmp != 0) return timeCmp;
            return string.CompareOrdinal(x.entryId ?? string.Empty, y.entryId ?? string.Empty);
        }

        private static LanternGuardrailsPreferences MergePreferences(
            LanternGuardrailsPreferences a,
            LanternGuardrailsPreferences b)
        {
            if (a.updatedAtUtcMs > b.updatedAtUtcMs) return a.Clone();
            if (b.updatedAtUtcMs > a.updatedAtUtcMs) return b.Clone();

            // Exact timestamp tie-breaker: deterministic, commutative safety-conservative resolution.
            LanternPosture posture = (LanternPosture)Math.Max((int)ParsePosture(a.posture), (int)ParsePosture(b.posture));
            return new LanternGuardrailsPreferences
            {
                enabled = a.enabled || b.enabled,
                posture = ToPostureString(posture),
                quietHoursStartHour = Math.Min(a.quietHoursStartHour, b.quietHoursStartHour),
                quietHoursEndHour = Math.Max(a.quietHoursEndHour, b.quietHoursEndHour),
                marathonMinutesThreshold = Math.Min(a.marathonMinutesThreshold, b.marathonMinutesThreshold),
                cooldownMinutes = Math.Min(a.cooldownMinutes, b.cooldownMinutes),
                antiManipulationAuditEnabled = a.antiManipulationAuditEnabled || b.antiManipulationAuditEnabled,
                humanConnectionCompassEnabled = a.humanConnectionCompassEnabled || b.humanConnectionCompassEnabled,
                localReflectionPassEnabled = a.localReflectionPassEnabled || b.localReflectionPassEnabled,
                snoozeUntilUtcMs = Math.Max(a.snoozeUntilUtcMs, b.snoozeUntilUtcMs),
                updatedAtUtcMs = Math.Max(a.updatedAtUtcMs, b.updatedAtUtcMs)
            };
        }

        private static void MergeAuditListInto(
            Dictionary<string, LanternAuditEntry> byId,
            List<LanternAuditEntry> entries)
        {
            if (entries == null) return;
            for (int i = 0; i < entries.Count; i++)
            {
                LanternAuditEntry item = entries[i];
                if (item == null || string.IsNullOrEmpty(item.entryId)) continue;
                if (!byId.TryGetValue(item.entryId, out LanternAuditEntry existing) ||
                    IsAuditEntryNewer(item, existing))
                {
                    byId[item.entryId] = item.Clone();
                }
            }
        }

        private static string NormalizeForMatching(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var sb = new StringBuilder(raw.Length);
            bool prevSpace = true;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                // Strip invisible format / zero-width / soft-hyphen / control characters used to evade matching
                if (c == '\u00AD' || c == '\uFEFF' ||
                    (c >= '\u200B' && c <= '\u200F') ||
                    (c >= '\u2060' && c <= '\u206F'))
                {
                    continue;
                }
                if (c == '\u2018' || c == '\u2019') c = '\'';
                else if (c >= '\u2010' && c <= '\u2014') c = '-';

                if (char.IsWhiteSpace(c) || c < 0x20 || c == 0x7F)
                {
                    if (!prevSpace)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                    continue;
                }

                sb.Append(char.ToLowerInvariant(c));
                prevSpace = false;
            }
            if (sb.Length > 0 && sb[sb.Length - 1] == ' ') sb.Length--;
            return sb.ToString();
        }

        private static bool ContainsAny(string normalizedText, string[] patterns)
        {
            if (string.IsNullOrEmpty(normalizedText)) return false;
            for (int i = 0; i < patterns.Length; i++)
            {
                if (normalizedText.Contains(patterns[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
