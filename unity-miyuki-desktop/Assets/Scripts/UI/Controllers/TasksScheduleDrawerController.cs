using System;
using System.Collections.Generic;
using System.Globalization;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    /// <summary>
    /// Controls the Tasks &amp; Reminders Popover, Studio Pomodoro Ring, Calendar, To-Do list, and 7-day Focus Heatmap.
    /// </summary>
    internal sealed class TasksScheduleDrawerController : IDrawerController
    {
        private const string HydrationReminderId = "hydration_wellness_45m";

        private DesktopUiControllerContext _ctx;
        private bool _isRebuildingTasks;
        private string _activeTriggeredReminderId = string.Empty;
        private DateTime _displayedCalendarMonth;
        private int _selectedCalendarDay;
        private int _lastPomodoroCompletedCycles;
        private int _lastDisplayedPomoSeconds = -1;
        private PomodoroPhase _lastDisplayedPomoPhase = PomodoroPhase.Idle;
        private bool _lastDisplayedPomoPaused;

        private DateTime LocalNow => _ctx?.CompanionContext?.Clock != null ? _ctx.CompanionContext.Clock.LocalNow : DateTime.Now;

        public ActiveDrawer DrawerKind => ActiveDrawer.Tasks;
        public GameObject RootObject => _ctx?.View?.TasksPopoverRoot;

        /// <summary>
        /// Binds Tasks popover, Studio Pomodoro card, and Schedule modal controls.
        /// </summary>
        public void Bind(DesktopUiControllerContext context)
        {
            _ctx = context;
            DesktopUiView view = _ctx.View;
            if (view == null) return;

            DateTime now = LocalNow;
            _displayedCalendarMonth = new DateTime(now.Year, now.Month, 1);
            _selectedCalendarDay = now.Day;
            _lastPomodoroCompletedCycles = _ctx.PomodoroController != null ? _ctx.PomodoroController.CompletedFocusCycles : 0;

            view.DockPomoButton?.onClick.AddListener(() => _ctx.PomodoroController?.ToggleStartPause());

            // Tasks & Reminders Popover
            view.TasksCloseButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.None));
            view.PomodoroStartPauseButton?.onClick.AddListener(() => _ctx.PomodoroController?.ToggleStartPause());
            view.PomodoroSkipButton?.onClick.AddListener(() => _ctx.PomodoroController?.SkipPhase());
            view.PomodoroResetButton?.onClick.AddListener(() => _ctx.PomodoroController?.Reset());
            view.ActiveReminderSnoozeButton?.onClick.AddListener(OnSnoozeActiveReminder);
            view.ActiveReminderDismissButton?.onClick.AddListener(OnDismissActiveReminder);
            view.TodoAddButton?.onClick.AddListener(() => AddTodoFromField(view.TodoInputField));
            view.TodoInputField?.onSubmit.AddListener(_ => AddTodoFromField(view.TodoInputField));
            view.Reminder15Button?.onClick.AddListener(() => OnQuickReminderClicked(15));
            view.Reminder30Button?.onClick.AddListener(() => OnQuickReminderClicked(30));
            view.HydrationToggle?.onValueChanged.AddListener(OnHydrationToggleChanged);

            // Top-Left Frosted Pomodoro Ring controls
            view.StudioPomoPlayPauseButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); _ctx.PomodoroController?.ToggleStartPause(); });
            view.StudioPomoResetButton?.onClick.AddListener(() => { _ctx.ResetPointerIdle(); _ctx.PomodoroController?.Reset(); });
            view.StudioPomoSettingsToggleButton?.onClick.AddListener(() =>
            {
                _ctx.ResetPointerIdle();
                if (view.StudioPomoSettingsPanel != null)
                {
                    view.StudioPomoSettingsPanel.SetActive(!view.StudioPomoSettingsPanel.activeSelf);
                    view.RefreshStudioTopLeftLayout();
                }
            });
            view.StudioPomoWorkMinusButton?.onClick.AddListener(() => AdjustPomodoroMinutes(workDelta: -1));
            view.StudioPomoWorkPlusButton?.onClick.AddListener(() => AdjustPomodoroMinutes(workDelta: 1));
            view.StudioPomoBreakMinusButton?.onClick.AddListener(() => AdjustPomodoroMinutes(shortDelta: -1));
            view.StudioPomoBreakPlusButton?.onClick.AddListener(() => AdjustPomodoroMinutes(shortDelta: 1));
            view.StudioPomoLoopMinusButton?.onClick.AddListener(() => AdjustPomodoroCycles(-1));
            view.StudioPomoLoopPlusButton?.onClick.AddListener(() => AdjustPomodoroCycles(1));

            // Schedule & To-Do Modal
            view.ScheduleCloseButton?.onClick.AddListener(() => _ctx.SetActiveDrawer(ActiveDrawer.None));
            view.ScheduleMcpButton?.onClick.AddListener(() => _ctx.ToggleDrawer(ActiveDrawer.McpBridge));
            view.SchedulePrevMonthButton?.onClick.AddListener(() => ShiftCalendarMonth(-1));
            view.ScheduleNextMonthButton?.onClick.AddListener(() => ShiftCalendarMonth(1));
            view.ScheduleTodoAddButton?.onClick.AddListener(() => AddTodoFromField(view.ScheduleTodoInput));
            view.ScheduleTodoInput?.onSubmit.AddListener(_ => AddTodoFromField(view.ScheduleTodoInput));
            view.ScheduleReminder15Button?.onClick.AddListener(() => _ctx.ReminderController?.AddOneOffReminder("Focus stretch break", 15));
        }

        /// <summary>
        /// Refreshes tasks &amp; reminders and plays open spring choreography when Tasks becomes active.
        /// </summary>
        public void OnActivated()
        {
            RebuildTasksAndReminders();
            _ctx?.View?.TasksPopoverRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        /// <summary>
        /// Refreshes schedule stats, weekly heatmap, calendar grid, and to-dos when Schedule becomes active.
        /// </summary>
        public void OnScheduleActivated()
        {
            UpdateScheduleStatsText();
            RebuildWeeklyHeatmap();
            RebuildCalendarGrid();
            RebuildScheduleTodoList();
            _ctx?.View?.ScheduleModalRoot?.GetComponent<UiSpringPanel>()?.PlayOpen(immediate: false);
        }

        /// <summary>
        /// Synchronizes Studio Pomodoro inline counters, schedule stats, and the 7-day heatmap without rebuilding the calendar or to-do DOM.
        /// </summary>
        public void SyncStudioInlineValues()
        {
            DesktopUiView view = _ctx?.View;
            DesktopSettingsDto ds = _ctx?.DesktopSettings;
            if (view != null && ds != null)
            {
                if (view.StudioPomoWorkValueText != null) view.StudioPomoWorkValueText.text = ds.pomodoroWorkMinutes.ToString();
                if (view.StudioPomoBreakValueText != null) view.StudioPomoBreakValueText.text = ds.pomodoroShortBreakMinutes.ToString();
                if (view.StudioPomoLoopValueText != null)
                {
                    int loops = ds.pomodoroCyclesBeforeLongBreak > 0 ? ds.pomodoroCyclesBeforeLongBreak : 4;
                    view.StudioPomoLoopValueText.text = loops.ToString();
                }
            }
            UpdateScheduleStatsText();
            RebuildWeeklyHeatmap();
        }

        /// <summary>
        /// Synchronizes Pomodoro inline values, schedule stats, weekly heatmap, calendar grid, and to-do lists.
        /// </summary>
        public void SyncFromState()
        {
            SyncStudioInlineValues();
            RebuildCalendarGrid();
            RebuildTasksAndReminders();
            UpdatePomodoroLabels(force: true);
        }

        /// <summary>
        /// Updates Pomodoro clock &amp; ring labels when the remaining second or phase changes.
        /// </summary>
        public void Tick(float dt) => UpdatePomodoroLabels(force: false);

        public void Dispose() { }

        public void HandleTasksUpdated(TasksAndRemindersUpdatedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            RebuildTasksAndReminders();
        }

        public void HandleReminderTriggered(ReminderTriggeredEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            _activeTriggeredReminderId = evt.ReminderId;
            if (_ctx.View.ActiveReminderBanner != null)
            {
                _ctx.View.ActiveReminderTitleText.text = $"Reminder: {evt.Title}";
                _ctx.View.ActiveReminderBanner.SetActive(true);
            }
        }

        public void HandlePomodoroSettingsUpdated(PomodoroSettingsUpdatedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            UpdatePomodoroLabels(force: true);
        }

        public void HandlePomodoroPhaseChanged(PomodoroPhaseChangedEvent evt)
        {
            if (_ctx == null || _ctx.IsShutdown || _ctx.View == null) return;
            RecordFocusCycleCompletionIfNeeded(evt);
            UpdatePomodoroLabels(force: true);
        }

        public void AdjustPomodoroMinutes(int workDelta = 0, int shortDelta = 0, int longDelta = 0)
        {
            DesktopSettingsDto ds = _ctx?.DesktopSettings;
            if (ds == null) return;
            ds.pomodoroWorkMinutes = Math.Clamp(ds.pomodoroWorkMinutes + workDelta, 1, 120);
            ds.pomodoroShortBreakMinutes = Math.Clamp(ds.pomodoroShortBreakMinutes + shortDelta, 1, 120);
            ds.pomodoroLongBreakMinutes = Math.Clamp(ds.pomodoroLongBreakMinutes + longDelta, 1, 120);
            _ctx.SaveDesktopSettings();
            _ctx.PomodoroController?.Configure(
                ds.pomodoroWorkMinutes,
                ds.pomodoroShortBreakMinutes,
                ds.pomodoroLongBreakMinutes,
                ds.pomodoroCyclesBeforeLongBreak > 0 ? ds.pomodoroCyclesBeforeLongBreak : 4);
            _ctx.SyncSettingsControlsFromDto();
            UpdatePomodoroLabels(force: true);
        }

        public void UpdatePomodoroLabels(bool force)
        {
            DesktopUiView view = _ctx?.View;
            PomodoroFocusController pomo = _ctx?.PomodoroController;
            if (view == null || pomo == null) return;

            PomodoroPhase phase = pomo.CurrentPhase;
            bool paused = pomo.IsPaused;
            int totalSeconds = phase == PomodoroPhase.Idle
                ? pomo.WorkMinutes * 60
                : Mathf.Max(0, Mathf.CeilToInt(pomo.RemainingSeconds));

            if (!force && phase == _lastDisplayedPomoPhase && paused == _lastDisplayedPomoPaused && totalSeconds == _lastDisplayedPomoSeconds) return;

            _lastDisplayedPomoPhase = phase;
            _lastDisplayedPomoPaused = paused;
            _lastDisplayedPomoSeconds = totalSeconds;

            int mins = totalSeconds / 60;
            int secs = totalSeconds % 60;
            string clockStr = $"{mins:00}:{secs:00}";

            string prefix = phase switch
            {
                PomodoroPhase.FocusWork => paused ? "Pause" : "Work",
                PomodoroPhase.ShortBreak => "Break",
                PomodoroPhase.LongBreak => "Rest",
                _ => "Pomo"
            };

            if (view.DockPomoLabel != null) view.DockPomoLabel.text = $"{prefix} {clockStr}";
            if (view.PomodoroStatusText != null)
            {
                string phaseTitle = phase switch
                {
                    PomodoroPhase.FocusWork => paused ? "Paused" : "Focus",
                    PomodoroPhase.ShortBreak => "Short Break",
                    PomodoroPhase.LongBreak => "Long Break",
                    _ => "Idle"
                };
                view.PomodoroStatusText.text = $"Pomodoro {phaseTitle} • {clockStr}";
            }
            if (view.PomodoroStartPauseLabel != null) view.PomodoroStartPauseLabel.text = phase == PomodoroPhase.Idle || paused ? "Start" : "Pause";

            UpdateStudioPomodoroRing(phase, paused, totalSeconds, clockStr);
        }

        public void RebuildTasksAndReminders()
        {
            DesktopUiView view = _ctx?.View;
            ReminderAndTodoController remCtrl = _ctx?.ReminderController;
            if (view == null || remCtrl == null || _ctx.Theme == null || _isRebuildingTasks) return;

            _isRebuildingTasks = true;
            try
            {
                DesktopUiControllerContext.ClearChildren(view.TodosListContent);
                IReadOnlyList<TodoItemDto> todos = remCtrl.Todos;
                if (todos.Count == 0) DesktopUiTheme.CreateText("EmptyTodo", view.TodosListContent, _ctx.Theme, "No tasks yet.", 11f, DesktopUiTheme.TextMuted);
                else PopulateTodoRows(view.TodosListContent, "Todo", todos, 26f, 24f, remCtrl);

                DesktopUiControllerContext.ClearChildren(view.RemindersListContent);
                bool hydrationActive = false;
                IReadOnlyList<CompanionReminderDto> reminders = remCtrl.Reminders;
                for (int i = 0; i < reminders.Count; i++)
                {
                    CompanionReminderDto rem = reminders[i];
                    if (string.Equals(rem.id, HydrationReminderId, StringComparison.Ordinal)) hydrationActive = rem.enabled;

                    RectTransform row = DesktopUiTheme.CreateRow($"Rem_{i}", view.RemindersListContent, 4f, 26f);
                    string suffix = rem.repeatIntervalMinutes > 0 ? $" (every {rem.repeatIntervalMinutes}m)" : string.Empty;
                    bool currentEnabled = rem.enabled;
                    Toggle tgl = DesktopUiTheme.CreateToggle("Enable", row, _ctx.Theme, rem.title + suffix, 11, currentEnabled);
                    string remId = rem.id;
                    tgl.onValueChanged.AddListener(val =>
                    {
                        if (_ctx.SuppressUiEvents || _isRebuildingTasks || val == currentEnabled) return;
                        remCtrl.ToggleReminder(remId, val);
                    });
                    Button del = DesktopUiTheme.CreateButton("Del", row, _ctx.Theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 10, 24f, 22f, true, out _);
                    del.onClick.AddListener(() => remCtrl.DeleteReminder(remId));
                }

                bool prevSuppress = _ctx.SuppressUiEvents;
                _ctx.SuppressUiEvents = true;
                try { view.HydrationToggle?.SetIsOnWithoutNotify(hydrationActive); }
                finally { _ctx.SuppressUiEvents = prevSuppress; }

                RebuildScheduleTodoList();
            }
            finally
            {
                _isRebuildingTasks = false;
            }
        }

        public void RebuildWeeklyHeatmap()
        {
            DesktopUiView view = _ctx?.View;
            DesktopSettingsDto ds = _ctx?.DesktopSettings;
            if (view == null || ds == null) return;

            DateTime today = LocalNow;
            WeeklyFocusHeatmapSummary summary = FocusAnalyticsUtility.BuildWeeklyHeatmap(ds.dailyFocusHistory, today);

            if (view.ScheduleHeatmapStatsText != null)
            {
                view.ScheduleHeatmapStatsText.text =
                    $"7-Day Focus: {summary.WeeklyTotalMinutes}m ({summary.WeeklyTotalSessions} sessions)  •  Streak: {summary.CurrentStreakDays}d";
            }

            if (view.ScheduleHeatmapDayBgs != null && view.ScheduleHeatmapDayLabels != null)
            {
                int count = Math.Min(summary.Days.Count, Math.Min(view.ScheduleHeatmapDayBgs.Count, view.ScheduleHeatmapDayLabels.Count));
                for (int i = 0; i < count; i++)
                {
                    WeeklyFocusDaySummary day = summary.Days[i];
                    Image bg = view.ScheduleHeatmapDayBgs[i];
                    TextMeshProUGUI lbl = view.ScheduleHeatmapDayLabels[i];
                    if (bg != null) bg.color = ResolveHeatmapTierColor(day.IntensityTier);
                    if (lbl != null)
                    {
                        lbl.text = day.FocusMinutes > 0 ? $"{day.ShortDayLabel}\n{day.FocusMinutes}m" : day.ShortDayLabel;
                        lbl.color = day.IntensityTier >= 2 ? DesktopUiTheme.TextPrimary : DesktopUiTheme.TextMuted;
                    }
                }
            }
        }

        private void PopulateTodoRows(RectTransform parent, string prefix, IReadOnlyList<TodoItemDto> todos, float rowHeight, float delWidth, ReminderAndTodoController remCtrl)
        {
            for (int i = 0; i < todos.Count; i++)
            {
                TodoItemDto todo = todos[i];
                RectTransform row = DesktopUiTheme.CreateRow($"{prefix}_{i}", parent, 4f, rowHeight);
                bool currentCompleted = todo.completed;
                Toggle tgl = DesktopUiTheme.CreateToggle("Done", row, _ctx.Theme, todo.title, 11f, currentCompleted);
                var tglLabel = tgl.GetComponentInChildren<TextMeshProUGUI>();
                if (tglLabel != null) tglLabel.color = currentCompleted ? DesktopUiTheme.TextMuted : DesktopUiTheme.TextPrimary;
                string todoId = todo.id;
                tgl.onValueChanged.AddListener(val =>
                {
                    if (_ctx.SuppressUiEvents || _isRebuildingTasks || val == currentCompleted) return;
                    remCtrl.ToggleTodo(todoId);
                });
                Button del = DesktopUiTheme.CreateButton("Del", row, _ctx.Theme, "x", DesktopUiTheme.ButtonBg, DesktopUiTheme.AccentDanger, 10f, delWidth, 22f, true, out _);
                del.onClick.AddListener(() => remCtrl.DeleteTodo(todoId));
            }
        }

        private void RebuildScheduleTodoList()
        {
            DesktopUiView view = _ctx?.View;
            ReminderAndTodoController remCtrl = _ctx?.ReminderController;
            if (view?.ScheduleTodosContent == null || remCtrl == null || _ctx.Theme == null) return;
            DesktopUiControllerContext.ClearChildren(view.ScheduleTodosContent);

            IReadOnlyList<TodoItemDto> todos = remCtrl.Todos;
            if (todos.Count == 0)
            {
                DesktopUiTheme.CreateText("EmptyScheduleTodo", view.ScheduleTodosContent, _ctx.Theme, "No tasks yet — add one above!", 11f, DesktopUiTheme.TextMuted);
                return;
            }

            PopulateTodoRows(view.ScheduleTodosContent, "SchedTodo", todos, 24f, 22f, remCtrl);
        }

        private void UpdateScheduleStatsText()
        {
            DesktopUiView view = _ctx?.View;
            DesktopSettingsDto ds = _ctx?.DesktopSettings;
            if (view?.ScheduleFocusStatsText == null || ds == null) return;

            string todayIso = LocalNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            int todayMin = string.Equals(ds.lastFocusDateIso, todayIso, StringComparison.Ordinal) ? ds.todayFocusMinutes : 0;
            int totalMin = Math.Max(0, ds.totalFocusMinutes);
            int totalH = totalMin / 60;
            int remM = totalMin % 60;
            string totalStr = totalH > 0 ? $"{totalH}h {remM}m" : $"{totalMin}m";
            view.ScheduleFocusStatsText.text = $"Today: {todayMin}m  •  Total: {totalStr}  •  {ds.totalFocusSessions} cycles";
        }

        private void RebuildCalendarGrid()
        {
            DesktopUiView view = _ctx?.View;
            if (view?.ScheduleDayButtons == null || view.ScheduleDayButtons.Count < 42) return;
            if (_displayedCalendarMonth == default)
            {
                DateTime nowInit = LocalNow;
                _displayedCalendarMonth = new DateTime(nowInit.Year, nowInit.Month, 1);
                _selectedCalendarDay = nowInit.Day;
            }

            if (view.ScheduleMonthTitleText != null) view.ScheduleMonthTitleText.text = _displayedCalendarMonth.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

            DateTime today = LocalNow;
            int daysInMonth = DateTime.DaysInMonth(_displayedCalendarMonth.Year, _displayedCalendarMonth.Month);
            int mondayOffset = ((int)_displayedCalendarMonth.DayOfWeek + 6) % 7;

            for (int cell = 0; cell < 42; cell++)
            {
                Button btn = view.ScheduleDayButtons[cell];
                TextMeshProUGUI lbl = view.ScheduleDayLabels[cell];
                Image bg = view.ScheduleDayBgs[cell];
                int dayNum = cell - mondayOffset + 1;

                btn.onClick.RemoveAllListeners();
                if (dayNum < 1 || dayNum > daysInMonth)
                {
                    btn.interactable = false;
                    lbl.text = string.Empty;
                    bg.color = new Color(0f, 0f, 0f, 0.14f);
                    continue;
                }

                bool isToday = today.Year == _displayedCalendarMonth.Year &&
                               today.Month == _displayedCalendarMonth.Month &&
                               today.Day == dayNum;
                bool isSelected = dayNum == _selectedCalendarDay;

                btn.interactable = true;
                lbl.text = dayNum.ToString(CultureInfo.InvariantCulture);
                lbl.color = isToday ? DesktopUiTheme.AccentCyan : (isSelected ? DesktopUiTheme.AccentRose : DesktopUiTheme.TextPrimary);
                bg.color = isToday
                    ? DesktopUiTheme.ButtonActiveBg
                    : (isSelected ? DesktopUiTheme.AccentRoseSoft : DesktopUiTheme.ButtonBg);

                int capturedDay = dayNum;
                btn.onClick.AddListener(() =>
                {
                    _selectedCalendarDay = capturedDay;
                    RebuildCalendarGrid();
                });
            }
        }

        private void ShiftCalendarMonth(int monthDelta)
        {
            if (_displayedCalendarMonth == default)
            {
                DateTime now = LocalNow;
                _displayedCalendarMonth = new DateTime(now.Year, now.Month, 1);
            }
            _displayedCalendarMonth = _displayedCalendarMonth.AddMonths(monthDelta);
            _selectedCalendarDay = 1;
            RebuildCalendarGrid();
        }

        private void AdjustPomodoroCycles(int delta)
        {
            DesktopSettingsDto ds = _ctx?.DesktopSettings;
            if (ds == null) return;
            int current = ds.pomodoroCyclesBeforeLongBreak > 0 ? ds.pomodoroCyclesBeforeLongBreak : 4;
            ds.pomodoroCyclesBeforeLongBreak = Math.Clamp(current + delta, 1, 12);
            _ctx.SaveDesktopSettings();
            _ctx.PomodoroController?.Configure(
                ds.pomodoroWorkMinutes,
                ds.pomodoroShortBreakMinutes,
                ds.pomodoroLongBreakMinutes,
                ds.pomodoroCyclesBeforeLongBreak);
            _ctx.SyncStudioControlsFromDto();
            UpdatePomodoroLabels(force: true);
        }

        private void RecordFocusCycleCompletionIfNeeded(PomodoroPhaseChangedEvent evt)
        {
            DesktopSettingsDto ds = _ctx.DesktopSettings;
            if (ds == null) return;

            if (evt.Phase == PomodoroPhase.Idle && evt.CompletedFocusCycles == 0)
            {
                _lastPomodoroCompletedCycles = 0;
                return;
            }

            if ((evt.Phase == PomodoroPhase.ShortBreak || evt.Phase == PomodoroPhase.LongBreak) &&
                evt.CompletedFocusCycles > _lastPomodoroCompletedCycles)
            {
                _lastPomodoroCompletedCycles = evt.CompletedFocusCycles;
                int addMinutes = _ctx.PomodoroController != null ? _ctx.PomodoroController.WorkMinutes : ds.pomodoroWorkMinutes;
                string todayIso = LocalNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!string.Equals(ds.lastFocusDateIso, todayIso, StringComparison.Ordinal))
                {
                    ds.lastFocusDateIso = todayIso;
                    ds.todayFocusMinutes = 0;
                }
                ds.todayFocusMinutes += addMinutes;
                ds.totalFocusMinutes += addMinutes;
                ds.totalFocusSessions++;
                ds.keepsakeSnowflakeUnlocked = true;
                ds.dailyFocusHistory ??= new List<DailyFocusBucketDto>();
                FocusAnalyticsUtility.RecordFocusSession(ds.dailyFocusHistory, todayIso, addMinutes, 1);
                _ctx.SaveDesktopSettings();
                UpdateScheduleStatsText();
                RebuildWeeklyHeatmap();
                _ctx.SyncBackdropCustomizations();
            }
        }

        private void UpdateStudioPomodoroRing(PomodoroPhase phase, bool paused, int totalSeconds, string clockStr)
        {
            DesktopUiView view = _ctx?.View;
            PomodoroFocusController pomo = _ctx?.PomodoroController;
            if (view == null || pomo == null) return;

            if (view.StudioPomoTimeText != null) view.StudioPomoTimeText.text = clockStr;
            if (view.StudioPomoPlayPauseLabel != null)
            {
                bool showPlay = phase == PomodoroPhase.Idle || paused;
                view.StudioPomoPlayPauseLabel.text = showPlay ? "Play" : "Pause";
                if (view.StudioPomoPlayPauseIcon != null)
                {
                    view.StudioPomoPlayPauseIcon.sprite = UiVectorIconFactory.GetIcon(showPlay ? "Play" : "Pause");
                }
            }

            int loops = Math.Max(1, pomo.CyclesBeforeLongBreak);
            int curCycle = (pomo.CompletedFocusCycles % loops) + 1;
            if (view.StudioPomoCycleBadgeText != null) view.StudioPomoCycleBadgeText.text = $"{curCycle}/{loops}";

            float totalPhaseSeconds = phase switch
            {
                PomodoroPhase.FocusWork => Math.Max(1f, pomo.WorkMinutes * 60f),
                PomodoroPhase.ShortBreak => Math.Max(1f, pomo.ShortBreakMinutes * 60f),
                PomodoroPhase.LongBreak => Math.Max(1f, pomo.LongBreakMinutes * 60f),
                _ => Math.Max(1f, pomo.WorkMinutes * 60f)
            };
            float fill = phase == PomodoroPhase.Idle ? 1.0f : Mathf.Clamp01(totalSeconds / totalPhaseSeconds);

            if (view.StudioPomoProgressArc != null)
            {
                view.StudioPomoProgressArc.fillAmount = fill;
                view.StudioPomoProgressArc.color = phase switch
                {
                    PomodoroPhase.FocusWork => paused ? DesktopUiTheme.AccentAmber : DesktopUiTheme.AccentRose,
                    PomodoroPhase.ShortBreak or PomodoroPhase.LongBreak => DesktopUiTheme.AccentEmerald,
                    _ => DesktopUiTheme.AccentCyan
                };
            }

            if (view.StudioPomoTipGlowRect != null)
            {
                const float ringRadius = 32f;
                float angleRad = (90f - fill * 360f) * Mathf.Deg2Rad;
                view.StudioPomoTipGlowRect.anchoredPosition = new Vector2(
                    Mathf.Cos(angleRad) * ringRadius,
                    Mathf.Sin(angleRad) * ringRadius);
            }

            if (view.StudioPomoPhaseText != null)
            {
                view.StudioPomoPhaseText.text = phase switch
                {
                    PomodoroPhase.FocusWork => paused ? "Paused" : "Working",
                    PomodoroPhase.ShortBreak => "Short Break",
                    PomodoroPhase.LongBreak => "Long Break",
                    _ => "Idle  •  Ready"
                };
            }
        }

        private void AddTodoFromField(TMP_InputField field)
        {
            if (field == null || _ctx?.ReminderController == null) return;
            string title = field.text;
            if (string.IsNullOrWhiteSpace(title)) return;
            _ctx.ReminderController.AddTodo(title);
            field.text = string.Empty;
        }

        private void OnQuickReminderClicked(int delayMinutes)
        {
            if (_ctx?.View?.ReminderInputField == null || _ctx.ReminderController == null) return;
            string title = string.IsNullOrWhiteSpace(_ctx.View.ReminderInputField.text)
                ? $"Check-in ({delayMinutes}m)"
                : _ctx.View.ReminderInputField.text.Trim();

            _ctx.ReminderController.AddOneOffReminder(title, delayMinutes);
            _ctx.View.ReminderInputField.text = string.Empty;
            _ctx.SetSettingsFeedback($"Scheduled reminder in {delayMinutes}m.", isError: false);
        }

        private void OnHydrationToggleChanged(bool enabled)
        {
            if (_ctx.SuppressUiEvents || _isRebuildingTasks || _ctx.ReminderController == null) return;

            bool currentEnabled = false;
            bool found = false;
            IReadOnlyList<CompanionReminderDto> reminders = _ctx.ReminderController.Reminders;
            for (int i = 0; i < reminders.Count; i++)
            {
                if (string.Equals(reminders[i].id, HydrationReminderId, StringComparison.Ordinal))
                {
                    found = true;
                    currentEnabled = reminders[i].enabled;
                    break;
                }
            }

            if (found && currentEnabled == enabled) return;
            if (!found && !enabled) return;

            _ctx.ReminderController.SetRecurringWellnessReminder(
                HydrationReminderId,
                "Drink water & stretch shoulders",
                45,
                enabled);
        }

        private void OnSnoozeActiveReminder()
        {
            if (string.IsNullOrEmpty(_activeTriggeredReminderId)) return;
            _ctx?.ReminderController?.SnoozeReminder(_activeTriggeredReminderId, 5);
            ClearActiveReminderBanner();
        }

        private void OnDismissActiveReminder()
        {
            if (string.IsNullOrEmpty(_activeTriggeredReminderId)) return;
            _ctx?.ReminderController?.DismissReminder(_activeTriggeredReminderId);
            ClearActiveReminderBanner();
        }

        private void ClearActiveReminderBanner()
        {
            _activeTriggeredReminderId = string.Empty;
            if (_ctx?.View?.ActiveReminderBanner != null) _ctx.View.ActiveReminderBanner.SetActive(false);
        }

        private static Color ResolveHeatmapTierColor(int tier) => tier switch
        {
            1 => new Color(0.11f, 0.27f, 0.42f, 0.94f),
            2 => new Color(0.13f, 0.42f, 0.58f, 0.95f),
            3 => new Color(0.16f, 0.62f, 0.68f, 0.96f),
            4 => new Color(0.22f, 0.80f, 0.64f, 0.98f),
            _ => new Color(0.10f, 0.14f, 0.22f, 0.90f)
        };
    }
}
