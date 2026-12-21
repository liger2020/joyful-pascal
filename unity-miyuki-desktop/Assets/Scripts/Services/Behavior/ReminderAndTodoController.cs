using System;
using System.Collections.Generic;
using System.Text;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;

namespace JoyfulPascal.Desktop.Behavior
{
    /// <summary>
    /// Feature #3: Manages persistent micro to-do items and local timed/recurring wellness
    /// reminders, deferring reminder triggers cleanly during Fullscreen DND or Pomodoro FocusWork.
    /// </summary>
    public sealed class ReminderAndTodoController : ICompanionModule
    {
        public const int MaxTodos = CompanionBackupSerializer.MaxTodos;
        public const int MaxReminders = CompanionBackupSerializer.MaxReminders;
        public const int MaxLocalReminders = CompanionBackupSerializer.MaxLocalReminders;
        private const int MaxTitleLength = 200;
        private const int MaxRepeatIntervalMinutes = 10080;

        private readonly ICompanionStorage _injectedStorage;

        private ISystemClock _clock;
        private ICompanionStorage _storage;
        private CompanionEventBus _eventBus;
        private MiyukiUnityBridge _bridge;
        private TasksAndRemindersStateDto _state = new TasksAndRemindersStateDto();
        private bool _initialized;
        private bool _isPublishingSelf;

        public string ModuleId => nameof(ReminderAndTodoController);
        public bool IsSuppressedByFullscreenDnd { get; private set; }
        public bool IsFocusWorkActive { get; private set; }
        public IReadOnlyList<TodoItemDto> Todos => _state.todos;
        public IReadOnlyList<CompanionReminderDto> Reminders => BuildActiveRemindersView();

        public ReminderAndTodoController(ICompanionStorage storage = null)
        {
            _injectedStorage = storage;
        }

        public void Initialize(CompanionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));

            _clock = context.Clock;
            _eventBus = context.EventBus;
            _bridge = context.Bridge;
            _storage = _injectedStorage ?? (context.TryGetService(out ICompanionStorage storage) ? storage : null);

            ReloadFromStorage();

