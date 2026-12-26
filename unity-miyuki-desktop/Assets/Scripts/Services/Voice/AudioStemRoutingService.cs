using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Isolated 4-stem broadcast audio router (Voice, Singing, Music, Ambience/Foley) featuring
    /// per-tap lock-free SPSC ring buffers, frame-aligned additive mixing across multi-source Ambience/Foley
    /// stems, rolling inspection history for WAV export, per-stem gain/mute/solo matrix, real-time peak meters,
    /// and optional Win32 virtual-cable endpoint routing via <see cref="IAudioStemSink"/>.
    /// </summary>
    public sealed class AudioStemRoutingService : IAudioStemRouter
    {
        public const int StemCount = 4;
        public const int RingBufferStereoFrames = 16384;
        public const int RingBufferSampleCapacity = RingBufferStereoFrames * 2; // 32768 power-of-2 float samples
        private const uint RingIndexMask = (uint)(RingBufferSampleCapacity - 1);
        private const int InspectionCapacity = 65536; // ~0.68 s rolling 48 kHz stereo history
        private const int DrainChunkSamples = 4096;
        private const int MaxDrainIterationsPerTick = 4;

        private sealed class StemSlot
        {
            public readonly AudioStemChannelState State;
            public readonly float[] DirectRingBuffer = new float[RingBufferSampleCapacity];
            public uint DirectWritePos;
            public uint DirectReadPos;
            public volatile int DirectChannels = 2;
            public readonly float[] InspectionBuffer = new float[InspectionCapacity];
            public int InspectionWritePos;
            public int InspectionCount;
            public float LivePeak01;
            public long DirectSamplesWritten;
            public readonly List<MiyukiAudioStemTap> AttachedTaps = new List<MiyukiAudioStemTap>(8);

            public StemSlot(AudioStemKind kind)
            {
                State = new AudioStemChannelState { Kind = kind };
            }
        }

        private readonly StemSlot[] _slots = new StemSlot[StemCount];
        private readonly IAudioStemSink _audioSink;
        private readonly bool _ownsSink;
        private readonly CompanionEventBus _eventBus;
        private readonly Func<bool> _sapiFallbackProbe;
        private readonly object _configGate = new object();
        private readonly float[] _mixScratch = new float[DrainChunkSamples];
        private readonly float[] _tapScratch = new float[DrainChunkSamples];
        private readonly List<Action> _busUnsubs = new List<Action>(2);

        private IReadOnlyList<AudioDeviceDescriptor> _cachedDevices;
        private DesktopVoiceManager _voiceManager;
        private MiyukiSingingService _singingService;
        private MiyukiSoundscapeMixer _soundscapeMixer;
        private int _lastKnownAmbientCount = -1;
        private int _lastKnownFoleyCount = -1;
        private AudioSource _lastVoiceSrc;
        private AudioSource _lastSingingSrc;
        private AudioSource _lastMusicSrc;
        private bool _disposed;

        public AudioStemRoutingService(
            IAudioStemSink audioSink = null,
            CompanionEventBus eventBus = null,
            Func<bool> sapiFallbackProbe = null)
        {
            _audioSink = audioSink;
            _ownsSink = audioSink != null;
            _eventBus = eventBus;
            _sapiFallbackProbe = sapiFallbackProbe;

            for (int i = 0; i < StemCount; i++)
            {
                _slots[i] = new StemSlot((AudioStemKind)i);
            }
            RefreshDevices();

            if (_eventBus != null)
            {
                Action<SingingStateChangedEvent> onSing = _ => { if (!_disposed) SyncHostTaps(); };
                _eventBus.Subscribe(onSing);
                _busUnsubs.Add(() => _eventBus?.Unsubscribe(onSing));
            }
        }

        public bool IsRoutingActive
        {
            get
            {
                lock (_configGate)
                {
                    for (int i = 0; i < StemCount; i++)
                    {
                        if (_slots[i].State.OutputDeviceId >= 0) return true;
                    }
                    return false;
                }
            }
        }

        public bool IsSapiFallbackActive => _sapiFallbackProbe != null && _sapiFallbackProbe();

        public string SinkStatusDetail => _audioSink != null ? _audioSink.StatusDetail : "Unity Internal Mix Only";

        public void AttachToHosts(
            DesktopVoiceManager voiceManager,
            MiyukiSingingService singingService,
            MiyukiSoundscapeMixer soundscapeMixer)
        {
            _voiceManager = voiceManager;
            _singingService = singingService;
            _soundscapeMixer = soundscapeMixer;
            SyncHostTaps();
        }

        /// <summary>
        /// Ensures every active AudioSource host has a properly ordered <see cref="MiyukiAudioStemTap"/>.
        /// On MiyukiVoiceEmitter, guarantees MiyukiBinauralAsmrFilter exists BEFORE adding MiyukiAudioStemTap
        /// so binaural spatial ASMR processing always executes upstream of broadcast capture.
        /// </summary>
        public void SyncHostTaps()
        {
            if (_disposed) return;

            AudioSource voiceSrc = _voiceManager?.VoiceAudioSource;
            _lastVoiceSrc = voiceSrc;
            if (voiceSrc != null)
            {
                AttachTapToSource(voiceSrc, AudioStemKind.Voice);
            }

            AudioSource singSrc = _singingService?.VocalAudioSource;
            _lastSingingSrc = singSrc;
            if (singSrc != null)
            {
                AttachTapToSource(singSrc, AudioStemKind.Singing);
            }

            if (_soundscapeMixer != null)
            {
                AudioSource musicSrc = _soundscapeMixer.MusicAudioSource;
                _lastMusicSrc = musicSrc;
                if (musicSrc != null)
                {
                    AttachTapToSource(musicSrc, AudioStemKind.Music);
                }

                IReadOnlyDictionary<AmbientLayerKind, AudioSource> ambients = _soundscapeMixer.AmbientAudioSources;
                _lastKnownAmbientCount = ambients != null ? ambients.Count : 0;
                if (ambients != null)
                {
                    foreach (var kvp in ambients)
                    {
                        if (kvp.Value != null) AttachTapToSource(kvp.Value, AudioStemKind.Ambience);
                    }
                }

                IReadOnlyList<AudioSource> foleys = _soundscapeMixer.FoleyAudioSources;
                _lastKnownFoleyCount = foleys != null ? foleys.Count : 0;
                if (foleys != null)
                {
                    for (int i = 0; i < foleys.Count; i++)
                    {
                        if (foleys[i] != null) AttachTapToSource(foleys[i], AudioStemKind.Ambience);
                    }
                }
            }

            PropagateStateToTaps();
        }

        public void Tick(float deltaTime)
        {
            if (_disposed) return;

            // Detect lazily spawned Voice/Singing/Ambient/Foley AudioSources immediately on frame 0
            if (HasUnattachedLazyHosts())
            {
                SyncHostTaps();
            }

            float decay = Mathf.Clamp01(deltaTime * 6.5f);
            for (int i = 0; i < StemCount; i++)
            {
                StemSlot slot = _slots[i];
                int targetDevice;
                List<MiyukiAudioStemTap> tapSnapshot;
                lock (_configGate)
                {
                    PruneDestroyedTapsLocked(slot);
                    targetDevice = slot.State.OutputDeviceId;
                    tapSnapshot = slot.AttachedTaps.Count > 0 ? new List<MiyukiAudioStemTap>(slot.AttachedTaps) : null;
                }

                float livePeak = Interlocked.Exchange(ref slot.LivePeak01, 0f);
                long tapSamplesTotal = 0;
                if (tapSnapshot != null)
                {
                    for (int t = 0; t < tapSnapshot.Count; t++)
                    {
                        MiyukiAudioStemTap tap = tapSnapshot[t];
                        if (tap == null) continue;
                        float tp = tap.LastPeak01;
                        if (tp > livePeak) livePeak = tp;
                        tapSamplesTotal += tap.SamplesCaptured;
                    }
                }

                // Always drain per-tap rings + direct ring so buffers never stall even when OutputDeviceId == -1,
                // additive-mixing multi-source stems (e.g. Rain + SnowWind + Foley) cleanly frame-for-frame.
                for (int iter = 0; iter < MaxDrainIterationsPerTick; iter++)
                {
                    int mixedCount = DrainAndAdditiveMixStemChunk(slot, tapSnapshot, _mixScratch, DrainChunkSamples);
                    if (mixedCount <= 0) break;

                    AppendToInspectionHistory(slot, _mixScratch, mixedCount);

                    if (targetDevice >= 0 && _audioSink != null && _audioSink.IsAvailableOnPlatform)
                    {
                        _audioSink.WriteSamples((AudioStemKind)i, _mixScratch, mixedCount);
                    }
                    if (mixedCount < DrainChunkSamples) break;
                }

                lock (_configGate)
                {
                    slot.State.PeakLevel01 = livePeak > slot.State.PeakLevel01
                        ? livePeak
                        : Mathf.Max(0f, slot.State.PeakLevel01 - decay);
                    slot.State.SamplesCaptured = Interlocked.Read(ref slot.DirectSamplesWritten) + tapSamplesTotal;
                    slot.State.IsTapAttached = slot.AttachedTaps.Count > 0;
                }
            }
        }

        public void SetStemGain(AudioStemKind kind, float gain)
        {
            int idx = (int)kind;
            if (idx < 0 || idx >= StemCount) return;
            float clamped = float.IsFinite(gain) ? Math.Clamp(gain, 0f, 2.0f) : 1.0f;
            lock (_configGate) { _slots[idx].State.Gain = clamped; }
            PropagateStateToTaps();
            PublishChanged(kind, $"{kind} gain set to {clamped:0.00}x");
        }

        public void SetStemMuted(AudioStemKind kind, bool muted)
        {
            int idx = (int)kind;
            if (idx < 0 || idx >= StemCount) return;
            lock (_configGate) { _slots[idx].State.Muted = muted; }
            PropagateStateToTaps();
            PublishChanged(kind, muted ? $"{kind} muted" : $"{kind} unmuted");
        }

        public void SetStemSolo(AudioStemKind kind, bool solo)
        {
            int idx = (int)kind;
            if (idx < 0 || idx >= StemCount) return;
            lock (_configGate) { _slots[idx].State.Solo = solo; }
            PropagateStateToTaps();
            PublishChanged(kind, solo ? $"{kind} soloed" : $"{kind} solo off");
        }

        public bool SetStemOutputDevice(AudioStemKind kind, int deviceId)
        {
            int idx = (int)kind;
            if (idx < 0 || idx >= StemCount || _disposed) return false;

            StemSlot slot = _slots[idx];
            if (deviceId < 0)
            {
                _audioSink?.CloseStem(kind);
                lock (_configGate)
                {
                    slot.State.OutputDeviceId = -1;
                    slot.State.OutputDeviceName = "Default Mix (Unity)";
                }
                PropagateStateToTaps();
                PublishChanged(kind, $"{kind}: Default Mix (Unity)");
                return true;
            }

            if (_audioSink == null || !_audioSink.IsAvailableOnPlatform) return false;

            // Flush any stale audio before opening external virtual-cable device
            FlushSlotRings(slot);

            int sampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            bool opened = _audioSink.OpenStem(kind, deviceId, sampleRate, channels: 2);
            if (!opened) return false;

            string devName = ResolveDeviceName(deviceId);
            lock (_configGate)
            {
                slot.State.OutputDeviceId = deviceId;
                slot.State.OutputDeviceName = devName;
            }
            PropagateStateToTaps();
            PublishChanged(kind, $"{kind} -> {devName}");
            return true;
        }

        public float GetEffectiveGain(AudioStemKind kind)
        {
            int idx = (int)kind;
            if (idx < 0 || idx >= StemCount) return 1.0f;
            lock (_configGate)
            {
                bool anySolo = false;
                for (int i = 0; i < StemCount; i++)
                {
                    if (_slots[i].State.Solo) { anySolo = true; break; }
                }
                AudioStemChannelState st = _slots[idx].State;
                if (st.Muted) return 0f;
                if (anySolo && !st.Solo) return 0f;
                return st.Gain;
            }
        }

        public AudioStemChannelState GetChannelState(AudioStemKind kind)
        {
            int idx = (int)kind;
            if (idx < 0 || idx >= StemCount) return new AudioStemChannelState { Kind = kind };
            lock (_configGate)
            {
                AudioStemChannelState s = _slots[idx].State;
                return new AudioStemChannelState
                {
                    Kind = s.Kind,
                    Gain = s.Gain,
                    Muted = s.Muted,
                    Solo = s.Solo,
                    PeakLevel01 = s.PeakLevel01,
                    OutputDeviceId = s.OutputDeviceId,
                    OutputDeviceName = s.OutputDeviceName,
                    IsTapAttached = s.IsTapAttached,
                    SamplesCaptured = s.SamplesCaptured
                };
            }
        }

        public IReadOnlyList<AudioDeviceDescriptor> GetAvailableOutputDevices()
        {
            lock (_configGate)
            {
                return _cachedDevices ?? Array.Empty<AudioDeviceDescriptor>();
            }
        }

        public IReadOnlyList<AudioDeviceDescriptor> RefreshDevices()
        {
            IReadOnlyList<AudioDeviceDescriptor> list = _audioSink != null
                ? _audioSink.EnumerateOutputDevices()
                : new[] { new AudioDeviceDescriptor(-1, "Default Mix (Unity)", false) };
            lock (_configGate)
            {
                _cachedDevices = list;
                return _cachedDevices;
            }
        }

        /// <summary>
        /// Zero-allocation, lock-free single-producer injection entry for direct test/external stem samples.
        /// Multi-source Unity hosts use each <see cref="MiyukiAudioStemTap"/>'s own SPSC ring instead.
        /// </summary>
        public void SubmitStemSamplesFromAudioThread(
            AudioStemKind kind,
            float[] interleavedSamples,
            int length,
            int channels,
            float peak01)
        {
            int idx = (int)kind;
            if (idx < 0 || idx >= StemCount || interleavedSamples == null || length <= 0) return;

            StemSlot slot = _slots[idx];
            float clampedPeak = peak01 < 0f ? 0f : (peak01 > 1f ? 1f : peak01);
            float prev = Volatile.Read(ref slot.LivePeak01);
            if (clampedPeak > prev)
            {
                Volatile.Write(ref slot.LivePeak01, clampedPeak);
            }

            int ch = channels > 0 ? channels : 2;
            slot.DirectChannels = ch;

            uint w = Volatile.Read(ref slot.DirectWritePos);
            uint r = Volatile.Read(ref slot.DirectReadPos);
            uint free = unchecked((uint)RingBufferSampleCapacity - unchecked(w - r));
            if (free > (uint)RingBufferSampleCapacity) free = 0u;
            int safeLength = length < interleavedSamples.Length ? length : interleavedSamples.Length;
            int toWrite = safeLength < (int)free ? safeLength : (int)free;
            toWrite = (toWrite / ch) * ch;
            float[] ring = slot.DirectRingBuffer;

            for (int i = 0; i < toWrite; i++)
            {
                float s = interleavedSamples[i];
                ring[(int)((w + (uint)i) & RingIndexMask)] = float.IsNaN(s) || float.IsInfinity(s) ? 0f : s;
            }

            Volatile.Write(ref slot.DirectWritePos, unchecked(w + (uint)toWrite));
            Interlocked.Add(ref slot.DirectSamplesWritten, length);
        }

        /// <summary>
        /// Exports the most recently captured rolling stereo PCM window for a stem as a valid 16-bit WAV
        /// without competing with <see cref="Tick"/> for SPSC ring reads.
        /// </summary>
        public byte[] ExportBufferedStemWav(AudioStemKind kind, int sampleRate = 48000, int channels = 2)
        {
            int idx = (int)kind;
            if (idx < 0 || idx >= StemCount) return Array.Empty<byte>();
            int safeRate = Math.Clamp(sampleRate, 16000, 96000);
            int safeCh = Math.Clamp(channels, 1, 2);

            StemSlot slot = _slots[idx];
            // Flush any freshly submitted samples into inspection history first
            List<MiyukiAudioStemTap> tapSnapshot;
            lock (_configGate)
            {
                PruneDestroyedTapsLocked(slot);
                tapSnapshot = slot.AttachedTaps.Count > 0 ? new List<MiyukiAudioStemTap>(slot.AttachedTaps) : null;
            }
            int drained = DrainAndAdditiveMixStemChunk(slot, tapSnapshot, _mixScratch, DrainChunkSamples);
            if (drained > 0) AppendToInspectionHistory(slot, _mixScratch, drained);

            float[] snapshot;
            int count;
            lock (_configGate)
            {
                count = slot.InspectionCount;
                snapshot = new float[count];
                int start = (slot.InspectionWritePos - count + InspectionCapacity) % InspectionCapacity;
                for (int i = 0; i < count; i++)
                {
                    snapshot[i] = slot.InspectionBuffer[(start + i) % InspectionCapacity];
                }
            }

            int dataBytes = count * 2;
            var wav = new byte[44 + dataBytes];
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("RIFF"), 0, wav, 0, 4);
            WriteInt32LE(wav, 4, 36 + dataBytes);
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("WAVEfmt "), 0, wav, 8, 8);
            WriteInt32LE(wav, 16, 16);
            WriteInt16LE(wav, 20, 1);
            WriteInt16LE(wav, 22, (short)safeCh);
            WriteInt32LE(wav, 24, safeRate);
            WriteInt32LE(wav, 28, safeRate * safeCh * 2);
            WriteInt16LE(wav, 32, (short)(safeCh * 2));
            WriteInt16LE(wav, 34, 16);
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("data"), 0, wav, 36, 4);
            WriteInt32LE(wav, 40, dataBytes);

            for (int i = 0; i < count; i++)
            {
                float f = snapshot[i];
                if (!float.IsFinite(f)) f = 0f;
                else if (f > 1f) f = 1f;
                else if (f < -1f) f = -1f;
                short s = (short)Math.Round(f * 32767f);
                wav[44 + i * 2] = (byte)(s & 0xFF);
                wav[44 + i * 2 + 1] = (byte)((s >> 8) & 0xFF);
            }
            return wav;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            for (int i = 0; i < _busUnsubs.Count; i++) _busUnsubs[i]?.Invoke();
            _busUnsubs.Clear();
            _audioSink?.CloseAll();
            if (_ownsSink) _audioSink?.Dispose();
            lock (_configGate)
            {
                for (int i = 0; i < StemCount; i++)
                {
                    List<MiyukiAudioStemTap> taps = _slots[i].AttachedTaps;
                    for (int t = 0; t < taps.Count; t++)
                    {
                        if (taps[t] != null)
                        {
                            taps[t].SetMuteUnityPassthrough(false);
                            taps[t].Configure((AudioStemKind)i, null);
                        }
                    }
                    taps.Clear();
                }
            }
        }

        private bool HasUnattachedLazyHosts()
        {
            if (_voiceManager != null && !ReferenceEquals(_voiceManager.VoiceAudioSource, _lastVoiceSrc)) return true;
            if (_singingService != null && !ReferenceEquals(_singingService.VocalAudioSource, _lastSingingSrc)) return true;
            if (_soundscapeMixer != null)
            {
                if (!ReferenceEquals(_soundscapeMixer.MusicAudioSource, _lastMusicSrc)) return true;
                int ambCount = _soundscapeMixer.AmbientAudioSources != null ? _soundscapeMixer.AmbientAudioSources.Count : 0;
                int foleyCount = _soundscapeMixer.FoleyAudioSources != null ? _soundscapeMixer.FoleyAudioSources.Count : 0;
                if (ambCount != _lastKnownAmbientCount || foleyCount != _lastKnownFoleyCount) return true;
            }
            return false;
        }

        private void AttachTapToSource(AudioSource src, AudioStemKind kind)
        {
            if (src == null || src.gameObject == null) return;

            // Enforce Option 1 ASMR invariant: MiyukiBinauralAsmrFilter MUST precede MiyukiAudioStemTap
            if (kind == AudioStemKind.Voice && src.gameObject.GetComponent<MiyukiBinauralAsmrFilter>() == null)
            {
                MiyukiBinauralAsmrFilter filter = src.gameObject.AddComponent<MiyukiBinauralAsmrFilter>();
                filter.enabled = false;
            }

            MiyukiAudioStemTap tap = src.gameObject.GetComponent<MiyukiAudioStemTap>();
            if (tap == null)
            {
                tap = src.gameObject.AddComponent<MiyukiAudioStemTap>();
            }
            tap.Configure(kind, this);
            StemSlot slot = _slots[(int)kind];
            lock (_configGate)
            {
                PruneDestroyedTapsLocked(slot);
                if (!slot.AttachedTaps.Contains(tap))
                {
                    slot.AttachedTaps.Add(tap);
                }
                slot.State.IsTapAttached = slot.AttachedTaps.Count > 0;
            }
        }

        private void PropagateStateToTaps()
        {
            for (int i = 0; i < StemCount; i++)
            {
                float eff = GetEffectiveGain((AudioStemKind)i);
                StemSlot slot = _slots[i];
                lock (_configGate)
                {
                    bool mutePassthrough = slot.State.OutputDeviceId >= 0;
                    PruneDestroyedTapsLocked(slot);
                    for (int t = 0; t < slot.AttachedTaps.Count; t++)
                    {
                        MiyukiAudioStemTap tap = slot.AttachedTaps[t];
                        if (tap != null)
                        {
                            tap.SetCachedEffectiveGain(eff);
                            tap.SetMuteUnityPassthrough(mutePassthrough);
                        }
                    }
                }
            }
        }

        private void FlushSlotRings(StemSlot slot)
        {
            Volatile.Write(ref slot.DirectReadPos, Volatile.Read(ref slot.DirectWritePos));
            lock (_configGate)
            {
                PruneDestroyedTapsLocked(slot);
                for (int t = 0; t < slot.AttachedTaps.Count; t++)
                {
                    slot.AttachedTaps[t]?.FlushRing();
                }
            }
        }

        private int DrainAndAdditiveMixStemChunk(
            StemSlot slot,
            List<MiyukiAudioStemTap> tapSnapshot,
            float[] mixDst,
            int maxSamples)
        {
            int evenMax = maxSamples & ~1;
            int mixedLen = DequeueDirectRing(slot, mixDst, evenMax);

            if (tapSnapshot != null && tapSnapshot.Count > 0)
            {
                for (int t = 0; t < tapSnapshot.Count; t++)
                {
                    MiyukiAudioStemTap tap = tapSnapshot[t];
                    if (tap == null) continue;
                    int read = tap.DequeueStereoSamples(_tapScratch, evenMax);
                    if (read <= 0) continue;

                    if (mixedLen == 0)
                    {
                        Buffer.BlockCopy(_tapScratch, 0, mixDst, 0, read * sizeof(float));
                        mixedLen = read;
                    }
                    else
                    {
                        int common = Math.Min(mixedLen, read);
                        for (int k = 0; k < common; k++)
                        {
                            float sum = mixDst[k] + _tapScratch[k];
                            mixDst[k] = sum > 1f ? 1f : (sum < -1f ? -1f : sum);
                        }
                        if (read > mixedLen)
                        {
                            Buffer.BlockCopy(_tapScratch, mixedLen * sizeof(float), mixDst, mixedLen * sizeof(float), (read - mixedLen) * sizeof(float));
                            mixedLen = read;
                        }
                    }
                }
            }
            return mixedLen;
        }

        private void AppendToInspectionHistory(StemSlot slot, float[] samples, int count)
        {
            if (count <= 0) return;
            lock (_configGate)
            {
                for (int i = 0; i < count; i++)
                {
                    slot.InspectionBuffer[slot.InspectionWritePos] = samples[i];
                    slot.InspectionWritePos = (slot.InspectionWritePos + 1) % InspectionCapacity;
                }
                slot.InspectionCount = Math.Min(InspectionCapacity, slot.InspectionCount + count);
            }
        }

        private static void PruneDestroyedTapsLocked(StemSlot slot)
        {
            for (int t = slot.AttachedTaps.Count - 1; t >= 0; t--)
            {
                if (slot.AttachedTaps[t] == null) slot.AttachedTaps.RemoveAt(t);
            }
        }

        private static int DequeueDirectRing(StemSlot slot, float[] destination, int maxCount)
        {
            if (destination == null || maxCount <= 1) return 0;
            int evenMax = Math.Min(maxCount, destination.Length) & ~1;
            int srcChannels = slot.DirectChannels;
            if (srcChannels <= 0) srcChannels = 2;

            uint w = Volatile.Read(ref slot.DirectWritePos);
            uint r = Volatile.Read(ref slot.DirectReadPos);
            uint avail = unchecked(w - r);
            if (avail == 0u) return 0;
            if (avail > (uint)RingBufferSampleCapacity)
            {
                avail = (uint)RingBufferSampleCapacity;
                avail -= avail % (uint)srcChannels;
                r = unchecked(w - avail);
            }

            float[] ring = slot.DirectRingBuffer;
            if (srcChannels == 2)
            {
                int toRead = (int)Math.Min(avail, (uint)evenMax) & ~1;
                for (int i = 0; i < toRead; i++)
                {
                    destination[i] = ring[(int)((r + (uint)i) & RingIndexMask)];
                }
                Volatile.Write(ref slot.DirectReadPos, unchecked(r + (uint)toRead));
                return toRead;
            }

            int srcFramesAvail = (int)(avail / (uint)srcChannels);
            int dstFramesMax = evenMax / 2;
            int frames = Math.Min(srcFramesAvail, dstFramesMax);
            if (frames <= 0) return 0;

            for (int f = 0; f < frames; f++)
            {
                uint baseIdx = unchecked(r + (uint)(f * srcChannels));
                float left = ring[(int)(baseIdx & RingIndexMask)];
                float right = srcChannels > 1 ? ring[(int)((baseIdx + 1u) & RingIndexMask)] : left;
                destination[f * 2] = left;
                destination[f * 2 + 1] = right;
            }
            Volatile.Write(ref slot.DirectReadPos, unchecked(r + (uint)(frames * srcChannels)));
            return frames * 2;
        }

        private string ResolveDeviceName(int deviceId)
        {
            IReadOnlyList<AudioDeviceDescriptor> devs = GetAvailableOutputDevices();
            for (int i = 0; i < devs.Count; i++)
            {
                if (devs[i].DeviceId == deviceId) return devs[i].DeviceName;
            }
            return $"Device #{deviceId}";
        }

        private void PublishChanged(AudioStemKind kind, string message)
        {
            _eventBus?.Publish(new AudioStemStateChangedEvent(kind, message));
        }

        private static void WriteInt32LE(byte[] buf, int off, int v)
        {
            buf[off] = (byte)(v & 0xFF);
            buf[off + 1] = (byte)((v >> 8) & 0xFF);
            buf[off + 2] = (byte)((v >> 16) & 0xFF);
            buf[off + 3] = (byte)((v >> 24) & 0xFF);
        }

        private static void WriteInt16LE(byte[] buf, int off, short v)
        {
            buf[off] = (byte)(v & 0xFF);
            buf[off + 1] = (byte)((v >> 8) & 0xFF);
        }
    }
}
