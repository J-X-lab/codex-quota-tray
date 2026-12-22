namespace CodexQuota.Domain;

public sealed record QuotaSnapshot(
    int UsedPercent,
    int RemainingPercent,
    long? WindowDurationMinutes,
    DateTimeOffset? ResetsAt,
    DateTimeOffset ObservedAt,
    QuotaWindowSnapshot? SecondaryWindow = null,
    QuotaBenefits? Benefits = null)
{
    // In-memory only. This is distinct from the legacy history key returned by account/read.
    internal string? AccountStamp { get; init; }
}
