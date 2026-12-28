using System.Text;
using System.Text.Json;
using CodexQuota.Antigravity;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;
using CodexQuota.UI.Dashboard;

namespace CodexQuota.Tests.Antigravity;

public class AntigravityStatusLineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 6, 0, 0, TimeSpan.Zero);
    private static readonly QuotaSnapshot Weekly = new(6, 94, 10080, Now.AddDays(1), Now);
    private const string Sample = """
        {
          "product":"antigravity","email":"User@Example.invalid","plan_tier":"Google AI Pro",
          "cwd":"private-project", "conversation_title":"confidential", "session_id":"sensitive",
          "context_window":{"used_percentage":23.6,"context_window_size":200000,"current_usage":{"output_tokens":9}},
          "quota":{"gemini-weekly":{"remaining_fraction":0.9378,"reset_time":"2026-12-29T06:00:00Z"},
          "3p-5h":{"remaining_fraction":0.4,"reset_time":"2026-12-28T07:00:00Z"}}
        }
        """;

    private sealed class Store : IAppSettingsStore
    {
        internal string? Data;
        internal int Writes;
        internal bool Blocked;
        public string? Read(string name) => Blocked ? throw new UnauthorizedAccessException() : Data;
        public void Write(string name, string value) { Data = value; Writes++; }
    }

    private static void Capture(Store store, string json = Sample, int seconds = 0)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        AntigravityStatusLine.Capture(stream, store, Now.AddSeconds(seconds));
    }

    [Fact]
    public void CapturesOnlyMinimalFieldsAndDebouncesTheStatusCommand()
    {
        var store = new Store();
        Capture(store);
        Capture(store, seconds: 12);
        Assert.Equal(1, store.Writes);
        Assert.NotNull(store.Data);
        foreach (var secret in new[] { "User", "@", "Example.invalid", "private-project", "confidential", "sensitive", "3p-", "output_tokens" })
            Assert.DoesNotContain(secret, store.Data, StringComparison.OrdinalIgnoreCase);
        var result = AntigravityStatusLine.Attach(Weekly, store);
        Assert.Equal("Pro", result.Benefits?.PlanName);
        Assert.Equal(24, result.Context?.UsedPercent);
        Assert.StartsWith("agy-", result.AccountStamp);
        Capture(store, Sample.Replace("User@", "user@"), 70);
        Assert.Equal(2, store.Writes);
        var next = Weekly with { ObservedAt = Now.AddSeconds(71) };
        Assert.Equal(result.AccountStamp, AntigravityStatusLine.Attach(next, store).AccountStamp);
        Capture(store, Sample.Replace("User@", "Second@"), 71);
        Assert.NotEqual(result.AccountStamp, AntigravityStatusLine.Attach(next, store).AccountStamp);
    }

    [Fact]
    public void NoOtherAccountOrStaleMetadataCanReplaceTheCurrentQuota()
    {
        var store = new Store();
        Capture(store);
        foreach (var candidate in new[]
        {
            Weekly with { RemainingPercent = 89 }, Weekly with { ResetsAt = null },
            Weekly with { ResetsAt = Now.AddDays(1).AddSeconds(1) }, Weekly with { ObservedAt = Now.AddMinutes(16) },
            Weekly with { ObservedAt = Now.AddMinutes(-1) }, Weekly with { WindowDurationMinutes = 300 }
        })
            Assert.Same(candidate, AntigravityStatusLine.Attach(candidate, store));
        var state = DashboardState.Initial with { Provider = QuotaProvider.Gemini, Now = Now,
            Snapshot = AntigravityStatusLine.Attach(Weekly, store) };
        Assert.NotNull(state.RecentContext);
        Assert.Null((state with { Now = Now.AddMinutes(16) }).RecentContext);
        Capture(store, Sample.Replace("email", "unrelated"));
        Assert.Same(Weekly, AntigravityStatusLine.Attach(Weekly, store));
    }

    [Fact]
    public void BothWindowsMustMatchAndUnknownPlansAreNeverShown()
    {
        var store = new Store();
        var dual = new QuotaSnapshot(60, 40, 300, Now.AddHours(1), Now, new(6, 94, 10080, Now.AddDays(1)));
        Capture(store, Sample.Replace("3p-5h", "gemini-5h").Replace("Google AI Pro", "personal-name")
            .Replace("current_usage", "other_usage"));
        var result = AntigravityStatusLine.Attach(dual, store);
        Assert.NotNull(result.AccountStamp);
        Assert.Null(result.Benefits);
        Assert.Null(result.Context);
        Assert.DoesNotContain("personal-name", store.Data);
        Assert.Same(Weekly, AntigravityStatusLine.Attach(Weekly, store));
        Assert.Null(AntigravityStatusLine.Attach(dual with { RemainingPercent = 39 }, store).AccountStamp);
        Assert.Null(AntigravityStatusLine.Attach(dual with
        {
            SecondaryWindow = dual.SecondaryWindow! with { ResetsAt = Now.AddDays(3) }
        }, store).AccountStamp);
    }

    [Fact]
    public void DisabledOrInvalidDataAndUnavailableRegistryDoNotBreakQuotaRefresh()
    {
        var store = new Store();
        foreach (var invalid in new[] { "", "null", "{}", "not-json", Sample + new string(' ', 65536),
            Sample.Replace("antigravity", "other"), Sample.Replace("gemini-weekly", "3p-weekly"),
            Sample.Replace("2026-12-29", "2026-12-23"),
            Sample.Replace("\"gemini-weekly\":{", "\"gemini-weekly\":{\"disabled\":true,") })
        {
            Capture(store, invalid);
            Assert.Same(Weekly, AntigravityStatusLine.Attach(Weekly, store));
        }
        Assert.Equal(0, store.Writes);
        store.Data = "malformed";
        Assert.Same(Weekly, AntigravityStatusLine.Attach(Weekly, store));
        store.Blocked = true;
        Capture(store);
        Assert.Same(Weekly, AntigravityStatusLine.Attach(Weekly, store));
    }

    [Fact]
    public void ConfigurationQuotesWindowsPathsAndPreservesTheBuiltInLine()
    {
        const string path = @"C:\工具 目录\CodexQuota-net8-x64.exe";
        using var doc = JsonDocument.Parse(AntigravityStatusLine.Configuration(path)!);
        var line = doc.RootElement.GetProperty("statusLine");
        Assert.True(line.GetProperty("stack_with_default").GetBoolean());
        Assert.Equal("command", line.GetProperty("type").GetString());
        Assert.Equal($"\"{path}\" --agy-statusline", line.GetProperty("command").GetString());
        foreach (var bad in new[] { "tool.exe", @"C:\%var%\app.exe", @"C:\foo&bar\app.exe", @"C:\tool.ps1", "C:\\tool\"\nother.exe" })
            Assert.Null(AntigravityStatusLine.Configuration(bad));
    }
}
