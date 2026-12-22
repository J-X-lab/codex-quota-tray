using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodexQuota.Codex;
using CodexQuota.Domain;
using CodexQuota.Refresh;
using CodexQuota.SystemIntegration;
using Microsoft.Win32;

namespace CodexQuota.UI;

public sealed class TrayApplicationContext : ApplicationContext
{
    private readonly RefreshScheduler _scheduler;
    private readonly StartupService _startupService;
    private readonly SubscriptionDateService _subscriptionDateService;
    private readonly BackgroundSettingsService _backgroundSettingsService;
    private readonly AppSettingsService _appSettingsService;
    private readonly IAccountUsageSource _usageSource;
    private readonly IAccountAuthSource _authSource;
    private readonly QuotaHistoryService _quotaHistoryService;

    private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();

    private readonly DetailsForm _detailsForm = new DetailsForm();

    private readonly ContextMenuStrip _contextMenu = new ContextMenuStrip();

    private readonly HashSet<ToolStripItem> _persistentMenuItems = new HashSet<ToolStripItem>();

    private readonly SettingsContextMenuController _contextMenuController;

    private readonly ToolStripMenuItem _refreshMenuItem;

    private readonly ToolStripMenuItem _startupMenuItem;

    private readonly ToolStripMenuItem _loginMenuItem;

    private readonly ToolStripMenuItem _quotaWindowMenuItem = new("额度窗口");
    private readonly ToolStripMenuItem _fiveHourQuotaWindowItem = new("5 小时额度");
    private readonly ToolStripMenuItem _weeklyQuotaWindowItem = new("周额度");

    private readonly NotifyIcon _notifyIcon;

    private readonly SynchronizationContext _uiContext;

    private readonly Task _schedulerTask;

    private readonly Task _usageTask;

    private readonly SemaphoreSlim _usageRefreshGate = new SemaphoreSlim(1, 1);

    private QuotaSnapshot? _snapshot;

    private AccountUsageHistory? _usageHistory;

    private string? _accountKey;

    private ManualRefreshStatus _manualStatus;

    private Icon? _currentIcon;

    private ResolvedTheme _resolvedTheme;

    private int _refreshActivityCount;

    private bool _systemThemeSubscribed;

    private bool _loginInProgress;

    private bool _shuttingDown;

    public TrayApplicationContext(RefreshScheduler scheduler, StartupService startupService, SubscriptionDateService subscriptionDateService, BackgroundSettingsService backgroundSettingsService, AppSettingsService appSettingsService, IAccountUsageSource usageSource, IAccountAuthSource authSource, QuotaHistoryService quotaHistoryService)
    {
        _scheduler = scheduler;
        _startupService = startupService;
        _subscriptionDateService = subscriptionDateService;
        _backgroundSettingsService = backgroundSettingsService;
        _appSettingsService = appSettingsService;
        _usageSource = usageSource;
        _authSource = authSource;
        _quotaHistoryService = quotaHistoryService;
        _startupService.Initialize();
        _resolvedTheme = ThemeResolver.Resolve(_appSettingsService.ThemeMode);
        this.ApplyBackgroundSettings();
        _detailsForm.ApplyTheme(_resolvedTheme);
        _detailsForm.ConfigureCharts(_appSettingsService.ShowUsageHistory, _appSettingsService.ShowQuotaHistory);
        _detailsForm.CreateControl();
        _detailsForm.RefreshRequested += OnDetailsRefreshRequested;
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _refreshMenuItem = new ToolStripMenuItem("立即刷新");
        _refreshMenuItem.Click += async delegate
        {
            await RefreshManuallyAsync();
        };
        _loginMenuItem = new ToolStripMenuItem("账号登录…");
        _loginMenuItem.Click += async delegate
        {
            await LoginAsync();
        };
        _startupMenuItem = new ToolStripMenuItem("开机自动启动")
        {
            Checked = _startupService.IsEnabled,
            CheckOnClick = false
        };
        _startupMenuItem.Click += delegate
        {
            ToggleStartup();
        };
        CreateContextMenu();
        _persistentMenuItems.Add(_startupMenuItem);
        _contextMenuController = new SettingsContextMenuController(_contextMenu, _persistentMenuItems);
        ApplyTheme();
        _currentIcon = TrayIconRenderer.Render(QuotaVisualState.FromRemaining(null));
        _notifyIcon = new NotifyIcon
        {
            ContextMenuStrip = _contextMenu,
            Icon = _currentIcon,
            Text = "Codex 额度",
            Visible = true
        };
        _notifyIcon.MouseClick += OnTrayMouseClick;
        ApplyView();
        _scheduler.SnapshotChanged += OnSnapshotChanged;
        _scheduler.RefreshStateChanged += OnRefreshStateChanged;
        SubscribeToSystemThemeChanges();
        _schedulerTask = RunSchedulerAsync(_lifetime.Token);
        _usageTask = RunUsageRefreshLoopAsync(_lifetime.Token);
    }

