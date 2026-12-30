using System.Drawing.Drawing2D;
using CodexQuota.SystemIntegration;

namespace CodexQuota.UI.Dashboard;

internal static partial class DashboardRenderer
{
    private static void ThemedPage(DashCanvas d, DashboardLayout layout, DashboardState s, bool deferCover)
    {
        var c = d.C;
        var body = layout.Body;
        if (s.HasLandscape)
        {
            var ridge = s.PanelTheme == PanelTheme.Ridge;
            if (deferCover)
            {
                var saved = d.G.Save();
                d.G.CompositingMode = CompositingMode.SourceCopy;
                d.G.FillRectangle(Brushes.Transparent, layout.Hero);
                d.G.Restore(saved);
            }
            else
            {
                using var landscape = PanelLandscape.Create(c, layout.Hero.Size, d.Scale);
                landscape.Draw(d, layout.Hero, s, 0);
            }
            if (ridge) d.Line(c.Line, 23, body.Top - 1, 377, body.Top - 1, 1 / d.Scale);
            else
            {
                // Opaque corners above the moving image keep the same anti-aliased edge
                // in the preview, ordinary frames and captured page transitions.
                using var corners = DetailsCardChrome.CreateRoundedPath(layout.Hero, 15);
                corners.AddRectangle(Rectangle.Inflate(layout.Hero, 2, 2));
                using var surface = new SolidBrush(c.Canvas);
                d.G.FillPath(surface, corners);
                d.Round(new(16, 55, 368, 36), 10, c.Hover);
            }
            d.Line(c.Line, body.Left, layout.Footer.Top + 2, body.Right, layout.Footer.Top + 2, 1 / d.Scale);
        }
        else d.Round(new(16, body.Top, 368, body.Height), 14, c.Canvas, c.Line);

        ThemedHeader(d, s);
        if (s.Page == DashPage.Overview)
        {
            ThemedQuota(d, layout, s);
            if (s.Snapshot?.SecondaryWindow is { } window)
            {
                var row = layout.Secondary;
                var secondary = DetailsViewModel.Create(s.Snapshot, s.Status, TimeZoneInfo.Local, s.Interval, s.Provider).SecondaryWindow!;
                d.Label($"{secondary.Name}剩余  {secondary.RemainingText}", row.Left, row.Top, 135, row.Height, 12, c.Primary, true);
                d.Track(new(row.Left + 135, row.Top + 14, row.Width - 268, 4), secondary.RemainingPercent / 100d, c.Line, c.Quota);
                d.Label(window.ResetsAt is { } reset ? $"{reset.LocalDateTime:MM/dd HH:mm}  重置" : "重置时间待同步",
                    row.Right - 133, row.Top, 133, row.Height, 12, c.Text, false, Right);
            }
            if (s.HasExtras) Benefits(d, layout.Extras, s);
            if (layout.Plots.Count == 0)
            {
                var message = s.ShowQuota && s.IsGemini ? "获取额度后将在这里显示曲线" : "可在托盘右键菜单的「概览图表」中开启图表";
                d.Label(message, body.Left, body.Top + body.Height / 2, body.Width, 32, 13, c.Muted, align: Center);
            }
        }
        else
        {
            ThemedTotal(d, layout, s);
            ThemedStats(d, layout.Stats, s);
            Rule(layout.Stats.Top);
            if (s.Page == DashPage.Device)
            {
                Rule(layout.Models.Top);
                Models(d, layout, s);
            }
        }
        foreach (var plot in layout.Plots)
            if (plot.Card.Top > body.Top) Rule(plot.Card.Top);
        void Rule(int y) => d.Line(c.Line, body.Left, y, body.Right, y, 1 / d.Scale);
    }

    private static void ThemedHeader(DashCanvas d, DashboardState s)
    {
        var c = d.C.Header(s.Now);
        d.Round(new(22, 15, 24, 24), 6.5f, c.Primary);
        if (s.IsGemini)
        {
            using var star = new GraphicsPath();
            star.AddBezier(34, 18, 35, 24, 37, 26, 43, 27);
            star.AddBezier(43, 27, 37, 28, 35, 30, 34, 36);
            star.AddBezier(34, 36, 33, 30, 31, 28, 25, 27);
            star.AddBezier(25, 27, 31, 26, 33, 24, 34, 18);
            using var brush = new SolidBrush(c.Canvas);
            d.G.FillPath(brush, star);
        }
        else
        {
            d.Line(c.Canvas, 28, 22.5f, 32.5f, 27, 1.5f);
            d.Line(c.Canvas, 32.5f, 27, 28, 31.5f, 1.5f);
            d.Line(c.Canvas, 35, 31, 40, 31, 1.5f);
        }
        d.Label(s.IsGemini ? "Gemini" : "Codex", 55, 10, 72, 33, 18, c.Primary, true, latin: true);
        var tier = s.Snapshot?.Benefits?.PlanName ?? (s.ShowGeminiCredits ? s.Credits?.Plan : null)
            ?? (s.IsGemini ? "Antigravity" : null);
        if (string.IsNullOrWhiteSpace(tier)) return;
        var x = s.IsGemini ? 130 : 119;
        d.Line(Color.FromArgb(100, c.Muted), x, 22, x, 33, 1 / d.Scale);
        d.Label(tier, x + 10, 13, 247 - x, 30, 12, s.PanelTheme == PanelTheme.Ridge ? c.Primary : c.Text, latin: true);
    }

    private static void ThemedStats(DashCanvas d, Rectangle r, DashboardState s)
    {
        void Cell(int row, int col, string label, string value)
        {
            var x = r.Left + col * (r.Width / 2 + 6);
            var y = r.Top + 6 + row * (s.Page == DashPage.Account ? 44 : 46);
            d.Label(label, x, y, 162, 18, 12, d.C.Muted);
            d.Label(value, x, y + 16, 162, 23, 16, d.C.Primary, true);
        }
        if (s.Page == DashPage.Device)
        {
            var totals = s.DisplayedTotals;
            Cell(0, 0, "输入 Token", Amount(totals?.Input));
            Cell(0, 1, "输出 Token", Amount(totals?.Output));
            Cell(1, 0, totals?.CacheHitPercent is { } hit ? $"其中缓存 · {hit:0.#}%" : "其中缓存",
                Amount(totals?.MissingCache == true ? null : totals?.CachedInput));
            Cell(1, 1, "其中推理", Amount(totals?.MissingReasoning == true ? null : totals?.Reasoning));
            return;
        }
        var summary = s.Summary;
        var peak = s.Cloud.Peak is { Tokens: > 0 } p ? p : null;
        var days = s.Cloud.Days.Count;
        Cell(0, 0, "活跃天数", days == 0 ? "—" : $"{s.Cloud.ActiveDays} / {days} 天");
        Cell(0, 1, peak == null ? "区间峰值" : $"区间峰值 · {peak.StartDate:MM/dd}", Amount(peak?.Tokens));
        Cell(1, 0, "日均用量", days == 0 ? "—" : DashText.Compact(s.Cloud.Total / days));
        Cell(1, 1, "历史单日峰值", Amount(summary?.PeakDailyTokens));
        Cell(2, 0, "累计 Token", Amount(summary?.LifetimeTokens));
        Cell(2, 1, "最长单次运行", Elapsed(summary?.LongestRunningTurnSeconds));
        Cell(3, 0, "当前连续使用", Days(summary?.CurrentStreakDays));
        Cell(3, 1, "最长连续使用", Days(summary?.LongestStreakDays));
    }
}
