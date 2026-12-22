using System.Text;
using System.Text.Json;
using CodexQuota.Analytics;

namespace CodexQuota.Tests.Analytics;

internal sealed class UsageFixture : IDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 6, 22, 15, 7, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CodexQuota.Tests", Guid.NewGuid().ToString("N"));
    public string Root => _root;

    public LocalUsageService Service(TimeZoneInfo? zone = null, ScanLimits? limits = null) =>
        new(_root, new Clock(Now, zone ?? TimeZoneInfo.Utc), limits ?? ScanLimits.Default);

    public string Write(string contents, string name = "rollout-test.jsonl", string? directory = null)
    {
        var parent = Directory.CreateDirectory(Path.Combine(_root, directory ?? "2026/05/01"));
        var file = Path.Combine(parent.FullName, name);
        File.WriteAllText(file, contents, new UTF8Encoding(false));
        File.SetLastWriteTimeUtc(file, Now.UtcDateTime);
        return file;
    }

    public static string Usage(string id, int minutes = 0, string? model = "gpt-5.2", long input = 70,
        long cached = 50, long output = 30, long reasoning = 20) =>
        JsonSerializer.Serialize(new
        {
            timestamp = Now.AddMinutes(minutes),
            type = "token_usage_record",
            payload = new
            {
                response_id = id,
                model,
                usage = new
                {
                    input_tokens = input,
                    cached_input_tokens = cached,
                    output_tokens = output,
                    reasoning_output_tokens = reasoning,
                    total_tokens = input + output
                },
                turn_token_usage = new { total_tokens = 300 },
                thread_token_usage = new { total_tokens = 500 }
            }
        }) + "\n";

    public static string Event(int minutes = 0) =>
        JsonSerializer.Serialize(new
        {
            timestamp = Now.AddMinutes(minutes),
            type = "event_msg",
            payload = new { type = "token_count", info = new { last_token_usage = new { total_tokens = 100 } } }
        }) + "\n";

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class Clock(DateTimeOffset now, TimeZoneInfo zone) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => zone;
        public override DateTimeOffset GetUtcNow() => now;
    }
}
