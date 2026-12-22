using System.Drawing;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;
using CodexQuota.UI.Dashboard;

namespace CodexQuota.Tests.UI;

public class DashboardLayoutTests
{
    internal static readonly DateTimeOffset Now = new(2026, 12, 22, 11, 0, 0, TimeSpan.Zero);
    internal static readonly QuotaSnapshot Plus = new(28, 72, 300, Now.AddMinutes(174), Now,
        new(41, 59, 10080, Now.AddDays(3)), new("Plus", 10, 1, Now.AddDays(2)));
    internal static readonly QuotaSnapshot Pro = new(17, 83, 10080, Now.AddDays(5), Now);
    internal static DashboardState State(QuotaSnapshot? snapshot) =>
        DashboardState.Initial with { Snapshot = snapshot, Now = Now };

    [Fact]
    public void AllDefaultPagesKeepTabsStillEvenWhenAccountBenefitsVary()
    {
        foreach (var snapshot in new[] { Plus, Pro, null })
        {
            var state = State(snapshot);
            var layouts = Enum.GetValues<DashPage>()
                .Select(page => DashboardLayout.Build(state with { Page = page })).ToArray();
            Assert.Single(layouts.Select(x => x.Height).Distinct());
            Assert.All(layouts, layout => Assert.True(layout.Footer.Top > layout.Plots.Last().Card.Bottom));
        }
    }

    [Fact]
    public void OnlyPlusHasTwoWindowsAndSwitchingDoesNotRetargetHero()
    {
        var plus = State(Plus) with { Window = QuotaHistoryWindowMode.Weekly };
        var layout = DashboardLayout.Build(plus);
        Assert.Equal("周额度", plus.Selection.DisplayName);
        Assert.Equal(72, plus.Snapshot!.RemainingPercent);
        Assert.True(layout.Has(DashAction.FiveHours));
        Assert.True(layout.Has(DashAction.Weekly));
        Assert.True(layout.Hero.Height > DashboardLayout.Build(State(Pro)).Hero.Height);
        var single = DashboardLayout.Build(State(Pro));
        Assert.False(single.Has(DashAction.Weekly));
        Assert.False(single.Has(DashAction.FiveHours));
        Assert.Equal("周额度", State(Pro).Selection.DisplayName);
    }

    [Fact]
    public void HiddenChartsCollapseAndSummaryHasNoPhantomVoucherOrEstimatedDate()
    {
        var normal = State(Pro);
        var narrow = normal with { ShowQuota = false, ShowCloud = false };
        var layout = DashboardLayout.Build(narrow);
        Assert.Empty(layout.Plots);
        Assert.True(layout.Height < DashboardLayout.Build(normal).Height);
        Assert.False(layout.Has(DashAction.QuotaDay));
        Assert.False(layout.Has(DashAction.CloudWeek));
        Assert.True(layout.Extras.IsEmpty);
        Assert.Null(typeof(DashboardState).GetProperty("Expiry",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic));
        var voucherOnly = narrow with { Snapshot = Pro with { Benefits = new("Pro", null, 1, Now.AddDays(1)) } };
        Assert.Equal(30, DashboardLayout.Build(voucherOnly).Extras.Height);
        Assert.Equal(60, DashboardLayout.Build(State(Plus)).Extras.Height);
        var available = new QuotaBenefits("Pro", null, 1, Now.AddMinutes(1));
        Assert.True((normal with { Snapshot = Pro with { Benefits = available } }).HasVoucher);
        Assert.False((normal with { Snapshot = Pro with { Benefits = available }, Now = Now.AddMinutes(1) }).HasVoucher);
    }

    [Fact]
    public void EveryInteractiveRegionFitsAndCanBeHitWithoutOverlap()
    {
        foreach (var snapshot in new[] { Plus, Pro, null })
            foreach (var page in Enum.GetValues<DashPage>())
            {
                var state = State(snapshot) with { Page = page };
                var layout = DashboardLayout.Build(state);
                Assert.InRange(layout.Height, 240, 740);
                var bounds = new Rectangle(0, 0, DashboardLayout.Width, layout.Height);
                Assert.All(layout.Targets, target =>
                {
                    Assert.True(bounds.Contains(target.Bounds), target.ToString());
                    Assert.True(target.Bounds.Width >= 24 && target.Bounds.Height >= 24);
                    Assert.Equal(target.Action, layout.Hit(Center(target.Bounds))?.Action);
                    Assert.DoesNotContain(layout.Targets, other => other != target &&
                        other.Bounds.IntersectsWith(target.Bounds));
                });
                Assert.All(layout.Plots, plot => Assert.True(bounds.Contains(plot.Bounds)));
                Assert.Null(layout.Hit(new Point(-1, -1)));
            }
    }

    [Theory]
    [InlineData(96, 1920, 1040)]
    [InlineData(144, 1920, 1000)]
    [InlineData(192, 1366, 720)]
    [InlineData(120, 800, 600)]
    public void PopupFitsSmallAndNegativeCoordinateDisplays(int dpi, int width, int height)
    {
        var screen = new Rectangle(-width, -height, width, height);
        var fit = PopupFit.For(screen, dpi, DashboardLayout.Build(State(Plus)).Height);
        Assert.True(screen.Contains(fit.Bounds));
        Assert.InRange(fit.Scale, .7, dpi / 96d + .01);
        Assert.InRange(screen.Bottom - fit.Bounds.Bottom, 1, 28);
    }

    private static Point Center(Rectangle r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
}
