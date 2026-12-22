using System.Text.Json;
using CodexQuota.Domain;

namespace CodexQuota.Tests.Domain;

public sealed class AccountUsageParserTests
{
    [Fact]
    public void Parse_ToleratesNullSummaryNumbersAndUsesLastValidBucketPerDate()
    {
        using var data = JsonDocument.Parse("""
        {
          "summary": {
            "lifetimeTokens": null, "peakDailyTokens": "?", "currentStreakDays": -1,
            "longestStreakDays": 0, "longestRunningTurnSec": 999999999999999999999
          },
          "dailyUsageBuckets":[
            false, null, [], {}, {"startDate":"broken","tokens":42},
            {"startDate":"\ud800","tokens":42},
            {"startDate":"2026-07-12","tokens":23},
            {"startDate":"2026-07-13","tokens":-1},
            {"startDate":"2026-07-12","tokens":54},
            {"startDate":"2026-07-12","tokens":null},
            {"startDate":"2026-07-12","tokens":"invalid"}
          ]
        }
        """);
        var history = new AccountUsageParser().Parse(data.RootElement);
        Assert.Equal(new AccountUsageSummary(null, null, null, 0, null), history.Summary);
        Assert.Equal([54L, 0L], history.DailyUsage.Select(bucket => bucket.Tokens));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"summary":[]}""")]
    public void Parse_InvalidEnvelopeRaisesDataError(string json)
    {
        using var data = JsonDocument.Parse(json);
        Assert.Throws<InvalidDataException>(() => new AccountUsageParser().Parse(data.RootElement));
    }

    [Fact]
    public void Parse_ReadsDailyBucketsAndSummary()
    {
        using var document = JsonDocument.Parse("""
        {
          "dailyUsageBuckets": [
            { "startDate": "2026-07-13", "tokens": 1200 },
            { "startDate": "2026-07-12", "tokens": 800 }
          ],
          "summary": {
            "lifetimeTokens": 50000,
            "peakDailyTokens": 1200,
            "currentStreakDays": 2,
            "longestStreakDays": 9,
            "longestRunningTurnSec": 45
          }
        }
        """);

        var history = new AccountUsageParser().Parse(document.RootElement);

        Assert.Equal(
            [new DailyTokenUsage(new DateOnly(2026, 7, 12), 800),
             new DailyTokenUsage(new DateOnly(2026, 7, 13), 1200)],
            history.DailyUsage);
        Assert.Equal(50000, history.Summary.LifetimeTokens);
        Assert.Equal(1200, history.Summary.PeakDailyTokens);
        Assert.Equal(2, history.Summary.CurrentStreakDays);
    }

    [Fact]
    public void Parse_AllowsUnavailableDailyBuckets()
    {
        using var document = JsonDocument.Parse("""
        { "dailyUsageBuckets": null, "summary": {} }
        """);

        var history = new AccountUsageParser().Parse(document.RootElement);

        Assert.Empty(history.DailyUsage);
        Assert.Null(history.Summary.LifetimeTokens);
    }
}
