using System;
using System.Threading;
using UnityEngine;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Strictly zero-allocation, lock-free Unity <see cref="OnAudioFilterRead"/> tap attached
    /// to each segregated AudioSource host (Voice, Singing, Music, Ambience/Foley).
    ///
    /// Owns its own single-producer / single-consumer (SPSC) ring buffer so multiple simultaneous
    /// Ambient_* and Foley_* AudioSources can be additive-mixed frame-for-frame on the consumer side
    /// without multi-producer races or sample interleaving artifacts.
    ///
    /// On <c>MiyukiVoiceEmitter</c>, this component MUST be added AFTER <see cref="MiyukiBinauralAsmrFilter"/>
    /// so binaural spatial ASMR processing executes upstream of the broadcast stem tap.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MiyukiAudioStemTap : MonoBehaviour
    {
        public const int TapRingCapacity = 32768; // Power-of-2 stereo samples (~341 ms at 48 kHz)
        private const int TapRingMask = TapRingCapacity - 1;

        private AudioStemKind _stemKind = AudioStemKind.Voice;
        private IAudioStemRouter _router;
        private readonly float[] _ringBuffer = new float[TapRingCapacity];
        private uint _writePos;
        private uint _readPos;
        private volatile float _effectiveGain = 1.0f;
        private volatile bool _muteUnityPassthrough;
        private volatile float _lastPeak01;
        private volatile int _lastChannels = 2;
        private long _callbacksProcessed;
        private long _samplesCaptured;

        public AudioStemKind StemKind => _stemKind;
        public float EffectiveGain => _effectiveGain;
        public bool MuteUnityPassthrough => _muteUnityPassthrough;
        public float LastPeak01 => _lastPeak01;
        public int LastChannels => _lastChannels;
        public long CallbacksProcessed => Interlocked.Read(ref _callbacksProcessed);
        public long SamplesCaptured => Interlocked.Read(ref _samplesCaptured);

        public void Configure(AudioStemKind stemKind, IAudioStemRouter router)
        {
            _stemKind = stemKind;
            _router = router;
            _effectiveGain = router != null ? router.GetEffectiveGain(stemKind) : 1.0f;
        }

        public void SetCachedEffectiveGain(float gain)
        {
            if (float.IsNaN(gain) || float.IsInfinity(gain)) gain = 1.0f;
            else if (gain < 0f) gain = 0f;
            else if (gain > 2.0f) gain = 2.0f;
            _effectiveGain = gain;
        }

        /// <summary>
        /// When true (stem routed to an external virtual cable), zeros Unity's master passthrough
        /// buffer AFTER capturing into the stem ring buffer to prevent OBS desktop double-echo.
        /// </summary>
        public void SetMuteUnityPassthrough(bool mutePassthrough)
        {
            _muteUnityPassthrough = mutePassthrough;
        }

        public void FlushRing()
        {
            Volatile.Write(ref _readPos, Volatile.Read(ref _writePos));
        }

        /// <summary>
        /// Consumer-thread SPSC dequeue returning stereo interleaved float samples (converting mono or
        /// surround inputs to stereo cleanly).
        /// </summary>
        public int DequeueStereoSamples(float[] destination, int maxStereoSamples)
        {
            if (destination == null || maxStereoSamples <= 1) return 0;
            int evenMax = maxStereoSamples & ~1;
            int srcChannels = _lastChannels;
            if (srcChannels <= 0) srcChannels = 2;

            uint w = Volatile.Read(ref _writePos);
            uint r = Volatile.Read(ref _readPos);
            uint avail = unchecked(w - r);
            if (avail == 0u) return 0;
            if (avail > (uint)TapRingCapacity)
            {
                avail = (uint)TapRingCapacity;
                avail -= avail % (uint)srcChannels;
                r = unchecked(w - avail);
            }

            if (srcChannels == 2)
            {
                int toRead = (int)Math.Min(avail, (uint)evenMax) & ~1;
                for (int i = 0; i < toRead; i++)
                {
                    destination[i] = _ringBuffer[(int)((r + (uint)i) & (uint)TapRingMask)];
                }
                Volatile.Write(ref _readPos, unchecked(r + (uint)toRead));
                return toRead;
            }

            int srcFramesAvail = (int)(avail / (uint)srcChannels);
            int dstFramesMax = evenMax / 2;
            int frames = Math.Min(srcFramesAvail, dstFramesMax);
            if (frames <= 0) return 0;

            for (int f = 0; f < frames; f++)
            {
                uint baseIdx = unchecked(r + (uint)(f * srcChannels));
                float left = _ringBuffer[(int)(baseIdx & (uint)TapRingMask)];
                float right = srcChannels > 1 ? _ringBuffer[(int)((baseIdx + 1u) & (uint)TapRingMask)] : left;
                destination[f * 2] = left;
                destination[f * 2 + 1] = right;
            }
            Volatile.Write(ref _readPos, unchecked(r + (uint)(frames * srcChannels)));
            return frames * 2;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (data == null || data.Length == 0) return;
            int ch = channels > 0 ? channels : 2;
            _lastChannels = ch;
            float gain = _effectiveGain;
            bool muteMaster = _muteUnityPassthrough;
            float peak = 0f;

            uint w = Volatile.Read(ref _writePos);
            uint r = Volatile.Read(ref _readPos);
            uint free = unchecked((uint)TapRingCapacity - unchecked(w - r));
            if (free > (uint)TapRingCapacity) free = 0u;
            int toWrite = data.Length < (int)free ? data.Length : (int)free;
            toWrite = (toWrite / ch) * ch;

            for (int i = 0; i < data.Length; i++)
            {
                float s = data[i] * gain;
                if (float.IsNaN(s) || float.IsInfinity(s)) s = 0f;
                else if (s > 1f) s = 1f;
                else if (s < -1f) s = -1f;

                if (i < toWrite)
                {
                    _ringBuffer[(int)((w + (uint)i) & (uint)TapRingMask)] = s;
                }

                data[i] = muteMaster ? 0f : s;
                float a = s < 0f ? -s : s;
                if (a > peak) peak = a;
            }

            Volatile.Write(ref _writePos, unchecked(w + (uint)toWrite));
            _lastPeak01 = peak;
            Interlocked.Add(ref _samplesCaptured, data.Length);
            Interlocked.Increment(ref _callbacksProcessed);
        }
    }
}
