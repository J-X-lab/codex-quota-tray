using CodexQuota.SystemIntegration;

namespace CodexQuota.UI.Dashboard;

internal static partial class DashboardRenderer
{
    // The shade and the text share the same layout, including the small clock before the reset time.
    private readonly record struct ReadoutLine(string Text, Rectangle Box, int Size, bool Bold = false)
    {
        internal RectangleF Measure(DashCanvas d, int prefix = 0) =>
            new(Box.X - prefix, Box.Y + (Box.Height - Size) / 2f,
                Math.Min(Box.Width, d.LabelWidth(Text, Size, Bold)) + prefix, Size);

        internal void Draw(DashCanvas d, Color color) =>
            d.Label(Text, Box.X, Box.Y, Box.Width, Box.Height, Size, color, Bold);
    }

    private static void Overview(DashCanvas d, DashboardLayout layout, DashboardState s, CoverColors cover,
        int darkness, bool deferGauge = false)
    {
        var q = s.Snapshot;
        var y = layout.Hero.Y;
        const int left = 161;
        const int clockWidth = 20;
        var vm = q == null ? null : DetailsViewModel.Create(q, s.Status, TimeZoneInfo.Local, s.Interval, s.Provider);
        var name = vm?.PrimaryWindowName ?? s.GeminiIssue?.Title() ?? "正在等待额度";
        if (vm != null && !name.EndsWith("额度", StringComparison.Ordinal)) name += "额度";
        ReadoutLine title = vm == null
            ? new(name, new(162, y + (s.IsGemini ? 31 : 17), 209, 30), 18, true)
            : new(name, new(left, y + 20, 206, 24), 14, true);
        ReadoutLine countdown = q switch
        {
            null when s.IsGemini => new(s.GeminiIssue?.Hint() ?? "正在读取 Antigravity 额度", new(162, y + 68, 209, 22), 13),
            null => new("请确认本机 Codex 已登录", new(162, y + 48, 208, 22), 13),
            { ResetsAt: null } => new("重置时间待同步", new(left, y + 52, 206, 38), 18, true),
            _ => new(DashText.Countdown(q.ResetsAt, s.Now), new(left - 1, y + 44, 206, 38), 23, true)
        };
        ReadoutLine? reset = q?.ResetsAt is { } deadline
            ? new($"{deadline.LocalDateTime:MM/dd  HH:mm}  重置", new(left + clockWidth, y + 84, 176, 24), 13)
            : null;
        if (cover.Scene != CoverScene.Default)
            ValleyScene.Shade(d.G, layout.Hero, Math.Clamp(darkness, 0, 100) / 100f, s.ShowTextShadow
                ? [title.Measure(d), countdown.Measure(d), reset?.Measure(d, clockWidth) ?? RectangleF.Empty]
                : []);

        if (!deferGauge) QuotaGauge.Draw(d, y, cover, s.QuotaStyle, q?.RemainingPercent);
        if (s.HasExtras) Benefits(d, layout.Extras, s);
        title.Draw(d, cover.Primary);
        countdown.Draw(d, q == null ? cover.Text : cover.Primary);
        if (reset is { } time)
        {
            var cy = time.Box.Y + time.Box.Height / 2;
            using var clock = new Pen(cover.Text, 1.25f);
            d.G.DrawEllipse(clock, left + 1, cy - 6, 12, 12);
            d.Line(cover.Text, left + 7, cy - 3.5f, left + 7, cy, 1.25f);
            d.Line(cover.Text, left + 7, cy, left + 9.5f, cy + 1.5f, 1.25f);
            time.Draw(d, cover.Text);
        }
        if (vm?.SecondaryWindow is { } secondary)
        {
            d.Line(cover.Divider, 36, y + 129, 364, y + 129);
            d.Label($"{secondary.Name}剩余   {secondary.RemainingText}", 36, y + 135, 150, 23, 14, cover.Primary, true);
            d.Label(q?.SecondaryWindow?.ResetsAt is { } nextReset ? $"{nextReset.LocalDateTime:MM/dd HH:mm}  重置" : "重置时间待同步",
                183, y + 136, 180, 22, 12, cover.Text, false, Right);
            d.Track(new(36, y + 164, 328, 5), secondary.RemainingPercent / 100d,
                cover.BarTrack, cover.Gauge(secondary.RemainingPercent));
        }
    }

    private static void Benefits(DashCanvas d, Rectangle rect, DashboardState s)
    {
        var y = rect.Y;
        d.Round(rect, 10, d.C.Panel, d.C.Line);
        if (s.ShowGeminiCredits)
        {
            var amount = s.CreditsState switch
            {
                LoadState.Loading => "查询中…",
                LoadState.Failed => "暂时无法查询",
                _ => s.Credits?.Balance.ToString("N0") ?? "账号未提供"
            };
            d.Label("可用 AI 积分", 32, y, 135, 30, 12, d.C.Text);
            d.Label(amount, 165, y, 201, 30, 12, s.Credits == null ? d.C.Muted : d.C.Accent, true, Right);
            y += 30;
        }
        if (s.RecentContext is { } context)
        {
            d.Label($"最近会话 · {context.ObservedAt.LocalDateTime:HH:mm}", 32, y, 132, 30, 12, d.C.Text);
            d.Track(new(165, y + 13, 83, 4), context.UsedPercent / 100d, d.C.Soft, d.C.Token);
            d.Label($"上下文已用 {context.UsedPercent}%", 252, y, 114, 30, 12, d.C.Text, true, Right);
            y += 30;
        }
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
