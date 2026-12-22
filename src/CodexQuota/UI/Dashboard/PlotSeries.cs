using CodexQuota.Analytics;
using CodexQuota.SystemIntegration;

namespace CodexQuota.UI.Dashboard;

internal readonly record struct PlotPoint(float Position, long Value, string Stamp, bool BreakBefore = false, long? Key = null);

internal sealed record PlotSeries(
    IReadOnlyList<PlotPoint> Points, double Minimum, double Maximum, double? RangeUsage = null)
{
    internal static readonly PlotSeries Empty = new([], 0, 1);

    internal static PlotSeries Quota(QuotaHistoryTrend trend, DateTimeOffset start, DateTimeOffset end,
        TimeZoneInfo? timeZone = null)
    {
        if (trend.Points.Count == 0) return Empty;
        timeZone ??= TimeZoneInfo.Local;
        var span = Math.Max(1L, (end - start).Ticks);
        var samples = trend.Points;
        var points = new PlotPoint[samples.Count];
        var min = 100;
        var max = 0;
        for (var i = 0; i < points.Length; i++)
        {
            var sample = samples[i];
            min = Math.Min(min, sample.UsedPercent);
            max = Math.Max(max, sample.UsedPercent);
            var x = (float)(sample.ObservedAt - start).Ticks / span;
            points[i] = new(Math.Clamp(x, 0, 1), sample.UsedPercent,
                TimeZoneInfo.ConvertTime(sample.ObservedAt, timeZone).ToString("MM/dd HH:mm"),
                i > 0 && QuotaHistoryTrends.IsReset(samples[i - 1], sample), sample.ObservedAt.UtcTicks);
        }
        var pad = Math.Max(2, (max - min) / 5);
        return new(points, Math.Max(0, min - pad), Math.Min(100, max + pad), trend.UsagePercent);
    }

    internal static PlotSeries Daily(CloudReport report) =>
        Columns(report.Days, x => x.Tokens, x => x.StartDate.ToString("MM/dd"), x => x.StartDate.DayNumber);

    internal static PlotSeries Local(LocalUsageReport report) =>
        report.Totals.Responses == 0 ? Empty : Columns(report.Buckets, x => x.Totals.Total,
            x => x.Start.ToString(report.HasDailyBuckets ? "MM/dd" : "HH:mm"), x => x.Start.UtcTicks);

    private static PlotSeries Columns<T>(IReadOnlyList<T> data, Func<T, long> value, Func<T, string> label, Func<T, long> key)
    {
        if (data.Count == 0) return Empty;
        var points = data.Select((item, i) =>
            new PlotPoint((i + .5f) / data.Count, value(item), label(item), Key: key(item))).ToArray();
        return new(points, 0, Math.Max(1, points.Max(x => x.Value)));
    }

    internal int Nearest(float position)
    {
        if (Points.Count == 0) return -1;
        int lower = 0, upper = Points.Count - 1;
        while (lower < upper)
        {
            var mid = lower + (upper - lower) / 2;
            if (Points[mid].Position < position) lower = mid + 1;
            else upper = mid;
        }
        if (lower > 0 && position - Points[lower - 1].Position <= Points[lower].Position - position)
            return lower - 1;
        return lower;
    }
}
