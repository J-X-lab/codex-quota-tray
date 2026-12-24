using System.Drawing.Drawing2D;
using CodexQuota.SystemIntegration;
using static CodexQuota.UI.Dashboard.DashboardColors;

namespace CodexQuota.UI.Dashboard;

internal static class QuotaGauge
{
    internal static Rectangle Bounds(int y) => new(25, y + 1, 128, 128);

    internal static void Draw(DashCanvas d, int y, CoverColors cover, QuotaStyle style, float? percent)
    {
        switch (style)
        {
            case QuotaStyle.OriginalRing:
                QuotaRing.DrawOriginal(d, y, cover, (int?)percent);
                break;
            case QuotaStyle.WaterLevel:
                WaterLevel(d, y, cover, percent);
                break;
            default:
                QuotaRing.Draw(d, y, cover, percent);
                break;
        }
    }

    private static void WaterLevel(DashCanvas d, int y, CoverColors cover, float? percent)
    {
        d.Label("可用", 50, y + 86, 78, 22, 13, cover.Text, false, StringAlignment.Center);
        if (percent is not { } value)
        {
            d.Label("—", 40, y + 31, 98, 46, 36, cover.Primary, true, StringAlignment.Center, true);
            return;
        }

        var number = (int)MathF.Round(value);
        using var font = new FontFamily("Segoe UI");
        using var format = StringFormat.GenericTypographic;
        using var digits = new GraphicsPath();
        digits.AddString(number.ToString(), font, (int)FontStyle.Bold, number == 100 ? 54 : 65, PointF.Empty, format);

        // Use the ink bounds, not the font's line height, so the waterline tracks
        // the visible digits. The percent sign stays outside the fill.
        var bounds = digits.GetBounds();
        var left = 89 - (bounds.Width + 23) / 2;
        var top = y + 54.5f - bounds.Height / 2;
        var saved = d.G.Save();
        d.G.TranslateTransform(left - bounds.Left, top - bounds.Top);
        using var dry = new SolidBrush(number == 0 ? cover.Danger : cover.Primary);
        if (number < 100) d.G.FillPath(dry, digits);
        if (number > 0)
        {
            var level = bounds.Bottom - bounds.Height * value / 100;
            if (number < 100)
            {
                using var water = Wave(bounds, level, value);
                d.G.SetClip(water, CombineMode.Intersect);
            }
            var surface = cover.Gauge(number);
            var deep = cover.Daylight ? surface : Rgb(number switch
            {
                <= 5 => 0xFA797E,
                <= 20 => 0xFFB24A,
                _ => 0x14C697
            });
            using var ink = new LinearGradientBrush(new PointF(0, level - 3),
                new PointF(0, bounds.Bottom + 4), surface, deep);
            d.G.FillPath(ink, digits);
        }
        d.G.Restore(saved);
        d.Label("%", left + bounds.Width + 4, top + bounds.Height - 24, 27, 27, 23,
            number <= 20 ? cover.Gauge(number) : cover.Primary, true, latin: true);
    }

    private static GraphicsPath Wave(RectangleF bounds, float level, float value)
    {
        var amplitude = 1.8f * Math.Min(1, Math.Min(value, 100 - value) / 8);
        var points = new PointF[(int)Math.Ceiling(bounds.Width) + 5];
        for (int i = 0; i < points.Length - 2; i++)
        {
            var x = bounds.Left - 1 + i;
            var ripple = MathF.Sin(x * .115f + value * .088f) + .25f * MathF.Sin(x * .22f - value * .075f);
            points[i] = new(x, level + amplitude * ripple);
        }
        points[^2] = new(points[^3].X, bounds.Bottom + 1);
        points[^1] = new(points[0].X, bounds.Bottom + 1);
        var wave = new GraphicsPath();
        wave.AddPolygon(points);
        return wave;
    }
}
