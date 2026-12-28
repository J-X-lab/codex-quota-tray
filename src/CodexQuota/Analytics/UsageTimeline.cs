using CodexQuota.Domain;

namespace CodexQuota.Analytics;

internal sealed class UsageTimeline
{
    private readonly LocalUsageRange _range;
    private readonly TimeZoneInfo _zone;
    private readonly DateTimeOffset _now;
    private readonly DateTimeOffset[] _starts;
    private readonly TokenTotals[] _buckets;
    private readonly Dictionary<string, TokenTotals> _models = new(StringComparer.Ordinal);
    // Sparse: the number of populated (model, bucket) pairs never exceeds the response budget.
    private readonly Dictionary<string, Dictionary<int, TokenTotals>> _series = new(StringComparer.Ordinal);
    private readonly HashSet<Guid> _seen = [];
    private TokenTotals _sum;

    public DateTimeOffset Start => _starts[0];

    public UsageTimeline(LocalUsageRange range, DateTimeOffset now, TimeZoneInfo zone)
    {
        _range = range;
        _zone = range is LocalUsageRange.Today or LocalUsageRange.Days7 or LocalUsageRange.Days30 or LocalUsageRange.Days90
            ? BeijingTime.Zone : zone;
        _now = TimeZoneInfo.ConvertTime(now, _zone);
        _starts = range switch
        {
            LocalUsageRange.Hour1 => Rolling(60, 1),
            LocalUsageRange.Hours6 => Rolling(36, 10),
            LocalUsageRange.Hours24 => Rolling(24, 60),
            LocalUsageRange.Today => Today(),
            LocalUsageRange.Days7 => Calendar(7),
            LocalUsageRange.Days30 => Calendar(30),
            LocalUsageRange.Days90 => Calendar(90),
            _ => throw new ArgumentOutOfRangeException(nameof(range))
        };
        _buckets = new TokenTotals[_starts.Length];
    }

    public void Add(UsageResponse item)
    {
        if (item.Timestamp < Start || item.Timestamp > _now || !_seen.Add(item.Id))
        {
            return;
        }

        var index = Array.BinarySearch(_starts, item.Timestamp);
        if (index < 0)
        {
            index = ~index - 1;
        }

        _buckets[index] = TokenTotals.Sum(_buckets[index], item.Totals);
        _models[item.Model] = TokenTotals.Sum(_models.GetValueOrDefault(item.Model), item.Totals);
        if (!_series.TryGetValue(item.Model, out var period))
            _series[item.Model] = period = [];
        period[index] = TokenTotals.Sum(period.GetValueOrDefault(index), item.Totals);
        _sum = TokenTotals.Sum(_sum, item.Totals);
    }

    public LocalUsageReport Build(bool partial)
    {
        var rows = _models
            .OrderByDescending(pair => pair.Value.Total)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new ModelUsage(pair.Key, pair.Value) { ByBucket = new Dictionary<int, TokenTotals>(_series[pair.Key]) })
            .ToArray();
        var buckets = _starts.Select((start, index) => new UsageBucket(start, _buckets[index])).ToArray();
        return new LocalUsageReport(_range, _now, _sum, buckets, rows, partial);
    }

    private DateTimeOffset[] Rolling(int count, int minutes) =>
        Enumerable.Range(0, count)
            .Select(i => TimeZoneInfo.ConvertTime(_now.AddMinutes((i - count) * minutes), _zone))
            .ToArray();

    private DateTimeOffset[] Today()
    {
        var midnight = BeijingTime.StartOfDay(_now);
        return Enumerable.Range(0, _now.Hour + 1).Select(i => midnight.AddHours(i)).ToArray();
    }

    private DateTimeOffset[] Calendar(int days)
    {
        var first = BeijingTime.StartOfDay(_now).AddDays(1 - days);
        return Enumerable.Range(0, days).Select(i => first.AddDays(i)).ToArray();
    }
}
