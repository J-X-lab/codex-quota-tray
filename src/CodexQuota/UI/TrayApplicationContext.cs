using CodexQuota.Analytics;
using CodexQuota.Antigravity;
using CodexQuota.Codex;
using CodexQuota.Domain;
using CodexQuota.Refresh;
using CodexQuota.SystemIntegration;
using CodexQuota.UI.Dashboard;
using Microsoft.Win32;

namespace CodexQuota.UI;

public sealed partial class TrayApplicationContext : ApplicationContext
{
    private readonly RefreshScheduler _scheduler;
    private readonly StartupService _startupService;
    private readonly BackgroundSettingsService _backgroundSettingsService;
    private readonly AppSettingsService _settings;
    private readonly IAccountUsageSource _usageSource;
    private readonly IAccountAuthSource _authSource;
    private readonly QuotaHistoryService _history;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SynchronizationContext _uiContext;
    private readonly int _uiThread = Environment.CurrentManagedThreadId;
    private readonly ITraySurface _tray;
    private readonly bool _preview;
    private Task _schedulerTask = Task.CompletedTask;
    private QuotaVisualState? _iconState;
    private string? _tooltip;
    private QuotaSnapshot? _snapshot;
    private AccountUsageHistory? _usageHistory;
    private string? _accountKey;
    private ManualRefreshStatus _manualStatus;
    private ResolvedTheme _theme;
    private bool _systemThemeSubscribed;
    private bool _loginInProgress;
    private volatile bool _shuttingDown;
    private bool _refreshing = true;
    private Form? _panel;
    private readonly List<Task> _records = [];
    private DashboardForm? Dashboard => _panel as DashboardForm;
    private DetailsForm? Classic => _panel as DetailsForm;
    internal Form? ActivePanel => _panel;
    internal QuotaSnapshot? Snapshot => _snapshot;
    internal bool PanelVisible => _panel?.Visible == true;

    public TrayApplicationContext(RefreshScheduler scheduler, StartupService startupService,
        BackgroundSettingsService backgroundSettingsService,
        AppSettingsService appSettingsService, IAccountUsageSource usageSource, IAccountAuthSource authSource,
        QuotaHistoryService quotaHistoryService, QuotaHistoryService? geminiHistory = null)
        : this(scheduler, startupService, backgroundSettingsService,
            appSettingsService, usageSource, authSource, quotaHistoryService, new TraySurface(), PreviewBuild,
            geminiHistory: geminiHistory)
    { }

#if QUOTA_PREVIEW
    private const bool PreviewBuild = true;
#else
    private const bool PreviewBuild = false;
#endif

    internal TrayApplicationContext(RefreshScheduler scheduler, StartupService startupService,
        BackgroundSettingsService backgroundSettingsService,
        AppSettingsService appSettingsService, IAccountUsageSource usageSource, IAccountAuthSource authSource,
        QuotaHistoryService quotaHistoryService, ITraySurface tray, bool preview,
        RefreshScheduler? geminiScheduler = null, QuotaHistoryService? geminiHistory = null,
        Func<LocalUsageRange, CancellationToken, Task<LocalUsageReport>>? geminiReader = null,
        Func<CancellationToken, Task<GeminiCredits?>>? creditsReader = null)
    {
        _scheduler = scheduler;
        _geminiScheduler = geminiScheduler ?? CreateGeminiScheduler();
        _geminiHistory = geminiHistory ?? new(TimeProvider.System);
        _readGemini = geminiReader ?? LocalUsageService.ForAntigravity().ReadAsync;
        _readCredits = creditsReader ?? new AntigravityQuotaSource().ReadCreditsAsync;
        _startupService = startupService;
        _backgroundSettingsService = backgroundSettingsService;
        _settings = appSettingsService;
        _usageSource = usageSource;
        _authSource = authSource;
        _history = quotaHistoryService;
        _tray = tray;
        _preview = preview;
        _uiContext = SynchronizationContext.Current as WindowsFormsSynchronizationContext
            ?? new WindowsFormsSynchronizationContext();
        if (SynchronizationContext.Current is not WindowsFormsSynchronizationContext)
            SynchronizationContext.SetSynchronizationContext(_uiContext);
        if (!preview) _startupService.Initialize();
        CreateMenu();
        _contextMenuController = new(_menu, _persistent);
        ApplyTheme();
        UpdateTray();
        _tray.Toggle += TogglePanel;
        _tray.Start(_menu);
        _scheduler.SnapshotChanged += OnSnapshotChanged;
        if (_usageSource is IAccountSessionSource sessions) sessions.AccountChanged += OnAccountChanged;
        SubscribeTheme();
        StartTimers();
        StartProvider();
    }

