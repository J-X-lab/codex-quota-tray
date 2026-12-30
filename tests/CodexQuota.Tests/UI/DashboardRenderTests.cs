using System.Drawing;
using System.Drawing.Imaging;
using CodexQuota.Analytics;
using CodexQuota.Antigravity;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;
using CodexQuota.UI.Dashboard;
using static CodexQuota.Tests.UI.DashboardLayoutTests;

namespace CodexQuota.Tests.UI;

public class DashboardRenderTests
{
    [Theory]
    [InlineData(ResolvedTheme.Light, 1f)]
    [InlineData(ResolvedTheme.Dark, 1f)]
    [InlineData(ResolvedTheme.Light, .8f)]
    [InlineData(ResolvedTheme.Dark, 1.5f)]
    public void GeminiRendersBothWindowsAndLocalUsageWithoutCodexControls(ResolvedTheme theme, float scale)
    {
        var dual = Plus with { Benefits = new("Pro", null, null, null), AccountStamp = "demo", Context = new(Now, 37) };
        using var background = BackgroundSettingsService.LoadDefaultCover(theme == ResolvedTheme.Light);
        int[] counts = [9, 13, 3, 10, 6, 18, 12, 0, 0, 16, 10, 14, 25, 8, 2, 0, 13, 6, 16, 9, 17, 4, 0, 13, 2, 17, 8, 0, 22, 15];
        var timeline = new UsageTimeline(LocalUsageRange.Days7, Now, TimeZoneInfo.Utc);
        var today = DateOnly.FromDateTime(Now.ToOffset(TimeSpan.FromHours(8)).Date);
        var days = counts.Select((n, i) => new DailyTokenUsage(today.AddDays(i - 29), n * 28980)).ToArray();
        var history = new AccountUsageHistory(days, new(null, null, null, null, null));
        for (var i = 23; i < counts.Length; i++)
            for (var j = 0; j < counts[i]; j++)
                timeline.Add(new(Guid.NewGuid(), Now.AddDays(i - 29),
                    j % 4 == 0 ? "gemini-4-neon-medium" : "gemini-3.5-flash",
                    new TokenTotals(28042, 24800, 938, 0, 28980, 1) { MissingReasoning = true }));
        foreach (var (snapshot, name) in new (QuotaSnapshot?, string)[]
                 { (dual, "Dual"), (Pro, "Weekly"), (null, "Verify") })
        {
            var state = Example(DashPage.Overview, snapshot).WithCloud(history, UsageHistoryRange.Days30) with
            {
                Provider = QuotaProvider.Gemini,
                CreditsState = snapshot == dual ? LoadState.Loaded : LoadState.Idle,
                Credits = snapshot == dual ? new(1250, "Pro") : null,
                GeminiIssue = snapshot == null ? GeminiIssue.VerifyAccount : null
            };
            var layout = DashboardLayout.Build(state);
            Assert.Equal(snapshot == null ? [PlotKind.Account] : new[] { PlotKind.Quota, PlotKind.Account },
                layout.Plots.Select(p => p.Kind));
            Assert.True(layout.Hero.Bottom < layout.Footer.Top);
            Assert.Equal(snapshot?.SecondaryWindow == null ? 130 : 186, layout.Hero.Height);
            Assert.False(layout.Has(DashAction.SignIn));
            Assert.False(layout.Has(DashAction.Account));
            Assert.True(layout.Has(DashAction.Device));
            Assert.True(layout.Has(DashAction.Overview));
            Assert.True(layout.Has(DashAction.CloudQuarter));
            Assert.Equal(snapshot != null, layout.Has(DashAction.QuotaToday));
            Assert.Equal(snapshot?.SecondaryWindow != null, layout.Has(DashAction.Weekly));
            foreach (var button in layout.Targets)
            {
                Assert.False(layout.Hero.IntersectsWith(button.Bounds));
                Assert.DoesNotContain(layout.Targets, b => b != button && b.Bounds.IntersectsWith(button.Bounds));
            }
            using var frame = DashboardRenderer.Render(state, layout, theme, scale, background,
                BackgroundSettingsService.DefaultOverlayPercent, usingDefault: true);
            Assert.Equal((int)Math.Round(layout.Height * scale), frame.Height);
            Save(frame, $"Gemini-{name}-{theme}-{scale * 100:0}");
            if (snapshot != dual) continue;
            var device = (state with { Page = DashPage.Device }).WithLocal(timeline.Build(false)).SelectDay(5);
            var map = DashboardLayout.Build(device);
            Assert.Equal(PlotKind.Device, Assert.Single(map.Plots).Kind);
            Assert.False(map.Has(DashAction.Account));
            Assert.Equal(22, device.DisplayedTotals?.Responses);
            Assert.Equal(days[^2].Tokens, device.DisplayedTotals?.Total);
            Assert.True(device.DisplayedTotals?.MissingReasoning);
            using var screen = DashboardRenderer.Render(device, map, theme, scale, background,
                BackgroundSettingsService.DefaultOverlayPercent, usingDefault: true);
            using (var g = Graphics.FromImage(screen))
            using (var d = new DashCanvas(g, DashboardColors.For(theme), scale))
                DashboardRenderer.Overlay(d, map, device, null, null, new(PlotKind.Device, 5, true), 0);
            Save(screen, $"Gemini-Device-{theme}-{scale * 100:0}");
            Assert.Equal(frame.Height, screen.Height);
            if (scale != 1) continue;
            using var pair = new Bitmap(frame.Width + screen.Width + 16, frame.Height);
            using (var g = Graphics.FromImage(pair))
            {
                g.Clear(DashboardColors.For(theme).Line);
                g.DrawImageUnscaled(frame, 0, 0);
                g.DrawImageUnscaled(screen, frame.Width + 16, 0);
            }
            Save(pair, $"Gemini-Preview-{theme}");
        }
    }

