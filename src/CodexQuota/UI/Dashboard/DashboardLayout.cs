using CodexQuota.SystemIntegration;

namespace CodexQuota.UI.Dashboard;

internal sealed record DashTarget(DashAction Action, Rectangle Bounds, string Title, bool Selected = false);
internal sealed record PlotRegion(PlotKind Kind, Rectangle Card, Rectangle Bounds, int HeaderOffset = 6);

internal readonly record struct PopupFit(Rectangle Bounds, float Scale)
{
    internal static PopupFit For(Rectangle work, int dpi, int height)
    {
        var margin = Math.Min(12 * Math.Max(dpi, 96) / 96, Math.Min(work.Width, work.Height) / 10);
        var scale = Math.Min(Math.Max(96, dpi) / 96f,
            Math.Min((work.Width - 2 * margin) / (float)DashboardLayout.Width,
                (work.Height - 2 * margin) / (float)height));
        var size = new Size((int)Math.Round(DashboardLayout.Width * scale), (int)Math.Round(height * scale));
        return new(new(work.Right - size.Width - margin, work.Bottom - size.Height - margin, size.Width, size.Height), scale);
    }
}

internal sealed partial class DashboardLayout
{
    internal const int Width = 400;
    internal static readonly Rectangle ThemeBounds = new(246, 10, 68, 32);
    internal int Height { get; private set; }
    internal Rectangle Hero { get; private set; }
    internal Rectangle Extras { get; private set; }
    internal Rectangle Stats { get; private set; }
    internal Rectangle Models { get; private set; }
    internal Rectangle Footer => new(0, Height - 48, Width, 48);
    internal IReadOnlyList<DashTarget> Targets => _targets;
    internal IReadOnlyList<PlotRegion> Plots => _plots;
    private readonly List<DashTarget> _targets = [];
    private readonly List<PlotRegion> _plots = [];

    internal bool Has(DashAction action) => _targets.Any(x => x.Action == action);
    internal DashTarget? Hit(Point point) => _targets.Find(x => x.Bounds.Contains(point));

    internal static DashboardLayout Build(DashboardState state)
    {
        var layout = new DashboardLayout();
        if (state.Themed)
        {
            layout.BuildTheme(state);
            return layout;
        }
        layout.Header(state);
        // Keep the tab strip and footer anchored. Extra height belongs to the plots,
        // not to blank space; a deliberately compact overview can still collapse.
        var extra = ExtrasHeight(state);
        var natural = 601 + (state.Snapshot?.SecondaryWindow == null ? 0 : 56) + (extra == 0 ? 0 : extra + 6);
        var target = Math.Max(687, natural);
        var end = state.Page switch
        {
            DashPage.Account => layout.Account(state, target),
            DashPage.Device => layout.Device(state, target),
            _ => layout.Overview(state, state.QuotaVisible && state.ShowCloud ? target - natural : 0)
        };
        layout.Height = end + 48;
        layout.Button(DashAction.Refresh, 298, end + 8, 84, 32, "刷新");
        return layout;
    }

    private void Header(DashboardState s)
    {
        _targets.Add(new(DashAction.Theme, ThemeBounds, "切换深浅主题"));
        Button(DashAction.Pin, 318, 10, 32, 32, s.Pinned ? "取消固定" : "固定面板", s.Pinned);
        Button(DashAction.Close, 354, 10, 32, 32, "关闭");
        if (s.IsGemini)
        {
            Button(DashAction.Overview, 16, 51, 184, 36, "额度概览", s.Page == DashPage.Overview);
            Button(DashAction.Device, 200, 51, 184, 36, "本机分析", s.Page == DashPage.Device);
            return;
        }
        Button(DashAction.Overview, 14, 51, 118, 36, "额度概览", s.Page == DashPage.Overview);
        Button(DashAction.Account, 141, 51, 118, 36, "账号统计", s.Page == DashPage.Account);
        Button(DashAction.Device, 268, 51, 118, 36, "本机分析", s.Page == DashPage.Device);
    }

    internal static int BenefitRowHeight(DashboardState s) => s.Themed ? 26 : 30;

    private static int ExtrasHeight(DashboardState s) =>
        BenefitRowHeight(s) * ((s.HasVoucher || s.ExpiredBatch ? 1 : 0) + (s.Snapshot?.Benefits?.CreditBalance > 0 ? 1 : 0) +
            (s.RecentContext != null ? 1 : 0) + (s.ShowGeminiCredits ? 1 : 0));

    internal static Size OverviewSize(bool dual) => new(Width - 32, dual ? 186 : 130);

