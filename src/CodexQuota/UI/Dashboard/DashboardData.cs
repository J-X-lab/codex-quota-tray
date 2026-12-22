using System.Globalization;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;

namespace CodexQuota.UI.Dashboard;

internal sealed record CloudReport(
    IReadOnlyList<DailyTokenUsage> Days, decimal Total, int ActiveDays, DailyTokenUsage? Peak)
{
    internal static CloudReport Create(AccountUsageHistory? input, UsageHistoryRange range)
    {
        if (input is null || input.DailyUsage.Count == 0)
            return new([], 0, 0, null);
        var byDay = new Dictionary<DateOnly, long>();
        foreach (var item in input.DailyUsage)
            byDay[item.StartDate] = Math.Max(0, item.Tokens);
        var end = byDay.Keys.Max();
        var count = Math.Min(end.DayNumber + 1, DashText.DayCount(range));
        var days = new DailyTokenUsage[count];
        for (var i = 0; i < count; i++)
        {
            var date = end.AddDays(1 + i - count);
            days[i] = new(date, byDay.GetValueOrDefault(date));
        }
        return new(days, days.Sum(x => (decimal)x.Tokens),
            days.Count(x => x.Tokens > 0), days.MaxBy(x => x.Tokens));
    }
}

internal static class DashText
{
    internal static int DayCount(UsageHistoryRange range) => range switch
    {
        UsageHistoryRange.Days7 => 7,
        UsageHistoryRange.Days30 => 30,
        UsageHistoryRange.Days90 => 90,
        _ => throw new ArgumentOutOfRangeException(nameof(range))
    };

    internal static string TokenValue(long count, bool exact) =>
        exact ? count.ToString("N0", CultureInfo.InvariantCulture) : Compact(count);

    internal static string Compact(decimal amount)
    {
        const string suffixes = "KMBTPE";
        var unit = 0;
        while (unit < suffixes.Length && decimal.Round(amount, 2, MidpointRounding.AwayFromZero) >= 1000)
        {
            amount /= 1000;
            unit++;
        }
        var text = amount.ToString("0.##", CultureInfo.InvariantCulture);
        return unit == 0 ? text : text + suffixes[unit - 1];
    }

    internal static string Countdown(DateTimeOffset? deadline, DateTimeOffset now)
    {
        if (deadline is null) return "时间待同步";
        var mins = (long)Math.Ceiling((deadline.Value - now).TotalMinutes);
        if (mins <= 0) return "等待重置";
        if (mins < 60) return $"{mins} 分钟";
        if (mins < 1440)
            return $"{mins / 60} 小时" + (mins % 60 == 0 ? "" : $" {mins % 60} 分");
        var hours = mins / 60 % 24;
        return $"{mins / 1440} 天" + (hours == 0 ? "" : $" {hours} 小时");
    }

    internal static string? Pace(int remaining, long? minutes, DateTimeOffset? deadline, DateTimeOffset now)
    {
        if (minutes is not > 0 || deadline is null) return null;
        var left = (deadline.Value - now).TotalMinutes / minutes.Value;
        if (left is <= 0 or > 1) return null;
        var gap = (int)Math.Round(100 * left - remaining);
        return Math.Abs(gap) < 2 ? "用量与时间进度一致" :
            gap > 0 ? $"比均匀进度多用 {gap} 个百分点" : $"比均匀进度少用 {-gap} 个百分点";
    }
}
