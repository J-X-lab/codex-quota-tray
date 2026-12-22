using System.Buffers;
using System.Diagnostics;
using System.Text.Json;

namespace CodexQuota.SystemIntegration;

internal sealed class QuotaHistoryJournal(string path, Func<string, FileAttributes>? inspect = null)
{
    private readonly Func<string, FileAttributes> _attributes = inspect ?? File.GetAttributes;
    private const int MaxLineBytes = 2048;
    private const int ReadBufferSize = 64 * 1024;
    private const long MaxFileSize = 64 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { MaxDepth = 8 };
    private readonly QuotaHistoryRowReader _rows = new();

    private bool _readOnly;
    private bool _needsLineBreak;
    private bool _compact;
    private (long Length, DateTime LastWrite) _loadedFile;
    internal bool PendingRewrite => _compact;
    internal bool ReloadRequested { get; private set; }

    internal bool HasChanged()
    {
        try
        {
            return !_readOnly && _loadedFile != Stamp();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Quota history metadata unavailable ({0}).", e.GetType().Name);
            return false;
        }
    }

    private (long, DateTime) Stamp()
    {
        EnsureLocalPath(path);
        var file = new FileInfo(path);
        return file.Exists ? (file.Length, file.LastWriteTimeUtc) : default;
    }

    // Walk root-first: even inspecting a descendant first could follow an ancestor's
    // junction. Missing components are allowed so the first run can create its folder.
    private void EnsureLocalPath(string candidate)
    {
        var root = Path.GetPathRoot(candidate);
        if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal) ||
            candidate.AsSpan(root.Length).Contains(':'))
        {
            throw new UnauthorizedAccessException("Quota history requires a local file.");
        }

        var components = new Stack<string>();
        for (string? part = candidate; part is not null; part = Path.GetDirectoryName(part))
        {
            components.Push(part);
        }
        while (components.TryPop(out var component))
        {
            try
            {
                if ((_attributes(component) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new UnauthorizedAccessException("Quota history rejects linked paths.");
                }
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                return;
            }
        }
    }

    internal bool TryLoad(DateTimeOffset cutoff, out QuotaHistoryIndex index)
    {
        index = new QuotaHistoryIndex();
        _compact = false;
        _needsLineBreak = false;
        _readOnly = false;
        ReloadRequested = false;
        try
        {
            _loadedFile = Stamp();
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                bufferSize: 1, FileOptions.SequentialScan);
            var length = Math.Min(_loadedFile.Length, stream.Length);
            EnsureLocalPath(path);
            if (length > MaxFileSize)
            {
                // Preserve an oversized or unexpected file. Never compact a partial view over it.
                _readOnly = true;
                stream.Position = length - MaxFileSize;
            }
            ReadLines(stream, index, cutoff.ToUnixTimeSeconds(), length - stream.Position);
            index.FinishImport();
            return true;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Quota history read unavailable ({0}).", e.GetType().Name);
            return false;
        }
    }

    private void ReadLines(Stream stream, QuotaHistoryIndex index, long cutoff, long budget)
    {
        var bytes = ArrayPool<byte>.Shared.Rent(ReadBufferSize + MaxLineBytes);
        var pending = 0;
        var skip = stream.Position > 0;
        try
        {
            while (budget > 0)
            {
                var length = stream.Read(bytes, pending, (int)Math.Min(budget, ReadBufferSize));
                if (length == 0)
                {
                    throw new EndOfStreamException("Quota history changed during loading.");
                }
                budget -= length;
                var remaining = bytes.AsSpan(0, pending + length);
                while (remaining.IndexOf((byte)'\n') is var end && end >= 0)
                {
                    if (!skip)
                    {
                        ReadOne(remaining[..end], index, cutoff);
                    }
                    skip = false;
                    remaining = remaining[(end + 1)..];
                }

                skip |= remaining.Length > MaxLineBytes;
                pending = skip ? 0 : remaining.Length;
                if (pending > 0)
                {
                    remaining.CopyTo(bytes);
                }
            }
            _needsLineBreak = skip || pending > 0;
            if (pending > 0)
            {
                ReadOne(bytes.AsSpan(0, pending), index, cutoff);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bytes, clearArray: true);
        }
    }

    private void ReadOne(ReadOnlySpan<byte> line, QuotaHistoryIndex index, long cutoff)
    {
        // Even the shortest supported JSON record is longer than 48 bytes.
        if (line.Length is < 48 or > MaxLineBytes)
        {
            return;
        }
        if (line.StartsWith("\uFEFF"u8))
        {
            line = line[3..];
        }

        try
        {
            var entry = _rows.Parse(line, Options);
            if (entry.IsValid(cutoff))
            {
                index.Import(entry);
            }
            else if (entry.ObservedAtUnixSeconds < cutoff)
            {
                _compact = true;
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // Discard only this malformed row, including a torn write at the end.
            Trace.TraceWarning("Ignored a malformed quota history entry.");
        }
    }

    internal void Save(List<QuotaHistoryEntry> updates, QuotaHistoryIndex index, bool expired)
    {
        if (_readOnly)
        {
            return;
        }

        try
        {
            RequireUnchangedSource();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            EnsureLocalPath(path);
            if (_compact || expired)
            {
                Rewrite(index);
                _compact = false;
            }
            else
            {
                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                EnsureLocalPath(path);
                if (_needsLineBreak)
                {
                    stream.WriteByte((byte)'\n');
                }
                WriteRows(stream, updates);
            }
            _loadedFile = Stamp();
            _needsLineBreak = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Keep the in-memory samples; retry atomically on a future write.
            _compact = true;
            Trace.TraceWarning("Quota history save unavailable ({0}).", e.GetType().Name);
        }
    }

    private void RequireUnchangedSource()
    {
        if (_loadedFile != Stamp())
        {
            ReloadRequested = true;
            throw new IOException("Quota history changed externally.");
        }
    }

    private void Rewrite(QuotaHistoryIndex index)
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        var created = false;
        try
        {
            EnsureLocalPath(temp);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write,
                       FileShare.None, ReadBufferSize))
            {
                created = true;
                EnsureLocalPath(temp);
                WriteRows(stream, index.Entries());
            }
            EnsureLocalPath(temp);
            RequireUnchangedSource();
            File.Move(temp, path, overwrite: true);
            created = false;
        }
        finally
        {
            if (created)
            {
                EnsureLocalPath(temp);
                File.Delete(temp);
            }
        }
    }

    private static void WriteRows(Stream stream, IEnumerable<QuotaHistoryEntry> rows)
    {
        // JsonSerializer flushes the JSON writer after each row. Flush into a
        // reusable row buffer, leaving the FileStream's write buffer intact.
        var buffer = new ArrayBufferWriter<byte>(512);
        using var writer = new Utf8JsonWriter(buffer);
        foreach (var entry in rows)
        {
            JsonSerializer.Serialize(writer, entry, Options);
            stream.Write(buffer.WrittenSpan);
            stream.WriteByte((byte)'\n');
            buffer.ResetWrittenCount();
            writer.Reset();
        }
    }
}
