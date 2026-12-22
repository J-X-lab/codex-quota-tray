using System.Drawing;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;
using CodexQuota.UI.Dashboard;
using static CodexQuota.Tests.UI.DashboardLayoutTests;

namespace CodexQuota.Tests.UI;

public sealed class CoverPlacementTests
{
    [Theory]
    [InlineData(1920, 1080, 130)]
    [InlineData(400, 1600, 186)]
    [InlineData(1400, 100, 108)]
    [InlineData(368, 130, 130)]
    public void DefaultIsIdenticalToExistingCenteredCover(int width, int height, int cardHeight)
    {
        var image = new Size(width, height);
        var card = new Size(368, cardHeight);
        var center = DetailsCardBackground.CalculateCoverSource(image, card);
        Assert.Equal(center, CoverCrop.Source(image, card, CoverPlacement.Center));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(.23, .81)]
    [InlineData(1, 1)]
    public void NoZoomOrDragCanRevealOutsideTheSource(double x, double y)
    {
        foreach (var image in new[] { new Size(1, 1600), new(1600, 1), new(1000, 700), new(80, 80) })
            foreach (var card in new[] { new Size(368, 130), new(368, 186), new(368, 108) })
                foreach (var zoom in new[] { 100, 133, 300 })
                {
                    var rect = CoverCrop.Source(image, card, new(x, y, zoom));
                    Assert.True(rect.X >= 0 && rect.Y >= 0);
                    Assert.True(rect.Right <= image.Width + .001 && rect.Bottom <= image.Height + .001);
                    Assert.Equal(card.Width / (double)card.Height, (double)rect.Width / rect.Height, 4);
                }
    }

    [Theory]
    [InlineData(false, 1f)]
    [InlineData(true, 1.5f)]
    [InlineData(true, 2f)]
    public void DragUsesTheActualPreviewWithoutCountingItsMargins(bool dual, float dpi)
    {
        var state = State(dual ? Plus : Pro);
        var preview = CoverCrop.Fit(new(0, 0, (int)(352 * dpi), (int)(150 * dpi)), dual);
        Assert.Equal(DashboardLayout.Build(state).Hero.Size, preview.Target);
        Assert.True(dual ? preview.Bounds.Left > 0 : preview.Bounds.Top > 0);
        var size = new Size(1000, 800);
        var placement = new CoverPlacement(.5, .5, 200);
        var source = CoverCrop.Source(size, preview.Target, placement);
        var moved = preview.Drag(size, placement, new(preview.Bounds.Width / 4, -preview.Bounds.Height / 4));
        var actual = CoverCrop.Source(size, preview.Target, moved);
        Assert.Equal(source.Left - source.Width / 4, actual.Left, 2);
        Assert.Equal(source.Top + source.Height / 4, actual.Top, 2);
    }

    [Fact]
    public void AnAxisThatAlreadyFitsRetainsItsFocusForTallerCards()
    {
        var scene = new Size(1000, 400);
        var tall = CoverCrop.Fit(new(0, 0, 368, 186), true);
        var shortCard = CoverCrop.Fit(new(0, 0, 368, 130), false);
        var p = tall.Drag(scene, CoverPlacement.Center, new(28, 0));
        Assert.True(p.X < .5);
        var dragged = shortCard.Drag(scene, p, new(90, -8));
        Assert.Equal(p.X, dragged.X);
        Assert.True(dragged.Y > p.Y);
        Assert.Equal(p, shortCard.Drag(scene, p, SizeF.Empty));
        Assert.Equal(p, CoverCrop.Fit(Rectangle.Empty, true).ZoomAt(scene, p, 225, PointF.Empty));
    }

    [Fact]
    public void DragClampsAtEdgesAndWheelZoomKeepsThePointUnderCursor()
    {
        var preview = CoverCrop.Fit(new(0, 0, 368, 130), false);
        var image = new Size(736, 520);
        var center = CoverPlacement.Center;
        var pinned = preview.Drag(image, center, new(600, 600));
        Assert.Equal(.5, pinned.X);
        Assert.Equal(.25, pinned.Y, 5);
        var zoom = preview.ZoomAt(image, center, 200, new(92, 65));
        Assert.Equal(.375, zoom.X, 5);
        Assert.Equal(.5, zoom.Y, 5);
        Assert.Equal(200, zoom.Zoom);
    }
}
