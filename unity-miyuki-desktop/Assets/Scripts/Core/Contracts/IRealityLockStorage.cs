using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Storage
{
    /// <summary>
    /// Narrow segregated storage contract for Feature #16 (C5) Digital Twin Reality Lock preferences.
    /// Persists ONLY sanitized opt-in preferences (zero camera pixels, zero screen frames, zero audio PCM).
    /// </summary>
    public interface IRealityLockStorage
    {
        RealityLockPreferences LoadRealityLockPreferences();
        void SaveRealityLockPreferences(RealityLockPreferences preferences);
    }
}
