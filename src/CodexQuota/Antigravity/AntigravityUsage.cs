using System.Text.Json;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;

namespace CodexQuota.Antigravity;

internal enum GeminiIssue { MissingCli, OldCli, SignIn, VerifyAccount, ApiKey, NoQuota, Unavailable }

internal sealed class GeminiUsageException(GeminiIssue issue) : IOException(issue.ToString())
{
    internal GeminiIssue Issue { get; } = issue;
}

internal static class AntigravityUsage
{
    internal static QuotaSnapshot Parse(string json, DateTimeOffset now)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (Text(root, "status") != "SUCCESS")
            throw new GeminiUsageException(Classify(Text(root, "response") ?? ""));
        if (!Property(root, "command", out var command) || Text(command, "name") != "usage" ||
            !Property(command, "data", out var data) || !Property(data, "groups", out var groups) ||
            groups.ValueKind != JsonValueKind.Array)
            throw new GeminiUsageException(GeminiIssue.Unavailable);

        // Each model group has its own limits. Never combine Gemini with a third-party pool.
        foreach (var group in groups.EnumerateArray())
        {
            if (!Property(group, "buckets", out var buckets) || buckets.ValueKind != JsonValueKind.Array) continue;
            QuotaWindowSnapshot? shortWindow = null, week = null;
            foreach (var bucket in buckets.EnumerateArray())
            {
                var id = Text(bucket, "id");
                var window = id switch
                {
                    "gemini-5h" => "5h",
                    "gemini-weekly" => "weekly",
                    null when Text(group, "name") is "Gemini Models" or "Gemini" => Text(bucket, "window"),
                    _ => null
                };
                if (window is not ("5h" or "weekly") ||
                    !Property(bucket, "remaining_fraction", out var value) ||
                    value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var fraction) ||
                    !double.IsFinite(fraction)) continue;

                var remaining = (int)Math.Round(Math.Clamp(fraction, 0, 1) * 100, MidpointRounding.AwayFromZero);
                // Unused windows may have no deadline or a Unix epoch placeholder.
                DateTimeOffset? reset = Property(bucket, "reset_time", out var time) &&
                    time.ValueKind == JsonValueKind.String && time.TryGetDateTimeOffset(out var at) &&
                    at > DateTimeOffset.UnixEpoch ? at : null;
                if (window == "5h")
                    shortWindow = new(100 - remaining, remaining, QuotaHistoryWindowSelector.FiveHourDurationMinutes, reset);
                else
                    week = new(100 - remaining, remaining, QuotaHistoryWindowSelector.WeeklyDurationMinutes, reset);
            }
            if ((shortWindow ?? week) is { } first)
                return new(first.UsedPercent, first.RemainingPercent, first.WindowDurationMinutes, first.ResetsAt,
                    now, shortWindow == null ? null : week);
        }
        throw new GeminiUsageException(GeminiIssue.NoQuota);
    }

    private static bool Property(JsonElement parent, string key, out JsonElement value)
    {
        value = default;
        return parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(key, out value);
    }

    private static string? Text(JsonElement parent, string key) =>
        Property(parent, key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // CLI diagnostics can include a personal verification URL. Only expose known categories.
    internal static GeminiIssue Classify(string message)
    {
        bool Has(string value) => message.Contains(value, StringComparison.OrdinalIgnoreCase);
        if (Has("verify your account") || Has("verification required")) return GeminiIssue.VerifyAccount;
        if (Has("API key") || Has("GEMINI_API_KEY")) return GeminiIssue.ApiKey;
        if (Has("not logged in") || Has("not signed in") || Has("please log in") || Has("please sign in") ||
            Has("unauthenticated") || Has("authentication required"))
            return GeminiIssue.SignIn;
        if (Has("unknown command") || Has("unknown subcommand") || Has("flag provided but not defined"))
            return GeminiIssue.OldCli;
        return GeminiIssue.Unavailable;
    }
}