    [Theory]
    [InlineData(7, false, 1f)]
    [InlineData(7, true, 2f)]
    [InlineData(30, false, .8f)]
    [InlineData(30, true, 1.5f)]
    public void IsolatedZeroLeavesOneResetGuideAndOneCycleOfUsage(int days, bool dark, float scale)
    {
        var start = Now.AddDays(-days);
        var mid = start.AddDays(days / 2d);
        var trend = QuotaHistoryTrends.Create([
            new(start, 95), new(mid.AddMinutes(-1), 95), new(mid, 0),
            new(mid.AddMinutes(1), 95), new(mid.AddMinutes(4), 95), new(mid.AddMinutes(5), 0),
            new(mid.AddHours(4), 0), new(Now, 37)
        ]);
        var state = State(Pro) with
        {
            QuotaRange = days == 7 ? QuotaHistoryRange.Days7 : QuotaHistoryRange.Days30,
            Resets = trend.ResetCount, QuotaPlot = PlotSeries.Quota(trend, start, Now)
        };
        var layout = DashboardLayout.Build(state);
        var r = layout.Plots.Single(p => p.Kind == PlotKind.Quota).Bounds;
        using var image = DashboardRenderer.Render(state, layout, dark ? ResolvedTheme.Dark : ResolvedTheme.Light, scale);
        var x = (int)((r.Left + r.Width / 2f) * scale);
        for (var y = (int)((r.Top + r.Height * .2f) * scale); y < (r.Bottom - r.Height * .2f) * scale; y++)
            for (var dx = -2; dx <= 2; dx++)
            {
                var color = image.GetPixel(x + dx, y);
                Assert.True(color.G - color.R < 80);
            }
        Assert.Equal(1, state.Resets);
        Assert.Equal(37d, state.QuotaPlot.RangeUsage);
        var reset = Assert.Single(state.QuotaPlot.Points, p => p.BreakBefore);
        Assert.Equal(mid.AddMinutes(5).UtcTicks, reset.Key);
    }

