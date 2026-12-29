using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using static CodexQuota.UI.Dashboard.DashboardColors;
using static System.MathF;

namespace CodexQuota.UI.Dashboard;

// Owned by the panel. Static scenery is independent of the provider, chart range and current tab.
internal abstract class PanelLandscape(DashboardColors colors, Size size, float scale) : IDisposable
{
    internal const int FrameMs = 42;
    private readonly List<Bitmap> _layers = [];
    private Point _origin;
    protected readonly int W = size.Width, H = size.Height;
    protected readonly bool Night = colors.Dark;
    protected readonly Color Paper = colors.Canvas;
    protected abstract void Build();
    protected abstract void Paint(DashCanvas d, DashboardState s, float seconds);

    internal static PanelLandscape Create(DashboardColors colors, Size size, float scale)
    {
        PanelLandscape scene = colors.Design == SystemIntegration.PanelTheme.Ridge
            ? new RidgeLandscape(colors, size, scale) : new TideLandscape(colors, size, scale);
        try
        {
            scene.Build();
            return scene;
        }
        catch
        {
            scene.Dispose();
            throw;
        }
    }

    internal void Draw(DashCanvas d, Rectangle hero, DashboardState state, float seconds)
    {
        var saved = d.G.Save();
        _origin = new((int)Floor(hero.Left * scale), (int)Floor(hero.Top * scale));
        d.G.SetClip(hero, CombineMode.Intersect);
        d.G.TranslateTransform(hero.Left, hero.Top);
        Paint(d, state, seconds);
        d.G.Restore(saved);
    }

    // Static art is rasterised only on creation. Use at least 1.5 samples for fine branches.
    protected Bitmap Layer(Action<Graphics> render, int width = 0, int height = 0, int cropTop = 0)
    {
        var sampling = width == 0 ? Math.Clamp(scale, 1.5f, 3f) : scale;
        if (height == 0) height = H - cropTop;
        var image = new Bitmap((int)Ceiling((width == 0 ? W : width) * sampling),
            (int)Ceiling(height * sampling), PixelFormat.Format32bppPArgb);
        _layers.Add(image);
        using (var g = Graphics.FromImage(image))
        {
            g.ScaleTransform(sampling, sampling);
            if (cropTop > 0) g.TranslateTransform(0, -cropTop);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            render(g);
        }
        if (width != 0 || sampling == scale) return image;

        // Full-width layers never move. Keep a device-size copy instead of filtering all
        // four layers again on every animation frame at fractional monitor scales.
        var native = new Bitmap((int)Ceiling(W * scale), (int)Ceiling(height * scale), PixelFormat.Format32bppPArgb);
        _layers.Add(native);
        using (var g = Graphics.FromImage(native))
        {
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(image, new Rectangle(0, 0, native.Width, native.Height));
        }
        _layers.Remove(image);
        image.Dispose();
        return native;
    }

    protected void Blit(Graphics g, Bitmap layer, float x = 0, float y = 0)
    {
        var saved = g.Save();
        g.ResetTransform();
        g.DrawImageUnscaled(layer, _origin.X + (int)Round(x * scale), _origin.Y + (int)Round(y * scale));
        g.Restore(saved);
    }

    protected static LinearGradientBrush Gradient(float top, float bottom, Color[] stops, float[] positions)
    {
        var brush = new LinearGradientBrush(new PointF(0, top), new PointF(0, bottom), stops[0], stops[^1]);
        brush.InterpolationColors = new ColorBlend { Colors = stops, Positions = positions };
        return brush;
    }

    protected static void Glow(Graphics g, float x, float y, float rx, float ry, Color color)
    {
        using var path = new GraphicsPath();
        path.AddEllipse(x - rx, y - ry, rx * 2, ry * 2);
        using var brush = new PathGradientBrush(path)
        {
            CenterPoint = new(x, y),
            CenterColor = color,
            SurroundColors = [Color.FromArgb(0, color)]
        };
        g.FillPath(brush, path);
    }

    protected void Grain(Graphics g, int seed)
    {
        var random = new Random(seed);
        using var tile = new Bitmap(87, 87);
        for (var y = 0; y < tile.Height; y++)
        for (var x = 0; x < tile.Width; x++)
            tile.SetPixel(x, y, Color.FromArgb(random.Next(9), random.Next(2) == 0 ? Color.White : Color.Black));
        using var grain = new TextureBrush(tile);
        grain.ScaleTransform(.67f, .67f);
        var previous = g.InterpolationMode;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.FillRectangle(grain, -1, -1, W + 2, H + 2);
        g.InterpolationMode = previous;
    }

