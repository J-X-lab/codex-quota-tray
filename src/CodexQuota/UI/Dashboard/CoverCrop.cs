using CodexQuota.SystemIntegration;

namespace CodexQuota.UI.Dashboard;

// Bounds are physical pixels inside the preview, Target is the logical dashboard card.
internal readonly record struct CoverCrop(Size Target, RectangleF Bounds)
{
    internal static CoverCrop Fit(Rectangle area, bool dual)
    {
        var target = DashboardLayout.OverviewSize(dual);
        var scale = Math.Min(area.Width / (float)target.Width, area.Height / (float)target.Height);
        var w = target.Width * scale;
        var h = target.Height * scale;
        return new(target, new(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
    }

    internal static RectangleF Source(Size image, Size target, CoverPlacement placement)
    {
        var centered = DetailsCardBackground.CalculateCoverSource(image, target);
        if (placement == CoverPlacement.Center) return centered;
        var width = Math.Min(image.Width, centered.Width * (100f / placement.Zoom));
        var height = Math.Min(image.Height, centered.Height * (100f / placement.Zoom));
        var left = Math.Clamp((float)(placement.X * image.Width - width / 2), 0, image.Width - width);
        var top = Math.Clamp((float)(placement.Y * image.Height - height / 2), 0, image.Height - height);
        return new(left, top, width, height);
    }

    internal CoverPlacement Drag(Size image, CoverPlacement current, SizeF delta)
    {
        if (Bounds.IsEmpty || delta.IsEmpty) return current;
        var source = Source(image, Target, current);
        var x = source.Left - delta.Width * source.Width / Bounds.Width;
        var y = source.Top - delta.Height * source.Height / Bounds.Height;
        return new(
            delta.Width == 0 || source.Width >= image.Width ? current.X : Focus(x, source.Width, image.Width),
            delta.Height == 0 || source.Height >= image.Height ? current.Y : Focus(y, source.Height, image.Height),
            current.Zoom);
    }

    internal CoverPlacement ZoomAt(Size image, CoverPlacement current, int percent, PointF pointer)
    {
        percent = Math.Clamp(percent, CoverPlacement.MinZoom, CoverPlacement.MaxZoom);
        if (percent == current.Zoom || Bounds.IsEmpty) return current;
        var before = Source(image, Target, current);
        var after = Source(image, Target, current with { Zoom = percent });
        var u = Math.Clamp((pointer.X - Bounds.X) / Bounds.Width, 0f, 1f);
        var v = Math.Clamp((pointer.Y - Bounds.Y) / Bounds.Height, 0f, 1f);
        return new(
            Focus(before.Left + (before.Width - after.Width) * u, after.Width, image.Width),
            Focus(before.Top + (before.Height - after.Height) * v, after.Height, image.Height),
            percent);
    }

    private static double Focus(float origin, float window, int length) =>
        (Math.Clamp(origin, 0, length - window) + window / 2d) / length;
}
