using CodexQuota.Domain;

namespace CodexQuota.Codex;

public interface IAccountUsageSource
{
    Task<AccountUsageHistory> ReadUsageAsync(CancellationToken cancellationToken);

    Task<string> ReadAccountKeyAsync(CancellationToken cancellationToken);
}

internal sealed record AccountIdentity(string? Key, string? Stamp);

internal interface IAccountSessionSource
{
    event Action<bool>? AccountChanged;
    Task<AccountIdentity> ReadIdentityAsync(CancellationToken token);
}
