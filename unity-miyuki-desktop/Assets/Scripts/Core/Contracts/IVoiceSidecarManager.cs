using System;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Contract for managing on-demand local loopback TTS sidecar processes
    /// (Kokoro EN and VOICEVOX JA) with strict loopback validation and clean shutdown.
    /// </summary>
    public interface IVoiceSidecarManager : IDisposable
    {
        VoiceEngineStatus ActiveStatus { get; }
        VoiceLanguage ActiveLanguage { get; }
        string ActiveStatusDetail { get; }
        bool AutoManageEnabled { get; }
        string ActiveKokoroAuthToken => string.Empty;

        void Configure(
            VoiceLanguage language,
            bool autoManage,
            string kokoroUrl,
            string voiceVoxUrl,
            string voiceEnginesRoot = null);

        void EnsureActiveEngineRunning();
        void ShutdownEngines();
    }
}
