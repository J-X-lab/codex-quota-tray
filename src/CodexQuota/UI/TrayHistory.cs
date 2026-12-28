using CodexQuota.Domain;
using CodexQuota.SystemIntegration;
using CodexQuota.UI.Dashboard;

namespace CodexQuota.UI;

public sealed partial class TrayApplicationContext
{
    private readonly object _trendGate = new();
    private CancellationTokenSource? _trendRead;
    private long _trendGeneration;
    private QuotaHistoryTrend _trend = new([], null, 0, 0);
    private PlotSeries _quotaPlot = PlotSeries.Empty;
    private readonly QuotaHistoryService _geminiHistory;
    private QuotaHistoryService _geminiSession = new(TimeProvider.System);
    private QuotaHistoryService ActiveHistory => !IsGemini ? _history :
        _snapshot?.AccountStamp == null ? _geminiSession : _geminiHistory;
    private string? HistoryKey => IsGemini ? _snapshot?.AccountStamp ?? "agy-session" : _accountKey;
    private QuotaHistoryWindowSelection Selection =>
        QuotaHistoryWindowSelector.Resolve(_snapshot, _settings.QuotaWindowMode);

    private void RecordSnapshot()
    {
        if (HistoryKey is not { } key || _snapshot == null) return;
        _records.RemoveAll(t => t.IsCompleted);
        _records.Add(WriteAsync(ActiveHistory, key, _snapshot, _session));
    }

    private async Task WriteAsync(QuotaHistoryService history, string key, QuotaSnapshot snapshot, int session)
    {
        try
        {
            await history.RecordAsync(key, snapshot).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A failed local append must not turn a successful account refresh into a failure.
        }
        Post(() => { if (session == _session && snapshot == _snapshot) RefreshTrend(); });
    }

    private void OnClock()
    {
        if (Dashboard?.State.Page == DashPage.Overview) RefreshTrend();
        else CancelTrend();
        if (IsGemini)
        {
            RefreshGeminiDays();
            RefreshCredits();
        }
    }

    private void ClearTrend()
    {
        CancelTrend();
        _trend = new([], null, 0, 0);
        _quotaPlot = PlotSeries.Empty;
    }

    private void CancelTrend()
    {
        ++_trendGeneration;
        lock (_trendGate)
        {
            _trendRead?.Cancel();
            _trendRead = null;
        }
    }

    private async void RefreshTrend()
    {
        if (!PanelVisible || _shuttingDown || !_settings.ShowQuotaHistory ||
            Dashboard?.State.Page is DashPage.Account or DashPage.Device ||
            HistoryKey is not { Length: > 0 } key || Selection.WindowDurationMinutes is not > 0) return;
        CancelTrend();
        var generation = _trendGeneration;
        var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        lock (_trendGate) _trendRead = request;
        var now = DateTimeOffset.Now;
        var range = _settings.QuotaRange;
        var duration = Selection.WindowDurationMinutes.Value;
        var pinned = Dashboard is { Probe: { Locked: true, Kind: PlotKind.Quota } probe } panel
            ? panel.State.QuotaPlot.Points[probe.Index].Key : null;
        try
        {
            var trend = await ActiveHistory.GetTrendAsync(key, range, now, TimeZoneInfo.Local,
                duration, cancellationToken: request.Token, pinnedUtcTicks: pinned).ConfigureAwait(false);
            var (start, end) = QuotaHistoryService.GetRange(range, now, TimeZoneInfo.Local);
            var series = PlotSeries.Quota(trend, start, end, range.ChartTimeZone(TimeZoneInfo.Local));
            Post(() =>
            {
                if (!PanelVisible || generation != _trendGeneration) return;
                _trend = trend;
                _quotaPlot = series;
                UpdatePanel();
            });
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Post(() => { if (generation == _trendGeneration) { ClearTrend(); ApplyView(); } });
        }
        finally
        {
            lock (_trendGate)
            {
                if (ReferenceEquals(_trendRead, request)) _trendRead = null;
                request.Dispose();
            }
        }
    }
}
