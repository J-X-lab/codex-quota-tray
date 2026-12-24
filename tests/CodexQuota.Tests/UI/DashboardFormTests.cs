using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using CodexQuota.Analytics;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;
using CodexQuota.UI.Dashboard;
using static CodexQuota.Tests.UI.DashboardLayoutTests;

namespace CodexQuota.Tests.UI;

[Collection("Desktop")]
public class DashboardFormTests
{
    [Fact]
    public void KeyboardEnteringGraphReleasesButtonFocusAndAnnouncesMissingData()
    {
        Sta(() =>
        {
            using var form = Panel();
            form.Open(new(0, 0, 1200, 900), false);
            for (var i = 0; i < 3; i++) form.HandleKey(Keys.Tab);
            Assert.Equal(DashAction.Close, form.FocusAction);
            form.HandleKey(Keys.Left);
            Assert.Null(form.FocusAction);
            Assert.Null(form.AccessibilityObject.GetFocused());
            Assert.Contains("%", form.AccessibleDescription);
            Assert.False(form.HandleKey(Keys.Enter));
            Assert.True(form.Visible);
            form.Update(s => s.WithCloud(null, s.CloudRange) with { Page = DashPage.Account, CloudUnavailable = true });
            Assert.Contains("暂不可用", form.AccessibleDescription);
            form.Update(s => s with { Page = DashPage.Device, Device = null, DeviceState = LoadState.Failed });
            Assert.Contains("无法读取", form.AccessibleDescription);
        });
    }

    [Fact]
    public void SelectedModelFollowsItsRankingAndClearsOnlyWhenMissing()
    {
        var state = DashboardRenderTests.Example(DashPage.Device, Plus);
        var report = state.Device!;
        var selected = report.Models[2];
        var filter = state.Filter(selected);
        var changed = report with { Models = [new("new", default), .. report.Models] };
        var next = filter.WithLocal(changed);
        Assert.Equal(selected.Model, next.SelectedModel?.Model);
        Assert.Equal(3, next.ModelOffset);
        var gone = next.WithLocal(report with { Models = report.Models.Take(2).ToArray() });
        Assert.Null(gone.SelectedModel);
        Assert.Equal(0, gone.ModelOffset);
    }

    [Fact]
    public void LocalProbeFollowsOriginalTimeInsteadOfDriftingWithRefresh()
    {
        Sta(() =>
        {
            var report = DashboardRenderTests.Example(DashPage.Device, Plus).Device!;
            LocalUsageReport Later(int minutes) => report with
            {
                AsOf = report.AsOf.AddMinutes(minutes),
                Buckets = report.Buckets.Select(b => b with { Start = b.Start.AddMinutes(minutes) }).ToArray()
            };
            using var form = new DashboardForm((_, _) => Task.FromResult(report));
            form.Open(new(0, 0, 1200, 900), false);
            form.Execute(DashAction.Device);
            form.HandleKey(Keys.Right);
            Assert.Equal(23, form.Probe?.Index);
            Assert.Contains($"–{report.AsOf.LocalDateTime:HH:mm}", form.AccessibleDescription);
            form.Update(s => s.WithLocal(Later(5)));
            Assert.Equal(23, form.Probe?.Index);
            form.Update(s => s.WithLocal(Later(31)));
            Assert.Equal(22, form.Probe?.Index);
            form.Update(s => s.WithLocal(Later(61)));
            Assert.Equal(22, form.Probe?.Index);
            form.Update(s => s.WithLocal(Later(1441)));
            Assert.Null(form.Probe);
        });
    }

