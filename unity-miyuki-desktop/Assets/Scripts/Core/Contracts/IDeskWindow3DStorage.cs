using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Encrypted DPAPI preference persistence contract for Roadmap #21 (F1) 3D Desk Window.
    /// Zero head-pose telemetry or camera frames are ever persisted.
    /// </summary>
    public interface IDeskWindow3DStorage
    {
        DeskWindow3DPreferences LoadDeskWindow3DPreferences();
        void SaveDeskWindow3DPreferences(DeskWindow3DPreferences prefs);
    }
}
