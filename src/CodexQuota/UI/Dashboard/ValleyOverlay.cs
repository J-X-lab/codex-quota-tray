using System.Buffers;
using System.Drawing.Drawing2D;
using static System.Math;

namespace CodexQuota.UI.Dashboard;

internal static partial class ValleyScene
{
    // The readout lives on the cached UI layer. Its position is independent of animated or cropped scenery.
    internal static void Shade(Graphics g, Rectangle r, float strength, ReadOnlySpan<RectangleF> lines)
    {
        // No measured lines means the user switched off the text and gauge shadows.
        // The secondary strip and the overall cover darkness remain independent.
        var needsMask = !lines.IsEmpty || r.Height > 130;
        if (!needsMask && strength <= .78f) return;
        using var path = DetailsCardChrome.CreateRoundedPath(r, 16);
        if (needsMask) DrawMask(g, r, path, lines, Min(1, .62 + .49 * strength));
        if (strength <= .78f) return;
        using var extra = new SolidBrush(Color.FromArgb((int)((strength - .78f) * 420), 5, 18, 41));
        g.FillPath(extra, path);
    }

    private static void DrawMask(Graphics g, Rectangle r, GraphicsPath path, ReadOnlySpan<RectangleF> lines, double factor)
    {
        const double limit = 120;
        var pixels = ArrayPool<int>.Shared.Rent(r.Width * r.Height);
        var saved = g.Save();
        try
        {
            Span<double> row = stackalloc double[r.Width];
            var gauge = QuotaGauge.Bounds(r.Top);
            for (var y = 0; y < r.Height; y++)
            {
                row.Clear();
                var cy = r.Top + y + .5;
                // Keep the glow centered on the number as the ring or water level changes.
                if (!lines.IsEmpty)
                    Spread(row, gauge.Left + gauge.Width / 2d - r.Left, cy - (gauge.Top + gauge.Height / 2d),
                        76, 62, 102 / limit);
                foreach (var line in lines)
                {
                    if (line.IsEmpty) continue;
                    // Extend past the first and last glyphs, with more room for the large countdown.
                    Spread(row, line.X + line.Width / 2 - r.Left, cy - (line.Y + line.Height / 2),
                        line.Width * .615 + 33, line.Height * .87 + 16, (line.Height > 20 ? 115 : 101) / limit);
                }
                // Keep the secondary allowance below the landscape at its existing contrast.
                var lower = 255 * .38 * Smooth(130, 140, y + .5);
                for (var x = 0; x < r.Width; x++)
                {
                    var alpha = (int)Round(Max(limit * row[x], lower) * factor);
                    pixels[y * r.Width + x] = (alpha << 24) | 0x051229;
                }
            }
            using var mask = FromPixels(pixels, r.Width, r.Height);
            g.SetClip(path, CombineMode.Intersect);
            // The falloff is already smooth at logical resolution. Keep resampling local to this mask.
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(mask, r);
        }
        finally
        {
            ArrayPool<int>.Shared.Return(pixels);
            g.Restore(saved);
        }
    }

    private static void Spread(Span<double> row, double cx, double dy, double rx, double ry, double opacity)
    {
        if (Abs(dy) >= ry) return;
        var vertical = dy * dy / (ry * ry);
        var end = Min(row.Length, (int)Ceiling(cx + rx));
        for (var x = Max(0, (int)(cx - rx)); x < end; x++)
        {
            var dx = (x + .5 - cx) / rx;
            var amount = opacity * Smooth(1, 0, dx * dx + vertical);
            // Draw into the remaining transparency so adjacent rows share one opacity ceiling.
            row[x] += (1 - row[x]) * amount;
        }
    }

    internal const int FlightMs = 18000;

    internal static void DrawBirds(Graphics g, Rectangle bounds, double t)
    {
        if (t < 0 || t >= 1) return;
        var opacity = Smooth(0, .055, t) * Smooth(1, .94, t);
        using var pen = new Pen(Color.FromArgb((int)(215 * opacity), 18, 29, 58), 1)
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (var i = 0; i < 5; i++)
        {
            var (dx, dy, size) = i switch
            {
                0 => (0, 0, 13), 1 => (-39, -17, 10), 2 => (-75, -29, 7),
                3 => (-27, 16, 10), _ => (-62, 27, 8)
            };
            var x = 31 + t * 323 + dx * .25;
            var y = 9.5 + dy * .15 + 1.4 * Sin(Tau * t * 2.1);
            var ring = Smooth(15, 54, x) * Smooth(127, 88, x);
            y = (1 - ring) * y + ring * (6.4 + dy * .11);
            y += 9 * Smooth(194, 227, x) * Smooth(282, 256, x);
            var lift = size * (.06 + .095 * Sin(Tau * t * (22 + i % 3) + .5 * i));
            x += bounds.Left;
            y += bounds.Top;
            pen.Width = .30f + size * .029f;
            for (int d = -1; d <= 1; d += 2)
                g.DrawBezier(pen, (float)x, (float)y, (float)(x + d * size * .0625), (float)(y - lift * .72),
                    (float)(x + d * size * .13), (float)(y - lift - .5), (float)(x + d * size * .25), (float)(y - lift + .075));
        }
    }
}
