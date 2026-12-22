using CodexQuota.Codex;
using CodexQuota.Domain;
using CodexQuota.Refresh;

namespace CodexQuota.Tests.Refresh;

public sealed class RefreshCoordinatorTests
{
    private static readonly QuotaSnapshot Snapshot = new(
        UsedPercent: 4,
        RemainingPercent: 96,
        WindowDurationMinutes: 10080,
        ResetsAt: null,
        ObservedAt: DateTimeOffset.UtcNow);

    [Fact]
    public async Task InitialAccountAnnouncementInvalidatesInFlightReadWithoutUsingRetryBudget()
    {
        var source = new SequenceQuotaSource(new InvalidDataException(), Snapshot);
        source.AnnounceOnFirstRead = true;
        var delay = new RecordingDelay();
        await using var refresh = new RefreshCoordinator(source, delay);
        var result = await refresh.RefreshAsync(RefreshTrigger.Automatic, CancellationToken.None);
        Assert.True(result.Succeeded);
        Assert.Empty(delay.Delays);
        Assert.Equal(2, source.ReadCount);
        source.Notify(false);
        Assert.Null(refresh.CurrentSnapshot);
    }

    [Fact]
    public async Task RefreshAsync_RetriesTwiceThenFailsAndKeepsPreviousSnapshot()
    {
        var source = new SequenceQuotaSource(
            new IOException("one"),
            new IOException("two"),
            new IOException("three"));
        var delay = new RecordingDelay();
        await using var coordinator = new RefreshCoordinator(source, delay, Snapshot);

        var outcome = await coordinator.RefreshAsync(
            RefreshTrigger.Manual,
            CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.Equal(Snapshot, outcome.Snapshot);
        Assert.IsType<IOException>(outcome.Error);
        Assert.Equal(
            [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)],
            delay.Delays);
        Assert.Equal(3, source.ReadCount);
    }

