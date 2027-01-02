using System;
using System.Linq;

namespace FysZeRewardOverlay;

// Both boundaries include the displayed minute.
internal sealed record StatsRange(int Days, DateTime Start = default, DateTime End = default, bool Follow = false)
{
    internal const int Rolling = -1, Custom = 0;
    internal static readonly (int Days, string Label)[] Presets =
    [
        (1, "当天"), (Rolling, "近 24 小时"), (7, "近 7 天"), (14, "近 14 天"),
        (30, "近 30 天"), (GameStatistics.SummaryDays, "全部")
    ];

    internal string Label => Days == Custom ? "自定义" : Presets.Single(p => p.Days == Days).Label;
    internal static DateTime Minute(DateTime time) => time.Date.AddHours(time.Hour).AddMinutes(time.Minute);

    internal (DateTime Start, DateTime End) Resolve(DateTime now)
    {
        var minute = Minute(now);
        if (Days == Rolling) return (minute.AddMinutes(1 - 1440), minute);
        if (Days == Custom) return (Start, Follow ? minute : End);
        return (now.Date.AddDays(1 - Days), now.Date.AddDays(1).AddMinutes(-1));
    }

    internal string? Validate(DateTime now, int retention = Settings.DefaultRoundRetentionDays)
    {
        var (start, end) = Resolve(now);
        if (start > end) return "开始时间不能晚于结束时间";
        if (start.Date < now.Date.AddDays(1 - GameStatistics.SummaryDays) || end.Date > now.Date)
            return "请选择最近 365 天内的日期";
        if (retention == 0 || retention >= GameStatistics.SummaryDays) return null;
        var limit = now.Date.AddDays(1 - retention);
        if ((start < limit && start != start.Date) || (end < limit && end.TimeOfDay != new TimeSpan(23, 59, 0)))
            return $"仅近 {retention} 天可按分钟筛选，更早请按整日选择";
        return null;
    }

    internal static DayStats Slice(DayStats day, ZeResult[] rounds, DateTime start, DateTime end)
    {
        var midnight = day.Date.ToDateTime(TimeOnly.MinValue);
        int first = (int)Math.Max(0, (start - midnight).TotalMinutes);
        int last = (int)Math.Min(1439, (end - midnight).TotalMinutes);
        if (first == 0 && last == 1439) return day;
        var entries = rounds.Where(r => r.Ended.Date == midnight && r.Ended >= start && r.Ended < end.AddMinutes(1)).ToArray();
        var minutes = day.KillMinutes;
        long kills = day.Kills == 0 ? 0 : minutes == null || minutes.Values.Sum(v => (long)v) != day.Kills
            ? -1 : minutes.Where(k => k.Key >= first && k.Key <= last).Sum(k => (long)k.Value);
        return new DayStats(day.Date,
            entries.Where(r => r.Result == "通关").Sum(r => r.Points),
            entries.Where(r => r.Result == "低保").Sum(r => r.Points), kills,
            entries.Count(r => r.Result == "通关" && string.IsNullOrEmpty(r.Reason)),
            entries.Count(r => r.Reason is "人数未知" or "奖励未知"));
    }
}
