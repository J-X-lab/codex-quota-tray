using CodexQuota.Domain;
using CodexQuota.Codex;
using CodexQuota.Refresh;
using CodexQuota.SystemIntegration;
using CodexQuota.UI.Dashboard;

namespace CodexQuota.UI;

public sealed partial class TrayApplicationContext
{
    private readonly System.Windows.Forms.Timer _usageTimer = new() { Interval = 1_800_000 };
    private readonly System.Windows.Forms.Timer _feedbackTimer = new() { Interval = 3_000 };
    private CancellationTokenSource? _profileRead;
    private Task _profileTask = Task.CompletedTask;
    private long _profileGeneration;
    private bool _profileFailed;
    private bool _profilePending;
    private bool _verifyWhenIdle;
    private bool _usageWhenIdle;
    private DateTimeOffset _lastProfile;
    private string? _stamp;
    private string? _identityStamp;
    private bool _signedOut;
    private bool _refreshOnSignIn;
    private Task _signInRefresh = Task.CompletedTask;
    private QuotaSnapshot? _unverified;
    private int _manualRequest;
    private int _session;

    private async Task RunSchedulerAsync(CancellationToken token)
    {
        try { await _scheduler.RunAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void OnSnapshotChanged(object? sender, QuotaSnapshot snapshot)
    {
        var session = Volatile.Read(ref _session);
        Post(() =>
        {
            if (session != _session && (snapshot.AccountStamp == null || snapshot.AccountStamp != _identityStamp)) return;
            if (_signedOut)
            {
                // An external re-login can change the account without sending an update to this process.
                _unverified = snapshot;
                RequestProfile();
                return;
            }
            if (_stamp != null && snapshot.AccountStamp != null && _stamp != snapshot.AccountStamp)
            {
                ResetSession();
                RequestProfile();
            }
            var window = Selection.WindowDurationMinutes;
            _stamp = snapshot.AccountStamp ?? _stamp;
            _snapshot = snapshot;
            if (_identityStamp != null && snapshot.AccountStamp != null && _identityStamp != snapshot.AccountStamp)
            {
                ResetSession();
                _unverified = snapshot;
                RequestProfile();
                return;
            }
            if (Selection.WindowDurationMinutes != window) ClearTrend();
            ApplyView();
            if (_usageSource is IAccountSessionSource && (_identityStamp == null || snapshot.AccountStamp == null))
                RequestProfile(identityOnly: true);
            else RecordSnapshot();
        });
    }

    private void OnAccountChanged(bool signedIn) => Post(() =>
    {
        _signedOut = !signedIn;
        ResetSession();
        _refreshOnSignIn = signedIn && !_loginInProgress;
        if (_refreshOnSignIn) RequestProfile();
    });

    private async Task SyncSignedInQuotaAsync(CancellationToken token)
    {
        try { await _scheduler.RefreshManualAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void ClearAccountView()
    {
        Interlocked.Increment(ref _session);
        _accountKey = null;
        _stamp = null;
        _identityStamp = null;
        _unverified = null;
        _verifyWhenIdle = false;
        _usageWhenIdle = false;
        _usageHistory = null;
        _snapshot = null;
        _manualStatus = ManualRefreshStatus.None;
        _feedbackTimer.Stop();
        ClearTrend();
    }

    private void ResetSession()
    {
        _profileGeneration++;
        _profileRead?.Cancel();
        _profilePending = false;
        _profileFailed = false;
        ClearAccountView();
        ApplyView();
    }

    private void StartTimers()
    {
        _usageTimer.Tick += (_, _) => RequestProfile();
        _usageTimer.Start();
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer.Stop();
            _manualStatus = ManualRefreshStatus.None;
            ApplyView();
        };
    }

    private void RequestProfile(bool identityOnly = false)
    {
        if (_shuttingDown) return;
        if (_profilePending)
        {
            // Legacy servers may return the quota after account/read but before usage/read.
            // Confirm identity again once, without issuing a second usage query.
            if (!identityOnly) _usageWhenIdle = true;
            else if (_snapshot?.AccountStamp == null) _verifyWhenIdle = true;
            return;
        }
        _profileRead?.Dispose();
        _profileRead = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _profilePending = true;
        if (!identityOnly) _lastProfile = DateTimeOffset.UtcNow;
        var generation = ++_profileGeneration;
        var token = _profileRead.Token;
        var knownKey = _accountKey;
        _profileTask = Task.Run(() => ReadProfileAsync(generation, token, identityOnly, knownKey), token);
    }

    private async Task ReadProfileAsync(long generation, CancellationToken token, bool identityOnly, string? knownKey)
    {
        var syncUsage = !identityOnly;
        try
        {
            var identity = _usageSource is IAccountSessionSource sessions ?
                await sessions.ReadIdentityAsync(token).ConfigureAwait(false) :
                new AccountIdentity(await _usageSource.ReadAccountKeyAsync(token).ConfigureAwait(false), null);
            var key = identity.Key;
            syncUsage |= key != knownKey;
            Post(() => AcceptKey(generation, identity, syncUsage));
            if (key == null || !syncUsage) return;
            var usage = await _usageSource.ReadUsageAsync(token).ConfigureAwait(false);
            Post(() =>
            {
                if (generation != _profileGeneration || key != _accountKey) return;
                _usageHistory = usage;
                _profileFailed = false;
                FinishProfile(syncUsage: true);
                _usageTimer.Interval = 1_800_000;
                ApplyView();
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            Post(() =>
            {
                if (generation != _profileGeneration) return;
                // A quota-only identity check says nothing about the last daily usage sync.
                if (syncUsage)
                {
                    _profileFailed = true;
                    _usageTimer.Interval = 300_000;
                }
                FinishProfile(syncUsage);
                ApplyView();
            });
        }
    }

    private void FinishProfile(bool syncUsage)
    {
        _profilePending = false;
        // A concurrent full refresh is covered only if this request also fetched usage.
        var needUsage = _usageWhenIdle && !syncUsage;
        _usageWhenIdle = false;
        if (!_verifyWhenIdle && !needUsage) return;
        _verifyWhenIdle = false;
        RequestProfile(identityOnly: !needUsage);
    }

    private void AcceptKey(long generation, AccountIdentity identity, bool syncUsage)
    {
        if (generation != _profileGeneration) return;
        if (identity.Key == null)
        {
            _signedOut = true;
            ResetSession();
            return;
        }
        _signedOut = false;
        var changed = _accountKey != null && _accountKey != identity.Key;
        if (changed || (_stamp != null && identity.Stamp != null && _stamp != identity.Stamp))
            ClearAccountView();
        var first = _accountKey == null;
        _accountKey = identity.Key;
        _identityStamp = identity.Stamp;
        if (_unverified is { } pending && pending.AccountStamp != null && pending.AccountStamp == identity.Stamp)
        {
            _snapshot = pending;
            _stamp = pending.AccountStamp;
        }
        _unverified = null;
        if (!_verifyWhenIdle && (first || _snapshot?.AccountStamp == null || _identityStamp == null))
            RecordSnapshot();
        if (_refreshOnSignIn)
        {
            _refreshOnSignIn = false;
            if (_snapshot == null && _signInRefresh.IsCompleted)
                _signInRefresh = SyncSignedInQuotaAsync(_lifetime.Token);
        }
        if (!syncUsage) FinishProfile(syncUsage: false);
        ApplyView();
    }

    private void OnRefreshStateChanged(object? sender, RefreshStateChangedEventArgs e)
    {
        Post(() =>
        {
            _refreshing = e.IsRefreshing;
            if (!PanelVisible) return;
            Dashboard?.Update(s => s with { Refreshing = _refreshing });
            Classic?.SetRefreshing(_refreshing);
        });
    }

    private async void OnClassicRefresh(object? sender, EventArgs e) => await RefreshManuallyAsync();

    private async Task RefreshManuallyAsync()
    {
        if (_manualStatus == ManualRefreshStatus.Refreshing || _shuttingDown) return;
        _feedbackTimer.Stop();
        _manualStatus = ManualRefreshStatus.Refreshing;
        RequestProfile();
        if (PanelVisible) UpdatePanel();
        else ShowDetailsCore();
        var request = ++_manualRequest;
        try
        {
            var outcome = await _scheduler.RefreshManualAsync(_lifetime.Token).ConfigureAwait(false);
            Post(() => CompleteManualRefresh(request, outcome.Succeeded));
        }
        catch (OperationCanceledException) when (_shuttingDown) { }
    }

    private void CompleteManualRefresh(int request, bool success)
    {
        if (_shuttingDown || request != _manualRequest) return;
        success &= _snapshot != null;
        _manualStatus = success ? ManualRefreshStatus.Success : ManualRefreshStatus.Failure;
        ApplyView();
        _feedbackTimer.Start();
    }
}
