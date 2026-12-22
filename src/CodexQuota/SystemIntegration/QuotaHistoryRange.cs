using CodexQuota.Domain;

namespace CodexQuota.SystemIntegration;

public enum QuotaHistoryRange
{
    Today,
    Hour1,
    Hours6,
    Hours24,
    Days7,
    Days30
}

internal static class QuotaHistoryRangeExtensions
{
    internal static TimeZoneInfo ChartTimeZone(this QuotaHistoryRange range, TimeZoneInfo local) =>
        range is QuotaHistoryRange.Today or QuotaHistoryRange.Days7 or QuotaHistoryRange.Days30
            ? BeijingTime.Zone : local;
}
