using System.Drawing.Drawing2D;
using CodexQuota.SystemIntegration;
using static CodexQuota.UI.Dashboard.DashboardColors;
using static System.MathF;

namespace CodexQuota.UI.Dashboard;

internal sealed class TideLandscape(DashboardColors colors, Size size, float scale) : PanelLandscape(colors, size, scale)
{
    private readonly record struct Glint(float X, float Y, float Phase, float Amplitude, float Length);
    private readonly Glint[,] _glints = new Glint[6, 10];
    private readonly PointF[] _wave = new PointF[size.Width / 2 + 5];
    private readonly Color[] _water = colors.Dark
        ? [Rgb(0x667F99), Rgb(0x536D8B), Rgb(0x3B5F7C), Rgb(0x294665), Rgb(0x203953), Rgb(0x10283E)]
        : [Rgb(0x98BAC1), Rgb(0x80A9B7), Rgb(0x5988A0), Rgb(0x396680), Rgb(0x2E5066), Rgb(0x183D56)];
    private Bitmap _sky = null!, _tower = null!;
    private WaterDigits? _digits;
    private int? _lastPercent;

    protected override void Build()
    {
        _sky = Layer(Sky);
        _tower = Layer(Tower, 72, 45);
        var rand = new Random(470);
        for (var j = 0; j < 6; j++)
        for (var i = 0; i < 10; i++)
            _glints[j, i] = new((rand.NextSingle() - .5f) * (16 + j * 4.6f), rand.NextSingle() * 6,
                rand.NextSingle() * Tau, rand.NextSingle() * .75f + .25f, 1.6f + rand.NextSingle() * (8 + j * .92f));
    }

    private void Sky(Graphics g)
    {
        Color[] sky = Night ? [Rgb(0x182237), Rgb(0x263954), Rgb(0x465575), Rgb(0x9E8E91)]
            : [Rgb(0x234562), Rgb(0x305A78), Rgb(0x759AB0), Rgb(0xE3C1A0)];
        using var background = Gradient(-1, H + 1, sky, [0, .31f, .58f, 1]);
        g.FillRectangle(background, -1, -1, W + 2, H + 2);
        var x = W * .865f;
        var y = H * .424f;
        Glow(g, x, y, W * .29f, W * .29f, Color.FromArgb(Night ? 85 : 206, Rgb(Night ? 0xC7D4E8 : 0xFFD194)));
        using var shade = new LinearGradientBrush(new PointF(-1, 0), new PointF(W + 1, 0), Color.Black, Color.Transparent)
        {
            InterpolationColors = new ColorBlend
            {
                Colors = [Color.FromArgb(221, Rgb(Night ? 0x132744 : 0x183C5C)),
                    Color.FromArgb(172, Rgb(Night ? 0x11253B : 0x123652)), Color.FromArgb(0, Rgb(0x21344B)), Color.Transparent],
                Positions = [0, .558f, .814f, 1]
            }
        };
        g.FillRectangle(shade, -1, -1, W + 2, H + 2);
        Stars(g, new Random(354), 45, H * .6f);
        using var sun = new SolidBrush(Rgb(Night ? 0xF2F5EA : 0xFFECBB));
        g.FillEllipse(sun, x - 12, y - 12, 24, 24);
        int[] cliffs = Night ? [0x424E65, 0x32435A, 0x1C334B] : [0x55798D, 0x395E76, 0x23435E];
        for (var i = 0; i < 3; i++)
        {
            var profile = Profile([(0, .59f), (.23f, .67f), (.55f, .7f), (.73f, .689f), (.88f, .58f), (1, .5f)],
                H, .008f, 344 + i);
            for (var j = 0; j < profile.Length - 2; j++)
                profile[j].Y += i * 7 + Sin(profile[j].X * .04f + i * 3) * 4;
            using var brush = new SolidBrush(Rgb(cliffs[i]));
            g.FillPolygon(brush, profile);
        }
        Grain(g, 744);
    }

    private void Tower(Graphics g)
    {
        g.TranslateTransform(36, 38);
        using var ink = new SolidBrush(Rgb(Night ? 0x11273D : 0x26455B));
        g.FillPolygon(ink, new PointF[] { new(-33, 4), new(-18, -.6f), new(-12, -3), new(0, -4), new(18, 0), new(26, 5) });
        ink.Color = Rgb(Night ? 0xADBDCE : 0xF2E9D1);
        g.FillPolygon(ink, new PointF[] { new(-4, -3), new(-2.3f, -24), new(2.3f, -24), new(4, -3) });
        ink.Color = Rgb(Night ? 0x647A95 : 0xCEBFA4);
        g.FillPolygon(ink, new PointF[] { new(-4, -3), new(-2.3f, -24), new(-.8f, -24), new(-1.2f, -3) });
        ink.Color = Rgb(Night ? 0x14283F : 0x293D52);
        g.FillRectangle(ink, -4, -25, 8, 1.6f);
        g.FillRectangle(ink, -2.7f, -30, 5.4f, 5);
        g.FillRectangle(ink, -.7f, -7, 1.7f, 3.5f);
        g.FillRectangle(ink, -.4f, -16, .9f, 2);
        g.FillPolygon(ink, new PointF[] { new(-4, -30), new(0, -33), new(4, -30) });
        ink.Color = Rgb(Night ? 0xFFE09D : 0xFBDE96);
        g.FillRectangle(ink, -1.8f, -29, 3.6f, 3);
    }

