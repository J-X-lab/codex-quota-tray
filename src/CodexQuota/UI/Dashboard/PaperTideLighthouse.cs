using System.Drawing.Drawing2D;
using static System.Math;

namespace CodexQuota.UI.Dashboard;

internal sealed partial class PaperTideScene
{
    private void Headland(Ink p)
    {
        var tree = Dye(0x247575, 0x5c5361, 0x18345b);
        var pine = Dye(0x124559, 0x273350, 0x0c1d40);
        Pine(1446, 232, 1.62f, tree);
        Pine(1479, 225, 1.8f, tree);
        Pine(1385, 240, .87f, tree);
        Pine(1426, 236, 1.2f, tree);
        Pine(1212, 256, .81f, tree);
        Pine(1192, 262, .54f, tree);
        Tower(p);
        Cottage(1259, 247, 1.01f);
        Cottage(1382, 239, .78f);
        Pine(1361, 248, .58f, pine);
        Pine(1415, 240, .81f, pine);
        Pine(1452, 233, 1.23f, pine);
        Pine(1219, 257, .76f, pine);
        Pine(1236, 258, .55f, pine);
        Pine(1183, 271, .48f, pine);

        using var cliff = Wash(191, 343, Dye(0x287975, 0x744866, 0x293a64), Dye(0x105077, 0x40375d, 0x171e43));
        p.M(1118, 329).L(1139, 300).L(1156, 297).L(1165, 282).L(1174, 280).L(1188, 251).L(1220, 251)
            .L(1234, 241).L(1283, 239).L(1321, 229).L(1363, 233).L(1392, 226).L(1431, 226).L(1497, 196)
            .L(1595, 193).L(1595, 358).L(1151, 331).Cut(cliff, Dye(0xffc96f, 0xffaf53, 0x638aaa), 3);
        p.M(1125, 320).L(1139, 300).L(1156, 297).L(1165, 282).L(1174, 280).L(1188, 251).L(1219, 251)
            .L(1236, 242).L(1276, 241).L(1242, 252).L(1231, 264).L(1212, 264).L(1184, 285).L(1171, 300)
            .L(1156, 304).L(1140, 320).Fill(Dye(0x80b597, 0xd57456, 0x425984));
        p.M(1179, 292).L(1206, 281).L(1229, 259).L(1288, 248).L(1251, 262).L(1235, 284).L(1202, 300).Fill(Rgb(0xf1b370, 77));
        p.M(1290, 257).L(1332, 239).L(1400, 231).L(1345, 248).Fill(Rgb(0xf8a361, 104));
        using var slate = Wash(214, 356, Dye(0x194962, 0x39314f, 0x0e1e3c), Dye(0x102e50, 0x192952, 0x0a1a35));
        p.M(1151, 344).L(1191, 328).L(1215, 303).L(1250, 301).L(1267, 276).L(1299, 277).L(1308, 266)
            .L(1340, 260).L(1373, 247).L(1418, 252).L(1450, 232).L(1590, 215).L(1590, 391).L(1138, 364).Cut(slate, Dye(0x75b8a4, 0xbd6e5c, 0x34557c));
        p.M(1209, 315).L(1250, 302).L(1269, 277).L(1293, 277).L(1261, 310).L(1222, 329).Fill(Rgb(0xc3aa8e, 55));
        p.M(1321, 287).L(1376, 249).L(1417, 253).L(1389, 258).L(1331, 303).Fill(Rgb(0x80a19f, 50));
        p.M(1107, 328).L(1121, 325).L(1132, 313).L(1147, 310).L(1153, 319).L(1194, 320).L(1239, 346)
            .L(1169, 340).L(1160, 331).Fill(Dye(0x215472, 0x453757, 0x0b1d42));
        p.M(1100, 330).Q(1131, 325, 1184, 332).Move(1076, 337).L(1146, 337).Move(1152, 342)
            .L(1212, 343).Stroke(Dye(0xb0f1dd, 0xffe8a8, 0x70abc8), 2.4f);

        void Pine(int x, int y, float scale, Color color)
        {
            var saved = p.G.Save();
            p.G.TranslateTransform(x, y);
            p.G.ScaleTransform(scale, scale);
            p.M(-1, 0).L(-1.5f, -15).L(-15, -12).L(-8, -23).L(-13, -23).L(-5, -35).L(-10, -34).L(-4, -45)
                .L(-7, -44).L(0, -62).L(7, -44).L(4, -45).L(10, -34).L(6, -35).L(13, -23).L(8, -23).L(15, -13)
                .L(2, -15).L(1, 0).Fill(color);
            p.M(0, -62).L(-1, -13).L(-15, -12).L(-7, -22).L(-13, -23).L(-5, -35).L(-10, -34).L(-4, -45)
                .L(-7, -44).Fill(Rgb(0xffdcb8, 36));
            p.G.Restore(saved);
        }

        void Cottage(int x, int y, float scale)
        {
            var saved = p.G.Save();
            p.G.TranslateTransform(x, y);
            p.G.ScaleTransform(scale, scale);
            var stone = Dye(0xfff4d6, 0xffe492, 0xbdd0dc);
            var roof = Dye(0xc54529, 0xb83426, 0x703148);
            var trim = Dye(0x21506a, 0x433250, 0x142342);
            p.Box(11, -53, 9, 24, trim);
            p.Box(10, -53, 11, 4, stone);
            p.M(-36, 2).L(-36, -23).L(-20, -44).L(22, -44).L(36, -25).L(36, 2).Cut(stone, Rgb(0xffefd7));
            p.M(-4, -22).L(36, -22).L(36, 1).L(-4, 1).Fill(Dye(0x90abc1, 0xc2836c, 0x516591));
            p.M(-44, -20).L(-21, -47).L(24, -47).L(45, -20).L(-1, -20).L(-21, -42).L(-40, -20).Fill(roof);
            p.M(-43, -21).L(-21, -47).L(24, -47).Stroke(Rgb(0xffca88), 2.6f);
            p.M(-5, -20).L(43, -20).Stroke(trim, 3);
            p.Box(-29, -17, 12, 17, trim);
            for (int j = 3; j <= 25; j += 18)
            {
                p.Box(j, -15, 9, 10, trim);
                p.Box(j + 1.5f, -14, 6, 7, Mix(Rgb(0x61a0af), Rgb(0xffdf8b), _night));
            }
            p.G.Restore(saved);
        }
    }

