using System.Drawing.Drawing2D;
using static CodexQuota.UI.Dashboard.DashboardColors;
using static System.MathF;

namespace CodexQuota.UI.Dashboard;

internal sealed class RidgeLandscape(DashboardColors colors, Size size, float scale) : PanelLandscape(colors, size, scale)
{
    private const int Horizon = 218;
    private static readonly int[] MountainTops = [88, 142, 138];
    private readonly Bitmap[] _mountains = new Bitmap[3];
    private readonly Bitmap[] _mist = new Bitmap[3];
    private readonly Bitmap[] _cloud = new Bitmap[4];
    private Bitmap _sky = null!, _sun = null!, _fog = null!;
    private static readonly (float X, float Y)[][] Ranges =
    [
        [(0f,.72f),(.09f,.766f),(.23f,.74f),(.32f,.795f),(.47f,.74f),(.62f,.73f),(.66f,.645f),(.69f,.677f),(.74f,.565f),(.77f,.626f),(.832f,.565f),(.87f,.599f),(.94f,.47f),(1f,.55f)],
        [(0f,.742f),(.13f,.793f),(.21f,.76f),(.38f,.816f),(.48f,.756f),(.56f,.79f),(.7f,.66f),(.73f,.704f),(.77f,.65f),(.792f,.681f),(.837f,.62f),(.913f,.554f),(.948f,.582f),(1f,.489f)],
        [(0f,.777f),(.16f,.858f),(.25f,.799f),(.38f,.86f),(.51f,.795f),(.55f,.815f),(.62f,.76f),(.695f,.707f),(.744f,.73f),(.845f,.634f),(.9f,.688f),(.956f,.616f),(1f,.59f)],
        [(0f,.792f),(.1f,.83f),(.23f,.86f),(.31f,.91f),(.41f,.86f),(.53f,.853f),(.63f,.813f),(.68f,.842f),(.77f,.781f),(.83f,.775f),(.942f,.698f),(1f,.64f)],
        [(0f,.833f),(.12f,.889f),(.22f,.87f),(.27f,.883f),(.422f,.925f),(.57f,.896f),(.63f,.881f),(.7f,.856f),(.815f,.809f),(.895f,.833f),(1f,.75f)],
        [(0f,.86f),(.13f,.914f),(.2f,.937f),(.34f,.968f),(.47f,.963f),(.54f,.989f),(.62f,.944f),(.68f,.954f),(.78f,.907f),(.84f,.896f),(.915f,.856f),(1f,.808f)],
        [(0f,.893f),(.1f,.938f),(.24f,.989f),(.4f,1.027f),(.58f,1.07f),(.73f,.978f),(.82f,.956f),(.91f,.915f),(1f,.875f)]
    ];
    private static readonly float[] Roughness = [.015f, .012f, .01f, .007f, .008f, .004f, .0035f];
    private static readonly float[] Pines = [0, 0, 0, 2.6f, 5.1f, 10, 17];
    private static readonly (int Top, int Foot)[] Day =
    [
        (0xC6C8BD,0xE5DFD1), (0xA3B5B0,0xDFDFD4), (0x8BACA7,0xD4DCD3), (0x6F938C,0xBDCCC0),
        (0x4D776E,0x8FAEA0), (0x365A51,0x65867A), (0x1F403C,0x2E5049)
    ];
    private static readonly (int Top, int Foot)[] Dusk =
    [
        (0x8F7A75,0xB5907E), (0x685D65,0x987A76), (0x4F505B,0x7C6D70), (0x374653,0x66616A),
        (0x263A47,0x445463), (0x182E39,0x324454), (0x0C1E29,0x142935)
    ];

