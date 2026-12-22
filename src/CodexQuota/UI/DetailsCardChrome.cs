using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CodexQuota.UI;

internal static class DetailsCardChrome
{
    private const int DwmWindowCornerPreference = 33;
    private const int DwmWindowCornerRound = 2;
    private const float LogicalRadius = 16f;
    internal static readonly Color BorderColor = Color.FromArgb(229, 231, 235);

    internal static float GetRadius(int dpi) =>
        LogicalRadius * Math.Max(dpi, 96) / 96f;

    internal static bool TryEnableDwmRoundedCorners(IntPtr handle)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            return false;
        }

        var preference = DwmWindowCornerRound;
        return DwmSetWindowAttribute(
            handle,
            DwmWindowCornerPreference,
            ref preference,
            sizeof(int)) >= 0;
    }

    internal static Region CreateFallbackRegion(Rectangle bounds, int dpi)
    {
        using var path = CreateRoundedPath(bounds, GetRadius(dpi));
        return new Region(path);
    }

    internal static void DrawBorder(Graphics graphics, Size clientSize, int dpi)
    {
        DrawBorder(graphics, clientSize, dpi, BorderColor);
    }

    internal static void DrawBorder(
        Graphics graphics,
        Size clientSize,
        int dpi,
        Color borderColor)
    {
        if (clientSize.Width <= 1 || clientSize.Height <= 1)
        {
            return;
        }

        var state = graphics.Save();
        try
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var bounds = new RectangleF(
                0.5f,
                0.5f,
                clientSize.Width - 1f,
                clientSize.Height - 1f);
            using var path = CreateRoundedPath(bounds, GetRadius(dpi));
            using var pen = new Pen(borderColor, 1f);
            graphics.DrawPath(pen, path);
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    internal static GraphicsPath CreateRoundedPath(RectangleF bounds, float radius)
    {
        var safeRadius = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2f);
        var diameter = safeRadius * 2f;
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(
            bounds.Right - diameter,
            bounds.Bottom - diameter,
            diameter,
            diameter,
            0,
            90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr window,
        int attribute,
        ref int value,
        int valueSize);
}
