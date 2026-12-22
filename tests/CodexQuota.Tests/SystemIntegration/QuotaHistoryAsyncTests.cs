using CodexQuota.Domain;
using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class QuotaHistoryAsyncTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 0, 0, 0, TimeSpan.Zero);
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"quota-async-{Guid.NewGuid():N}.jsonl");

    [Fact]
    public async Task PinnedOriginalSampleRemainsAvailableAfterThinningAndCacheReuse()
    {
        var service = Open();
        for (var i = 0; i < 60; i++)
            await service.RecordAsync("a", new(15, 85, 300, Now.AddHours(1), Now.AddMinutes(-i)));
        var anchor = Now.AddMinutes(-1);
        var basic = await service.GetTrendAsync("a", QuotaHistoryRange.Hour1, Now, TimeZoneInfo.Utc, 300, 10);
        Assert.DoesNotContain(basic.Points, p => p.ObservedAt == anchor);
        var pinned = await service.GetTrendAsync("a", QuotaHistoryRange.Hour1, Now, TimeZoneInfo.Utc,
            300, 10, pinnedUtcTicks: anchor.UtcTicks);
        Assert.Contains(pinned.Points, p => p.ObservedAt == anchor && p.UsedPercent == 15);
        Assert.InRange(pinned.Points.Count, 3, 10);
        Assert.Equal(basic.SampleCount, pinned.SampleCount);
        Assert.Equal(basic.UsagePercent, pinned.UsagePercent);
        var other = await service.GetTrendAsync("b", QuotaHistoryRange.Hour1, Now, TimeZoneInfo.Utc,
            300, 10, pinnedUtcTicks: anchor.UtcTicks);
        Assert.Empty(other.Points);
        Assert.Same(basic, await service.GetTrendAsync("a", QuotaHistoryRange.Hour1, Now, TimeZoneInfo.Utc, 300, 10));
    }

    [Fact]
    public async Task BackgroundRecords_PreserveResetScheduleForEachWindowAcrossRestarts()
    {
        var store = Open();
        await store.RecordAsync("a", new QuotaSnapshot(
            1, 99, 300, Now.AddMinutes(-2), Now.AddMinutes(-3),
            new QuotaWindowSnapshot(24, 76, 10080, Now.AddDays(1))));
        await store.RecordAsync("a", new QuotaSnapshot(
            9, 91, 300, Now.AddMinutes(298), Now.AddMinutes(-1),
            new QuotaWindowSnapshot(30, 70, 10080, Now.AddDays(1))));
        var loaded = Open();
        var primary = await Read(loaded, "a", 300);
        var weekly = await Read(loaded, "a", 10080);

        Assert.Equal(9d, primary.UsagePercent);
        Assert.Equal(1, primary.ResetCount);
        Assert.Equal(6d, weekly.UsagePercent);
        Assert.Equal(0, weekly.ResetCount);
        Assert.Equal(Now.AddDays(1), weekly.Points[^1].ResetsAt);
    }

    [Fact]
    public async Task RepeatedRequest_ReusesOnlyValidViewsAndInvalidatesCorrections()
    {
        var service = Open();
        await service.RecordAsync("a", Snapshot(1));
        await service.RecordAsync("a", Snapshot(2));
        var initial = await Read(service, "a", 300);
        Assert.Same(initial, await Read(service, "a", 300));
        await service.RecordAsync("a", Snapshot(1) with { UsedPercent = 15 });
        var corrected = await Read(service, "a", 300);
        Assert.Equal(1, initial.Points[^1].UsedPercent);
        Assert.Equal(15, corrected.Points[^1].UsedPercent);
        Assert.Null((await Read(service, "b", 300)).UsagePercent);
        Assert.Null((await Read(service, "a", 10080)).UsagePercent);
        Assert.Single((await service.GetTrendAsync("a", QuotaHistoryRange.Hour1,
            Now.AddSeconds(-2), TimeZoneInfo.Utc, 300)).Points);
    }

    [Fact]
    public async Task SnapshotAppendedWhileLocked_IsRecoveredEvenIfRepeated()
    {
        var store = Open();
        await store.RecordAsync("a", Snapshot(10));
        using (File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await store.RecordAsync("a", Snapshot(1));
        }
        await store.RecordAsync("a", Snapshot(1));
        Assert.Equal(2, (await Read(Open(), "a", 300)).SampleCount);
    }

    [Fact]
    public async Task AsyncWriters_DoNotCrossAccountBoundariesOrCorruptFiles()
    {
        var store = Open();
        var writes = Enumerable.Range(0, 250)
            .Select(i => store.RecordAsync(i % 2 == 0 ? "a" : "b", Snapshot(i)));
        await Task.WhenAll(writes);

        var loaded = Open();
        var first = await Read(loaded, "a", 300);
        var second = await Read(loaded, "b", 300);
        Assert.Equal(125, first.SampleCount);
        Assert.Equal(125, second.SampleCount);
        Assert.All(first.Points, p => Assert.Equal(0, p.UsedPercent % 2));
        Assert.All(second.Points, p => Assert.Equal(1, p.UsedPercent % 2));
        Assert.Equal(250, File.ReadLines(_path).Count());
    }

    [Fact]
    public async Task CancelledRequests_DoNotStartIo_AndSubsequentRequestsStillComplete()
    {
        var store = Open();
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            store.RecordAsync("a", Snapshot(1), source.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            store.GetTrendAsync("a", QuotaHistoryRange.Hour1, Now, TimeZoneInfo.Utc, 300,
                cancellationToken: source.Token));
        Assert.False(File.Exists(_path));
        await store.RecordAsync("a", Snapshot(2));
        Assert.Equal(1, (await Read(store, "a", 300)).SampleCount);
    }

    private static Task<QuotaHistoryTrend> Read(QuotaHistoryService store, string key, int duration) =>
        store.GetTrendAsync(key, QuotaHistoryRange.Hour1, Now, TimeZoneInfo.Utc, duration);

    private static QuotaSnapshot Snapshot(int i) =>
        new(i % 100, 100 - i % 100, 300, Now.AddHours(2), Now.AddSeconds(-i));

    private QuotaHistoryService Open() => new(_path, new TestClock());

    public void Dispose() => File.Delete(_path);

    private sealed class TestClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
