using System.Drawing;
using System.Windows.Forms;
using CodexQuota.Analytics;
using CodexQuota.Antigravity;
using CodexQuota.Codex;
using CodexQuota.Domain;
using CodexQuota.Refresh;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;
using CodexQuota.UI.Dashboard;
using static CodexQuota.Tests.UI.DashboardLayoutTests;

namespace CodexQuota.Tests.UI;

[Collection("Desktop")]
public sealed class TrayIntegrationTests
{
    [Fact]
    public void FirstRunShowsTheMountainCoverOnTheDashboard()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            Pump(() => test.Tray.Snapshot != null && test.Source.UsageReads == 1);
            test.Surface.Item("外观", "夜间").PerformClick();
            test.Tray.ShowDetails();
            var form = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => form.State.Cloud.Total > 0 && !form.State.Refreshing);

            var map = form.LayoutMap;
            var scale = PopupFit.For(Screen.FromControl(form).WorkingArea, form.DeviceDpi, map.Height).Scale;
            using var landscape = DashboardCoverTests.Landscape();
            using var expected = DashboardRenderer.Render(form.State, map, ResolvedTheme.Dark, scale, landscape,
                BackgroundSettingsService.DefaultOverlayPercent);
            using var actual = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(actual, form.ClientRectangle);
            var x = (int)((map.Hero.Left + 10) * scale);
            for (var y = map.Hero.Top + 22; y < map.Hero.Bottom - 20; y += 9)
            {
                var row = (int)(y * scale);
                Assert.Equal(expected.GetPixel(x, row), actual.GetPixel(x, row));
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThemeChangesSwitchOnlyTheDefaultCoverWithoutReopeningThePanel(bool custom)
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            Pump(() => test.Tray.Snapshot != null && test.Source.UsageReads == 1);
            if (custom)
            {
                using var scene = DashboardCoverTests.Landscape();
                Directory.CreateDirectory(Path.GetDirectoryName(test.ImagePath)!);
                scene.Save(test.ImagePath, System.Drawing.Imaging.ImageFormat.Png);
            }
            test.Surface.Item("外观", "白天").PerformClick();
            test.Tray.ShowDetails();
            var form = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => form.State.Cloud.Total > 0 && !form.State.Refreshing);
            var first = Strip();
            form.Execute(DashAction.Theme);
            Pump(() => !form.IsChangingTheme);
            var night = Strip();
            if (custom) Assert.Equal(first, night);
            else
            {
                Assert.NotEqual(first, night);
                Assert.True(first.Average(c => c.GetBrightness()) > .65);
                Assert.True(night.Average(c => c.GetBrightness()) < .5);
            }
            form.Hide();
            test.Surface.Item("外观", "白天").PerformClick();
            test.Tray.ShowDetails();
            Assert.Same(form, test.Tray.ActivePanel);
            Assert.Equal(first, Strip());
            Assert.Equal(custom, File.Exists(test.ImagePath));

            Color[] Strip()
            {
                using var frame = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(frame, form.ClientRectangle);
                var scale = form.Width / (float)DashboardLayout.Width;
                return Enumerable.Range(0, 12).Select(i => frame.GetPixel((int)(27 * scale),
                    (int)((form.LayoutMap.Hero.Top + 20 + i * 8) * scale))).ToArray();
            }
        });
    }

    [Fact]
    public void OneBackgroundDialogAppliesSceneAndShadowOnlyOnSave()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            Pump(() => test.Tray.Snapshot != null);
            var appearance = test.Surface.Item("外观").DropDownItems.OfType<ToolStripMenuItem>();
            Assert.DoesNotContain(appearance, i => i.Text is "动态山景" or "动态海景 · 鲸与灯塔" or "文字阴影");
            test.Tray.ShowDetails();
            var panel = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            foreach (var save in new[] { false, true })
            {
                EditBackground(test, form =>
                {
                    var choices = form.Controls.OfType<RadioButton>().ToArray();
                    var shadow = Assert.Single(form.Controls.OfType<CheckBox>());
                    var preview = Assert.Single(form.Controls.OfType<BackgroundPreviewPanel>());
                    Assert.Equal("静态山景", Assert.Single(choices, b => b.Checked).Text);
                    Assert.False(shadow.Enabled);
                    Assert.False(choices.Single(b => b.Text == "自选图片").AutoCheck);
                    choices.Single(b => b.Text == "动态山景").PerformClick();
                    Assert.True(shadow.Checked);
                    Assert.Equal(CoverScene.Valley, preview.Scene);
                    shadow.Checked = false;
                    choices.Single(b => b.Text == "动态海景").PerformClick();
                    Assert.Equal("动态海景", Assert.Single(choices, b => b.Checked).Text);
                    Assert.Equal(CoverScene.PaperTide, preview.Scene);
                    Assert.False(preview.ShowTextShadow);
                    Assert.True(test.Settings.ShowTextShadow);
                    Assert.False(test.Settings.DynamicCover);
                    form.Controls.OfType<Button>().Single(b => b.Text == (save ? "保存" : "取消")).PerformClick();
                });
                var reloaded = new AppSettingsService(test.Store);
                Assert.Equal(save ? CoverScene.PaperTide : CoverScene.Default, reloaded.Scene);
                Assert.Equal(!save, reloaded.ShowTextShadow);
                Assert.Equal(!save, panel.State.ShowTextShadow);
                Assert.Same(panel, test.Tray.ActivePanel);
                Assert.False(File.Exists(test.ImagePath));
            }
            EditBackground(test, form =>
            {
                Assert.False(Assert.Single(form.Controls.OfType<CheckBox>()).Checked);
                form.Controls.OfType<RadioButton>().Single(b => b.Text == "静态山景").PerformClick();
                form.Controls.OfType<Button>().Single(b => b.Text == "保存").PerformClick();
            });
            Assert.False(new AppSettingsService(test.Store).DynamicCover);
        });
    }

    [Fact]
    public void SwitchingBetweenSceneryAndSavedPhotoKeepsTheOriginalCopy()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            Directory.CreateDirectory(Path.GetDirectoryName(test.ImagePath)!);
            using (var image = DashboardCoverTests.Landscape())
                image.Save(test.ImagePath, System.Drawing.Imaging.ImageFormat.Png);
            var original = File.ReadAllBytes(test.ImagePath);
            foreach (var custom in new[] { false, true })
            {
                EditBackground(test, form =>
                {
                    var preview = Assert.Single(form.Controls.OfType<BackgroundPreviewPanel>());
                    Assert.Equal(custom, preview.UsingDefault);
                    var source = custom ? "自选图片" : "动态山景";
                    form.Controls.OfType<RadioButton>().Single(b => b.Text == source).PerformClick();
                    Assert.Equal(!custom, preview.UsingDefault);
                    Assert.Equal(!custom, Assert.Single(form.Controls.OfType<CheckBox>()).Enabled);
                    form.Controls.OfType<Button>().Single(b => b.Text == "保存").PerformClick();
                });
                Assert.Equal(custom, new AppSettingsService(test.Store).UseCustomCover);
                Assert.Equal(original, File.ReadAllBytes(test.ImagePath));
            }
        });
    }

    private static void EditBackground(Fixture test, Action<BackgroundSettingsForm> edit)
    {
        // Drive the modal editor on its own UI thread, using only the fixture's in-memory tray.
        using var timer = new System.Windows.Forms.Timer { Interval = 15 };
        Exception? error = null;
        timer.Tick += (_, _) =>
        {
            var form = Application.OpenForms.OfType<BackgroundSettingsForm>().FirstOrDefault(f => f.Visible);
            if (form == null) return;
            timer.Stop();
            error = Record.Exception(() => edit(form));
            if (!form.IsDisposed && form.Visible) form.Close();
        };
        timer.Start();
        test.Surface.Item("外观", "背景图设置…").PerformClick();
        Assert.False(timer.Enabled);
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    [Fact]
    public void AppearanceSwitchesOneQuotaStyleAndRemembersItAcrossLayouts()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            Pump(() => test.Surface.State?.Text == "72");
            test.Tray.ShowDetails();
            var panel = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            var menu = test.Surface.Item("外观", "额度样式");
            var items = menu.DropDownItems.OfType<ToolStripMenuItem>().ToArray();
            Assert.Equal(["动效圆环", "原版圆环", "水位数字"], items.Select(i => i.Text));
            Assert.Equal(QuotaStyle.AnimatedRing, panel.State.QuotaStyle);
            foreach (var style in new[] { QuotaStyle.WaterLevel, QuotaStyle.AnimatedRing, QuotaStyle.OriginalRing })
            {
                items[(int)style].PerformClick();
                Assert.Same(items[(int)style], Assert.Single(items, i => i.Checked));
                Assert.Equal(style, new AppSettingsService(test.Store).QuotaStyle);
                Assert.Same(panel, test.Tray.ActivePanel);
                Assert.Equal(style, panel.State.QuotaStyle);
                Assert.Equal(72, panel.State.Snapshot?.RemainingPercent);
                Assert.Equal("72", test.Surface.State?.Text);
            }
            panel.Hide();
            test.Surface.Item("外观", "额度样式", "水位数字").PerformClick();
            test.Tray.ShowDetails();
            Assert.Equal(QuotaStyle.WaterLevel, panel.State.QuotaStyle);
            test.Surface.Item("外观", "经典布局").PerformClick();
            Assert.False(menu.Available);
            test.Surface.Item("外观", "经典布局").PerformClick();
            Assert.True(menu.Available);
            Assert.Equal(QuotaStyle.WaterLevel, Assert.IsType<DashboardForm>(test.Tray.ActivePanel).State.QuotaStyle);
        });
    }

    [Fact]
    public void TrayAppearanceSwitchesPanelDesignInPlaceAndRestoresOriginalOptions()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            Pump(() => test.Surface.State?.Text == "72");
            var tray = test.Tray;
            ToolStripMenuItem Option(string title) => test.Surface.Item("外观", title);
            Option("白天").PerformClick();
            Option("刻度").PerformClick();
            Assert.False(tray.PanelVisible);
            tray.ShowDetails();
            var panel = Assert.IsType<DashboardForm>(tray.ActivePanel);
            Pump(() => !panel.State.Refreshing && panel.State.Cloud.Total > 0);
            panel.Execute(DashAction.Pin);
            panel.Execute(DashAction.Account);
            panel.HandleKey(Keys.Left);
            var before = panel.Bounds;
            var probe = panel.Probe;
            Assert.True(probe?.Locked);
            foreach (var (title, name) in new[] { ("刻度", PanelTheme.Dial), ("雾岭", PanelTheme.Ridge), ("潮汐", PanelTheme.Tide) })
            {
                Option(title).PerformClick();
                Assert.Same(panel, tray.ActivePanel);
                Assert.Equal(before, panel.Bounds);
                Assert.Equal(DashPage.Account, panel.State.Page);
                Assert.True(panel.State.Pinned);
                Assert.Equal(probe, panel.Probe);
                Assert.Equal(name, panel.State.PanelTheme);
                Assert.Equal(name, new AppSettingsService(test.Store).PanelTheme);
                Assert.Equal("72", test.Surface.State?.Text);
                Assert.Equal(72, panel.State.Snapshot?.RemainingPercent);
                Assert.Equal(title, Assert.Single(new[] { "原版面板", "刻度", "雾岭", "潮汐" }, t => Option(t).Checked));
                Assert.False(Option("额度样式").Available);
                Assert.False(Option("背景图设置…").Available);
                Assert.True(Option("白天").Checked);
                using var frame = new Bitmap(panel.Width, panel.Height);
                panel.DrawToBitmap(frame, panel.ClientRectangle);
                if (panel.LayoutMap.Has(DashAction.Playback))
                {
                    panel.Execute(DashAction.Playback);
                    Assert.True(panel.State.ScenePaused);
                    Assert.True(new AppSettingsService(test.Store).ScenePaused);
                    panel.Execute(DashAction.Playback);
                    Assert.False(panel.State.ScenePaused);
                }
            }
            Option("原版面板").PerformClick();
            Assert.True(Option("额度样式").Available);
            Assert.True(Option("背景图设置…").Available);
            Assert.Equal(PanelTheme.Original, panel.State.PanelTheme);
            Option("经典布局").PerformClick();
            Assert.IsType<DetailsForm>(tray.ActivePanel);
            Option("潮汐").PerformClick();
            Assert.False(test.Settings.ClassicLayout);
            Assert.Equal(PanelTheme.Tide, Assert.IsType<DashboardForm>(tray.ActivePanel).State.PanelTheme);
        });
    }

    [Fact]
    public void PreviewTrayShowsOnlyEssentialSettingsAndClassicOnlyRangeControls()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            Pump(() => test.Surface.State?.Text == "72");
            var shell = test.Surface;
            Assert.Equal(["额度来源", "刷新间隔", "外观", "概览图表", "设置", "账号登录…", "退出"], shell.MenuLabels);
            Assert.True(shell.Item("设置", "检查更新…").Enabled);
            Assert.True(shell.Item("设置", "从 GitHub 源码更新…").Enabled);
            Assert.True(shell.Item("外观", "背景图设置…").Available);
            Assert.True(shell.Item("外观", "跟随系统").Available);
            var charts = shell.Item("概览图表").DropDownItems.OfType<ToolStripMenuItem>().ToArray();
            Assert.Equal(["额度曲线", "Token 日用量"], charts.Where(i => i.Available).Select(i => i.Text ?? "").ToArray());
            shell.Item("外观", "经典布局").PerformClick();
            Assert.True(shell.Item("概览图表", "额度窗口").Available);
            shell.Item("概览图表", "额度窗口", "周额度").PerformClick();
            Assert.Equal(QuotaHistoryWindowMode.Weekly, test.Settings.QuotaWindowMode);
            shell.Item("概览图表", "额度范围", "今日").PerformClick();
            Assert.Equal(QuotaHistoryRange.Today, test.Settings.QuotaRange);
            shell.Item("概览图表", "额度范围", "6 小时").PerformClick();
            shell.Item("概览图表", "Token 范围", "90 天").PerformClick();
            Assert.Equal(QuotaHistoryRange.Hours6, test.Settings.QuotaRange);
            Assert.Equal(UsageHistoryRange.Days90, test.Settings.UsageRange);
            shell.Item("外观", "经典布局").PerformClick();
            Assert.False(shell.Item("概览图表", "额度窗口").Available);
            Assert.False(shell.Item("概览图表", "额度范围").Available);
            Assert.False(shell.Item("概览图表", "Token 范围").Available);
        });
    }

    [Fact]
    public void ExternalSignInRefreshesTheFullQuotaWithoutOpeningThePopup()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            Pump(() => test.Tray.Snapshot != null && test.Source.UsageReads == 1);
            test.Source.Notify(false);
            Pump(() => test.Tray.Snapshot == null);
            test.Source.Key = "second";
            test.Source.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            test.Source.Reply.SetResult(Pro with { AccountStamp = "stamp-2", ObservedAt = DateTimeOffset.UtcNow });
            test.Source.Notify(true);
            Pump(() => test.Surface.State?.Text == "83");
            Assert.False(test.Tray.PanelVisible);
            Assert.Equal(2, test.Source.UsageReads);
        });
    }

    [Fact]
    public void UnstampedClientWhileUsageIsStillLoadingGetsAnotherIdentityCheckAndRecordsSample()
    {
        DashboardFormTests.Sta(() =>
        {
            var delayed = new TaskCompletionSource<AccountUsageHistory>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var test = new Fixture(delayed.Task);
            Pump(() => test.Tray.Snapshot?.AccountStamp == "stamp-1" && test.Source.UsageReads == 1);
            var at = DateTimeOffset.Now;
            test.Source.Emit(Pro with { ObservedAt = at, AccountStamp = null });
            Pump(() => test.Tray.Snapshot?.RemainingPercent == 83);
            delayed.SetResult(Source.History(11));
            Pump(() => test.History.GetSamples("first", QuotaHistoryRange.Hours24, DateTimeOffset.Now, TimeZoneInfo.Local, 10080)
                .Any(s => s.UsedPercent == 17));
            Assert.Equal(1, test.Source.UsageReads);
        });
    }

    [Fact]
    public void AfterExternalLogoutRequireANewVerifiedSnapshotBeforeShowingAnotherAccount()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            Pump(() => test.Tray.Snapshot != null && test.Source.UsageReads == 1);
            test.Tray.ShowDetails();
            var form = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => form.State.Cloud.Total == 11);
            test.Source.Notify(false);
            Pump(() => form.State.Snapshot == null && form.State.Cloud.Days.Count == 0);
            test.Source.Key = "second";
            test.Source.SignedIn = true;
            test.Source.Emit(Pro with { AccountStamp = "stamp-2", ObservedAt = DateTimeOffset.UtcNow });
            Pump(() => form.State.Snapshot?.RemainingPercent == 83 && form.State.Cloud.Total == 22);
            Assert.Equal("83", test.Surface.State?.Text);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ManualUsageRefreshWaitsForIdentityCheckWithoutFlaggingFreshDataAsStale(bool timeout)
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            test.Tray.ShowDetails();
            var form = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => form.State.Cloud.Total == 11 && form.State.Snapshot != null && !form.State.Refreshing);
            var check = new TaskCompletionSource<AccountIdentity>(TaskCreationOptions.RunContinuationsAsynchronously);
            test.Source.NextIdentity = check;
            test.Source.Emit(Pro with { AccountStamp = null, ObservedAt = DateTimeOffset.UtcNow });
            Pump(() => Volatile.Read(ref test.Source.NextIdentity) == null);

            var usage = new TaskCompletionSource<AccountUsageHistory>(TaskCreationOptions.RunContinuationsAsynchronously);
            test.Source.Second = usage.Task;
            form.Execute(DashAction.Refresh);
            if (timeout) check.SetException(new IOException("Identity check timed out"));
            else check.SetResult(new AccountIdentity("first", "stamp-1"));
            Pump(() => form.State.CloudStale || test.Source.UsageReads == 2);
            Assert.False(form.State.CloudStale);
            Assert.Equal(11, form.State.Cloud.Total);
            usage.SetResult(Source.History(33));
            Pump(() => form.State.Cloud.Total == 33);
            Assert.Equal(2, test.Source.UsageReads);
        });
    }

    [Fact]
    public void FailedUsageSyncKeepsPreviousTotalsUntilTheNextSuccessfulRead()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            test.Tray.ShowDetails();
            var form = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => form.State.Cloud.Total == 11 && form.State.Snapshot != null && !form.State.Refreshing);
            var previous = form.State.CloudPlot;
            test.Source.Second = Task.FromException<AccountUsageHistory>(new IOException());
            form.Execute(DashAction.Refresh);
            Pump(() => form.State.CloudStale && form.State.Status == ManualRefreshStatus.Success && !form.State.Refreshing);
            Assert.Same(previous, form.State.CloudPlot);
            Assert.Equal(11, form.State.Cloud.Total);
            form.Execute(DashAction.Refresh);
            Pump(() => test.Source.UsageReads == 3 && !form.State.CloudStale);
            Assert.False(form.State.CloudUnavailable);
        });
    }

    [Fact]
    public void ManualFailureKeepsLatestQuotaAndUsesBothRetries()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            Pump(() => test.Tray.Snapshot != null && test.Source.UsageReads == 1);
            test.Tray.ShowDetails();
            var form = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => !form.State.Refreshing && form.State.Cloud.Total > 0);
            test.Source.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            test.Source.Reply.SetException(new IOException());
            form.Execute(DashAction.Refresh);
            Pump(() => form.State.Status == ManualRefreshStatus.Failure);
            Assert.Equal(72, form.State.Snapshot?.RemainingPercent);
            Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)], test.Retry.Calls);
        });
    }

    [Fact]
    public void HiddenSnapshotsDoNotRepaintAndWindowSelectionPersistsAcrossLayouts()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            var app = test.Tray;
            Pump(() => test.Surface.State?.Text == "72" && test.Source.UsageReads > 0);
            var paints = test.Surface.Renders;
            test.Source.Emit(Plus with { ObservedAt = DateTimeOffset.Now });
            Pump(() => app.Snapshot?.ObservedAt > DateTimeOffset.Now.AddSeconds(-30));
            Assert.Equal(paints, test.Surface.Renders);
            Assert.False(app.PanelVisible);
            Assert.Equal(0, test.Store.StartupWrites);
            app.ShowDetails();
            Assert.True(app.PanelVisible);
            var panel = Assert.IsType<DashboardForm>(app.ActivePanel);
            Pump(() => panel.State.Cloud.Total > 0);
            panel.Execute(DashAction.Weekly);
            panel.Execute(DashAction.QuotaToday);
            Assert.Equal(QuotaHistoryRange.Today, test.Settings.QuotaRange);
            Assert.True(Assert.Single(panel.LayoutMap.Targets, t => t.Title == "今日").Selected);
            panel.Execute(DashAction.QuotaWeek);
            panel.Execute(DashAction.CloudQuarter);
            Assert.Equal(QuotaHistoryWindowMode.Weekly, test.Settings.QuotaWindowMode);
            Assert.Equal(QuotaHistoryRange.Days7, test.Settings.QuotaRange);
            Assert.Equal(UsageHistoryRange.Days90, test.Settings.UsageRange);
            Assert.Equal(72, panel.State.Snapshot?.RemainingPercent);
            panel.Execute(DashAction.Theme);
            Assert.NotEqual(AppThemeMode.FollowSystem, test.Settings.ThemeMode);
            test.Surface.Item("外观", "经典布局").PerformClick();
            Assert.True(panel.IsDisposed);
            var classic = Assert.IsType<DetailsForm>(app.ActivePanel);
            classic.Close();
            Assert.False(app.PanelVisible);
            app.ShowDetails();
            Assert.True(app.PanelVisible);
            test.Source.Emit(Pro);
            Pump(() => test.Surface.State?.Text == "83");
            test.Surface.Item("外观", "经典布局").PerformClick();
            Assert.True(classic.IsDisposed);
            var next = Assert.IsType<DashboardForm>(app.ActivePanel);
            Assert.Equal("周额度", next.State.Selection.DisplayName);
            Assert.Equal(QuotaHistoryWindowMode.Weekly, test.Settings.QuotaWindowMode);
            test.Surface.Click();
            Assert.False(app.PanelVisible);
            test.Surface.Click();
            Assert.True(app.PanelVisible);
        });
    }

    [Fact]
    public void LoginChangeClearsPriorCloudAndRejectsDelayedResponse()
    {
        DashboardFormTests.Sta(() =>
        {
            var delayed = new TaskCompletionSource<AccountUsageHistory>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var test = new Fixture(delayed.Task);
            Pump(() => test.Source.UsageReads == 1 && test.Tray.Snapshot?.AccountStamp == "stamp-1");
            var fresh = new TaskCompletionSource<AccountUsageHistory>(TaskCreationOptions.RunContinuationsAsynchronously);
            test.Source.Second = fresh.Task;
            test.Tray.ShowDetails();
            var form = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            test.Source.Key = "second";
            var next = Pro with { AccountStamp = "stamp-2", ObservedAt = DateTimeOffset.UtcNow };
            test.Source.Emit(next);
            Pump(() => form.State.Snapshot?.RemainingPercent == 83);
            Assert.Empty(form.State.Cloud.Days);
            delayed.SetResult(Source.History(999));
            fresh.SetResult(Source.History(22));
            Pump(() => form.State.Cloud.Total == 22);
            Assert.Equal(22, form.State.Cloud.Total);
            Pump(() => test.History.GetSamples("second", QuotaHistoryRange.Hours24, DateTimeOffset.Now, TimeZoneInfo.Local, 10080).Count > 0);
            Assert.DoesNotContain(test.History.GetSamples("second", QuotaHistoryRange.Hours24, DateTimeOffset.Now, TimeZoneInfo.Local, 10080),
                p => p.UsedPercent == 41);
        });
    }

    [Fact]
    public void KeyChangeBeforeReplyDoesNotBlockLaterManualRefresh()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            Pump(() => test.Tray.Snapshot != null && test.Source.UsageReads == 1);
            test.Tray.ShowDetails();
            var form = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => !form.State.Refreshing && form.State.Cloud.Total == 11);
            test.Source.Key = "second";
            test.Source.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            form.Execute(DashAction.Refresh);
            Pump(() => form.State.Cloud.Total == 22 && form.State.Snapshot == null);
            test.Source.Reply.SetResult(Pro with { ObservedAt = DateTimeOffset.Now, AccountStamp = "stamp-2" });
            Pump(() => form.State.Snapshot?.RemainingPercent == 83 && !form.State.Refreshing);
            Assert.NotEqual(ManualRefreshStatus.Refreshing, form.State.Status);
            test.Source.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            form.Execute(DashAction.Refresh);
            Assert.Equal(ManualRefreshStatus.Refreshing, form.State.Status);
            test.Source.Reply.SetResult(Pro with { ObservedAt = DateTimeOffset.Now, AccountStamp = "stamp-2" });
            Pump(() => form.State.Status == ManualRefreshStatus.Success);
        });
    }

    [Fact]
    public void ManualRefreshProvidesImmediateFeedbackAndDoesNotDependOnProfileLatency()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            Pump(() => test.Surface.State?.Text == "72");
            test.Tray.ShowDetails();
            var form = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => !form.State.Refreshing);
            test.Source.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            form.Execute(DashAction.Refresh);
            Assert.Equal(ManualRefreshStatus.Refreshing, form.State.Status);
            test.Source.Reply.SetResult(Pro with { ObservedAt = DateTimeOffset.Now });
            Pump(() => form.State.Status == ManualRefreshStatus.Success);
            Assert.Equal(83, form.State.Snapshot?.RemainingPercent);
            test.Surface.Item("刷新间隔", "5 分钟").PerformClick();
            Assert.Equal(TimeSpan.FromMinutes(5), form.State.Interval);
            test.Surface.Item("概览图表", "Token 日用量").PerformClick();
            Assert.False(form.State.ShowCloud);
            test.Surface.Item("概览图表", "额度曲线").PerformClick();
            Assert.False(form.State.ShowQuota);
        });
    }

    [Fact]
    public void TrayMenuSwitchesTheHeroAndRefreshWithoutMixingAccounts()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            test.Tray.ShowDetails();
            var panel = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => test.Surface.State?.Text == "72" && panel.State.Cloud.Total == 11 && !panel.State.Refreshing);
            Assert.Equal(0, test.Gemini.QuotaReads);
            Assert.Equal("Codex 额度", panel.AccessibleName);
            Assert.False(test.Surface.Item("设置", "复制 agy 状态栏配置").Available);
            var title = new Rectangle(0, 0, DashboardLayout.ThemeBounds.Left, 50);
            Assert.DoesNotContain(panel.LayoutMap.Targets, t => title.IntersectsWith(t.Bounds));
            panel.Execute(DashAction.Account);
            test.Gemini.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            test.Surface.Item("额度来源", "Gemini").PerformClick();
            Assert.Equal("Gemini 额度", panel.AccessibleName);
            Assert.True(test.Surface.Item("设置", "复制 agy 状态栏配置").Available);
            Assert.DoesNotContain(panel.LayoutMap.Targets, t => title.IntersectsWith(t.Bounds));
            Assert.Null(panel.State.Snapshot);
            Assert.Equal("--", test.Surface.State?.Text);
            Assert.Equal(DashPage.Overview, panel.State.Page);
            Assert.Empty(panel.State.Cloud.Days);
            Assert.Equal(PlotKind.Account, Assert.Single(panel.LayoutMap.Plots).Kind);
            Assert.False(panel.LayoutMap.Has(DashAction.SignIn));
            Assert.False(test.Surface.Item("账号登录…").Available);
            Assert.True(test.Surface.Item("概览图表").Available);
            Assert.True(test.Surface.Item("额度来源", "Gemini").Checked);
            Assert.False(test.Surface.Item("额度来源", "Codex").Checked);
            Assert.Equal(QuotaProvider.Gemini, new AppSettingsService(test.Store).Provider);
            test.Gemini.Reply.SetResult(Pro);
            Pump(() => test.Surface.State?.Text == "83" && !panel.State.Refreshing);
            Assert.Equal(83, panel.State.Snapshot?.RemainingPercent);
            Assert.StartsWith("Gemini", test.Surface.Tooltip);
            Assert.StartsWith("Gemini", panel.AccessibleDescription);
            test.Source.Emit(Plus);
            test.Source.Notify(false);
            panel.Execute(DashAction.Account);
            Assert.Equal(DashPage.Overview, panel.State.Page);
            panel.HandleKey(Keys.Control | Keys.D2);
            panel.HandleKey(Keys.Control | Keys.D3);
            Pump(() => panel.State.DeviceState == LoadState.Loaded);
            Assert.Equal(DashPage.Device, panel.State.Page);
            panel.HandleKey(Keys.Control | Keys.D1);
            Assert.Equal(2, panel.LayoutMap.Plots.Count);
            Assert.Equal("83", test.Surface.State?.Text);
            test.Gemini.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            panel.Execute(DashAction.Refresh);
            Assert.Equal(ManualRefreshStatus.Refreshing, panel.State.Status);
            test.Gemini.Reply.SetResult(Plus with { Benefits = null });
            Pump(() => panel.State.Status == ManualRefreshStatus.Success && !panel.State.Refreshing);
            Assert.Equal("72", test.Surface.State?.Text);
            Assert.Equal(59, panel.State.Snapshot?.SecondaryWindow?.RemainingPercent);
            Assert.Contains("周额度剩余 59%", test.Surface.Tooltip);
            Assert.Equal(1, test.Source.UsageReads);
            Assert.Equal(0, test.Gemini.UsageReads);
            test.Source.Notify(true);
            Application.DoEvents();
            test.Surface.Item("额度来源", "Codex").PerformClick();
            Pump(() => !panel.State.IsGemini && panel.State.Cloud.Total == 11 && panel.State.Snapshot != null);
            Assert.Equal(QuotaProvider.Codex, new AppSettingsService(test.Store).Provider);
            Assert.Equal("Codex 额度", panel.AccessibleName);
            Assert.True(test.Surface.Item("额度来源", "Codex").Checked);
            Assert.False(test.Surface.Item("额度来源", "Gemini").Checked);
            Assert.StartsWith("Codex", test.Surface.Tooltip);
            Assert.True(panel.LayoutMap.Has(DashAction.Account));
            Assert.True(test.Surface.Item("概览图表").Available);
            Assert.True(test.Surface.Item("账号登录…").Available);
        });
    }

    [Fact]
    public void TrayMenuCanSelectGeminiWithThePanelClosedAndDoesNotRestartTheSameSource()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            Pump(() => test.Surface.State?.Text == "72");
            test.Tray.ShowDetails();
            var panel = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            panel.Execute(DashAction.Account);
            panel.Hide();
            test.Gemini.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            test.Gemini.Reply.SetResult(Pro);
            var gemini = test.Surface.Item("额度来源", "Gemini");
            gemini.PerformClick();
            Pump(() => test.Surface.State?.Text == "83");
            gemini.PerformClick();
            Assert.False(test.Tray.PanelVisible);
            Assert.Equal("83", test.Surface.State?.Text);
            Assert.Empty(test.LocalReads);
            test.Tray.ShowDetails();
            Assert.True(panel.State.IsGemini);
            Assert.Equal(DashPage.Overview, panel.State.Page);
            Assert.Equal(83, panel.State.Snapshot?.RemainingPercent);
            Assert.Equal(2, panel.LayoutMap.Plots.Count);
            Assert.Equal([LocalUsageRange.Days30], test.LocalReads);
            Assert.Equal(1, test.Gemini.QuotaReads);
        });
    }

    [Fact]
    public void StartingInGeminiCanRecoverFromVerificationAndNeverReadsCodex()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture(gemini: true);
            test.Tray.ShowDetails();
            var panel = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => panel.State.GeminiIssue == GeminiIssue.VerifyAccount && !panel.State.Refreshing);
            Assert.Equal("--", test.Surface.State?.Text);
            Assert.Contains("验证", test.Surface.Tooltip);
            Assert.Equal(ManualRefreshStatus.None, panel.State.Status);
            Assert.Equal(0, test.Source.UsageReads);
            Assert.Equal(0, test.Source.QuotaReads);
            test.Gemini.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            panel.HandleKey(Keys.F5);
            test.Gemini.Reply.SetResult(Pro);
            Pump(() => panel.State.Status == ManualRefreshStatus.Success && !panel.State.Refreshing);
            Assert.Equal("83", test.Surface.State?.Text);
            Assert.Null(panel.State.GeminiIssue);
            test.Gemini.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            test.Gemini.Reply.SetException(new IOException());
            panel.Execute(DashAction.Refresh);
            Pump(() => panel.State.Status == ManualRefreshStatus.Failure && !panel.State.Refreshing);
            Assert.Equal("83", test.Surface.State?.Text);
            Assert.Equal(0, test.Source.QuotaReads);
            Assert.Equal(0, test.Source.UsageReads);
            Assert.False(File.Exists(test.HistoryPath));
            test.Gemini.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            test.Gemini.Reply.SetException(new GeminiUsageException(GeminiIssue.SignIn));
            panel.Execute(DashAction.Refresh);
            Pump(() => panel.State.GeminiIssue == GeminiIssue.SignIn);
            Assert.Null(panel.State.Snapshot);
            Assert.Equal("--", test.Surface.State?.Text);
        });
    }

    private static LocalUsageReport AgUsage(LocalUsageRange range, int input = 100, bool partial = false)
    {
        var now = DateTimeOffset.UtcNow;
        var timeline = new UsageTimeline(range, now, TimeZoneInfo.Utc);
        timeline.Add(new(Guid.NewGuid(), now.AddDays(-1), "gemini-other", new(501, 0, 24, 9, 525, 1)));
        timeline.Add(new(Guid.NewGuid(), now, "gemini-neon-medium", new(input, 10, 25, 0, input + 25, 1)
            { MissingReasoning = true }));
        timeline.Add(new(Guid.NewGuid(), now, "gemini-flash", new(30, 10, 5, 3, 35, 1)));
        return timeline.Build(partial);
    }

    [Fact]
    public void GeminiLocalDaysAndModelsAreUsableEvenWhenVerificationIsPending()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture(gemini: true);
            test.ReadLocal = (range, _) => Task.FromResult(AgUsage(range, partial: range == LocalUsageRange.Days90));
            test.Tray.ShowDetails();
            var panel = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => panel.State.GeminiIssue == GeminiIssue.VerifyAccount && !panel.State.Refreshing);
            Assert.Equal(685, panel.State.Cloud.Total);
            Assert.Equal(30, panel.State.Cloud.Days.Count);
            Assert.Equal(160, panel.State.Cloud.Days[^1].Tokens);
            Assert.Null(panel.State.Summary);
            Assert.Equal(525, panel.State.Cloud.Days[^2].Tokens);
            Assert.Equal(0, panel.State.Cloud.Days[^3].Tokens);
            var quotaReads = test.Gemini.QuotaReads;
            panel.Execute(DashAction.CloudQuarter);
            Assert.Equal(90, panel.State.Cloud.Days.Count);
            Assert.True(panel.State.LocalDaysPartial);
            panel.Execute(DashAction.CloudWeek);
            Assert.Equal(7, panel.State.Cloud.Days.Count);
            Assert.False(panel.State.LocalDaysPartial);
            panel.Execute(DashAction.Device);
            panel.Execute(DashAction.LocalWeek);
            Assert.Equal(685, panel.State.DisplayedTotals?.Total);
            var bounds = Assert.Single(panel.LayoutMap.Plots).Bounds;
            panel.Inspect(new(bounds.Right - 10, bounds.Top + 4), true);
            Assert.Equal(6, panel.State.SelectedDay?.Index);
            Assert.Equal(160, panel.State.DisplayedTotals?.Total);
            Assert.Equal(2, panel.State.ModelRows.Count);
            Assert.True(panel.State.DisplayedTotals?.MissingReasoning);
            panel.Execute(DashAction.ModelFirst);
            Assert.Equal("gemini-neon-medium", panel.State.SelectedModel?.Model);
            Assert.Equal(125, panel.State.DisplayedTotals?.Total);
            Assert.Equal(10, panel.State.DisplayedTotals?.CachedInput);
            test.ReadLocal = (range, _) => Task.FromResult(AgUsage(range, 200));
            panel.HandleKey(Keys.F5);
            Assert.Equal(225, panel.State.DisplayedTotals?.Total);
            Assert.Equal(6, panel.State.SelectedDay?.Index);
            panel.Execute(DashAction.Overview);
            Assert.Equal(260, panel.State.Cloud.Days[^1].Tokens);
            panel.Execute(DashAction.Device);
            Assert.Equal(quotaReads, test.Gemini.QuotaReads);
            Assert.Equal(0, test.Source.UsageReads);
            Assert.Equal(0, test.Source.QuotaReads);
            Assert.False(File.Exists(test.HistoryPath));
            Assert.False(File.Exists(test.GeminiPath));
            test.ReadLocal = (_, _) => Task.FromException<LocalUsageReport>(new IOException());
            panel.HandleKey(Keys.F5);
            Assert.Equal(LoadState.Failed, panel.State.DeviceState);
            Assert.Null(panel.State.DisplayedTotals);
            Assert.True(panel.LayoutMap.Has(DashAction.LocalRetry));
            test.ReadLocal = (range, _) => Task.FromResult(AgUsage(range));
            panel.Execute(DashAction.LocalRetry);
            Assert.Equal(LoadState.Loaded, panel.State.DeviceState);
        });
    }

    [Fact]
    public void DelayedGeminiLogsCannotOverwriteAnotherRangeOrProvider()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture(gemini: true);
            var requests = new List<(CancellationToken Token, TaskCompletionSource<LocalUsageReport> Read)>();
            test.ReadLocal = (_, token) =>
            {
                requests.Add((token, new(TaskCreationOptions.RunContinuationsAsynchronously)));
                return requests[^1].Read.Task;
            };
            test.Tray.ShowDetails();
            var panel = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => !panel.State.Refreshing && panel.State.CloudPending);
            panel.Execute(DashAction.CloudQuarter);
            Assert.True(requests[0].Token.IsCancellationRequested);
            requests[1].Read.SetResult(AgUsage(LocalUsageRange.Days90));
            Pump(() => panel.State.Cloud.Days.Count == 90);
            requests[0].Read.SetResult(AgUsage(LocalUsageRange.Days30, 999));
            Application.DoEvents();
            Assert.Equal(685, panel.State.Cloud.Total);
            panel.Execute(DashAction.CloudWeek);
            var toggle = test.Surface.Item("概览图表", "Token 日用量");
            toggle.PerformClick();
            Assert.True(requests[2].Token.IsCancellationRequested);
            Assert.Empty(panel.LayoutMap.Plots);
            toggle.PerformClick();
            panel.Hide();
            Assert.True(requests[3].Token.IsCancellationRequested);
            test.Tray.ShowDetails();
            var current = requests[^1];
            panel.Execute(DashAction.Device);
            Assert.True(current.Token.IsCancellationRequested);
            var device = requests[^1];
            test.Surface.Item("额度来源", "Codex").PerformClick();
            Assert.True(device.Token.IsCancellationRequested);
            foreach (var (_, read) in requests.Skip(2)) read.SetResult(AgUsage(LocalUsageRange.Days7, 666));
            Pump(() => !panel.State.IsGemini && panel.State.Cloud.Total == 11);
            Assert.Null(panel.State.Device);
            Assert.Equal(UsageHistoryRange.Days30, panel.State.CloudRange);
            Assert.True(panel.State.ShowCloud);
        });
    }

    [Fact]
    public void CreditsAreOptionalThrottledIndependentAndClearedWhenSwitching()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture(gemini: true);
            test.Tray.ShowDetails();
            var panel = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => panel.State.GeminiIssue == GeminiIssue.VerifyAccount && !panel.State.Refreshing);
            var toggle = test.Surface.Item("设置", "显示 AI 积分");
            Assert.True(toggle.Available);
            Assert.False(test.Settings.ShowGeminiCredits);
            Assert.False(panel.State.ShowGeminiCredits);
            test.Gemini.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            test.Gemini.Reply.SetResult(Pro with { ObservedAt = DateTimeOffset.Now });
            panel.HandleKey(Keys.F5);
            Pump(() => panel.State.Status == ManualRefreshStatus.Success && !panel.State.Refreshing);
            Assert.Equal(0, test.CreditReads);
            panel.Hide();
            toggle.PerformClick();
            Assert.True(new AppSettingsService(test.Store).ShowGeminiCredits);
            Assert.Equal(0, test.CreditReads);
            test.ReadCredits = _ => Task.FromResult<GeminiCredits?>(new(0, "Pro"));
            test.Tray.ShowDetails();
            Assert.True(panel.State.ShowGeminiCredits);
            Assert.Equal(0, panel.State.Credits?.Balance);
            panel.Execute(DashAction.Device);
            panel.Execute(DashAction.Overview);
            Assert.Equal(1, test.CreditReads);
            test.ReadCredits = _ => Task.FromResult<GeminiCredits?>(null);
            panel.HandleKey(Keys.F5);
            Pump(() => test.CreditReads == 2 && !panel.State.Refreshing && panel.State.Status == ManualRefreshStatus.Success);
            Assert.Null(panel.State.Credits);
            Assert.Equal(LoadState.Loaded, panel.State.CreditsState);
            test.ReadCredits = _ => Task.FromException<GeminiCredits?>(new IOException());
            panel.HandleKey(Keys.F5);
            Pump(() => test.CreditReads == 3 && !panel.State.Refreshing && panel.State.Status == ManualRefreshStatus.Success);
            Assert.Equal(LoadState.Failed, panel.State.CreditsState);
            Assert.Equal(83, panel.State.Snapshot?.RemainingPercent);
            var late = new TaskCompletionSource<GeminiCredits?>(TaskCreationOptions.RunContinuationsAsynchronously);
            CancellationToken pending = default;
            test.ReadCredits = token => { pending = token; return late.Task; };
            panel.HandleKey(Keys.F5);
            Pump(() => panel.State.CreditsState == LoadState.Loading);
            test.Surface.Item("额度来源", "Codex").PerformClick();
            Assert.True(pending.IsCancellationRequested);
            late.SetResult(new(99, "Ultra"));
            Pump(() => !panel.State.IsGemini && panel.State.Cloud.Total == 11);
            Assert.Null(panel.State.Credits);
            Assert.False(panel.State.ShowGeminiCredits);
            Assert.False(toggle.Available);
        });
    }

    [Fact]
    public void BothGeminiWindowsAreSampledAndOnlyIdentifiedAccountsReachTheirOwnJournal()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture(gemini: true);
            test.Tray.ShowDetails();
            var panel = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => panel.State.GeminiIssue == GeminiIssue.VerifyAccount && !panel.State.Refreshing);
            var now = DateTimeOffset.UtcNow;
            void Refresh(QuotaSnapshot sample)
            {
                test.Gemini.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
                test.Gemini.Reply.SetResult(sample);
                panel.HandleKey(Keys.F5);
                Pump(() => !panel.State.Refreshing && panel.State.Status == ManualRefreshStatus.Success &&
                    panel.State.Snapshot == sample && panel.State.SampleCount > 0);
            }
            var anonymous = Plus with { ObservedAt = now.AddMinutes(-4), Benefits = null };
            Refresh(anonymous);
            Assert.False(File.Exists(test.GeminiPath));
            Assert.False(File.Exists(test.HistoryPath));
            Refresh(anonymous with { ObservedAt = now.AddMinutes(-3), UsedPercent = 30, RemainingPercent = 70 });
            Pump(() => panel.State.SampleCount == 2);
            panel.Execute(DashAction.Weekly);
            Pump(() => panel.State.SampleCount == 2);
            Assert.Equal(10080, panel.State.Selection.WindowDurationMinutes);
            Assert.Equal(70, panel.State.Snapshot?.RemainingPercent);
            var recognized = anonymous with { ObservedAt = now.AddMinutes(-2), AccountStamp = "agy-first" };
            Refresh(recognized);
            Assert.Equal(1, panel.State.SampleCount);
            Refresh(recognized with { ObservedAt = now.AddMinutes(-1), AccountStamp = "agy-second" });
            Assert.Equal(1, panel.State.SampleCount);
            Assert.False(File.Exists(test.HistoryPath));
            var history = new QuotaHistoryService(test.GeminiPath, TimeProvider.System);
            foreach (var key in new[] { "agy-first", "agy-second" })
            {
                var shortSample = Assert.Single(history.GetSamples(key, QuotaHistoryRange.Hours24, now, TimeZoneInfo.Utc, 300));
                Assert.Equal(28, shortSample.UsedPercent);
                var weekSample = Assert.Single(history.GetSamples(key, QuotaHistoryRange.Hours24, now, TimeZoneInfo.Utc, 10080));
                Assert.Equal(41, weekSample.UsedPercent);
            }
            Assert.Empty(history.GetSamples("agy-session", QuotaHistoryRange.Hours24, now, TimeZoneInfo.Utc, 300));
        });
    }

    [Fact]
    public void LateCodexProfileAndManualRefreshDoNotPopulateGemini()
    {
        DashboardFormTests.Sta(() =>
        {
            var delayed = new TaskCompletionSource<AccountUsageHistory>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var test = new Fixture(delayed.Task);
            test.Tray.ShowDetails();
            var panel = Assert.IsType<DashboardForm>(test.Tray.ActivePanel);
            Pump(() => test.Source.UsageReads == 1 && test.Surface.State?.Text == "72" && !panel.State.Refreshing);
            test.Source.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            panel.Execute(DashAction.Refresh);
            Pump(() => panel.State.Refreshing);
            test.Gemini.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            test.Gemini.Reply.SetResult(Pro);
            test.Surface.Item("额度来源", "Gemini").PerformClick();
            delayed.SetResult(Source.History(987));
            test.Source.Reply.SetResult(Plus);
            Pump(() => test.Surface.State?.Text == "83" && !panel.State.Refreshing);
            Assert.Equal(ManualRefreshStatus.None, panel.State.Status);
            Assert.Null(panel.State.Summary);
            Assert.Empty(panel.State.Cloud.Days);
            Assert.Empty(panel.State.QuotaPlot.Points);
            Assert.False(panel.State.CloudPending);
            Assert.False(panel.State.CloudStale);
            Assert.DoesNotContain(test.History.GetSamples("first", QuotaHistoryRange.Hours24,
                DateTimeOffset.Now, TimeZoneInfo.Local, 10080), sample => sample.UsedPercent == 17);
        });
    }

    [Fact]
    public void RapidSwitchesCancelTheOldReadAndClassicUsesTheSelectedQuota()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Fixture();
            Pump(() => test.Surface.State?.Text == "72");
            var delayed = new TaskCompletionSource<QuotaSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
            test.Gemini.Reply = delayed;
            test.Surface.Item("额度来源", "Gemini").PerformClick();
            Pump(() => test.Gemini.QuotaReads > 0);
            test.Surface.Item("额度来源", "Codex").PerformClick();
            delayed.SetResult(Pro);
            Pump(() => test.Surface.State?.Text == "72");
            Assert.StartsWith("Codex", test.Surface.Tooltip);
            test.Surface.Item("外观", "经典布局").PerformClick();
            test.Tray.ShowDetails();
            var classic = Assert.IsType<DetailsForm>(test.Tray.ActivePanel);
            for (var i = 0; i < 4; i++)
            {
                test.Surface.Item("额度来源", "Gemini").PerformClick();
                test.Surface.Item("额度来源", "Codex").PerformClick();
            }
            test.Surface.Item("额度来源", "Gemini").PerformClick();
            Pump(() => test.Surface.State?.Text == "83");
            Assert.Contains(classic.Controls.OfType<Label>(), l => l.Text == "Gemini 周额度");
            Assert.Equal(2, classic.Controls.OfType<HistoryChartControl>().Count(c => c.Visible));
            test.Surface.Item("额度来源", "Codex").PerformClick();
            Pump(() => test.Surface.State?.Text == "72");
            Assert.Contains(classic.Controls.OfType<Label>(), l => l.Text.StartsWith("Codex"));
        });
    }

    private static void Pump(Func<bool> ready)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        do { Application.DoEvents(); Thread.Sleep(5); }
        while (!ready() && DateTime.UtcNow < until);
        Assert.True(ready());
    }

    private sealed class Retry : IAsyncDelay
    {
        internal readonly List<TimeSpan> Calls = [];
        public Task DelayAsync(TimeSpan delay, CancellationToken token)
        {
            Calls.Add(delay);
            return Task.CompletedTask;
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        internal string ImagePath => Path.Combine(_root, "b.png");
        internal string HistoryPath => Path.Combine(_root, "h.jsonl");
        internal string GeminiPath => Path.Combine(_root, "gemini.jsonl");
        internal readonly List<LocalUsageRange> LocalReads = [];
        internal int CreditReads;
        internal Func<CancellationToken, Task<GeminiCredits?>> ReadCredits = _ => Task.FromResult<GeminiCredits?>(null);
        internal Func<LocalUsageRange, CancellationToken, Task<LocalUsageReport>> ReadLocal =
            (range, _) => Task.FromResult(new UsageTimeline(range, DateTimeOffset.Now, TimeZoneInfo.Local).Build(false));
        internal readonly MemoryStore Store = new();
        internal readonly Source Source = new();
        internal readonly Source Gemini = new();
        internal readonly Retry Retry = new();
        internal readonly Surface Surface = new();
        internal readonly AppSettingsService Settings;
        internal readonly TrayApplicationContext Tray;
        internal readonly QuotaHistoryService History;

        internal Fixture(Task<AccountUsageHistory>? pending = null, bool gemini = false)
        {
            Source.Pending = pending;
            Settings = new(Store);
            if (gemini)
            {
                Settings.SetProvider(QuotaProvider.Gemini);
                Gemini.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Gemini.Reply.SetException(new GeminiUsageException(GeminiIssue.VerifyAccount));
            }
            History = new(HistoryPath, TimeProvider.System);
            Tray = new(new(new(Source, Retry), new SystemAsyncDelay()),
                new(Store, Path.Combine(_root, "preview.exe")), new(Store, ImagePath),
                Settings, Source, Source, History, Surface, true,
                new(new(Gemini, new Retry()), new SystemAsyncDelay()), new(GeminiPath, TimeProvider.System),
                (range, token) => { LocalReads.Add(range); return ReadLocal(range, token); },
                token => { CreditReads++; return ReadCredits(token); });
        }

        public void Dispose()
        {
            Tray.ExitThread();
            Tray.Dispose();
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }
    }

    private sealed class Surface : ITraySurface
    {
        private ContextMenuStrip? _menu;
        internal int Renders;
        internal QuotaVisualState? State;
        public event Action? Toggle;
        public void Start(ContextMenuStrip menu) => _menu = menu;
        public void SetIcon(QuotaVisualState state) { State = state; Renders++; }
        internal string Tooltip = "";
        public void SetTooltip(string text) { Assert.InRange(text.Length, 1, 63); Tooltip = text; }
        public void NotifyUpdated() { }
        internal void Click() => Toggle?.Invoke();
        public void Dispose() { }
        internal string[] MenuLabels => _menu!.Items.OfType<ToolStripMenuItem>()
            .Where(i => i.Available).Select(i => i.Text ?? "").ToArray();
        internal ToolStripMenuItem Item(params string[] names)
        {
            var collection = _menu!.Items;
            ToolStripMenuItem? element = null;
            foreach (var name in names)
            {
                element = collection.OfType<ToolStripMenuItem>().Single(i => i.Text == name);
                collection = element.DropDownItems;
            }
            return element!;
        }
    }

    private sealed class Source : IQuotaSource, IAccountUsageSource, IAccountAuthSource, IAccountSessionSource
    {
        internal string Key = "first";
        internal bool SignedIn = true;
        public event Action<bool>? AccountChanged;
        public void Notify(bool signedIn)
        {
            SignedIn = signedIn;
            AccountChanged?.Invoke(signedIn);
        }
        internal TaskCompletionSource<AccountIdentity>? NextIdentity;
        public Task<AccountIdentity> ReadIdentityAsync(CancellationToken token) =>
            Interlocked.Exchange(ref NextIdentity, null)?.Task.WaitAsync(token) ??
            Task.FromResult(SignedIn ? new AccountIdentity(Key, Key == "first" ? "stamp-1" : "stamp-2") : new(null, null));
        internal int UsageReads;
        internal TaskCompletionSource<QuotaSnapshot>? Reply;
        internal Task<AccountUsageHistory>? Pending;
        internal Task<AccountUsageHistory>? Second;
        public event EventHandler<QuotaSnapshot>? QuotaUpdated;
        public void Emit(QuotaSnapshot s) => QuotaUpdated?.Invoke(this, s);
        internal int QuotaReads;
        public Task<QuotaSnapshot> ReadAsync(CancellationToken token)
        {
            Interlocked.Increment(ref QuotaReads);
            return Reply?.Task.WaitAsync(token) ?? Task.FromResult(Plus with { AccountStamp = "stamp-1", ObservedAt = DateTimeOffset.UtcNow });
        }
        public Task<string> ReadAccountKeyAsync(CancellationToken token) => Task.FromResult(Key);
        internal static AccountUsageHistory History(int value) =>
            new([new(new(2026, 12, 21), value)], new(value, value, 1, 1, 1));
        public Task<AccountUsageHistory> ReadUsageAsync(CancellationToken token)
        {
            var n = Interlocked.Increment(ref UsageReads);
            if (n == 1 && Pending != null) return Pending;
            if (n == 2 && Second != null) return Second.WaitAsync(token);
            return Task.FromResult(History(Key == "first" ? 11 : 22));
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task<AccountLoginSession> StartChatGptLoginAsync(CancellationToken token) => throw new NotSupportedException();
        public Task CancelLoginAsync(string id, CancellationToken token) => throw new NotSupportedException();
    }

    private sealed class MemoryStore : IAppSettingsStore, IStartupStore, IBackgroundSettingsStore
    {
        private readonly Dictionary<string, string> _values = new();
        internal int StartupWrites;
        public string? Read(string name) => _values.GetValueOrDefault(name);
        public void Write(string name, string value) => _values[name] = value;
        public string? Placement { get; set; }
        public string? ReadCoverPlacement() => Placement;
        public void WriteCoverPlacement(string value) => Placement = value;

        public int? ReadCoverDarkness() => null;
        public void WriteCoverDarkness(int value) => throw new NotSupportedException();
        public int? ReadOverlayPercent() => null;
        public void WriteOverlayPercent(int value) => throw new NotSupportedException();
        public string? ReadRunValue(string name) => null;
        public void WriteRunValue(string name, string value) => StartupWrites++;
        public void DeleteRunValue(string name) => StartupWrites++;
        public bool? ReadStartWithWindowsPreference() => null;
        public void WriteStartWithWindowsPreference(bool enabled) => StartupWrites++;
    }
}
