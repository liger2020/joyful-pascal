using System;
using System.Collections.Generic;
using System.Globalization;
using JoyfulPascal.Desktop.Storage;

namespace JoyfulPascal.Desktop.Behavior
{
    public sealed class WeeklyFocusDaySummary
    {
        public string DateIso { get; }
        public string ShortDayLabel { get; }
        public int FocusMinutes { get; }
        public int Sessions { get; }
        public int IntensityTier { get; }

        public WeeklyFocusDaySummary(
            string dateIso,
            string shortDayLabel,
            int focusMinutes,
            int sessions,
            int intensityTier)
        {
            DateIso = dateIso ?? string.Empty;
            ShortDayLabel = shortDayLabel ?? string.Empty;
            FocusMinutes = Math.Max(0, focusMinutes);
            Sessions = Math.Max(0, sessions);
            IntensityTier = Math.Clamp(intensityTier, 0, 4);
        }
    }

    public sealed class WeeklyFocusHeatmapSummary
    {
        public IReadOnlyList<WeeklyFocusDaySummary> Days { get; }
        public int WeeklyTotalMinutes { get; }
        public int WeeklyTotalSessions { get; }
        public int CurrentStreakDays { get; }

        public WeeklyFocusHeatmapSummary(
            IReadOnlyList<WeeklyFocusDaySummary> days,
            int weeklyTotalMinutes,
            int weeklyTotalSessions,
            int currentStreakDays)
        {
            Days = days ?? Array.Empty<WeeklyFocusDaySummary>();
            WeeklyTotalMinutes = Math.Max(0, weeklyTotalMinutes);
            WeeklyTotalSessions = Math.Max(0, weeklyTotalSessions);
            CurrentStreakDays = Math.Max(0, currentStreakDays);
        }
    }

    /// <summary>
    /// Aggregates rolling 28-day focus history into 7-day heatmap buckets, intensity tiers (0..4),
    /// weekly totals, and active focus streaks.
    /// </summary>
    public static class FocusAnalyticsUtility
    {
        public const int MaxRetainedDays = 28;

        public static void RecordFocusSession(
            List<DailyFocusBucketDto> history,
            string dateIso,
            int addedMinutes,
            int addedSessions = 1)
        {
            if (history == null || string.IsNullOrWhiteSpace(dateIso)) return;
            if (!DateTime.TryParseExact(dateIso.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsed))
            {
                return;
            }

            string cleanDate = parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            int safeMin = Math.Max(0, addedMinutes);
            int safeSess = Math.Max(0, addedSessions);

            DailyFocusBucketDto match = null;
            for (int i = 0; i < history.Count; i++)
            {
                if (history[i] != null && string.Equals(history[i].dateIso, cleanDate, StringComparison.Ordinal))
                {
                    match = history[i];
                    break;
                }
            }

            if (match != null)
            {
                match.focusMinutes = Math.Clamp(match.focusMinutes + safeMin, 0, 1440);
                match.sessions = Math.Clamp(match.sessions + safeSess, 0, 200);
            }
            else
            {
                history.Add(new DailyFocusBucketDto
                {
                    dateIso = cleanDate,
                    focusMinutes = Math.Clamp(safeMin, 0, 1440),
                    sessions = Math.Clamp(safeSess, 0, 200)
                });
            }

            List<DailyFocusBucketDto> sanitized = CompanionBackupSerializer.SanitizeDailyFocusHistory(history);
            history.Clear();
            history.AddRange(sanitized);
        }

        public static int ComputeIntensityTier(int focusMinutes)
        {
            if (focusMinutes <= 0) return 0;
            if (focusMinutes < 25) return 1;
            if (focusMinutes < 50) return 2;
            if (focusMinutes < 90) return 3;
            return 4;
        }

        public static WeeklyFocusHeatmapSummary BuildWeeklyHeatmap(
            IReadOnlyList<DailyFocusBucketDto> history,
            DateTime localToday)
        {
            var byDate = new Dictionary<string, DailyFocusBucketDto>(StringComparer.Ordinal);
            if (history != null)
            {
                for (int i = 0; i < history.Count; i++)
                {
                    DailyFocusBucketDto b = history[i];
                    if (b == null || string.IsNullOrWhiteSpace(b.dateIso)) continue;
                    string key = b.dateIso.Trim();
                    int mins = Math.Clamp(b.focusMinutes, 0, 1440);
                    int sess = Math.Clamp(b.sessions, 0, 200);
                    if (byDate.TryGetValue(key, out DailyFocusBucketDto existing))
                    {
                        existing.focusMinutes = Math.Clamp(existing.focusMinutes + mins, 0, 1440);
                        existing.sessions = Math.Clamp(existing.sessions + sess, 0, 200);
                    }
                    else
                    {
                        byDate[key] = new DailyFocusBucketDto
                        {
                            dateIso = key,
                            focusMinutes = mins,
                            sessions = sess
                        };
                    }
                }
            }

            DateTime todayDate = localToday.Date;
            var days = new List<WeeklyFocusDaySummary>(7);
            int weeklyMinutes = 0;
            int weeklySessions = 0;

            for (int offset = -6; offset <= 0; offset++)
            {
                DateTime day = todayDate.AddDays(offset);
                string iso = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                string shortLabel = day.ToString("ddd", CultureInfo.InvariantCulture);
                if (shortLabel.Length > 2) shortLabel = shortLabel.Substring(0, 2);

                int mins = 0;
                int sess = 0;
                if (byDate.TryGetValue(iso, out DailyFocusBucketDto bucket))
                {
                    mins = Math.Max(0, bucket.focusMinutes);
                    sess = Math.Max(0, bucket.sessions);
                }

                weeklyMinutes += mins;
                weeklySessions += sess;
                days.Add(new WeeklyFocusDaySummary(iso, shortLabel, mins, sess, ComputeIntensityTier(mins)));
            }

            int streak = ComputeCurrentStreakDays(byDate, todayDate);
            return new WeeklyFocusHeatmapSummary(days, weeklyMinutes, weeklySessions, streak);
        }

        private static int ComputeCurrentStreakDays(Dictionary<string, DailyFocusBucketDto> byDate, DateTime todayDate)
        {
            if (byDate.Count == 0) return 0;

            string todayIso = todayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            bool hasToday = byDate.TryGetValue(todayIso, out DailyFocusBucketDto todayBucket) && todayBucket.focusMinutes > 0;
            DateTime cursor = hasToday ? todayDate : todayDate.AddDays(-1);

            int streak = 0;
            for (int i = 0; i < MaxRetainedDays; i++)
            {
                string iso = cursor.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (byDate.TryGetValue(iso, out DailyFocusBucketDto bucket) && bucket.focusMinutes > 0)
                {
                    streak++;
                    cursor = cursor.AddDays(-1);
                }
                else
                {
                    break;
                }
            }
            return streak;
        }
    }
}