    private int Overview(DashboardState s, int padding)
    {
        var y = 101;
        Hero = new(new Point(16, y), OverviewSize(s.Snapshot?.SecondaryWindow != null));
        if (!s.IsGemini && s.Snapshot is null)
            Button(DashAction.SignIn, 162, y + 80, 120, 30, "登录 Codex");
        y = Hero.Bottom;
        if (s.HasExtras)
        {
            Extras = new(16, y + 6, Width - 32, ExtrasHeight(s));
            y = Extras.Bottom;
        }
        if (s.QuotaVisible)
        {
            y += 10;
            if (s.Selection.CanSwitch)
            {
                var weekly = s.Selection.WindowDurationMinutes == QuotaHistoryWindowSelector.WeeklyDurationMinutes;
                Button(DashAction.FiveHours, 128, y + 8, 56, 26, "5 小时", !weekly);
                Button(DashAction.Weekly, 186, y + 8, 38, 26, "周", weekly);
            }
            Row(DashAction.QuotaHour, ["1h", "6h", "24h", "7天", "30天", "今日"],
                s.QuotaRange == QuotaHistoryRange.Today ? 5 : (int)s.QuotaRange - 1,
                new(30, y + 41, Width - 60, 26));
            y = AddPlot(PlotKind.Quota, y, 170 + padding / 2, 80);
        }
        if (s.ShowCloud)
        {
            y += 10;
            CloudRanges(s, y);
            y = AddPlot(PlotKind.Account, y, 126 + padding - padding / 2, 49);
        }
        return y + 6;
    }

    private int Account(DashboardState s, int target)
    {
        Hero = new(16, 101, Width - 32, 108);
        var y = Hero.Bottom + 10;
        CloudRanges(s, y);
        y = AddPlot(PlotKind.Account, y, target - 496, 52);
        Stats = new(16, y + 10, Width - 32, 211);
        return Stats.Bottom + 8;
    }

    private int Device(DashboardState s, int target)
    {
        Hero = new(16, 101, Width - 32, 108);
        Row(DashAction.LocalHour, ["1 小时", "6 小时", "24 小时", "7 天", "30 天", "今日"],
            (int)s.LocalRange, new(30, Hero.Top + 69, Width - 60, 27));
        var y = AddPlot(PlotKind.Device, Hero.Bottom + 10, target - 540, 45);
        Stats = new(16, y + 10, Width - 32, 112);
        Models = new(16, Stats.Bottom + 10, Width - 32, 132);
        ModelButtons(s);
        return Models.Bottom + 9;
    }

    private void ModelButtons(DashboardState s)
    {
        if (s.DeviceState == LoadState.Failed)
            Button(DashAction.LocalRetry, 152, Models.Top + 59, 96, 32, "重新读取");
        var rows = s.ModelRows;
        var date = s.SelectedDay is { } day ? $"{day.Bucket.Start:MM/dd} · " : "";
        for (var i = 0; i < 3 && s.ModelOffset + i < rows.Count; i++)
        {
            var row = rows[s.ModelOffset + i];
            var active = row.Model == s.SelectedModel?.Model;
            var r = ModelRow(i);
            Button(DashAction.ModelFirst + i, r.X, r.Y, r.Width, r.Height,
                $"{date}{row.Model} · {s.ModelTotals(row).Total:N0} Token · {(active ? "取消筛选" : "查看明细")}", active);
        }
        if (s.ShowModelPages)
        {
            Button(DashAction.PreviousModels, 306, Models.Top + 4, 28, 28, "上一页");
            Button(DashAction.NextModels, 340, Models.Top + 4, 28, 28, "下一页");
        }
    }

    internal Rectangle ModelRow(int index) => Body.IsEmpty
        ? new(24, Models.Top + 33 + index * 30, 352, 28)
        : new(Body.Left - 6, Models.Top + 32 + index * 28, Body.Width + 12, 28);

    private void CloudRanges(DashboardState s, int y) =>
        Row(DashAction.CloudWeek, ["7天", "30天", "90天"], (int)s.CloudRange, new(217, y + 8, 153, 27));

    private void Row(DashAction first, string[] labels, int selected, Rectangle bounds)
    {
        for (var i = 0; i < labels.Length; i++)
        {
            var x = bounds.X + bounds.Width * i / labels.Length;
            var right = bounds.X + bounds.Width * (i + 1) / labels.Length;
            Button(first + i, x, bounds.Y, right - x - 2, bounds.Height, labels[i], selected == i);
        }
    }

    private int AddPlot(PlotKind kind, int y, int height, int top)
    {
        _plots.Add(new(kind, new(16, y, Width - 32, height), new(34, y + top, Width - 114, height - top - 27)));
        return y + height;
    }

    private void Button(DashAction action, int x, int y, int w, int h, string title, bool selected = false) =>
        _targets.Add(new(action, new(x, y, w, h), title, selected));
}
