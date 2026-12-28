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
    // Provider-specific, opaque identifier. Distinct from Codex's legacy account/read history key.
    internal string? AccountStamp { get; init; }
    internal SessionContext? Context { get; init; }
}

internal sealed record SessionContext(DateTimeOffset ObservedAt, int UsedPercent);
