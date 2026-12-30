using CodexQuota.Domain;
using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class QuotaHistoryTrendsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_NormalizesOrderInvalidValuesAndSameSecondCorrections()
    {
        var trend = QuotaHistoryTrends.Create([
            Point(4, 30), Point(1, 10), Point(2, 90), Point(2, 20), Point(3, -1), Point(5, 101)
        ]);

        Assert.Equal(3, trend.SampleCount);
        Assert.Equal([10, 20, 30], trend.Points.Select(s => s.UsedPercent));
        Assert.Equal(20d, trend.UsagePercent);
        Assert.Equal(0, trend.ResetCount);
    }

    [Fact]
    public void Create_EmptyAndSingleSampleDoNotInventUsage()
    {
        var empty = QuotaHistoryTrends.Create([]);
        Assert.Null(empty.UsagePercent);
        Assert.Empty(empty.Points);
        Assert.Equal(0, empty.SampleCount);
        Assert.Equal(0d, QuotaHistoryTrends.Create([Point(1, 80)]).UsagePercent);
    }

    [Fact]
    public void Create_RecognizesRolloverWhenConsumptionCatchesUpBetweenReadings()
    {
        var trend = QuotaHistoryTrends.Create([
            Point(0, 20, 30), Point(10, 31, 30),
            Point(30, 31, 330), Point(31, 50, 330),
            Point(360, 63, 630)
        ]);

        Assert.Equal(11 + 31 + 19 + 63d, trend.UsagePercent);
        Assert.Equal(2, trend.ResetCount);
    }

    [Fact]
    public void Create_DoesNotTreatScheduleDriftOrStaleResetTimestampAsNewCycle()
    {
        var trend = QuotaHistoryTrends.Create([
            Point(0, 5, 60), Point(30, 10, 62), Point(63, 15, 62), Point(64, 20, 62)
        ]);

        Assert.Equal(15d, trend.UsagePercent);
        Assert.Equal(0, trend.ResetCount);
    }

    [Fact]
    public void IsolatedZeroBetweenMatchingReadingsDoesNotChargeThePreviousCycleTwice()
    {
        var samples = new[]
        {
            Point(0, 81), Point(100, 95), Point(101, 95), Point(102, 0),
            Point(103, 95), Point(104, 95), Point(105, 95), Point(106, 95),
            Point(107, 0), Point(108, 0), Point(900, 85)
        };
        foreach (var budget in new[] { 2, 4, 640 })
        {
            var trend = QuotaHistoryTrends.FromRange(samples, 0, samples.Length, budget, samples[3].ObservedAt.UtcTicks);
            Assert.Equal(95 - 81 + 85d, trend.UsagePercent);
            Assert.Equal(1, trend.ResetCount);
            Assert.Equal(samples.Length, trend.SampleCount);
            Assert.DoesNotContain(samples[3], trend.Points);
            if (budget >= 4) Assert.Contains(samples[8], trend.Points);
        }

        // Context just before the left edge can identify a bad baseline, but cannot add usage.
        var tail = QuotaHistoryTrends.FromRange(samples, 3, samples.Length - 3, 640);
        Assert.Equal(85d, tail.UsagePercent);
        Assert.Equal(samples[4], tail.Points[0]);
        Assert.Equal(0, samples[3].UsedPercent);
        var beforeRecovery = QuotaHistoryTrends.FromRange(samples, 0, 4, 640);
        Assert.Equal(samples[3], beforeRecovery.Points[^1]);
        Assert.Equal(1, beforeRecovery.ResetCount);
    }

    [Fact]
    public void ReturningToAnActiveDeadlineCorrectsOnlyTheVisiblePartOfTheDip()
    {
        var samples = new[]
        {
            Point(0, 16, 90), Point(1, 18, 90), Point(2, 0, 302), Point(3, 0, 303),
            Point(4, 19, 90), Point(5, 19, 90), Point(6, 0, 306), Point(7, 2, 306)
        };
        var complete = QuotaHistoryTrends.Create(samples);
        Assert.Equal([16, 18, 19, 19, 0, 2], complete.Points.Select(s => s.UsedPercent));
        Assert.Equal(5d, complete.UsagePercent);
        Assert.Equal(1, complete.ResetCount);

        // An incomplete query must not peek at the later recovery.
        var pending = QuotaHistoryTrends.FromRange(samples, 0, 4, 640);
        Assert.Equal(1, pending.ResetCount);
        Assert.Equal(samples[3], pending.Points[^1]);
        foreach (var start in new[] { 2, 3 })
        {
            var tail = QuotaHistoryTrends.FromRange(samples, start, samples.Length - start, 3,
                samples[3].ObservedAt.UtcTicks);
            Assert.Equal(samples.Length - start, tail.SampleCount);
            Assert.Equal(samples[4], tail.Points[0]);
            Assert.Equal(1, tail.ResetCount);
            Assert.Equal(2d, tail.UsagePercent);
        }
    }

    [Fact]
    public void OnlyBriefUnconfirmedDeadlineChangesCanBeDiscarded()
    {
        QuotaHistorySample[][] keep =
        [
            [Point(0, 18, 90), Point(1, 0, 301), Point(2, 18, 301)], // new cycle confirmed
            [Point(0, 18, 90), Point(1, 0, 301), Point(2, 0, 301), Point(3, 18, 90)], // stable zero deadline
            [Point(0, 18, 2), Point(1, 0, 301), Point(2, 18, 2)], // original cycle expired
            [Point(0, 18, 90), Point(1, 0, 301), Point(2, 1, 90)], // reading did not recover
            [Point(0, 18, 90), Point(1, 0, 301), Point(20, 18, 90)], // long gap after zero
            [Point(0, 18, 90), Point(20, 0, 320), Point(21, 18, 90)], // long gap before zero
            [Point(0, 18), Point(1, 0, 301), Point(2, 18)] // no known original deadline
        ];
        foreach (var samples in keep)
        {
            var trend = QuotaHistoryTrends.Create(samples);
            Assert.Equal(samples, trend.Points);
            Assert.Equal(1, trend.ResetCount);
        }
    }

    [Fact]
    public void MatchingPercentagesDoNotHideConfirmedResetsOrLongGaps()
    {
        var rollover = QuotaHistoryTrends.Create([
            Point(0, 81, 3), Point(1, 95, 3), Point(2, 95, 3), Point(3, 0, 303),
            Point(4, 95, 303), Point(5, 95, 303), Point(303, 0, 603), Point(400, 85, 603)
        ]);
        var gap = QuotaHistoryTrends.Create([
            Point(0, 81), Point(1, 95), Point(2, 95), Point(3, 0),
            Point(100, 95), Point(101, 95), Point(120, 0), Point(200, 85)
        ]);
        var sustained = QuotaHistoryTrends.Create([
            Point(0, 81), Point(1, 95), Point(2, 95), Point(3, 0), Point(4, 0),
            Point(5, 95), Point(6, 95), Point(7, 0), Point(8, 85)
        ]);
        foreach (var trend in new[] { rollover, gap, sustained })
        {
            Assert.Equal(2, trend.ResetCount);
            Assert.Equal(95 - 81 + 95 + 85d, trend.UsagePercent);
        }
    }

    [Fact]
    public void SameCycleRoundingCorrections_DoNotAccumulateRecoveryTwice()
    {
        var samples = new[] { 50, 52, 51, 50, 52, 51, 53 }
            .Select((v, i) => Point(i, v, 90)).ToArray();
        var trend = QuotaHistoryTrends.Create(samples);

        Assert.Equal(3d, trend.UsagePercent);
        Assert.Equal(0, trend.ResetCount);
        Assert.False(QuotaHistoryTrends.IsReset(samples[1], samples[2]));
        Assert.False(QuotaHistoryTrends.IsReset(Point(1, 52, 90), Point(2, 50, 90)));
    }

    [Fact]
    public void ManualResetAndLegacyDrop_StartNewCycleEvenWhenScheduleIsMissingOrUnchanged()
    {
        var trend = QuotaHistoryTrends.Create([
            Point(0, 75, 90), Point(10, 80, 90), Point(15, 2, 90), Point(20, 8, 90),
            Point(21, 7), Point(22, 8)
        ]);

        Assert.Equal(5 + 8 + 8d, trend.UsagePercent);
        Assert.Equal(2, trend.ResetCount);
        Assert.True(QuotaHistoryTrends.IsReset(Point(1, 20, 90), Point(2, 19, 91)));
    }

    [Fact]
    public void TinyBudgets_StillUseFullPrecisionCountsAndRespectSeriesOffsets()
    {
        var points = Enumerable.Range(0, 160)
            .Select(i => Point(i, i % 27, 30 + i / 30 * 30))
            .ToArray();
        var expected = QuotaHistoryTrends.Create(points[3..^1]);
        for (var budget = 2; budget < points.Length; budget++)
        {
            var trend = QuotaHistoryTrends.FromRange(points, 3, points.Length - 4, budget);
            Assert.Equal(expected.SampleCount, trend.SampleCount);
            Assert.Equal(expected.ResetCount, trend.ResetCount);
            Assert.Equal(expected.UsagePercent, trend.UsagePercent);
            Assert.Equal(points[3], trend.Points[0]);
            Assert.Equal(points[^2], trend.Points[^1]);
            Assert.InRange(trend.Points.Count, 2, budget);
        }
    }

    [Fact]
    public void Create_AccumulatesLegacyRolloverAndKeepsEachEdgeWhenDecimated()
    {
        var values = Enumerable.Range(0, 600).Select(i => Point(i, (i / 2) % 100)).ToArray();
        var trend = QuotaHistoryTrends.Create(values, maxPoints: 32);

        Assert.Equal(297d, trend.UsagePercent);
        Assert.Equal(600, trend.SampleCount);
        Assert.Equal(2, trend.ResetCount);
        Assert.InRange(trend.Points.Count, 6, 32);
        Assert.Equal(values[0], trend.Points[0]);
        Assert.Equal(values[^1], trend.Points[^1]);
        Assert.Contains(values[199], trend.Points);
        Assert.Contains(values[200], trend.Points);
        Assert.Contains(values[399], trend.Points);
        Assert.Contains(values[400], trend.Points);
        Assert.True(trend.Points.Zip(trend.Points.Skip(1)).All(p => p.First.ObservedAt < p.Second.ObservedAt));
    }

    [Fact]
    public void Create_WhenManyResetsExceedPixelBudget_CountsAllCyclesBeforeSampling()
    {
        var dense = Enumerable.Range(0, 3000).Select(i => Point(i, i % 2 == 0 ? 0 : 99)).ToArray();
        var trend = QuotaHistoryTrends.Create(dense, maxPoints: 25);

        Assert.Equal(1499, trend.ResetCount);
        Assert.Equal(1500 * 99d, trend.UsagePercent);
        Assert.InRange(trend.Points.Count, 2, 25);
        Assert.Equal(dense[0], trend.Points[0]);
        Assert.Equal(dense[^1], trend.Points[^1]);
    }

    [Fact]
    public void Create_ProtectsPublishedDataAndRejectsInvalidBudgets()
    {
        var source = new[] { Point(1, 10), Point(2, 11), Point(3, 12) };
        var trend = QuotaHistoryTrends.Create(source, maxPoints: 2);
        source[0] = Point(1, 100);
        Assert.Equal(10, trend.Points[0].UsedPercent);
        Assert.Equal(12, trend.Points[^1].UsedPercent);
        Assert.Throws<ArgumentOutOfRangeException>(() => QuotaHistoryTrends.Create(source, 1));
    }

    private static QuotaHistorySample Point(int minute, int used, int? resetMinute = null) =>
        new(Start.AddMinutes(minute), used, resetMinute is null ? null : Start.AddMinutes(resetMinute.Value));
}
