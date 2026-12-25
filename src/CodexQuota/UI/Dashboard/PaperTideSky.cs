using System.Drawing.Drawing2D;
using static System.Math;

namespace CodexQuota.UI.Dashboard;

internal sealed partial class PaperTideScene
{
    private void Sky(Ink p)
    {
        var g = p.G;
        using var sky = Wash(0, 319,
            Dye(0x2788ba, 0x63528d, 0x0a1541, 0x5262ae),
            Dye(0x60c5d8, 0xde7280, 0x193265, 0xe285a2),
            Dye(0xb5e6de, 0xffa65e, 0x34649b, 0xffa581),
            Dye(0xfff4cc, 0xffe698, 0x649dad, 0xffedb5));
        g.FillRectangle(sky, 0, 0, Width, 320);
        var (x, y, r) = Sun(_hour);
        if (y < 450)
        {
            var power = Clamp((450 - y) / 120, 0, 1) * (.44 + .56 * _warmth);
            p.Glow(x, y, 490, Rgb(0xffffcb, (int)(247 * power)), Rgb(0xffd371, (int)(118 * power)));
            foreach (var radius in new[] { 199, 151, 110, 84 })
            {
                p.Dot(x, y, radius, Rgb(0xfff5a7, (int)(power * 3080 / radius)));
                using var rim = new Pen(Rgb(0xfff4ab, (int)(95 * power)), 1.2f);
                g.DrawEllipse(rim, x - radius, y - radius, radius * 2, radius * 2);
            }
            p.Glow(x, y, 122, Rgb(0xfffcef), Rgb(0xffef90, 204));
            p.Dot(x, y + 4, r, Rgb(0xffcf67));
            using var sun = Wash(y - r, y + r, Rgb(0xfffff1), Rgb(0xfffccd), Rgb(0xfff2a1));
            g.FillEllipse(sun, x - r, y - r, r * 2, r * 2);
        }
        if (_night <= 0) return;
        var stars = new Random(8273);
        for (var i = 0; i < 140; i++)
        {
            var sx = stars.Next(Width);
            var sy = stars.Next(213);
            var opacity = 184 * _night * (1 - Smooth(145, 226, sy));
            p.Dot(sx, sy, .9 + stars.NextDouble() * 1.7, Rgb(0xfffae0, (int)opacity));
        }
        var moon = Moon();
        if (moon.Y >= 385) return;
        var saved = g.Save();
        g.TranslateTransform(moon.X, moon.Y);
        g.RotateTransform(-12);
        p.Glow(0, 0, 245, Rgb(0xadd9ee, 177), Rgb(0x74bdf0, 63));
        p.Dot(0, 0, 104, Rgb(0xa3d4ef, 20));
        p.Dot(0, 0, 79, Rgb(0xcbf0ff, 25));
        using var crescent = Wash(-54, 56, Rgb(0xffffed), Rgb(0xffebac));
        p.M(-5, -53).C(-75, -46, -66, 57, 0, 54).Q(39, 53, 51, 15)
            .C(6, 29, -29, -16, -5, -53).Cut(crescent, Rgb(0xfff7c9));
        p.Star(29, -22, 11, Rgb(0xfff1bb));
        p.Star(50, -42, 5, Rgb(0xfffde0));
        g.Restore(saved);
    }

    private void Stars(Ink p, double t)
    {
        if (_night <= .01) return;
        for (var i = 0; i < 15; i++)
            p.Star(170 + i * 457 % 1128, 12 + i * 57 % 176, 4.7 + 2.7 * Sin(t * 1.37 + i * 1.7),
                Rgb(0xffedb5, (int)(198 * _night)));
        var q = (t + 11) % 14 / 1.2;
        if (q >= 1) return;
        var state = p.G.Save();
        p.G.TranslateTransform((float)(845 - q * 334), (float)(12 + q * 133));
        p.G.RotateTransform(-22);
        var glint = Rgb(0xffefc4, (int)(255 * _night * Sin(q * PI)));
        using var trail = new LinearGradientBrush(new Point(0, 0), new Point(161, 0), glint, Color.Transparent);
        p.M(0, 0).L(161, -1).L(0, 3).Fill(trail);
        p.Star(0, 0, 6, glint);
        p.G.Restore(state);
    }

