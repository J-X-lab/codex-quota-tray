using CodexQuota.Codex;

namespace CodexQuota.Tests.Codex;

public sealed class CodexCommandResolverTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        $"codex-command-resolver-{Guid.NewGuid():N}");

    [Fact]
    public void RegisteredDesktopIsUsedBeforeIdeButAfterExplicitCli()
    {
        var app = Directory.CreateDirectory(Path.Combine(_root, "desktop")).FullName;
        var bundled = Path.Combine(app, "codex.exe");
        File.WriteAllText(bundled, string.Empty);
        var cli = Directory.CreateDirectory(Path.Combine(_root, "bin")).FullName;
        File.WriteAllText(Path.Combine(cli, "codex.exe"), string.Empty);
        Assert.Equal(bundled, CodexCommandResolver.ResolveCore("", _root, true, () => bundled).EntryPath);
        var preferred = CodexCommandResolver.ResolveCore(cli, _root, true, () => throw new Exception("Should not probe"));
        Assert.Equal(Path.Combine(cli, "codex.exe"), preferred.EntryPath);
    }

    [Fact]
    public void Resolve_PreservesPathOrderAndPrefersExeWithinDirectory()
    {
        var first = Directory.CreateDirectory(Path.Combine(_root, "first")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(_root, "second")).FullName;
        File.WriteAllText(Path.Combine(first, "codex.cmd"), string.Empty);
        File.WriteAllText(Path.Combine(second, "codex.exe"), string.Empty);

        var command = CodexCommandResolver.Resolve($"{first};{second}");

        Assert.Equal(Path.Combine(first, "codex.cmd"), command.EntryPath);
        Assert.True(command.UsesCommandShell);
    }

    [Fact]
    public void Resolve_PrefersExeOverCmdInSameDirectory()
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, "bin")).FullName;
        File.WriteAllText(Path.Combine(directory, "codex.exe"), string.Empty);
        File.WriteAllText(Path.Combine(directory, "codex.cmd"), string.Empty);

        var command = CodexCommandResolver.Resolve(directory);

        Assert.Equal(Path.Combine(directory, "codex.exe"), command.EntryPath);
        Assert.False(command.UsesCommandShell);
    }

    [Fact]
    public void Resolve_ThrowsWhenCodexIsMissing()
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, "empty")).FullName;

        var error = Assert.Throws<FileNotFoundException>(
            () => CodexCommandResolver.Resolve(directory));

        Assert.Contains("Codex runtime", error.Message);
    }

    [Fact]
    public void ResolveCore_FallsBackToLatestOfficialVsCodeExtensionRuntime()
    {
        var extensions = Directory.CreateDirectory(
            Path.Combine(_root, ".vscode", "extensions"));
        var older = CreateExtensionRuntime(extensions.FullName, "openai.chatgpt-1.0.0");
        var newer = CreateExtensionRuntime(extensions.FullName, "openai.chatgpt-2.0.0");
        Directory.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddDays(-1));
        Directory.SetLastWriteTimeUtc(newer, DateTime.UtcNow);

        var command = CodexCommandResolver.ResolveCore(
            pathValue: string.Empty,
            userProfile: _root,
            searchIdeExtensions: true);

        Assert.Equal(
            Path.Combine(newer, "bin", "windows-x86_64", "codex.exe"),
            command.EntryPath);
        Assert.False(command.UsesCommandShell);
        Assert.Equal(["app-server"], command.Arguments);
    }

    private static string CreateExtensionRuntime(string root, string name)
    {
        var extension = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        var runtime = Directory.CreateDirectory(
            Path.Combine(extension, "bin", "windows-x86_64"));
        File.WriteAllText(Path.Combine(runtime.FullName, "codex.exe"), string.Empty);
        return extension;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
