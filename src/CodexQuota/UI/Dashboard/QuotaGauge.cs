using System.Drawing.Drawing2D;
using CodexQuota.SystemIntegration;
using static CodexQuota.UI.Dashboard.DashboardColors;

namespace CodexQuota.UI.Dashboard;

internal static class QuotaGauge
{
    internal static Rectangle Bounds(int y) => new(25, y + 1, 128, 128);

    internal static void Draw(DashCanvas d, int y, CoverColors cover, QuotaStyle style, float? percent, float wavePhase = 0)
    {
        switch (style)
        {
            case QuotaStyle.OriginalRing:
                QuotaRing.DrawOriginal(d, y, cover, (int?)percent);
                break;
            case QuotaStyle.WaterLevel:
                using (var water = percent is { } value ? new WaterDigits(value, cover) : null)
                    DrawWater(d, y, cover, water, wavePhase);
                break;
            default:
                QuotaRing.Draw(d, y, cover, percent);
                break;
        }
    }

    internal static void DrawWater(DashCanvas d, int y, CoverColors cover, WaterDigits? water, float wavePhase)
    {
        d.Label("可用", 50, y + 86, 78, 22, 13, cover.Text, false, StringAlignment.Center);
        if (water == null)
        {
            d.Label("—", 40, y + 31, 98, 46, 36, cover.Primary, true, StringAlignment.Center, true);
            return;
        }

        water.Draw(d, y, wavePhase);
    }
}

// One tiled, anti-aliased wave is reused while the percentage stays the same.
// Only the brush moves. The glyph outlines and their baseline stay fixed.
internal sealed class WaterDigits : IDisposable
{
    private const int Wavelength = 48, Padding = 6, Samples = 2;
    private readonly GraphicsPath _digits = new();
    private readonly RectangleF _bounds;
    private readonly float _left, _top, _level;
    private readonly Brush _fill;
    private readonly Color _sign;

    internal WaterDigits(float value, CoverColors cover, bool coastal = false)
    {
        var number = (int)MathF.Round(value);
        using var font = new FontFamily("Segoe UI");
        using var format = StringFormat.GenericTypographic;
        var size = coastal ? number == 100 ? 44 : 54 : number == 100 ? 54 : 65;
        _digits.AddString(number.ToString(), font, (int)FontStyle.Bold, size, PointF.Empty, format);
        _bounds = _digits.GetBounds();
        _left = (coastal ? 76 : 89) - (_bounds.Width + 23) / 2;
        _top = (coastal ? 49 : 54.5f) - _bounds.Height / 2;
        _level = _bounds.Height * (1 - value / 100);
        _sign = number <= 20 ? cover.Gauge(number) : coastal ? Rgb(0x90E3D9) : cover.Primary;
        _fill = number == 0 ? new SolidBrush(cover.Danger) : CreateFill(value, number, cover, coastal);
    }

    internal Rectangle SurfaceBounds(int y) => Rectangle.Ceiling(
        new RectangleF(_left - 2, y + _top + _level - 5, _bounds.Width + 4, 10));

    internal void Draw(DashCanvas d, int y, float phase)
    {
        if (_fill is TextureBrush water)
        {
            water.ResetTransform();
            water.TranslateTransform(_bounds.Left - phase * Wavelength, _bounds.Top - Padding);
            water.ScaleTransform(1f / Samples, 1f / Samples);
        }
        var saved = d.G.Save();
        d.G.TranslateTransform(_left - _bounds.Left, y + _top - _bounds.Top);
        d.G.FillPath(_fill, _digits);
        d.G.Restore(saved);
        d.Label("%", _left + _bounds.Width + 4, y + _top + _bounds.Height - 24, 27, 27, 23,
            _sign, true, latin: true);
    }

    private TextureBrush CreateFill(float value, int number, CoverColors cover, bool coastal)
    {
        var height = (int)Math.Ceiling(_bounds.Height) + Padding * 2;
        using var tile = new Bitmap(Wavelength * Samples, height * Samples);
        using var g = Graphics.FromImage(tile);
        g.Clear(cover.Primary);
        g.ScaleTransform(Samples, Samples);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var surface = coastal && number > 20 ? Rgb(0xB1F0E7) : cover.Gauge(number);
        var deep = cover.Daylight ? surface : Rgb(number switch
        {
            <= 5 => 0xFA797E,
            <= 20 => 0xFFB24A,
            _ => coastal ? 0x7AD8CF : 0x14C697
        });
        var line = Padding + _level;
        using var ink = new LinearGradientBrush(new PointF(0, line - 4), new PointF(0, height), surface, deep);
        var amplitude = 2.5f * Math.Min(1, Math.Min(value, 100 - value) / 8);
        var points = new PointF[Wavelength + 5];
        for (int i = 0; i < points.Length - 2; i++)
        {
            var x = i - 1;
            var angle = MathF.Tau * x / Wavelength;
            var ripple = MathF.Sin(angle) + .18f * MathF.Sin(2 * angle + .6f);
            points[i] = new(x, number == 100 ? 0 : line + amplitude * ripple);
        }
        points[^2] = new(Wavelength + 1, height);
        points[^1] = new(-1, height);
        g.FillPolygon(ink, points);
        return new TextureBrush(tile, WrapMode.Tile);
    }

    public void Dispose()
    {
        _fill.Dispose();
        _digits.Dispose();
    }
}