    private void Tower(Ink p)
    {
        var saved = p.G.Save();
        p.G.TranslateTransform(1318, 241);
        var white = Dye(0xfff7d7, 0xffe6ae, 0xb8cde2);
        var red = Dye(0xe94b34, 0xdf3d29, 0x993449);
        var iron = Dye(0x173f56, 0x3d2b40, 0x101a38);
        var lit = Dye(0xfff3c3, 0xffdc83, 0xffdf86);
        using var wall = new LinearGradientBrush(new Point(-36, 0), new Point(34, 0), white, Dye(0xaecddd, 0xdf9f7e, 0x6484aa));
        p.M(-19, -119).L(19, -119).L(34, 2).L(-36, 2).Cut(wall, Rgb(0xfff0a8), 3);
        p.M(-24, -85).L(23, -85).L(28, -54).L(-27, -54).Fill(red);
        p.M(-31, -25).L(31, -25).L(34, 0).L(-34, 0).Fill(red);
        p.M(4, -118).L(19, -119).L(34, 2).L(5, 2).Fill(Rgb(0x13274e, 51));
        p.M(12, -118).L(19, -119).L(34, 2).L(24, 2).Fill(Rgb(0x152544, 53));
        p.M(-20, -117).L(19, -117).L(21, -105).L(-21, -105).Fill(Rgb(0x572944, 80));
        p.M(-18, -114).L(-30, -25).L(-26, -25).L(-16, -114).Fill(Rgb(0xfff8cc, 130));
        for (int y = -103; y <= -39; y += 32)
        {
            p.Box(-12, y - 3, 8, 12, iron);
            p.Box(-10, y - 2, 4, 7, Mix(Rgb(0xb88866), lit, _night));
        }
        p.M(-12, 1).L(-12, -13).Q(-6, -24, 0, -13).L(0, 1).Fill(iron);
        p.M(-32, -127).L(32, -127).L(20, -114).L(-20, -114).Fill(iron);
        p.Box(-34, -130, 68, 5, iron);
        p.Box(-34, -142, 68, 2.6f, iron);
        for (var j = -33; j <= 33; j += 11) p.Box(j, -141, 2.4f, 14, iron);
        p.Box(-18, -162, 36, 32, iron);
        p.Box(-14, -159, 28, 23, lit);
        p.Box(-6, -159, 2, 25, iron);
        p.Box(6, -159, 2, 25, iron);
        p.Box(-22, -135, 44, 4, iron);
        p.M(-25, -161).Q(-19, -174, 0, -180).Q(17, -175, 25, -161).Cut(red, lit);
        p.M(0, -180).Q(17, -175, 25, -161).L(12, -161).Q(11, -171, 0, -180).Fill(Rgb(0x291638, 101));
        p.Box(-26, -163, 52, 4, iron);
        p.Box(-1.7f, -207, 3.4f, 29, iron);
        p.Dot(0, -180, 4.7, iron);
        p.G.Restore(saved);
    }

    private void Lantern(Ink p, double t)
    {
        var g = p.G;
        var saved = g.Save();
        g.TranslateTransform(1318, 36);
        g.RotateTransform((float)(6 * Sin(t * 4)));
        p.M(0, 0).Q(-8, -5, -21, -2).Q(-32, 1, -44, -4).L(-36, 5).L(-43, 11).Q(-33, 14, -21, 10)
            .Q(-10, 7, 0, 13).Fill(Dye(0xe94b34, 0xdf3d29, 0x993449));
        g.Restore(saved);

        var strength = Min(1, .11 + .18 * _warmth + .76 * _night);
        var angle = t * .69 + .33;
        var sweep = -Cos(angle);
        if (Abs(sweep) > .06 && strength > .15)
        {
            saved = g.Save();
            g.TranslateTransform(1318, 95);
            g.RotateTransform((float)(-2.58 + 3.44 * Sin(angle)));
            g.ScaleTransform((float)sweep, 1);
            var opacity = (int)(175 * Sqrt(Abs(sweep)) * strength);
            using var beam = new LinearGradientBrush(new Point(0, 0), new Point(864, 0),
                Rgb(0xffefab, opacity), Rgb(0xffe7a1, 0));
            p.M(0, -7).L(864, -100).L(864, 105).L(0, 7).Fill(beam);
            g.Restore(saved);
        }
        var shine = .72 + .28 * Cos(2 * angle);
        p.Glow(1318, 95, (float)(78 * shine), Rgb(0xfff5b3, (int)(245 * strength)),
            Rgb(0xffb745, (int)(105 * strength)));
        p.Dot(1318, 95, 6.2 * shine, Rgb(0xfffcd9));
        p.Star(1318, 95, 16 * shine, Rgb(0xfffac0));
    }
}
