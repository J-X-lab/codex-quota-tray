using System.Drawing;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;
using CodexQuota.UI.Dashboard;
using static CodexQuota.Tests.UI.DashboardLayoutTests;
using static CodexQuota.Tests.UI.DashboardRenderTests;

namespace CodexQuota.Tests.UI;

[Collection("Desktop")]
public class ValleySceneTests
{
    private static readonly DateTimeOffset Sunset = new(2026, 12, 23, 17, 51, 0, TimeSpan.FromHours(8));

    [Fact]
    public void FixedSunFollowsOneParabolaBetweenBothPassesInBeijingTime()
    {
        Assert.Equal(17.85, ValleyScene.Hour(Sunset.ToUniversalTime()), 6);
        var start = ValleyScene.Sun(6);
        var end = ValleyScene.Sun(18);
        Assert.InRange(start.X, 134, 138);
        Assert.InRange(end.X, 334, 339);
        for (int h = 6; h <= 18; h++)
        {
            var p = ValleyScene.Sun(h);
            Assert.Equal(start.Radius, p.Radius);
            Assert.True(p.Y > p.Radius);
            Assert.Equal(2.28, ValleyScene.Sun(h - 1).Y + ValleyScene.Sun(h + 1).Y - 2 * p.Y, 7);
        }
        using var scene = ValleyScene.Render(Sunset.ToUniversalTime());
        using var dusk = ValleyScene.Render(Sunset.AddMinutes(50));
        Assert.True(scene.GetPixel(665, 109).GetBrightness() > .90f);
        Assert.True(scene.GetPixel(665, 131).GetBrightness() < .85f);
        Assert.True(dusk.GetPixel(665, 109).GetBrightness() < .9f);
    }

    [Theory]
    [InlineData((int)DashPage.Overview, false)]
    [InlineData((int)DashPage.Overview, true)]
    [InlineData((int)DashPage.Account, false)]
    [InlineData((int)DashPage.Device, false)]
    public void ValleyIsIdenticalInsideBothThemes(int pageId, bool dual)
    {
        var page = (DashPage)pageId;
        var state = Example(page, dual ? Plus : Pro) with { Now = Sunset };
        var map = DashboardLayout.Build(state);
        using var art = ValleyScene.Render(state.Now, dual);
        using var light = DashboardRenderer.Render(state, map, ResolvedTheme.Light, 1, art, 60, usingDefault: true, scene: CoverScene.Valley);
        using var dark = DashboardRenderer.Render(state, map, ResolvedTheme.Dark, 1, art, 60, usingDefault: true, scene: CoverScene.Valley);
        Save(light, $"Valley-{page}-{dual}-Light");
        Save(dark, $"Valley-{page}-{dual}-Dark");
        Assert.NotEqual(light.GetPixel(5, 3), dark.GetPixel(5, 3));
        // The device time range buttons use the surrounding theme.
        var bottom = page == DashPage.Device ? map.Hero.Y + 65 : map.Hero.Bottom - 1;
        for (int x = map.Hero.X + 20; x < map.Hero.Right - 20; x += 5)
        for (int y = map.Hero.Y + 2; y < bottom; y += 3)
            Assert.Equal(light.GetPixel(x, y), dark.GetPixel(x, y));
        if (dual)
            Assert.Equal(art.GetPixel(21, 259), art.GetPixel(380, 340));
    }

    [Fact]
    public void ReadoutFadesOutFromEachLineAndLimitsOverlappingShadows()
    {
        var r = new Rectangle(16, 101, 368, 186);
        using var overlay = new Bitmap(400, 300);
        using (var g = Graphics.FromImage(overlay))
            ValleyScene.Shade(g, r, BackgroundSettingsService.DefaultOverlayPercent / 100f,
                [new(161, 126, 42, 14), new(160, 152.5f, 132, 23), new(161, 190.5f, 130, 13)]);
        int ShadeAt(int x, int y) => overlay.GetPixel(r.X + x, r.Y + y).A;

        Assert.Equal(0, ShadeAt(220, 10));
        Assert.Equal(0, ShadeAt(335, 58));
        Assert.InRange(ShadeAt(73, 65), 98, 105);
        Assert.InRange(ShadeAt(210, 63), 110, 120);
        Assert.True(ShadeAt(166, 32) > ShadeAt(208, 32));
        Assert.True(ShadeAt(210, 63) > ShadeAt(210, 46));
        Assert.True(ShadeAt(210, 63) > ShadeAt(265, 63));
        Assert.True(ShadeAt(210, 96) > ShadeAt(210, 119));
        Assert.InRange(ShadeAt(335, 155), 95, 99);
        Assert.Equal(0, ShadeAt(0, r.Height - 1));
        Assert.Equal(0, ShadeAt(r.Width - 1, r.Height - 1));
        for (var y = 0; y < 130; y++)
        for (var x = 1; x < r.Width; x++)
        {
            Assert.InRange(ShadeAt(x, y), 0, 120);
            Assert.InRange(Math.Abs(ShadeAt(x, y) - ShadeAt(x - 1, y)), 0, 5);
        }
    }

