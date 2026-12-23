using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CodexQuota.Domain;

public sealed class QuotaParser
{
    public QuotaSnapshot ParseReadResult(JsonElement result, DateTimeOffset observedAt) =>
        ParseReadResult(result, observedAt, null);

    internal QuotaSnapshot ParseReadResult(JsonElement result, DateTimeOffset observedAt, QuotaSnapshot? previous)
    {
        if (!TrySelectCodexBucket(result, out var bucket))
        {
            throw new InvalidDataException("Codex rate-limit response does not contain a codex bucket.");
        }

        if (!bucket.TryGetProperty("primary", out var primaryElement) ||
            !TryReadWindow(primaryElement, out var primary))
        {
            throw new InvalidDataException("Codex rate-limit response is missing primary.usedPercent.");
        }

        var stamp = ReadAccountStamp(result);
        var sameAccount = stamp != null && stamp == previous?.AccountStamp ? previous.Benefits : null;
        return new QuotaSnapshot(
            UsedPercent: primary.UsedPercent,
            RemainingPercent: primary.RemainingPercent,
            WindowDurationMinutes: primary.WindowDurationMinutes,
            ResetsAt: primary.ResetsAt,
            ObservedAt: observedAt,
            SecondaryWindow: ReadOptionalWindow(bucket, "secondary"),
            Benefits: QuotaBenefitsReader.Read(result, bucket, observedAt, sameAccount, isUpdate: false))
        {
            AccountStamp = stamp
        };
    }

    public QuotaSnapshot MergeUpdate(
        QuotaSnapshot previous,
        JsonElement parameters,
        DateTimeOffset observedAt)
    {
        if (!TrySelectCodexBucket(parameters, out var bucket) || !MatchesAccount(previous, parameters))
        {
            return previous;
        }

        var hasPrimaryUpdate = bucket.TryGetProperty("primary", out var primaryElement);
        var hasSecondaryUpdate = bucket.TryGetProperty("secondary", out var secondaryElement);
        var original = new QuotaWindowSnapshot(
            previous.UsedPercent,
            previous.RemainingPercent,
            previous.WindowDurationMinutes,
            previous.ResetsAt);
        var primary = hasPrimaryUpdate && primaryElement.ValueKind == JsonValueKind.Object
            ? MergeWindow(original, primaryElement)
            : original;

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
        else if (primary.WindowDurationMinutes != original.WindowDurationMinutes &&
            secondary?.WindowDurationMinutes is not null &&
            secondary.WindowDurationMinutes == primary.WindowDurationMinutes)
        {
            secondary = null;
        }

        var benefits = QuotaBenefitsReader.Read(parameters, bucket, observedAt, previous.Benefits, isUpdate: true);
        if (primary == original && secondary == previous.SecondaryWindow && benefits == previous.Benefits)
        {
            return previous;
        }

        return new QuotaSnapshot(
            UsedPercent: primary.UsedPercent,
            RemainingPercent: primary.RemainingPercent,
            WindowDurationMinutes: primary.WindowDurationMinutes,
            ResetsAt: primary.ResetsAt,
            ObservedAt: observedAt,
            SecondaryWindow: secondary,
            Benefits: benefits)
        {
            AccountStamp = previous.AccountStamp
        };
    }

    private static bool MatchesAccount(QuotaSnapshot previous, JsonElement parameters)
    {
        return !parameters.TryGetProperty("accountId", out var id) || id.ValueKind == JsonValueKind.Null ||
            ReadAccountStamp(parameters) is { } stamp && stamp == previous.AccountStamp;
    }

    private static string? ReadAccountStamp(JsonElement result)
    {
        if (!result.TryGetProperty("accountId", out var id) ||
            ProtocolJson.Text(id) is not { } accountId || string.IsNullOrWhiteSpace(accountId))
        {
            return null;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(accountId));
        return Convert.ToHexString(hash)[..16];
    }

    private static QuotaWindowSnapshot MergeWindow(
        QuotaWindowSnapshot previous,
        JsonElement update)
    {
        var used = previous.UsedPercent;
        if (update.TryGetProperty("usedPercent", out var usedElement) &&
            usedElement.ValueKind == JsonValueKind.Number && usedElement.TryGetInt32(out var rawUsed))
        {
            used = Math.Clamp(rawUsed, 0, 100);
        }

        var windowDuration = ReadDuration(update, previous.WindowDurationMinutes);
        var resetsAt = ReadReset(update, previous.ResetsAt);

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
            usedElement.ValueKind != JsonValueKind.Number || !usedElement.TryGetInt32(out var rawUsed))
        {
            return false;
        }

        var used = Math.Clamp(rawUsed, 0, 100);
        window = new QuotaWindowSnapshot(
            used,
            100 - used,
            ReadDuration(element),
            ReadReset(element));
        return true;
    }

    private static bool TrySelectCodexBucket(JsonElement result, out JsonElement bucket)
    {
        bucket = default;
        if (result.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (result.TryGetProperty("rateLimitsByLimitId", out var buckets) &&
            buckets.ValueKind == JsonValueKind.Object &&
            buckets.TryGetProperty("codex", out bucket) && IsCodex(bucket))
        {
            return true;
        }

        return result.TryGetProperty("rateLimits", out bucket) && IsCodex(bucket);
    }

    private static bool IsCodex(JsonElement bucket) =>
        bucket.ValueKind == JsonValueKind.Object &&
        (!bucket.TryGetProperty("limitId", out var id) || id.ValueKind == JsonValueKind.Null ||
            ProtocolJson.Text(id) == "codex");

    private static long? ReadDuration(JsonElement window, long? previous = null)
    {
        if (!window.TryGetProperty("windowDurationMins", out var value))
        {
            return previous;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var minutes) &&
            minutes > 0 && minutes <= TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerMinute
            ? minutes
            : previous;
    }

    private static DateTimeOffset? ReadReset(JsonElement window, DateTimeOffset? previous = null)
    {
        if (!window.TryGetProperty("resetsAt", out var value))
        {
            return previous;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var seconds) &&
            seconds >= DateTimeOffset.MinValue.ToUnixTimeSeconds() &&
            seconds <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : previous;
    }
}

internal static class ProtocolJson
{
    internal static string? Text(JsonElement value)
    {
        try
        {
            return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
        catch (InvalidOperationException)
        {
            // JsonDocument can accept an unpaired surrogate and fail only when unescaping it.
            return null;
        }
    }
}
