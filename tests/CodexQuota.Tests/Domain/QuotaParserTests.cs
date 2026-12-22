using System.Text.Json;
using CodexQuota.Domain;

namespace CodexQuota.Tests.Domain;

public sealed class QuotaParserTests
{
    private static readonly DateTimeOffset ObservedAt =
        DateTimeOffset.Parse("2026-07-13T12:00:00+08:00");

    [Theory]
    [InlineData("""{"rateLimits":{"limitId":"codex_bengalfox","primary":{"usedPercent":99}}}""")]
    [InlineData("""{"rateLimits":{"limitId":"spark","primary":{"usedPercent":99}}}""")]
    [InlineData("""{"rateLimitsByLimitId":{"codex":{"limitId":"other","primary":{"usedPercent":99}}}}""")]
    [InlineData("""{"rateLimits":{"limitId":true,"primary":{"usedPercent":99}}}""")]
    [InlineData("[]")]
    public void NonCodexDataCannotReplaceMainQuota(string json)
    {
        using var data = JsonDocument.Parse(json);
        var parser = new QuotaParser();
        var previous = new QuotaSnapshot(10, 90, 300, null, ObservedAt);
        Assert.Throws<InvalidDataException>(() => parser.ParseReadResult(data.RootElement, ObservedAt));
        Assert.Same(previous, parser.MergeUpdate(previous, data.RootElement, ObservedAt.AddMinutes(1)));
    }

    [Fact]
    public void MergeUpdate_PrefersCodexMapToLegacyBucket()
    {
        using var data = JsonDocument.Parse("""
        {
          "rateLimits":{"limitId":"spark","primary":{"usedPercent":99}},
          "rateLimitsByLimitId":{"codex":{"primary":{"usedPercent":18}}}
        }
        """);
        var previous = new QuotaSnapshot(10, 90, 300, null, ObservedAt);
        var updated = new QuotaParser().MergeUpdate(previous, data.RootElement, ObservedAt.AddMinutes(1));
        Assert.Equal(18, updated.UsedPercent);
    }

    [Theory]
    [InlineData("""{"rateLimits":{"primary":{"usedPercent":null}}}""")]
    [InlineData("""{"rateLimits":{"primary":{"usedPercent":"not a number"}}}""")]
    [InlineData("""{"rateLimits":{"primary":{"resetsAt":9223372036854775807}}}""")]
    [InlineData("""{"rateLimits":{"primary":{"windowDurationMins":-1}}}""")]
    [InlineData("""{"rateLimits":{"primary":{"usedPercent":10}}}""")]
    [InlineData("""{"rateLimits":{"primary":{}}}""")]
    [InlineData("""{"rateLimits":{"primary":null}}""")]
    public void MergeUpdate_NoOpRetainsInstanceAndObservationTime(string json)
    {
        using var data = JsonDocument.Parse(json);
        var previous = new QuotaSnapshot(10, 90, 300, ObservedAt.AddHours(3), ObservedAt);
        var updated = new QuotaParser().MergeUpdate(previous, data.RootElement, ObservedAt.AddMinutes(1));
        Assert.Same(previous, updated);
    }

    [Fact]
    public void ParseReadResult_BadOptionalFieldsDoNotDiscardQuota()
    {
        using var data = JsonDocument.Parse("""
        {
          "rateLimits":{
            "primary":{"usedPercent":24,"windowDurationMins":-1,"resetsAt":9223372036854775807},
            "secondary":{"usedPercent":"broken"}
          }
        }
        """);
        var snapshot = new QuotaParser().ParseReadResult(data.RootElement, ObservedAt);
        Assert.Equal(76, snapshot.RemainingPercent);
        Assert.Null(snapshot.WindowDurationMinutes);
        Assert.Null(snapshot.ResetsAt);
        Assert.Null(snapshot.SecondaryWindow);
    }