    private void Post(Action body)
    {
        if (_shuttingDown) return;
        try { _uiContext.Post(_ => { if (!_shuttingDown) body(); }, null); }
        catch (InvalidOperationException) when (_shuttingDown) { }
    }

    public void ShowDetails()
    {
        if (_shuttingDown) return;
        if (Environment.CurrentManagedThreadId == _uiThread) ShowDetailsCore();
        else Post(ShowDetailsCore);
    }

    private void TogglePanel()
    {
        if (PanelVisible) _panel!.Hide();
        else ShowDetailsCore();
    }

    private void CreatePanel()
    {
        if (_settings.ClassicLayout)
        {
            var classic = new DetailsForm();
            classic.RefreshRequested += OnClassicRefresh;
            classic.ConfigureCharts(_settings.ShowUsageHistory, _settings.ShowQuotaHistory);
            _panel = classic;
            classic.ApplyTheme(_theme);
        }
        else
        {
            var panel = new DashboardForm(geminiReader: _readGemini);
            panel.Command += OnCommand;
            panel.ClockTick += OnClock;
            _panel = panel;
            panel.ApplyTheme(_theme);
        }
        _panel.VisibleChanged += PanelVisibilityChanged;
        if (_settings.ClassicLayout || _settings.PanelTheme == PanelTheme.Original) ApplyBackground();
    }

    private void DisposePanel()
    {
        if (_panel == null) return;
        _panel.VisibleChanged -= PanelVisibilityChanged;
        if (Dashboard is { } panel)
        {
            panel.Command -= OnCommand;
            panel.ClockTick -= OnClock;
        }
        if (Classic is { } classic) classic.RefreshRequested -= OnClassicRefresh;
        _panel.Hide();
        _panel.Dispose();
        _panel = null;
        CancelTrend();
        CancelGeminiDays();
        CancelCredits();
    }

    private void PanelVisibilityChanged(object? sender, EventArgs e)
    {
        if (!PanelVisible)
        {
            CancelTrend();
            CancelGeminiDays();
            CancelCredits();
            Classic?.SetRefreshing(false);
        }
    }

    private void ShowDetailsCore()
    {
        if (_shuttingDown) return;
        if (_panel is null or { IsDisposed: true }) CreatePanel();
        UpdatePanel();
        var area = Screen.FromPoint(Control.MousePosition).WorkingArea;
        if (Dashboard is { } panel) panel.Open(area);
        else if (Classic is { } classic)
        {
            classic.ShowAnimatedAt(new(Math.Max(area.Left, area.Right - classic.Width - 12),
                Math.Max(area.Top, area.Bottom - classic.Height - 12)));
        }
        RefreshTrend();
        if (IsGemini)
        {
            RefreshGeminiDays(force: true);
            RefreshCredits();
        }
        if (_profileFailed && !_profilePending && DateTimeOffset.UtcNow - _lastProfile > TimeSpan.FromMinutes(1))
            RequestProfile();
    }

    private DetailsViewModel ViewModel() => DetailsViewModel.Create(_snapshot, _manualStatus,
        TimeZoneInfo.Local, _settings.RefreshInterval, _settings.Provider, _geminiIssue?.Title());

    private void UpdateTray()
    {
        var visual = QuotaVisualState.FromRemaining(_snapshot?.RemainingPercent);
        if (visual != _iconState)
        {
            _tray.SetIcon(visual);
            _iconState = visual;
        }
        var tooltip = ViewModel().TooltipText;
        if (tooltip != _tooltip)
        {
            _tray.SetTooltip(tooltip[..Math.Min(63, tooltip.Length)]);
            _tooltip = tooltip;
        }
        SyncChartOptions();
    }

    private void ApplyView()
    {
        if (_shuttingDown) return;
        UpdateTray();
        if (PanelVisible) UpdatePanel();
    }

