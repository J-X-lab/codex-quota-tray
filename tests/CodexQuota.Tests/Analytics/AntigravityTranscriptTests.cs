using System.Text.Json;
using CodexQuota.Analytics;
using static CodexQuota.Tests.Analytics.UsageFixture;

namespace CodexQuota.Tests.Analytics;

public sealed class AntigravityTranscriptTests
{
    private const string Logs = "session-a/.system_generated/logs";
    private const string Compact = "transcript.jsonl";
    private const string Full = "transcript_full.jsonl";

    private static LocalUsageService Service(UsageFixture f, ScanLimits? limits = null) =>
        new(f.Root, new TestClock(), limits ?? ScanLimits.Default, antigravity: true);

    private sealed class TestClock : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static string Step(int index, string model = "gemini-example", int minutes = 0) =>
        JsonSerializer.Serialize(new
        {
            step_index = index, source = "MODEL", type = "PLANNER_RESPONSE", status = "DONE",
            created_at = Now.AddMinutes(minutes), model,
            input_tokens = 300, cache_read_tokens = 4500, output_tokens = 80, thinking_output_tokens = 27,
            tool_calls = new[] { new { name = "example", args = new { output_tokens = 80000 } } }
        }) + "\n";

    [Fact]
    public async Task OnlyCountsCompletedStepsOnceAcrossMirrorsAndSkipsOtherTools()
    {
        using var f = new UsageFixture();
        var sample = Step(1);
        f.Write(sample + Step(99), Full, Logs);
        f.Write(sample + sample + Step(2).Replace("DONE", "ACTIVE") +
            Step(3).Replace("PLANNER_RESPONSE", "USER_INPUT") +
            Step(4).Replace("PLANNER_RESPONSE", "GENERIC"), Compact, Logs);
        f.Write(Step(1, "another-model"), Full, "session-b/.system_generated/logs");
        f.Write(Step(6), "transcript_chunk_1.jsonl", Logs);
        f.Write(Step(7), Compact, "session-c/logs");
        f.Write(Step(8), "history.jsonl", "");
        f.Write(Usage("other-source"));
        var report = await Service(f).ReadAsync(LocalUsageRange.Today);
        Assert.False(report.IsPartial);
        Assert.Equal(2, report.Models.Count);
        Assert.Equal(new TokenTotals(9600, 9000, 160, 54, 9760, 2), report.Totals);
        Assert.Equal(93.75, report.Totals.CacheHitPercent);
        Assert.Equal(100, (await f.Service().ReadAsync(LocalUsageRange.Today)).Totals.Total);
    }

    [Fact]
    public async Task CorrectlyGroupsNinetyBeijingDaysAndKeepsPerDayModelDetail()
    {
        using var f = new UsageFixture();
        const int midnight = -(23 * 60 + 7);
        f.Write(Step(0, "too-early", midnight - 89 * 1440 - 1) +
            Step(1, "first", midnight - 89 * 1440) + Step(2, "yesterday", midnight - 1) +
            Step(3, "today", midnight) + Step(4, "later", 1), Compact, Logs);
        var service = Service(f);
        var report = await service.ReadAsync(LocalUsageRange.Days90);
        Assert.Equal(90, report.Buckets.Count);
        Assert.Equal(3, report.Totals.Responses);
        Assert.Equal(4880, report.Buckets[0].Totals.Total);
        Assert.Equal(0, report.Buckets[1].Totals.Total);
        Assert.Equal("yesterday", Assert.Single(report.ForDay(88).Models).Model);
        Assert.Equal("today", Assert.Single(report.ForDay(89).Models).Model);
        var today = await service.ReadAsync(LocalUsageRange.Today);
        Assert.Equal(1, today.Totals.Responses);
        Assert.Equal(TimeSpan.FromHours(8), today.AsOf.Offset);
        Assert.Equal(4880, today.Buckets[0].Totals.Total);
        Assert.Equal(0, service.BytesReadLastScan);
        Assert.Equal(2, (await service.ReadAsync(LocalUsageRange.Days7)).Totals.Responses);
    }

