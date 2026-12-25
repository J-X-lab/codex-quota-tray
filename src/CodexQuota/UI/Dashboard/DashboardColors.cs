using CodexQuota.SystemIntegration;

namespace CodexQuota.UI.Dashboard;

internal sealed class DashboardColors
{
    private DashboardColors(bool dark)
    {
        Dark = dark;
        Canvas = Rgb(dark ? 0x10151C : 0xF3F6F8);
        Panel = Rgb(dark ? 0x1B222D : 0xFFFFFF);
        Primary = Rgb(dark ? 0xF3F6FC : 0x14232F);
        Text = Rgb(dark ? 0xB6C3D1 : 0x4A5B6B);
        Muted = Rgb(dark ? 0x9AABBD : 0x607182);
        Line = Rgb(dark ? 0x313C49 : 0xE1E8ED);
        Accent = Rgb(dark ? 0x53E3BA : 0x00795F);
        Quota = Rgb(dark ? 0x47DCAE : 0x009F78);
        Token = Rgb(dark ? 0x9DABFF : 0x596ADD);
        TokenSoft = Rgb(dark ? 0x687CCD : 0x8394F3);
        Soft = Rgb(dark ? 0x293543 : 0xEAF0F4);
        Hover = Rgb(dark ? 0x324352 : 0xDFE9EF);
        Warning = Rgb(dark ? 0xFACA79 : 0x905307);
        Danger = Rgb(dark ? 0xFF9A99 : 0xBD343A);
    }

    internal bool Dark { get; }
    internal Color Canvas { get; }
    internal Color Panel { get; }
    internal Color Primary { get; }
    internal Color Text { get; }
    internal Color Muted { get; }
    internal Color Line { get; }
    internal Color Accent { get; }
    internal Color Quota { get; }
    internal Color Token { get; }
    internal Color TokenSoft { get; }
    internal Color Soft { get; }
    internal Color Hover { get; }
    internal Color Warning { get; }
    internal Color Danger { get; }

    internal static Color Rgb(int rgb) => Color.FromArgb(unchecked((int)0xff000000) | rgb);
    internal static readonly DashboardColors LightTheme = new(false);
    internal static readonly DashboardColors DarkTheme = new(true);
    internal static DashboardColors For(ResolvedTheme theme) => theme == ResolvedTheme.Dark ? DarkTheme : LightTheme;
}

// Custom images retain their dark scrim regardless of the surrounding app theme.
internal sealed record CoverColors(bool Daylight, Color Primary, Color Text, Color Accent, Color Warning,
    Color Danger, Color Divider, Color RingTrack, Color BarTrack)
{
    private static readonly CoverColors Dusk = new(false, Color.White, Rgb(0xBCCFD6), Rgb(0x62E9BE),
        Rgb(0xFFD078), Rgb(0xFF8E8E), Rgb(0x38515B), Color.FromArgb(77, 211, 237, 250), Rgb(0x37515A));
    private static readonly CoverColors Dawn = new(true, Rgb(0x102F42), Rgb(0x244657), Rgb(0x00614F),
        Rgb(0x783B08), Rgb(0xA32832), Rgb(0x91B9BF), Color.FromArgb(70, 28, 81, 96), Rgb(0xC8E1E6));

    internal CoverScene Scene { get; private init; }
    private static readonly CoverColors Valley = Dusk with
    {
        Scene = CoverScene.Valley, Text = Rgb(0xE3F0FA), Warning = Rgb(0xFFDA8D)
    };
    private static readonly CoverColors Sea = Valley with { Scene = CoverScene.PaperTide };

    internal static CoverColors For(ResolvedTheme theme, bool usingDefault, CoverScene scene = CoverScene.Default) =>
        !usingDefault ? Dusk : scene switch
        {
            CoverScene.Valley => Valley,
            CoverScene.PaperTide => Sea,
            _ => theme == ResolvedTheme.Light ? Dawn : Dusk
        };

    internal Color Gauge(int percent) => percent switch
    {
        <= 5 => Danger,
        <= 20 => Warning,
        _ => Accent
    };

    private static Color Rgb(int rgb) => DashboardColors.Rgb(rgb);
}
