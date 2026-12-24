using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using static System.Math;

namespace CodexQuota.UI.Dashboard;

internal static partial class ValleyScene
{
    // Shared by both UI themes. The contrast behind the text stays anchored when the scenery is dragged.
    private static readonly Lazy<Bitmap> Readout = new(BuildReadout);

    private static Bitmap BuildReadout()
    {
        // Leave the high sky and the sunset pass clear. A single soft gradient
        // spans the gauge and all three lines of text, regardless of the style.
        const int fullHeight = 372;
        Span<double> horizontal = stackalloc double[Width];
        for (var column = 0; column < Width; column++)
        {
            var x = (column + .5) * .5;
            horizontal[column] = (15 + 90 * Smooth(-57, 156, x)) * (1 - Smooth(235, 325, x));
        }
        var pixels = new int[Width * fullHeight];
        for (var row = 0; row < fullHeight; row++)
        {
            var y = (row + .5) * .5;
            var vertical = .96 * Smooth(13, 44, y) * (1 - .87 * Smooth(95, 149, y));
            // The secondary window sits below the 130 px landscape.
            var lower = 255 * .38 * Smooth(130, 140, y);
            for (var column = 0; column < Width; column++)
            {
                var alpha = (int)Round(Max(horizontal[column] * vertical, lower));
                pixels[row * Width + column] = (alpha << 24) | 0x051229;
            }
        }
        return FromPixels(pixels, fullHeight);
    }

    internal static void Shade(Graphics g, Rectangle r, GraphicsPath path, float strength)
    {
        using var attributes = new ImageAttributes();
        attributes.SetColorMatrix(new ColorMatrix { Matrix33 = Min(1, .62f + .49f * strength) });
        using var brush = new TextureBrush(Readout.Value, new Rectangle(Point.Empty, Readout.Value.Size), attributes);
        brush.TranslateTransform(r.X, r.Y);
        brush.ScaleTransform(.5f, .5f);
        g.FillPath(brush, path);
        if (strength <= .78f) return;
        using var extra = new SolidBrush(Color.FromArgb((int)((strength - .78f) * 420), 5, 18, 41));
        g.FillPath(extra, path);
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
