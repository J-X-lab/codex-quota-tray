using System.Threading.Channels;
using CodexQuota.Domain;

namespace CodexQuota.Refresh;

public sealed class RefreshScheduler : IAsyncDisposable
{
    private readonly RefreshCoordinator _coordinator;
    private readonly IAsyncDelay _delay;
    private long _refreshIntervalTicks;
    private int _activeRefreshCount;
    private readonly Channel<bool> _resetRequests = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
    private bool _disposed;

    public RefreshScheduler(
        RefreshCoordinator coordinator,
        IAsyncDelay delay,
        TimeSpan? refreshInterval = null)
    {
        _coordinator = coordinator;
        _delay = delay;
        SetRefreshIntervalCore(refreshInterval ?? TimeSpan.FromMinutes(1));
    }

    public event EventHandler<QuotaSnapshot>? SnapshotChanged
    {
        add => _coordinator.SnapshotChanged += value;
        remove => _coordinator.SnapshotChanged -= value;
    }

    public event EventHandler<RefreshStateChangedEventArgs>? RefreshStateChanged;
    internal event Action<RefreshOutcome>? RefreshCompleted;

    public TimeSpan RefreshInterval =>
        TimeSpan.FromTicks(Interlocked.Read(ref _refreshIntervalTicks));

    public void SetRefreshInterval(TimeSpan value)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SetRefreshIntervalCore(value);
        _resetRequests.Writer.TryWrite(true);
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await ExecuteRefreshAsync(RefreshTrigger.Automatic, cancellationToken)
            .ConfigureAwait(false);

        while (true)
        {
            await WaitForNextAutomaticRefreshAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteRefreshAsync(RefreshTrigger.Automatic, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task<RefreshOutcome> RefreshManualAsync(
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var outcome = await ExecuteRefreshAsync(RefreshTrigger.Manual, cancellationToken)
            .ConfigureAwait(false);
        _resetRequests.Writer.TryWrite(true);
        return outcome;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _resetRequests.Writer.TryComplete();
        await _coordinator.DisposeAsync().ConfigureAwait(false);
    }

    private async Task WaitForNextAutomaticRefreshAsync(
        CancellationToken cancellationToken)
    {
        while (true)
        {
            using var round = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var delayTask = _delay.DelayAsync(RefreshInterval, round.Token);
            var resetTask = _resetRequests.Reader.ReadAsync(round.Token).AsTask();
            var completed = await Task.WhenAny(delayTask, resetTask).ConfigureAwait(false);

            if (ReferenceEquals(completed, delayTask))
            {
                await delayTask.ConfigureAwait(false);
                round.Cancel();
                await IgnoreRoundCancellationAsync(resetTask).ConfigureAwait(false);
                return;
            }

            await resetTask.ConfigureAwait(false);
            round.Cancel();
            await IgnoreRoundCancellationAsync(delayTask).ConfigureAwait(false);
            while (_resetRequests.Reader.TryRead(out _))
            {
            }
        }
    }

    private static async Task IgnoreRoundCancellationAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task<RefreshOutcome> ExecuteRefreshAsync(
        RefreshTrigger trigger,
        CancellationToken cancellationToken)
    {
        if (Interlocked.Increment(ref _activeRefreshCount) == 1)
        {
            RefreshStateChanged?.Invoke(
                this,
                new RefreshStateChangedEventArgs(isRefreshing: true));
        }

        try
        {
            var outcome = await _coordinator.RefreshAsync(trigger, cancellationToken)
                .ConfigureAwait(false);
            RefreshCompleted?.Invoke(outcome);
            return outcome;
        }
        finally
        {
            if (Interlocked.Decrement(ref _activeRefreshCount) == 0)
            {
                RefreshStateChanged?.Invoke(
                    this,
                    new RefreshStateChangedEventArgs(isRefreshing: false));
            }
        }
    }

    private void SetRefreshIntervalCore(TimeSpan value)
    {
        if (value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        Interlocked.Exchange(ref _refreshIntervalTicks, value.Ticks);
    }
}

public sealed class RefreshStateChangedEventArgs(bool isRefreshing) : EventArgs
{
    public bool IsRefreshing { get; } = isRefreshing;
}
