using System.Diagnostics;
using System.Text;
using CodexQuota.Codex;
using CodexQuota.Domain;

namespace CodexQuota.Antigravity;

// The official quota-only command owns authentication. We never open a login flow or read credential files.
internal sealed class AntigravityQuotaSource : IQuotaSource
{
    private readonly object _gate = new();
    private Task<QuotaSnapshot>? _pending;

    public event EventHandler<QuotaSnapshot>? QuotaUpdated { add { } remove { } }

    public async Task<QuotaSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Task<QuotaSnapshot> pending;
        lock (_gate)
        {
            // Do not leave an ever-growing set of processes if an install or network request stalls.
            if (_pending is { IsCompleted: false }) throw new IOException("agy is still running.");
            pending = _pending = Task.Run(() => QueryAsync(cancellationToken), cancellationToken);
        }
        return await pending.WaitAsync(TimeSpan.FromSeconds(25), cancellationToken).ConfigureAwait(false);
    }

    private static async Task<QuotaSnapshot> QueryAsync(CancellationToken cancellationToken)
    {
        var path = Resolve(Environment.GetEnvironmentVariable("PATH"),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        if (path == null) throw new GeminiUsageException(GeminiIssue.MissingCli);
        cancellationToken.ThrowIfCancellationRequested();
        using var process = Process.Start(Command(path)) ?? throw new IOException("Cannot start agy.");
        process.StandardInput.Close();
        var output = ReadBoundedAsync(process.StandardOutput, 256 * 1024);
        var error = ReadBoundedAsync(process.StandardError, 8192);
        await Task.WhenAll(process.WaitForExitAsync(), output, error).ConfigureAwait(false);
        if (process.ExitCode != 0)
            throw new GeminiUsageException(AntigravityUsage.Classify(error.Result + "\n" + output.Result));
        return AntigravityUsage.Parse(output.Result, DateTimeOffset.Now);
    }

    internal static ProcessStartInfo Command(string path) => new(path)
    {
        WorkingDirectory = Path.GetDirectoryName(path)!,
        ArgumentList = { "usage", "--json" },
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8
    };

    internal static string? Resolve(string? path, string local)
    {
        var directories = (path ?? "").Split(Path.PathSeparator, StringSplitOptions.TrimEntries |
            StringSplitOptions.RemoveEmptyEntries);
        foreach (var entry in directories.Append(Path.Combine(local, "agy", "bin")))
        {
            var directory = entry.Trim('"');
            if (!Path.IsPathFullyQualified(directory)) continue;
            var candidate = Path.Combine(directory, "agy.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, int limit)
    {
        var text = new StringBuilder();
        var buffer = new char[4096];
        int length;
        while ((length = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
            text.Append(buffer, 0, Math.Min(length, limit - text.Length));
        return text.ToString();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
