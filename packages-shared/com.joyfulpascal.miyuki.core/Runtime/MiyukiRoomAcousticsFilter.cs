using System;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Wave 3.1 Whisper-to-Room Acoustics & Feature #16 (C5) Digital Twin Reality Lock pure-managed DSP filter.
    /// Zero-allocation OnAudioFilterRead with 4 prime-spaced early reflections + 2 damped Schroeder combs
    /// + 1 allpass diffuser. Exposes deterministic ProcessBuffer(...) for EditMode tests without FMOD hardware.
    /// Automatically enforces Option 1 ASMR intimate ceilings so MiyukiBinauralAsmrFilter ITD cues stay clean.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiyukiRoomAcousticsFilter : MonoBehaviour
    {
        public const int DefaultSampleRate = 44100;

        // Pre-allocated power-of-2 / fixed delay line sizes supporting up to 48 kHz cleanly with zero GC.
        private const int EarlyBufSize = 4096; // ~85 ms at 48 kHz
        private const int EarlyBufMask = EarlyBufSize - 1;
        private const int Comb1MaxSamples = 2048; // ~42 ms at 48 kHz
        private const int Comb2MaxSamples = 2560; // ~53 ms at 48 kHz
        private const int AllpassMaxSamples = 512; // ~10.6 ms at 48 kHz

        private readonly float[] _earlyL = new float[EarlyBufSize];
        private readonly float[] _earlyR = new float[EarlyBufSize];
        private int _earlyWrite;

        private readonly float[] _comb1L = new float[Comb1MaxSamples];
        private readonly float[] _comb1R = new float[Comb1MaxSamples];
        private int _comb1Idx;
        private float _comb1LpL;
        private float _comb1LpR;

        private readonly float[] _comb2L = new float[Comb2MaxSamples];
        private readonly float[] _comb2R = new float[Comb2MaxSamples];
        private int _comb2Idx;
        private float _comb2LpL;
        private float _comb2LpR;

        private readonly float[] _apL = new float[AllpassMaxSamples];
        private readonly float[] _apR = new float[AllpassMaxSamples];
        private int _apIdx;

        private volatile bool _filterEnabled;
        private volatile bool _asmrIntimateCeiling;
        private volatile float _rt60Sec = 0.26f;
        private volatile float _earlyGain01 = 0.16f;
        private volatile float _preDelayMs = 6.0f;
        private volatile float _hfDamping01 = 0.65f;
        private volatile float _wetMix01 = 0f;
        private volatile int _runtimeSampleRate = DefaultSampleRate;
        private volatile bool _pendingReset;

        public bool FilterEnabled
        {
            get => _filterEnabled;
            set => _filterEnabled = value;
        }

        public bool AsmrIntimateCeiling
        {
            get => _asmrIntimateCeiling;
            set => _asmrIntimateCeiling = value;
        }

        public float EffectiveWetMix01 => _filterEnabled
            ? (_asmrIntimateCeiling ? Math.Min(_wetMix01, RealityLockSolver.AsmrMaxWetMix01) : _wetMix01)
            : 0f;

        public float EffectiveRt60Sec => _asmrIntimateCeiling
            ? Math.Min(_rt60Sec, RealityLockSolver.AsmrMaxRt60Sec)
            : _rt60Sec;

        public float EffectivePreDelayMs => _asmrIntimateCeiling
            ? Math.Min(_preDelayMs, RealityLockSolver.AsmrMaxPreDelayMs)
            : _preDelayMs;

        public void ApplyProfile(in RoomAcousticProfile profile, bool isAsmrActive)
        {
            RoomAcousticProfile safe = RealityLockSolver.ApplyAsmrSafetyClamp(in profile, isAsmrActive);
            _asmrIntimateCeiling = isAsmrActive || safe.IsAsmrClamped;
            _rt60Sec = RealityLockSolver.SafeClamp(safe.Rt60Sec, 0.14f, 1.65f, 0.26f);
            _earlyGain01 = RealityLockSolver.SafeClamp(safe.EarlyReflectionGain01, 0f, 0.45f, 0.16f);
            _preDelayMs = RealityLockSolver.SafeClamp(safe.PreDelayMs, 4f, 32f, 6f);
            _hfDamping01 = RealityLockSolver.SafeClamp(safe.HighFreqDamping01, 0.15f, 0.90f, 0.65f);
            _wetMix01 = RealityLockSolver.SafeClamp(safe.WetMix01, 0f, RealityLockSolver.MaxNormalWetMix01, 0f);
            _filterEnabled = safe.IsActive;
        }

        public void DisableAndClear()
        {
            _filterEnabled = false;
            _wetMix01 = 0f;
            ResetDspState();
        }

        public void ResetDspState()
        {
            _pendingReset = true;
        }

        private void ResetDspStateInternal()
        {
            Array.Clear(_earlyL, 0, _earlyL.Length);
            Array.Clear(_earlyR, 0, _earlyR.Length);
            Array.Clear(_comb1L, 0, _comb1L.Length);
            Array.Clear(_comb1R, 0, _comb1R.Length);
            Array.Clear(_comb2L, 0, _comb2L.Length);
            Array.Clear(_comb2R, 0, _comb2R.Length);
            Array.Clear(_apL, 0, _apL.Length);
            Array.Clear(_apR, 0, _apR.Length);
            _earlyWrite = 0;
            _comb1Idx = 0;
            _comb2Idx = 0;
            _apIdx = 0;
            _comb1LpL = 0f;
            _comb1LpR = 0f;
            _comb2LpL = 0f;
            _comb2LpR = 0f;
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
            _runtimeSampleRate = sr > 0 ? sr : DefaultSampleRate;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (!_filterEnabled || data == null || data.Length == 0 || channels <= 0) return;
            int sr = _runtimeSampleRate > 0 ? _runtimeSampleRate : DefaultSampleRate;
            ProcessBuffer(data, channels, sr);
        }

        /// <summary>
        /// Zero-allocation deterministic room acoustics processor usable in EditMode tests and Unity audio thread.
        /// </summary>
        public void ProcessBuffer(float[] data, int channels, int sampleRate = DefaultSampleRate)
        {
            if (_pendingReset)
            {
                _pendingReset = false;
                ResetDspStateInternal();
            }
            if (!_filterEnabled || data == null || data.Length == 0 || channels <= 0) return;

            float wet = EffectiveWetMix01;
            if (wet <= 0.0005f) return;

            int sr = sampleRate > 0 ? sampleRate : DefaultSampleRate;
            _runtimeSampleRate = sr;
            int frames = data.Length / channels;
            if (frames <= 0) return;

            float rt60 = EffectiveRt60Sec;
            float preMs = EffectivePreDelayMs;
            float earlyGain = _asmrIntimateCeiling
                ? Math.Min(_earlyGain01, RealityLockSolver.AsmrMaxEarlyReflGain01)
                : _earlyGain01;
            float damp = _asmrIntimateCeiling ? Math.Max(_hfDamping01, 0.75f) : _hfDamping01;

            int tap1L = Math.Clamp((int)(sr * (preMs * 0.001f)), 8, EarlyBufSize - 64);
            int tap2L = Math.Clamp((int)(sr * ((preMs + 4.4f) * 0.001f)), tap1L + 4, EarlyBufSize - 48);
            int tap3L = Math.Clamp((int)(sr * ((preMs + 9.8f) * 0.001f)), tap2L + 4, EarlyBufSize - 32);
            int tap4L = Math.Clamp((int)(sr * ((preMs + 15.6f) * 0.001f)), tap3L + 4, EarlyBufSize - 16);

            // Stereo early tap offsets (+1.1 ms / +1.7 ms) for natural spatial width
            int tap1R = Math.Clamp(tap1L + (int)(sr * 0.0011f), 8, EarlyBufSize - 16);
            int tap2R = Math.Clamp(tap2L + (int)(sr * 0.0017f), 8, EarlyBufSize - 16);
            int tap3R = Math.Clamp(tap3L - (int)(sr * 0.0009f), 8, EarlyBufSize - 16);
            int tap4R = Math.Clamp(tap4L + (int)(sr * 0.0013f), 8, EarlyBufSize - 16);

            int comb1Len = Math.Clamp((int)(sr * 0.0297f), 64, Comb1MaxSamples);
            int comb2Len = Math.Clamp((int)(sr * 0.0371f), 64, Comb2MaxSamples);
            int apLen = Math.Clamp((int)(sr * 0.0051f), 32, AllpassMaxSamples);

            float fb1 = Math.Clamp(MathF.Pow(10f, -3f * (comb1Len / (float)sr) / Math.Max(0.14f, rt60)), 0.05f, 0.78f);
            float fb2 = Math.Clamp(MathF.Pow(10f, -3f * (comb2Len / (float)sr) / Math.Max(0.14f, rt60)), 0.05f, 0.78f);
            float apGain = 0.48f;
            float dry = 1f - wet * 0.25f; // gentle energy compensation without ducking intelligibility
            bool asmr = _asmrIntimateCeiling;
            float tailScale = asmr ? 0.18f : 0.65f;

            for (int f = 0; f < frames; f++)
            {
                int baseIdx = f * channels;
                float rawL = data[baseIdx];
                float rawR = channels >= 2 ? data[baseIdx + 1] : rawL;
                float inL = float.IsFinite(rawL) ? Math.Clamp(rawL, -2f, 2f) : 0f;
                float inR = float.IsFinite(rawR) ? Math.Clamp(rawR, -2f, 2f) : 0f;

                _earlyL[_earlyWrite] = inL;
                _earlyR[_earlyWrite] = inR;

                float erL = (
                    _earlyL[(_earlyWrite - tap1L) & EarlyBufMask] * 0.42f +
                    _earlyL[(_earlyWrite - tap2L) & EarlyBufMask] * 0.28f +
                    _earlyL[(_earlyWrite - tap3L) & EarlyBufMask] * 0.18f +
                    _earlyL[(_earlyWrite - tap4L) & EarlyBufMask] * 0.12f) * earlyGain;

                float erR = (
                    _earlyR[(_earlyWrite - tap1R) & EarlyBufMask] * 0.42f +
                    _earlyR[(_earlyWrite - tap2R) & EarlyBufMask] * 0.28f +
                    _earlyR[(_earlyWrite - tap3R) & EarlyBufMask] * 0.18f +
                    _earlyR[(_earlyWrite - tap4R) & EarlyBufMask] * 0.12f) * earlyGain;

                _earlyWrite = (_earlyWrite + 1) & EarlyBufMask;

                // Comb 1 (with 1-pole HF damping LP and denormal flush-to-zero in feedback path)
                float c1OutL = _comb1L[_comb1Idx];
                float c1OutR = _comb1R[_comb1Idx];
                _comb1LpL = FlushDenormal(c1OutL * (1f - damp) + _comb1LpL * damp);
                _comb1LpR = FlushDenormal(c1OutR * (1f - damp) + _comb1LpR * damp);
                _comb1L[_comb1Idx] = FlushDenormal(inL + _comb1LpL * fb1);
                _comb1R[_comb1Idx] = FlushDenormal(inR + _comb1LpR * fb1);
                _comb1Idx++;
                if (_comb1Idx >= comb1Len) _comb1Idx = 0;

                // Comb 2
                float c2OutL = _comb2L[_comb2Idx];
                float c2OutR = _comb2R[_comb2Idx];
                _comb2LpL = FlushDenormal(c2OutL * (1f - damp) + _comb2LpL * damp);
                _comb2LpR = FlushDenormal(c2OutR * (1f - damp) + _comb2LpR * damp);
                _comb2L[_comb2Idx] = FlushDenormal(inL + _comb2LpL * fb2);
                _comb2R[_comb2Idx] = FlushDenormal(inR + _comb2LpR * fb2);
                _comb2Idx++;
                if (_comb2Idx >= comb2Len) _comb2Idx = 0;

                // Cross-fed unity-gain Schroeder allpass diffuser (H(z) = (z^-N - g)/(1 - g*z^-N))
                float lateInL = 0.5f * (c1OutL + c2OutR);
                float lateInR = 0.5f * (c1OutR + c2OutL);

                float apBufL = _apL[_apIdx];
                float apBufR = _apR[_apIdx];
                float apStateL = FlushDenormal(lateInL + apBufL * apGain);
                float apStateR = FlushDenormal(lateInR + apBufR * apGain);
                float apOutL = apBufL - apGain * apStateL;
                float apOutR = apBufR - apGain * apStateR;
                _apL[_apIdx] = apStateL;
                _apR[_apIdx] = apStateR;
                _apIdx++;
                if (_apIdx >= apLen) _apIdx = 0;

                float wetL = erL + apOutL * tailScale;
                float wetR = erR + apOutR * tailScale;

                float candL = inL * dry + wetL * wet;
                float candR = inR * dry + wetR * wet;
                float outL = float.IsFinite(candL) ? Math.Clamp(candL, -0.99f, 0.99f) : 0f;
                float outR = float.IsFinite(candR) ? Math.Clamp(candR, -0.99f, 0.99f) : 0f;

                data[baseIdx] = outL;
                if (channels >= 2)
                {
                    data[baseIdx + 1] = outR;
                }
            }
        }

        private static float FlushDenormal(float v)
        {
            if (!float.IsFinite(v) || MathF.Abs(v) < 1e-18f) return 0f;
            return v;
        }
    }
}
