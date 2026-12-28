namespace CodexQuota.Analytics;

public enum LocalUsageRange
{
    Hour1,
    Hours6,
    Hours24,
    Days7,
    Days30,
    Today,
    Days90
}

/// <summary>Device-wide statistics from local rollouts, not an account balance or a billing estimate.</summary>
public sealed record LocalUsageReport(
    LocalUsageRange Range,
    DateTimeOffset AsOf,
    TokenTotals Totals,
    IReadOnlyList<UsageBucket> Buckets,
    IReadOnlyList<ModelUsage> Models,
    bool IsPartial)
{
    internal bool HasDailyBuckets => Range is LocalUsageRange.Days7 or LocalUsageRange.Days30 or LocalUsageRange.Days90;

    // Keep the original model series so clicking a row can still show its full timeline.
    internal LocalUsageDay ForDay(int index) => new(index, Buckets[index], Models
        .Where(model => model.ByBucket.ContainsKey(index))
        .OrderByDescending(model => model.ByBucket[index].Total)
        .ThenBy(model => model.Model, StringComparer.Ordinal)
        .ToArray());

    internal LocalUsageReport ForModel(ModelUsage model) => this with
    {
        Totals = model.Totals,
        Buckets = Buckets.Select((bucket, index) =>
            new UsageBucket(bucket.Start, model.ByBucket.GetValueOrDefault(index))).ToArray()
    };
}

internal sealed record LocalUsageDay(int Index, UsageBucket Bucket, IReadOnlyList<ModelUsage> Models);

public sealed record UsageBucket(DateTimeOffset Start, TokenTotals Totals);
public sealed record ModelUsage(string Model, TokenTotals Totals)
{
    internal IReadOnlyDictionary<int, TokenTotals> ByBucket { get; init; } =
        System.Collections.Immutable.ImmutableDictionary<int, TokenTotals>.Empty;
}

public readonly record struct TokenTotals(
    long Input,
    long CachedInput,
    long Output,
    long Reasoning,
    long Total,
    int Responses)
{
    // Some providers omit these breakdowns. Keep track of availability through every aggregate.
    internal bool MissingReasoning { get; init; }
    internal bool MissingCache { get; init; }
    public double? CacheHitPercent => Input > 0 && !MissingCache ? 100d * CachedInput / Input : null;

    internal static TokenTotals Sum(TokenTotals left, TokenTotals right) =>
        new(left.Input + right.Input, left.CachedInput + right.CachedInput,
            left.Output + right.Output, left.Reasoning + right.Reasoning,
            left.Total + right.Total, left.Responses + right.Responses)
        {
            MissingReasoning = left.MissingReasoning || right.MissingReasoning,
            MissingCache = left.MissingCache || right.MissingCache
        };
}
