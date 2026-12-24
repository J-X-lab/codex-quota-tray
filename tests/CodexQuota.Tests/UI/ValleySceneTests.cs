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
        using var light = DashboardRenderer.Render(state, map, ResolvedTheme.Light, 1, art, 60, usingDefault: true, valley: true);
        using var dark = DashboardRenderer.Render(state, map, ResolvedTheme.Dark, 1, art, 60, usingDefault: true, valley: true);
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
    public void ReadoutGradientProtectsTheSkyAndSunsetWithoutSeparateTextShadows()
    {
        using var overlay = new Bitmap(368, 186);
        using var path = DetailsCardChrome.CreateRoundedPath(new(0, 0, 368, 186), 16);
        using (var g = Graphics.FromImage(overlay))
            ValleyScene.Shade(g, new(0, 0, 368, 186), path, BackgroundSettingsService.DefaultOverlayPercent / 100f);
        int ShadeAt(int x, int y) => overlay.GetPixel(x, y).A;

        Assert.Equal(0, ShadeAt(220, 10));
        Assert.Equal(0, ShadeAt(335, 58));
        Assert.InRange(ShadeAt(73, 65), 65, 83);
        Assert.InRange(ShadeAt(190, 65), 98, 103);
        Assert.InRange(ShadeAt(190, 119), 55, 75);
        Assert.InRange(ShadeAt(335, 155), 95, 99);
        for (var y = 46; y <= 93; y++)
            Assert.Equal(ShadeAt(190, 65), ShadeAt(190, y));
        for (var x = 1; x <= 335; x++)
            Assert.InRange(Math.Abs(ShadeAt(x, 65) - ShadeAt(x - 1, 65)), 0, 3);
    }

    [Fact]
    public void AnimationReusesChartLayerAndStopsWhenHidden()
    {
        DashboardFormTests.Sta(() =>
        {
            using var form = new DashboardForm();
            form.Update(_ => Example(DashPage.Overview, Pro) with { Now = Sunset });
            form.ApplyBackground(null, 78, CoverPlacement.Center, dynamicCover: true);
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
