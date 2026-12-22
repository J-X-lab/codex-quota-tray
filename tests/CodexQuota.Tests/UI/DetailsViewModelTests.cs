using CodexQuota.Domain;
using CodexQuota.UI;

namespace CodexQuota.Tests.UI;

public sealed class DetailsViewModelTests
{
    private static readonly QuotaSnapshot Snapshot = new(
        UsedPercent: 4,
        RemainingPercent: 96,
        WindowDurationMinutes: 10080,
        ResetsAt: DateTimeOffset.Parse("2026-07-20T01:05:00Z"),
        ObservedAt: DateTimeOffset.Parse("2026-07-13T05:30:00Z"));

    [Fact]
    public void FooterUsesActualPreferenceAndDoesNotPromiseDataWhenEmpty()
    {
        Assert.Contains("30 秒", DetailsViewModel.Create(Snapshot, ManualRefreshStatus.None,
            TimeZoneInfo.Utc, refreshInterval: TimeSpan.FromSeconds(30)).FooterText);
        Assert.Contains("5 分钟", DetailsViewModel.Create(Snapshot, ManualRefreshStatus.None,
            TimeZoneInfo.Utc, refreshInterval: TimeSpan.FromMinutes(5)).FooterText);
        Assert.DoesNotContain("保留", DetailsViewModel.Create(null, ManualRefreshStatus.Failure,
            TimeZoneInfo.Utc).FooterText);
    }

    [Fact]
    public void Create_FormatsApprovedPrimaryQuotaFields()
    {
        var viewModel = DetailsViewModel.Create(
            Snapshot,
            ManualRefreshStatus.None,
            TimeZoneInfo.Utc);

        Assert.Equal("Codex 周额度", viewModel.Title);
        Assert.Equal("96%", viewModel.RemainingText);
        Assert.Equal(96, viewModel.RemainingPercent);
        Assert.Equal("4%", viewModel.UsedText);
        Assert.Equal("7 天", viewModel.WindowText);
        Assert.Equal("2026-07-20 01:05", viewModel.ResetText);
        Assert.Equal("最后更新 05:30 · 每分钟自动刷新", viewModel.FooterText);
        Assert.Equal(
            "Codex 剩余 96% · 重置 2026-07-20 01:05",
            viewModel.TooltipText);
        Assert.DoesNotContain(
            "Spark",
            string.Join(' ', viewModel.Title, viewModel.RemainingText, viewModel.FooterText));
    }

    [Theory]
    [InlineData(ManualRefreshStatus.Refreshing, "正在刷新…", FooterTone.Neutral)]
    [InlineData(ManualRefreshStatus.Success, "刷新成功 · 05:30", FooterTone.Success)]
    [InlineData(ManualRefreshStatus.Failure, "刷新失败，已保留上次数据", FooterTone.Failure)]
    public void Create_FormatsManualRefreshState(
        ManualRefreshStatus status,
        string expectedFooter,
        FooterTone expectedTone)
    {
        var viewModel = DetailsViewModel.Create(Snapshot, status, TimeZoneInfo.Utc);

        Assert.Equal(expectedFooter, viewModel.FooterText);
        Assert.Equal(expectedTone, viewModel.FooterTone);
    }

    [Fact]
    public void Create_UsesUnavailableValuesBeforeFirstSuccessfulRead()
    {
        var viewModel = DetailsViewModel.Create(
            snapshot: null,
            ManualRefreshStatus.None,
            TimeZoneInfo.Utc);

        Assert.Equal("--", viewModel.RemainingText);
        Assert.Equal(0, viewModel.RemainingPercent);
        Assert.Equal("--", viewModel.UsedText);
        Assert.Equal("--", viewModel.WindowText);
        Assert.Equal("--", viewModel.ResetText);
        Assert.Equal("等待首次同步", viewModel.FooterText);
        Assert.Equal("Codex 额度", viewModel.TooltipText);
    }

    [Fact]
    public void Create_KeepsResetVisibleAcrossRefreshIntervals()
    {
        var viewModel = DetailsViewModel.Create(
            Snapshot,
            ManualRefreshStatus.None,
            TimeZoneInfo.Utc,
            refreshInterval: TimeSpan.FromMinutes(10));

        Assert.Equal("2026-07-20 01:05", viewModel.ResetText);
        Assert.Equal("Codex 剩余 96% · 重置 2026-07-20 01:05", viewModel.TooltipText);
        Assert.Equal("最后更新 05:30 · 每 10 分钟自动刷新", viewModel.FooterText);
    }

    [Fact]
    public void Create_LeavesUnavailableResetBlankWhenServerSendsNoTime()
    {
        var viewModel = DetailsViewModel.Create(
            Snapshot with { ResetsAt = null },
            ManualRefreshStatus.None,
            TimeZoneInfo.Utc);

        Assert.Equal("--", viewModel.ResetText);
        Assert.DoesNotContain("预计到期", viewModel.TooltipText);
    }

    [Fact]
    public void Create_PlusFormatsFiveHourPrimaryAndWeeklySecondary()
    {
        var snapshot = new QuotaSnapshot(
            UsedPercent: 12,
            RemainingPercent: 88,
            WindowDurationMinutes: 300,
            ResetsAt: DateTimeOffset.Parse("2026-07-20T01:05:00Z"),
            ObservedAt: DateTimeOffset.Parse("2026-07-13T05:30:00Z"),
            SecondaryWindow: new QuotaWindowSnapshot(
                UsedPercent: 34,
                RemainingPercent: 66,
                WindowDurationMinutes: 10080,
                ResetsAt: DateTimeOffset.Parse("2026-07-27T02:15:00Z")));

        var viewModel = DetailsViewModel.Create(
            snapshot,
            ManualRefreshStatus.None,
            TimeZoneInfo.Utc);

        Assert.Equal("Codex 5 小时额度", viewModel.Title);
        Assert.Equal("5 小时", viewModel.PrimaryWindowName);
        Assert.Equal("88%", viewModel.RemainingText);
        Assert.Equal("12%", viewModel.UsedText);
        Assert.Equal("5 小时", viewModel.WindowText);
        Assert.Equal("2026-07-20 01:05", viewModel.ResetText);
        Assert.NotNull(viewModel.SecondaryWindow);
        Assert.Equal("周额度", viewModel.SecondaryWindow.Name);
        Assert.Equal("34%", viewModel.SecondaryWindow.UsedText);
        Assert.Equal("66%", viewModel.SecondaryWindow.RemainingText);
        Assert.Equal("7 天", viewModel.SecondaryWindow.WindowText);
        Assert.Equal("2026-07-27 02:15", viewModel.SecondaryWindow.ResetText);
        Assert.Equal(
            "Codex 5 小时剩余 88% · 周额度剩余 66%",
            viewModel.TooltipText);
    }

    [Fact]
    public void Create_ProWeeklyOnlyOmitsSecondaryWindow()
    {
        var snapshot = Snapshot with { UsedPercent = 21, RemainingPercent = 79 };

        var viewModel = DetailsViewModel.Create(
            snapshot,
            ManualRefreshStatus.None,
            TimeZoneInfo.Utc);

        Assert.Equal("Codex 周额度", viewModel.Title);
        Assert.Equal("周额度", viewModel.PrimaryWindowName);
        Assert.Equal("79%", viewModel.RemainingText);
        Assert.Equal("7 天", viewModel.WindowText);
        Assert.Null(viewModel.SecondaryWindow);
    }
}
