using CodexQuota.Analytics;

namespace CodexQuota.UI.Dashboard;

internal sealed record ChartProbe(PlotKind Kind, int Index, bool Locked, long? Anchor = null)
{
    internal string Stamp(DashboardState state)
    {
        var stamp = state.Series(Kind).Points[Index].Stamp;
        if (Kind != PlotKind.Device || state.Device is not { HasDailyBuckets: false } report)
            return stamp;
        var end = Index + 1 < report.Buckets.Count ? report.Buckets[Index + 1].Start : report.AsOf;
        return $"{stamp}–{end:HH:mm}";
    }
}

internal static partial class DashboardRenderer
{
    internal static RectangleF ProbeBounds(PlotRegion plot) => plot.Kind switch
    {
        PlotKind.Quota => new(29, plot.Bounds.Bottom + 2, 300, 22),
        PlotKind.Account => new(29, plot.Card.Top + 4, 184, 35),
        _ => new(29, plot.Card.Top + 4, 252, 35)
    };

    private static void TokenReadout(DashCanvas d, DashboardState state, ChartProbe probe,
        RectangleF box, long count)
    {
        using var panel = new SolidBrush(d.C.Panel);
        d.G.FillRectangle(panel, box);
        var stamp = probe.Stamp(state);
        var value = DashText.TokenValue(count, probe.Locked);
        var x = box.Left + 3;
        var twoLines = value.Length > 14;
        if (twoLines)
        {
            d.Label(stamp + "  ·  Token", x, box.Top - 1, box.Width - 20, 15, 11, d.C.Text, latin: true);
            d.Label(value, x, box.Top + 13, box.Width - 5, 21, value.Length > 21 ? 12 : 14, d.C.Token, true, latin: true);
        }
        else
        {
            var timeWidth = stamp.Length > 5 ? 91 : 47;
            d.Label(stamp, x, box.Top, timeWidth, box.Height, 13, d.C.Text, latin: true);
            d.Label(value + (probe.Locked ? "" : " Token"), x + timeWidth, box.Top,
                box.Width - timeWidth - 15, box.Height, value.Length > 11 ? 13 : 15, d.C.Token, true, latin: true);
        }
        if (!probe.Locked) return;
        var y = box.Top + (twoLines ? 7 : box.Height / 2);
        DrawLock(d, box.Right, y);
    }

    private static void DrawLock(DashCanvas d, float right, float y)
    {
        using var pen = new Pen(d.C.Muted, 1.4f);
        d.G.DrawArc(pen, right - 11, y - 6, 6, 9, 180, 180);
        d.Round(new(right - 13, y - 2, 10, 8), 2, d.C.Muted);
        d.Dot(right - 8, y + 1, 1, d.C.Panel);
    }

    internal static void Overlay(DashCanvas d, DashboardLayout layout, DashboardState s,
        DashAction? hover, DashAction? focus, ChartProbe? probe, float angle)
    {
        foreach (var t in layout.Targets)
        {
            if (t.Action == DashAction.Refresh && s.Busy)
                DrawButton(d, t, s, false, angle);
            if (t.Action != hover && t.Action != focus) continue;
            var rect = Rectangle.Inflate(t.Bounds, -1, -1);
            var active = t.Action == focus;
            var tint = t.Action is DashAction.Theme or DashAction.Close or DashAction.Pin
                ? d.C.Header(s.Now).Accent : t.Selected && t.Action >= DashAction.CloudWeek ? d.C.Token : d.C.Accent;
            if (t.Action == DashAction.Theme)
            {
                if (active) d.Round(rect, rect.Height / 2f, Color.Transparent, tint);
                continue;
            }
            d.Round(rect, 7, Color.FromArgb(active ? 10 : 28, tint), active ? tint : null);
        }
        if (probe == null) return;
        var plot = layout.Plots.FirstOrDefault(p => p.Kind == probe.Kind);
        var series = s.Series(probe.Kind);
        if (plot == null || (uint)probe.Index >= series.Points.Count) return;
        var p = series.Points[probe.Index];
        var r = plot.Bounds;
        var x = r.Left + r.Width * p.Position;
        var y = Y(r, series, p);
        var box = s.Themed ? ThemedProbeBounds(plot) : ProbeBounds(plot);
        if (probe.Kind != PlotKind.Quota)
        {
            if (!layout.TokenDial.IsEmpty) PanelDial.Tokens(d, layout.TokenDial, s, probe.Index);
            Column(d, r, series, p, true);
            TokenReadout(d, s, probe, box, p.Value);
            return;
        }
        d.Line(d.C.Quota, x, r.Top, x, r.Bottom, 1.3f);
        d.Dot(x, y, 5, d.C.Panel);
        d.Dot(x, y, 3.5f, d.C.Quota);
        using var panel = new SolidBrush(d.C.Panel);
        d.G.FillRectangle(panel, box);
        d.Label(p.Stamp, box.X + 5, box.Y, 112, box.Height, 12, d.C.Text, latin: true);
        d.Label($"已用 {p.Value}%", box.X + 118, box.Y, 86, box.Height, 12, d.C.Accent, true);
        if (s.Resets > 0)
            d.Label($"{s.Resets} 次重置", box.X + 197, box.Y, 76, box.Height, 11, d.C.Muted, false, Right);
        if (probe.Locked) DrawLock(d, box.Right, box.Y + box.Height / 2);
    }

    private static RectangleF ThemedProbeBounds(PlotRegion plot) => plot.Kind switch
    {
        PlotKind.Quota => new(plot.Card.Left, plot.Bounds.Bottom + 2, plot.Bounds.Right - plot.Card.Left, 22),
        PlotKind.Account => new(plot.Card.Left, plot.Card.Top + plot.HeaderOffset - 3, plot.Card.Width - 148, 35),
        _ => new(plot.Card.Left, plot.Card.Top + 1, plot.Card.Width, 33)
    };
}
