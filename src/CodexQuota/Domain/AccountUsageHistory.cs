namespace CodexQuota.Domain;

public sealed record DailyTokenUsage(DateOnly StartDate, long Tokens);

public sealed record AccountUsageSummary(
    long? LifetimeTokens,
    long? PeakDailyTokens,
    long? CurrentStreakDays,
    long? LongestStreakDays,
    long? LongestRunningTurnSeconds);

public sealed record AccountUsageHistory(
    IReadOnlyList<DailyTokenUsage> DailyUsage,
    AccountUsageSummary Summary);

public sealed record QuotaHistorySample(
    DateTimeOffset ObservedAt,
    int UsedPercent,
    DateTimeOffset? ResetsAt = null);