    protected override void Build()
    {
        _sky = Layer(Sky);
        _sun = Layer(g =>
        {
            Glow(g, 88, 88, 86, 86, Color.FromArgb(Night ? 82 : 188, Rgb(Night ? 0xFFB972 : 0xFFDB8B)));
            Glow(g, 88, 88, 54, 54, Color.FromArgb(Night ? 102 : 238, Rgb(Night ? 0xFFE7B7 : 0xFFFBDB)));
        }, 176, 176);
        for (var i = 0; i < _cloud.Length; i++)
        {
            var r = 73 + i * 8;
            var h = 2 + i * .5f;
            _cloud[i] = Layer(g => Glow(g, r, h, r, h, Color.FromArgb(Night ? 21 : 104, Rgb(0xFFFEFD))), r * 2, 4 + i);
        }
        for (var i = 0; i < _mist.Length; i++)
        {
            var r = 74 + i * 20;
            var h = 5 + i * 2;
            _mist[i] = Layer(g =>
            {
                var mist = Rgb(Night ? 0xC0CDD2 : 0xFFFFF7);
                Glow(g, r, h, r, h, Color.FromArgb(Night ? 34 : 84, mist));
                Glow(g, 1.23f * r, h + 1, r * .69f, h * .36f, Color.FromArgb(Night ? 26 : 56, mist));
            }, 2 * r, 2 * h);
        }
        _mountains[0] = Layer(g => { for (var i = 0; i < 5; i++) Range(g, i); }, cropTop: MountainTops[0]);
        _mountains[1] = Layer(g => Range(g, 5), cropTop: MountainTops[1]);
        _mountains[2] = Layer(g => Range(g, 6), cropTop: MountainTops[2]);
        _fog = Layer(Fog, W, H - Horizon + 46);
    }

    private void Sky(Graphics g)
    {
        Color[] sky = Night ? [Rgb(0x14242E), Rgb(0x223542), Rgb(0x574C53), Rgb(0xC3957A)]
            : [Rgb(0xE9F0EF), Rgb(0xF3F2E9), Rgb(0xFAEDD8), Rgb(0xE3D7C5)];
        using var background = Gradient(-1, H + 1, sky, [0, .35f, .63f, 1]);
        g.FillRectangle(background, -1, -1, W + 2, H + 2);
        Glow(g, W * .843f, Horizon * .505f, W * .36f, W * .36f,
            Color.FromArgb(Night ? 66 : 133, Rgb(Night ? 0xFFC386 : 0xFFDB9E)));
        var random = new Random(607);
        Stars(g, random, 64, Horizon * .46f);
        for (var i = 0; i < 20; i++)
        {
            var radius = random.NextSingle() * 67 + 10;
            Glow(g, W * (.5f + random.NextSingle() * .51f), Horizon * (.29f + random.NextSingle() * .37f),
                radius, radius * (.035f + random.NextSingle() * .034f), Color.FromArgb(Night ? 20 : 130, Rgb(0xFFFEF0)));
        }
        Grain(g, 4989);
    }

    private void Range(Graphics g, int index)
    {
        var (top, foot) = (Night ? Dusk : Day)[index];
        var points = Profile(Ranges[index], Horizon, Roughness[index], 194 + index * 13);
        using var path = new GraphicsPath();
        path.AddPolygon(points);
        using var ink = Gradient((.46f + .065f * index) * Horizon, H + 1, [Rgb(top), Rgb(foot)], [0, 1]);
        g.FillPath(ink, path);
        if (index < 5)
        {
            var saved = g.Save();
            g.SetClip(path, CombineMode.Intersect);
            Glow(g, W * .843f, Horizon * .54f, W * .275f, W * .275f,
                Color.FromArgb(Night ? 56 : 102, Rgb(Night ? 0xFFE1A7 : 0xFFCE8F)));
            g.Restore(saved);
        }
        if (index >= 3)
        {
            var random = new Random(607 + index);
            var height = Pines[index];
            using var brush = new SolidBrush(Rgb(top));
            var tree = new PointF[35];
            void Pine(float x, float h)
            {
                var y = points[(int)(x * 2)].Y + 1;
                var breadth = .13f + random.NextSingle() * .085f;
                tree[0] = new(x, y - h);
                for (var i = 1; i <= 8; i++)
                {
                    var radius = h * breadth * i / 8;
                    var v = y - h + h * .94f * i / 8;
                    tree[2 * i - 1] = new(x + radius * (.63f + random.NextSingle() * .5f), v);
                    tree[2 * i] = new(x + radius * .3f, v - radius * .27f);
                    tree[35 - 2 * i] = new(x - radius * (.55f + random.NextSingle() * .58f), v);
                    tree[36 - 2 * i] = new(x - radius * .27f, v - radius * .31f);
                }
                tree[17] = new(x + .03f * h, y + 1);
                tree[18] = new(x - .03f * h, y + 1);
                g.FillPolygon(brush, tree);
            }
            for (var x = 0f; x < W; x += .45f + random.NextSingle() * (.12f * height + .4f))
            {
                var t = 2 * x / W - 1;
                var f = random.NextSingle();
                Pine(x, height * (.45f + f * f * .8f) * (.36f + t * t));
            }
            if (index == 6)
            {
                Pine(6, 28); Pine(17, 19); Pine(375, 25); Pine(387, 33); Pine(392, 26); Pine(399, 41);
            }
        }
        if (index < 5)
            Glow(g, W * (.32f + .043f * index), Horizon * (.8f + .043f * index), W * .54f, W * .04f,
                Color.FromArgb(Night ? 38 : 203, Rgb(Night ? 0xDED9D5 : 0xFFFEF2)));
    }