    [Fact]
    public async Task KeepsUnknownBreakdownsUnknownAndSeparatesUnattributedCompaction()
    {
        using var f = new UsageFixture();
        var compact = Step(2).Replace("PLANNER_RESPONSE", "CHECKPOINT").Replace("MODEL", "SYSTEM")
            .Replace("\"model\":\"gemini-example\",", "").Replace("\"cache_read_tokens\":4500,", "")
            .Replace("\"thinking_output_tokens\":27,", "");
        f.Write(Step(1) + compact, Compact, Logs);
        var report = await Service(f).ReadAsync(LocalUsageRange.Hours24);
        Assert.False(report.IsPartial);
        Assert.Equal(5260, report.Totals.Total);
        Assert.True(report.Totals.MissingReasoning);
        Assert.Null(report.Totals.CacheHitPercent);
        Assert.True(report.Totals.MissingCache);
        Assert.Equal("上下文压缩", report.Models[1].Model);
        Assert.Equal(380, report.Models[1].Totals.Total);
        Assert.False(report.Models[0].Totals.MissingReasoning);
        Assert.Equal(27, report.Models[0].Totals.Reasoning);
        Assert.Equal(93.75, report.Models[0].Totals.CacheHitPercent);
    }

    [Fact]
    public async Task ReadsLargeToolStepsIncrementallyAndRecoversFromTornTail()
    {
        using var f = new UsageFixture();
        var large = Step(1).Replace("\"name\":\"example\"", "\"name\":\"" + new string('a', 72000) + "\"");
        var path = f.Write(large, Compact, Logs);
        var service = Service(f);
        Assert.Equal(4880, (await service.ReadAsync(LocalUsageRange.Hours24)).Totals.Total);
        var next = Step(2);
        File.AppendAllText(path, next[..35]);
        var incomplete = await service.ReadAsync(LocalUsageRange.Hours24);
        Assert.True(incomplete.IsPartial);
        Assert.Equal(1, incomplete.Totals.Responses);
        File.AppendAllText(path, next[35..]);
        var report = await service.ReadAsync(LocalUsageRange.Hours24);
        Assert.Equal(9760, report.Totals.Total);
        Assert.False(report.IsPartial);
        Assert.Equal(2, report.Totals.Responses);
    }

    [Fact]
    public async Task InvalidOrMissingCountsNeverUseCumulativeUsageOrEstimateFromText()
    {
        using var f = new UsageFixture();
        var service = Service(f);
        var empty = await service.ReadAsync(LocalUsageRange.Days30);
        Assert.False(Directory.Exists(f.Root));
        Assert.Equal(0, empty.Totals.Responses);
        Assert.False(empty.IsPartial);
        f.Write(Step(1).Replace("300,", "-1,") + Step(2).Replace("input_tokens", "total_tokens") +
            Step(3).Replace("4500,", "100000000001,") + "bad row\n" + Step(4, "ok"), Compact, Logs);
        var report = await service.ReadAsync(LocalUsageRange.Days30);
        Assert.True(report.IsPartial);
        Assert.Equal(4880, report.Totals.Total);
        Assert.Equal("ok", Assert.Single(report.Models).Model);
    }

    [Fact]
    public async Task NewestRowsWinUnderScanLimitsAndCancellationIsRespected()
    {
        using var f = new UsageFixture();
        f.Write(Step(0, "early", -90) + Step(1, "last"), Compact, Logs);
        var service = Service(f, ScanLimits.Default with { MaxRows = 1 });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.ReadAsync(LocalUsageRange.Days7, new CancellationToken(true)));
        var report = await service.ReadAsync(LocalUsageRange.Days7);
        Assert.True(report.IsPartial);
        Assert.Equal("last", Assert.Single(report.Models).Model);
    }
}
