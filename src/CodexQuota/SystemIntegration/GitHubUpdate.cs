using System.ComponentModel;
using System.Diagnostics;

namespace CodexQuota.SystemIntegration;

internal sealed class GitHubUpdate : IDisposable
{
    internal const string SourceRepository = "J-X-lab/codex-quota-tray";
    private readonly DirectoryInfo _work = Directory.CreateTempSubdirectory("CodexQuota-update-");
    private readonly Func<ProcessStartInfo, Task<string>> _run;
    private readonly bool _portable;
    private readonly bool _preview;
    private readonly GitHubReleases? _releases;
    private ReleaseAsset? _asset;
    private Task? _active;
    private string? _revision;
    private string Source => Path.Combine(_work.FullName, "source");
    private string Output => Path.Combine(_work.FullName, "package");
    internal string Edition => _portable ? "便携版" : ".NET 8 依赖版";
    internal bool FromSource => _releases == null;
    internal string Repository => FromSource ? SourceRepository : GitHubReleases.Repository;

#if QUOTA_PORTABLE
    internal const bool Portable = true;
#else
    internal const bool Portable = false;
#endif

    internal GitHubUpdate(bool portable, bool preview, GitHubReleases? releases = null,
        Func<ProcessStartInfo, Task<string>>? run = null)
    {
        _portable = portable;
        _preview = preview;
        _releases = releases;
        _run = run ?? RunAsync;
    }

    internal static string? Revision(string? version)
    {
        var value = version?.Split('+').LastOrDefault();
        return value is { Length: 40 } && value.All(Uri.IsHexDigit) ? value : null;
    }

    internal async Task<string?> CheckAsync(string installed, CancellationToken token)
    {
        if (_releases != null)
        {
            _asset = await _releases.FindAsync(installed.Split('+')[0], _portable, _preview, token).ConfigureAwait(false);
            return _asset?.Version;
        }
        await ExecuteAsync("git.exe", ["clone", "--quiet", "--depth=1", "--no-tags",
            $"https://github.com/{SourceRepository}.git", Source],
            "无法拉取 GitHub 源码，请检查网络及 Git 仓库访问权限。", token).ConfigureAwait(false);
        var commit = await ExecuteAsync("git.exe", ["-C", Source, "rev-parse", "--verify", "HEAD"],
            "无法读取下载的 GitHub 提交。", token).ConfigureAwait(false);
        commit = commit.Trim();
        if (commit.Length != 40 || !commit.All(Uri.IsHexDigit))
            throw new InvalidDataException("GitHub 提交编号无效。");
        _revision = string.Equals(commit, Revision(installed), StringComparison.OrdinalIgnoreCase) ? null : commit;
        return _revision?[..8];
    }

    internal async Task<string> PrepareAsync(CancellationToken token)
    {
        if (_releases != null)
        {
            if (_asset == null) throw new InvalidOperationException("没有可用的发布包。");
            var package = Path.Combine(_work.FullName, "CodexQuota.exe");
            _active = _releases.DownloadAsync(_asset, package, token);
            await _active.ConfigureAwait(false);
            var version = FileVersionInfo.GetVersionInfo(package);
            if (version.ProductName != "CodexQuota" || version.ProductVersion?.Split('+')[0] != _asset.Version)
                throw new InvalidDataException("下载的程序与发布版本不匹配，已取消更新。");
            return package;
        }
        return await PublishAsync(token).ConfigureAwait(false);
    }

