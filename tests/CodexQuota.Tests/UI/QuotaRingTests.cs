using System.Drawing;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;
using CodexQuota.UI.Dashboard;
using static CodexQuota.Tests.UI.DashboardLayoutTests;

namespace CodexQuota.Tests.UI;

public class QuotaRingTests
{
    [Fact]
    public void WaterKeepsRipplingWithoutChangingTheReadingOrRestartingOnRefresh()
    {
        Assert.True(GaugeFrame.At(58, 600, style: QuotaStyle.AnimatedRing).Moving);
        var still = GaugeFrame.At(58, 600, style: QuotaStyle.WaterLevel);
        Assert.True(still.Moving);
        Assert.False(still.Changing);
        Assert.Equal(58, still.Percent);
        Assert.InRange(still.Delay, 30, 50);
        Assert.NotEqual(still.WavePhase, GaugeFrame.At(58, 1200, style: QuotaStyle.WaterLevel).WavePhase);
        Assert.Equal(still, GaugeFrame.At(58, 3200, style: QuotaStyle.WaterLevel));
        Assert.Equal(new GaugeFrame(36), GaugeFrame.At(36, 100, 58, QuotaStyle.OriginalRing));
        var middle = GaugeFrame.At(36, 600, 58, QuotaStyle.WaterLevel, startedMs: 330);
        Assert.True(middle.Changing);
        Assert.Equal(still.WavePhase, middle.WavePhase);
        Assert.Equal(47, middle.Percent);
        Assert.Equal(0, middle.Light);
        Assert.Equal(0, middle.Pulse);
        Assert.Equal(GaugeFrame.At(36, 870, style: QuotaStyle.WaterLevel),
            GaugeFrame.At(36, 870, 58, QuotaStyle.WaterLevel, startedMs: 330));
        Assert.True(GaugeFrame.At(2, 2200, style: QuotaStyle.WaterLevel).Moving);
        Assert.Equal(new GaugeFrame(0), GaugeFrame.At(0, 2200, style: QuotaStyle.WaterLevel));
        Assert.Equal(new GaugeFrame(100), GaugeFrame.At(100, 540, 58, QuotaStyle.WaterLevel));
    }

    [Theory]
    [InlineData(58, false, 1f)]
    [InlineData(31, true, 1.5f)]
    [InlineData(9, false, .85f)]
    [InlineData(78, false, 2f)]
    public void OnlyPixelsNearTheSurfaceMoveAtConstantQuota(int value, bool light, float scale)
    {
        var cover = CoverColors.For(light ? ResolvedTheme.Light : ResolvedTheme.Dark, true);
        using var water = new WaterDigits(value, cover);
        Bitmap Render(float phase)
        {
            var image = new Bitmap((int)(175 * scale), (int)(130 * scale));
            using var g = Graphics.FromImage(image);
            using var d = new DashCanvas(g, DashboardColors.For(light ? ResolvedTheme.Light : ResolvedTheme.Dark), scale);
            QuotaGauge.DrawWater(d, 0, cover, water, phase);
            return image;
        }
        using var start = Render(0);
        using var next = Render(.5f);
        using var loop = Render(1);
        var strip = water.SurfaceBounds(0);
        int changed = 0;
        for (int y = 0; y < start.Height; y++)
        for (int x = 0; x < start.Width; x++)
        {
            var before = start.GetPixel(x, y);
            var after = next.GetPixel(x, y);
            Assert.Equal(before, loop.GetPixel(x, y));
            if (before == after) continue;
            Assert.True(strip.Contains((int)(x / scale), (int)(y / scale)));
            Assert.Equal(before.A, after.A);
            changed++;
        }
        Assert.True(changed > 8);
    }

