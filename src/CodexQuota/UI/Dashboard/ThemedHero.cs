using System.Drawing.Drawing2D;
using CodexQuota.SystemIntegration;
using static CodexQuota.UI.Dashboard.DashboardColors;

namespace CodexQuota.UI.Dashboard;

internal static partial class DashboardRenderer
{
    // Align the suffix to the ink baseline at every DPI, including three digit percentages.
    internal static void Figure(DashCanvas d, string number, string unit, float x, float y,
        float width, float size, Color color, bool centered = false)
    {
        using var face = new Font("Segoe UI Semibold", size, GraphicsUnit.Pixel);
        using var format = StringFormat.GenericTypographic;
        using var digits = new GraphicsPath();
        digits.AddString(number, face.FontFamily, 0, size, PointF.Empty, format);
        var box = digits.GetBounds();
        if (unit.Length > 0)
        {
            using var suffix = new GraphicsPath();
            using var regular = new FontFamily("Segoe UI");
            suffix.AddString(unit, regular, 0, size * (unit == "%" ? .48f : .61f), PointF.Empty, format);
            var bounds = suffix.GetBounds();
            using var move = new Matrix();
            move.Translate(box.Right + size * .058f - bounds.Left, box.Bottom - bounds.Bottom);
            suffix.Transform(move);
            digits.AddPath(suffix, false);
        }
        var all = digits.GetBounds();
        var fit = Math.Min(1, width / Math.Max(1, all.Width));
        var state = d.G.Save();
        d.G.TranslateTransform(x - (centered ? all.Width * fit / 2 : 0), y);
        d.G.ScaleTransform(fit, fit);
        d.G.TranslateTransform(-all.X, -box.Top - box.Height / 2);
        using var ink = new SolidBrush(color);
        d.G.FillPath(ink, digits);
        d.G.Restore(state);
    }

    // At twilight the horizon behind the numbers stays bright after the top of the sky dims.
    private static (Color Ink, Color Text) ReadoutColors(DashCanvas d, DashboardState s)
    {
        if (s.PanelTheme == PanelTheme.Tide) return (Color.White, Rgb(0xE2F1FA));
        if (s.PanelTheme != PanelTheme.Ridge) return (d.C.Primary, d.C.Text);
        var night = LandscapeLight.At(s.Now).Night;
        return night switch
        {
            < .27f => (Rgb(0x192D2B), Rgb(0x354A47)),
            < .62f => (Rgb(0x0F2027), Rgb(0x18282D)),
            < .74f => (Color.White, Rgb(0x101C21)),
            _ => (Color.White, Rgb(0xF0F7FB))
        };
    }

