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
}
