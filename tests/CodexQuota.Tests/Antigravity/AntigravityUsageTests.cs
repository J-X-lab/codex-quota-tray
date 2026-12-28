using CodexQuota.Antigravity;

namespace CodexQuota.Tests.Antigravity;

public sealed class AntigravityUsageTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 5, 0, 0, TimeSpan.Zero);

    private static string Usage(string buckets) => $$"""
        {
          "status": "SUCCESS", "num_turns": 0, "usage": { "total_tokens": 0 },
          "command": {
            "name": "usage",
            "data": {
              "groups": [
                {"name":"Claude and GPT models","buckets":[
                  {"id":"3p-5h","window":"5h","remaining_fraction":0.02},
                  {"id":"3p-weekly","window":"weekly","remaining_fraction":0.03}
                ]},
                {"name":"Gemini Models","buckets":[{{buckets}}]}
              ]
            }
          }
        }
        """;

    [Fact]
    public void PaidPlanUsesTheGeminiFiveHourLimitWithTheWeekAsSecondary()
    {
        var snapshot = AntigravityUsage.Parse(Usage("""
            {"id":"gemini-weekly","window":"weekly","remaining_fraction":0.412,"reset_time":"2027-01-02T03:00:00Z"},
            {"id":"gemini-5h","window":"5h","remaining_fraction":0.786,"reset_time":"2026-12-28T08:00:00Z"}
            """), Now);
        Assert.Equal(79, snapshot.RemainingPercent);
        Assert.Equal(21, snapshot.UsedPercent);
        Assert.Equal(300, snapshot.WindowDurationMinutes);
        Assert.Equal(Now.AddHours(3), snapshot.ResetsAt);
        Assert.Equal(41, snapshot.SecondaryWindow!.RemainingPercent);
        Assert.Equal(10080, snapshot.SecondaryWindow.WindowDurationMinutes);
        Assert.Equal(Now.AddDays(5).AddHours(-2), snapshot.SecondaryWindow.ResetsAt);
        Assert.Equal(Now, snapshot.ObservedAt);
        Assert.Null(snapshot.AccountStamp);
        Assert.Null(snapshot.Benefits);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("0.275", 28)]
    [InlineData("1", 100)]
    [InlineData("1.0052", 100)]
    public void WeeklyOnlyDoesNotInventAFiveHourWindowOrAnEpochReset(string value, int left)
    {
        var snapshot = AntigravityUsage.Parse(Usage($$"""
            {"id":"gemini-weekly","window":"weekly","remaining_fraction":{{value}},"reset_time":"1970-01-01T00:00:00Z"}
            """), Now);
        Assert.Equal(10080, snapshot.WindowDurationMinutes);
        Assert.Equal(left, snapshot.RemainingPercent);
        Assert.Equal(100 - left, snapshot.UsedPercent);
        Assert.Null(snapshot.SecondaryWindow);
        Assert.Null(snapshot.ResetsAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("""{"id":"gemini-weekly","remaining_fraction":null}""")]
    [InlineData("""{"id":"gemini-5h","remaining_count":12}""")]
    [InlineData("""{"id":"gemini-5h","disabled":true,"remaining_fraction":0.78}""")]
    [InlineData("""{"id":"3p-5h","window":"5h","remaining_fraction":0.5}""")]
    [InlineData("""{"id":"gemini-weekly","remaining_fraction":"NaN"}""")]
    public void MissingQuotaOrUnrelatedPoolsNeverLookLikeZero(string buckets)
    {
        var e = Assert.Throws<GeminiUsageException>(() => AntigravityUsage.Parse(Usage(buckets), Now));
        Assert.Equal(GeminiIssue.NoQuota, e.Issue);
    }

    [Fact]
    public void FailedCommandCannotSupplyAReading()
    {
        var failed = Usage("""{"id":"gemini-5h","remaining_fraction":0.6}""").Replace("SUCCESS", "FAILURE");
        Assert.Throws<GeminiUsageException>(() => AntigravityUsage.Parse(failed, Now));
        var login = Assert.Throws<GeminiUsageException>(() =>
            AntigravityUsage.Parse("""{"status":"ERROR","response":"Authentication required"}""", Now));
        Assert.Equal(GeminiIssue.SignIn, login.Issue);
    }

    [Fact]
    public void CliErrorsNeverExposeAccountVerificationLinks()
    {
        var issue = AntigravityUsage.Classify("Eligibility check failed: Verify your account to continue. https://example.org/private");
        Assert.Equal(GeminiIssue.VerifyAccount, issue);
        Assert.Equal(GeminiIssue.SignIn, AntigravityUsage.Classify("You are not logged into Antigravity."));
        Assert.Equal(GeminiIssue.Unavailable, AntigravityUsage.Classify("Eligibility check failed: Post: EOF"));
        Assert.Equal(GeminiIssue.ApiKey, AntigravityUsage.Classify("Unavailable with a Gemini API key"));
        Assert.Equal(GeminiIssue.OldCli, AntigravityUsage.Classify("unknown subcommand: usage"));
    }

    [Fact]
    public void CreditsRequireTheExactReadOnlySlashCommandAndRecognizeRealZero()
    {
        var start = AntigravityQuotaSource.Command(@"C:\Tools\agy.exe", credits: true);
        Assert.Equal(["-p", "/credits", "--output-format", "json"], start.ArgumentList);
        Assert.False(start.UseShellExecute);
        Assert.True(start.CreateNoWindow);
        const string sample = """
            {"status":"SUCCESS","command":{"name":"credits","data":{
            "plan_name":"Google AI Ultra","remaining_credits":12000,"upgrade_uri":"https://example.org/private"}}}
            """;
        Assert.Equal(new GeminiCredits(12000, "Ultra"), AntigravityUsage.ParseCredits(sample));
        Assert.Equal(new GeminiCredits(0, null), AntigravityUsage.ParseCredits(
            sample.Replace("12000", "0").Replace("Google AI Ultra", "other")));
        Assert.Null(AntigravityUsage.ParseCredits(sample.Replace("credits\"", "usage\"")));
        Assert.Null(AntigravityUsage.ParseCredits(sample.Replace("12000", "-1")));
        Assert.Null(AntigravityUsage.ParseCredits(sample.Replace("remaining_credits", "remaining_amount")));
        Assert.Null(AntigravityUsage.ParseCredits(sample.Replace("SUCCESS", "FAILURE")));
        Assert.Null(AntigravityUsage.ParseCredits(""));
        Assert.True(AntigravityUsage.CreditsUnsupported("No credit information is available for this account."));
        Assert.False(AntigravityUsage.CreditsUnsupported("network error"));
    }

    [Fact]
    public void OnlyStartsTheQuotaSubcommandFromAnAbsoluteExecutablePath()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var directory = Path.Combine(root, "agy", "bin");
        Directory.CreateDirectory(directory);
        var exe = Path.Combine(directory, "agy.exe");
        try
        {
            Assert.Null(AntigravityQuotaSource.Resolve(".;agy", root));
            File.WriteAllBytes(exe, []);
            Assert.Equal(exe, AntigravityQuotaSource.Resolve(null, root));
            Assert.Equal(exe, AntigravityQuotaSource.Resolve($"relative;\"{directory}\"", ""));
            var start = AntigravityQuotaSource.Command(exe);
            Assert.True(start.CreateNoWindow);
            Assert.False(start.UseShellExecute);
            Assert.Equal(exe, start.FileName);
            Assert.Equal(["usage", "--json"], start.ArgumentList);
            Assert.True(start.RedirectStandardInput && start.RedirectStandardOutput && start.RedirectStandardError);
        }
        finally
        {
            if (File.Exists(exe)) File.Delete(exe);
            Directory.Delete(directory);
            Directory.Delete(Path.Combine(root, "agy"));
            Directory.Delete(root);
        }
    }
}
