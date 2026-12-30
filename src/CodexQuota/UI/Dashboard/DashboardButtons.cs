using System.Drawing.Drawing2D;
using CodexQuota.SystemIntegration;
using static CodexQuota.UI.Dashboard.DashboardColors;

namespace CodexQuota.UI.Dashboard;

internal static partial class DashboardRenderer
{
    internal static void DrawButton(DashCanvas d, DashTarget target, DashboardState s, bool hover,
        float rotation = 0)
    {
        var r = target.Bounds;
        var name = target.Title;
        var action = target.Action;
        var selected = target.Selected;
        var c = action is DashAction.Pin or DashAction.Close ? d.C.Header(s.Now) : d.C;
        if (s.Themed && DrawThemedButton(d, target, s, rotation)) return;
        switch (action)
        {
            case DashAction.Overview or DashAction.Account or DashAction.Device:
                d.Label(name, r.X, r.Y - 2, r.Width, r.Height, 14, selected ? c.Accent :
                    hover ? c.Primary : c.Text, selected || hover, Center);
                if (selected)
                    d.Round(new(r.X + r.Width / 2 - 32, r.Bottom - 2, 64, 3), 1.5f, c.Quota);
                return;
            case >= DashAction.ModelFirst and <= DashAction.ModelThird:
                return; // The row supplies its own value, bar and selection treatment.
            case DashAction.Refresh:
                d.Round(r, 10, hover ? c.Hover : c.Panel, c.Line);
                RefreshIconRenderer.Draw(d.G, new(r.X + 12, r.Y + 7, 18, 18),
                    s.Busy ? c.Accent : c.Text, rotation);
                d.Label(s.Busy ? "同步中" : name, r.X + 31, r.Y, 47, r.Height, 12,
                    s.Busy ? c.Accent : c.Primary, true, Center);
                return;
            case DashAction.SignIn or DashAction.LocalRetry:
                d.Round(r, 9, hover ? c.Hover : c.Soft);
                d.Label(name, r.X, r.Y, r.Width, r.Height, 13, c.Primary, true, Center);
                return;
            case DashAction.Theme:
                DayNightSwitch.Draw(d, c.Dark ? 1 : 0);
                return;
            case DashAction.Close or DashAction.Pin
                or DashAction.NextModels or DashAction.PreviousModels:
                if (hover || selected) d.Round(r, 8, hover ? c.Hover : c.Soft);
                Glyph(d, r, action, selected ? c.Accent : c.Text);
                return;
            default:
                var token = action >= DashAction.CloudWeek;
                if (selected || hover)
                    d.Round(r, 7, selected ? (token ? c.Token : c.Accent) : c.Soft);
                var fg = selected ? c.Dark ? c.Canvas : Color.White : hover ? c.Primary : c.Text;
                d.Label(name, r.X, r.Y, r.Width, r.Height, 12, fg, selected, Center);
                return;
        }
    }

    private static bool DrawThemedButton(DashCanvas d, DashTarget t, DashboardState s, float rotation)
    {
        var c = d.C;
        var r = t.Bounds;
        var dial = s.PanelTheme == PanelTheme.Dial;
        var ridge = s.PanelTheme == PanelTheme.Ridge;
        var x = r.X + r.Width / 2;
        var y = r.Y + r.Height / 2;
        switch (t.Action)
        {
            case DashAction.Overview or DashAction.Account or DashAction.Device:
                if (t.Selected)
                {
                    if (dial || ridge)
                    {
                        var length = dial ? 52 : 28;
                        d.Round(new(x - length / 2, r.Bottom - 2, length, 2), 1, dial ? c.Primary : c.Accent);
                    }
                    else d.Round(r, 8, c.Canvas, c.Line);
                }
                d.Label(t.Title, r.X, r.Y + (dial ? -2 : ridge ? 1 : 0), r.Width, r.Height, 13,
                    !t.Selected ? c.Muted : ridge ? c.Accent : c.Primary, t.Selected, Center);
                return true;
            case >= DashAction.FiveHours and <= DashAction.LocalToday:
                if (t.Selected) d.Round(r, 7, dial ? c.Primary : c.Soft);
                d.Label(t.Title, r.X, r.Y, r.Width, r.Height, 12,
                    !t.Selected ? c.Muted : dial ? c.Canvas : c.Accent, t.Selected, Center);
                return true;
            case DashAction.Playback:
                using (var pen = new Pen(c.Muted, 1.15f))
                    d.G.DrawEllipse(pen, r.X + 3, y - 6, 12, 12);
                if (s.ScenePaused)
                {
                    using var fill = new SolidBrush(c.Muted);
                    d.G.FillPolygon(fill, new PointF[] { new(r.X + 7, y - 3), new(r.X + 12, y), new(r.X + 7, y + 3) });
                }
                else
                {
                    d.Line(c.Muted, r.X + 7.5f, y - 2, r.X + 7.5f, y + 2, 1.4f);
                    d.Line(c.Muted, r.X + 10.5f, y - 2, r.X + 10.5f, y + 2, 1.4f);
                }
                d.Label(t.Title, r.X + 21, r.Y, 32, r.Height, 12, c.Muted);
                return true;
            case DashAction.Refresh:
                if (s.Busy) d.Round(r, 6, c.Canvas);
                var color = s.Busy ? c.Accent : c.Primary;
                var left = r.X + (s.Busy ? 0 : 9);
                RefreshIconRenderer.Draw(d.G, new(left, y - 8, 16, 16), color, rotation);
                d.Label(s.Busy ? "同步中" : t.Title, left + 21, r.Y, 40, r.Height, 12, color);
                return true;
            default:
                return false;
        }
    }

    private static void Glyph(DashCanvas d, Rectangle r, DashAction action, Color color)
    {
        using var pen = new Pen(color, 1.55f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        var g = d.G;
        var saved = g.Save();
        g.TranslateTransform(r.X + r.Width / 2f, r.Y + r.Height / 2f);
        switch (action)
        {
            case DashAction.Close:
                g.DrawLine(pen, -5, -5, 5, 5);
                g.DrawLine(pen, -5, 5, 5, -5);
                break;
            case DashAction.Pin:
                g.RotateTransform(36);
                g.DrawLine(pen, -4, -7, 4, -7);
                g.DrawLines(pen, new Point[] { new(-3, -7), new(-3, -2), new(-6, 2), new(6, 2), new(3, -2), new(3, -7) });
                g.DrawLine(pen, 0, 2, 0, 8);
                break;
            default:
                var dx = action == DashAction.PreviousModels ? 1 : -1;
                g.DrawLine(pen, 2 * dx, -4, -2 * dx, 0);
                g.DrawLine(pen, -2 * dx, 0, 2 * dx, 4);
                break;
        }
        g.Restore(saved);
    }
}
