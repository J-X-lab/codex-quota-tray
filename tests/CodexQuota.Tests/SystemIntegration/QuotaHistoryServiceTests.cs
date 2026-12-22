using CodexQuota.Domain;
using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class QuotaHistoryServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "CodexQuota.Tests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public void Record_PersistsAndKeepsAccountsSeparate()
    {
        var now = DateTimeOffset.Parse("2026-07-14T12:00:00Z");
        var path = Path.Combine(_directory, "quota-history.jsonl");
        var service = new QuotaHistoryService(path, new FixedTimeProvider(now));
        service.Record("account-a", CreateSnapshot(now.AddMinutes(-5), 20));
        service.Record("account-b", CreateSnapshot(now.AddMinutes(-4), 90));
        service.Record("account-a", CreateSnapshot(now.AddMinutes(-3), 25));

        var reloaded = new QuotaHistoryService(path, new FixedTimeProvider(now));
        var samples = reloaded.GetSamples(
            "account-a",
            QuotaHistoryRange.Hours24,
            now,
            TimeZoneInfo.Utc,
            windowDurationMinutes: 10080);

        Assert.Equal([20, 25], samples.Select(sample => sample.UsedPercent));
    }

    [Fact]
    public void GetSamples_KeepsFiveHourAndWeeklyWindowsSeparate()
    {
        var now = DateTimeOffset.Parse("2026-07-14T12:00:00Z");
        var path = Path.Combine(_directory, "mixed-windows.jsonl");
        var service = new QuotaHistoryService(path, new FixedTimeProvider(now));
        service.Record("account", CreateSnapshot(now.AddMinutes(-4), 20, 10080));
        service.Record("account", CreateSnapshot(now.AddMinutes(-3), 40, 300));
        service.Record("account", CreateSnapshot(now.AddMinutes(-2), 25, 10080));
        service.Record("account", CreateSnapshot(now.AddMinutes(-1), 45, 300));

        var fiveHourSamples = service.GetSamples(
            "account",
            QuotaHistoryRange.Hours24,
            now,
            TimeZoneInfo.Utc,
            windowDurationMinutes: 300);
        var weeklySamples = service.GetSamples(
            "account",
            QuotaHistoryRange.Hours24,
            now,
            TimeZoneInfo.Utc,
            windowDurationMinutes: 10080);

        Assert.Equal([40, 45], fiveHourSamples.Select(sample => sample.UsedPercent));
        Assert.Equal([20, 25], weeklySamples.Select(sample => sample.UsedPercent));
    }

    [Fact]
    public void Record_PersistsBothWindowsWithoutDuplicatingRepeatedSnapshots()
    {
        var now = DateTimeOffset.Parse("2026-07-14T12:00:00Z");
        var path = Path.Combine(_directory, "dual-window.jsonl");
        var service = new QuotaHistoryService(path, new FixedTimeProvider(now));
        var snapshot = new QuotaSnapshot(
            UsedPercent: 20,
            RemainingPercent: 80,
            WindowDurationMinutes: 300,
            ResetsAt: null,
            ObservedAt: now.AddMinutes(-1),
            SecondaryWindow: new QuotaWindowSnapshot(
                UsedPercent: 40,
                RemainingPercent: 60,
                WindowDurationMinutes: 10080,
                ResetsAt: null));

        service.Record("account", snapshot);
        service.Record("account", snapshot);

        var fiveHourSamples = service.GetSamples(
            "account",
            QuotaHistoryRange.Hours24,
            now,
            TimeZoneInfo.Utc,
            windowDurationMinutes: 300);
        var weeklySamples = service.GetSamples(
            "account",
            QuotaHistoryRange.Hours24,
            now,
            TimeZoneInfo.Utc,
            windowDurationMinutes: 10080);

        Assert.Equal([20], fiveHourSamples.Select(sample => sample.UsedPercent));
        Assert.Equal([40], weeklySamples.Select(sample => sample.UsedPercent));
        Assert.Equal(2, File.ReadLines(path).Count(line => !string.IsNullOrWhiteSpace(line)));
    }

    [Fact]
    public void Record_SkipsUnknownSecondaryWindowButKeepsPrimary()
    {
        var now = DateTimeOffset.Parse("2026-07-14T12:00:00Z");
        var path = Path.Combine(_directory, "unknown-secondary-window.jsonl");
        var service = new QuotaHistoryService(path, new FixedTimeProvider(now));
        var snapshot = new QuotaSnapshot(
            UsedPercent: 20,
            RemainingPercent: 80,
            WindowDurationMinutes: 300,
            ResetsAt: null,
            ObservedAt: now.AddMinutes(-1),
            SecondaryWindow: new QuotaWindowSnapshot(40, 60, null, null));

        service.Record("account", snapshot);

        var fiveHourSamples = service.GetSamples(
            "account",
            QuotaHistoryRange.Hours24,
            now,
            TimeZoneInfo.Utc,
            windowDurationMinutes: 300);
        var weeklySamples = service.GetSamples(
            "account",
            QuotaHistoryRange.Hours24,
            now,
            TimeZoneInfo.Utc,
            windowDurationMinutes: 10080);

        Assert.Equal([20], fiveHourSamples.Select(sample => sample.UsedPercent));
        Assert.Empty(weeklySamples);
    }

    [Fact]
    public void Record_DoesNotWriteSecondaryWindowWithTheSameDuration()
    {
        var now = DateTimeOffset.Parse("2026-07-14T12:00:00Z");
        var path = Path.Combine(_directory, "duplicate-duration.jsonl");
        var service = new QuotaHistoryService(path, new FixedTimeProvider(now));
        var snapshot = new QuotaSnapshot(
            UsedPercent: 20,
            RemainingPercent: 80,
            WindowDurationMinutes: 300,
            ResetsAt: null,
            ObservedAt: now.AddMinutes(-1),
            SecondaryWindow: new QuotaWindowSnapshot(40, 60, 300, null));

        service.Record("account", snapshot);

        var samples = service.GetSamples(
            "account",
            QuotaHistoryRange.Hours24,
            now,
            TimeZoneInfo.Utc,
            windowDurationMinutes: 300);

        Assert.Equal([20], samples.Select(sample => sample.UsedPercent));
        Assert.Single(
            File.ReadLines(path),
            line => !string.IsNullOrWhiteSpace(line));
    }

    [Fact]
    public void GetSamples_TreatsLegacyWindowlessSamplesAsWeekly()
    {
        var now = DateTimeOffset.Parse("2026-07-14T12:00:00Z");
        var path = Path.Combine(_directory, "legacy-window.jsonl");
        Directory.CreateDirectory(_directory);
        File.WriteAllText(
            path,
            $$"""
            {"accountKey":"account","observedAtUnixSeconds":{{now.AddMinutes(-3).ToUnixTimeSeconds()}},"usedPercent":15}

            """);
        var service = new QuotaHistoryService(path, new FixedTimeProvider(now));
        service.Record("account", CreateSnapshot(now.AddMinutes(-2), 30, 10080));
        service.Record("account", CreateSnapshot(now.AddMinutes(-1), 50, 300));

        var weeklySamples = service.GetSamples(
            "account",
            QuotaHistoryRange.Hours24,
            now,
            TimeZoneInfo.Utc,
            windowDurationMinutes: 10080);
        var fiveHourSamples = service.GetSamples(
            "account",
            QuotaHistoryRange.Hours24,
            now,
            TimeZoneInfo.Utc,
            windowDurationMinutes: 300);

        Assert.Equal([15, 30], weeklySamples.Select(sample => sample.UsedPercent));
        Assert.Equal([50], fiveHourSamples.Select(sample => sample.UsedPercent));
    }

    [Fact]
    public void Record_SkipsNewSamplesWhoseWindowIsUnknown()
    {
        var now = DateTimeOffset.Parse("2026-07-14T12:00:00Z");
        var path = Path.Combine(_directory, "unknown-window.jsonl");
        var service = new QuotaHistoryService(path, new FixedTimeProvider(now));

        service.Record("account", CreateSnapshot(now.AddMinutes(-1), 30, null));

        var weeklySamples = service.GetSamples(
            "account",
            QuotaHistoryRange.Hours24,
            now,
            TimeZoneInfo.Utc,
            windowDurationMinutes: 10080);
        Assert.Empty(weeklySamples);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData("2026-07-14T13:30:00Z", "2026-07-14T00:00:00+08:00")]
    [InlineData("2026-07-14T16:00:00Z", "2026-07-15T00:00:00+08:00")]
    [InlineData("2026-12-31T19:15:00Z", "2027-01-01T00:00:00+08:00")]
    public void Today_UsesBeijingMidnightThroughNowRegardlessOfMachineZone(string timestamp, string midnight)
    {
        var now = DateTimeOffset.Parse(timestamp);
        var range = QuotaHistoryService.GetRange(QuotaHistoryRange.Today, now, TimeZoneInfo.Utc);
        Assert.Equal(DateTimeOffset.Parse(midnight), range.Start);
        Assert.Equal(now, range.End);
        Assert.Equal(TimeSpan.FromHours(8), range.Start.Offset);
        Assert.Equal(TimeSpan.FromHours(8), range.End.Offset);
    }

    [Fact]
    public async Task Today_IncludesBothEndpointsAndStartsANewTrendAtBeijingMidnight()
    {
        var midnight = DateTimeOffset.Parse("2026-07-14T16:00:00Z");
        var now = midnight.AddMinutes(5);
        var service = new QuotaHistoryService(
            Path.Combine(_directory, "early.jsonl"),
            new FixedTimeProvider(now));
        service.Record("account", CreateSnapshot(midnight.AddSeconds(-1), 20));
        service.Record("account", CreateSnapshot(midnight, 30));
        service.Record("account", CreateSnapshot(now, 32));
        service.Record("account", CreateSnapshot(now.AddSeconds(1), 40));

        var trend = await service.GetTrendAsync("account", QuotaHistoryRange.Today, now, TimeZoneInfo.Utc, 10080);
        Assert.Equal([30, 32], trend.Points.Select(sample => sample.UsedPercent));
        Assert.Equal(2, trend.UsagePercent);
        var rolling = service.GetSamples("account", QuotaHistoryRange.Hours24, now, TimeZoneInfo.Utc, 10080);
        Assert.Equal([20, 30, 32], rolling.Select(sample => sample.UsedPercent));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static QuotaSnapshot CreateSnapshot(
        DateTimeOffset observedAt,
        int usedPercent,
        long? windowDurationMinutes = 10080) =>
        new(
            usedPercent,
            100 - usedPercent,
            windowDurationMinutes,
            null,
            observedAt);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }
}
