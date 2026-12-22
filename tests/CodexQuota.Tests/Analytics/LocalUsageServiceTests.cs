using CodexQuota.Analytics;
using static CodexQuota.Tests.Analytics.UsageFixture;

namespace CodexQuota.Tests.Analytics;

public sealed class LocalUsageServiceTests
{
    [Theory]
    [InlineData(DriveType.Network)]
    [InlineData(DriveType.Unknown)]
    [InlineData(DriveType.NoRootDirectory)]
    public void SessionDiscovery_RejectsMappedAndUnavailableDrivesBeforeInspectingDirectories(DriveType type)
    {
        var result = LocalUsageService.SafeRoot(@"Z:\account\home\sessions", _ => type,
            _ => throw new InvalidOperationException("Remote paths must not be inspected."));
        Assert.Null(result);
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\Users\user")]
    [InlineData(@"C:\Users\user\.codex")]
    [InlineData(@"C:\Users\user\.codex\sessions")]
    public void SessionDiscovery_RejectsEveryReparseAncestorBeforeReadingBeyondIt(string junction)
    {
        var visited = new List<string>();
        var result = LocalUsageService.SafeRoot(@"C:\Users\user\.codex\sessions", _ => DriveType.Fixed,
            path =>
            {
                visited.Add(path);
                return FileAttributes.Directory | (path == junction ? FileAttributes.ReparsePoint : 0);
            });
        Assert.Null(result);
        Assert.Equal(junction, visited[^1]);
        Assert.Equal(@"C:\", visited[0]);
    }

    [Theory]
    [InlineData(@"\\network\share\home\sessions")]
    [InlineData(@"\\?\C:\home\sessions")]
    [InlineData(@"C:relative\sessions")]
    public void SessionDiscovery_RejectsNonDriveRootsBeforeDriveDetection(string root)
    {
        Assert.Null(LocalUsageService.SafeRoot(root,
            _ => throw new InvalidOperationException("Drive must not be inspected."),
            _ => throw new InvalidOperationException("Directory must not be inspected.")));
    }

    [Theory]
    [InlineData(null, @"C:\User\.codex\sessions")]
    [InlineData(@"D:\Custom Codex", @"D:\Custom Codex\sessions")]
    [InlineData(@"\\server\share", null)]
    [InlineData(@"relative\path", null)]
    [InlineData(@"\\?\UNC\server\share", null)]
    public void SessionDiscovery_UsesOnlyLocalAbsolutePaths(string? home, string? expected)
    {
        Assert.Equal(expected, LocalUsageService.ResolveRoot(home, @"C:\User"));
    }

    [Theory]
    [InlineData(LocalUsageRange.Hour1, 60, 60)]
    [InlineData(LocalUsageRange.Hours6, 360, 36)]
    [InlineData(LocalUsageRange.Hours24, 1440, 24)]
    public async Task RollingRanges_IncludeBothEndpoints_IgnoreFuture_AndFillGaps(
        LocalUsageRange range, int minutes, int count)
    {
        using var files = new UsageFixture();
        files.Write(Usage("too-early", -minutes - 1) + Usage("first", -minutes) +
                    Usage("last") + Usage("future", 1));
        var report = await files.Service().ReadAsync(range);

        Assert.Equal(range, report.Range);
        Assert.Equal(Now, report.AsOf);
        Assert.Equal(count, report.Buckets.Count);
        Assert.Equal(Now.AddMinutes(-minutes), report.Buckets[0].Start);
        Assert.Equal(100, report.Buckets[0].Totals.Total);
        Assert.Equal(100, report.Buckets[^1].Totals.Total);
        Assert.Equal(200, report.Buckets.Sum(bucket => bucket.Totals.Total));
        Assert.False(report.IsPartial);
    }

    [Fact]
    public async Task Today_BucketsByBeijingHourAndFiltersTotalsAndModelsAtMidnight()
    {
        using var files = new UsageFixture();
        // Fixture time is 23:07 in Beijing.
        const int midnight = -(23 * 60 + 7);
        files.Write(Usage("yesterday", midnight - 1, "old") + Usage("first", midnight, "first") +
            Usage("second", midnight + 60, "first") + Usage("last", 0, "last") + Usage("future", 1));
        var service = files.Service(TimeZoneInfo.Utc);
        var report = await service.ReadAsync(LocalUsageRange.Today);

        Assert.Equal(TimeSpan.FromHours(8), report.AsOf.Offset);
        Assert.Equal(24, report.Buckets.Count);
        Assert.Equal(Now.AddMinutes(midnight), report.Buckets[0].Start);
        Assert.Equal(Enumerable.Range(0, 24), report.Buckets.Select(b => b.Start.Hour));
        Assert.All(report.Buckets, b => Assert.Equal(0, b.Start.Minute));
        Assert.Equal(3, report.Totals.Responses);
        Assert.Equal(300, report.Totals.Total);
        Assert.Equal(100, report.Buckets[0].Totals.Total);
        Assert.Equal(100, report.Buckets[1].Totals.Total);
        Assert.Equal(100, report.Buckets[^1].Totals.Total);
        Assert.Equal(["first", "last"], report.Models.Select(m => m.Model));
        Assert.Equal(200, report.ForModel(report.Models[0]).Buckets.Sum(b => b.Totals.Total));
        Assert.Equal(4, (await service.ReadAsync(LocalUsageRange.Hours24)).Totals.Responses);
    }

    [Fact]
    public void Today_AtBeijingMidnightHasOneBucketAndExcludesYesterday()
    {
        var now = DateTimeOffset.Parse("2026-12-31T16:00:00Z");
        var timeline = new UsageTimeline(LocalUsageRange.Today, now, TimeZoneInfo.Utc);
        var counts = new TokenTotals(1, 0, 1, 0, 2, 1);
        timeline.Add(new(Guid.NewGuid(), now.AddTicks(-1), "yesterday", counts));
        timeline.Add(new(Guid.NewGuid(), now, "today", counts));
        var report = timeline.Build(false);
        var bucket = Assert.Single(report.Buckets);
        Assert.Equal(now, bucket.Start);
        Assert.Equal(new DateTime(2027, 1, 1), bucket.Start.DateTime);
        Assert.Equal(counts, bucket.Totals);
        Assert.Equal("today", Assert.Single(report.Models).Model);
    }

    [Theory]
    [InlineData(LocalUsageRange.Days7, 7)]
    [InlineData(LocalUsageRange.Days30, 30)]
    public async Task CalendarRanges_StartAtBeijingMidnight_AndIncludeLongRunningThreads(
        LocalUsageRange range, int count)
    {
        using var files = new UsageFixture();
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test+9", TimeSpan.FromHours(9), "+9", "+9");
        var offset = -(count - 1) * 1440 - (23 * 60 + 7);
        files.Write(Usage("early", offset - 1) + Usage("first", offset) + Usage("latest", -1));
        var report = await files.Service(zone).ReadAsync(range);

        Assert.Equal(count, report.Buckets.Count);
        Assert.Equal(Now.AddMinutes(offset), report.Buckets[0].Start);
        Assert.All(report.Buckets, b =>
        {
            Assert.Equal(TimeSpan.FromHours(8), b.Start.Offset);
            Assert.Equal(TimeSpan.Zero, b.Start.TimeOfDay);
        });
        Assert.Equal(2, report.Totals.Responses);
        Assert.Equal(100, report.Buckets[^1].Totals.Total);
    }

    [Fact]
    public async Task Totals_UseResponseDeltas_NotCacheOrCumulativeFields_AndDedupeCopiedRecords()
    {
        using var files = new UsageFixture();
        var row = Usage("one", -8);
        files.Write(row + Usage("two", -5, "gpt-6.3", 140, 90) + Event(-5));
        files.Write(row + Event(-8), "rollout-copy.jsonl");
        var report = await files.Service().ReadAsync(LocalUsageRange.Hour1);

        Assert.Equal(new TokenTotals(210, 140, 60, 40, 270, 2), report.Totals);
        Assert.Equal(100 * 140d / 210, report.Totals.CacheHitPercent!.Value, 6);
        Assert.Equal(["gpt-6.3", "gpt-5.2"], report.Models.Select(model => model.Model));
        Assert.Equal(170, report.Models[0].Totals.Total);
        foreach (var model in report.Models)
        {
            var selected = report.ForModel(model);
            Assert.Equal(report.Buckets.Select(b => b.Start), selected.Buckets.Select(b => b.Start));
            Assert.Equal(model.Totals, selected.Totals);
            Assert.Equal(model.Totals, selected.Buckets.Aggregate(default(TokenTotals), (a, b) => TokenTotals.Sum(a, b.Totals)));
        }
        Assert.False(report.IsPartial);
    }

    [Fact]
    public async Task LegacyOnlyIntervalsAreMarkedPartial_WithoutCountingTokenCountEvents()
    {
        using var files = new UsageFixture();
        files.Write(Event(-200) + Usage("new", -8) + Event(-8));
        var service = files.Service();

        Assert.False((await service.ReadAsync(LocalUsageRange.Hour1)).IsPartial);
        var report = await service.ReadAsync(LocalUsageRange.Hours24);
        Assert.True(report.IsPartial);
        Assert.Equal(1, report.Totals.Responses);

        files.Write(Event(-8), "rollout-legacy.jsonl");
        Assert.True((await service.ReadAsync(LocalUsageRange.Hour1)).IsPartial);
    }

    [Fact]
    public async Task MissingLogs_ReturnEmptyDataAndDoNotCreateFolders()
    {
        using var files = new UsageFixture();
        var report = await files.Service().ReadAsync(LocalUsageRange.Hours24);
        Assert.Empty(report.Models);
        Assert.Equal(0, report.Totals.Total);
        Assert.Null(report.Totals.CacheHitPercent);
        Assert.True(report.IsPartial);
        Assert.False(Directory.Exists(files.Root));
    }

    [Fact]
    public async Task CancelledRequestsDoNotPoisonSubsequentQueries()
    {
        using var files = new UsageFixture();
        files.Write(Usage("one"));
        var service = files.Service();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.ReadAsync(LocalUsageRange.Hour1, cts.Token));
        var results = await Task.WhenAll(
            service.ReadAsync(LocalUsageRange.Hours6),
            service.ReadAsync(LocalUsageRange.Hour1));
        Assert.All(results, report => Assert.Equal(1, report.Totals.Responses));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.ReadAsync((LocalUsageRange)100));
    }
}
