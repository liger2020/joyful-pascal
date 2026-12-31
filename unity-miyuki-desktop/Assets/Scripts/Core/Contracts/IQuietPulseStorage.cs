using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Encrypted DPAPI preference persistence contract for Roadmap #22 (F2) Quiet Pulse.
    /// STRICT PRIVACY INVARIANT: Only user preferences are persisted; zero gesture/haptic telemetry.
    /// </summary>
    public interface IQuietPulseStorage
    {
        QuietPulsePreferences LoadQuietPulsePreferences();
        void SaveQuietPulsePreferences(QuietPulsePreferences prefs);
    }
}
