using static System.Math;

namespace CodexQuota.UI.Dashboard;

internal sealed partial class PaperTideScene
{
    private Color Back => Dye(0x0e5780, 0x14547e, 0x174572);
    private Color Deep => Dye(0x142956, 0x172652, 0x101b44);
    private Color Belly => Dye(0xfff7d6, 0xffe9c6, 0xc2e5ee);
    private Color Rim => Dye(0x9af3e3, 0xffe59e, 0x82cfed);

    private void WhaleTail(Ink p)
    {
        using var skin = Wash(-54, 61, Back, Deep);
        p.M(8, 13).C(-12, 13, -18, -1, -28, -17).C(-44, -45, -80, -32, -101, -53)
            .C(-99, -17, -76, 4, -47, 10).Q(-58, 14, -62, 23).C(-78, 37, -92, 42, -109, 40)
            .Q(-79, 67, -40, 51).C(-16, 43, -13, 25, 8, 26).Q(15, 18, 8, 13).Cut(skin, Rim, 3.3f);
        p.M(-98, -47).Q(-90, -24, -44, -21).Q(-72, -35, -80, -35).Fill(Rgb(0x48bbc4, 194));
        p.M(-108, 41).Q(-72, 56, -35, 34).Q(-79, 67, -108, 41).Fill(Belly);
        p.M(-83, -28).Q(-49, -23, -32, -6).Move(-73, 40).Q(-43, 32, -31, 17).Stroke(Rgb(0x8cdadc, 148));
    }

    private void WhaleBody(Ink p)
    {
        var g = p.G;
        using var skin = Wash(-87, 70, Dye(0x2288a1, 0x20799b, 0x327bac), Back, Deep);
        p.M(-170, 13).Q(-113, 3, -86, -41).Q(-87, -56, -105, -61).Q(-71, -71, -59, -57)
            .C(10, -99, 142, -96, 180, -51).Q(200, -32, 177, -3).C(140, 47, 55, 79, -23, 54)
            .C(-92, 32, -109, 13, -170, 27).Q(-184, 23, -170, 13).Cut(skin, Rim, 4);
        var state = g.Save();
        p.Clip();
        p.M(-109, 7).Q(9, -130, 167, -60).Q(60, -90, -31, -25).Q(-73, 0, -109, 7).Fill(Rgb(0x6ad1cd, 73));
        p.M(-36, -65).Q(53, -106, 158, -63).Q(79, -88, -36, -65).Fill(Rgb(0xfffade, 120));
        p.M(112, -80).Q(179, -67, 192, -22).L(195, -56).Fill(Rgb(0x9ce2da, 158));
        var random = new Random(167);
        for (int i = 0; i < 100; i++)
        {
            var x = random.Next(-166, 197);
            var y = random.Next(-83, 16);
            if (y > 3 || (x > 72 && y > -35)) continue;
            p.Dot(x, y, 1 + random.NextDouble() * 2, i % 4 == 0 ? Rgb(0xffefba, 171) : Rgb(0x8adfdd, 120));
        }
        p.Star(-70, -13, 6, Rim);
        p.Star(-36, -32, 10, Rim);
        p.Star(13, -47, 6, Rim);
        p.Star(57, -58, 5, Rim);
        p.Star(125, -50, 4.5, Rim);
        using var chin = Wash(-33, 75, Belly, Belly, Dye(0x92d1ce, 0x97ccca, 0x6c9fbe));
        p.M(187, -30).C(145, -4, 100, -34, 42, 13).Q(5, 45, -74, 35).C(-4, 81, 83, 88, 150, 31)
            .Q(180, 5, 187, -30).Fill(chin);
        p.Clip();
        var furrow = Dye(0x79aab3, 0x91abae, 0x648aa6);
        for (var j = 0; j < 11; j++)
        {
            var row = g.Save();
            g.TranslateTransform(177 - j * 9.9f, -25 + j * 1.27f);
            g.ScaleTransform(1 - j * .067f, .93f + j * .042f);
            p.M(0, 0).Q(-17, 44, -94, 103).Stroke(furrow, 3);
            g.Restore(row);
        }
        g.Restore(state);
        p.M(185, -30).C(145, -4, 100, -34, 42, 13).Q(28, 25, 4, 29).Stroke(Rgb(0x0b2145), 4);
        p.Dot(74, -18, 10, Rgb(0x11203d));
        p.Dot(74, -18, 8, Rgb(0xffde8d));
        p.Dot(75, -19, 5, Rgb(0x091832));
        p.Dot(77, -21, 2.5, Color.White);
        p.M(60, -15).Q(65, -1, 85, -10).Stroke(Rgb(0x74bac2, 170), 2.5f);
    }