    private void FarClouds(Ink p)
    {
        var light = Dye(0xfffceb, 0xffe0a0, 0x7595bd, 0xffedcc);
        var peach = Dye(0xd6f4ed, 0xffb975, 0x485e9c, 0xffcdac);
        using var bank = Wash(-30, 122, Dye(0x9ed7ed, 0xcb7089, 0x232f66, 0xb18dce), peach, light);
        p.M(-220, -66).L(25, -66).Q(89, -50, 112, 13).C(150, 4, 181, 18, 193, 39)
            .C(223, 26, 254, 42, 264, 64).C(295, 51, 336, 55, 358, 80).Q(397, 67, 428, 96)
            .C(467, 94, 495, 107, 547, 107).Q(562, 107, 585, 106).C(562, 119, 524, 118, 470, 117)
            .L(-220, 123).Cut(bank, light);
        p.M(1710, -83).L(1387, -63).Q(1379, 12, 1314, 13).C(1280, 12, 1242, 28, 1223, 58)
            .Q(1188, 45, 1152, 72).C(1100, 60, 1081, 87, 1045, 87).L(988, 92)
            .C(1081, 97, 1172, 90, 1288, 94).Q(1480, 105, 1700, 84).Cut(bank, light);
        using var wisp = Wash(-37, 23, light, peach);
        Curl(306, 58, .64f);
        Curl(890, 148, -.53f);
        p.M(240, 13).Q(288, 5, 352, 13).Q(307, 16, 240, 13).Fill(light);
        p.M(877, 97).Q(929, 91, 1032, 96).Q(925, 101, 877, 97).Fill(light);

        void Curl(float x, float y, float scale)
        {
            var saved = p.G.Save();
            p.G.TranslateTransform(x, y);
            p.G.ScaleTransform(scale, Abs(scale));
            p.M(-12, 17).C(27, 17, 45, 15, 65, 4).C(94, -12, 115, -1, 126, 2)
                .C(157, -44, 224, -42, 233, -4).C(240, 25, 196, 27, 199, 6).C(201, -7, 218, -4, 215, 5)
                .C(224, -4, 207, -19, 193, -7).C(185, -1, 185, 10, 192, 17).C(153, 11, 106, 24, -12, 17).Cut(wisp, light);
            p.G.TranslateTransform(124, 21);
            p.M(-10, 5).Q(22, 4, 69, -1).C(101, -3, 134, 9, 213, 4).Q(124, 13, -10, 5).Fill(light);
            p.G.Restore(saved);
        }
    }

    private void NearClouds(Ink p)
    {
        var light = Dye(0xfffceb, 0xffe0a0, 0x7595bd, 0xffedcc);
        using var bank = Wash(-17, 150, Dye(0x69aacd, 0x694778, 0x141d50, 0x6864a7),
            Dye(0x90d9e0, 0xbd5f78, 0x293974, 0xaa79b4), Dye(0xdaefe7, 0xff9965, 0x3b5188, 0xf99999));
        p.M(-198, -60).L(19, -60).Q(94, -35, 95, 44).C(138, 32, 193, 64, 190, 94)
            .C(209, 77, 252, 77, 268, 105).C(294, 99, 309, 108, 324, 123).Q(373, 121, 430, 138)
            .C(372, 143, 316, 138, 272, 137).L(-198, 142).Cut(bank, light);
        p.M(1662, -68).L(1479, -45).C(1463, 14, 1410, 3, 1391, 40).Q(1344, 33, 1319, 72)
            .C(1278, 67, 1253, 102, 1231, 104).Q(1209, 101, 1189, 112).C(1180, 116, 1149, 117, 1122, 121)
            .L(1670, 130).Cut(bank, light);
        var warm = Dye(0xd6f4ed, 0xffb975, 0x485e9c, 0xffcdac);
        p.M(130, 132).Q(212, 122, 304, 132).Q(193, 136, 130, 132).Fill(warm);
        p.M(1280, 119).Q(1380, 109, 1510, 116).Q(1440, 121, 1280, 119).Fill(warm);
    }