    [Theory]
    [InlineData(QuotaHistoryRange.Today)]
    [InlineData(QuotaHistoryRange.Hours6)]
    public void TemporaryZeroDeadlinesLeaveOnlyTheConfirmedResetOnTheDial(QuotaHistoryRange range)
    {
        var now = new DateTimeOffset(2026, 12, 22, 10, 12, 0, TimeSpan.FromHours(8));
        var (start, end) = QuotaHistoryService.GetRange(range, now, BeijingTime.Zone);
        var oldDeadline = now.AddDays(6);
        var reset = now.AddMinutes(-24);
        var deadline = reset.AddDays(7);
        var samples = new List<QuotaHistorySample>();
        for (var at = start; at <= end; at = at.AddMinutes(1))
        {
            var minute = (int)(at - reset).TotalMinutes;
            if (minute is -9 or -7 or -4)
                samples.Add(new(at, 0, at.AddDays(7)));
            else if (minute < 0)
                samples.Add(new(at, minute switch { < -40 => 16, < -19 => 17, < -3 => 18, _ => 19 }, oldDeadline));
            else
                samples.Add(new(at, minute switch { < 5 => 0, < 21 => 1, _ => 2 }, deadline));
        }
        var trend = QuotaHistoryTrends.Create(samples);
        var snapshot = Pro with { UsedPercent = 2, RemainingPercent = 98, ObservedAt = now, ResetsAt = deadline };
        var state = State(snapshot) with
        {
            PanelTheme = PanelTheme.Dial, QuotaRange = range, Now = now, Resets = trend.ResetCount,
            QuotaPlot = PlotSeries.Quota(trend, start, end, BeijingTime.Zone)
        };
        var layout = DashboardLayout.Build(state);
        using var frame = DashboardRenderer.Render(state, layout, ResolvedTheme.Light, 1f);
        var plot = layout.Plots.Single(p => p.Kind == PlotKind.Quota);
        using var chart = frame.Clone(new Rectangle(0, plot.Card.Y, frame.Width, plot.Card.Height), frame.PixelFormat);
        Save(chart, $"WeeklyReset-{range}");

        Assert.Equal(1, state.Resets);
        Assert.Equal(5d, state.QuotaPlot.RangeUsage);
        Assert.Equal(reset.UtcTicks, Assert.Single(state.QuotaPlot.Points, p => p.BreakBefore).Key);
        // The brown trace must not cross the middle of the plot at any of the dips.
        var r = plot.Bounds;
        for (var x = r.Left; x < r.Right; x++)
        {
            var pixel = frame.GetPixel(x, r.Top + r.Height / 3);
            Assert.True(pixel.R - pixel.B < 60);
        }
    }

    [Fact]
    public void SameWindowCorrectionLeavesAGapWithoutAddingAReset()
    {
        var end = Now.AddHours(1);
        var trend = QuotaHistoryTrends.Create([
            new(Now.AddHours(-4), 49, end), new(Now.AddHours(-3), 52, end),
            new(Now.AddHours(-1), 50, end), new(Now, 51, end)
        ]);
        var state = State(Pro) with { QuotaPlot = PlotSeries.Quota(trend, Now.AddHours(-4), Now) };
        var layout = DashboardLayout.Build(state);
        var r = layout.Plots.Single(p => p.Kind == PlotKind.Quota).Bounds;
        using var image = DashboardRenderer.Render(state, layout, ResolvedTheme.Light, 1f);
        Assert.Equal(0, trend.ResetCount);
        Assert.Equal(3, state.QuotaPlot.RangeUsage);
        var x = r.Left + r.Width / 2;
        for (var y = r.Top + 4; y < r.Bottom - 4; y++)
            Assert.Equal(image.GetPixel(r.Left + r.Width / 3, y), image.GetPixel(x, y));
    }

    [Theory]
    [InlineData(false, .8f)]
    [InlineData(false, 1f)]
    [InlineData(true, 1.5f)]
    [InlineData(true, 2f)]
    public void QuotaResetGuidesAreDashedAndKeepIsolatedSamplesVisible(bool dark, float scale)
    {
        var theme = dark ? ResolvedTheme.Dark : ResolvedTheme.Light;
        var state = State(Pro) with
        {
            QuotaRange = QuotaHistoryRange.Days30, Resets = 3,
            QuotaPlot = new([
                new(.1f, 10, ""), new(.3f, 80, ""), new(.5f, 40, "", true),
                new(.51f, 0, "", true), new(.75f, 25, ""), new(.85f, 25, "", true), new(1, 35, "")
            ], 0, 100)
        };
        var layout = DashboardLayout.Build(state);
        var r = layout.Plots.Single(p => p.Kind == PlotKind.Quota).Bounds;
        using var image = DashboardRenderer.Render(state, layout, theme, scale);
        var colors = DashboardColors.For(theme);
        int X(float pos) => (int)((r.Left + r.Width * pos) * scale);
        int Y(int value) => (int)((r.Bottom - r.Height * value / 100f) * scale);
        bool Marked(float pos, int y) => Enumerable.Range(X(pos) - 1, 3)
            .Any(x => image.GetPixel(x, y).ToArgb() != colors.Panel.ToArgb());

        // Only the drop is marked. Resets less than four logical pixels apart share a guide.
        Assert.False(Marked(.5f, Y(90)));
        var rows = Enumerable.Range(Y(77), Y(55) - Y(77));
        Assert.Contains(rows, y => Marked(.5f, y));
        Assert.Contains(rows, y => !Marked(.5f, y));
        Assert.DoesNotContain(Enumerable.Range(Y(32), Y(10) - Y(32)), y => Marked(.51f, y));
        Assert.Equal(colors.Quota.ToArgb(), image.GetPixel(X(.5f), Y(40)).ToArgb());
        Assert.Equal(colors.Quota.ToArgb(), image.GetPixel(X(1), Y(35)).ToArgb());
        // The next window may have already reached the same usage before the next sample.
        Assert.Contains(Enumerable.Range(Y(25) + 2, (int)(6 * scale)), y => Marked(.85f, y));
    }

