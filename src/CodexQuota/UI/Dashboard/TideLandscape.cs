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
    private readonly PointF[][] _cliffs = new PointF[3][];
    private readonly Color[] _water = new Color[6];
    private Color _reflection, _beam;
    private float _glintStrength;
    private Bitmap _sky = null!, _tower = null!;
    private WaterDigits? _digits;
    private int? _lastPercent;

    protected override void Build()
    {
        _sky = Surface(W, H);
        _tower = Surface(72, 45);
        for (var i = 0; i < _cliffs.Length; i++)
        {
            var profile = Profile([(0, .59f), (.23f, .67f), (.55f, .7f), (.73f, .689f), (.88f, .58f), (1, .5f)],
                H, .008f, 344 + i);
            for (var j = 0; j < profile.Length - 2; j++)
                profile[j].Y += i * 7 + Sin(profile[j].X * .04f + i * 3) * 4;
            _cliffs[i] = profile;
        }
        var rand = new Random(470);
        for (var j = 0; j < 6; j++)
        for (var i = 0; i < 10; i++)
            _glints[j, i] = new((rand.NextSingle() - .5f) * (16 + j * 4.6f), rand.NextSingle() * 6,
                rand.NextSingle() * Tau, rand.NextSingle() * .75f + .25f, 1.6f + rand.NextSingle() * (8 + j * .92f));
    }

    protected override void Relight()
    {
        Repaint(_sky, Sky);
        Repaint(_tower, Tower);
        _water[0] = Light.Tone(0x98BAC1, 0xD8A890, 0x667F99, 0xC4B9B5);
        _water[1] = Light.Tone(0x80A9B7, 0xB68B83, 0x536D8B, 0xA5ACB8);
        _water[2] = Light.Tone(0x5988A0, 0x856E78, 0x3B5F7C, 0x778DA2);
        _water[3] = Light.Tone(0x396680, 0x5E5669, 0x294665, 0x4A6983);
        _water[4] = Light.Tone(0x2E5066, 0x40425D, 0x203953, 0x345366);
        _water[5] = Light.Tone(0x183D56, 0x272F49, 0x10283E, 0x233F55);
        _reflection = Light.Tone(0xFFF2C8, 0xFFDB92, 0xD6EAFF);
        _beam = Light.Tone(0xFFF1C3, 0xFFE9AD, 0xFFE9AD);
        _glintStrength = Light.Strength * Math.Clamp(14 * Min(Light.Progress, 1 - Light.Progress) + .44f, 0, 1);
    }

    private void Sky(Graphics g)
    {
        Color[] sky =
        [
            Light.Tone(0x234562, 0x393F67, 0x101A30, 0x365570),
            Light.Tone(0x396889, 0x85617A, 0x22334F, 0x647C9B),
            Light.Tone(0x8EB4C4, 0xEA9273, 0x455778, 0xECC1A3),
            Light.Tone(0xE9D8B2, 0xFFDA8E, 0x7689A1, 0xFFE6BB)
        ];
        using var background = Gradient(-1, H + 1, sky, [0, .31f, .58f, 1]);
        g.FillRectangle(background, -1, -1, W + 2, H + 2);
        SkyLight(g, W * .29f);
        using var shade = new LinearGradientBrush(new PointF(-1, 0), new PointF(W + 1, 0), Color.Black, Color.Transparent)
        {
            InterpolationColors = new ColorBlend
            {
                Colors = [Color.FromArgb(221, Light.Tone(0x183C5C, 0x28354F, 0x132744)),
                    Color.FromArgb(186, Light.Tone(0x123652, 0x222C45, 0x11253B)), Color.FromArgb(0, Rgb(0x21344B)), Color.Transparent],
                Positions = [0, .558f, .814f, 1]
            }
        };
        g.FillRectangle(shade, -1, -1, W + 2, H + 2);
        Stars(g, new Random(354), 45, H * .6f);
        Disc(g, 12, Rgb(0xFFFFEC), Light.Tone(0xFFE6A4, 0xFFB359, 0xFFB359));
        Color[] cliffs = [Light.Tone(0x55798D, 0x945F61, 0x424E65), Light.Tone(0x395E76, 0x60485C, 0x32435A),
            Light.Tone(0x23435E, 0x38364D, 0x1C334B)];
        for (var i = 0; i < _cliffs.Length; i++)
        {
            using var brush = new SolidBrush(cliffs[i]);
            g.FillPolygon(brush, _cliffs[i]);
        }
        Grain(g, 744);
    }

    private void Tower(Graphics g)
    {
        g.TranslateTransform(36, 38);
        using var ink = new SolidBrush(Light.Tone(0x26455B, 0x392C40, 0x11273D));
        g.FillPolygon(ink, new PointF[] { new(-33, 4), new(-18, -.6f), new(-12, -3), new(0, -4), new(18, 0), new(26, 5) });
        ink.Color = Light.Tone(0xF2E9D1, 0xF9CFA7, 0xADBDCE);
        g.FillPolygon(ink, new PointF[] { new(-4, -3), new(-2.3f, -24), new(2.3f, -24), new(4, -3) });
        ink.Color = Light.Tone(0xCEBFA4, 0xAB7870, 0x647A95);
        g.FillPolygon(ink, new PointF[] { new(-4, -3), new(-2.3f, -24), new(-.8f, -24), new(-1.2f, -3) });
        ink.Color = Light.Tone(0x293D52, 0x3E3549, 0x14283F);
        g.FillRectangle(ink, -4, -25, 8, 1.6f);
        g.FillRectangle(ink, -2.7f, -30, 5.4f, 5);
        g.FillRectangle(ink, -.7f, -7, 1.7f, 3.5f);
        g.FillRectangle(ink, -.4f, -16, .9f, 2);
        g.FillPolygon(ink, new PointF[] { new(-4, -30), new(0, -33), new(4, -30) });
        ink.Color = Light.Tone(0xFBDE96, 0xFFE09D, 0xFFE09D);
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
            var opacity = (int)((45 + 32 * Light.Warmth + 81 * Light.Night) * (.55f + .45f * facing));
            using var beam = new LinearGradientBrush(new PointF(0, -27), new PointF(range, -27),
                Color.FromArgb(opacity, _beam), Color.FromArgb(0, _beam));
            g.FillPolygon(beam, new PointF[] { new(0, -28.7f), new(range, -28 - distance * .122f + facing * 3),
                new(range, -26 + distance * .098f + facing * 3), new(0, -25.2f) });
        }
        g.DrawImage(_tower, -36, -38, 72, 45);
        Glow(g, 0, -27, 8 + 5 * glow, 8 + 5 * glow,
            Color.FromArgb((int)((70 + 120 * glow) * (.4f + .6f * Light.Night)), Rgb(0xFFDB8E)));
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
            for (var j = 0; j < 10 && _glintStrength > 0; j++)
            {
                var k = _glints[i, j];
                var phase = t * (.91f + .72f * k.Amplitude) + k.Phase;
                var light = .5f + .5f * Sin(phase);
                var length = k.Length * (.56f + light * .78f);
                var x = Orb.X + k.X + Sin(phase * .83f + i) * 2.9f;
                var y = Wave(i, x, t) + Max(.25f, k.Y + .91f * Sin(1.3f * phase));
                ink.Color = Color.FromArgb((int)(255 * _glintStrength * (.15f + .58f * light * light)
                    * (.6f + .39f * k.Amplitude)), _reflection);
                g.FillRectangle(ink, x - length / 2, y, length, .53f + k.Amplitude * .54f);
            }
            if (i < 2) continue;
            ink.Color = Color.FromArgb((int)((84 + 146 * Light.Night) * (.045f + .52f * reflection)), Rgb(0xFFDA89));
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
