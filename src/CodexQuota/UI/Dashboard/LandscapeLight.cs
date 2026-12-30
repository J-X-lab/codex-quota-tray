using CodexQuota.Domain;
using static CodexQuota.UI.Dashboard.DashboardColors;
using static System.MathF;

namespace CodexQuota.UI.Dashboard;

// The clock positions the light source. Playback time only animates the foreground.
internal readonly record struct LandscapeLight(float Progress, bool Moon, float Strength,
    float Warmth, float Night, bool Morning)
{
    internal static LandscapeLight At(DateTimeOffset instant)
    {
        var local = instant.ToOffset(BeijingTime.Zone.BaseUtcOffset);
        var hour = local.Hour + local.Minute / 60f;
        var distance = Abs(hour - 12);
        var moon = distance >= 7;
        // Sun from 06:00 to 18:00, moon from 19:30 through midnight to 04:30.
        // Continue below the horizon and fade the glow before changing sides.
        var fromMidnight = hour < 12 ? hour : hour - 24;
        var progress = moon ? (fromMidnight + 4.5f) / 9 : (hour - 6) / 12;
        var strength = moon ? Smooth(7, 7.75f, distance) : 1 - Smooth(6, 7, distance);
        return new(progress, moon, strength, Smooth(2, 5.65f, distance),
            Smooth(5.45f, 7.65f, distance), hour < 12);
    }

    private static float Smooth(float start, float end, float value)
    {
        var t = Math.Clamp((value - start) / (end - start), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // Join the two passes of each skyline with a parabola, clear of the readout.
    internal PointF Position(bool ridge, int width, int height)
    {
        var t = Progress;
        var arc = 4 * t * (1 - t);
        return ridge
            ? new(width * (.663f + .207f * t), height * (.612f - .05f * t - .28f * arc))
            : new(width * (.71f + .225f * t), height * (.68f - .135f * t - .415f * arc));
    }

    internal Color Tone(int day, int sunset, int night, int? sunrise = null) =>
        Mix(Mix(Rgb(day), Rgb(Morning && sunrise.HasValue ? sunrise.Value : sunset), Warmth),
            Rgb(night), Night);

    internal Color Sky(int day, int sunrise, int sunset, int twilight, int night)
    {
        var horizon = Mix(Rgb(day), Rgb(Morning ? sunrise : sunset), Warmth);
        return Night < .5f ? Mix(horizon, Rgb(twilight), Night * 2)
            : Mix(Rgb(twilight), Rgb(night), Night * 2 - 1);
    }

    private static Color Mix(Color a, Color b, float t) =>
        Color.FromArgb((int)Round(a.R + t * (b.R - a.R)), (int)Round(a.G + t * (b.G - a.G)),
            (int)Round(a.B + t * (b.B - a.B)));
}
