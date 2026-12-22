using CodexQuota.Domain;

namespace CodexQuota.Codex;

public interface IQuotaSource : IAsyncDisposable
{
    event EventHandler<QuotaSnapshot>? QuotaUpdated;

    Task<QuotaSnapshot> ReadAsync(CancellationToken cancellationToken);
}
