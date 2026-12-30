using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using CodexQuota.Analytics;
using CodexQuota.Antigravity;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;
using CodexQuota.UI.Dashboard;
using static CodexQuota.Tests.UI.DashboardLayoutTests;
using static CodexQuota.Tests.UI.DashboardRenderTests;

namespace CodexQuota.Tests.UI;

[Collection("Desktop")]
public sealed class PanelThemeTests
{
    private static readonly PanelTheme[] Designs = [PanelTheme.Dial, PanelTheme.Ridge, PanelTheme.Tide];

    private static DashboardState Sample()
    {
        var now = new DateTimeOffset(2026, 12, 29, 20, 3, 0, TimeSpan.FromHours(8));
        var snapshot = Pro with
        {
            UsedPercent = 42, RemainingPercent = 58, ObservedAt = now,
            ResetsAt = now.AddDays(3).AddHours(16).AddMinutes(40), Benefits = new("Pro Lite", null, null, null)
        };
        int[] values = [32, 54, 54, 80, 41, 0, 10, 69, 63, 92, 105, 79, 15, 28, 94, 118, 86, 103, 133, 58, 10, 0, 72, 83, 115, 85, 64, 35, 90, 107];
        var local = new UsageTimeline(LocalUsageRange.Days30, now, TimeZoneInfo.Utc);
        var days = values.Select((n, i) => new DailyTokenUsage(new DateOnly(2026, 11, 30).AddDays(i), n * 1002270L)).ToArray();
        for (var i = 0; i < values.Length; i++)
        {
            var n = values[i];
            if (n == 0) continue;
            var time = now.AddDays(i - 29);
            local.Add(new(Guid.NewGuid(), time, "gpt-6.3-astra", new(720000 * n, 702410 * n, 6000 * n, 3020 * n, 726000 * n, n)));
            local.Add(new(Guid.NewGuid(), time, "codex-auto-review", new(150000 * n, 149005 * n, 640 * n, 137 * n, 150640 * n, 1)));
        }
        int[] readings = [26, 26, 26, 26, 26, 26, 26, 26, 26, 27, 28, 28, 30, 30, 31, 32, 32, 34, 36, 36, 37, 37, 39, 39, 40, 42];
        var start = BeijingTime.StartOfDay(now);
        var samples = readings.Select((level, i) => new QuotaHistorySample(start + (now - start) * (i / 25d), level));
        var trend = QuotaHistoryTrends.Create(samples.ToArray());
        var report = new AccountUsageHistory(days, new(7308645210, 207454610, 12, 21, 7312));
        return (State(snapshot) with
        {
            Now = now, QuotaRange = QuotaHistoryRange.Today,
            QuotaPlot = PlotSeries.Quota(trend, start, now, BeijingTime.Zone)
        }).WithCloud(report, UsageHistoryRange.Days30).WithLocal(local.Build(false));
    }

    [Theory]
    [InlineData(ResolvedTheme.Light, 1f)]
    [InlineData(ResolvedTheme.Dark, 1f)]
    [InlineData(ResolvedTheme.Light, 1.25f)]
    [InlineData(ResolvedTheme.Dark, 1.5f)]
    [InlineData(ResolvedTheme.Light, .8f)]
    [InlineData(ResolvedTheme.Dark, 2f)]
    public void AllPagesUseRealDataAndRenderAtMonitorScale(ResolvedTheme mode, float scale)
    {
        var sample = Sample();
        foreach (var page in Enum.GetValues<DashPage>())
        {
            var w = (int)Math.Round(400 * scale);
            var h = (int)Math.Round(684 * scale);
            using var strip = new Bitmap(w * 3 + 40, h + 20);
            using var graphics = Graphics.FromImage(strip);
            graphics.Clear(mode == ResolvedTheme.Dark ? Color.FromArgb(8, 12, 18) : Color.FromArgb(228, 232, 234));
            for (var i = 0; i < Designs.Length; i++)
            {
                var s = sample with { PanelTheme = Designs[i], Page = page };
                var layout = DashboardLayout.Build(s);
                using var view = DashboardRenderer.Render(s, layout, mode, scale);
                Assert.Equal(new Size(w, h), view.Size);
                Assert.Equal(DashboardColors.For(mode, Designs[i]).Canvas.ToArgb(), view.GetPixel(w / 2, h - 5).ToArgb());
                graphics.DrawImageUnscaled(view, 10 + (w + 10) * i, 10);
            }
            Save(strip, $"Themes-{page}-{mode}-{scale * 100:0}");
        }
    }

