using System.Threading;
using System.Threading.Tasks;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Abstraction for offline loopback speech-to-text providers (e.g., local whisper.cpp or faster-whisper server).
    /// </summary>
    public interface ISttProvider
    {
        WhisperSttStatus Status { get; }
        string LastStatusDetail { get; }

        Task<bool> ProbeHealthAsync(string baseUrl, CancellationToken ct = default);

        Task<string> TranscribePcmAsync(
            string baseUrl,
            float[] samples,
            int channels,
            int sampleRate,
            string languageHint = null,
            CancellationToken ct = default);
    }
}
