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
        var pixels = new int[Width * 372];
        for (var i = 0; i < pixels.Length; i++)
        {
            var x = (i % Width + .5) * .5;
            var y = (i / Width + .5) * .5;
            double Soft(double left, double top, double right, double bottom, double fx, double fy)
            {
                double u = Max(0, Max(left - x, x - right)) / fx;
                double v = Max(0, Max(top - y, y - bottom)) / fy;
                return Exp(-1.45 * (u * u + v * v));
            }
            var radius = Sqrt((x - 73) * (x - 73) + (y - 65) * (y - 65));
            var light = (1 - .56 * Exp(-Pow(radius / 50, 6)))
                * (1 - .42 * Soft(147, 19, 188, 28, 28, 17))
                * (1 - .51 * Soft(295, 21, 346, 28, 41, 15))
                * (1 - .39 * Soft(148, 44, 275, 59, 26, 17))
                * (1 - .44 * Soft(145, 74, 256, 86, 33, 16))
                * (1 - .58 * Soft(149, 100, 302, 110, 21, 19))
                * (1 - .36 * Soft(164, 45, 252, 94, 66, 45));
            var shade = (1 - light) * (1 - .52 * Soft(130, 32, 135, 50, 12, 23));
            shade = Max(shade, .38 * Smooth(117, 140, y));
            pixels[i] = ((int)(255 * shade) << 24) | 0x051229;
        }
        return FromPixels(pixels, 372);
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
