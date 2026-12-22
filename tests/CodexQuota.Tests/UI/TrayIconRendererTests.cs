using System.Drawing;
using CodexQuota.Domain;
using CodexQuota.UI;

namespace CodexQuota.Tests.UI;

public sealed class TrayIconRendererTests
{
    [Fact]
    public void Render_DefaultsToSixteenPixelNotificationIcon()
    {
        var state = QuotaVisualState.FromRemaining(87);

        using var icon = TrayIconRenderer.Render(state);

        Assert.NotEqual(IntPtr.Zero, icon.Handle);
        Assert.Equal(16, icon.Width);
        Assert.Equal(16, icon.Height);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void Render_SupportsExplicitPixelSize(int size)
    {
        var state = QuotaVisualState.FromRemaining(87);

        using var icon = TrayIconRenderer.Render(state, size);

        Assert.Equal(size, icon.Width);
        Assert.Equal(size, icon.Height);
    }

    [Theory]
    [InlineData(87)]
    [InlineData(100)]
    [InlineData(null)]
    public void Render_UsesFullCanvasAndReadableLightText(int? remaining)
    {
        var state = QuotaVisualState.FromRemaining(remaining);
        using var icon = TrayIconRenderer.Render(state);
        using var bitmap = icon.ToBitmap();
        var midpoint = bitmap.Width / 2;

        Assert.True(bitmap.GetPixel(midpoint, 0).A > 0);
        Assert.True(bitmap.GetPixel(midpoint, bitmap.Height - 1).A > 0);
        Assert.True(bitmap.GetPixel(0, midpoint).A > 0);
        Assert.True(bitmap.GetPixel(bitmap.Width - 1, midpoint).A > 0);

        var lightPixelCount = 0;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.A > 0 && pixel.R >= 220 && pixel.G >= 220 && pixel.B >= 220)
                {
                    lightPixelCount++;
                }
            }
        }

        Assert.True(lightPixelCount >= 4, $"Expected readable light text, found {lightPixelCount} pixels.");
    }

    [Fact]
    public void Render_OneHundredKeepsAllDigitsOnOneTextLine()
    {
        var state = QuotaVisualState.FromRemaining(100);
        using var icon = TrayIconRenderer.Render(state);
        using var bitmap = icon.ToBitmap();
        var inkRows = Enumerable.Range(0, bitmap.Height)
            .Where(y => Enumerable.Range(0, bitmap.Width).Any(x =>
            {
                var pixel = bitmap.GetPixel(x, y);
                return pixel.A > 0 && pixel.R >= 220 && pixel.G >= 220 && pixel.B >= 220;
            }))
            .ToArray();

        Assert.NotEmpty(inkRows);
        Assert.True(
            inkRows[^1] - inkRows[0] <= 8,
            $"Expected one text line, but light pixels span rows {inkRows[0]}-{inkRows[^1]}.");
    }

    [Fact]
    public void Render_OneHundredKeepsThreeCompleteDigitsInsideCanvas()
    {
        var state = QuotaVisualState.FromRemaining(100);
        using var icon = TrayIconRenderer.Render(state);
        using var bitmap = icon.ToBitmap();
        var inkColumns = Enumerable.Range(0, bitmap.Width)
            .Where(x => Enumerable.Range(0, bitmap.Height).Any(y => IsLightInk(bitmap.GetPixel(x, y))))
            .ToArray();
        var digitRuns = inkColumns
            .Select((column, index) => new { column, index })
            .GroupBy(item => item.column - item.index)
            .Select(group => group.Select(item => item.column).ToArray())
            .ToArray();

        Assert.Equal(3, digitRuns.Length);
        Assert.True(
            inkColumns[0] > 0 && inkColumns[^1] < bitmap.Width - 1,
            $"Expected complete text inside the canvas, but ink spans columns {inkColumns[0]}-{inkColumns[^1]}.");
    }

    private static bool IsLightInk(Color pixel) =>
        pixel.A > 0 && pixel.R >= 220 && pixel.G >= 220 && pixel.B >= 220;
}
