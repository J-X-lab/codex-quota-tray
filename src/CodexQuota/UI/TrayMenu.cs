using System.Security;
using CodexQuota.Antigravity;
using CodexQuota.SystemIntegration;
using CodexQuota.UI.Dashboard;

namespace CodexQuota.UI;

public sealed partial class TrayApplicationContext
{
    private readonly ContextMenuStrip _menu = new();
    private readonly HashSet<ToolStripItem> _persistent = [];
    private readonly SettingsContextMenuController _contextMenuController;
    private readonly ToolStripMenuItem _quotaRanges = new("额度范围");
    private readonly ToolStripMenuItem _tokenRanges = new("Token 范围");
    private readonly ToolStripSeparator _classicDivider = new();
    private readonly ToolStripMenuItem _loginMenuItem = new("账号登录…");
    private readonly ToolStripMenuItem _updateMenuItem = new("检查更新…");
    private readonly ToolStripMenuItem _agyConfiguration = new("复制 agy 状态栏配置");
    private readonly ToolStripMenuItem _showCredits = new("显示 AI 积分");
    private readonly ToolStripMenuItem _exitMenuItem = new("退出");
    private readonly ToolStripMenuItem _windows = new("额度窗口");
    private readonly ToolStripMenuItem _quotaStyles = new("额度样式");
    private readonly ToolStripMenuItem _background = new("背景图设置…");
    private readonly ToolStripMenuItem _charts = new("概览图表");
    private readonly Dictionary<ToolStripMenuItem, Func<bool>> _checks = [];

