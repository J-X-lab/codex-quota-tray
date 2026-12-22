using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class QuotaHistoryPathTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("quota-path-");
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 0, 0, 0, TimeSpan.Zero);
    private readonly QuotaHistoryEntry _update = new("test", Now.ToUnixTimeSeconds(), 41, 10080);
    private const string Marker = "retain existing file\n";

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public void LinkInsertedAfterLoad_BlocksAppendAndCompaction(int level, bool compact)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_temp.FullName, "history", "user"));
        var path = Path.Combine(folder.FullName, "samples.jsonl");
        File.WriteAllText(path, Marker);
        string? blocked = null;
        var journal = new QuotaHistoryJournal(path, p =>
            p == blocked ? FileAttributes.ReparsePoint : File.GetAttributes(p));
        Assert.True(journal.TryLoad(Now.AddDays(-30), out var index));
        index.Upsert(_update);

        blocked = level switch { 0 => path, 1 => folder.FullName, _ => folder.Parent!.FullName };
        journal.Save([_update], index, expired: compact);

        Assert.Equal(Marker, File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(folder.FullName));
        Assert.False(journal.TryLoad(Now.AddDays(-30), out _));
    }

    [Fact]
    public void BlockedAncestor_DoesNotCreateDescendantsOrProbeBeyondLink()
    {
        var path = Path.Combine(_temp.FullName, "history", "user", "samples.jsonl");
        var journal = new QuotaHistoryJournal(path, p =>
        {
            Assert.False(p.StartsWith(_temp.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            return p == _temp.FullName ? FileAttributes.ReparsePoint | FileAttributes.Directory : File.GetAttributes(p);
        });

        Assert.False(journal.TryLoad(Now.AddDays(-30), out var index));
        journal.Save([_update], index, expired: false);
        Assert.Empty(Directory.GetFileSystemEntries(_temp.FullName));
    }

    [Fact]
    public void Load_FixesReadBudgetBeforeConcurrentGrowth()
    {
        var path = Path.Combine(_temp.FullName, "samples.jsonl");
        File.WriteAllText(path, Sample(10, Now.AddSeconds(-1)));
        var checks = 0;
        var journal = new QuotaHistoryJournal(path, p =>
        {
            if (p == path && ++checks == 2)
            {
                File.AppendAllText(path, Sample(12, Now));
            }
            return File.GetAttributes(p);
        });
        Assert.True(journal.TryLoad(Now.AddDays(-30), out var index));
        Assert.Equal(10, Assert.Single(index.Entries()).UsedPercent);
        Assert.True(journal.HasChanged());
        Assert.True(journal.TryLoad(Now.AddDays(-30), out var reloaded));
        Assert.Equal([10, 12], reloaded.Entries().Select(row => row.UsedPercent));
    }

    [Fact]
    public void Compaction_LeavesUnexpectedTemporaryLinkUntouched()
    {
        var path = Path.Combine(_temp.FullName, "samples.jsonl");
        File.WriteAllText(path, Marker);
        var journal = new QuotaHistoryJournal(path, p =>
            p.EndsWith(".tmp") && File.Exists(p) ? FileAttributes.ReparsePoint : File.GetAttributes(p));
        Assert.True(journal.TryLoad(Now.AddDays(-30), out var index));
        index.Upsert(_update);
        journal.Save([_update], index, expired: true);

        Assert.Equal(Marker, File.ReadAllText(path));
        var temp = Assert.Single(Directory.GetFiles(_temp.FullName, "*.tmp"));
        Assert.Equal(0, new FileInfo(temp).Length);
    }

    [Fact]
    public void ConcurrentTruncation_DoesNotCacheAnIncompleteFile()
    {
        var path = Path.Combine(_temp.FullName, "samples.jsonl");
        File.WriteAllText(path, Sample(10, Now));
        var checks = 0;
        var journal = new QuotaHistoryJournal(path, p =>
        {
            if (p == path && ++checks == 2)
            {
                File.WriteAllText(path, string.Empty);
            }
            return File.GetAttributes(p);
        });
        Assert.False(journal.TryLoad(Now.AddDays(-30), out _));
        File.WriteAllText(path, Sample(15, Now));
        Assert.True(journal.TryLoad(Now.AddDays(-30), out var index));
        Assert.Equal(15, Assert.Single(index.Entries()).UsedPercent);
    }

    [Fact]
    public void Compaction_AbandonsTemporaryFileIfSourceIsRestoredMidWrite()
    {
        var path = Path.Combine(_temp.FullName, "samples.jsonl");
        File.WriteAllText(path, Sample(10, Now.AddDays(-31)));
        var restored = Sample(27, Now.AddMinutes(-1)) + Marker;
        var changed = false;
        var journal = new QuotaHistoryJournal(path, p =>
        {
            if (!changed && p.EndsWith(".tmp") && File.Exists(p) && new FileInfo(p).Length > 0)
            {
                changed = true;
                File.WriteAllText(path, restored);
            }
            return File.GetAttributes(p);
        });
        Assert.True(journal.TryLoad(Now.AddDays(-30), out var index));
        index.Upsert(_update);
        journal.Save([_update], index, expired: true);

        Assert.True(changed);
        Assert.True(journal.ReloadRequested);
        Assert.Equal(restored, File.ReadAllText(path));
        Assert.True(journal.HasChanged());
        Assert.Single(Directory.GetFiles(_temp.FullName));
    }

    private static string Sample(int percent, DateTimeOffset at) =>
        $$"""{"accountKey":"test","usedPercent":{{percent}},"observedAtUnixSeconds":{{at.ToUnixTimeSeconds()}}}""" + "\n";

    [Fact]
    public void OrdinaryMissingDirectories_AreCreatedAndCanBeRead()
    {
        var path = Path.Combine(_temp.FullName, "history", "user", "samples.jsonl");
        var journal = new QuotaHistoryJournal(path);
        Assert.True(journal.TryLoad(Now.AddDays(-30), out var index));
        journal.Save([_update], index, expired: false);

        Assert.True(journal.TryLoad(Now.AddDays(-30), out var loaded));
        Assert.Equal(_update, Assert.Single(loaded.Entries()));
    }

    public void Dispose() => _temp.Delete(recursive: true);
}
