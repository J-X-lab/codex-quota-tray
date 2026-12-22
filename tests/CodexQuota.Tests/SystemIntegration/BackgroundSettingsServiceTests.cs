using System.Drawing;
using System.Drawing.Imaging;
using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class BackgroundSettingsServiceTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0.2;0.7")]
    [InlineData("0.2;0.7;99")]
    [InlineData("NaN;0.7;150")]
    [InlineData("0.8;-4;115")]
    [InlineData("0.9;2;115")]
    [InlineData("0.4;0.1;301")]
    [InlineData("0.4;0.1;150;0")]
    public void InvalidOrLegacyPlacementFallsBackToCenteredWithoutWriting(string? data)
    {
        using var fixture = new Fixture();
        fixture.Store.Placement = data;
        var service = new BackgroundSettingsService(fixture.Store, Path.Combine(fixture.DirectoryPath, "background.png"));
        Assert.Equal(CoverPlacement.Center, service.Placement);
        Assert.Equal(data, fixture.Store.Placement);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedFileReplaceRestoresPositionAndBrightnessInBothLayouts(bool classic)
    {
        using var fixture = new Fixture(64);
        var path = Path.Combine(fixture.DirectoryPath, "background.png");
        using (var old = new Bitmap(70, 42)) old.Save(path, ImageFormat.Png);
        var focus = new CoverPlacement(.4, .28, 157);
        fixture.Service.SetPlacement(focus);
        fixture.Service.SetCoverDarkness(56);
        using var image = new Bitmap(98, 24);
        using (var held = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var failure = Record.Exception(() => fixture.Service.SaveBackground(
                image, BackgroundChange.Replace, classic, 37, new CoverPlacement(.8, .26, 200)));
            Assert.True(failure is IOException or UnauthorizedAccessException, failure?.ToString());
        }
        var restored = new BackgroundSettingsService(fixture.Store, path);
        Assert.Equal(focus, restored.Placement);
        Assert.Equal(64, restored.OverlayPercent);
        Assert.Equal(56, restored.CoverDarkness);
        Assert.Equal(64, fixture.Service.OverlayPercent);
        Assert.Equal(56, fixture.Service.CoverDarkness);
        using var kept = restored.LoadImage();
        Assert.Equal(70, kept!.Width);
        Assert.Empty(Directory.GetFiles(fixture.DirectoryPath, "*.tmp"));
    }

    [Fact]
    public void SavesOnePlacementAndLeavesImageBytesAndBothBrightnessSettingsAlone()
    {
        using var fixture = new Fixture(64);
        var path = Path.Combine(fixture.DirectoryPath, "background.png");
        using (var image = new Bitmap(200, 120)) image.Save(path, ImageFormat.Png);
        var before = File.ReadAllBytes(path);
        var position = new CoverPlacement(.24, .631258, 225);
        fixture.Service.SetPlacement(position);
        var reopened = new BackgroundSettingsService(fixture.Store, path);
        Assert.Equal(position, reopened.Placement);
        Assert.Equal(64, reopened.CoverDarkness);
        Assert.Equal(64, reopened.OverlayPercent);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Throws<ArgumentOutOfRangeException>(() => reopened.SetPlacement(position with { X = double.NaN }));
        fixture.Store.RefusePlacement = true;
        Assert.Throws<UnauthorizedAccessException>(() => reopened.SetPlacement(CoverPlacement.Center));
        Assert.Equal(position, reopened.Placement);
        Assert.Equal(CoverPlacement.Center, new BackgroundSettingsService(fixture.Store, path).Placement);
    }

    [Fact]
    public void SelectingANewImageResetsOldPositionAndFailedSaveProtectsOriginalImage()
    {
        using var fixture = new Fixture();
        var path = Path.Combine(fixture.DirectoryPath, "new.png");
        using (var image = new Bitmap(48, 34)) image.Save(path, ImageFormat.Png);
        fixture.Service.SetImage(path);
        var selected = new CoverPlacement(.21, .73, 180);
        fixture.Service.SetPlacement(selected);
        using (var image = new Bitmap(85, 44)) image.Save(path, ImageFormat.Png);
        fixture.Store.RefusePlacement = true;
        Assert.Throws<UnauthorizedAccessException>(() => fixture.Service.SetImage(path));
        using var oldImage = fixture.Service.LoadImage();
        Assert.Equal(48, oldImage!.Width);
        Assert.Equal(selected, fixture.Service.Placement);
        fixture.Store.RefusePlacement = false;
        fixture.Service.SetImage(path);
        using var replacement = fixture.Service.LoadImage();
        Assert.Equal(85, replacement!.Width);
        Assert.Equal(CoverPlacement.Center, fixture.Service.Placement);
        fixture.Service.SetPlacement(selected);
        fixture.Service.ClearImage();
        Assert.Equal(CoverPlacement.Center, fixture.Service.Placement);
    }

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

    [Theory]
    [InlineData(null, 64)]
    [InlineData(-1, 64)]
    [InlineData(101, 64)]
    [InlineData(0, 0)]
    [InlineData(88, 88)]
    [InlineData(100, 100)]
    public void CoverInheritsExistingPreferenceUntilSavedAndNeverWritesClassic(int? saved, int expected)
    {
        using var fixture = new Fixture(64);
        fixture.Store.Cover = saved;
        var path = Path.Combine(fixture.DirectoryPath, "background.png");
        var service = new BackgroundSettingsService(fixture.Store, path);
        Assert.Equal(expected, service.CoverDarkness);
        service.SetCoverDarkness(25);
        service.SetOverlayPercent(81);
        var restored = new BackgroundSettingsService(fixture.Store, path);
        Assert.Equal(25, restored.CoverDarkness);
        Assert.Equal(81, restored.OverlayPercent);
        Assert.Throws<ArgumentOutOfRangeException>(() => restored.SetCoverDarkness(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => restored.SetCoverDarkness(101));
        Assert.Equal(25, fixture.Store.Cover);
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
    public void NewImageAndCropUseTheSameNormalizedBitmapAsPreviewEvenIfOriginalWasMoved()
    {
        using var fixture = new Fixture(78);
        var path = Path.Combine(fixture.DirectoryPath, "source.png");
        using (var original = new Bitmap(2400, 1200)) original.Save(path, ImageFormat.Png);
        using var prepared = BackgroundSettingsService.PrepareImage(path);
        File.Delete(path);
        var position = new CoverPlacement(.82, .42, 200);
        fixture.Service.SaveBackground(prepared, BackgroundChange.Replace, false, 22, position);
        var restored = new BackgroundSettingsService(fixture.Store, Path.Combine(fixture.DirectoryPath, "background.png"));
        using var opened = restored.LoadImage();
        Assert.Equal(new Size(1600, 800), prepared.Size);
        Assert.Equal(prepared.Size, opened!.Size);
        Assert.Equal(position, restored.Placement);
        Assert.Equal(22, restored.CoverDarkness);
        restored.SaveBackground(opened, BackgroundChange.Keep, true, 85, CoverPlacement.Center);
        Assert.Equal(85, restored.OverlayPercent);
        Assert.Equal(22, restored.CoverDarkness);
        Assert.Equal(position, restored.Placement);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnreadableCustomImageFallsBackWithoutDeletingOrReplacingItsContents(bool daylight)
    {
        using var fixture = new Fixture();
        var path = Path.Combine(fixture.DirectoryPath, "background.png");
        File.WriteAllBytes(path, [0x00, 0x01, 0x03]);
        using var cover = fixture.Service.LoadForLayout(false, daylight, out var isDefault);
        Assert.True(isDefault);
        Assert.Equal(daylight, Assert.IsType<Bitmap>(cover).GetPixel(55, 55).GetBrightness() > .7);
        fixture.Service.SaveBackground(cover, BackgroundChange.Keep, false, 46, CoverPlacement.Center);
        Assert.Equal(new byte[] { 0x00, 0x01, 0x03 }, File.ReadAllBytes(path));
        Assert.Null(fixture.Service.LoadForLayout(true, daylight, out var classicUsesDefault));
        Assert.False(classicUsesDefault);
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

        public int? Cover { get; set; }
        public bool RefusePlacement { get; set; }
        public string? Placement { get; set; }
        public string? ReadCoverPlacement() => RefusePlacement ? throw new UnauthorizedAccessException() : Placement;
        public void WriteCoverPlacement(string value)
        {
            if (RefusePlacement) throw new UnauthorizedAccessException();
            Placement = value;
        }

        public int? ReadCoverDarkness() => Cover;
        public void WriteCoverDarkness(int value) => Cover = value;
        public int? ReadOverlayPercent() => Value;

        public void WriteOverlayPercent(int value) => Value = value;
    }
}
