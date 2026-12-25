using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using UnityEngine;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Windows SAPI 5 speech synthesizer backed by pure Win32 COM (ole32.dll ISpVoice)
    /// on a dedicated STA worker thread in standalone Windows builds, and a silent no-op stub
    /// in the Unity Editor and headless tests.
    /// </summary>
    public sealed class WindowsSapiVoice : IPitchVoiceProvider, IVisemeVoiceProvider
    {
        public const string PreferredVoiceName = "Microsoft Zira Desktop";

        /// <summary>
        /// Thread-safe command queue + AutoResetEvent gate preventing Speak/Stop/Dispose TOCTOU
        /// ObjectDisposedException races across both standalone STA workers and Editor stress tests.
        /// </summary>
        public sealed class VoiceSignalGate<TCommand> : IDisposable
        {
            private readonly object _gate = new object();
            private readonly Queue<TCommand> _queue = new Queue<TCommand>();
            private readonly AutoResetEvent _signal = new AutoResetEvent(false);
            private bool _disposed;
            private bool _signalDisposed;

            public bool IsDisposed
            {
                get { lock (_gate) { return _disposed; } }
            }

            public bool TryReplaceAndSignal(TCommand cmd, Action onEnqueued = null)
            {
                lock (_gate)
                {
                    if (_disposed || _signalDisposed) return false;
                    _queue.Clear();
                    _queue.Enqueue(cmd);
                    onEnqueued?.Invoke();
                    _signal.Set();
                    return true;
                }
            }

            public bool TryDequeue(out TCommand cmd)
            {
                lock (_gate)
                {
                    if (_queue.Count > 0)
                    {
                        cmd = _queue.Dequeue();
                        return true;
                    }
                    cmd = default;
                    return false;
                }
            }

            public bool HasPending()
            {
                lock (_gate)
                {
                    return _queue.Count > 0;
                }
            }

            public void RunIfEmpty(Action action)
            {
                lock (_gate)
                {
                    if (_queue.Count == 0) action?.Invoke();
                }
            }

            public void WaitOneSafe(int timeoutMs)
            {
                try
                {
                    _signal.WaitOne(timeoutMs);
                }
                catch (ObjectDisposedException)
                {
                    // Clean shutdown race guard
                }
            }

            public bool BeginShutdown(TCommand quitCmd, Action onShutdown = null)
            {
                lock (_gate)
                {
                    if (_disposed) return false;
                    _disposed = true;
                    _queue.Clear();
                    _queue.Enqueue(quitCmd);
                    onShutdown?.Invoke();
                    if (!_signalDisposed)
                    {
                        _signal.Set();
                    }
                    return true;
                }
            }

            public void DisposeSignalAfterWorkerExit(bool workerExited)
            {
                if (!workerExited) return;
                lock (_gate)
                {
                    if (_signalDisposed) return;
                    _signalDisposed = true;
                    _signal.Dispose();
                }
            }

            public void Dispose()
            {
                lock (_gate)
                {
                    _disposed = true;
                    if (!_signalDisposed)
                    {
                        _signalDisposed = true;
                        _signal.Dispose();
                    }
                }
            }
        }

        private volatile bool _isSpeaking;
        private volatile string _activeVoiceName;
        private bool _disposed;

        private volatile int _currentVisemeId = -1;

        public bool IsSpeaking => _isSpeaking;
        public string ActiveVoiceName => _activeVoiceName;
        public int CurrentVisemeId => _currentVisemeId;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private enum CommandKind
        {
            Speak = 0,
            Stop = 1,
            Quit = 2
        }

        private readonly struct VoiceCommand
        {
            public readonly CommandKind Kind;
            public readonly string Text;
            public readonly float Rate;
            public readonly float Volume;
            public readonly float Pitch;

            public VoiceCommand(CommandKind kind, string text = null, float rate = 1.0f, float volume = 1.0f, float pitch = 1.0f)
            {
                Kind = kind;
                Text = text;
                Rate = rate;
                Volume = volume;
                Pitch = pitch;
            }
        }

        private const uint CoInitApartmentThreaded = 0x2u;
        private const uint ClsCtxAll = 0x17u;
        private const uint SpfAsync = 1u;
        private const uint SpfPurgeBeforeSpeak = 2u;
        private const uint SpfIsXml = 8u;
        private const uint SpfIsNotXml = 16u;
        private const uint SprsDone = 1u;
        private const int WorkerJoinTimeoutMs = 1500;

        private static readonly Guid ClsidSpVoice = new Guid("96749377-3391-11D2-9EE3-00C04F797396");
        private static readonly Guid IidISpVoice = new Guid("6C44DF74-72B9-4992-A1EC-EF996E0422D4");

        private readonly VoiceSignalGate<VoiceCommand> _commandGate = new VoiceSignalGate<VoiceCommand>();
        private readonly Thread _workerThread;

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(
            ref Guid rclsid,
            IntPtr pUnkOuter,
            uint dwClsContext,
            ref Guid riid,
            out IntPtr ppv);

        [StructLayout(LayoutKind.Sequential)]
        private struct SpVoiceStatus
        {
            public uint ulCurrentStream;
            public uint ulLastStreamQueued;
            public int hrLastResult;
            public uint dwRunningState;
            public uint ulInputWordPos;
            public uint ulInputWordLen;
            public uint ulInputSentPos;
            public uint ulInputSentLen;
            public int lBookmarkId;
            public ushort PhonemeId;
            public int VisemeId;
            public uint dwReserved1;
            public uint dwReserved2;
        }

        // Verified against Windows C:\Windows\System32\Speech\Common\sapi.dll TypeLib (x64):
        // IUnknown (0..2), ISpNotifySource (3..9), ISpEventSource (10..12), ISpVoice (13..37).
        [ComImport]
        [Guid("6C44DF74-72B9-4992-A1EC-EF996E0422D4")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISpVoice
        {
            void _Slot3(); void _Slot4(); void _Slot5(); void _Slot6(); void _Slot7(); void _Slot8(); void _Slot9();
            void _Slot10(); void _Slot11(); void _Slot12();

            [PreserveSig] int SetOutput(IntPtr pUnkOutput, [MarshalAs(UnmanagedType.Bool)] bool fAllowFormatChanges);
            [PreserveSig] int GetOutputObjectToken(out IntPtr ppObjectToken);
            [PreserveSig] int GetOutputStream(out IntPtr ppStream);
            [PreserveSig] int Pause();
            [PreserveSig] int Resume();
            [PreserveSig] int SetVoice(IntPtr pToken);
            [PreserveSig] int GetVoice(out IntPtr ppToken);
            [PreserveSig] int Speak([MarshalAs(UnmanagedType.LPWStr)] string pwcs, uint dwFlags, out uint pulStreamNumber);
            [PreserveSig] int SpeakStream(IntPtr pStream, uint dwFlags, out uint pulStreamNumber);
            [PreserveSig] int GetStatus(out SpVoiceStatus pStatus, out IntPtr ppszLastBookmark);
            [PreserveSig] int Skip([MarshalAs(UnmanagedType.LPWStr)] string pItemType, int lNumItems, out int pulNumSkipped);
            [PreserveSig] int SetPriority(int ePriority);
            [PreserveSig] int GetPriority(out int pePriority);
            [PreserveSig] int SetAlertBoundary(int eBoundary);
            [PreserveSig] int GetAlertBoundary(out int peBoundary);
            [PreserveSig] int SetRate(int rateAdjust);
            [PreserveSig] int GetRate(out int pRateAdjust);
            [PreserveSig] int SetVolume(ushort usVolume);
            [PreserveSig] int GetVolume(out ushort pusVolume);
            [PreserveSig] int WaitUntilDone(uint msTimeout);
        }

        public WindowsSapiVoice()
        {
            _activeVoiceName = PreferredVoiceName;
            _workerThread = new Thread(WorkerLoop)
            {
                Name = "MiyukiSapiStaWorker",
                IsBackground = true
            };
            _workerThread.SetApartmentState(ApartmentState.STA);
            _workerThread.Start();
        }

        public void Speak(string text, float rate, float volume)
        {
            Speak(text, rate, volume, 1.0f);
        }

        public void Speak(string text, float rate, float volume, float pitch)
        {
            if (_disposed || string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            _commandGate.TryReplaceAndSignal(
                new VoiceCommand(CommandKind.Speak, text.Trim(), rate, volume, pitch),
                () =>
                {
                    _currentVisemeId = -1;
                    _isSpeaking = true;
                });
        }

        public void Stop()
        {
            if (_disposed) return;

            _commandGate.TryReplaceAndSignal(
                new VoiceCommand(CommandKind.Stop),
                () =>
                {
                    _currentVisemeId = -1;
                    _isSpeaking = false;
                });
        }

        public void Dispose()
        {
            bool initiated = _commandGate.BeginShutdown(
                new VoiceCommand(CommandKind.Quit),
                () =>
                {
                    _disposed = true;
                    _currentVisemeId = -1;
                    _isSpeaking = false;
                });
            if (!initiated) return;

            bool workerExited = true;
            if (_workerThread.IsAlive)
            {
                workerExited = _workerThread.Join(WorkerJoinTimeoutMs);
            }
            _commandGate.DisposeSignalAfterWorkerExit(workerExited);
        }

        private void WorkerLoop()
        {
            int hrInit = CoInitializeEx(IntPtr.Zero, CoInitApartmentThreaded);
            IntPtr punkVoice = IntPtr.Zero;
            ISpVoice voice = null;

            try
            {
                Guid clsid = ClsidSpVoice;
                Guid iid = IidISpVoice;
                int hrCreate = CoCreateInstance(ref clsid, IntPtr.Zero, ClsCtxAll, ref iid, out punkVoice);
                if (hrCreate >= 0 && punkVoice != IntPtr.Zero)
                {
                    voice = (ISpVoice)Marshal.GetObjectForIUnknown(punkVoice);
                }
                else
                {
                    Debug.LogWarning($"[WindowsSapiVoice] CoCreateInstance(SpVoice) failed: 0x{hrCreate:X8}");
                    SetSpeakingIfQueueEmpty(false);
                }

                RunCommandPump(voice);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[WindowsSapiVoice] STA worker exception: {ex.Message}");
                SetSpeakingIfQueueEmpty(false);
            }
            finally
            {
                if (voice != null)
                {
                    try
                    {
                        voice.Speak(null, SpfAsync | SpfPurgeBeforeSpeak, out _);
                        Marshal.ReleaseComObject(voice);
                    }
                    catch (Exception)
                    {
                        // Ignore COM shutdown cleanup errors
                    }
                }

                if (punkVoice != IntPtr.Zero)
                {
                    Marshal.Release(punkVoice);
                }

                if (hrInit == 0 || hrInit == 1)
                {
                    CoUninitialize();
                }
            }
        }

        private void RunCommandPump(ISpVoice voice)
        {
            while (true)
            {
                bool hasCmd = _commandGate.TryDequeue(out VoiceCommand cmd);

                if (!hasCmd)
                {
                    if (_commandGate.IsDisposed) return;
                    int waitMs = _isSpeaking ? 22 : Timeout.Infinite;
                    _commandGate.WaitOneSafe(waitMs);

                    if (_isSpeaking && voice != null && !HasPendingCommands() && PollComVoiceDone(voice))
                    {
                        _currentVisemeId = -1;
                        SetSpeakingIfQueueEmpty(false);
                    }
                    continue;
                }

                if (cmd.Kind == CommandKind.Quit)
                {
                    _currentVisemeId = -1;
                    _isSpeaking = false;
                    return;
                }

                if (voice == null)
                {
                    _currentVisemeId = -1;
                    SetSpeakingIfQueueEmpty(false);
                    continue;
                }

                if (cmd.Kind == CommandKind.Stop)
                {
                    voice.Speak(null, SpfAsync | SpfPurgeBeforeSpeak, out _);
                    _currentVisemeId = -1;
                    SetSpeakingIfQueueEmpty(false);
                    continue;
                }

                ExecuteSpeakCommand(voice, cmd);
            }
        }

        private void SetSpeakingIfQueueEmpty(bool speaking)
        {
            _commandGate.RunIfEmpty(() => _isSpeaking = speaking);
        }

        private bool HasPendingCommands()
        {
            return _commandGate.HasPending();
        }

        private void ExecuteSpeakCommand(ISpVoice voice, VoiceCommand cmd)
        {
            _currentVisemeId = -1;
            int sapiRate = ConvertRateToSapiSpeed(cmd.Rate);
            ushort sapiVolume = ConvertVolumeToSapiPercent(cmd.Volume);
            int sapiPitch = ConvertPitchToSapiMiddle(cmd.Pitch);
            voice.SetRate(sapiRate);
            voice.SetVolume(sapiVolume);

            string ziraXml = BuildSapiXml(cmd.Text, sapiRate, sapiVolume, requireZira: true, sapiPitchMiddle: sapiPitch);
            int hr = voice.Speak(ziraXml, SpfAsync | SpfPurgeBeforeSpeak | SpfIsXml, out _);
            if (hr >= 0)
            {
                _activeVoiceName = PreferredVoiceName;
                SetSpeakingIfQueueEmpty(true);
                return;
            }

            _activeVoiceName = "Windows SAPI Default";
            string defaultXml = BuildSapiXml(cmd.Text, sapiRate, sapiVolume, requireZira: false, sapiPitchMiddle: sapiPitch);
            hr = voice.Speak(defaultXml, SpfAsync | SpfPurgeBeforeSpeak | SpfIsXml, out _);
            if (hr >= 0)
            {
                SetSpeakingIfQueueEmpty(true);
                return;
            }

            hr = voice.Speak(cmd.Text, SpfAsync | SpfPurgeBeforeSpeak | SpfIsNotXml, out _);
            SetSpeakingIfQueueEmpty(hr >= 0);
        }

        private bool PollComVoiceDone(ISpVoice voice)
        {
            int hr = voice.GetStatus(out SpVoiceStatus status, out IntPtr bookmarkPtr);
            if (bookmarkPtr != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(bookmarkPtr);
            }

            bool done = hr < 0 || status.dwRunningState == SprsDone;
            _currentVisemeId = done ? -1 : status.VisemeId;
            return done;
        }
#else
        public WindowsSapiVoice()
        {
            _activeVoiceName = "Windows SAPI (Editor Stub)";
            _isSpeaking = false;
            _currentVisemeId = -1;
        }

        public void Speak(string text, float rate, float volume)
        {
            Speak(text, rate, volume, 1.0f);
        }

        public void Speak(string text, float rate, float volume, float pitch)
        {
            if (_disposed) return;
            _isSpeaking = false;
            _currentVisemeId = -1;
        }

        public void Stop()
        {
            _isSpeaking = false;
            _currentVisemeId = -1;
        }

        public void Dispose()
        {
            _disposed = true;
            _isSpeaking = false;
            _currentVisemeId = -1;
        }
#endif

        /// <summary>
        /// Maps a [0.5, 2.0] playback multiplier to SAPI's [-10, 10] absolute speed scale.
        /// </summary>
        public static int ConvertRateToSapiSpeed(float rate)
        {
            if (float.IsNaN(rate) || float.IsInfinity(rate)) return 0;
            float clamped = Mathf.Clamp(rate, 0.5f, 2.0f);
            return Mathf.Clamp(Mathf.RoundToInt((clamped - 1.0f) * 10f), -10, 10);
        }

        /// <summary>
        /// Maps a [0, 1] linear volume float to SAPI's [0, 100] integer percentage.
        /// </summary>
        public static ushort ConvertVolumeToSapiPercent(float volume01)
        {
            if (float.IsNaN(volume01) || float.IsInfinity(volume01)) return 100;
            return (ushort)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(volume01) * 100f), 0, 100);
        }

        /// <summary>
        /// Maps a [0.7, 1.3] pitch multiplier to SAPI's [-10, 10] absolute middle pitch scale.
        /// </summary>
        public static int ConvertPitchToSapiMiddle(float pitch)
        {
            if (float.IsNaN(pitch) || float.IsInfinity(pitch)) return 0;
            float clamped = Mathf.Clamp(pitch, 0.7f, 1.3f);
            return Mathf.Clamp(Mathf.RoundToInt(((clamped - 1.0f) / 0.3f) * 10f), -10, 10);
        }

        /// <summary>
        /// Formats SAPI 5 XML TTS markup with escaped text, pitch adjustment, and optional Microsoft Zira Desktop preference.
        /// </summary>
        public static string BuildSapiXml(string text, int sapiRate, int volume0To100, bool requireZira, int sapiPitchMiddle = 0)
        {
            int safeRate = Math.Clamp(sapiRate, -10, 10);
            int safeVol = Math.Clamp(volume0To100, 0, 100);
            int safePitch = Math.Clamp(sapiPitchMiddle, -10, 10);
            string escapedText = EscapeXml(text);

            var sb = new StringBuilder(escapedText.Length + 160);
            if (requireZira)
            {
                sb.Append("<voice required=\"Name=");
                sb.Append(PreferredVoiceName);
                sb.Append("\">");
            }

            sb.Append("<rate absspeed=\"");
            sb.Append(safeRate.ToString(CultureInfo.InvariantCulture));
            sb.Append("\"><volume level=\"");
            sb.Append(safeVol.ToString(CultureInfo.InvariantCulture));
            sb.Append("\"><pitch absmiddle=\"");
            sb.Append(safePitch.ToString(CultureInfo.InvariantCulture));
            sb.Append("\">");
            sb.Append(escapedText);
            sb.Append("</pitch></volume></rate>");

            if (requireZira)
            {
                sb.Append("</voice>");
            }

            return sb.ToString();
        }

        /// <summary>
        /// Escapes XML special characters and strips invalid XML 1.0 control characters.
        /// </summary>
        public static string EscapeXml(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;

            var sb = new StringBuilder(raw.Length + 16);
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                switch (ch)
                {
                    case '&':
                        sb.Append("&amp;");
                        break;
                    case '<':
                        sb.Append("&lt;");
                        break;
                    case '>':
                        sb.Append("&gt;");
                        break;
                    case '"':
                        sb.Append("&quot;");
                        break;
                    case '\'':
                        sb.Append("&apos;");
                        break;
                    default:
                        if (ch == '\t' || ch == '\n' || ch == '\r' || (ch >= 0x20 && ch != 0x7F))
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }

            return sb.ToString();
        }
    }
}
