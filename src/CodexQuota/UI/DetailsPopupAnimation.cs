namespace CodexQuota.UI;

internal readonly record struct DetailsPopupAnimationFrame(
    double Opacity,
    int OffsetY,
    bool IsComplete);

internal static class DetailsPopupAnimation
{
    internal const int StartOffsetY = 8;

    internal static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(160);

    internal static DetailsPopupAnimationFrame GetFrame(TimeSpan elapsed)
    {
        var progress = Math.Clamp(
            elapsed.TotalMilliseconds / Duration.TotalMilliseconds,
            0D,
            1D);
        var remaining = 1D - progress;
        var easedProgress = 1D - (remaining * remaining * remaining);
        var offsetY = (int)Math.Round(
            StartOffsetY * (1D - easedProgress),
            MidpointRounding.AwayFromZero);

        return new DetailsPopupAnimationFrame(
            easedProgress,
            offsetY,
            progress >= 1D);
    }
}
