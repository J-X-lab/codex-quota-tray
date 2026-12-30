using CodexQuota.SystemIntegration;

namespace CodexQuota.UI.Dashboard;

internal sealed class DashboardColors
{
    private DashboardColors(PanelTheme design, bool dark, int paper, int ink, int text, int muted,
        int rule, int tone, int wash, int surface, int quota, int bar, int softBar) : this(dark)
    {
        Design = design;
        Canvas = Panel = Rgb(paper);
        Primary = Rgb(ink);
        Text = Rgb(text);
        Muted = Rgb(muted);
        Line = Rgb(rule);
        Accent = Rgb(tone);
        Soft = Rgb(wash);
        Hover = Rgb(surface);
        Quota = Rgb(quota);
        Token = Rgb(bar);
        TokenSoft = Rgb(softBar);
    }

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

    internal PanelTheme Design { get; }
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
    private static readonly DashboardColors DialDay = new(PanelTheme.Dial, false, 0xFCFBF8, 0x262622,
        0x57564F, 0x706F67, 0xE5E3DB, 0x885124, 0xF2E9DD, 0xF3F1EB, 0x98602C, 0x955925, 0xD2CEC2);
    private static readonly DashboardColors DialNight = new(PanelTheme.Dial, true, 0x201F1D, 0xF5F1E9,
        0xD5D0C7, 0xB8B4A9, 0x3B3936, 0xDEB183, 0x41352A, 0x2C2B28, 0xE0B487, 0xE4B17E, 0x807768);
    private static readonly DashboardColors RidgeDay = new(PanelTheme.Ridge, false, 0xFCFCFA, 0x192D2B,
        0x465D59, 0x60716F, 0xE4E9E6, 0x186252, 0xE8F0ED, 0xF1F4F1, 0x206C5B, 0x276958, 0xAAC4BA);
    private static readonly DashboardColors RidgeNight = new(PanelTheme.Ridge, true, 0x142124, 0xEAF1ED,
        0xC7D9D3, 0xADBCBA, 0x2A3A3D, 0x92D4BF, 0x283F3E, 0x1C2E31, 0x94D9C7, 0x92D4BF, 0x567F75);
    private static readonly DashboardColors TideDay = new(PanelTheme.Tide, false, 0xFBFCFE, 0x1C293C,
        0x475C73, 0x627286, 0xE5E9ED, 0x355D85, 0xE7EEF5, 0xF0F3F7, 0x356B9A, 0x38678C, 0xB7C9DA);
    private static readonly DashboardColors TideNight = new(PanelTheme.Tide, true, 0x121C29, 0xEDF3FA,
        0xC1D2E1, 0xA5B2C1, 0x2A3647, 0x9EC7E6, 0x26394F, 0x1D2939, 0x97C8E9, 0xA6CBEB, 0x57779B);

    // Only Ridge extends behind the title and window controls. The switch itself
    // always reflects the user's UI preference, even when the sky is different.
    internal DashboardColors Header(DateTimeOffset now) =>
        Design != PanelTheme.Ridge ? this : LandscapeLight.At(now).Night >= .34f ? RidgeNight : RidgeDay;

    internal static DashboardColors For(ResolvedTheme theme, PanelTheme design = PanelTheme.Original)
    {
        var dark = theme == ResolvedTheme.Dark;
        return design switch
        {
            PanelTheme.Dial => dark ? DialNight : DialDay,
            PanelTheme.Ridge => dark ? RidgeNight : RidgeDay,
            PanelTheme.Tide => dark ? TideNight : TideDay,
            _ => dark ? DarkTheme : LightTheme
        };
    }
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
