using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using JoyfulPascal.Desktop.Voice;
using UnityEngine;

namespace JoyfulPascal.Desktop.Platform.Win32
{
    /// <summary>
    /// Safe Windows Multimedia (System32\winmm.dll waveOut*) multi-stem audio sink allowing isolated
    /// Voice, Singing, Music, and Ambience stems to route directly to distinct Windows playback endpoints
    /// (such as VB-Cable, VoiceMeeter Input, or OBS Virtual Audio Cables) with zero unsafe code.
    /// </summary>
    public sealed class Win32AudioStemSink : IAudioStemSink
    {
        private const int BufferSlotCount = 4;
        private const int MaxSamplesPerChunk = 8192;
        private const ushort WaveFormatPcm = 1;
        private const uint WhdrDone = 0x00000001u;
        private const uint WhdrPrepared = 0x00000002u;
        public const uint WavErrStillPlaying = 33u;
        private const int UnprepareMaxRetries = 5;
        private const int UnprepareRetryDelayMs = 5;

        public readonly struct WaveOutTeardownResult
        {
            public readonly bool AllHeadersUnprepared;
            public readonly uint CloseErrorCode;
            public readonly int HeadersFreed;
            public readonly int HeadersRetainedForDriverSafety;
            public readonly int PinsFreed;
            public readonly int PinsRetainedForDriverSafety;

            public WaveOutTeardownResult(
                bool allHeadersUnprepared,
                uint closeErrorCode,
                int headersFreed,
                int headersRetainedForDriverSafety,
                int pinsFreed,
                int pinsRetainedForDriverSafety)
            {
                AllHeadersUnprepared = allHeadersUnprepared;
                CloseErrorCode = closeErrorCode;
                HeadersFreed = headersFreed;
                HeadersRetainedForDriverSafety = headersRetainedForDriverSafety;
                PinsFreed = pinsFreed;
                PinsRetainedForDriverSafety = pinsRetainedForDriverSafety;
            }
        }

        /// <summary>
        /// Safe waveOut teardown state machine: resets the device, retries header unprepare on
        /// <see cref="WavErrStillPlaying"/>, never frees native WAVEHDR memory or pinned GCHandles
        /// still owned by winmm.dll (preventing native UAF), frees every cleanly unprepared slot's
        /// GCHandle individually, and checks waveOutClose with retry if buffers finish draining.
        /// </summary>
        public static WaveOutTeardownResult TeardownWaveOutResources(
            ref IntPtr handle,
            IntPtr[] headerPtrs,
            GCHandle[] dataPins,
            uint headerSize,
            Func<IntPtr, uint> resetFn,
            Func<IntPtr, IntPtr, uint, uint> unprepareFn,
            Func<IntPtr, uint> closeFn,
            Action<IntPtr> freeHeaderFn,
            int maxRetries = UnprepareMaxRetries,
            int retryDelayMs = UnprepareRetryDelayMs)
        {
            int slotCount = Math.Max(headerPtrs != null ? headerPtrs.Length : 0, dataPins != null ? dataPins.Length : 0);
            bool[] slotOwnedByDriver = new bool[slotCount];
            int headersFreed = 0;
            int pinsFreed = 0;
            uint closeErr = 0u;
            bool allHeadersUnprepared = true;

            if (handle != IntPtr.Zero)
            {
                resetFn?.Invoke(handle);

                if (headerPtrs != null)
                {
                    for (int i = 0; i < headerPtrs.Length; i++)
                    {
                        if (headerPtrs[i] == IntPtr.Zero) continue;

                        uint unprep = unprepareFn != null ? unprepareFn(handle, headerPtrs[i], headerSize) : 0u;
                        for (int attempt = 0; attempt < maxRetries && unprep == WavErrStillPlaying; attempt++)
                        {
                            if (retryDelayMs > 0) Thread.Sleep(retryDelayMs);
                            resetFn?.Invoke(handle);
                            unprep = unprepareFn(handle, headerPtrs[i], headerSize);
                        }

                        if (unprep == 0u)
                        {
                            freeHeaderFn?.Invoke(headerPtrs[i]);
                            headerPtrs[i] = IntPtr.Zero;
                            headersFreed++;
                        }
                        else
                        {
                            slotOwnedByDriver[i] = true;
                            allHeadersUnprepared = false;
                        }
                    }
                }

                closeErr = closeFn != null ? closeFn(handle) : 0u;
                if (closeErr == WavErrStillPlaying)
                {
                    resetFn?.Invoke(handle);
                    if (headerPtrs != null)
                    {
                        allHeadersUnprepared = true;
                        for (int i = 0; i < headerPtrs.Length; i++)
                        {
                            if (headerPtrs[i] == IntPtr.Zero) continue;
                            uint unprep = unprepareFn != null ? unprepareFn(handle, headerPtrs[i], headerSize) : 0u;
                            if (unprep == 0u)
                            {
                                freeHeaderFn?.Invoke(headerPtrs[i]);
                                headerPtrs[i] = IntPtr.Zero;
                                slotOwnedByDriver[i] = false;
                                headersFreed++;
                            }
                            else
                            {
                                slotOwnedByDriver[i] = true;
                                allHeadersUnprepared = false;
                            }
                        }
                    }
                    closeErr = closeFn != null ? closeFn(handle) : 0u;
                }

                if (closeErr == 0u)
                {
                    handle = IntPtr.Zero;
                }
            }
            else if (headerPtrs != null)
            {
                // Device handle was never opened / already closed: safe to release all allocated headers.
                for (int i = 0; i < headerPtrs.Length; i++)
                {
                    if (headerPtrs[i] != IntPtr.Zero)
                    {
                        freeHeaderFn?.Invoke(headerPtrs[i]);
                        headerPtrs[i] = IntPtr.Zero;
                        headersFreed++;
                    }
                }
            }

            int headersRetained = 0;
            if (headerPtrs != null)
            {
                for (int i = 0; i < headerPtrs.Length; i++)
                {
                    if (headerPtrs[i] != IntPtr.Zero) headersRetained++;
                }
            }

            int pinsRetained = 0;
            if (dataPins != null)
            {
                for (int i = 0; i < dataPins.Length; i++)
                {
                    if (!dataPins[i].IsAllocated) continue;
                    if (!slotOwnedByDriver[i])
                    {
                        dataPins[i].Free();
                        pinsFreed++;
                    }
                    else
                    {
                        pinsRetained++;
                    }
                }
            }

            return new WaveOutTeardownResult(
                allHeadersUnprepared,
                closeErr,
                headersFreed,
                headersRetained,
                pinsFreed,
                pinsRetained);
        }

