namespace CodexQuota.Codex;

public interface IJsonLineConnection : IAsyncDisposable
{
    event EventHandler<string>? LineReceived;
    event EventHandler? Closed;

    Task StartAsync(CancellationToken cancellationToken);
    Task WriteLineAsync(string line, CancellationToken cancellationToken);
}
