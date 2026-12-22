using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using CodexQuota.Domain;

namespace CodexQuota.UI;

public static class TrayIconRenderer
{
    public const int DefaultSize = 16;

    private static readonly Color Green = Color.FromArgb(22, 163, 74);
    private static readonly Color Orange = Color.FromArgb(234, 88, 12);
    private static readonly Color Red = Color.FromArgb(220, 38, 38);
    private static readonly Color Gray = Color.FromArgb(107, 114, 128);

    public static Icon Render(QuotaVisualState state, int size = DefaultSize)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 16);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(size, 256);

        using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.CompositingQuality = CompositingQuality.HighQuality;
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        graphics.Clear(Color.Transparent);

        using var background = new SolidBrush(GetColor(state.ColorKind));
        using var path = CreateRoundedRectangle(
            new RectangleF(0, 0, size, size),
            radius: Math.Max(2f, size * 0.18f));
        graphics.FillPath(background, path);

        var fontSize = CalculateFittedFontSize(graphics, state.Text, size);
        using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var foreground = new SolidBrush(Color.White);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoClip | StringFormatFlags.NoWrap
        };
        graphics.DrawString(
            state.Text,
            font,
            foreground,
            new RectangleF(0, 0, size, size),
            format);

        var nativeHandle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(nativeHandle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            DestroyIcon(nativeHandle);
        }
    }

    private static float CalculateFittedFontSize(Graphics graphics, string text, int canvasSize)
    {
        var preferredSize = canvasSize * 0.625f;
        using var preferredFont = new Font(
            "Segoe UI",
            preferredSize,
            FontStyle.Bold,
            GraphicsUnit.Pixel);
        using var measurementFormat = new StringFormat(StringFormat.GenericTypographic)
        {
            FormatFlags = StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap
        };
        var measured = graphics.MeasureString(
            text,
            preferredFont,
            PointF.Empty,
            measurementFormat);
        var maximumTextWidth = canvasSize - Math.Max(3f, canvasSize * 0.16f);
        var widthScale = measured.Width > 0 ? maximumTextWidth / measured.Width : 1f;

        return preferredSize * Math.Min(1f, widthScale);
    }

    private static Color GetColor(QuotaColorKind colorKind) => colorKind switch
    {
        QuotaColorKind.Green => Green,
        QuotaColorKind.Orange => Orange,
        QuotaColorKind.Red => Red,
        _ => Gray
    };

    private static GraphicsPath CreateRoundedRectangle(RectangleF rectangle, float radius)
    {
        var diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(rectangle.Left, rectangle.Top, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Top, diameter, diameter, 270, 90);
        path.AddArc(
            rectangle.Right - diameter,
            rectangle.Bottom - diameter,
            diameter,
            diameter,
            0,
            90);
        path.AddArc(rectangle.Left, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);
}
