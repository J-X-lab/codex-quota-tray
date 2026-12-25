using System.Drawing.Drawing2D;
using CodexQuota.SystemIntegration;
using static CodexQuota.UI.Dashboard.DashboardColors;

namespace CodexQuota.UI.Dashboard;

internal static partial class DashboardRenderer
{
    internal static void DrawCoverPreview(Graphics graphics, Rectangle bounds, ResolvedTheme theme,
        Image? image, int darkness, bool dual, CoverPlacement? placement = null, bool usingDefault = false,
        CoverScene scene = CoverScene.Default, QuotaStyle quotaStyle = QuotaStyle.AnimatedRing,
        bool showTextShadow = true)
    {
        var now = DateTimeOffset.Now;
        var sample = DashboardState.Initial with
        {
            Now = now,
            QuotaStyle = quotaStyle,
            ShowTextShadow = showTextShadow,
            Snapshot = dual
                ? new(28, 72, 300, now.AddMinutes(174), now, new(41, 59, 10080, now.AddDays(3)))
                : new(35, 65, 10080, now.AddDays(5), now),
            ShowCloud = false,
            ShowQuota = false
        };
        var layout = DashboardLayout.Build(sample);
        var r = layout.Hero;
        var frame = CoverCrop.Fit(bounds, dual);
        var scale = frame.Bounds.Width / r.Width;
        if (scale <= 0) return;
        using var d = new DashCanvas(graphics, For(theme), scale);
        d.G.TranslateTransform(frame.Bounds.Left / scale - r.Left, frame.Bounds.Top / scale - r.Top);
        var cover = CoverColors.For(theme, usingDefault && image != null, scene);
        Hero(d, r, sample, image, darkness, placement ?? CoverPlacement.Center, cover);
        Overview(d, layout, sample, cover, darkness);
    }

    // The cover belongs to the summary. Keep the plot backgrounds, tabs and gutters opaque.
    private static void DrawCover(DashCanvas d, Rectangle r, GraphicsPath path,
        DashboardState state, Image image, int darkness, CoverPlacement placement, CoverColors cover)
    {
        var page = state.Page;
        var water = state.QuotaStyle == QuotaStyle.WaterLevel;
        using var photo = new TextureBrush(image, WrapMode.TileFlipXY);
        var crop = CoverCrop.Source(image.Size, r.Size, ArtworkPosition(page, placement, cover));
        if (cover.Scene != CoverScene.Default && page != DashPage.Overview && placement == CoverPlacement.Center)
            crop.Y = 0;
        var scale = r.Width / crop.Width;
        photo.TranslateTransform(r.X - crop.X * scale, r.Y - crop.Y * scale);
        photo.ScaleTransform(scale, scale);
        d.G.FillPath(photo, path);

        // The overview shades the measured labels on both live and still scenery.
        if (cover.Scene != CoverScene.Default && page == DashPage.Overview) return;
        var strength = Math.Clamp(darkness, 0, 100) / 100f;
        if (cover.Daylight)
        {
            // Fade the daylight artwork towards white at low darkness. Leave its sunrise visible.
            using var daylight = new SolidBrush(Color.FromArgb(140 - (int)(128 * strength), Color.White));
            d.G.FillPath(daylight, path);
            if (page == DashPage.Overview && !water)
                d.Dot(89, r.Top + 65, 49, Color.FromArgb(135, Color.White));
            return;
        }
        ShadeDarkCover(d, r, path, page, strength, water);
    }

    // In the wide report cards leave the center clear for totals. Never override a user's crop.
    private static CoverPlacement ArtworkPosition(DashPage page, CoverPlacement placement, CoverColors cover)
    {
        if (!cover.Daylight || placement != CoverPlacement.Center) return placement;
        return page switch
        {
            DashPage.Account => new(0, .5, 120),
            DashPage.Device => new(.5, .45, 100),
            _ => placement
        };
    }

    private static void ShadeDarkCover(DashCanvas d, Rectangle r, GraphicsPath path, DashPage page, float strength, bool water)
    {
        var ink = Rgb(0x061320);
        var shade = Color.FromArgb(184 + (int)(18 * strength), ink);
        // Without a ring, carry the text contrast across the cover instead of drawing a disk.
        var sky = water && page == DashPage.Overview ? shade : Color.FromArgb(47 + (int)(69 * strength), ink);
        var haze = Color.FromArgb(128 + (int)(32 * strength), ink);
        var overview = page == DashPage.Overview;
        using var veil = new LinearGradientBrush(r, shade, shade, 0f)
        {
            InterpolationColors = overview
                ? new ColorBlend { Colors = [sky, sky, shade, shade], Positions = [0, .11f, .39f, 1] }
                : new ColorBlend { Colors = [shade, shade, haze, shade, shade], Positions = [0, .26f, .48f, .63f, 1] }
        };
        d.G.FillPath(veil, path);
        if (!overview) return;
        if (!water) d.Dot(89, r.Top + 65, 49, Color.FromArgb(168, ink));
        if (r.Height <= 130) return;
        using var lower = new LinearGradientBrush(r, Color.Transparent, shade, 90f)
        {
            InterpolationColors = new ColorBlend
            {
                Colors = [Color.FromArgb(0, ink), Color.FromArgb(0, ink), shade, shade],
                Positions = [0, .5f, .75f, 1]
            }
        };
        d.G.FillPath(lower, path);
    }
}
