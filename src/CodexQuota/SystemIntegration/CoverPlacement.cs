using System.Globalization;

namespace CodexQuota.SystemIntegration;

// Coordinates refer to the image, not to the screen or a particular dashboard size.
internal sealed record CoverPlacement(double X, double Y, int Zoom)
{
    internal const int MinZoom = 100;
    internal const int MaxZoom = 300;
    internal static readonly CoverPlacement Center = new(.5, .5, MinZoom);

    internal string Serialize() => FormattableString.Invariant($"{X:R};{Y:R};{Zoom}");

    internal static CoverPlacement Parse(string? raw)
    {
        if (raw is not { Length: > 0 and <= 80 }) return Center;
        var parts = raw.Split(';');
        if (parts.Length != 3 ||
            !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ||
            !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var zoom))
            return Center;
        var result = new CoverPlacement(x, y, zoom);
        return result.IsValid ? result : Center;
    }

    internal bool IsValid => X is >= 0 and <= 1 && Y is >= 0 and <= 1 && Zoom is >= MinZoom and <= MaxZoom;
}
