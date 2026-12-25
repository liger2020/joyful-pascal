using System;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Platform-agnostic text-to-speech synthesis contract supporting async speaking and cancellation.
    /// </summary>
    public interface IVoiceProvider : IDisposable
    {
        bool IsSpeaking { get; }
        string ActiveVoiceName { get; }

        void Speak(string text, float rate, float volume);
        void Stop();
    }

    /// <summary>
    /// Optional extension for voice providers that support pitch-tuned synthesis (e.g. Windows SAPI 5).
    /// </summary>
    public interface IPitchVoiceProvider : IVoiceProvider
    {
        void Speak(string text, float rate, float volume, float pitch);
    }

    /// <summary>
    /// Optional extension exposing live SAPI-5 viseme IDs (0..21, or -1 when idle) for phoneme-accurate lip-sync.
    /// </summary>
    public interface IVisemeVoiceProvider : IVoiceProvider
    {
        int CurrentVisemeId { get; }
    }
}
