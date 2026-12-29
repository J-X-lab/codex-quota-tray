using CodexQuota.Analytics;
using CodexQuota.Antigravity;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;

namespace CodexQuota.UI.Dashboard;

internal enum DashPage { Overview, Account, Device }
internal enum DashAction
{
    Overview, Account, Device, Refresh, Pin, Close, Theme, SignIn, Playback,
    FiveHours, Weekly, QuotaHour, QuotaSix, QuotaDay, QuotaWeek, QuotaMonth, QuotaToday,
    CloudWeek, CloudMonth, CloudQuarter,
    LocalHour, LocalSix, LocalDay, LocalWeek, LocalMonth, LocalToday,
    LocalRetry, PreviousModels, NextModels, ModelFirst, ModelSecond, ModelThird
}

internal enum PlotKind { Quota, Account, Device }
internal enum LoadState { Idle, Loading, Loaded, Failed }

internal sealed record DashboardState
{
    internal static DashboardState Initial => new();
    internal QuotaProvider Provider { get; init; }
    internal bool IsGemini => Provider == QuotaProvider.Gemini;
    internal bool IsGeminiDevice => IsGemini && Page == DashPage.Device;
    internal bool QuotaVisible => ShowQuota && (!IsGemini || Snapshot != null);
    internal bool Busy => IsGeminiDevice ? DeviceState == LoadState.Loading : Refreshing;
    internal GeminiIssue? GeminiIssue { get; init; }
    internal GeminiCredits? Credits { get; init; }
    internal LoadState CreditsState { get; init; }
    internal bool ShowGeminiCredits => IsGemini && Snapshot != null && CreditsState != LoadState.Idle;
    internal DateTimeOffset Now { get; init; } = DateTimeOffset.Now;
    internal QuotaSnapshot? Snapshot { get; init; }
    internal PanelTheme PanelTheme { get; init; }
    internal bool Themed => PanelTheme != PanelTheme.Original;
    internal bool HasLandscape => PanelTheme is PanelTheme.Ridge or PanelTheme.Tide;
    internal bool MotionAllowed { get; init; } = true;
    internal bool ScenePaused { get; init; }
    internal QuotaStyle QuotaStyle { get; init; } = QuotaStyle.AnimatedRing;
    internal bool ShowTextShadow { get; init; } = true;
    internal bool ShowQuota { get; init; } = true;
    internal bool ShowCloud { get; init; } = true;
    internal DashPage Page { get; init; }
    internal bool Pinned { get; init; }
    internal bool Refreshing { get; init; }
    internal bool Refreshable { get; init; } = true;
    internal ManualRefreshStatus Status { get; init; }
    internal TimeSpan Interval { get; init; } = TimeSpan.FromMinutes(1);
    internal QuotaHistoryWindowMode Window { get; init; } = QuotaHistoryWindowMode.FiveHour;
    internal QuotaHistoryRange QuotaRange { get; init; } = QuotaHistoryRange.Hours24;
    internal UsageHistoryRange CloudRange { get; init; } = UsageHistoryRange.Days30;
    internal LocalUsageRange LocalRange { get; init; } = LocalUsageRange.Hours24;
    internal LoadState DeviceState { get; init; }
    internal LocalUsageReport? Device { get; init; }
    internal LocalUsageDay? SelectedDay { get; private init; }
    internal ModelUsage? SelectedModel { get; init; }
    internal int ModelOffset { get; init; }
    internal AccountUsageHistory? DailySource { get; private init; }
    internal AccountUsageSummary? Summary => IsGemini ? null : DailySource?.Summary;
    internal bool LocalDaysPartial { get; init; }
    internal CloudReport Cloud { get; init; } = CloudReport.Create(null, UsageHistoryRange.Days30);
    internal bool CloudPending { get; init; }
    internal bool CloudUnavailable { get; init; }
    internal bool CloudStale { get; init; }
    internal int SampleCount { get; init; }
    internal int Resets { get; init; }
    internal PlotSeries QuotaPlot { get; init; } = PlotSeries.Empty;
    internal PlotSeries CloudPlot { get; init; } = PlotSeries.Empty;
    internal PlotSeries LocalPlot { get; init; } = PlotSeries.Empty;
    internal QuotaHistoryWindowSelection Selection => QuotaHistoryWindowSelector.Resolve(Snapshot, Window);
    internal bool HasVoucher => Snapshot?.Benefits is { ResetCount: > 0 } info &&
        (info.NextResetExpiry is null || info.NextResetExpiry > Now);
    internal bool ExpiredBatch => Snapshot?.Benefits is { ResetCount: > 1, NextResetExpiry: { } expiry } && expiry <= Now;
    internal SessionContext? RecentContext => IsGemini && Snapshot?.Context is { } context &&
        context.ObservedAt <= Now && Now - context.ObservedAt <= AntigravityStatusLine.MaxAge ? context : null;
    internal bool HasExtras => ExpiredBatch || HasVoucher || Snapshot?.Benefits?.CreditBalance > 0 ||
        RecentContext != null || ShowGeminiCredits;
    internal IReadOnlyList<ModelUsage> ModelRows => SelectedDay?.Models ?? Device?.Models ?? [];
    internal bool ShowModelPages => ModelRows.Count > 3;
    internal TokenTotals? LocalTotals => SelectedDay?.Bucket.Totals ??
        (Device?.Totals.Responses > 0 ? Device.Totals : null);
    internal TokenTotals ModelTotals(ModelUsage model) =>
        SelectedDay is { } day ? model.ByBucket[day.Index] : model.Totals;
    internal TokenTotals? DisplayedTotals => SelectedModel is { } model ? ModelTotals(model) : LocalTotals;