    private static void ThemedQuota(DashCanvas d, DashboardLayout layout, DashboardState s)
    {
        var dial = s.PanelTheme == PanelTheme.Dial;
        var ridge = s.PanelTheme == PanelTheme.Ridge;
        var (ink, text) = ReadoutColors(d, s);
        var q = s.Snapshot;
        if (q == null)
        {
            var left = ridge ? 22 : dial ? 205 : 40;
            var top = ridge ? 71 : dial ? 136 : 126;
            var max = dial ? 192 : 229;
            if (dial) PanelDial.Quota(d, layout.Hero, null);
            d.Label(s.GeminiIssue?.Title() ?? "正在等待额度", left, top, max, 27, 17, ink, true);
            d.Label(s.IsGemini ? s.GeminiIssue?.Hint() ?? "正在读取 Antigravity 额度" : "请确认本机 Codex 已登录",
                left, top + 27, max, 21, 12, text);
            return;
        }

        var window = DetailsViewModel.Create(q, s.Status, TimeZoneInfo.Local, s.Interval, s.Provider).PrimaryWindowName;
        if (!window.EndsWith("额度", StringComparison.Ordinal)) window += "额度";
        var percent = q.RemainingPercent;
        if (dial)
            PanelDial.Quota(d, layout.Hero, percent);
        else if (ridge)
        {
            d.Label("剩余" + window, 22, 68, 138, 23, 13, ink);
            Figure(d, percent.ToString(), "%", 23, 128, 111, 65, ink);
        }
        else
        {
            // WaterDigits is drawn on the moving layer, underneath the static readout.
            d.Label("剩余" + window, 26, 181, 132, 23, 12.5f, ink, true, Center);
        }

        var x = dial ? 246 : ridge ? 151 : 167;
        var y = dial ? 136 : ridge ? 68 : 124;
        d.Label(dial ? $"距{window}重置" : "距离重置", x, y, dial ? 142 : 124, 23, 13,
            dial ? text : ink, s.PanelTheme == PanelTheme.Tide);
        if (q.ResetsAt is not { } deadline)
        {
            d.Label("重置时间待同步", x, y + 28, 154, 30, 16, ink, true);
            return;
        }
        var countdown = DashText.Countdown(deadline, s.Now);
        var cursor = (float)x;
        foreach (var part in countdown.Split(' '))
        {
            var digit = char.IsDigit(part[0]);
            var size = digit ? 23 : 13;
            var w = d.LabelWidth(part, size, digit);
            d.Label(part, cursor, y + (digit ? 26 : 32), w + 6, 30, size, ink,
                digit || s.PanelTheme == PanelTheme.Tide, latin: digit);
            cursor += w + (digit ? 2 : 7);
        }
        var cy = y + 70;
        using var clock = new Pen(text, 1.15f);
        d.G.DrawEllipse(clock, x + 1, cy - 5, 10, 10);
        d.Line(text, x + 6, cy - 3, x + 6, cy, 1.1f);
        d.Line(text, x + 6, cy, x + 8, cy + 1, 1.1f);
        d.Label($"{deadline.LocalDateTime:MM/dd  HH:mm}", x + 18, cy - 11, 116, 22, 12, text, latin: true);
    }

    private static void ThemedTotal(DashCanvas d, DashboardLayout layout, DashboardState s)
    {
        var dial = s.PanelTheme == PanelTheme.Dial;
        var tide = s.PanelTheme == PanelTheme.Tide;
        var account = s.Page == DashPage.Account;
        var plot = account ? s.CloudPlot : s.LocalPlot;
        var amount = account ? s.Cloud.Days.Count == 0 ? "—" : DashText.Compact(s.Cloud.Total)
            : Amount(s.DisplayedTotals?.Total);
        var title = account ? "账号 Token" : s.SelectedModel?.Model ?? "本机 Token";
        var span = plot.Points.Count > 0 ? $"{plot.Points[0].Stamp} – {plot.Points[^1].Stamp}" : "";
        if (!account && s.Device is { HasDailyBuckets: false } report && plot.Points.Count > 0)
            span = $"{plot.Points[0].Stamp} – {report.AsOf:HH:mm}";
        if (!account && s.SelectedDay is { } day) span = day.Bucket.Start.ToString("MM/dd");

        var x = tide ? 40 : 22;
        var y = dial ? 124 : tide ? 125 : 68;
        var (ink, text) = ReadoutColors(d, s);
        var titleWidth = Math.Min(dial ? 205 : 155, d.LabelWidth(title, 13, tide) + 2);
        d.Label(title, x, y, titleWidth, 23, 13, ink, tide);
        if (dial)
        {
            d.Label(span, x, 210, 209, 23, 12.5f, d.C.Muted, latin: true);
            PanelDial.Tokens(d, layout.TokenDial, s);
        }
        else if (span.Length > 0)
        {
            var at = x + titleWidth + 10;
            d.Line(Color.FromArgb(95, text), at, y + 7, at, y + 16);
            d.Label(span, at + 10, y, 115, 23, 12, text, latin: true);
        }
        var unit = char.IsLetter(amount[^1]) ? amount[^1..] : "";
        Figure(d, amount[..(amount.Length - unit.Length)], unit, x, dial ? 181 : tide ? 177 : 124, 206,
            tide ? 49 : 54, ink);
    }
}
