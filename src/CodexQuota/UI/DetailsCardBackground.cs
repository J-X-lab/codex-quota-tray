using System.Drawing.Drawing2D;

namespace CodexQuota.UI;

internal static class DetailsCardBackground
{
    internal static void Draw(
        Graphics graphics,
        Rectangle bounds,
        Image? image,
        int overlayPercent) =>
        Draw(
            graphics,
            bounds,
            image,
            overlayPercent,
            Color.White,
            Color.White);

    internal static void Draw(
        Graphics graphics,
        Rectangle bounds,
        Image? image,
        int overlayPercent,
        Color backgroundColor,
        Color overlayColor)
    {
        graphics.Clear(backgroundColor);
        if (image is null || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var state = graphics.Save();
        try
        {
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var source = CalculateCoverSource(image.Size, bounds.Size);
            graphics.DrawImage(image, bounds, source, GraphicsUnit.Pixel);
            graphics.CompositingQuality = CompositingQuality.AssumeLinear;
            var alpha = (int)Math.Round(Math.Clamp(overlayPercent, 0, 100) * 255D / 100D);
            using var overlay = new SolidBrush(Color.FromArgb(alpha, overlayColor));
            graphics.FillRectangle(overlay, bounds);
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    internal static RectangleF CalculateCoverSource(Size imageSize, Size targetSize)
    {
        var imageRatio = imageSize.Width / (float)imageSize.Height;
        var targetRatio = targetSize.Width / (float)targetSize.Height;
        if (imageRatio > targetRatio)
        {
            var width = imageSize.Height * targetRatio;
            return new RectangleF(
                (imageSize.Width - width) / 2F,
                0,
                width,
                imageSize.Height);
        }

        var height = imageSize.Width / targetRatio;
        return new RectangleF(
            0,
            (imageSize.Height - height) / 2F,
            imageSize.Width,
            height);
    }
}