        private readonly object _gate = new object();
        private readonly Dictionary<AudioStemKind, StemDeviceStream> _streams = new Dictionary<AudioStemKind, StemDeviceStream>(4);
        private bool _disposed;
        private string _statusDetail = "Win32 Audio Stem Sink Ready";

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WaveOutCapsW
        {
            public ushort wMid;
            public ushort wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szPname;
            public uint dwFormats;
            public ushort wChannels;
            public ushort wReserved1;
            public uint dwSupport;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct WaveFormatEx
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveHdr
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("winmm.dll")]
        private static extern uint waveOutGetNumDevs();

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern uint waveOutGetDevCapsW(UIntPtr uDeviceID, out WaveOutCapsW pwoc, uint cbwoc);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("winmm.dll")]
        private static extern uint waveOutOpen(
            out IntPtr phwo,
            uint uDeviceID,
            ref WaveFormatEx pwfx,
            IntPtr dwCallback,
            IntPtr dwInstance,
            uint fdwOpen);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("winmm.dll")]
        private static extern uint waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("winmm.dll")]
        private static extern uint waveOutWrite(IntPtr hwo, IntPtr pwh, uint cbwh);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("winmm.dll")]
        private static extern uint waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("winmm.dll")]
        private static extern uint waveOutReset(IntPtr hwo);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("winmm.dll")]
        private static extern uint waveOutClose(IntPtr hwo);
