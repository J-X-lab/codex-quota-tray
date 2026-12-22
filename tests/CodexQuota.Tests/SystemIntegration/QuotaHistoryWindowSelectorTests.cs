using CodexQuota.Domain;
using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class QuotaHistoryWindowSelectorTests
{
    private static readonly DateTimeOffset ObservedAt =
        DateTimeOffset.Parse("2026-07-14T12:00:00Z");

    [Fact]
    public void Resolve_PlusSelectsRequestedFiveHourOrWeeklyWindow()
    {
        var snapshot = CreatePlusSnapshot();

        var fiveHour = QuotaHistoryWindowSelector.Resolve(
            snapshot,
            QuotaHistoryWindowMode.FiveHour);
        var weekly = QuotaHistoryWindowSelector.Resolve(
            snapshot,
            QuotaHistoryWindowMode.Weekly);

        Assert.Equal(300, fiveHour.WindowDurationMinutes);
        Assert.Equal("5 小时额度", fiveHour.DisplayName);
        Assert.True(fiveHour.CanSwitch);
        Assert.Equal(10080, weekly.WindowDurationMinutes);
        Assert.Equal("周额度", weekly.DisplayName);
        Assert.True(weekly.CanSwitch);
    }

    [Fact]
    public void Resolve_ProAlwaysUsesItsOnlyWeeklyWindow()
    {
        var snapshot = new QuotaSnapshot(
            UsedPercent: 30,
            RemainingPercent: 70,
            WindowDurationMinutes: 10080,
            ResetsAt: null,
            ObservedAt: ObservedAt);

        var selection = QuotaHistoryWindowSelector.Resolve(
            snapshot,
            QuotaHistoryWindowMode.FiveHour);

        Assert.Equal(10080, selection.WindowDurationMinutes);
        Assert.Equal("周额度", selection.DisplayName);
        Assert.False(selection.CanSwitch);
    }

    [Fact]
    public void Resolve_FindsWindowsByDurationInsteadOfJsonPosition()
    {
        var snapshot = new QuotaSnapshot(
            UsedPercent: 40,
            RemainingPercent: 60,
            WindowDurationMinutes: 10080,
            ResetsAt: null,
            ObservedAt: ObservedAt,
            SecondaryWindow: new QuotaWindowSnapshot(20, 80, 300, null));

        var fiveHour = QuotaHistoryWindowSelector.Resolve(
            snapshot,
            QuotaHistoryWindowMode.FiveHour);
        var weekly = QuotaHistoryWindowSelector.Resolve(
            snapshot,
            QuotaHistoryWindowMode.Weekly);

        Assert.Equal(300, fiveHour.WindowDurationMinutes);
        Assert.Equal(10080, weekly.WindowDurationMinutes);
        Assert.True(fiveHour.CanSwitch);
        Assert.True(weekly.CanSwitch);
    }

    private static QuotaSnapshot CreatePlusSnapshot() =>
        new(
            UsedPercent: 20,
            RemainingPercent: 80,
            WindowDurationMinutes: 300,
            ResetsAt: null,
            ObservedAt: ObservedAt,
            SecondaryWindow: new QuotaWindowSnapshot(40, 60, 10080, null));
}
