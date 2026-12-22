using CodexQuota.Codex;
using CodexQuota.Domain;

namespace CodexQuota.Refresh;

public sealed class RefreshCoordinator : IAsyncDisposable
{
    private static readonly TimeSpan[] RetryDelays =
        [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];

    private readonly IQuotaSource _source;
    private readonly IAsyncDelay _delay;
    private readonly object _gate = new();
    private Task<RefreshOutcome>? _activeRefresh;
    private QuotaSnapshot? _currentSnapshot;
    private bool _disposed;

    public RefreshCoordinator(
        IQuotaSource source,
        IAsyncDelay delay,
        QuotaSnapshot? initialSnapshot = null)
    {
        _source = source;
        _delay = delay;
        _currentSnapshot = initialSnapshot;
        _source.QuotaUpdated += OnQuotaUpdated;
    }

    public event EventHandler<QuotaSnapshot>? SnapshotChanged;

    public QuotaSnapshot? CurrentSnapshot
    {
        get
        {
            lock (_gate)
            {
                return _currentSnapshot;
            }
        }
    }

    public Task<RefreshOutcome> RefreshAsync(
        RefreshTrigger trigger,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            if (_activeRefresh is { IsCompleted: false })
            {
                return _activeRefresh;
            }

            var refresh = RunRefreshCycleAsync(cancellationToken);
            _activeRefresh = refresh;
            _ = ClearCompletedRefreshAsync(refresh);
            return refresh;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _source.QuotaUpdated -= OnQuotaUpdated;
        await _source.DisposeAsync().ConfigureAwait(false);
    }

    private async Task<RefreshOutcome> RunRefreshCycleAsync(
        CancellationToken cancellationToken)
    {
        Exception? lastError = null;
        for (var attempt = 0; attempt < RetryDelays.Length + 1; attempt++)
        {
            try
            {
                var snapshot = await _source.ReadAsync(cancellationToken).ConfigureAwait(false);
                SetSnapshot(snapshot);
                return new RefreshOutcome(true, snapshot, null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error)
            {
                lastError = error;
                if (attempt < RetryDelays.Length)
                {
                    await _delay.DelayAsync(RetryDelays[attempt], cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        return new RefreshOutcome(false, CurrentSnapshot, lastError);
    }

    private async Task ClearCompletedRefreshAsync(Task<RefreshOutcome> refresh)
    {
        try
        {
            await refresh.ConfigureAwait(false);
        }
        catch
        {
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_activeRefresh, refresh))
                {
                    _activeRefresh = null;
                }
            }
        }
    }

    private void OnQuotaUpdated(object? sender, QuotaSnapshot snapshot) => SetSnapshot(snapshot);

    private void SetSnapshot(QuotaSnapshot snapshot)
    {
        lock (_gate)
        {
            _currentSnapshot = snapshot;
        }

        SnapshotChanged?.Invoke(this, snapshot);
    }
}