    [Theory]
    [InlineData(false, 1f)]
    [InlineData(true, 1f)]
    [InlineData(false, 1.5f)]
    [InlineData(true, 2f)]
    public void ThemeSwitchOutlineOnlyAppearsForKeyboardFocus(bool dark, float scale)
    {
        var state = State(Pro);
        var layout = DashboardLayout.Build(state);
        var theme = dark ? ResolvedTheme.Dark : ResolvedTheme.Light;
        using var frame = DashboardRenderer.Render(state, layout, theme, scale);
        var button = DashboardLayout.ThemeBounds;
        var x = (int)((button.Left + button.Width / 2f) * scale);
        var y = (int)((button.Top + 1) * scale);
        var resting = frame.GetPixel(x, y);
        foreach (var focused in new[] { false, true })
        {
            using (var g = Graphics.FromImage(frame))
            using (var d = new DashCanvas(g, DashboardColors.For(theme), scale))
                DashboardRenderer.Overlay(d, layout, state, DashAction.Theme, focused ? DashAction.Theme : null, null, 0);
            Assert.Equal(focused, frame.GetPixel(x, y) != resting);
            Save(frame, $"Switch-{theme}-{scale * 100:0}-{(focused ? "Focus" : "Hover")}");
        }
    }

    [Theory]
    [InlineData(0.8f)]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void ThemeSwitchShowsCurrentThemeAndRevealsCachedLayersInBothDirections(float scale)
    {
        var state = Example(DashPage.Overview, Pro);
        var layout = DashboardLayout.Build(state);
        var button = Assert.Single(layout.Targets, t => t.Action == DashAction.Theme).Bounds;
        Assert.True(button.Left > 229); // Widest plan badge.
        using var light = DashboardRenderer.Render(state, layout, ResolvedTheme.Light, scale);
        using var dark = DashboardRenderer.Render(state, layout, ResolvedTheme.Dark, scale);
        int Px(int n) => (int)Math.Round(n * scale);
        var sun = light.GetPixel(Px(button.Left + 15), Px(button.Top + 16));
        var moon = dark.GetPixel(Px(button.Right - 15), Px(button.Top + 16));
        Assert.True(sun.R > 230 && sun.B < 110);
        Assert.True(moon.B > 175 && moon.R > 150);
        Assert.True(dark.GetPixel(Px(button.Left + 15), Px(button.Top + 16)).GetBrightness() < .35f);

        foreach (var target in new[] { ResolvedTheme.Light, ResolvedTheme.Dark })
        {
            var toDark = target == ResolvedTheme.Dark;
            using var frame = new Bitmap(light.Width, light.Height);
            using var g = Graphics.FromImage(frame);
            g.DrawImageUnscaled(toDark ? dark : light, 0, 0);
            DashboardForm.DrawThemeWipe(g, toDark ? light : dark, scale, target, .5f);
            using (var d = new DashCanvas(g, DashboardColors.For(target), scale))
                DayNightSwitch.Draw(d, .5f);
            Assert.Equal(dark.GetPixel(Px(260), Px(50)), frame.GetPixel(Px(260), Px(50)));
            Assert.Equal(light.GetPixel(Px(16), Px(570)), frame.GetPixel(Px(16), Px(570)));
            Assert.True(frame.GetPixel(Px(button.Left + 34), Px(button.Top + 16)).R > 180);
            if (scale == 1 && toDark) Save(frame, "Theme-Halfway");
        }
    }

