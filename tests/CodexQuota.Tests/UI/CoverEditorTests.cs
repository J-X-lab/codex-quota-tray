using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;
using CodexQuota.UI.Dashboard;
using static CodexQuota.Tests.UI.DashboardRenderTests;

namespace CodexQuota.Tests.UI;

[Collection("Desktop")]
public class CoverEditorTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void PointerMovesCoverAndOnlySaveCommitsIt(bool dual, bool save)
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Editor(dual);
            var preview = test.Preview;
            var initial = test.Frame();
            var mid = new Point(preview.Width / 2, preview.Height / 2);
            test.Wheel(mid, 120);
            Assert.Equal(110, test.Zoom.Value);
            test.Zoom.Value = 180;
            var before = test.Frame();
            test.Drag(mid, new(mid.X + 35, mid.Y - 20));
            var moved = test.Frame();
            Assert.NotEqual(initial, before);
            Assert.NotEqual(before, moved);
            Assert.Null(test.Memory.Position);
            test.Export(dual ? "Dual" : "Single");
            test.Click(save ? "保存" : "取消");
            using var reopened = new Editor(dual, test);
            if (save)
            {
                Assert.Equal(180, reopened.Zoom.Value);
                Assert.True(reopened.Service.Placement.X < .5);
                Assert.True(reopened.Service.Placement.Y > .5);
                Assert.Equal(moved, reopened.Frame());
            }
            else
            {
                Assert.Null(test.Memory.Position);
                Assert.Equal(initial, reopened.Frame());
            }
        });
    }

    [Fact]
    public void SavingAnOffsetRefreshesTheVisibleDashboardWithoutRepaintingChartsOnHover()
    {
        DashboardFormTests.Sta(() =>
        {
            using var scene = DashboardCoverTests.Landscape();
            using var popup = new DashboardForm();
            popup.Update(_ => Example(DashPage.Overview, DashboardLayoutTests.Pro));
            popup.ApplyBackground(scene, 48, CoverPlacement.Center);
            popup.Open(new(0, 0, 1200, 960), false);
            using var before = new Bitmap(popup.Width, popup.Height);
            popup.DrawToBitmap(before, popup.ClientRectangle);
            var rendered = popup.RasterCount;
            popup.ApplyBackground(scene, 48, new(.39, .28, 185));
            using var after = new Bitmap(popup.Width, popup.Height);
            popup.DrawToBitmap(after, popup.ClientRectangle);
            var scale = popup.Width / (float)DashboardLayout.Width;
            var x = (int)(28 * scale);
            var y = (int)(162 * scale);
            Assert.NotEqual(before.GetPixel(x, y), after.GetPixel(x, y));
            Assert.Equal(before.GetPixel(x, 35), after.GetPixel(x, 35));
            popup.Inspect(popup.LayoutMap.Plots.First().Bounds.Location, false);
            popup.DrawToBitmap(after, popup.ClientRectangle);
            Assert.Equal(rendered + 1, popup.RasterCount);
        });
    }

    [Fact]
    public void SmallWheelDeltasKeyboardAndClampedZoomWorkInTheEditor()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Editor(false);
            var mid = new Point(test.Preview.Width / 2, test.Preview.Height / 2);
            test.Wheel(mid, 60);
            Assert.Equal(100, test.Zoom.Value);
            test.Wheel(mid, 60);
            Assert.Equal(110, test.Zoom.Value);
            test.Wheel(mid, 2400);
            Assert.Equal(300, test.Zoom.Value);
            var press = test.Preview.GetType().GetMethod("ProcessCmdKey",
                BindingFlags.NonPublic | BindingFlags.Instance)!;
            bool Key(Keys key) => (bool)press.Invoke(test.Preview, [new Message(), key])!;
            var preview = Assert.IsType<BackgroundPreviewPanel>(test.Preview);
            var start = preview.Placement;
            Assert.True(Key(Keys.Left));
            var unit = preview.Placement.X - start.X;
            Assert.True(unit > 0);
            Assert.True(Key(Keys.Right | Keys.Shift));
            Assert.Equal(start.X - 9 * unit, preview.Placement.X, 5);
            Assert.True(Key(Keys.Up));
            Assert.True(preview.Placement.Y > start.Y);
            Assert.True(Key(Keys.Down));
            Assert.Equal(start.Y, preview.Placement.Y, 5);
            test.Wheel(mid, -3600);
            Assert.Equal(100, test.Zoom.Value);
        });
    }

    [Fact]
    public void EditorIgnoresGuttersAndLostCaptureAndCanResetToInitialCrop()
    {
        DashboardFormTests.Sta(() =>
        {
            using var test = new Editor(false);
            var mid = new Point(test.Preview.Width / 2, test.Preview.Height / 2);
            var initial = test.Frame();
            var margin = new Point(mid.X, 1);
            test.Wheel(margin, 120);
            test.Drag(margin, mid);
            test.Drag(mid, margin, MouseButtons.Right);
            Assert.Equal(initial, test.Frame());
            test.Mouse("Down", mid, MouseButtons.Left);
            Assert.True(test.Preview.Capture);
            test.Preview.Capture = false;
            test.Mouse("Move", margin, MouseButtons.Left);
            Assert.Equal(initial, test.Frame());
            test.Zoom.Value = 200;
            test.Drag(mid, new(-1000, 2000));
            Assert.False(test.Preview.Capture);
            Assert.NotEqual(initial, test.Frame());
            test.Click("恢复居中");
            Assert.Equal(100, test.Zoom.Value);
            Assert.Equal(initial, test.Frame());
        });
    }

    private sealed class Editor : IDisposable
    {
        private readonly string _path;
        private readonly bool _ownsFile;
        private readonly BackgroundSettingsForm _form;
        internal Control Preview { get; }
        internal TrackBar Zoom { get; }
        internal Store Memory { get; }
        internal BackgroundSettingsService Service { get; }

        internal Editor(bool dual, Editor? previous = null)
        {
            _ownsFile = previous == null;
            _path = previous?._path ?? Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
            Memory = previous?.Memory ?? new Store();
            if (_ownsFile)
            {
                using var scene = DashboardCoverTests.Landscape();
                scene.Save(_path, ImageFormat.Png);
            }
            Service = new BackgroundSettingsService(Memory, _path);
            _form = new BackgroundSettingsForm(Service, dual ? ResolvedTheme.Dark : ResolvedTheme.Light, dualWindow: dual);
            Preview = _form.Controls.Cast<Control>().Single(c => c.AccessibleName == "封面预览");
            Zoom = _form.Controls.OfType<TrackBar>().Single(t => t.AccessibleName == "封面缩放");
            _form.Show();
        }

        internal void Mouse(string action, Point p, MouseButtons button, int delta = 0)
        {
            Preview.GetType().GetMethod("OnMouse" + action, BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(Preview, [new MouseEventArgs(button, 1, p.X, p.Y, delta)]);
        }

        internal void Drag(Point start, Point end, MouseButtons button = MouseButtons.Left)
        {
            Mouse("Down", start, button);
            Mouse("Move", end, button);
            Mouse("Up", end, button);
        }

        internal void Wheel(Point p, int delta) => Mouse("Wheel", p, MouseButtons.None, delta);
        internal void Click(string title) => _form.Controls.OfType<Button>().Single(b => b.Text == title).PerformClick();

        internal int[] Frame()
        {
            using var bitmap = new Bitmap(Preview.Width, Preview.Height);
            Preview.DrawToBitmap(bitmap, Preview.ClientRectangle);
            // Inspect the wallpaper strip to the left of the quota ring, not time-dependent text.
            return Enumerable.Range(0, 31)
                .Select(i => bitmap.GetPixel(Preview.Width / 8, Preview.Height / 4 + i * Preview.Height / 64).ToArgb())
                .ToArray();
        }

        internal void Export(string name)
        {
            using var bitmap = new Bitmap(_form.Width, _form.Height);
            _form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, _form.Size));
            Save(bitmap, "Editor-" + name);
        }

        public void Dispose()
        {
            _form.Dispose();
            if (_ownsFile) File.Delete(_path);
        }
    }

    private sealed class Store : IBackgroundSettingsStore
    {
        internal string? Position { get; private set; }
        public string? ReadCoverPlacement() => Position;
        public void WriteCoverPlacement(string value) => Position = value;
        public int? ReadCoverDarkness() => 45;
        public void WriteCoverDarkness(int value) => throw new InvalidOperationException();
        public int? ReadOverlayPercent() => 78;
        public void WriteOverlayPercent(int value) => throw new InvalidOperationException();
    }
}
