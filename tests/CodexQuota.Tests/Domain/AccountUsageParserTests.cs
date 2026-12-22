using System.Text.Json;
using CodexQuota.Domain;

namespace CodexQuota.Tests.Domain;

public sealed class AccountUsageParserTests
{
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
