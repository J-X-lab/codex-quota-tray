using CodexQuota.Domain;
using CodexQuota.SystemIntegration;

namespace CodexQuota.UI;

public enum ManualRefreshStatus
{
    None,
    Refreshing,
    Success,
    Failure
}

public enum FooterTone
{
    Neutral,
    Success,
    Failure
}

public sealed record QuotaWindowViewModel(
    string Name,
    int UsedPercent,
    int RemainingPercent,
    string UsedText,
    string RemainingText,
    string WindowText,
    string ResetText);

public sealed record DetailsViewModel(
    string Title,
    string RemainingText,
    int RemainingPercent,
    string UsedText,
    string WindowText,
    string ResetText,
    string FooterText,
    FooterTone FooterTone,
    string TooltipText,
    string PrimaryWindowName,
    QuotaWindowViewModel? SecondaryWindow)
{
    public static DetailsViewModel Create(
        QuotaSnapshot? snapshot,
        ManualRefreshStatus refreshStatus,
        TimeZoneInfo timeZone,
        TimeSpan? refreshInterval = null,
        QuotaProvider provider = QuotaProvider.Codex,
        string? unavailable = null)
    {
        DateTimeOffset? observedTime = snapshot is null
            ? null
            : TimeZoneInfo.ConvertTime(snapshot.ObservedAt, timeZone);
        var footer = refreshStatus switch
        {
            ManualRefreshStatus.Refreshing => ("正在刷新…", FooterTone.Neutral),
            ManualRefreshStatus.Success =>
                ($"刷新成功 · {observedTime:HH:mm}", FooterTone.Success),
            ManualRefreshStatus.Failure when snapshot is null =>
                (unavailable == null ? $"刷新失败，请检查 {provider} 登录" : $"刷新失败 · {unavailable}", FooterTone.Failure),
            ManualRefreshStatus.Failure =>
                ("刷新失败，已保留上次数据", FooterTone.Failure),
            _ when observedTime is not null =>
                ($"最后更新 {observedTime:HH:mm} · {IntervalText(refreshInterval)}自动刷新", FooterTone.Neutral),
            _ => (unavailable ?? "等待首次同步", FooterTone.Neutral)
        };
        var resetText = FormatReset(snapshot?.ResetsAt, timeZone);
        var primaryWindowName = FormatWindowName(snapshot?.WindowDurationMinutes);
        var secondaryWindow = CreateSecondaryWindow(snapshot?.SecondaryWindow, timeZone);
        var tooltipText = snapshot switch
        {
            null when unavailable != null => $"{provider} · {unavailable}",
            null => $"{provider} 额度",
            _ when secondaryWindow is not null =>
                $"{provider} {primaryWindowName}剩余 {snapshot.RemainingPercent}% · " +
                $"{secondaryWindow.Name}剩余 {secondaryWindow.RemainingText}",
            _ when provider == QuotaProvider.Gemini =>
                $"{provider} {primaryWindowName}剩余 {snapshot.RemainingPercent}%" +
                (snapshot.ResetsAt == null ? "" : $" · 重置 {resetText}"),
            _ => $"{provider} 剩余 {snapshot.RemainingPercent}% · 重置 {resetText}"
        };
        var title = snapshot is null
            ? $"{provider} 主额度"
            : $"{provider} {FormatTitleWindowName(primaryWindowName)}";

        return new DetailsViewModel(
            Title: title,
            RemainingText: snapshot is null ? "--" : $"{snapshot.RemainingPercent}%",
            RemainingPercent: snapshot?.RemainingPercent ?? 0,
            UsedText: snapshot is null ? "--" : $"{snapshot.UsedPercent}%",
            WindowText: FormatWindow(snapshot?.WindowDurationMinutes),
            ResetText: resetText,
            FooterText: footer.Item1,
            FooterTone: footer.Item2,
            TooltipText: tooltipText,
            PrimaryWindowName: primaryWindowName,
            SecondaryWindow: secondaryWindow);
    }

    internal static string IntervalText(TimeSpan? interval) => interval?.TotalSeconds switch
    {
        null or 60 => "每分钟",
        < 60 => $"每 {interval.Value.TotalSeconds:0} 秒",
        _ => $"每 {interval.Value.TotalMinutes:0} 分钟"
    };

    private static QuotaWindowViewModel? CreateSecondaryWindow(
        QuotaWindowSnapshot? window,
        TimeZoneInfo timeZone) =>
        window is null
            ? null
            : new QuotaWindowViewModel(
                Name: FormatWindowName(window.WindowDurationMinutes),
                UsedPercent: window.UsedPercent,
                RemainingPercent: window.RemainingPercent,
                UsedText: $"{window.UsedPercent}%",
                RemainingText: $"{window.RemainingPercent}%",
                WindowText: FormatWindow(window.WindowDurationMinutes),
                ResetText: FormatReset(window.ResetsAt, timeZone));

    private static string FormatWindowName(long? minutes) => minutes switch
    {
        10080 => "周额度",
        null => "主额度",
        _ => FormatWindow(minutes)
    };

    private static string FormatTitleWindowName(string windowName) =>
        windowName.EndsWith("额度", StringComparison.Ordinal)
            ? windowName
            : $"{windowName}额度";

    private static string FormatWindow(long? minutes) => minutes switch
    {
        null => "--",
        > 0 when minutes.Value % 1440 == 0 => $"{minutes.Value / 1440} 天",
        > 0 when minutes.Value % 60 == 0 => $"{minutes.Value / 60} 小时",
        > 0 => $"{minutes.Value} 分钟",
        _ => "--"
    };

    private static string FormatReset(DateTimeOffset? resetTime, TimeZoneInfo timeZone) =>
        resetTime is null
            ? "--"
            : TimeZoneInfo.ConvertTime(resetTime.Value, timeZone).ToString("yyyy-MM-dd HH:mm");
}
