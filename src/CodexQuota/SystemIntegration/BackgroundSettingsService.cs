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
}

public sealed class RegistryBackgroundSettingsStore : IBackgroundSettingsStore
{
    private const string PreferencesKeyPath = @"Software\CodexQuota";
    private const string OverlayPercentValueName = "BackgroundOverlayPercent";

    public int? ReadOverlayPercent()
    {
        using var key = Registry.CurrentUser.OpenSubKey(
            PreferencesKeyPath,
            writable: false);
        return key?.GetValue(OverlayPercentValueName) switch
        {
            int value => value,
            string text when int.TryParse(text, out var value) => value,
            _ => null
        };
    }

    public void WriteOverlayPercent(int value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(
            PreferencesKeyPath,
            writable: true);
        key.SetValue(OverlayPercentValueName, value, RegistryValueKind.DWord);
    }
}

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
        OverlayPercent = ReadOverlayPercentSafely();
    }

    public int OverlayPercent { get; private set; }

    public bool HasImage => File.Exists(_imagePath);

    public void SetOverlayPercent(int value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 100);
        _store.WriteOverlayPercent(value);
        OverlayPercent = value;
    }

    public void SetImage(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var fullSourcePath = Path.GetFullPath(sourcePath);
        using var source = Image.FromFile(fullSourcePath);
        using var normalized = CreateNormalizedBitmap(source);

        var directory = Path.GetDirectoryName(_imagePath)
            ?? throw new InvalidOperationException("Background image directory is unavailable.");
        Directory.CreateDirectory(directory);
        var temporaryPath = $"{_imagePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            normalized.Save(temporaryPath, ImageFormat.Png);
            File.Move(temporaryPath, _imagePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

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

    public void ClearImage()
    {
        if (File.Exists(_imagePath))
        {
            File.Delete(_imagePath);
        }
    }

    private int ReadOverlayPercentSafely()
    {
        int? value;
        try
        {
            value = _store.ReadOverlayPercent();
        }
        catch (Exception error) when (
            error is IOException or UnauthorizedAccessException or SecurityException)
        {
            return DefaultOverlayPercent;
        }

        return value is >= 0 and <= 100
            ? value.Value
            : DefaultOverlayPercent;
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