    [Theory]
    [InlineData(QuotaStyle.AnimatedRing, false)]
    [InlineData(QuotaStyle.OriginalRing, false)]
    [InlineData(QuotaStyle.OriginalRing, true)]
    [InlineData(QuotaStyle.WaterLevel, false)]
    [InlineData(QuotaStyle.WaterLevel, true)]
    public void BackgroundPreviewUsesTheSameGaugeAsTheDashboard(QuotaStyle style, bool dual)
    {
        var snapshot = dual ? Plus : Pro with { UsedPercent = 35, RemainingPercent = 65 };
        var state = State(snapshot) with { QuotaStyle = style };
        var map = DashboardLayout.Build(state);
        var theme = dual ? ResolvedTheme.Light : ResolvedTheme.Dark;
        using var scene = BackgroundSettingsService.LoadDefaultCover(daylight: dual);
        using var view = DashboardRenderer.Render(state, map, theme, 1, scene, 50, usingDefault: true);
        using var preview = new Bitmap(view.Width, view.Height, view.PixelFormat);
        using (var g = Graphics.FromImage(preview))
        {
            g.Clear(DashboardColors.For(theme).Canvas);
            DashboardRenderer.DrawCoverPreview(g, map.Hero, theme, scene, 50, dual,
                usingDefault: true, quotaStyle: style);
        }
        var region = QuotaGauge.Bounds(map.Hero.Y);
        for (int y = region.Top; y < region.Bottom; y++)
        for (int x = region.Left; x < region.Right; x++)
            Assert.Equal(view.GetPixel(x, y), preview.GetPixel(x, y));
    }

    [Theory]
    [InlineData(0, .85f)]
    [InlineData(1, 1f)]
    [InlineData(5, 1f)]
    [InlineData(20, 1.5f)]
    [InlineData(58, 1f)]
    [InlineData(99, 1f)]
    [InlineData(100, 2f)]
    public void WaterLevelFillsOnlyTheDigitsFromBelow(int value, float scale)
    {
        using var b = new Bitmap((int)(175 * scale), (int)(130 * scale));
        using (var g = Graphics.FromImage(b))
        using (var d = new DashCanvas(g, DashboardColors.DarkTheme, scale))
            QuotaGauge.Draw(d, 0, CoverColors.For(ResolvedTheme.Dark, true, CoverScene.Valley), QuotaStyle.WaterLevel, value);
        var colored = 0;
        var dry = 0;
        for (int y = 0; y < b.Height; y++)
        for (int x = 0; x < b.Width; x++)
        {
            var c = b.GetPixel(x, y);
            if (c.A == 0) continue;
            Assert.InRange(x / scale, 25, 153);
            Assert.InRange(y / scale, 20, 110);
            if (x / scale > 94 || y / scale > 84 || c.A < 242) continue;
            if (c.GetSaturation() > .3f)
            {
                colored++;
                if (value == 58) Assert.True(y / scale > 46);
            }
            else
            {
                dry++;
                if (value == 58) Assert.True(y / scale < 55);
            }
        }
        if (value is 0 or 100) Assert.Equal(0, dry);
        if (value is > 0 and < 90) Assert.True(dry > 0);
        if (value == 0 || value >= 5) Assert.True(colored > 0);
    }

    [Fact]
    public void HighlightDoesNotMoveTheReadingAndSleepsBetweenPasses()
    {
        var middle = GaugeFrame.At(58, 1150);
        Assert.Equal(58, middle.Percent);
        Assert.InRange(middle.Light, .49f, .51f);
        Assert.Equal(0, middle.Pulse);
        Assert.Equal(0, GaugeFrame.At(58, 2300).Pulse);
        Assert.False(GaugeFrame.At(58, 2400).Moving);
        var idle = GaugeFrame.At(58, 3200);
        Assert.False(idle.Moving);
        Assert.Equal(1200, idle.Delay);
        Assert.Equal(middle, GaugeFrame.At(58, 5550));
        Assert.Equal(0, GaugeFrame.At(0, 900).Delay);
        Assert.Equal(0, GaugeFrame.At(2, 2200).Light);
        Assert.Equal(1, GaugeFrame.At(2, 2200).Pulse);
    }

