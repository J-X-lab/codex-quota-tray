using CodexQuota.Analytics;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;
using CodexQuota.UI.Dashboard;

namespace CodexQuota.UI;

public sealed partial class TrayApplicationContext
{
    // Share one bounded, incremental reader with the device page. No conversation data
    // is loaded by the quota polling loop while the panel is closed.
    private readonly Func<LocalUsageRange, CancellationToken, Task<LocalUsageReport>> _readGemini;
    private CancellationTokenSource? _dailyRead;
    private AccountUsageHistory? _geminiDays;
    private bool _dailyPartial;
    private bool _dailyFailed;
    private long? _dailyReadAt;
    private DateTimeOffset? _dailyAsOf;

    private void CancelGeminiDays(bool clear = false)
    {
        _dailyRead?.Cancel();
        _dailyRead = null;
        if (!clear) return;
        _geminiDays = null;
        _dailyAsOf = null;
        _dailyReadAt = null;
        _dailyFailed = _dailyPartial = false;
    }

    private async void RefreshGeminiDays(bool force = false)
    {
        if (!IsGemini || _shuttingDown || !PanelVisible || !_settings.ShowUsageHistory ||
            Dashboard?.State.Page == DashPage.Device)
        {
            CancelGeminiDays();
            // The device view can refresh the shared reader before the next clock tick.
            // Aggregate its latest rows immediately on return to the overview.
            _dailyReadAt = null;
            return;
        }

        if (_dailyRead != null) return;
        var midnight = BeijingTime.StartOfDay(DateTimeOffset.UtcNow);
        if (_dailyAsOf < midnight) CancelGeminiDays(clear: true);
        if (!force && _dailyReadAt is { } ticks && Environment.TickCount64 - ticks < 55_000) return;

        var range = _settings.UsageRange switch
        {
            UsageHistoryRange.Days7 => LocalUsageRange.Days7,
            UsageHistoryRange.Days90 => LocalUsageRange.Days90,
            _ => LocalUsageRange.Days30
        };
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_providerRun.Token);
        _dailyRead = request;
        _dailyFailed = false;
        UpdatePanel();
        try
        {
            var report = await _readGemini(range, request.Token);
            if (request.IsCancellationRequested || _dailyRead != request || report.Range != range) return;
            // The report already has Beijing calendar days through today, including missing days.
            // Keep an empty history distinct from a period of zero use.
            _geminiDays = report.Totals.Responses == 0 ? null : new AccountUsageHistory(
                report.Buckets.Select(bucket => new DailyTokenUsage(
                    DateOnly.FromDateTime(bucket.Start.Date), bucket.Totals.Total)).ToArray(),
                new AccountUsageSummary(null, null, null, null, null));
            _dailyPartial = report.IsPartial;
            _dailyAsOf = report.AsOf;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or System.Security.SecurityException or OverflowException)
        {
            if (_dailyRead == request) _dailyFailed = true;
        }
        finally
        {
            if (_dailyRead == request)
            {
                _dailyRead = null;
                _dailyReadAt = Environment.TickCount64;
                ApplyView();
            }
        }
    }

    private void ChangeUsageRange(UsageHistoryRange range)
    {
        if (_settings.UsageRange == range) return;
        _settings.SetUsageRange(range);
        if (!IsGemini) return;
        CancelGeminiDays(clear: true);
        RefreshGeminiDays();
    }
}
