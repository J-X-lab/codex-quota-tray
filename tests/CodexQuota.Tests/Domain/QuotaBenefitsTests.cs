using System.Text.Json;
using CodexQuota.Domain;

namespace CodexQuota.Tests.Domain;

public sealed class QuotaBenefitsTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    [Fact]
    public void AccountStamp_IsStablePrivateAndRejectsUpdatesForOtherAccounts()
    {
        const string source = """
        {"accountId":"account-one","rateLimits":{"primary":{"usedPercent":25}}}
        """;
        var previous = Read(source);
        var other = Read(source.Replace("account-one", "account-two", StringComparison.Ordinal));
        Assert.NotNull(previous.AccountStamp);
        Assert.Equal(16, previous.AccountStamp.Length);
        Assert.Equal(Read(source).AccountStamp, previous.AccountStamp);
        Assert.NotEqual(other.AccountStamp, previous.AccountStamp);
        Assert.DoesNotContain("account-one", previous.ToString());
        Assert.DoesNotContain(previous.AccountStamp, previous.ToString());
        Assert.DoesNotContain(previous.AccountStamp, JsonSerializer.Serialize(previous));

        var parser = new QuotaParser();
        using var partial = JsonDocument.Parse("""{"rateLimits":{"primary":{"usedPercent":27}}}""");
        var next = parser.MergeUpdate(previous, partial.RootElement, Now.AddMinutes(1));
        Assert.Equal(previous.AccountStamp, next.AccountStamp);
        using var wrong = JsonDocument.Parse("""
        {"accountId":"account-two","rateLimits":{"primary":{"usedPercent":28}}}
        """);
        Assert.Same(next, parser.MergeUpdate(next, wrong.RootElement, Now.AddMinutes(2)));
    }

    [Fact]
    public void InvalidEscapedUtf16CannotDiscardMainQuotaOrOverwriteStampedAccounts()
    {
        var snapshot = Read("""
        {
          "accountId":"account-A",
          "rateLimits":{"primary":{"usedPercent":12},"planType":"\ud800",
             "credits":{"hasCredits":true,"balance":"\ud800"}},
          "rateLimitResetCredits":{"availableCount":1,"credits":[{"status":"\ud800","expiresAt":1800007200}]}
        }
        """);
        Assert.Equal(new QuotaBenefits(null, null, 1, null), snapshot.Benefits);
        using var corrupted = JsonDocument.Parse("""
        {"accountId":"\ud800","rateLimits":{"primary":{"usedPercent":63}}}
        """);
        Assert.Same(snapshot, new QuotaParser().MergeUpdate(snapshot, corrupted.RootElement, Now));
    }

    [Fact]
    public void Read_PreservesAuthoritativeCountAndOnlyNextAvailableFutureExpiry()
    {
        var snapshot = Read("""
        {
          "accountId":"not-for-display",
          "rateLimits":{"limitId":"spark","primary":{"usedPercent":70},"planType":"plus"},
          "rateLimitsByLimitId":{"codex":{
            "planType":"prolite","primary":{"usedPercent":5},
            "credits":{"hasCredits":true,"unlimited":false,"balance":"12.50"}
          }},
          "rateLimitResetCredits":{"availableCount":13,"credits":[
            null, {}, {"id":"not-for-display","status":"available","expiresAt":1800007200},
            {"status":"available","expiresAt":1800000000},
            {"status":"available","expiresAt":null},
            {"status":"redeemed","expiresAt":1800000001},
            {"status":"available","expiresAt":9223372036854775807},
            {"status":"available","expiresAt":1800003600}
          ]}
        }
        """);
        Assert.Equal(new QuotaBenefits("Pro Lite", 12.50M, 13, Now.AddHours(1)), snapshot.Benefits);
        Assert.DoesNotContain("not-for-display", snapshot.ToString());
    }

    [Theory]
    [InlineData("plus", "Plus")]
    [InlineData("pro", "Pro")]
    [InlineData("business", "Business")]
    [InlineData("free", "Free")]
    [InlineData("go", "Go")]
    [InlineData("team", "Team")]
    [InlineData("edu", "Edu")]
    [InlineData("enterprise", "Enterprise")]
    [InlineData("unknown-email@example.com", null)]
    public void Read_OnlyDisplaysRecognizedPlanNames(string plan, string? expected)
    {
        var snapshot = Read($$"""
        { "rateLimits": { "planType":"{{plan}}", "primary":{"usedPercent":20} } }
        """);
        Assert.Equal(expected, snapshot.Benefits?.PlanName);
    }

    [Theory]
    [InlineData("""{"hasCredits":true,"balance":"0"}""")]
    [InlineData("""{"hasCredits":true,"balance":-1}""")]
    [InlineData("""{"hasCredits":true,"balance":"12,25"}""")]
    [InlineData("""{"hasCredits":false,"balance":"23"}""")]
    [InlineData("""{"hasCredits":true,"unlimited":true,"balance":"23"}""")]
    [InlineData("""{"hasCredits":true,"balance":{}}""")]
    [InlineData("null")]
    public void Read_DoesNotAdvertiseUnavailableOrInvalidBalances(string credits)
    {
        var snapshot = Read($$"""
        {
          "rateLimits": { "primary":{"usedPercent":20}, "credits":{{credits}} },
          "rateLimitResetCredits": { "availableCount":-1, "credits":[{}] }
        }
        """);
        Assert.Null(snapshot.Benefits);
    }

    [Fact]
    public void Read_NoInventedExpiryForZeroOrCountOnly()
    {
        var zero = Read("""
        {
          "rateLimits":{"primary":{"usedPercent":10}},
          "rateLimitResetCredits":{"availableCount":0,"credits":[{"status":"available","expiresAt":1800000100}]}
        }
        """);
        var countOnly = Read("""
        {
          "rateLimits":{"primary":{"usedPercent":10}},
          "rateLimitResetCredits":{"availableCount":5,"credits":null}
        }
        """);
        Assert.Equal(new QuotaBenefits(null, null, 0, null), zero.Benefits);
        Assert.Equal(new QuotaBenefits(null, null, 5, null), countOnly.Benefits);
    }

    [Fact]
    public void CountOnlyEventsRetainAnUnexpiredVoucherUntilExplicitDetailsOrCountChange()
    {
        var parser = new QuotaParser();
        var previous = Read("""
        {
          "rateLimits":{"primary":{"usedPercent":10}},
          "rateLimitResetCredits":{"availableCount":1,"credits":[{"status":"available","expiresAt":1800007200}]}
        }
        """);
        DateTimeOffset? Expiry(string credits, int minutes = 1)
        {
            using var update = JsonDocument.Parse($$"""
            {"rateLimits":{"primary":{"usedPercent":11} }, "rateLimitResetCredits":{{credits}} }
            """);
            return parser.MergeUpdate(previous, update.RootElement, Now.AddMinutes(minutes)).Benefits!.NextResetExpiry;
        }

        Assert.Equal(Now.AddHours(2), Expiry("""{"availableCount":1}"""));
        Assert.Equal(Now.AddHours(2), Expiry("""{"availableCount":1,"credits":null}"""));
        Assert.Equal(Now.AddHours(2), Expiry("""{"availableCount":1,"credits":[]}"""));
        Assert.Null(Expiry("""{"availableCount":1}""", 120));
        Assert.Null(Expiry("""{"availableCount":0}"""));
        Assert.Null(Expiry("""{"availableCount":2}"""));
        Assert.Null(Expiry("""{"availableCount":1,"credits":[{"status":"redeemed","expiresAt":1800007200}]}"""));
        Assert.Null(Expiry("""{"availableCount":1,"credits":[{"status":"available","expiresAt":1800000000}]}"""));
        Assert.Equal(Now.AddHours(1),
            Expiry("""{"availableCount":1,"credits":[{"status":"available","expiresAt":1800003600}]}"""));
    }

    [Fact]
    public void Merge_SparseEventsKeepBenefitsUntilExplicitChangeOrFullRead()
    {
        var previous = Read("""
        {
          "rateLimits":{"primary":{"usedPercent":10},"planType":"plus","credits":{"hasCredits":true,"balance":4.25}},
          "rateLimitResetCredits":{"availableCount":1,"credits":[{"status":"available","expiresAt":1800007200}]}
        }
        """);
        using var partial = JsonDocument.Parse("""
        {"rateLimits":{"primary":{"usedPercent":15},"credits":null,"planType":null}}
        """);
        using var exhausted = JsonDocument.Parse("""
        {"rateLimits":{"credits":{"hasCredits":false,"balance":"0"}},"rateLimitResetCredits":{"availableCount":0}}
        """);
        var parser = new QuotaParser();
        var next = parser.MergeUpdate(previous, partial.RootElement, Now.AddMinutes(1));
        var depleted = parser.MergeUpdate(next, exhausted.RootElement, Now.AddMinutes(2));
        Assert.Equal(new QuotaBenefits("Plus", 4.25M, 1, Now.AddHours(2)), next.Benefits);
        Assert.Equal(15, next.UsedPercent);
        Assert.Equal(new QuotaBenefits("Plus", null, 0, null), depleted.Benefits);
    }

    private static QuotaSnapshot Read(string json)
    {
        using var data = JsonDocument.Parse(json);
        return new QuotaParser().ParseReadResult(data.RootElement, Now);
    }
}
