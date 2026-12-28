using CodexQuota.Antigravity;
using CodexQuota.Refresh;
using CodexQuota.SystemIntegration;

namespace CodexQuota.UI;

public sealed partial class TrayApplicationContext
{
    private readonly RefreshScheduler _geminiScheduler;
    private CancellationTokenSource _providerRun = new();
    private Task _manualTask = Task.CompletedTask;
    private GeminiIssue? _geminiIssue;
    private bool IsGemini => _settings.Provider == QuotaProvider.Gemini;
    private RefreshScheduler ActiveScheduler => IsGemini ? _geminiScheduler : _scheduler;

    private static RefreshScheduler CreateGeminiScheduler()
    {
        var delay = new SystemAsyncDelay();
        return new(new RefreshCoordinator(new AntigravityQuotaSource(), delay), delay);
    }

    private void SwitchProvider(QuotaProvider provider)
    {
        if (_settings.Provider == provider || _shuttingDown) return;
        _settings.SetProvider(provider);
        CancelGeminiDays(clear: true);
        CancelCredits(clear: true);
        _geminiSession = new(TimeProvider.System);
        _providerRun.Cancel();
        _providerRun.Dispose();
        _providerRun = new();
        _manualRequest++;
        _refreshing = true;
        _signedOut = false;
        _refreshOnSignIn = false;
        _geminiIssue = null;
        Classic?.ConfigureCharts(_settings.ShowUsageHistory, _settings.ShowQuotaHistory);
        ResetSession();
        StartProvider();
        if (IsGemini) RefreshGeminiDays();
    }

    private void StartProvider()
    {
        var scheduler = ActiveScheduler;
        if (scheduler.RefreshInterval != _settings.RefreshInterval)
            scheduler.SetRefreshInterval(_settings.RefreshInterval);
        var token = _providerRun.Token;
        var previous = Task.WhenAll(_schedulerTask, _manualTask, _signInRefresh);
        _schedulerTask = Task.Run(async () =>
        {
            // A scheduler owns a single timer loop, even when switching back and forth rapidly.
            await previous.ConfigureAwait(false);
            if (token.IsCancellationRequested) return;
            scheduler.RefreshStateChanged += Refreshing;
            if (scheduler == _geminiScheduler) scheduler.RefreshCompleted += GeminiCompleted;
            try { await scheduler.RunAsync(token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally
            {
                scheduler.RefreshStateChanged -= Refreshing;
                scheduler.RefreshCompleted -= GeminiCompleted;
            }
        });
        _usageTimer.Enabled = !IsGemini;
        if (!IsGemini) RequestProfile();

        void Refreshing(object? sender, RefreshStateChangedEventArgs e) => Post(() =>
        {
            if (token.IsCancellationRequested) return;
            _refreshing = e.IsRefreshing;
            if (!PanelVisible) return;
            Dashboard?.Update(s => s with { Refreshing = _refreshing });
            Classic?.SetRefreshing(_refreshing);
        });

        void GeminiCompleted(RefreshOutcome result) => Post(() =>
        {
            if (token.IsCancellationRequested) return;
            if (result.Succeeded)
            {
                if (!SameCreditsScope(_snapshot, result.Snapshot)) CancelCredits(clear: true);
                var previousStamp = _snapshot?.AccountStamp;
                var window = Selection.WindowDurationMinutes;
                _snapshot = result.Snapshot;
                _geminiIssue = null;
                if (previousStamp != _snapshot?.AccountStamp)
                    _geminiSession = new(TimeProvider.System);
                if (previousStamp != _snapshot?.AccountStamp || window != Selection.WindowDurationMinutes)
                    ClearTrend();
                RecordSnapshot();
            }
            else
            {
                var issue = (result.Error as GeminiUsageException)?.Issue ?? GeminiIssue.Unavailable;
                // A transient error may keep this session's last reading. Never show a signed-out user's quota.
                if (issue != GeminiIssue.Unavailable)
                {
                    _snapshot = null;
                    CancelCredits(clear: true);
                    _geminiSession = new(TimeProvider.System);
                    ClearTrend();
                }
                if (_snapshot == null && (_geminiIssue == null || issue != GeminiIssue.Unavailable))
                    _geminiIssue = issue;
            }
            ApplyView();
            if (PanelVisible) RefreshGeminiDays();
            if (result.Succeeded && PanelVisible)
                RefreshCredits(force: _manualStatus == ManualRefreshStatus.Refreshing);
        });
    }
}

internal static class GeminiIssueText
{
    internal static string Title(this GeminiIssue issue) => issue switch
    {
        GeminiIssue.VerifyAccount => "请验证 Google 账号",
        GeminiIssue.SignIn => "请登录 Antigravity",
        GeminiIssue.ApiKey => "API Key 无订阅额度",
        GeminiIssue.OldCli => "请更新 Antigravity",
        GeminiIssue.MissingCli => "未安装 Antigravity CLI",
        GeminiIssue.NoQuota => "未返回 Gemini 额度",
        _ => "暂时无法读取额度"
    };

    internal static string Hint(this GeminiIssue issue) => issue switch
    {
        GeminiIssue.VerifyAccount => "运行 agy usage 获取验证链接",
        GeminiIssue.SignIn => "在终端运行 agy 登录后刷新",
        GeminiIssue.ApiKey => "请在 agy 中使用 Google 账号",
        GeminiIssue.OldCli => "在终端运行 agy update",
        GeminiIssue.MissingCli => "安装后在终端运行 agy 登录",
        GeminiIssue.NoQuota => "在终端运行 agy usage 检查",
        _ => "请检查网络或 agy 登录状态"
    };

    internal static string Footer(this GeminiIssue issue) => issue switch
    {
        GeminiIssue.VerifyAccount => "完成验证后点击刷新",
        GeminiIssue.SignIn or GeminiIssue.ApiKey => "登录后点击刷新",
        GeminiIssue.MissingCli or GeminiIssue.OldCli => "安装或更新后点击刷新",
        _ => "暂未获取额度，稍后可重试"
    };
}
