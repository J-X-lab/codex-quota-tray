using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace CodexQuota.UI.Dashboard;

// All layout is in device-independent pixels. Rasterize text at the final device resolution.
internal sealed class DashCanvas : IDisposable
{
    private readonly Dictionary<(float Size, bool Bold, bool Latin), Font> _fonts = [];
    private readonly GraphicsState _state;
    internal Graphics G { get; }
    internal DashboardColors C { get; }
    internal float Scale { get; }
    internal DashCanvas(Graphics graphics, DashboardColors colors, float scale)
    {
        G = graphics;
        _state = G.Save();
        C = colors;
        Scale = scale;
        G.ScaleTransform(scale, scale);
        G.SmoothingMode = SmoothingMode.AntiAlias;
        G.TextRenderingHint = TextRenderingHint.AntiAlias;
        G.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }

    public void Dispose()
    {
        G.Restore(_state);
        foreach (var font in _fonts.Values) font.Dispose();
    }

    private Font LabelFont(float size, bool bold, bool latin)
    {
        var key = (size, bold, latin);
        if (!_fonts.TryGetValue(key, out var font))
        {
            font = new Font(latin ? "Segoe UI" : "Microsoft YaHei UI", size,
                bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            _fonts.Add(key, font);
        }
        return font;
    }

    internal float LabelWidth(string value, float size, bool bold)
    {
        using var format = StringFormat.GenericTypographic;
        format.FormatFlags = StringFormatFlags.NoWrap;
        return G.MeasureString(value, LabelFont(size, bold, false), PointF.Empty, format).Width;
    }

    internal void Label(string value, float x, float y, float w, float h, float size,
        Color color, bool bold = false, StringAlignment align = StringAlignment.Near, bool latin = false)
    {
        if (value.Length == 0 || w <= 0 || h <= 0) return;
        var font = LabelFont(size, bold, latin);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = align,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap
        };
        using var ink = new SolidBrush(color);
        G.DrawString(value, font, ink, new RectangleF(x, y, w, h), format);
    }

    internal void Line(Color color, float x, float y, float x2, float y2, float width = 1)
    {
        using var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        G.DrawLine(pen, x, y, x2, y2);
    }

    internal void Round(RectangleF r, float radius, Color color, Color? border = null)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var path = DetailsCardChrome.CreateRoundedPath(r, radius);
        using var brush = new SolidBrush(color);
        G.FillPath(brush, path);
        if (border is { } outline)
        {
            using var pen = new Pen(outline, 1 / Scale);
            G.DrawPath(pen, path);
        }
    }

    internal void Panel(Rectangle rect) => Round(rect, 14, C.Panel, C.Line);

    internal void Dot(float x, float y, float radius, Color color)
    {
        using var brush = new SolidBrush(color);
        G.FillEllipse(brush, x - radius, y - radius, 2 * radius, 2 * radius);
    }

    internal void Track(RectangleF r, double ratio, Color track, Color active)
    {
        Round(r, r.Height / 2, track);
        if (ratio > 0)
            Round(new(r.X, r.Y, Math.Max(1, r.Width * (float)Math.Min(1, ratio)), r.Height), r.Height / 2, active);
    }
}
