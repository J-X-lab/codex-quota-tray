using System.Drawing.Drawing2D;
using CodexQuota.Analytics;
using CodexQuota.SystemIntegration;

namespace CodexQuota.UI.Dashboard;

internal static partial class DashboardRenderer
{
    private static void Chart(DashCanvas d, PlotRegion plot, DashboardState s)
    {
        var series = s.Series(plot.Kind);
        var quota = plot.Kind == PlotKind.Quota;
        if (!s.Themed) d.Panel(plot.Card);
        ChartHeader(d, plot, s);
        var r = plot.Bounds;
        if (series.Points.Count == 0)
        {
            var empty = plot.Kind switch
            {
                PlotKind.Quota when s.QuotaRange == QuotaHistoryRange.Today => "今日暂无采样",
                PlotKind.Quota => "等待本地采样",
                PlotKind.Account when s.IsGemini && s.CloudPending => "正在读取本机 agy 记录…",
                PlotKind.Account when s.IsGemini && s.CloudUnavailable => "无法读取本机 agy 记录",
                PlotKind.Account when s.IsGemini && s.LocalDaysPartial => "本机记录不完整，暂无可用数据",
                PlotKind.Account when s.IsGemini => "该时段暂无本机 agy 记录",
                PlotKind.Account when s.CloudPending => "正在同步日统计…",
                PlotKind.Account when s.CloudUnavailable => "账号日统计暂不可用",
                PlotKind.Account => "暂无账号日记录",
                _ when s.DeviceState == LoadState.Loading => "正在汇总本机用量…",
                _ when s.DeviceState == LoadState.Failed => "无法读取本机记录",
                _ when s.Device?.IsPartial == true => "本机记录不完整，暂无可用数据",
                _ when s.IsGemini => "该时段暂无本机 agy 记录",
                _ => "该时段没有响应记录"
            };
            d.Label(empty, 30, r.Y, 340, r.Height, 13, d.C.Muted, false, Center);
            return;
        }
        var max = quota ? $"{series.Maximum:0}%" : DashText.Compact((decimal)series.Maximum);
        var min = quota ? $"{series.Minimum:0}%" : "0";
        for (int i = 0; i < 3; i++)
        {
            var y = r.Y + r.Height * i * .5f;
            d.Line(d.C.Line, r.X, y, r.Right, y, 1 / d.Scale);
        }
        d.Label(max, r.Right + 2, r.Top - 10, 49, 18, 11, d.C.Muted, false, Right, true);
        d.Label(min, r.Right + 2, r.Bottom - 10, 49, 18, 11, d.C.Muted, false, Right, true);
        if (quota) Trace(d, r, series);
        else Columns(d, r, series);
        Axis(d, r, plot.Kind, s, series);
    }

    private static void ChartHeader(DashCanvas d, PlotRegion p, DashboardState s)
    {
        var y = p.Card.Y;
        var x = s.Themed ? p.Card.Left : 32;
        var right = s.Themed ? p.Card.Right : 367;
        var size = s.Themed ? 13 : 14;
        var top = y + p.HeaderOffset;
        if (p.Kind == PlotKind.Quota)
        {
            var title = s.Selection.CanSwitch || s.Snapshot == null ? "额度使用" : $"{s.Selection.DisplayName}使用";
            d.Label(title, x, top, s.Selection.CanSwitch ? 72 : 175, 29, size, d.C.Primary, true);
            var summary = s.QuotaPlot.RangeUsage;
            d.Label(summary is null ? "—" : $"区间 {summary:0}%", right - 136, top - 1, 136, 29, 14, d.C.Accent, !s.Themed, Right);
            if (!s.Themed) d.Round(new(27, y + 39, 346, 30), 9, d.C.Canvas);
            return;
        }
        if (p.Kind == PlotKind.Account)
        {
            var title = !s.IsGemini ? "Token 日用量" :
                s.LocalDaysPartial ? "本机 Token · 部分记录" : "本机 Token 日用量";
            d.Label(title, x, top, 178, 29, size, d.C.Primary, true);
            return;
        }
        d.Label(s.SelectedModel == null ? "Token 分布" : "所选模型 · Token 分布", x, top, 206, 29, size, d.C.Primary, true);
        var step = s.LocalRange switch
        {
            LocalUsageRange.Hour1 => "每分钟",
            LocalUsageRange.Hours6 => "每 10 分钟",
            LocalUsageRange.Hours24 or LocalUsageRange.Today => "每小时",
            _ when s.SelectedDay != null => "再点取消",
            _ when s.LocalPlot.Points.Count > 0 => "点选日期",
            _ => "每天"
        };
        if (s.Themed && s.DisplayedTotals is { } totals)
            step = $"{totals.Responses:N0} 次{(s.IsGemini ? "调用" : "响应")}  ·  {step}";
        d.Label(step, right - 165, top, 165, 29, 12, d.C.Muted, false, Right);
    }