    private void WhaleFin(Ink p)
    {
        using var skin = Wash(0, 96, Back, Deep);
        p.M(19, 3).C(-31, 3, -43, 28, -87, 66).Q(-111, 84, -128, 82).C(-98, 106, -45, 86, 4, 58)
            .C(48, 33, 41, 4, 19, 3).Cut(skin, Dye(0x3993a0, 0x468ca0, 0x305f97));
        p.M(-125, 82).C(-76, 86, -19, 58, 17, 36).C(-13, 67, -85, 112, -125, 82).Fill(Dye(0x83d0c9, 0x8accbe, 0x4b83a5));
        p.M(-85, 73).Q(-43, 63, -11, 34).Move(-57, 66).Q(-13, 51, 4, 32).Stroke(Rgb(0xa7e6d9, 148), 2.7f);
    }

    private void Plume(Ink p)
    {
        p.M(-209, 48).Q(-115, 42, -101, -23).Q(-98, -61, -147, -81).Q(-102, -89, -65, -40)
            .Q(-62, -88, -86, -131).C(-47, -126, -12, -45, -14, -3).Q(18, -75, 60, -86).Q(38, -57, 44, -23)
            .Q(89, -68, 139, -41).Q(66, -32, 87, 17).L(160, 48).Cut(Dye(0x74e3d3, 0xa6e4d3, 0x57a4c5), Foam, 3);
        p.M(-101, 20).Q(-75, -9, -94, -44).Q(-72, -40, -44, -13).Q(-40, -55, -57, -88)
            .Q(-16, -39, -11, 14).Q(7, -33, 39, -52).Q(24, -16, 48, 29).Fill(Foam);
    }

    // The mirrored arc is confined to the right-hand inlet. Pitch follows its tangent.
    internal static (double X, double Y, double Angle) Flight(double phase) =>
        (1200 - phase * 48 * .402, 332 + (188 + phase * phase * 8.35 - 350) * .402,
            Atan2(16.7 * phase, 48) * .87 - .09);

    private void Breach(Ink p, double seconds)
    {
        const double period = 15.2;
        var phase = (seconds + 7.34) % period - period / 2;
        var emerge = (phase + 6.42 + period) % period;
        var dive = (phase - 2.28 + period) % period;
        var g = p.G;
        Splash(1286, emerge, 1);
        Splash(1109, dive, -1);
        var (x, y, angle) = Flight(phase);
        if (y > 458) return;
        var state = g.Save();
        g.TranslateTransform((float)x, (float)y);
        g.ScaleTransform(-.402f, .402f);
        g.RotateTransform((float)(angle * 180 / PI));

        var tail = g.Save();
        g.TranslateTransform(-168, 20);
        g.RotateTransform((float)(5 + 20.6 * Sin(phase * 1.43 + .32)));
        _tail.Transform(g, -20);
        g.Restore(tail);

        var rear = g.Save();
        g.TranslateTransform(46, 6);
        g.RotateTransform((float)(-21 + 11 * Sin(phase * 1.32)));
        g.ScaleTransform(.8f, .8f);
        p.M(0, 0).Q(-3, 86, -82, 111).Q(-50, 74, -48, 16).Fill(Deep);
        g.Restore(rear);
        _body.Transform(g);
        g.TranslateTransform(19, 6);
        g.RotateTransform((float)(9 + 11.5 * Sin(phase * 1.26 - .5)));
        _fin.Transform(g);
        g.Restore(state);

        void Splash(float origin, double age, int side)
        {
            if (age < 0 || age >= 3.9) return;
            var f = age / 2.75;
            if (f is > .02 and < .98)
            {
                var spray = g.Save();
                g.TranslateTransform((float)(origin + side * 21 * f), 335);
                g.ScaleTransform((float)(side * (.16 + .45 * f)), (float)(.402 * Pow(Sin(f * PI), 1.28)));
                _plume.Transform(g);
                g.Restore(spray);
            }
            var foam = Foam;
            for (var j = 0; j < 25; j++)
            {
                var u = (age - j * .417 % 1.21) / (.85 + j * .693 % 1.92);
                if (u <= 0 || u >= 1) continue;
                var dx = (j * .618 % 1 - .44) * (58 + j * 13 % 86);
                var arc = u * (1 - u);
                p.Dot(origin + side * u * dx, 333 - arc * (63 + j * 37 % 196),
                    (1.1 + j % 4 * .6) * Sin(u * PI), foam);
            }
        }
    }
}