#endif

        private sealed class StemDeviceStream : IDisposable
        {
            public IntPtr Handle;
            public int DeviceId;
            public int SampleRate;
            public int Channels;
            public byte[][] PcmBuffers;
            public GCHandle[] DataPins;
            public IntPtr[] HeaderPtrs;
            public bool[] InFlight;
            public int Cursor;

            public void Dispose()
            {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
                uint hdrSize = (uint)Marshal.SizeOf<WaveHdr>();
                WaveOutTeardownResult outcome = TeardownWaveOutResources(
                    ref Handle,
                    HeaderPtrs,
                    DataPins,
                    hdrSize,
                    waveOutReset,
                    waveOutUnprepareHeader,
                    waveOutClose,
                    Marshal.FreeHGlobal);

                if (outcome.CloseErrorCode != 0u || !outcome.AllHeadersUnprepared)
                {
                    Debug.LogWarning(
                        $"[Win32AudioStemSink] waveOut teardown incomplete (closeErr={outcome.CloseErrorCode}, " +
                        $"retainedHeaders={outcome.HeadersRetainedForDriverSafety}, retainedPins={outcome.PinsRetainedForDriverSafety}).");
                }

                if (outcome.HeadersRetainedForDriverSafety == 0)
                {
                    HeaderPtrs = null;
                }
                if (outcome.PinsRetainedForDriverSafety == 0)
                {
                    DataPins = null;
                }
#else
                if (DataPins != null)
                {
                    for (int i = 0; i < DataPins.Length; i++)
                    {
                        if (DataPins[i].IsAllocated) DataPins[i].Free();
                    }
                    DataPins = null;
                }
#endif
            }
        }

        public string SinkId => "Win32WaveOutAudioStemSink";

        public bool IsAvailableOnPlatform
        {
            get
            {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
                return true;
#else
                return false;
#endif
            }
        }

        public string StatusDetail => _statusDetail;

        public IReadOnlyList<AudioDeviceDescriptor> EnumerateOutputDevices()
        {
            var result = new List<AudioDeviceDescriptor>(8)
            {
                new AudioDeviceDescriptor(-1, "Default Mix (Unity)", isVirtualCableLikely: false)
            };

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            try
            {
                uint count = waveOutGetNumDevs();
                uint capsSize = (uint)Marshal.SizeOf<WaveOutCapsW>();
                for (uint i = 0; i < count && i < 64u; i++)
                {
                    if (waveOutGetDevCapsW((UIntPtr)i, out WaveOutCapsW caps, capsSize) == 0u)
                    {
                        string name = string.IsNullOrWhiteSpace(caps.szPname) ? $"Output Device {i}" : caps.szPname.Trim();
                        result.Add(new AudioDeviceDescriptor((int)i, name, IsLikelyVirtualCableName(name)));
                    }
                }
            }
            catch (Exception ex) when (ex is ExternalException || ex is DllNotFoundException)
            {
                _statusDetail = $"Audio device enumeration fallback: {ex.Message}";
            }
#endif
            return result;
        }

        public bool OpenStem(AudioStemKind kind, int deviceId, int sampleRate, int channels)
        {
            lock (_gate)
            {
                if (_disposed) return false;
                CloseStemLocked(kind);

                if (deviceId < 0)
                {
                    _statusDetail = $"{kind}: Unity Default Mix";
                    return true;
                }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
                int safeRate = Math.Clamp(sampleRate > 0 ? sampleRate : 48000, 16000, 96000);
                int safeCh = Math.Clamp(channels > 0 ? channels : 2, 1, 2);
                ushort blockAlign = (ushort)(safeCh * 2);
                var fmt = new WaveFormatEx
                {
                    wFormatTag = WaveFormatPcm,
                    nChannels = (ushort)safeCh,
                    nSamplesPerSec = (uint)safeRate,
                    nAvgBytesPerSec = (uint)(safeRate * blockAlign),
                    nBlockAlign = blockAlign,
                    wBitsPerSample = 16,
                    cbSize = 0
                };

                uint mmErr = waveOutOpen(out IntPtr handle, (uint)deviceId, ref fmt, IntPtr.Zero, IntPtr.Zero, 0u);
                if (mmErr != 0u || handle == IntPtr.Zero)
                {
                    _statusDetail = $"waveOutOpen({kind}, dev={deviceId}) failed ({mmErr})";
                    return false;
                }

                var stream = new StemDeviceStream
                {
                    Handle = handle,
                    DeviceId = deviceId,
                    SampleRate = safeRate,
                    Channels = safeCh,
                    PcmBuffers = new byte[BufferSlotCount][],
                    DataPins = new GCHandle[BufferSlotCount],
                    HeaderPtrs = new IntPtr[BufferSlotCount],
                    InFlight = new bool[BufferSlotCount],
                    Cursor = 0
                };
                int hdrSize = Marshal.SizeOf<WaveHdr>();
                int maxBytes = MaxSamplesPerChunk * 2;
                try
                {
                    for (int i = 0; i < BufferSlotCount; i++)
                    {
                        stream.PcmBuffers[i] = new byte[maxBytes];
                        stream.DataPins[i] = GCHandle.Alloc(stream.PcmBuffers[i], GCHandleType.Pinned);
                        stream.HeaderPtrs[i] = Marshal.AllocHGlobal(hdrSize);
                        var emptyHdr = new WaveHdr
                        {
                            lpData = stream.DataPins[i].AddrOfPinnedObject(),
                            dwBufferLength = 0u,
                            dwFlags = WhdrDone
                        };
                        Marshal.StructureToPtr(emptyHdr, stream.HeaderPtrs[i], false);
                    }
                }
                catch (Exception)
                {
                    stream.Dispose();
                    throw;
                }

                _streams[kind] = stream;
                _statusDetail = $"{kind}: routed to device #{deviceId} ({safeRate} Hz, {safeCh}ch)";
                return true;
#else
                _statusDetail = "Win32 Audio Stem Sink unavailable on non-Windows platform";
                return false;
#endif
            }
        }

        public bool WriteSamples(AudioStemKind kind, float[] interleavedSamples, int sampleCount)
        {
            if (interleavedSamples == null || sampleCount <= 0) return false;
            lock (_gate)
            {
                if (_disposed || !_streams.TryGetValue(kind, out StemDeviceStream stream) || stream.Handle == IntPtr.Zero)
                {
                    return false;
                }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
                int clampedCount = Math.Min(sampleCount, Math.Min(interleavedSamples.Length, MaxSamplesPerChunk));
                if (stream.Channels > 1)
                {
                    clampedCount -= clampedCount % stream.Channels;
                }
                if (clampedCount <= 0) return false;

                uint hdrSize = (uint)Marshal.SizeOf<WaveHdr>();
                int slot = -1;
                for (int i = 0; i < BufferSlotCount; i++)
                {
                    int idx = (stream.Cursor + i) % BufferSlotCount;
                    var existing = Marshal.PtrToStructure<WaveHdr>(stream.HeaderPtrs[idx]);
                    if (!stream.InFlight[idx] || (existing.dwFlags & WhdrDone) != 0u)
                    {
                        if ((existing.dwFlags & WhdrPrepared) != 0u)
                        {
                            if (waveOutUnprepareHeader(stream.Handle, stream.HeaderPtrs[idx], hdrSize) != 0u)
                            {
                                // Driver still holds buffer (e.g. WAVERR_STILLPLAYING); never overwrite!
                                continue;
                            }
                        }
                        stream.InFlight[idx] = false;
                        slot = idx;
                        stream.Cursor = (idx + 1) % BufferSlotCount;
                        break;
                    }
                }
                if (slot < 0) return false;

                int byteLen = ConvertFloatInterleavedToPcm16(interleavedSamples, clampedCount, stream.PcmBuffers[slot]);
                if (byteLen <= 0) return false;

                var hdr = new WaveHdr
                {
                    lpData = stream.DataPins[slot].AddrOfPinnedObject(),
                    dwBufferLength = (uint)byteLen,
                    dwBytesRecorded = 0u,
                    dwUser = IntPtr.Zero,
                    dwFlags = 0u,
                    dwLoops = 0u,
                    lpNext = IntPtr.Zero,
                    reserved = IntPtr.Zero
                };
                Marshal.StructureToPtr(hdr, stream.HeaderPtrs[slot], false);
                if (waveOutPrepareHeader(stream.Handle, stream.HeaderPtrs[slot], hdrSize) != 0u)
                {
                    return false;
                }
                if (waveOutWrite(stream.Handle, stream.HeaderPtrs[slot], hdrSize) != 0u)
                {
                    waveOutUnprepareHeader(stream.Handle, stream.HeaderPtrs[slot], hdrSize);
                    return false;
                }
                stream.InFlight[slot] = true;
                return true;
#else
                return false;
#endif
            }
        }

        public void CloseStem(AudioStemKind kind)
        {
            lock (_gate) { CloseStemLocked(kind); }
        }

        public void CloseAll()
        {
            lock (_gate)
            {
                foreach (var kvp in _streams)
                {
                    kvp.Value?.Dispose();
                }
                _streams.Clear();
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                foreach (var kvp in _streams)
                {
                    kvp.Value?.Dispose();
                }
                _streams.Clear();
            }
        }

        /// <summary>
        /// Pure-managed float[-1, 1] -> signed 16-bit little-endian PCM converter with NaN/Infinity clamping.
        /// </summary>
        public static int ConvertFloatInterleavedToPcm16(float[] src, int sampleCount, byte[] dst)
        {
            if (src == null || dst == null || sampleCount <= 0) return 0;
            int n = Math.Min(sampleCount, Math.Min(src.Length, dst.Length / 2));
            for (int i = 0; i < n; i++)
            {
                float f = src[i];
                if (float.IsNaN(f) || float.IsInfinity(f)) f = 0f;
                else if (f > 1f) f = 1f;
                else if (f < -1f) f = -1f;
                short s = (short)Math.Round(f * 32767f);
                dst[i * 2] = (byte)(s & 0xFF);
                dst[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
            }
            return n * 2;
        }

        public static bool IsLikelyVirtualCableName(string deviceName)
        {
            if (string.IsNullOrWhiteSpace(deviceName)) return false;
            string lower = deviceName.ToLowerInvariant();
            return lower.Contains("cable") ||
                   lower.Contains("voicemeeter") ||
                   lower.Contains("virtual") ||
                   lower.Contains("vb-audio") ||
                   lower.Contains("obs") ||
                   lower.Contains("aux input");
        }

        private void CloseStemLocked(AudioStemKind kind)
        {
            if (_streams.TryGetValue(kind, out StemDeviceStream existing))
            {
                existing?.Dispose();
                _streams.Remove(kind);
            }
        }
    }
}
