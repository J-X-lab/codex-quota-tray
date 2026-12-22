namespace CodexQuota.Domain;

internal static class BeijingTime
{
    internal static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone(
        "UTC+08:00", TimeSpan.FromHours(8), "北京时间", "北京时间");

    internal static DateTimeOffset StartOfDay(DateTimeOffset instant) =>
        new(TimeZoneInfo.ConvertTime(instant, Zone).Date, Zone.BaseUtcOffset);
}