    [Fact]
    public async Task RefreshAsync_StopsRetryingAfterSuccess()
    {
        var updated = Snapshot with { UsedPercent = 8, RemainingPercent = 92 };
        var source = new SequenceQuotaSource(new IOException("one"), updated);
        var delay = new RecordingDelay();
        await using var coordinator = new RefreshCoordinator(source, delay);

        var outcome = await coordinator.RefreshAsync(
            RefreshTrigger.Automatic,
            CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.Equal(updated, outcome.Snapshot);
        Assert.Equal([TimeSpan.FromSeconds(2)], delay.Delays);
        Assert.Equal(2, source.ReadCount);
    }

    [Fact]
    public async Task RefreshAsync_OverlappingCallersShareOneCycle()
    {
        var source = new BlockingQuotaSource();
        await using var coordinator = new RefreshCoordinator(source, new RecordingDelay());

        var automatic = coordinator.RefreshAsync(
            RefreshTrigger.Automatic,
            CancellationToken.None);
        var manual = coordinator.RefreshAsync(
            RefreshTrigger.Manual,
            CancellationToken.None);

        Assert.Same(automatic, manual);
        Assert.Equal(1, source.ReadCount);
        source.Complete(Snapshot);
        Assert.True((await manual).Succeeded);
    }

    [Fact]
    public async Task SourceNotification_UpdatesSnapshotWithoutStartingRefresh()
    {
        var source = new SequenceQuotaSource();
        await using var coordinator = new RefreshCoordinator(source, new RecordingDelay(), Snapshot);
        var changed = new TaskCompletionSource<QuotaSnapshot>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.SnapshotChanged += (_, snapshot) => changed.TrySetResult(snapshot);
        var pushed = Snapshot with { UsedPercent = 12, RemainingPercent = 88 };

        source.Push(pushed);

        Assert.Equal(pushed, await changed.Task.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.Equal(pushed, coordinator.CurrentSnapshot);
        Assert.Equal(0, source.ReadCount);
    }

    [Fact]
    public async Task ManualRefresh_ResetsAutomaticDelayToSixtySeconds()
    {
        var first = Snapshot;
        var second = Snapshot with { UsedPercent = 5, RemainingPercent = 95 };
        var source = new SequenceQuotaSource(first, second);
        var retryDelay = new RecordingDelay();
        var scheduleDelay = new ControllableDelay();
        await using var coordinator = new RefreshCoordinator(source, retryDelay);
        await using var scheduler = new RefreshScheduler(
            coordinator,
            scheduleDelay,
            TimeSpan.FromMinutes(1));
        using var cancellation = new CancellationTokenSource();

        var runTask = scheduler.RunAsync(cancellation.Token);
        await scheduleDelay.WaitForCountAsync(1);
        var manual = await scheduler.RefreshManualAsync(CancellationToken.None);
        await scheduleDelay.WaitForCountAsync(2);

        Assert.True(manual.Succeeded);
        Assert.Equal(2, source.ReadCount);
        Assert.All(
            scheduleDelay.Delays,
            value => Assert.Equal(TimeSpan.FromMinutes(1), value));

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runTask);
    }

    [Fact]
    public async Task SetRefreshInterval_RestartsAutomaticDelayWithNewValue()
    {
        var source = new SequenceQuotaSource(Snapshot);
        var scheduleDelay = new ControllableDelay();
        await using var coordinator = new RefreshCoordinator(source, new RecordingDelay());
        await using var scheduler = new RefreshScheduler(
            coordinator,
            scheduleDelay,
            TimeSpan.FromMinutes(1));
        using var cancellation = new CancellationTokenSource();

        var runTask = scheduler.RunAsync(cancellation.Token);
        await scheduleDelay.WaitForCountAsync(1);
        scheduler.SetRefreshInterval(TimeSpan.FromMinutes(5));
        await scheduleDelay.WaitForCountAsync(2);

        Assert.Equal(TimeSpan.FromMinutes(5), scheduler.RefreshInterval);
        Assert.Equal(
            [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5)],
            scheduleDelay.Delays.Take(2));

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runTask);
    }

    [Fact]
    public async Task RefreshStateChanged_SurroundsActiveRefresh()
    {
        var source = new BlockingQuotaSource();
        await using var coordinator = new RefreshCoordinator(source, new RecordingDelay());
        await using var scheduler = new RefreshScheduler(
            coordinator,
            new RecordingDelay());
        var states = new List<bool>();
        scheduler.RefreshStateChanged += (_, eventArgs) =>
            states.Add(eventArgs.IsRefreshing);

        var refresh = scheduler.RefreshManualAsync(CancellationToken.None);
        Assert.Equal([true], states);
        source.Complete(Snapshot);
        await refresh;

        Assert.Equal([true, false], states);
    }

    private sealed class SequenceQuotaSource(params object[] results) : IQuotaSource, IAccountSessionSource
    {
        private readonly Queue<object> _results = new(results);
        internal bool AnnounceOnFirstRead { get; set; }
        public event Action<bool>? AccountChanged;
        public void Notify(bool active) => AccountChanged?.Invoke(active);
        public Task<AccountIdentity> ReadIdentityAsync(CancellationToken token) => throw new NotSupportedException();
        public int ReadCount { get; private set; }
        public event EventHandler<QuotaSnapshot>? QuotaUpdated;

        public Task<QuotaSnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            ReadCount++;
            if (AnnounceOnFirstRead && ReadCount == 1) Notify(true);
            var next = _results.Dequeue();
            return next is Exception error
                ? Task.FromException<QuotaSnapshot>(error)
                : Task.FromResult((QuotaSnapshot)next);
        }

        public void Push(QuotaSnapshot snapshot) => QuotaUpdated?.Invoke(this, snapshot);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class BlockingQuotaSource : IQuotaSource
    {
        private readonly TaskCompletionSource<QuotaSnapshot> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ReadCount { get; private set; }
        public event EventHandler<QuotaSnapshot>? QuotaUpdated
        {
            add { }
            remove { }
        }

        public Task<QuotaSnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            ReadCount++;
            return _completion.Task;
        }

        public void Complete(QuotaSnapshot snapshot) => _completion.TrySetResult(snapshot);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RecordingDelay : IAsyncDelay
    {
        public List<TimeSpan> Delays { get; } = [];

        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
        {
            Delays.Add(delay);
            return Task.CompletedTask;
        }
    }

    private sealed class ControllableDelay : IAsyncDelay
    {
        private readonly object _gate = new();
        private readonly List<TimeSpan> _delays = [];
        private TaskCompletionSource<bool> _changed = NewSignal();

        public IReadOnlyList<TimeSpan> Delays
        {
            get
            {
                lock (_gate)
                {
                    return _delays.ToArray();
                }
            }
        }

        public async Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                _delays.Add(delay);
                _changed.TrySetResult(true);
                _changed = NewSignal();
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        public async Task WaitForCountAsync(int count)
        {
            while (true)
            {
                Task signal;
                lock (_gate)
                {
                    if (_delays.Count >= count)
                    {
                        return;
                    }

                    signal = _changed.Task;
                }

                await signal.WaitAsync(TimeSpan.FromSeconds(1));
            }
        }

        private static TaskCompletionSource<bool> NewSignal() =>
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
