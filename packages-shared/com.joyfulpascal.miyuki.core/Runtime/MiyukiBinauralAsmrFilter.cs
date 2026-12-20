using System;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Custom 44.1 kHz close-mic Binaural ASMR DSP filter attached to MiyukiVoiceEmitter
    /// when Spatial ASMR mode is active. Implements zero-allocation OnAudioFilterRead processing:
    ///   - Fractional-sample Interaural Time Delay (0.15-0.45 ms ITD)
    ///   - Contralateral head-shadow 1-pole low-pass (~2.8 kHz)
    ///   - Close-mic 120 Hz proximity bass-warmth shelf
    ///   - Slow breathing-coupled binaural panning (+/- 0.28)
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiyukiBinauralAsmrFilter : MonoBehaviour
    {
        public const int TargetSampleRate = 44100;
        public const float MinItdMs = 0.15f;
        public const float MaxItdMs = 0.45f;
        public const float HeadShadowCutoffHz = 2800f;
        public const float ProximityShelfFreqHz = 120f;
        public const float ProximityWarmthGain = 0.58f;
        public const float MaxBreathPan = 0.28f;
        public const float DefaultBreathRateHz = 0.22f;

        private const int DelayBufferSize = 256; // Power of 2; holds ~5.8 ms at 44.1 kHz
        private const int DelayBufferMask = DelayBufferSize - 1;

        private readonly float[] _delayLineL = new float[DelayBufferSize];
        private readonly float[] _delayLineR = new float[DelayBufferSize];
        private int _writeIndex;

        private float _shadowLpL;
        private float _shadowLpR;
        private float _proxLpL;
        private float _proxLpR;
        private float _smoothedDelayL;
        private float _smoothedDelayR;
        private double _breathPhaseRad;

        private volatile bool _filterEnabled;
        private volatile bool _useManualPan;
        private volatile float _manualPan;
        private volatile float _breathRateHz = DefaultBreathRateHz;
        private volatile int _runtimeSampleRate = TargetSampleRate;

        private volatile float _lastPan;
        private volatile float _lastItdMs;

        public bool FilterEnabled
        {
            get => _filterEnabled;
            set => _filterEnabled = value;
        }

        public float BreathRateHz
        {
            get => _breathRateHz;
            set => _breathRateHz = Mathf.Clamp(value, 0.05f, 1.5f);
        }

        public int EffectiveSampleRate => _runtimeSampleRate;
        public float CurrentPan => _lastPan;
        public float CurrentItdMs => _lastItdMs;

        public void SetManualPanForTest(float? pan)
        {
            if (pan.HasValue)
            {
                _manualPan = Mathf.Clamp(pan.Value, -MaxBreathPan, MaxBreathPan);
                _useManualPan = true;
            }
            else
            {
                _useManualPan = false;
            }
        }

        private volatile bool _pendingReset;

        public void ResetDspState()
        {
            _pendingReset = true;
            _lastPan = 0f;
            _lastItdMs = 0f;
        }

        private void ResetDspStateInternal()
        {
            Array.Clear(_delayLineL, 0, _delayLineL.Length);
            Array.Clear(_delayLineR, 0, _delayLineR.Length);
            _writeIndex = 0;
            _shadowLpL = 0f;
            _shadowLpR = 0f;
            _proxLpL = 0f;
            _proxLpR = 0f;
            _smoothedDelayL = 0f;
            _smoothedDelayR = 0f;
            _breathPhaseRad = 0.0;
            _lastPan = 0f;
            _lastItdMs = 0f;
        }

        private void Awake()
        {
            RefreshSampleRate();
        }

        private void OnEnable()
        {
            RefreshSampleRate();
        }

        private void RefreshSampleRate()
        {
            int sr = AudioSettings.outputSampleRate;
            _runtimeSampleRate = sr > 0 ? sr : TargetSampleRate;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (!_filterEnabled || data == null || data.Length == 0 || channels <= 0)
            {
                return;
            }

            int sr = _runtimeSampleRate > 0 ? _runtimeSampleRate : TargetSampleRate;
            ProcessBuffer(data, channels, sr);
        }

        /// <summary>
        /// Computes the target ITD in milliseconds for a binaural pan value in [-0.28, +0.28].
        /// Active off-center panning spans [0.15 ms, 0.45 ms] with a smooth click-free ramp around 0.
        /// </summary>
        public static float ComputeTargetItdMs(float pan)
        {
            float absPan = Mathf.Abs(pan);
            if (absPan <= 1e-5f) return 0f;

            float panNorm = Mathf.Clamp01(absPan / MaxBreathPan);
            float baseItd = Mathf.Lerp(MinItdMs, MaxItdMs, panNorm);
            float zeroCross = Smoothstep(0f, 0.04f, absPan);
            return baseItd * zeroCross;
        }

        /// <summary>
        /// Zero-allocation DSP entry point usable both by Unity's audio thread and deterministic EditMode tests.
        /// </summary>
        public void ProcessBuffer(float[] data, int channels, int sampleRate = TargetSampleRate)
        {
            if (_pendingReset)
            {
                _pendingReset = false;
                ResetDspStateInternal();
            }
            if (!_filterEnabled || data == null || data.Length == 0 || channels <= 0)
            {
                return;
            }

            int sr = sampleRate > 0 ? sampleRate : TargetSampleRate;
            _runtimeSampleRate = sr;
            int frames = data.Length / channels;
            if (frames <= 0) return;

            float shadowCoeff = Mathf.Exp(-2f * Mathf.PI * HeadShadowCutoffHz / sr);
            float proxAlpha = 1f - Mathf.Exp(-2f * Mathf.PI * ProximityShelfFreqHz / sr);
            double phaseStep = (2.0 * Math.PI * _breathRateHz) / sr;
            float delaySmoothAlpha = 1f - Mathf.Exp(-1f / (0.012f * sr));

            for (int f = 0; f < frames; f++)
            {
                float pan;
                if (_useManualPan)
                {
                    pan = _manualPan;
                }
                else
                {
                    pan = (float)(Math.Sin(_breathPhaseRad) * MaxBreathPan);
                    _breathPhaseRad += phaseStep;
                    if (_breathPhaseRad >= Math.PI * 2.0)
                    {
                        _breathPhaseRad -= Math.PI * 2.0;
                    }
                }

                float absPan = Mathf.Abs(pan);
                float panNorm = Mathf.Clamp01(absPan / MaxBreathPan);
                float itdMs = ComputeTargetItdMs(pan);
                float itdSamples = itdMs * 0.001f * sr;

                int baseIdx = f * channels;
                float inL = data[baseIdx];
                float inR = channels >= 2 ? data[baseIdx + 1] : inL;

                // 1. Close-mic 120 Hz proximity bass-warmth shelf (first-order low-shelf)
                _proxLpL += proxAlpha * (inL - _proxLpL);
                _proxLpR += proxAlpha * (inR - _proxLpR);
                float warmL = inL + ProximityWarmthGain * _proxLpL;
                float warmR = inR + ProximityWarmthGain * _proxLpR;

                // 2. Write to pre-allocated circular delay buffers
                _delayLineL[_writeIndex] = warmL;
                _delayLineR[_writeIndex] = warmR;

                // 3. Fractional-sample ITD on contralateral ear (pan > 0 => right ear closer => delay left ear)
                float targetDelayL = pan >= 0f ? itdSamples : 0f;
                float targetDelayR = pan < 0f ? itdSamples : 0f;
                _smoothedDelayL += delaySmoothAlpha * (targetDelayL - _smoothedDelayL);
                _smoothedDelayR += delaySmoothAlpha * (targetDelayR - _smoothedDelayR);

                float delayedL = ReadFractional(_delayLineL, _writeIndex, _smoothedDelayL);
                float delayedR = ReadFractional(_delayLineR, _writeIndex, _smoothedDelayR);
                _writeIndex = (_writeIndex + 1) & DelayBufferMask;

                // 4. Contralateral head-shadow 1-pole low-pass (~2.8 kHz)
                _shadowLpL = (1f - shadowCoeff) * delayedL + shadowCoeff * _shadowLpL;
                _shadowLpR = (1f - shadowCoeff) * delayedR + shadowCoeff * _shadowLpR;

                float cross = Smoothstep(0f, 0.04f, absPan);
                float contraShadowMix = cross * (0.45f + 0.55f * panNorm);
                float shadowMixL = pan >= 0f ? contraShadowMix : 0f;
                float shadowMixR = pan < 0f ? contraShadowMix : 0f;

                float outL = Mathf.Lerp(delayedL, _shadowLpL, shadowMixL);
                float outR = Mathf.Lerp(delayedR, _shadowLpR, shadowMixR);

                // 5. Breathing-coupled binaural panning (+/- 0.28)
                float gainL = 1f - pan * 0.65f;
                float gainR = 1f + pan * 0.65f;
                outL = ClampSample(outL * gainL);
                outR = ClampSample(outR * gainR);

                if (channels == 1)
                {
                    data[baseIdx] = 0.5f * (outL + outR);
                }
                else
                {
                    data[baseIdx] = outL;
                    data[baseIdx + 1] = outR;
                }

                _lastPan = pan;
                _lastItdMs = itdMs;
            }
        }

        private static float ReadFractional(float[] buffer, int writeIdx, float delaySamples)
        {
            float clampedDelay = Mathf.Clamp(delaySamples, 0f, DelayBufferSize - 2);
            int d0 = (int)clampedDelay;
            float frac = clampedDelay - d0;
            int idx0 = (writeIdx - d0) & DelayBufferMask;
            int idx1 = (writeIdx - d0 - 1) & DelayBufferMask;
            float s0 = buffer[idx0];
            float s1 = buffer[idx1];
            return s0 + (s1 - s0) * frac;
        }

        private static float Smoothstep(float edge0, float edge1, float x)
        {
            if (edge1 <= edge0) return x >= edge1 ? 1f : 0f;
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static float ClampSample(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return 0f;
            return Mathf.Clamp(v, -0.98f, 0.98f);
        }
    }

    /// <summary>
    /// Smoothly muffles exterior ambient layers (Rain / SnowWind) with a warm headphone
    /// low-pass filter (~950 Hz) when Spatial ASMR mode is active.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiyukiAmbientMuffleFilter : MonoBehaviour
    {
        public const float MuffledCutoffHz = 950f;
        public const float MuffledGainTrim = 0.76f;

        private volatile bool _muffleEnabled;
        private volatile int _runtimeSampleRate = MiyukiBinauralAsmrFilter.TargetSampleRate;
        private volatile float _muffleBlend;
        private float _lp1L;
        private float _lp1R;
        private float _lp2L;
        private float _lp2R;

        public bool MuffleEnabled
        {
            get => _muffleEnabled;
            set => _muffleEnabled = value;
        }

        public float CurrentMuffleBlend => _muffleBlend;

        public void SetMuffleImmediate(bool enabled)
        {
            _muffleEnabled = enabled;
            _muffleBlend = enabled ? 1f : 0f;
        }

        private void Awake()
        {
            int sr = AudioSettings.outputSampleRate;
            _runtimeSampleRate = sr > 0 ? sr : MiyukiBinauralAsmrFilter.TargetSampleRate;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (data == null || data.Length == 0 || channels <= 0) return;
            if (!_muffleEnabled && _muffleBlend <= 0.001f) return;

            int sr = _runtimeSampleRate > 0 ? _runtimeSampleRate : MiyukiBinauralAsmrFilter.TargetSampleRate;
            ProcessBuffer(data, channels, sr);
        }

        public void ProcessBuffer(float[] data, int channels, int sampleRate = MiyukiBinauralAsmrFilter.TargetSampleRate)
        {
            if (data == null || data.Length == 0 || channels <= 0) return;
            int sr = sampleRate > 0 ? sampleRate : MiyukiBinauralAsmrFilter.TargetSampleRate;
            _runtimeSampleRate = sr;

            int frames = data.Length / channels;
            float alpha = 1f - Mathf.Exp(-2f * Mathf.PI * MuffledCutoffHz / sr);
            float blendStep = 1f / (0.25f * sr);
            float goal = _muffleEnabled ? 1f : 0f;

            for (int f = 0; f < frames; f++)
            {
                if (_muffleBlend < goal) _muffleBlend = Mathf.Min(goal, _muffleBlend + blendStep);
                else if (_muffleBlend > goal) _muffleBlend = Mathf.Max(goal, _muffleBlend - blendStep);

                int baseIdx = f * channels;
                float inL = data[baseIdx];
                float inR = channels >= 2 ? data[baseIdx + 1] : inL;

                _lp1L += alpha * (inL - _lp1L);
                _lp2L += alpha * (_lp1L - _lp2L);
                _lp1R += alpha * (inR - _lp1R);
                _lp2R += alpha * (_lp1R - _lp2R);

                float gain = Mathf.Lerp(1f, MuffledGainTrim, _muffleBlend);
                float outL = Mathf.Lerp(inL, _lp2L * gain, _muffleBlend);
                float outR = Mathf.Lerp(inR, _lp2R * gain, _muffleBlend);

                if (channels == 1)
                {
                    data[baseIdx] = 0.5f * (outL + outR);
                }
                else
                {
                    data[baseIdx] = outL;
                    data[baseIdx + 1] = outR;
                }
            }
        }
    }
}