    [Theory]
    [InlineData(7)]
    [InlineData(30)]
    public void LockedLocalDayDrivesTotalsModelRankingAndHitTargetsWithoutRereading(int days)
    {
        Sta(() =>
        {
            var reads = 0;
            var midnight = DateTimeOffset.Parse("2026-12-21T16:00:00Z");
            var first = new TokenTotals(70, 35, 10, 4, 80, 1);
            var second = new TokenTotals(18, 6, 2, 1, 20, 1);
            using var form = new DashboardForm((range, _) =>
            {
                reads++;
                var timeline = new UsageTimeline(range, midnight.AddHours(2), TimeZoneInfo.Utc);
                timeline.Add(new(Guid.NewGuid(), midnight.AddSeconds(-1), "alpha", new(300, 0, 0, 0, 300, 1)));
                timeline.Add(new(Guid.NewGuid(), midnight.AddMinutes(-5), "gamma", second));
                timeline.Add(new(Guid.NewGuid(), midnight, "beta", first));
                timeline.Add(new(Guid.NewGuid(), midnight.AddMinutes(1), "alpha", second));
                return Task.FromResult(timeline.Build(false));
            });
            form.Open(new(0, 0, 1200, 900), false);
            form.Execute(DashAction.Device);
            form.Execute(days == 7 ? DashAction.LocalWeek : DashAction.LocalMonth);
            var bounds = Assert.Single(form.LayoutMap.Plots).Bounds;
            var last = new Point(bounds.Right - 2, bounds.Top + 15);
            var previous = new Point(last.X - bounds.Width / days, last.Y);
            var fullPlot = form.State.LocalPlot;
            form.Inspect(last, false);
            Assert.Null(form.State.SelectedDay);
            Assert.Equal(420, form.State.DisplayedTotals?.Total);
            Assert.Equal("alpha", form.State.ModelRows[0].Model);
            form.Inspect(last, true);
            Assert.Same(fullPlot, form.State.LocalPlot);
            Assert.Equal(midnight, form.State.SelectedDay?.Bucket.Start);
            Assert.Equal(new TokenTotals(88, 41, 12, 5, 100, 2), form.State.DisplayedTotals);
            Assert.Equal(["beta", "alpha"], form.State.ModelRows.Select(m => m.Model));
            Assert.False(form.LayoutMap.Has(DashAction.ModelThird));
            var top = Assert.Single(form.LayoutMap.Targets, t => t.Action == DashAction.ModelFirst);
            Assert.Contains("12/22 · beta · 80 Token", top.Title);
            form.Execute(DashAction.ModelSecond);
            Assert.Equal("alpha", form.State.SelectedModel?.Model);
            Assert.Equal(second, form.State.DisplayedTotals);
            Assert.Equal(100, form.State.LocalTotals?.Total);
            Assert.Equal(days, form.State.LocalPlot.Points.Count);
            Assert.Equal(320, form.State.LocalPlot.Points.Sum(p => p.Value));
            Assert.True(form.Probe?.Locked);
            form.Execute(DashAction.ModelSecond);
            form.Inspect(previous, true);
            Assert.Equal(["alpha", "gamma"], form.State.ModelRows.Select(m => m.Model));
            Assert.Equal(320, form.State.DisplayedTotals?.Total);
            form.Inspect(previous, true);
            Assert.Null(form.State.SelectedDay);
            Assert.Equal(420, form.State.DisplayedTotals?.Total);
            form.HandleKey(Keys.Right);
            form.Execute(DashAction.ModelFirst);
            form.HandleKey(Keys.Left);
            Assert.Null(form.State.SelectedModel);
            Assert.Equal(320, form.State.DisplayedTotals?.Total);
            form.HandleKey(Keys.Left);
            Assert.Empty(form.State.ModelRows);
            Assert.False(form.LayoutMap.Has(DashAction.ModelFirst));
            Assert.Equal(default(TokenTotals), form.State.DisplayedTotals);
            form.HandleKey(Keys.Escape);
            Assert.Equal(420, form.State.DisplayedTotals?.Total);
            Assert.Equal(2, reads);
            form.Inspect(last, true);
            form.Execute(DashAction.LocalDay);
            Assert.Null(form.Probe);
            Assert.Null(form.State.SelectedDay);
            Assert.Equal(420, form.State.DisplayedTotals?.Total);
        });
    }

