using System;
using System.Collections.Generic;
using System.Globalization;

namespace DesktopClock;

public static class AlarmSchedule
{
    public static int DayIndex(DayOfWeek day) => ((int)day + 6) % 7; // 周一=0 ... 周日=6

    public static bool MatchesDay(AlarmItem alarm, DayOfWeek day)
    {
        switch (alarm.Repeat)
        {
            case RepeatMode.Once:
            case RepeatMode.Daily:
                return true;
            case RepeatMode.Weekdays:
                return day >= DayOfWeek.Monday && day <= DayOfWeek.Friday;
            case RepeatMode.Custom:
                return (alarm.WeekDaysMask & (1 << DayIndex(day))) != 0;
            case RepeatMode.Shift:
                return true;
            default:
                return false;
        }
    }

    public static DateTime GetShiftStartDate(AlarmItem alarm)
    {
        if (DateTime.TryParseExact(alarm.ShiftStartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTime date))
        {
            return date.Date;
        }
        return DateTime.Today;
    }

    /// <summary>计算指定日期对应的轮班周期序号（0 基）。</summary>
    public static int GetShiftDayIndex(AlarmItem alarm, DateTime day)
    {
        int cycle = MathCompat.Clamp(alarm.ShiftCycleDays, 1, 30);
        DateTime start = GetShiftStartDate(alarm);
        long diff = (long)(day.Date - start).TotalDays;
        long mod = ((diff % cycle) + cycle) % cycle;
        return (int)mod;
    }

    public static ShiftDayTime GetShiftTimeForDay(AlarmItem alarm, DateTime day)
    {
        if (alarm.Repeat != RepeatMode.Shift)
            return new ShiftDayTime { Hour = alarm.Hour, Minute = alarm.Minute };

        int index = GetShiftDayIndex(alarm, day);
        if (alarm.ShiftTimes != null && index < alarm.ShiftTimes.Count)
            return alarm.ShiftTimes[index];
        return new ShiftDayTime { Hour = alarm.Hour, Minute = alarm.Minute };
    }

    public static bool TryGetOnceDate(AlarmItem alarm, out DateTime date)
    {
        if (DateTime.TryParseExact(alarm.OnceDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out date))
        {
            date = date.Date;
            return true;
        }
        date = default;
        return false;
    }

    /// <summary>计算只响一次闹钟从 now 起下一次计划日期。</summary>
    public static string ComputeOnceDate(int hour, int minute, DateTime now)
    {
        DateTime candidate = now.Date.AddHours(MathCompat.Clamp(hour, 0, 23))
            .AddMinutes(MathCompat.Clamp(minute, 0, 59));
        if (candidate <= now) candidate = candidate.AddDays(1);
        return candidate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 启动时清理已过期的一次性闹钟：启用中、只响一次且计划时间已过；
    /// “响铃后删除”的直接移除，否则置为停用。返回是否有变更。
    /// </summary>
    public static bool CleanupExpiredOneShot(IList<AlarmItem> alarms, DateTime now)
    {
        bool changed = false;
        for (int i = alarms.Count - 1; i >= 0; i--)
        {
            AlarmItem alarm = alarms[i];
            if (!alarm.Enabled || alarm.Repeat != RepeatMode.Once) continue;
            if (!TryGetOnceDate(alarm, out DateTime date)) continue;
            DateTime due = date.Date.AddHours(alarm.Hour).AddMinutes(alarm.Minute);
            if (now < due) continue;
            if (alarm.DeleteAfterRing)
                alarms.RemoveAt(i);
            else
                alarm.Enabled = false;
            changed = true;
        }
        return changed;
    }

    /// <summary>判断闹钟是否应在 now 所在的这一分钟触发。</summary>
    public static bool OccursAt(AlarmItem alarm, DateTime now)
    {
        if (!alarm.Enabled) return false;
        if (alarm.Repeat == RepeatMode.Shift)
        {
            ShiftDayTime t = GetShiftTimeForDay(alarm, now.Date);
            return now.Hour == t.Hour && now.Minute == t.Minute;
        }
        if (alarm.Repeat == RepeatMode.Once && TryGetOnceDate(alarm, out DateTime onceDate))
        {
            if (now.Date != onceDate) return false;
        }
        return now.Hour == alarm.Hour && now.Minute == alarm.Minute
            && MatchesDay(alarm, now.DayOfWeek);
    }

    public static DateTime? GetNextRing(AlarmItem alarm, DateTime now)
    {
        if (!alarm.Enabled) return null;

        if (alarm.Repeat == RepeatMode.Shift)
        {
            int cycle = MathCompat.Clamp(alarm.ShiftCycleDays, 1, 30);
            for (int offset = 0; offset <= cycle; offset++)
            {
                DateTime day = now.Date.AddDays(offset);
                ShiftDayTime t = GetShiftTimeForDay(alarm, day);
                DateTime candidate = day.AddHours(t.Hour).AddMinutes(t.Minute);
                if (candidate > now) return candidate;
            }
            return null;
        }

        if (alarm.Repeat == RepeatMode.Once && TryGetOnceDate(alarm, out DateTime onceDate))
        {
            DateTime candidate = onceDate.AddHours(alarm.Hour).AddMinutes(alarm.Minute);
            return candidate > now ? candidate : (DateTime?)null;
        }

        for (int offset = 0; offset <= 7; offset++)
        {
            DateTime day = now.Date.AddDays(offset);
            if (!MatchesDay(alarm, day.DayOfWeek)) continue;
            DateTime candidate = day.AddHours(alarm.Hour).AddMinutes(alarm.Minute);
            if (candidate > now) return candidate;
        }
        return null;
    }

    public static string RepeatSummary(AlarmItem alarm)
    {
        switch (alarm.Repeat)
        {
            case RepeatMode.Once: return "只响一次";
            case RepeatMode.Daily: return "每天";
            case RepeatMode.Weekdays: return "周一至周五";
            case RepeatMode.Custom: return CustomDaysText(alarm.WeekDaysMask);
            case RepeatMode.Shift: return $"轮班制（{MathCompat.Clamp(alarm.ShiftCycleDays, 1, 30)}天周期）";
            default: return "";
        }
    }

    public static string CustomDaysText(int mask)
    {
        if (mask == 0) return "自定义";
        string[] names = { "周一", "周二", "周三", "周四", "周五", "周六", "周日" };
        var parts = new List<string>();
        for (int i = 0; i < 7; i++)
        {
            if ((mask & (1 << i)) != 0) parts.Add(names[i]);
        }
        return string.Join("、", parts);
    }

    public static string FormatNextRingDuration(DateTime now, DateTime next)
    {
        TimeSpan span = next - now;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        int totalMinutes = (int)Math.Floor(span.TotalMinutes);
        int days = totalMinutes / 1440;
        int hours = (totalMinutes % 1440) / 60;
        int minutes = totalMinutes % 60;
        if (days > 0) return $"{days}天{hours}小时{minutes}分钟后响铃";
        if (hours > 0) return $"{hours}小时{minutes}分钟后响铃";
        if (totalMinutes <= 0) return "即将响铃";
        return $"{minutes}分钟后响铃";
    }

    public static AlarmItem? GetNextAlarm(IEnumerable<AlarmItem> alarms, DateTime now)
    {
        AlarmItem? best = null;
        DateTime? bestTime = null;
        foreach (AlarmItem a in alarms)
        {
            DateTime? t = GetNextRing(a, now);
            if (t.HasValue && (!bestTime.HasValue || t.Value < bestTime.Value))
            {
                best = a;
                bestTime = t.Value;
            }
        }
        return best;
    }
}
