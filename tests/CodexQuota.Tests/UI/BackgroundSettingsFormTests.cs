using System.Drawing;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;

namespace CodexQuota.Tests.UI;

[Collection("Desktop")]
public sealed class BackgroundSettingsFormTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClearingPreviewOnlyRemovesTheStoredFileOnSaveAndPreservesDarkness(bool save)
    {
        RunInSta(() =>
        {
            var imagePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
            try
            {
                using (var scene = new Bitmap(32, 32))
                {
                    using var g = Graphics.FromImage(scene);
                    g.Clear(Color.Coral);
                    scene.Save(imagePath, System.Drawing.Imaging.ImageFormat.Png);
                }
                var store = new FakeStore { Value = 78, Cover = 45 };
                var service = new BackgroundSettingsService(store, imagePath);
                using var form = new BackgroundSettingsForm(service, ResolvedTheme.Light, dualWindow: true);
                form.Show();
                var slider = form.Controls.OfType<TrackBar>().Single(t => t.AccessibleName == "封面暗度");
                Assert.Equal(45, slider.Value);
                var preview = form.Controls.Cast<Control>().Single(c => c.AccessibleName == "封面预览");
                using var view = new System.Drawing.Bitmap(preview.Width, preview.Height);
                preview.DrawToBitmap(view, preview.ClientRectangle);
                DashboardRenderTests.Save(view, "Cover-settings-dual");
                slider.Value = 20;
                Button Action(string text) => form.Controls.OfType<Button>().Single(b => b.Text == text);
                var panel = Assert.IsType<BackgroundPreviewPanel>(preview);
                Assert.Equal(32, panel.Image!.Width);
                var custom = panel.Image;
                form.ApplyTheme(ResolvedTheme.Dark);
                Assert.Same(custom, panel.Image);
                form.ApplyTheme(ResolvedTheme.Light);
                Action("恢复默认").PerformClick();
                Assert.Contains(form.Controls.OfType<Label>(), l => l.Text == "默认背景：晨光山景");
                Assert.True(((Bitmap)panel.Image!).GetPixel(60, 60).GetBrightness() > .7);
                Assert.True(slider.Enabled);
                Assert.Equal(45, slider.Value);
                var zoom = form.Controls.OfType<TrackBar>().Single(t => t.AccessibleName == "封面缩放");
                Assert.True(zoom.Enabled);
                Assert.False(Action("恢复居中").Enabled);
                Assert.False(Action("恢复默认").Enabled);
                zoom.Value = 180;
                form.ApplyTheme(ResolvedTheme.Dark);
                Assert.Equal(180, zoom.Value);
                Assert.Equal(920, panel.Image!.Width);
                Assert.False(Action("恢复默认").Enabled);
                Assert.True(File.Exists(imagePath));
                Action(save ? "保存" : "取消").PerformClick();
                Assert.Equal(!save, File.Exists(imagePath));
                var reopened = new BackgroundSettingsService(store, imagePath);
                Assert.Equal(save ? 180 : 100, reopened.Placement.Zoom);
                using var saved = reopened.LoadImage();
                if (save) Assert.Null(saved);
                else Assert.Equal(32, saved!.Width);
                Assert.Equal(45, store.Cover);
                Assert.Equal(78, store.Value);
            }
            finally
            {
                if (File.Exists(imagePath)) File.Delete(imagePath);
            }
        });
    }

    [Fact]
    public void FollowingThemeInEditorPreservesUnsavedCropAndDarkness()
    {
        RunInSta(() =>
        {
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
            var preferences = new FakeStore();
            var service = new BackgroundSettingsService(preferences, path);
            using var form = new BackgroundSettingsForm(service, ResolvedTheme.Light);
            var sliders = form.Controls.OfType<TrackBar>().ToDictionary(t => t.AccessibleName!);
            sliders["封面暗度"].Value = 51;
            sliders["封面缩放"].Value = 167;
            var panel = Assert.Single(form.Controls.OfType<BackgroundPreviewPanel>());
            var crop = panel.Placement;
            form.ApplyTheme(ResolvedTheme.Dark);
            Assert.Equal(ResolvedTheme.Dark, panel.Theme);
            Assert.Contains(form.Controls.OfType<Label>(), l => l.Text == "默认背景：落日山景");
            Assert.True(Assert.IsType<Bitmap>(panel.Image).GetPixel(80, 40).GetBrightness() < .6);
            form.ApplyTheme(ResolvedTheme.Light);
            Assert.True(Assert.IsType<Bitmap>(panel.Image).GetPixel(80, 40).GetBrightness() > .7);
            Assert.Equal(crop, panel.Placement);
            Assert.Equal(51, panel.OverlayPercent);
            Assert.False(service.HasImage);
            Assert.Null(preferences.Placement);
            Assert.Null(preferences.Cover);
        });
    }

    [Fact]
    public void DefaultEditsReopenWithoutAFileAndClassicStillHasNoBackground()
    {
        RunInSta(() =>
        {
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
            var preferences = new FakeStore();
            var service = new BackgroundSettingsService(preferences, path);
            using var form = new BackgroundSettingsForm(service);
            form.Show();
            var sliders = form.Controls.OfType<TrackBar>().ToDictionary(t => t.AccessibleName!);
            Assert.Equal(78, sliders["封面暗度"].Value);
            sliders["封面缩放"].Value = 159;
            sliders["封面暗度"].Value = 65;
            form.Controls.OfType<Button>().Single(c => c.Text == "保存").PerformClick();
            var reopened = new BackgroundSettingsService(preferences, path);
            Assert.False(reopened.HasImage);
            Assert.Equal(159, reopened.Placement.Zoom);
            Assert.Equal(65, reopened.CoverDarkness);
            using var classic = new BackgroundSettingsForm(reopened, classicLayout: true);
            Assert.False(Assert.Single(classic.Controls.OfType<TrackBar>()).Enabled);
            Assert.Null(Assert.Single(classic.Controls.OfType<BackgroundPreviewPanel>()).Image);
        });
    }

    [Theory]
    [InlineData(ResolvedTheme.Light, "晨光山景")]
    [InlineData(ResolvedTheme.Dark, "落日山景")]
    public void DashboardWithoutWallpaperUsesTheEditableDefaultWithoutWritingAnImage(ResolvedTheme theme, string name)
    {
        RunInSta(() =>
        {
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
            using var form = new BackgroundSettingsForm(new BackgroundSettingsService(new FakeStore(), path), theme);
            Assert.Equal(2, form.Controls.OfType<TrackBar>().Count());
            Assert.All(form.Controls.OfType<TrackBar>(), t => Assert.True(t.Enabled));
            Assert.Contains(form.Controls.OfType<Label>(), l => l.Text == $"默认背景：{name}");
            Assert.False(form.Controls.OfType<Button>().Single(b => b.Text == "恢复居中").Enabled);
            Assert.False(form.Controls.OfType<Button>().Single(c => c.Text == "恢复默认").Enabled);
            var preview = form.Controls.Cast<Control>().Single(c => c.AccessibleName == "封面预览");
            using var bitmap = new System.Drawing.Bitmap(preview.Width, preview.Height);
            preview.DrawToBitmap(bitmap, preview.ClientRectangle);
            Assert.NotEqual(bitmap.GetPixel(0, 0), bitmap.GetPixel(30, preview.Height / 2));
            form.Show();
            var panel = Assert.IsType<BackgroundPreviewPanel>(preview);
            var skyline = Assert.IsType<Bitmap>(panel.Image);
            Assert.Equal(theme == ResolvedTheme.Light, skyline.GetPixel(70, 50).GetBrightness() > .7);
            var sample = bitmap.GetPixel(30, preview.Height / 2);
            Assert.Equal(theme == ResolvedTheme.Light, sample.GetBrightness() > .65);
            using var frame = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(frame, new Rectangle(Point.Empty, form.Size));
            DashboardRenderTests.Save(frame, $"Default-Settings-{theme}");
            form.Controls.OfType<Button>().Single(c => c.Text == "保存").PerformClick();
            Assert.False(File.Exists(path));
        });
    }

    [Fact]
    public void SeaPreviewKeepsItsArtworkAndCropAcrossThemesWithoutSavingAnImage()
    {
        RunInSta(() =>
        {
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
            var service = new BackgroundSettingsService(new FakeStore(), path);
            using var form = new BackgroundSettingsForm(service, scene: CoverScene.PaperTide);
            var panel = Assert.Single(form.Controls.OfType<BackgroundPreviewPanel>());
            Assert.True(panel.UsingDefault);
            Assert.Equal(CoverScene.PaperTide, panel.Scene);
            var shadow = Assert.Single(form.Controls.OfType<CheckBox>());
            Assert.True(shadow.Enabled);
            Assert.True(shadow.Checked);
            shadow.Checked = false;
            Assert.False(panel.ShowTextShadow);
            Assert.Contains(form.Controls.OfType<Label>(), l => l.Text == "默认背景：鲸与灯塔");
            var initial = Assert.IsType<Bitmap>(panel.Image);
            panel.SetZoom(162);
            form.ApplyTheme(ResolvedTheme.Dark);
            Assert.Same(initial, panel.Image);
            Assert.Equal(162, panel.Placement.Zoom);
            Assert.False(File.Exists(path));
            using var classic = new BackgroundSettingsForm(service, classicLayout: true, scene: CoverScene.PaperTide);
            Assert.Null(Assert.Single(classic.Controls.OfType<BackgroundPreviewPanel>()).Image);
            Assert.Empty(classic.Controls.OfType<RadioButton>());
            Assert.Empty(classic.Controls.OfType<CheckBox>());
        });
    }

    [Theory]
    [InlineData(ResolvedTheme.Dark, true)]
    [InlineData(ResolvedTheme.Light, false)]
    public void SwitchingSourcesRetainsTheDraftAndOnlyRedrawsTheTextWhenSwitchingShadows(ResolvedTheme theme, bool dual)
    {
        RunInSta(() =>
        {
            var store = new FakeStore();
            var service = new BackgroundSettingsService(store, Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png"));
            using var form = new BackgroundSettingsForm(service, theme, dualWindow: dual);
            form.Show();
            var panel = Assert.Single(form.Controls.OfType<BackgroundPreviewPanel>());
            var shadow = Assert.Single(form.Controls.OfType<CheckBox>());
            var sources = form.Controls.OfType<RadioButton>().ToDictionary(b => b.Text);
            sources["动态海景"].PerformClick();
            using var frame = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(frame, new Rectangle(Point.Empty, frame.Size));
            DashboardRenderTests.Save(frame, $"Background-{theme}");
            var sea = panel.Image;
            using var before = new Bitmap(panel.Width, panel.Height);
            panel.DrawToBitmap(before, panel.ClientRectangle);
            shadow.Checked = false;
            Assert.Same(sea, panel.Image);
            using var after = new Bitmap(panel.Width, panel.Height);
            panel.DrawToBitmap(after, panel.ClientRectangle);
            Assert.NotEqual(before.GetPixel(73, 37), after.GetPixel(73, 37));
            var sliders = form.Controls.OfType<TrackBar>().ToDictionary(t => t.AccessibleName!);
            sliders["封面暗度"].Value = 67;
            panel.SetZoom(170);
            var crop = panel.Placement;
            sources["静态山景"].PerformClick();
            Assert.False(shadow.Enabled);
            sources["动态山景"].PerformClick();
            Assert.True(shadow.Enabled);
            Assert.False(shadow.Checked);
            Assert.Equal(crop, panel.Placement);
            Assert.Equal(67, panel.OverlayPercent);
            Assert.Null(store.Placement);
            Assert.Null(store.Cover);
        });
    }

    [Theory]
    [InlineData(ResolvedTheme.Dark, 100)]
    [InlineData(ResolvedTheme.Light, 125)]
    [InlineData(ResolvedTheme.Dark, 150)]
    [InlineData(ResolvedTheme.Light, 200)]
    public void ShadowSwitchRepaintErasesPreviousContentsAtAnyScale(ResolvedTheme theme, int scale)
    {
        RunInSta(() =>
        {
            var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
            using var form = new BackgroundSettingsForm(new BackgroundSettingsService(new FakeStore(), path), theme);
            var shadow = Assert.Single(form.Controls.OfType<CheckBox>());
            shadow.Size = new(176 * scale / 100, (int)Math.Round(30 * scale / 100d));
            var paint = shadow.GetType().GetMethod("OnPaint", BindingFlags.NonPublic | BindingFlags.Instance)!;
            using var frame = new Bitmap(shadow.Width, shadow.Height);
            using var graphics = Graphics.FromImage(frame);
            using var args = new PaintEventArgs(graphics, shadow.ClientRectangle);

            // WinForms can reuse a buffer that still contains a sibling button or the disabled hint.
            int[] Repaint(Color previous)
            {
                graphics.Clear(previous);
                paint.Invoke(shadow, [args]);
                return (from y in Enumerable.Range(0, frame.Height)
                        from x in Enumerable.Range(0, frame.Width)
                        select frame.GetPixel(x, y).ToArgb()).ToArray();
            }

            void CheckFrame()
            {
                var clean = Repaint(form.BackColor);
                Assert.Equal(clean, Repaint(Color.Magenta));
            }

            CheckFrame();
            form.Controls.OfType<RadioButton>().Single(b => b.Text == "动态海景").Checked = true;
            Assert.True(shadow.Enabled);
            CheckFrame();
            shadow.Checked = false;
            CheckFrame();
        });
    }

    [Fact]
    public void SavingTheSeaAfterPickingAPhotoKeepsThePhotoAvailableAndTheChosenCrop()
    {
        RunInSta(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), $"Background-{Guid.NewGuid():N}");
            var source = Path.Combine(folder, "source.png");
            var stored = Path.Combine(folder, "background.png");
            Directory.CreateDirectory(folder);
            try
            {
                using (var image = new Bitmap(120, 80))
                {
                    using var g = Graphics.FromImage(image);
                    g.Clear(Color.Coral);
                    image.Save(source, System.Drawing.Imaging.ImageFormat.Png);
                }
                var store = new FakeStore();
                var settings = new AppSettingsService(store);
                var service = new BackgroundSettingsService(store, stored);
                using (var picker = new BackgroundSettingsForm(service, settings: settings))
                {
                    picker.Show();
                    picker.PreviewFile(source);
                    File.Delete(source);
                    var choices = picker.Controls.OfType<RadioButton>().ToDictionary(b => b.Text);
                    Assert.True(choices["自选图片"].Checked);
                    choices["动态海景"].PerformClick();
                    Assert.Single(picker.Controls.OfType<CheckBox>()).Checked = false;
                    var sliders = picker.Controls.OfType<TrackBar>().ToDictionary(t => t.AccessibleName!);
                    sliders["封面缩放"].Value = 139;
                    sliders["封面暗度"].Value = 60;
                    Assert.False(service.HasImage);
                    Assert.Null(store.Placement);
                    Assert.Null(store.Cover);
                    picker.Controls.OfType<Button>().Single(b => b.Text == "保存").PerformClick();
                }
                var restored = new BackgroundSettingsService(store, stored);
                using var reopened = new BackgroundSettingsForm(restored, settings: new AppSettingsService(store));
                reopened.Show();
                var preview = Assert.Single(reopened.Controls.OfType<BackgroundPreviewPanel>());
                Assert.True(preview.UsingDefault);
                Assert.Equal(CoverScene.PaperTide, preview.Scene);
                Assert.False(preview.ShowTextShadow);
                Assert.Equal(139, preview.Placement.Zoom);
                Assert.Equal(60, preview.OverlayPercent);
                reopened.Controls.OfType<RadioButton>().Single(b => b.Text == "自选图片").PerformClick();
                Assert.False(preview.UsingDefault);
                Assert.Equal(Color.Coral.ToArgb(), Assert.IsType<Bitmap>(preview.Image).GetPixel(5, 5).ToArgb());
                reopened.Controls.OfType<Button>().Single(b => b.Text == "取消").PerformClick();
                Assert.False(new AppSettingsService(store).UseCustomCover);
            }
            finally
            {
                if (File.Exists(source)) File.Delete(source);
                if (File.Exists(stored)) File.Delete(stored);
                Directory.Delete(folder);
            }
        });
    }

    [Fact]
    public void DashboardShowsLiveCoverDarknessWithoutChangingStoredSettings()
    {
        RunInSta(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "CodexQuota.Tests", Guid.NewGuid().ToString("N"));
            var imagePath = Path.Combine(folder, "background.png");
            try
            {
                Directory.CreateDirectory(folder);
                using (var scene = DashboardCoverTests.Landscape())
                    scene.Save(imagePath, System.Drawing.Imaging.ImageFormat.Png);
                var store = new FakeStore { Value = 78 };
                var service = new BackgroundSettingsService(store, imagePath);
                using var form = new BackgroundSettingsForm(service, ResolvedTheme.Dark);
                var slider = form.Controls.OfType<TrackBar>().Single(t => t.AccessibleName == "封面暗度");
                Assert.True(slider.Enabled);
                var preview = form.Controls.Cast<Control>().Single(c => c.AccessibleName == "封面预览");
                using var before = new System.Drawing.Bitmap(preview.Width, preview.Height);
                preview.DrawToBitmap(before, preview.ClientRectangle);
                slider.Value = 12;
                Assert.Contains(form.Controls.OfType<Label>(), l => l.Text == "封面暗度 12%");
                using var after = new System.Drawing.Bitmap(preview.Width, preview.Height);
                preview.DrawToBitmap(after, preview.ClientRectangle);
                Assert.NotEqual(before.GetPixel(18, preview.Height / 2), after.GetPixel(18, preview.Height / 2));
                Assert.Equal(78, store.Value);
                Assert.True(File.Exists(imagePath));
                DashboardRenderTests.Save(after, "Cover-settings");
                Assert.Null(store.Cover);
                form.Show();
                form.Controls.OfType<Button>().Single(c => c.Text == "保存").PerformClick();
                Assert.Equal(12, store.Cover);
                Assert.Equal(78, store.Value);
            }
            finally
            {
                if (File.Exists(imagePath)) File.Delete(imagePath);
                if (Directory.Exists(folder)) Directory.Delete(folder);
            }
        });
    }

    [Fact]
    public void Constructor_ConfiguresFullRangeOverlaySliderFromSavedValue()
    {
        RunInSta(() =>
        {
            var directory = Path.Combine(
                Path.GetTempPath(),
                "CodexQuota.Tests",
                Guid.NewGuid().ToString("N"));
            try
            {
                var service = new BackgroundSettingsService(
                    new FakeStore { Value = 63 },
                    Path.Combine(directory, "background.png"));
                using var form = new BackgroundSettingsForm(service, classicLayout: true);

                var slider = Assert.Single(form.Controls.OfType<TrackBar>());
                Assert.Equal(0, slider.Minimum);
                Assert.Equal(100, slider.Maximum);
                Assert.Equal(63, slider.Value);
                Assert.Contains(
                    form.Controls.OfType<Label>(),
                    label => label.Text == "白色蒙层 63%");
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        });
    }

    private static void RunInSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception caught)
            {
                error = caught;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "STA UI test timed out.");
        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    private sealed class FakeStore : IBackgroundSettingsStore, IAppSettingsStore
    {
        private readonly Dictionary<string, string> _preferences = [];
        public string? Read(string name) => _preferences.GetValueOrDefault(name);
        public void Write(string name, string value) => _preferences[name] = value;

        public int? Value { get; set; }

        public int? Cover { get; set; }
        public string? Placement { get; set; }
        public string? ReadCoverPlacement() => Placement;
        public void WriteCoverPlacement(string value) => Placement = value;

        public int? ReadCoverDarkness() => Cover;
        public void WriteCoverDarkness(int value) => Cover = value;
        public int? ReadOverlayPercent() => Value;

        public void WriteOverlayPercent(int value) => Value = value;
    }
}
