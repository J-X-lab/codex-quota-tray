namespace CodexQuota.UI.Dashboard;

internal static partial class DashboardRenderer
{
    private static void Overview(DashCanvas d, DashboardLayout layout, DashboardState s, CoverColors cover,
        bool deferGauge = false)
    {
        var q = s.Snapshot;
        var y = layout.Hero.Y;
        if (!deferGauge) QuotaGauge.Draw(d, y, cover, s.QuotaStyle, q?.RemainingPercent);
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
        const int left = 161;
        d.Label(name, left, y + 20, 206, 24, 14, cover.Primary, true);

        if (q.ResetsAt is { } deadline)
        {
            d.Label(DashText.Countdown(deadline, s.Now), left - 1, y + 44, 206, 38, 23, cover.Primary, true);
            var cy = y + 96;
            using var clock = new Pen(cover.Text, 1.25f);
            d.G.DrawEllipse(clock, left + 1, cy - 6, 12, 12);
            d.Line(cover.Text, left + 7, cy - 3.5f, left + 7, cy, 1.25f);
            d.Line(cover.Text, left + 7, cy, left + 9.5f, cy + 1.5f, 1.25f);
            d.Label($"{deadline.LocalDateTime:MM/dd  HH:mm}  重置", left + 20, cy - 12, 176, 24, 13, cover.Text);
        }
        else d.Label("重置时间待同步", left, y + 52, 206, 38, 18, cover.Primary, true);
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
