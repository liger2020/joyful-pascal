using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Feature #23 (F4) — Zero-Cloud Vocal &amp; Cadence Fatigue Guardian ("Gentle Sense").
    /// Pure classical CPU DSP (&lt;0.5% single core, 0 MB GPU VRAM) over transient RAM-only ring buffers:
    ///   - Vocal pitch-variance flatness (autocorrelation F0 in 85–420 Hz) + RMS droop
    ///   - Anonymized interaction/typing burst-pause timestamps ONLY (zero keystroke characters)
    ///   - Neurodivergent-friendly sensitivity profiles &amp; glass-box "Why did you notice?" attribution
    ///   - Direct IMoodBiometricSignalSource bridge into C14 Mood Weather (returns -1f when opted out)
    /// Strictly opt-in (MasterOptIn defaults to OFF) with per-signal kill switches and instant RAM purge.
    /// 1:1 mirrored in Android GentleSenseEngine.kt and verified against tests/golden/f4_gentle_sense_vectors.json.
    /// </summary>
    public enum GentleSenseSensitivityProfile
    {
        Standard = 0,
        WideCadence = 1,
        QuietMinimal = 2
    }

    public enum GentleSenseTier
    {
        Inactive = 0,
        WarmingUp = 1,
        Fresh = 2,
        MildDrift = 3,
        RestRecommended = 4
    }

    /// <summary>
    /// Persisted preferences ONLY. Strictly zero biometric samples, vocal frames, or timestamps stored.
    /// </summary>
    [Serializable]
    public sealed class GentleSensePreferences
    {
        public int schemaVersion = 1;
        public bool masterOptIn = false;
        public bool vocalProsodyEnabled = true;
        public bool cadenceTimestampsEnabled = true;
        public bool feedMoodWeatherEnabled = true;
        public bool gentleBreakNudgesEnabled = true;
        public string sensitivityProfile = GentleSenseSolver.ProfileStandard;
        public int nudgeCooldownMinutes = 25;
        public float calibratedF0CvBaseline = 0.14f;
        public float calibratedCadenceCvBaseline = 0.45f;
        public long updatedAtUtcMs = 0L;

        public GentleSensePreferences Clone()
        {
            return new GentleSensePreferences
            {
                schemaVersion = schemaVersion,
                masterOptIn = masterOptIn,
                vocalProsodyEnabled = vocalProsodyEnabled,
                cadenceTimestampsEnabled = cadenceTimestampsEnabled,
                feedMoodWeatherEnabled = feedMoodWeatherEnabled,
                gentleBreakNudgesEnabled = gentleBreakNudgesEnabled,
                sensitivityProfile = sensitivityProfile,
                nudgeCooldownMinutes = nudgeCooldownMinutes,
                calibratedF0CvBaseline = calibratedF0CvBaseline,
                calibratedCadenceCvBaseline = calibratedCadenceCvBaseline,
                updatedAtUtcMs = updatedAtUtcMs
            };
        }

        public void Sanitize()
        {
            schemaVersion = 1;
            sensitivityProfile = GentleSenseSolver.ToProfileString(GentleSenseSolver.ParseProfile(sensitivityProfile));
            nudgeCooldownMinutes = Math.Clamp(nudgeCooldownMinutes, 15, 180);
            if (float.IsNaN(calibratedF0CvBaseline) || float.IsInfinity(calibratedF0CvBaseline))
                calibratedF0CvBaseline = 0.14f;
            calibratedF0CvBaseline = Math.Clamp(calibratedF0CvBaseline, 0.06f, 0.30f);
            if (float.IsNaN(calibratedCadenceCvBaseline) || float.IsInfinity(calibratedCadenceCvBaseline))
                calibratedCadenceCvBaseline = 0.45f;
            calibratedCadenceCvBaseline = Math.Clamp(calibratedCadenceCvBaseline, 0.20f, 1.20f);
            if (updatedAtUtcMs < 0L) updatedAtUtcMs = 0L;
        }
    }

    public readonly struct GentleSenseVocalFeatureSample
    {
        public readonly double EpochSec;
        public readonly float F0Hz;
        public readonly float Rms01;
        public readonly bool IsVoiced;

        public GentleSenseVocalFeatureSample(double epochSec, float f0Hz, float rms01, bool isVoiced)
        {
            EpochSec = epochSec;
            F0Hz = f0Hz;
            Rms01 = rms01;
            IsVoiced = isVoiced;
        }
    }

    public sealed class GentleSenseEvaluation
    {
        public GentleSenseTier Tier;
        public bool HasSufficientSignal;
        public float FatigueScore01;
        public float RelaxationIndex01 = -1f;
        public float VocalFlatness01;
        public float CadenceIrregularity01;
        public float SessionDuration01;
        public float LateNight01;
        public int VocalSampleCount;
        public int CadenceSampleCount;
        public float WarmthTintR = 1f;
        public float WarmthTintG = 1f;
        public float WarmthTintB = 1f;
        public bool ShouldSuggestGentleBreak;
        public string GlassBoxSummary = string.Empty;
        public string SuggestedGentleNudge = string.Empty;
    }

    /// <summary>
    /// Transient RAM-only circular feature buffer. Never serialized to disk; zeroed immediately on Purge().
    /// </summary>
    public sealed class GentleSenseRamWindow
    {
        public const int MaxVocalSamples = 32;
        public const int MaxCadenceTimestamps = 96;
        public const double WindowHorizonSeconds = 180.0;
        public const double MinCadenceGapSeconds = 0.03;
        public const double MaxActiveIntervalSeconds = 8.0;

        private readonly GentleSenseVocalFeatureSample[] _vocalRing = new GentleSenseVocalFeatureSample[MaxVocalSamples];
        private int _vocalHead;
        private int _vocalCount;

        private readonly double[] _cadenceRing = new double[MaxCadenceTimestamps];
        private int _cadenceHead;
        private int _cadenceCount;
        private double _lastCadenceEpochSec = double.NegativeInfinity;

        public int VocalSampleCount => _vocalCount;
        public int CadenceTimestampCount => _cadenceCount;

        public void PushVocalSample(in GentleSenseVocalFeatureSample sample)
        {
            if (double.IsNaN(sample.EpochSec) || double.IsInfinity(sample.EpochSec)) return;
            _vocalRing[_vocalHead] = sample;
            _vocalHead = (_vocalHead + 1) % MaxVocalSamples;
            if (_vocalCount < MaxVocalSamples) _vocalCount++;
        }

        public void PushCadenceTimestamp(double epochSec)
        {
            if (double.IsNaN(epochSec) || double.IsInfinity(epochSec) || epochSec < 0.0) return;
            if (_cadenceCount > 0 && epochSec < _lastCadenceEpochSec) return;
            if (_cadenceCount > 0 && (epochSec - _lastCadenceEpochSec) < MinCadenceGapSeconds) return;

            _cadenceRing[_cadenceHead] = epochSec;
            _cadenceHead = (_cadenceHead + 1) % MaxCadenceTimestamps;
            if (_cadenceCount < MaxCadenceTimestamps) _cadenceCount++;
            _lastCadenceEpochSec = epochSec;
        }

        public void CollectActiveVocalSamples(double nowEpochSec, List<GentleSenseVocalFeatureSample> dest)
        {
            dest.Clear();
            int start = (_vocalHead - _vocalCount + MaxVocalSamples) % MaxVocalSamples;
            double cutoff = nowEpochSec - WindowHorizonSeconds;
            for (int i = 0; i < _vocalCount; i++)
            {
                GentleSenseVocalFeatureSample s = _vocalRing[(start + i) % MaxVocalSamples];
                if (s.EpochSec >= cutoff && s.EpochSec <= nowEpochSec + 1.0)
                {
                    dest.Add(s);
                }
            }
        }

        public void CollectActiveCadenceIntervals(double nowEpochSec, List<float> destIntervalsSec)
        {
            destIntervalsSec.Clear();
            if (_cadenceCount < 2) return;
            int start = (_cadenceHead - _cadenceCount + MaxCadenceTimestamps) % MaxCadenceTimestamps;
            double cutoff = nowEpochSec - WindowHorizonSeconds;
            double prev = double.NaN;
            for (int i = 0; i < _cadenceCount; i++)
            {
                double ts = _cadenceRing[(start + i) % MaxCadenceTimestamps];
                if (ts < cutoff || ts > nowEpochSec + 1.0) continue;
                if (!double.IsNaN(prev))
                {
                    double dt = ts - prev;
                    if (dt >= MinCadenceGapSeconds && dt <= MaxActiveIntervalSeconds)
                    {
                        destIntervalsSec.Add((float)dt);
                    }
                }
                prev = ts;
            }
        }

        public void PurgeVocal()
        {
            Array.Clear(_vocalRing, 0, _vocalRing.Length);
            _vocalHead = 0;
            _vocalCount = 0;
        }

        public void PurgeCadence()
        {
            Array.Clear(_cadenceRing, 0, _cadenceRing.Length);
            _cadenceHead = 0;
            _cadenceCount = 0;
            _lastCadenceEpochSec = double.NegativeInfinity;
        }

        public void Purge()
        {
            PurgeVocal();
            PurgeCadence();
        }
    }

    public static class GentleSenseSolver
    {
        public const string ProfileStandard = "standard";
        public const string ProfileWideCadence = "wide_cadence";
        public const string ProfileQuietMinimal = "quiet_minimal";

        public const float MinVoicedHz = 85f;
        public const float MaxVoicedHz = 420f;
        public const float MinVoicedRms = 0.012f;
        public const float MinAutocorrVoicing = 0.45f;
        public const float MaxVoicedZcr = 0.35f;
        public const int MinVoicedFramesForSignal = 4;
        public const int MinCadenceIntervalsForSignal = 6;
        public const float MaxWarmthTintDeviation = 0.18f;

        public const string NonDiagnosticNotice =
            "Gentle Sense uses transient RAM-only acoustic & timing heuristics on your device—zero cloud, zero keystroke content, zero medical diagnosis.";

        public static GentleSenseSensitivityProfile ParseProfile(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return GentleSenseSensitivityProfile.Standard;
            return raw.Trim().ToLowerInvariant() switch
            {
                ProfileWideCadence => GentleSenseSensitivityProfile.WideCadence,
                ProfileQuietMinimal => GentleSenseSensitivityProfile.QuietMinimal,
                _ => GentleSenseSensitivityProfile.Standard
            };
        }

        public static string ToProfileString(GentleSenseSensitivityProfile profile)
        {
            return profile switch
            {
                GentleSenseSensitivityProfile.WideCadence => ProfileWideCadence,
                GentleSenseSensitivityProfile.QuietMinimal => ProfileQuietMinimal,
                _ => ProfileStandard
            };
        }

        public static string ToTierString(GentleSenseTier tier)
        {
            return tier switch
            {
                GentleSenseTier.WarmingUp => "warming_up",
                GentleSenseTier.Fresh => "fresh",
                GentleSenseTier.MildDrift => "mild_drift",
                GentleSenseTier.RestRecommended => "rest_recommended",
                _ => "inactive"
            };
        }

        /// <summary>
        /// Deterministic autocorrelation F0 pitch estimator over a single mono PCM frame (16 kHz typical).
        /// Processes strictly in RAM and returns only scalar acoustic descriptors.
        /// </summary>
        public static GentleSenseVocalFeatureSample AnalyzeVocalPcmFrame(
            float[] monoSamples,
            int offset,
            int length,
            int sampleRate,
            double epochSec)
        {
            if (monoSamples == null || length < 128 || offset < 0 || offset + length > monoSamples.Length || sampleRate < 8000)
            {
                return new GentleSenseVocalFeatureSample(epochSec, 0f, 0f, false);
            }

            // 1. Compute mean for DC removal
            double sum = 0.0;
            for (int i = 0; i < length; i++)
            {
                float s = monoSamples[offset + i];
                if (float.IsFinite(s)) sum += s;
            }
            float mean = (float)(sum / length);

            // 2. Compute AC energy (RMS) and zero-crossing rate
            double energy = 0.0;
            int crossings = 0;
            float prev = 0f;
            for (int i = 0; i < length; i++)
            {
                float raw = monoSamples[offset + i];
                float v = (float.IsFinite(raw) ? raw : 0f) - mean;
                energy += v * v;
                if (i > 0 && ((prev >= 0f && v < 0f) || (prev < 0f && v >= 0f)))
                {
                    crossings++;
                }
                prev = v;
            }

            float rms = (float)Math.Sqrt(energy / length);
            float rms01 = Math.Clamp(rms * 4.0f, 0f, 1f);
            float zcr = crossings / (float)(length - 1);

            if (rms < MinVoicedRms || zcr > MaxVoicedZcr || energy <= 1e-9)
            {
                return new GentleSenseVocalFeatureSample(epochSec, 0f, rms01, false);
            }

            // 3. Normalized autocorrelation across 85–420 Hz voiced pitch band.
            // Use first-peak selection (>= 90% of global peak) + 3-point parabolic interpolation
            // so fundamental periods T are never misclassified as 2*T / 3*T subharmonics.
            int minLag = Math.Max(8, (int)Math.Floor(sampleRate / MaxVoicedHz));
            int maxLag = Math.Min(length / 2, (int)Math.Ceiling(sampleRate / MinVoicedHz));
            if (minLag >= maxLag)
            {
                return new GentleSenseVocalFeatureSample(epochSec, 0f, rms01, false);
            }

            int lagCount = maxLag - minLag + 1;
            double[] corrs = new double[lagCount];
            int globalBestIdx = -1;
            double maxCorr = 0.0;
            for (int idx = 0; idx < lagCount; idx++)
            {
                int lag = minLag + idx;
                double dot = 0.0;
                double e0 = 0.0;
                double e1 = 0.0;
                int n = length - lag;
                for (int i = 0; i < n; i++)
                {
                    float a = (float.IsFinite(monoSamples[offset + i]) ? monoSamples[offset + i] : 0f) - mean;
                    float b = (float.IsFinite(monoSamples[offset + i + lag]) ? monoSamples[offset + i + lag] : 0f) - mean;
                    dot += a * b;
                    e0 += a * a;
                    e1 += b * b;
                }
                double denom = Math.Sqrt(e0 * e1);
                double corr = denom > 1e-9 ? (dot / denom) : 0.0;
                corrs[idx] = corr;
                if (corr > maxCorr)
                {
                    maxCorr = corr;
                    globalBestIdx = idx;
                }
            }

            if (globalBestIdx < 0 || maxCorr < MinAutocorrVoicing)
            {
                return new GentleSenseVocalFeatureSample(epochSec, 0f, rms01, false);
            }

            double peakThreshold = Math.Max(MinAutocorrVoicing, maxCorr * 0.90);
            int chosenIdx = -1;
            for (int idx = 1; idx < lagCount - 1; idx++)
            {
                double c = corrs[idx];
                if (c >= peakThreshold && c >= corrs[idx - 1] && c >= corrs[idx + 1])
                {
                    chosenIdx = idx;
                    break;
                }
            }
            if (chosenIdx < 0)
            {
                chosenIdx = globalBestIdx;
            }

            double refinedLag = minLag + chosenIdx;
            if (chosenIdx > 0 && chosenIdx < lagCount - 1)
            {
                double cPrev = corrs[chosenIdx - 1];
                double cMid = corrs[chosenIdx];
                double cNext = corrs[chosenIdx + 1];
                double quadDenom = cPrev - 2.0 * cMid + cNext;
                if (Math.Abs(quadDenom) > 1e-12)
                {
                    double delta = Math.Clamp(0.5 * (cPrev - cNext) / quadDenom, -0.5, 0.5);
                    refinedLag += delta;
                }
            }

            float f0Hz = refinedLag > 1.0 ? (float)(sampleRate / refinedLag) : 0f;
            if (f0Hz < MinVoicedHz || f0Hz > MaxVoicedHz)
            {
                return new GentleSenseVocalFeatureSample(epochSec, 0f, rms01, false);
            }
            return new GentleSenseVocalFeatureSample(epochSec, f0Hz, rms01, true);
        }

        /// <summary>
        /// Evaluates fatigue score, relaxation index (for C14 Mood Weather), cel-safe warmth tint,
        /// and glass-box "Why did you notice?" attribution from transient RAM features.
        /// </summary>
        public static GentleSenseEvaluation Evaluate(
            GentleSensePreferences prefs,
            IReadOnlyList<GentleSenseVocalFeatureSample> activeVocal,
            IReadOnlyList<float> activeCadenceIntervalsSec,
            float continuousSessionMinutes,
            int localHour,
            double nowEpochSec,
            double lastNudgeEpochSec,
            bool isAsmrActive,
            bool isFullscreenDndActive)
        {
            GentleSensePreferences safePrefs = prefs != null ? prefs.Clone() : new GentleSensePreferences();
            safePrefs.Sanitize();

            if (!safePrefs.masterOptIn)
            {
                return new GentleSenseEvaluation
                {
                    Tier = GentleSenseTier.Inactive,
                    HasSufficientSignal = false,
                    FatigueScore01 = 0f,
                    RelaxationIndex01 = -1f,
                    GlassBoxSummary = "Gentle Sense is OFF (opt-in required). Zero vocal or cadence telemetry active."
                };
            }

            GentleSenseSensitivityProfile profile = ParseProfile(safePrefs.sensitivityProfile);

            // 1. Vocal flatness factor (only if vocal kill switch is ON)
            float vocalFlatness = 0f;
            int voicedCount = 0;
            int f0Count = 0;
            if (safePrefs.vocalProsodyEnabled && activeVocal != null && activeVocal.Count > 0)
            {
                double f0Sum = 0.0;
                double rmsSum = 0.0;
                for (int i = 0; i < activeVocal.Count; i++)
                {
                    GentleSenseVocalFeatureSample s = activeVocal[i];
                    if (!s.IsVoiced) continue;
                    voicedCount++;
                    rmsSum += Math.Clamp(s.Rms01, 0f, 1f);
                    if (s.F0Hz >= MinVoicedHz && s.F0Hz <= MaxVoicedHz)
                    {
                        f0Count++;
                        f0Sum += s.F0Hz;
                    }
                }

                if (f0Count >= MinVoicedFramesForSignal)
                {
                    double f0Mean = f0Sum / f0Count;
                    double sqDiff = 0.0;
                    for (int i = 0; i < activeVocal.Count; i++)
                    {
                        GentleSenseVocalFeatureSample s = activeVocal[i];
                        if (!s.IsVoiced || s.F0Hz < MinVoicedHz || s.F0Hz > MaxVoicedHz) continue;
                        double d = s.F0Hz - f0Mean;
                        sqDiff += d * d;
                    }
                    double f0Std = Math.Sqrt(sqDiff / f0Count);
                    float f0Cv = f0Mean > 1.0 ? (float)(f0Std / f0Mean) : 0f;
                    // Monotone vocal delivery collapses F0 CV below baseline (default 0.14)
                    float baseCv = safePrefs.calibratedF0CvBaseline;
                    float flatFromPitch = Math.Clamp((baseCv - f0Cv) / Math.Max(0.05f, baseCv * 0.80f), 0f, 1f);
                    float meanRms = (float)(rmsSum / voicedCount);
                    float rmsDroop = Math.Clamp((0.35f - meanRms) / 0.28f, 0f, 1f);
                    vocalFlatness = Math.Clamp(flatFromPitch * 0.80f + rmsDroop * 0.20f, 0f, 1f);
                }
                else if (voicedCount >= MinVoicedFramesForSignal)
                {
                    // Fallback when recognizer supplies RMS envelopes without raw F0 PCM
                    float meanRms = (float)(rmsSum / voicedCount);
                    double rmsVarSum = 0.0;
                    for (int i = 0; i < activeVocal.Count; i++)
                    {
                        if (!activeVocal[i].IsVoiced) continue;
                        double d = Math.Clamp(activeVocal[i].Rms01, 0f, 1f) - meanRms;
                        rmsVarSum += d * d;
                    }
                    float rmsStd = (float)Math.Sqrt(rmsVarSum / voicedCount);
                    float rmsFlat = Math.Clamp((0.12f - rmsStd) / 0.10f, 0f, 1f);
                    float rmsDroop = Math.Clamp((0.35f - meanRms) / 0.28f, 0f, 1f);
                    vocalFlatness = Math.Clamp(rmsFlat * 0.65f + rmsDroop * 0.35f, 0f, 1f);
                }
            }

            // 2. Cadence burst/pause irregularity (only if cadence kill switch is ON)
            float cadenceIrreg = 0f;
            int cadenceCount = (safePrefs.cadenceTimestampsEnabled && activeCadenceIntervalsSec != null)
                ? activeCadenceIntervalsSec.Count
                : 0;
            if (cadenceCount >= MinCadenceIntervalsForSignal)
            {
                double sum = 0.0;
                int slowPauseCount = 0;
                for (int i = 0; i < cadenceCount; i++)
                {
                    float iv = Math.Clamp(activeCadenceIntervalsSec[i], 0.03f, 8.0f);
                    sum += iv;
                    if (iv >= 1.8f) slowPauseCount++;
                }
                double mean = sum / cadenceCount;
                double varSum = 0.0;
                for (int i = 0; i < cadenceCount; i++)
                {
                    float iv = Math.Clamp(activeCadenceIntervalsSec[i], 0.03f, 8.0f);
                    double d = iv - mean;
                    varSum += d * d;
                }
                float cv = mean > 1e-4 ? (float)(Math.Sqrt(varSum / cadenceCount) / mean) : 0f;
                float pauseFrac = slowPauseCount / (float)cadenceCount;

                // Neurodivergent-friendly WideCadence profile raises burst-jitter tolerance by 1.65x
                float toleranceMul = profile == GentleSenseSensitivityProfile.WideCadence
                    ? 1.65f
                    : (profile == GentleSenseSensitivityProfile.QuietMinimal ? 1.40f : 1.00f);
                float baseCadenceCv = safePrefs.calibratedCadenceCvBaseline * toleranceMul;
                float cvExcess = Math.Clamp((cv - baseCadenceCv) / Math.Max(0.25f, baseCadenceCv * 1.10f), 0f, 1f);
                float pauseExcess = Math.Clamp((pauseFrac - 0.18f * toleranceMul) / 0.40f, 0f, 1f);
                cadenceIrreg = Math.Clamp(cvExcess * 0.68f + pauseExcess * 0.32f, 0f, 1f);
            }

            bool hasVocalSignal = safePrefs.vocalProsodyEnabled && voicedCount >= MinVoicedFramesForSignal;
            bool hasCadenceSignal = safePrefs.cadenceTimestampsEnabled && cadenceCount >= MinCadenceIntervalsForSignal;
            bool hasSufficient = hasVocalSignal || hasCadenceSignal;

            if (!hasSufficient)
            {
                return new GentleSenseEvaluation
                {
                    Tier = GentleSenseTier.WarmingUp,
                    HasSufficientSignal = false,
                    FatigueScore01 = 0f,
                    RelaxationIndex01 = -1f,
                    VocalSampleCount = voicedCount,
                    CadenceSampleCount = cadenceCount,
                    GlassBoxSummary = string.Format(
                        CultureInfo.InvariantCulture,
                        "Warming up in RAM (vocal {0}/{1}, cadence {2}/{3}). Waiting for enough samples before adapting.",
                        voicedCount,
                        MinVoicedFramesForSignal,
                        cadenceCount,
                        MinCadenceIntervalsForSignal)
                };
            }

            float safeSessionMins = float.IsNaN(continuousSessionMinutes) || float.IsInfinity(continuousSessionMinutes)
                ? 0f
                : Math.Max(0f, continuousSessionMinutes);
            float sessionFactor = Math.Clamp((safeSessionMins - 45f) / 75f, 0f, 1f);

            int h = ((localHour % 24) + 24) % 24;
            float lateNightFactor = (h >= 23 || h < 5) ? 0.55f : 0f;

            // Weighted fusion across active channels only (renormalized when only one sensor is active)
            float wVocal = hasVocalSignal ? 0.44f : 0f;
            float wCadence = hasCadenceSignal ? 0.34f : 0f;
            float wSession = 0.14f;
            float wNight = 0.08f;
            float totalW = wVocal + wCadence + wSession + wNight;
            float rawScore = totalW > 1e-4f
                ? (vocalFlatness * wVocal + cadenceIrreg * wCadence + sessionFactor * wSession + lateNightFactor * wNight) / totalW
                : 0f;
            float fatigue01 = Math.Clamp(rawScore, 0f, 1f);

            float restThreshold = profile switch
            {
                GentleSenseSensitivityProfile.WideCadence => 0.72f,
                GentleSenseSensitivityProfile.QuietMinimal => 0.78f,
                _ => 0.58f
            };
            float mildThreshold = Math.Max(0.32f, restThreshold - 0.20f);

            GentleSenseTier tier = fatigue01 >= restThreshold
                ? GentleSenseTier.RestRecommended
                : (fatigue01 >= mildThreshold ? GentleSenseTier.MildDrift : GentleSenseTier.Fresh);

            // Cel-safe warm desk lamp / ambient tint (strictly within +/-18%)
            float warmBlend = tier == GentleSenseTier.RestRecommended
                ? 0.90f
                : (tier == GentleSenseTier.MildDrift ? 0.45f : 0f);
            float tintR = Math.Clamp(1f + 0.08f * warmBlend, 1f - MaxWarmthTintDeviation, 1f + MaxWarmthTintDeviation);
            float tintG = Math.Clamp(1f + 0.01f * warmBlend, 1f - MaxWarmthTintDeviation, 1f + MaxWarmthTintDeviation);
            float tintB = Math.Clamp(1f - 0.09f * warmBlend, 1f - MaxWarmthTintDeviation, 1f + MaxWarmthTintDeviation);

            double minCooldownSec = Math.Max(
                profile == GentleSenseSensitivityProfile.QuietMinimal ? 45.0 * 60.0 : 15.0 * 60.0,
                safePrefs.nudgeCooldownMinutes * 60.0);
            bool inCooldown = lastNudgeEpochSec > 0.0 && (nowEpochSec - lastNudgeEpochSec) < minCooldownSec;
            bool shouldNudge = tier == GentleSenseTier.RestRecommended &&
                               safePrefs.gentleBreakNudgesEnabled &&
                               !isAsmrActive &&
                               !isFullscreenDndActive &&
                               !inCooldown;

            string nudgeText = shouldNudge
                ? "Your pace sounds a little quieter than usual—want to warm up the desk light and take a 5-minute breather?"
                : string.Empty;
            if (!string.IsNullOrEmpty(nudgeText))
            {
                // Cross-check through F5 Lantern Guardrails to enforce non-diagnostic, zero-guilt language.
                nudgeText = LanternGuardrailsSolver.AuditCompanionReply(nudgeText, null).SanitizedReply;
            }

            string glassBox = BuildGlassBoxSummary(
                tier,
                fatigue01,
                hasVocalSignal,
                vocalFlatness,
                hasCadenceSignal,
                cadenceIrreg,
                safeSessionMins,
                lateNightFactor > 0f,
                profile);

            return new GentleSenseEvaluation
            {
                Tier = tier,
                HasSufficientSignal = true,
                FatigueScore01 = fatigue01,
                RelaxationIndex01 = safePrefs.feedMoodWeatherEnabled ? Math.Clamp(1f - fatigue01, 0f, 1f) : -1f,
                VocalFlatness01 = vocalFlatness,
                CadenceIrregularity01 = cadenceIrreg,
                SessionDuration01 = sessionFactor,
                LateNight01 = lateNightFactor,
                VocalSampleCount = voicedCount,
                CadenceSampleCount = cadenceCount,
                WarmthTintR = tintR,
                WarmthTintG = tintG,
                WarmthTintB = tintB,
                ShouldSuggestGentleBreak = shouldNudge,
                GlassBoxSummary = glassBox,
                SuggestedGentleNudge = nudgeText
            };
        }

        private static string BuildGlassBoxSummary(
            GentleSenseTier tier,
            float fatigue01,
            bool hasVocal,
            float vocalFlatness,
            bool hasCadence,
            float cadenceIrreg,
            float sessionMins,
            bool isLateNight,
            GentleSenseSensitivityProfile profile)
        {
            var parts = new List<string>(4);
            if (hasVocal)
            {
                parts.Add(string.Format(CultureInfo.InvariantCulture, "vocal flatness {0:0}%", vocalFlatness * 100f));
            }
            if (hasCadence)
            {
                parts.Add(string.Format(CultureInfo.InvariantCulture, "cadence pauses {0:0}%", cadenceIrreg * 100f));
            }
            if (sessionMins >= 45f)
            {
                parts.Add(string.Format(CultureInfo.InvariantCulture, "{0:0}m steady session", sessionMins));
            }
            if (isLateNight)
            {
                parts.Add("late-night hours");
            }
            string factorList = parts.Count > 0 ? string.Join(" • ", parts) : "steady baseline";
            return string.Format(
                CultureInfo.InvariantCulture,
                "Why ({0}, {1:0}% load, {2}): {3}. RAM-only heuristics.",
                ToTierString(tier),
                fatigue01 * 100f,
                ToProfileString(profile),
                factorList);
        }
    }
}
