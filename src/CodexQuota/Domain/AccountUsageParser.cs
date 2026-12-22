using System.Globalization;
using System.Text.Json;

namespace CodexQuota.Domain;

public sealed class AccountUsageParser
{
    public AccountUsageHistory Parse(JsonElement result)
    {
        if (!result.TryGetProperty("summary", out var summaryElement) ||
            summaryElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Codex usage response is missing summary.");
        }

        var daily = new List<DailyTokenUsage>();
        if (result.TryGetProperty("dailyUsageBuckets", out var buckets) &&
            buckets.ValueKind == JsonValueKind.Array)
        {
            foreach (var bucket in buckets.EnumerateArray())
            {
                if (!bucket.TryGetProperty("startDate", out var dateElement) ||
                    !bucket.TryGetProperty("tokens", out var tokensElement) ||
                    dateElement.ValueKind != JsonValueKind.String ||
                    !DateOnly.TryParseExact(
                        dateElement.GetString(),
                        "yyyy-MM-dd",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var date) ||
                    !tokensElement.TryGetInt64(out var tokens))
                {
                    continue;
                }

                daily.Add(new DailyTokenUsage(date, Math.Max(0, tokens)));
            }
        }

        daily.Sort((left, right) => left.StartDate.CompareTo(right.StartDate));
        var summary = new AccountUsageSummary(
            ReadNullableInt64(summaryElement, "lifetimeTokens"),
            ReadNullableInt64(summaryElement, "peakDailyTokens"),
            ReadNullableInt64(summaryElement, "currentStreakDays"),
            ReadNullableInt64(summaryElement, "longestStreakDays"),
            ReadNullableInt64(summaryElement, "longestRunningTurnSec"));
        return new AccountUsageHistory(daily, summary);
    }

    private static long? ReadNullableInt64(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) &&
        property.TryGetInt64(out var value)
            ? value
            : null;
}
