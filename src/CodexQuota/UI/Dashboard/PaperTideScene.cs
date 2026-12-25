using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using CodexQuota.Domain;
using static System.Math;

namespace CodexQuota.UI.Dashboard;

// 鲸与灯塔. The sun follows the real Beijing clock. Wind, waves and the breach use elapsed time.
internal sealed partial class PaperTideScene : IDisposable
{
    internal const int FrameMs = 33;
    private const int Width = 1472, Height = 520;
    private readonly List<Bitmap> _sheets = [];
    private readonly double _hour, _warmth, _night;
    private readonly Sheet _sky, _farClouds, _nearClouds, _horizon, _headland;
    private readonly Sheet _swell, _roll, _left, _right, _shore, _plants;
    private readonly Sheet _body, _fin, _tail, _plume;
    private long _lastFrame = -1;
    internal long Minute { get; }
    internal bool Dual { get; }
    internal Bitmap Frame { get; }

    internal PaperTideScene(DateTimeOffset now, bool dual)
    {
        Dual = dual;
        Minute = now.ToUnixTimeSeconds() / 60;
        var local = now.ToOffset(BeijingTime.Zone.BaseUtcOffset);
        _hour = local.Hour + local.Minute / 60d;
        _warmth = Smooth(2.1, 5.1, Abs(_hour - 12));
        _night = Smooth(5.43, 7.8, Abs(_hour - 12));
        Frame = new Bitmap(Width / 2, dual ? 372 : Height / 2, PixelFormat.Format32bppPArgb);
        try
        {
            _sky = Make(0, 0, Width, 326, Sky);
            _farClouds = Make(-64, -20, 1600, 210, FarClouds, 5, -2, 4);
            _nearClouds = Make(-64, -20, 1600, 206, NearClouds, 4, -2, 4);
            _horizon = Make(0, 144, Width, 292, Horizon);
            _headland = Make(1070, 0, 422, 384, Headland, 3, -2, 2);
            _swell = Make(-64, 206, 1600, 332, Swell, 4);
            _roll = Make(-64, 270, 1600, 276, Roll, 4);
            _left = Make(-64, 208, 1600, 342, LeftWave, 5);
            _right = Make(-64, 270, 1600, 284, RightWave, 5);
            _shore = Make(-64, 356, 1600, 194, Shore, 4);
            _plants = Make(-28, 334, 1528, 206, Plants, 3);
            _body = Make(-208, -118, 450, 226, WhaleBody, 5, -3, 4);
            _fin = Make(-156, -28, 240, 156, WhaleFin, 3, -1, 3);
            _tail = Make(-144, -82, 204, 180, WhaleTail, 4, -2, 3);
            _plume = Make(-230, -150, 404, 222, Plume, 2);
            Draw(0);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal static Bitmap Still(DateTimeOffset now, bool dual)
    {
        using var scene = new PaperTideScene(now, dual);
        return (Bitmap)scene.Frame.Clone();
    }

    private static double Smooth(double from, double to, double value)
    {
        var t = Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    internal static (float X, float Y, float Radius) Sun(double hour)
    {
        var f = (hour - 5.85) / 12.3;
        return ((float)(425 + 804 * f), (float)(296 - 888 * f * (1 - f)), 64);
    }

    private (float X, float Y) Moon()
    {
        var f = (_hour + 5.75) % 24 / 11.5;
        return ((float)(895 + 300 * f), (float)(312 - 812 * f * (1 - f)));
    }

    internal void Draw(long elapsedMs)
    {
        var frame = elapsedMs / FrameMs;
        if (frame == _lastFrame) return;
        var t = frame * FrameMs / 1000d;
        using var g = Graphics.FromImage(Frame);
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(.5f, .5f);
        using var p = new Ink(g);
        _sky.Place(g);
        Stars(p, t);
        _farClouds.Place(g, 28 * Sin(t * .105), 3 * Cos(t * .13));
        _nearClouds.Place(g, -18 * Sin(t * .105), 3 * Sin(t * .17));
        _horizon.Place(g);
        Gulls(p, t);
        Reflections(p, t, false);
        _headland.Place(g);
        Lantern(p, t);
        Breach(p, t);
        Waves(p, t);
        if (Dual)
        {
            // Continue into the secondary allowance without scaling the lighthouse or whale.
            var seaFloor = Rgb(0x0c1b35);
            using var fade = Wash(456, Height, Color.FromArgb(0, seaFloor), seaFloor);
            g.FillRectangle(fade, 0, 456, Width, Height - 456);
            p.Box(0, Height, Width, 224, seaFloor);
        }
        _lastFrame = frame;
    }

    public void Dispose()
    {
        foreach (var sheet in _sheets) sheet.Dispose();
        _sheets.Clear();
        Frame.Dispose();
    }
}
