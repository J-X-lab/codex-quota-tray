using CodexQuota.Analytics;

namespace CodexQuota.UI.Dashboard;

internal static partial class DashboardRenderer
{
    private static void Account(DashCanvas d, DashboardLayout layout, DashboardState s, CoverColors cover)
    {
        var y = layout.Hero.Y;
        var cloud = s.Cloud;
        var days = cloud.Days;
        var span = days.Count == 0 ? "账号日统计" : $"{days[0].StartDate:MM/dd} – {days[^1].StartDate:MM/dd}";
        var caption = s.CloudStale ? "上次同步" : "账号统计";
        d.Label("区间 Token", 34, y + 12, 164, 22, 13, cover.Text);
        d.Label(days.Count == 0 ? "—" : DashText.Compact(cloud.Total), 32, y + 34, 210, 40, 31, cover.Primary, true, latin: true);
        d.Label(span, 34, y + 75, 165, 21, 12, cover.Text);
        d.Line(cover.Divider, 223, y + 21, 223, y + 88);
        d.Label("活跃天数", 243, y + 12, 120, 22, 13, cover.Text);
        d.Label(days.Count == 0 ? "—" : $"{cloud.ActiveDays} / {days.Count}", 241, y + 34, 128, 40, 26, cover.Accent, true, latin: true);
        d.Label(caption, 243, y + 75, 120, 21, 12, cover.Text);
        d.Panel(layout.Stats);
        var top = layout.Stats.Top;
        d.Label("账号统计", 32, top + 8, 118, 25, 14, d.C.Primary, true);
        d.Label("历史记录", 204, top + 8, 163, 25, 12, d.C.Muted, false, Right);
        var summary = s.Summary;
        Stat(d, 32, top + 40, "累计 Token", Amount(summary?.LifetimeTokens));
        Stat(d, 206, top + 40, "单日峰值", Amount(summary?.PeakDailyTokens));
        Stat(d, 32, top + 96, "当前连续使用", Days(summary?.CurrentStreakDays));
        Stat(d, 206, top + 96, "最长连续使用", Days(summary?.LongestStreakDays));
        Stat(d, 32, top + 152, "最长单次运行", Elapsed(summary?.LongestRunningTurnSeconds));
        var peak = cloud.Peak is { Tokens: > 0 } p ? p : null;
        Stat(d, 206, top + 152, peak == null ? "区间峰值" : $"区间峰值 · {peak.StartDate:MM/dd}", Amount(peak?.Tokens));
    }

    internal static string Elapsed(long? seconds) => seconds switch
    {
        null or < 0 => "—",
        < 60 => $"{seconds} 秒",
        < 3600 => $"{seconds / 60} 分 {seconds % 60} 秒",
        _ => $"{seconds / 3600} 时 {seconds / 60 % 60} 分"
    };

    private static string Amount(long? n) => n is null ? "—" : DashText.Compact(n.Value);
    private static string Days(long? n) => n is null ? "—" : $"{n} 天";

    private static void Stat(DashCanvas d, int x, int y, string label, string value)
    {
        d.Label(label, x, y, 161, 17, 12, d.C.Muted);
        d.Label(value, x - 1, y + 17, 163, 29, 18, d.C.Primary, true);
    }