    [Fact]
    public void ReportAndBenefitControlsFitWithoutResizingTabsOrFooter()
    {
        foreach (var theme in Designs)
        foreach (var provider in Enum.GetValues<QuotaProvider>())
        foreach (var showQuota in new[] { true, false })
        foreach (var showCloud in new[] { true, false })
        foreach (var snapshot in new[] { Pro, Plus, null })
        {
            var s = Example(DashPage.Overview, snapshot) with
            {
                Provider = provider, PanelTheme = theme, ShowCloud = showCloud, ShowQuota = showQuota,
                CreditsState = LoadState.Loaded, Credits = new(1200, "Pro")
            };
            var report = s.Device!;
            s = s with { Device = report with { Models = [.. report.Models, new("fourth", report.Totals)] } };
            if (s.IsGemini && snapshot != null) s = s with { Snapshot = snapshot with { Context = new(s.Now, 58) } };
            var first = DashboardLayout.Build(s);
            foreach (var page in Enum.GetValues<DashPage>())
            {
                if (s.IsGemini && page == DashPage.Account) continue;
                var layout = DashboardLayout.Build(s with { Page = page });
                Assert.Equal(684, layout.Height);
                Assert.Equal(first.Footer, layout.Footer);
                Assert.Equal(first.Hero, layout.Hero);
                Assert.Equal(first.Targets.Where(t => t.Action <= DashAction.Device).Select(t => t.Bounds),
                    layout.Targets.Where(t => t.Action <= DashAction.Device).Select(t => t.Bounds));
                Assert.Equal(!s.IsGemini, layout.Has(DashAction.Account));
                Assert.Equal(page == DashPage.Device, layout.Has(DashAction.NextModels));
                Assert.Equal(s.HasLandscape, layout.Has(DashAction.Playback));
                Assert.Equal(page == DashPage.Overview && snapshot == null && !s.IsGemini, layout.Has(DashAction.SignIn));
                Assert.All(layout.Plots, p =>
                {
                    Assert.True(layout.Body.Contains(p.Card) && p.Card.Contains(p.Bounds) && p.Bounds.Height >= 25);
                    Assert.DoesNotContain(layout.Targets, t => p.Bounds.IntersectsWith(t.Bounds));
                });
                foreach (var t in layout.Targets)
                {
                    var r = t.Bounds;
                    Assert.True(new Rectangle(0, 0, 400, layout.Height).Contains(r));
                    Assert.Equal(t.Action, layout.Hit(new(r.Left + r.Width / 2, r.Top + r.Height / 2))?.Action);
                    Assert.DoesNotContain(layout.Targets, other => other != t && other.Bounds.IntersectsWith(r));
                }
            }
        }
    }

