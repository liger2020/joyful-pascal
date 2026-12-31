using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Broad articulatory phoneme class driving bilabial closure, labiodental lip tuck,
    /// sibilant stretch, tongue/alveolar cue, breath inhale, and simultaneous vowel shaping.
    /// </summary>
    public enum ArticulationPhonemeClass
    {
        Silence = 0,
        BreathInhale = 1,
        Bilabial = 2,
        Labiodental = 3,
        DentalAlveolar = 4,
        Sibilant = 5,
        Velar = 6,
        VowelAa = 7,
        VowelIh = 8,
        VowelOu = 9,
        VowelEe = 10,
        VowelOh = 11,
        NasalMora = 12
    }

    /// <summary>
    /// Single-step cue extracted from English or Japanese text for lookahead co-articulation.
    /// </summary>
    public readonly struct CoarticulationCue
    {
        public readonly ArticulationPhonemeClass Class;
        public readonly float Intensity;
        public readonly float ProsodyBoost;
        public readonly bool IsQuestion;
        public readonly bool IsExclamation;

        public CoarticulationCue(
            ArticulationPhonemeClass cls,
            float intensity,
            float prosodyBoost = 0f,
            bool isQuestion = false,
            bool isExclamation = false)
        {
            Class = cls;
            Intensity = intensity;
            ProsodyBoost = prosodyBoost;
            IsQuestion = isQuestion;
            IsExclamation = isExclamation;
        }
    }

    /// <summary>
    /// Zero-allocation acoustic spectral/temporal summary extracted from a 512-sample PCM window.
    /// </summary>
    public readonly struct AcousticSpeechFeatures
    {
        public readonly float Rms;
        public readonly float Zcr;
        public readonly float F0Energy;
        public readonly float F1LowEnergy;
        public readonly float F1HighEnergy;
        public readonly float F2LowEnergy;
        public readonly float F2HighEnergy;
        public readonly float FricativeEnergy;

        public AcousticSpeechFeatures(
            float rms,
            float zcr,
            float f0Energy,
            float f1LowEnergy,
            float f1HighEnergy,
            float f2LowEnergy,
            float f2HighEnergy,
            float fricativeEnergy)
        {
            Rms = rms;
            Zcr = zcr;
            F0Energy = f0Energy;
            F1LowEnergy = f1LowEnergy;
            F1HighEnergy = f1HighEnergy;
            F2LowEnergy = f2LowEnergy;
            F2HighEnergy = f2HighEnergy;
            FricativeEnergy = fricativeEnergy;
        }
    }

    /// <summary>
    /// Value-type 24-field ARKit-52 speech and micro-expression co-articulation frame (zero GC per tick).
    /// Drives Tier 1 Pure ARKit-52, Tier 2 Hybrid VRM10+ARKit-52, and Tier 3 VRM10 multi-vowel + micro rigs.
    /// </summary>
    public struct SpeechArticulationFrame
    {
        // Lower-face ARKit-52 speech channels [0..1]
        public float JawOpen;
        public float MouthClose;
        public float MouthFunnel;
        public float MouthPucker;
        public float MouthRollLower;
        public float MouthRollUpper;
        public float MouthPress;
        public float MouthStretch;
        public float MouthSmile;
        public float MouthLowerDown;
        public float MouthUpperUp;
        public float MouthShrugUpper;
        public float TongueOut;

        // Upper-face prosodic micro-expressions [0..1]
        public float BrowInnerUp;
        public float BrowOuterUp;
        public float CheekSquint;
        public float BreathInhale;
        public float SyllableStress;
        public float AudioRms;

        // Projected simultaneous VRM 1.0 5-vowel chord [0..1]
        public float Aa;
        public float Ih;
        public float Ou;
        public float Ee;
        public float Oh;

        public static SpeechArticulationFrame Zero => default;

        public void ClampAll()
        {
            JawOpen = ClampSafe01(JawOpen);
            MouthClose = ClampSafe01(MouthClose);
            MouthFunnel = ClampSafe01(MouthFunnel);
            MouthPucker = ClampSafe01(MouthPucker);
            MouthRollLower = ClampSafe01(MouthRollLower);
            MouthRollUpper = ClampSafe01(MouthRollUpper);
            MouthPress = ClampSafe01(MouthPress);
            MouthStretch = ClampSafe01(MouthStretch);
            MouthSmile = ClampSafe01(MouthSmile);
            MouthLowerDown = ClampSafe01(MouthLowerDown);
            MouthUpperUp = ClampSafe01(MouthUpperUp);
            MouthShrugUpper = ClampSafe01(MouthShrugUpper);
            TongueOut = ClampSafe01(TongueOut);

            BrowInnerUp = ClampSafe01(BrowInnerUp);
            BrowOuterUp = ClampSafe01(BrowOuterUp);
            CheekSquint = ClampSafe01(CheekSquint);
            BreathInhale = ClampSafe01(BreathInhale);
            SyllableStress = ClampSafe01(SyllableStress);
            AudioRms = ClampSafe01(AudioRms);

            Aa = ClampSafe01(Aa);
            Ih = ClampSafe01(Ih);
            Ou = ClampSafe01(Ou);
            Ee = ClampSafe01(Ee);
            Oh = ClampSafe01(Oh);
        }

        public static SpeechArticulationFrame ScaleAll(in SpeechArticulationFrame src, float factor01)
        {
            float f = ClampSafe01(factor01);
            if (f <= 0.0001f) return default;
            if (f >= 0.9999f) return src;
            return new SpeechArticulationFrame
            {
                JawOpen = src.JawOpen * f,
                MouthClose = src.MouthClose * f,
                MouthFunnel = src.MouthFunnel * f,
                MouthPucker = src.MouthPucker * f,
                MouthRollLower = src.MouthRollLower * f,
                MouthRollUpper = src.MouthRollUpper * f,
                MouthPress = src.MouthPress * f,
                MouthStretch = src.MouthStretch * f,
                MouthSmile = src.MouthSmile * f,
                MouthLowerDown = src.MouthLowerDown * f,
                MouthUpperUp = src.MouthUpperUp * f,
                MouthShrugUpper = src.MouthShrugUpper * f,
                TongueOut = src.TongueOut * f,
                BrowInnerUp = src.BrowInnerUp * f,
                BrowOuterUp = src.BrowOuterUp * f,
                CheekSquint = src.CheekSquint * f,
                BreathInhale = src.BreathInhale * f,
                SyllableStress = src.SyllableStress * f,
                AudioRms = src.AudioRms * f,
                Aa = src.Aa * f,
                Ih = src.Ih * f,
                Ou = src.Ou * f,
                Ee = src.Ee * f,
                Oh = src.Oh * f
            };
        }

        /// <summary>
        /// Feature #20 (C9): Computes the exaggerated ARKit-52 mouth/lip articulation boost for slow-replay
        /// language shadowing (up to 1.30x at 0.65x speed). Strictly disabled (1.0x) during Option 1 ASMR.
        /// </summary>
        public static float ComputeSlowReplayBoostForSpeed(float replaySpeed, bool isAsmrActive)
        {
            if (isAsmrActive || !float.IsFinite(replaySpeed) || replaySpeed >= 0.95f) return 1.0f;
            float clamped = Math.Clamp(replaySpeed, 0.65f, 1.0f);
            float t = (1.0f - clamped) / 0.35f;
            return 1.0f + t * 0.30f;
        }

        /// <summary>
        /// Feature #20 (C9): Exaggerates lower-face ARKit-52 speech &amp; vowel shapes during slow-replay shadowing
        /// while clamping strictly to [0..1], preserving upper-face eyes/brows, and suppressing cleanly during ASMR.
        /// </summary>
        public static SpeechArticulationFrame ApplySlowReplayBoost(
            in SpeechArticulationFrame src,
            float boostFactor,
            bool isAsmrActive)
        {
            if (isAsmrActive || !float.IsFinite(boostFactor) || boostFactor <= 1.001f) return src;
            float b = Math.Clamp(boostFactor, 1.0f, 1.35f);
            SpeechArticulationFrame dst = src;
            dst.JawOpen = ClampSafe01(dst.JawOpen * b);
            dst.MouthClose = ClampSafe01(dst.MouthClose * b);
            dst.MouthFunnel = ClampSafe01(dst.MouthFunnel * b);
            dst.MouthPucker = ClampSafe01(dst.MouthPucker * b);
            dst.MouthRollLower = ClampSafe01(dst.MouthRollLower * b);
            dst.MouthRollUpper = ClampSafe01(dst.MouthRollUpper * b);
            dst.MouthPress = ClampSafe01(dst.MouthPress * b);
            dst.MouthStretch = ClampSafe01(dst.MouthStretch * b);
            dst.MouthSmile = ClampSafe01(dst.MouthSmile * b);
            dst.MouthLowerDown = ClampSafe01(dst.MouthLowerDown * b);
            dst.MouthUpperUp = ClampSafe01(dst.MouthUpperUp * b);
            dst.MouthShrugUpper = ClampSafe01(dst.MouthShrugUpper * b);
            dst.TongueOut = ClampSafe01(dst.TongueOut * b);
            dst.SyllableStress = ClampSafe01(dst.SyllableStress * b);
            dst.Aa = ClampSafe01(dst.Aa * b);
            dst.Ih = ClampSafe01(dst.Ih * b);
            dst.Ou = ClampSafe01(dst.Ou * b);
            dst.Ee = ClampSafe01(dst.Ee * b);
            dst.Oh = ClampSafe01(dst.Oh * b);
            return dst;
        }

        public bool IsNearZero(float eps = 0.002f)
        {
            return JawOpen <= eps && MouthClose <= eps && MouthFunnel <= eps && MouthPucker <= eps &&
                   MouthRollLower <= eps && MouthRollUpper <= eps && MouthPress <= eps && MouthStretch <= eps &&
                   MouthSmile <= eps && MouthLowerDown <= eps && MouthUpperUp <= eps && MouthShrugUpper <= eps &&
                   TongueOut <= eps && BrowInnerUp <= eps && BrowOuterUp <= eps && CheekSquint <= eps &&
                   BreathInhale <= eps && Aa <= eps && Ih <= eps && Ou <= eps && Ee <= eps && Oh <= eps;
        }

        public static SpeechArticulationFrame FromSingleViseme(string vowel, float weight)
        {
            float w = ClampSafe01(weight);
            if (string.IsNullOrWhiteSpace(vowel) || w <= 0.0001f) return default;
            string clean = vowel.Trim().ToLowerInvariant();
            return clean switch
            {
                "aa" => SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.VowelAa, w),
                "ih" => SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.VowelIh, w),
                "ou" => SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.VowelOu, w),
                "ee" => SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.VowelEe, w),
                "oh" => SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.VowelOh, w),
                _ => default
            };
        }

        public static SpeechArticulationFrame CreateBreathInhale(float weight01)
        {
            return SpeechPhonemeCoarticulator.BuildFrameForPhoneme(ArticulationPhonemeClass.BreathInhale, ClampSafe01(weight01));
        }

        public static SpeechArticulationFrame ScaleForProfile(
            in SpeechArticulationFrame src,
            ResolvedAvatarRenderProfile renderProfile,
            bool isAsmrWhisper,
            string currentEmotion)
        {
            SpeechArticulationFrame dst = src;
            dst.ClampAll();

            bool negativeMood = string.Equals(currentEmotion, "angry", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(currentEmotion, "sad", StringComparison.OrdinalIgnoreCase);

            float mouthScale = renderProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr ? 0.96f : 0.86f;
            float jawScale = renderProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr ? 0.95f : 0.84f;
            float stretchScale = renderProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr ? 0.95f : 0.82f;
            float tongueScale = renderProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr ? 0.90f : 0.65f;
            float browScale = renderProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr ? 0.95f : 0.82f;
            float cheekScale = negativeMood ? 0f : (renderProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr ? 0.95f : 0.90f);

            if (isAsmrWhisper)
            {
                mouthScale *= 0.62f;
                jawScale *= 0.60f;
                stretchScale *= 0.60f;
                tongueScale *= 0.45f;
                browScale *= 0.28f;
                cheekScale *= 0.65f;
            }

            dst.JawOpen = Mathf.Clamp01(dst.JawOpen * jawScale);
            dst.MouthClose = Mathf.Clamp01(dst.MouthClose * (isAsmrWhisper ? 0.72f : 1.0f));
            dst.MouthFunnel = Mathf.Clamp01(dst.MouthFunnel * mouthScale);
            dst.MouthPucker = Mathf.Clamp01(dst.MouthPucker * mouthScale);
            dst.MouthRollLower = Mathf.Clamp01(dst.MouthRollLower * mouthScale);
            dst.MouthRollUpper = Mathf.Clamp01(dst.MouthRollUpper * mouthScale);
            dst.MouthPress = Mathf.Clamp01(dst.MouthPress * (isAsmrWhisper ? 0.70f : mouthScale));
            dst.MouthStretch = Mathf.Clamp01(dst.MouthStretch * stretchScale);
            dst.MouthSmile = Mathf.Clamp01(dst.MouthSmile * (negativeMood ? 0.15f : mouthScale));
            dst.MouthLowerDown = Mathf.Clamp01(dst.MouthLowerDown * jawScale);
            dst.MouthUpperUp = Mathf.Clamp01(dst.MouthUpperUp * mouthScale);
            dst.MouthShrugUpper = Mathf.Clamp01(dst.MouthShrugUpper * mouthScale);
            dst.TongueOut = Mathf.Clamp01(dst.TongueOut * tongueScale);

            dst.BrowInnerUp = Mathf.Clamp01(dst.BrowInnerUp * browScale);
            dst.BrowOuterUp = Mathf.Clamp01(dst.BrowOuterUp * browScale);
            if (isAsmrWhisper)
            {
                dst.BrowInnerUp = Mathf.Min(dst.BrowInnerUp, 0.14f);
                dst.BrowOuterUp = Mathf.Min(dst.BrowOuterUp, 0.10f);
            }
            dst.CheekSquint = Mathf.Clamp01(dst.CheekSquint * cheekScale);
            dst.BreathInhale = Mathf.Clamp01(dst.BreathInhale * (isAsmrWhisper ? 0.75f : 1.0f));

            float vowelScale = isAsmrWhisper ? 0.54f : (renderProfile == ResolvedAvatarRenderProfile.SemiRealisticPbr ? 0.94f : 0.86f);
            dst.Aa = Mathf.Clamp01(dst.Aa * vowelScale);
            dst.Ih = Mathf.Clamp01(dst.Ih * vowelScale);
            dst.Ou = Mathf.Clamp01(dst.Ou * vowelScale);
            dst.Ee = Mathf.Clamp01(dst.Ee * vowelScale);
            dst.Oh = Mathf.Clamp01(dst.Oh * vowelScale);
            return dst;
        }

        internal static float ClampSafe01(float v)
        {
            return (!float.IsNaN(v) && !float.IsInfinity(v)) ? Mathf.Clamp01(v) : 0f;
        }
    }

    /// <summary>
    /// Zero-GC 6-band Goertzel formant/fricative acoustic analyzer operating directly on live PCM buffers.
    /// Runs in &lt;0.3 ms/frame on CPU with 0 MB GPU VRAM.
    /// </summary>
    public static class AcousticFeatureExtractor
    {
        public const int DefaultWindowSamples = 512;

        // 6 speech-calibrated Goertzel center frequencies matching tests/golden/u8_arkit52_lipsync_vectors.json
        private const float FreqF0Hz = 180f;
        private const float FreqF1LowHz = 400f;
        private const float FreqF1HighHz = 780f;
        private const float FreqF2LowHz = 1350f;
        private const float FreqF2HighHz = 2250f;
        private const float FreqFricHz = 4800f;

        /// <summary>
        /// Extracts 6-band spectral magnitudes + RMS + ZCR from an interleaved PCM float array with zero allocations.
        /// </summary>
        public static AcousticSpeechFeatures ExtractFromPcm(
            float[] samples,
            int startFrame,
            int channels,
            int sampleRate,
            int maxWindowFrames = DefaultWindowSamples)
        {
            if (samples == null || samples.Length == 0 || sampleRate < 8000)
            {
                return default;
            }

            int ch = Math.Max(1, channels);
            int totalFrames = samples.Length / ch;
            if (totalFrames <= 0) return default;

            int start = Math.Clamp(startFrame, 0, totalFrames - 1);
            int n = Math.Min(Math.Clamp(maxWindowFrames, 64, 1024), totalFrames - start);
            if (n < 16) return default;

            float cF0 = GoertzelCoeff(FreqF0Hz, sampleRate);
            float cF1L = GoertzelCoeff(FreqF1LowHz, sampleRate);
            float cF1H = GoertzelCoeff(FreqF1HighHz, sampleRate);
            float cF2L = GoertzelCoeff(FreqF2LowHz, sampleRate);
            float cF2H = GoertzelCoeff(FreqF2HighHz, sampleRate);
            float cFric = GoertzelCoeff(FreqFricHz, sampleRate);

            float s1_0 = 0f, s2_0 = 0f;
            float s1_1 = 0f, s2_1 = 0f;
            float s1_2 = 0f, s2_2 = 0f;
            float s1_3 = 0f, s2_3 = 0f;
            float s1_4 = 0f, s2_4 = 0f;
            float s1_5 = 0f, s2_5 = 0f;

            double sumSq = 0d;
            int crossings = 0;
            float prev = 0f;
            float invNMinus1 = 1f / Math.Max(1, n - 1);
            const float TwoPi = 6.28318530718f;

            for (int i = 0; i < n; i++)
            {
                int idx = (start + i) * ch;
                float raw;
                if (ch == 1)
                {
                    raw = samples[idx];
                }
                else
                {
                    float chSum = 0f;
                    int chCount = 0;
                    for (int c = 0; c < ch && idx + c < samples.Length; c++)
                    {
                        float s = samples[idx + c];
                        if (!float.IsNaN(s) && !float.IsInfinity(s))
                        {
                            chSum += s;
                            chCount++;
                        }
                    }
                    raw = chCount > 0 ? chSum / chCount : 0f;
                }
                if (float.IsNaN(raw) || float.IsInfinity(raw)) raw = 0f;

                sumSq += raw * raw;
                if (i > 0 && ((raw >= 0f && prev < 0f) || (raw < 0f && prev >= 0f)))
                {
                    crossings++;
                }
                prev = raw;

                // Hann window suppresses spectral leakage across adjacent formant bands
                float win = 0.5f * (1f - Mathf.Cos(TwoPi * i * invNMinus1));
                float x = raw * win;

                float t;
                t = x + cF0 * s1_0 - s2_0; s2_0 = s1_0; s1_0 = t;
                t = x + cF1L * s1_1 - s2_1; s2_1 = s1_1; s1_1 = t;
                t = x + cF1H * s1_2 - s2_2; s2_2 = s1_2; s1_2 = t;
                t = x + cF2L * s1_3 - s2_3; s2_3 = s1_3; s1_3 = t;
                t = x + cF2H * s1_4 - s2_4; s2_4 = s1_4; s1_4 = t;
                t = x + cFric * s1_5 - s2_5; s2_5 = s1_5; s1_5 = t;
            }

            float rms = Mathf.Sqrt((float)(sumSq / n));
            float zcr = crossings / (float)(n - 1);
            // Coherent gain of Hann window is 0.5, so 4.0 / n recovers full peak sine amplitude
            float norm = 4.0f / n;

            float eF0 = GoertzelMag(s1_0, s2_0, cF0) * norm;
            float eF1L = GoertzelMag(s1_1, s2_1, cF1L) * norm;
            float eF1H = GoertzelMag(s1_2, s2_2, cF1H) * norm;
            float eF2L = GoertzelMag(s1_3, s2_3, cF2L) * norm;
            float eF2H = GoertzelMag(s1_4, s2_4, cF2H) * norm;
            float eFric = GoertzelMag(s1_5, s2_5, cFric) * norm;

            return new AcousticSpeechFeatures(rms, zcr, eF0, eF1L, eF1H, eF2L, eF2H, eFric);
        }

        /// <summary>
        /// Converts acoustic formant &amp; fricative band energies into a continuous ARKit-52 speech frame.
        /// </summary>
        public static SpeechArticulationFrame EvaluateFrameFromAcoustics(
            in AcousticSpeechFeatures feat,
            float prevRms = 0f,
            string currentEmotion = "neutral")
        {
            if (feat.Rms < 0.014f || float.IsNaN(feat.Rms))
            {
                return default;
            }

            float loudness = Mathf.Clamp01((feat.Rms - 0.014f) * 4.2f);
            float onset = Mathf.Clamp01((feat.Rms - Mathf.Max(0f, prevRms)) * 6.5f);

            float totalBand = feat.F0Energy + feat.F1LowEnergy + feat.F1HighEnergy +
                              feat.F2LowEnergy + feat.F2HighEnergy + feat.FricativeEnergy + 1e-5f;

            float rF1L = feat.F1LowEnergy / totalBand;
            float rF1H = feat.F1HighEnergy / totalBand;
            float rF2L = feat.F2LowEnergy / totalBand;
            float rF2H = feat.F2HighEnergy / totalBand;
            float rFric = feat.FricativeEnergy / totalBand;

            float fricativeScore = Mathf.Clamp01(rFric * 2.2f + Mathf.Max(0f, feat.Zcr - 0.22f) * 2.5f);
            float openScore = Mathf.Clamp01((rF1H * 2.4f + rF2L * 0.7f) * (1f - fricativeScore * 0.75f));
            float roundScore = Mathf.Clamp01((rF1L * 2.4f) * (1f - rF2H * 0.85f) * (1f - rF1H * 0.65f) * (1f - fricativeScore * 0.75f));
            float spreadScore = Mathf.Clamp01((rF2H * 2.3f + rF1L * 0.25f) * (1f - fricativeScore * 0.35f));

            // Normalize vowel chord dominance while preserving natural multi-vowel blends
            float chordSum = openScore + roundScore + spreadScore + 1e-4f;
            float wOpen = openScore / chordSum;
            float wRound = roundScore / chordSum;
            float wSpread = spreadScore / chordSum;

            float aa = Mathf.Clamp01(loudness * (wOpen * 1.05f) * (1f - fricativeScore * 0.75f));
            float oh = Mathf.Clamp01(loudness * (wOpen * 0.32f + wRound * 0.62f) * (1f - fricativeScore * 0.65f));
            float ou = Mathf.Clamp01(loudness * (wRound * 0.92f) * (1f - rF1H * 0.60f) * (1f - fricativeScore * 0.70f));
            float ih = Mathf.Clamp01(loudness * (wSpread * 0.78f + fricativeScore * 0.26f));
            float ee = Mathf.Clamp01(loudness * (wSpread * 0.62f + wOpen * 0.18f));

            bool negativeMood = string.Equals(currentEmotion, "angry", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(currentEmotion, "sad", StringComparison.OrdinalIgnoreCase);

            float jawOpen = Mathf.Clamp01(
                loudness * (0.76f * wOpen + 0.34f * wRound + 0.22f * wSpread) * (1f - fricativeScore * 0.65f) +
                fricativeScore * loudness * 0.14f);

            float stress = Mathf.Clamp01(onset * 0.70f + Mathf.Max(0f, loudness - 0.55f) * 0.65f);

            var frame = new SpeechArticulationFrame
            {
                JawOpen = jawOpen,
                MouthClose = 0f,
                MouthFunnel = Mathf.Clamp01(loudness * (oh * 0.72f + ou * 0.38f + fricativeScore * 0.22f)),
                MouthPucker = Mathf.Clamp01(loudness * (ou * 0.85f + oh * 0.24f)),
                MouthRollLower = Mathf.Clamp01(fricativeScore * loudness * 0.34f),
                MouthRollUpper = 0f,
                MouthPress = 0f,
                MouthStretch = Mathf.Clamp01(loudness * (spreadScore * 0.72f + fricativeScore * 0.52f)),
                MouthSmile = Mathf.Clamp01((negativeMood ? 0.05f : 1f) * loudness * (ee * 0.45f + ih * 0.28f)),
                MouthLowerDown = Mathf.Clamp01(jawOpen * 0.48f),
                MouthUpperUp = Mathf.Clamp01(loudness * (fricativeScore * 0.30f + ih * 0.24f)),
                MouthShrugUpper = Mathf.Clamp01(fricativeScore * loudness * 0.18f),
                TongueOut = 0f,

                BrowInnerUp = Mathf.Clamp01(stress * 0.34f),
                BrowOuterUp = Mathf.Clamp01(stress * 0.24f),
                CheekSquint = negativeMood ? 0f : Mathf.Clamp01(loudness * 0.22f + stress * 0.16f),
                BreathInhale = 0f,
                SyllableStress = stress,
                AudioRms = loudness,

                Aa = aa,
                Ih = ih,
                Ou = ou,
                Ee = ee,
                Oh = oh
            };
            frame.ClampAll();
            return frame;
        }

        private static float GoertzelCoeff(float targetHz, int sampleRate)
        {
            float clampedHz = Mathf.Clamp(targetHz, 20f, sampleRate * 0.45f);
            float omega = (2f * Mathf.PI * clampedHz) / sampleRate;
            return 2f * Mathf.Cos(omega);
        }

        private static float GoertzelMag(float s1, float s2, float coeff)
        {
            float power = s1 * s1 + s2 * s2 - coeff * s1 * s2;
            return power > 1e-12f ? Mathf.Sqrt(power) : 0f;
        }
    }

    /// <summary>
    /// EN + JA phoneme/mora/SAPI-5 viseme co-articulation generator and acoustic fusion engine.
    /// Produces crisp bilabial closures, labiodental lip tucks, sibilant stretch, tongue cues,
    /// anticipatory lip rounding, and punctuation-driven brow/cheek prosody.
    /// </summary>
    public static class SpeechPhonemeCoarticulator
    {
        public static ArticulationPhonemeClass MapSapiVisemeId(int sapiVisemeId)
        {
            return sapiVisemeId switch
            {
                0 => ArticulationPhonemeClass.Silence,
                21 => ArticulationPhonemeClass.Bilabial,       // p, b, m
                18 => ArticulationPhonemeClass.Labiodental,    // f, v
                15 or 16 => ArticulationPhonemeClass.Sibilant, // s, z, sh, ch, jh, zh
                14 or 17 or 19 => ArticulationPhonemeClass.DentalAlveolar, // l, th, dh, d, t, n, r
                20 => ArticulationPhonemeClass.Velar,          // k, g, ng
                7 => ArticulationPhonemeClass.VowelOu,         // w, uw
                3 or 8 or 10 or 13 => ArticulationPhonemeClass.VowelOh, // ao, ow, oy, r-colored o
                1 or 2 or 9 or 11 => ArticulationPhonemeClass.VowelAa,  // ae, ax, ah, aa, aw, ay
                4 or 5 => ArticulationPhonemeClass.VowelEe,    // ey, eh, er
                6 or 12 => ArticulationPhonemeClass.VowelIh,   // y, iy, ih, ix, hh
                _ => ArticulationPhonemeClass.Silence
            };
        }

        public static ArticulationPhonemeClass MapVoiceVoxConsonant(string consonantToken)
        {
            if (string.IsNullOrWhiteSpace(consonantToken)) return ArticulationPhonemeClass.Silence;
            ReadOnlySpan<char> c = consonantToken.AsSpan().Trim();
            if (c.Length == 1)
            {
                char ch = char.ToLowerInvariant(c[0]);
                return ch switch
                {
                    'p' or 'b' or 'm' => ArticulationPhonemeClass.Bilabial,
                    'f' or 'v' => ArticulationPhonemeClass.Labiodental,
                    's' or 'z' or 'j' => ArticulationPhonemeClass.Sibilant,
                    't' or 'd' or 'n' or 'r' or 'l' => ArticulationPhonemeClass.DentalAlveolar,
                    'w' => ArticulationPhonemeClass.VowelOu,
                    'y' => ArticulationPhonemeClass.VowelIh,
                    'k' or 'g' or 'h' => ArticulationPhonemeClass.Velar,
                    _ => ArticulationPhonemeClass.Silence
                };
            }
            if (c.Equals("py", StringComparison.OrdinalIgnoreCase) ||
                c.Equals("by", StringComparison.OrdinalIgnoreCase) ||
                c.Equals("my", StringComparison.OrdinalIgnoreCase))
            {
                return ArticulationPhonemeClass.Bilabial;
            }
            if (c.Equals("sh", StringComparison.OrdinalIgnoreCase) ||
                c.Equals("ts", StringComparison.OrdinalIgnoreCase) ||
                c.Equals("ch", StringComparison.OrdinalIgnoreCase))
            {
                return ArticulationPhonemeClass.Sibilant;
            }
            if (c.Equals("ny", StringComparison.OrdinalIgnoreCase) ||
                c.Equals("ry", StringComparison.OrdinalIgnoreCase))
            {
                return ArticulationPhonemeClass.DentalAlveolar;
            }
            if (c.Equals("ky", StringComparison.OrdinalIgnoreCase) ||
                c.Equals("gy", StringComparison.OrdinalIgnoreCase) ||
                c.Equals("hy", StringComparison.OrdinalIgnoreCase))
            {
                return ArticulationPhonemeClass.Velar;
            }
            if (c.Equals("n_mora", StringComparison.OrdinalIgnoreCase) ||
                c.Equals("nn", StringComparison.OrdinalIgnoreCase))
            {
                return ArticulationPhonemeClass.NasalMora;
            }
            return ArticulationPhonemeClass.Silence;
        }

        public static ArticulationPhonemeClass MapVisemeToken(string visemeToken)
        {
            if (string.IsNullOrWhiteSpace(visemeToken)) return ArticulationPhonemeClass.Silence;
            ReadOnlySpan<char> v = visemeToken.AsSpan().Trim();
            if (v.Equals("aa", StringComparison.OrdinalIgnoreCase)) return ArticulationPhonemeClass.VowelAa;
            if (v.Equals("ih", StringComparison.OrdinalIgnoreCase)) return ArticulationPhonemeClass.VowelIh;
            if (v.Equals("ou", StringComparison.OrdinalIgnoreCase)) return ArticulationPhonemeClass.VowelOu;
            if (v.Equals("ee", StringComparison.OrdinalIgnoreCase)) return ArticulationPhonemeClass.VowelEe;
            if (v.Equals("oh", StringComparison.OrdinalIgnoreCase)) return ArticulationPhonemeClass.VowelOh;
            return ArticulationPhonemeClass.Silence;
        }

        public static float GetClassRoundness(ArticulationPhonemeClass cls)
        {
            return cls switch
            {
                ArticulationPhonemeClass.VowelOu => 1.0f,
                ArticulationPhonemeClass.VowelOh => 0.72f,
                ArticulationPhonemeClass.BreathInhale => 0.35f,
                _ => 0f
            };
        }

        public static float GetClassOpenness(ArticulationPhonemeClass cls)
        {
            return cls switch
            {
                ArticulationPhonemeClass.VowelAa => 1.0f,
                ArticulationPhonemeClass.VowelOh => 0.70f,
                ArticulationPhonemeClass.VowelEe => 0.45f,
                _ => 0f
            };
        }

        /// <summary>
        /// Builds a complete ARKit-52 speech &amp; prosody frame for a single phoneme class with lookahead co-articulation.
        /// </summary>
        public static SpeechArticulationFrame BuildFrameForPhoneme(
            ArticulationPhonemeClass cls,
            float intensity01 = 0.85f,
            float nextRoundness01 = 0f,
            float nextOpenness01 = 0f,
            float prosodyBoost01 = 0f,
            bool isQuestion = false,
            bool isExclamation = false)
        {
            float w = SpeechArticulationFrame.ClampSafe01(intensity01);
            float roundAhead = SpeechArticulationFrame.ClampSafe01(nextRoundness01);
            float openAhead = SpeechArticulationFrame.ClampSafe01(nextOpenness01);
            float boost = SpeechArticulationFrame.ClampSafe01(prosodyBoost01);

            if (cls == ArticulationPhonemeClass.Silence || w <= 0.001f)
            {
                return default;
            }

            var f = new SpeechArticulationFrame
            {
                AudioRms = w,
                SyllableStress = Mathf.Clamp01(boost + (isExclamation ? 0.35f : 0f))
            };

            switch (cls)
            {
                case ArticulationPhonemeClass.BreathInhale:
                    f.JawOpen = 0.16f * w;
                    f.MouthFunnel = 0.24f * w;
                    f.MouthPucker = 0.18f * w;
                    f.BrowInnerUp = 0.14f * w;
                    f.BreathInhale = 0.75f * w;
                    f.Ou = 0.26f * w;
                    break;

                case ArticulationPhonemeClass.Bilabial:
                    // Crisp bilabial closure (p/b/m): presses lips together and zeros open VRM vowels
                    f.JawOpen = 0f;
                    f.MouthClose = 0.88f * w;
                    f.MouthPress = 0.76f * w;
                    f.MouthRollLower = 0.42f * w;
                    f.MouthRollUpper = 0.42f * w;
                    f.MouthShrugUpper = 0.26f * w;
                    f.MouthPucker = 0.18f * roundAhead * w;
                    f.Aa = 0f; f.Ih = 0f; f.Ou = 0f; f.Ee = 0f; f.Oh = 0f;
                    break;

                case ArticulationPhonemeClass.Labiodental:
                    // Crisp f/v lower-lip tuck beneath upper teeth
                    f.JawOpen = 0.12f * w;
                    f.MouthRollLower = 0.68f * w;
                    f.MouthUpperUp = 0.38f * w;
                    f.MouthFunnel = (0.20f + 0.18f * roundAhead) * w;
                    f.MouthStretch = 0.18f * w;
                    f.Ih = 0.26f * w;
                    f.Ou = (0.18f + 0.12f * roundAhead) * w;
                    break;

                case ArticulationPhonemeClass.DentalAlveolar:
                    // th / l / t / d / n / r subtle tongue-tip & narrow aperture cue
                    f.JawOpen = (0.24f + 0.10f * openAhead) * w;
                    f.MouthLowerDown = 0.20f * w;
                    f.MouthStretch = 0.22f * w;
                    f.TongueOut = 0.28f * w;
                    f.MouthPucker = 0.22f * roundAhead * w;
                    f.Ih = 0.26f * w;
                    f.Ee = 0.18f * w;
                    f.Aa = 0.14f * openAhead * w;
                    break;

                case ArticulationPhonemeClass.Sibilant:
                    // s / z / sh / ch crisp teeth-close sibilant stretch
                    f.JawOpen = 0.14f * w;
                    f.MouthStretch = 0.58f * w;
                    f.MouthUpperUp = 0.30f * w;
                    f.MouthFunnel = (0.24f + 0.22f * roundAhead) * w;
                    f.MouthSmile = 0.18f * w;
                    f.Ih = 0.40f * w;
                    f.Ee = 0.22f * w;
                    break;

                case ArticulationPhonemeClass.Velar:
                    // k / g / h light open-throat prep
                    f.JawOpen = (0.26f + 0.14f * openAhead) * w;
                    f.MouthLowerDown = 0.18f * w;
                    f.MouthFunnel = 0.18f * roundAhead * w;
                    f.Aa = (0.22f + 0.16f * openAhead) * w;
                    f.Oh = 0.14f * roundAhead * w;
                    break;

                case ArticulationPhonemeClass.NasalMora:
                    f.JawOpen = 0.08f * w;
                    f.MouthClose = 0.42f * w;
                    f.MouthPress = 0.36f * w;
                    f.MouthPucker = 0.22f * w;
                    f.Ou = 0.28f * w;
                    break;

                case ArticulationPhonemeClass.VowelAa:
                    f.JawOpen = 0.80f * w;
                    f.MouthLowerDown = 0.42f * w;
                    f.MouthFunnel = 0.18f * w;
                    f.MouthSmile = 0.14f * w;
                    f.Aa = 0.92f * w;
                    f.Oh = 0.16f * w;
                    break;

                case ArticulationPhonemeClass.VowelIh:
                    f.JawOpen = 0.24f * w;
                    f.MouthStretch = 0.58f * w;
                    f.MouthUpperUp = 0.28f * w;
                    f.MouthSmile = 0.32f * w;
                    f.Ih = 0.88f * w;
                    f.Ee = 0.20f * w;
                    break;

                case ArticulationPhonemeClass.VowelOu:
                    f.JawOpen = 0.26f * w;
                    f.MouthPucker = 0.82f * w;
                    f.MouthFunnel = 0.46f * w;
                    f.Ou = 0.90f * w;
                    f.Oh = 0.18f * w;
                    break;

                case ArticulationPhonemeClass.VowelEe:
                    f.JawOpen = 0.32f * w;
                    f.MouthStretch = 0.64f * w;
                    f.MouthSmile = 0.44f * w;
                    f.MouthLowerDown = 0.18f * w;
                    f.Ee = 0.88f * w;
                    f.Ih = 0.18f * w;
                    break;

                case ArticulationPhonemeClass.VowelOh:
                    f.JawOpen = 0.54f * w;
                    f.MouthFunnel = 0.82f * w;
                    f.MouthPucker = 0.36f * w;
                    f.MouthLowerDown = 0.22f * w;
                    f.Oh = 0.90f * w;
                    f.Aa = 0.18f * w;
                    break;
            }

            // Prosodic upper-face co-articulation (stressed syllable brow lift, question inquiry, warm cheek squint)
            float browInner = boost * 0.26f + (isQuestion ? 0.36f * w : 0f) + (isExclamation ? 0.24f * w : 0f);
            float browOuter = boost * 0.20f + (isQuestion ? 0.22f * w : 0f) + (isExclamation ? 0.28f * w : 0f);
            float cheek = (f.Aa * 0.14f + f.Ee * 0.24f + f.Ih * 0.18f) + boost * 0.16f + (isExclamation ? 0.22f * w : 0f);

            f.BrowInnerUp = Mathf.Max(f.BrowInnerUp, browInner);
            f.BrowOuterUp = Mathf.Max(f.BrowOuterUp, browOuter);
            f.CheekSquint = Mathf.Max(f.CheekSquint, cheek);

            f.ClampAll();
            return f;
        }

        /// <summary>
        /// Fuses phoneme articulation accuracy (preserving crisp bilabial/labiodental shapes) with live
        /// PCM acoustic energy, stress onsets, and formant modulation.
        /// </summary>
        public static SpeechArticulationFrame FusePhonemeWithAcoustics(
            in SpeechArticulationFrame phonemeFrame,
            in SpeechArticulationFrame acousticFrame,
            float acousticWeight01 = 0.45f)
        {
            float aw = SpeechArticulationFrame.ClampSafe01(acousticWeight01);

            // Preserve crisp bilabial lip closure even if acoustic RMS has slight release tail
            if (phonemeFrame.MouthClose >= 0.45f)
            {
                SpeechArticulationFrame closed = phonemeFrame;
                closed.BrowInnerUp = Mathf.Max(phonemeFrame.BrowInnerUp, acousticFrame.BrowInnerUp);
                closed.BrowOuterUp = Mathf.Max(phonemeFrame.BrowOuterUp, acousticFrame.BrowOuterUp);
                closed.CheekSquint = Mathf.Max(phonemeFrame.CheekSquint, acousticFrame.CheekSquint);
                closed.SyllableStress = Mathf.Max(phonemeFrame.SyllableStress, acousticFrame.SyllableStress);
                closed.AudioRms = Mathf.Max(phonemeFrame.AudioRms, acousticFrame.AudioRms);
                closed.ClampAll();
                return closed;
            }

            float rmsMod = acousticFrame.AudioRms > 0.01f
                ? Mathf.Lerp(0.65f, 1.08f, acousticFrame.AudioRms)
                : 1.0f;

            var f = new SpeechArticulationFrame
            {
                JawOpen = Mathf.Lerp(phonemeFrame.JawOpen * rmsMod, acousticFrame.JawOpen, aw * 0.55f),
                MouthClose = Mathf.Max(phonemeFrame.MouthClose, acousticFrame.MouthClose),
                MouthFunnel = Mathf.Lerp(phonemeFrame.MouthFunnel * rmsMod, acousticFrame.MouthFunnel, aw * 0.45f),
                MouthPucker = Mathf.Lerp(phonemeFrame.MouthPucker * rmsMod, acousticFrame.MouthPucker, aw * 0.45f),
                MouthRollLower = Mathf.Max(phonemeFrame.MouthRollLower, acousticFrame.MouthRollLower * aw),
                MouthRollUpper = Mathf.Max(phonemeFrame.MouthRollUpper, acousticFrame.MouthRollUpper * aw),
                MouthPress = Mathf.Max(phonemeFrame.MouthPress, acousticFrame.MouthPress * aw),
                MouthStretch = Mathf.Lerp(phonemeFrame.MouthStretch * rmsMod, acousticFrame.MouthStretch, aw * 0.45f),
                MouthSmile = Mathf.Max(phonemeFrame.MouthSmile * rmsMod, acousticFrame.MouthSmile * aw),
                MouthLowerDown = Mathf.Lerp(phonemeFrame.MouthLowerDown * rmsMod, acousticFrame.MouthLowerDown, aw * 0.50f),
                MouthUpperUp = Mathf.Max(phonemeFrame.MouthUpperUp, acousticFrame.MouthUpperUp * aw),
                MouthShrugUpper = Mathf.Max(phonemeFrame.MouthShrugUpper, acousticFrame.MouthShrugUpper * aw),
                TongueOut = phonemeFrame.TongueOut,

                BrowInnerUp = Mathf.Max(phonemeFrame.BrowInnerUp, acousticFrame.BrowInnerUp),
                BrowOuterUp = Mathf.Max(phonemeFrame.BrowOuterUp, acousticFrame.BrowOuterUp),
                CheekSquint = Mathf.Max(phonemeFrame.CheekSquint, acousticFrame.CheekSquint),
                BreathInhale = Mathf.Max(phonemeFrame.BreathInhale, acousticFrame.BreathInhale),
                SyllableStress = Mathf.Max(phonemeFrame.SyllableStress, acousticFrame.SyllableStress),
                AudioRms = Mathf.Max(phonemeFrame.AudioRms * 0.5f, acousticFrame.AudioRms),

                Aa = Mathf.Lerp(phonemeFrame.Aa * rmsMod, acousticFrame.Aa, aw * 0.45f),
                Ih = Mathf.Lerp(phonemeFrame.Ih * rmsMod, acousticFrame.Ih, aw * 0.45f),
                Ou = Mathf.Lerp(phonemeFrame.Ou * rmsMod, acousticFrame.Ou, aw * 0.45f),
                Ee = Mathf.Lerp(phonemeFrame.Ee * rmsMod, acousticFrame.Ee, aw * 0.45f),
                Oh = Mathf.Lerp(phonemeFrame.Oh * rmsMod, acousticFrame.Oh, aw * 0.45f)
            };
            f.ClampAll();
            return f;
        }

        /// <summary>
        /// Extracts an ordered sequence of consonant, vowel, and breath/punctuation co-articulation cues
        /// from English or Japanese text in a single linear pass (no regex allocations).
        /// </summary>
        public static void ExtractTextCoarticulationSequence(string text, List<CoarticulationCue> outCues)
        {
            if (outCues == null) return;
            outCues.Clear();
            if (string.IsNullOrWhiteSpace(text)) return;

            int len = text.Length;
            ArticulationPhonemeClass lastCls = ArticulationPhonemeClass.Silence;
            int sentenceStart = 0;
            int sentenceEnd = FindSentenceBoundary(text, 0, out bool sentenceIsQuestion, out bool sentenceIsExclamation);

            for (int i = 0; i < len && outCues.Count < 160; i++)
            {
                if (i > sentenceEnd)
                {
                    sentenceStart = i;
                    sentenceEnd = FindSentenceBoundary(text, i, out sentenceIsQuestion, out sentenceIsExclamation);
                }

                char raw = text[i];
                char ch = char.ToLowerInvariant(raw);
                char next = i + 1 < len ? char.ToLowerInvariant(text[i + 1]) : '\0';
                bool nearSentenceEnd = i >= Math.Max(sentenceStart, sentenceEnd - 4);
                bool cueQuestion = sentenceIsQuestion && nearSentenceEnd;
                bool cueExclaim = sentenceIsExclamation && (nearSentenceEnd || i == sentenceStart);
                float stress = cueExclaim ? 0.35f : (cueQuestion ? 0.25f : 0.08f);

                if (raw == ',' || raw == '、' || raw == ';' || raw == '…')
                {
                    outCues.Add(new CoarticulationCue(ArticulationPhonemeClass.BreathInhale, 0.45f));
                    lastCls = ArticulationPhonemeClass.BreathInhale;
                    continue;
                }
                if (raw == '.' || raw == '。' || raw == '?' || raw == '？' || raw == '!' || raw == '！')
                {
                    if (lastCls != ArticulationPhonemeClass.Silence)
                    {
                        outCues.Add(new CoarticulationCue(ArticulationPhonemeClass.Silence, 0f, 0f, cueQuestion, cueExclaim));
                        lastCls = ArticulationPhonemeClass.Silence;
                    }
                    continue;
                }

                // Japanese Hiragana / Katakana mora expansion (emits consonant then vowel!)
                if (TryMapJapaneseKana(raw, out ArticulationPhonemeClass jaConsonant, out ArticulationPhonemeClass jaVowel))
                {
                    if (jaConsonant != ArticulationPhonemeClass.Silence && jaConsonant != lastCls)
                    {
                        outCues.Add(new CoarticulationCue(jaConsonant, 0.72f, stress * 0.5f, cueQuestion, cueExclaim));
                        lastCls = jaConsonant;
                    }
                    if (jaVowel != ArticulationPhonemeClass.Silence)
                    {
                        outCues.Add(new CoarticulationCue(jaVowel, 0.84f, stress, cueQuestion, cueExclaim));
                        lastCls = jaVowel;
                    }
                    continue;
                }

                // English digraphs first (th, sh, ch, ph, oo, ee, ea, ou)
                if (ch == 't' && next == 'h')
                {
                    EmitUnique(outCues, ArticulationPhonemeClass.DentalAlveolar, 0.78f, stress, cueQuestion, cueExclaim, ref lastCls);
                    i++; continue;
                }
                if ((ch == 's' || ch == 'c') && next == 'h')
                {
                    EmitUnique(outCues, ArticulationPhonemeClass.Sibilant, 0.78f, stress, cueQuestion, cueExclaim, ref lastCls);
                    i++; continue;
                }
                if (ch == 'p' && next == 'h')
                {
                    EmitUnique(outCues, ArticulationPhonemeClass.Labiodental, 0.78f, stress, cueQuestion, cueExclaim, ref lastCls);
                    i++; continue;
                }
                if (ch == 'o' && (next == 'o' || next == 'u' || next == 'w'))
                {
                    EmitUnique(outCues, ArticulationPhonemeClass.VowelOu, 0.86f, stress, cueQuestion, cueExclaim, ref lastCls);
                    i++; continue;
                }
                if (ch == 'e' && (next == 'e' || next == 'a'))
                {
                    EmitUnique(outCues, ArticulationPhonemeClass.VowelEe, 0.86f, stress, cueQuestion, cueExclaim, ref lastCls);
                    i++; continue;
                }

                ArticulationPhonemeClass mapped = ch switch
                {
                    'p' or 'b' or 'm' => ArticulationPhonemeClass.Bilabial,
                    'f' or 'v' => ArticulationPhonemeClass.Labiodental,
                    's' or 'z' or 'x' or 'j' => ArticulationPhonemeClass.Sibilant,
                    't' or 'd' or 'n' or 'l' or 'r' => ArticulationPhonemeClass.DentalAlveolar,
                    'k' or 'g' or 'c' or 'q' or 'h' => ArticulationPhonemeClass.Velar,
                    'a' => ArticulationPhonemeClass.VowelAa,
                    'i' or 'y' => ArticulationPhonemeClass.VowelIh,
                    'u' or 'w' => ArticulationPhonemeClass.VowelOu,
                    'e' => ArticulationPhonemeClass.VowelEe,
                    'o' => ArticulationPhonemeClass.VowelOh,
                    _ => ArticulationPhonemeClass.Silence
                };

                if (mapped != ArticulationPhonemeClass.Silence)
                {
                    float amp = IsVowelClass(mapped) ? 0.84f : 0.72f;
                    EmitUnique(outCues, mapped, amp, stress, cueQuestion, cueExclaim, ref lastCls);
                }
            }
        }

        public static bool IsVowelClass(ArticulationPhonemeClass cls)
        {
            return cls == ArticulationPhonemeClass.VowelAa ||
                   cls == ArticulationPhonemeClass.VowelIh ||
                   cls == ArticulationPhonemeClass.VowelOu ||
                   cls == ArticulationPhonemeClass.VowelEe ||
                   cls == ArticulationPhonemeClass.VowelOh;
        }

        private static int FindSentenceBoundary(string text, int startIndex, out bool isQuestion, out bool isExclamation)
        {
            isQuestion = false;
            isExclamation = false;
            int len = text.Length;
            for (int k = startIndex; k < len; k++)
            {
                char c = text[k];
                if (c == '?' || c == '？')
                {
                    isQuestion = true;
                    return k;
                }
                if (c == '!' || c == '！')
                {
                    isExclamation = true;
                    return k;
                }
                if (c == '.' || c == '。')
                {
                    return k;
                }
            }
            return len - 1;
        }

        private static void EmitUnique(
            List<CoarticulationCue> list,
            ArticulationPhonemeClass cls,
            float intensity,
            float stress,
            bool isQuestion,
            bool isExclaim,
            ref ArticulationPhonemeClass lastCls)
        {
            if (cls == lastCls && !IsVowelClass(cls)) return;
            list.Add(new CoarticulationCue(cls, intensity, stress, isQuestion, isExclaim));
            lastCls = cls;
        }

        private static bool TryMapJapaneseKana(
            char raw,
            out ArticulationPhonemeClass consonant,
            out ArticulationPhonemeClass vowel)
        {
            consonant = ArticulationPhonemeClass.Silence;
            vowel = ArticulationPhonemeClass.Silence;

            // Normalize Katakana (U+30A1..U+30F6) to Hiragana (U+3041..U+3096)
            char h = raw;
            if (h >= '\u30A1' && h <= '\u30F6')
            {
                h = (char)(h - 0x60);
            }
            if (h < '\u3041' || h > '\u3096') return false;

            switch (h)
            {
                case 'あ': case 'ぁ': vowel = ArticulationPhonemeClass.VowelAa; return true;
                case 'い': case 'ぃ': vowel = ArticulationPhonemeClass.VowelIh; return true;
                case 'う': case 'ぅ': vowel = ArticulationPhonemeClass.VowelOu; return true;
                case 'え': case 'ぇ': vowel = ArticulationPhonemeClass.VowelEe; return true;
                case 'お': case 'ぉ': vowel = ArticulationPhonemeClass.VowelOh; return true;
                case 'ん': vowel = ArticulationPhonemeClass.NasalMora; return true;
                case 'っ': consonant = ArticulationPhonemeClass.Silence; return true;

                // K / G row -> Velar
                case 'か': case 'が': consonant = ArticulationPhonemeClass.Velar; vowel = ArticulationPhonemeClass.VowelAa; return true;
                case 'き': case 'ぎ': consonant = ArticulationPhonemeClass.Velar; vowel = ArticulationPhonemeClass.VowelIh; return true;
                case 'く': case 'ぐ': consonant = ArticulationPhonemeClass.Velar; vowel = ArticulationPhonemeClass.VowelOu; return true;
                case 'け': case 'げ': consonant = ArticulationPhonemeClass.Velar; vowel = ArticulationPhonemeClass.VowelEe; return true;
                case 'こ': case 'ご': consonant = ArticulationPhonemeClass.Velar; vowel = ArticulationPhonemeClass.VowelOh; return true;

                // S / Z row -> Sibilant
                case 'さ': case 'ざ': consonant = ArticulationPhonemeClass.Sibilant; vowel = ArticulationPhonemeClass.VowelAa; return true;
                case 'し': case 'じ': consonant = ArticulationPhonemeClass.Sibilant; vowel = ArticulationPhonemeClass.VowelIh; return true;
                case 'す': case 'ず': consonant = ArticulationPhonemeClass.Sibilant; vowel = ArticulationPhonemeClass.VowelOu; return true;
                case 'せ': case 'ぜ': consonant = ArticulationPhonemeClass.Sibilant; vowel = ArticulationPhonemeClass.VowelEe; return true;
                case 'そ': case 'ぞ': consonant = ArticulationPhonemeClass.Sibilant; vowel = ArticulationPhonemeClass.VowelOh; return true;

                // T / D row -> DentalAlveolar (chi/tsu -> Sibilant)
                case 'た': case 'だ': consonant = ArticulationPhonemeClass.DentalAlveolar; vowel = ArticulationPhonemeClass.VowelAa; return true;
                case 'ち': case 'ぢ': consonant = ArticulationPhonemeClass.Sibilant; vowel = ArticulationPhonemeClass.VowelIh; return true;
                case 'つ': case 'づ': consonant = ArticulationPhonemeClass.Sibilant; vowel = ArticulationPhonemeClass.VowelOu; return true;
                case 'て': case 'で': consonant = ArticulationPhonemeClass.DentalAlveolar; vowel = ArticulationPhonemeClass.VowelEe; return true;
                case 'と': case 'ど': consonant = ArticulationPhonemeClass.DentalAlveolar; vowel = ArticulationPhonemeClass.VowelOh; return true;

                // N / R row -> DentalAlveolar
                case 'な': case 'ら': consonant = ArticulationPhonemeClass.DentalAlveolar; vowel = ArticulationPhonemeClass.VowelAa; return true;
                case 'に': case 'り': consonant = ArticulationPhonemeClass.DentalAlveolar; vowel = ArticulationPhonemeClass.VowelIh; return true;
                case 'ぬ': case 'る': consonant = ArticulationPhonemeClass.DentalAlveolar; vowel = ArticulationPhonemeClass.VowelOu; return true;
                case 'ね': case 'れ': consonant = ArticulationPhonemeClass.DentalAlveolar; vowel = ArticulationPhonemeClass.VowelEe; return true;
                case 'の': case 'ろ': consonant = ArticulationPhonemeClass.DentalAlveolar; vowel = ArticulationPhonemeClass.VowelOh; return true;

                // H row (fu -> Labiodental), B / P / M rows -> Bilabial
                case 'は': consonant = ArticulationPhonemeClass.Velar; vowel = ArticulationPhonemeClass.VowelAa; return true;
                case 'ひ': consonant = ArticulationPhonemeClass.Velar; vowel = ArticulationPhonemeClass.VowelIh; return true;
                case 'ふ': consonant = ArticulationPhonemeClass.Labiodental; vowel = ArticulationPhonemeClass.VowelOu; return true;
                case 'へ': consonant = ArticulationPhonemeClass.Velar; vowel = ArticulationPhonemeClass.VowelEe; return true;
                case 'ほ': consonant = ArticulationPhonemeClass.Velar; vowel = ArticulationPhonemeClass.VowelOh; return true;

                case 'ば': case 'ぱ': case 'ま': consonant = ArticulationPhonemeClass.Bilabial; vowel = ArticulationPhonemeClass.VowelAa; return true;
                case 'び': case 'ぴ': case 'み': consonant = ArticulationPhonemeClass.Bilabial; vowel = ArticulationPhonemeClass.VowelIh; return true;
                case 'ぶ': case 'ぷ': case 'む': consonant = ArticulationPhonemeClass.Bilabial; vowel = ArticulationPhonemeClass.VowelOu; return true;
                case 'べ': case 'ぺ': case 'め': consonant = ArticulationPhonemeClass.Bilabial; vowel = ArticulationPhonemeClass.VowelEe; return true;
                case 'ぼ': case 'ぽ': case 'も': consonant = ArticulationPhonemeClass.Bilabial; vowel = ArticulationPhonemeClass.VowelOh; return true;

                // Y / W rows
                case 'や': case 'ゃ': consonant = ArticulationPhonemeClass.VowelIh; vowel = ArticulationPhonemeClass.VowelAa; return true;
                case 'ゆ': case 'ゅ': consonant = ArticulationPhonemeClass.VowelIh; vowel = ArticulationPhonemeClass.VowelOu; return true;
                case 'よ': case 'ょ': consonant = ArticulationPhonemeClass.VowelIh; vowel = ArticulationPhonemeClass.VowelOh; return true;
                case 'わ': case 'ゎ': consonant = ArticulationPhonemeClass.VowelOu; vowel = ArticulationPhonemeClass.VowelAa; return true;
                case 'を': vowel = ArticulationPhonemeClass.VowelOh; return true;
                default: return false;
            }
        }
    }

    /// <summary>
    /// Asymmetric per-channel exponential damper for ARKit-52 speech and upper-face micro-expressions.
    /// Bilabials close snappily (22 ms); open shapes attack at 32 ms and release at 78 ms; prosody glides smoothly.
    /// </summary>
    public sealed class SpeechArticulationDamper
    {
        public const float BilabialAttackTau = 0.022f;
        public const float BilabialReleaseTau = 0.055f;
        public const float MouthAttackTau = 0.032f;
        public const float MouthReleaseTau = 0.078f;
        public const float ProsodyAttackTau = 0.065f;
        public const float ProsodyReleaseTau = 0.130f;

        private SpeechArticulationFrame _target;
        private SpeechArticulationFrame _current;

        public SpeechArticulationFrame Current => _current;
        public SpeechArticulationFrame Target => _target;

        public void SetTarget(in SpeechArticulationFrame target)
        {
            _target = target;
            _target.ClampAll();
        }

        public void SetImmediate(in SpeechArticulationFrame frame)
        {
            _target = frame;
            _target.ClampAll();
            _current = _target;
        }

        public void ClearTarget()
        {
            _target = default;
        }

        public void Reset()
        {
            _target = default;
            _current = default;
        }

        public SpeechArticulationFrame Step(float dt)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 1e-6f) return _current;
            float safeDt = Mathf.Min(dt, 0.10f);

            _current.JawOpen = StepChannel(_current.JawOpen, _target.JawOpen, safeDt, MouthAttackTau, MouthReleaseTau);
            _current.MouthClose = StepChannel(_current.MouthClose, _target.MouthClose, safeDt, BilabialAttackTau, BilabialReleaseTau);
            _current.MouthFunnel = StepChannel(_current.MouthFunnel, _target.MouthFunnel, safeDt, MouthAttackTau, MouthReleaseTau);
            _current.MouthPucker = StepChannel(_current.MouthPucker, _target.MouthPucker, safeDt, MouthAttackTau, MouthReleaseTau);
            _current.MouthRollLower = StepChannel(_current.MouthRollLower, _target.MouthRollLower, safeDt, BilabialAttackTau, MouthReleaseTau);
            _current.MouthRollUpper = StepChannel(_current.MouthRollUpper, _target.MouthRollUpper, safeDt, BilabialAttackTau, MouthReleaseTau);
            _current.MouthPress = StepChannel(_current.MouthPress, _target.MouthPress, safeDt, BilabialAttackTau, BilabialReleaseTau);
            _current.MouthStretch = StepChannel(_current.MouthStretch, _target.MouthStretch, safeDt, MouthAttackTau, MouthReleaseTau);
            _current.MouthSmile = StepChannel(_current.MouthSmile, _target.MouthSmile, safeDt, MouthAttackTau, ProsodyReleaseTau);
            _current.MouthLowerDown = StepChannel(_current.MouthLowerDown, _target.MouthLowerDown, safeDt, MouthAttackTau, MouthReleaseTau);
            _current.MouthUpperUp = StepChannel(_current.MouthUpperUp, _target.MouthUpperUp, safeDt, MouthAttackTau, MouthReleaseTau);
            _current.MouthShrugUpper = StepChannel(_current.MouthShrugUpper, _target.MouthShrugUpper, safeDt, MouthAttackTau, MouthReleaseTau);
            _current.TongueOut = StepChannel(_current.TongueOut, _target.TongueOut, safeDt, MouthAttackTau, BilabialReleaseTau);

            _current.BrowInnerUp = StepChannel(_current.BrowInnerUp, _target.BrowInnerUp, safeDt, ProsodyAttackTau, ProsodyReleaseTau);
            _current.BrowOuterUp = StepChannel(_current.BrowOuterUp, _target.BrowOuterUp, safeDt, ProsodyAttackTau, ProsodyReleaseTau);
            _current.CheekSquint = StepChannel(_current.CheekSquint, _target.CheekSquint, safeDt, ProsodyAttackTau, ProsodyReleaseTau);
            _current.BreathInhale = StepChannel(_current.BreathInhale, _target.BreathInhale, safeDt, ProsodyAttackTau, ProsodyReleaseTau);
            _current.SyllableStress = StepChannel(_current.SyllableStress, _target.SyllableStress, safeDt, MouthAttackTau, ProsodyReleaseTau);
            _current.AudioRms = StepChannel(_current.AudioRms, _target.AudioRms, safeDt, MouthAttackTau, MouthReleaseTau);

            // When bilabial closure is high, accelerate vowel closure so VRM10 mouths close crisply on p/b/m
            float vowelCloseTau = _target.MouthClose > 0.45f ? BilabialAttackTau : MouthReleaseTau;
            _current.Aa = StepChannel(_current.Aa, _target.Aa, safeDt, MouthAttackTau, vowelCloseTau);
            _current.Ih = StepChannel(_current.Ih, _target.Ih, safeDt, MouthAttackTau, vowelCloseTau);
            _current.Ou = StepChannel(_current.Ou, _target.Ou, safeDt, MouthAttackTau, vowelCloseTau);
            _current.Ee = StepChannel(_current.Ee, _target.Ee, safeDt, MouthAttackTau, vowelCloseTau);
            _current.Oh = StepChannel(_current.Oh, _target.Oh, safeDt, MouthAttackTau, vowelCloseTau);

            return _current;
        }

        private static float StepChannel(float cur, float goal, float dt, float attackTau, float releaseTau)
        {
            float tau = goal > cur ? attackTau : releaseTau;
            float alpha = 1f - Mathf.Exp(-dt / Math.Max(0.004f, tau));
            float next = cur + (goal - cur) * alpha;
            return next < 0.001f && goal <= 0.001f ? 0f : Mathf.Clamp01(next);
        }
    }

    /// <summary>
    /// Deterministic blend arbiter between live Webcam face mocap (U5) and live TTS/Singing speech (U8).
    /// Speech owns lower-face mouth/jaw channels with a smooth 120 ms cross-fade; webcam retains eyes/blinks
    /// and blends upper-face brow/cheek cues cleanly without flicker or over-driving.
    /// </summary>
    public sealed class FacialBlendArbiter
    {
        public const float CrossFadeSeconds = 0.12f;

        public static readonly string[] LowerFaceSpeechArkit52Shapes =
        {
            "jawOpen", "jawForward", "jawLeft", "jawRight",
            "mouthClose", "mouthFunnel", "mouthPucker", "mouthLeft", "mouthRight",
            "mouthSmileLeft", "mouthSmileRight", "mouthFrownLeft", "mouthFrownRight",
            "mouthDimpleLeft", "mouthDimpleRight", "mouthStretchLeft", "mouthStretchRight",
            "mouthRollLower", "mouthRollUpper", "mouthShrugLower", "mouthShrugUpper",
            "mouthPressLeft", "mouthPressRight", "mouthLowerDownLeft", "mouthLowerDownRight",
            "mouthUpperUpLeft", "mouthUpperUpRight", "tongueOut"
        };

        private float _speechDominance01;
        public float SpeechDominance01 => _speechDominance01;

        public void Reset()
        {
            _speechDominance01 = 0f;
        }

        public void ArbitrateWebcamWithSpeech(
            IReadOnlyDictionary<string, float> webcamWeights,
            in SpeechArticulationFrame speechFrame,
            float dt,
            bool isSpeechActive,
            Dictionary<string, float> outBlendedWeights)
        {
            if (outBlendedWeights == null) return;
            outBlendedWeights.Clear();

            if (webcamWeights is Dictionary<string, float> concreteWebcam)
            {
                foreach (var kvp in concreteWebcam)
                {
                    if (!string.IsNullOrEmpty(kvp.Key))
                    {
                        outBlendedWeights[kvp.Key] = SpeechArticulationFrame.ClampSafe01(kvp.Value);
                    }
                }
            }
            else if (webcamWeights != null)
            {
                foreach (var kvp in webcamWeights)
                {
                    if (!string.IsNullOrEmpty(kvp.Key))
                    {
                        outBlendedWeights[kvp.Key] = SpeechArticulationFrame.ClampSafe01(kvp.Value);
                    }
                }
            }

            float goalDominance = (isSpeechActive || !speechFrame.IsNearZero()) ? 1f : 0f;
            float step = (!float.IsNaN(dt) && !float.IsInfinity(dt) && dt > 0f)
                ? Mathf.Clamp01(dt / CrossFadeSeconds)
                : 0f;
            _speechDominance01 = Mathf.MoveTowards(_speechDominance01, goalDominance, step);

            if (_speechDominance01 <= 0.001f)
            {
                return;
            }

            float d = _speechDominance01;

            // Lower-face mouth visemes: smooth cross-fade from webcam mouth to live speech
            BlendKey(outBlendedWeights, "aa", speechFrame.Aa, d);
            BlendKey(outBlendedWeights, "ih", speechFrame.Ih, d);
            BlendKey(outBlendedWeights, "ou", speechFrame.Ou, d);
            BlendKey(outBlendedWeights, "ee", speechFrame.Ee, d);
            BlendKey(outBlendedWeights, "oh", speechFrame.Oh, d);

            // Upper-face subtle prosody accents: max-blend (never fights webcam blinks/eyes)
            float speechSmile = Mathf.Clamp01(speechFrame.CheekSquint * 0.55f);
            if (speechSmile > 0.01f)
            {
                MaxKey(outBlendedWeights, "softCatSmile", speechSmile * d);
            }
            float speechBrow = Mathf.Clamp01(speechFrame.BrowInnerUp * 0.25f);
            if (speechBrow > 0.01f)
            {
                MaxKey(outBlendedWeights, "surprised", Mathf.Min(0.16f, speechBrow * d));
            }
        }

        /// <summary>
        /// Arbitrates full 52-channel ARKit webcam weights against live U8 speech articulation,
        /// advancing the 120 ms dominance cross-fade clock.
        /// </summary>
        public void ArbitrateArkit52WebcamWithSpeech(
            IReadOnlyDictionary<string, float> webcamArkit52,
            in SpeechArticulationFrame speechFrame,
            float dt,
            bool isSpeechActive,
            Dictionary<string, float> outBlendedArkit52)
        {
            float goalDominance = (isSpeechActive || !speechFrame.IsNearZero()) ? 1f : 0f;
            float step = (!float.IsNaN(dt) && !float.IsInfinity(dt) && dt > 0f)
                ? Mathf.Clamp01(dt / CrossFadeSeconds)
                : 0f;
            _speechDominance01 = Mathf.MoveTowards(_speechDominance01, goalDominance, step);
            ArbitrateArkit52WithDominance(webcamArkit52, in speechFrame, _speechDominance01, outBlendedArkit52);
        }

        /// <summary>
        /// Arbitrates full 52-channel ARKit webcam weights against live U8 speech articulation using
        /// an already-stepped speech dominance factor [0..1] (avoids double-stepping dt within a single frame).
        /// Speech smoothly owns all 28 lower-face jaw/mouth/tongue shapes; webcam retains all 14 eye
        /// blink/gaze/squint/wide shapes untouched; upper-face brow/cheek prosody max-blends cleanly.
        /// </summary>
        public static void ArbitrateArkit52WithDominance(
            IReadOnlyDictionary<string, float> webcamArkit52,
            in SpeechArticulationFrame speechFrame,
            float speechDominance01,
            Dictionary<string, float> outBlendedArkit52)
        {
            if (outBlendedArkit52 == null) return;
            for (int i = 0; i < Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames.Length; i++)
            {
                outBlendedArkit52[Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames[i]] = 0f;
            }

            if (webcamArkit52 != null)
            {
                foreach (var kvp in webcamArkit52)
                {
                    if (string.IsNullOrEmpty(kvp.Key)) continue;
                    if (Arkit52BlendShapeRemapper.TryMatchCanonicalArkit52Name(kvp.Key, out string canonical))
                    {
                        outBlendedArkit52[canonical] = SpeechArticulationFrame.ClampSafe01(kvp.Value);
                    }
                }
            }

            float d = SpeechArticulationFrame.ClampSafe01(speechDominance01);
            if (d <= 0.001f) return;

            // Lower-face mouth/jaw/tongue (28 shapes): smooth cross-fade from webcam to live speech
            BlendKey(outBlendedArkit52, "jawOpen", speechFrame.JawOpen, d);
            BlendKey(outBlendedArkit52, "jawForward", 0f, d);
            BlendKey(outBlendedArkit52, "jawLeft", 0f, d);
            BlendKey(outBlendedArkit52, "jawRight", 0f, d);
            BlendKey(outBlendedArkit52, "mouthClose", speechFrame.MouthClose, d);
            BlendKey(outBlendedArkit52, "mouthFunnel", speechFrame.MouthFunnel, d);
            BlendKey(outBlendedArkit52, "mouthPucker", speechFrame.MouthPucker, d);
            BlendKey(outBlendedArkit52, "mouthLeft", 0f, d);
            BlendKey(outBlendedArkit52, "mouthRight", 0f, d);
            BlendKey(outBlendedArkit52, "mouthSmileLeft", speechFrame.MouthSmile, d);
            BlendKey(outBlendedArkit52, "mouthSmileRight", speechFrame.MouthSmile, d);
            BlendKey(outBlendedArkit52, "mouthFrownLeft", 0f, d);
            BlendKey(outBlendedArkit52, "mouthFrownRight", 0f, d);
            BlendKey(outBlendedArkit52, "mouthDimpleLeft", 0f, d);
            BlendKey(outBlendedArkit52, "mouthDimpleRight", 0f, d);
            BlendKey(outBlendedArkit52, "mouthStretchLeft", speechFrame.MouthStretch, d);
            BlendKey(outBlendedArkit52, "mouthStretchRight", speechFrame.MouthStretch, d);
            BlendKey(outBlendedArkit52, "mouthRollLower", speechFrame.MouthRollLower, d);
            BlendKey(outBlendedArkit52, "mouthRollUpper", speechFrame.MouthRollUpper, d);
            BlendKey(outBlendedArkit52, "mouthShrugLower", 0f, d);
            BlendKey(outBlendedArkit52, "mouthShrugUpper", speechFrame.MouthShrugUpper, d);
            BlendKey(outBlendedArkit52, "mouthPressLeft", speechFrame.MouthPress, d);
            BlendKey(outBlendedArkit52, "mouthPressRight", speechFrame.MouthPress, d);
            BlendKey(outBlendedArkit52, "mouthLowerDownLeft", speechFrame.MouthLowerDown, d);
            BlendKey(outBlendedArkit52, "mouthLowerDownRight", speechFrame.MouthLowerDown, d);
            BlendKey(outBlendedArkit52, "mouthUpperUpLeft", speechFrame.MouthUpperUp, d);
            BlendKey(outBlendedArkit52, "mouthUpperUpRight", speechFrame.MouthUpperUp, d);
            BlendKey(outBlendedArkit52, "tongueOut", speechFrame.TongueOut, d);

            // Upper-face speech prosody accents: max-blend cleanly (never overrides webcam eye blinks/gaze)
            if (speechFrame.BrowInnerUp > 0.005f) MaxKey(outBlendedArkit52, "browInnerUp", speechFrame.BrowInnerUp * d);
            if (speechFrame.BrowOuterUp > 0.005f)
            {
                MaxKey(outBlendedArkit52, "browOuterUpLeft", speechFrame.BrowOuterUp * d);
                MaxKey(outBlendedArkit52, "browOuterUpRight", speechFrame.BrowOuterUp * d);
            }
            if (speechFrame.CheekSquint > 0.005f)
            {
                MaxKey(outBlendedArkit52, "cheekSquintLeft", speechFrame.CheekSquint * d);
                MaxKey(outBlendedArkit52, "cheekSquintRight", speechFrame.CheekSquint * d);
            }
        }

        private static void BlendKey(Dictionary<string, float> dict, string key, float speechVal, float dominance)
        {
            float camVal = dict.TryGetValue(key, out float existing) ? existing : 0f;
            dict[key] = Mathf.Clamp01(Mathf.Lerp(camVal, speechVal, dominance));
        }

        private static void MaxKey(Dictionary<string, float> dict, string key, float speechVal)
        {
            float existing = dict.TryGetValue(key, out float cur) ? cur : 0f;
            dict[key] = Mathf.Clamp01(Mathf.Max(existing, speechVal));
        }
    }
}
