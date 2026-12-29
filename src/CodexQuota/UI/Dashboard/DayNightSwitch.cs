using System.Drawing.Drawing2D;
using CodexQuota.SystemIntegration;
using static CodexQuota.UI.Dashboard.DashboardColors;

namespace CodexQuota.UI.Dashboard;

internal static class DayNightSwitch
{
    // The resting switch is part of the dashboard bitmap. Only a theme change draws it again.
    internal static void Draw(DashCanvas d, float night)
    {
        if (d.C.Design != PanelTheme.Original)
        {
            Compact(d, night);
            return;
        }
        var bounds = DashboardLayout.ThemeBounds;
        var g = d.G;
        var state = g.Save();
        g.TranslateTransform(bounds.Left + 2, bounds.Top + 3);
        var track = new RectangleF(0, 0, 64, 26);
        using var path = DetailsCardChrome.CreateRoundedPath(track, 13);
        using var sky = new LinearGradientBrush(track, Mix(0x337BB9, 0x10162A, night),
            Mix(0x69B9FA, 0x273451, night), 90f);
        g.FillPath(sky, path);

        var clipped = g.Save();
        g.SetClip(path, CombineMode.Intersect);
        var x = 13 + 38 * night;
        d.Dot(x, 13, 24, Color.FromArgb(15, Color.White));
        d.Dot(x, 13, 18, Color.FromArgb(19, Color.White));
        if (night < 1)
        {
            var drop = 18 * night;
            var drift = 7 * night;
            var haze = Rgb(0xB4DCFA);
            d.Dot(34 - drift, 26 + drop, 7, haze);
            d.Dot(48 - drift, 24 + drop, 9, haze);
            d.Dot(64 - drift, 16 + drop, 10, haze);
            d.Dot(29 + drift, 30 + drop, 7, Color.White);
            d.Dot(40 + drift, 28 + drop, 9, Color.White);
            d.Dot(52 + drift, 25 + drop, 9, Color.White);
            d.Dot(64 + drift, 18 + drop, 10, Color.White);
        }
        if (night > 0)
        {
            var y = (night - 1) * 21;
            var star = Color.FromArgb((int)(255 * night), Color.White);
            d.Dot(8, 12 + y, .9f, star);
            d.Dot(15, 19 + y, .7f, star);
            d.Dot(23, 7 + y, 1, star);
            d.Dot(36, 10 + y, .65f, star);
            d.Line(star, 30, 13 + y, 30, 19 + y, 1.1f);
            d.Line(star, 27, 16 + y, 33, 16 + y, 1.1f);
            d.Dot(30, 16 + y, 1.25f, star);
        }
        g.Restore(clipped);
        using var rim = new Pen(Mix(0x3575A4, 0x080F20, night), 1);
        g.DrawPath(rim, path);

        d.Dot(x + .6f, 14, 10.8f, Color.FromArgb(64, 5, 15, 36));
        var orb = new RectangleF(x - 10, 3, 20, 20);
        using var fill = new LinearGradientBrush(orb, Mix(0xFFDE58, 0xF3F5FB, night),
            Mix(0xFFAE09, 0xB4BDD2, night), 65f);
        g.FillEllipse(fill, orb);
        using var highlight = new Pen(Color.FromArgb(155, Color.White), 1);
        g.DrawArc(highlight, orb, 153, 154);
        if (night > 0)
        {
            var crater = Color.FromArgb((int)(216 * night), Rgb(0x929EB8));
            d.Dot(x - 3.6f, 14.5f, 3.2f * night, crater);
            d.Dot(x + 1.6f, 8.3f, 2.25f * night, crater);
            d.Dot(x + 4.1f, 17.2f, 1.7f * night, crater);
        }
        g.Restore(state);
    }

    private static void Compact(DashCanvas d, float night)
    {
        var saved = d.G.Save();
        var bounds = DashboardLayout.CompactSwitch;
        d.G.TranslateTransform(bounds.X + 5, bounds.Y + 5);
        var track = new RectangleF(0, 0, 44, 22);
        using var path = DetailsCardChrome.CreateRoundedPath(track, 11);
        using var sky = new LinearGradientBrush(track, Mix(0x95BAD6, 0x253851, night),
            Mix(0xC5DCE5, 0x4A607C, night), 90f);
        d.G.FillPath(sky, path);
        d.G.SetClip(path, CombineMode.Intersect);
        var cloud = Color.FromArgb((int)(255 * (1 - night)), Rgb(0xF6F9FA));
        d.Dot(27, 22, 6, cloud);
        d.Dot(34, 19, 6, cloud);
        d.Dot(40, 21, 6, cloud);
        d.Dot(46, 16, 6, cloud);
        var star = Color.FromArgb((int)(245 * night), Rgb(0xF7F5EC));
        d.Dot(11, 8, 1, star);
        d.Dot(18, 14, .8f, star);
        d.Dot(21, 6, .75f, star);
        d.Dot(7, 15, .65f, star);
        d.Dot(11 + 22 * night, 11, 8, Mix(0xFFDA84, 0xEFF2EA, night));
        d.G.Restore(saved);
    }

    private static Color Mix(int day, int night, float amount)
    {
        var a = Rgb(day);
        var b = Rgb(night);
        int Blend(int from, int to) => (int)MathF.Round(from + (to - from) * amount);
        return Color.FromArgb(Blend(a.R, b.R), Blend(a.G, b.G), Blend(a.B, b.B));
    }
}
