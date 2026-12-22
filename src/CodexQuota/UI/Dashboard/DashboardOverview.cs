using System.Drawing.Drawing2D;

namespace CodexQuota.UI.Dashboard;

internal static partial class DashboardRenderer
{
    private static void Overview(DashCanvas d, DashboardLayout layout, DashboardState s, CoverColors cover)
    {
        var q = s.Snapshot;
        var y = layout.Hero.Y;
        Ring(d, q?.RemainingPercent, y, cover);
        if (s.HasExtras) Benefits(d, layout.Extras, s);
        if (q is null)
        {
            d.Label("正在等待额度", 162, y + 17, 200, 30, 18, cover.Primary, true);
            d.Label("请确认本机 Codex 已登录", 162, y + 48, 208, 22, 13, cover.Text);
            return;
        }
        var vm = DetailsViewModel.Create(q, s.Status, TimeZoneInfo.Local);
        var name = vm.PrimaryWindowName.EndsWith("额度", StringComparison.Ordinal)
            ? vm.PrimaryWindowName : vm.PrimaryWindowName + "额度";
        d.Label(name, 161, y + 12, 120, 24, 14, cover.Primary, true);
        d.Label("已用 " + vm.UsedText, 275, y + 12, 88, 24, 12, cover.Text, false, Right);
        var countdown = DashText.Countdown(q.ResetsAt, s.Now);
        if (q.ResetsAt > s.Now) countdown += "后";
        d.Label(countdown, 160, y + 35, 211, 34, 21, cover.Primary, true);
        d.Label(q.ResetsAt == null ? "等待重置时间" : $"{q.ResetsAt.Value.LocalDateTime:MM/dd  HH:mm}  重置",
            161, y + 69, 210, 21, 13, cover.Text);
        var pace = DashText.Pace(q.RemainingPercent, q.WindowDurationMinutes, q.ResetsAt, s.Now);
        if (pace != null)
        {
            var fast = pace.Contains("多用", StringComparison.Ordinal);
            var accent = fast ? cover.Warning : cover.Accent;
            d.Dot(165, y + 105, 2.5f, accent);
            d.Label(pace, 174, y + 92, 198, 25, 12, accent);
        }
        if (vm.SecondaryWindow is { } secondary)
        {
            d.Line(cover.Divider, 36, y + 129, 364, y + 129);
            d.Label($"{secondary.Name}剩余   {secondary.RemainingText}", 36, y + 135, 150, 23, 14, cover.Primary, true);
            d.Label(q.SecondaryWindow?.ResetsAt is { } reset ? $"{reset.LocalDateTime:MM/dd HH:mm}  重置" : "重置时间待同步",
                183, y + 136, 180, 22, 12, cover.Text, false, Right);
            d.Track(new(36, y + 164, 328, 5), secondary.RemainingPercent / 100d,
                cover.BarTrack, cover.Gauge(secondary.RemainingPercent));
        }
    }

    private static void Ring(DashCanvas d, int? percent, int y, CoverColors cover)
    {
        var color = percent is null ? cover.Text : cover.Gauge(percent.Value);
        var rect = new RectangleF(40, y + 16, 98, 98);
        using var track = new Pen(cover.RingTrack, 8);
        d.G.DrawEllipse(track, rect);
        if (percent is > 0)
        {
            using var arc = new Pen(color, 8) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (percent == 100) d.G.DrawEllipse(arc, rect);
            else d.G.DrawArc(arc, rect, -90, 3.6f * percent.Value);
        }
        var value = percent is null ? "—" : $"{percent}%";
        d.Label(value, 44, y + 36, 90, 40, percent == 100 ? 27 : 31, cover.Primary, true, Center, true);
        d.Label("可用", 50, y + 74, 78, 19, 12, cover.Text, false, Center);
    }

    private static void Benefits(DashCanvas d, Rectangle rect, DashboardState s)
    {
        var y = rect.Y;
        d.Round(rect, 10, d.C.Panel, d.C.Line);
        if (s.ExpiredBatch)
        {
            d.Label("重置券  ·  数量待同步", 32, y, 260, 30, 12, d.C.Warning, true);
            y += 30;
        }
        else if (s.HasVoucher)
        {
            var benefits = s.Snapshot!.Benefits!;
            var expiry = benefits.NextResetExpiry;
            var soon = expiry - s.Now <= TimeSpan.FromDays(3);
            var color = soon ? d.C.Warning : d.C.Accent;
            d.Round(new(31, y + 9, 16, 12), 3, color);
            d.Dot(31, y + 15, 2, d.C.Panel);
            d.Dot(47, y + 15, 2, d.C.Panel);
            d.Line(d.C.Panel, 41, y + 12, 41, y + 18);
            d.Label($"重置券  × {benefits.ResetCount}", 56, y, 135, 30, 12, color, true);
            d.Label(expiry is null ? "可用" : $"{(benefits.ResetCount > 1 ? "最早 " : "")}{expiry.Value.LocalDateTime:MM/dd HH:mm} 到期",
                176, y, 190, 30, 12, color, false, Right);
            y += 30;
        }
        if (s.Snapshot?.Benefits?.CreditBalance is > 0 and { } credit)
        {
            d.Label("可用积分", 32, y, 135, 30, 12, d.C.Text);
            d.Label($"{credit:0.##}", 211, y, 155, 30, 12, d.C.Text, true, Right);
        }
    }
}
