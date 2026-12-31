using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Persistence boundary for Feature #17 (C6) Bio-Synchronized ASMR Sleep Sanctuary.
    /// STRICT PRIVACY INVARIANT: Persists user cadence &amp; timer preferences ONLY —
    /// zero biometrics, zero HRV/HR readings, zero mic RMS history, and zero session logs.
    /// </summary>
    public interface ISleepSanctuaryStorage
    {
        SleepSanctuaryPreferences LoadSleepSanctuaryPreferences();
        void SaveSleepSanctuaryPreferences(SleepSanctuaryPreferences preferences);
    }

    public readonly struct SleepSanctuaryStateChangedEvent
    {
        public readonly SleepSanctuaryPreferences Preferences;
        public readonly SleepSanctuaryEvaluation Evaluation;
        public readonly bool IsActive;
        public readonly bool HasActiveBioSignal;

        public SleepSanctuaryStateChangedEvent(
            SleepSanctuaryPreferences preferences,
            SleepSanctuaryEvaluation evaluation,
            bool isActive,
            bool hasActiveBioSignal)
        {
            Preferences = preferences;
            Evaluation = evaluation;
            IsActive = isActive;
            HasActiveBioSignal = hasActiveBioSignal;
        }
    }
}
