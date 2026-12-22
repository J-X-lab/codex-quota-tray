using System.Drawing.Drawing2D;

namespace CodexQuota.UI;

internal sealed class QuotaProgressBar : Control
{
    private Color _accentColor = Color.FromArgb(107, 114, 128);
    private Color _trackColor = Color.FromArgb(226, 232, 240);
    private int _value;

    internal QuotaProgressBar()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw
                | ControlStyles.SupportsTransparentBackColor
                | ControlStyles.UserPaint,
            true);
        BackColor = Color.Transparent;
        TabStop = false;
    }

    internal Color AccentColor
    {
        get => _accentColor;
        set
        {
            if (_accentColor == value)
            {
                return;
            }

            _accentColor = value;
            Invalidate();
        }
    }

    internal int Value
    {
        get => _value;
        set
        {
            var next = Math.Clamp(value, 0, 100);
            if (_value == next)
            {
                return;
            }

            _value = next;
            Invalidate();
        }
    }

    internal void ApplyTheme(ResolvedTheme theme)
    {
        _trackColor = ThemePalette.For(theme).Track;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width <= 1 || Height <= 1)
        {
            return;
        }

        var state = e.Graphics.Save();
        try
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var trackBounds = new RectangleF(0.5F, 0.5F, Width - 1F, Height - 1F);
            using var trackPath = CreateCapsule(trackBounds);
            using var trackBrush = new SolidBrush(_trackColor);
            e.Graphics.FillPath(trackBrush, trackPath);

            if (_value > 0)
            {
                var proportionalWidth = trackBounds.Width * _value / 100F;
                var fillWidth = Math.Min(
                    trackBounds.Width,
                    Math.Max(trackBounds.Height, proportionalWidth));
                var fillBounds = new RectangleF(
                    trackBounds.Left,
                    trackBounds.Top,
                    fillWidth,
                    trackBounds.Height);
                using var fillPath = CreateCapsule(fillBounds);
                using var fillBrush = new LinearGradientBrush(
                    fillBounds,
                    ControlPaint.Light(_accentColor, 0.12F),
                    _accentColor,
                    LinearGradientMode.Horizontal);
                e.Graphics.FillPath(fillBrush, fillPath);
            }

            using var border = new Pen(_accentColor, 1F);
            e.Graphics.DrawPath(border, trackPath);
        }
        finally
        {
            e.Graphics.Restore(state);
        }
    }

    private static GraphicsPath CreateCapsule(RectangleF bounds)
    {
        var diameter = Math.Min(bounds.Height, bounds.Width);
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 90, 180);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 180);
        path.CloseFigure();
        return path;
    }
}
