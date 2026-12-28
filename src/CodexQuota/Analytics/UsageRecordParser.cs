using System.Security.Cryptography;
using System.Text.Json;

namespace CodexQuota.Analytics;

internal readonly record struct UsageResponse(
    Guid Id,
    DateTimeOffset Timestamp,
    string Model,
    TokenTotals Totals);

internal enum RowType
{
    Ignored,
    Legacy,
    Invalid,
    Response
}

internal static class UsageRecordParser
{
    private const int MaxModelLength = 64;
    private const int MaxIdLength = 256;
    private const long MaxTokensPerResponse = 10_000_000_000;

    public static RowType TryRead(
        ReadOnlyMemory<byte> line,
        bool checkLegacy,
        out UsageResponse response,
        out DateTimeOffset timestamp)
    {
        response = default;
        timestamp = default;
        line = line.Span.StartsWith("\uFEFF"u8) ? line[3..] : line;
        if (line.Span.IndexOf("\"token_usage_record\""u8) < 0 &&
            !(checkLegacy && line.Span.IndexOf("\"token_count\""u8) >= 0))
        {
            return RowType.Ignored;
        }

        try
        {
            using var document = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 16 });
            var root = document.RootElement;
            if (!Get(root, "type", JsonValueKind.String, out var type))
            {
                return RowType.Ignored;
            }

            var hasTime = Get(root, "timestamp", JsonValueKind.String, out var at) &&
                          at.TryGetDateTimeOffset(out timestamp);
            var hasPayload = Get(root, "payload", JsonValueKind.Object, out var payload);
            if (type.ValueEquals("token_usage_record"))
            {
                return hasTime && hasPayload && TryParse(payload, timestamp, out response)
                    ? RowType.Response : RowType.Invalid;
            }

            return checkLegacy && hasTime && type.ValueEquals("event_msg") &&
                   Get(payload, "type", JsonValueKind.String, out var evt) && evt.ValueEquals("token_count")
                ? RowType.Legacy : RowType.Ignored;
        }
        // JsonElement.GetString also throws InvalidOperationException for invalid UTF-8 or
        // unmatched escaped surrogates. Never propagate damaged user-controlled text to the UI.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return RowType.Invalid;
        }
    }

    private static bool TryParse(JsonElement payload, DateTimeOffset timestamp, out UsageResponse response)
    {
        response = default;
        if (!Get(payload, "response_id", JsonValueKind.String, out var id) ||
            !Get(payload, "usage", JsonValueKind.Object, out var usage) ||
            !Count(usage, "input_tokens", out var input) ||
            !Count(usage, "output_tokens", out var output) ||
            !Count(usage, "total_tokens", out var total) ||
            !Count(usage, "cached_input_tokens", out var cached, optional: true) ||
            !Count(usage, "reasoning_output_tokens", out var reasoning, optional: true) ||
            cached > input || reasoning > output || total < Math.Max(input, output))
        {
            return false;
        }

        Span<byte> identifier = stackalloc byte[MaxIdLength];
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        var value = id.GetString();
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxIdLength || !value.All(char.IsAscii))
        {
            return false;
        }

        var length = System.Text.Encoding.ASCII.GetBytes(value, identifier);
        SHA256.HashData(identifier[..length], digest);
        var totals = new TokenTotals(input, cached, output, reasoning, total, 1);
        response = new UsageResponse(new Guid(digest[..16]), timestamp, ReadModel(payload), totals);
        return true;
    }

    internal static string ReadModel(JsonElement payload)
    {
        var name = Get(payload, "model", JsonValueKind.String, out var item) ? item.GetString() : null;
        return name is { Length: > 0 and <= MaxModelLength } &&
               name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ':' or '/')
            ? name : "未知模型";
    }

    internal static bool Count(JsonElement usage, string name, out long tokens, bool optional = false)
    {
        tokens = 0;
        if (!usage.TryGetProperty(name, out var value))
        {
            return optional;
        }

        return value.ValueKind == JsonValueKind.Number &&
               value.TryGetInt64(out tokens) && tokens is >= 0 and <= MaxTokensPerResponse;
    }

    private static bool Get(JsonElement element, string name, JsonValueKind kind, out JsonElement result)
    {
        result = default;
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(name, out result) && result.ValueKind == kind;
    }
}