    private void CreateContextMenu()
    {
        ToolStripMenuItem toolStripMenuItem = new ToolStripMenuItem("刷新间隔");
        AddChoice(toolStripMenuItem, "30 秒", TimeSpan.FromSeconds(30.0), _appSettingsService.RefreshInterval, SetRefreshInterval);
        AddChoice(toolStripMenuItem, "1 分钟", TimeSpan.FromMinutes(1.0), _appSettingsService.RefreshInterval, SetRefreshInterval);
        AddChoice(toolStripMenuItem, "5 分钟", TimeSpan.FromMinutes(5.0), _appSettingsService.RefreshInterval, SetRefreshInterval);
        AddChoice(toolStripMenuItem, "10 分钟", TimeSpan.FromMinutes(10.0), _appSettingsService.RefreshInterval, SetRefreshInterval);
        ToolStripMenuItem toolStripMenuItem2 = new ToolStripMenuItem("主题");
        AddChoice(toolStripMenuItem2, "跟随系统", AppThemeMode.FollowSystem, _appSettingsService.ThemeMode, SetThemeMode);
        AddChoice(toolStripMenuItem2, "白天", AppThemeMode.Light, _appSettingsService.ThemeMode, SetThemeMode);
        AddChoice(toolStripMenuItem2, "夜间", AppThemeMode.Dark, _appSettingsService.ThemeMode, SetThemeMode);
        ToolStripMenuItem toolStripMenuItem3 = new ToolStripMenuItem("Token 使用统计");
        ToolStripMenuItem showUsageItem = new ToolStripMenuItem("显示")
        {
            Checked = _appSettingsService.ShowUsageHistory,
            CheckOnClick = false
        };
        showUsageItem.Click += delegate
        {
            try
            {
                _appSettingsService.SetShowUsageHistory(!showUsageItem.Checked);
            }
            catch
            {
            }
            showUsageItem.Checked = _appSettingsService.ShowUsageHistory;
            ApplyChartConfiguration();
        };
        _persistentMenuItems.Add(showUsageItem);
        ToolStripMenuItem toolStripMenuItem4 = new ToolStripMenuItem("范围");
        AddChoice(toolStripMenuItem4, "7 天", UsageHistoryRange.Days7, _appSettingsService.UsageRange, SetUsageRange);
        AddChoice(toolStripMenuItem4, "30 天", UsageHistoryRange.Days30, _appSettingsService.UsageRange, SetUsageRange);
        AddChoice(toolStripMenuItem4, "90 天", UsageHistoryRange.Days90, _appSettingsService.UsageRange, SetUsageRange);
        toolStripMenuItem3.DropDownItems.AddRange(new ToolStripItem[2] { showUsageItem, toolStripMenuItem4 });
        ToolStripMenuItem toolStripMenuItem5 = new ToolStripMenuItem("额度使用曲线");
        ToolStripMenuItem showQuotaItem = new ToolStripMenuItem("显示")
        {
            Checked = _appSettingsService.ShowQuotaHistory,
            CheckOnClick = false
        };
        showQuotaItem.Click += delegate
        {
            try
            {
                _appSettingsService.SetShowQuotaHistory(!showQuotaItem.Checked);
            }
            catch
            {
            }
            showQuotaItem.Checked = _appSettingsService.ShowQuotaHistory;
            ApplyChartConfiguration();
        };
        _persistentMenuItems.Add(showQuotaItem);
        ToolStripMenuItem toolStripMenuItem6 = new ToolStripMenuItem("范围");
        AddChoice(toolStripMenuItem6, "今日 9:00–20:00", QuotaHistoryRange.Today9To20, _appSettingsService.QuotaRange, SetQuotaRange);
        AddChoice(toolStripMenuItem6, "1 小时", QuotaHistoryRange.Hour1, _appSettingsService.QuotaRange, SetQuotaRange);
        AddChoice(toolStripMenuItem6, "6 小时", QuotaHistoryRange.Hours6, _appSettingsService.QuotaRange, SetQuotaRange);
        AddChoice(toolStripMenuItem6, "24 小时", QuotaHistoryRange.Hours24, _appSettingsService.QuotaRange, SetQuotaRange);
        AddChoice(toolStripMenuItem6, "7 天", QuotaHistoryRange.Days7, _appSettingsService.QuotaRange, SetQuotaRange);
        AddChoice(toolStripMenuItem6, "30 天", QuotaHistoryRange.Days30, _appSettingsService.QuotaRange, SetQuotaRange);
        ConfigureQuotaWindowChoice(_fiveHourQuotaWindowItem, QuotaHistoryWindowMode.FiveHour);
        ConfigureQuotaWindowChoice(_weeklyQuotaWindowItem, QuotaHistoryWindowMode.Weekly);
        _quotaWindowMenuItem.Visible = false;
        toolStripMenuItem5.DropDownItems.AddRange(
            [showQuotaItem, _quotaWindowMenuItem, toolStripMenuItem6]);
        ToolStripMenuItem toolStripMenuItem7 = new ToolStripMenuItem("设置充值日期…");
        toolStripMenuItem7.Click += delegate
        {
            ConfigureRechargeDate();
        };
        ToolStripMenuItem toolStripMenuItem8 = new ToolStripMenuItem("背景图设置…");
        toolStripMenuItem8.Click += delegate
        {
            ConfigureBackground();
        };
        ToolStripMenuItem toolStripMenuItem9 = new ToolStripMenuItem("退出");
        toolStripMenuItem9.Click += delegate
        {
            ExitThread();
        };
        _contextMenu.Items.AddRange(new ToolStripItem[13]
        {
            _refreshMenuItem,
            toolStripMenuItem,
            toolStripMenuItem2,
            new ToolStripSeparator(),
            toolStripMenuItem3,
            toolStripMenuItem5,
            new ToolStripSeparator(),
            _loginMenuItem,
            toolStripMenuItem7,
            toolStripMenuItem8,
            _startupMenuItem,
            new ToolStripSeparator(),
            toolStripMenuItem9
        });
    }

