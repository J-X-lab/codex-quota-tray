namespace CodexQuota.UI;

internal sealed class QuotaWindowSummaryControl : Panel
{
    private readonly Label _nameLabel;
    private readonly Label _remainingLabel;
    private readonly Label _detailsLabel;
    private readonly QuotaProgressBar _progressBar;

    private ThemePalette _palette = ThemePalette.For(ResolvedTheme.Light);

    internal string WindowName { get; private set; } = string.Empty;

    internal string UsedText { get; private set; } = string.Empty;

    internal string RemainingText { get; private set; } = string.Empty;

    internal string ResetValueText { get; private set; } = string.Empty;

    internal int ProgressValue => _progressBar.Value;

    internal QuotaWindowSummaryControl()
    {
        SetStyle(
            ControlStyles.UserPaint
                | ControlStyles.SupportsTransparentBackColor
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer,
            true);
        BackColor = Color.Transparent;
        _nameLabel = CreateLabel(
            new Point(10, 5),
            new Size(96, 20),
            8.5F,
            FontStyle.Regular,
            ContentAlignment.MiddleLeft);
        _remainingLabel = CreateLabel(
            new Point(106, 4),
            new Size(160, 22),
            10.5F,
            FontStyle.Bold,
            ContentAlignment.MiddleRight);
        _progressBar = new QuotaProgressBar
        {
            Location = new Point(10, 31),
            Size = new Size(256, 8)
        };
        _detailsLabel = CreateLabel(
            new Point(10, 45),
            new Size(256, 25),
            8F,
            FontStyle.Regular,
            ContentAlignment.MiddleLeft);
        Controls.AddRange([_nameLabel, _remainingLabel, _progressBar, _detailsLabel]);
    }

    internal void SetData(QuotaWindowViewModel window)
    {
        ArgumentNullException.ThrowIfNull(window);
        WindowName = window.Name;
        UsedText = window.UsedText;
        RemainingText = window.RemainingText;
        ResetValueText = window.ResetText;
        _nameLabel.Text = window.Name;
        _remainingLabel.Text = $"剩余 {window.RemainingText}";
        _detailsLabel.Text = $"已用 {window.UsedText} · 重置 {window.ResetText}";
        _progressBar.Value = window.RemainingPercent;
        _progressBar.AccentColor = GetQuotaColor(window.RemainingPercent);
    }

    internal void ApplyTheme(ResolvedTheme theme)
    {
        _palette = ThemePalette.For(theme);
        _nameLabel.ForeColor = _palette.SecondaryText;
        _remainingLabel.ForeColor = _palette.PrimaryText;
        _detailsLabel.ForeColor = _palette.SecondaryText;
        _progressBar.ApplyTheme(theme);
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        RoundedStatCard.DrawSurface(
            e.Graphics,
            new RectangleF(0.5F, 0.5F, Width - 1F, Height - 1F),
            _palette);
    }

    private static Label CreateLabel(
        Point location,
        Size size,
        float fontSize,
        FontStyle fontStyle,
        ContentAlignment alignment) =>
        new()
        {
            AutoEllipsis = true,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", fontSize, fontStyle, GraphicsUnit.Point),
            Location = location,
            Size = size,
            TextAlign = alignment
        };

    private static Color GetQuotaColor(int remainingPercent) => remainingPercent switch
    {
        <= 5 => Color.FromArgb(220, 38, 38),
        <= 20 => Color.FromArgb(234, 88, 12),
        _ => Color.FromArgb(22, 163, 74)
    };
}
