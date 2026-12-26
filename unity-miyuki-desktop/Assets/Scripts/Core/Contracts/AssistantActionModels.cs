using System;

namespace JoyfulPascal.Desktop.AI
{
    public enum AssistantActionKind
    {
        SetAlarm = 0,
        SetTimer = 1,
        CreateReminder = 2,
        AddCalendarEvent = 3,
        SaveQuickNote = 4
    }

    /// <summary>
    /// Safe, allowlisted Personal Assistant v1 action proposal awaiting explicit 1-tap user confirmation.
    /// Never auto-executed without confirmation.
    /// </summary>
    public sealed class AssistantActionProposal
    {
        public string Id { get; set; } = string.Empty;
        public AssistantActionKind Kind { get; set; }
        public string Title { get; set; } = string.Empty;
        public string DetailSummary { get; set; } = string.Empty;
        public int AlarmHour { get; set; }
        public int AlarmMinute { get; set; }
        public int TimerSeconds { get; set; }
        public long DueAtMs { get; set; }
        public int RepeatIntervalMinutes { get; set; }
        public DateTime EventStartLocal { get; set; }
        public int EventDurationMinutes { get; set; } = 60;
        public string EventLocation { get; set; } = string.Empty;
        public string NoteBody { get; set; } = string.Empty;
        public string Source { get; set; } = "local_llm";
        public McpTaintContext Taint { get; set; } = McpTaintContext.Clean;
        public McpDryRunPreview DryRunPreview { get; set; }
    }

    public sealed class AssistantActionExecutionResult
    {
        public bool Success { get; }
        public string Summary { get; }
        public AssistantActionKind Kind { get; }
        public string UndoEntryId { get; }

        public AssistantActionExecutionResult(
            bool success,
            string summary,
            AssistantActionKind kind,
            string undoEntryId = null)
        {
            Success = success;
            Summary = summary ?? string.Empty;
            Kind = kind;
            UndoEntryId = undoEntryId ?? string.Empty;
        }
    }

    public sealed class ActiveAssistantTimer
    {
        public string Id { get; }
        public string Label { get; }
        public float TotalSeconds { get; }
        public float RemainingSeconds { get; set; }

        public ActiveAssistantTimer(string id, string label, float totalSeconds)
        {
            Id = id ?? Guid.NewGuid().ToString("N");
            Label = string.IsNullOrWhiteSpace(label) ? "Timer" : label.Trim();
            TotalSeconds = Math.Max(1f, totalSeconds);
            RemainingSeconds = TotalSeconds;
        }
    }

    public readonly struct AssistantActionProposedEvent
    {
        public readonly AssistantActionProposal Proposal;
        public AssistantActionProposedEvent(AssistantActionProposal proposal) => Proposal = proposal;
    }

    public readonly struct AssistantActionResolvedEvent
    {
        public readonly string ProposalId;
        public readonly bool Confirmed;
        public readonly AssistantActionExecutionResult Result;

        public AssistantActionResolvedEvent(string proposalId, bool confirmed, AssistantActionExecutionResult result)
        {
            ProposalId = proposalId ?? string.Empty;
            Confirmed = confirmed;
            Result = result;
        }
    }
}