    private void AddChoice<T>(ToolStripMenuItem parent, string text, T value, T currentValue, Action<T> onSelected) where T : notnull
    {
        ToolStripMenuItem toolStripMenuItem = new ToolStripMenuItem(text)
        {
            Checked = EqualityComparer<T>.Default.Equals(value, currentValue),
            CheckOnClick = false,
            Tag = value
        };
        toolStripMenuItem.Click += delegate
        {
            onSelected(value);
            foreach (ToolStripItem dropDownItem in parent.DropDownItems)
            {
                if (dropDownItem is ToolStripMenuItem toolStripMenuItem2 && toolStripMenuItem2.Tag is T x)
                {
                    toolStripMenuItem2.Checked = EqualityComparer<T>.Default.Equals(x, value);
                }
            }
        };
        parent.DropDownItems.Add(toolStripMenuItem);
        _persistentMenuItems.Add(toolStripMenuItem);
    }

    private void ConfigureQuotaWindowChoice(ToolStripMenuItem item, QuotaHistoryWindowMode mode)
    {
        item.Checked = _appSettingsService.QuotaWindowMode == mode;
        item.CheckOnClick = false;
        item.Tag = mode;
        item.Click += delegate { SetQuotaWindowMode(mode); };
        _quotaWindowMenuItem.DropDownItems.Add(item);
        _persistentMenuItems.Add(item);
    }

    public void ShowDetails()
    {
        if (_shuttingDown)
        {
            return;
        }
        if (SynchronizationContext.Current == _uiContext)
        {
            ShowDetailsCore();
            return;
        }
        _uiContext.Post(delegate
        {
            ShowDetailsCore();
        }, null);
    }

    protected override void ExitThreadCore()
    {
        if (!_shuttingDown)
        {
            _shuttingDown = true;
            _lifetime.Cancel();
            _scheduler.SnapshotChanged -= OnSnapshotChanged;
            _scheduler.RefreshStateChanged -= OnRefreshStateChanged;
            UnsubscribeFromSystemThemeChanges();
            _notifyIcon.Visible = false;
            try
            {
                Task.WhenAll(_schedulerTask, _usageTask).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
            }
            _scheduler.DisposeAsync().AsTask().GetAwaiter()
                .GetResult();
            _notifyIcon.MouseClick -= OnTrayMouseClick;
            _notifyIcon.Dispose();
            _currentIcon?.Dispose();
            _contextMenuController.Dispose();
            _contextMenu.Dispose();
            _detailsForm.RefreshRequested -= OnDetailsRefreshRequested;
            _detailsForm.Dispose();
            _usageRefreshGate.Dispose();
            _lifetime.Dispose();
            base.ExitThreadCore();
        }
    }