    internal PlotSeries Series(PlotKind kind) => kind switch
    {
        PlotKind.Quota => QuotaPlot,
        PlotKind.Account => CloudPlot,
        _ => LocalPlot
    };

    internal DashboardState WithCloud(AccountUsageHistory? history, UsageHistoryRange range)
    {
        var cloud = CloudReport.Create(history, range);
        return this with
        {
            CloudRange = range,
            DailySource = history,
            Cloud = cloud,
            CloudPlot = PlotSeries.Daily(cloud)
        };
    }

    internal DashboardState WithLocal(LocalUsageReport report)
    {
        // A refresh after midnight shifts the bucket indexes. Follow the Beijing date.
        LocalUsageDay? day = null;
        if (SelectedDay != null && report.Range == LocalRange && report.Totals.Responses > 0)
        {
            var index = Enumerable.Range(0, report.Buckets.Count)
                .FirstOrDefault(i => report.Buckets[i].Start == SelectedDay.Bucket.Start, -1);
            if (index >= 0) day = report.ForDay(index);
        }
        return (this with
        {
            Device = report,
            DeviceState = LoadState.Loaded,
            LocalRange = report.Range,
            SelectedDay = day
        }).BindModels(day == null && SelectedDay != null ? 0 : ModelOffset);
    }

    internal DashboardState SelectDay(int? index)
    {
        if (index == SelectedDay?.Index) return this;
        var day = index is { } i && Device is { HasDailyBuckets: true } report ? report.ForDay(i) : null;
        var next = this with { SelectedDay = day, ModelOffset = 0 };
        return SelectedModel == null ? next : next.BindModels(0);
    }

    private DashboardState BindModels(int offset)
    {
        var rows = ModelRows;
        offset = Math.Clamp(offset, 0, Math.Max(0, (rows.Count - 1) / 3 * 3));
        ModelUsage? selection = null;
        if (SelectedModel != null)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].Model != SelectedModel.Model) continue;
                selection = rows[i];
                offset = i / 3 * 3;
                break;
            }
        }
        return (this with { ModelOffset = offset }).Filter(selection);
    }

    internal DashboardState Filter(ModelUsage? model) => this with
    {
        SelectedModel = model,
        LocalPlot = Device is null ? PlotSeries.Empty : PlotSeries.Local(model is null ? Device : Device.ForModel(model))
    };
}