    private void CreateMenu()
    {
        _menu.Opening += (_, _) => SyncMenu();
        _loginMenuItem.Click += async (_, _) => await LoginAsync();
        var providers = new ToolStripMenuItem("额度来源");
        _menu.Items.Add(providers);
        foreach (var provider in Enum.GetValues<QuotaProvider>())
            Toggle(providers.DropDownItems, provider.ToString(), () => _settings.Provider == provider,
                () => SwitchProvider(provider), false);
        var interval = new ToolStripMenuItem("刷新间隔");
        _menu.Items.Add(interval);
        foreach (var value in AppSettingsService.SupportedRefreshIntervals)
        {
            var text = value.TotalSeconds < 60 ? $"{value.TotalSeconds:0} 秒" : $"{value.TotalMinutes:0} 分钟";
            Toggle(interval.DropDownItems, text, () => value == _settings.RefreshInterval, () =>
            {
                _settings.SetRefreshInterval(value);
                ActiveScheduler.SetRefreshInterval(value);
            });
        }
        var appearance = new ToolStripMenuItem("外观");
        _menu.Items.Add(appearance);
        var options = appearance.DropDownItems;
        foreach (var (name, theme) in new[] { ("刻度", PanelTheme.Dial), ("雾岭", PanelTheme.Ridge),
            ("潮汐", PanelTheme.Tide), ("原版面板", PanelTheme.Original) })
            Toggle(options, name, () => !_settings.ClassicLayout && _settings.PanelTheme == theme,
                () => SelectPanelTheme(theme), false);
        options.Add(new ToolStripSeparator());
        foreach (var (name, mode) in new[] { ("跟随系统", AppThemeMode.FollowSystem),
            ("白天", AppThemeMode.Light), ("夜间", AppThemeMode.Dark) })
            Toggle(options, name, () => _settings.ThemeMode == mode, () => SetTheme(mode));
        options.Add(new ToolStripSeparator());
        options.Add(_quotaStyles);
        foreach (var (name, style) in new[] { ("动效圆环", QuotaStyle.AnimatedRing),
            ("原版圆环", QuotaStyle.OriginalRing), ("水位数字", QuotaStyle.WaterLevel) })
            Toggle(_quotaStyles.DropDownItems, name, () => _settings.QuotaStyle == style,
                () => _settings.SetQuotaStyle(style));
        _background.Click += (_, _) => ConfigureBackground();
        options.Add(_background);
        Toggle(options, "经典布局", () => _settings.ClassicLayout, SwitchLayout, false);
        CreateChartMenus();
        var settings = new ToolStripMenuItem("设置");
        _updateMenuItem.Click += (_, _) => UpdateFromGitHub(fromSource: false);
        settings.DropDownItems.Add(_updateMenuItem);
        settings.DropDownItems.Add("从 GitHub 源码更新…", null, (_, _) => UpdateFromGitHub(fromSource: true));
        _checks.Add(_showCredits, () => _settings.ShowGeminiCredits);
        _showCredits.Click += (_, _) => Change(() =>
        {
            _settings.SetShowGeminiCredits(!_settings.ShowGeminiCredits);
            if (_settings.ShowGeminiCredits) RefreshCredits();
            else CancelCredits(clear: true);
        });
        settings.DropDownItems.Add(_showCredits);
        _agyConfiguration.Click += (_, _) => CopyAgyConfiguration();
        settings.DropDownItems.Add(_agyConfiguration);
        _menu.Items.Add(settings);
        if (!_preview)
            Toggle(_menu.Items, "开机自动启动", () => _startupService.IsEnabled,
                () => _startupService.SetEnabled(!_startupService.IsEnabled));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_loginMenuItem);
        _exitMenuItem.Click += (_, _) => ExitThread();
        _menu.Items.Add(_exitMenuItem);
    }

    private static void CopyAgyConfiguration()
    {
        const string title = "Gemini 套餐和额度历史";
        var config = AntigravityStatusLine.Configuration(Environment.ProcessPath ?? Application.ExecutablePath);
        if (config == null)
        {
            MessageBox.Show("当前程序路径中有命令行特殊字符，请换到简单路径再复制。", title,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try { Clipboard.SetText(config); }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            MessageBox.Show("剪贴板暂时不可用，请稍后重试。", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        MessageBox.Show("已复制配置。请合并到以下文件，保留原有设置，然后重启 agy。\n\n" +
            @"%USERPROFILE%\.gemini\antigravity-cli\settings.json" + "\n\n" +
            "如果已有自定义 statusLine，请勿覆盖。此功能在本机保存账号摘要、套餐、上下文比例和额度采样，不保存邮箱或对话。",
            title, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void CreateChartMenus()
    {
        _menu.Items.Add(_charts);
        var items = _charts.DropDownItems;
        Toggle(items, "额度曲线", () => _settings.ShowQuotaHistory, () =>
        {
            _settings.SetShowQuotaHistory(!_settings.ShowQuotaHistory);
            ApplyChartVisibility();
        });
        Toggle(items, "Token 日用量", () => _settings.ShowUsageHistory, () =>
        {
            _settings.SetShowUsageHistory(!_settings.ShowUsageHistory);
            ApplyChartVisibility();
        });
        // Only classic needs duplicate range controls: the new dashboard has its own selectors.
        items.Add(_classicDivider);
        Toggle(_windows.DropDownItems, "5 小时额度", () => Selection.WindowDurationMinutes == 300,
            () => ChangeWindow(QuotaHistoryWindowMode.FiveHour));
        Toggle(_windows.DropDownItems, "周额度", () => Selection.WindowDurationMinutes == 10080,
            () => ChangeWindow(QuotaHistoryWindowMode.Weekly));
        items.Add(_windows);
        string[] labels = ["今日", "1 小时", "6 小时", "24 小时", "7 天", "30 天"];
        foreach (var range in Enum.GetValues<QuotaHistoryRange>())
            Toggle(_quotaRanges.DropDownItems, labels[(int)range], () => _settings.QuotaRange == range, () => ChangeRange(range));
        items.Add(_quotaRanges);
        foreach (var range in Enum.GetValues<UsageHistoryRange>())
            Toggle(_tokenRanges.DropDownItems, $"{DashText.DayCount(range)} 天",
                () => _settings.UsageRange == range, () => ChangeUsageRange(range));
        items.Add(_tokenRanges);
    }

    private void SyncChartOptions()
    {
        _loginMenuItem.Visible = !IsGemini;
        _agyConfiguration.Visible = IsGemini;
        _showCredits.Visible = IsGemini && !_settings.ClassicLayout;
        var quota = _settings.ClassicLayout && _settings.ShowQuotaHistory;
        var tokens = _settings.ClassicLayout && _settings.ShowUsageHistory;
        _windows.Visible = quota && Selection.CanSwitch;
        _quotaRanges.Visible = quota;
        _tokenRanges.Visible = tokens;
        _classicDivider.Visible = quota || tokens;
    }

    private void Toggle(ToolStripItemCollection parent, string text, Func<bool> read, Action write, bool sticky = true)
    {
        var item = new ToolStripMenuItem(text);
        parent.Add(item);
        _checks.Add(item, read);
        item.Click += (_, _) => Change(write);
        if (sticky) _persistent.Add(item);
    }

    private void Change(Action write)
    {
        try { write(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            MessageBox.Show("当前设置无法保存，请检查 Windows 用户权限。", "Codex 额度",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        SyncMenu();
        ApplyView();
    }

    private void SyncMenu()
    {
        _quotaStyles.Visible = !_settings.ClassicLayout && _settings.PanelTheme == PanelTheme.Original;
        _background.Visible = _settings.ClassicLayout || _settings.PanelTheme == PanelTheme.Original;
        SyncChartOptions();
        foreach (var pair in _checks)
        {
            try { pair.Key.Checked = pair.Value(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                pair.Key.Enabled = false;
            }
        }
    }

    private void SelectPanelTheme(PanelTheme theme)
    {
        if (_settings.PanelTheme == theme && !_settings.ClassicLayout) return;
        if (_settings.PanelTheme != theme) _settings.SetPanelTheme(theme);
        if (_settings.ClassicLayout) SwitchLayout();
        else
        {
            if (theme == PanelTheme.Original) ApplyBackground();
            if (Dashboard is { Visible: false } panel) panel.Update(s => s with { PanelTheme = theme });
        }
    }

    private void SwitchLayout()
    {
        _settings.SetClassicLayout(!_settings.ClassicLayout);
        var wasOpen = PanelVisible;
        DisposePanel();
        if (wasOpen) ShowDetailsCore();
    }

    private void ChangeRange(QuotaHistoryRange range)
    {
        if (_settings.QuotaRange == range) return;
        _settings.SetQuotaRange(range);
        ClearTrend();
        RefreshTrend();
    }

    private void ChangeWindow(QuotaHistoryWindowMode mode)
    {
        if (!Selection.CanSwitch || _settings.QuotaWindowMode == mode) return;
        _settings.SetQuotaWindowMode(mode);
        ClearTrend();
        RefreshTrend();
    }

    private void ApplyChartVisibility()
    {
        Classic?.ConfigureCharts(_settings.ShowUsageHistory, _settings.ShowQuotaHistory);
        if (IsGemini) RefreshGeminiDays(force: true);
        if (_settings.ShowQuotaHistory) RefreshTrend();
        else CancelTrend();
    }

    private void SetTheme(AppThemeMode mode)
    {
        _settings.SetThemeMode(mode);
        ApplyTheme();
    }

    private async void OnCommand(DashAction action)
    {
        if (_shuttingDown) return;
        switch (action)
        {
            case DashAction.Refresh: await RefreshManuallyAsync(); break;
            case DashAction.SignIn: await LoginAsync(); break;
            case DashAction.Playback: Change(() => _settings.SetScenePaused(!_settings.ScenePaused)); break;
            case DashAction.Theme:
                Change(() => SetTheme(_theme == ResolvedTheme.Dark ? AppThemeMode.Light : AppThemeMode.Dark));
                break;
            case DashAction.FiveHours: Change(() => ChangeWindow(QuotaHistoryWindowMode.FiveHour)); break;
            case DashAction.Weekly: Change(() => ChangeWindow(QuotaHistoryWindowMode.Weekly)); break;
            case >= DashAction.QuotaHour and <= DashAction.QuotaToday:
                var period = action == DashAction.QuotaToday ? QuotaHistoryRange.Today :
                    QuotaHistoryRange.Hour1 + (action - DashAction.QuotaHour);
                Change(() => ChangeRange(period));
                break;
            case >= DashAction.CloudWeek and <= DashAction.CloudQuarter:
                Change(() => ChangeUsageRange((UsageHistoryRange)(action - DashAction.CloudWeek)));
                break;
        }
    }
}