    private async Task RunSchedulerAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _scheduler.RunAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task RunUsageRefreshLoopAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            await RefreshUsageAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            await Task.Delay(TimeSpan.FromMinutes(30.0), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        }
    }

    private async Task RefreshUsageAsync(CancellationToken cancellationToken)
    {
        if (!(await _usageRefreshGate.WaitAsync(0, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)))
        {
            return;
        }
        BeginRefreshActivity();
        try
        {
            string accountKey = await _usageSource.ReadAccountKeyAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            if (!string.Equals(Interlocked.Exchange(ref _accountKey, accountKey), accountKey, StringComparison.Ordinal))
            {
                _uiContext.Post(delegate
                {
                    if (!_shuttingDown)
                    {
                        _usageHistory = null;
                        ApplyView();
                    }
                }, null);
            }
            AccountUsageHistory history = await _usageSource.ReadUsageAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            _uiContext.Post(delegate
            {
                if (!_shuttingDown)
                {
                    _usageHistory = history;
                    if (_snapshot is not null)
                    {
                        _quotaHistoryService.Record(accountKey, _snapshot);
                    }
                    ApplyView();
                }
            }, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch
        {
        }
        finally
        {
            EndRefreshActivity();
            _usageRefreshGate.Release();
        }
    }

    private void OnSnapshotChanged(object? sender, QuotaSnapshot snapshot)
    {
        string? text = Volatile.Read(in _accountKey);
        if (!string.IsNullOrEmpty(text))
        {
            _quotaHistoryService.Record(text, snapshot);
        }
        _uiContext.Post(delegate
        {
            if (!_shuttingDown)
            {
                _snapshot = snapshot;
                ApplyView();
            }
        }, null);
    }

    private void OnRefreshStateChanged(object? sender, RefreshStateChangedEventArgs eventArgs)
    {
        if (eventArgs.IsRefreshing)
        {
            BeginRefreshActivity();
        }
        else
        {
            EndRefreshActivity();
        }
    }

    private void BeginRefreshActivity()
    {
        if (Interlocked.Increment(ref _refreshActivityCount) == 1)
        {
            _uiContext.Post(delegate
            {
                ApplyRefreshingState(isRefreshing: true);
            }, null);
        }
    }

    private void EndRefreshActivity()
    {
        if (Interlocked.Decrement(ref _refreshActivityCount) == 0)
        {
            _uiContext.Post(delegate
            {
                ApplyRefreshingState(isRefreshing: false);
            }, null);
        }
    }

    private void ApplyRefreshingState(bool isRefreshing)
    {
        if (!_shuttingDown)
        {
            _refreshMenuItem.Enabled = !isRefreshing;
            _detailsForm.SetRefreshing(isRefreshing);
        }
    }

    private void OnTrayMouseClick(object? sender, MouseEventArgs eventArgs)
    {
        if (eventArgs.Button == MouseButtons.Left)
        {
            if (_detailsForm.Visible)
            {
                _detailsForm.Hide();
            }
            else
            {
                ShowDetailsCore();
            }
        }
    }

    private async void OnDetailsRefreshRequested(object? sender, EventArgs eventArgs)
    {
        await RefreshManuallyAsync();
    }

    private async Task RefreshManuallyAsync()
    {
        if (_manualStatus == ManualRefreshStatus.Refreshing || _shuttingDown)
        {
            return;
        }
        _manualStatus = ManualRefreshStatus.Refreshing;
        ApplyView();
        ShowDetailsCore();
        try
        {
            Task usageRefresh = RefreshUsageAsync(_lifetime.Token);
            RefreshOutcome outcome = await _scheduler.RefreshManualAsync(_lifetime.Token);
            await usageRefresh;
            _snapshot = outcome.Snapshot ?? _snapshot;
            _manualStatus = (outcome.Succeeded ? ManualRefreshStatus.Success : ManualRefreshStatus.Failure);
            ApplyView();
            await Task.Delay(TimeSpan.FromSeconds(3.0), _lifetime.Token);
            _manualStatus = ManualRefreshStatus.None;
            ApplyView();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch
        {
            _manualStatus = ManualRefreshStatus.Failure;
            ApplyView();
        }
    }

    private void SetRefreshInterval(TimeSpan value)
    {
        try
        {
            _appSettingsService.SetRefreshInterval(value);
            _scheduler.SetRefreshInterval(value);
        }
        catch
        {
        }
    }

    private void SetThemeMode(AppThemeMode value)
    {
        try
        {
            _appSettingsService.SetThemeMode(value);
            ApplyTheme();
        }
        catch
        {
        }
    }

    private void SetUsageRange(UsageHistoryRange value)
    {
        try
        {
            _appSettingsService.SetUsageRange(value);
            ApplyView();
        }
        catch
        {
        }
    }

    private void SetQuotaRange(QuotaHistoryRange value)
    {
        try
        {
            _appSettingsService.SetQuotaRange(value);
            ApplyView();
        }
        catch
        {
        }
    }

    private void SetQuotaWindowMode(QuotaHistoryWindowMode value)
    {
        try
        {
            _appSettingsService.SetQuotaWindowMode(value);
            ApplyView();
        }
        catch
        {
        }
    }

    private void ApplyChartConfiguration()
    {
        _detailsForm.ConfigureCharts(_appSettingsService.ShowUsageHistory, _appSettingsService.ShowQuotaHistory);
        ApplyView();
        if (_detailsForm.Visible)
        {
            ShowDetailsCore();
        }
    }

    private void ApplyTheme()
    {
        _resolvedTheme = ThemeResolver.Resolve(_appSettingsService.ThemeMode);
        _detailsForm.ApplyTheme(_resolvedTheme);
        ThemeStyler.ApplyMenu(_contextMenu, _resolvedTheme);
    }

    private void SubscribeToSystemThemeChanges()
    {
        try
        {
            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
            _systemThemeSubscribed = true;
        }
        catch
        {
            _systemThemeSubscribed = false;
        }
    }

    private void UnsubscribeFromSystemThemeChanges()
    {
        if (_systemThemeSubscribed)
        {
            SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            _systemThemeSubscribed = false;
        }
    }

    private void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs eventArgs)
    {
        if (_appSettingsService.ThemeMode != AppThemeMode.FollowSystem)
        {
            return;
        }
        _uiContext.Post(delegate
        {
            if (!_shuttingDown)
            {
                ApplyTheme();
            }
        }, null);
    }

    private void ToggleStartup()
    {
        try
        {
            _startupService.SetEnabled(!_startupService.IsEnabled);
            _startupMenuItem.Checked = _startupService.IsEnabled;
        }
        catch
        {
            _startupMenuItem.Checked = _startupService.IsEnabled;
        }
    }

    private void ApplyView()
    {
        QuotaVisualState quotaVisualState = QuotaVisualState.FromRemaining(_snapshot?.RemainingPercent);
        DetailsViewModel detailsViewModel = DetailsViewModel.Create(_snapshot, _manualStatus, TimeZoneInfo.Local, _subscriptionDateService.EstimatedExpiryDate);
        _detailsForm.UpdateView(detailsViewModel, quotaVisualState);
        var quotaWindow = QuotaHistoryWindowSelector.Resolve(
            _snapshot,
            _appSettingsService.QuotaWindowMode);
        UpdateQuotaWindowMenu(quotaWindow);
        string? text = Volatile.Read(in _accountKey);
        var windowDurationMinutes = quotaWindow.WindowDurationMinutes;
        IReadOnlyList<QuotaHistorySample> readOnlyList;
        if (!string.IsNullOrEmpty(text) && windowDurationMinutes is > 0)
        {
            readOnlyList = _quotaHistoryService.GetSamples(
                text,
                _appSettingsService.QuotaRange,
                DateTimeOffset.Now,
                TimeZoneInfo.Local,
                windowDurationMinutes.Value);
        }
        else
        {
            IReadOnlyList<QuotaHistorySample> readOnlyList2 = Array.Empty<QuotaHistorySample>();
            readOnlyList = readOnlyList2;
        }
        IReadOnlyList<QuotaHistorySample> quotaSamples = readOnlyList;
        _detailsForm.UpdateHistoryCharts(
            _usageHistory,
            _appSettingsService.UsageRange,
            quotaSamples,
            _appSettingsService.QuotaRange,
            TimeZoneInfo.Local,
            quotaWindow.DisplayName);
        Icon icon = TrayIconRenderer.Render(quotaVisualState);
        _notifyIcon.Icon = icon;
        Icon? currentIcon = _currentIcon;
        _currentIcon = icon;
        currentIcon?.Dispose();
        _notifyIcon.Text = TruncateTooltip(detailsViewModel.TooltipText);
    }

    private void UpdateQuotaWindowMenu(QuotaHistoryWindowSelection selection)
    {
        _quotaWindowMenuItem.Visible = selection.CanSwitch;
        _fiveHourQuotaWindowItem.Checked = selection.WindowDurationMinutes ==
            QuotaHistoryWindowSelector.FiveHourDurationMinutes;
        _weeklyQuotaWindowItem.Checked = selection.WindowDurationMinutes ==
            QuotaHistoryWindowSelector.WeeklyDurationMinutes;
    }

    private void ConfigureRechargeDate()
    {
        _detailsForm.Hide();
        using RechargeDateForm rechargeDateForm = new RechargeDateForm(_subscriptionDateService, _resolvedTheme);
        if (rechargeDateForm.ShowDialog() == DialogResult.OK)
        {
            ApplyView();
            ShowDetailsCore();
        }
    }

    private async Task LoginAsync()
    {
        if (_loginInProgress || _shuttingDown)
        {
            return;
        }
        _loginInProgress = true;
        _loginMenuItem.Enabled = false;
        _detailsForm.Hide();
        AccountLoginSession? session = null;
        try
        {
            int num = 0;
            try
            {
                session = await _authSource.StartChatGptLoginAsync(_lifetime.Token);
                Process.Start(new ProcessStartInfo
                {
                    FileName = session.AuthorizationUri.AbsoluteUri,
                    UseShellExecute = true
                });
                using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
                timeout.CancelAfter(TimeSpan.FromMinutes(5.0));
                AccountLoginResult accountLoginResult = await session.Completion.WaitAsync(timeout.Token);
                if (!accountLoginResult.Succeeded)
                {
                    MessageBox.Show(accountLoginResult.Error ?? "登录未完成，请重试。", "Codex 账号登录", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                    return;
                }
                _accountKey = null;
                _usageHistory = null;
                MessageBox.Show("登录成功。", "Codex 账号登录", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
                await RefreshManuallyAsync();
            }
            catch (FileNotFoundException)
            {
                MessageBox.Show("未检测到 Codex 运行组件。请先安装 Codex CLI，或安装官方 Codex VS Code/Cursor 插件，然后重试。", "无法登录", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
            }
            catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
            {
                num = 1;
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
            {
            }
            catch (Exception ex4)
            {
                MessageBox.Show("登录失败：" + ex4.Message, "Codex 账号登录", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
            }
            if (num != 1)
            {
                return;
            }
            if (session is not null)
            {
                try
                {
                    await _authSource.CancelLoginAsync(session.LoginId, CancellationToken.None);
                }
                catch
                {
                }
            }
            MessageBox.Show("登录等待超时，请重试。", "Codex 账号登录", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
        }
        finally
        {
            _loginInProgress = false;
            if (!_shuttingDown)
            {
                _loginMenuItem.Enabled = true;
            }
        }
    }

    private void ConfigureBackground()
    {
        _detailsForm.Hide();
        using BackgroundSettingsForm backgroundSettingsForm = new BackgroundSettingsForm(_backgroundSettingsService, _resolvedTheme);
        if (backgroundSettingsForm.ShowDialog() == DialogResult.OK)
        {
            ApplyBackgroundSettings();
            ShowDetailsCore();
        }
    }

    private void ApplyBackgroundSettings()
    {
        using Image? image = _backgroundSettingsService.LoadImage();
        _detailsForm.ApplyBackground(image, _backgroundSettingsService.OverlayPercent);
    }

    private void ShowDetailsCore()
    {
        if (!_shuttingDown)
        {
            Rectangle workingArea = Screen.FromPoint(Control.MousePosition).WorkingArea;
            var targetLocation = new Point(
                workingArea.Right - _detailsForm.Width - 12,
                workingArea.Bottom - _detailsForm.Height - 12);
            _detailsForm.ShowAnimatedAt(targetLocation);
        }
    }

    private static string TruncateTooltip(string text)
    {
        if (text.Length > 63)
        {
            return text.Substring(0, 63);
        }
        return text;
    }
}
