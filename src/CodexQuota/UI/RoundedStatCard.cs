using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CodexQuota.UI;

internal sealed class RoundedStatCard : Panel
{
    private const float CornerRadius = 8f;

    private const int BackgroundAlpha = 118;

    private ThemePalette _palette = ThemePalette.For(ResolvedTheme.Light);

    internal Label CaptionLabel { get; }

    internal Label ValueLabel { get; }

    internal RoundedStatCard(string caption)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = Color.Transparent;
        Label label = new Label
        {
            AutoEllipsis = true,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 8.25f, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = Color.FromArgb(75, 85, 99),
            Location = new Point(10, 5),
            Size = new Size(113, 17),
            Text = caption,
            TextAlign = ContentAlignment.MiddleLeft
        };
        ValueLabel = new Label
        {
            AutoEllipsis = true,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold, GraphicsUnit.Point),
            ForeColor = Color.FromArgb(23, 32, 51),
            Location = new Point(10, 21),
            Size = new Size(113, 24),
            Text = "--",
            TextAlign = ContentAlignment.MiddleLeft
        };
        base.Controls.AddRange(new Control[2] { label, ValueLabel });
        CaptionLabel = label;
    }

    internal void ApplyTheme(ResolvedTheme theme)
    {
        _palette = ThemePalette.For(theme);
        CaptionLabel.ForeColor = _palette.SecondaryText;
        ValueLabel.ForeColor = _palette.PrimaryText;
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        DrawSurface(e.Graphics, new RectangleF(0.5f, 0.5f, (float)base.Width - 1f, (float)base.Height - 1f), _palette);
    }

    internal static void DrawSurface(Graphics graphics, RectangleF bounds)
    {
        DrawSurface(graphics, bounds, ThemePalette.For(ResolvedTheme.Light));
    }

    internal static void DrawSurface(Graphics graphics, RectangleF bounds, ThemePalette palette)
    {
        GraphicsState gstate = graphics.Save();
        try
        {
            graphics.CompositingQuality = CompositingQuality.AssumeLinear;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using GraphicsPath path = CreateRoundedPath(bounds, 8f);
            using SolidBrush brush = new SolidBrush((palette.OverlayColor == Color.Black) ? Color.FromArgb(105, Color.Black) : Color.FromArgb(118, Color.White));
            using Pen pen = new Pen(palette.Border, 1f);
            graphics.FillPath(brush, path);
            graphics.DrawPath(pen, path);
        }
        finally
        {
            graphics.Restore(gstate);
        }
    }

    private static GraphicsPath CreateRoundedPath(RectangleF bounds, float radius)
    {
        float num = radius * 2f;
        GraphicsPath graphicsPath = new GraphicsPath();
        graphicsPath.AddArc(bounds.Left, bounds.Top, num, num, 180f, 90f);
        graphicsPath.AddArc(bounds.Right - num, bounds.Top, num, num, 270f, 90f);
        graphicsPath.AddArc(bounds.Right - num, bounds.Bottom - num, num, num, 0f, 90f);
        graphicsPath.AddArc(bounds.Left, bounds.Bottom - num, num, num, 90f, 90f);
        graphicsPath.CloseFigure();
        return graphicsPath;
    }
}
