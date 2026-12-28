using System.Diagnostics;
using System.Text;
using CodexQuota.Codex;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;

namespace CodexQuota.Antigravity;

// Both read-only commands delegate authentication to agy. The optional credits reader uses
// its own instance so it cannot block or invalidate the primary quota refresh.
internal sealed class AntigravityQuotaSource : IQuotaSource
{
    private readonly object _gate = new();
    private Task<string>? _pending;

    public event EventHandler<QuotaSnapshot>? QuotaUpdated { add { } remove { } }

    public async Task<QuotaSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        var output = await ReadCommandAsync(false, cancellationToken).ConfigureAwait(false);
        var snapshot = AntigravityUsage.Parse(output, DateTimeOffset.Now);
        return AntigravityStatusLine.Attach(snapshot, new RegistryAppSettingsStore());
    }

    internal async Task<GeminiCredits?> ReadCreditsAsync(CancellationToken cancellationToken)
    {
        var output = await ReadCommandAsync(true, cancellationToken).ConfigureAwait(false);
        return AntigravityUsage.ParseCredits(output);
    }

    private async Task<string> ReadCommandAsync(bool credits, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Task<string> pending;
        lock (_gate)
        {
            // Do not leave an ever-growing set of processes if an install or network request stalls.
            if (_pending is { IsCompleted: false }) throw new IOException("agy is still running.");
            pending = _pending = Task.Run(() => QueryAsync(credits, cancellationToken), cancellationToken);
        }
        try { return await pending.WaitAsync(TimeSpan.FromSeconds(25), cancellationToken).ConfigureAwait(false); }
        finally
        {
            lock (_gate)
                if (_pending == pending && pending.IsCompleted) _pending = null;
        }
    }

    private static async Task<string> QueryAsync(bool credits, CancellationToken cancellationToken)
    {
        var path = Resolve(Environment.GetEnvironmentVariable("PATH"),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        if (path == null) throw new GeminiUsageException(GeminiIssue.MissingCli);
        cancellationToken.ThrowIfCancellationRequested();
        using var process = Process.Start(Command(path, credits)) ?? throw new IOException("Cannot start agy.");
        process.StandardInput.Close();
        var output = ReadBoundedAsync(process.StandardOutput, 256 * 1024);
        var error = ReadBoundedAsync(process.StandardError, 8192);
        await Task.WhenAll(process.WaitForExitAsync(), output, error).ConfigureAwait(false);
        if (process.ExitCode != 0 && credits && AntigravityUsage.CreditsUnsupported(error.Result + "\n" + output.Result))
            return "";
        if (process.ExitCode != 0)
            throw new GeminiUsageException(AntigravityUsage.Classify(error.Result + "\n" + output.Result));
        return output.Result;
    }

    internal static ProcessStartInfo Command(string path, bool credits = false)
    {
        var info = new ProcessStartInfo(path)
        {
            WorkingDirectory = Path.GetDirectoryName(path)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        // /credits is a built-in, read-only print command. Never substitute user input.
        string[] args = credits ? ["-p", "/credits", "--output-format", "json"] : ["usage", "--json"];
        foreach (var value in args) info.ArgumentList.Add(value);
        return info;
    }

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
