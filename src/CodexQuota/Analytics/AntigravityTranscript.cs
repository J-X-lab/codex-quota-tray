using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CodexQuota.Analytics;

// An agy conversation can contain a compact transcript, a full mirror and chunks.
// Inspect exactly one log. Never follow workspace links, search tool outputs or open the conversation DB.
internal static class AntigravityTranscript
{
    internal static FileInfo? Find(DirectoryInfo conversation, ref bool partial)
    {
        try
        {
            if ((conversation.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            var generated = Path.Combine(conversation.FullName, ".system_generated");
            if (!PlainDirectory(generated)) return null;
            var logs = Path.Combine(generated, "logs");
            if (!PlainDirectory(logs)) return null;
            foreach (var name in new[] { "transcript.jsonl", "transcript_full.jsonl" })
            {
                var file = new FileInfo(Path.Combine(logs, name));
                if (file.Exists && (file.Attributes & FileAttributes.ReparsePoint) == 0 && file.Length > 0)
                    return file;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            partial = true;
        }
        return null;
    }

    private static bool PlainDirectory(string path)
    {
        var directory = new DirectoryInfo(path);
        return directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) == 0;
    }

    internal static RowType TryRead(ReadOnlyMemory<byte> line, string session, out UsageResponse response)
    {
        response = default;
        if (line.Span.StartsWith("\uFEFF"u8)) line = line[3..];
        if (line.Span.Trim((byte)' ').IsEmpty) return RowType.Ignored;

        try
        {
            using var document = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 64 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return RowType.Invalid;
            var type = Text(root, "type");
            var checkpoint = type == "CHECKPOINT";
            if (type != "PLANNER_RESPONSE" && !checkpoint) return RowType.Ignored;
            if (Text(root, "status") != "DONE") return RowType.Ignored;
            if (Text(root, "source") is { } source && source != (checkpoint ? "SYSTEM" : "MODEL"))
                return RowType.Ignored;
            if (checkpoint && !root.TryGetProperty("input_tokens", out _) && !root.TryGetProperty("output_tokens", out _))
                return RowType.Ignored;

            if (!root.TryGetProperty("step_index", out var step) || step.ValueKind != JsonValueKind.Number ||
                !step.TryGetInt64(out var index) || index < 0 ||
                !root.TryGetProperty("created_at", out var at) || at.ValueKind != JsonValueKind.String ||
                !at.TryGetDateTimeOffset(out var timestamp) ||
                !UsageRecordParser.Count(root, "input_tokens", out var fresh) ||
                !UsageRecordParser.Count(root, "output_tokens", out var output) ||
                !UsageRecordParser.Count(root, "cache_read_tokens", out var cached, optional: true) ||
                !UsageRecordParser.Count(root, "cache_write_tokens", out var written, optional: true))
                return RowType.Invalid;

            // In agy transcripts the input field is fresh input. Cache reads are separate;
            // a thinking count, when reported, is already part of the output.
            var input = fresh + cached + written;
            if (input + output == 0) return RowType.Ignored;
            var thinkingName = root.TryGetProperty("thinking_output_tokens", out _)
                ? "thinking_output_tokens" : "thinking_tokens";
            var hasThinking = UsageRecordParser.Count(root, thinkingName, out var thinking) && thinking <= output;
            var counts = new TokenTotals(input, cached, output, hasThinking ? thinking : 0, input + output, 1)
            {
                MissingReasoning = !hasThinking,
                MissingCache = !root.TryGetProperty("cache_read_tokens", out _)
            };
            var model = UsageRecordParser.ReadModel(root);
            if (checkpoint && model == "未知模型") model = "上下文压缩";
            var key = FormattableString.Invariant($"agy/{session}/{index}/{timestamp.UtcTicks}");
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(Encoding.UTF8.GetBytes(key), digest);
            response = new(new Guid(digest[..16]), timestamp, model, counts);
            return RowType.Response;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return RowType.Invalid;
        }
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