    private void Horizon(Ink p)
    {
        var light = Color.FromArgb(180, Dye(0xfffceb, 0xffe0a0, 0x7595bd, 0xffedcc));
        p.M(-96, 209).Q(67, 211, 107, 197).Q(154, 165, 189, 198).Q(216, 190, 235, 207)
            .Q(262, 213, 318, 210).L(-107, 216).Fill(light);
        p.M(550, 236).C(644, 236, 686, 217, 713, 225).Q(749, 193, 784, 220).Q(824, 214, 836, 231)
            .L(982, 235).Q(884, 239, 550, 236).Fill(light);
        p.M(1053, 245).Q(1126, 242, 1158, 233).Q(1181, 218, 1203, 231).Q(1226, 215, 1255, 225)
            .Q(1344, 211, 1371, 237).L(1466, 246).Fill(light);
        var rim = Dye(0xedffc5, 0xffdf95, 0x6888af);
        var a = Dye(0x95d9d3, 0xf29a73, 0x36507e, 0xdb93a0);
        var b = Dye(0x649eae, 0xb85e65, 0x293361, 0x945c8b);
        using var far = Wash(158, 294, a, b);
        using var east = Wash(164, 294, b, a);
        using var near = Wash(120, 307, Dye(0x5495a3, 0x7e4863, 0x213565, 0x654e80),
            Dye(0x415e82, 0xa85261, 0x192954, 0x815886));
        p.M(-180, 132).L(36, 159).L(126, 209).Q(180, 193, 232, 228).Q(286, 213, 319, 243).L(383, 251)
            .L(448, 268).Q(486, 255, 526, 271).Q(571, 268, 602, 281).L(652, 282).L(713, 294).L(-180, 294).Cut(far, rim);
        p.M(1690, 153).L(1416, 202).Q(1361, 185, 1320, 216).Q(1296, 204, 1253, 236)
            .Q(1224, 231, 1204, 251).L(1164, 258).L(1142, 274).L(1090, 279).L(1059, 292).L(1650, 306).Cut(east, rim);
        p.M(640, 296).L(668, 285).L(700, 284).L(735, 273).L(764, 275).L(805, 263).L(829, 265)
            .Q(857, 285, 883, 284).L(935, 293).Cut(far, rim);
        p.M(-140, 94).C(-5, 123, 10, 197, 74, 179).Q(136, 173, 176, 221).L(245, 250).L(293, 247)
            .L(351, 268).L(412, 273).L(481, 291).L(-140, 301).Cut(near, a);
        p.M(-84, 163).L(34, 192).L(61, 192).L(112, 222).L(166, 230).L(226, 272).L(301, 277).L(330, 294)
            .L(-84, 315).Fill(Dye(0x357990, 0x694368, 0x10264f, 0x5f497e));
        using var water = Wash(288, 378, Dye(0xa5e8dc, 0xffda82, 0x79aed0), Dye(0x53cace, 0xf19c63, 0x4479a4),
            Dye(0x1c91ba, 0xbe6171, 0x273e70));
        p.G.FillRectangle(water, 0, 288, Width, 114);
        p.Box(0, 288, Width, 2.6f, Dye(0xf7ffe0, 0xffefae, 0xabd3e6));
        using var band = Wash(289, 375, Dye(0x5bd5ce, 0xfeae69, 0x5698b6), Dye(0x2b9fbf, 0xb9637a, 0x2a5789));
        p.M(-194, 293).Q(-7, 249, 126, 300).Q(259, 351, 364, 310).Q(485, 279, 552, 303)
            .Q(619, 327, 762, 314).Q(804, 304, 850, 310).Q(925, 323, 1013, 311).Q(1078, 306, 1148, 320)
            .Q(1261, 323, 1352, 291).Q(1443, 259, 1679, 309).L(1679, 428).L(-194, 428).Cut(band, Dye(0xffffd4, 0xffe896, 0x9ccdde), 1.9f);
        var r = new Random(607);
        for (var i = 0; i < 123; i++)
            p.Dot(r.Next(Width), r.Next(294, 337), r.Next(3, 23), Rgb(0xfffadd, r.Next(11, 73)), 1.2);
    }

    private void Gulls(Ink p, double t)
    {
        var x = (873 + t * 24) % 1820 - 70;
        var y = 85 + 25 * Sin(t * .22);
        var color = Dye(0x224868, 0x493147, 0xa3c4d6);
        Bird(0, -3, .58f, 0);
        Bird(-62, -29, .42f, 2.8);
        Bird(-104, 11, .33f, 1.5);
        Bird(62, -37, .35f, 4.3);
        Bird(105, 9, .24f, 2.2);

        void Bird(int dx, int dy, float size, double u)
        {
            var state = p.G.Save();
            p.G.TranslateTransform((float)(x + dx + 8 * Sin(t * .76 + u)), (float)(y + dy + 9 * Cos(t * .82 + u)));
            p.G.RotateTransform((float)(10 * Sin(t * .88 + u) - 5));
            p.G.ScaleTransform(size, size);
            var phase = u + Sin(t * 1.42 + u) * 1.26 + t * 2.2;
            var a = (float)Sin(phase);
            var b = (float)Sin(phase - .65);
            for (int side = -1; side <= 1; side += 2)
                p.M(0, 4).Q(9 * side, -8 + 11 * a, 20 * side, -8 + 15 * a)
                    .Q(32 * side, -10 + 17 * b, 44 * side, -4 + 21 * b)
                    .Q(27 * side, -6 + 16 * b, 20 * side, -3 + 14 * a)
                    .Q(9 * side, -2 + 11 * a, 2 * side, 7).Fill(color);
            p.Dot(0, 3, 4, color);
            p.G.Restore(state);
        }
    }
}
