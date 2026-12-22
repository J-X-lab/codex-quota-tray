using CodexQuota.Domain;

namespace CodexQuota.Refresh;

public enum RefreshTrigger
{
    Automatic,
    Manual
}

public sealed record RefreshOutcome(
    bool Succeeded,
    QuotaSnapshot? Snapshot,
    Exception? Error);
