using System.Drawing.Drawing2D;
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
        var c = d.C;
        switch (action)
        {
            case DashAction.Overview or DashAction.Account or DashAction.Device:
                d.Label(name, r.X, r.Y - 2, r.Width, r.Height, 14, selected ? c.Accent :
                    hover ? c.Primary : c.Text, selected || hover, Center);
                if (selected)
                    d.Round(new(r.X + 27, r.Bottom - 2, r.Width - 54, 3), 1.5f, c.Quota);
                return;
            case >= DashAction.ModelFirst and <= DashAction.ModelThird:
                return; // The row supplies its own value, bar and selection treatment.
            case DashAction.Refresh:
                d.Round(r, 10, hover ? c.Hover : c.Panel, c.Line);
                RefreshIconRenderer.Draw(d.G, new(r.X + 12, r.Y + 7, 18, 18),
                    s.Refreshing ? c.Accent : c.Text, rotation);
                d.Label(s.Refreshing ? "同步中" : name, r.X + 31, r.Y, 47, r.Height, 12,
                    s.Refreshing ? c.Accent : c.Primary, true, Center);
                return;
            case DashAction.SignIn or DashAction.LocalRetry:
                d.Round(r, 9, hover ? c.Hover : c.Soft);
                d.Label(name, r.X, r.Y, r.Width, r.Height, 13, c.Primary, true, Center);
                return;
            case DashAction.Close or DashAction.Pin or DashAction.Theme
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
            case DashAction.Theme when d.C.Dark:
                g.DrawEllipse(pen, -4, -4, 8, 8);
                for (int i = 0; i < 8; i++)
                {
                    g.DrawLine(pen, 6.5f, 0, 8, 0);
                    g.RotateTransform(45);
                }
                break;
            case DashAction.Theme:
                g.DrawBezier(pen, -1, -7, -12, -5, -5, 13, 7, 3);
                g.DrawBezier(pen, 7, 3, 0, 5, -4, -2, -1, -7);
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
