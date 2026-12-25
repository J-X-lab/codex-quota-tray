using static System.Math;

namespace CodexQuota.UI.Dashboard;

internal sealed partial class PaperTideScene
{
    private Color Foam => Dye(0xfffad9, 0xfff1c9, 0xa6e4e5);
    private Color Aqua => Dye(0x91f4da, 0x86eed7, 0x61b3ca);

    private void Swell(Ink p)
    {
        using var wash = Wash(259, 417, Dye(0x45dccb, 0x73d3c8, 0x3a91b4),
            Dye(0x28b5c4, 0x36aaba, 0x286c9a), Dye(0x237b9e, 0x426498, 0x234879));
        p.M(-202, 275).C(-49, 345, -30, 221, 82, 253).C(194, 283, 162, 367, 336, 338)
            .C(426, 320, 459, 362, 559, 345).C(671, 324, 711, 367, 805, 349)
            .C(902, 328, 943, 355, 1033, 350).C(1111, 345, 1128, 325, 1213, 335)
            .C(1330, 349, 1386, 285, 1478, 307).L(1664, 298).L(1664, 520).L(-202, 520).Cut(wash, Dye(0xefffdb, 0xffe095, 0x8bcad8), 3);
        p.M(85, 262).C(171, 291, 156, 372, 322, 343).C(187, 385, 152, 317, 85, 262).Fill(Dye(0xc8f8db, 0xc5f0cf, 0x64b9c9));
        p.M(596, 352).Q(648, 338, 731, 355).Q(671, 346, 596, 352).Fill(Rgb(0xffffff, 128));
        p.M(908, 349).Q(962, 360, 1039, 357).Q(994, 368, 908, 349).Fill(Rgb(0xfffdd6, 121));
        p.M(1189, 341).Q(1293, 358, 1412, 309).Q(1300, 368, 1189, 341).Fill(Rgb(0xfffde8, 115));
    }

    private void Roll(Ink p)
    {
        using var wash = Wash(306, 446, Dye(0x1ebeb5, 0x1ec4bb, 0x2c82aa),
            Dye(0x0b8ca7, 0x0e8e9f, 0x265286), Dye(0x0b5687, 0x275784, 0x1c2d61));
        p.M(-194, 307).C(-9, 452, 63, 329, 168, 332).C(272, 332, 256, 408, 440, 387)
            .C(560, 376, 546, 355, 664, 368).C(770, 378, 832, 412, 946, 380)
            .C(1040, 354, 1139, 422, 1304, 355).C(1427, 307, 1454, 349, 1650, 272).L(1650, 580)
            .L(-194, 580).Cut(wash, Dye(0xb2ffe9, 0xb6f6de, 0x79adce), 3);
        p.M(231, 360).Q(303, 409, 472, 392).Q(309, 428, 231, 360).Fill(Rgb(0xb6fef2, 110));
        p.M(478, 399).C(628, 350, 637, 372, 787, 393).C(596, 377, 628, 375, 478, 399).Fill(Rgb(0xd4fcd9, 106));
        p.M(1031, 386).Q(1220, 421, 1373, 341).Q(1228, 431, 1031, 386).Fill(Rgb(0xbcffeb, 102));
    }

    private void LeftWave(Ink p)
    {
        using var wash = Wash(255, 480, Dye(0x10bdaf, 0x12b5ab, 0x267f9f),
            Dye(0x087f97, 0x107f95, 0x1d5486), Dye(0x10517e, 0x154c76, 0x142f66));
        p.M(-165, 298).C(26, 472, 57, 261, 179, 260).C(244, 257, 257, 322, 218, 331)
            .C(245, 297, 186, 280, 180, 324).C(170, 391, 336, 435, 466, 418)
            .C(534, 409, 610, 389, 683, 403).C(779, 422, 801, 441, 919, 422)
            .C(1047, 399, 1078, 453, 1217, 400).C(1313, 364, 1398, 324, 1635, 329).L(1635, 614)
            .L(-165, 614).Cut(wash, Aqua, 3.5f);
        p.M(-132, 348).C(80, 433, 103, 248, 196, 274).C(119, 274, 108, 462, -132, 362).Fill(Rgb(0x81e8cf, 189));
        p.M(169, 317).C(142, 411, 357, 447, 433, 427).C(299, 464, 112, 396, 169, 317).Fill(Rgb(0x64d7c1, 196));
        p.M(141, 327).C(82, 422, 251, 416, 254, 496).C(203, 427, 57, 424, 141, 327).Fill(Rgb(0x00416d, 102));
        p.M(-31, 381).C(25, 399, 84, 374, 132, 316).Move(129, 351).Q(117, 379, 174, 409).Stroke(Aqua, 2.4f);
        p.M(431, 425).Q(567, 389, 679, 410).Q(791, 431, 845, 437).Move(648, 419).Q(686, 418, 716, 431)
            .Move(953, 427).Q(989, 420, 1048, 428).Stroke(Rgb(0xc5fdec, 143), 2.3f);
        p.M(-9, 351).C(66, 340, 83, 258, 172, 254).C(206, 251, 232, 267, 239, 286)
            .C(251, 287, 255, 305, 244, 311).Q(241, 335, 217, 333).C(229, 317, 220, 300, 205, 300)
            .C(190, 299, 174, 313, 185, 337).Q(177, 324, 183, 311).Q(164, 306, 163, 324)
            .Q(154, 298, 174, 286).Q(147, 296, 143, 316).Q(134, 301, 148, 287).Q(120, 309, 112, 313)
            .Q(117, 299, 120, 297).Q(87, 313, 74, 333).Q(77, 321, 81, 318).C(66, 333, 44, 353, -9, 351).Cut(Foam, Rgb(0xffefb3), 2.8f);
        p.M(83, 318).Q(142, 243, 202, 266).Q(165, 254, 123, 288).Fill(Rgb(0xffc27d, 102));
    }

