using CodexQuota.Antigravity;
using CodexQuota.Domain;
using CodexQuota.UI.Dashboard;

namespace CodexQuota.UI;

public sealed partial class TrayApplicationContext
{
    private readonly Func<CancellationToken, Task<GeminiCredits?>> _readCredits;
    private CancellationTokenSource? _creditsRequest;
    private GeminiCredits? _credits;
    private LoadState _creditsState;
    private long? _creditsAt;

    // A change of account, or of an anonymous account's active windows, invalidates the balance.
    private static bool SameCreditsScope(QuotaSnapshot? before, QuotaSnapshot? after)
    {
        if (before == null || after == null || before.AccountStamp != after.AccountStamp) return false;
        return after.AccountStamp != null ||
            before.WindowDurationMinutes == after.WindowDurationMinutes && before.ResetsAt == after.ResetsAt &&
            before.SecondaryWindow?.ResetsAt == after.SecondaryWindow?.ResetsAt;
    }

    private void CancelCredits(bool clear = false)
    {
        _creditsRequest?.Cancel();
        _creditsRequest = null;
        if (_creditsState == LoadState.Loading)
        {
            _creditsState = _credits == null ? LoadState.Idle : LoadState.Loaded;
            if (_credits == null) _creditsAt = null;
        }
        if (!clear) return;
        _credits = null;
        _creditsAt = null;
        _creditsState = LoadState.Idle;
    }

    private async void RefreshCredits(bool force = false)
    {
        if (_shuttingDown || !IsGemini || !_settings.ShowGeminiCredits || _snapshot == null ||
            !PanelVisible || Dashboard?.State.Page != DashPage.Overview)
        {
            CancelCredits();
            return;
        }
        if (_creditsRequest != null || !force && _creditsAt is { } ticks &&
            Environment.TickCount64 - ticks < 15 * 60_000) return;

        using var request = CancellationTokenSource.CreateLinkedTokenSource(_providerRun.Token);
        _creditsRequest = request;
        _creditsState = LoadState.Loading;
        UpdatePanel();
        try
        {
            var credits = await _readCredits(request.Token);
            if (request.IsCancellationRequested || _creditsRequest != request) return;
            _credits = credits;
            _creditsState = LoadState.Loaded;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or System.Security.SecurityException or System.ComponentModel.Win32Exception
            or System.Text.Json.JsonException or TimeoutException or NotSupportedException)
        {
            if (_creditsRequest != request) return;
            _credits = null;
            _creditsState = LoadState.Failed;
        }
        finally
        {
            if (_creditsRequest == request)
            {
                _creditsRequest = null;
                _creditsAt = Environment.TickCount64;
                ApplyView();
            }
        }
    }
}
