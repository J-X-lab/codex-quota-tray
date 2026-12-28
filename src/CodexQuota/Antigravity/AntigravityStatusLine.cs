using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;
using static CodexQuota.Antigravity.AntigravityUsage;

namespace CodexQuota.Antigravity;

// Optional agy statusLine command. Runs before the single-instance check and never starts a tray or agy.
internal static class AntigravityStatusLine
{
    internal const string Switch = "--agy-statusline";
    private const string Key = "GeminiStatusLine";
    private const int Capacity = 64 * 1024;
    internal static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(15);

    private sealed record Window(int Remaining, long Reset);
    private sealed record Status(DateTimeOffset At, string Stamp, string? Plan, Window? Short, Window? Week, int? Context);

    internal static string? Configuration(string path)
    {
        // agy invokes cmd /c on Windows. Reject expansion and command metacharacters even in quotes.
        if (!Path.IsPathFullyQualified(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            path.Any(c => char.IsControl(c) || "\"%!&|<>^".Contains(c))) return null;
        var config = new { statusLine = new { type = "command", command = $"\"{path}\" {Switch}", stack_with_default = true } };
        return JsonSerializer.Serialize(config, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    internal static void Capture(Stream input, IAppSettingsStore store, DateTimeOffset now)
    {
        try
        {
            var buffer = new byte[Capacity + 1];
            var length = input.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            if (length is 0 or > Capacity) return;
            using var doc = JsonDocument.Parse(buffer.AsMemory(0, length));
            var root = doc.RootElement;
            if (Text(root, "product") != "antigravity") return;
            var current = Parse(root, now);
            var old = Load(store);
            if (current == null)
            {
                if (old != null) store.Write(Key, "");
                return;
            }
            // State changes can arrive several times per second, even if no quota has changed.
            if (old != null && old.At <= now && now - old.At < TimeSpan.FromMinutes(1) &&
                current with { At = old.At } == old) return;
            store.Write(Key, JsonSerializer.Serialize(current));
        }
        catch (Exception e) when (Recoverable(e)) { }
    }

    private static Status? Parse(JsonElement root, DateTimeOffset now)
    {
        if (Text(root, "email")?.Trim() is not { Length: > 0 and <= 320 } email ||
            !root.TryGetProperty("quota", out var quota) || quota.ValueKind != JsonValueKind.Object) return null;
        var five = Read("gemini-5h");
        var week = Read("gemini-weekly");
        if (five == null && week == null) return null;

        int? used = null;
        if (root.TryGetProperty("context_window", out var context) && context.ValueKind == JsonValueKind.Object &&
            context.TryGetProperty("context_window_size", out var size) && size.ValueKind == JsonValueKind.Number &&
            size.TryGetInt64(out var capacity) && capacity > 0 &&
            context.TryGetProperty("current_usage", out var usage) && usage.ValueKind == JsonValueKind.Object &&
            context.TryGetProperty("used_percentage", out var percent) && percent.ValueKind == JsonValueKind.Number &&
            percent.TryGetDouble(out var value) && value is >= 0 and <= 100)
            used = (int)Math.Round(value, MidpointRounding.AwayFromZero);

        // Never copy the raw status line (which includes workspace, title and email) to storage.
        var bytes = Encoding.UTF8.GetBytes("agy/" + email.ToLowerInvariant());
        return new(now, Convert.ToHexString(SHA256.HashData(bytes)), Plan(Text(root, "plan_tier")), five, week, used);

        Window? Read(string key) =>
            quota.TryGetProperty(key, out var item) && TryReadBucket(item, out var left, out var reset) &&
            reset is { } deadline && deadline > now ? new(left, deadline.ToUnixTimeSeconds()) : null;
    }

    internal static QuotaSnapshot Attach(QuotaSnapshot snapshot, IAppSettingsStore store)
    {
        try
        {
            var status = Load(store);
            if (status?.Stamp is not { Length: 64 } stamp || !stamp.All(char.IsAsciiHexDigit) ||
                status.At > snapshot.ObservedAt || snapshot.ObservedAt - status.At > MaxAge) return snapshot;

            // A different terminal may have switched accounts. Match every active Gemini window
            // by deadline and balance. An unused window or an old status alone proves nothing.
            Window? shortWindow = null, week = null;
            if (!Match(snapshot.WindowDurationMinutes, snapshot.RemainingPercent, snapshot.ResetsAt) ||
                snapshot.SecondaryWindow is { } other && !Match(other.WindowDurationMinutes, other.RemainingPercent, other.ResetsAt) ||
                shortWindow == null && week == null || shortWindow != status.Short || week != status.Week)
                return snapshot;
            return snapshot with
            {
                AccountStamp = "agy-" + stamp,
                Benefits = Plan(status.Plan) is { } plan ? new(plan, null, null, null) : null,
                Context = status.Context is >= 0 and <= 100 ? new(status.At, status.Context.Value) : null
            };

            bool Match(long? duration, int remaining, DateTimeOffset? reset)
            {
                if (reset == null) return remaining == 100;
                if (reset <= snapshot.ObservedAt) return false;
                var window = new Window(remaining, reset.Value.ToUnixTimeSeconds());
                if (duration == QuotaHistoryWindowSelector.FiveHourDurationMinutes) shortWindow = window;
                else if (duration == QuotaHistoryWindowSelector.WeeklyDurationMinutes) week = window;
                else return false;
                return true;
            }
        }
        catch (Exception e) when (Recoverable(e)) { return snapshot; }
    }

    private static Status? Load(IAppSettingsStore store)
    {
        if (store.Read(Key) is not { Length: > 0 and <= 1024 } data) return null;
        try { return JsonSerializer.Deserialize<Status>(data); }
        catch (JsonException) { return null; }
    }

    private static bool Recoverable(Exception e) => e is IOException or SecurityException or UnauthorizedAccessException
        or ArgumentException or InvalidOperationException or JsonException or NotSupportedException;
}