    private async Task<string> PublishAsync(CancellationToken token)
    {
        if (_revision == null) throw new InvalidOperationException("请先拉取 GitHub 源码。");
        var project = Path.Combine(Source, "src", "CodexQuota", "CodexQuota.csproj");
        if (!File.Exists(project)) throw new InvalidDataException("下载的源码中没有找到 CodexQuota 项目。");
        var selfContained = _portable ? "true" : "false";
        await ExecuteAsync("dotnet.exe", [
            "publish", project, "-c", "Release", "-r", "win-x64", "--self-contained", selfContained,
            "-p:QuotaPreview=" + (_preview ? "true" : "false"), "-p:PublishSingleFile=true",
            "-p:QuotaReleaseRepository=" + GitHubReleases.Repository,
            "-p:IncludeNativeLibrariesForSelfExtract=" + selfContained,
            "-p:EnableCompressionInSingleFile=" + selfContained, "-p:NuGetAudit=false",
            "--disable-build-servers", "-o", Output
        ], "打包失败，请检查 .NET 8 SDK、NuGet 网络连接及仓库源码。", token).ConfigureAwait(false);

        var file = Path.Combine(Output, "CodexQuota.exe");
        if (!File.Exists(file) || new FileInfo(file).Length == 0 ||
            File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint) ||
            Directory.EnumerateFiles(Output, "*.dll").Any())
            throw new InvalidDataException("未生成预期的单文件程序，已取消更新。");
        var info = FileVersionInfo.GetVersionInfo(file);
        if (info.ProductName != "CodexQuota" || !string.Equals(Revision(info.ProductVersion), _revision,
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("打包结果与下载的项目或提交不一致，已取消更新。");
        return file;
    }

    private async Task<string> ExecuteAsync(string name, string[] args, string failure, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(name)
        {
            WorkingDirectory = _work.FullName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        foreach (var key in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_OBJECT_DIRECTORY" })
            info.Environment.Remove(key);
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["GCM_INTERACTIVE"] = "Never";
        try
        {
            var command = _run(info);
            _active = command;
            var timeout = TimeSpan.FromMinutes(name == "git.exe" ? 2 : 10);
            return await command.WaitAsync(timeout, token).ConfigureAwait(false);
        }
        catch (Win32Exception e)
        {
            throw new IOException(name == "git.exe" ? "无法启动 Git，请安装 Git 并加入 PATH。" :
                "无法启动 dotnet，请安装 .NET 8 SDK 并加入 PATH。", e);
        }
        catch (TimeoutException e) { throw new IOException("操作超时，已取消本次更新。", e); }
        catch (InvalidOperationException e) { throw new IOException(failure, e); }
    }

    private static async Task<string> RunAsync(ProcessStartInfo info)
    {
        // Do not look for tools in the downloaded project or in the current directory.
        var tool = info.FileName;
        info.FileName = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(path => path.Trim().Trim('"')).Where(Path.IsPathFullyQualified)
            .Select(path => Path.Combine(path, tool)).FirstOrDefault(File.Exists) ?? throw new Win32Exception(2);
        using var process = Process.Start(info) ?? throw new InvalidOperationException();
        process.StandardInput.Close();
        var error = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        var stdout = process.StandardOutput;
        var revision = info.ArgumentList.Contains("rev-parse")
            ? await stdout.ReadLineAsync().ConfigureAwait(false) : null;
        await Task.WhenAll(process.WaitForExitAsync(), error, stdout.BaseStream.CopyToAsync(Stream.Null))
            .ConfigureAwait(false);
        if (process.ExitCode != 0) throw new InvalidOperationException();
        return revision ?? "";
    }

    public void Dispose()
    {
        // Cancellation abandons the result, never kills a Git or SDK process using this directory.
        var command = _active;
        if (command == null || command.IsCompleted)
        {
            CleanUp(_work);
            return;
        }
        _ = Task.Run(async () =>
        {
            try { await command.ConfigureAwait(false); }
            catch (Exception) { /* The caller has already handled the error or cancelled. */ }
            CleanUp(_work);
        });
    }

    private static void CleanUp(DirectoryInfo root)
    {
        try
        {
            if (!root.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint
            };
            foreach (var file in root.EnumerateFiles("*", options))
                if (file.IsReadOnly) file.IsReadOnly = false;
            root.Delete(recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
