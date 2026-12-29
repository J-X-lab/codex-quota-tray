using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using CodexQuota.SystemIntegration;
using static CodexQuota.UI.Dashboard.DashboardColors;

namespace CodexQuota.UI.Dashboard;

internal static partial class DashboardRenderer
{
    private const StringAlignment Center = StringAlignment.Center;
    private const StringAlignment Right = StringAlignment.Far;
    private static readonly Color Mint = Rgb(0x62E9BE);

    internal static Bitmap Render(DashboardState s, DashboardLayout layout, ResolvedTheme theme,
        float scale, Image? background = null, int overlay = 0, CoverPlacement? placement = null,
        bool usingDefault = false, CoverScene scene = CoverScene.Default, bool deferGauge = false, bool deferCover = false)
    {
        var bitmap = new Bitmap((int)Math.Round(DashboardLayout.Width * scale),
            (int)Math.Round(layout.Height * scale), PixelFormat.Format32bppPArgb);
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            var c = DashboardColors.For(theme, s.PanelTheme);
            graphics.Clear(c.Canvas);
            using var d = new DashCanvas(graphics, c, scale);
            if (s.Themed)
                ThemedPage(d, layout, s, deferCover);
            else
            {
                Header(d, s);
                var cover = CoverColors.For(theme, usingDefault && background != null, scene);
                Hero(d, layout.Hero, s, background, overlay, placement ?? CoverPlacement.Center, cover, deferCover);
                switch (s.Page)
                {
                    case DashPage.Overview: Overview(d, layout, s, cover, overlay, deferGauge); break;
                    case DashPage.Account: Account(d, layout, s, cover); break;
                    case DashPage.Device: Device(d, layout, s, cover); break;
                }
            }
            foreach (var plot in layout.Plots) Chart(d, plot, s);
            Footer(d, layout.Footer, s);
            foreach (var target in layout.Targets)
                DrawButton(d, target, s, false);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static void Header(DashCanvas d, DashboardState s)
    {
        if (s.IsGemini)
        {
            d.Round(new(17, 13, 27, 27), 8, d.C.Dark ? Rgb(0x303556) : Rgb(0x212D55));
            using var star = new GraphicsPath();
            star.AddBezier(30, 17, 31, 23, 33, 25, 40, 26);
            star.AddBezier(40, 26, 33, 27, 31, 29, 30, 36);
            star.AddBezier(30, 36, 29, 29, 27, 27, 21, 26);
            star.AddBezier(21, 26, 27, 25, 29, 23, 30, 17);
            using var fill = new LinearGradientBrush(new Point(22, 20), new Point(38, 32),
                Rgb(0x64D6FF), Rgb(0xC6A0FF));
            d.G.FillPath(fill, star);
            d.Label("Gemini", 53, 8, 78, 34, 19, d.C.Primary, true, latin: true);
            if ((s.Snapshot?.Benefits?.PlanName ?? (s.ShowGeminiCredits ? s.Credits?.Plan : null)) is { } tier)
            {
                var size = Math.Clamp(18 + tier.Length * 7, 47, 100);
                d.Round(new(134, 16, size, 21), 7, d.C.Soft);
                d.Label(tier, 134, 15, size, 21, 12, d.C.Text, true, Center, true);
            }
            else d.Label("Antigravity", 134, 10, 100, 31, 13, d.C.Text, latin: true);
            d.Line(d.C.Line, 16, 87, 384, 87);
            return;
        }

        d.Round(new(17, 13, 27, 27), 8, d.C.Dark ? Rgb(0x254039) : Rgb(0x153B38));
        d.Line(Mint, 24, 22, 28, 26, 2);
        d.Line(Mint, 28, 26, 24, 30, 2);
        d.Line(Color.White, 31, 30, 37, 30, 2);
        d.Label("Codex", 53, 8, 71, 34, 19, d.C.Primary, true, latin: true);
        if (s.Snapshot?.Benefits?.PlanName is { } name)
        {
            var width = Math.Clamp(18 + name.Length * 7, 47, 110);
            d.Round(new(119, 16, width, 21), 7, d.C.Soft);
            d.Label(name, 119, 15, width, 21, 12, d.C.Text, true, Center, true);
        }
        d.Line(d.C.Line, 16, 87, 384, 87);
    }

    private static void Hero(DashCanvas d, Rectangle r, DashboardState state, Image? image, int darkness,
        CoverPlacement placement, CoverColors cover, bool deferCover = false)
    {
        using var path = DetailsCardChrome.CreateRoundedPath(r, 16);
        if (deferCover)
        {
            // The moving paper sits behind this transparent opening. The dial, labels and charts stay cached.
            var mode = d.G.CompositingMode;
            d.G.CompositingMode = CompositingMode.SourceCopy;
            d.G.FillPath(Brushes.Transparent, path);
            d.G.CompositingMode = mode;
            return;
        }
        if (!cover.Daylight)
        {
            using var fill = new LinearGradientBrush(r, Rgb(0x112D33), Rgb(0x142332), 25f);
            d.G.FillPath(fill, path);
        }
        if (image != null)
        {
            DrawCover(d, r, path, state, image, darkness, placement, cover);
            return;
        }
        var saved = d.G.Save();
        d.G.SetClip(path, CombineMode.Intersect);
        using var orb = new GraphicsPath();
        orb.AddEllipse(-60, 5, 335, 318);
        using var shade = new PathGradientBrush(orb)
        {
            CenterColor = Color.FromArgb(79, 24, 155, 124),
            SurroundColors = [Color.Transparent]
        };
        d.G.FillPath(shade, orb);
        d.G.Restore(saved);
    }

    private static void Footer(DashCanvas d, Rectangle r, DashboardState s)
    {
        var status = s.IsGeminiDevice ? ManualRefreshStatus.None : s.Status;
        var tone = status switch
        {
            _ when s.IsGeminiDevice && s.DeviceState == LoadState.Failed => d.C.Danger,
            ManualRefreshStatus.Failure => d.C.Danger,
            ManualRefreshStatus.Success => d.C.Accent,
            _ => d.C.Muted
        };
        var label = status switch
        {
            _ when s.IsGeminiDevice => s.DeviceState switch
            {
                LoadState.Loading => "正在读取本机 agy 记录…",
                LoadState.Failed => "本机记录读取失败，请重试",
                _ when s.Themed && s.Device?.IsPartial == true => "本机 agy 全部账号  ·  部分记录",
                _ when s.Device is { } local => $"本机 agy 记录已刷新  ·  {local.AsOf.LocalDateTime:HH:mm}",
                _ => "本机 agy  ·  含本机所有账号"
            },
            ManualRefreshStatus.Failure when s.GeminiIssue is { } problem => $"刷新失败 · {problem.Footer()}",
            ManualRefreshStatus.Failure when s.Snapshot is null => $"刷新失败，请检查 {s.Provider} 登录",
            ManualRefreshStatus.Failure => "刷新失败，已保留上次数据",
            ManualRefreshStatus.Success when s.IsGemini && (s.CloudUnavailable || s.CloudStale) => "额度已刷新  ·  本机记录读取失败",
            ManualRefreshStatus.Success when s.CloudUnavailable || s.CloudStale => "额度刷新成功  ·  日统计待同步",
            ManualRefreshStatus.Success => $"刷新成功  ·  {s.Snapshot?.ObservedAt.LocalDateTime:HH:mm}",
            ManualRefreshStatus.Refreshing => "正在刷新…",
            _ when s.Themed && s.Page == DashPage.Device && s.Device?.IsPartial == true => "本机全部账号  ·  部分记录",
            _ when s.Page == DashPage.Device => s.DeviceState == LoadState.Loading ?
                "正在读取本机统计…" : "本机记录  ·  含本机所有账号",
            _ when s.IsGemini && s.CloudStale && s.ShowCloud => "本机日用量沿用上次记录",
            _ when s.CloudStale && (s.Page == DashPage.Account || s.ShowCloud) => s.Snapshot == null
                ? "日用量待同步，暂显示上次数据"
                : $"额度 {s.Snapshot.ObservedAt.LocalDateTime:HH:mm} 更新  ·  日用量沿用上次数据",
            _ when s.GeminiIssue is { } issue => issue.Footer(),
            _ when s.Snapshot == null => "等待首次同步",
            _ when s.IsGemini && s.QuotaVisible && s.Snapshot.AccountStamp == null =>
                $"更新于 {s.Snapshot.ObservedAt.LocalDateTime:HH:mm}  ·  曲线仅保留至退出",
            _ when s.Themed => $"{s.Snapshot.ObservedAt.LocalDateTime:HH:mm} 更新  ·  {DetailsViewModel.IntervalText(s.Interval)}刷新",
            _ => $"更新于 {s.Snapshot.ObservedAt.LocalDateTime:HH:mm}  ·  {DetailsViewModel.IntervalText(s.Interval)}自动刷新"
        };
        d.Dot(23, r.Y + 24, s.Themed ? 2.5f : 3, tone == d.C.Danger ? tone :
            (s.IsGeminiDevice ? s.Device == null : s.Snapshot == null) ? d.C.Muted : d.C.Quota);
        d.Label(label, 34, r.Y + 5, s.HasLandscape && s.MotionAllowed ? 227 : 260, 38, s.Themed ? 11.5f : 12, tone);
    }
}