    internal static DashboardState Example(DashPage page, QuotaSnapshot? snapshot)
    {
        var days = new long[] { 32, 9, 24, 25, 3, 19, 44, 30, 0, 11, 32, 15, 46, 2, 37, 19, 24, 38, 3, 0, 37, 62, 26, 42, 14, 39, 24, 27, 17, 32 };
        var daily = days.Select((d, i) => new DailyTokenUsage(new DateOnly(2026, 11, 22).AddDays(i), d * 158349)).ToArray();
        var report = new AccountUsageHistory(daily, new(1254060124, 14635210, 12, 21, 7312));
        var quota = snapshot?.SecondaryWindow == null
            ? new int[] { 4, 4, 4, 5, 5, 7, 7, 7, 8, 9, 9, 11, 11, 11, 12, 13, 13, 14, 14, 14, 15, 16, 17, 17 }
            : new int[] { 20, 30, 34, 34, 34, 34, 34, 34, 34, 34, 34, 34, 34, 34, 34, 34, 4, 12, 20, 25, 25, 7, 19, 28 };
        var samples = quota.Select((q, i) => new QuotaHistorySample(Now.AddHours(i - 23), q)).ToArray();
        var trend = QuotaHistoryTrends.Create(samples);
        var timeline = new UsageTimeline(LocalUsageRange.Hours24, Now, TimeZoneInfo.Local);
        for (var i = 0; i < 24; i++)
        {
            var count = (int)days[i];
            for (var j = 0; j < count / 3; j++)
            {
                var slot = (i + j * 3) % 10;
                var (name, input, output) = slot switch
                {
                    < 5 => ("gpt-5.4", 5610, 1540),
                    < 8 => ("gpt-5.3-codex", 4090, 1290),
                    _ => ("gpt-5.4-mini", 3350, 890)
                };
                var t = new TokenTotals(input, input * (68 + i % 12) / 100, output, output * 45 / 100, input + output, 1);
                timeline.Add(new(Guid.NewGuid(), Now.AddHours(i - 24).AddMinutes(2 * j), name, t));
            }
        }
        var local = timeline.Build(false);
        return (State(snapshot) with
        {
            Page = page,
            Resets = trend.ResetCount,
            SampleCount = samples.Length,
            QuotaPlot = PlotSeries.Quota(trend, Now.AddHours(-24), Now)
        }).WithCloud(report, UsageHistoryRange.Days30).WithLocal(local);
    }

    [Theory]
    [InlineData(0, false, .85f)]
    [InlineData(20, false, 1f)]
    [InlineData(20, true, 1f)]
    [InlineData(29, true, 1.5f)]
    [InlineData(10, false, 2f)]
    public void TokenInspectionUsesHeaderAndPreservesOtherColumns(int index, bool locked, float scale)
    {
        var demo = Pro with { UsedPercent = 35, RemainingPercent = 65, Benefits = new("Pro Lite", null, 1, Now.AddDays(4)) };
        var points = Enumerable.Range(0, 30).Select(i => new DailyTokenUsage(
            new DateOnly(2026, 11, 22).AddDays(i), i switch
            {
                10 => 0,
                20 => 123_454_321,
                21 => 765_430_000,
                _ => (47 * i + 83L) % 301 * 1_000_000
            })).ToArray();
        var s = Example(DashPage.Overview, demo).WithCloud(new(points, new(null, null, null, null, null)), UsageHistoryRange.Days30)
            with
        { CloudStale = index == 29 };
        var series = s.QuotaPlot.Points.Select(p => p with { Value = p.Value + 18 }).ToArray();
        s = s with { QuotaPlot = s.QuotaPlot with { Points = series, Minimum = 20, Maximum = 37 } };
        var map = DashboardLayout.Build(s);
        var plot = map.Plots.Single(p => p.Kind == PlotKind.Account);
        using var scene = BackgroundSettingsService.LoadDefaultCover(daylight: false);
        using var baseline = DashboardRenderer.Render(s, map, ResolvedTheme.Dark, scale, scene,
            BackgroundSettingsService.DefaultOverlayPercent);
        if (index == 20 && !locked)
        {
            Save(baseline, "Default-Overview");
            using var morning = BackgroundSettingsService.LoadDefaultCover(daylight: true);
            using var light = DashboardRenderer.Render(s, map, ResolvedTheme.Light, scale, morning,
                BackgroundSettingsService.DefaultOverlayPercent, usingDefault: true);
            Save(light, "Default-Overview-Light");
            Assert.True(light.GetPixel(28, 130).GetBrightness() > baseline.GetPixel(28, 130).GetBrightness() + .3);
        }
        using var view = (Bitmap)baseline.Clone();
        using (var graphics = Graphics.FromImage(view))
        using (var d = new DashCanvas(graphics, DashboardColors.DarkTheme, scale))
            DashboardRenderer.Overlay(d, map, s, null, null, new(plot.Kind, index, locked), 0);
        Save(view, $"Token-{(locked ? "locked" : "hover")}-{index}");
        var r = plot.Bounds;
        var x = r.Left + r.Width * s.CloudPlot.Points[index].Position;
        Assert.True(Changes(new(29, plot.Card.Top + 4, 184, 36)) > 50);
        Assert.True(Changes(new((int)x - 4, r.Top, 8, r.Height)) > 3);
        Assert.Equal(0, Changes(Rectangle.FromLTRB(r.Left, r.Top, (int)x - 6, r.Bottom)));
        Assert.Equal(0, Changes(Rectangle.FromLTRB((int)x + 6, r.Top, r.Right, r.Bottom)));
        Assert.Equal(0, Changes(new(217, plot.Card.Top + 4, 154, 34)));

        int Changes(Rectangle area)
        {
            var count = 0;
            for (var px = (int)(area.Left * scale); px < (int)(area.Right * scale); px++)
                for (var py = (int)(area.Top * scale); py < (int)(area.Bottom * scale); py++)
                    if (baseline.GetPixel(px, py) != view.GetPixel(px, py)) count++;
            return count;
        }
    }

