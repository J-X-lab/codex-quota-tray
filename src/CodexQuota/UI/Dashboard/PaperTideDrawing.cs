using System.Buffers;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using static System.Math;

namespace CodexQuota.UI.Dashboard;

internal sealed partial class PaperTideScene
{
    // Coordinates are in quarter-card pixels. Both the ink and the paper edges are drawn at 2x DPI.
    private static Color Rgb(int rgb, int alpha = 255) =>
        Color.FromArgb(alpha, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

    private static Color Mix(Color a, Color b, double t) =>
        Color.FromArgb((int)Round(a.R + t * (b.R - a.R)), (int)Round(a.G + t * (b.G - a.G)),
            (int)Round(a.B + t * (b.B - a.B)));

    private Color Dye(int day, int sunset, int dark, int? sunrise = null) =>
        Mix(Mix(Rgb(day), Rgb(_hour < 12 && sunrise.HasValue ? sunrise.Value : sunset), _warmth), Rgb(dark), _night);

    private static LinearGradientBrush Wash(float top, float bottom, params Color[] colors)
    {
        var brush = new LinearGradientBrush(new PointF(0, top), new PointF(0, bottom), colors[0], colors[^1]);
        if (colors.Length > 2)
            brush.InterpolationColors = new ColorBlend
            {
                Colors = colors,
                Positions = Enumerable.Range(0, colors.Length).Select(i => i / (float)(colors.Length - 1)).ToArray()
            };
        return brush;
    }

    // A single reusable Bézier pen for the outlines, inlays and cut edges of a sheet.
    private sealed class Ink(Graphics g) : IDisposable
    {
        internal Graphics G => g;
        private readonly GraphicsPath _path = new(FillMode.Winding);
        private readonly SolidBrush _brush = new(Color.Black);
        private PointF _at;

        internal Ink M(float x, float y)
        {
            _path.Reset();
            _path.FillMode = FillMode.Winding;
            return Move(x, y);
        }

        internal Ink Move(float x, float y)
        {
            _path.StartFigure();
            _at = new(x, y);
            return this;
        }

        internal Ink L(float x, float y)
        {
            _path.AddLine(_at, new PointF(x, y));
            _at = new(x, y);
            return this;
        }

        internal Ink Q(float x, float y, float u, float v) =>
            C((_at.X + 2 * x) / 3, (_at.Y + 2 * y) / 3, (u + 2 * x) / 3, (v + 2 * y) / 3, u, v);

        internal Ink C(float x, float y, float u, float v, float a, float b)
        {
            _path.AddBezier(_at.X, _at.Y, x, y, u, v, a, b);
            _at = new(a, b);
            return this;
        }

        internal void Clip() => g.SetClip(_path, CombineMode.Intersect);

        internal void Fill(Color color)
        {
            _brush.Color = color;
            g.FillPath(_brush, _path);
        }

        internal void Fill(Brush brush) => g.FillPath(brush, _path);

        internal void Stroke(Color color, float width = 2)
        {
            using var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawPath(pen, _path);
        }

        internal void Cut(Color face, Color rim, float thickness = 2.5f)
        {
            using var brush = new SolidBrush(face);
            Cut(brush, rim, thickness);
        }

        internal void Cut(Brush face, Color rim, float thickness = 2.5f)
        {
            g.TranslateTransform(0, -thickness);
            Fill(rim);
            g.TranslateTransform(0, thickness);
            Fill(face);
        }

        internal void Box(float x, float y, float width, float height, Color color)
        {
            _brush.Color = color;
            g.FillRectangle(_brush, x, y, width, height);
        }

        internal void Dot(double x, double y, double r, Color color, double? ry = null)
        {
            if (r <= 0 || ry <= 0) return;
            _brush.Color = color;
            g.FillEllipse(_brush, (float)(x - r), (float)(y - (ry ?? r)), (float)(2 * r), (float)(2 * (ry ?? r)));
        }

        internal void Star(double x, double y, double r, Color color)
        {
            if (r <= 0) return;
            var saved = g.Save();
            g.TranslateTransform((float)x, (float)y);
            g.ScaleTransform((float)r / 10, (float)r / 10);
            M(0, -10).Q(0.8f, -1.3f, 7.5f, 0).Q(1, 1, 0, 10).Q(-1, 1, -7.5f, 0).Q(-1, -1, 0, -10).Fill(color);
            g.Restore(saved);
        }

        internal void Glow(float x, float y, float radius, Color core, Color middle)
        {
            using var disk = new GraphicsPath();
            disk.AddEllipse(x - radius, y - radius, 2 * radius, 2 * radius);
            using var light = new PathGradientBrush(disk)
            {
                CenterPoint = new(x, y),
                InterpolationColors = new ColorBlend
                {
                    Colors = [Color.FromArgb(0, middle), middle, core],
                    Positions = [0, .59f, 1]
                }
            };
            g.FillPath(light, disk);
        }

        public void Dispose()
        {
            _path.Dispose();
            _brush.Dispose();
        }
    }

    private readonly record struct Sheet(Bitmap Image, int X, int Y)
    {
        internal void Place(Graphics g, double dx = 0, double dy = 0)
        {
            var state = g.Save();
            g.ResetTransform();
            g.DrawImageUnscaled(Image, (int)Round((X + dx) / 2), (int)Round((Y + dy) / 2));
            g.Restore(state);
        }

        internal void Transform(Graphics g, int dy = 0) =>
            g.DrawImage(Image, X, Y + dy, Image.Width * 2, Image.Height * 2);
    }

    private Sheet Make(int x, int y, int width, int height, Action<Ink> draw,
        int shadow = 0, int offsetX = -2, int offsetY = -3)
    {
        var bitmap = new Bitmap(width / 2, height / 2, PixelFormat.Format32bppPArgb);
        _sheets.Add(bitmap);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.ScaleTransform(.5f, .5f);
            g.TranslateTransform(-x, -y);
            using var p = new Ink(g);
            draw(p);
        }
        FinishPaper(bitmap, shadow, offsetX, offsetY);
        return new(bitmap, x, y);
    }

