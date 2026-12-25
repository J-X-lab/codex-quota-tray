using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;
using CodexQuota.UI.Dashboard;
using static CodexQuota.Tests.UI.DashboardLayoutTests;
using static CodexQuota.Tests.UI.DashboardRenderTests;

namespace CodexQuota.Tests.UI;

[Collection("Desktop")]
public sealed class PaperTideSceneTests
{
    private static readonly DateTimeOffset Sunset = new(2026, 12, 25, 16, 56, 0, TimeSpan.FromHours(8));

    [Fact]
    public void DaylightFollowsBeijingTimeAndTheWhaleStaysToTheRightOfTheReadout()
    {
        using var local = PaperTideScene.Still(Sunset, false);
        using var utc = PaperTideScene.Still(Sunset.ToUniversalTime().AddSeconds(45), false);
        using var midnight = PaperTideScene.Still(new DateTimeOffset(Sunset.Date, Sunset.Offset), false);
        Assert.Equal(new Size(736, 260), local.Size);
        Assert.Equal(Sample(local), Sample(utc));
        var sun = PaperTideScene.Sun(16 + 56 / 60d);
        var center = new Point((int)(sun.X / 2), (int)(sun.Y / 2));
        Assert.True(local.GetPixel(center.X, center.Y).GetBrightness() > .8);
        Assert.True(midnight.GetPixel(center.X, center.Y).GetBrightness() < .75);
        for (int hour = 7; hour <= 17; hour++)
        {
            var position = PaperTideScene.Sun(hour);
            Assert.Equal(sun.Radius, position.Radius);
            Assert.True(PaperTideScene.Sun(hour + 1).X > position.X);
            Assert.Equal(1776f / (12.3f * 12.3f),
                PaperTideScene.Sun(hour - 1).Y + PaperTideScene.Sun(hour + 1).Y - 2 * position.Y, 3);
        }
        for (int i = -48; i <= 48; i++)
        {
            var (x, y, _) = PaperTideScene.Flight(i / 10d);
            Assert.InRange(x / 4, 275, 325);
            Assert.InRange(y / 4, 65, 88);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSameSurfaceCyclesWithoutTrailsAndKeepsTheSecondaryWindowStill(bool dual)
    {
        using var tide = new PaperTideScene(Sunset, dual);
        var frame = tide.Frame;
        Assert.Equal(dual ? 372 : 260, frame.Height);
        var start = Sample(frame);
        var floor = frame.GetPixel(60, frame.Height - 5);
        tide.Draw(3950);
        Assert.Same(frame, tide.Frame);
        Assert.NotEqual(start, Sample(frame));
        if (dual) Assert.Equal(floor, frame.GetPixel(60, frame.Height - 5));
        tide.Draw(0);
        Assert.Equal(start, Sample(frame));
        Save(frame, dual ? "Tide-Plus" : "Tide");
    }

    [Theory]
    [InlineData(16, 56, QuotaStyle.AnimatedRing, false)]
    [InlineData(0, 0, QuotaStyle.WaterLevel, false)]
    [InlineData(12, 0, QuotaStyle.OriginalRing, true)]
    [InlineData(6, 31, QuotaStyle.WaterLevel, true)]
    public void BothThemesUseTheSameArtAndPreserveTheDashboardOutsideTheCover(int hour, int minute,
        QuotaStyle style, bool dual)
    {
        var now = new DateTimeOffset(2026, 12, 25, hour, minute, 0, TimeSpan.FromHours(8));
        var state = SampleState(now, dual) with { QuotaStyle = style };
        var map = DashboardLayout.Build(state);
        using var sea = PaperTideScene.Still(now, dual);
        Bitmap WithSea(ResolvedTheme theme) => DashboardRenderer.Render(state, map, theme, 2, sea, 78,
            usingDefault: true, scene: CoverScene.PaperTide);
        using var light = WithSea(ResolvedTheme.Light);
        using var dark = WithSea(ResolvedTheme.Dark);
        using var plain = DashboardRenderer.Render(state, map, ResolvedTheme.Light, 2);
        var r = map.Hero;
        for (var x = 0; x < light.Width; x += 13)
        for (var y = 0; y < light.Height; y += 9)
        {
            if (!r.Contains(x / 2, y / 2))
                Assert.Equal(plain.GetPixel(x, y), light.GetPixel(x, y));
            else if (x > 2 * (r.Left + 16) && x < 2 * (r.Right - 16) && y > 2 * r.Top + 2 && y < 2 * r.Bottom - 2)
                Assert.Equal(dark.GetPixel(x, y), light.GetPixel(x, y));
        }
        using var card = light.Clone(new Rectangle(2 * r.X, 2 * r.Y, 2 * r.Width, 2 * r.Height), light.PixelFormat);
        Save(card, $"Sea-{hour}-card");
    }

    [Fact]
    public void SeaUsesTheExistingValleyShadeInBothThePreviewAndTheLiveCutout()
    {
        var state = SampleState(Sunset, true);
        var map = DashboardLayout.Build(state);
        var bounds = map.Hero;
        using var image = new Bitmap(736, 372);
        using (var g = Graphics.FromImage(image)) g.Clear(Color.White);
        foreach (var darkness in new[] { 0, 78, 100 })
        {
            Bitmap Render(CoverScene scene, bool live = false) => DashboardRenderer.Render(state, map,
                ResolvedTheme.Light, 1, image, darkness, usingDefault: true, scene: scene, deferCover: live);
            using var mountain = Render(CoverScene.Valley);
            using var ocean = Render(CoverScene.PaperTide);
            using var overlay = Render(CoverScene.PaperTide, true);
            using var live = new Bitmap(overlay.Width, overlay.Height);
            using (var g = Graphics.FromImage(live))
            {
                g.Clear(Color.White);
                g.DrawImageUnscaled(overlay, 0, 0);
            }
            for (var x = bounds.Left + 18; x < bounds.Right - 18; x += 8)
            for (var y = bounds.Top + 2; y < bounds.Bottom - 2; y += 6)
            {
                var expected = mountain.GetPixel(x, y);
                Assert.Equal(expected, ocean.GetPixel(x, y));
                Assert.InRange(Math.Abs(expected.R - live.GetPixel(x, y).R), 0, 3);
            }
        }
    }

    [Fact]
    public void SeaRunsOnlyOnTheVisibleOverviewAndReusesTheDashboardLayer()
    {
        DashboardFormTests.Sta(() =>
        {
            using var form = new DashboardForm();
            form.Update(_ => SampleState(Sunset, false) with { QuotaStyle = QuotaStyle.OriginalRing });
            form.ApplyBackground(null, 78, CoverPlacement.Center, CoverScene.PaperTide);
            var work = new Rectangle(0, 0, 1200, 900);
            var timer = (System.Windows.Forms.Timer)typeof(DashboardForm)
                .GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!;
            var sea = typeof(DashboardForm).GetField("_tide", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Assert.Null(sea.GetValue(form));
            form.Open(work, false);
            using var frame = new Bitmap(form.Width, form.Height);
            void Paint() => form.DrawToBitmap(frame, form.ClientRectangle);
            Paint();
            Assert.False(timer.Enabled);
            Save(frame, "Sea-Panel");
            var cached = form.RasterCount;
            var staticFrame = Sample(frame);
            Paint();
            Assert.Equal(staticFrame, Sample(frame));
            form.Open(work);
            var allowed = SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast;
            Assert.Equal(allowed, timer.Enabled);
            var first = Assert.IsType<PaperTideScene>(sea.GetValue(form));
            for (var i = 0; i < 6; i++) Paint();
            Assert.Equal(cached, form.RasterCount);
            Assert.Same(first, sea.GetValue(form));
            form.Update(s => s with { Now = Sunset.AddMinutes(1) });
            Paint();
            Assert.NotSame(first, sea.GetValue(form));
            form.Execute(DashAction.Account);
            Paint();
            form.Hide();
            Assert.False(timer.Enabled);
            Assert.Null(sea.GetValue(form));
            form.Open(work, false);
            Paint();
            Assert.False(timer.Enabled);
            form.Execute(DashAction.Overview);
            using var custom = DashboardCoverTests.Landscape();
            form.ApplyBackground(custom, 78, CoverPlacement.Center, CoverScene.PaperTide);
            Paint();
            Assert.Null(sea.GetValue(form));
            Assert.False(timer.Enabled);
        });
    }

    private static DashboardState SampleState(DateTimeOffset now, bool dual)
    {
        var snapshot = (dual ? Plus : Pro) with
        {
            UsedPercent = 42, RemainingPercent = 58, ObservedAt = now,
            ResetsAt = dual ? now.AddMinutes(174) : now.AddDays(3).AddHours(19).AddMinutes(4)
        };
        return Example(DashPage.Overview, snapshot) with { Now = now };
    }

    private static int[] Sample(Bitmap frame)
    {
        var sample = new List<int>();
        for (var y = 2; y < frame.Height; y += 9)
        for (var x = 3; x < frame.Width; x += 11)
            sample.Add(frame.GetPixel(x, y).ToArgb());
        return sample.ToArray();
    }
}
