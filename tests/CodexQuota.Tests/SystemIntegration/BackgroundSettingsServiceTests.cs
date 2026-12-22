using System.Drawing;
using System.Drawing.Imaging;
using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class BackgroundSettingsServiceTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    [InlineData(101)]
    public void Constructor_UsesDefaultForMissingOrInvalidOverlay(int? storedValue)
    {
        using var fixture = new Fixture(storedValue);

        Assert.Equal(
            BackgroundSettingsService.DefaultOverlayPercent,
            fixture.Service.OverlayPercent);
    }

    [Fact]
    public void SetOverlayPercent_PersistsBeforeUpdatingState()
    {
        using var fixture = new Fixture();

        fixture.Service.SetOverlayPercent(42);

        Assert.Equal(42, fixture.Store.Value);
        Assert.Equal(42, fixture.Service.OverlayPercent);
    }

    [Fact]
    public void SetImage_CopiesImageAndDoesNotDependOnOriginalFile()
    {
        using var fixture = new Fixture();
        var sourcePath = Path.Combine(fixture.DirectoryPath, "source.png");
        using (var source = new Bitmap(8, 4))
        {
            using var graphics = Graphics.FromImage(source);
            graphics.Clear(Color.Purple);
            source.Save(sourcePath, ImageFormat.Png);
        }

        fixture.Service.SetImage(sourcePath);
        File.Delete(sourcePath);
        using var loaded = fixture.Service.LoadImage();

        Assert.True(fixture.Service.HasImage);
        Assert.NotNull(loaded);
        Assert.Equal(new Size(8, 4), loaded.Size);
        Assert.Equal(Color.Purple.ToArgb(), ((Bitmap)loaded).GetPixel(4, 2).ToArgb());
    }

    [Fact]
    public void ClearImage_RemovesPersistedImage()
    {
        using var fixture = new Fixture();
        var sourcePath = Path.Combine(fixture.DirectoryPath, "source.png");
        using (var source = new Bitmap(2, 2))
        {
            source.Save(sourcePath, ImageFormat.Png);
        }

        fixture.Service.SetImage(sourcePath);
        fixture.Service.ClearImage();

        Assert.False(fixture.Service.HasImage);
        Assert.Null(fixture.Service.LoadImage());
    }

    private sealed class Fixture : IDisposable
    {
        public Fixture(int? storedValue = null)
        {
            DirectoryPath = Path.Combine(
                Path.GetTempPath(),
                "CodexQuota.Tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(DirectoryPath);
            Store = new FakeBackgroundSettingsStore { Value = storedValue };
            Service = new BackgroundSettingsService(
                Store,
                Path.Combine(DirectoryPath, "background.png"));
        }

        public string DirectoryPath { get; }

        public FakeBackgroundSettingsStore Store { get; }

        public BackgroundSettingsService Service { get; }

        public void Dispose()
        {
            if (Directory.Exists(DirectoryPath))
            {
                Directory.Delete(DirectoryPath, recursive: true);
            }
        }
    }

    private sealed class FakeBackgroundSettingsStore : IBackgroundSettingsStore
    {
        public int? Value { get; set; }

        public int? ReadOverlayPercent() => Value;

        public void WriteOverlayPercent(int value) => Value = value;
    }
}
