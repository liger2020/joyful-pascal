using System;
using System.Collections.Generic;
using System.Globalization;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JoyfulPascal.Desktop.UI
{
    internal sealed partial class TasksScheduleDrawerController
    {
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
