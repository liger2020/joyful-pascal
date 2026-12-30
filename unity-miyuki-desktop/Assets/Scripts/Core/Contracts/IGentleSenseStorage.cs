using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Secondary storage contract implemented by <c>DesktopStateRepository</c> for Feature #23 (F4)
    /// Gentle Sense DPAPI-encrypted preferences (<c>gentle_sense_guardian.dat</c>).
    /// Strictly persists opt-in toggles and scalar sensitivity calibration ONLY — never raw audio,
    /// timestamps, or biometric telemetry.
    /// </summary>
    public interface IGentleSenseStorage
    {
        GentleSensePreferences LoadGentleSensePreferences();
        void SaveGentleSensePreferences(GentleSensePreferences preferences);
    }

    /// <summary>
    /// Published on <see cref="CompanionEventBus"/> whenever F4 Gentle Sense preferences or live
    /// RAM-only evaluation state updates.
    /// </summary>
    public readonly struct GentleSenseStateChangedEvent
    {
        public readonly GentleSensePreferences Preferences;
        public readonly GentleSenseEvaluation Evaluation;
        public readonly string StatusSummary;

        public GentleSenseStateChangedEvent(
            GentleSensePreferences preferences,
            GentleSenseEvaluation evaluation,
            string statusSummary)
        {
            Preferences = preferences;
            Evaluation = evaluation;
            StatusSummary = statusSummary ?? string.Empty;
        }
    }
}
