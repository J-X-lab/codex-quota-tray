namespace CodexQuota.Analytics;

internal sealed record ScanLimits(int MaxFiles, int MaxEntries, int MaxRows, long MaxFileBytes, long MaxScanBytes)
{
    public static ScanLimits Default { get; } = new(2048, 20000, 75000, 96L << 20, 384L << 20);
}

/// <summary>Optional device-level statistics. Reading starts only on an explicit request.</summary>
public sealed class LocalUsageService
{
    private readonly string? _directory;
    private readonly TimeProvider _clock;
    private readonly ScanLimits _limits;
    private readonly bool _antigravity;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Dictionary<string, RolloutSnapshot> _cache = new(StringComparer.OrdinalIgnoreCase);

    internal long BytesReadLastScan { get; private set; }

    public LocalUsageService() : this(
        ResolveRoot(Environment.GetEnvironmentVariable("CODEX_HOME"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
        TimeProvider.System, ScanLimits.Default)
    {
    }

    internal static LocalUsageService ForAntigravity() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini", "antigravity-cli", "brain"), TimeProvider.System, ScanLimits.Default, antigravity: true);

    internal LocalUsageService(string? directory, TimeProvider clock, ScanLimits limits, bool antigravity = false)
    {
        _directory = directory;
        _clock = clock;
        _limits = limits;
        _antigravity = antigravity;
    }

    public async Task<LocalUsageReport> ReadAsync(
        LocalUsageRange range, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Read(range, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private LocalUsageReport Read(LocalUsageRange range, CancellationToken token)
    {
        var now = _clock.GetUtcNow();
        var timeline = new UsageTimeline(range, now, _clock.LocalTimeZone);
        var reader = new RolloutReader(_antigravity);
        var files = Discover(now.AddDays(_antigravity || range == LocalUsageRange.Days90 ? -91 : -31), token, out var partial);
        var next = new Dictionary<string, RolloutSnapshot>(StringComparer.OrdinalIgnoreCase);
        var available = _limits.MaxRows;
        var attempted = 0;
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            _cache.TryGetValue(file.FullName, out var previous);
            if (file.LastWriteTimeUtc < timeline.Start.UtcDateTime)
            {
                available -= PreserveOlder(next, file, previous, available);
                continue;
            }

            var bytes = Math.Min(_limits.MaxFileBytes, _limits.MaxScanBytes - reader.BytesRead);
            if (available == 0 || ++attempted > _limits.MaxFiles || bytes <= 0)
            {
                partial = true;
                break;
            }

            try
            {
                var entry = reader.Read(file, previous, bytes, available, token);
                // A file that only received the tail of this pass's remaining I/O budget
                // must be revisited, even if its size and modification time don't change.
                if (ReferenceEquals(previous, entry) || bytes >= Math.Min(entry.Length, _limits.MaxFileBytes))
                {
                    next[file.FullName] = entry;
                }
                available -= entry.Responses.Length;
                partial |= entry.MissingData(timeline.Start, now);
                foreach (var item in entry.Responses)
                {
                    timeline.Add(item);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                partial = true;
            }
        }

        token.ThrowIfCancellationRequested();
        _cache = next;
        BytesReadLastScan = reader.BytesRead;
        var result = timeline.Build(partial);
        token.ThrowIfCancellationRequested();
        return result;
    }

    // Keep wider-range entries hot without rereading their contents.
    private int PreserveOlder(Dictionary<string, RolloutSnapshot> next, FileInfo file,
        RolloutSnapshot? previous, int available)
    {
        if (previous is null || previous.Responses.Length > available ||
            next.Count >= _limits.MaxFiles || !previous.IsCurrent(file))
        {
            return 0;
        }
        next[file.FullName] = previous;
        return previous.Responses.Length;
    }

    private IEnumerable<FileInfo> Discover(DateTimeOffset start, CancellationToken token, out bool partial)
    {
        partial = false;
        var candidates = new List<FileInfo>();
        try
        {
            var root = SafeRoot(_directory, drive => new DriveInfo(drive).DriveType, File.GetAttributes);
            if (root is null)
            {
                partial = true;
                return [];
            }

            var options = new EnumerationOptions
            {
                RecurseSubdirectories = !_antigravity,
                MaxRecursionDepth = 3,
                AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false
            };
            var visited = 0;
            foreach (var item in root.EnumerateFileSystemInfos("*", options))
            {
                token.ThrowIfCancellationRequested();
                if (++visited > _limits.MaxEntries)
                {
                    partial = true;
                    break;
                }

                if (_antigravity)
                {
                    if (item is DirectoryInfo folder &&
                        AntigravityTranscript.Find(folder, ref partial) is { } transcript &&
                        transcript.LastWriteTimeUtc >= start.UtcDateTime)
                        candidates.Add(transcript);
                    continue;
                }

                if (item is FileInfo file && file.Length > 0 && file.LastWriteTimeUtc >= start.UtcDateTime &&
                    file.Name.StartsWith("rollout-", StringComparison.OrdinalIgnoreCase) &&
                    file.Name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
                {
                    candidates.Add(file);
                }
            }
        }
        catch (IOException e) when (_antigravity && e is FileNotFoundException or DirectoryNotFoundException)
        {
            // The CLI only creates its transcript directory after the first conversation.
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Security.SecurityException)
        {
            partial = true;
        }

        return candidates.OrderByDescending(f => f.LastWriteTimeUtc)
            .ThenBy(f => f.FullName, StringComparer.Ordinal);
    }

    // Do not probe the target (even via Directory.Exists) before validating its ancestors.
    // On Windows, a local-looking path can cross a mapped drive, junction or directory link.
    internal static DirectoryInfo? SafeRoot(string? path, Func<string, DriveType> driveType,
        Func<string, FileAttributes> attributes)
    {
        if (!IsDrivePath(path))
        {
            return null;
        }

        var canonical = Path.GetFullPath(path!);
        var drive = Path.GetPathRoot(canonical)!;
        if (driveType(drive) is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
        {
            return null;
        }

        var current = drive;
        if (!IsPlainDirectory(attributes(current)))
        {
            return null;
        }
        foreach (var segment in canonical[drive.Length..].Split(
                     Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (!IsPlainDirectory(attributes(current)))
            {
                return null;
            }
        }
        return new DirectoryInfo(canonical);
    }

    private static bool IsPlainDirectory(FileAttributes flags) =>
        (flags & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory;

    private static bool IsDrivePath(string? path) =>
        path is { Length: >= 3 } && char.IsAsciiLetter(path[0]) &&
        path[1] == ':' && Path.IsPathFullyQualified(path);

    internal static string? ResolveRoot(string? home, string profile)
    {
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Path.Combine(profile, ".codex");
        }

        return IsDrivePath(home) ? Path.Combine(home, "sessions") : null;
    }
}
