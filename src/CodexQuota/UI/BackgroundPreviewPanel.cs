using CodexQuota.SystemIntegration;
using CodexQuota.UI.Dashboard;

namespace CodexQuota.UI;

internal sealed class BackgroundPreviewPanel : Control
{
    private Point? _lastPoint;
    private int _wheelDelta;
    internal event Action? PlacementChanged;
    internal CoverPlacement Placement { get; private set; } = CoverPlacement.Center;
    internal Image? Image { get; private set; }
    internal int OverlayPercent { get; set; }
    internal ResolvedTheme Theme { get; set; }
    internal bool UsingDefault { get; private set; }
    internal bool Classic { get; init; }
    internal CoverScene Scene { get; set; }
    internal bool Dual { get; init; }
    internal QuotaStyle QuotaStyle { get; init; }
    internal bool ShowTextShadow { get; set; } = true;
    private CoverCrop Frame => CoverCrop.Fit(ClientRectangle, Dual);
    private bool Editable => !Classic && Image != null;

    internal BackgroundPreviewPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        AccessibleRole = AccessibleRole.Graphic;
    }

    internal void SetImage(Image? image, CoverPlacement position, bool usingDefault)
    {
        EndDrag();
        _wheelDelta = 0;
        Image = image;
        UsingDefault = usingDefault;
        TabStop = Editable;
        Placement = image == null || Classic ? CoverPlacement.Center : position;
        Cursor = Editable ? Cursors.SizeAll : Cursors.Default;
        Invalidate();
        PlacementChanged?.Invoke();
    }

    internal void ResetPosition() => SetPlacement(CoverPlacement.Center);

    internal void SetZoom(int percent)
    {
        var r = Frame.Bounds;
        ZoomAt(percent, new(r.Left + r.Width / 2, r.Top + r.Height / 2));
    }

    private void ZoomAt(int percent, PointF anchor)
    {
        if (!Editable) return;
        SetPlacement(Frame.ZoomAt(Image!.Size, Placement, percent, anchor));
    }

    private void SetPlacement(CoverPlacement value)
    {
        if (value == Placement) return;
        Placement = value;
        Invalidate();
        PlacementChanged?.Invoke();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Editable || e.Button != MouseButtons.Left || !Frame.Bounds.Contains(e.Location)) return;
        Focus();
        Capture = true;
        _lastPoint = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Editable) return;
        Cursor = _lastPoint != null || Frame.Bounds.Contains(e.Location) ? Cursors.SizeAll : Cursors.Default;
        if (_lastPoint != null && e.Button.HasFlag(MouseButtons.Left)) MoveImage(e.Location);
    }

    private void MoveImage(Point point)
    {
        if (_lastPoint is not { } previous || Image == null || !Capture) return;
        _lastPoint = point;
        SetPlacement(Frame.Drag(Image.Size, Placement, new(point.X - previous.X, point.Y - previous.Y)));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && _lastPoint.HasValue)
        {
            MoveImage(e.Location);
            EndDrag();
        }
        base.OnMouseUp(e);
    }

    private void EndDrag()
    {
        if (_lastPoint == null) return;
        _lastPoint = null;
        Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture) _lastPoint = null;
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!Editable || !Frame.Bounds.Contains(e.Location)) return;
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        _wheelDelta += e.Delta;
        var steps = Math.DivRem(_wheelDelta, SystemInformation.MouseWheelScrollDelta, out _wheelDelta);
        if (steps != 0) ZoomAt(Placement.Zoom + 10 * steps, e.Location);
        base.OnMouseWheel(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!Editable) return base.ProcessCmdKey(ref msg, keyData);
        var step = keyData.HasFlag(Keys.Shift) ? 10 : 1;
        var movement = (keyData & ~Keys.Shift) switch
        {
            Keys.Left => new SizeF(-step, 0),
            Keys.Right => new SizeF(step, 0),
            Keys.Up => new SizeF(0, -step),
            Keys.Down => new SizeF(0, step),
            _ => SizeF.Empty
        };
        if (movement.IsEmpty) return base.ProcessCmdKey(ref msg, keyData);
        SetPlacement(Frame.Drag(Image!.Size, Placement, movement));
        return true;
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (!Classic)
        {
            e.Graphics.Clear(DashboardColors.For(Theme).Canvas);
            return;
        }
        ThemePalette themePalette = ThemePalette.For(Theme);
        DetailsCardBackground.Draw(e.Graphics, base.ClientRectangle, Image, OverlayPercent, themePalette.Background, themePalette.OverlayColor);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!Classic)
        {
            DashboardRenderer.DrawCoverPreview(e.Graphics, ClientRectangle, Theme, Image, OverlayPercent, Dual,
                Placement, UsingDefault, Scene, QuotaStyle, ShowTextShadow);
            if (Focused && ShowFocusCues && Editable)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -1, -1));
            return;
        }
        ThemePalette themePalette = ThemePalette.For(Theme);
        using Font font = new Font("Segoe UI", 8f);
        using Font font2 = new Font("Segoe UI", 22f, FontStyle.Bold);
        using SolidBrush brush = new SolidBrush(themePalette.MutedText);
        using SolidBrush brush2 = new SolidBrush(Color.FromArgb(22, 163, 74));
        using SolidBrush brush3 = new SolidBrush(themePalette.Track);
        using SolidBrush brush4 = new SolidBrush(Color.FromArgb(22, 163, 74));
        e.Graphics.DrawString("Codex 主额度", font, brush, 16f, 12f);
        e.Graphics.DrawString("80%", font2, brush2, 14f, 32f);
        e.Graphics.FillRectangle(brush3, 16, 82, base.Width - 32, 7);
        e.Graphics.FillRectangle(brush4, 16, 82, (base.Width - 32) * 4 / 5, 7);
        ControlPaint.DrawBorder(e.Graphics, base.ClientRectangle, themePalette.Border, ButtonBorderStyle.Solid);
    }
}
