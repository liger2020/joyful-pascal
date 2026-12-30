using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Secondary storage contract implemented by <c>DesktopStateRepository</c> for Feature #24 (F5)
    /// Lantern Guardrails DPAPI-encrypted persistence (<c>lantern_guardrails.dat</c>).
    /// Kept separate from <see cref="ICompanionStorage"/> so existing storage mocks and DTO locks
    /// remain 100% unchanged.
    /// </summary>
    public interface ILanternGuardrailsStorage
    {
        LanternGuardrailsState LoadLanternGuardrailsState();
        void SaveLanternGuardrailsState(LanternGuardrailsState state);
    }

    /// <summary>
    /// Published on <see cref="CompanionEventBus"/> whenever F5 Lantern Guardrails preferences,
    /// audit log entries, or the latest turn evaluation change.
    /// </summary>
    public readonly struct LanternGuardrailsStateChangedEvent
    {
        public readonly LanternGuardrailsState State;
        public readonly LanternTurnEvaluation LastEvaluation;
        public readonly string StatusSummary;

        public LanternGuardrailsStateChangedEvent(
            LanternGuardrailsState state,
            LanternTurnEvaluation lastEvaluation,
            string statusSummary)
        {
            State = state;
            LastEvaluation = lastEvaluation;
            StatusSummary = statusSummary ?? string.Empty;
        }
    }
}
