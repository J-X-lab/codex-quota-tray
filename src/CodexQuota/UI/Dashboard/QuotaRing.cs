using System.Drawing.Drawing2D;

namespace CodexQuota.UI.Dashboard;

internal static class QuotaRing
{
    private const float Radius = 49, Width = 4.8f, CenterX = 89, CenterY = 65;
    private const float DegreesPerPixel = 180 / (MathF.PI * Radius);

    internal static void DrawOriginal(DashCanvas d, int y, CoverColors cover, int? percent)
    {
        var circle = new Arc(y, percent ?? 0).Circle;
        using var track = new Pen(DashboardColors.Rgb(cover.Daylight ? 0xBCD9DF : 0x31535A), 8);
        d.G.DrawEllipse(track, circle);
        if (percent is > 0)
        {
            using var arc = new Pen(cover.Gauge(percent.Value), 8) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (percent == 100) d.G.DrawEllipse(arc, circle);
            else d.G.DrawArc(arc, circle, -90, 3.6f * percent.Value);
        }
        d.Label(percent == null ? "—" : $"{percent}%", 44, y + 36, 90, 40, percent == 100 ? 27 : 31,
            cover.Primary, true, StringAlignment.Center, true);
        d.Label("可用", 50, y + 74, 78, 19, 12, cover.Text, false, StringAlignment.Center);
    }

    // The round cap and pearl must fit inside the indicated fraction, even at 1% and 99%.
    private readonly record struct Arc(int Y, float Percent)
    {
        internal RectangleF Circle => new(CenterX - Radius, Y + CenterY - Radius, Radius * 2, Radius * 2);
        internal float Pearl => Percent >= 100 ? 0 : Math.Min(3.55f, Percent * 1.8f / DegreesPerPixel);
        internal float Start => -90 + Math.Min(Width / 2 * DegreesPerPixel, Percent * 1.8f);
        internal float End => -90 + Percent * 3.6f - Pearl * DegreesPerPixel;
        internal PointF At(float degrees)
        {
            var (sin, cos) = MathF.SinCos(degrees * (MathF.PI / 180));
            return new(CenterX + Radius * cos, Y + CenterY + Radius * sin);
        }
    }

    internal static void Draw(DashCanvas d, int y, CoverColors cover, float? percent)
    {
        int? number = percent is { } p ? (int)MathF.Round(p) : null;
        var arc = new Arc(y, number is 0 or 100 ? number.Value : percent ?? 0);
        using var track = new Pen(cover.RingTrack, 1.9f);
        d.G.DrawEllipse(track, arc.Circle);
        if (number is > 0)
        {
            var color = cover.Gauge(number.Value);
            var start = !cover.Daylight && number > 20 ? DashboardColors.Rgb(0x41C1B7) : color;
            using var ink = new LinearGradientBrush(RectangleF.Inflate(arc.Circle, 4, 4), start, color, 90);
            using var pen = new Pen(ink, Width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (number == 100) d.G.DrawEllipse(pen, arc.Circle);
            else
            {
                if (arc.End > arc.Start) d.G.DrawArc(pen, arc.Circle, arc.Start, arc.End - arc.Start);
                DrawPearl(d, arc, color, 0);
            }
        }

        var digits = number?.ToString() ?? "—";
        var size = number == 100 ? 31 : 36;
        d.Label(digits, number == null ? 44 : 38, y + 33, 90, 42, size, cover.Primary,
            true, StringAlignment.Center, true);
        if (number != null)
            d.Label("%", 85 + digits.Length * size * .29f, y + 49, 23, 23, 16, cover.Text, true, latin: true);
        d.Label("可用", 50, y + 74, 78, 19, 12, cover.Text, false, StringAlignment.Center);
    }

    // Remaining quota shrinks counterclockwise. The highlight leaves the fixed
    // endpoint in that same direction, with the dim tail behind it.
    internal static void Highlight(DashCanvas d, int y, CoverColors cover, GaugeFrame frame)
    {
        var number = (int)MathF.Round(frame.Percent);
        if (number <= 0) return;
        var arc = new Arc(y, number == 100 ? 100 : frame.Percent);
        var color = cover.Gauge(number);
        if (frame.Light is > 0 and < 1)
        {
            var span = arc.End - arc.Start;
            var head = arc.End - span * frame.Light;
            var tail = Math.Min(arc.End, head + Math.Min(60, span * .56f));
            if (tail - head > .2f)
            {
                var fade = Math.Min(1f, Math.Min(frame.Light / .12f, (1 - frame.Light) / .28f));
                var light = cover.Daylight ? color : Color.White;
                var clear = Color.FromArgb(0, light);
                using var shine = new LinearGradientBrush(arc.At(tail), arc.At(head), clear, clear)
                {
                    InterpolationColors = new ColorBlend
                    {
                        Colors = [clear, Color.FromArgb((int)(36 * fade), light),
                            Color.FromArgb((int)(190 * fade), Color.White), clear],
                        Positions = [0, .42f, .86f, 1]
                    }
                };
                Glow(d, arc.At(tail + (head - tail) * .87f), 9, color, (int)(90 * fade));
                using var pen = new Pen(shine, Width - .35f);
                d.G.DrawArc(pen, arc.Circle, head, tail - head);
            }
        }
        if (frame.Pulse > 0 && arc.Pearl > 0) DrawPearl(d, arc, color, frame.Pulse);
    }

    private static void DrawPearl(DashCanvas d, Arc arc, Color color, float pulse)
    {
        var tip = arc.At(arc.End);
        // The steady halo is already on the cached layer. Fade only the extra light.
        var alpha = pulse == 0 ? 58 : (int)(128 * pulse);
        Glow(d, tip, (8 + 6 * pulse) * Math.Min(1, arc.Pearl / 3), color, alpha);
        d.Dot(tip.X, tip.Y, arc.Pearl, color);
        d.Dot(tip.X, tip.Y, arc.Pearl * (.57f + .1f * pulse), Color.White);
    }

    private static void Glow(DashCanvas d, PointF at, float radius, Color color, int alpha)
    {
        using var shape = new GraphicsPath();
        shape.AddEllipse(at.X - radius, at.Y - radius, radius * 2, radius * 2);
        using var glow = new PathGradientBrush(shape)
        {
            CenterColor = Color.FromArgb(alpha, color), SurroundColors = [Color.FromArgb(0, color)]
        };
        d.G.FillPath(glow, shape);
    }
}
