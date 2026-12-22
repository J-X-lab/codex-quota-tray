using CodexQuota.Domain;

namespace CodexQuota.Codex;

public interface IAccountUsageSource
{
    Task<AccountUsageHistory> ReadUsageAsync(CancellationToken cancellationToken);

    Task<string> ReadAccountKeyAsync(CancellationToken cancellationToken);
}