    [Fact]
    public void StaleDailyUsageKeepsTheSameHeaderAndReadoutAndExplainsSyncInTheFooter()
    {
        var sample = Example(DashPage.Overview, Pro);
        var days = sample.Cloud.Days.Select((day, i) =>
            new DailyTokenUsage(day.StartDate, i == 12 ? 43_060_000 : day.Tokens * 12)).ToArray();
        var state = sample.WithCloud(new(days, sample.Summary!), UsageHistoryRange.Days30);
        var stale = state with { CloudStale = true };
        var map = DashboardLayout.Build(state);
        var plot = map.Plots.Single(p => p.Kind == PlotKind.Account);
        using var fresh = DashboardRenderer.Render(state, map, ResolvedTheme.Light, 1f);
        using var fallback = DashboardRenderer.Render(stale, map, ResolvedTheme.Light, 1f);
        var header = Rectangle.Ceiling(DashboardRenderer.ProbeBounds(plot));
        Assert.False(Differs(header));
        Assert.True(Differs(map.Footer));
        foreach (var locked in new[] { false, true })
        {
            var probe = new ChartProbe(PlotKind.Account, 12, locked);
            Draw(fresh, state, probe);
            Draw(fallback, stale, probe);
            Assert.False(Differs(header));
            using var preview = fallback.Clone(Rectangle.FromLTRB(0, plot.Card.Y - 6, fallback.Width, fallback.Height), fallback.PixelFormat);
            Save(preview, locked ? "DailySyncLocked" : "DailySyncHover");
        }

        void Draw(Bitmap image, DashboardState data, ChartProbe probe)
        {
            using var graphics = Graphics.FromImage(image);
            using var canvas = new DashCanvas(graphics, DashboardColors.LightTheme, 1f);
            DashboardRenderer.Overlay(canvas, map, data, null, null, probe, 0);
        }

        bool Differs(Rectangle area)
        {
            for (var x = area.Left; x < area.Right; x++)
            for (var y = area.Top; y < area.Bottom; y++)
                if (fresh.GetPixel(x, y) != fallback.GetPixel(x, y)) return true;
            return false;
        }
    }