    // The lower edge dissolves into the paper at a different height in each column.
    private void Fog(Graphics g)
    {
        static float Smooth(float v)
        {
            v = Math.Clamp(v, 0, 1);
            return v * v * (3 - 2 * v);
        }
        var top = Horizon - 46;
        using var mask = new Bitmap(W, H - top);
        for (var x = 0; x < W; x++)
        {
            var u = x / (float)W;
            var valley = Pow(Sin(PI * u), 2);
            var drift = 2.7f * Cos(11 * u + .6f) + 1.7f * Sin(24 * u + 1.3f) + .7f * Cos(56 * u);
            var start = Horizon - 18 + drift - valley * 10;
            var end = H - 3 - valley * 13;
            var veil = Horizon - 18 - 12 * valley + 3.4f * Sin(12 * u + 1.34f) + .9f * Sin(39 * u);
            for (var y = top; y < H; y++)
            {
                var fade = Smooth((y - start) / (end - start));
                var wisp = Smooth(1 - Abs(y - veil - 4) / 7) * .075f * (1 + Sin(17 * u));
                var alpha = .63f * fade + .37f * Smooth((y - veil) / 25) + wisp * (1 - fade);
                mask.SetPixel(x, y - top, Color.FromArgb((int)Round(Math.Clamp(alpha, 0, 1) * 255), Paper));
            }
        }
        g.DrawImage(mask, new Rectangle(0, 0, W, H - top));
        using var finish = new SolidBrush(Paper);
        g.FillRectangle(finish, 0, H - top - 2, W, 3);
    }

    protected override void Paint(DashCanvas d, DashboardState s, float t)
    {
        var g = d.G;
        Blit(g, _sky);
        // Leave enough time below both ridgelines for the entire halo to leave the sky before looping.
        var u = -.125f + ((t / (Night ? 192 : 143) + .636f) % 1) * 1.25f;
        var x = (.567f + .409f * u) * W;
        var y = Horizon * (.397f + 2.02f * (u - .5f) * (u - .5f));
        // Keep the crisp edge subpixel-accurate, while blitting the soft halo at device resolution.
        Blit(g, _sun, x - 88, y - 88);
        d.Dot(x, y, 15.6f, Rgb(Night ? 0xFFE3A9 : 0xE9A564));
        for (var i = 0; i < 4; i++)
        {
            var pos = ((t * (.017f + .002f * i) + i * .223f + .12f) % 1) * 1.6f - .3f;
            var level = (.375f + .068f * i) * Horizon + Sin(.3f * t + i) * 2;
            var r = W * (.182f + .02f * i);
            Blit(g, _cloud[i], pos * W - r, level - 2);
        }
        Birds(g, t, Horizon, false);
        for (var j = 0; j < 3; j++)
        {
            Blit(g, _mountains[j], y: MountainTops[j]);
            var count = j == 2 ? 3 : 6;
            var r = W * (.185f + .05f * j);
            for (var k = 0; k < count; k++)
            {
                var phase = (t * (j == 0 ? .012f : .023f) + .154f + (float)k / count + j * .077f) % 1;
                var cx = (phase * 1.6f - .3f) * W;
                var cy = Horizon * (.785f + j * .085f + .042f * Sin(phase * 4.8f + .65f) + k % 2 * .019f)
                    + Sin(k * 2.3f + t * .47f) * 1.4f;
                var h = 5 + j * 2;
                Blit(g, _mist[j], cx - r, cy - h);
            }
        }
        Blit(g, _fog, 0, Horizon - 46);
    }
}
