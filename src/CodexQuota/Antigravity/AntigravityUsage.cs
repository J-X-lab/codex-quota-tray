using System.Text.Json;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;

namespace CodexQuota.Antigravity;

internal enum GeminiIssue { MissingCli, OldCli, SignIn, VerifyAccount, ApiKey, NoQuota, Unavailable }
internal sealed record GeminiCredits(long Balance, string? Plan);

internal sealed class GeminiUsageException(GeminiIssue issue) : IOException(issue.ToString())
{
    internal GeminiIssue Issue { get; } = issue;
}

internal static class AntigravityUsage
{
    internal static string? Plan(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "free" or "google ai free" => "Free",
        "plus" or "google ai plus" => "Plus",
        "pro" or "google ai pro" => "Pro",
        "ultra" or "google ai ultra" => "Ultra",
        "team" or "gemini team" => "Team",
        "enterprise" or "gemini enterprise" => "Enterprise",
        _ => null
    };

    internal static bool CreditsUnsupported(string message) =>
        message.Contains("no credit information", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("credits aren't available", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("credits are not available", StringComparison.OrdinalIgnoreCase);

    internal static GeminiCredits? ParseCredits(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (Text(root, "status") != "SUCCESS" || !Property(root, "command", out var command) ||
            Text(command, "name") != "credits" || !Property(command, "data", out var data) ||
            !Property(data, "remaining_credits", out var amount) || amount.ValueKind != JsonValueKind.Number ||
            !amount.TryGetInt64(out var balance) || balance < 0) return null;
        return new(balance, Plan(Text(data, "plan_name")));
    }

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
                    !TryReadBucket(bucket, out var remaining, out var reset)) continue;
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

    internal static bool TryReadBucket(JsonElement bucket, out int remaining, out DateTimeOffset? reset)
    {
        remaining = 0;
        reset = null;
        if (Property(bucket, "disabled", out var disabled) && disabled.ValueKind == JsonValueKind.True ||
            !Property(bucket, "remaining_fraction", out var value) ||
            value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var fraction) ||
            !double.IsFinite(fraction)) return false;

        remaining = (int)Math.Round(Math.Clamp(fraction, 0, 1) * 100, MidpointRounding.AwayFromZero);
        // Unused windows may have no deadline or a Unix epoch placeholder.
        if (Property(bucket, "reset_time", out var time) &&
            time.ValueKind == JsonValueKind.String && time.TryGetDateTimeOffset(out var at) &&
            at > DateTimeOffset.UnixEpoch) reset = at;
        return true;
    }

    private static bool Property(JsonElement parent, string key, out JsonElement value)
    {
        value = default;
        return parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(key, out value);
    }

    internal static string? Text(JsonElement parent, string key) =>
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