    [Fact]
    public void ShineTravelsFromTheRemainingTipBackTowardTwelve()
    {
        // At 58% the tip is in the lower left. The light should cross the
        // bottom, then the right side, then fade as it approaches the top.
        Assert.InRange(BrightestAngle(575), 65, 90);
        Assert.InRange(BrightestAngle(1150), 10, 35);
        Assert.InRange(BrightestAngle(1725), -50, -25);

        static double BrightestAngle(long ms)
        {
            using var image = new Bitmap(154, 130);
            using (var g = Graphics.FromImage(image))
            using (var canvas = new DashCanvas(g, DashboardColors.DarkTheme, 1))
                QuotaRing.Highlight(canvas, 0, CoverColors.For(ResolvedTheme.Dark, true), GaugeFrame.At(58, ms));
            int peak = 0;
            var location = Point.Empty;
            for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
            {
                var alpha = image.GetPixel(x, y).A;
                if (alpha <= peak) continue;
                peak = alpha;
                location = new(x, y);
            }
            Assert.True(peak > 0);
            return Math.Atan2(location.Y - 65, location.X - 89) * 180 / Math.PI;
        }
    }

    [Theory]
    [InlineData(58, 36)]
    [InlineData(0, 100)]
    [InlineData(100, 0)]
    public void ChangingReadingsAreMonotoneAndCanRetargetWithoutJumping(int from, int to)
    {
        var previous = (float)from;
        for (var ms = 0; ms < 1200; ms += 13)
        {
            var frame = GaugeFrame.At(to, ms, from);
            Assert.InRange(frame.Percent, Math.Min(previous, to), Math.Max(previous, to));
            Assert.Equal(0, frame.Light);
            previous = frame.Percent;
        }
        Assert.Equal(to, previous);
        Assert.False(GaugeFrame.At(to, 1200, from).Changing);
        var mid = GaugeFrame.At(to, 200, from);
        Assert.True(mid.Changing);
        Assert.Equal(mid.Percent, GaugeFrame.At(from, 0, mid.Percent).Percent, 4);
    }

    [Theory]
    [InlineData(0, 1f)]
    [InlineData(1, 1f)]
    [InlineData(5, 1.5f)]
    [InlineData(20, 1f)]
    [InlineData(58, 1f)]
    [InlineData(99, .85f)]
    [InlineData(100, 2f)]
    public void HighlightStaysOnTheRingAndPreservesTheCachedReading(int percent, float scale)
    {
        var now = new DateTimeOffset(2026, 12, 23, 17, 54, 0, TimeSpan.FromHours(8));
        var s = State(Pro with { UsedPercent = 100 - percent, RemainingPercent = percent,
            ObservedAt = now, ResetsAt = now.AddDays(3).AddHours(18).AddMinutes(49) }) with { Now = now };
        var map = DashboardLayout.Build(s);
        var r = map.Hero;
        using var cover = ValleyScene.Render(now);
        using var still = DashboardRenderer.Render(s, map, ResolvedTheme.Dark, scale, cover, 45,
            usingDefault: true, scene: CoverScene.Valley);
        using var lit = (Bitmap)still.Clone();
        using (var g = Graphics.FromImage(lit))
        using (var d = new DashCanvas(g, DashboardColors.DarkTheme, scale))
        {
            var frame = GaugeFrame.At(percent, percent < 5 ? 2200 : 900);
            QuotaRing.Highlight(d, r.Y, CoverColors.For(ResolvedTheme.Dark, true, CoverScene.Valley), frame);
        }
        using var sample = lit.Clone(Rectangle.Round(new RectangleF(r.X * scale, r.Y * scale,
            r.Width * scale, r.Height * scale)), lit.PixelFormat);
        DashboardRenderTests.Save(sample, $"Ring-{percent}");
        var changed = 0;
        for (var x = (int)(r.Left * scale); x < r.Right * scale; x++)
        for (var y = (int)(r.Top * scale); y < r.Bottom * scale; y++)
        {
            if (still.GetPixel(x, y) == lit.GetPixel(x, y)) continue;
            var radius = Math.Sqrt(Math.Pow(x / scale - 89, 2) + Math.Pow(y / scale - r.Y - 65, 2));
            Assert.InRange(radius, 33, 65);
            changed++;
        }
        Assert.Equal(percent > 0, changed > 0);
    }
}
