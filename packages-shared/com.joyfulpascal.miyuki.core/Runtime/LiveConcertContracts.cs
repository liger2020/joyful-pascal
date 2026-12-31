using System;
using System.Collections.Generic;
using System.Globalization;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Feature #15 (C3) — Autonomous Live Concert Broadcast &amp; Room-Sync Stage.
    /// Pure deterministic C# contracts, 3-song + Encore setlist catalog, VRAM-tier dancer cap solver
    /// (12 GB -> 5, 8 GB -> 3, 6 GB / Survival -> 2), beat-locked DMX (&lt;= 10 Hz) &amp; cel-safe virtual stage solver,
    /// and fail-closed encrypted LAN remote command allowlist (&lt;= 4 KB).
    /// Zero Unity MonoBehaviour dependencies; 1:1 mirrored in Android LiveConcertContracts.kt and
    /// verified against tests/golden/c3_live_concert_vectors.json.
    /// </summary>
    public enum LiveConcertPhase
    {
        Idle = 0,
        Countdown = 1,
        Performing = 2,
        Paused = 3,
        Encore = 4,
        Finale = 5,
        Yielded = 6
    }

    public enum ConcertRemoteCommandVerb
    {
        StatusPoll = 0,
        Play = 1,
        Pause = 2,
        Stop = 3,
        NextTrack = 4,
        Encore = 5,
        SetFormation = 6,
        SetSyncPattern = 7,
        CameraCut = 8,
        HypePulse = 9
    }

    public sealed class LiveConcertSetlistEntry
    {
        public readonly string EntryId;
        public readonly string Title;
        public readonly string RoutineId;
        public readonly string TrackId;
        public readonly string SingingSongId;
        public readonly float Bpm;
        public readonly float DurationSeconds;
        public readonly string DefaultFormation;
        public readonly string DefaultSyncPattern;
        public readonly string MvPresetId;
        public readonly float SpotR;
        public readonly float SpotG;
        public readonly float SpotB;
        public readonly int BaseKelvin;
        public readonly bool IsEncore;

        public LiveConcertSetlistEntry(
            string entryId,
            string title,
            string routineId,
            string trackId,
            string singingSongId,
            float bpm,
            float durationSeconds,
            string defaultFormation,
            string defaultSyncPattern,
            string mvPresetId,
            float spotR,
            float spotG,
            float spotB,
            int baseKelvin,
            bool isEncore = false)
        {
            EntryId = entryId;
            Title = title;
            RoutineId = routineId;
            TrackId = trackId;
            SingingSongId = singingSongId;
            Bpm = bpm;
            DurationSeconds = durationSeconds;
            DefaultFormation = defaultFormation;
            DefaultSyncPattern = defaultSyncPattern;
            MvPresetId = mvPresetId;
            SpotR = spotR;
            SpotG = spotG;
            SpotB = spotB;
            BaseKelvin = baseKelvin;
            IsEncore = isEncore;
        }
    }

    public static class LiveConcertCatalog
    {
        public static readonly LiveConcertSetlistEntry[] MainSetlist =
        {
            new LiveConcertSetlistEntry(
                entryId: "crystal_idol_opener",
                title: "Crystal Idol Opener",
                routineId: "Dance_Crystal_Idol_Step",
                trackId: "idol_crystal_groove",
                singingSongId: "crystal_idol_chorus",
                bpm: 120f,
                durationSeconds: 36f,
                defaultFormation: "VShape",
                defaultSyncPattern: "Unison",
                mvPresetId: "KpopChoreo",
                spotR: 0.38f, spotG: 0.78f, spotB: 1.00f,
                baseKelvin: 4200,
                isEncore: false),
            new LiveConcertSetlistEntry(
                entryId: "cozy_pop_groove",
                title: "Cozy Pop Groove",
                routineId: "Dance_Cozy_Pop_Groove",
                trackId: "dance_cozy_pop_groove",
                singingSongId: "crystal_idol_chorus",
                bpm: 120f,
                durationSeconds: 32f,
                defaultFormation: "Triangle",
                defaultSyncPattern: "CanonWave",
                mvPresetId: "HighEnergyCut",
                spotR: 1.00f, spotG: 0.56f, spotB: 0.78f,
                baseKelvin: 3600,
                isEncore: false),
            new LiveConcertSetlistEntry(
                entryId: "mellow_moonlight_sway",
                title: "Mellow Moonlight Sway",
                routineId: "Dance_Mellow_Sway",
                trackId: "dance_mellow_sway",
                singingSongId: "moonlit_lullaby",
                bpm: 120f,
                durationSeconds: 32f,
                defaultFormation: "Diamond",
                defaultSyncPattern: "Mirror",
                mvPresetId: "BalconyBallad",
                spotR: 0.58f, spotG: 0.68f, spotB: 1.00f,
                baseKelvin: 2900,
                isEncore: false)
        };

        public static readonly LiveConcertSetlistEntry EncoreEntry = new LiveConcertSetlistEntry(
            entryId: "crystal_encore_finale",
            title: "Crystal Idol Encore (Squad Harmony)",
            routineId: "Dance_Crystal_Idol_Step",
            trackId: "idol_crystal_groove",
            singingSongId: "crystal_idol_chorus",
            bpm: 120f,
            durationSeconds: 28f,
            defaultFormation: "Line5",
            defaultSyncPattern: "CanonWave",
            mvPresetId: "HighEnergyCut",
            spotR: 1.00f, spotG: 0.78f, spotB: 0.34f,
            baseKelvin: 4500,
            isEncore: true);

        public static LiveConcertSetlistEntry GetSetlistEntry(int index, bool isEncore = false)
        {
            if (isEncore) return EncoreEntry;
            if (MainSetlist.Length == 0) return EncoreEntry;
            int wrapped = ((index % MainSetlist.Length) + MainSetlist.Length) % MainSetlist.Length;
            return MainSetlist[wrapped];
        }

        public static int FindMainSetlistIndex(string entryId)
        {
            if (string.IsNullOrWhiteSpace(entryId)) return -1;
            string clean = entryId.Trim();
            for (int i = 0; i < MainSetlist.Length; i++)
            {
                if (string.Equals(MainSetlist[i].EntryId, clean, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }
    }

    public readonly struct LiveConcertDmxFrame
    {
        public readonly bool AllowGlobalStageWrite;
        public readonly bool IsBassDrop;
        public readonly int Red255;
        public readonly int Green255;
        public readonly int Blue255;
        public readonly int Kelvin;
        public readonly float Brightness01;
        public readonly float StageBurstIntensity01;
        public readonly float RimPulseBoost01;

        public LiveConcertDmxFrame(
            bool allowGlobalStageWrite,
            bool isBassDrop,
            int red255,
            int green255,
            int blue255,
            int kelvin,
            float brightness01,
            float stageBurstIntensity01,
            float rimPulseBoost01)
        {
            AllowGlobalStageWrite = allowGlobalStageWrite;
            IsBassDrop = isBassDrop;
            Red255 = red255;
            Green255 = green255;
            Blue255 = blue255;
            Kelvin = kelvin;
            Brightness01 = brightness01;
            StageBurstIntensity01 = stageBurstIntensity01;
            RimPulseBoost01 = rimPulseBoost01;
        }
    }

    public readonly struct ConcertRemoteCommand
    {
        public readonly ConcertRemoteCommandVerb Verb;
        public readonly string Arg;

        public ConcertRemoteCommand(ConcertRemoteCommandVerb verb, string arg)
        {
            Verb = verb;
            Arg = arg ?? string.Empty;
        }
    }

    /// <summary>
    /// Compact telemetry &amp; ACK snapshot returned to paired Android backstage remote (&lt;= 1 KB JSON).
    /// </summary>
    [Serializable]
    public sealed class ConcertRemoteAckSnapshot
    {
        public bool accepted = true;
        public string error = string.Empty;
        public string phase = "Idle";
        public int setlistIndex = 0;
        public string trackTitle = "Crystal Idol Opener";
        public float bpm = 120f;
        public string activeFormation = "VShape";
        public string activeSyncPattern = "Unison";
        public int activeDancerCount = 3;
        public int maxDancersForVram = 5;
        public string vramTierLabel = "12GB: 5D";
        public bool vocalsEnabled = true;
        public bool spoutActive = false;
        public bool stemsActive = false;
        public bool dmxEnabled = false;
        public float hypeMeter01 = 0f;
        public long serverUtcMs = 0L;

        public ConcertRemoteAckSnapshot Clone()
        {
            return new ConcertRemoteAckSnapshot
            {
                accepted = accepted,
                error = error ?? string.Empty,
                phase = phase ?? "Idle",
                setlistIndex = setlistIndex,
                trackTitle = trackTitle ?? string.Empty,
                bpm = bpm,
                activeFormation = activeFormation ?? "VShape",
                activeSyncPattern = activeSyncPattern ?? "Unison",
                activeDancerCount = activeDancerCount,
                maxDancersForVram = maxDancersForVram,
                vramTierLabel = vramTierLabel ?? string.Empty,
                vocalsEnabled = vocalsEnabled,
                spoutActive = spoutActive,
                stemsActive = stemsActive,
                dmxEnabled = dmxEnabled,
                hypeMeter01 = hypeMeter01,
                serverUtcMs = serverUtcMs
            };
        }
    }

    /// <summary>
    /// Pure deterministic solver for Live Concert VRAM dancer caps, formation clamping,
    /// beat-locked DMX (&lt;= 10 Hz) &amp; cel-safe stage lighting, and fail-closed LAN remote commands.
    /// </summary>
    public static class LiveConcertSolver
    {
        public const double MinDmxPulseIntervalSec = 0.10; // Hard cap <= 10 Hz
        public const int MaxRemoteCommandJsonBytes = 4 * 1024;
        public const int MaxRemoteCommandsPerSecond = 5;
        public const int MinKelvin = 2200;
        public const int MaxKelvin = 5000;
        public const float MinDmxBrightness = 0.15f;
        public const float MaxDmxBrightness = 1.00f;
        public const float CountdownDurationSec = 3.0f;

        private static readonly string[] ValidFormations = { "Duo", "Triangle", "VShape", "Diamond", "Line5" };
        private static readonly string[] ValidSyncPatterns = { "Unison", "Mirror", "CanonWave" };

        /// <summary>
        /// Enforces strict GPU VRAM dancer ceilings:
        /// Desktop12Gb -&gt; 5, Laptop8Gb -&gt; 3, Longevity6Gb / Survival6Gb -&gt; 2.
        /// </summary>
        public static int ResolveMaxDancersForVramProfile(string vramProfileName, string longevityTierName = null)
        {
            if (!string.IsNullOrWhiteSpace(longevityTierName))
            {
                string lon = longevityTierName.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
                if (lon.Contains("survival", StringComparison.Ordinal) || lon.Contains("coldhibernat", StringComparison.Ordinal))
                {
                    return 2;
                }
            }

            if (string.IsNullOrWhiteSpace(vramProfileName)) return 3;
            string norm = vramProfileName.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "").Replace(" ", "");
            if (norm.Contains("12gb", StringComparison.Ordinal) || norm.Contains("desktop12", StringComparison.Ordinal))
            {
                return 5;
            }
            if (norm.Contains("6gb", StringComparison.Ordinal) ||
                norm.Contains("longevity6", StringComparison.Ordinal) ||
                norm.Contains("survival", StringComparison.Ordinal))
            {
                return 2;
            }
            if (norm.Contains("8gb", StringComparison.Ordinal) || norm.Contains("laptop8", StringComparison.Ordinal))
            {
                return 3;
            }
            return 3;
        }

        public static string FormatVramCapBadge(int maxDancers)
        {
            return maxDancers switch
            {
                >= 5 => "12GB: 5D",
                >= 3 => "8GB: 3D",
                _ => "6GB: 2D"
            };
        }

        /// <summary>
        /// Clamps requested formation and dancer count safely to the active GPU VRAM ceiling.
        /// </summary>
        public static void ClampFormationAndSquadCount(
            string requestedFormation,
            int requestedSquadCount,
            int maxDancersForVram,
            out string clampedFormation,
            out int clampedSquadCount)
        {
            int cap = Math.Clamp(maxDancersForVram, 2, 5);
            string canonical = NormalizeFormation(requestedFormation);

            // Dancer count implied by requested formation before applying VRAM cap
            int desired = Math.Clamp(requestedSquadCount, 2, 5);
            if (canonical == "Duo") desired = 2;
            else if (canonical == "Line5" || canonical == "Diamond") desired = Math.Max(desired, 5);
            else if (canonical == "VShape" || canonical == "Triangle") desired = Math.Max(desired, 3);

            clampedSquadCount = Math.Clamp(desired, 2, cap);
            if (clampedSquadCount <= 2)
            {
                clampedFormation = "Duo";
            }
            else if (clampedSquadCount == 3)
            {
                clampedFormation = (canonical == "Line5" || canonical == "Diamond") ? "Triangle" : canonical;
            }
            else
            {
                clampedFormation = canonical;
            }
        }

        public static string NormalizeFormation(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "VShape";
            string clean = raw.Trim().Replace("-", "").Replace("_", "").Replace(" ", "");
            for (int i = 0; i < ValidFormations.Length; i++)
            {
                if (string.Equals(ValidFormations[i], clean, StringComparison.OrdinalIgnoreCase))
                {
                    return ValidFormations[i];
                }
            }
            return "VShape";
        }

        public static bool TryParseStrictFormation(string raw, out string canonical)
        {
            canonical = string.Empty;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string clean = raw.Trim();
            for (int i = 0; i < ValidFormations.Length; i++)
            {
                if (string.Equals(ValidFormations[i], clean, StringComparison.OrdinalIgnoreCase))
                {
                    canonical = ValidFormations[i];
                    return true;
                }
            }
            return false;
        }

        public static string NormalizeSyncPattern(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Unison";
            string clean = raw.Trim().Replace("-", "").Replace("_", "").Replace(" ", "");
            for (int i = 0; i < ValidSyncPatterns.Length; i++)
            {
                if (string.Equals(ValidSyncPatterns[i], clean, StringComparison.OrdinalIgnoreCase))
                {
                    return ValidSyncPatterns[i];
                }
            }
            return "Unison";
        }

        public static bool TryParseStrictSyncPattern(string raw, out string canonical)
        {
            canonical = string.Empty;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string clean = raw.Trim();
            for (int i = 0; i < ValidSyncPatterns.Length; i++)
            {
                if (string.Equals(ValidSyncPatterns[i], clean, StringComparison.OrdinalIgnoreCase))
                {
                    canonical = ValidSyncPatterns[i];
                    return true;
                }
            }
            return false;
        }

        public static bool CanSendDmxPulse(double nowEpochSec, double lastSentEpochSec)
        {
            if (double.IsNaN(nowEpochSec) || double.IsInfinity(nowEpochSec) || nowEpochSec < 0.0) return false;
            if (double.IsNegativeInfinity(lastSentEpochSec) || lastSentEpochSec < 0.0) return true;
            if (double.IsNaN(lastSentEpochSec) || double.IsInfinity(lastSentEpochSec)) return false;
            return (nowEpochSec - lastSentEpochSec) >= (MinDmxPulseIntervalSec - 1e-6);
        }

        /// <summary>
        /// Computes beat-locked DMX color/kelvin/brightness and cel-safe virtual stage pulse.
        /// Strictly suppresses global shader/volume writes when not primary writer, Studio Baseline is locked,
        /// or external lighting override is active.
        /// </summary>
        public static LiveConcertDmxFrame ComputeBeatDmxFrame(
            LiveConcertSetlistEntry entry,
            float beatFloat,
            float beatPulse01,
            float hypeBoost01,
            bool isEncore,
            bool canWriteGlobals,
            bool isStudioBaselineLocked,
            bool externalLightingOverrideActive)
        {
            LiveConcertSetlistEntry safeEntry = entry ?? LiveConcertCatalog.MainSetlist[0];
            float safeBeat = float.IsFinite(beatFloat) ? Math.Max(0f, beatFloat) : 0f;
            float safePulse = float.IsFinite(beatPulse01) ? Math.Clamp(beatPulse01, 0f, 1f) : 0f;
            float safeHype = float.IsFinite(hypeBoost01) ? Math.Clamp(hypeBoost01, 0f, 1f) : 0f;

            bool allowGlobalWrite = canWriteGlobals && !isStudioBaselineLocked && !externalLightingOverrideActive;

            int beatIndex = (int)MathF.Floor(safeBeat);
            float beatFrac = safeBeat - beatIndex;
            bool isDownbeat4 = (beatIndex % 4) == 0 && beatFrac < 0.25f;
            bool isBassDrop = (isDownbeat4 && safePulse >= 0.65f) || safeHype >= 0.55f;

            float energy = Math.Clamp(0.45f + 0.40f * safePulse + 0.25f * safeHype + (isEncore ? 0.12f : 0f), 0f, 1f);
            float r = Math.Clamp(safeEntry.SpotR * (0.72f + 0.28f * energy) + (isBassDrop ? 0.12f : 0f), 0f, 1f);
            float g = Math.Clamp(safeEntry.SpotG * (0.72f + 0.28f * energy) + (isEncore ? 0.08f : 0f), 0f, 1f);
            float b = Math.Clamp(safeEntry.SpotB * (0.72f + 0.28f * energy) + (isBassDrop ? 0.10f : 0f), 0f, 1f);

            int r255 = Math.Clamp((int)MathF.Floor(r * 255f + 0.5f), 0, 255);
            int g255 = Math.Clamp((int)MathF.Floor(g * 255f + 0.5f), 0, 255);
            int b255 = Math.Clamp((int)MathF.Floor(b * 255f + 0.5f), 0, 255);

            int kelvinOffset = (int)MathF.Floor(((energy - 0.5f) * 600f + (isEncore ? 200f : 0f)) + 0.5f);
            int kelvin = Math.Clamp(safeEntry.BaseKelvin + kelvinOffset, MinKelvin, MaxKelvin);
            float brightness = Math.Clamp(0.32f + 0.52f * energy + (isBassDrop ? 0.16f : 0f), MinDmxBrightness, MaxDmxBrightness);
            float burst = isBassDrop ? Math.Clamp(0.65f + 0.35f * safeHype, 0f, 1f) : Math.Clamp(safePulse * 0.45f, 0f, 1f);
            float rimBoost = allowGlobalWrite ? Math.Clamp(0.12f + 0.18f * energy + (isBassDrop ? 0.05f : 0f), 0f, 0.35f) : 0f;

            return new LiveConcertDmxFrame(
                allowGlobalStageWrite: allowGlobalWrite,
                isBassDrop: isBassDrop,
                red255: r255,
                green255: g255,
                blue255: b255,
                kelvin: kelvin,
                brightness01: brightness,
                stageBurstIntensity01: burst,
                rimPulseBoost01: rimBoost);
        }

        /// <summary>
        /// Fail-closed remote command allowlist validation rejecting unknown verbs, control chars,
        /// malformed formation/sync enums, path traversal, or oversized (&gt; 4 KB) payloads.
        /// </summary>
        public static bool TryValidateRemoteCommand(
            string rawVerb,
            string rawArg,
            int payloadUtf8Bytes,
            out ConcertRemoteCommand command,
            out string error)
        {
            command = default;
            error = string.Empty;

            if (payloadUtf8Bytes < 0 || payloadUtf8Bytes > MaxRemoteCommandJsonBytes)
            {
                error = $"Concert remote payload exceeds {MaxRemoteCommandJsonBytes} byte cap.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(rawVerb) || !IsSafeAsciiToken(rawVerb, 32))
            {
                error = "Invalid or malformed concert remote command verb.";
                return false;
            }

            string cleanArg = rawArg != null ? rawArg.Trim() : string.Empty;
            if (cleanArg.Length > 0 && !IsSafeAsciiToken(cleanArg, 48))
            {
                error = "Invalid characters in concert remote command argument.";
                return false;
            }

            if (!TryParseCommandVerb(rawVerb.Trim(), out ConcertRemoteCommandVerb verb))
            {
                error = $"Disallowed concert remote verb '{rawVerb.Trim()}'.";
                return false;
            }

            switch (verb)
            {
                case ConcertRemoteCommandVerb.SetFormation:
                    if (!TryParseStrictFormation(cleanArg, out string canonForm))
                    {
                        error = $"Unknown formation '{cleanArg}'.";
                        return false;
                    }
                    command = new ConcertRemoteCommand(verb, canonForm);
                    return true;

                case ConcertRemoteCommandVerb.SetSyncPattern:
                    if (!TryParseStrictSyncPattern(cleanArg, out string canonSync))
                    {
                        error = $"Unknown sync pattern '{cleanArg}'.";
                        return false;
                    }
                    command = new ConcertRemoteCommand(verb, canonSync);
                    return true;

                case ConcertRemoteCommandVerb.Play:
                case ConcertRemoteCommandVerb.NextTrack:
                    if (!string.IsNullOrEmpty(cleanArg))
                    {
                        bool validIdx = int.TryParse(cleanArg, NumberStyles.None, CultureInfo.InvariantCulture, out int idx) &&
                                        idx >= 0 && idx < LiveConcertCatalog.MainSetlist.Length;
                        bool validId = LiveConcertCatalog.FindMainSetlistIndex(cleanArg) >= 0;
                        if (!validIdx && !validId)
                        {
                            error = $"Unknown setlist target '{cleanArg}'.";
                            return false;
                        }
                    }
                    command = new ConcertRemoteCommand(verb, cleanArg);
                    return true;

                default:
                    if (cleanArg.Length > 32)
                    {
                        error = "Unexpected oversized command argument.";
                        return false;
                    }
                    command = new ConcertRemoteCommand(verb, cleanArg);
                    return true;
            }
        }

        public static bool TryParseCommandVerb(string raw, out ConcertRemoteCommandVerb verb)
        {
            verb = ConcertRemoteCommandVerb.StatusPoll;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            switch (raw.Trim().ToLowerInvariant())
            {
                case "statuspoll":
                case "status":
                    verb = ConcertRemoteCommandVerb.StatusPoll; return true;
                case "play":
                case "start":
                    verb = ConcertRemoteCommandVerb.Play; return true;
                case "pause":
                    verb = ConcertRemoteCommandVerb.Pause; return true;
                case "stop":
                    verb = ConcertRemoteCommandVerb.Stop; return true;
                case "nexttrack":
                case "next":
                    verb = ConcertRemoteCommandVerb.NextTrack; return true;
                case "encore":
                    verb = ConcertRemoteCommandVerb.Encore; return true;
                case "setformation":
                    verb = ConcertRemoteCommandVerb.SetFormation; return true;
                case "setsyncpattern":
                    verb = ConcertRemoteCommandVerb.SetSyncPattern; return true;
                case "cameracut":
                    verb = ConcertRemoteCommandVerb.CameraCut; return true;
                case "hypepulse":
                    verb = ConcertRemoteCommandVerb.HypePulse; return true;
                default:
                    return false;
            }
        }

        public static bool IsSafeAsciiToken(string value, int maxLen)
        {
            if (value == null || value.Length > maxLen) return false;
            if (value.Contains("..", StringComparison.Ordinal)) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool ok = (c >= 'A' && c <= 'Z') ||
                          (c >= 'a' && c <= 'z') ||
                          (c >= '0' && c <= '9') ||
                          c == '_' || c == '-';
                if (!ok) return false;
            }
            return true;
        }
    }
}
