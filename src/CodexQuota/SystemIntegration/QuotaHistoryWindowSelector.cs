using CodexQuota.Domain;

namespace CodexQuota.SystemIntegration;

public sealed record QuotaHistoryWindowSelection(
    long? WindowDurationMinutes,
    string DisplayName,
    bool CanSwitch);

public static class QuotaHistoryWindowSelector
{
    public const long FiveHourDurationMinutes = 300;
    public const long WeeklyDurationMinutes = 10080;

    public static QuotaHistoryWindowSelection Resolve(
        QuotaSnapshot? snapshot,
        QuotaHistoryWindowMode preferredMode)
    {
        if (!Enum.IsDefined(preferredMode))
        {
            throw new ArgumentOutOfRangeException(nameof(preferredMode));
        }

        var primaryDuration = ValidDuration(snapshot?.WindowDurationMinutes);
        var secondaryDuration = ValidDuration(
            snapshot?.SecondaryWindow?.WindowDurationMinutes);
        var fiveHourDuration = FindDuration(
            FiveHourDurationMinutes,
            primaryDuration,
            secondaryDuration);
        var weeklyDuration = FindDuration(
            WeeklyDurationMinutes,
            primaryDuration,
            secondaryDuration);
        var selectedDuration = preferredMode switch
        {
            QuotaHistoryWindowMode.FiveHour => fiveHourDuration,
            QuotaHistoryWindowMode.Weekly => weeklyDuration,
            _ => null
        };
        selectedDuration ??= primaryDuration ?? secondaryDuration;

        return new QuotaHistoryWindowSelection(
            selectedDuration,
            FormatDisplayName(selectedDuration, preferredMode),
            fiveHourDuration.HasValue && weeklyDuration.HasValue);
    }

    private static long? FindDuration(
        long requestedDuration,
        long? primaryDuration,
        long? secondaryDuration) =>
        primaryDuration == requestedDuration || secondaryDuration == requestedDuration
            ? requestedDuration
            : null;

    private static long? ValidDuration(long? duration) =>
        duration is > 0 ? duration : null;

    private static string FormatDisplayName(
        long? durationMinutes,
        QuotaHistoryWindowMode preferredMode)
    {
        if (durationMinutes == FiveHourDurationMinutes)
        {
            return "5 小时额度";
        }

        if (durationMinutes == WeeklyDurationMinutes)
        {
            return "周额度";
        }

        if (durationMinutes is > 0 && durationMinutes.Value % 1440 == 0)
        {
            return $"{durationMinutes.Value / 1440} 天额度";
        }

        if (durationMinutes is > 0 && durationMinutes.Value % 60 == 0)
        {
            return $"{durationMinutes.Value / 60} 小时额度";
        }

        if (durationMinutes is > 0)
        {
            return $"{durationMinutes.Value} 分钟额度";
        }

        return preferredMode == QuotaHistoryWindowMode.Weekly
            ? "周额度"
            : "5 小时额度";
    }
}
