using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;

namespace CodexQuota.UI;

public sealed class DetailsForm : Form
{
    internal sealed class RefreshButton : Control
    {
        private readonly System.Windows.Forms.Timer _rotationTimer;

        private float _rotationAngle;

        internal bool IsRefreshing { get; private set; }

        internal float RotationAngle => _rotationAngle;

        internal RefreshButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, value: true);
            _rotationTimer = new System.Windows.Forms.Timer
            {
                Interval = 75
            };
            _rotationTimer.Tick += delegate
            {
                _rotationAngle = (_rotationAngle + 18f) % 360f;
                Invalidate();
            };
        }

        internal void PerformClick()
        {
            if (base.Enabled)
            {
                OnClick(EventArgs.Empty);
            }
        }

        internal void SetRefreshing(bool isRefreshing)
        {
            if (IsRefreshing != isRefreshing)
            {
                IsRefreshing = isRefreshing;
                base.Enabled = !isRefreshing;
                if (isRefreshing)
                {
                    _rotationTimer.Start();
                }
                else
                {
                    _rotationTimer.Stop();
                    _rotationAngle = 0f;
                }
                Invalidate();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _rotationTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            RefreshIconRenderer.Draw(e.Graphics, base.ClientRectangle, ForeColor, _rotationAngle);
        }
    }

    private const int DropShadowClassStyle = 131072;

    private const int CompactHeight = 242;

    private const int ChartHeight = 80;

    private const int ChartSlotHeight = 88;

    private static readonly Color FooterColor = Color.FromArgb(100, 116, 139);

    private readonly Label _remainingLabel;

    private readonly Label _titleLabel;

    private readonly Label _usedValueLabel;

    private readonly Label _windowValueLabel;

    private readonly Label _resetValueLabel;

    private readonly QuotaWindowSummaryControl _secondaryWindowSummary;

    private readonly RoundedStatCard _usedPanel;

    private readonly RoundedStatCard _windowPanel;

    private readonly Panel _resetSeparator;

    private readonly Label _resetCaptionLabel;

    private readonly Label _footerLabel;

    private readonly RefreshButton _refreshButton;

    private readonly QuotaProgressBar _progressBar;

    private readonly HistoryChartControl _usageChart;

    private readonly HistoryChartControl _quotaChart;

    private readonly Func<nint, bool> _tryEnableDwmRoundedCorners;

    private readonly System.Windows.Forms.Timer _showAnimationTimer;

    private readonly Stopwatch _showAnimationClock = new();

    private Image? _backgroundImage;

    private int _backgroundOverlayPercent;

    private bool _usesDwmRoundedCorners;

    private bool _showsUsageChart;

    private bool _showsQuotaChart;

    private bool _showsSecondaryWindow;

    private FooterTone _footerTone;

    private ResolvedTheme _theme;

    private ThemePalette _palette = ThemePalette.For(ResolvedTheme.Light);

    private Point _showAnimationTargetLocation;

    private int _showAnimationOffsetY;

    private bool _hasShowAnimationTarget;

    internal bool IsShowAnimationRunning { get; private set; }

    internal bool IsShowAnimationTimerEnabled => _showAnimationTimer.Enabled;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams createParams = base.CreateParams;
            createParams.ClassStyle |= 131072;
            return createParams;
        }
    }

    public event EventHandler? RefreshRequested;

    public DetailsForm()
        : this(DetailsCardChrome.TryEnableDwmRoundedCorners)
    {
    }

    internal DetailsForm(Func<nint, bool> tryEnableDwmRoundedCorners)
    {
        ArgumentNullException.ThrowIfNull(tryEnableDwmRoundedCorners);
        _tryEnableDwmRoundedCorners = tryEnableDwmRoundedCorners;
        _showAnimationTimer = new System.Windows.Forms.Timer
        {
            Interval = 15
        };
        _showAnimationTimer.Tick += delegate
        {
            AdvanceShowAnimation(_showAnimationClock.Elapsed);
        };
        base.AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.White;
        base.ClientSize = new Size(312, 242);
        DoubleBuffered = true;
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        base.FormBorderStyle = FormBorderStyle.None;
        base.MaximizeBox = false;
        base.MinimizeBox = false;
        base.ShowInTaskbar = false;
        base.StartPosition = FormStartPosition.Manual;
        base.TopMost = true;
        _titleLabel = CreateLabel("Codex 主额度", new Point(18, 16), new Size(276, 18), 9f, Color.FromArgb(75, 85, 99));
        _remainingLabel = CreateLabel("--", new Point(16, 38), new Size(278, 43), 27f, Color.FromArgb(107, 114, 128), FontStyle.Bold);
        _progressBar = new QuotaProgressBar
        {
            Location = new Point(18, 87),
            Size = new Size(138, 10)
        };
        _usedPanel = CreateStatPanel("已使用", new Point(18, 110), out _usedValueLabel);
        _windowPanel = CreateStatPanel("额度窗口", new Point(161, 110), out _windowValueLabel);
        _resetSeparator = new Panel
        {
            BackColor = Color.FromArgb(209, 217, 228),
            Location = new Point(18, 172),
            Size = new Size(276, 1)
        };
        _resetCaptionLabel = CreateLabel("下次重置", new Point(18, 182), new Size(72, 20), 8.5f, Color.FromArgb(75, 85, 99));
        _resetValueLabel = CreateLabel("--", new Point(92, 181), new Size(202, 20), 9f, Color.FromArgb(23, 32, 51), FontStyle.Bold);
        _resetValueLabel.TextAlign = ContentAlignment.MiddleRight;
        _secondaryWindowSummary = new QuotaWindowSummaryControl
        {
            Location = new Point(18, 214),
            Size = new Size(276, 80),
            Visible = false
        };
        _usageChart = new HistoryChartControl
        {
            Location = new Point(18, 214),
            Size = new Size(276, 80),
            Visible = false
        };
        _quotaChart = new HistoryChartControl
        {
            Location = new Point(18, 214),
            Size = new Size(276, 80),
            Visible = false
        };
        _footerLabel = CreateLabel("等待首次同步", new Point(18, 214), new Size(252, 18), 8f, FooterColor);
        _refreshButton = CreateRefreshButton();
        _refreshButton.Click += delegate
        {
            this.RefreshRequested?.Invoke(this, EventArgs.Empty);
        };
        base.Controls.AddRange(
        [
            _titleLabel, _remainingLabel, _progressBar, _usedPanel, _windowPanel,
            _resetSeparator, _resetCaptionLabel, _resetValueLabel, _secondaryWindowSummary,
            _usageChart, _quotaChart, _footerLabel, _refreshButton
        ]);
        base.Deactivate += delegate
        {
            Hide();
        };
    }

    internal void ShowAnimatedAt(Point targetLocation)
    {
        _showAnimationTargetLocation = targetLocation;
        _hasShowAnimationTarget = true;
        if (Visible)
        {
            Location = new Point(targetLocation.X, targetLocation.Y + _showAnimationOffsetY);
            Activate();
            return;
        }

        var initialFrame = DetailsPopupAnimation.GetFrame(TimeSpan.Zero);
        ApplyShowAnimationFrame(initialFrame);
        IsShowAnimationRunning = true;
        _showAnimationClock.Restart();
        _showAnimationTimer.Start();
        try
        {
            Show();
            Activate();
        }
        catch
        {
            StopShowAnimation(restoreStableState: false);
            throw;
        }
    }

    internal void AdvanceShowAnimation(TimeSpan elapsed)
    {
        if (!IsShowAnimationRunning || IsDisposed || Disposing)
        {
            return;
        }

        var frame = DetailsPopupAnimation.GetFrame(elapsed);
        ApplyShowAnimationFrame(frame);
        if (frame.IsComplete)
        {
            StopShowAnimation(restoreStableState: true);
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is not (Keys.F5 or (Keys.Control | Keys.R)))
            return base.ProcessCmdKey(ref msg, keyData);
        _refreshButton.PerformClick();
        return true;
    }

    public void SetRefreshEnabled(bool enabled)
    {
        _refreshButton.Enabled = enabled;
    }

    public void SetRefreshing(bool isRefreshing)
    {
        _refreshButton.SetRefreshing(isRefreshing);
    }

    public void ConfigureCharts(bool showUsageHistory, bool showQuotaHistory)
    {
        _showsUsageChart = showUsageHistory;
        _showsQuotaChart = showQuotaHistory;
        _usageChart.Visible = showUsageHistory;
        _quotaChart.Visible = showQuotaHistory;
        LayoutDynamicContent();
    }

    public void ApplyTheme(ResolvedTheme theme)
    {
        _theme = theme;
        _palette = ThemePalette.For(theme);
        BackColor = _palette.Background;
        _titleLabel.ForeColor = _palette.SecondaryText;
        _resetCaptionLabel.ForeColor = _palette.SecondaryText;
        _resetValueLabel.ForeColor = _palette.PrimaryText;
        _footerLabel.ForeColor = GetFooterColor(_footerTone);
        _refreshButton.ForeColor = _palette.MutedText;
        _resetSeparator.BackColor = _palette.Border;
        _usedPanel.ApplyTheme(theme);
        _windowPanel.ApplyTheme(theme);
        _progressBar.ApplyTheme(theme);
        _secondaryWindowSummary.ApplyTheme(theme);
        _usageChart.ApplyTheme(theme);
        _quotaChart.ApplyTheme(theme);
        _refreshButton.Invalidate();
        Invalidate(invalidateChildren: true);
    }

    public void UpdateHistoryCharts(
        AccountUsageHistory? usageHistory,
        UsageHistoryRange usageRange,
        IReadOnlyList<QuotaHistorySample> quotaSamples,
        QuotaHistoryRange quotaRange,
        TimeZoneInfo timeZone,
        string quotaWindowName = "额度",
        double? rangeUsage = null, bool localDays = false, bool partial = false)
    {
        ArgumentNullException.ThrowIfNull(quotaSamples, "quotaSamples");
        ArgumentNullException.ThrowIfNull(timeZone, "timeZone");
        ArgumentException.ThrowIfNullOrWhiteSpace(quotaWindowName);
        var usageDays = Dashboard.DashText.DayCount(usageRange);
        var points = Dashboard.CloudReport.Create(usageHistory, usageRange).Days.Select(day =>
        {
            var date = day.StartDate.ToDateTime(TimeOnly.MinValue);
            var offset = timeZone.GetUtcOffset(date);
            var time = date == DateTime.MinValue && offset > TimeSpan.Zero
                ? DateTimeOffset.MinValue : new DateTimeOffset(date, offset);
            return new HistoryChartPoint(time, day.Tokens);
        }).ToArray();
        var dailyTitle = localDays ? partial ? "本机 Token · 部分记录" : "本机 Token 日用量" : "Token 日用量";
        _usageChart.SetData(dailyTitle, $"{usageDays}天", points, Color.FromArgb(59, 130, 246),
            percentageScale: false, FormatTokens, timestamp => TimeZoneInfo.ConvertTime(timestamp, timeZone).ToString("MM-dd"),
            localDays ? "暂无本机 agy 记录" : "暂无历史数据", showLatestValue: false);
        HistoryChartPoint[] points2 = quotaSamples.Select((QuotaHistorySample sample) => new HistoryChartPoint(sample.ObservedAt, sample.UsedPercent)).ToArray();
        var quotaZone = quotaRange.ChartTimeZone(timeZone);
        _quotaChart.SetData($"{quotaWindowName}使用", GetQuotaRangeLabel(quotaRange), points2,
            Color.FromArgb(22, 163, 74), percentageScale: true, value => $"{value:0}%",
            timestamp => TimeZoneInfo.ConvertTime(timestamp, quotaZone).ToString("MM-dd HH:mm"),
            "等待本地采样", summaryValue: rangeUsage ?? QuotaHistoryTrends.Create(quotaSamples).UsagePercent);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _usesDwmRoundedCorners = _tryEnableDwmRoundedCorners(base.Handle);
        UpdateWindowShape();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _usesDwmRoundedCorners = false;
        base.OnHandleDestroyed(e);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (base.IsHandleCreated)
        {
            UpdateWindowShape();
        }
        Invalidate();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        UpdateWindowShape();
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        DetailsCardBackground.Draw(e.Graphics, base.ClientRectangle, _backgroundImage, _backgroundOverlayPercent, _palette.Background, _palette.OverlayColor);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!_usesDwmRoundedCorners)
            DetailsCardChrome.DrawBorder(e.Graphics, base.ClientSize, base.DeviceDpi, _palette.Border);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    protected override void SetVisibleCore(bool value)
    {
        if (value)
        {
            base.SetVisibleCore(value);
            return;
        }

        StopShowAnimation(restoreStableState: false);
        base.SetVisibleCore(value);
        RestoreShowAnimationStableState();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopShowAnimation(restoreStableState: false);
            _backgroundImage?.Dispose();
            _backgroundImage = null;
        }
        base.Dispose(disposing);
        if (disposing)
        {
            _showAnimationTimer.Dispose();
        }
    }

    public void ApplyBackground(Image? image, int overlayPercent)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(overlayPercent, 0, "overlayPercent");
        ArgumentOutOfRangeException.ThrowIfGreaterThan(overlayPercent, 100, "overlayPercent");
        Bitmap? backgroundImage = ((image == null) ? null : new Bitmap(image));
        Image? backgroundImage2 = _backgroundImage;
        _backgroundImage = backgroundImage;
        _backgroundOverlayPercent = overlayPercent;
        backgroundImage2?.Dispose();
        Invalidate();
    }

    public void UpdateView(DetailsViewModel viewModel, QuotaVisualState visualState)
    {
        _titleLabel.Text = viewModel.Title;
        _remainingLabel.Text = viewModel.RemainingText;
        _usedValueLabel.Text = viewModel.UsedText;
        _windowValueLabel.Text = viewModel.WindowText;
        _resetValueLabel.Text = viewModel.ResetText;
        _showsSecondaryWindow = viewModel.SecondaryWindow is not null;
        if (viewModel.SecondaryWindow is not null)
        {
            _secondaryWindowSummary.SetData(viewModel.SecondaryWindow);
        }
        _secondaryWindowSummary.Visible = _showsSecondaryWindow;
        LayoutDynamicContent();
        _footerLabel.Text = viewModel.FooterText;
        _footerTone = viewModel.FooterTone;
        _footerLabel.ForeColor = GetFooterColor(viewModel.FooterTone);
        Color color = visualState.ColorKind switch
        {
            QuotaColorKind.Green => Color.FromArgb(22, 163, 74),
            QuotaColorKind.Orange => Color.FromArgb(234, 88, 12),
            QuotaColorKind.Red => Color.FromArgb(220, 38, 38),
            _ => Color.FromArgb(107, 114, 128),
        };
        _remainingLabel.ForeColor = color;
        _progressBar.AccentColor = color;
        _progressBar.Value = viewModel.RemainingPercent;
    }

    private void ApplyShowAnimationFrame(DetailsPopupAnimationFrame frame)
    {
        _showAnimationOffsetY = frame.OffsetY;
        Opacity = frame.Opacity;
        Location = new Point(
            _showAnimationTargetLocation.X,
            _showAnimationTargetLocation.Y + frame.OffsetY);
    }

    private void StopShowAnimation(bool restoreStableState)
    {
        _showAnimationTimer.Stop();
        _showAnimationClock.Reset();
        IsShowAnimationRunning = false;
        _showAnimationOffsetY = 0;
        if (restoreStableState)
        {
            RestoreShowAnimationStableState();
        }
    }

    private void RestoreShowAnimationStableState()
    {
        if (!IsDisposed && !Disposing)
        {
            Opacity = 1D;
            if (_hasShowAnimationTarget)
            {
                Location = _showAnimationTargetLocation;
            }
        }
    }

    private void LayoutDynamicContent()
    {
        var previousHeight = Height;
        var contentTop = 214;
        var dynamicHeight = 0;
        _secondaryWindowSummary.Top = contentTop;
        if (_showsSecondaryWindow)
        {
            contentTop += ChartSlotHeight;
            dynamicHeight += ChartSlotHeight;
        }

        if (_showsUsageChart)
        {
            _usageChart.Top = contentTop;
            contentTop += ChartSlotHeight;
            dynamicHeight += ChartSlotHeight;
        }
        if (_showsQuotaChart)
        {
            _quotaChart.Top = contentTop;
            contentTop += ChartSlotHeight;
            dynamicHeight += ChartSlotHeight;
        }
        _footerLabel.Top = contentTop;
        _refreshButton.Top = contentTop;
        base.ClientSize = new Size(
            base.ClientSize.Width,
            CompactHeight + dynamicHeight);
        var heightChange = Height - previousHeight;
        if (!Visible || heightChange == 0)
        {
            return;
        }

        Location = new Point(Left, Top - heightChange);
        if (_hasShowAnimationTarget)
        {
            _showAnimationTargetLocation = new Point(
                _showAnimationTargetLocation.X,
                _showAnimationTargetLocation.Y - heightChange);
        }
    }

    private Color GetFooterColor(FooterTone tone)
    {
        return tone switch
        {
            FooterTone.Success => Color.FromArgb(22, 163, 74),
            FooterTone.Failure => Color.FromArgb(220, 38, 38),
            _ => _palette.MutedText,
        };
    }

    private static string FormatTokens(double value)
    {
        if (!(value >= 1000000000.0))
        {
            if (!(value >= 1000000.0))
            {
                if (value >= 1000.0)
                {
                    return $"{value / 1000.0:0.#}K";
                }
                return $"{value:0}";
            }
            return $"{value / 1000000.0:0.#}M";
        }
        return $"{value / 1000000000.0:0.#}B";
    }

    private static string GetQuotaRangeLabel(QuotaHistoryRange range)
    {
        return range switch
        {
            QuotaHistoryRange.Today => "今日",
            QuotaHistoryRange.Hour1 => "1小时",
            QuotaHistoryRange.Hours6 => "6小时",
            QuotaHistoryRange.Hours24 => "24小时",
            QuotaHistoryRange.Days7 => "7天",
            QuotaHistoryRange.Days30 => "30天",
            _ => throw new ArgumentOutOfRangeException("range"),
        };
    }

    private static Label CreateLabel(string text, Point location, Size size, float fontSize, Color color, FontStyle fontStyle = FontStyle.Regular)
    {
        return new Label
        {
            AutoEllipsis = true,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", fontSize, fontStyle, GraphicsUnit.Point),
            ForeColor = color,
            Location = location,
            Size = size,
            Text = text,
            TextAlign = ContentAlignment.MiddleLeft
        };
    }

    private static RoundedStatCard CreateStatPanel(string caption, Point location, out Label valueLabel)
    {
        RoundedStatCard roundedStatCard = new RoundedStatCard(caption)
        {
            Location = location,
            Size = new Size(133, 50)
        };
        valueLabel = roundedStatCard.ValueLabel;
        return roundedStatCard;
    }

    private static RefreshButton CreateRefreshButton()
    {
        return new RefreshButton
        {
            AccessibleName = "Refresh",
            BackColor = Color.Transparent,
            Cursor = Cursors.Hand,
            ForeColor = FooterColor,
            Location = new Point(276, 214),
            Margin = Padding.Empty,
            Name = "refreshButton",
            Padding = Padding.Empty,
            Size = new Size(18, 18),
            TabStop = false,
            Text = string.Empty
        };
    }

    private void UpdateWindowShape()
    {
        if (base.ClientSize.Width > 0 && base.ClientSize.Height > 0)
        {
            Region? region = (_usesDwmRoundedCorners ? null : DetailsCardChrome.CreateFallbackRegion(base.ClientRectangle, base.DeviceDpi));
            Region? region2 = base.Region;
            base.Region = region;
            if (region2 != region)
            {
                region2?.Dispose();
            }
        }
    }
}