    protected void Stars(Graphics g, Random random, int count, float horizon)
    {
        if (!Night) return;
        using var brush = new SolidBrush(Color.Empty);
        for (var i = 0; i < count; i++)
        {
            var radius = random.NextSingle() * .6f;
            brush.Color = Color.FromArgb(random.Next(65, 174), Rgb(0xFFFAD9));
            g.FillEllipse(brush, random.NextSingle() * W, random.NextSingle() * horizon, radius * 2, radius * 2);
        }
    }

    // Sample the ridgeline with five octaves of deterministic relief. Near and far peaks
    // retain the same silhouette after a DPI or day/night change.
    protected PointF[] Profile((float X, float Y)[] controls, float height, float roughness, int seed)
    {
        var random = new Random(seed);
        var noise = new float[942];
        for (var i = 0; i < noise.Length; i++) noise[i] = 2 * random.NextSingle() - 1;
        float Sample(float x)
        {
            var k = (int)x;
            return noise[k] + (noise[k + 1] - noise[k]) * (x - k);
        }
        var points = new PointF[2 * W + 3];
        var j = 1;
        for (var i = 0; i <= 2 * W; i++)
        {
            var u = i / (2f * W);
            while (j < controls.Length - 1 && u > controls[j].X) j++;
            var a = controls[j - 1];
            var b = controls[j];
            var y = a.Y + (b.Y - a.Y) * (u - a.X) / (b.X - a.X);
            y += roughness * (Sample(u * 23) + .62f * Sample(67 * u) + .32f * Sample(171 * u)
                + .21f * Sample(411 * u) + .1f * Sample(939 * u));
            points[i] = new(i * .5f, y * height);
        }
        points[^2] = new(W + 1, H + 1);
        points[^1] = new(-1, H + 1);
        return points;
    }

    private static readonly (float X, float Y, float Size, float Tilt)[] Flock =
        [(-4, 4, .59f, .25f), (13, 10, .74f, -.2f), (23, -1, 1, -.11f), (41, -9, .45f, -.32f), (47, 0, .5f, .18f)];

    protected void Birds(Graphics g, float t, float height, bool coastal)
    {
        var phase = (t / (coastal ? 16.5f : 19.5f) + .55f) % 1;
        var lead = 1.084f - .657f * phase;
        var alpha = Math.Clamp((lead - (coastal ? .55f : .53f)) / .105f, 0, 1) * Math.Clamp((1.07f - lead) / .08f, 0, 1);
        if (alpha < .01f) return;
        var y = coastal ? .18f + .065f * Sin(phase * 4.1f) : .39f - .106f * phase + .014f * Cos(phase * 9);
        var factor = (coastal ? .72f : .93f) * (1.12f - .28f * phase);
        var ink = Rgb(Night ? 0xE2E4DC : coastal ? 0x152E49 : 0x324744);
        using var pen = new Pen(Color.FromArgb((int)(alpha * 212), ink), 1.13f)
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
        foreach (var bird in Flock)
        {
            var seed = bird.X * .25f + bird.Y * .7f;
            var lift = Sin(t * 1.68f + seed) * 1.65f + Sin(t * .67f + seed * .4f);
            var flutter = (.68f + .32f * Sin(t * 1.84f + seed)) * Sin(t * (8.15f + .22f * bird.Size) + seed);
            var tip = -1.32f - flutter * 2.5f;
            var span = 5.45f - .7f * Abs(flutter);
            var saved = g.Save();
            g.TranslateTransform(lead * W + (bird.X - 19 + Sin(seed + t * .69f) * 1.2f) * factor,
                y * height + Sin(t * .72f) * 1.8f + (bird.Y + lift) * factor);
            g.RotateTransform((bird.Tilt + .1f * Sin(t * 1.34f + seed)) * 180 / PI);
            g.ScaleTransform(bird.Size * factor, bird.Size * factor);
            g.DrawBezier(pen, -span, tip, -3, tip, -1, tip * .3f - .5f, 0, 1);
            g.DrawBezier(pen, 0, 1, 1, tip * .3f - .5f, 3, tip, span, tip + .36f);
            g.Restore(saved);
        }
    }

    public virtual void Dispose()
    {
        foreach (var layer in _layers) layer.Dispose();
    }
}