    [Fact]
    public void TodayChartsUseBeijingTimeForQuotaSamplesAndTheCurrentPartialHour()
    {
        var now = DateTimeOffset.Parse("2026-12-22T05:54:00Z");
        const QuotaHistoryRange range = QuotaHistoryRange.Today;
        var (start, end) = QuotaHistoryService.GetRange(range, now, TimeZoneInfo.Utc);
        var samples = Enumerable.Range(0, 28).Select(i =>
            new QuotaHistorySample(start.AddMinutes(30 * i).ToUniversalTime(), 22 + i * 2 / 3)).ToArray();
        var overview = Example(DashPage.Overview, Pro) with
        {
            Now = now, QuotaRange = range,
            QuotaPlot = PlotSeries.Quota(QuotaHistoryTrends.Create(samples), start, end, range.ChartTimeZone(TimeZoneInfo.Utc))
        };
        Assert.Equal("12/22 00:00", overview.QuotaPlot.Points[0].Stamp);
        Assert.Equal("12/22 13:30", overview.QuotaPlot.Points[^1].Stamp);
        var timeline = new UsageTimeline(LocalUsageRange.Today, now, TimeZoneInfo.Utc);
        for (var hour = 7; hour <= 13; hour++)
        {
            var input = (hour * 17 % 9 + 1) * 100_000;
            timeline.Add(new(Guid.NewGuid(), start.AddHours(hour), hour % 2 == 0 ? "gpt-5.4" : "gpt-5.4-mini",
                new(input, input / 2, 5000, 2000, input + 5000, 1)));
        }
        var device = (overview with { Page = DashPage.Device }).WithLocal(timeline.Build(false));
        Assert.Equal("13:00–13:54", new ChartProbe(PlotKind.Device, 13, true).Stamp(device));
        using var scene = BackgroundSettingsService.LoadDefaultCover(daylight: false);
        foreach (var state in new[] { overview, device })
        {
            var layout = DashboardLayout.Build(state);
            Assert.True(Assert.Single(layout.Targets, b => b.Title == "今日").Selected);
            using var view = DashboardRenderer.Render(state, layout, ResolvedTheme.Dark, 1f, scene,
                BackgroundSettingsService.DefaultOverlayPercent, usingDefault: true);
            Save(view, $"Today-{state.Page}");
        }
    }

    [Fact]
    public void SelectedDayShowsTheDailySharesEvenWhenOneModelIsFiltered()
    {
        var timeline = new UsageTimeline(LocalUsageRange.Days7, Now, TimeZoneInfo.Utc);
        for (var i = 0; i < 7; i++)
        {
            if (i == 4) continue;
            var input = (i + 1) * 30_000_000;
            timeline.Add(new(Guid.NewGuid(), Now.AddDays(-i), "gpt-6.3-astra",
                new(input, input / 2, 1_000_000, 140_000, input + 1_000_000, 1)));
        }
        timeline.Add(new(Guid.NewGuid(), Now.AddDays(-1), "codex-auto-review",
            new(138_000_000, 132_000_000, 1_000_000, 275_000, 139_000_000, 1)));
        var selected = (State(Plus) with { Page = DashPage.Device }).WithLocal(timeline.Build(false)).SelectDay(5);
        var filtered = selected.Filter(selected.ModelRows[0]);
        Assert.Equal(139_000_000, filtered.DisplayedTotals?.Total);
        Assert.Equal(200_000_000, filtered.LocalTotals?.Total);
        foreach (var state in new[] { selected, filtered })
        {
            var layout = DashboardLayout.Build(state);
            using var view = DashboardRenderer.Render(state, layout, ResolvedTheme.Light, 1f);
            using var graphics = Graphics.FromImage(view);
            using var d = new DashCanvas(graphics, DashboardColors.LightTheme, 1);
            DashboardRenderer.Overlay(d, layout, state, null, null, new(PlotKind.Device, 5, true), 0);
            var y = layout.Models.Top + 33 + 13;
            Assert.Equal(d.C.Token, view.GetPixel(186 + 44, y));
            Assert.Equal(d.C.Soft, view.GetPixel(186 + 52, y));
            Save(view, state.SelectedModel == null ? "Device-SelectedDay" : "Device-SelectedDayModel");
        }
    }

    [Fact]
    public void PreviewUsesTheActualRendererForLightDarkAndFilteredModel()
    {
        var demo = Plus with { Benefits = new("Plus", null, 1, Now.AddDays(2)) };
        var overview = Example(DashPage.Overview, demo);
        var account = Example(DashPage.Account, demo);
        var device = Example(DashPage.Device, demo);
        var layout = DashboardLayout.Build(overview);
        const int padding = 24;
        var width = DashboardLayout.Width;
        var height = layout.Height;
        using var canvas = new Bitmap(3 * width + 4 * padding, height + 2 * padding);
        using var g = Graphics.FromImage(canvas);
        g.Clear(Color.FromArgb(222, 230, 236));
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var pages = new[] { overview, account, device };
        for (var i = 0; i < pages.Length; i++)
        {
            var s = pages[i];
            var map = DashboardLayout.Build(s);
            var offset = padding + i * (width + padding);
            var r = new Rectangle(offset, padding, width, height);
            using var view = DashboardRenderer.Render(s, map, i == 1 ? ResolvedTheme.Light : ResolvedTheme.Dark, 1f);
            Assert.Equal(r.Size, view.Size);
            for (int j = 8; j > 0; j--)
            {
                var shadow = Rectangle.Inflate(r, j, j);
                shadow.Offset(0, 4);
                using var shadowPath = DetailsCardChrome.CreateRoundedPath(shadow, 12 + j);
                using var shade = new SolidBrush(Color.FromArgb(4, 34, 53, 68));
                g.FillPath(shade, shadowPath);
            }
            using var path = DetailsCardChrome.CreateRoundedPath(r, 12f);
            using var brush = new TextureBrush(view);
            brush.TranslateTransform(offset, padding);
            g.FillPath(brush, path);
            Assert.Equal(view.GetPixel(110, 130), canvas.GetPixel(offset + 110, padding + 130));
            Save(view, $"Page-{s.Page}");
        }
        Save(canvas, "CodexQuota-v2");
        var filtered = device.Filter(device.Device!.Models[1]);
        using var drilldown = DashboardRenderer.Render(filtered, DashboardLayout.Build(filtered), ResolvedTheme.Light, 1.5f);
        Save(drilldown, "Selected-model");
        Assert.True(filtered.LocalPlot.Maximum < device.LocalPlot.Maximum);
    }