    [Fact]
    public void PolarBucketsUseBeijingDatesAndShareSelectionWithTheActualChart()
    {
        DashboardFormTests.Sta(() =>
        {
            var state = Sample() with { Page = DashPage.Account, PanelTheme = PanelTheme.Dial };
            using var panel = new DashboardForm((_, _) => Task.FromResult(state.Device!));
            panel.Update(_ => state);
            panel.Open(new(0, 0, 1200, 900), false);
            var bounds = panel.LayoutMap.TokenDial;
            Point Tick(int bucket, int n)
            {
                var a = (bucket + .5) * Math.Tau / n;
                return new(bounds.X + 70 + (int)Math.Round(52 * Math.Sin(a)), bounds.Y + 70 - (int)Math.Round(52 * Math.Cos(a)));
            }
            foreach (var n in new[] { 1, 7, 24, 30, 36, 60, 90 })
            for (var i = 0; i < n; i++)
                Assert.Equal(i, PanelDial.BucketAt(bounds, Tick(i, n), n));
            Assert.Equal(-1, PanelDial.BucketAt(bounds, new(bounds.Left + 70, bounds.Top + 70), 30));
            Assert.Equal("今日", PanelDial.BucketLabel(state, 29));
            Assert.Equal("12/29", PanelDial.BucketLabel(state with { Now = DateTimeOffset.Parse("2026-12-29T16:00:00Z") }, 29));
            var raster = panel.RasterCount;
            panel.Inspect(Tick(28, 30), false);
            Assert.Equal(new ChartProbe(PlotKind.Account, 28, false), panel.Probe);
            panel.Inspect(Tick(28, 30), true);
            panel.HandleKey(Keys.Right);
            Assert.Equal(new ChartProbe(PlotKind.Account, 29, true), panel.Probe);
            panel.HandleKey(Keys.Home);
            Assert.Equal(0, panel.Probe?.Index);
            panel.HandleKey(Keys.End);
            Assert.Equal(29, panel.Probe?.Index);
            Assert.Equal(raster, panel.RasterCount);
            panel.HandleKey(Keys.Escape);
            panel.Execute(DashAction.Device);
            panel.Inspect(Tick(28, 30), true);
            Assert.Equal(28, panel.State.SelectedDay?.Index);
            Assert.Equal(state.LocalPlot.Points[28].Value, panel.State.DisplayedTotals?.Total);
            panel.Execute(DashAction.ModelFirst);
            var filtered = panel.State.DisplayedTotals?.Total;
            panel.Update(s => s with { PanelTheme = PanelTheme.Ridge });
            Assert.True(panel.LayoutMap.TokenDial.IsEmpty);
            Assert.Equal(28, panel.State.SelectedDay?.Index);
            Assert.Equal(filtered, panel.State.DisplayedTotals?.Total);
            var plot = Assert.Single(panel.LayoutMap.Plots);
            panel.Inspect(new(plot.Bounds.Right - 2, plot.Bounds.Top + 3), true);
            Assert.Equal(29, panel.State.SelectedDay?.Index);
            panel.Update(s => s with { PanelTheme = PanelTheme.Dial });
            panel.Inspect(Tick(29, 30), true);
            Assert.Null(panel.State.SelectedDay);
            Assert.Null(panel.Probe);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BothArcsFollowBeijingMinutesAcrossTimeZonesAndMidnight(bool ridge)
    {
        var day = BeijingTime.StartOfDay(Sample().Now);
        var size = DashboardLayout.Build(Sample() with { PanelTheme = ridge ? PanelTheme.Ridge : PanelTheme.Tide }).Hero.Size;
        LandscapeLight At(int hour) => LandscapeLight.At(day.AddHours(hour));
        PointF Position(int hour) => At(hour).Position(ridge, size.Width, size.Height);

        Assert.Equal(At(12), LandscapeLight.At(day.AddHours(12).ToUniversalTime().AddSeconds(59)));
        Assert.Equal(At(12), LandscapeLight.At(day.AddHours(12).ToOffset(TimeSpan.FromHours(-7))));
        Assert.Equal(0f, At(6).Progress);
        Assert.Equal(.5f, At(12).Progress);
        Assert.Equal(1f, At(18).Progress);
        Assert.Equal(.5f, At(24).Progress);
        Assert.Equal(0f, At(12).Night);
        Assert.Equal(1f, At(24).Night);
        Assert.Equal(0f, At(5).Strength);
        Assert.Equal(0f, At(19).Strength);
        foreach (var center in new[] { 12, 24 })
        {
            var secondDifference = Position(center - 1).Y + Position(center + 1).Y - 2 * Position(center).Y;
            Assert.True(secondDifference > 0);
            for (var h = center - 4; h <= center + 4; h++)
            {
                var p = Position(h);
                Assert.Equal(center == 24, At(h).Moon);
                Assert.InRange(p.X, 250, size.Width - 12);
                Assert.InRange(p.Y, ridge ? 55 : 12, size.Height - 12);
                Assert.True(p.X > Position(h - 1).X);
                Assert.InRange(Math.Abs(Position(h - 1).Y + Position(h + 1).Y - 2 * p.Y - secondDifference), 0, .001f);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PausedSceneryRelightsOnTheSameSurfaceWithoutDependingOnUiTheme(bool ridge)
    {
        var theme = ridge ? PanelTheme.Ridge : PanelTheme.Tide;
        var state = Sample() with { PanelTheme = theme, ScenePaused = true };
        var midnight = BeijingTime.StartOfDay(state.Now);
        var hero = DashboardLayout.Build(state).Hero;
        var colors = DashboardColors.For(ResolvedTheme.Light, theme);
        using var scene = PanelLandscape.Create(colors, hero.Size, 1);
        using var image = new Bitmap(hero.Right, hero.Bottom);
        int[] Draw(PanelLandscape surface, DateTimeOffset instant, float seconds = 0, ResolvedTheme mode = ResolvedTheme.Light)
        {
            using (var g = Graphics.FromImage(image))
            using (var d = new DashCanvas(g, DashboardColors.For(mode, theme), 1))
                surface.Draw(d, hero, state with { Now = instant }, seconds);
            var pixels = new List<int>();
            for (var y = 1; y < hero.Height * .64; y += 2)
            for (var x = 1; x < hero.Width; x += 2)
                pixels.Add(image.GetPixel(hero.X + x, hero.Y + y).ToArgb());
            return pixels.ToArray();
        }

        var noon = midnight.AddHours(12);
        var sky = Draw(scene, noon);
        Assert.Equal(sky, Draw(scene, noon.ToUniversalTime().AddSeconds(55)));
        Assert.Equal(noon.ToUnixTimeSeconds() / 60, scene.Minute);
        Assert.NotEqual(sky, Draw(scene, noon.AddMinutes(1)));
        Assert.NotEqual(sky, Draw(scene, midnight));
        Assert.Equal(sky, Draw(scene, noon));
        using var dark = PanelLandscape.Create(DashboardColors.For(ResolvedTheme.Dark, theme), hero.Size, 1);
        Assert.Equal(sky, Draw(dark, noon, mode: ResolvedTheme.Dark));
        var orb = LandscapeLight.At(noon).Position(ridge, hero.Width, hero.Height);
        foreach (var seconds in new[] { 0f, 72f, 143f })
        {
            Draw(scene, noon, seconds);
            var center = image.GetPixel(hero.X + (int)orb.X, hero.Y + (int)orb.Y);
            Assert.True(center.R > 220 && center.G > 145);
        }
    }

    [Fact]
    public void CoastalGlintsMoveWithSunlightWhileTheLighthouseStaysPut()
    {
        var s = Sample() with { PanelTheme = PanelTheme.Tide };
        var hero = DashboardLayout.Build(s).Hero;
        var colors = DashboardColors.For(ResolvedTheme.Light, s.PanelTheme);
        using var sea = PanelLandscape.Create(colors, hero.Size, 1);
        using var image = new Bitmap(hero.Right, hero.Bottom);
        var day = BeijingTime.StartOfDay(s.Now);
        // At 10 and 14 the water has identical colours and the light source moves right.
        var morning = LandscapeLight.At(day.AddHours(10)).Position(false, hero.Width, hero.Height);
        var afternoon = LandscapeLight.At(day.AddHours(14)).Position(false, hero.Width, hero.Height);
        int Sum(int x)
        {
            var total = 0;
            for (var i = x - 10; i <= x + 10; i++)
            for (var j = hero.Bottom - 34; j < hero.Bottom; j++)
                total += image.GetPixel(hero.Left + i, j).R;
            return total;
        }
        (int Left, int Right, Color Tower) At(int hour)
        {
            using (var g = Graphics.FromImage(image))
            using (var d = new DashCanvas(g, colors, 1))
                sea.Draw(d, hero, s with { Now = day.AddHours(hour) }, 0);
            return (Sum((int)morning.X), Sum((int)afternoon.X), image.GetPixel(hero.Left + 291, hero.Top + 92));
        }
        var before = At(10);
        var after = At(14);
        Assert.True(before.Left > after.Left && after.Right > before.Right);
        Assert.Equal(before.Tower, after.Tower);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SceneFramesAreRepeatableAndOnlyMoveInsideTheHero(bool ridge)
    {
        var theme = ridge ? PanelTheme.Ridge : PanelTheme.Tide;
        var s = Sample() with { PanelTheme = theme };
        var colors = DashboardColors.For(ResolvedTheme.Light, theme);
        var map = DashboardLayout.Build(s);
        using var scene = PanelLandscape.Create(colors, map.Hero.Size, 1);
        using var layer = DashboardRenderer.Render(s, map, ResolvedTheme.Light, 1, deferCover: true);
        using var image = new Bitmap(layer.Width, layer.Height);
        int[] Pixels(Rectangle r)
        {
            var values = new List<int>();
            for (var y = r.Top + 1; y < r.Bottom; y += 3)
            for (var x = r.Left + 1; x < r.Right; x += 3)
                values.Add(image.GetPixel(x, y).ToArgb());
            return values.ToArray();
        }
        void Draw(float t)
        {
            using var g = Graphics.FromImage(image);
            g.Clear(Color.Magenta);
            using (var d = new DashCanvas(g, colors, 1)) scene.Draw(d, map.Hero, s, t);
            g.DrawImageUnscaled(layer, 0, 0);
        }
        Draw(0);
        var initial = Pixels(map.Hero);
        var plots = Pixels(map.Body);
        var digits = Pixels(new(43, 132, 92, 44));
        Draw(1.75f);
        Assert.NotEqual(initial, Pixels(map.Hero));
        Assert.Equal(plots, Pixels(map.Body));
        if (!ridge) Assert.NotEqual(digits, Pixels(new(43, 132, 92, 44)));
        Draw(0);
        Assert.Equal(initial, Pixels(map.Hero));
        Save(image, $"Theme-{theme}-Composed");
    }

    [Fact]
    public void LandscapeMotionFollowsVisibilityPauseTabAndSystemPreferences()
    {
        DashboardFormTests.Sta(() =>
        {
            using var panel = new DashboardForm();
            var sample = Sample() with { PanelTheme = PanelTheme.Ridge, QuotaStyle = QuotaStyle.WaterLevel };
            panel.Update(_ => sample);
            panel.ApplyBackground(null, 78, CoverPlacement.Center, CoverScene.PaperTide);
            var work = new Rectangle(0, 0, 1200, 900);
            panel.Open(work, false);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var timer = (System.Windows.Forms.Timer)typeof(DashboardForm).GetField("_timer", flags)!.GetValue(panel)!;
            var landscape = typeof(DashboardForm).GetField("_landscape", flags)!;
            var allowed = SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast;
            using var frame = new Bitmap(panel.Width, panel.Height);
            void Paint() => panel.DrawToBitmap(frame, panel.ClientRectangle);
            Paint();
            Assert.False(timer.Enabled);
            Assert.False(panel.LayoutMap.Has(DashAction.Playback));
            var ridge = Assert.IsType<RidgeLandscape>(landscape.GetValue(panel));
            Assert.Null(typeof(DashboardForm).GetField("_tide", flags)!.GetValue(panel));
            panel.Open(work);
            Paint();
            Assert.Equal(allowed, timer.Enabled);
            var count = panel.RasterCount;
            for (var i = 0; i < 6; i++) Paint();
            Assert.Equal(count, panel.RasterCount);
            Assert.Same(ridge, landscape.GetValue(panel));
            panel.Update(s => s with { ScenePaused = true });
            Paint();
            Assert.False(timer.Enabled);
            var pausedMinute = ridge.Minute;
            panel.Update(s => s with { Now = s.Now.AddHours(12) });
            Paint();
            Assert.Same(ridge, landscape.GetValue(panel));
            Assert.Equal(pausedMinute + 720, ridge.Minute);
            Assert.False(timer.Enabled);
            panel.Update(s => s with { PanelTheme = PanelTheme.Tide, ScenePaused = false });
            Paint();
            Assert.Equal(allowed, timer.Enabled);
            var tide = Assert.IsType<TideLandscape>(landscape.GetValue(panel));
            panel.Execute(DashAction.Account);
            Paint();
            Assert.Same(tide, landscape.GetValue(panel));
            panel.ApplyTheme(ResolvedTheme.Dark);
            Paint();
            Assert.NotSame(tide, landscape.GetValue(panel));
            panel.Update(s => s with { PanelTheme = PanelTheme.Dial });
            Paint();
            Assert.Null(landscape.GetValue(panel));
            Assert.False(timer.Enabled);
            panel.Update(s => s with { PanelTheme = PanelTheme.Ridge });
            Paint();
            var cached = Assert.IsType<RidgeLandscape>(landscape.GetValue(panel));
            panel.Hide();
            Assert.False(timer.Enabled);
            var clock = (System.Diagnostics.Stopwatch)typeof(DashboardForm).GetField("_landscapeTime", flags)!.GetValue(panel)!;
            Assert.False(clock.IsRunning);
            var hiddenMinute = cached.Minute;
            panel.Update(s => s with { Now = s.Now.AddHours(3) });
            Assert.Equal(hiddenMinute, cached.Minute);
            panel.Open(work, false);
            Paint();
            Assert.Same(cached, landscape.GetValue(panel));
            Assert.Equal(hiddenMinute + 180, cached.Minute);
            panel.Hide();
            panel.Update(s => s with { PanelTheme = PanelTheme.Dial });
            Assert.Null(landscape.GetValue(panel));
        });
    }

    [Fact]
    public void DualWindowsMissingDataAndCompactReadoutsUseTheSameLayout()
    {
        var demo = Sample();
        var gemini = Plus with { Benefits = new("Pro", null, null, null), Context = new(demo.Now, 42) };
        foreach (var theme in Designs)
        foreach (var (id, state) in new[]
        {
            ("Dual", Example(DashPage.Overview, Plus)),
            ("Gemini", demo with { Snapshot = gemini, Provider = QuotaProvider.Gemini, CreditsState = LoadState.Loaded, Credits = new(1250, "Pro") }),
            ("AllRows", Example(DashPage.Overview, Plus with { Context = new(Now, 81) }) with
                { Provider = QuotaProvider.Gemini, CreditsState = LoadState.Loaded, Credits = new(1250, "Pro") }),
            ("Missing", State(null) with { Provider = QuotaProvider.Gemini, GeminiIssue = GeminiIssue.VerifyAccount }),
            ("Login", State(null)),
            ("Local", (demo with { Page = DashPage.Device }).SelectDay(28)),
            ("Full", demo with { Snapshot = Pro with { RemainingPercent = 100, UsedPercent = 0 } }),
            ("Zero", demo with { Snapshot = Pro with { RemainingPercent = 0, UsedPercent = 100 } })
        })
        {
            var s = state with { PanelTheme = theme };
            var layout = DashboardLayout.Build(s);
            var mode = id is "Dual" or "Zero" ? ResolvedTheme.Dark : ResolvedTheme.Light;
            using var view = DashboardRenderer.Render(s, layout, mode, 1);
            if (s.SelectedDay != null)
            {
                using var graphics = Graphics.FromImage(view);
                using var d = new DashCanvas(graphics, DashboardColors.For(mode, theme), 1);
                DashboardRenderer.Overlay(d, layout, s, null, null, new(PlotKind.Device, 28, true), 0);
            }
            Assert.Equal(s.Snapshot?.SecondaryWindow != null, !layout.Secondary.IsEmpty);
            Assert.Equal(s.HasExtras, !layout.Extras.IsEmpty);
            Save(view, $"Theme-{theme}-{id}");
        }
    }
}
