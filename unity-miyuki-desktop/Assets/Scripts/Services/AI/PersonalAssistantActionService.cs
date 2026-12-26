using System;
using System.Collections.Generic;
using System.IO;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Executes 1-tap user-confirmed Personal Assistant v1 actions on Windows Desktop:
    /// SetAlarm, SetTimer, CreateReminder, AddCalendarEvent (.ics), and SaveQuickNote (.md).
    /// Registered via CompanionContext.RegisterService (keeps DesktopCompanionApp.Modules == 15).
    /// </summary>
    public sealed class PersonalAssistantActionService
    {
        public const int MaxActiveTimers = 10;

        private readonly ICompanionStorage _storage;
        private readonly ReminderAndTodoController _reminderController;
        private readonly CompanionEventBus _eventBus;
        private readonly ISystemClock _clock;
        private readonly MiyukiUnityBridge _bridge;
        private readonly string _defaultStorageDir;
        private McpActionUndoJournal _undoJournal;

        private readonly List<ActiveAssistantTimer> _activeTimers = new List<ActiveAssistantTimer>();

        public AssistantActionProposal PendingProposal { get; private set; }
        public IReadOnlyList<ActiveAssistantTimer> ActiveTimers => _activeTimers;
        public McpActionUndoJournal UndoJournal => _undoJournal;

        public PersonalAssistantActionService(
            ICompanionStorage storage,
            ReminderAndTodoController reminderController,
            CompanionEventBus eventBus,
            ISystemClock clock,
            MiyukiUnityBridge bridge = null,
            string defaultStorageDir = null,
            McpActionUndoJournal undoJournal = null)
        {
            _storage = storage;
            _reminderController = reminderController;
            _eventBus = eventBus;
            _clock = clock ?? new SystemClock();
            _bridge = bridge;
            _defaultStorageDir = !string.IsNullOrWhiteSpace(defaultStorageDir)
                ? defaultStorageDir
                : (_storage?.StorageDirectory ?? string.Empty);
            AttachUndoJournal(undoJournal);
        }

        public void AttachUndoJournal(McpActionUndoJournal undoJournal)
        {
            _undoJournal = undoJournal;
            _undoJournal?.BindRuntimeHandlers(_reminderController, CancelActiveTimer);
        }

        public AssistantActionProposal EvaluateTurn(string userPrompt, string rawAssistantReply)
        {
            return EvaluateTurn(userPrompt, rawAssistantReply, McpTaintContext.Clean);
        }

        public AssistantActionProposal EvaluateTurn(
            string userPrompt,
            string rawAssistantReply,
            McpTaintContext taint)
        {
            AssistantActionProposal proposal = PersonalAssistantActionParser.ParseFromTurn(
                userPrompt,
                rawAssistantReply,
                _clock.LocalNow,
                _clock.UtcNowMs);

            if (proposal != null)
            {
                McpTaintContext safeTaint = taint ?? McpTaintContext.Clean;
                proposal.Taint = safeTaint;
                proposal.DryRunPreview = BuildDryRunPreview(proposal, safeTaint);
                PendingProposal = proposal;
                _eventBus?.Publish(new AssistantActionProposedEvent(proposal));
            }
            return proposal;
        }

        public McpDryRunPreview BuildDryRunPreview(AssistantActionProposal proposal, McpTaintContext taint = null)
        {
            if (proposal == null) return null;
            McpTaintContext safeTaint = taint ?? proposal.Taint ?? McpTaintContext.Clean;
            DesktopSettingsDto ds = _storage?.LoadDesktopSettings();

            string target;
            string diff;
            switch (proposal.Kind)
            {
                case AssistantActionKind.AddCalendarEvent:
                    target = ds != null && !string.IsNullOrWhiteSpace(ds.mcpCalendarIcsPath)
                        ? ds.mcpCalendarIcsPath.Trim()
                        : Path.Combine(_defaultStorageDir, "assistant_calendar.ics");
                    diff = $"+ VEVENT: {proposal.Title} ({proposal.EventStartLocal:yyyy-MM-dd HH:mm}, {proposal.EventDurationMinutes}m)";
                    break;
                case AssistantActionKind.SaveQuickNote:
                    string fallbackQuickNotePath = !string.IsNullOrWhiteSpace(_defaultStorageDir)
                        ? Path.Combine(_defaultStorageDir, "QuickNotes", "quick_notes.md")
                        : "Encrypted QuickNotes Vault";
                    target = ds != null && !string.IsNullOrWhiteSpace(ds.mcpStudyNotesDir)
                        ? Path.Combine(ds.mcpStudyNotesDir.Trim(), "quick_notes.md")
                        : $"Encrypted Vault + {fallbackQuickNotePath}";
                    diff = $"+ Note: {proposal.Title}: {proposal.NoteBody}";
                    break;
                case AssistantActionKind.SetTimer:
                    target = "Active Desktop Timers";
                    diff = $"+ Timer: {proposal.Title} ({proposal.TimerSeconds}s)";
                    break;
                default:
                    target = "Encrypted Reminders Vault";
                    diff = $"+ Reminder: {proposal.DetailSummary}";
                    break;
            }

            return new McpDryRunPreview(
                $"assistant.{proposal.Kind}",
                "ReadWrite",
                target,
                proposal.DetailSummary,
                diff,
                isReversible: true,
                taint: safeTaint,
                requiresExplicitApproval: true,
                wasTaintDowngraded: safeTaint.IsTainted);
        }

        public bool CancelActiveTimer(string timerId)
        {
            if (string.IsNullOrWhiteSpace(timerId)) return false;
            for (int i = _activeTimers.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_activeTimers[i].Id, timerId.Trim(), StringComparison.Ordinal))
                {
                    _activeTimers.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        public McpUndoResult UndoAction(string undoEntryId)
        {
            return _undoJournal != null
                ? _undoJournal.RollbackEntry(undoEntryId)
                : new McpUndoResult(false, undoEntryId, "Undo journal unavailable.");
        }

        public AssistantActionExecutionResult ConfirmPendingAction()
        {
            AssistantActionProposal proposal = PendingProposal;
            if (proposal == null)
            {
                return new AssistantActionExecutionResult(false, "No pending assistant action to confirm.", AssistantActionKind.SetTimer);
            }

            PendingProposal = null;
            AssistantActionExecutionResult result = ExecuteProposal(proposal);
            RecordAudit(proposal, result.Success ? "ApproveOnce" : "Failed", result.Summary);

            if (result.Success)
            {
                _bridge?.SetExpression("happy");
                _bridge?.SetGesture("Nod", 2.6f);
            }

            _eventBus?.Publish(new AssistantActionResolvedEvent(proposal.Id, confirmed: true, result));
            return result;
        }

        public bool DismissPendingAction()
        {
            AssistantActionProposal proposal = PendingProposal;
            if (proposal == null) return false;

            PendingProposal = null;
            var result = new AssistantActionExecutionResult(false, $"Dismissed assistant action: {proposal.Title}", proposal.Kind);
            RecordAudit(proposal, "Deny", result.Summary);
            _eventBus?.Publish(new AssistantActionResolvedEvent(proposal.Id, confirmed: false, result));
            return true;
        }

        public void Tick(float deltaTime)
        {
            if (_activeTimers.Count == 0 || deltaTime <= 0f) return;

            for (int i = _activeTimers.Count - 1; i >= 0; i--)
            {
                ActiveAssistantTimer timer = _activeTimers[i];
                timer.RemainingSeconds -= deltaTime;
                if (timer.RemainingSeconds <= 0f)
                {
                    _activeTimers.RemoveAt(i);
                    _bridge?.SetExpression("happy");
                    _bridge?.SetGesture("Wave", 2.8f);
                    _eventBus?.Publish(new ReminderTriggeredEvent(timer.Id, $"Timer complete: {timer.Label}", isRecurring: false));
                    _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                        $"Timer complete: {timer.Label}",
                        "happy",
                        "Wave",
                        speakVoice: true,
                        isAmbient: false));
                }
            }
        }

        private AssistantActionExecutionResult ExecuteProposal(AssistantActionProposal proposal)
        {
            McpTaintContext taint = proposal.Taint ?? McpTaintContext.Clean;
            switch (proposal.Kind)
            {
                case AssistantActionKind.SetAlarm:
                {
                    if (_reminderController == null)
                        return new AssistantActionExecutionResult(false, "Reminder controller unavailable.", proposal.Kind);
                    string alarmTitle = proposal.Title.StartsWith("Alarm:", StringComparison.OrdinalIgnoreCase)
                        ? proposal.Title
                        : $"Alarm: {proposal.Title}";
                    CompanionReminderDto created = _reminderController.AddScheduledReminder(
                        alarmTitle,
                        proposal.DueAtMs,
                        proposal.RepeatIntervalMinutes);
                    if (created == null)
                        return new AssistantActionExecutionResult(false, "Could not schedule alarm (reminder limit reached).", proposal.Kind);

                    string undoId = _undoJournal?.RecordRecordCreation($"assistant.{proposal.Kind}", McpUndoActionKinds.CreateReminder, created.id, proposal.DetailSummary, taint)?.entryId;
                    return new AssistantActionExecutionResult(true, $"Scheduled {proposal.DetailSummary}", proposal.Kind, undoId);
                }

                case AssistantActionKind.CreateReminder:
                {
                    if (_reminderController == null)
                        return new AssistantActionExecutionResult(false, "Reminder controller unavailable.", proposal.Kind);
                    CompanionReminderDto created = _reminderController.AddScheduledReminder(
                        proposal.Title,
                        proposal.DueAtMs,
                        proposal.RepeatIntervalMinutes);
                    if (created == null)
                        return new AssistantActionExecutionResult(false, "Could not save reminder (limit reached).", proposal.Kind);

                    string undoId = _undoJournal?.RecordRecordCreation($"assistant.{proposal.Kind}", McpUndoActionKinds.CreateReminder, created.id, proposal.DetailSummary, taint)?.entryId;
                    return new AssistantActionExecutionResult(true, $"Saved reminder: {proposal.DetailSummary}", proposal.Kind, undoId);
                }

                case AssistantActionKind.SetTimer:
                {
                    if (_activeTimers.Count >= MaxActiveTimers)
                    {
                        _activeTimers.RemoveAt(0);
                    }
                    int seconds = Math.Clamp(
                        proposal.TimerSeconds,
                        PersonalAssistantActionParser.MinTimerSeconds,
                        PersonalAssistantActionParser.MaxTimerSeconds);
                    var timer = new ActiveAssistantTimer(proposal.Id, proposal.Title, seconds);
                    _activeTimers.Add(timer);
                    string undoId = _undoJournal?.RecordRecordCreation($"assistant.{proposal.Kind}", McpUndoActionKinds.StartTimer, timer.Id, proposal.DetailSummary, taint)?.entryId;
                    return new AssistantActionExecutionResult(true, $"Started {proposal.DetailSummary}", proposal.Kind, undoId);
                }

                case AssistantActionKind.AddCalendarEvent:
                {
                    DesktopSettingsDto ds = _storage?.LoadDesktopSettings();
                    string icsPath = ds != null && !string.IsNullOrWhiteSpace(ds.mcpCalendarIcsPath)
                        ? ds.mcpCalendarIcsPath.Trim()
                        : (!string.IsNullOrWhiteSpace(_defaultStorageDir)
                            ? Path.Combine(_defaultStorageDir, "assistant_calendar.ics")
                            : string.Empty);

                    FilePreWriteSnapshot preIcs = McpActionUndoJournal.CaptureFilePreWrite(icsPath, includeFullContentSnapshot: true);
                    bool ok = LocalIcsCalendarAdapter.TryAppendEvent(
                        icsPath,
                        proposal.Title,
                        proposal.EventStartLocal,
                        proposal.EventDurationMinutes,
                        proposal.EventLocation,
                        DateTimeOffset.FromUnixTimeMilliseconds(_clock.UtcNowMs).UtcDateTime,
                        out string summary,
                        out string error);
                    if (!ok)
                        return new AssistantActionExecutionResult(false, error, proposal.Kind);

                    string undoId = _undoJournal?.RecordFileWrite($"assistant.{proposal.Kind}", McpUndoActionKinds.AppendCalendarIcs, preIcs, summary, proposal.Title, taint)?.entryId;
                    return new AssistantActionExecutionResult(true, summary, proposal.Kind, undoId);
                }

                case AssistantActionKind.SaveQuickNote:
                {
                    long nowMs = _clock.UtcNowMs;
                    QuickNoteDto savedVaultNote = _storage?.UpsertQuickNote(new QuickNoteDto
                    {
                        id = Guid.NewGuid().ToString("N"),
                        title = proposal.Title,
                        body = proposal.NoteBody,
                        createdAtMs = nowMs,
                        updatedAtMs = nowMs,
                        deleted = false,
                        pinned = false
                    });

                    DesktopSettingsDto ds = _storage?.LoadDesktopSettings();
                    string notesDir = ds != null && !string.IsNullOrWhiteSpace(ds.mcpStudyNotesDir)
                        ? ds.mcpStudyNotesDir.Trim()
                        : (!string.IsNullOrWhiteSpace(_defaultStorageDir)
                            ? Path.Combine(_defaultStorageDir, "QuickNotes")
                            : string.Empty);

                    if (!string.IsNullOrWhiteSpace(notesDir) &&
                        !Directory.Exists(notesDir) &&
                        !JoyfulPascal.Miyuki.Core.PathSecurityHelper.IsUncOrDevicePath(notesDir) &&
                        !notesDir.Contains("..", StringComparison.Ordinal))
                    {
                        try
                        {
                            Directory.CreateDirectory(notesDir);
                        }
                        catch (Exception ex)
                        {
                            if (savedVaultNote != null)
                            {
                                string vUndoId = _undoJournal?.RecordRecordCreation($"assistant.{proposal.Kind}", McpUndoActionKinds.SaveQuickNote, savedVaultNote.id, savedVaultNote.title, taint)?.entryId;
                                return new AssistantActionExecutionResult(true, $"Saved quick note to encrypted vault: {savedVaultNote.title}", proposal.Kind, vUndoId);
                            }
                            return new AssistantActionExecutionResult(false, $"Could not prepare QuickNotes folder: {ex.Message}", proposal.Kind);
                        }
                    }

                    string noteLine = string.IsNullOrWhiteSpace(proposal.Title)
                        ? proposal.NoteBody
                        : $"{proposal.Title}: {proposal.NoteBody}";
                    FilePreWriteSnapshot preNote = LocalStudyNotesAdapter.TryResolveSafeNotePath(notesDir, "quick_notes.md", out string fullNotePath, out _)
                        ? McpActionUndoJournal.CaptureFilePreWrite(fullNotePath, includeFullContentSnapshot: false)
                        : null;
                    bool ok = LocalStudyNotesAdapter.TryAppendNote(
                        notesDir,
                        "quick_notes.md",
                        noteLine,
                        _clock.LocalNow,
                        out string summary,
                        out string error);
                    if (ok)
                    {
                        string undoId = preNote != null
                            ? _undoJournal?.RecordFileWrite($"assistant.{proposal.Kind}", McpUndoActionKinds.SaveQuickNote, preNote, summary, noteLine, taint, recordId: savedVaultNote?.id)?.entryId
                            : (savedVaultNote != null
                                ? _undoJournal?.RecordRecordCreation($"assistant.{proposal.Kind}", McpUndoActionKinds.SaveQuickNote, savedVaultNote.id, summary, taint)?.entryId
                                : null);
                        return new AssistantActionExecutionResult(true, summary, proposal.Kind, undoId);
                    }
                    if (savedVaultNote != null)
                    {
                        string vUndoId = _undoJournal?.RecordRecordCreation($"assistant.{proposal.Kind}", McpUndoActionKinds.SaveQuickNote, savedVaultNote.id, savedVaultNote.title, taint)?.entryId;
                        return new AssistantActionExecutionResult(true, $"Saved quick note to encrypted vault: {savedVaultNote.title}", proposal.Kind, vUndoId);
                    }
                    return new AssistantActionExecutionResult(false, error, proposal.Kind);
                }

                default:
                    return new AssistantActionExecutionResult(false, "Unsupported assistant action.", proposal.Kind);
            }
        }

        private void RecordAudit(AssistantActionProposal proposal, string decision, string summary)
        {
            if (_storage == null || proposal == null) return;
            McpTaintContext taint = proposal.Taint ?? McpTaintContext.Clean;
            _storage.AppendMcpAuditEntry(new McpAuditEntryDto
            {
                timestampMs = _clock.UtcNowMs,
                toolName = $"assistant.{proposal.Kind}",
                scope = "ReadWrite",
                decision = decision,
                summary = PersonalAssistantActionParser.SanitizeSingleLine(summary, 240),
                taintLabel = taint.ToAuditLabel(),
                taintProvenance = taint.IsTainted ? taint.ProvenanceSummary : string.Empty
            });
        }
    }
}
