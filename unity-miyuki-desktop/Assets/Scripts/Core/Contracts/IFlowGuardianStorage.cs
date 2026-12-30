using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Secondary storage interface implemented by DesktopStateRepository for Feature #14 (C2)
    /// Deep-Work Flow Guardian preferences (strictly allowlist &amp; consent flags — armed flag
    /// is never persisted and zero window titles/repo text are ever written to disk).
    /// </summary>
    public interface IFlowGuardianStorage
    {
        FlowGuardianPreferences LoadFlowGuardianPreferences();
        void SaveFlowGuardianPreferences(FlowGuardianPreferences preferences);
    }

    public readonly struct FlowGuardianStateChangedEvent
    {
        public readonly FlowGuardianPreferences Preferences;
        public readonly FlowGuardianEvaluation Evaluation;
        public readonly FlowShieldWidgetSnapshot WidgetSnapshot;
        public readonly bool IsArmed;
        public readonly string StatusSummary;

        public FlowGuardianStateChangedEvent(
            FlowGuardianPreferences preferences,
            FlowGuardianEvaluation evaluation,
            FlowShieldWidgetSnapshot widgetSnapshot,
            bool isArmed,
            string statusSummary)
        {
            Preferences = preferences;
            Evaluation = evaluation;
            WidgetSnapshot = widgetSnapshot;
            IsArmed = isArmed;
            StatusSummary = statusSummary ?? string.Empty;
        }
    }
}
