namespace CodexQuota.Codex;

public sealed record CodexCommand(
    string EntryPath,
    bool UsesCommandShell,
    IReadOnlyList<string>? Arguments = null);

public static class CodexCommandResolver
{
    private static readonly string[] EntryNames = ["codex.exe", "codex.cmd"];

    public static CodexCommand Resolve(string? pathValue = null)
    {
        var searchIdeExtensions = pathValue is null;
        pathValue ??= Environment.GetEnvironmentVariable("PATH");
        return ResolveCore(
            pathValue,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            searchIdeExtensions,
            DesktopRuntime.TryFind);
    }

    internal static CodexCommand ResolveCore(
        string? pathValue,
        string? userProfile,
        bool searchIdeExtensions,
        Func<string?>? findDesktop = null)
    {
        if (!string.IsNullOrWhiteSpace(pathValue))
        {
            foreach (var rawDirectory in pathValue.Split(
                         Path.PathSeparator,
                         StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var command = TryResolveDirectory(rawDirectory.Trim('"'));
                if (command is not null)
                {
                    return command;
                }
            }
        }

        if (searchIdeExtensions && !string.IsNullOrWhiteSpace(userProfile))
        {
            if (findDesktop?.Invoke() is { } desktop && File.Exists(desktop))
                return CreateCommand(desktop);

            foreach (var extensionRoot in GetIdeExtensionRoots(userProfile))
            {
                foreach (var extensionDirectory in GetOpenAiExtensions(extensionRoot))
                {
                    var command = TryResolveIdeExtension(extensionDirectory);
                    if (command is not null)
                    {
                        return command;
                    }
                }
            }
        }

        throw CreateNotFoundException();
    }

    private static CodexCommand? TryResolveDirectory(string directory)
    {
        if (!Path.IsPathFullyQualified(directory)) return null;
        foreach (var entryName in EntryNames)
        {
            string candidate;
            try
            {
                candidate = Path.Combine(directory, entryName);
            }
            catch (ArgumentException)
            {
                continue;
            }

            if (File.Exists(candidate))
            {
                return CreateCommand(candidate);
            }
        }

        return null;
    }

    private static CodexCommand? TryResolveIdeExtension(string extensionDirectory)
    {
        var architecture = Environment.Is64BitProcess
            ? "windows-x86_64"
            : "windows-x86";
        var candidate = Path.Combine(
            extensionDirectory,
            "bin",
            architecture,
            "codex.exe");
        return File.Exists(candidate) ? CreateCommand(candidate) : null;
    }

    private static IEnumerable<string> GetIdeExtensionRoots(string userProfile)
    {
        yield return Path.Combine(userProfile, ".vscode", "extensions");
        yield return Path.Combine(userProfile, ".vscode-insiders", "extensions");
        yield return Path.Combine(userProfile, ".cursor", "extensions");
        yield return Path.Combine(userProfile, ".windsurf", "extensions");
    }

    private static IEnumerable<string> GetOpenAiExtensions(string extensionRoot)
    {
        try
        {
            return Directory
                .EnumerateDirectories(extensionRoot, "openai.chatgpt-*")
                .OrderByDescending(Directory.GetLastWriteTimeUtc)
                .ThenByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception error) when (
            error is DirectoryNotFoundException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static CodexCommand CreateCommand(string candidate) =>
        new(
            Path.GetFullPath(candidate),
            UsesCommandShell: candidate.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase),
            Arguments: ["app-server"]);

    private static FileNotFoundException CreateNotFoundException() =>
        new(
            "Codex runtime was not found. Install Codex CLI or the official Codex extension for VS Code/Cursor first.");
}
