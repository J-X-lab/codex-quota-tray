using System.Drawing;
using System.Drawing.Drawing2D;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;
using CodexQuota.UI.Dashboard;
using static CodexQuota.Tests.UI.DashboardLayoutTests;
using static CodexQuota.Tests.UI.DashboardRenderTests;

namespace CodexQuota.Tests.UI;

public sealed class DashboardCoverTests
{
    [Theory]
    [InlineData(false, 1f)]
    [InlineData(true, 1f)]
    [InlineData(false, 1.5f)]
    public void PrimaryUsageChangesOnlyTheRemainingRingOnTheCover(bool dual, float scale)
    {
        var now = new DateTimeOffset(2026, 12, 23, 17, 39, 0, TimeSpan.FromHours(8));
        var quota = (dual ? Plus : Pro) with
        {
            UsedPercent = 63, RemainingPercent = 37, ObservedAt = now,
            ResetsAt = dual ? now.AddMinutes(174) : now.AddDays(3).AddHours(19).AddMinutes(4)
        };
        var state = State(quota) with { Now = now };
        var layout = DashboardLayout.Build(state);
        var theme = dual ? ResolvedTheme.Dark : ResolvedTheme.Light;
        using var valley = ValleyScene.Render(now, dual);
        Bitmap Render(int used) => DashboardRenderer.Render(state with
        {
            Snapshot = quota with { UsedPercent = used, RemainingPercent = 100 - used }
        }, layout, theme, scale, valley, 60, usingDefault: true, scene: CoverScene.Valley);
        using var normal = Render(63);
        using var empty = Render(100);
        var ringChanged = false;
        var r = layout.Hero;
        for (var x = (int)(r.Left * scale); x < r.Right * scale; x++)
        for (var y = (int)(r.Top * scale); y < r.Bottom * scale; y++)
        {
            if (normal.GetPixel(x, y) == empty.GetPixel(x, y)) continue;
            Assert.InRange(x / scale, 34, 144);
            Assert.InRange(y / scale - r.Top, 10, 120);
            ringChanged = true;
        }
        Assert.True(ringChanged);
        using var card = normal.Clone(Rectangle.Round(new RectangleF(r.X * scale, r.Y * scale,
            r.Width * scale, r.Height * scale)), normal.PixelFormat);
        Save(card, $"Overview-{(dual ? "Plus" : "Pro")}-{(int)(scale * 100)}");
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 78)]
    [InlineData(false, 100)]
    public void DaylightCoverRemainsLightAcrossTabsAndMatchesPreview(bool dual, int darkness)
    {
        using var scene = BackgroundSettingsService.LoadDefaultCover(daylight: true);
        foreach (var page in Enum.GetValues<DashPage>())
        {
            var state = Example(page, dual ? Plus : Pro);
            var layout = DashboardLayout.Build(state);
            var r = layout.Hero;
            using var view = DashboardRenderer.Render(state, layout, ResolvedTheme.Light, 1, scene, darkness, usingDefault: true);
            if (darkness == 78) Save(view, $"Daylight-{page}");
            var sky = view.GetPixel(r.Left + 11, r.Top + 18);
            Assert.True(sky.GetBrightness() > .7f);
            Assert.True(view.GetPixel(r.Right - 10, r.Bottom - 20).GetBrightness() > .6f);
            if (page != DashPage.Overview) continue;
            using var preview = new Bitmap(view.Width, view.Height);
            using var g = Graphics.FromImage(preview);
            DashboardRenderer.DrawCoverPreview(g, r, ResolvedTheme.Light, scene, darkness, dual, usingDefault: true);
            Assert.Equal(sky, preview.GetPixel(r.Left + 11, r.Top + 18));
            Assert.Equal(view.GetPixel(89, r.Top + 16), preview.GetPixel(89, r.Top + 16));
            Assert.True(view.GetPixel(89, r.Top + 16).GetBrightness() < .45f);
        }
    }

    [Fact]
    public void MorningTextIsLegibleEvenAtFullImageStrengthAndAfterCropping()
    {
        using var image = BackgroundSettingsService.LoadDefaultCover(daylight: true);
        var colors = CoverColors.For(ResolvedTheme.Light, usingDefault: true);
        var brightestInk = new[] { colors.Primary, colors.Text, colors.Accent, colors.Warning }.Max(Luminance);
        var minLight = 1d;
        for (var y = 0; y < image.Height; y += 4)
            for (var x = 0; x < image.Width; x += 4)
                minLight = Math.Min(minLight, Luminance(image.GetPixel(x, y)));

        // The daylight veil can only lighten the artwork. Check the unmodified pixels as a lower bound.
        var contrast = (minLight + .05) / (brightestInk + .05);
        Assert.True(contrast >= 4.5, $"Morning cover worst sampled text contrast: {contrast:F2}:1");
        foreach (var percent in new[] { 5, 20, 100 })
            Assert.True((minLight + .05) / (Luminance(colors.Gauge(percent)) + .05) >= 3);

        static double Luminance(Color c)
        {
            static double Linear(double v) => v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
            return .2126 * Linear(c.R / 255d) + .7152 * Linear(c.G / 255d) + .0722 * Linear(c.B / 255d);
        }
    }

    [Fact]
    public void MorningHasCleanCornersAndKeepsTheSunClearOfAccountTotals()
    {
        var state = Example(DashPage.Account, Plus);
        var layout = DashboardLayout.Build(state);
        var r = layout.Hero;
        using var scene = BackgroundSettingsService.LoadDefaultCover(daylight: true);
        using var view = DashboardRenderer.Render(state, layout, ResolvedTheme.Light, 1, scene, 78, usingDefault: true);
        var sun = 0;
        for (var x = 240; x < r.Right - 4; x++)
            for (var y = r.Top + 31; y < r.Top + 73; y++)
            {
                var pixel = view.GetPixel(x, y);
                if (pixel.R < 235 || pixel.R - pixel.B < 70) continue;
                sun++;
                Assert.True(x > 325, $"Sun overlaps the active day total at x={x}");
            }
        Assert.True(sun > 100);
        for (int x = r.Left; x < r.Left + 16; x++)
            for (int y = r.Top; y < r.Top + 16; y++)
                Assert.True(view.GetPixel(x, y).G >= 209, $"Dark fringe at ({x}, {y})");
    }

    [Fact]
    public void BuiltInCoverMatchesTheOriginalLandscape()
    {
        using var expected = Landscape();
        using var actual = BackgroundSettingsService.LoadDefaultCover(daylight: false);
        Assert.Equal(expected.Size, actual.Size);
        for (var x = 2; x < expected.Width; x += 7)
            for (var y = 2; y < expected.Height; y += 7)
                Assert.Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
    }

    [Theory]
    [InlineData(false, 1f)]
    [InlineData(true, 1.5f)]
    [InlineData(false, 2f)]
    public void PreviewMapsTheSameImagePixelsAsTheActualPanel(bool dual, float dpi)
    {
        using var scene = Landscape();
        var s = Example(DashPage.Overview, dual ? Plus : Pro);
        var layout = DashboardLayout.Build(s);
        var position = new CoverPlacement(.42, .33, 170);
        var r = layout.Hero;
        using var image = DashboardRenderer.Render(s, layout, ResolvedTheme.Dark, dpi, scene, 50, position);
        using var normal = DashboardRenderer.Render(s, layout, ResolvedTheme.Dark, dpi, scene, 50);
        using var preview = new Bitmap(image.Width, image.Height);
        using (var g = Graphics.FromImage(preview))
        {
            var scaled = Rectangle.Round(new RectangleF(r.X * dpi, r.Y * dpi, r.Width * dpi, r.Height * dpi));
            DashboardRenderer.DrawCoverPreview(g, scaled, ResolvedTheme.Dark, scene, 50, dual, position);
        }
        var moved = 0;
        for (var logicalY = r.Top + 10; logicalY < r.Bottom - 10; logicalY += 5)
        {
            var x = (int)((r.Left + 12) * dpi);
            var y = (int)(logicalY * dpi);
            var seen = image.GetPixel(x, y);
            if (normal.GetPixel(x, y) != seen) moved++;
            if (dpi % 1 == 0) Assert.Equal(seen, preview.GetPixel(x, y));
            else Assert.InRange(Math.Abs(seen.R - preview.GetPixel(x, y).R), 0, 45);
        }
        Assert.True(moved > 5);
        Assert.Equal(normal.GetPixel(20, 30), image.GetPixel(20, 30));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void WallpaperStaysInTheCoverWithoutTintingChartsOrGutters(bool dark, bool dual)
    {
        using var scene = Landscape();
        var theme = dark ? ResolvedTheme.Dark : ResolvedTheme.Light;
        foreach (var page in Enum.GetValues<DashPage>())
        {
            var s = Example(page, dual ? Plus : Pro);
            var map = DashboardLayout.Build(s);
            using var plain = DashboardRenderer.Render(s, map, theme, 1f);
            using var image = DashboardRenderer.Render(s, map, theme, 1f, scene, BackgroundSettingsService.DefaultOverlayPercent);
            var changed = 0;
            var leaked = 0;
            var contrast = 0L;
            for (var x = 0; x < plain.Width; x += 2)
                for (var y = 0; y < plain.Height; y += 2)
                {
                    var a = plain.GetPixel(x, y);
                    var b = image.GetPixel(x, y);
                    if (a == b) continue;
                    if (!map.Hero.Contains(x, y)) leaked++;
                    changed++;
                    contrast += Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
                }
            Save(image, $"Cover-{page}-{theme}");
            Assert.Equal(0, leaked);
            Assert.True(changed > map.Hero.Width * map.Hero.Height / 8);
            Assert.True(contrast / changed > 40);
        }
    }

    [Theory]
    [InlineData(.85f)]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void EvenPureWhiteIsLegibleAndTheSliderChangesTheCover(float scale)
    {
        using var white = new Bitmap(32, 96);
        using (var g = Graphics.FromImage(white)) g.Clear(Color.White);
        var state = Example(DashPage.Overview, Plus);
        var map = DashboardLayout.Build(state);
        using var bright = DashboardRenderer.Render(state, map, ResolvedTheme.Light, scale, white, 0);
        using var dim = DashboardRenderer.Render(state, map, ResolvedTheme.Light, scale, white, 100);
        int Brightness(Bitmap image, int x, int y)
        {
            var pixel = image.GetPixel((int)(x * scale), (int)((map.Hero.Top + y) * scale));
            return Math.Max(pixel.R, Math.Max(pixel.G, pixel.B));
        }
        Assert.True(Brightness(bright, 320, 63) <= 98);
        Assert.True(Brightness(bright, 89, 89) <= 98);
        Assert.True(Brightness(bright, 200, 140) <= 98);
        Assert.True(Brightness(bright, 28, 94) - Brightness(dim, 28, 94) > 42);
        if (scale == 1) Save(bright, "Cover-white");
    }

    internal static Bitmap Landscape()
    {
        // Deterministic, synthetic fixture only. Never read the user's wallpaper.
        var bmp = new Bitmap(920, 520);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var sky = new LinearGradientBrush(new Rectangle(0, 0, 920, 345),
            Color.FromArgb(76, 91, 194), Color.FromArgb(255, 177, 115), 90f);
        g.FillRectangle(sky, 0, 0, 920, 520);
        using var sun = new SolidBrush(Color.FromArgb(255, 235, 187));
        g.FillEllipse(sun, 290, 145, 110, 110);
        Mountains(Color.FromArgb(154, 95, 144), [265, 198, 250, 210, 285, 181, 264, 230, 300]);
        Mountains(Color.FromArgb(73, 72, 129), [240, 230, 311, 286, 331, 278, 226, 292, 206]);
        Mountains(Color.FromArgb(23, 53, 93), [290, 333, 390, 363, 372, 302, 328, 255, 240]);
        return bmp;

        void Mountains(Color color, int[] heights)
        {
            using var brush = new SolidBrush(color);
            var points = heights.Select((y, i) => new Point(i * 115, y));
            g.FillPolygon(brush, points.Append(new(920, 520)).Append(new(0, 520)).ToArray());
        }
    }
}
