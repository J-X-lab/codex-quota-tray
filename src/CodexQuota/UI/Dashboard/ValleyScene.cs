using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using CodexQuota.Domain;
using static System.Math;

namespace CodexQuota.UI.Dashboard;

// Artwork is stored at 2x the normal cover size. One landscape is cached per visible minute.
internal static partial class ValleyScene
{
    private const int Width = 736, Height = 260, Area = Width * Height;
    private const double Radius = 20.5;
    private static readonly Lazy<Layers> Artwork = new(() => new Layers());

    internal static double Hour(DateTimeOffset instant) =>
        instant.ToOffset(BeijingTime.Zone.BaseUtcOffset).TimeOfDay.TotalMinutes / 60;

    // The eastern saddle and the western pass sit at x=136 and x=336 on the 368px card.
    internal static (double X, double Y, double Radius) Sun(double hour) =>
        (136 + 16.6875 * (hour - 6), 13.5 + 1.14 * (hour - 11.65) * (hour - 11.65), Radius / 2);

    internal static Bitmap Render(DateTimeOffset instant, bool dual = false)
    {
        var local = instant.ToOffset(BeijingTime.Zone.BaseUtcOffset);
        var hour = local.Hour + local.Minute / 60d;
        var sun = Sun(hour);
        var x0 = sun.X * 2;
        var y0 = sun.Y * 2;
        var day = Smooth(6.55, 9.65, hour) * Smooth(17.43, 14.75, hour);
        var night = Max(Smooth(6.05, 4.32, hour), Smooth(18.1, 19.82, hour));
        var warm = Smooth(4.72, 5.92, hour) * Smooth(19.54, 18, hour) * (1 - .94 * day);
        var sky = Sky(hour, day, night, x0, y0);
        var layers = Artwork.Value;
        layers.Clouds(sky, hour, day, night);
        DrawStars(sky, night, day);

        var height = dual ? 372 : Height;
        var result = new int[Width * height];
        var tint = night > 0 ? layers.Night : layers.Day;
        var blend = Max(day, night);
        Span<double> rim = stackalloc double[Width];
        Span<double> haze = stackalloc double[Width];
        for (var x = 0; x < Width; x++)
        {
            var dx = (x - x0) * (x - x0);
            rim[x] = Exp(-dx / 6650);
            haze[x] = Exp(-dx / 29500);
        }
        for (var y = 0; y < Height; y++)
        {
            var dy = (y - y0) * (y - y0);
            var edge = warm * .72 * Exp(-dy / 2100);
            var diffuse = warm * .19 * Exp(-dy / 6350);
            for (var x = 0; x < Width; x++)
            {
                var i = y * Width + x;
                var rock = layers.Pixels[i];
                var color = sky[i];
                if (rock != 0)
                {
                    var face = Mix(rock, tint[i], blend);
                    face = Mix(face, 0xff915d, diffuse * haze[x]);
                    face = Mix(face, 0xffb764, edge * rim[x]);
                    color = Mix(color, face, Alpha(rock));
                }
                var trees = layers.Pixels[Area + i];
                if (trees != 0) color = Mix(color, trees, Alpha(trees));
                result[i] = color | unchecked((int)0xff000000);
            }
        }
        // Fade into a solid valley floor for the secondary allowance without stretching the trees.
        if (dual)
        {
            const int floor = unchecked((int)0xff0c1b35);
            for (var y = Height - 30; y < Height; y++)
            {
                var amount = Smooth(Height - 30, Height - 1, y);
                for (var i = y * Width; i < (y + 1) * Width; i++)
                    result[i] = Mix(result[i], floor, amount) | unchecked((int)0xff000000);
            }
            Array.Fill(result, floor, Area, result.Length - Area);
        }
        var bitmap = FromPixels(result, Width, height);
        using var g = Graphics.FromImage(bitmap);
        var windows = 1 - .91 * Smooth(.15, .84, day);
        using var lamp = new SolidBrush(Color.FromArgb((int)(windows * 250), 255, 212, 131));
        using var bloom = new SolidBrush(Color.FromArgb((int)(windows * 35), 255, 129, 56));
        foreach (var x in new[] { 637, 643, 648, 657, 663, 669 })
        {
            g.FillEllipse(bloom, x - 3, 205, 10, 9);
            g.FillRectangle(lamp, x, 207, 3, 4);
        }
        return bitmap;
    }