    private void RightWave(Ink p)
    {
        using var wash = Wash(307, 519, Dye(0x10afa9, 0x0cafa9, 0x197e9e),
            Dye(0x086d89, 0x086e89, 0x1b4976), Dye(0x133d71, 0x193e6d, 0x14234f));
        p.M(-157, 381).C(27, 383, 124, 481, 251, 452).C(374, 423, 427, 439, 559, 459)
            .C(681, 478, 751, 416, 839, 432).C(995, 462, 1101, 470, 1190, 434)
            .C(1268, 401, 1253, 349, 1218, 352).C(1194, 354, 1190, 376, 1206, 383)
            .C(1166, 378, 1177, 321, 1224, 314).C(1341, 296, 1352, 480, 1607, 294).L(1607, 617)
            .L(-157, 617).Cut(wash, Aqua, 3);
        p.M(1205, 339).C(1275, 281, 1345, 468, 1510, 363).C(1352, 498, 1286, 287, 1205, 339).Fill(Rgb(0x58d4c9, 171));
        p.M(1250, 356).C(1284, 455, 1070, 488, 929, 455).C(1181, 483, 1237, 406, 1250, 356).Fill(Rgb(0x3eb7ba, 186));
        p.M(1271, 370).C(1319, 424, 1209, 474, 1117, 498).C(1200, 458, 1283, 426, 1271, 370).Fill(Rgb(0x092956, 99));
        p.M(1272, 366).Q(1274, 425, 1151, 463).Move(1294, 379).Q(1341, 416, 1402, 409).Move(244, 462)
            .Q(316, 442, 363, 449).Move(676, 464).C(773, 442, 778, 428, 892, 451).Q(995, 474, 1071, 468).Stroke(Aqua, 1.9f);
        p.M(1327, 419).Q(1380, 437, 1428, 409).Move(672, 476).Q(746, 463, 774, 453).Stroke(Rgb(0x6dd8d1, 168), 2.4f);
        p.M(1206, 383).C(1181, 381, 1173, 352, 1189, 335).Q(1187, 326, 1203, 323)
            .Q(1210, 311, 1231, 312).Q(1275, 301, 1313, 337).Q(1348, 365, 1361, 368)
            .Q(1328, 364, 1314, 357).L(1320, 368).Q(1306, 363, 1294, 350).L(1299, 362)
            .Q(1280, 356, 1265, 340).Q(1272, 356, 1263, 368).Q(1258, 340, 1238, 340)
            .Q(1252, 349, 1247, 363).Q(1237, 347, 1217, 354).C(1196, 357, 1195, 378, 1206, 383).Cut(Foam, Rgb(0xfff0bf), 2.2f);
    }

    private void Shore(Ink p)
    {
        using var wash = Wash(416, 531, Dye(0x0c7390, 0x126f88, 0x1a4771),
            Dye(0x0b385f, 0x0d3965, 0x0d1e46), Dye(0x112548, 0x0e274e, 0x08183b));
        p.M(-152, 405).Q(-12, 382, 140, 449).C(224, 489, 333, 537, 477, 467)
            .C(547, 432, 607, 438, 675, 470).C(758, 512, 847, 514, 976, 475)
            .C(1062, 450, 1136, 505, 1267, 464).C(1387, 426, 1425, 404, 1541, 423).L(1620, 425)
            .L(1620, 638).L(-152, 638).Cut(wash, Dye(0x73cfc4, 0x5ed5ca, 0x4185b0), 3);
        p.M(146, 466).Q(299, 542, 467, 480).Q(312, 557, 146, 466).Fill(Rgb(0x30a6aa, 145));
        p.M(430, 510).Q(564, 396, 699, 501).Q(562, 418, 430, 510).Fill(Rgb(0x43b7b4, 138));
        p.M(1060, 483).Q(1153, 506, 1301, 463).Q(1170, 524, 1060, 483).Fill(Rgb(0x41b6b4, 117));
        p.M(478, 501).Q(578, 438, 658, 493).Move(959, 493).Q(1002, 481, 1039, 485).Move(1222, 500)
            .Q(1329, 466, 1365, 456).Stroke(Rgb(0x68cdd1, 173), 2.4f);
    }

