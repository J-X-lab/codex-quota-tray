using CodexQuota.Domain;
using CodexQuota.SystemIntegration;
using CodexQuota.UI.Dashboard;

namespace CodexQuota.Tests.UI;

public class DashboardDataTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly End = new(2026, 12, 21);

    [Fact]
    public void TokenReadoutDistinguishesSummariesFromExactCounts()
    {
        Assert.Equal("123.45M", DashText.TokenValue(123_454_321, false));
        Assert.Equal("123,454,321", DashText.TokenValue(123_454_321, true));
        Assert.Equal("0", DashText.TokenValue(0, false));
        Assert.Equal("9,223,372,036,854,775,807", DashText.TokenValue(long.MaxValue, true));
    }

    [Fact]
    public void CloudReportUsesActualLastDayFillsGapsAndDoesNotAddDuplicateRows()
    {
        var input = new AccountUsageHistory(
            [new(End, 99), new(End.AddDays(-3), 160), new(End, 40), new(End.AddDays(-7), 12345)],
            new(null, null, null, null, null));
        var stats = CloudReport.Create(input, UsageHistoryRange.Days7);
        Assert.Equal(new long[] { 0, 0, 0, 160, 0, 0, 40 }, stats.Days.Select(d => d.Tokens));
        Assert.Equal(200, stats.Total);
        Assert.Equal(2, stats.ActiveDays);
        Assert.Equal(160, stats.Peak?.Tokens);
        Assert.Equal(End, stats.Days[^1].StartDate);
        Assert.Equal(30, CloudReport.Create(input, UsageHistoryRange.Days30).Days.Count);
        Assert.Equal(90, CloudReport.Create(input, UsageHistoryRange.Days90).Days.Count);
    }

    [Fact]
    public void MissingDataDoesNotLookLikeAWeekOfZeros()
    {
        Assert.Empty(CloudReport.Create(null, UsageHistoryRange.Days7).Days);
        Assert.Empty(CloudReport.Create(new([], new(11, 2, null, null, null)), UsageHistoryRange.Days30).Days);
        Assert.Null(CloudReport.Create(null, UsageHistoryRange.Days7).Peak);
    }

    [Theory]
    [InlineData(-1, "等待重置")]
    [InlineData(0, "等待重置")]
    [InlineData(1, "1 分钟")]
    [InlineData(59, "59 分钟")]
    [InlineData(60, "1 小时")]
    [InlineData(75, "1 小时 15 分")]
    [InlineData(3100, "2 天 3 小时")]
    public void CountdownStaysReadableAtBoundaries(int minutes, string expected)
    {
        Assert.Equal(expected, DashText.Countdown(Now.AddMinutes(minutes), Now));
        Assert.Equal("时间待同步", DashText.Countdown(null, Now));
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(1020, "1.02K")]
    [InlineData(999994, "999.99K")]
    [InlineData(999995, "1M")]
    [InlineData(999995000, "1B")]
    [InlineData(999995000000, "1T")]
    [InlineData(1500000, "1.5M")]
    [InlineData(3000000000, "3B")]
    public void CompactAmountsFitThePanel(long amount, string label)
    {
        Assert.Equal(label, DashText.Compact(amount));
    }

    [Fact]
    public void PaceComparesRemainingTimeToRemainingPercentWithoutPredictingFromTwoPoints()
    {
        Assert.Equal("用量与时间进度一致", DashText.Pace(50, 300, Now.AddMinutes(150), Now));
        Assert.Equal("比均匀进度多用 10 个百分点", DashText.Pace(40, 300, Now.AddMinutes(150), Now));
        Assert.Equal("比均匀进度少用 30 个百分点", DashText.Pace(80, 300, Now.AddMinutes(150), Now));
        Assert.Null(DashText.Pace(80, null, Now, Now));
        Assert.Null(DashText.Pace(80, 300, null, Now));
        Assert.Null(DashText.Pace(80, 300, Now.AddMinutes(380), Now));
        Assert.Null(DashText.Pace(80, 300, Now.AddHours(-1), Now));
    }

    [Fact]
    public void QuotaGraphKeepsRealTimestampsAndNearestPointSearch()
    {
        var sample = new QuotaHistorySample[] { new(Now.AddHours(-6), 24), new(Now.AddHours(-5), 40), new(Now, 58) };
        var series = PlotSeries.Quota(QuotaHistoryTrends.Create(sample), Now.AddHours(-7), Now);
        Assert.Equal(0, series.Nearest(0));
        Assert.Equal(1, series.Nearest(.32f));
        Assert.Equal(2, series.Nearest(1));
        Assert.InRange(series.Points[0].Position, .14, .15);
        Assert.Equal(34, series.RangeUsage);
        Assert.True(series.Maximum > series.Minimum);
        Assert.Equal(-1, PlotSeries.Empty.Nearest(.5f));
    }

    [Fact]
    public void ClusteredResetsOnlySimplifyTheStrokeAtLowResolution()
    {
        var samples = new QuotaHistorySample[]
        {
            new(Now.AddHours(-4), 1), new(Now.AddMinutes(-91), 1), new(Now.AddMinutes(-90), 37),
            new(Now, 1), new(Now.AddMinutes(15), 37), new(Now.AddMinutes(32), 2),
            new(Now.AddMinutes(37), 37), new(Now.AddMinutes(77), 2), new(Now.AddMinutes(82), 38),
            new(Now.AddHours(6), 43)
        };
        var trend = QuotaHistoryTrends.Create(samples);
        var month = PlotSeries.Quota(trend, Now.AddDays(-15), Now.AddDays(15));
        var trace = month.ForQuotaTrace(286, 2.1f);
        Assert.Equal([1L, 1L, 38L, 43L], trace.Points.Select(p => p.Value));
        Assert.True(trace.Points[2].BreakBefore);
        Assert.Equal(trend.UsagePercent, trace.RangeUsage);
        Assert.Equal(3, month.Points.Count(p => p.BreakBefore));
        Assert.Equal(samples.Length, month.Points.Count);
        Assert.Equal(5, month.Nearest(month.Points[5].Position));

        var day = PlotSeries.Quota(trend, Now.AddHours(-12), Now.AddHours(12));
        Assert.Same(day, day.ForQuotaTrace(286, 2.1f));
    }

    [Fact]
    public void QuotaGraphPreservesResetsAndFlatRangesAreVisible()
    {
        var flat = PlotSeries.Quota(QuotaHistoryTrends.Create([new(Now, 100)]), Now, Now);
        Assert.Equal(0, flat.Nearest(.2f));
        Assert.InRange(flat.Points[0].Position, 0, 1);
        Assert.True(flat.Minimum < flat.Maximum);
        var past = Now.AddHours(-5);
        var series = PlotSeries.Quota(QuotaHistoryTrends.Create([new(past, 90), new(Now, 4)]), past, Now);
        Assert.True(series.Points[1].BreakBefore);
        Assert.Equal(4, series.RangeUsage);
    }
}