    [Theory]
    [InlineData(.85f)]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void ShorterCountdownAndMissingResetReleaseTheSpaceBehindTheOldLabels(float scale)
    {
        var state = State(Pro);
        var map = DashboardLayout.Build(state);
        var r = map.Hero;
        using var art = new Bitmap(736, 260);
        Bitmap Front(DateTimeOffset? reset) => DashboardRenderer.Render(
            state with { Snapshot = Pro with { ResetsAt = reset } }, map, ResolvedTheme.Dark, scale,
            art, 78, usingDefault: true, scene: CoverScene.PaperTide, deferCover: true);
        int Alpha(Bitmap layer, int x, int y) =>
            layer.GetPixel((int)((r.X + x) * scale), (int)((r.Y + y) * scale)).A;
        using var longer = Front(Now.AddDays(3).AddHours(19));
        using var shorter = Front(Now.AddDays(3));
        using var pending = Front(null);

        // Sample the air just above the digits and below the clock, never the glyphs themselves.
        Assert.True(Alpha(longer, 255, 49) > 65);
        Assert.Equal(0, Alpha(shorter, 255, 49));
        Assert.True(Alpha(shorter, 166, 49) > 65);
        Assert.True(Alpha(shorter, 210, 107) > 65);
        Assert.Equal(0, Alpha(pending, 210, 107));
    }

    [Fact]
    public void TurningOffReadoutShadowsLeavesTheSeaTransparentAndKeepsTheCoverDarkness()
    {
        var state = State(Pro) with { ShowTextShadow = false };
        var map = DashboardLayout.Build(state);
        var r = map.Hero;
        using var sea = PaperTideScene.Still(Now, false);
        Bitmap Front(int darkness) => DashboardRenderer.Render(state, map, ResolvedTheme.Dark, 1, sea,
            darkness, usingDefault: true, scene: CoverScene.PaperTide, deferGauge: true, deferCover: true);
        using var clear = Front(78);
        using var dim = Front(100);
        foreach (var (x, y) in new[] { (73, 65), (165, 44), (210, 83), (335, 58) })
        {
            Assert.Equal(0, clear.GetPixel(r.X + x, r.Y + y).A);
            Assert.InRange(dim.GetPixel(r.X + x, r.Y + y).A, 91, 93);
        }
    }

    [Theory]
    [InlineData(CoverScene.Valley, false)]
    [InlineData(CoverScene.PaperTide, true)]
    public void ShadowSwitchAffectsBothThePreviewAndThePanelButNotTheSecondaryStrip(CoverScene scene, bool dual)
    {
        var state = State(dual ? Plus : Pro with { UsedPercent = 35, RemainingPercent = 65 });
        var map = DashboardLayout.Build(state);
        var r = map.Hero;
        using var white = new Bitmap(736, 2 * r.Height);
        using (var g = Graphics.FromImage(white)) g.Clear(Color.White);
        Bitmap Panel(bool shadow) => DashboardRenderer.Render(state with { ShowTextShadow = shadow }, map,
            ResolvedTheme.Light, 1, white, 78, usingDefault: true, scene: scene);
        using var on = Panel(true);
        using var off = Panel(false);
        using var preview = new Bitmap(off.Width, off.Height, off.PixelFormat);
        using (var g = Graphics.FromImage(preview))
            DashboardRenderer.DrawCoverPreview(g, r, ResolvedTheme.Light, white, 78, dual,
                usingDefault: true, scene: scene, showTextShadow: false);
        foreach (var (x, y) in new[] { (73, 32), (166, 44), (210, 83) })
        {
            Assert.True(on.GetPixel(r.X + x, r.Y + y).R < 215);
            Assert.Equal(255, off.GetPixel(r.X + x, r.Y + y).R);
            Assert.Equal(off.GetPixel(r.X + x, r.Y + y), preview.GetPixel(r.X + x, r.Y + y));
        }
        if (dual)
        {
            var floor = off.GetPixel(r.X + 334, r.Y + 176);
            Assert.True(floor.R < 180);
            Assert.Equal(on.GetPixel(r.X + 334, r.Y + 176), floor);
        }
    }

    [Fact]
    public void AnimationReusesChartLayerAndStopsWhenHidden()
    {
        DashboardFormTests.Sta(() =>
        {
            using var form = new DashboardForm();
            form.Update(_ => Example(DashPage.Overview, Pro) with { Now = Sunset });
            form.ApplyBackground(null, 78, CoverPlacement.Center, scene: CoverScene.Valley);
            form.Open(new(0, 0, 1200, 900));
            using var frame = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(frame, form.ClientRectangle);
            var count = form.RasterCount;
            for (var i = 0; i < 8; i++) form.DrawToBitmap(frame, form.ClientRectangle);
            Assert.Equal(count, form.RasterCount);
            form.Hide();
            var timer = (System.Windows.Forms.Timer)typeof(DashboardForm).GetField("_timer",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(form)!;
            Assert.False(timer.Enabled);
        });
    }
}