    private void Plants(Ink p)
    {
        var indigo = Dye(0x10234a, 0x101d42, 0x071532);
        var teal = Dye(0x0a5777, 0x135374, 0x153863);
        p.M(-104, 313).Q(-22, 353, 24, 404).Q(58, 441, 126, 467).Q(159, 462, 189, 491).L(276, 557)
            .L(-104, 557).Cut(indigo, teal, 3);
        p.M(1198, 567).Q(1278, 506, 1349, 486).Q(1390, 438, 1450, 443).Q(1481, 412, 1545, 396)
            .L(1568, 574).Cut(indigo, teal, 3);
        Leaf(57, 481, -26, 1.53f, teal, true);
        Leaf(69, 478, 17, 1.22f, teal);
        Leaf(88, 496, 52, 1.24f, teal, true);
        Leaf(147, 523, 64, 1.37f, teal);
        Leaf(1389, 514, -50, 1.21f, teal, true);
        Leaf(1412, 504, 21, 1.47f, teal);
        Leaf(1466, 491, 48, 1.71f, teal, true);
        Leaf(25, 534, 28, 1.7f, indigo);
        Leaf(63, 542, 58, 1.62f, indigo, true);
        Leaf(1460, 527, -13, 1.61f, indigo, true);
        Leaf(1447, 533, -56, 1.36f, indigo);

        void Leaf(int x, int y, int angle, float scale, Color ink, bool split = false)
        {
            var saved = p.G.Save();
            p.G.TranslateTransform(x, y);
            p.G.RotateTransform(angle);
            p.G.ScaleTransform(scale, scale);
            if (split)
                p.M(0, 0).Q(-22, -17, -26, -40).Q(-19, -35, -16, -35).Q(-27, -49, -16, -73).Q(-3, -62, -5, -46)
                    .L(2, -50).Q(8, -21, 0, 0).Cut(ink, Rgb(0xa4cbd0, 107), 1.6f);
            else
                p.M(0, 0).C(-27, -12, -30, -52, -11, -72).Q(14, -44, 0, 0).Cut(ink, Rgb(0xa4cbd0, 107), 1.6f);
            p.M(0, 0).Q(-14, -36, -11, -60).Stroke(Rgb(0x9fdcdb, 82), 1.6f);
            p.G.Restore(saved);
        }
    }

    private void Reflections(Ink p, double t, bool near)
    {
        var sun = Sun(_hour);
        var moon = Moon();
        var sunlight = 1 - Smooth(256, 348, sun.Y);
        var moonlight = (1 - Smooth(232, 309, moon.Y)) * _night;
        var light = Max(sunlight, moonlight);
        if (light < .01) return;
        var x = sunlight > moonlight ? sun.X : moon.X;
        var color = Dye(0xfffecc, 0xfff4a4, 0xbbefef);
        int count = near ? 14 : 63;
        for (var i = 0; i < count; i++)
        {
            var f = (i + .5) / count;
            var phase = i * 2.39996;
            var wave = Sin(t * 1.92 + phase);
            var dx = (Sin(i * 1.15) + Cos(i * .69)) * (near ? 80 : 58) + 14 * wave;
            var y = (near ? 355 + 35 * f : 289 + 59 * f) + 1.6 * Sin(t * 1.4 + phase);
            var size = (28 + 15 * Sin(i * 2.17)) * (near ? .68 : 1) + 5 * wave;
            var alpha = (int)((near ? 130 : 216) * light * (.74 + .25 * wave));
            p.Dot(x + dx, y, size, Color.FromArgb(alpha, color), 1.2 + f + .3 * wave);
            if (i % 9 == 0 && wave > .16) p.Star(x + dx + size * .65, y, 7 * wave * light, Foam);
        }
    }

    private void Waves(Ink p, double t)
    {
        var g = p.G;
        _swell.Place(g, 28 * Sin(t * .48 + .65), 5 * Sin(t * .95 - .7));
        Reflections(p, t, true);
        _roll.Place(g, -32 * Cos(t * .55 + .45), 6 * Sin(t * 1.06 + .6));
        var lx = 28 * Sin(t * .56 + 1.6);
        var ly = 8 * Sin(t * 1.09 + 1.9);
        _left.Place(g, lx, ly);
        Drops(172 + lx, 262 + ly, 1, 1.07);
        var rx = -27 * Sin(t * .72 + .3);
        var ry = 7 * Cos(t * 1.19 - 1);
        _right.Place(g, rx, ry);
        Drops(1232 + rx, 315 + ry, -1, .77);
        _shore.Place(g, 41 * Sin(t * .67 + 2.7), 8 * Cos(t * 1.17 + .8));
        _plants.Place(g, 6 * Sin(t * .71), 2 * Sin(t * .68));

        void Drops(double x, double y, int side, double size)
        {
            var foam = Foam;
            for (var i = 0; i < 9; i++)
            {
                var phase = (t * .37 + i * .619) % 1;
                var h = Sin(phase * PI);
                var jitter = i * .791 % 1;
                var dx = side * ((phase - .48) * 98 + (jitter - .5) * 80);
                var dy = 17 - (34 + i % 3 * 16) * h;
                p.Dot(x + dx, y + dy, h * size * (2.9 + jitter * 4), foam, h * size * (4 + jitter * 5));
            }
        }
    }
}
