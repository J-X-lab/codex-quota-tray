using System.Text.Json;

namespace CodexQuota.Domain;

public sealed class QuotaParser
{
    public QuotaSnapshot ParseReadResult(JsonElement result, DateTimeOffset observedAt)
    {
        var bucket = SelectCodexBucket(result);
        if (!bucket.TryGetProperty("primary", out var primaryElement) ||
            !TryReadWindow(primaryElement, out var primary))
        {
            throw new InvalidDataException("Codex rate-limit response is missing primary.usedPercent.");
        }

        return new QuotaSnapshot(
            UsedPercent: primary.UsedPercent,
            RemainingPercent: primary.RemainingPercent,
            WindowDurationMinutes: primary.WindowDurationMinutes,
            ResetsAt: primary.ResetsAt,
            ObservedAt: observedAt,
            SecondaryWindow: ReadOptionalWindow(bucket, "secondary"));
    }

    public QuotaSnapshot MergeUpdate(
        QuotaSnapshot previous,
        JsonElement parameters,
        DateTimeOffset observedAt)
    {
        if (!TrySelectUpdateBucket(parameters, out var bucket))
        {
            return previous;
        }

        var hasPrimaryUpdate = bucket.TryGetProperty("primary", out var primaryElement);
        var hasSecondaryUpdate = bucket.TryGetProperty("secondary", out var secondaryElement);
        if (!hasPrimaryUpdate && !hasSecondaryUpdate)
        {
            return previous;
        }

        var primary = new QuotaWindowSnapshot(
            previous.UsedPercent,
            previous.RemainingPercent,
            previous.WindowDurationMinutes,
            previous.ResetsAt);
        if (hasPrimaryUpdate && primaryElement.ValueKind == JsonValueKind.Object)
        {
            primary = MergeWindow(primary, primaryElement);
        }

        var secondary = previous.SecondaryWindow;
        if (hasSecondaryUpdate)
        {
            secondary = secondaryElement.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.Object when secondary is not null =>
                    MergeWindow(secondary, secondaryElement),
                JsonValueKind.Object when TryReadWindow(secondaryElement, out var parsed) =>
                    parsed,
                _ => secondary
            };
        }
        else if (hasPrimaryUpdate &&
            secondary?.WindowDurationMinutes is not null &&
            secondary.WindowDurationMinutes == primary.WindowDurationMinutes)
        {
            secondary = null;
        }

        return new QuotaSnapshot(
            UsedPercent: primary.UsedPercent,
            RemainingPercent: primary.RemainingPercent,
            WindowDurationMinutes: primary.WindowDurationMinutes,
            ResetsAt: primary.ResetsAt,
            ObservedAt: observedAt,
            SecondaryWindow: secondary);
    }

    private static QuotaWindowSnapshot MergeWindow(
        QuotaWindowSnapshot previous,
        JsonElement update)
    {
        var used = previous.UsedPercent;
        if (update.TryGetProperty("usedPercent", out var usedElement) &&
            usedElement.TryGetInt32(out var rawUsed))
        {
            used = Math.Clamp(rawUsed, 0, 100);
        }

        var windowDuration = update.TryGetProperty("windowDurationMins", out _)
            ? ReadNullableInt64(update, "windowDurationMins")
            : previous.WindowDurationMinutes;
        var resetsAt = update.TryGetProperty("resetsAt", out _)
            ? ReadUnixTime(update, "resetsAt")
            : previous.ResetsAt;

        return new QuotaWindowSnapshot(
            used,
            100 - used,
            windowDuration,
            resetsAt);
    }

    private static QuotaWindowSnapshot? ReadOptionalWindow(
        JsonElement bucket,
        string propertyName) =>
        bucket.TryGetProperty(propertyName, out var element) &&
        TryReadWindow(element, out var window)
            ? window
            : null;

    private static bool TryReadWindow(
        JsonElement element,
        out QuotaWindowSnapshot window)
    {
        window = default!;
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty("usedPercent", out var usedElement) ||
            !usedElement.TryGetInt32(out var rawUsed))
        {
            return false;
        }

        var used = Math.Clamp(rawUsed, 0, 100);
        window = new QuotaWindowSnapshot(
            used,
            100 - used,
            ReadNullableInt64(element, "windowDurationMins"),
            ReadUnixTime(element, "resetsAt"));
        return true;
    }

    private static JsonElement SelectCodexBucket(JsonElement result)
    {
        if (result.TryGetProperty("rateLimitsByLimitId", out var buckets) &&
            buckets.ValueKind == JsonValueKind.Object &&
            buckets.TryGetProperty("codex", out var codexBucket) &&
            codexBucket.ValueKind == JsonValueKind.Object)
        {
            return codexBucket;
        }

        if (result.TryGetProperty("rateLimits", out var legacyBucket) &&
            legacyBucket.ValueKind == JsonValueKind.Object)
        {
            return legacyBucket;
        }

        throw new InvalidDataException("Codex rate-limit response does not contain a codex bucket.");
    }

    private static bool TrySelectUpdateBucket(
        JsonElement parameters,
        out JsonElement bucket)
    {
        if (parameters.TryGetProperty("rateLimits", out bucket) &&
            bucket.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        if (parameters.TryGetProperty("rateLimitsByLimitId", out var buckets) &&
            buckets.ValueKind == JsonValueKind.Object &&
            buckets.TryGetProperty("codex", out bucket) &&
            bucket.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        bucket = default;
        return false;
    }

    private static long? ReadNullableInt64(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var value) ||
            value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.TryGetInt64(out var number) ? number : null;
    }

    private static DateTimeOffset? ReadUnixTime(JsonElement parent, string propertyName)
    {
        var unixSeconds = ReadNullableInt64(parent, propertyName);
        return unixSeconds is null
            ? null
            : DateTimeOffset.FromUnixTimeSeconds(unixSeconds.Value);
    }
}
