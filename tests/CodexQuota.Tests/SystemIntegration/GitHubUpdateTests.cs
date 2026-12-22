using System.ComponentModel;
using System.Diagnostics;
using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class GitHubUpdateTests
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public async Task SameRevisionSkipsBuildAndCleansOnlyTheDownloadedCheckout()
    {
        string? directory = null;
        var calls = 0;
        using (var update = new GitHubUpdate(true, true, run: info =>
        {
            calls++;
            Assert.False(info.UseShellExecute);
            Assert.True(info.CreateNoWindow);
            Assert.Equal("0", info.Environment["GIT_TERMINAL_PROMPT"]);
            Assert.Equal("git.exe", info.FileName);
            directory = info.WorkingDirectory;
            if (calls == 1)
            {
                Assert.Equal("clone", info.ArgumentList[0]);
                Assert.Contains("https://github.com/J-X-lab/codex-quota-tray.git", info.ArgumentList);
                var folder = info.ArgumentList[^1];
                Assert.Equal(Path.Combine(directory, "source"), folder);
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, "readonly.pack");
                File.WriteAllText(path, "example");
                File.SetAttributes(path, FileAttributes.ReadOnly);
            }
            else Assert.Contains("rev-parse", info.ArgumentList);
            return Task.FromResult(Commit);
        }))
        {
            Assert.Null(await update.CheckAsync("2.0.0-preview.6+" + Commit, default));
            await Assert.ThrowsAsync<InvalidOperationException>(() => update.PrepareAsync(default));
        }
        Assert.Equal(2, calls);
        Assert.False(Directory.Exists(directory));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task PublishOnlyUsesIsolatedProjectAndPreservesTheEdition(bool portable, bool preview)
    {
        using var update = new GitHubUpdate(portable, preview, run: info =>
        {
            if (info.ArgumentList[0] == "clone")
            {
                var dir = Directory.CreateDirectory(Path.Combine(info.ArgumentList[^1], "src", "CodexQuota"));
                File.WriteAllText(Path.Combine(dir.FullName, "CodexQuota.csproj"), "");
            }
            if (info.FileName == "dotnet.exe")
            {
                var args = info.ArgumentList;
                Assert.Equal("publish", args[0]);
                Assert.Equal(Path.Combine(info.WorkingDirectory, "source", "src", "CodexQuota", "CodexQuota.csproj"), args[1]);
                Assert.Equal(portable ? "true" : "false", args[args.IndexOf("--self-contained") + 1]);
                Assert.Contains("-p:PublishSingleFile=true", args);
                Assert.Contains("-p:QuotaPreview=" + (preview ? "true" : "false"), args);
                Assert.Contains("-p:QuotaReleaseRepository=" + GitHubReleases.Repository, args);
                Assert.Equal(Path.Combine(info.WorkingDirectory, "package"), args[^1]);
                Directory.CreateDirectory(args[^1]);
                File.WriteAllBytes(Path.Combine(args[^1], "CodexQuota.exe"), [1, 2]);
            }
            return Task.FromResult(Commit);
        });
        Assert.Equal(Commit[..8], await update.CheckAsync("2.0.0", default));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => update.PrepareAsync(default));
        Assert.Contains("不一致", error.Message);
    }

    [Fact]
    public async Task CancellationWhileDownloadingNeverStartsABuild()
    {
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = new CancellationTokenSource();
        var count = 0;
        using var update = new GitHubUpdate(true, false, run: _ => { count++; return pending.Task; });
        var check = update.CheckAsync("2.0.0", cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check);
        pending.SetResult("");
        Assert.Equal(1, count);
    }

    [Theory]
    [InlineData("credentials")]
    [InlineData("missing")]
    public async Task GitErrorsDoNotEchoToolOutput(string failure)
    {
        using var update = new GitHubUpdate(false, false, run: _ => failure == "missing" ?
            throw new Win32Exception(2) : throw new InvalidOperationException("sensitive text"));
        var error = await Assert.ThrowsAsync<IOException>(() => update.CheckAsync("2.0.0", default));
        Assert.Contains("Git", error.Message);
        Assert.DoesNotContain("sensitive text", error.Message);
    }
}
