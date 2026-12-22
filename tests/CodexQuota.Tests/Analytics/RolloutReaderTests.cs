using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CodexQuota.Analytics;
using Xunit.Abstractions;
using static CodexQuota.Tests.Analytics.UsageFixture;

namespace CodexQuota.Tests.Analytics;

public sealed class RolloutReaderTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpandedRowBudget_RestoresDiscardedRecordsEvenAfterAppend(bool append)
    {
        using var files = new UsageFixture();
        var recent = files.Write(Usage("a1", -1) + (append ? Usage("a2", -1) : ""), "rollout-a.jsonl");
        var older = files.Write(Usage("b1", -10) + Usage("b2", -8), "rollout-b.jsonl");
        File.SetLastWriteTimeUtc(older, Now.AddMinutes(-5).UtcDateTime);
        var limits = ScanLimits.Default with { MaxRows = append ? 3 : 2 };
        var service = files.Service(limits: limits);

        Assert.True((await service.ReadAsync(LocalUsageRange.Hour1)).IsPartial);
        Assert.True((await service.ReadAsync(LocalUsageRange.Hour1)).IsPartial);
        Assert.Equal(0, service.BytesReadLastScan);

        File.Delete(recent);
        if (append)
        {
            File.AppendAllText(older, Usage("b3"));
        }

        var report = await service.ReadAsync(LocalUsageRange.Hour1);
        Assert.Equal(limits.MaxRows, report.Totals.Responses);
        Assert.False(report.IsPartial);
        Assert.Equal(new FileInfo(older).Length, service.BytesReadLastScan);
        Assert.False((await service.ReadAsync(LocalUsageRange.Hour1)).IsPartial);
        Assert.Equal(0, service.BytesReadLastScan);
    }

    [Fact]
    public async Task RewriteWithLongSharedMetadata_RevalidatesTheResponseAndNotOnlyTheEnvelope()
    {
        using var files = new UsageFixture();
        var prefix = "\"metadata\":\"" + new string('q', 300) + "\",\"response_id\"";
        var path = files.Write(Usage("before", input: 75).Replace("\"response_id\"", prefix));
        var service = files.Service();
        Assert.Equal(105, (await service.ReadAsync(LocalUsageRange.Hour1)).Totals.Total);

        File.WriteAllText(path, Usage("after1", input: 85).Replace("\"response_id\"", prefix) + Usage("after2"));
        Assert.Equal(215, (await service.ReadAsync(LocalUsageRange.Hour1)).Totals.Total);
    }

    [Fact]
    public async Task ScanBudget_ResumesAtNextFileAndRecoversTheMissingRow()
    {
        using var files = new UsageFixture();
        var first = Usage("a");
        files.Write(first, "rollout-a.jsonl");
        files.Write(Usage("b"), "rollout-b.jsonl");
        var service = files.Service(limits: ScanLimits.Default with { MaxScanBytes = first.Length + 40 });
        var cold = await service.ReadAsync(LocalUsageRange.Days7);
        Assert.True(cold.IsPartial);
        Assert.Equal(1, cold.Totals.Responses);
        Assert.Equal(first.Length + 40, service.BytesReadLastScan);

        var retry = await service.ReadAsync(LocalUsageRange.Days7);
        Assert.False(retry.IsPartial);
        Assert.Equal(2, retry.Totals.Responses);
        Assert.Equal(first.Length, service.BytesReadLastScan);
    }

    [Fact]
    public async Task LegacyRecords_AreNotMistakenForACompleteHistory()
    {
        using var files = new UsageFixture();
        files.Write(string.Concat(Enumerable.Range(0, 280).Select(i => Event(i - 281))));
        var report = await files.Service().ReadAsync(LocalUsageRange.Hour1);
        Assert.Equal(0, report.Totals.Responses);
        Assert.True(report.IsPartial);
    }

    [Fact]
    public async Task TruncateRewriteAndGrow_DoesNotKeepAResponseWithTheSameCumulativeTail()
    {
        using var files = new UsageFixture();
        var path = files.Write(Usage("before", input: 75));
        var service = files.Service();
        var old = await service.ReadAsync(LocalUsageRange.Hour1);
        Assert.Equal(105, old.Totals.Total);
        File.WriteAllText(path, Usage("after1", input: 85) + Usage("after2"));
        var report = await service.ReadAsync(LocalUsageRange.Hour1);
        Assert.Equal(215, report.Totals.Total);
    }

    [Fact]
    public async Task SwitchingFromWideToNarrowAndBack_KeepsUnchangedFilesWarm()
    {
        using var files = new UsageFixture();
        var earlier = files.Write(Usage("earlier", -180));
        File.SetLastWriteTimeUtc(earlier, Now.AddHours(-3).UtcDateTime);
        files.Write(Usage("recent", -1), "rollout-recent.jsonl");
        var service = files.Service();
        Assert.Equal(200, (await service.ReadAsync(LocalUsageRange.Hours24)).Totals.Total);
        Assert.Equal(100, (await service.ReadAsync(LocalUsageRange.Hour1)).Totals.Total);
        Assert.Equal(0, service.BytesReadLastScan);
        Assert.Equal(200, (await service.ReadAsync(LocalUsageRange.Hours24)).Totals.Total);
        Assert.Equal(0, service.BytesReadLastScan);
    }

    [Fact]
    public async Task InvalidUnicode_DoesNotPreventLaterValidResponses()
    {
        using var files = new UsageFixture();
        var path = files.Write("");
        var contents = Encoding.UTF8.GetBytes(Usage("DISCARD") + Usage("safe"));
        contents[contents.AsSpan().IndexOf("DISCARD"u8)] = 0xff;
        File.WriteAllBytes(path, contents);

        var report = await files.Service().ReadAsync(LocalUsageRange.Hours24);
        Assert.True(report.IsPartial);
        Assert.Equal(100, report.Totals.Total);
    }

    [Fact]
    public async Task RowLimit_PreservesRecentActivityForLiveLogs()
    {
        using var files = new UsageFixture();
        files.Write(Usage("old", -1000) + Usage("after", -10) + Usage("last", -1, input: 125));
        var report = await files.Service(limits: ScanLimits.Default with { MaxRows = 1 })
            .ReadAsync(LocalUsageRange.Hour1);
        Assert.True(report.IsPartial);
        Assert.Equal(155, report.Totals.Total);
    }

    [Fact]
    public async Task MissingOptionalFieldsAndUtf8Bom_AreSupported()
    {
        using var files = new UsageFixture();
        var usage = Usage("partial", model: null).Replace("\"cached_input_tokens\":50,", "")
            .Replace("\"reasoning_output_tokens\":20,", "");
        files.Write("\uFEFF" + usage + Usage(""));
        var report = await files.Service().ReadAsync(LocalUsageRange.Hour1);
        Assert.Equal(new TokenTotals(70, 0, 30, 0, 100, 1), report.Totals);
        Assert.True(report.IsPartial);
    }

    [Fact]
    public async Task DirectoryAndScanLimits_AreReportedInsteadOfSilentlyShowingZero()
    {
        using var files = new UsageFixture();
        files.Write(Usage("response"));
        files.Write(Usage("other"), "rollout-other.jsonl");
        foreach (var limits in new[]
                 {
                     ScanLimits.Default with { MaxEntries = 1 },
                     ScanLimits.Default with { MaxRows = 1 },
                     ScanLimits.Default with { MaxScanBytes = 48 }
                 })
        {
            var service = files.Service(limits: limits);
            Assert.True((await service.ReadAsync(LocalUsageRange.Days30)).IsPartial);
            Assert.True(service.BytesReadLastScan <= limits.MaxScanBytes);
        }
    }

    [Fact]
    public async Task Append_IncompleteTailIsRetriedAndTruncationReplacesOldRecords()
    {
        using var files = new UsageFixture();
        var complete = Usage("first", -1);
        var second = Usage("second");
        var split = second.Length / 2;
        var path = files.Write(complete + second[..split]);
        var service = files.Service();
        var initial = await service.ReadAsync(LocalUsageRange.Hour1);
        Assert.Equal(100, initial.Totals.Total);
        Assert.True(initial.IsPartial);

        File.AppendAllText(path, second[split..]);
        var updated = await service.ReadAsync(LocalUsageRange.Hour1);
        Assert.False(updated.IsPartial);
        Assert.Equal(200, updated.Totals.Total);
        Assert.True(service.BytesReadLastScan < complete.Length + second.Length);
        var cached = await service.ReadAsync(LocalUsageRange.Hours24);
        Assert.Equal(200, cached.Totals.Total);
        Assert.Equal(0, service.BytesReadLastScan);

        File.WriteAllText(path, Usage("smaller", input: 123));
        Assert.Equal(153, (await service.ReadAsync(LocalUsageRange.Hour1)).Totals.Total);
        File.WriteAllText(path, Usage("replacement") + Usage("longer"));
        Assert.Equal(200, (await service.ReadAsync(LocalUsageRange.Hour1)).Totals.Total);
        File.Delete(path);
        Assert.Empty((await service.ReadAsync(LocalUsageRange.Hours24)).Models);
    }

    [Fact]
    public async Task IgnoresOtherFilesAndMessages_AndDoesNotKeepTheirContents()
    {
        using var files = new UsageFixture();
        const string sampleChatText = "do-not-publish-chat-text";
        var message = JsonSerializer.Serialize(new
        {
            type = "response_item",
            payload = new { text = sampleChatText, type = "token_usage_record", usage = new { total_tokens = 500 } }
        });
        var file = files.Write(message + "\n" + Usage("private-id", model: null));
        files.Write(Usage("wrong"), "notes.jsonl");
        files.Write(Usage("wrong2"), "rollout-bad.json");

        var report = await files.Service().ReadAsync(LocalUsageRange.Hour1);

        var result = JsonSerializer.Serialize(report);
        Assert.DoesNotContain(sampleChatText, result);
        Assert.DoesNotContain("private-id", result);
        Assert.DoesNotContain(file, result);
        Assert.Equal("未知模型", Assert.Single(report.Models).Model);
        Assert.Equal(1, report.Totals.Responses);
        Assert.Equal(3, Directory.GetFiles(files.Root, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task InvalidRecords_DoNotHideValidResponses()
    {
        using var files = new UsageFixture();
        files.Write(Usage("negative", input: -1) + Usage("huge", input: long.MaxValue) +
                    Usage("invalid", cached: 80) + Usage("bad", reasoning: 55) +
                    Usage("no-id").Replace("response_id", "other") +
                    Usage("no-date").Replace("timestamp", "other") +
                    Usage("no-total").Replace("total_tokens", "other") +
                    Usage("malformed")[..90] + "\n" +
                    Usage("valid", model: "invalid model\nx"));
        var report = await files.Service().ReadAsync(LocalUsageRange.Hour1);
        Assert.True(report.IsPartial);
        Assert.Equal(100, report.Totals.Total);
        Assert.Equal("未知模型", Assert.Single(report.Models).Model);
    }

    [Fact]
    public async Task BoundedLines_DropOversizedRolloutsAndHandleBufferBoundaries()
    {
        using var files = new UsageFixture();
        var large = new string('a', 2 * 1024 * 1024);
        files.Write("{\"type\":\"response_item\",\"text\":\"" + large + "\"}\r\n" +
                    Usage("one").Replace("\n", "\r\n") +
                    Usage(large) + Usage("two").TrimEnd());
        var report = await files.Service().ReadAsync(LocalUsageRange.Hours24);
        Assert.Equal(2, report.Totals.Responses);
        Assert.True(report.IsPartial);
    }

    [Fact]
    public async Task LatestDataIsPreferredAndLimitsAreDisclosed()
    {
        using var files = new UsageFixture();
        var older = files.Write(Usage("old"), "rollout-old.jsonl");
        File.SetLastWriteTimeUtc(older, Now.AddMinutes(-10).UtcDateTime);
        files.Write(Usage("other", -8) + new string('x', 4096) + "\n" + Usage("latest", input: 125));
        var limits = ScanLimits.Default with { MaxFiles = 1, MaxFileBytes = 800 };
        var service = files.Service(limits: limits);
        var report = await service.ReadAsync(LocalUsageRange.Hours24);

        Assert.True(report.IsPartial);
        Assert.Equal(155, report.Totals.Total);
        Assert.InRange(service.BytesReadLastScan, 1, 800);
    }

    [Fact]
    public async Task InaccessibleLog_DoesNotBlockOtherFiles_AndIsRetried()
    {
        using var files = new UsageFixture();
        var file = files.Write(Usage("locked"));
        files.Write(Usage("normal"), "rollout-readable.jsonl");
        var service = files.Service();
        using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var report = await service.ReadAsync(LocalUsageRange.Hours6);
            Assert.True(report.IsPartial);
            Assert.Equal(100, report.Totals.Total);
        }

        var recovered = await service.ReadAsync(LocalUsageRange.Hours6);
        Assert.False(recovered.IsPartial);
        Assert.Equal(200, recovered.Totals.Total);
    }

    [Fact]
    public async Task SyntheticWorkload_DoesNotRereadHistoryWhenChangingRanges()
    {
        using var files = new UsageFixture();
        var path = files.Write("");
        const int count = 4096;
        var chat = "{\"type\":\"response_item\",\"text\":\"" + new string('x', 4096) + "\"}";
        using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
        {
            for (var i = 0; i < count; i++)
            {
                writer.WriteLine(chat);
                writer.Write(Usage($"r{i}", -i % 60));
            }
        }
        File.SetLastWriteTimeUtc(path, Now.UtcDateTime);
        var service = files.Service();
        var timer = Stopwatch.StartNew();
        var first = await service.ReadAsync(LocalUsageRange.Hour1);
        var cold = timer.Elapsed.TotalMilliseconds;
        var bytes = service.BytesReadLastScan;
        timer.Restart();
        var second = await service.ReadAsync(LocalUsageRange.Hours24);
        var warm = timer.Elapsed.TotalMilliseconds;

        Assert.Equal(count, first.Totals.Responses);
        Assert.Equal(first.Totals, second.Totals);
        Assert.Equal(new FileInfo(path).Length, bytes);
        Assert.Equal(0, service.BytesReadLastScan);
        Assert.False(second.IsPartial);
        output.WriteLine($"Synthetic {bytes:N0} bytes: cold {cold:F1} ms, cached {warm:F1} ms.");
    }
}
