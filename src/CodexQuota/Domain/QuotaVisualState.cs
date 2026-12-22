namespace CodexQuota.Domain;

public enum QuotaColorKind
{
    Unavailable,
    Green,
    Orange,
    Red
}

public sealed record QuotaVisualState(string Text, QuotaColorKind ColorKind)
{
    public static QuotaVisualState FromRemaining(int? remaining)
    {
        if (remaining is null)
        {
            return new QuotaVisualState("--", QuotaColorKind.Unavailable);
        }

        var clamped = Math.Clamp(remaining.Value, 0, 100);
        var color = clamped switch
        {
            <= 5 => QuotaColorKind.Red,
            <= 20 => QuotaColorKind.Orange,
            _ => QuotaColorKind.Green
        };

        return new QuotaVisualState(clamped.ToString(), color);
    }
}
