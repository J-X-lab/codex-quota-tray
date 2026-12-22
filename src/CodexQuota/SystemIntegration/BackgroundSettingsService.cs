using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace CodexQuota.SystemIntegration;

public interface IBackgroundSettingsStore
{
    int? ReadOverlayPercent();
    void WriteOverlayPercent(int value);
    int? ReadCoverDarkness();
    void WriteCoverDarkness(int value);
    string? ReadCoverPlacement();
    void WriteCoverPlacement(string value);
}

public sealed class RegistryBackgroundSettingsStore : IBackgroundSettingsStore
{
    private const string PreferencesKeyPath = @"Software\CodexQuota";
    private const string OverlayPercentValueName = "BackgroundOverlayPercent";

    private const string CoverDarknessValueName = "DashboardCoverDarkness";
    private const string PlacementValueName = "DashboardCoverPlacement";

    public string? ReadCoverPlacement()
    {
        using var key = Registry.CurrentUser.OpenSubKey(PreferencesKeyPath, writable: false);
        return key?.GetValue(PlacementValueName) as string;
    }

    public void WriteCoverPlacement(string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(PreferencesKeyPath, writable: true);
        key.SetValue(PlacementValueName, value, RegistryValueKind.String);
    }

    public int? ReadOverlayPercent() => Read(OverlayPercentValueName);
    public void WriteOverlayPercent(int value) => Write(OverlayPercentValueName, value);
    public int? ReadCoverDarkness() => Read(CoverDarknessValueName);
    public void WriteCoverDarkness(int value) => Write(CoverDarknessValueName, value);

    private static int? Read(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(
            PreferencesKeyPath,
            writable: false);
        return key?.GetValue(name) switch
        {
            int value => value,
            string text when int.TryParse(text, out var value) => value,
            _ => null
        };
    }

    private static void Write(string name, int value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(
            PreferencesKeyPath,
            writable: true);
        key.SetValue(name, value, RegistryValueKind.DWord);
    }
}

internal enum BackgroundChange { Keep, Replace, RestoreDefault }

public sealed class BackgroundSettingsService
{
    public const int DefaultOverlayPercent = 78;
    private const int MaximumStoredImageDimension = 1600;
    private readonly IBackgroundSettingsStore _store;
    private readonly string _imagePath;

    public BackgroundSettingsService(
        IBackgroundSettingsStore store,
        string imagePath)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        _store = store;
        _imagePath = Path.GetFullPath(imagePath);
        OverlayPercent = ReadPercentSafely(store.ReadOverlayPercent, DefaultOverlayPercent);
        CoverDarkness = ReadPercentSafely(store.ReadCoverDarkness, OverlayPercent);
        try { Placement = CoverPlacement.Parse(store.ReadCoverPlacement()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            Placement = CoverPlacement.Center;
        }
    }

    public int OverlayPercent { get; private set; }

    public int CoverDarkness { get; private set; }
    internal CoverPlacement Placement { get; private set; }

    internal void SetPlacement(CoverPlacement value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!value.IsValid) throw new ArgumentOutOfRangeException(nameof(value));
        if (value == Placement) return;
        _store.WriteCoverPlacement(value.Serialize());
        Placement = value;
    }

    public void SetCoverDarkness(int value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 100);
        _store.WriteCoverDarkness(value);
        CoverDarkness = value;
    }

    public bool HasImage => File.Exists(_imagePath);

    public void SetOverlayPercent(int value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 100);
        _store.WriteOverlayPercent(value);
        OverlayPercent = value;
    }

    // Commit the image last. If replacing it fails, roll back the associated settings.
    internal void SaveBackground(Image? image, BackgroundChange change, bool classic, int darkness, CoverPlacement placement)
    {
        if (image == null)
        {
            if (change == BackgroundChange.RestoreDefault) ClearImage();
            return;
        }

        var previous = classic ? OverlayPercent : CoverDarkness;
        Action<int> setDarkness = classic ? SetOverlayPercent : SetCoverDarkness;
        if (previous != darkness) setDarkness(darkness);
        try
        {
            if (change == BackgroundChange.Replace) SetImage(image, classic ? CoverPlacement.Center : placement);
            else if (change == BackgroundChange.RestoreDefault) RemoveCustomImage(placement);
            else if (!classic) SetPlacement(placement);
        }
        catch
        {
            if (previous != darkness) setDarkness(previous);
            throw;
        }
    }

    public void SetImage(string sourcePath)
    {
        using var normalized = PrepareImage(sourcePath);
        SetImage(normalized, CoverPlacement.Center);
    }

    internal static Bitmap PrepareImage(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        using var source = Image.FromFile(Path.GetFullPath(sourcePath));
        return CreateNormalizedBitmap(source);
    }

    private void SetImage(Image normalized, CoverPlacement placement)
    {
        var directory = Path.GetDirectoryName(_imagePath)
            ?? throw new InvalidOperationException("Background image directory is unavailable.");
        Directory.CreateDirectory(directory);
        var temporaryPath = $"{_imagePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            normalized.Save(temporaryPath, ImageFormat.Png);
            WithPlacement(placement, () => File.Move(temporaryPath, _imagePath, overwrite: true));
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    internal static Bitmap LoadDefaultCover(bool daylight)
    {
        var resource = daylight ? "CodexQuota.Sunrise-Mountains.png" : "CodexQuota.Sunset-Mountains.png";
        using var stream = typeof(BackgroundSettingsService).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("Missing embedded cover.");
        using var source = Image.FromStream(stream);
        return new Bitmap(source);
    }

    internal Image? LoadForLayout(bool classic, bool daylight, out bool usingDefault)
    {
        var image = LoadImage();
        usingDefault = !classic && image == null;
        return usingDefault ? LoadDefaultCover(daylight) : image;
    }

    // Only the original user-selected file is shared with classic mode.
    public Image? LoadImage()
    {
        if (!File.Exists(_imagePath))
        {
            return null;
        }

        try
        {
            using var source = Image.FromFile(_imagePath);
            return new Bitmap(source);
        }
        catch (Exception error) when (
            error is ArgumentException or OutOfMemoryException or IOException
                or UnauthorizedAccessException or ExternalException)
        {
            return null;
        }
    }

    public void ClearImage() => RemoveCustomImage(CoverPlacement.Center);

    private void RemoveCustomImage(CoverPlacement placement) => WithPlacement(placement, () =>
    {
        if (HasImage) File.Delete(_imagePath);
    });

    private void WithPlacement(CoverPlacement next, Action commitFile)
    {
        var previous = Placement;
        SetPlacement(next);
        try { commitFile(); }
        catch
        {
            SetPlacement(previous);
            throw;
        }
    }

    private static int ReadPercentSafely(Func<int?> read, int fallback)
    {
        int? value;
        try
        {
            value = read();
        }
        catch (Exception error) when (
            error is IOException or UnauthorizedAccessException or SecurityException)
        {
            return fallback;
        }

        return value is >= 0 and <= 100
            ? value.Value
            : fallback;
    }

    private static Bitmap CreateNormalizedBitmap(Image source)
    {
        var scale = Math.Min(
            1D,
            MaximumStoredImageDimension / (double)Math.Max(source.Width, source.Height));
        var width = Math.Max(1, (int)Math.Round(source.Width * scale));
        var height = Math.Max(1, (int)Math.Round(source.Height * scale));
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.CompositingQuality = CompositingQuality.HighQuality;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.SmoothingMode = SmoothingMode.HighQuality;
        graphics.DrawImage(source, new Rectangle(0, 0, width, height));
        return bitmap;
    }
}
