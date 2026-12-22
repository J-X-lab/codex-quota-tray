using System.Diagnostics;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;
using Xunit.Abstractions;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class QuotaHistoryPerformanceTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeProvider Clock = new FixedClock();

    // Set CODEX_QUOTA_HISTORY_BENCHMARK=1 to exercise a month of dual-window, one-minute samples.
    // Timings are diagnostics, not assertions: both CI and local developer machines run this test.
    [Fact]
    public async Task SwitchingRanges_ReusesLoadedHistoryAndKeepsResultsIsolated()
    {
        var full = Environment.GetEnvironmentVariable("CODEX_QUOTA_HISTORY_BENCHMARK") == "1";
        var minutes = full ? 30 * 1440 : 360;
        var path = Path.Combine(Path.GetTempPath(), $"quota-synthetic-{Guid.NewGuid():N}.jsonl");
        try
        {
            Seed(path, minutes);
            QuotaHistoryService? store = null;
            Measure("cold + first 1h", 1, () =>
            {
                store = new QuotaHistoryService(path, Clock);
                Assert.Equal(60, Read(store, QuotaHistoryRange.Hour1).Count);
            });
            Measure("1h", 100, () => Assert.Equal(60, Read(store!, QuotaHistoryRange.Hour1).Count));
            Measure("30d", 10, () => Assert.Equal(minutes, Read(store!, QuotaHistoryRange.Days30).Count));
            await MeasureChartAsync(store!, minutes, 1);
            await MeasureChartAsync(store!, minutes, 100);
            var at = Now.AddMinutes(-1);
            Assert.Equal(at, Read(store!, QuotaHistoryRange.Hours6)[^1].ObservedAt);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static IReadOnlyList<QuotaHistorySample> Read(QuotaHistoryService store, QuotaHistoryRange range) =>
        store.GetSamples("synthetic", range, Now, TimeZoneInfo.Utc, 10080);

    private async Task MeasureChartAsync(QuotaHistoryService store, int minutes, int runs)
    {
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < runs; i++)
        {
            var trend = await store.GetTrendAsync("synthetic", QuotaHistoryRange.Days30,
                Now, TimeZoneInfo.Utc, 10080);
            Assert.InRange(trend.Points.Count, 2, 640);
            Assert.Equal(minutes, trend.SampleCount);
        }
        output.WriteLine($"30d trend ×{runs}: {clock.Elapsed.TotalMilliseconds / runs:F3} ms/op");
    }

    private void Measure(string name, int runs, Action work)
    {
        var initial = GC.GetAllocatedBytesForCurrentThread();
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < runs; i++)
        {
            work();
        }

        clock.Stop();
        var bytes = (GC.GetAllocatedBytesForCurrentThread() - initial) / runs;
        output.WriteLine($"{name}: {clock.Elapsed.TotalMilliseconds / runs:F3} ms/op, {bytes:N0} B/op");
    }

    private static void Seed(string path, int minutes)
    {
        using var writer = File.CreateText(path);
        for (var i = 0; i < minutes; i++)
        {
            var epoch = Now.AddMinutes(i - minutes).ToUnixTimeSeconds();
            WriteSample(writer, epoch, i % 300 / 3, 300);
            WriteSample(writer, epoch, i % 10080 / 101, 10080);
        }
    }

    private static void WriteSample(StreamWriter writer, long epoch, int used, int window) =>
        writer.WriteLine($$"""{"accountKey":"synthetic","observedAtUnixSeconds":{{epoch}},"usedPercent":{{used}},"windowDurationMinutes":{{window}}}""");

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
