using CodexQuota.Domain;

namespace CodexQuota.SystemIntegration;

public sealed record QuotaHistoryTrend(
    IReadOnlyList<QuotaHistorySample> Points,
    double? UsagePercent,
    int SampleCount,
    int ResetCount);

public static class QuotaHistoryTrends
{
    private const int SameCycleCorrectionPoints = 2;
    private static readonly TimeSpan ZeroRecoveryWindow = TimeSpan.FromMinutes(3);

    public static QuotaHistoryTrend Create(IReadOnlyList<QuotaHistorySample> samples, int maxPoints = 640)
    {
        ArgumentNullException.ThrowIfNull(samples);
        var sorted = IsNormalized(samples) ? samples : Normalize(samples);
        return FromRange(sorted, 0, sorted.Count, maxPoints);
    }

    public static bool IsReset(QuotaHistorySample previous, QuotaHistorySample current)
    {
        // The service reports whole percentages. Ignore minor corrections only while
        // both samples explicitly agree on the same still-active deadline.
        if (current.UsedPercent < previous.UsedPercent)
        {
            return previous.UsedPercent - current.UsedPercent > SameCycleCorrectionPoints ||
                previous.ResetsAt != current.ResetsAt ||
                current.ResetsAt is null || current.ObservedAt >= current.ResetsAt;
        }

        // A changed deadline alone may just be clock drift. Wait for the old cycle to end
        // and for the service to confirm a new one, even if usage has already caught up.
        return previous.ResetsAt is { } deadline &&
            previous.ObservedAt < deadline &&
            current.ObservedAt >= deadline &&
            current.ResetsAt > current.ObservedAt;
    }

    internal static QuotaHistoryTrend FromRange(
        IReadOnlyList<QuotaHistorySample> series, int start, int count, int maxPoints, long? pinnedUtcTicks = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPoints, 2);
        if (count == 0)
        {
            return new QuotaHistoryTrend([], null, 0, 0);
        }

        // Apply the same correction to the baseline, totals, reset markers and sampled chart.
        var sampleCount = count;
        if (WithoutTransientZeros(series, start, count) is { } corrected)
        {
            series = corrected;
            start = 0;
            count = corrected.Count;
        }

        var resets = 0;
        var used = 0d;
        var previous = series[start];
        var highWaterMark = previous.UsedPercent;
        for (var index = start + 1; index < start + count; index++)
        {
            var current = series[index];
            if (IsReset(previous, current))
            {
                resets++;
                used += current.UsedPercent;
                highWaterMark = current.UsedPercent;
            }
            else if (current.UsedPercent > highWaterMark)
            {
                used += current.UsedPercent - highWaterMark;
                highWaterMark = current.UsedPercent;
            }
            previous = current;
        }

