using System.Drawing.Drawing2D;

namespace CodexQuota.UI;

internal static class RefreshIconRenderer
{
    internal static void Draw(
        Graphics graphics,
        Rectangle bounds,
        Color color,
        float rotationAngle = 0F)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var state = graphics.Save();
        try
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var center = new PointF(
                bounds.Left + bounds.Width / 2F,
                bounds.Top + bounds.Height / 2F);
            graphics.TranslateTransform(center.X, center.Y);
            graphics.RotateTransform(rotationAngle);
            graphics.TranslateTransform(-center.X, -center.Y);

            var size = Math.Min(bounds.Width, bounds.Height) - 4F;
            var circle = new RectangleF(
                center.X - size / 2F,
                center.Y - size / 2F,
                size,
                size);
            using var pen = new Pen(color, 1.2F)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            using var brush = new SolidBrush(color);
            DrawArcWithArrow(graphics, pen, brush, circle, 200F, 130F);
            DrawArcWithArrow(graphics, pen, brush, circle, 20F, 130F);
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    private static void DrawArcWithArrow(
        Graphics graphics,
        Pen pen,
        Brush brush,
        RectangleF circle,
        float startAngle,
        float sweepAngle)
    {
        graphics.DrawArc(pen, circle, startAngle, sweepAngle);

        var endRadians = (startAngle + sweepAngle) * MathF.PI / 180F;
        var radiusX = circle.Width / 2F;
        var radiusY = circle.Height / 2F;
        var tip = new PointF(
            circle.Left + radiusX + radiusX * MathF.Cos(endRadians),
            circle.Top + radiusY + radiusY * MathF.Sin(endRadians));
        var tangent = new PointF(-MathF.Sin(endRadians), MathF.Cos(endRadians));
        var normal = new PointF(-tangent.Y, tangent.X);
        const float arrowLength = 2.6F;
        const float arrowHalfWidth = 1.25F;
        var arrowBase = new PointF(
            tip.X - tangent.X * arrowLength,
            tip.Y - tangent.Y * arrowLength);
        graphics.FillPolygon(
            brush,
            [
                tip,
                new PointF(
                    arrowBase.X + normal.X * arrowHalfWidth,
                    arrowBase.Y + normal.Y * arrowHalfWidth),
                new PointF(
                    arrowBase.X - normal.X * arrowHalfWidth,
                    arrowBase.Y - normal.Y * arrowHalfWidth)
            ]);
    }
}