    [Fact]
    public void ProbesRemainInsideChartsWithoutCoveringTheirButtons()
    {
        foreach (var page in Enum.GetValues<DashPage>())
        {
            var s = Example(page, Plus);
            var map = DashboardLayout.Build(s);
            using var view = DashboardRenderer.Render(s, map, ResolvedTheme.Light, 1f);
            using var graphics = Graphics.FromImage(view);
            using var d = new DashCanvas(graphics, DashboardColors.LightTheme, 1);
            foreach (var plot in map.Plots)
            {
                var r = plot.Bounds;
                var box = DashboardRenderer.ProbeBounds(plot);
                Assert.False(box.IntersectsWith(r));
                Assert.True(((RectangleF)plot.Card).Contains(box));
                Assert.DoesNotContain(map.Targets, t => box.IntersectsWith(t.Bounds));
                var last = s.Series(plot.Kind).Points.Count - 1;
                DashboardRenderer.Overlay(d, map, s, DashAction.Pin, DashAction.Theme, new(plot.Kind, last, true), 0);
            }
            Save(view, $"Inspected-{page}");
        }
    }

    [Theory]
    [InlineData(false, false, 1f)]
    [InlineData(false, true, 1.5f)]
    [InlineData(true, false, 1f)]
    [InlineData(true, true, 2f)]
    public void RenderScreensAndVerifyInk(bool dark, bool dual, float scale)
    {
        var theme = dark ? ResolvedTheme.Dark : ResolvedTheme.Light;
        foreach (var page in Enum.GetValues<DashPage>())
        {
            var s = Example(page, dual ? Plus : Pro);
            using var image = DashboardRenderer.Render(s, DashboardLayout.Build(s), theme, scale);
            Assert.Equal((int)(400 * scale), image.Width);
            var distinct = new HashSet<int>();
            for (int i = 0; i < image.Width; i += 4)
                for (int j = 0; j < image.Height; j += 4)
                    distinct.Add(image.GetPixel(i, j).ToArgb());
            Assert.True(distinct.Count > 80);
            foreach (var plot in DashboardLayout.Build(s).Plots)
            {
                for (int y = (int)((plot.Card.Top + 12) * scale);
                     y < (int)((plot.Card.Bottom - 12) * scale); y++)
                {
                    Assert.Equal(image.GetPixel(0, y), image.GetPixel(image.Width - 2, y));
                }
            }
            Save(image, $"{page}-{theme}-{(dual ? "plus" : "pro")}");
        }
    }

    [Fact]
    public void LoadingFailureAndEmptyViewsRenderAtReducedScale()
    {
        foreach (var page in Enum.GetValues<DashPage>())
            foreach (var load in Enum.GetValues<LoadState>())
            {
                var s = State(null) with { Page = page, DeviceState = load, CloudPending = load == LoadState.Loading };
                using var image = DashboardRenderer.Render(s, DashboardLayout.Build(s), ResolvedTheme.Light, .85f);
                Assert.Equal(340, image.Width);
                if (load == LoadState.Idle) Save(image, $"Empty-{page}");
            }
    }

    internal static void Save(Bitmap image, string file)
    {
        var output = Environment.GetEnvironmentVariable("QUOTA_TEST_PREVIEWS");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        image.Save(Path.Combine(output, file + ".png"), ImageFormat.Png);
    }
}