    [Fact]
    public void SparseNotificationCanAddSecondaryAndClearOptionalPrimaryFields()
    {
        var previous = new QuotaSnapshot(10, 90, 300, ObservedAt.AddHours(3), ObservedAt);
        using var add = JsonDocument.Parse("""
        {"rateLimits":{
          "primary":{"windowDurationMins":null,"resetsAt":null},
          "secondary":{"windowDurationMins":10080,"usedPercent":12}
        }}
        """);
        var parser = new QuotaParser();
        var updated = parser.MergeUpdate(previous, add.RootElement, ObservedAt.AddMinutes(1));
        Assert.Null(updated.ResetsAt);
        Assert.Null(updated.WindowDurationMinutes);
        Assert.Equal(new QuotaWindowSnapshot(12, 88, 10080, null), updated.SecondaryWindow);
        using var invalid = JsonDocument.Parse("""{"rateLimits":{"secondary":{"usedPercent":"x"}}}""");
        Assert.Same(previous, parser.MergeUpdate(previous, invalid.RootElement, ObservedAt.AddMinutes(1)));
    }

    [Fact]
    public void ParseReadResult_SelectsCodexBucketAndCalculatesRemaining()
    {
        using var document = JsonDocument.Parse("""
        {
          "rateLimitsByLimitId": {
            "codex": {
              "primary": {
                "usedPercent": 4,
                "windowDurationMins": 10080,
                "resetsAt": 1784509505
              }
            },
            "codex_bengalfox": {
              "primary": { "usedPercent": 81 }
            }
          }
        }
        """);

        var snapshot = new QuotaParser().ParseReadResult(document.RootElement, ObservedAt);

        Assert.Equal(96, snapshot.RemainingPercent);
        Assert.Equal(4, snapshot.UsedPercent);
        Assert.Equal(10080, snapshot.WindowDurationMinutes);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1784509505), snapshot.ResetsAt);
        Assert.Equal(ObservedAt, snapshot.ObservedAt);
    }

    [Fact]
    public void ParseReadResult_FallsBackToLegacyRateLimitsBucket()
    {
        using var document = JsonDocument.Parse("""
        {
          "rateLimits": {
            "limitId": "codex",
            "primary": {
              "usedPercent": 27,
              "windowDurationMins": 300,
              "resetsAt": null
            }
          }
        }
        """);

        var snapshot = new QuotaParser().ParseReadResult(document.RootElement, ObservedAt);

        Assert.Equal(73, snapshot.RemainingPercent);
        Assert.Equal(300, snapshot.WindowDurationMinutes);
        Assert.Null(snapshot.ResetsAt);
    }

    [Fact]
    public void ParseReadResult_PlusPreservesFiveHourPrimaryAndWeeklySecondary()
    {
        using var document = JsonDocument.Parse("""
        {
          "rateLimitsByLimitId": {
            "codex": {
              "secondary": {
                "usedPercent": 34,
                "windowDurationMins": 10080,
                "resetsAt": 1785114305
              },
              "primary": {
                "usedPercent": 12,
                "windowDurationMins": 300,
                "resetsAt": 1784509505
              }
            }
          }
        }
        """);

        var snapshot = new QuotaParser().ParseReadResult(document.RootElement, ObservedAt);

        Assert.Equal(12, snapshot.UsedPercent);
        Assert.Equal(88, snapshot.RemainingPercent);
        Assert.Equal(300, snapshot.WindowDurationMinutes);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1784509505), snapshot.ResetsAt);
        Assert.NotNull(snapshot.SecondaryWindow);
        Assert.Equal(34, snapshot.SecondaryWindow.UsedPercent);
        Assert.Equal(66, snapshot.SecondaryWindow.RemainingPercent);
        Assert.Equal(10080, snapshot.SecondaryWindow.WindowDurationMinutes);
        Assert.Equal(
            DateTimeOffset.FromUnixTimeSeconds(1785114305),
            snapshot.SecondaryWindow.ResetsAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"secondary\": null")]
    public void ParseReadResult_ProWeeklyOnlyAllowsAbsentOrNullSecondary(
        string secondaryJson)
    {
        using var document = JsonDocument.Parse($$"""
        {
          "rateLimits": {
            "primary": {
              "usedPercent": 21,
              "windowDurationMins": 10080,
              "resetsAt": 1785114305
            }{{secondaryJson}}
          }
        }
        """);

        var snapshot = new QuotaParser().ParseReadResult(document.RootElement, ObservedAt);

        Assert.Equal(21, snapshot.UsedPercent);
        Assert.Equal(79, snapshot.RemainingPercent);
        Assert.Equal(10080, snapshot.WindowDurationMinutes);
        Assert.Null(snapshot.SecondaryWindow);
    }

    [Fact]
    public void ParseReadResult_IgnoresIncompleteSecondaryWithoutLosingPrimary()
    {
        using var document = JsonDocument.Parse("""
        {
          "rateLimits": {
            "primary": {
              "usedPercent": 21,
              "windowDurationMins": 10080
            },
            "secondary": {
              "windowDurationMins": 300,
              "resetsAt": 1784509505
            }
          }
        }
        """);

        var snapshot = new QuotaParser().ParseReadResult(document.RootElement, ObservedAt);

        Assert.Equal(79, snapshot.RemainingPercent);
        Assert.Null(snapshot.SecondaryWindow);
    }

    [Theory]
    [InlineData(-10, 0, 100)]
    [InlineData(120, 100, 0)]
    public void ParseReadResult_ClampsUsedPercent(
        int input,
        int expectedUsed,
        int expectedRemaining)
    {
        using var document = JsonDocument.Parse($$"""
        { "rateLimits": { "primary": { "usedPercent": {{input}} } } }
        """);

        var snapshot = new QuotaParser().ParseReadResult(document.RootElement, ObservedAt);

        Assert.Equal(expectedUsed, snapshot.UsedPercent);
        Assert.Equal(expectedRemaining, snapshot.RemainingPercent);
    }

    [Fact]
    public void ParseReadResult_RejectsMissingPrimaryUsage()
    {
        using var document = JsonDocument.Parse("""
        { "rateLimits": { "primary": { "windowDurationMins": 300 } } }
        """);

        var error = Assert.Throws<InvalidDataException>(
            () => new QuotaParser().ParseReadResult(document.RootElement, ObservedAt));

        Assert.Contains("usedPercent", error.Message);
    }

    [Fact]
    public void MergeUpdate_RetainsFieldsMissingFromSparseNotification()
    {
        var previous = new QuotaSnapshot(
            UsedPercent: 4,
            RemainingPercent: 96,
            WindowDurationMinutes: 10080,
            ResetsAt: DateTimeOffset.FromUnixTimeSeconds(1784509505),
            ObservedAt: ObservedAt);
        using var document = JsonDocument.Parse("""
        {
          "rateLimits": {
            "limitId": "codex",
            "primary": { "usedPercent": 9 }
          }
        }
        """);
        var updatedAt = ObservedAt.AddMinutes(1);

        var snapshot = new QuotaParser().MergeUpdate(previous, document.RootElement, updatedAt);

        Assert.Equal(9, snapshot.UsedPercent);
        Assert.Equal(91, snapshot.RemainingPercent);
        Assert.Equal(previous.WindowDurationMinutes, snapshot.WindowDurationMinutes);
        Assert.Equal(previous.ResetsAt, snapshot.ResetsAt);
        Assert.Equal(updatedAt, snapshot.ObservedAt);
    }

    [Fact]
    public void MergeUpdate_MergesPrimaryAndSecondaryWindowsIndependently()
    {
        var previous = new QuotaSnapshot(
            UsedPercent: 12,
            RemainingPercent: 88,
            WindowDurationMinutes: 300,
            ResetsAt: DateTimeOffset.FromUnixTimeSeconds(1784509505),
            ObservedAt: ObservedAt,
            SecondaryWindow: new QuotaWindowSnapshot(
                UsedPercent: 34,
                RemainingPercent: 66,
                WindowDurationMinutes: 10080,
                ResetsAt: DateTimeOffset.FromUnixTimeSeconds(1785114305)));
        using var document = JsonDocument.Parse("""
        {
          "rateLimits": {
            "secondary": { "usedPercent": 40 },
            "primary": { "resetsAt": 1784513105 }
          }
        }
        """);
        var updatedAt = ObservedAt.AddMinutes(1);

        var snapshot = new QuotaParser().MergeUpdate(previous, document.RootElement, updatedAt);

        Assert.Equal(12, snapshot.UsedPercent);
        Assert.Equal(88, snapshot.RemainingPercent);
        Assert.Equal(300, snapshot.WindowDurationMinutes);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1784513105), snapshot.ResetsAt);
        Assert.NotNull(snapshot.SecondaryWindow);
        Assert.Equal(40, snapshot.SecondaryWindow.UsedPercent);
        Assert.Equal(60, snapshot.SecondaryWindow.RemainingPercent);
        Assert.Equal(10080, snapshot.SecondaryWindow.WindowDurationMinutes);
        Assert.Equal(
            DateTimeOffset.FromUnixTimeSeconds(1785114305),
            snapshot.SecondaryWindow.ResetsAt);
        Assert.Equal(updatedAt, snapshot.ObservedAt);
    }

    [Fact]
    public void MergeUpdate_AcceptsSecondaryOnlyNotificationAndExplicitClear()
    {
        var previous = new QuotaSnapshot(
            UsedPercent: 12,
            RemainingPercent: 88,
            WindowDurationMinutes: 300,
            ResetsAt: null,
            ObservedAt: ObservedAt,
            SecondaryWindow: new QuotaWindowSnapshot(34, 66, 10080, null));
        using var updateDocument = JsonDocument.Parse("""
        { "rateLimits": { "secondary": { "usedPercent": 41 } } }
        """);
        using var clearDocument = JsonDocument.Parse("""
        { "rateLimits": { "secondary": null } }
        """);

        var updated = new QuotaParser().MergeUpdate(
            previous,
            updateDocument.RootElement,
            ObservedAt.AddMinutes(1));
        var cleared = new QuotaParser().MergeUpdate(
            updated,
            clearDocument.RootElement,
            ObservedAt.AddMinutes(2));

        Assert.NotNull(updated.SecondaryWindow);
        Assert.Equal(41, updated.SecondaryWindow.UsedPercent);
        Assert.Equal(59, updated.SecondaryWindow.RemainingPercent);
        Assert.Null(cleared.SecondaryWindow);
        Assert.Equal(12, cleared.UsedPercent);
    }

    [Fact]
    public void MergeUpdate_ClearsStaleSecondaryWhenPrimaryBecomesWeekly()
    {
        var previous = new QuotaSnapshot(
            UsedPercent: 12,
            RemainingPercent: 88,
            WindowDurationMinutes: 300,
            ResetsAt: null,
            ObservedAt: ObservedAt,
            SecondaryWindow: new QuotaWindowSnapshot(34, 66, 10080, null));
        using var document = JsonDocument.Parse("""
        {
          "rateLimits": {
            "primary": {
              "usedPercent": 21,
              "windowDurationMins": 10080
            }
          }
        }
        """);

        var snapshot = new QuotaParser().MergeUpdate(
            previous,
            document.RootElement,
            ObservedAt.AddMinutes(1));

        Assert.Equal(21, snapshot.UsedPercent);
        Assert.Equal(79, snapshot.RemainingPercent);
        Assert.Equal(10080, snapshot.WindowDurationMinutes);
        Assert.Null(snapshot.SecondaryWindow);
    }

    [Fact]
    public void MergeUpdate_PreservesWeeklySecondaryForSparseFiveHourUpdate()
    {
        var previous = new QuotaSnapshot(
            UsedPercent: 12,
            RemainingPercent: 88,
            WindowDurationMinutes: 300,
            ResetsAt: null,
            ObservedAt: ObservedAt,
            SecondaryWindow: new QuotaWindowSnapshot(34, 66, 10080, null));
        using var document = JsonDocument.Parse("""
        {
          "rateLimits": {
            "primary": { "usedPercent": 15 }
          }
        }
        """);

        var snapshot = new QuotaParser().MergeUpdate(
            previous,
            document.RootElement,
            ObservedAt.AddMinutes(1));

        Assert.Equal(15, snapshot.UsedPercent);
        Assert.Equal(85, snapshot.RemainingPercent);
        Assert.NotNull(snapshot.SecondaryWindow);
        Assert.Equal(34, snapshot.SecondaryWindow.UsedPercent);
        Assert.Equal(10080, snapshot.SecondaryWindow.WindowDurationMinutes);
    }
}
