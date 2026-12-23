using System.Globalization;
using System.Text.Json;

namespace CodexQuota.Domain;

public sealed record QuotaBenefits(
    string? PlanName,
    decimal? CreditBalance,
    int? ResetCount,
    DateTimeOffset? NextResetExpiry);

internal static class QuotaBenefitsReader
{
    // Notifications can contain only a window. Only full reads replace absent metadata.
    internal static QuotaBenefits? Read(
        JsonElement result,
        JsonElement bucket,
        DateTimeOffset observedAt,
        QuotaBenefits? previous,
        bool isUpdate)
    {
        var defaults = isUpdate ? previous : null;
        var plan = ReadPlan(bucket) ?? defaults?.PlanName;
        var balance = ReadCredits(bucket, defaults?.CreditBalance);
        var count = defaults?.ResetCount;
        var expiry = defaults?.NextResetExpiry;
        if (result.TryGetProperty("rateLimitResetCredits", out var resets) &&
            resets.ValueKind == JsonValueKind.Object &&
            resets.TryGetProperty("availableCount", out var available) &&
            available.ValueKind == JsonValueKind.Number &&
            available.TryGetInt32(out var number) && number >= 0)
        {
            // The server can cap or omit detail rows; their count is not the balance.
            count = number;
            var knownExpiry = previous?.ResetCount == number ? previous.NextResetExpiry : null;
            expiry = number == 0 ? null : EarliestExpiry(resets, observedAt, knownExpiry);
        }

        if (plan is null && balance is null && count is null)
        {
            return null;
        }

        return new QuotaBenefits(plan, balance, count, expiry);
    }

    private static string? ReadPlan(JsonElement bucket)
    {
        if (!bucket.TryGetProperty("planType", out var plan) ||
            plan.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return ProtocolJson.Text(plan)?.ToLowerInvariant() switch
        {
            "free" => "Free",
            "go" => "Go",
            "plus" => "Plus",
            "pro" => "Pro",
            "prolite" or "pro_lite" => "Pro Lite",
            "business" => "Business",
            "team" => "Team",
            "enterprise" => "Enterprise",
            "edu" => "Edu",
            _ => null
        };
    }

    private static decimal? ReadCredits(JsonElement bucket, decimal? previous)
    {
        if (!bucket.TryGetProperty("credits", out var credits) ||
            credits.ValueKind != JsonValueKind.Object ||
            !credits.TryGetProperty("hasCredits", out var hasCredits) ||
            hasCredits.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return previous;
        }

        if (hasCredits.ValueKind == JsonValueKind.False ||
            credits.TryGetProperty("unlimited", out var unlimited) && unlimited.ValueKind == JsonValueKind.True ||
            !credits.TryGetProperty("balance", out var balance))
        {
            return null;
        }

        var amount = balance.ValueKind switch
        {
            JsonValueKind.Number when balance.TryGetDecimal(out var number) => number,
            JsonValueKind.String when decimal.TryParse(
                ProtocolJson.Text(balance), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                out var value) => value,
            _ => 0M
        };
        return amount > 0 ? amount : null;
    }

    private static DateTimeOffset? EarliestExpiry(JsonElement resets, DateTimeOffset now, DateTimeOffset? knownExpiry)
    {
        // A read can confirm the balance while omitting details. Explicit rows always take precedence.
        if (!resets.TryGetProperty("credits", out var details) ||
            details.ValueKind == JsonValueKind.Null ||
            details.ValueKind == JsonValueKind.Array && details.GetArrayLength() == 0)
        {
            return knownExpiry > now ? knownExpiry : null;
        }
        if (details.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        DateTimeOffset? first = null;
        foreach (var row in details.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object ||
                !row.TryGetProperty("status", out var status) ||
                ProtocolJson.Text(status) != "available" ||
                !row.TryGetProperty("expiresAt", out var expiresAt) ||
                expiresAt.ValueKind != JsonValueKind.Number ||
                !expiresAt.TryGetInt64(out var seconds) ||
                seconds <= now.ToUnixTimeSeconds() ||
                seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
            {
                continue;
            }

            var expiry = DateTimeOffset.FromUnixTimeSeconds(seconds);
            if (first is null || expiry < first)
            {
                first = expiry;
            }
        }

        return first;
    }
}