            _eventBus.Subscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
            _eventBus.Subscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
            _eventBus.Subscribe<TasksAndRemindersUpdatedEvent>(HandleTasksAndRemindersUpdated);
            _initialized = true;
        }

        public void Tick(float deltaTime)
        {
            if (!_initialized || _clock == null) return;
            if (IsSuppressedByFullscreenDnd || IsFocusWorkActive) return;
            if (_state.reminders == null || _state.reminders.Count == 0) return;

            long nowMs = _clock.UtcNowMs;
            List<CompanionReminderDto> dueReminders = null;

            for (int i = 0; i < _state.reminders.Count; i++)
            {
                CompanionReminderDto r = _state.reminders[i];
                if (r == null || r.deleted || !r.enabled || r.dueAtMs > nowMs) continue;

                dueReminders ??= new List<CompanionReminderDto>(2);
                dueReminders.Add(r);
            }

            if (dueReminders == null || dueReminders.Count == 0)
            {
                return;
            }

            for (int i = 0; i < dueReminders.Count; i++)
            {
                CompanionReminderDto r = dueReminders[i];
                if (r.repeatIntervalMinutes > 0)
                {
                    r.dueAtMs = nowMs + (long)r.repeatIntervalMinutes * 60_000L;
                }
                else
                {
                    r.enabled = false;
                }
                r.updatedAtMs = nowMs;
            }

            PersistAndPublish();

            for (int i = 0; i < dueReminders.Count; i++)
            {
                CompanionReminderDto r = dueReminders[i];
                bool isRecurring = r.repeatIntervalMinutes > 0;
                _bridge?.SetExpression("happy");
                _bridge?.SetGesture("Wave", 2.8f);
                _eventBus?.Publish(new ReminderTriggeredEvent(r.id, r.title, isRecurring));
                _eventBus?.Publish(new CompanionSpeechRequestedEvent(
                    $"Reminder: {r.title}",
                    emotion: "happy",
                    gesture: "Wave",
                    speakVoice: true,
                    isAmbient: true));
            }
        }

        public void Shutdown()
        {
            if (!_initialized) return;
            _initialized = false;

            if (_eventBus != null)
            {
                _eventBus.Unsubscribe<FullscreenDndChangedEvent>(HandleFullscreenDndChanged);
                _eventBus.Unsubscribe<PomodoroPhaseChangedEvent>(HandlePomodoroPhaseChanged);
                _eventBus.Unsubscribe<TasksAndRemindersUpdatedEvent>(HandleTasksAndRemindersUpdated);
            }
        }

        /// <summary>
        /// Reloads tasks and reminders from persistent storage.
        /// </summary>
        public void ReloadFromStorage()
        {
            TasksAndRemindersStateDto loaded = _storage != null
                ? _storage.LoadTasksAndReminders()
                : new TasksAndRemindersStateDto();
            _state = CompanionBackupSerializer.SanitizeTasksAndReminders(loaded, MaxLocalReminders);
        }

        public TodoItemDto AddTodo(string title)
        {
            if (_state.todos.Count >= MaxTodos) return null;

            string cleanTitle = SanitizeTitle(title);
            if (cleanTitle.Length == 0) return null;

            var item = new TodoItemDto
            {
                id = Guid.NewGuid().ToString("N"),
                title = cleanTitle,
                completed = false,
                createdAtMs = _clock != null ? _clock.UtcNowMs : 0L
            };

            _state.todos.Add(item);
            PersistAndPublish();
            return item.Clone();
        }

        public bool ToggleTodo(string id)
        {
            TodoItemDto item = FindTodo(id);
            if (item == null) return false;

            item.completed = !item.completed;
            PersistAndPublish();
            return true;
        }

        public bool DeleteTodo(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;

            for (int i = 0; i < _state.todos.Count; i++)
            {
                if (string.Equals(_state.todos[i].id, id, StringComparison.Ordinal))
                {
                    _state.todos.RemoveAt(i);
                    PersistAndPublish();
                    return true;
                }
            }

            return false;
        }

        public CompanionReminderDto AddOneOffReminder(string title, int delayMinutes)
        {
            if (CountActiveReminders() >= MaxLocalReminders) return null;

            string cleanTitle = SanitizeTitle(title);
            if (cleanTitle.Length == 0) return null;

            long nowMs = _clock != null ? _clock.UtcNowMs : 0L;
            long delayMs = (long)Math.Clamp(delayMinutes, 0, MaxRepeatIntervalMinutes) * 60_000L;

            var item = new CompanionReminderDto
            {
                id = Guid.NewGuid().ToString("N"),
                title = cleanTitle,
                dueAtMs = nowMs + delayMs,
                repeatIntervalMinutes = 0,
                enabled = true,
                updatedAtMs = nowMs,
                deleted = false
            };

            _state.reminders.Add(item);
            PersistAndPublish();
            return item.Clone();
        }

        public CompanionReminderDto AddScheduledReminder(string title, long dueAtMs, int repeatIntervalMinutes = 0)
        {
            if (CountActiveReminders() >= MaxLocalReminders) return null;

            string cleanTitle = SanitizeTitle(title);
            if (cleanTitle.Length == 0) return null;

            long nowMs = _clock != null ? _clock.UtcNowMs : 0L;
            long safeDueMs = dueAtMs > 0L ? dueAtMs : nowMs + 15L * 60_000L;
            int safeRepeat = Math.Clamp(repeatIntervalMinutes, 0, MaxRepeatIntervalMinutes);

            var item = new CompanionReminderDto
            {
                id = Guid.NewGuid().ToString("N"),
                title = cleanTitle,
                dueAtMs = safeDueMs,
                repeatIntervalMinutes = safeRepeat,
                enabled = true,
                updatedAtMs = nowMs,
                deleted = false
            };

            _state.reminders.Add(item);
            PersistAndPublish();
            return item.Clone();
        }

        public CompanionReminderDto SetRecurringWellnessReminder(
            string id,
            string title,
            int repeatIntervalMinutes,
            bool enabled)
        {
            string cleanTitle = SanitizeTitle(title);
            if (cleanTitle.Length == 0) return null;

            int safeInterval = Math.Clamp(repeatIntervalMinutes, 1, MaxRepeatIntervalMinutes);
            long nowMs = _clock != null ? _clock.UtcNowMs : 0L;
            long nextDue = nowMs + (long)safeInterval * 60_000L;

            CompanionReminderDto existing = !string.IsNullOrWhiteSpace(id) ? FindReminder(id.Trim(), includeDeleted: true) : null;
            if (existing != null)
            {
                existing.title = cleanTitle;
                existing.repeatIntervalMinutes = safeInterval;
                existing.enabled = enabled;
                existing.dueAtMs = nextDue;
                existing.deleted = false;
                existing.updatedAtMs = nowMs;
                PersistAndPublish();
                return existing.Clone();
            }

            if (CountActiveReminders() >= MaxLocalReminders) return null;

            var created = new CompanionReminderDto
            {
                id = !string.IsNullOrWhiteSpace(id) ? id.Trim() : Guid.NewGuid().ToString("N"),
                title = cleanTitle,
                dueAtMs = nextDue,
                repeatIntervalMinutes = safeInterval,
                enabled = enabled,
                updatedAtMs = nowMs,
                deleted = false
            };

            _state.reminders.Add(created);
            PersistAndPublish();
            return created.Clone();
        }

        public bool ToggleReminder(string id, bool enabled)
        {
            CompanionReminderDto item = FindReminder(id);
            if (item == null) return false;

            item.enabled = enabled;
            long nowMs = _clock != null ? _clock.UtcNowMs : 0L;
            if (enabled && item.dueAtMs <= nowMs)
            {
                int mins = Math.Max(1, item.repeatIntervalMinutes);
                item.dueAtMs = nowMs + (long)mins * 60_000L;
            }
            item.updatedAtMs = nowMs;

            PersistAndPublish();
            return true;
        }

        public bool SnoozeReminder(string id, int snoozeMinutes = 5)
        {
            CompanionReminderDto item = FindReminder(id);
            if (item == null) return false;

            long nowMs = _clock != null ? _clock.UtcNowMs : 0L;
            int safeMins = Math.Clamp(snoozeMinutes, 1, MaxRepeatIntervalMinutes);
            item.dueAtMs = nowMs + (long)safeMins * 60_000L;
            item.enabled = true;
            item.updatedAtMs = nowMs;
            PersistAndPublish();
            return true;
        }

        public bool DismissReminder(string id)
        {
            CompanionReminderDto item = FindReminder(id);
            if (item == null) return false;

            long nowMs = _clock != null ? _clock.UtcNowMs : 0L;
            if (item.repeatIntervalMinutes > 0)
            {
                item.dueAtMs = nowMs + (long)item.repeatIntervalMinutes * 60_000L;
            }
            else
            {
                item.enabled = false;
            }
            item.updatedAtMs = nowMs;

            PersistAndPublish();
            return true;
        }

        public bool DeleteReminder(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;

            long nowMs = _clock != null ? _clock.UtcNowMs : 0L;
            for (int i = 0; i < _state.reminders.Count; i++)
            {
                CompanionReminderDto r = _state.reminders[i];
                if (r != null && !r.deleted && string.Equals(r.id, id, StringComparison.Ordinal))
                {
                    r.deleted = true;
                    r.enabled = false;
                    r.updatedAtMs = Math.Max(nowMs, r.updatedAtMs + 1L);
                    PersistAndPublish();
                    return true;
                }
            }

            return false;
        }

        private TodoItemDto FindTodo(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            for (int i = 0; i < _state.todos.Count; i++)
            {
                if (string.Equals(_state.todos[i].id, id, StringComparison.Ordinal))
                {
                    return _state.todos[i];
                }
            }
            return null;
        }

        private CompanionReminderDto FindReminder(string id, bool includeDeleted = false)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            for (int i = 0; i < _state.reminders.Count; i++)
            {
                CompanionReminderDto r = _state.reminders[i];
                if (r == null || (!includeDeleted && r.deleted)) continue;
                if (string.Equals(r.id, id, StringComparison.Ordinal))
                {
                    return r;
                }
            }
            return null;
        }

        private int CountActiveReminders()
        {
            int count = 0;
            for (int i = 0; i < _state.reminders.Count; i++)
            {
                if (_state.reminders[i] != null && !_state.reminders[i].deleted) count++;
            }
            return count;
        }

        private IReadOnlyList<CompanionReminderDto> BuildActiveRemindersView()
        {
            var active = new List<CompanionReminderDto>(_state.reminders.Count);
            for (int i = 0; i < _state.reminders.Count; i++)
            {
                CompanionReminderDto r = _state.reminders[i];
                if (r != null && !r.deleted) active.Add(r);
            }
            return active;
        }

        private void PersistAndPublish()
        {
            _isPublishingSelf = true;
            try
            {
                _storage?.SaveTasksAndReminders(_state);
                _eventBus?.Publish(new TasksAndRemindersUpdatedEvent(_state.Clone()));
            }
            finally
            {
                _isPublishingSelf = false;
            }
        }

        private void HandleTasksAndRemindersUpdated(TasksAndRemindersUpdatedEvent evt)
        {
            if (_isPublishingSelf) return;
            if (evt.State != null)
            {
                _state = CompanionBackupSerializer.SanitizeTasksAndReminders(evt.State, MaxLocalReminders);
            }
            else
            {
                ReloadFromStorage();
            }
        }

        private static string SanitizeTitle(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

            var sb = new StringBuilder(Math.Min(raw.Length, MaxTitleLength));
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                if (ch < 0x20 || ch == 0x7F) continue;
                sb.Append(ch);
                if (sb.Length >= MaxTitleLength) break;
            }

            return sb.ToString().Trim();
        }

        private void HandleFullscreenDndChanged(FullscreenDndChangedEvent evt)
        {
            IsSuppressedByFullscreenDnd = evt.IsSuppressed;
        }

        private void HandlePomodoroPhaseChanged(PomodoroPhaseChangedEvent evt)
        {
            IsFocusWorkActive = evt.Phase == PomodoroPhase.FocusWork;
        }
    }
}
