namespace CodexQuota.Domain;

public sealed record QuotaSnapshot(
    int UsedPercent,
    int RemainingPercent,
    long? WindowDurationMinutes,
    DateTimeOffset? ResetsAt,
    DateTimeOffset ObservedAt,
    QuotaWindowSnapshot? SecondaryWindow = null);
