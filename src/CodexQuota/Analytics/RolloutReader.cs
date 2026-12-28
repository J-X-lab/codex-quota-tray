using System.Security.Cryptography;

namespace CodexQuota.Analytics;

internal sealed record RolloutSnapshot(
    long Length,
    long LastUpdated,
    long Offset,
    RolloutProbe Probe,
    UsageResponse[] Responses,
    DateTimeOffset[] Legacy,
    bool Partial,
    bool RowsDiscarded)
{
    public bool CanReuse(int maxRows) =>
        Responses.Length <= maxRows && (!RowsDiscarded || Responses.Length == maxRows);

    public bool IsCurrent(FileInfo file) =>
        Length == file.Length && LastUpdated == file.LastWriteTimeUtc.Ticks;

    public bool MissingData(DateTimeOffset from, DateTimeOffset to) =>
        Partial || Offset < Length ||
        Legacy.Any(at => at >= from && at <= to &&
            (Responses.Length == 0 || Responses[0].Timestamp - at > TimeSpan.FromMinutes(1)));
}

// A rewritten rollout may share both the metadata prefix and the cumulative totals
// suffix. Check the complete last response row before appending.
internal readonly record struct RolloutProbe(long Start, int Length, Guid Fingerprint)
{
    public static RolloutProbe Create(long position, ReadOnlySpan<byte> row)
    {
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(row, digest);
        return new(position, row.Length, new Guid(digest[..16]));
    }
}

/// <summary>Scans bytes without decoding the chat stream. No raw lines or identifiers enter the cache.</summary>
internal sealed class RolloutReader(bool antigravity = false)
{
    private const int InitialLineLength = 16 * 1024;
    private readonly int _maxLineLength = antigravity ? 1024 * 1024 : InitialLineLength;
    private readonly byte[] _buffer = new byte[64 * 1024];
    private byte[] _line = new byte[InitialLineLength];
    public long BytesRead { get; private set; }

    public RolloutSnapshot Read(
        FileInfo file, RolloutSnapshot? cached, long byteBudget, int maxRows, CancellationToken token)
    {
        // Rebuild from source when a previous scan discarded rows and the caller can now
        // fit them. Replaying only the appended bytes would permanently omit those rows.
        if (cached is not null && !cached.CanReuse(maxRows))
        {
            cached = null;
        }
        if (cached is not null && cached.IsCurrent(file))
        {
            return cached;
        }

        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        var length = stream.Length;
        var before = BytesRead;
        if (cached is not null && length > cached.Length &&
            cached.Probe.Length > 0 && length - cached.Offset <= byteBudget - cached.Probe.Length &&
            Matches(stream, cached.Probe))
        {
            stream.Position = cached.Offset;
        }
        else
        {
            cached = null;
            stream.Position = Math.Max(0, length - (byteBudget - (BytesRead - before)));
        }

        var rows = new RowCollector(cached, maxRows, antigravity ? file.Directory!.Parent!.Parent!.Name : null);
        var offset = Scan(stream, length, rows, cached is null && stream.Position > 0, token);
        return rows.Snapshot(length, file.LastWriteTimeUtc.Ticks, offset);
    }

    private bool Matches(FileStream file, RolloutProbe probe)
    {
        if (probe.Length > _maxLineLength) return false;
        EnsureCapacity(probe.Length);
        var bytes = _line.AsSpan(0, probe.Length);
        file.Position = probe.Start;
        file.ReadExactly(bytes);
        BytesRead += bytes.Length;
        return RolloutProbe.Create(probe.Start, bytes) == probe;
    }

    private long Scan(FileStream stream, long end, RowCollector rows, bool skip, CancellationToken token)
    {
        rows.Partial |= skip;
        var offset = stream.Position;
        var used = 0;
        while (stream.Position < end)
        {
            token.ThrowIfCancellationRequested();
            var count = stream.Read(_buffer, 0, (int)Math.Min(_buffer.Length, end - stream.Position));
            if (count == 0)
            {
                throw new EndOfStreamException();
            }

            BytesRead += count;
            var chunk = _buffer.AsSpan(0, count);
            while (!chunk.IsEmpty)
            {
                var separator = chunk.IndexOf((byte)'\n');
                var part = separator < 0 ? chunk : chunk[..separator];
                if (!skip)
                {
                    skip = !Append(part, ref used, rows);
                }

                if (separator < 0)
                {
                    break;
                }

                if (!skip)
                {
                    rows.Accept(_line.AsMemory(0, used), offset);
                }
                chunk = chunk[(separator + 1)..];
                offset = stream.Position - chunk.Length;
                used = 0;
                skip = false;
            }
        }

        if (!skip && used > 0 && rows.Accept(_line.AsMemory(0, used), offset, final: true))
        {
            offset = end;
        }
        return offset;
    }

    private bool Append(ReadOnlySpan<byte> bytes, ref int used, RowCollector rows)
    {
        EnsureCapacity(used + bytes.Length);
        var count = Math.Min(bytes.Length, _line.Length - used);
        bytes[..count].CopyTo(_line.AsSpan(used));
        used += count;
        if (count == bytes.Length)
        {
            return true;
        }

        rows.Partial |= antigravity || _line.AsSpan(0, 256).IndexOf("\"token_usage_record\""u8) >= 0;
        return false;
    }

    private void EnsureCapacity(int required)
    {
        if (required > _line.Length && _line.Length < _maxLineLength)
            Array.Resize(ref _line, Math.Min(_maxLineLength, Math.Max(_line.Length * 2, required)));
    }

    private sealed class RowCollector(RolloutSnapshot? previous, int capacity, string? agySession)
    {
        private readonly Queue<UsageResponse> _responses = previous is null ? [] : new(previous.Responses);
        private readonly List<DateTimeOffset> _legacy = previous is null ? [] : new(previous.Legacy);
        private RolloutProbe _probe = previous?.Probe ?? default;
        private bool _rowsDiscarded = previous?.RowsDiscarded ?? false;
        public bool Partial { get; set; } = previous?.Partial ?? false;

        public bool Accept(ReadOnlyMemory<byte> line, long offset, bool final = false)
        {
            if (final && (!line.Span.TrimEnd((byte)'\r').EndsWith("}"u8)))
            {
                return false;
            }

            DateTimeOffset at = default;
            var type = agySession == null
                ? UsageRecordParser.TryRead(line, _responses.Count == 0, out var item, out at)
                : AntigravityTranscript.TryRead(line, agySession, out item);
            switch (type)
            {
                case RowType.Response:
                    if (_responses.Count == capacity)
                    {
                        _responses.Dequeue();
                        _rowsDiscarded = true;
                        Partial = true;
                    }
                    _responses.Enqueue(item);
                    _probe = RolloutProbe.Create(offset, line.Span);
                    break;
                case RowType.Legacy:
                    if (_legacy.Count < Math.Min(256, capacity))
                    {
                        _legacy.Add(at);
                    }
                    else
                    {
                        _legacy[^1] = at;
                    }
                    break;
                case RowType.Invalid when final:
                    return false;
                case RowType.Invalid:
                    Partial = true;
                    break;
            }
            return true;
        }

        public RolloutSnapshot Snapshot(long length, long updated, long offset) =>
            new(length, updated, offset, _probe, _responses.ToArray(), _legacy.ToArray(), Partial, _rowsDiscarded);
    }
}
