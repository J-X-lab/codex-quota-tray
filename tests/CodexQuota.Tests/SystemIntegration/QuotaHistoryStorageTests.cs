using CodexQuota.Domain;
using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class QuotaHistoryStorageTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 0, 0, 0, TimeSpan.Zero);
    private readonly MutableTimeProvider _clock = new(Now);
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"quota-store-{Guid.NewGuid():N}.jsonl");

    [Fact]
    public void FirstRead_LoadsLazily_AndWarmReadDoesNotOpenFile()
    {
        var store = Open();
        File.WriteAllLines(_path, [Line(Now, 42)]);
        Assert.Equal(42, Assert.Single(Read(store)).UsedPercent);

        using var exclusive = File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Equal(42, Assert.Single(Read(store)).UsedPercent);
    }

    [Fact]
    public void DuplicateSecond_KeepsLastCorrection_AndOutOfOrderSamplesAreSorted()
    {
        var store = Open();
        store.Record("a", Snapshot(Now, 50));
        store.Record("a", Snapshot(Now.AddMinutes(-2), 20));
        store.Record("a", Snapshot(Now, 52));
        store.Record("a", Snapshot(Now.AddMinutes(-2), 20));
        store.Record("a", Snapshot(Now.AddMinutes(-1), 30));

        Assert.Equal([20, 30, 52], Read(store).Select(s => s.UsedPercent));
        Assert.Equal(Read(store), Read(Open()));
        Assert.Equal(4, File.ReadAllLines(_path).Length);
    }

    [Fact]
    public void MalformedRows_OldRows_AndOutOfRangeTimestamps_AreNotSamples()
    {
        File.WriteAllLines(_path, [
            "not json",
            Line(Now.AddDays(-31), 90),
            Line(Now.AddMinutes(-1), 101),
            Line(Now.AddMinutes(-1), -1),
            Line(Now.AddMinutes(-3), 90, window: 0),
            Line(Now.AddMinutes(-2), 40, " "),
            $$"""{"accountKey":"a","observedAtUnixSeconds":{{Now.AddMinutes(-4).ToUnixTimeSeconds()}}}""",
            """{"accountKey":"a","usedPercent":18,"observedAtUnixSeconds":9223372036854775807}""",
            Line(Now, 10),
            "null"
        ]);

        Assert.Equal(10, Assert.Single(Read(Open())).UsedPercent);
    }

    [Fact]
    public void LargeOrInvalidLines_AreSkippedWithoutDroppingNeighbors()
    {
        var longData = new string('x', 130_000);
        File.WriteAllLines(_path, [
            Line(Now.AddMinutes(-3), 2),
            longData,
            Line(Now.AddMinutes(-2), 21),
            Line(Now.AddMinutes(-1), 16).Replace("16,", "false,"),
            Line(Now, 50)
        ], new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        Assert.Equal([2, 21, 50], Read(Open()).Select(s => s.UsedPercent));
    }

    [Fact]
    public void DescendingImport_AndInterleavedCorrections_AlwaysKeepLastObservation()
    {
        File.WriteAllLines(_path, Enumerable.Range(0, 4_000)
            .Select(i => Line(Now.AddSeconds(-i), i % 50))
            .Append(Line(Now.AddSeconds(-2000), 91))
            .Append(Line(Now.AddSeconds(-1000), 87))
            .Append(Line(Now.AddSeconds(-2000), 99)));

        var rows = Read(Open());
        Assert.Equal(4_000, rows.Count);
        Assert.Equal(99, rows[1999].UsedPercent);
        Assert.Equal(87, rows[2999].UsedPercent);
        Assert.Equal(Now, rows[^1].ObservedAt);
    }

    [Fact]
    public void ExternalFileReplacement_IsNotClobberedByScheduledCompaction()
    {
        var store = Open();
        store.Record("a", Snapshot(Now.AddDays(-30), 1));
        var external = Line(Now, 72);
        File.WriteAllLines(_path, [external]);

        _clock.Now = Now.AddDays(1);
        store.Record("a", Snapshot(_clock.Now, 75));
        Assert.Equal([72, 75], Read(Open()).Select(p => p.UsedPercent));
    }

    [Fact]
    public void ExternalDeletion_DoesNotResurrectCachedSamples()
    {
        var store = Open();
        store.Record("a", Snapshot(Now.AddMinutes(-1), 72));
        File.Delete(_path);
        store.Record("a", Snapshot(Now, 80));
        Assert.Equal(80, Assert.Single(Read(Open())).UsedPercent);
        Assert.Equal(80, Assert.Single(Read(store)).UsedPercent);
    }

    [Fact]
    public void LegacyJson_RecognizesPropertyCasingAndUnknownObjects()
    {
        File.WriteAllLines(_path, [
            Line(Now.AddMinutes(-2), 15).Replace("accountKey", "AccountKey"),
            Line(Now.AddMinutes(-1), 40).Replace("\"version\":1", "\"details\":{\"usedPercent\":0}"),
            Line(Now, 50).Replace("\"usedPercent\":50", "\"usedPercent\":\"50\"")
        ]);

        Assert.Equal([15, 40, 50], Read(Open()).Select(s => s.UsedPercent));
    }

    [Fact]
    public void InitiallyLockedHistory_RecoversWithoutOverwritingExistingOrPendingSamples()
    {
        File.WriteAllLines(_path, [Line(Now.AddMinutes(-3), 20)]);
        var store = Open();
        using (File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Record("a", Snapshot(Now.AddMinutes(-2), 25));
        }
        store.Record("a", Snapshot(Now.AddMinutes(-1), 30));

        Assert.Equal([20, 25, 30], Read(store).Select(s => s.UsedPercent));
        Assert.Equal(Read(store), Read(Open()));
    }

    [Fact]
    public void Append_HandlesMissingNewlineInLegacyHistory()
    {
        File.WriteAllText(_path, Line(Now.AddMinutes(-1), 42));
        var service = Open();
        service.Record("a", Snapshot(Now, 47));

        Assert.Equal([42, 47], Read(Open()).Select(s => s.UsedPercent));
    }

    [Fact]
    public void MidnightWithNoExpiredRows_DoesNotRewriteOldLines()
    {
        var original = Line(Now, 42);
        File.WriteAllLines(_path, [original]);
        var store = Open();
        Assert.Single(Read(store));
        _clock.Now = Now.AddDays(1);
        store.Record("a", Snapshot(_clock.Now, 50));

        Assert.Equal(original, File.ReadLines(_path).First());
        Assert.Equal([42, 50], Read(Open()).Select(s => s.UsedPercent));
    }

    [Fact]
    public void ExpiredRows_AreDroppedWhenANewDayBringsNewSamples()
    {
        var store = Open();
        store.Record("a", Snapshot(Now.AddDays(-30), 1));
        store.Record("a", Snapshot(Now.AddDays(-29), 2));
        _clock.Now = Now.AddDays(1);
        store.Record("a", Snapshot(_clock.Now, 5));

        Assert.Equal([2, 5], Read(store).Select(sample => sample.UsedPercent));
        Assert.Equal(2, File.ReadAllLines(_path).Length);
        Assert.Equal(Read(store), Read(Open()));
    }

    private QuotaHistoryService Open() => new(_path, _clock);

    private IReadOnlyList<QuotaHistorySample> Read(QuotaHistoryService store) =>
        store.GetSamples("a", QuotaHistoryRange.Days30, _clock.Now, TimeZoneInfo.Utc, 10080);

    private static string Line(DateTimeOffset at, int used, string key = "a", int window = 10080) =>
        $$"""{"accountKey":"{{key}}","observedAtUnixSeconds":{{at.ToUnixTimeSeconds()}},"usedPercent":{{used}},"windowDurationMinutes":{{window}},"version":1}""";

    private static QuotaSnapshot Snapshot(DateTimeOffset at, int used) =>
        new(used, 100 - used, 10080, null, at);

    public void Dispose() => File.Delete(_path);

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