    private static int[] Sky(double hour, double day, double night, double x0, double y0)
    {
        var morning = .17 * (1 - day - night) * Smooth(10, 7, hour);
        int Tone(int dusk, int noon, int moon) => Mix(Mix(dusk, noon, day + morning), moon, night);
        (int Y, int Color)[] stops =
        [
            (0, Tone(0x1b356b, 0x1667be, 0x070f30)), (33, Tone(0x58528c, 0x2399dd, 0x102154)),
            (74, Tone(0xba729d, 0x55bbeb, 0x1e356b)), (111, Tone(0xf78a88, 0x96dcf6, 0x394578)),
            (147, Tone(0xffb07c, 0xc9f0f5, 0x5b5289)), (180, Tone(0xffdd9d, 0xfff4d6, 0x985e88))
        ];
        var sky = new int[Area];
        var sun = 1 - Smooth(.02, .75, night);
        var gold = Mix(0xff9656, 0xb1e7ff, day);
        var light = Mix(0xffdd84, 0xedfcff, day);
        Span<double> wide = stackalloc double[Width], halo = stackalloc double[Width], glow = stackalloc double[Width];
        for (var x = 0; x < Width; x++)
        {
            var dx = (x - x0) * (x - x0);
            wide[x] = Exp(-dx / 47000);
            halo[x] = Exp(-dx / 10725);
            glow[x] = Exp(-dx / 1132.5);
        }
        int j = 1;
        for (var y = 0; y < stops[^1].Y; y++)
        {
            if (y > stops[j].Y) j++;
            var a = stops[j - 1];
            var b = stops[j];
            var baseColor = Mix(a.Color, b.Color, (y - a.Y) / (double)(b.Y - a.Y));
            var dy = (y - y0) * (y - y0);
            var p = (.83 - .51 * day) * Exp(-dy / 5925) * sun;
            var q = (.98 - .56 * day) * Exp(-dy / 2262.5) * sun;
            var s = .81 * Exp(-dy / 1200) * sun;
            for (var x = 0; x < Width; x++)
            {
                var color = Mix(baseColor, gold, p * wide[x]);
                color = Mix(color, light, q * halo[x]);
                color = Mix(color, 0xfffee7, s * glow[x]);
                var distance = (x - x0) * (x - x0) + dy;
                if (distance < (Radius + 1) * (Radius + 1))
                    color = Mix(color, 0xffffed, sun * Smooth(Radius + .5, Radius - .5, Sqrt(distance)));
                sky[y * Width + x] = color;
            }
        }
        return sky;
    }

    private static void DrawStars(int[] sky, double night, double day)
    {
        var random = new Random(92);
        for (int star = 0; star < 74; star++)
        {
            var x = random.Next(2, Width - 2);
            var y = random.Next(2, 123);
            var opacity = (1 - day) * (.24 + .7 * night) * Smooth(124, 32, y);
            var i = y * Width + x;
            sky[i] = Mix(sky[i], 0xfff3f5, opacity);
            if (star % 9 != 0) continue;
            foreach (var step in new[] { -1, 1, -Width, Width })
                sky[i + step] = Mix(sky[i + step], 0xcde8ff, .4 * opacity);
        }
    }

    // From top to bottom: the sunset relief, evergreen foreground, then two half-height cloud bands.
    private sealed class Layers
    {
        internal readonly int[] Pixels = new int[Area * 3];
        internal readonly int[] Day = new int[Area], Night = new int[Area];

        internal Layers()
        {
            using var stream = typeof(ValleyScene).Assembly.GetManifestResourceStream("CodexQuota.ValleyLayers.png")
                ?? throw new InvalidOperationException("Missing valley artwork.");
            using var sheet = new Bitmap(stream);
            var data = sheet.LockBits(new(0, 0, Width, Height * 3), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(data.Scan0, Pixels, 0, Pixels.Length); }
            finally { sheet.UnlockBits(data); }
            for (var i = 0; i < Area; i++)
            {
                var v = Pixels[i];
                if (v == 0) continue;
                int r = (v >> 16) & 255, g = (v >> 8) & 255, b = v & 255;
                var l = (int)(.43 * r + .38 * g + .19 * b);
                Day[i] = l switch
                {
                    < 70 => Mix(0x0e294a, 0x174582, l / 70d),
                    < 118 => Mix(0x174582, 0x427dc0, (l - 70) / 48d),
                    < 181 => Mix(0x427dc0, 0x8cbee6, (l - 118) / 63d),
                    _ => Mix(0x8cbee6, 0xfffbea, (l - 181) / 42d)
                };
                if (r > 194 && l > 155) Day[i] = Mix(Day[i], 0xfffcf6, .73 * Smooth(194, 239, r));
                Night[i] = l < 118 ? Mix(0x061328, 0x283364, l / 118d)
                    : Mix(0x283364, 0x858cba, Pow((l - 118) / 114d, 2));
            }
        }

        internal void Clouds(int[] sky, double hour, double day, double night)
        {
            for (var band = 0; band < 2; band++)
            {
                var offset = 2 * Area + band * Area / 2;
                var shift = (int)((hour - 12) * (band == 0 ? 19 : 31) * .215);
                for (var i = 0; i < Area / 2; i++)
                {
                    var v = Pixels[offset + i];
                    if (v == 0) continue;
                    var x = i % Width;
                    var dest = i - x + (x + shift + Width) % Width;
                    var pale = Mix(0x94c4ed, 0xffffff, Smooth(95, 168, (v >> 8) & 255));
                    var tint = Mix(Mix(v, pale, day), 0x69618a, night);
                    sky[dest] = Mix(sky[dest], tint, Alpha(v) * (.92 - .69 * night) * .57);
                }
            }
        }
    }

    private static double Alpha(int pixel) => ((uint)pixel >> 24) / 255d;

    private static double Smooth(double from, double to, double value)
    {
        var t = Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static int Mix(int a, int b, double amount)
    {
        var u = (int)(256 * Clamp(amount, 0, 1) + .5);
        var v = 256 - u;
        return ((((a & 0xff00ff) * v + (b & 0xff00ff) * u) >> 8) & 0xff00ff)
             | ((((a & 0x00ff00) * v + (b & 0x00ff00) * u) >> 8) & 0x00ff00);
    }

    private static Bitmap FromPixels(int[] pixels, int width, int height)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(new(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try { Marshal.Copy(pixels, 0, data.Scan0, width * height); }
        finally { bitmap.UnlockBits(data); }
        return bitmap;
    }
}
