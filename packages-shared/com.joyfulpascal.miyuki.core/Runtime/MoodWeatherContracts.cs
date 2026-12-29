using System;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Round 1 (#42 / C14): Canonical Emotional Context-Aware Living Stage presets
    /// ("Mood Weather Engine") shared 1:1 across Desktop, Studio, Mobile Unity, Android Kotlin, and WebGL2.
    /// </summary>
    public enum MoodAtmospherePreset
    {
        SereneClear = 0,
        IndigoRainFocus = 1,
        GoldenSakuraFinish = 2,
        StarlitQuietNight = 3,
        CrispSnowCalm = 4,
        WarmHearthUnwind = 5
    }

    /// <summary>
    /// Optional read-only biometric / relaxation signal boundary (e.g. optional Health Connect HRV).
    /// Strictly ephemeral RAM-only scalar with zero mandatory permissions and non-medical framing.
    /// Return negative (&lt; 0) when unavailable or opted out.
    /// </summary>
    public interface IMoodBiometricSignalSource
    {
        bool IsAvailable { get; }
        float TryGetRelaxationIndex01();
    }

    [Serializable]
    public struct MoodWeatherSignalInput
    {
        public string MoodKind;
        public float Energy01;
        public string RoutineSlot;
        public string PomodoroPhase;
        public bool JustCompletedFocusSprint;
        public float UninterruptedFocusMinutes;
        public float RecentSentiment01;
        /// <summary>Negative (&lt; 0) when unavailable; 0..1 when optional read-only biometric signal is supplied.</summary>
        public float OptionalHrvRelaxation01;
        public bool AsmrActive;
        public string ThermalTier;
        public float IntensityScale;
    }

    [Serializable]
    public struct MoodWeatherAtmosphereSpec
    {
        public MoodAtmospherePreset Preset;
        public WeatherPreset Weather;
        public float Density01;
        public Color BounceTint;
        public float FogDensityScale;
        public float SunbeamScale;
        public float RainAudioOffset;
        public float SnowAudioOffset;
        public float ChimesAudioOffset;
        public float NightAudioOffset;
        public float PadWarmth01;
        public string ReasonSummary;
    }

    [Serializable]
    public struct MoodWeatherHysteresisState
    {
        public MoodAtmospherePreset ActivePreset;
        public MoodAtmospherePreset PendingPreset;
        public double LastTransitionEpochSec;
        public float PendingDwellSec;
        public bool HasInitialized;
    }

    /// <summary>
    /// Pure deterministic C14 Mood Weather solver &amp; strict &gt;= 300 s hysteresis dwell engine
    /// matching tests/golden/c14_mood_weather_engine_vectors.json byte-for-byte.
    /// </summary>
    public static class MoodWeatherSolver
    {
        public const double MinHysteresisSeconds = 300.0;
        public const float DefaultDwellSeconds = 20.0f;
        public const float MaxTintDeviation = LumenMirrorLightMath.MaxExternalTintDeviation; // 0.18f

        public static MoodAtmospherePreset ParsePreset(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return MoodAtmospherePreset.SereneClear;
            string t = raw.Trim();
            if (string.Equals(t, "IndigoRainFocus", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "IndigoRain", StringComparison.OrdinalIgnoreCase)) return MoodAtmospherePreset.IndigoRainFocus;
            if (string.Equals(t, "GoldenSakuraFinish", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "GoldenSakura", StringComparison.OrdinalIgnoreCase)) return MoodAtmospherePreset.GoldenSakuraFinish;
            if (string.Equals(t, "StarlitQuietNight", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "StarlitNight", StringComparison.OrdinalIgnoreCase)) return MoodAtmospherePreset.StarlitQuietNight;
            if (string.Equals(t, "CrispSnowCalm", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "CrispSnow", StringComparison.OrdinalIgnoreCase)) return MoodAtmospherePreset.CrispSnowCalm;
            if (string.Equals(t, "WarmHearthUnwind", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "WarmHearth", StringComparison.OrdinalIgnoreCase)) return MoodAtmospherePreset.WarmHearthUnwind;
            return MoodAtmospherePreset.SereneClear;
        }

        public static string ToConfigString(MoodAtmospherePreset preset)
        {
            switch (preset)
            {
                case MoodAtmospherePreset.IndigoRainFocus: return "IndigoRainFocus";
                case MoodAtmospherePreset.GoldenSakuraFinish: return "GoldenSakuraFinish";
                case MoodAtmospherePreset.StarlitQuietNight: return "StarlitQuietNight";
                case MoodAtmospherePreset.CrispSnowCalm: return "CrispSnowCalm";
                case MoodAtmospherePreset.WarmHearthUnwind: return "WarmHearthUnwind";
                default: return "SereneClear";
            }
        }

        public static string ToDisplayLabel(MoodAtmospherePreset preset)
        {
            switch (preset)
            {
                case MoodAtmospherePreset.IndigoRainFocus: return "Indigo Rain";
                case MoodAtmospherePreset.GoldenSakuraFinish: return "Golden Sakura";
                case MoodAtmospherePreset.StarlitQuietNight: return "Starlit Quiet";
                case MoodAtmospherePreset.CrispSnowCalm: return "Crisp Snow";
                case MoodAtmospherePreset.WarmHearthUnwind: return "Warm Hearth";
                default: return "Serene Clear";
            }
        }

        public static float GetThermalDensityMultiplier(string thermalTier)
        {
            string t = string.IsNullOrWhiteSpace(thermalTier) ? "nominal" : thermalTier.Trim().ToLowerInvariant();
            switch (t)
            {
                case "severe": return 0.20f;
                case "moderate_30": return 0.45f;
                case "moderate": return 0.72f;
                default: return 1.00f;
            }
        }

        public static MoodWeatherAtmosphereSpec BuildPresetSpec(
            MoodAtmospherePreset preset,
            float intensityScale = 0.75f,
            string thermalTier = "nominal",
            bool asmrSanctuaryClamp = false,
            string reasonSummary = null)
        {
            float inten = Sanitize01(intensityScale, 0.75f);
            float thermalMul = GetThermalDensityMultiplier(thermalTier);

            WeatherPreset weather;
            float baseDensity;
            Color baseTint;
            float baseFog;
            float baseSun;
            float rainAudio;
            float snowAudio;
            float chimesAudio;
            float nightAudio;
            float padWarmth;
            string defaultReason;

            switch (preset)
            {
                case MoodAtmospherePreset.IndigoRainFocus:
                    weather = WeatherPreset.LightRain;
                    baseDensity = 0.78f;
                    baseTint = new Color(0.88f, 0.94f, 1.12f, 1f);
                    baseFog = 1.22f;
                    baseSun = 0.42f;
                    rainAudio = 0.34f;
                    snowAudio = 0.00f;
                    chimesAudio = 0.00f;
                    nightAudio = 0.08f;
                    padWarmth = 0.78f;
                    defaultReason = "Deep focus cadence — calming indigo rain & warm pads";
                    break;
                case MoodAtmospherePreset.GoldenSakuraFinish:
                    weather = WeatherPreset.CherryBlossoms;
                    baseDensity = 0.85f;
                    baseTint = new Color(1.12f, 1.01f, 0.90f, 1f);
                    baseFog = 0.94f;
                    baseSun = 1.22f;
                    rainAudio = 0.00f;
                    snowAudio = 0.00f;
                    chimesAudio = 0.24f;
                    nightAudio = 0.00f;
                    padWarmth = 0.62f;
                    defaultReason = "Bright upbeat mood — soft golden sakura breeze";
                    break;
                case MoodAtmospherePreset.StarlitQuietNight:
                    weather = WeatherPreset.ShootingStars;
                    baseDensity = 0.65f;
                    baseTint = new Color(0.86f, 0.92f, 1.14f, 1f);
                    baseFog = 1.12f;
                    baseSun = 0.30f;
                    rainAudio = 0.00f;
                    snowAudio = 0.00f;
                    chimesAudio = 0.04f;
                    nightAudio = 0.28f;
                    padWarmth = 0.84f;
                    defaultReason = "Late-night quiet hours — starlit calm ambience";
                    break;
                case MoodAtmospherePreset.CrispSnowCalm:
                    weather = WeatherPreset.Snowflakes;
                    baseDensity = 0.72f;
                    baseTint = new Color(0.92f, 0.98f, 1.10f, 1f);
                    baseFog = 1.16f;
                    baseSun = 0.68f;
                    rainAudio = 0.00f;
                    snowAudio = 0.28f;
                    chimesAudio = 0.08f;
                    nightAudio = 0.06f;
                    padWarmth = 0.55f;
                    defaultReason = "Steady focus flow — crisp calm snow";
                    break;
                case MoodAtmospherePreset.WarmHearthUnwind:
                    weather = WeatherPreset.Clear;
                    baseDensity = 0.50f;
                    baseTint = new Color(1.14f, 1.00f, 0.88f, 1f);
                    baseFog = 1.04f;
                    baseSun = 0.92f;
                    rainAudio = 0.08f;
                    snowAudio = 0.00f;
                    chimesAudio = 0.10f;
                    nightAudio = 0.12f;
                    padWarmth = 0.90f;
                    defaultReason = "Evening unwind — warm amber hearth glow";
                    break;
                default:
                    weather = WeatherPreset.Clear;
                    baseDensity = 0.35f;
                    baseTint = Color.white;
                    baseFog = 1.00f;
                    baseSun = 1.05f;
                    rainAudio = 0.00f;
                    snowAudio = 0.00f;
                    chimesAudio = 0.06f;
                    nightAudio = 0.00f;
                    padWarmth = 0.25f;
                    defaultReason = "Balanced serene daylight";
                    break;
            }

            if (asmrSanctuaryClamp)
            {
                // Option 1 Visible-Hands ASMR protection: suppress storm/particle distraction cleanly
                return new MoodWeatherAtmosphereSpec
                {
                    Preset = MoodAtmospherePreset.StarlitQuietNight,
                    Weather = WeatherPreset.Clear,
                    Density01 = Mathf.Clamp01(0.25f * thermalMul),
                    BounceTint = LumenMirrorLightMath.ClampExternalBounceTint(new Color(0.95f, 0.95f, 1.06f, 1f), MaxTintDeviation),
                    FogDensityScale = 1.04f,
                    SunbeamScale = 0.45f,
                    RainAudioOffset = 0.0f,
                    SnowAudioOffset = 0.0f,
                    ChimesAudioOffset = 0.0f,
                    NightAudioOffset = 0.12f * inten,
                    PadWarmth01 = 0.85f * inten,
                    ReasonSummary = string.IsNullOrWhiteSpace(reasonSummary)
                        ? "ASMR sanctuary active — gentle quiet warmth"
                        : reasonSummary
                };
            }

            Color scaledTint = Color.Lerp(Color.white, baseTint, inten);
            scaledTint = LumenMirrorLightMath.ClampExternalBounceTint(scaledTint, MaxTintDeviation);

            return new MoodWeatherAtmosphereSpec
            {
                Preset = preset,
                Weather = weather,
                Density01 = Mathf.Clamp01(baseDensity * inten * thermalMul),
                BounceTint = scaledTint,
                FogDensityScale = Mathf.Lerp(1.0f, baseFog, inten),
                SunbeamScale = Mathf.Lerp(1.0f, baseSun, inten),
                RainAudioOffset = Mathf.Clamp01(rainAudio * inten),
                SnowAudioOffset = Mathf.Clamp01(snowAudio * inten),
                ChimesAudioOffset = Mathf.Clamp01(chimesAudio * inten),
                NightAudioOffset = Mathf.Clamp01(nightAudio * inten),
                PadWarmth01 = Mathf.Clamp01(padWarmth * inten),
                ReasonSummary = string.IsNullOrWhiteSpace(reasonSummary) ? defaultReason : reasonSummary
            };
        }

        public static MoodWeatherAtmosphereSpec Evaluate(in MoodWeatherSignalInput input)
        {
            float energy = Sanitize01(input.Energy01, 0.55f);
            float focusMin = (float.IsNaN(input.UninterruptedFocusMinutes) || float.IsInfinity(input.UninterruptedFocusMinutes))
                ? 0f
                : Mathf.Max(0f, input.UninterruptedFocusMinutes);
            float sentiment = Sanitize01(input.RecentSentiment01, 0.50f);
            float hrv = (float.IsNaN(input.OptionalHrvRelaxation01) || float.IsInfinity(input.OptionalHrvRelaxation01))
                ? -1f
                : input.OptionalHrvRelaxation01;
            float inten = Sanitize01(input.IntensityScale, 0.75f);

            string mood = (input.MoodKind ?? string.Empty).Trim();
            string slot = (input.RoutineSlot ?? string.Empty).Trim();
            string pomo = (input.PomodoroPhase ?? string.Empty).Trim();

            if (input.AsmrActive)
            {
                return BuildPresetSpec(
                    MoodAtmospherePreset.StarlitQuietNight,
                    inten,
                    input.ThermalTier,
                    asmrSanctuaryClamp: true,
                    reasonSummary: "ASMR sanctuary active — gentle quiet warmth");
            }

            if (input.JustCompletedFocusSprint)
            {
                return BuildPresetSpec(
                    MoodAtmospherePreset.GoldenSakuraFinish,
                    inten,
                    input.ThermalTier,
                    asmrSanctuaryClamp: false,
                    reasonSummary: "Focus sprint complete — golden sakura celebration");
            }

            float stressScore = 0f;
            if (focusMin >= 40f) stressScore += 0.45f;
            else if (focusMin >= 25f) stressScore += 0.25f;
            if (sentiment < 0.38f) stressScore += (0.38f - sentiment) * 1.4f;
            if (hrv >= 0f && hrv < 0.38f) stressScore += (0.38f - hrv) * 1.2f;
            if (energy < 0.30f) stressScore += 0.20f;
            stressScore = Mathf.Clamp01(stressScore);

            bool isFocusWork = string.Equals(pomo, "FocusWork", StringComparison.OrdinalIgnoreCase);
            bool isLateNight = string.Equals(slot, "LateNightSleepy", StringComparison.OrdinalIgnoreCase);
            bool isEvening = string.Equals(slot, "EveningChill", StringComparison.OrdinalIgnoreCase);
            bool isBreak = string.Equals(pomo, "ShortBreak", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(pomo, "LongBreak", StringComparison.OrdinalIgnoreCase);

            if (isFocusWork && (stressScore >= 0.40f || isLateNight || isEvening))
            {
                return BuildPresetSpec(
                    MoodAtmospherePreset.IndigoRainFocus,
                    inten,
                    input.ThermalTier,
                    asmrSanctuaryClamp: false,
                    reasonSummary: "Deep focus cadence — calming indigo rain & warm pads");
            }

            if (stressScore >= 0.48f)
            {
                return BuildPresetSpec(
                    MoodAtmospherePreset.IndigoRainFocus,
                    inten,
                    input.ThermalTier,
                    asmrSanctuaryClamp: false,
                    reasonSummary: "Busy session cadence — gentle rain to soften pace");
            }

            if (isLateNight ||
                string.Equals(mood, "Sleepy", StringComparison.OrdinalIgnoreCase) ||
                energy <= 0.28f)
            {
                return BuildPresetSpec(
                    MoodAtmospherePreset.StarlitQuietNight,
                    inten,
                    input.ThermalTier,
                    asmrSanctuaryClamp: false,
                    reasonSummary: "Late-night quiet hours — starlit calm ambience");
            }

            if (isFocusWork || string.Equals(mood, "Focused", StringComparison.OrdinalIgnoreCase))
            {
                if (focusMin >= 15f)
                {
                    return BuildPresetSpec(
                        MoodAtmospherePreset.CrispSnowCalm,
                        inten,
                        input.ThermalTier,
                        asmrSanctuaryClamp: false,
                        reasonSummary: "Steady focus flow — crisp calm snow");
                }
                return BuildPresetSpec(
                    MoodAtmospherePreset.SereneClear,
                    inten,
                    input.ThermalTier,
                    asmrSanctuaryClamp: false,
                    reasonSummary: "Clear daytime focus");
            }

            if (isEvening || isBreak || string.Equals(mood, "Cozy", StringComparison.OrdinalIgnoreCase))
            {
                return BuildPresetSpec(
                    MoodAtmospherePreset.WarmHearthUnwind,
                    inten,
                    input.ThermalTier,
                    asmrSanctuaryClamp: false,
                    reasonSummary: "Evening unwind — warm amber hearth glow");
            }

            if (string.Equals(mood, "Joyful", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mood, "Playful", StringComparison.OrdinalIgnoreCase) ||
                sentiment >= 0.72f)
            {
                return BuildPresetSpec(
                    MoodAtmospherePreset.GoldenSakuraFinish,
                    inten,
                    input.ThermalTier,
                    asmrSanctuaryClamp: false,
                    reasonSummary: "Bright upbeat mood — soft golden sakura breeze");
            }

            return BuildPresetSpec(
                MoodAtmospherePreset.SereneClear,
                inten,
                input.ThermalTier,
                asmrSanctuaryClamp: false,
                reasonSummary: "Balanced serene daylight");
        }

        /// <summary>
        /// Evaluates strict &gt;= 300 s hysteresis + dwell filtering.
        /// Never switches when autoEnabled is false or manualStageLock is true.
        /// Returns true only when ActivePreset commits a transition.
        /// </summary>
        public static bool StepHysteresis(
            ref MoodWeatherHysteresisState state,
            MoodAtmospherePreset candidate,
            double nowEpochSec,
            float dtSeconds,
            bool autoEnabled,
            bool manualStageLock,
            double hysteresisSeconds = MinHysteresisSeconds,
            float dwellSeconds = DefaultDwellSeconds)
        {
            double safeHyst = (double.IsNaN(hysteresisSeconds) || double.IsInfinity(hysteresisSeconds))
                ? MinHysteresisSeconds
                : Math.Max(MinHysteresisSeconds, hysteresisSeconds);
            float safeDwell = (float.IsNaN(dwellSeconds) || float.IsInfinity(dwellSeconds)) ? DefaultDwellSeconds : Mathf.Max(0f, dwellSeconds);
            float safeDt = (float.IsNaN(dtSeconds) || float.IsInfinity(dtSeconds)) ? 0f : Mathf.Max(0f, dtSeconds);
            if (double.IsNaN(nowEpochSec) || double.IsInfinity(nowEpochSec))
            {
                return false;
            }

            if (!state.HasInitialized)
            {
                state.HasInitialized = true;
                state.PendingPreset = state.ActivePreset;
                state.PendingDwellSec = 0f;
                if (state.LastTransitionEpochSec <= 0.0)
                {
                    state.LastTransitionEpochSec = nowEpochSec;
                }
            }

            if (!autoEnabled || manualStageLock)
            {
                state.PendingPreset = state.ActivePreset;
                state.PendingDwellSec = 0f;
                return false;
            }

            if (candidate == state.ActivePreset)
            {
                state.PendingPreset = state.ActivePreset;
                state.PendingDwellSec = 0f;
                return false;
            }

            if (candidate != state.PendingPreset)
            {
                state.PendingPreset = candidate;
                state.PendingDwellSec = safeDt;
            }
            else
            {
                state.PendingDwellSec += safeDt;
            }

            double elapsedSinceLast = nowEpochSec - state.LastTransitionEpochSec;
            if (elapsedSinceLast >= safeHyst && state.PendingDwellSec >= safeDwell)
            {
                state.ActivePreset = candidate;
                state.PendingPreset = candidate;
                state.PendingDwellSec = 0f;
                state.LastTransitionEpochSec = nowEpochSec;
                return true;
            }

            return false;
        }

        private static float Sanitize01(float v, float fallback)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return fallback;
            return Mathf.Clamp01(v);
        }
    }
}
