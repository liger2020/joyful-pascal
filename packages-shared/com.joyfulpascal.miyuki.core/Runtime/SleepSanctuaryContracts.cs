using System;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Feature #17 (C6) Bio-Synchronized ASMR Sleep Sanctuary breathing cadence presets.
    /// Every preset runs 100% zero-hardware by default; AdaptiveBioSync smoothly entrains
    /// when opt-in RAM-only mic-paced RMS or Health Connect / LAN HRV relaxation cues exist.
    /// </summary>
    public enum SleepBreathPreset
    {
        Coherent55 = 0,
        Relaxed478 = 1,
        Box4444 = 2,
        GentleDefault = 3,
        AdaptiveBioSync = 4
    }

    public enum SleepSanctuaryStage
    {
        Inactive = 0,
        Settling = 1,
        BreathEntrainment = 2,
        SleepFade = 3,
        SilentSleep = 4
    }

    public enum SleepBioSourceKind
    {
        NoneZeroHardware = 0,
        ManualTapTempo = 1,
        MicPacedRms = 2,
        LanHrvScalar = 3,
        HealthConnectHrv = 4
    }

    /// <summary>
    /// Persisted user preferences for C6 Sleep Sanctuary.
    /// STRICT PRIVACY INVARIANT: Contains preferences and timer defaults ONLY —
    /// zero raw biometrics, zero HRV/HR history, zero audio samples, and zero session logs.
    /// </summary>
    [Serializable]
    public sealed class SleepSanctuaryPreferences
    {
        public int schemaVersion = 1;
        public SleepBreathPreset preset = SleepBreathPreset.Coherent55;
        public int timerMinutes = SleepSanctuarySolver.DefaultTimerMinutes;
        public int fadeOutMinutes = SleepSanctuarySolver.DefaultFadeMinutes;
        public bool allowMicPacedBreathing;
        public bool allowLanHrvScalar;
        public bool allowHealthConnectHrv;
        public bool allowAmbientHearthDim;
        public bool softenNightLamp = true;
        public float pinkSleepBedLevel01 = 0.28f;
        public float lullabyWarmthLevel01 = 0.65f;

        public SleepSanctuaryPreferences Clone()
        {
            return new SleepSanctuaryPreferences
            {
                schemaVersion = schemaVersion,
                preset = preset,
                timerMinutes = timerMinutes,
                fadeOutMinutes = fadeOutMinutes,
                allowMicPacedBreathing = allowMicPacedBreathing,
                allowLanHrvScalar = allowLanHrvScalar,
                allowHealthConnectHrv = allowHealthConnectHrv,
                allowAmbientHearthDim = allowAmbientHearthDim,
                softenNightLamp = softenNightLamp,
                pinkSleepBedLevel01 = pinkSleepBedLevel01,
                lullabyWarmthLevel01 = lullabyWarmthLevel01
            };
        }

        public void Sanitize()
        {
            if (schemaVersion <= 0) schemaVersion = 1;
            if (!Enum.IsDefined(typeof(SleepBreathPreset), preset))
            {
                preset = SleepBreathPreset.Coherent55;
            }
            timerMinutes = Mathf.Clamp(timerMinutes, SleepSanctuarySolver.MinTimerMinutes, SleepSanctuarySolver.MaxTimerMinutes);
            int maxFade = Mathf.Min(SleepSanctuarySolver.MaxFadeMinutes, Mathf.Max(SleepSanctuarySolver.MinFadeMinutes, timerMinutes - 1));
            fadeOutMinutes = Mathf.Clamp(fadeOutMinutes, SleepSanctuarySolver.MinFadeMinutes, maxFade);
            pinkSleepBedLevel01 = SleepSanctuarySolver.Sanitize01(pinkSleepBedLevel01, 0.28f);
            lullabyWarmthLevel01 = SleepSanctuarySolver.Sanitize01(lullabyWarmthLevel01, 0.65f);
        }
    }

    /// <summary>
    /// Strictly ephemeral RAM-only relaxation cue sample. Never serialized to disk.
    /// </summary>
    public readonly struct SleepBioSignalSample
    {
        public readonly SleepBioSourceKind SourceKind;
        public readonly float RelaxationIndex01;
        public readonly float MeasuredBreathRateHz;
        public readonly double SampleEpochSec;

        public SleepBioSignalSample(
            SleepBioSourceKind sourceKind,
            float relaxationIndex01,
            float measuredBreathRateHz,
            double sampleEpochSec)
        {
            SourceKind = sourceKind;
            RelaxationIndex01 = (float.IsNaN(relaxationIndex01) || float.IsInfinity(relaxationIndex01) || relaxationIndex01 < 0f)
                ? SleepSanctuarySolver.UnavailableBioScalar
                : Mathf.Clamp01(relaxationIndex01);
            MeasuredBreathRateHz = (float.IsNaN(measuredBreathRateHz) || float.IsInfinity(measuredBreathRateHz) || measuredBreathRateHz <= 0f)
                ? 0f
                : Mathf.Clamp(measuredBreathRateHz, SleepSanctuarySolver.MinBreathRateHz, SleepSanctuarySolver.MaxBreathRateHz);
            SampleEpochSec = (double.IsNaN(sampleEpochSec) || double.IsInfinity(sampleEpochSec)) ? 0.0 : sampleEpochSec;
        }

        public static SleepBioSignalSample Unavailable =>
            new SleepBioSignalSample(SleepBioSourceKind.NoneZeroHardware, SleepSanctuarySolver.UnavailableBioScalar, 0f, 0.0);

        public bool HasSignal =>
            SourceKind != SleepBioSourceKind.NoneZeroHardware &&
            (RelaxationIndex01 >= 0f || MeasuredBreathRateHz > 0f);

        public bool IsFresh(double nowEpochSec, double maxAgeSec = SleepSanctuarySolver.BioSampleStaleSeconds)
        {
            if (!HasSignal) return false;
            if (SampleEpochSec <= 0.0 || nowEpochSec <= 0.0) return false;
            double age = nowEpochSec - SampleEpochSec;
            return age >= -5.0 && age <= maxAgeSec;
        }
    }

    /// <summary>
    /// Strictly ephemeral RAM-only LAN payload relayed between Android Health Connect / phone
    /// and Desktop Sleep Sanctuary over U18 v3 encrypted LAN Mesh. Never saved to disk.
    /// Contains ONLY an anonymized scalar [0, 1] and timestamp (zero raw HR/HRV/PII).
    /// </summary>
    [Serializable]
    public sealed class SleepSanctuaryEphemeralLanScalar
    {
        public int schemaVersion = 1;
        public float relaxationIndex01 = SleepSanctuarySolver.UnavailableBioScalar;
        public int sourceKind = (int)SleepBioSourceKind.LanHrvScalar;
        public long sentAtUtcMs;
        public int ttlMs = 45000;
    }

    public readonly struct SleepSanctuaryEvaluation
    {
        public readonly SleepSanctuaryStage Stage;
        public readonly SleepBreathPreset ActivePreset;
        public readonly float TargetBreathRateHz;
        public readonly float BreathCyclePhase01;
        public readonly string BreathCueLabel;
        public readonly float ElapsedSeconds;
        public readonly float RemainingSeconds;
        public readonly float AudioFadeGain01;
        public readonly float LullabyWarmth01;
        public readonly float PinkSleepBed01;
        public readonly float WarmthTintR;
        public readonly float WarmthTintG;
        public readonly float WarmthTintB;
        public readonly bool WarmthTintActive;
        public readonly int AmbientHearthKelvin;
        public readonly float AmbientHearthBrightness01;
        public readonly SleepBioSourceKind ActiveBioSource;
        public readonly float EffectiveRelaxation01;
        public readonly bool ShouldLockAsmrPose;
        public readonly bool ShouldMuteEndChime;
        public readonly string StatusSummary;

        public SleepSanctuaryEvaluation(
            SleepSanctuaryStage stage,
            SleepBreathPreset activePreset,
            float targetBreathRateHz,
            float breathCyclePhase01,
            string breathCueLabel,
            float elapsedSeconds,
            float remainingSeconds,
            float audioFadeGain01,
            float lullabyWarmth01,
            float pinkSleepBed01,
            float warmthTintR,
            float warmthTintG,
            float warmthTintB,
            bool warmthTintActive,
            int ambientHearthKelvin,
            float ambientHearthBrightness01,
            SleepBioSourceKind activeBioSource,
            float effectiveRelaxation01,
            bool shouldLockAsmrPose,
            bool shouldMuteEndChime,
            string statusSummary)
        {
            Stage = stage;
            ActivePreset = activePreset;
            TargetBreathRateHz = targetBreathRateHz;
            BreathCyclePhase01 = breathCyclePhase01;
            BreathCueLabel = breathCueLabel ?? string.Empty;
            ElapsedSeconds = elapsedSeconds;
            RemainingSeconds = remainingSeconds;
            AudioFadeGain01 = audioFadeGain01;
            LullabyWarmth01 = lullabyWarmth01;
            PinkSleepBed01 = pinkSleepBed01;
            WarmthTintR = warmthTintR;
            WarmthTintG = warmthTintG;
            WarmthTintB = warmthTintB;
            WarmthTintActive = warmthTintActive;
            AmbientHearthKelvin = ambientHearthKelvin;
            AmbientHearthBrightness01 = ambientHearthBrightness01;
            ActiveBioSource = activeBioSource;
            EffectiveRelaxation01 = effectiveRelaxation01;
            ShouldLockAsmrPose = shouldLockAsmrPose;
            ShouldMuteEndChime = shouldMuteEndChime;
            StatusSummary = statusSummary ?? string.Empty;
        }
    }

    /// <summary>
    /// Deterministic pure solver for Feature #17 (C6) Bio-Synchronized ASMR Sleep Sanctuary.
    /// Zero Unity scene dependencies; mirrored 1:1 in Android Kotlin SleepSanctuaryEngine.kt.
    /// </summary>
    public static class SleepSanctuarySolver
    {
        public const float MinBreathRateHz = 0.0526f;
        public const float MaxBreathRateHz = 0.30f;
        public const float AdaptiveMinBreathRateHz = 0.06f;
        public const float AdaptiveMaxBreathRateHz = 0.24f;

        public const float Coherent55Hz = 0.0917f;     // 5.5 breaths/min (~10.91 s cycle)
        public const float Relaxed478Hz = 0.0526f;     // 4-7-8 pattern (19.0 s cycle)
        public const float Box4444Hz = 0.0625f;        // 4-4-4-4 pattern (16.0 s cycle)
        public const float GentleDefaultHz = 0.12f;    // 7.2 breaths/min (~8.33 s cycle)

        public const int MinTimerMinutes = 5;
        public const int MaxTimerMinutes = 90;
        public const int DefaultTimerMinutes = 25;
        public const int MinFadeMinutes = 1;
        public const int MaxFadeMinutes = 20;
        public const int DefaultFadeMinutes = 6;
        public const float SettlingDurationSeconds = 90f;

        public const float UnavailableBioScalar = -1f;
        public const double BioSampleStaleSeconds = 45.0;
        public const float MaxWarmthTintDeviation = 0.18f;
        public const float MinWarmthChannel = 1f - MaxWarmthTintDeviation; // 0.82
        public const float MaxWarmthChannel = 1f + MaxWarmthTintDeviation; // 1.18
        public const float AmbientHearthMaxHz = 10f;
        public const long AmbientHearthMinIntervalMs = 100L;
        public const int AmbientHearthMinKelvin = 2200;
        public const int AmbientHearthMaxKelvin = 2700;
        public const float ExponentialFadeDecayK = 4.0f;

        /// <summary>
        /// F5-vetted wellness notice: zero medical/clinical claims and zero exclusivity framing.
        /// </summary>
        public const string NonMedicalWellnessNotice =
            "Wellness wind-down companion only — not a medical device or sleep disorder treatment. Optional breath or HRV cues stay in RAM only and are never saved to disk.";

        public static float Sanitize01(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
            return Mathf.Clamp01(value);
        }

        public static float ResolvePresetBaseHz(SleepBreathPreset preset)
        {
            switch (preset)
            {
                case SleepBreathPreset.Coherent55: return Coherent55Hz;
                case SleepBreathPreset.Relaxed478: return Relaxed478Hz;
                case SleepBreathPreset.Box4444: return Box4444Hz;
                case SleepBreathPreset.GentleDefault: return GentleDefaultHz;
                case SleepBreathPreset.AdaptiveBioSync: return Coherent55Hz;
                default: return Coherent55Hz;
            }
        }

        public static string FormatPresetLabel(SleepBreathPreset preset)
        {
            switch (preset)
            {
                case SleepBreathPreset.Coherent55: return "Coherent 5.5 BPM";
                case SleepBreathPreset.Relaxed478: return "4-7-8 Relaxed";
                case SleepBreathPreset.Box4444: return "Box 4-4-4-4";
                case SleepBreathPreset.GentleDefault: return "Gentle 7.2 BPM";
                case SleepBreathPreset.AdaptiveBioSync: return "Adaptive Bio-Sync";
                default: return "Coherent 5.5 BPM";
            }
        }

        /// <summary>
        /// Maps an optional ephemeral relaxation scalar [0, 1] and/or measured breathing cadence (Hz)
        /// into a bounded entrainment target strictly within [AdaptiveMinBreathRateHz, AdaptiveMaxBreathRateHz].
        /// When unavailable (-1f and <= 0), falls back cleanly to Coherent55Hz (0.0917 Hz).
        /// </summary>
        public static float ComputeAdaptiveBreathRateHz(float relaxationIndex01, float measuredBreathHz)
        {
            bool hasRelax = !float.IsNaN(relaxationIndex01) && !float.IsInfinity(relaxationIndex01) && relaxationIndex01 >= 0f;
            bool hasMeasured = !float.IsNaN(measuredBreathHz) && !float.IsInfinity(measuredBreathHz) && measuredBreathHz > 0f;

            if (!hasRelax && !hasMeasured)
            {
                return Coherent55Hz;
            }

            float relaxHz = Coherent55Hz;
            if (hasRelax)
            {
                float r = Mathf.Clamp01(relaxationIndex01);
                // Tense (0.0) -> gently meet user at 0.15 Hz (9 BPM); deeply calm (1.0) -> 0.075 Hz (4.5 BPM)
                relaxHz = Mathf.Lerp(0.15f, 0.075f, r);
            }

            if (hasMeasured)
            {
                float clampedMeasured = Mathf.Clamp(measuredBreathHz, MinBreathRateHz, MaxBreathRateHz);
                // Pace ~12% slower than measured cadence to gently guide downshift without forcing air hunger
                float pacedHz = Mathf.Clamp(clampedMeasured * 0.88f, AdaptiveMinBreathRateHz, AdaptiveMaxBreathRateHz);
                if (!hasRelax)
                {
                    return pacedHz;
                }
                return Mathf.Clamp(0.55f * relaxHz + 0.45f * pacedHz, AdaptiveMinBreathRateHz, AdaptiveMaxBreathRateHz);
            }

            return Mathf.Clamp(relaxHz, AdaptiveMinBreathRateHz, AdaptiveMaxBreathRateHz);
        }

        /// <summary>
        /// Smooth monotonic exponential fadeout curve mapping progress [0, 1] -> gain [1.0, 0.0]
        /// with exact endpoints (0 -> 1.0, 1 -> 0.0) and zero abrupt drop or end-chime.
        /// </summary>
        public static float ComputeExponentialFadeGain(float progress01)
        {
            if (float.IsNaN(progress01) || float.IsInfinity(progress01) || progress01 <= 0f) return 1f;
            if (progress01 >= 1f) return 0f;
            double expNegK = Math.Exp(-ExponentialFadeDecayK);
            double numer = Math.Exp(-ExponentialFadeDecayK * progress01) - expNegK;
            double denom = 1.0 - expNegK;
            double gain = numer / denom;
            return Mathf.Clamp01((float)gain);
        }

        /// <summary>
        /// Computes human-readable breathing phase cue for a normalized cycle phase in [0, 1).
        /// </summary>
        public static string EvaluateBreathCue(SleepBreathPreset preset, float cyclePhase01)
        {
            float p = Wrap01(cyclePhase01);
            switch (preset)
            {
                case SleepBreathPreset.Relaxed478:
                    // 4s inhale (0..4/19), 7s hold (4/19..11/19), 8s exhale (11/19..1)
                    if (p < (4f / 19f)) return "Inhale softly (4s)";
                    if (p < (11f / 19f)) return "Hold gently (7s)";
                    return "Exhale slowly (8s)";
                case SleepBreathPreset.Box4444:
                    if (p < 0.25f) return "Inhale (4s)";
                    if (p < 0.50f) return "Hold softly (4s)";
                    if (p < 0.75f) return "Exhale (4s)";
                    return "Rest (4s)";
                default:
                    // Coherent / Gentle / Adaptive: 45% inhale, 55% slightly longer exhale
                    return p < 0.45f ? "Inhale softly" : "Exhale slowly";
            }
        }

        /// <summary>
        /// Pure deterministic evaluation of the 4-stage wind-down sanctuary state.
        /// </summary>
        public static SleepSanctuaryEvaluation Evaluate(
            SleepSanctuaryPreferences prefs,
            bool isActive,
            float elapsedSeconds,
            bool forceFadeNow,
            float fadeStartElapsedSec,
            SleepBioSignalSample bioSample,
            double nowEpochSec,
            float breathCyclePhase01)
        {
            SleepSanctuaryPreferences safePrefs = prefs != null ? prefs.Clone() : new SleepSanctuaryPreferences();
            safePrefs.Sanitize();

            if (!isActive)
            {
                return new SleepSanctuaryEvaluation(
                    stage: SleepSanctuaryStage.Inactive,
                    activePreset: safePrefs.preset,
                    targetBreathRateHz: 0f,
                    breathCyclePhase01: 0f,
                    breathCueLabel: "Ready",
                    elapsedSeconds: 0f,
                    remainingSeconds: safePrefs.timerMinutes * 60f,
                    audioFadeGain01: 0f,
                    lullabyWarmth01: 0f,
                    pinkSleepBed01: 0f,
                    warmthTintR: 1f,
                    warmthTintG: 1f,
                    warmthTintB: 1f,
                    warmthTintActive: false,
                    ambientHearthKelvin: AmbientHearthMaxKelvin,
                    ambientHearthBrightness01: 0f,
                    activeBioSource: SleepBioSourceKind.NoneZeroHardware,
                    effectiveRelaxation01: UnavailableBioScalar,
                    shouldLockAsmrPose: false,
                    shouldMuteEndChime: true,
                    statusSummary: $"Ready · {FormatPresetLabel(safePrefs.preset)} ({safePrefs.timerMinutes}m)");
            }

            float safeElapsed = (float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds)) ? 0f : Mathf.Max(0f, elapsedSeconds);
            float totalSec = safePrefs.timerMinutes * 60f;
            float fadeDurSec = Mathf.Min(safePrefs.fadeOutMinutes * 60f, Mathf.Max(30f, totalSec * 0.5f));

            float effectiveFadeStart = totalSec - fadeDurSec;
            if (forceFadeNow)
            {
                float safeForceStart = (float.IsNaN(fadeStartElapsedSec) || float.IsInfinity(fadeStartElapsedSec))
                    ? safeElapsed
                    : Mathf.Max(0f, fadeStartElapsedSec);
                effectiveFadeStart = Mathf.Min(effectiveFadeStart, safeForceStart);
                totalSec = Mathf.Min(totalSec, effectiveFadeStart + fadeDurSec);
            }

            float remaining = Mathf.Max(0f, totalSec - safeElapsed);
            float settlingDur = Mathf.Min(SettlingDurationSeconds, Mathf.Max(15f, effectiveFadeStart * 0.25f));

            SleepSanctuaryStage stage;
            float audioFadeGain;
            float dimProgress;
            if (safeElapsed >= totalSec)
            {
                stage = SleepSanctuaryStage.SilentSleep;
                audioFadeGain = 0f;
                dimProgress = 1f;
            }
            else if (safeElapsed >= effectiveFadeStart)
            {
                stage = SleepSanctuaryStage.SleepFade;
                float fadeProgress = fadeDurSec > 0.01f ? Mathf.Clamp01((safeElapsed - effectiveFadeStart) / fadeDurSec) : 1f;
                audioFadeGain = ComputeExponentialFadeGain(fadeProgress);
                dimProgress = Mathf.Lerp(0.55f, 1.0f, fadeProgress);
            }
            else if (safeElapsed < settlingDur)
            {
                stage = SleepSanctuaryStage.Settling;
                audioFadeGain = 1f;
                dimProgress = Mathf.Lerp(0.15f, 0.35f, settlingDur > 0.01f ? Mathf.Clamp01(safeElapsed / settlingDur) : 1f);
            }
            else
            {
                stage = SleepSanctuaryStage.BreathEntrainment;
                audioFadeGain = 1f;
                float entrainSpan = Mathf.Max(1f, effectiveFadeStart - settlingDur);
                float entrainProg = Mathf.Clamp01((safeElapsed - settlingDur) / entrainSpan);
                dimProgress = Mathf.Lerp(0.35f, 0.55f, entrainProg);
            }

            bool bioAllowed = IsBioSourceAllowed(bioSample.SourceKind, safePrefs);
            bool bioFresh = bioAllowed && bioSample.IsFresh(nowEpochSec);
            SleepBioSourceKind activeSource = bioFresh ? bioSample.SourceKind : SleepBioSourceKind.NoneZeroHardware;
            float effRelax = bioFresh ? bioSample.RelaxationIndex01 : UnavailableBioScalar;

            float baseTargetHz;
            if (safePrefs.preset == SleepBreathPreset.AdaptiveBioSync)
            {
                baseTargetHz = bioFresh
                    ? ComputeAdaptiveBreathRateHz(bioSample.RelaxationIndex01, bioSample.MeasuredBreathRateHz)
                    : Coherent55Hz;
            }
            else
            {
                baseTargetHz = ResolvePresetBaseHz(safePrefs.preset);
            }

            // Gently step down during Settling -> BreathEntrainment -> SleepFade -> SilentSleep
            float targetHz;
            if (stage == SleepSanctuaryStage.Settling)
            {
                float settleProg = settlingDur > 0.01f ? Mathf.Clamp01(safeElapsed / settlingDur) : 1f;
                targetHz = Mathf.Lerp(Mathf.Min(0.16f, baseTargetHz * 1.25f), baseTargetHz, settleProg);
            }
            else if (stage == SleepSanctuaryStage.SilentSleep)
            {
                targetHz = Mathf.Max(MinBreathRateHz, baseTargetHz * 0.90f);
            }
            else
            {
                targetHz = baseTargetHz;
            }
            targetHz = Mathf.Clamp(targetHz, MinBreathRateHz, MaxBreathRateHz);

            float phase01 = Wrap01(breathCyclePhase01);
            string cue = stage == SleepSanctuaryStage.SilentSleep
                ? "Silent sleep"
                : EvaluateBreathCue(safePrefs.preset, phase01);

            float lullaby = safePrefs.lullabyWarmthLevel01 * audioFadeGain;
            float pinkBed = safePrefs.pinkSleepBedLevel01 * audioFadeGain;

            // Cel-safe warm night dimming strictly bounded inside [0.82, 1.18] (<= +/-18% deviation)
            float tintR = 1f;
            float tintG = 1f;
            float tintB = 1f;
            bool tintActive = safePrefs.softenNightLamp;
            if (tintActive)
            {
                tintR = Mathf.Clamp(Mathf.Lerp(1.04f, 0.92f, dimProgress), MinWarmthChannel, MaxWarmthChannel);
                tintG = Mathf.Clamp(Mathf.Lerp(0.95f, 0.86f, dimProgress), MinWarmthChannel, MaxWarmthChannel);
                tintB = Mathf.Clamp(Mathf.Lerp(0.86f, 0.82f, dimProgress), MinWarmthChannel, MaxWarmthChannel);
            }

            int hearthKelvin = Mathf.RoundToInt(Mathf.Lerp(AmbientHearthMaxKelvin, AmbientHearthMinKelvin, dimProgress));
            float hearthBright = Mathf.Clamp(Mathf.Lerp(0.42f, 0.05f, dimProgress), 0.05f, 0.45f);

            int remMin = Mathf.CeilToInt(remaining / 60f);
            string bioTag = activeSource == SleepBioSourceKind.NoneZeroHardware
                ? "Zero-HW"
                : activeSource.ToString();
            string stageText = stage == SleepSanctuaryStage.SilentSleep
                ? "Silent Sleep (0% audio)"
                : $"{stage} · {remMin}m left · {targetHz * 60f:F1} BPM ({bioTag})";

            return new SleepSanctuaryEvaluation(
                stage: stage,
                activePreset: safePrefs.preset,
                targetBreathRateHz: targetHz,
                breathCyclePhase01: phase01,
                breathCueLabel: cue,
                elapsedSeconds: safeElapsed,
                remainingSeconds: remaining,
                audioFadeGain01: audioFadeGain,
                lullabyWarmth01: lullaby,
                pinkSleepBed01: pinkBed,
                warmthTintR: tintR,
                warmthTintG: tintG,
                warmthTintB: tintB,
                warmthTintActive: tintActive,
                ambientHearthKelvin: hearthKelvin,
                ambientHearthBrightness01: hearthBright,
                activeBioSource: activeSource,
                effectiveRelaxation01: effRelax,
                shouldLockAsmrPose: true,
                shouldMuteEndChime: true,
                statusSummary: stageText);
        }

        public static bool IsBioSourceAllowed(SleepBioSourceKind kind, SleepSanctuaryPreferences prefs)
        {
            if (prefs == null) return false;
            switch (kind)
            {
                case SleepBioSourceKind.ManualTapTempo: return true;
                case SleepBioSourceKind.MicPacedRms: return prefs.allowMicPacedBreathing;
                case SleepBioSourceKind.LanHrvScalar: return prefs.allowLanHrvScalar;
                case SleepBioSourceKind.HealthConnectHrv: return prefs.allowHealthConnectHrv;
                default: return false;
            }
        }

        /// <summary>
        /// Zero-hardware RAM-only breathing cadence estimator from a rolling mic RMS envelope array.
        /// Detects gentle breath-swell peaks without storing raw audio samples.
        /// Returns true if at least 2 regular peaks within [0.055 Hz, 0.35 Hz] are detected.
        /// </summary>
        public static bool EstimateBreathCadenceFromRmsEnvelope(
            float[] rmsHistory,
            int count,
            float sampleIntervalSec,
            out float breathRateHz,
            out float relaxation01)
        {
            breathRateHz = 0f;
            relaxation01 = UnavailableBioScalar;
            if (rmsHistory == null || count < 12 || !float.IsFinite(sampleIntervalSec) || sampleIntervalSec <= 0.005f)
            {
                return false;
            }

            int n = Mathf.Min(count, rmsHistory.Length);
            double sum = 0.0;
            float maxVal = 0f;
            for (int i = 0; i < n; i++)
            {
                float v = SanitizeNonNegative(rmsHistory[i]);
                sum += v;
                if (v > maxVal) maxVal = v;
            }
            if (maxVal < 0.015f) return false;
            float mean = (float)(sum / n);
            float threshold = mean + (maxVal - mean) * 0.35f;
            int minPeakSeparation = Mathf.Max(2, Mathf.RoundToInt(2.5f / sampleIntervalSec));

            int lastPeakIdx = -minPeakSeparation - 1;
            int intervalCount = 0;
            double intervalSumSec = 0.0;
            for (int i = 1; i < n - 1; i++)
            {
                float prev = SanitizeNonNegative(rmsHistory[i - 1]);
                float cur = SanitizeNonNegative(rmsHistory[i]);
                float next = SanitizeNonNegative(rmsHistory[i + 1]);
                if (cur >= threshold && cur >= prev && cur > next && (i - lastPeakIdx) >= minPeakSeparation)
                {
                    if (lastPeakIdx >= 0)
                    {
                        float dtSec = (i - lastPeakIdx) * sampleIntervalSec;
                        if (dtSec >= 2.8f && dtSec <= 18.5f)
                        {
                            intervalSumSec += dtSec;
                            intervalCount++;
                        }
                    }
                    lastPeakIdx = i;
                }
            }

            if (intervalCount < 1) return false;
            double avgPeriodSec = intervalSumSec / intervalCount;
            if (avgPeriodSec <= 0.01) return false;

            float hz = Mathf.Clamp((float)(1.0 / avgPeriodSec), MinBreathRateHz, MaxBreathRateHz);
            breathRateHz = hz;
            // Slower breathing (<= 0.08 Hz) maps toward higher relaxation (1.0), faster (>= 0.24 Hz) toward 0.1
            relaxation01 = Mathf.Clamp01(1f - Mathf.InverseLerp(0.075f, 0.24f, hz));
            return true;
        }

        /// <summary>
        /// Converts optional ephemeral Health Connect RMSSD (ms) & resting HR (bpm) into a single
        /// anonymized relaxation scalar [0, 1]. Raw physiological values are never persisted.
        /// </summary>
        public static float NormalizeHrvAndHrToRelaxationScalar(float rmssdMs, float heartRateBpm)
        {
            bool hasHrv = !float.IsNaN(rmssdMs) && !float.IsInfinity(rmssdMs) && rmssdMs > 0f;
            bool hasHr = !float.IsNaN(heartRateBpm) && !float.IsInfinity(heartRateBpm) && heartRateBpm > 25f && heartRateBpm < 220f;
            if (!hasHrv && !hasHr) return UnavailableBioScalar;

            float hrvScore = hasHrv ? Mathf.Clamp01(Mathf.InverseLerp(18f, 95f, rmssdMs)) : 0.5f;
            float hrScore = hasHr ? Mathf.Clamp01(1f - Mathf.InverseLerp(52f, 96f, heartRateBpm)) : 0.5f;
            if (hasHrv && hasHr) return Mathf.Clamp01(0.65f * hrvScore + 0.35f * hrScore);
            return hasHrv ? hrvScore : hrScore;
        }

        /// <summary>
        /// Enforces Ambient Hearth <= 10 Hz update rate ceiling (minimum 100 ms between commands).
        /// </summary>
        public static bool ShouldAllowAmbientHearthUpdate(long lastUpdateMs, long nowMs)
        {
            if (lastUpdateMs <= 0L) return true;
            return (nowMs - lastUpdateMs) >= AmbientHearthMinIntervalMs;
        }

        public static float Wrap01(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 0f;
            float wrapped = value % 1f;
            return wrapped < 0f ? wrapped + 1f : wrapped;
        }

        private static float SanitizeNonNegative(float value)
        {
            return float.IsFinite(value) ? Mathf.Max(0f, value) : 0f;
        }
    }
}
