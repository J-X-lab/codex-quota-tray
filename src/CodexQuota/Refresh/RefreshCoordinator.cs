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
    private int _session;
    private bool _signedIn;

    public RefreshCoordinator(
        IQuotaSource source,
        IAsyncDelay delay,
        QuotaSnapshot? initialSnapshot = null)
    {
        _source = source;
        _delay = delay;
        _currentSnapshot = initialSnapshot;
        _source.QuotaUpdated += OnQuotaUpdated;
        if (_source is IAccountSessionSource accounts) accounts.AccountChanged += OnAccountChanged;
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
        if (_source is IAccountSessionSource accounts) accounts.AccountChanged -= OnAccountChanged;
        await _source.DisposeAsync().ConfigureAwait(false);
    }

    private async Task<RefreshOutcome> RunRefreshCycleAsync(
        CancellationToken cancellationToken)
    {
        Exception? lastError = null;
        var allowResync = true;
        for (var attempt = 0; attempt < RetryDelays.Length + 1; attempt++)
        {
            var session = Volatile.Read(ref _session);
            try
            {
                var snapshot = await _source.ReadAsync(cancellationToken).ConfigureAwait(false);
                SetSnapshot(snapshot, session);
                return new RefreshOutcome(true, snapshot, null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (InvalidDataException) when (allowResync && session != Volatile.Read(ref _session) &&
                Volatile.Read(ref _signedIn))
            {
                // On startup app-server may announce the signed-in session after initialize.
                // Discard pre-announcement responses, without charging a network retry.
                allowResync = false;
                attempt--;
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

    private void OnAccountChanged(bool signedIn)
    {
        lock (_gate)
        {
            _currentSnapshot = null;
            Volatile.Write(ref _signedIn, signedIn);
            Interlocked.Increment(ref _session);
        }
    }

    private void SetSnapshot(QuotaSnapshot snapshot, int? session = null)
    {
        lock (_gate)
        {
            if (session.HasValue && session.Value != _session)
                throw new InvalidDataException("Account changed during refresh.");
            _currentSnapshot = snapshot;
        }

        SnapshotChanged?.Invoke(this, snapshot);
    }
}
