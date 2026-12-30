using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Feature #14 (C2) — Deep-Work Flow Guardian ("Flow Shield", Live Score &amp; Ambient Hearth).
    /// Pure deterministic C# contracts shared by Unity Desktop &amp; Studio, mirrored 1:1 in
    /// Android <c>DeepWorkFlowGuardianEngine.kt</c> and validated against
    /// <c>tests/golden/c2_flow_guardian_vectors.json</c>.
    ///
    /// Security &amp; Privacy Guarantees:
    /// - Strictly DISARMED on every boot (armed state is never persisted as true on disk).
    /// - Fail-closed app allowlist layered strictly AFTER sensitive-window / elevated-process blocklist.
    /// - Window titles, git paths, and calendar subjects are NEVER persisted or exported to widgets/LAN.
    /// - Cel-safe lighting warmth strictly clamped to &lt;= +/-18%; Ambient Hearth strictly &lt;= 10 Hz.
    /// - Option 1 Visible-Hands ASMR, Dance, live speech, Fullscreen DND, and ColdHibernation always take priority.
    /// </summary>
    public enum FlowGuardianState
    {
        Disarmed = 0,
        Monitoring = 1,
        FlowShielded = 2,
        CalmRecovery = 3
    }

    public enum FlowManualOverride
    {
        None = 0,
        ForceShield = 1,
        ForceCalmRecovery = 2
    }

    public enum FlowAppCategory
    {
        BlockedSensitive = 0,
        Unallowlisted = 1,
        Ide = 2,
        Engine = 3,
        Docs = 4,
        Terminal = 5,
        CustomAllowlisted = 6
    }

    public readonly struct FlowAppFilterResult
    {
        public readonly bool IsAllowed;
        public readonly bool IsBlockedSensitive;
        public readonly FlowAppCategory Category;
        public readonly string NormalizedProcess;
        public readonly string Reason;

        public FlowAppFilterResult(
            bool isAllowed,
            bool isBlockedSensitive,
            FlowAppCategory category,
            string normalizedProcess,
            string reason)
        {
            IsAllowed = isAllowed;
            IsBlockedSensitive = isBlockedSensitive;
            Category = category;
            NormalizedProcess = normalizedProcess ?? string.Empty;
            Reason = reason ?? string.Empty;
        }
    }

    /// <summary>
    /// Persisted preferences ONLY. Zero window titles, zero repo paths, zero calendar text.
    /// Armed state is intentionally excluded from persistence so C2 ALWAYS boots disarmed.
    /// </summary>
    [Serializable]
    public sealed class FlowGuardianPreferences
    {
        public const int MaxAllowedProcesses = 32;

        public int schemaVersion = 1;
        public List<string> allowedProcesses = CreateDefaultAllowlist();
        public bool useGitBuildLogsConsent = false;
        public bool useCalendarConsent = false;
        public bool useGentleSenseFatigue = true;
        public bool autoSipTeaOnRecovery = true;
        public bool autoSoftenSoundscape = true;
        public bool ambientHearthEnabled = false;
        public string ambientHearthHost = string.Empty;
        public int ambientHearthPort = 443;
        public string ambientHearthPinnedCertSha256 = string.Empty;
        public long updatedAtUtcMs = 0L;

        public static List<string> CreateDefaultAllowlist()
        {
            return new List<string>
            {
                "code.exe",
                "devenv.exe",
                "idea64.exe",
                "unity.exe",
                "obsidian.exe",
                "rider64.exe",
                "windowsterminal.exe"
            };
        }

        public FlowGuardianPreferences Clone()
        {
            var copy = new FlowGuardianPreferences
            {
                schemaVersion = schemaVersion,
                allowedProcesses = new List<string>(),
                useGitBuildLogsConsent = useGitBuildLogsConsent,
                useCalendarConsent = useCalendarConsent,
                useGentleSenseFatigue = useGentleSenseFatigue,
                autoSipTeaOnRecovery = autoSipTeaOnRecovery,
                autoSoftenSoundscape = autoSoftenSoundscape,
                ambientHearthEnabled = ambientHearthEnabled,
                ambientHearthHost = ambientHearthHost ?? string.Empty,
                ambientHearthPort = ambientHearthPort,
                ambientHearthPinnedCertSha256 = ambientHearthPinnedCertSha256 ?? string.Empty,
                updatedAtUtcMs = updatedAtUtcMs
            };
            if (allowedProcesses != null)
            {
                for (int i = 0; i < allowedProcesses.Count; i++)
                {
                    copy.allowedProcesses.Add(allowedProcesses[i]);
                }
            }
            return copy;
        }

        public void Sanitize()
        {
            schemaVersion = 1;
            var cleaned = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (allowedProcesses != null)
            {
                for (int i = 0; i < allowedProcesses.Count && cleaned.Count < MaxAllowedProcesses; i++)
                {
                    string rawEntry = allowedProcesses[i];
                    if (FlowAppAllowlistFilter.MatchesSensitiveToken(rawEntry)) continue;
                    string norm = FlowAppAllowlistFilter.NormalizeProcessName(rawEntry);
                    if (string.IsNullOrEmpty(norm)) continue;
                    if (FlowAppAllowlistFilter.MatchesSensitiveToken(norm)) continue;
                    if (seen.Add(norm))
                    {
                        cleaned.Add(norm);
                    }
                }
            }
            allowedProcesses = cleaned;
            ambientHearthHost = (ambientHearthHost ?? string.Empty).Trim();
            if (ambientHearthHost.Length > 64) ambientHearthHost = ambientHearthHost.Substring(0, 64);
            ambientHearthPort = Math.Clamp(ambientHearthPort <= 0 ? 443 : ambientHearthPort, 1, 65535);
            ambientHearthPinnedCertSha256 = TryNormalizeSha256Pin(ambientHearthPinnedCertSha256, out string normPin)
                ? normPin
                : string.Empty;
            if (updatedAtUtcMs < 0L) updatedAtUtcMs = 0L;
        }

        /// <summary>
        /// Validates and normalizes an optional SHA-256 leaf certificate pin.
        /// Empty/whitespace returns (true, ""); valid 64-hex (with optional ':') returns (true, lowercase64);
        /// malformed non-empty strings return (false, "") so callers fail closed.
        /// </summary>
        public static bool TryNormalizeSha256Pin(string raw, out string normalized)
        {
            normalized = string.Empty;
            if (string.IsNullOrWhiteSpace(raw)) return true;
            string s = raw.Trim().Replace(":", string.Empty).ToLowerInvariant();
            if (s.Length != 64) return false;
            for (int i = 0; i < 64; i++)
            {
                char c = s[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!hex) return false;
            }
            normalized = s;
            return true;
        }
    }

    /// <summary>
    /// Strict fail-closed allowlist layered AFTER mandatory sensitive-window / elevated-process blocking.
    /// Window titles are inspected solely for sensitive-token rejection and NEVER returned or stored.
    /// </summary>
    public static class FlowAppAllowlistFilter
    {
        public static readonly string[] SensitiveTokens =
        {
            "1password", "bitwarden", "keepass", "dashlane", "proton pass", "lastpass", "nordpass",
            "credential", "keychain", "incognito", "inprivate", "private browsing", "private window",
            "tor browser", "password", "sign in", "login", "2fa", "otp", "bank", "checkout",
            "metamask", "ledger", "signal", "authenticator", "windows security"
        };

        public static string NormalizeProcessName(string rawProcess)
        {
            if (string.IsNullOrWhiteSpace(rawProcess)) return string.Empty;
            string trimmed = rawProcess.Trim().Replace('\\', '/');
            int slash = trimmed.LastIndexOf('/');
            string baseName = slash >= 0 ? trimmed.Substring(slash + 1) : trimmed;
            baseName = baseName.Trim().ToLowerInvariant();
            if (baseName.Length == 0 || baseName.Length > 48) return string.Empty;
            for (int i = 0; i < baseName.Length; i++)
            {
                char c = baseName[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-';
                if (!ok) return string.Empty;
            }
            return baseName;
        }

        public static string NormalizeSensitiveScanText(string rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText)) return string.Empty;
            string kc = rawText.Normalize(NormalizationForm.FormKC);
            var sb = new StringBuilder(kc.Length);
            bool prevSpace = false;
            for (int i = 0; i < kc.Length; i++)
            {
                char c = kc[i];
                UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
                if (cat == UnicodeCategory.Format || cat == UnicodeCategory.Control) continue;
                if (char.IsWhiteSpace(c))
                {
                    if (!prevSpace && sb.Length > 0)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                    continue;
                }
                sb.Append(c);
                prevSpace = false;
            }
            return sb.ToString();
        }

        public static bool MatchesSensitiveToken(string rawText)
        {
            string normalized = NormalizeSensitiveScanText(rawText);
            if (normalized.Length == 0) return false;
            for (int i = 0; i < SensitiveTokens.Length; i++)
            {
                if (normalized.IndexOf(SensitiveTokens[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        public static FlowAppFilterResult Evaluate(
            string windowTitle,
            string processName,
            bool isProtectedOrElevatedProcess,
            IReadOnlyList<string> allowedProcesses)
        {
            // 1. Mandatory sensitive/protected block ALWAYS overrides any user allowlist entry.
            if (isProtectedOrElevatedProcess)
            {
                return new FlowAppFilterResult(
                    false,
                    true,
                    FlowAppCategory.BlockedSensitive,
                    string.Empty,
                    "Blocked elevated or protected process.");
            }
            if (MatchesSensitiveToken(windowTitle) || MatchesSensitiveToken(processName))
            {
                return new FlowAppFilterResult(
                    false,
                    true,
                    FlowAppCategory.BlockedSensitive,
                    string.Empty,
                    "Blocked sensitive window or process.");
            }

            // 2. Strict fail-closed allowlist: unknown/unapproved processes are denied cleanly.
            string norm = NormalizeProcessName(processName);
            if (string.IsNullOrEmpty(norm) || allowedProcesses == null || allowedProcesses.Count == 0)
            {
                return new FlowAppFilterResult(
                    false,
                    false,
                    FlowAppCategory.Unallowlisted,
                    string.Empty,
                    "Process is not on the Flow Guardian allowlist.");
            }

            bool matched = false;
            for (int i = 0; i < allowedProcesses.Count; i++)
            {
                string entry = NormalizeProcessName(allowedProcesses[i]);
                if (!string.IsNullOrEmpty(entry) && string.Equals(entry, norm, StringComparison.OrdinalIgnoreCase))
                {
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                return new FlowAppFilterResult(
                    false,
                    false,
                    FlowAppCategory.Unallowlisted,
                    string.Empty,
                    "Process is not on the Flow Guardian allowlist.");
            }

            FlowAppCategory cat = ClassifyAllowlistedProcess(norm);
            return new FlowAppFilterResult(true, false, cat, norm, "Allowlisted workspace process.");
        }

        private static FlowAppCategory ClassifyAllowlistedProcess(string normProc)
        {
            switch (normProc)
            {
                case "code.exe":
                case "devenv.exe":
                case "idea64.exe":
                case "rider64.exe":
                case "pycharm64.exe":
                case "studio64.exe":
                case "cursor.exe":
                    return FlowAppCategory.Ide;
                case "unity.exe":
                case "blender.exe":
                case "unrealeditor.exe":
                    return FlowAppCategory.Engine;
                case "obsidian.exe":
                case "notion.exe":
                case "winword.exe":
                    return FlowAppCategory.Docs;
                case "windowsterminal.exe":
                case "powershell.exe":
                case "pwsh.exe":
                case "cmd.exe":
                    return FlowAppCategory.Terminal;
                default:
                    return FlowAppCategory.CustomAllowlisted;
            }
        }
    }

    /// <summary>
    /// Transient RAM-only window-switch ring buffer storing ONLY epoch timestamps of allowlisted
    /// category switches (zero titles, zero process paths persisted).
    /// </summary>
    public sealed class FlowSwitchChurnWindow
    {
        public const int MaxSwitchTimestamps = 64;
        public const double ChurnHorizonSeconds = 60.0;

        private readonly double[] _switchRing = new double[MaxSwitchTimestamps];
        private int _head;
        private int _count;
        private string _lastAllowlistedProcess = string.Empty;

        public int RecordedSwitchCount => _count;

        public bool RecordObservedAllowlistedProcess(string normalizedProcess, double epochSec)
        {
            if (string.IsNullOrEmpty(normalizedProcess) || double.IsNaN(epochSec) || double.IsInfinity(epochSec))
            {
                return false;
            }
            if (string.Equals(_lastAllowlistedProcess, normalizedProcess, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            bool hadPrevious = !string.IsNullOrEmpty(_lastAllowlistedProcess);
            _lastAllowlistedProcess = normalizedProcess;
            if (!hadPrevious) return false;

            _switchRing[_head] = epochSec;
            _head = (_head + 1) % MaxSwitchTimestamps;
            if (_count < MaxSwitchTimestamps) _count++;
            return true;
        }

        public float ComputeSwitchesPerMinute(double nowEpochSec)
        {
            if (_count == 0 || double.IsNaN(nowEpochSec) || double.IsInfinity(nowEpochSec)) return 0f;
            double cutoff = nowEpochSec - ChurnHorizonSeconds;
            int active = 0;
            int start = (_head - _count + MaxSwitchTimestamps) % MaxSwitchTimestamps;
            for (int i = 0; i < _count; i++)
            {
                double ts = _switchRing[(start + i) % MaxSwitchTimestamps];
                if (ts >= cutoff && ts <= nowEpochSec + 1.0) active++;
            }
            return active;
        }

        public void Purge()
        {
            Array.Clear(_switchRing, 0, _switchRing.Length);
            _head = 0;
            _count = 0;
            _lastAllowlistedProcess = string.Empty;
        }
    }

    public struct FlowGuardianSignalInput
    {
        public bool IsArmed;
        public FlowManualOverride ManualOverride;
        public float WindowSwitchesPerMinute;
        public int BuildErrorCount;
        public int BuildWarningCount;
        public int UpcomingCalendarBlocksNext2h;
        public float GentleSenseFatigue01; // -1f when F4 is off/warming
        public float PomodoroFocusMinutes;
        public bool IsAsmrActive;
        public bool IsFullscreenDndActive;
        public bool IsDanceOrSpeechActive;
        public bool IsPerformanceStageActive;
        public bool IsColdHibernated;
    }

    public struct FlowGuardianHysteresisState
    {
        public FlowGuardianState ActiveState;
        public FlowGuardianState PendingState;
        public float PendingDwellSec;
        public double StateEnteredEpochSec;
    }

    public sealed class FlowGuardianEvaluation
    {
        public FlowGuardianState State;
        public float OverloadScore01;
        public float ChurnFactor01;
        public float BuildFactor01;
        public float CalendarFactor01;
        public float FatigueFactor01;
        public float SprintFactor01;
        public float DrumStrip01;
        public float PadWarmth01;
        public float WarmthTintR = 1f;
        public float WarmthTintG = 1f;
        public float WarmthTintB = 1f;
        public int AmbientHearthKelvin = 4200;
        public float AmbientHearthBrightness01 = 0.85f;
        public bool RecommendSippingTea;
        public string ReasonSummary = "Flow Guardian disarmed (explicit arm required each session).";
    }

    /// <summary>
    /// Strictly PII-free snapshot shared with Windows Widget, Android Glance Widget, and U18 v3 LAN Mesh.
    /// Reason label is strictly mapped from enum constants — never accepts window titles or repo text.
    /// </summary>
    [Serializable]
    public sealed class FlowShieldWidgetSnapshot
    {
        public int schemaVersion = 1;
        public bool isShieldActive;
        public string stateWire = "disarmed";
        public int protectedStreakMinutes;
        public string shieldReasonLabel = "Disarmed";
        public long updatedAtUtcMs;

        public FlowShieldWidgetSnapshot Clone()
        {
            return new FlowShieldWidgetSnapshot
            {
                schemaVersion = schemaVersion,
                isShieldActive = isShieldActive,
                stateWire = stateWire ?? "disarmed",
                protectedStreakMinutes = protectedStreakMinutes,
                shieldReasonLabel = shieldReasonLabel ?? "Disarmed",
                updatedAtUtcMs = updatedAtUtcMs
            };
        }

        public void Sanitize()
        {
            schemaVersion = 1;
            FlowGuardianState parsed = FlowGuardianSolver.ParseState(stateWire);
            stateWire = FlowGuardianSolver.ToStateString(parsed);
            isShieldActive = parsed == FlowGuardianState.FlowShielded || parsed == FlowGuardianState.CalmRecovery;
            protectedStreakMinutes = Math.Clamp(protectedStreakMinutes, 0, 1440);
            shieldReasonLabel = FlowGuardianSolver.ToSafeWidgetReasonLabel(parsed);
            if (updatedAtUtcMs < 0L) updatedAtUtcMs = 0L;
        }
    }

    public static class FlowGuardianSolver
    {
        public const float ShieldEnterThreshold = 0.56f;
        public const float CalmRecoveryEnterThreshold = 0.78f;
        public const float ReleaseExitThreshold = 0.36f;
        public const float EnterShieldDwellSeconds = 15.0f;
        public const float EnterRecoveryDwellSeconds = 20.0f;
        public const float ReleaseDwellSeconds = 45.0f;
        public const float MaxWarmthTintDeviation = 0.18f;
        public const double MinAmbientHearthIntervalSeconds = 0.10; // <= 10 Hz hard cap

        public static string ToStateString(FlowGuardianState state)
        {
            return state switch
            {
                FlowGuardianState.Monitoring => "monitoring",
                FlowGuardianState.FlowShielded => "flow_shielded",
                FlowGuardianState.CalmRecovery => "calm_recovery",
                _ => "disarmed"
            };
        }

        public static FlowGuardianState ParseState(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return FlowGuardianState.Disarmed;
            return raw.Trim().ToLowerInvariant() switch
            {
                "monitoring" => FlowGuardianState.Monitoring,
                "flow_shielded" => FlowGuardianState.FlowShielded,
                "calm_recovery" => FlowGuardianState.CalmRecovery,
                _ => FlowGuardianState.Disarmed
            };
        }

        public static string ToSafeWidgetReasonLabel(FlowGuardianState state)
        {
            return state switch
            {
                FlowGuardianState.CalmRecovery => "Calm Tea Recovery",
                FlowGuardianState.FlowShielded => "Flow Shield Active",
                FlowGuardianState.Monitoring => "Monitoring Focus",
                _ => "Disarmed"
            };
        }

        public static FlowShieldWidgetSnapshot BuildSafeWidgetSnapshot(
            FlowGuardianState state,
            int protectedStreakMinutes,
            long updatedAtUtcMs)
        {
            var snap = new FlowShieldWidgetSnapshot
            {
                schemaVersion = 1,
                isShieldActive = state == FlowGuardianState.FlowShielded || state == FlowGuardianState.CalmRecovery,
                stateWire = ToStateString(state),
                protectedStreakMinutes = Math.Clamp(protectedStreakMinutes, 0, 1440),
                shieldReasonLabel = ToSafeWidgetReasonLabel(state),
                updatedAtUtcMs = Math.Max(0L, updatedAtUtcMs)
            };
            snap.Sanitize();
            return snap;
        }

        public static FlowShieldWidgetSnapshot MergeWidgetSnapshots(
            FlowShieldWidgetSnapshot local,
            FlowShieldWidgetSnapshot remote)
        {
            FlowShieldWidgetSnapshot a = (local ?? new FlowShieldWidgetSnapshot()).Clone();
            a.Sanitize();
            if (remote == null) return a;
            FlowShieldWidgetSnapshot b = remote.Clone();
            b.Sanitize();
            FlowShieldWidgetSnapshot winner = b.updatedAtUtcMs > a.updatedAtUtcMs ? b : a;
            winner.protectedStreakMinutes = Math.Max(a.protectedStreakMinutes, b.protectedStreakMinutes);
            winner.Sanitize();
            return winner;
        }

        public static bool CanSendAmbientHearthUpdate(double nowEpochSec, double lastSentEpochSec)
        {
            if (double.IsNaN(nowEpochSec) || double.IsInfinity(nowEpochSec)) return false;
            if (double.IsNaN(lastSentEpochSec) || double.IsNegativeInfinity(lastSentEpochSec))
            {
                return true;
            }
            return (nowEpochSec - lastSentEpochSec) >= MinAmbientHearthIntervalSeconds;
        }

        /// <summary>
        /// Deterministic hysteretic evaluation fusing allowlisted switch churn, consented git/build
        /// counts, consented calendar density, optional F4 fatigue, and Pomodoro sprint length.
        /// </summary>
        public static FlowGuardianEvaluation Evaluate(
            FlowGuardianPreferences prefs,
            in FlowGuardianSignalInput input,
            ref FlowGuardianHysteresisState hysteresis,
            float dtSeconds,
            double nowEpochSec)
        {
            FlowGuardianPreferences safePrefs = prefs != null ? prefs.Clone() : new FlowGuardianPreferences();
            safePrefs.Sanitize();
            float dt = float.IsNaN(dtSeconds) || float.IsInfinity(dtSeconds) ? 0f : Math.Clamp(dtSeconds, 0f, 30f);

            if (!input.IsArmed)
            {
                hysteresis.ActiveState = FlowGuardianState.Disarmed;
                hysteresis.PendingState = FlowGuardianState.Disarmed;
                hysteresis.PendingDwellSec = 0f;
                return new FlowGuardianEvaluation
                {
                    State = FlowGuardianState.Disarmed,
                    ReasonSummary = "Flow Guardian disarmed (explicit arm required each session)."
                };
            }

            if (hysteresis.ActiveState == FlowGuardianState.Disarmed)
            {
                hysteresis.ActiveState = FlowGuardianState.Monitoring;
                hysteresis.PendingState = FlowGuardianState.Monitoring;
                hysteresis.PendingDwellSec = 0f;
                hysteresis.StateEnteredEpochSec = nowEpochSec;
            }

            float safeChurn = float.IsFinite(input.WindowSwitchesPerMinute) ? Math.Max(0f, input.WindowSwitchesPerMinute) : 0f;
            float churnFactor = Math.Clamp((safeChurn - 3f) / 9f, 0f, 1f);

            int safeErrs = safePrefs.useGitBuildLogsConsent ? Math.Max(0, input.BuildErrorCount) : 0;
            int safeWarns = safePrefs.useGitBuildLogsConsent ? Math.Max(0, input.BuildWarningCount) : 0;
            float buildFactor = Math.Clamp(safeErrs * 0.25f + safeWarns * 0.04f, 0f, 1f);

            int safeCal = safePrefs.useCalendarConsent ? Math.Max(0, input.UpcomingCalendarBlocksNext2h) : 0;
            float calendarFactor = Math.Clamp((safeCal - 1f) / 3f, 0f, 1f);

            bool hasFatigue = safePrefs.useGentleSenseFatigue &&
                              float.IsFinite(input.GentleSenseFatigue01) &&
                              input.GentleSenseFatigue01 >= 0f;
            float fatigueFactor = hasFatigue ? Math.Clamp(input.GentleSenseFatigue01, 0f, 1f) : 0f;

            float safeSprint = float.IsFinite(input.PomodoroFocusMinutes) ? Math.Max(0f, input.PomodoroFocusMinutes) : 0f;
            float sprintFactor = Math.Clamp((safeSprint - 35f) / 55f, 0f, 1f);

            // Weighted overload fusion (renormalized over enabled channels so unconsented channels never distort score)
            float wChurn = 0.34f;
            float wBuild = safePrefs.useGitBuildLogsConsent ? 0.24f : 0f;
            float wCal = safePrefs.useCalendarConsent ? 0.16f : 0f;
            float wFatigue = hasFatigue ? 0.16f : 0f;
            float wSprint = 0.10f;
            float totalW = wChurn + wBuild + wCal + wFatigue + wSprint;
            float overload01 = totalW > 1e-4f
                ? Math.Clamp((churnFactor * wChurn + buildFactor * wBuild + calendarFactor * wCal + fatigueFactor * wFatigue + sprintFactor * wSprint) / totalW, 0f, 1f)
                : 0f;

            // Compute desired state with manual overrides or hysteresis
            if (input.ManualOverride == FlowManualOverride.ForceCalmRecovery)
            {
                if (hysteresis.ActiveState != FlowGuardianState.CalmRecovery)
                {
                    hysteresis.StateEnteredEpochSec = nowEpochSec;
                }
                hysteresis.ActiveState = FlowGuardianState.CalmRecovery;
                hysteresis.PendingState = FlowGuardianState.CalmRecovery;
                hysteresis.PendingDwellSec = 0f;
            }
            else if (input.ManualOverride == FlowManualOverride.ForceShield)
            {
                if (hysteresis.ActiveState != FlowGuardianState.FlowShielded)
                {
                    hysteresis.StateEnteredEpochSec = nowEpochSec;
                }
                hysteresis.ActiveState = FlowGuardianState.FlowShielded;
                hysteresis.PendingState = FlowGuardianState.FlowShielded;
                hysteresis.PendingDwellSec = 0f;
            }
            else
            {
                FlowGuardianState target;
                if (overload01 >= CalmRecoveryEnterThreshold)
                {
                    target = FlowGuardianState.CalmRecovery;
                }
                else if (overload01 >= ShieldEnterThreshold)
                {
                    target = hysteresis.ActiveState == FlowGuardianState.CalmRecovery
                        ? FlowGuardianState.CalmRecovery
                        : FlowGuardianState.FlowShielded;
                }
                else if (overload01 <= ReleaseExitThreshold)
                {
                    target = FlowGuardianState.Monitoring;
                }
                else
                {
                    target = hysteresis.ActiveState;
                }

                if (target != hysteresis.ActiveState)
                {
                    if (hysteresis.PendingState != target)
                    {
                        hysteresis.PendingState = target;
                        hysteresis.PendingDwellSec = dt;
                    }
                    else
                    {
                        hysteresis.PendingDwellSec += dt;
                    }

                    float requiredDwell = target switch
                    {
                        FlowGuardianState.CalmRecovery => EnterRecoveryDwellSeconds,
                        FlowGuardianState.FlowShielded => EnterShieldDwellSeconds,
                        _ => ReleaseDwellSeconds
                    };

                    if (hysteresis.PendingDwellSec >= requiredDwell)
                    {
                        hysteresis.ActiveState = target;
                        hysteresis.PendingDwellSec = 0f;
                        hysteresis.StateEnteredEpochSec = nowEpochSec;
                    }
                }
                else
                {
                    hysteresis.PendingState = hysteresis.ActiveState;
                    hysteresis.PendingDwellSec = 0f;
                }
            }

            FlowGuardianState state = hysteresis.ActiveState;
            bool stageSuppressed = input.IsAsmrActive ||
                                   input.IsFullscreenDndActive ||
                                   input.IsColdHibernated ||
                                   input.IsPerformanceStageActive;

            // Non-destructive Live Score stem profile (strips sharp percussion, boosts warm Rhodes pad)
            float drumStrip = 0f;
            float padWarmth = 0f;
            if (!stageSuppressed && safePrefs.autoSoftenSoundscape)
            {
                if (state == FlowGuardianState.CalmRecovery)
                {
                    drumStrip = 0.90f;
                    padWarmth = 0.85f;
                }
                else if (state == FlowGuardianState.FlowShielded)
                {
                    drumStrip = Math.Clamp(0.45f + 0.35f * overload01, 0.45f, 0.80f);
                    padWarmth = Math.Clamp(0.40f + 0.30f * overload01, 0.40f, 0.70f);
                }
            }

            // Cel-safe warmth tint (strictly <= +/-18%) & Ambient Hearth curve
            float warmBlend = stageSuppressed
                ? 0f
                : (state == FlowGuardianState.CalmRecovery ? 0.85f : (state == FlowGuardianState.FlowShielded ? 0.50f : 0f));
            float tintR = Math.Clamp(1f + 0.08f * warmBlend, 1f - MaxWarmthTintDeviation, 1f + MaxWarmthTintDeviation);
            float tintG = Math.Clamp(1f + 0.01f * warmBlend, 1f - MaxWarmthTintDeviation, 1f + MaxWarmthTintDeviation);
            float tintB = Math.Clamp(1f - 0.09f * warmBlend, 1f - MaxWarmthTintDeviation, 1f + MaxWarmthTintDeviation);

            int kelvin = Math.Clamp((int)Math.Round(4200.0 - 1500.0 * warmBlend), 2200, 5000);
            float brightness = Math.Clamp(0.85f - 0.33f * warmBlend, 0.20f, 1.0f);

            bool recommendTea = state == FlowGuardianState.CalmRecovery &&
                                safePrefs.autoSipTeaOnRecovery &&
                                !stageSuppressed &&
                                !input.IsDanceOrSpeechActive;

            string reason = BuildReasonSummary(state, overload01, churnFactor, buildFactor, calendarFactor, fatigueFactor, safePrefs, hasFatigue, input.ManualOverride);

            return new FlowGuardianEvaluation
            {
                State = state,
                OverloadScore01 = overload01,
                ChurnFactor01 = churnFactor,
                BuildFactor01 = buildFactor,
                CalendarFactor01 = calendarFactor,
                FatigueFactor01 = fatigueFactor,
                SprintFactor01 = sprintFactor,
                DrumStrip01 = drumStrip,
                PadWarmth01 = padWarmth,
                WarmthTintR = tintR,
                WarmthTintG = tintG,
                WarmthTintB = tintB,
                AmbientHearthKelvin = kelvin,
                AmbientHearthBrightness01 = brightness,
                RecommendSippingTea = recommendTea,
                ReasonSummary = reason
            };
        }

        private static string BuildReasonSummary(
            FlowGuardianState state,
            float overload01,
            float churn,
            float build,
            float cal,
            float fatigue,
            FlowGuardianPreferences prefs,
            bool hasFatigue,
            FlowManualOverride manualOverride)
        {
            if (manualOverride == FlowManualOverride.ForceCalmRecovery)
            {
                return "Calm Tea Recovery active (manual override) — Live Score softened & warm desk glow.";
            }
            if (manualOverride == FlowManualOverride.ForceShield)
            {
                return "Flow Shield active (manual override) — stripping harsh percussion into warm pads.";
            }
            var parts = new List<string>(4);
            if (churn >= 0.25f) parts.Add(string.Format(CultureInfo.InvariantCulture, "app churn {0:0}%", churn * 100f));
            if (prefs.useGitBuildLogsConsent && build >= 0.25f) parts.Add(string.Format(CultureInfo.InvariantCulture, "build errors {0:0}%", build * 100f));
            if (prefs.useCalendarConsent && cal >= 0.25f) parts.Add(string.Format(CultureInfo.InvariantCulture, "dense calendar {0:0}%", cal * 100f));
            if (hasFatigue && fatigue >= 0.25f) parts.Add(string.Format(CultureInfo.InvariantCulture, "gentle fatigue {0:0}%", fatigue * 100f));
            string factors = parts.Count > 0 ? string.Join(" • ", parts) : "steady deep-work rhythm";
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} ({1:0}% load): {2}.",
                ToSafeWidgetReasonLabel(state),
                overload01 * 100f,
                factors);
        }
    }
}
