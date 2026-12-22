using System.Text.Json.Serialization;
using CodexQuota.Domain;

namespace CodexQuota.SystemIntegration;

internal readonly record struct QuotaHistoryEntry(
    string AccountKey,
    [property: JsonRequired] long ObservedAtUnixSeconds,
    [property: JsonRequired] int UsedPercent,
    long? WindowDurationMinutes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ResetsAtUnixSeconds = null)
{
    internal const int MaxKeyLength = 128;
    private const long LastUnixSecond = 253402300799;

    internal bool IsValid(long cutoff) =>
        !string.IsNullOrWhiteSpace(AccountKey) && AccountKey.Length <= MaxKeyLength &&
        UsedPercent is >= 0 and <= 100 && WindowDurationMinutes is not <= 0 &&
        ObservedAtUnixSeconds >= cutoff && ObservedAtUnixSeconds <= LastUnixSecond;

    internal QuotaHistorySample ToSample() => new(
        DateTimeOffset.FromUnixTimeSeconds(ObservedAtUnixSeconds), UsedPercent,
        ResetsAtUnixSeconds is >= 0 and <= LastUnixSecond
            ? DateTimeOffset.FromUnixTimeSeconds(ResetsAtUnixSeconds.Value) : null);
}

internal sealed class QuotaHistoryIndex
{
    internal readonly record struct Window(string AccountKey, long Duration);
    internal readonly record struct Slice(IReadOnlyList<QuotaHistorySample> Series, int Start, int Count);
    private readonly Dictionary<Window, List<QuotaHistorySample>> _series = [];
    private readonly HashSet<List<QuotaHistorySample>> _unordered = [];

    // Imports can be newest-first after a backup or an interrupted migration. Append
    // in file order, then normalize only affected windows instead of O(n²) insertion.
    internal void Import(QuotaHistoryEntry entry)
    {
        var series = GetSeries(entry);
        var current = entry.ToSample();
        if (series.Count > 0 && series[^1].ObservedAt >= current.ObservedAt)
        {
            _unordered.Add(series);
        }
        series.Add(current);
    }

    internal void FinishImport()
    {
        foreach (var series in _unordered)
        {
            var sorted = QuotaHistoryTrends.Normalize(series);
            series.Clear();
            series.AddRange(sorted);
        }
        _unordered.Clear();
    }

    private List<QuotaHistorySample> GetSeries(QuotaHistoryEntry entry)
    {
        var key = new Window(entry.AccountKey,
            entry.WindowDurationMinutes ?? QuotaHistoryWindowSelector.WeeklyDurationMinutes);
        if (!_series.TryGetValue(key, out var series))
        {
            series = [];
            _series.Add(key, series);
        }

        return series;
    }

    internal bool Upsert(QuotaHistoryEntry entry)
    {
        var series = GetSeries(entry);
        var current = entry.ToSample();
        if (series.Count == 0 || series[^1].ObservedAt < current.ObservedAt)
        {
            series.Add(current);
            return true;
        }

        var index = LowerBound(series, entry.ObservedAtUnixSeconds);
        if (series[index].ObservedAt != current.ObservedAt)
        {
            series.Insert(index, current);
            return true;
        }
        if (series[index] == current)
        {
            return false;
        }
        series[index] = current;
        return true;
    }

    internal Slice Find(Window window, long start, long end)
    {
        if (end < start || !_series.TryGetValue(window, out var series))
        {
            return new Slice([], 0, 0);
        }

        var first = LowerBound(series, start);
        var after = LowerBound(series, end + 1);
        return new Slice(series, first, after - first);
    }

    internal bool RemoveBefore(long cutoff)
    {
        var removed = false;
        foreach (var pair in _series)
        {
            var count = LowerBound(pair.Value, cutoff);
            if (count > 0)
            {
                pair.Value.RemoveRange(0, count);
                removed = true;
            }
            if (pair.Value.Count == 0)
            {
                _series.Remove(pair.Key);
            }
        }
        return removed;
    }

    internal IEnumerable<QuotaHistoryEntry> Entries()
    {
        foreach (var (window, samples) in _series)
        {
            foreach (var sample in samples)
            {
                yield return new QuotaHistoryEntry(window.AccountKey, sample.ObservedAt.ToUnixTimeSeconds(),
                    sample.UsedPercent, window.Duration, sample.ResetsAt?.ToUnixTimeSeconds());
            }
        }
    }

    private static int LowerBound(List<QuotaHistorySample> samples, long at)
    {
        int low = 0, high = samples.Count;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (samples[mid].ObservedAt.ToUnixTimeSeconds() < at)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }
        return low;
    }
}