        var points = count <= maxPoints
            ? CopyRange(series, start, count)
            : Reduce(series, start, count, maxPoints, resets, pinnedUtcTicks);
        return new QuotaHistoryTrend(Array.AsReadOnly(points), used, sampleCount, resets);
    }

    private static List<QuotaHistorySample>? WithoutTransientZeros(
        IReadOnlyList<QuotaHistorySample> series, int start, int count)
    {
        // Only a recovery inside the range can disprove a reset. Look behind the
        // left edge for context, but never include that usage in the baseline.
        var end = start + count;
        var copyFrom = start;
        List<QuotaHistorySample>? result = null;
        for (var i = start + 1; i < end; i++)
        {
            if (series[i - 1].UsedPercent != 0 || series[i].UsedPercent == 0) continue;
            var first = i - 1;
            while (first > 0 && series[first - 1].UsedPercent == 0 &&
                series[i].ObservedAt - series[first - 1].ObservedAt <= ZeroRecoveryWindow)
                first--;
            if (first == 0 || !IsTransient(first, i)) continue;

            result ??= new(count - 1);
            for (; copyFrom < first; copyFrom++) result.Add(series[copyFrom]);
            copyFrom = i;
        }
        if (result != null)
            for (; copyFrom < end; copyFrom++) result.Add(series[copyFrom]);
        return result;

        bool IsTransient(int first, int recovery)
        {
            var before = series[first - 1];
            var after = series[recovery];
            if (before.UsedPercent == 0 || before.ResetsAt != after.ResetsAt ||
                before.ResetsAt <= after.ObservedAt)
                return false;

            var zero = series[first];
            // A provisional zero can push the deadline forward on every poll,
            // then return to the original active cycle with a little more usage.
            // A repeated, fixed new deadline is evidence of a real reset.
            if (zero.ResetsAt > before.ResetsAt)
            {
                if (zero.ObservedAt - before.ObservedAt > ZeroRecoveryWindow ||
                    after.ObservedAt - zero.ObservedAt > ZeroRecoveryWindow ||
                    Math.Abs(after.UsedPercent - before.UsedPercent) > SameCycleCorrectionPoints)
                    return false;
                for (var j = first + 1; j < recovery; j++)
                    if (!(series[j].ResetsAt > series[j - 1].ResetsAt)) return false;
                return true;
            }

            // With identical or missing deadlines, require a single dip and
            // a third matching reading on either side as independent evidence.
            return recovery == first + 1 && zero.ResetsAt == before.ResetsAt &&
                after.ObservedAt - before.ObservedAt <= ZeroRecoveryWindow &&
                before.UsedPercent == after.UsedPercent &&
                (first >= 2 && series[first - 2].UsedPercent == before.UsedPercent ||
                 recovery + 1 < end && series[recovery + 1].UsedPercent == after.UsedPercent);
        }
    }

    private static bool IsNormalized(IReadOnlyList<QuotaHistorySample> samples)
    {
        for (var i = 0; i < samples.Count; i++)
        {
            if (samples[i].UsedPercent is < 0 or > 100 ||
                (i > 0 && samples[i].ObservedAt <= samples[i - 1].ObservedAt))
            {
                return false;
            }
        }
        return true;
    }

    private static QuotaHistorySample[] Reduce(
        IReadOnlyList<QuotaHistorySample> samples, int first, int count, int maxPoints, int resets, long? pinnedUtcTicks)
    {
        var last = first + count - 1;
        var keep = new List<int>(maxPoints) { first, last };
        if (pinnedUtcTicks is { } ticks && maxPoints > 2)
        {
            int low = first + 1, high = last;
            while (low < high)
            {
                var middle = low + (high - low) / 2;
                if (samples[middle].ObservedAt.UtcTicks < ticks) low = middle + 1;
                else high = middle;
            }
            if (low < last && samples[low].ObservedAt.UtcTicks == ticks) keep.Add(low);
        }
        var pairs = Math.Min((maxPoints - keep.Count) / 2, resets);
        if (pairs > 0)
        {
            var ordinal = 0;
            var picked = 0;
            for (var i = first + 1; i <= last && picked < pairs; i++)
            {
                if (!IsReset(samples[i - 1], samples[i]))
                {
                    continue;
                }
                // If resets alone exceed the pixel budget, retain evenly spaced pairs;
                // the summary and reset count above still include every cycle.
                if (ordinal++ == (long)picked * resets / pairs)
                {
                    keep.Add(i - 1);
                    keep.Add(i);
                    picked++;
                }
            }
        }

        KeepJumps(samples, first, last, maxPoints - keep.Count, keep);
        keep.Sort();
        var points = new List<QuotaHistorySample>(keep.Count);
        foreach (var i in keep)
        {
            if (points.Count == 0 || points[^1].ObservedAt != samples[i].ObservedAt)
            {
                points.Add(samples[i]);
            }
        }
        return points.ToArray();
    }

    // Anchor both sides of the largest step per interval. Flat intervals retain
    // representative timestamps so hovering a quiet stretch remains useful.
    private static void KeepJumps(
        IReadOnlyList<QuotaHistorySample> samples, int first, int last, int budget, List<int> keep)
    {
        if (budget % 2 != 0)
        {
            keep.Add(first + (last - first) / 2);
        }

        var buckets = budget / 2;
        for (var bucket = 0; bucket < buckets; bucket++)
        {
            var start = first + (int)((long)(last - first) * bucket / buckets);
            var end = first + (int)((long)(last - first) * (bucket + 1) / buckets);
            var index = start + (end - start) / 2;
            var largest = 0;
            for (var i = start + 1; i <= end; i++)
            {
                var change = samples[i].UsedPercent - samples[i - 1].UsedPercent;
                if (change > largest)
                {
                    largest = change;
                    index = i;
                }
            }
            keep.Add(index - 1);
            keep.Add(index);
        }
    }

    internal static IReadOnlyList<QuotaHistorySample> Normalize(IReadOnlyList<QuotaHistorySample> samples)
    {
        var byTime = new Dictionary<DateTimeOffset, QuotaHistorySample>();
        foreach (var sample in samples)
        {
            if (sample.UsedPercent is >= 0 and <= 100)
            {
                byTime[sample.ObservedAt] = sample;
            }
        }
        return byTime.Values.OrderBy(x => x.ObservedAt).ToArray();
    }

    internal static QuotaHistorySample[] CopyRange(
        IReadOnlyList<QuotaHistorySample> series, int start, int count)
    {
        var result = new QuotaHistorySample[count];
        if (series is List<QuotaHistorySample> list)
        {
            list.CopyTo(start, result, 0, count);
            return result;
        }
        for (var i = 0; i < count; i++)
        {
            result[i] = series[start + i];
        }
        return result;
    }
}
