using System.Text.Json;

namespace CodexQuota.SystemIntegration;

// Fast path for the canonical JSONL rows written by the tray. A change in field order,
// casing, optional columns or value type uses the compatible serializer instead.
internal sealed class QuotaHistoryRowReader
{
    private string? _lastKey;

    internal QuotaHistoryEntry Parse(ReadOnlySpan<byte> line, JsonSerializerOptions options)
    {
        var reader = new Utf8JsonReader(line);
        if (reader.Read() && reader.TokenType == JsonTokenType.StartObject &&
            reader.Read() && reader.TokenType == JsonTokenType.PropertyName &&
            reader.ValueTextEquals("accountKey"u8) &&
            reader.Read() && reader.TokenType == JsonTokenType.String)
        {
            if (_lastKey is null || !reader.ValueTextEquals(_lastKey))
            {
                _lastKey = reader.GetString();
            }

            if (TryReadLong(ref reader, "observedAtUnixSeconds"u8, out var at) &&
                TryReadLong(ref reader, "usedPercent"u8, out var used) && used is >= 0 and <= 100 &&
                TryReadLong(ref reader, "windowDurationMinutes"u8, out var duration) &&
                reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject && !reader.Read())
                {
                    return new QuotaHistoryEntry(_lastKey!, at, (int)used, duration);
                }
                if (reader.TokenType == JsonTokenType.PropertyName &&
                    reader.ValueTextEquals("resetsAtUnixSeconds"u8) &&
                    reader.Read() && reader.TokenType == JsonTokenType.Number &&
                    reader.TryGetInt64(out var reset) &&
                    reader.Read() && reader.TokenType == JsonTokenType.EndObject && !reader.Read())
                {
                    return new QuotaHistoryEntry(_lastKey!, at, (int)used, duration, reset);
                }
            }
        }
        return JsonSerializer.Deserialize<QuotaHistoryEntry>(line, options);
    }

    private static bool TryReadLong(ref Utf8JsonReader reader, ReadOnlySpan<byte> name, out long value)
    {
        value = 0;
        return reader.Read() && reader.TokenType == JsonTokenType.PropertyName &&
            reader.ValueTextEquals(name) && reader.Read() && reader.TokenType == JsonTokenType.Number &&
            reader.TryGetInt64(out value);
    }
}