    private static void Axis(DashCanvas d, Rectangle r, PlotKind kind, DashboardState s, PlotSeries series)
    {
        var points = series.Points;
        var left = points[0].Stamp;
        var right = points[^1].Stamp;
        var middle = points[points.Count / 2].Stamp;
        if (kind == PlotKind.Quota)
        {
            var (start, end) = QuotaHistoryService.GetRange(s.QuotaRange, s.Now, TimeZoneInfo.Local);
            var fmt = s.QuotaRange is QuotaHistoryRange.Days7 or QuotaHistoryRange.Days30 ? "MM/dd" : "HH:mm";
            left = start.ToString(fmt);
            right = end.ToString(fmt);
            middle = s.Resets > 0 ? $"{s.Resets} 次重置" :
                TimeZoneInfo.ConvertTime(start + (end - start) / 2,
                    s.QuotaRange.ChartTimeZone(TimeZoneInfo.Local)).ToString(fmt);
            if (s.QuotaRange == QuotaHistoryRange.Today)
            {
                if (middle == left || middle == right) middle = "";
                if (left == right) right = "";
            }
        }
        else if (kind == PlotKind.Device && s.Device is { Range: LocalUsageRange.Today } today)
        {
            var asOf = today.AsOf.ToString("HH:mm");
            right = asOf == left ? "" : asOf;
            if (points.Count < 3) middle = "";
        }
        d.Label(left, r.Left, r.Bottom + 3, 86, 19, 11, d.C.Muted, latin: true);
        d.Label(right, r.Right - 86, r.Bottom + 3, 86, 19, 11, d.C.Muted, false, Right, true);
        d.Label(middle, r.Left + 88, r.Bottom + 3, r.Width - 176, 19, 11, d.C.Muted, false, Center);
    }

    private static float Y(Rectangle r, PlotSeries s, PlotPoint p) =>
        r.Bottom - r.Height * (float)((p.Value - s.Minimum) / (s.Maximum - s.Minimum));

    private static void Columns(DashCanvas d, Rectangle r, PlotSeries s)
    {
        foreach (var p in s.Points)
            Column(d, r, s, p, false);
    }

    private static void Column(DashCanvas d, Rectangle r, PlotSeries s, PlotPoint p, bool selected)
    {
        var themed = d.C.Design != PanelTheme.Original;
        var width = Math.Clamp(r.Width / (float)s.Points.Count * (themed ? .65f : .72f), 1.5f, 24f);
        var x = r.X + r.Width * p.Position;
        var radius = Math.Min(3, width / 2);
        if (selected)
            d.Round(new(x - width / 2, r.Top, width, r.Height), radius, Color.FromArgb(46, d.C.Token));
        if (p.Value == 0) return;
        var h = Math.Max(2, r.Bottom - Y(r, s, p));
        var color = selected || (themed ? p == s.Points[^1] : p.Value == s.Maximum) ? d.C.Token : d.C.TokenSoft;
        d.Round(new(x - width / 2, r.Bottom - h, width, h), radius, color);
        if (selected)
            d.Round(new(x - width / 2, r.Bottom - h, width, Math.Min(h, 3)), 1, d.C.Primary);
    }

    private static void ResetGuides(DashCanvas d, Rectangle r, PlotSeries s)
    {
        using var guide = new Pen(Color.FromArgb(140, d.C.Muted), 1f) { DashPattern = [2.5f, 3f] };
        var lastX = float.NegativeInfinity;
        for (var i = 1; i < s.Points.Count; i++)
        {
            var p = s.Points[i];
            if (!p.BreakBefore) continue;
            var x = r.Left + p.Position * r.Width;
            // Nearby resets share a guide, but keep their individual samples and counts.
            if (x - lastX < 4) continue;
            lastX = x;
            var before = Y(r, s, s.Points[i - 1]);
            var after = Y(r, s, p);
            // A rollover can be almost level if usage has already caught up.
            var top = Math.Min(Math.Min(before, after), r.Bottom - 8);
            var bottom = Math.Max(Math.Max(before, after), top + 8);
            var alignedX = MathF.Round((x - .5f) * d.Scale) / d.Scale + .5f;
            d.G.DrawLine(guide, alignedX, top, alignedX, bottom);
        }
    }

    private static void Trace(DashCanvas d, Rectangle r, PlotSeries s)
    {
        var strokeWidth = d.C.Design == PanelTheme.Original ? 2.1f : 1.85f;
        s = s.ForQuotaTrace(r.Width, strokeWidth);
        ResetGuides(d, r, s);
        using var pen = new Pen(d.C.Quota, strokeWidth) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var fill = new LinearGradientBrush(r, Color.FromArgb(d.C.Design == PanelTheme.Original ? 65 : d.C.Dark ? 53 : 39, d.C.Quota),
            Color.FromArgb(3, d.C.Quota), 90f);
        using var path = new GraphicsPath();
        var last = PointF.Empty;
        var start = 0;
        for (var i = 0; i < s.Points.Count; i++)
        {
            var p = s.Points[i];
            var pt = new PointF(r.Left + p.Position * r.Width, Y(r, s, p));
            if (i > start) path.AddLine(last, pt);
            last = pt;
            // A small same-cycle correction also ends the stroke, without adding a reset.
            if (i + 1 < s.Points.Count && !s.Points[i + 1].BreakBefore && s.Points[i + 1].Value >= p.Value)
                continue;
            if (i > start)
            {
                d.G.DrawPath(pen, path);
                path.AddLine(last.X, r.Bottom, r.Left + s.Points[start].Position * r.Width, r.Bottom);
                path.CloseFigure();
                if (d.C.Design != PanelTheme.Dial) d.G.FillPath(fill, path);
                path.Reset();
            }
            else if (i < s.Points.Count - 1)
            {
                // A cycle with just one sample has no stroke of its own.
                d.Dot(pt.X, pt.Y, 1.5f, d.C.Quota);
            }
            start = i + 1;
        }
        d.Dot(last.X, last.Y, 4.5f, d.C.Panel);
        d.Dot(last.X, last.Y, 3.1f, d.C.Quota);
    }
}