    private void Beacon(Graphics g, float angle)
    {
        var saved = g.Save();
        g.TranslateTransform(W * .79f, H * .735f);
        var facing = Sin(angle);
        var range = W * .18f * Cos(angle);
        var distance = Abs(range);
        var glow = .16f + .84f * Pow(Max(0, facing), 9);
        if (distance > 3)
        {
            var tint = Rgb(Night ? 0xFFE9AD : 0xFFF1C3);
            var opacity = (int)((Night ? 158 : 78) * (.55f + .45f * facing));
            using var beam = new LinearGradientBrush(new PointF(0, -27), new PointF(range, -27),
                Color.FromArgb(opacity, tint), Color.FromArgb(0, tint));
            g.FillPolygon(beam, new PointF[] { new(0, -28.7f), new(range, -28 - distance * .122f + facing * 3),
                new(range, -26 + distance * .098f + facing * 3), new(0, -25.2f) });
        }
        g.DrawImage(_tower, -36, -38, 72, 45);
        Glow(g, 0, -27, 8 + 5 * glow, 8 + 5 * glow, Color.FromArgb((int)(70 + 120 * glow), Rgb(0xFFDB8E)));
        g.Restore(saved);
    }

    private float Wave(int layer, float x, float t)
    {
        var u = x / W;
        var k = Sin(u * 7.3f + layer * 1.82f - t * (.59f + .05f * layer))
            + .43f * Sin(u * 16.8f + layer * 1.62f - t * (.98f + .064f * layer))
            + .26f * Cos(u * 20 - layer * .7f + t * .68f);
        return H * (.708f + layer * .048f) + k * (1.47f + layer * .72f) + .4f * Sin(t * 1.3f + layer);
    }

    protected override void Paint(DashCanvas d, DashboardState s, float t)
    {
        var g = d.G;
        Blit(g, _sky);
        Birds(g, t, H, true);
        var angle = t * .86f + .9f;
        var reflection = Pow(Max(0, Sin(angle)), 6);
        using var ink = new SolidBrush(Color.Empty);
        var tint = Rgb(Night ? 0xFFF6DC : 0xFFE6AD);
        for (var i = 0; i < 6; i++)
        {
            if (i == 2) Beacon(g, angle);
            for (var j = 0; j < _wave.Length - 2; j++)
            {
                var x = 2 * j - 2;
                _wave[j] = new(x, Wave(i, x, t));
            }
            _wave[^2] = new(W + 2, H + 2);
            _wave[^1] = new(-2, H + 2);
            ink.Color = _water[i];
            g.FillPolygon(ink, _wave);
            for (var j = 0; j < 10; j++)
            {
                var k = _glints[i, j];
                var phase = t * (.91f + .72f * k.Amplitude) + k.Phase;
                var light = .5f + .5f * Sin(phase);
                var length = k.Length * (.56f + light * .78f);
                var x = W * .865f + k.X + Sin(phase * .83f + i) * 2.9f;
                var y = Wave(i, x, t) + Max(.25f, k.Y + .91f * Sin(1.3f * phase));
                ink.Color = Color.FromArgb((int)(255 * (.15f + .58f * light * light) * (.6f + .39f * k.Amplitude)), tint);
                g.FillRectangle(ink, x - length / 2, y, length, .53f + k.Amplitude * .54f);
            }
            if (i < 2) continue;
            ink.Color = Color.FromArgb((int)((Night ? 230 : 133) * (.045f + .52f * reflection)), Rgb(0xFFDA89));
            for (var k = 0; k < 3; k++)
            {
                var phase = t * 1.5f + k * 5.4f + i * 1.3f;
                var x = W * .79f + Sin(phase * .78f) * 3.2f;
                g.FillRectangle(ink, x - 2, Wave(i, x, t) + 1 + k * 2, 3 + Cos(phase) * 1.8f, .86f);
            }
        }
        if (s.Page != DashPage.Overview || s.Snapshot == null) return;
        var value = s.Snapshot.RemainingPercent;
        if (_lastPercent != value)
        {
            _digits?.Dispose();
            _digits = new WaterDigits(value, CoverColors.For(ResolvedTheme.Dark, false), coastal: true);
            _lastPercent = value;
        }
        _digits!.Draw(d, 0, t % 3.8f / 3.8f);
    }

    public override void Dispose()
    {
        _digits?.Dispose();
        base.Dispose();
    }
}
