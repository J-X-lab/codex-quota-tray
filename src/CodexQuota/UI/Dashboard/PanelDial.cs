using System.Drawing.Drawing2D;
using CodexQuota.Domain;
using static CodexQuota.UI.Dashboard.DashboardColors;

namespace CodexQuota.UI.Dashboard;

internal static class PanelDial
{
    internal static void Quota(DashCanvas d, Rectangle hero, int? percent)
    {
        const int x = 128, radius = 63;
        var y = hero.Top + hero.Height / 2;
        var neutral = Rgb(d.C.Dark ? 0x484842 : 0xDCDAD0);
        using var tick = new Pen(neutral) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (var i = 0; i < 100; i++)
        {
            var major = i % 5 == 0;
            tick.Width = major ? 2.1f : 1.57f;
            tick.Color = i < percent ? d.C.Quota : neutral;
            Mark(d.G, tick, x, y, (i + .5f) * MathF.Tau / 100, radius - (major ? 11.6f : 7.1f), radius);
        }
        DashboardRenderer.Figure(d, percent?.ToString() ?? "—", percent == null ? "" : "%",
            x, y - 10, 85, percent == 100 ? 32 : 37, d.C.Primary, centered: true);
        d.Label("可用", x - 40, y + 10, 80, 22, 12, d.C.Muted, align: StringAlignment.Center);
    }

    // Polar hit testing shares the actual chart's order. The top is the start of bucket zero.
    internal static int BucketAt(Rectangle dial, Point point, int count)
    {
        if (count == 0 || !dial.Contains(point)) return -1;
        var dx = (point.X - dial.X) / (float)dial.Width - .5f;
        var dy = (point.Y - dial.Y) / (float)dial.Height - .5f;
        if (dx * dx + dy * dy is < .055f or > .25f) return -1;
        var turns = MathF.Atan2(dx, -dy) / MathF.Tau;
        return Math.Min(count - 1, (int)((turns < 0 ? turns + 1 : turns) * count));
    }

    internal static string BucketLabel(DashboardState s, int index)
    {
        var today = DateOnly.FromDateTime(BeijingTime.StartOfDay(s.Now).Date);
        if (s.Page == DashPage.Account)
        {
            var p = s.CloudPlot.Points[index];
            return p.Key == today.DayNumber ? "今日" : p.Stamp;
        }
        if (s.Device is { HasDailyBuckets: true } local && DateOnly.FromDateTime(local.Buckets[index].Start.Date) == today)
            return "今日";
        return s.LocalPlot.Points[index].Stamp;
    }

    internal static void Tokens(DashCanvas d, Rectangle dial, DashboardState s, int? inspected = null)
    {
        var data = s.Page == DashPage.Account ? s.CloudPlot : s.LocalPlot;
        var n = data.Points.Count;
        var x = dial.X + dial.Width / 2;
        var y = dial.Y + dial.Height / 2;
        var r = dial.Width * .297f;
        if (inspected != null)
        {
            using var surface = new SolidBrush(d.C.Canvas);
            d.G.FillRectangle(surface, dial);
        }
        var selected = inspected ?? (s.Page == DashPage.Device ? s.SelectedDay?.Index : null) ?? n - 1;
        var marker = d.C.Dark ? Rgb(0xEFBD87) : Rgb(0x9F5523);
        var neutral = Rgb(d.C.Dark ? 0xC9C1AE : 0x9A907E);
        using var tick = new Pen(neutral) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        var count = n == 0 ? 30 : n;
        var step = MathF.Tau / count;
        // For a short range, several thin lines share a value. They always hit the same bucket.
        var strands = count < 15 ? Math.Max(1, 63 / count) : 1;
        for (var i = 0; i < count; i++)
        {
            var value = n == 0 ? 0 : data.Points[i].Value;
            var fraction = (float)(value / data.Maximum);
            var chosen = i == selected;
            var angle = (i + .5f) * step;
            var tip = r + dial.Width * (.022f + .123f * fraction);
            tick.Color = chosen ? marker : value == 0 ? Color.FromArgb(93, neutral)
                : Color.FromArgb((int)(83 + 123 * fraction), d.C.Token);
            tick.Width = Math.Clamp(102f / (count * strands), 1.45f, 3.4f) * (chosen ? 1.19f : 1);
            for (var j = 0; j < strands; j++)
            {
                var a = angle + ((j + .5f) / strands - .5f) * step * .78f;
                Mark(d.G, tick, x, y, a, r, tip);
            }
            if (chosen) d.Dot(x + MathF.Sin(angle) * 67, y - MathF.Cos(angle) * 67, 2, marker);
        }
        var label = n == 0 ? "暂无记录" : BucketLabel(s, selected);
        d.Label(label, x - 40, y - 24, 80, 20, 12, d.C.Muted, align: StringAlignment.Center);
        var amount = n == 0 ? "—" : DashText.Compact(data.Points[selected].Value);
        d.Label(amount, x - 40, y - 6, 80, 26, amount.Length > 6 ? 15 : 16, marker, true, StringAlignment.Center, true);
    }

    private static void Mark(Graphics g, Pen tick, float x, float y, float angle, float inner, float outer)
    {
        var dx = MathF.Sin(angle);
        var dy = -MathF.Cos(angle);
        g.DrawLine(tick, x + inner * dx, y + inner * dy, x + outer * dx, y + outer * dy);
    }
}