    // Bake pulp and soft contact shadows once, never blur or generate noise on animation ticks.
    private static void FinishPaper(Bitmap bitmap, int radius, int dx, int dy)
    {
        int w = bitmap.Width, h = bitmap.Height, n = w * h;
        var pixels = ArrayPool<int>.Shared.Rent(n);
        var mask = ArrayPool<byte>.Shared.Rent(n);
        var tmp = ArrayPool<byte>.Shared.Rent(n);
        var data = bitmap.LockBits(new(0, 0, w, h), ImageLockMode.ReadWrite, bitmap.PixelFormat);
        try
        {
            Marshal.Copy(data.Scan0, pixels, 0, n);
            uint seed = (uint)n + 173;
            for (int i = 0; i < n; i++)
            {
                int v = pixels[i], alpha = (int)((uint)v >> 24);
                mask[i] = (byte)alpha;
                if (alpha != 255) continue;
                seed = unchecked(1664525 * seed + 1013904223);
                int grain = (int)(seed >> 28) - 8;
                int r = Clamp(((v >> 16) & 255) + grain, 0, 255);
                int green = Clamp(((v >> 8) & 255) + grain, 0, 255);
                int b = Clamp((v & 255) + grain, 0, 255);
                pixels[i] = unchecked((int)0xff000000) | (r << 16) | (green << 8) | b;
            }
            if (radius > 0)
            {
                for (var pass = 0; pass < 2; pass++)
                {
                    Blur(mask, tmp, w, h, 1, w, radius);
                    Blur(tmp, mask, h, w, w, 1, radius);
                }
                for (int y = Max(0, dy); y < h + Min(0, dy); y++)
                for (int x = Max(0, dx); x < w + Min(0, dx); x++)
                {
                    var i = y * w + x;
                    var uncovered = 255 - (int)((uint)pixels[i] >> 24);
                    var shade = mask[i - dy * w - dx] * uncovered / 410;
                    if (shade == 0) continue;
                    // Premultiplied indigo behind the cutout.
                    pixels[i] += (shade << 24) | (shade * 10 / 255 << 16) | (shade * 23 / 255 << 8) | shade * 55 / 255;
                }
            }
            Marshal.Copy(pixels, 0, data.Scan0, n);
        }
        finally
        {
            bitmap.UnlockBits(data);
            ArrayPool<int>.Shared.Return(pixels);
            ArrayPool<byte>.Shared.Return(mask);
            ArrayPool<byte>.Shared.Return(tmp);
        }
    }

    private static void Blur(byte[] source, byte[] destination, int length, int lines, int step, int stride, int r)
    {
        for (int line = 0; line < lines; line++)
        {
            int start = line * stride, sum = 0;
            for (int j = 0; j < r; j++) sum += source[start + j * step];
            for (int j = 0; j < length; j++)
            {
                if (j + r < length) sum += source[start + (j + r) * step];
                if (j > r) sum -= source[start + (j - r - 1) * step];
                destination[start + j * step] = (byte)(sum / (r * 2 + 1));
            }
        }
    }
}
