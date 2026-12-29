using CodexQuota.SystemIntegration;

namespace CodexQuota.UI.Dashboard;

internal sealed partial class DashboardLayout
{
    internal static readonly Rectangle CompactSwitch = new(263, 11, 54, 32);
    internal Rectangle Body { get; private set; }
    internal Rectangle Secondary { get; private set; }
    internal Rectangle TokenDial { get; private set; }

    // The scene, tabs and footer stay put across pages, data refreshes and both providers.
    private void BuildTheme(DashboardState s)
    {
        Height = 684;
        _targets.Add(new(DashAction.Theme, CompactSwitch, "切换深浅主题"));
        Button(DashAction.Pin, 321, 11, 32, 32, s.Pinned ? "取消固定" : "固定面板", s.Pinned);
        Button(DashAction.Close, 353, 11, 32, 32, "关闭");
        var dial = s.PanelTheme == PanelTheme.Dial;
        var ridge = s.PanelTheme == PanelTheme.Ridge;
        Hero = s.PanelTheme switch
        {
            PanelTheme.Dial => new(0, 96, Width, 164),
            PanelTheme.Ridge => new(0, 0, Width, 232),
            _ => new(16, 106, Width - 32, 147)
        };
        var tabs = s.IsGemini ? new[] { DashPage.Overview, DashPage.Device } : Enum.GetValues<DashPage>();
        for (var i = 0; i < tabs.Length; i++)
        {
            var tab = tabs[i];
            var label = tab switch { DashPage.Overview => "额度概览", DashPage.Account => "账号统计", _ => "本机分析" };
            var rect = s.PanelTheme switch
            {
                PanelTheme.Dial => new Rectangle(14 + i * 74, 55, 68, 38),
                PanelTheme.Ridge => new Rectangle(8 + i * 384 / tabs.Length, 218, 384 / tabs.Length, 48),
                _ => new Rectangle(18 + i * 366 / tabs.Length, 57, 366 / tabs.Length - 2, 32)
            };
            _targets.Add(new((DashAction)tab, rect, label, s.Page == tab));
        }

        var inset = dial ? 32 : 22;
        var y = dial ? Hero.Bottom : ridge ? 266 : Hero.Bottom + 1;
        Body = Rectangle.FromLTRB(inset, y, Width - inset, Footer.Top - (dial ? 3 : 9));
        if (dial && s.Page != DashPage.Overview) TokenDial = new(242, 108, 140, 140);
        switch (s.Page)
        {
            case DashPage.Overview:
                ThemedOverview(s);
                break;
            case DashPage.Account:
                Stats = new(inset, Body.Bottom - 184, Body.Width, 184);
                ThemePlot(s, PlotKind.Account, y, Stats.Top);
                break;
            case DashPage.Device:
                Models = new(inset, Body.Bottom - 118, Body.Width, 118);
                Stats = new(inset, Models.Top - 100, Body.Width, 100);
                ThemePlot(s, PlotKind.Device, y, Stats.Top);
                ModelButtons(s);
                break;
        }
        if (s.HasLandscape && s.MotionAllowed)
            Button(DashAction.Playback, 265, Footer.Top + 8, 53, 32, s.ScenePaused ? "播放" : "暂停");
        Button(DashAction.Refresh, 322, Footer.Top + 8, 62, 32, "刷新");
    }

    private void ThemedOverview(DashboardState s)
    {
        if (s.Snapshot == null && !s.IsGemini)
        {
            var y = s.PanelTheme switch { PanelTheme.Dial => 199, PanelTheme.Ridge => 123, _ => 188 };
            var left = s.PanelTheme switch { PanelTheme.Dial => 205, PanelTheme.Ridge => 22, _ => 40 };
            Button(DashAction.SignIn, left, y, 102, 29, "登录 Codex");
        }
        var top = Body.Top;
        if (s.Snapshot?.SecondaryWindow != null)
        {
            Secondary = new(Body.Left, top, Body.Width, 32);
            top = Secondary.Bottom;
        }
        if (s.HasExtras)
        {
            Extras = new(Body.Left, top, Body.Width, ExtrasHeight(s));
            top = Extras.Bottom;
        }
        if (s.QuotaVisible)
        {
            // The quota chart has a second row of period controls.
            var split = s.ShowCloud ? (top + Body.Bottom + 32) / 2 : Body.Bottom;
            ThemePlot(s, PlotKind.Quota, top, split);
            top = split;
        }
        if (s.ShowCloud) ThemePlot(s, PlotKind.Account, top, Body.Bottom);
    }

    private void ThemePlot(DashboardState s, PlotKind kind, int top, int bottom)
    {
        var card = Rectangle.FromLTRB(Body.Left, top, Body.Right, bottom);
        var account = kind == PlotKind.Account;
        var quota = kind == PlotKind.Quota;
        var compact = card.Height < (account ? 145 : 177);
        var header = compact ? 42 : 55;
        if (account)
        {
            Row(DashAction.CloudWeek, ["7天", "30天", "90天"], (int)s.CloudRange,
                new(card.Right - 143, top + (compact ? 6 : 12), 145, 26));
        }
        else
        {
            if (quota && s.Selection.CanSwitch)
            {
                var weekly = s.Selection.WindowDurationMinutes == QuotaHistoryWindowSelector.WeeklyDurationMinutes;
                var y = top + (compact ? 6 : 12);
                Button(DashAction.FiveHours, card.Left + 76, y, 56, 26, "5 小时", !weekly);
                Button(DashAction.Weekly, card.Left + 135, y, 36, 26, "周", weekly);
            }
            var index = quota ? s.QuotaRange == QuotaHistoryRange.Today ? 5 : (int)s.QuotaRange - 1 : (int)s.LocalRange;
            Row(quota ? DashAction.QuotaHour : DashAction.LocalHour, ["1h", "6h", "24h", "7天", "30天", "今日"],
                index, new(card.Left, top + (compact ? 34 : 43), card.Width + 2, 26));
            header += compact ? 27 : 31;
        }
        var bounds = Rectangle.FromLTRB(card.Left + 2, top + header, card.Right - 49, bottom - (compact ? 26 : 32));
        _plots.Add(new(kind, card, bounds, compact ? 6 : 12));
    }
}