    [Fact]
    public void LocalDayKeepsDateAndModelPageAcrossMidnightAndClearsOutsideTheRange()
    {
        Sta(() =>
        {
            var at = DateTimeOffset.Parse("2026-12-22T15:59:00Z");
            LocalUsageReport Report(DateTimeOffset now)
            {
                var timeline = new UsageTimeline(LocalUsageRange.Days7, now, TimeZoneInfo.Utc);
                foreach (var name in new[] { "d", "b", "c", "a" })
                    timeline.Add(new(Guid.NewGuid(), at, name, new(10, 0, 0, 0, 10, 1)));
                timeline.Add(new(Guid.NewGuid(), at.AddDays(-1), "other", new(50, 0, 0, 0, 50, 1)));
                timeline.Add(new(Guid.NewGuid(), at.AddSeconds(10), "a", new(20, 0, 0, 0, 20, 1)));
                timeline.Add(new(Guid.NewGuid(), now, "a", new(5, 0, 0, 0, 5, 1)));
                return timeline.Build(false);
            }
            using var form = new DashboardForm();
            form.Update(s => s.WithLocal(Report(at)) with { Page = DashPage.Device });
            form.HandleKey(Keys.Right);
            Assert.True(form.State.ShowModelPages);
            form.Execute(DashAction.NextModels);
            Assert.False(form.LayoutMap.Has(DashAction.ModelSecond));
            form.Execute(DashAction.ModelFirst);
            Assert.Equal("d", form.State.SelectedModel?.Model);
            form.Update(s => s.WithLocal(Report(at.AddMinutes(2))));
            Assert.Equal(5, form.Probe?.Index);
            Assert.Equal(3, form.State.ModelOffset);
            Assert.Equal(60, form.State.LocalTotals?.Total);
            Assert.Equal(10, form.State.DisplayedTotals?.Total);
            Assert.Contains("12/22", form.AccessibleDescription);
            form.Execute(DashAction.PreviousModels);
            Assert.Equal(60, form.State.DisplayedTotals?.Total);
            form.Update(s => s.WithLocal(Report(at.AddDays(7))));
            Assert.Null(form.Probe);
            Assert.Null(form.State.SelectedDay);
            Assert.Equal(5, form.State.DisplayedTotals?.Total);
            form.HandleKey(Keys.Right);
            form.Execute(DashAction.Overview);
            Assert.Null(form.State.SelectedDay);
        });
    }

    [Fact]
    public void LocalTodayButtonShowsBeijingIntervalsAndClearsThePreviousSelection()
    {
        Sta(() =>
        {
            var at = DateTimeOffset.Parse("2026-12-22T17:12:00Z");
            using var form = new DashboardForm((range, _) =>
            {
                var timeline = new UsageTimeline(range, at, TimeZoneInfo.Utc);
                timeline.Add(new(Guid.NewGuid(), at, "test", new(30, 0, 10, 0, 40, 1)));
                return Task.FromResult(timeline.Build(false));
            });
            form.Open(new(0, 0, 1200, 900), false);
            form.Execute(DashAction.Device);
            form.Execute(DashAction.ModelFirst);
            form.HandleKey(Keys.Right);
            Assert.NotNull(form.Probe);
            var today = Assert.Single(form.LayoutMap.Targets, t => t.Title == "今日");
            form.Execute(today.Action);
            Assert.Equal(LocalUsageRange.Today, form.State.Device?.Range);
            Assert.True(Assert.Single(form.LayoutMap.Targets, t => t.Action == today.Action).Selected);
            Assert.Null(form.Probe);
            Assert.Null(form.State.SelectedModel);
            Assert.Equal(["00:00", "01:00"], form.State.LocalPlot.Points.Select(p => p.Stamp));
            form.HandleKey(Keys.Right);
            Assert.Contains("01:00–01:12", form.AccessibleDescription);
            form.HandleKey(Keys.Left);
            Assert.Contains("00:00–01:00", form.AccessibleDescription);
            Assert.Null(form.State.SelectedDay);
            Assert.Equal(40, form.State.DisplayedTotals?.Total);
            form.Execute(DashAction.LocalDay);
            Assert.Equal(LocalUsageRange.Hours24, form.State.Device?.Range);
            Assert.Null(form.Probe);
        });
    }

