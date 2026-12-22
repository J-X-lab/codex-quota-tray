namespace CodexQuota.Domain;

public sealed record QuotaWindowSnapshot(
    int UsedPercent,
    int RemainingPercent,
    long? WindowDurationMinutes,
    DateTimeOffset? ResetsAt);