    private static void Device(DashCanvas d, DashboardLayout layout, DashboardState s, CoverColors cover)
    {
        var data = s.Device;
        var model = s.SelectedModel;
        var totals = s.DisplayedTotals;
        var y = layout.Hero.Y;
        var caption = model?.Model ?? "本机 Token";
        if (s.SelectedDay is { } day) caption = $"{day.Bucket.Start:MM/dd} · {caption}";
        d.Label(caption, 34, y + 10, 193, 17, 12, model == null ? cover.Text : cover.Accent, true);
        d.Label(Amount(totals?.Total), 32, y + 24, 210, 38, 27, cover.Primary, true, latin: true);
        var unit = s.IsGemini ? "次调用" : "次响应";
        d.Label(totals is null ? "—" : $"{totals.Value.Responses:N0} {unit}", 228, y + 8, 138, 23, 13, cover.Accent, true, Right);
        var scope = s.IsGemini ? "agy 全部账号" : "本机全部账号";
        d.Label(data?.IsPartial == true ? "本机多账号 · 部分记录" : scope, 218, y + 33, 148, 21,
            12, data?.IsPartial == true ? cover.Warning : cover.Text, false, Right);
        d.Round(new(27, y + 66, 346, 33), 10, d.C.Panel);
        d.Panel(layout.Stats);
        var top = layout.Stats.Top;
        Stat(d, 32, top + 8, "输入 Token", Amount(totals?.Input));
        Stat(d, 206, top + 8, "输出 Token", Amount(totals?.Output));
        var cache = totals?.CacheHitPercent;
        Stat(d, 32, top + 59, cache is null ? "其中缓存" : $"其中缓存 · {cache:0.#}%",
            Amount(totals?.MissingCache == true ? null : totals?.CachedInput));
        Stat(d, 206, top + 59, "其中推理", Amount(totals?.MissingReasoning == true ? null : totals?.Reasoning));
        Models(d, layout, s);
    }

    private static void Models(DashCanvas d, DashboardLayout layout, DashboardState s)
    {
        var r = layout.Models;
        if (!s.Themed) d.Panel(r);
        var left = s.Themed ? r.Left : 32;
        var right = s.Themed ? r.Right : 367;
        var title = s.SelectedDay is { } day ? $"模型用量 · {day.Bucket.Start:MM/dd}" : "模型用量";
        d.Label(title, left, r.Top + 4, 126, 28, s.Themed ? 13 : 14, d.C.Primary, true);
        var rows = s.ModelRows;
        if (rows.Count == 0)
        {
            if (s.DeviceState == LoadState.Failed) return;
            var text = s.SelectedDay != null ? "当天暂无模型用量" :
                s.DeviceState == LoadState.Loading ? "正在整理本机记录…" : "暂无可用的模型明细";
            d.Label(text, 30, r.Top + 51, 340, 32, 13, d.C.Muted, false, Center);
            return;
        }
        var label = s.ShowModelPages ? $"{s.ModelOffset / 3 + 1} / {(rows.Count + 2) / 3}" : s.SelectedModel == null ? "点击模型筛选" : "再次点击取消筛选";
        d.Label(label, 160, r.Top + 4, s.ShowModelPages ? 137 : right - 160, 28, 12, d.C.Muted, false, Right);
        var total = s.LocalTotals?.Total ?? 0;
        for (var i = 0; i < 3 && i + s.ModelOffset < rows.Count; i++)
        {
            var model = rows[i + s.ModelOffset];
            var amount = s.ModelTotals(model).Total;
            var row = layout.ModelRow(i);
            var y = row.Y;
            var ratio = total > 0 ? (double)amount / total : 0;
            var selected = model.Model == s.SelectedModel?.Model;
            if (selected) d.Round(row, 7, Color.FromArgb(28, d.C.Token));
            var track = s.IsGemini ? 207 : 186;
            d.Label(model.Model, left, y, track - left - 2, 26, s.IsGemini || s.Themed ? 12 : 13,
                selected ? d.C.Token : d.C.Text, !s.Themed || selected, latin: true);
            d.Track(new(track, y + 11, 254 - track, 5), ratio, d.C.Soft, d.C.Token);
            d.Label(DashText.Compact(amount), 257, y, 66, 26, 12, d.C.Text, false, Right, true);
            var share = s.SelectedDay == null ? $"{ratio * 100:0}%" : $"{ratio * 100:0.#}%";
            d.Label(share, 324, y, right - 324, 26, s.Themed ? 12 : 13, d.C.Primary, true, Right, true);
        }
    }
}