    [Fact]
    public void ThemeSwitchReusesRasterStopsWhenIdleAndHonorsDisabledMotion()
    {
        Sta(() =>
        {
            // Without an active quota the only scheduled motion is the theme transition.
            using var form = new DashboardForm();
            var timer = (System.Windows.Forms.Timer)typeof(DashboardForm).GetField("_timer",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(form)!;
            form.Open(new(0, 0, 1200, 900));
            void Settle()
            {
                var until = DateTime.UtcNow.AddSeconds(3);
                while (timer.Enabled && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(5); }
                Assert.False(timer.Enabled);
            }
            Settle();
            using var frame = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(frame, form.ClientRectangle);
            var original = form.RasterCount;
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance;
            var alternate = typeof(DashboardForm).GetField("_alternateCover", flags)!;
            form.HandleKey(Keys.Tab);
            var timeout = DateTime.UtcNow.AddSeconds(3);
            while (alternate.GetValue(form) == null && DateTime.UtcNow < timeout)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
            var cached = Assert.IsType<Bitmap>(alternate.GetValue(form));
            Assert.Equal(original, form.RasterCount);
            form.ApplyTheme(ResolvedTheme.Dark);
            Assert.Same(cached, typeof(DashboardForm).GetField("_defaultCover", flags)!.GetValue(form));
            Assert.Equal(SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast, timer.Enabled);
            for (var i = 0; i < 5; i++) form.DrawToBitmap(frame, form.ClientRectangle);
            Settle();
            Assert.Equal(original + 1, form.RasterCount);
            form.ApplyTheme(ResolvedTheme.Light);
            form.DrawToBitmap(frame, form.ClientRectangle);
            form.ApplyTheme(ResolvedTheme.Dark);
            form.DrawToBitmap(frame, form.ClientRectangle);
            form.Hide();
            Assert.False(timer.Enabled);
            Assert.False(form.IsChangingTheme);
            Assert.Null(alternate.GetValue(form));
            form.Open(new(0, 0, 1200, 900), false);
            form.ApplyTheme(ResolvedTheme.Light);
            Assert.False(timer.Enabled);
            form.DrawToBitmap(frame, form.ClientRectangle);
            Assert.True(frame.GetPixel(4, form.Height / 2).GetBrightness() > .8);
        });
    }

    [Fact]
    public void HiddenDashboardDoesNotLeaveAnimationOrRefreshTimersRunning()
    {
        Sta(() =>
        {
            using var form = Panel();
            form.Update(s => s with { Snapshot = Plus with { UsedPercent = 100, RemainingPercent = 0 } });
            form.Open(new(0, 0, 1200, 900));
            var timer = (System.Windows.Forms.Timer)typeof(DashboardForm).GetField("_timer",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(form)!;
            var end = DateTime.UtcNow.AddSeconds(2);
            while (timer.Enabled && DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(5); }
            Assert.False(timer.Enabled);
            Assert.Equal(1, form.Opacity);
            using var bmp = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bmp, form.ClientRectangle);
            var before = form.Bounds;
            form.Execute(DashAction.Account);
            form.DrawToBitmap(bmp, form.ClientRectangle);
            Assert.Equal(before, form.Bounds);
            form.Update(s => s with { Refreshing = true });
            Assert.Equal(SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast, timer.Enabled);
            form.Hide();
            Assert.False(timer.Enabled);
            form.Open(new(0, 0, 1200, 900), false);
            Assert.False(timer.Enabled);
            form.Hide();
            Assert.False(timer.Enabled);
        });
    }

    [Fact]
    public void QuotaMotionReusesTheCardAndDoesNotCrossAccountsWindowsOrPages()
    {
        Sta(() =>
        {
            using var form = Panel();
            var work = new Rectangle(0, 0, 1200, 900);
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance;
            var timer = (System.Windows.Forms.Timer)typeof(DashboardForm).GetField("_timer", flags)!.GetValue(form)!;
            GaugeFrame Frame() => (GaugeFrame)typeof(DashboardForm).GetField("_gaugeFrame", flags)!.GetValue(form)!;
            bool motion = SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast;
            form.Open(work);
            using var bmp = new Bitmap(form.Width, form.Height);
            void Paint() => form.DrawToBitmap(bmp, form.ClientRectangle);
            Paint();
            var remaining = Plus with { RemainingPercent = 36, UsedPercent = 64 };
            form.Update(s => s with { Snapshot = remaining });
            Assert.Equal(motion, Frame().Changing);
            Paint();
            var displayed = Frame().Percent;
            form.Update(s => s with { Snapshot = remaining with { UsedPercent = 73, RemainingPercent = 27 } });
            if (motion) Assert.InRange(Frame().Percent, 27, displayed);
            Paint();
            var count = form.RasterCount;
            var limit = DateTime.UtcNow.AddSeconds(3);
            while (Frame().Changing && DateTime.UtcNow < limit)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
            Paint();
            Assert.False(Frame().Changing);
            Assert.Equal(motion, timer.Enabled);
            Assert.Equal(count, form.RasterCount);
            if (motion) Assert.Equal(27, Frame().Percent);
            form.Update(s => s with { QuotaStyle = QuotaStyle.WaterLevel });
            Assert.Equal(motion, timer.Enabled);
            Assert.Equal(motion, Frame().Moving);
            Assert.False(Frame().Changing);
            form.Update(s => s with { Snapshot = remaining });
            Assert.Equal(motion, Frame().Changing);
            Paint();
            form.Update(s => s with { QuotaStyle = QuotaStyle.OriginalRing });
            Paint();
            Assert.False(Frame().Moving);
            Assert.False(timer.Enabled);
            form.Update(s => s with { QuotaStyle = QuotaStyle.AnimatedRing });
            Assert.Equal(motion, timer.Enabled);
            form.Update(s => s with { Snapshot = Pro });
            Assert.False(Frame().Changing);
            form.Update(s => s with { Snapshot = Pro with { AccountStamp = "other", RemainingPercent = 54, UsedPercent = 46 } });
            Assert.False(Frame().Changing);
            form.Execute(DashAction.Account);
            Assert.False(Frame().Moving);
            form.Hide();
            Assert.False(timer.Enabled);
            form.Execute(DashAction.Overview);
            form.Open(work, false);
            form.Update(s => s with { Snapshot = Pro });
            form.Update(s => s with { Snapshot = Pro with { RemainingPercent = 1, UsedPercent = 99 } });
            Assert.False(Frame().Moving);
            Assert.False(timer.Enabled);
        });
    }

    [Fact]
    public void WaterSurfaceMovesOnTheCachedOverviewAndPausesOffscreen()
    {
        Sta(() =>
        {
            using var form = Panel();
            form.Update(s => s with { QuotaStyle = QuotaStyle.WaterLevel, Pinned = true });
            var work = new Rectangle(0, 0, 1200, 900);
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance;
            var timer = (System.Windows.Forms.Timer)typeof(DashboardForm).GetField("_timer", flags)!.GetValue(form)!;
            var water = typeof(DashboardForm).GetField("_water", flags)!;
            var frame = typeof(DashboardForm).GetField("_gaugeFrame", flags)!;
            GaugeFrame Current() => (GaugeFrame)frame.GetValue(form)!;
            void PumpUntil(Func<bool> ready)
            {
                var limit = DateTime.UtcNow.AddSeconds(3);
                while (!ready() && DateTime.UtcNow < limit)
                {
                    Application.DoEvents();
                    Thread.Sleep(5);
                }
                Assert.True(ready());
            }

            bool motion = SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast;
            form.Open(work);
            PumpUntil(() => form.Opacity == 1);
            using var first = new Bitmap(form.Width, form.Height);
            using var second = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(first, form.ClientRectangle);
            var cached = form.RasterCount;
            var glyphs = Assert.IsType<WaterDigits>(water.GetValue(form));
            Assert.Equal(motion, timer.Enabled);
            if (motion)
            {
                var initial = Current().WavePhase!.Value;
                PumpUntil(() => Math.Abs(Current().WavePhase!.Value - initial) is > .18f and < .82f);
                form.DrawToBitmap(second, form.ClientRectangle);
                var scale = form.Width / (float)DashboardLayout.Width;
                var strip = glyphs.SurfaceBounds(form.LayoutMap.Hero.Y);
                bool changed = false;
                for (int x = (int)(strip.Left * scale); x < strip.Right * scale; x++)
                for (int y = (int)(strip.Top * scale); y < strip.Bottom * scale; y++)
                    changed |= first.GetPixel(x, y) != second.GetPixel(x, y);
                Assert.True(changed);
                Assert.Same(glyphs, water.GetValue(form));
                Assert.Equal(cached, form.RasterCount);
                Assert.Equal(Plus.RemainingPercent, Current().Percent);
            }
            form.Update(s => s with { Snapshot = Plus with { RemainingPercent = 36, UsedPercent = 64 } });
            PumpUntil(() => !Current().Changing);
            form.DrawToBitmap(second, form.ClientRectangle);
            Assert.Equal(motion, Current().WavePhase.HasValue);
            Assert.Equal(motion, timer.Enabled);
            form.Execute(DashAction.Account);
            PumpUntil(() => !timer.Enabled);
            Assert.Null(water.GetValue(form));
            form.Execute(DashAction.Overview);
            PumpUntil(() => !motion || Current().WavePhase.HasValue);
            form.Hide();
            Assert.False(timer.Enabled);
            form.Open(work, false);
            form.DrawToBitmap(second, form.ClientRectangle);
            Assert.False(timer.Enabled);
            Assert.False(Current().Moving);
        });
    }

    [Fact]
    public void RealMouseHandlersExposeHoverRefreshAndLockWithoutTrayMenu()
    {
        Sta(() =>
        {
            using var form = Panel();
            form.Open(new(0, 0, 1200, 900), false);
            var invoked = new List<DashAction>();
            form.Command += invoked.Add;
            var size = form.Width / (float)DashboardLayout.Width;
            void Mouse(string method, Point center, MouseButtons button = MouseButtons.None)
            {
                var location = new Point((int)(center.X * size), (int)(center.Y * size));
                typeof(DashboardForm).GetMethod("OnMouse" + method,
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(form, [new MouseEventArgs(button, 1, location.X, location.Y, 0)]);
            }
            var target = form.LayoutMap.Targets.First(t => t.Action == DashAction.Refresh).Bounds;
            Mouse("Move", target.Location + new Size(7, 7));
            Assert.Equal(Cursors.Hand, form.Cursor);
            Mouse("Click", target.Location + new Size(7, 7), MouseButtons.Left);
            Assert.Equal([DashAction.Refresh], invoked);
            var r = form.LayoutMap.Plots.First().Bounds;
            Mouse("Move", r.Location + new Size(10, 10));
            Assert.Equal(Cursors.Cross, form.Cursor);
            Mouse("Click", r.Location + new Size(10, 10), MouseButtons.Left);
            Assert.True(form.Probe?.Locked);
            Mouse("Leave", Point.Empty);
            Assert.True(form.Probe?.Locked);
            Mouse("Click", r.Location + new Size(10, 10), MouseButtons.Right);
            Assert.Equal([DashAction.Refresh], invoked);
            Assert.DoesNotContain(form.LayoutMap.Targets, button => button.Title == "设置");
            var bars = form.LayoutMap.Plots.Single(p => p.Kind == PlotKind.Account).Bounds;
            Mouse("Click", bars.Location + new Size(42, 15), MouseButtons.Left);
            Assert.Equal(PlotKind.Account, form.Probe?.Kind);
            var selected = form.Probe;
            foreach (var action in new[] { DashAction.Refresh, DashAction.Pin, DashAction.Theme })
            {
                var rect = form.LayoutMap.Targets.Single(t => t.Action == action).Bounds;
                Mouse("Click", rect.Location + new Size(7, 7), MouseButtons.Left);
                Assert.Equal(selected, form.Probe);
            }
            form.Update(s => s with { ShowCloud = false });
            Assert.Null(form.Probe);
            form.HandleKey(Keys.Shift | Keys.Tab);
            Assert.Equal(DashAction.Refresh, form.FocusAction);
            form.HandleKey(Keys.Space);
            Assert.Equal(3, invoked.Count(a => a == DashAction.Refresh));
            form.Close();
            Assert.False(form.IsDisposed);
            Assert.False(form.Visible);
        });
    }

    [Fact]
    public void ModelPaginationAndRetryAreLocalOnly()
    {
        Sta(() =>
        {
            var report = DashboardRenderTests.Example(DashPage.Device, Plus).Device!;
            var pages = report with { Models = [.. report.Models, new("other", default)] };
            var calls = 0;
            using var form = new DashboardForm((_, _) => ++calls == 1 ?
                Task.FromException<LocalUsageReport>(new IOException()) : Task.FromResult(pages));
            form.Open(new(0, 0, 1200, 900), false);
            form.HandleKey(Keys.Control | Keys.D3);
            Assert.Equal(LoadState.Failed, form.State.DeviceState);
            Assert.True(form.LayoutMap.Has(DashAction.LocalRetry));
            form.Execute(DashAction.LocalRetry);
            Assert.Equal(LoadState.Loaded, form.State.DeviceState);
            form.Execute(DashAction.NextModels);
            Assert.Equal(3, form.State.ModelOffset);
            Assert.False(form.LayoutMap.Has(DashAction.ModelSecond));
            form.Execute(DashAction.ModelFirst);
            Assert.Equal("other", form.State.SelectedModel?.Model);
            form.Execute(DashAction.PreviousModels);
            Assert.Null(form.State.SelectedModel);
            Assert.Equal(0, form.State.ModelOffset);
            Assert.Equal(2, calls);
            form.HandleKey(Keys.Control | Keys.D2);
            Assert.Equal(DashPage.Account, form.State.Page);
            form.HandleKey(Keys.Control | Keys.P);
            Assert.True(form.State.Pinned);
        });
    }

    [Fact]
    public void ScreenReaderCanFindAndInvokeCurrentPageActionsWithoutStaleControls()
    {
        Sta(() =>
        {
            using var form = Panel();
            form.Open(new(0, 0, 1200, 900), false);
            var panel = form.AccessibilityObject;
            Assert.Equal(form.LayoutMap.Targets.Count, panel.GetChildCount());
            Assert.Null(panel.GetChild(-1));
            Assert.Null(panel.GetChild(999));
            var children = Enumerable.Range(0, panel.GetChildCount()).Select(i => panel.GetChild(i)!).ToArray();
            Assert.All(children, child =>
            {
                Assert.NotEmpty(child.Name!);
                Assert.Equal(AccessibleRole.PushButton, child.Role);
                Assert.Equal(panel, child.Parent);
                Assert.True(form.Bounds.Contains(child.Bounds));
                Assert.Equal(child.Name, panel.HitTest(child.Bounds.Left + 3, child.Bounds.Top + 3)?.Name);
            });
            Assert.Contains("Ctrl", children.Single(c => c.Name == "固定面板").KeyboardShortcut);
            var weekly = children.Single(c => c.Name == "周");
            var account = children.Single(c => c.Name == "账号统计");
            form.HandleKey(Keys.Tab);
            Assert.Equal("切换深浅主题", panel.GetFocused()?.Name);
            Assert.True(panel.GetFocused()!.State.HasFlag(AccessibleStates.Focused));
            account.DoDefaultAction();
            Assert.Equal(DashPage.Account, form.State.Page);
            Assert.True(account.State.HasFlag(AccessibleStates.Selected));
            Assert.True(weekly.State.HasFlag(AccessibleStates.Invisible));
            var actions = new List<DashAction>();
            form.Command += actions.Add;
            weekly.DoDefaultAction();
            Assert.Empty(actions);
            form.Update(s => s with { Refreshing = true });
            Assert.True(children.Single(c => c.Name == "刷新").State.HasFlag(AccessibleStates.Unavailable));
        });
    }

    [Fact]
    public void ModelSelectionFiltersTimelineAndTotalsWithoutAnotherDiskRead()
    {
        Sta(() =>
        {
            var reads = 0;
            var sample = DashboardRenderTests.Example(DashPage.Device, Plus).Device!;
            using var form = new DashboardForm((_, _) => { reads++; return Task.FromResult(sample); });
            form.Open(new(0, 0, 1200, 900), false);
            form.Execute(DashAction.Device);
            var model = sample.Models[1];
            var target = Assert.Single(form.LayoutMap.Targets, t => t.Title.Contains(model.Model));
            form.Execute(target.Action);
            Assert.Equal(model.Totals.Total, form.State.LocalPlot.Points.Sum(p => p.Value));
            Assert.True(form.LayoutMap.Targets.Single(t => t.Action == target.Action).Selected);
            form.HandleKey(Keys.Escape);
            Assert.True(form.Visible);
            Assert.Equal(sample.Totals.Total, form.State.LocalPlot.Points.Sum(p => p.Value));
            Assert.Equal(1, reads);
        });
    }

    [Fact]
    public void LockedPointSurvivesNewSamplesAndArrowKeysCanSwitchPlots()
    {
        Sta(() =>
        {
            using var form = Panel();
            form.Open(new(0, 0, 1200, 900), false);
            Assert.True(form.HandleKey(Keys.Left));
            var old = form.Probe!;
            var plot = form.State.QuotaPlot;
            var values = plot.Points.Skip(2).ToArray();
            form.Update(s => s with { QuotaPlot = plot with { Points = values } });
            Assert.Equal(old with { Index = old.Index - 2 }, form.Probe);
            Assert.True(form.HandleKey(Keys.Down));
            Assert.Equal(PlotKind.Account, form.Probe?.Kind);
            Assert.True(form.HandleKey(Keys.Up));
            Assert.Equal(PlotKind.Quota, form.Probe?.Kind);
            form.Update(s => s with { ShowQuota = false });
            Assert.Null(form.Probe);
        });
    }

    [Fact]
    public void DashboardSupportsNavigationShortcutsPinAndDismiss()
    {
        Sta(() =>
        {
            using var form = Panel();
            var actions = new List<DashAction>();
            form.Command += actions.Add;
            form.Open(new Rectangle(0, 0, 1400, 900), animate: false);
            var bottom = form.Bottom;
            form.Execute(DashAction.Account);
            Assert.Equal(DashPage.Account, form.State.Page);
            Assert.Equal(bottom, form.Bottom);
            Assert.True(form.HandleKey(Keys.Control | Keys.D1));
            Assert.Equal(DashPage.Overview, form.State.Page);
            form.Execute(DashAction.Pin);
            form.DismissIfUnpinned();
            Assert.True(form.Visible);
            Assert.True(form.HandleKey(Keys.F5));
            Assert.Contains(DashAction.Refresh, actions);
            form.Update(state => state with { Refreshable = false });
            form.HandleKey(Keys.F5);
            Assert.Single(actions);
            form.HandleKey(Keys.Tab);
            Assert.NotNull(form.FocusAction);
            form.HandleKey(Keys.Escape);
            Assert.False(form.Visible);
            Assert.False(form.State.Pinned);
        });
    }

    [Fact]
    public void PointerInspectionKeepsBaseLayerAndClickLocksSelectedPoint()
    {
        Sta(() =>
        {
            using var form = Panel();
            form.Open(new(0, 0, 1200, 900), false);
            using var frame = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(frame, form.ClientRectangle);
            var cached = form.RasterCount;
            var plot = form.LayoutMap.Plots[0].Bounds;
            for (var x = plot.Left; x < plot.Right; x++)
                form.Inspect(new Point(x, plot.Top + 20), false);
            Assert.NotNull(form.Probe);
            form.Inspect(new Point(plot.Left + 10, plot.Top + 10), true);
            Assert.True(form.Probe?.Locked);
            form.Inspect(Point.Empty, false);
            Assert.NotNull(form.Probe);
            form.DrawToBitmap(frame, form.ClientRectangle);
            Assert.Equal(cached, form.RasterCount);
            form.HandleKey(Keys.Left);
            form.HandleKey(Keys.Escape);
            Assert.Null(form.Probe);
            Assert.True(form.Visible);
            form.DismissIfUnpinned();
            Assert.False(form.Visible);
        });
    }

    [Fact]
    public void OnlyOpeningLocalPageReadsAndOldRequestsCannotReplaceNewerRange()
    {
        Sta(() =>
        {
            var requests = new List<(CancellationToken Token, TaskCompletionSource<LocalUsageReport> Source)>();
            using var form = new DashboardForm((_, token) =>
            {
                var source = new TaskCompletionSource<LocalUsageReport>();
                requests.Add((token, source));
                return source.Task;
            });
            form.Open(new(0, 0, 1200, 900), false);
            form.Execute(DashAction.Account);
            Assert.Empty(requests);
            form.Execute(DashAction.Device);
            Assert.Single(requests);
            form.Execute(DashAction.LocalHour);
            Assert.True(requests[0].Token.IsCancellationRequested);
            requests[1].Source.SetResult(new(LocalUsageRange.Hour1, Now, default, [], [], false));
            requests[0].Source.SetResult(new(LocalUsageRange.Hours24, Now, default, [], [], true));
            Application.DoEvents();
            Assert.Equal(LocalUsageRange.Hour1, form.State.Device?.Range);
            form.Execute(DashAction.LocalWeek);
            form.Hide();
            Assert.True(requests.Last().Token.IsCancellationRequested);
        });
    }

    private static DashboardForm Panel()
    {
        var form = new DashboardForm();
        form.Update(_ => DashboardRenderTests.Example(DashPage.Overview, Plus));
        return form;
    }

    internal static void Sta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); } catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
    }
}