    private void UpdatePanel()
    {
        var now = DateTimeOffset.Now;
        var daily = IsGemini ? _geminiDays : _usageHistory;
        var pending = IsGemini ? _dailyRead != null : _profilePending;
        var failed = IsGemini ? _dailyFailed : _profileFailed;
        if (Dashboard is { } panel)
        {
            panel.Update(s =>
            {
                if (s.Provider != _settings.Provider)
                    s = DashboardState.Initial with { Pinned = s.Pinned, MotionAllowed = s.MotionAllowed };
                var state = s with
                {
                    Provider = _settings.Provider,
                    GeminiIssue = _geminiIssue,
                    Credits = IsGemini ? _credits : null,
                    CreditsState = IsGemini && _settings.ShowGeminiCredits ? _creditsState : LoadState.Idle,
                    Snapshot = _snapshot,
                    Now = now,
                    PanelTheme = _settings.PanelTheme,
                    ScenePaused = _settings.ScenePaused,
                    QuotaStyle = _settings.QuotaStyle,
                    ShowTextShadow = _settings.ShowTextShadow,
                    Window = _settings.QuotaWindowMode,
                    ShowCloud = _settings.ShowUsageHistory,
                    ShowQuota = _settings.ShowQuotaHistory,
                    QuotaRange = _settings.QuotaRange,
                    Status = _manualStatus,
                    Interval = _settings.RefreshInterval,
                    Refreshing = _refreshing,
                    Refreshable = IsGemini || !_loginInProgress,
                    CloudPending = pending && daily == null,
                    CloudStale = failed && daily != null,
                    CloudUnavailable = failed && daily == null,
                    LocalDaysPartial = IsGemini && _dailyPartial,
                    QuotaPlot = _quotaPlot,
                    Resets = _trend.ResetCount,
                    SampleCount = _trend.SampleCount
                };
                return ReferenceEquals(s.DailySource, daily) && s.CloudRange == _settings.UsageRange
                    ? state : state.WithCloud(daily, _settings.UsageRange);
            });
        }
        if (Classic is { } classic)
        {
            classic.UpdateView(ViewModel(), QuotaVisualState.FromRemaining(_snapshot?.RemainingPercent));
            classic.SetRefreshing(_refreshing);
            classic.UpdateHistoryCharts(daily, _settings.UsageRange, _trend.Points,
                _settings.QuotaRange, TimeZoneInfo.Local, Selection.DisplayName, _trend.UsagePercent,
                IsGemini, _dailyPartial || _dailyFailed);
        }
    }

    private void ApplyBackground()
    {
        if (_panel == null) return;
        using var image = Classic != null || _settings.UseCustomCover ? _backgroundSettingsService.LoadImage() : null;
        Dashboard?.ApplyBackground(image, _backgroundSettingsService.CoverDarkness,
            _backgroundSettingsService.Placement, _settings.Scene);
        Classic?.ApplyBackground(image, _backgroundSettingsService.OverlayPercent);
    }

    private void ApplyTheme()
    {
        _theme = ThemeResolver.Resolve(_settings.ThemeMode);
        Dashboard?.ApplyTheme(_theme);
        Classic?.ApplyTheme(_theme);
        ThemeStyler.ApplyMenu(_menu, _theme);
        ThemeChanged?.Invoke(_theme);
    }

    private void SubscribeTheme()
    {
        try
        {
            SystemEvents.UserPreferenceChanged += PreferenceChanged;
            _systemThemeSubscribed = true;
        }
        catch (InvalidOperationException) { _systemThemeSubscribed = false; }
    }

    private void PreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_settings.ThemeMode == AppThemeMode.FollowSystem) Post(ApplyTheme);
    }

    protected override void ExitThreadCore()
    {
        if (_shuttingDown) return;
        _shuttingDown = true;
        _scheduler.SnapshotChanged -= OnSnapshotChanged;
        if (_usageSource is IAccountSessionSource sessions) sessions.AccountChanged -= OnAccountChanged;
        if (_systemThemeSubscribed) SystemEvents.UserPreferenceChanged -= PreferenceChanged;
        _lifetime.Cancel();
        _providerRun.Cancel();
        _profileRead?.Cancel();
        DisposePanel();
        _tray.Toggle -= TogglePanel;
        _tray.Dispose();
        _contextMenuController.Dispose();
        _menu.Dispose();
        _usageTimer.Dispose();
        _feedbackTimer.Dispose();
        try
        {
            var work = _records.Append(_schedulerTask).Append(_profileTask).Append(_signInRefresh).Append(_manualTask);
            Task.WhenAll(work).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) { }
        finally
        {
            _scheduler.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _geminiScheduler.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _providerRun.Dispose();
            _profileRead?.Dispose();
            _lifetime.Dispose();
            base.ExitThreadCore();
        }
    }
}
