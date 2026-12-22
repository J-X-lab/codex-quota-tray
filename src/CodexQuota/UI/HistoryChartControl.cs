using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace CodexQuota.UI;

internal sealed class HistoryChartControl : Control
{
    private const float CornerRadius = 8f;

    private readonly ToolTip _toolTip = new ToolTip();

    private IReadOnlyList<HistoryChartPoint> _points = Array.Empty<HistoryChartPoint>();

    private Func<double, string> _valueFormatter = (double value) => value.ToString("0");

    private Func<DateTimeOffset, string> _timeFormatter = (DateTimeOffset value) => value.ToString("g");

    private ThemePalette _palette = ThemePalette.For(ResolvedTheme.Light);

    private string _title = string.Empty;

    private string _rangeLabel = string.Empty;

    private string _emptyText = "暂无数据";

    private Color _lineColor = Color.FromArgb(59, 130, 246);

    private bool _percentageScale;

    private bool _showLatestValue = true;

    private double? _summaryValue;
    private RectangleF _graph;
    private PointF[]? _coordinates;
    private int _lastHit = -1;

    internal IReadOnlyList<HistoryChartPoint> Points => _points;

    internal string ChartTitle => _title;

    internal bool ShowsLatestValue => _showLatestValue;

    internal string? SummaryText => !_showLatestValue || _points.Count == 0
        ? null
        : _valueFormatter(_summaryValue ?? _points[^1].Value);

    internal HistoryChartControl()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = Color.Transparent;
        base.TabStop = false;
    }

    internal void SetData(string title, string rangeLabel, IReadOnlyList<HistoryChartPoint> points, Color lineColor, bool percentageScale, Func<double, string> valueFormatter, Func<DateTimeOffset, string> timeFormatter, string emptyText = "暂无数据", bool showLatestValue = true, double? summaryValue = null)
    {
        _coordinates = null;
        _lastHit = -1;
        _title = title;
        _rangeLabel = rangeLabel;
        _points = points.OrderBy((HistoryChartPoint point) => point.Timestamp).ToArray();
        _lineColor = lineColor;
        _percentageScale = percentageScale;
        _valueFormatter = valueFormatter;
        _timeFormatter = timeFormatter;
        _emptyText = emptyText;
        _showLatestValue = showLatestValue;
        _summaryValue = summaryValue;
        Invalidate();
    }

    internal void ApplyTheme(ResolvedTheme theme)
    {
        _palette = ThemePalette.For(theme);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toolTip.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        using GraphicsPath path = CreateRoundedPath(new RectangleF(0.5f, 0.5f, (float)base.Width - 1f, (float)base.Height - 1f), 8f);
        using SolidBrush brush = new SolidBrush((_palette.OverlayColor == Color.Black) ? Color.FromArgb(105, Color.Black) : Color.FromArgb(118, Color.White));
        using Pen pen = new Pen(_palette.Border, 1f);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.FillPath(brush, path);
        e.Graphics.DrawPath(pen, path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using Font font = new Font("Segoe UI", 8f, FontStyle.Regular, GraphicsUnit.Point);
        using Font font2 = new Font("Segoe UI", 8f, FontStyle.Bold, GraphicsUnit.Point);
        using SolidBrush brush = new SolidBrush(_palette.SecondaryText);
        using SolidBrush brush2 = new SolidBrush(_palette.PrimaryText);
        string s = (string.IsNullOrEmpty(_rangeLabel) ? _title : (_title + " · " + _rangeLabel));
        e.Graphics.DrawString(s, font, brush, 9f, 5f);
        if (_points.Count == 0)
        {
            using (SolidBrush brush3 = new SolidBrush(_palette.MutedText))
            {
                e.Graphics.DrawString(_emptyText, font, brush3, 9f, 34f);
                return;
            }
        }
        string? summaryText = SummaryText;
        if (summaryText is not null)
        {
            SizeF sizeF = e.Graphics.MeasureString(summaryText, font2);
            e.Graphics.DrawString(summaryText, font2, brush2, (float)base.Width - sizeF.Width - 9f, 5f);
        }
        RectangleF graphBounds = GetGraphBounds();
        using Pen pen = new Pen(Color.FromArgb(150, _palette.ChartGrid), 1f);
        e.Graphics.DrawLine(pen, graphBounds.Left, graphBounds.Bottom, graphBounds.Right, graphBounds.Bottom);
        var array = Coordinates(graphBounds);
        if (array.Length == 1)
        {
            using (SolidBrush brush4 = new SolidBrush(_lineColor))
            {
                e.Graphics.FillEllipse(brush4, array[0].X - 2f, array[0].Y - 2f, 4f, 4f);
                return;
            }
        }
        using Pen pen2 = new Pen(_lineColor, 1.7f)
        {
            LineJoin = LineJoin.Round,
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        e.Graphics.DrawLines(pen2, array);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_points.Count == 0 || !GetGraphBounds().Contains(e.Location))
        {
            _lastHit = -1;
            _toolTip.Hide(this);
            return;
        }
        var array = Coordinates(GetGraphBounds());
        var index = 0;
        var high = array.Length - 1;
        while (index < high)
        {
            var mid = (index + high) / 2;
            if (array[mid].X < e.X) index = mid + 1;
            else high = mid;
        }
        if (index > 0 && e.X - array[index - 1].X <= array[index].X - e.X) index--;
        if (index == _lastHit) return;
        _lastHit = index;
        var historyChartPoint = _points[index];
        _toolTip.SetToolTip(this, _timeFormatter(historyChartPoint.Timestamp) + "\n" + _valueFormatter(historyChartPoint.Value));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _toolTip.Hide(this);
        _lastHit = -1;
        base.OnMouseLeave(e);
    }

    private RectangleF GetGraphBounds()
    {
        return new RectangleF(9f, 26f, Math.Max(1f, (float)base.Width - 18f), Math.Max(1f, (float)base.Height - 35f));
    }

    private PointF[] Coordinates(RectangleF graph)
    {
        if (_coordinates is not null && _graph == graph) return _coordinates;
        _graph = graph;
        return _coordinates = CalculateCoordinates(graph);
    }

    private PointF[] CalculateCoordinates(RectangleF graph)
    {
        if (_points.Count == 0)
        {
            return Array.Empty<PointF>();
        }
        long minimumTime = _points[0].Timestamp.UtcTicks;
        IReadOnlyList<HistoryChartPoint> points = _points;
        long utcTicks = points[points.Count - 1].Timestamp.UtcTicks;
        double minimumValue = (_percentageScale ? 0.0 : 0.0);
        double num = (_percentageScale ? 100.0 : Math.Max(1.0, _points.Max((HistoryChartPoint point) => point.Value)));
        long timeSpan = Math.Max(1L, utcTicks - minimumTime);
        double valueSpan = Math.Max(1.0, num - minimumValue);
        return _points.Select(delegate (HistoryChartPoint point)
        {
            float x = ((_points.Count == 1) ? (graph.Left + graph.Width / 2f) : (graph.Left + graph.Width * (float)(point.Timestamp.UtcTicks - minimumTime) / (float)timeSpan));
            double value = (point.Value - minimumValue) / valueSpan;
            float y = graph.Bottom - graph.Height * (float)Math.Clamp(value, 0.0, 1.0);
            return new PointF(x, y);
        }).ToArray();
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
