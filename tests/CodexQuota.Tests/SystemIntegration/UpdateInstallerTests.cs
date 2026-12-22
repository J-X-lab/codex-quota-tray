using System.ComponentModel;
using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class UpdateInstallerTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Quota 更新 & ");
    private readonly UpdateInstaller _installer;
    private readonly string _package;

    public UpdateInstallerTests()
    {
        _installer = new(Path.Combine(_folder.FullName, "我的 CodexQuota.exe"), Guid.NewGuid());
        _package = Path.Combine(_folder.FullName, "new.exe");
        File.WriteAllText(_installer.Target, "old");
        File.WriteAllText(_package, "new");
    }

    public void Dispose() => _folder.Delete(true);

    [Fact]
    public void StagingDoesNotChangeRunningFileAndInstallRestartsOnlyTheOriginalPath()
    {
        var other = Path.Combine(_folder.FullName, "other.exe");
        File.WriteAllText(other, "untouched");
        _installer.Prepare(_package);
        Assert.Equal("old", File.ReadAllText(_installer.Target));
        Assert.Equal("old", File.ReadAllText(_installer.Backup));
        Assert.Equal("new", File.ReadAllText(_installer.Pending));
        var calls = 0;
        _installer.Install((file, updated) =>
        {
            Assert.True(updated);
            calls++;
            Assert.Equal(_installer.Target, file);
            Assert.Equal("new", File.ReadAllText(file));
            return true;
        });
        Assert.Equal(1, calls);
        Assert.False(File.Exists(_installer.Pending));
        Assert.Equal("old", File.ReadAllText(_installer.Backup));
        Assert.Equal("untouched", File.ReadAllText(other));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestoreAndRestartOriginalWhenNewVersionFails(bool throws)
    {
        _installer.Prepare(_package);
        var launched = new List<string>();
        var error = Assert.Throws<IOException>(() => _installer.Install((file, updated) =>
        {
            launched.Add(File.ReadAllText(file));
            Assert.Equal(launched.Count == 1, updated);
            if (launched.Count == 1 && throws) throw new Win32Exception();
            return launched.Count == 2;
        }));
        Assert.Equal(["new", "old"], launched);
        Assert.Contains("已重新启动原版本", error.Message);
        Assert.Equal("old", File.ReadAllText(_installer.Target));
        Assert.False(File.Exists(_installer.Pending));
    }

    [Fact]
    public void DoesNotOverwriteAnUnrelatedFileAtTheBackupLocation()
    {
        File.WriteAllText(_installer.Backup, "keep");
        Assert.Throws<IOException>(() => _installer.Prepare(_package));
        Assert.Equal("keep", File.ReadAllText(_installer.Backup));
        Assert.Equal("old", File.ReadAllText(_installer.Target));
    }

    [Fact]
    public void MissingPackageOrCancellationCannotReplaceTheExecutable()
    {
        Assert.Throws<FileNotFoundException>(() => _installer.HandOff(_package + ".missing", default));
        Assert.ThrowsAny<OperationCanceledException>(() => _installer.HandOff(_package, new CancellationToken(true)));
        Assert.Equal("old", File.ReadAllText(_installer.Target));
        Assert.False(File.Exists(_installer.Pending));
    }

    [Fact]
    public void HelperDoesNotAcceptAnArbitraryTargetOrAnInvalidTicket()
    {
        Assert.Equal(1, UpdateInstaller.RunHelper([UpdateInstaller.Switch, _installer.Target, _installer.Ticket.ToString("N")]));
        Assert.Equal(1, UpdateInstaller.RunHelper([UpdateInstaller.Switch, Environment.ProcessId.ToString(), "not-a-ticket"]));
        Assert.Equal("old", File.ReadAllText(_installer.Target));
    }
}
